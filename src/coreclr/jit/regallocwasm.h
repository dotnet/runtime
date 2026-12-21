// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma once

class VirtualRegStack
{
    WasmValueType m_type;
    unsigned      m_nextIndex = 0;

public:
    VirtualRegStack()
        : m_type(WasmValueType::Invalid)
    {
    }
    VirtualRegStack(WasmValueType type)
        : m_type(type)
    {
    }

    bool IsInitialized() const
    {
        return m_type != WasmValueType::Invalid;
    }

    WasmValueType GetType()
    {
        assert(IsInitialized());
        return m_type;
    }

    unsigned Count() const
    {
        return m_nextIndex;
    }

    regNumber Push()
    {
        assert(IsInitialized());
        return MakeWasmReg(m_nextIndex++, m_type);
    }

    void Pop()
    {
        assert(IsInitialized());
        assert(m_nextIndex != 0);
        m_nextIndex--;
    }
};

struct TemporaryRegStack
{
    unsigned Count    = 0;
    unsigned MaxCount = 0;

    unsigned Push()
    {
        unsigned index = Count++;
        MaxCount       = max(MaxCount, Count);
        return index;
    }

    unsigned Pop()
    {
        assert(Count > 0);
        return --Count;
    }
};

struct VirtualRegReferences
{
    GenTree*              Nodes[16];
    VirtualRegReferences* Prev = nullptr;
};

struct InterferenceGraph
{
    InterferenceGraph(Compiler* comp, unsigned trackedCount)
        : m_comp(comp)
        , m_trackedCount(trackedCount)
    {
        if (comp->lvaTrackedCount > 0)
        {
            m_interference = new (comp->getAllocator(CMK_LSRA_Interval)) VARSET_TP[comp->lvaTrackedCount];
            for (unsigned i = 0; i < comp->lvaTrackedCount; i++)
            {
                m_interference[i] = nullptr;
            }
        }
    }

private:
    Compiler*  m_comp;
    unsigned   m_trackedCount;
    VARSET_TP* m_interference;

public:
    void SetInterferes(unsigned trackedI, unsigned trackedJ)
    {
        if (trackedI == trackedJ)
        {
            return;
        }

        if (m_interference[trackedI] == nullptr)
        {
            m_interference[trackedI] = VarSetOps::MakeEmpty(m_comp);
        }
        VarSetOps::AddElemD(m_comp, m_interference[trackedI], trackedJ);

        if (m_interference[trackedJ] == nullptr)
        {
            m_interference[trackedJ] = VarSetOps::MakeEmpty(m_comp);
        }
        VarSetOps::AddElemD(m_comp, m_interference[trackedJ], trackedI);
    }

    void UnionRow(unsigned trackedI, VARSET_TP otherRow)
    {
        if (!VarSetOps::IsEmpty(m_comp, otherRow))
        {
            VARSET_TP& row = RowOrEmpty(trackedI);
            VarSetOps::UnionD(m_comp, row, otherRow);
        }
    }

    bool Interferes(unsigned trackedI, unsigned trackedJ)
    {
        return (trackedI == trackedJ) ||
               (m_interference[trackedI] != nullptr && VarSetOps::IsMember(m_comp, m_interference[trackedI], trackedJ));
    }

    bool HasRow(unsigned trackedI)
    {
        return m_interference[trackedI] != nullptr;
    }

    BitVec& Row(unsigned trackedI)
    {
        return m_interference[trackedI];
    }

    BitVec& RowOrEmpty(unsigned trackedI)
    {
        if (m_interference[trackedI] == nullptr)
        {
            m_interference[trackedI] = VarSetOps::MakeEmpty(m_comp);
        }

        return m_interference[trackedI];
    }
};

class WasmRegAlloc : public RegAllocInterface
{
    Compiler*         m_compiler;
    CodeGenInterface* m_codeGen;
    BasicBlock*       m_currentBlock;
    unsigned          m_currentFunclet;
    VirtualRegStack   m_virtualRegs[static_cast<int>(WasmValueType::Count)];
    TemporaryRegStack m_temporaryRegs[static_cast<int>(WasmValueType::Count)];

    enum class Color : unsigned
    {
        Invalid = static_cast<unsigned>(-1),
    };

    struct ColorBank
    {
        unsigned Index         = 0;
        unsigned ABISegmentEnd = 0;

        Color NextColor()
        {
            Color color = static_cast<Color>(Index);
            Index++;
            return color;
        }

        void SetABISegmentEnd(Color end)
        {
            ABISegmentEnd = max(ABISegmentEnd, static_cast<unsigned>(end) + 1);
        }
    };

