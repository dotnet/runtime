// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma once
#include "jitstd.h"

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

struct Interval
{
    int       start;
    int       end;
    regNumber virtReg;
    unsigned  trackedIdx;

    // Assigned later by the allocator
    regNumber physReg;

    Interval(regNumber virtReg, unsigned trackedIdx)
        : start(INT_MAX)
        , end(INT_MIN)
        , virtReg(virtReg)
        , trackedIdx(trackedIdx)
        , physReg(REG_NA)
    {
    }
};

struct InterferenceGraph
{
    InterferenceGraph(Compiler* comp, unsigned trackedCount)
        : m_comp(comp)
        , m_trackedCount(trackedCount)
    {
        m_interference = new (comp->getAllocator(CMK_LSRA_Interval)) VARSET_TP[comp->lvaTrackedCount];
        for (unsigned i = 0; i < comp->lvaTrackedCount; i++)
        {
            m_interference[i] = VarSetOps::MakeEmpty(comp);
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

        VarSetOps::AddElemD(m_comp, m_interference[trackedI], trackedJ);
        VarSetOps::AddElemD(m_comp, m_interference[trackedJ], trackedI);
    }

    bool Interferes(unsigned trackedI, unsigned trackedJ)
    {
        return (trackedI == trackedJ) || VarSetOps::IsMember(m_comp, m_interference[trackedI], trackedJ);
    }

    BitVec& Row(unsigned trackedI)
    {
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

    // We allocate per funclet. This struct holds the per-funclet state.
    // (we treat the main function body as a funclet).
    //
    struct PerFuncletData
    {
        PerFuncletData(Compiler* comp)
            : m_spReg(REG_NA)
            , m_fpReg(REG_NA)
            , m_lastVirtualRegRefsCount(0)
            , m_virtualRegRefs(nullptr)
            , m_physicalRegAssignments(comp->lvaTrackedCount, REG_STK, comp->getAllocator(CMK_LSRA))
            , m_intervals(comp->lvaTrackedCount, nullptr, comp->getAllocator(CMK_LSRA))
            , m_interferenceGraph(new(comp->getAllocator(CMK_LSRA_Interval))
                                      InterferenceGraph(comp, comp->lvaTrackedCount))
            , m_needingReg(VarSetOps::MakeEmpty(comp))
        {
        }

        // The meaning of these fields is borrowed (partially) from the C ABI for WASM. We define "the SP" to be the
        // local which is used to make calls - the stack on entry to callees. We term "the FP" to be the local which is
        // used to access the fixed portion of the frame. For fixed-size frames (no localloc), these will be the same.
        //
        // In funclets FP will refer to the fixed portion of the parent frame. It will likely be in a different Wasm
        // local than the FP in the main function body.
        //
        regNumber m_spReg;
        regNumber m_fpReg;

        // Chunked list of virtual reg references in this funclet.
        //
        unsigned              m_lastVirtualRegRefsCount;
        VirtualRegReferences* m_virtualRegRefs;

        // Map from local tracked index to phys reg for that local, in this funclet.
        //
        jitstd::vector<regNumber> m_physicalRegAssignments;

        // Map from local tracked index to live interval for this local, in this funclet
        jitstd::vector<Interval*> m_intervals;
        InterferenceGraph*        m_interferenceGraph;
        VARSET_TP                 m_needingReg;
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
    bool isReuseCandidate(LclVarDsc* varDsc, PerFuncletData* funcletData);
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

    void         BuildIntervals();
    unsigned int ComputeIndexBase(FuncInfoDsc* funcInfo, regNumber spVirtReg, regNumber fpVirtReg);
    void         BuildFuncIntervals(FuncInfoDsc* funcInfo, PerFuncletData* funcletData);
    VARSET_TP    GetCandidateSet(Compiler* comp, PerFuncletData* funcletData);
    void         BuildInterference();
    void         BuildFuncInterference(FuncInfoDsc* funcInfo, PerFuncletData* funcletData);
#ifdef DEBUG
    void DumpInterferenceGraph();
#endif // DEBUG
    void DumpIntervals();

    void ResolveReferences();
    void AssignIntervals(jitstd::vector<Interval*>& intervals, PhysicalRegBank* regBankByType);
    void AssignRegisters(PhysicalRegBank* regBankByType, PerFuncletData* perFuncletData);

    void PublishAllocationResults();
};

using RegAllocImpl = WasmRegAlloc;