    struct ColorState
    {
        ColorState(Compiler* comp, unsigned indexBase, bool hasCandidates)
        {
            m_willColor = hasCandidates;
            if (!hasCandidates)
            {
                return;
            }

            m_colorAssignments = new (comp->getAllocator(CMK_LSRA_Interval)) Color[comp->lvaTrackedCount];
            memset(m_colorAssignments, static_cast<unsigned>(Color::Invalid), sizeof(unsigned) * comp->lvaTrackedCount);
            m_typeAssignments = new (comp->getAllocator(CMK_LSRA_Interval)) WasmValueType[comp->lvaTrackedCount];
            memset(m_typeAssignments, static_cast<uint8_t>(WasmValueType::Invalid),
                   sizeof(WasmValueType) * comp->lvaTrackedCount);

            if (indexBase > 0)
            {
                for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
                {
                    m_colorToParamIdxMapping[static_cast<size_t>(type)] =
                        new (comp->getAllocator(CMK_LSRA_Interval)) unsigned[indexBase];
                }
            }
        }

        bool HasColor(unsigned trackedI) const
        {
            assert(m_willColor);
            return m_colorAssignments[trackedI] != Color::Invalid;
        }

        void SetColor(unsigned trackedI, Color color)
        {
            assert(m_willColor);
            m_colorAssignments[trackedI] = color;
        }

        void SetColorParamIdx(WasmValueType type, Color color, unsigned trackedI)
        {
            assert(m_willColor);
            m_colorToParamIdxMapping[static_cast<size_t>(type)][static_cast<unsigned>(color)] = trackedI;
        }

        unsigned GetColorParamIdx(WasmValueType type, Color color) const
        {
            assert(m_willColor);
            return m_colorToParamIdxMapping[static_cast<size_t>(type)][static_cast<unsigned>(color)];
        }

        ColorBank& Bank(WasmValueType type)
        {
            assert(m_willColor);
            return m_colors[static_cast<size_t>(type)];
        }

        void ColorParam(WasmValueType type, unsigned trackedI)
        {
            assert(m_willColor);
            ColorBank& colorBank  = m_colors[static_cast<size_t>(type)];
            Color      colorIndex = colorBank.NextColor();
            colorBank.SetABISegmentEnd(colorIndex);
            SetColor(trackedI, colorIndex);
            SetColorParamIdx(type, colorIndex, trackedI);
        }

        bool           m_willColor = false;
        Color*         m_colorAssignments = nullptr;
        WasmValueType* m_typeAssignments  = nullptr;
        unsigned*      m_colorToParamIdxMapping[static_cast<size_t>(WasmValueType::Count)]{};
        ColorBank      m_colors[static_cast<size_t>(WasmValueType::Count)]{};
        unsigned       m_colorToParamMappingSize = 0;
    };

    // We allocate per funclet. This struct holds the per-funclet state.
    // (we treat the main function body as a funclet).
    //
    struct PerFuncletData
    {
        PerFuncletData(Compiler* comp)
            : m_physicalRegAssignments(comp->lvaTrackedCount, REG_STK, comp->getAllocator(CMK_LSRA))
            , m_needingReg(VarSetOps::MakeEmpty(comp))
            , m_allocatedRegs(VarSetOps::MakeEmpty(comp))
        {
        }

        void AllocateInterferenceGraph(Compiler* comp)
        {
            assert(m_interferenceGraph == nullptr);
            m_interferenceGraph =
                new (comp->getAllocator(CMK_LSRA_Interval)) InterferenceGraph(comp, comp->lvaTrackedCount);
        }

        bool WillEnregister(Compiler* comp)
        { 
            return m_candidateSet != VarSetOps::UninitVal() &&
                !VarSetOps::IsEmpty(comp, m_candidateSet);
        }

        // The meaning of these fields is borrowed (partially) from the C ABI for WASM. We define "the SP" to be the
        // local which is used to make calls - the stack on entry to callees. We term "the FP" to be the local which is
        // used to access the fixed portion of the frame. For fixed-size frames (no localloc), these will be the same.
        //
        // In funclets FP will refer to the fixed portion of the parent frame. It will likely be in a different Wasm
        // local than the FP in the main function body.
        //
        regNumber m_spReg = REG_NA;
        regNumber m_fpReg = REG_NA;

        // Chunked list of virtual reg references in this funclet.
        //
        unsigned              m_lastVirtualRegRefsCount = 0;
        VirtualRegReferences* m_virtualRegRefs          = nullptr;

        // Map from local tracked index to phys reg for that local, in this funclet.
        //
        jitstd::vector<regNumber> m_physicalRegAssignments;

        InterferenceGraph* m_interferenceGraph = nullptr;
        VARSET_TP          m_needingReg        = VarSetOps::UninitVal();
        VARSET_TP          m_candidateSet      = VarSetOps::UninitVal();
        VARSET_TP          m_allocatedRegs     = VarSetOps::UninitVal();
        unsigned           m_indexBase         = 0;
    };

    jitstd::vector<PerFuncletData*> m_perFuncletData;

public:
    WasmRegAlloc(Compiler* compiler);

    virtual PhaseStatus doRegisterAllocation();
    virtual void        recordVarLocationsAtStartOfBB(BasicBlock* bb);
    virtual bool        willEnregisterLocalVars() const;
#if TRACK_LSRA_STATS
    virtual void dumpLsraStatsCsv(FILE* file);
    virtual void dumpLsraStatsSummary(FILE* file);
#endif // TRACK_LSRA_STATS

    bool isRegCandidate(LclVarDsc* varDsc);
    bool isReuseCandidate(LclVarDsc* varDsc);
    bool isContainableMemoryOp(GenTree* node);
    void checkForDNER(unsigned lclNum, LclVarDsc* varDsc);

private:
    struct PhysicalRegBank
    {
        unsigned DeclaredCount;
        unsigned IndexBase;
        unsigned Index;

        // Create a new phys reg in the regbank for the given virtReg
        regNumber AllocPhysReg(regNumber virtReg, bool relative)
        {
            WasmValueType type         = WasmRegToType(virtReg);
            unsigned      physRegIndex = Index++;
            DeclaredCount++;
            regNumber physReg = MakeWasmReg(physRegIndex, type, relative);
            return physReg;
        }

        // Alloc phys reg by type
        regNumber AllocPhysRegByType(WasmValueType type, bool relative)
        {
            unsigned physRegIndex = Index++;
            DeclaredCount++;
            regNumber physReg = MakeWasmReg(physRegIndex, type, relative);
            return physReg;
        }
    };

    LIR::Range& CurrentRange();

    void      IdentifyCandidates();
    void      InitializeCandidate(LclVarDsc* varDsc);
    void      InitializeStackPointer();
    void      AllocateStackPointer();
    void      AllocateFramePointer();
    regNumber AllocateVirtualRegister(var_types type);
    regNumber AllocateVirtualRegister(WasmValueType type);
    regNumber AllocateTemporaryRegister(var_types type);
    regNumber ReleaseTemporaryRegister(var_types type);
    regNumber ReleaseTemporaryRegister(WasmValueType wasmType);

    void      CollectReferences();
    void      CollectReferencesForBlock(BasicBlock* block);
    void      CollectReferencesForNode(GenTree* node);
    void      CollectReferencesForDivMod(GenTreeOp* divModNode);
    void      CollectReferencesForLclHeap(GenTreeOp* lclHeapNode);
    void      CollectReferencesForCall(GenTreeCall* callNode);
    void      CollectReferencesForCast(GenTreeOp* castNode);
    void      CollectReferencesForBinop(GenTreeOp* binOpNode);
    void      CollectReferencesForIndir(GenTreeIndir* node);
    void      CollectReferencesForNullCheck(GenTreeIndir* node);
    void      CollectReferencesForBlockStore(GenTreeBlk* node);
    void      CollectReferencesForLclVar(GenTreeLclVar* lclVar);
    void      CollectReferencesForIndexAddr(GenTreeIndexAddr* indexAddrNode);
    void      CollectReferencesForHardwareIntrinsic(GenTreeHWIntrinsic* node);
    void      RewriteLocalStackStore(GenTreeLclVarCommon* node);
    void      CollectReference(GenTree* node);
    void      RequestTemporaryRegisterForMultiplyUsedNode(GenTree* node);
    regNumber RequestInternalRegister(GenTree* node, var_types type);
    void      ConsumeTemporaryRegForOperand(GenTree* consumer, GenTree* operand DEBUGARG(const char* reason));

    unsigned int ComputeIndexBase(FuncInfoDsc* funcInfo, regNumber spVirtReg, regNumber fpVirtReg);
    VARSET_TP    GetCandidateSet(Compiler* comp);
    void         BuildInterference();
    void         BuildFuncInterference(FuncInfoDsc* funcInfo, PerFuncletData* funcletData);
    void         BuildParamInterference(FuncInfoDsc* funcInfo, PerFuncletData* funcletData);
#ifdef DEBUG
    void DumpInterferenceGraph();
#endif // DEBUG
    void DumpIntervals();

    void ResolveReferences();
    void CoalesceAndResolveReferences();
    void AssignRegisters(PhysicalRegBank* regBankByType, PerFuncletData* perFuncletData, ColorState& colorState);
    void MapColorsToLocals(PhysicalRegBank*          regBankByType,
                           PerFuncletData*           perFuncletData,
                           ColorState&               colorState,
                           jitstd::vector<unsigned>& candidates);
    void AssignABIRegisters(PhysicalRegBank* regBankByType,
                            FuncInfoDsc*     funcInfo,
                            PerFuncletData*  perFuncletData,
                            regNumber        spVirtReg,
                            regNumber        fpVirtReg,
                            ColorState&      colorState);

    void PublishAllocationResults();
};

using RegAllocImpl = WasmRegAlloc;
