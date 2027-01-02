// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"
#ifdef _MSC_VER
#pragma hdrstop
#endif

#include "algorithm.h" // for jitstd::sort()
#include "regallocwasm.h"

#include "lower.h" // for LowerRange()

RegAllocInterface* GetRegisterAllocator(Compiler* compiler)
{
    return new (compiler->getAllocator(CMK_LSRA)) WasmRegAlloc(compiler);
}

WasmRegAlloc::WasmRegAlloc(Compiler* compiler)
    : m_compiler(compiler)
    , m_codeGen(compiler->codeGen)
    , m_currentBlock(nullptr)
    , m_currentFunclet(ROOT_FUNC_IDX)
    , m_perFuncletData(compiler->compFuncCount(), nullptr, compiler->getAllocator(CMK_LSRA))
{
}

PhaseStatus WasmRegAlloc::doRegisterAllocation()
{
    for (unsigned i = 0; i < m_compiler->compFuncCount(); i++)
    {
        m_perFuncletData[i] = new (m_compiler->getAllocator(CMK_LSRA)) PerFuncletData(m_compiler);
    }

    IdentifyCandidates();
    CollectReferences();

    bool useNewRegalloc = JitConfig.JitWasmEnableNewRegAlloc() != 0;
#ifdef DEBUG
    const unsigned hash = m_compiler->info.compMethodHash();

    static ConfigMethodRange s_newRegallocRange;
    s_newRegallocRange.EnsureInit(JitConfig.JitWasmNewRegAllocRange());
    assert(!s_newRegallocRange.Error());

    static ConfigMethodRange s_disableNewRegAllocRange;
    s_disableNewRegAllocRange.EnsureInit(JitConfig.JitWasmDisableNewRegAllocRange());
    assert(!s_disableNewRegAllocRange.Error());

    if (!s_newRegallocRange.IsEmpty())
    {
        useNewRegalloc = s_newRegallocRange.Contains(hash);
    }
    else if (!s_disableNewRegAllocRange.IsEmpty() && s_disableNewRegAllocRange.Contains(hash))
    {
        useNewRegalloc = false;
    }
#endif

    if (useNewRegalloc)
    {
        BuildInterference();
        CoalesceAndResolveReferences();
    }
    else
    {
        JITDUMP("DisableNewRegAlloc set, using old allocator for this method (hash=%08x)\n", hash);
        ResolveReferences();
    }

    PublishAllocationResults();

    return PhaseStatus::MODIFIED_EVERYTHING;
}

//------------------------------------------------------------------------
// recordVarLocationsAtStartOfBB: update enregistered local vars to
//   reflect the current register assignment
//
// Arguments:
//   bb - the basic block whose start is being processed
//
// Notes:

//   This relies on m_currentFunclet to try and avoid work in some cases.
//
void WasmRegAlloc::recordVarLocationsAtStartOfBB(BasicBlock* bb)
{
    // Register assignments only change at funclet boundaries
    //
    bool const isFuncEntry    = m_compiler->fgFirstBB == bb;
    bool const isFuncletEntry = m_compiler->bbIsFuncletBeg(bb);

    if (!isFuncletEntry && !isFuncEntry)
    {
        return;
    }

    unsigned const funcIdx = isFuncEntry ? ROOT_FUNC_IDX : m_compiler->funGetFuncIdx(bb);

    // Walk all the assignments for this funclet, and update or verify the LclVarDscs accordingly.
    //
    auto updateOrVerifyAssignments = [=](bool verify = false) {
        PerFuncletData* const            funcData      = m_perFuncletData[funcIdx];
        const jitstd::vector<regNumber>& assignments   = funcData->m_physicalRegAssignments;
        bool                             hasAssignment = false;

        if (isFuncletEntry)
        {
            JITDUMP("%s Var Locations to start of funclet %u entry " FMT_BB "\n", verify ? "Reporting" : "Updating",
                    funcIdx, bb->bbNum);
        }
        else
        {
            JITDUMP("%s Var Locations to start of method entry " FMT_BB "\n", verify ? "Reporting" : "Updating",
                    bb->bbNum);
        }

        for (unsigned varIndex = 0; varIndex < assignments.size(); varIndex++)
        {
            unsigned const   lclNum = m_compiler->lvaTrackedIndexToLclNum(varIndex);
            LclVarDsc* const varDsc = m_compiler->lvaGetDesc(lclNum);
            regNumber const  reg    = assignments[varIndex];

            if (verify)
            {
                assert(varDsc->GetRegNum() == reg);
            }
            else
            {
                varDsc->SetRegNum(reg);

                // Unlike LSRA, we do not change assignments within a funclet.
                // And no locals are live across a funclet boundary. So there
                // is no need for any debug liveness update here.
            }

            if (reg != REG_STK)
            {
                JITDUMP("  V%02u(%s)", lclNum, getRegName(reg));
                hasAssignment = true;
            }
        }

        JITDUMP("%s\n", hasAssignment ? "" : "  <none>");
    };

    // The current assignments may already hold the desired state.
    //
    if (m_currentFunclet == funcIdx)
    {
#ifdef DEBUG
        // No work required, just verify/dump the current state
        updateOrVerifyAssignments(/* verify */ true);
#endif // DEBUG

        return;
    }

    updateOrVerifyAssignments();

    // Record what the LclVarDsc assignments hold.
    //
    m_currentFunclet = funcIdx;
}

bool WasmRegAlloc::willEnregisterLocalVars() const
{
    return m_compiler->compEnregLocals();
}

#if TRACK_LSRA_STATS
void WasmRegAlloc::dumpLsraStatsCsv(FILE* file)
{
}

void WasmRegAlloc::dumpLsraStatsSummary(FILE* file)
{
}
#endif // TRACK_LSRA_STATS

//------------------------------------------------------------------------
// CurrentRange: Get the LIR range under current processing.
//
// Return Value:
//    The LIR range currently being processed.
//
LIR::Range& WasmRegAlloc::CurrentRange()
{
    return LIR::AsRange(m_currentBlock);
}

//------------------------------------------------------------------------
// IdentifyCandidates: Identify locals eligible for register allocation.
//
// Also allocate them to virtual registers.
//
void WasmRegAlloc::IdentifyCandidates()
{
    InitializeStackPointer();

    bool anyFrameLocals = false;
    for (unsigned lclNum = 0; lclNum < m_compiler->lvaCount; lclNum++)
    {
        LclVarDsc* varDsc = m_compiler->lvaGetDesc(lclNum);
        varDsc->SetRegNum(REG_STK);

        checkForDNER(lclNum, varDsc);

        bool varIsRegCandidate = isRegCandidate(varDsc);

        // Wasm RA currently does not support EH write-thru, so any local live in or out
        // of a handler must be located only on the stack.
        if (varDsc->lvTracked && varDsc->IsLiveInOutOfHandler())
        {
            m_compiler->lvaSetVarDoNotEnregister(lclNum DEBUGARG(DoNotEnregisterReason::LiveInOutOfHandler));
            varIsRegCandidate = false;
        }
        // GC-exposed candidates also need an up-to-date pinned shadow-stack home.
        if (varIsRegCandidate && varTypeIsGC(varDsc->lvType))
        {
            varDsc->lvWasmGCWriteThru =
                !VarSetOps::IsMember(m_compiler, *m_compiler->m_wasmGCRefCandidates, varDsc->lvVarIndex);
            anyFrameLocals |= varDsc->lvWasmGCWriteThru;
        }
        if (varIsRegCandidate)
        {
            JITDUMP("RA candidate: V%02u\n", lclNum);
            InitializeCandidate(varDsc);
        }
        else if (varDsc->lvRefCnt() != 0)
        {
            anyFrameLocals = true;
        }
    }

    if (anyFrameLocals || m_compiler->compLocallocUsed || (m_compiler->compFuncCount() > 1))
    {
        AllocateFramePointer();
    }
}

//------------------------------------------------------------------------
// InitializeCandidate: Initialize the candidate local.
//
// Allocates a virtual register for this local.
//
// Arguments:
//    varDsc - The local's descriptor
//
void WasmRegAlloc::InitializeCandidate(LclVarDsc* varDsc)
{
    regNumber reg = AllocateVirtualRegister(varDsc->GetRegisterType());
    varDsc->SetRegNum(reg);
    varDsc->lvLRACandidate = true;
}

//------------------------------------------------------------------------
// InitializeStackPointer: Initialize the stack pointer local.
//
// The stack pointer (as referenced in IR) presents a bit of a problem for
// the allocator. We don't have precise liveness for it due to the various
// implicit uses, so it can't be a complete candidate. At the same time, we
// don't want to needlessly spill it to the stack even in debug code.
// We solve these problems by neutering the SP local descriptor to represent
// an unreferenced local and rewriting all references to it into PHYS_REGs.
//
// It is a fudge, but this way we don't need to introduce any new contracts
// between RA and codegen beyond "SetStackPointerReg".
//
void WasmRegAlloc::InitializeStackPointer()
{
    LclVarDsc* spVarDsc = m_compiler->lvaGetDesc(m_compiler->lvaWasmSpArg);
    assert(spVarDsc->lvRefCnt() != 0); // TODO-WASM-RA-CQ: precise usage tracking for SP.

    // We don't neuter the live sets and such since that's currently not needed.
    spVarDsc->lvImplicitlyReferenced = false;
    spVarDsc->setLvRefCnt(0);

    AllocateStackPointer();
}

//------------------------------------------------------------------------
// AllocateStackPointer: Allocate a virtual register for the SP.
//
void WasmRegAlloc::AllocateStackPointer()
{
    // This is the same virtual register in all regions
    //
    if (m_perFuncletData[ROOT_FUNC_IDX]->m_spReg == REG_NA)
    {
        regNumber spReg = AllocateVirtualRegister(TYP_I_IMPL);

        for (unsigned i = 0; i < m_compiler->compFuncCount(); i++)
        {
            m_perFuncletData[i]->m_spReg = spReg;
        }
    }
}

//------------------------------------------------------------------------
// AllocateFramePointer: Allocate a virtual register for the FP.
//
void WasmRegAlloc::AllocateFramePointer()
{
    // FP is initialized with SP in the prolog, so ensure the latter is allocated.
    AllocateStackPointer();

    regNumber const spReg = m_perFuncletData[ROOT_FUNC_IDX]->m_spReg;

    bool const      needUniqueFpReg = m_compiler->compLocallocUsed || (m_compiler->compFuncCount() > 1);
    regNumber const fpReg           = needUniqueFpReg ? AllocateVirtualRegister(TYP_I_IMPL) : REG_NA;

    // Main method can use SP for frame access, if there is no localloc.
    //
    if (m_compiler->compLocallocUsed)
    {
        m_perFuncletData[ROOT_FUNC_IDX]->m_fpReg = fpReg;
    }
    else
    {
        m_perFuncletData[ROOT_FUNC_IDX]->m_fpReg = spReg;
    }

    // Funclets must always use a distinct FP for frame access
    //
    for (unsigned i = 1; i < m_compiler->compFuncCount(); i++)
    {
        m_perFuncletData[i]->m_fpReg = fpReg;
    }
}

//------------------------------------------------------------------------
// AllocateVirtualRegister: Allocate a new virtual register.
//
// Arguments:
//    type - The register's type
//
regNumber WasmRegAlloc::AllocateVirtualRegister(var_types type)
{
    WasmValueType wasmType = ActualTypeToWasmValueType(type);
    return AllocateVirtualRegister(wasmType);
}

//------------------------------------------------------------------------
// AllocateVirtualRegister: Allocate a new virtual register.
//
// Arguments:
//    type - The register's WASM type
//
// Return Value:
//    The allocated register.
//
regNumber WasmRegAlloc::AllocateVirtualRegister(WasmValueType type)
{
    VirtualRegStack* virtRegs = &m_virtualRegs[static_cast<unsigned>(type)];
    if (!virtRegs->IsInitialized())
    {
        *virtRegs = VirtualRegStack(type);
    }
    regNumber virtReg = virtRegs->Push();
    return virtReg;
}

//------------------------------------------------------------------------
// AllocateTemporaryRegister: Allocate a new temporary (virtual) register.
//
// Arguments:
//    type - The register's type
//
// Return Value:
//    The allocated register.
//
// Notes:
//    Temporary (virtual) regisers live in an index space different from
//    the ordinary virtual registers, to which they are mapped just before
//    resolution.
//
regNumber WasmRegAlloc::AllocateTemporaryRegister(var_types type)
{
    WasmValueType wasmType = ActualTypeToWasmValueType(type);
    unsigned      index    = m_temporaryRegs[static_cast<unsigned>(wasmType)].Push();
    return MakeWasmReg(index, wasmType);
}

//------------------------------------------------------------------------
// ReleaseTemporaryRegister: Release the most recently allocated temporary register.
//
// Arguments:
//    type - The register's type
//
// Return Value:
//    The released register.
//
regNumber WasmRegAlloc::ReleaseTemporaryRegister(var_types type)
{
    WasmValueType wasmType = TypeToWasmValueType(type);
    return ReleaseTemporaryRegister(wasmType);
}

//------------------------------------------------------------------------
// ReleaseTemporaryRegister: Release the most recently allocated temporary register.
//
// Arguments:
//    wasmType - The register's wasm type
//
// Return Value:
//    The released register.
//
regNumber WasmRegAlloc::ReleaseTemporaryRegister(WasmValueType wasmType)
{
    unsigned index = m_temporaryRegs[static_cast<unsigned>(wasmType)].Pop();
    return MakeWasmReg(index, wasmType);
}

//------------------------------------------------------------------------
// CollectReferences: collect candidate references and rewrite the IR.
//
void WasmRegAlloc::CollectReferences()
{
    for (BasicBlock* block : m_compiler->Blocks())
    {
        CollectReferencesForBlock(block);
    }
}

//------------------------------------------------------------------------
// CollectReferencesForBlock: collect candidate references and rewrite the IR for one block.
//
// Arguments:
//    block - The block
//
void WasmRegAlloc::CollectReferencesForBlock(BasicBlock* block)
{
    m_currentBlock = block;

    if (m_compiler->bbIsFuncletBeg(block))
    {
        m_currentFunclet = m_compiler->funGetFuncIdx(block);
    }

    // We may modify the range while iterating.
    //
    // For now, we assume reordering happens only for already visited
    // nodes, and any newly introduced nodes do not need collection.
    //
    GenTree* node = LIR::AsRange(block).FirstNode();

    while (node != nullptr)
    {
        GenTree* nextNode = node->gtNext;
        CollectReferencesForNode(node);
        node = nextNode;
    }

    m_currentBlock = nullptr;
}

//------------------------------------------------------------------------
// CollectReferencesForNode: collect candidate references and rewrite the IR for one node.
//
// Arguments:
//    node - The IR node
//
void WasmRegAlloc::CollectReferencesForNode(GenTree* node)
{
    switch (node->OperGet())
    {
        case GT_NULLCHECK:
            CollectReferencesForNullCheck(node->AsIndir());
            break;

        case GT_LCL_VAR:
            CollectReferencesForLclVar(node->AsLclVar());
            break;

        case GT_STORE_LCL_VAR:
        case GT_STORE_LCL_FLD:
        {
            LclVarDsc* varDsc = m_compiler->lvaGetDesc(node->AsLclVarCommon());
            if (varDsc->lvIsRegCandidate())
            {
                assert(node->OperIs(GT_STORE_LCL_VAR));
                CollectReference(node->AsLclVarCommon());
                if (varDsc->lvWasmGCWriteThru)
                {
                    RewriteLocalStackStore(node->AsLclVarCommon());
                }
            }
            else
            {
                RewriteLocalStackStore(node->AsLclVarCommon());
            }
        }
        break;

        case GT_DIV:
        case GT_UDIV:
        case GT_MOD:
        case GT_UMOD:
            CollectReferencesForDivMod(node->AsOp());
            break;

        case GT_LCLHEAP:
            CollectReferencesForLclHeap(node->AsOp());
            break;

        case GT_CALL:
            CollectReferencesForCall(node->AsCall());
            break;

        case GT_CAST:
            CollectReferencesForCast(node->AsOp());
            break;

        case GT_BITCAST:
        {
            // Contain reg-optional locals that turned out to be stack-backed. Reg-optional
            // locals are not address-exposed, so the load can move to the bitcast.
            GenTree* op = node->gtGetOp1();
            if (m_compiler->opts.OptimizationEnabled() && op->OperIs(GT_LCL_VAR) && op->IsRegOptional() &&
                !op->isContained() && ((op->gtLIRFlags & LIR::Flags::MultiplyUsed) == LIR::Flags::None))
            {
                LclVarDsc* varDsc = m_compiler->lvaGetDesc(op->AsLclVar());
                var_types  from   = op->TypeGet();
                var_types  to     = node->TypeGet();

                if (!varDsc->lvIsRegCandidate() && (genTypeSize(from) == genTypeSize(to)) &&
                    ((varTypeIsIntegral(from) && varTypeIsFloating(to)) ||
                     (varTypeIsFloating(from) && varTypeIsIntegral(to))))
                {
                    op->ClearRegOptional();
                    op->SetContained();
                }
            }
            break;
        }

        case GT_ADD:
        case GT_SUB:
        case GT_MUL:
            CollectReferencesForBinop(node->AsOp());
            break;

        case GT_IND:
        case GT_STOREIND:
            CollectReferencesForIndir(node->AsIndir());
            break;

        case GT_STORE_BLK:
            CollectReferencesForBlockStore(node->AsBlk());
            break;

        case GT_INDEX_ADDR:
            CollectReferencesForIndexAddr(node->AsIndexAddr());
            break;

        case GT_CKFINITE:
            ConsumeTemporaryRegForOperand(node, node->gtGetOp1() DEBUGARG("ckfinite finiteness check"));
            break;

        case GT_HWINTRINSIC:
            CollectReferencesForHardwareIntrinsic(node->AsHWIntrinsic());
            break;

        default:
            assert(!node->OperIsLocalStore());
            break;
    }

    RequestTemporaryRegisterForMultiplyUsedNode(node);
}

//------------------------------------------------------------------------
// CollectReferencesForDivMod: Collect virtual register references for a DIV/MOD.
//
// Consumes temporary registers for the div-by-zero and overflow checks.
//
// Arguments:
//    divModNode - The [U]DIV/[U]MOD node
//
void WasmRegAlloc::CollectReferencesForDivMod(GenTreeOp* divModNode)
{
    ConsumeTemporaryRegForOperand(divModNode, divModNode->gtGetOp2() DEBUGARG("div-by-zero / overflow check"));
    ConsumeTemporaryRegForOperand(divModNode, divModNode->gtGetOp1() DEBUGARG("div-by-zero / overflow check"));
}

//------------------------------------------------------------------------
// CollectReferencesForLclHeap: Collect virtual register references for a LCLHEAP.
//
// Reserves internal register for unknown-sized LCLHEAP operations
//
// Arguments:
//    lclHeapNode - The LCLHEAP node
//
void WasmRegAlloc::CollectReferencesForLclHeap(GenTreeOp* lclHeapNode)
{
    // Known-sized allocations have contained size operand, so they don't require internal register.
    if (!lclHeapNode->gtGetOp1()->isContainedIntOrIImmed())
    {
        regNumber internalReg = RequestInternalRegister(lclHeapNode, TYP_I_IMPL);
        regNumber releasedReg = ReleaseTemporaryRegister(WasmRegToType(internalReg));
        assert(releasedReg == internalReg);
    }
}

//------------------------------------------------------------------------
// CollectReferencesForIndexAddr: Collect virtual register references for an INDEX_ADDR.
//
// Reserves temporary registers for bounds-checked INDEX_ADDR operations
//
// Arguments:
//    indexAddrNode - The INDEX_ADDR node
//
void WasmRegAlloc::CollectReferencesForIndexAddr(GenTreeIndexAddr* indexAddrNode)
{
    // Bounds checking requires both operands be used multiple times.
    //
    ConsumeTemporaryRegForOperand(indexAddrNode, indexAddrNode->Index() DEBUGARG("bounds check"));
    ConsumeTemporaryRegForOperand(indexAddrNode, indexAddrNode->Arr() DEBUGARG("bounds check"));
}

//------------------------------------------------------------------------
// CollectReferencesForCall: Collect virtual register references for a call.
//
// Consumes temporary registers for a call.
//
// Arguments:
//    callNode - The GT_CALL node
//
void WasmRegAlloc::CollectReferencesForCall(GenTreeCall* callNode)
{
    CallArg* thisArg = callNode->gtArgs.GetThisArg();

    if (thisArg != nullptr)
    {
        ConsumeTemporaryRegForOperand(callNode, thisArg->GetNode() DEBUGARG("call this argument"));
    }

    // For a fast tail call, wrap the SP arg with ADD(SP, FRAME_SIZE) so codegen
    // undoes the prolog's SP adjustment and the callee sees the incoming SP.
    if (callNode->IsFastTailCall())
    {
        CallArg* const spArg = callNode->gtArgs.FindWellKnownArg(WellKnownArg::WasmShadowStackPointer);
        if (spArg != nullptr)
        {
            GenTree* const physReg = spArg->GetNode();
            // Fast tail calls from funclets are not supported.
            assert(m_currentFunclet == ROOT_FUNC_IDX);

            GenTree* const frameSize = new (m_compiler, GT_FRAME_SIZE) GenTree(GT_FRAME_SIZE, TYP_I_IMPL);
            GenTree* const spAdjust  = m_compiler->gtNewOperNode(GT_ADD, TYP_I_IMPL, physReg, frameSize);

            CurrentRange().InsertAfter(physReg, frameSize, spAdjust);
            spArg->NodeRef() = spAdjust;
        }
    }
}

//------------------------------------------------------------------------
// CollectReferencesForCast: Collect virtual register references for a cast.
//
// Consumes temporary registers for a cast.
//
// Arguments:
//    castNode - The GT_CAST node
//
void WasmRegAlloc::CollectReferencesForCast(GenTreeOp* castNode)
{
    ConsumeTemporaryRegForOperand(castNode, castNode->gtGetOp1() DEBUGARG("cast overflow check"));
}

//------------------------------------------------------------------------
// CollectReferencesForBinop: Collect virtual register references for a binary operation.
//
// Consumes temporary registers for a binary operation.
//
// Arguments:
//    binopNode - The binary operation node
//
void WasmRegAlloc::CollectReferencesForBinop(GenTreeOp* binopNode)
{
    regNumber internalReg = REG_NA;
    if (binopNode->gtOverflow())
    {
        if (binopNode->OperIs(GT_ADD) || binopNode->OperIs(GT_SUB))
        {
            internalReg = RequestInternalRegister(binopNode, binopNode->TypeGet());
        }
        else if (binopNode->OperIs(GT_MUL))
        {
            assert(binopNode->TypeIs(TYP_INT));
            internalReg = RequestInternalRegister(binopNode, TYP_LONG);
        }
    }

    if (internalReg != REG_NA)
    {
        regNumber releasedReg = ReleaseTemporaryRegister(WasmRegToType(internalReg));
        assert(releasedReg == internalReg);
    }

    ConsumeTemporaryRegForOperand(binopNode, binopNode->gtGetOp2() DEBUGARG("binop overflow check"));
    ConsumeTemporaryRegForOperand(binopNode, binopNode->gtGetOp1() DEBUGARG("binop overflow check"));
}

//------------------------------------------------------------------------
// CollectReferencesForNullCheck: Collect virtual register references for a null check.
//
// Arguments:
//    node - The GT_NULLCHECK node.
//
void WasmRegAlloc::CollectReferencesForNullCheck(GenTreeIndir* node)
{
    // "Base" is the address itself unless it is a contained address mode, which is never materialized.
    //
    GenTree* const base = node->Base();

    if (base->gtLIRFlags & LIR::Flags::MultiplyUsed)
    {
        ConsumeTemporaryRegForOperand(node, base DEBUGARG("Orphaned GT_NULLCHECK with multiply-used flag"));
    }
}

//------------------------------------------------------------------------
// CollectReferencesForIndir: Collect virtual register references for an indirection.
//
// Arguments:
//    node - The indirection node.
//
void WasmRegAlloc::CollectReferencesForIndir(GenTreeIndir* node)
{
    // "Base" is the address itself unless it is a contained address mode, which is never materialized.
    //
    ConsumeTemporaryRegForOperand(node, node->Base() DEBUGARG("indirection address"));

    if (node->OperIs(GT_STOREIND) && node->TypeIs(TYP_SIMD12))
    {
        // The SIMD12 store stashes the v128 value so it can re-push it for the trailing lane store.
        regNumber internalReg = RequestInternalRegister(node, TYP_SIMD16);
        regNumber releasedReg = ReleaseTemporaryRegister(WasmRegToType(internalReg));
        assert(releasedReg == internalReg);
    }
}

//------------------------------------------------------------------------
// CollectReferencesForBlockStore: Collect virtual register references for a block store.
//
// Arguments:
//    node - The GT_STORE_BLK node
//
void WasmRegAlloc::CollectReferencesForBlockStore(GenTreeBlk* node)
{
    GenTree* src = node->Data();
    if (src->OperIs(GT_IND))
    {
        src = src->gtGetOp1();
    }

    ConsumeTemporaryRegForOperand(node, src DEBUGARG("block store source"));
    ConsumeTemporaryRegForOperand(node, node->Addr() DEBUGARG("block store destination"));
}

//------------------------------------------------------------------------
// CollectReferencesForLclVar: Collect virtual register references for a LCL_VAR.
//
// Rewrites SP references into PHYS_REGs.
//
// Arguments:
//    lclVar - The LCL_VAR node
//
void WasmRegAlloc::CollectReferencesForLclVar(GenTreeLclVar* lclVar)
{
    if (lclVar->GetLclNum() == m_compiler->lvaWasmSpArg)
    {
        lclVar->ChangeOper(GT_PHYSREG);
        lclVar->AsPhysReg()->gtSrcReg = m_perFuncletData[m_currentFunclet]->m_spReg;
        CollectReference(lclVar);
    }
}

// ------------------------------------------------------------------------
// CollectReferencesForHardwareIntrinsic: Collect virtual register references for a hardware intrinsic.
//
// Arguments:
//    node - The GT_HWINTRINSIC node
//
// Notes:
//   There are only 3 cases where we need to consume temporary registers for a hardware intrinsic:
//   1) A swizzle with a contained mask (source operand multiply used)
//   2) A hardware intrinsic with a non-constant immediate operand that requires a jump table fallback (all operands
//   multiply used)
//   3) A memory load/store hardware intrinsic that requires a null check of the address (address
//   multiply used for null check)
void WasmRegAlloc::CollectReferencesForHardwareIntrinsic(GenTreeHWIntrinsic* node)
{
    // A constant, in-range mask Swizzle is lowered to an immediate i8x16.shuffle, which reuses the
    // source operand as both shuffle inputs. Lowering marked the source multiply-used (and contained
    // the mask), so release its temporary register here.
    if ((node->GetHWIntrinsicId() == NI_PackedSimd_Swizzle) && node->Op(2)->isContained())
    {
        ConsumeTemporaryRegForOperand(node, node->Op(1) DEBUGARG("i8x16.shuffle source reuse"));
        return;
    }

    bool needsJumpTableFallback = false;
    if (HWIntrinsicInfo::HasImmediateOperand(node->GetHWIntrinsicId()))
    {
        GenTree* immOp = node->GetImmOp();
        // Only intrinsics that have a non-constant immediate need a jump-table fallback, and mark operands
        // MultiplyUsed during Lowering (see Lowering::LowerHWIntrinsic in lowerwasm.cpp).
        if (!immOp->IsCnsIntOrI())
        {
            needsJumpTableFallback = true;
        }
    }

    if (needsJumpTableFallback)
    {
        // All operands are marked multiply used in this case, so we consume a temporary register for each operand
        // in reverse (wasm stack) order.
        int operandCount = static_cast<int>(node->GetOperandCount());
        for (int i = operandCount; i >= 1; i--)
        {
            ConsumeTemporaryRegForOperand(node, node->Op(i) DEBUGARG("hardware intrinsic fallback"));
        }
    }
    else
    {
        // We still need to consume a temporary register due to a null check of the address operand for memory
        // load/store intrinsics.
        GenTree* addr;
        if (node->OperIsMemoryLoad(&addr) || node->OperIsMemoryStore(&addr))
        {
            ConsumeTemporaryRegForOperand(node, addr DEBUGARG("hardware intrinsic memory address null check"));
        }
    }
}

//------------------------------------------------------------------------
// RewriteLocalStackStore: rewrite a stack store to STOREIND(LCL_ADDR, ...),
//   retaining the local definition for a write-through candidate.
//
// This is needed to obey WASM stack ordering constraints: as in IR, the
// address operands comes first and we can't insert that into the middle
// of an already generated instruction stream at codegen time.
//
// Arguments:
//    lclNode - The local store node
//
void WasmRegAlloc::RewriteLocalStackStore(GenTreeLclVarCommon* lclNode)
{
    // At this point, the IR is already stackified, so we just need to find the first node in the dataflow.
    // TODO-WASM-TP: this is nice and simple, but can we do this more efficiently?
    GenTree* value          = lclNode->Data();
    GenTree* insertionPoint = value->gtFirstNodeInOperandOrder();

    var_types storeType = lclNode->TypeGet();
    // We can end up with a block copy operation storing a non-STRUCT into a STRUCT due to type erasure.
    if ((storeType == TYP_STRUCT) && lclNode->OperIsCopyBlkOp())
    {
        LclVarDsc* varDsc     = m_compiler->lvaGetDesc(lclNode->GetLclNum());
        var_types  lclRegType = varDsc->GetRegisterType(lclNode);
        if (lclRegType != TYP_UNDEF)
        {
            storeType = lclRegType;
        }
    }

    bool         isStruct = storeType == TYP_STRUCT;
    uint16_t     offset   = lclNode->GetLclOffs();
    ClassLayout* layout   = isStruct ? lclNode->GetLayout(m_compiler) : nullptr;
    GenTree*     addr;
    GenTree*     storeAfter;
    if (m_compiler->lvaGetDesc(lclNode)->lvWasmGCWriteThru)
    {
        assert(lclNode->OperIs(GT_STORE_LCL_VAR) && varTypeIsGC(storeType));
        // Before:                         After:
        //
        //                                 addr = LCL_ADDR dst
        // ... RHS evaluation ...          ... RHS evaluation ...
        // rhs = ...                       rhs = ...
        // STORE_LCL_VAR dst(rhs)           STORE_LCL_VAR dst(rhs)
        //                                 cached = LCL_VAR dst
        //                                 STOREIND(addr, cached)
        //
        // The address precedes the first RHS node so it sits below the value on the Wasm stack.
        // The retained local definition updates the cache; the final store updates its pinned home.
        // The adjacent local.set/get folds to local.tee.
        addr  = m_compiler->gtNewLclAddrNode(lclNode->GetLclNum(), 0);
        value = m_compiler->gtNewLclVarNode(lclNode->GetLclNum(), storeType);
        CurrentRange().InsertAfter(lclNode, value);
        storeAfter = value;
    }
    else
    {
        lclNode->SetOper(GT_LCL_ADDR);
        lclNode->ChangeType(TYP_I_IMPL);
        lclNode->AsLclFld()->SetLclOffs(offset);
        addr       = lclNode;
        storeAfter = lclNode;
    }

    GenTree*     store;
    GenTreeFlags indFlags = GTF_IND_NONFAULTING | GTF_IND_TGT_NOT_HEAP;
    if (isStruct)
    {
        store = m_compiler->gtNewStoreBlkNode(layout, addr, value, indFlags);
    }
    else
    {
        store = m_compiler->gtNewStoreIndNode(storeType, addr, value, indFlags);
    }
    CurrentRange().InsertAfter(storeAfter, store);
    if (addr == lclNode)
    {
        CurrentRange().Remove(lclNode);
    }
    CurrentRange().InsertBefore(insertionPoint, addr);

    LIR::ReadOnlyRange storeRange(store, store);
    m_compiler->GetLowering()->LowerRange(m_currentBlock, storeRange);

    if (store->OperIs(GT_STOREIND) && store->TypeIs(TYP_SIMD12))
    {
        // genStoreIndTypeSimd12 tees the value into a v128 temporary to split the store into an 8-byte and a
        // 4-byte lane store. The main collection walk does not revisit this freshly-introduced node, so request
        // that internal register here. The re-materializable LCL_ADDR address needs no temporary.
        regNumber internalReg = RequestInternalRegister(store, TYP_SIMD16);
        regNumber releasedReg = ReleaseTemporaryRegister(WasmRegToType(internalReg));
        assert(releasedReg == internalReg);
    }

    // FIXME-WASM: Should we be doing this here?
    // CollectReferencesForNode(store);
}

//------------------------------------------------------------------------
// CollectReference: Add 'node' to the candidate reference list.
//
// To be later assigned a physical register.
//
// Arguments:
//    node - The node to collect
//
void WasmRegAlloc::CollectReference(GenTree* node)
{
    PerFuncletData* const data = m_perFuncletData[m_currentFunclet];
    VirtualRegReferences* refs = data->m_virtualRegRefs;

    // We may make multiple collection calls for the same node.
    // We only want to collect it once.
    //
    if (data->m_lastVirtualRegRefsCount > 0)
    {
        assert(refs != nullptr);
        if (node == refs->Nodes[data->m_lastVirtualRegRefsCount - 1])
        {
            return;
        }
    }

    if (refs == nullptr)
    {
        refs                   = new (m_compiler->getAllocator(CMK_LSRA_RefPosition)) VirtualRegReferences();
        data->m_virtualRegRefs = refs;
    }
    else if (data->m_lastVirtualRegRefsCount == ARRAY_SIZE(refs->Nodes))
    {
        refs                            = new (m_compiler->getAllocator(CMK_LSRA_RefPosition)) VirtualRegReferences();
        refs->Prev                      = data->m_virtualRegRefs;
        data->m_virtualRegRefs          = refs;
        data->m_lastVirtualRegRefsCount = 0;
    }

    assert(data->m_lastVirtualRegRefsCount < ARRAY_SIZE(refs->Nodes));
    refs->Nodes[data->m_lastVirtualRegRefsCount++] = node;
}

//------------------------------------------------------------------------
// RequestTemporaryRegisterForMultiplyUsedNode: request a temporary register for a node with multiple uses.
//
// To be later assigned a physical register.
//
// Arguments:
//    node - A node possibly needing a temporary register
//
void WasmRegAlloc::RequestTemporaryRegisterForMultiplyUsedNode(GenTree* node)
{
    if ((node->gtLIRFlags & LIR::Flags::MultiplyUsed) == LIR::Flags::None)
    {
        return;
    }

    assert(node->IsValue());
    if (node->IsUnusedValue())
    {
        // Liveness removed the parent node - no need to do anything.
        node->gtLIRFlags &= ~LIR::Flags::MultiplyUsed;
        return;
    }

    if (node->OperIs(GT_LCL_VAR) && m_compiler->lvaGetDesc(node->AsLclVar())->lvIsRegCandidate())
    {
        // No temporary is needed, but codegen must know this IR use emits multiple reads.
        return;
    }

    // Note how due to the fact we're processing nodes in stack order,
    // we don't need to maintain free/busy sets, only a simple stack.
    regNumber reg = AllocateTemporaryRegister(node->TypeGet());
    assert((node->GetRegNum() == REG_NA) && "Trying to double-assign a temporary register");
    node->SetRegNum(reg);

    CollectReference(node);
}

//------------------------------------------------------------------------
// ConsumeTemporaryRegForOperand: Consume the temporary register for a multiply-used operand.
//
// The contract with codegen is that such operands will have their register
// number set to a valid WASM local, to be "local.tee"d after the node is
// generated.
//
// Arguments:
//    operand - The node to consume the register for
//    reason  - What was the register allocated for
//
void WasmRegAlloc::ConsumeTemporaryRegForOperand(GenTree* consumer, GenTree* operand DEBUGARG(const char* reason))
{
    if ((operand->gtLIRFlags & LIR::Flags::MultiplyUsed) == LIR::Flags::None)
    {
        return;
    }

    if (operand->OperIs(GT_LCL_VAR) && m_compiler->lvaGetDesc(operand->AsLclVar())->lvIsRegCandidate())
    {
        consumer->gtLIRFlags |= LIR::Flags::HasMultiplyUsedLclVar;
        return;
    }

    regNumber reg = ReleaseTemporaryRegister(genActualType(operand));
    assert((reg == operand->GetRegNum()) && "Temporary reg being consumed out of order");

    operand->gtLIRFlags &= ~LIR::Flags::MultiplyUsed;
    JITDUMP("Consumed a temporary reg for [%06u]: %s\n", Compiler::dspTreeID(operand), reason);
}

//------------------------------------------------------------------------
// RequestInternalRegister: request an internal register for a node with specific type.
//
// To be later assigned a physical register.
//
// Arguments:
//    node - node whose codegen will need an internal register
//    type - type of the internal register
//
// Returns:
//    reg number of internal register.
//
regNumber WasmRegAlloc::RequestInternalRegister(GenTree* node, var_types type)
{
    JITDUMP("Requesting internal %s register for [%06u]\n", varTypeName(type), Compiler::dspTreeID(node));

    regNumber reg = AllocateTemporaryRegister(type);
    m_codeGen->internalRegisters.Add(node, reg);
    CollectReference(node);
    return reg;
}

//------------------------------------------------------------------------
// BuildInterference: Build the interference graph for all funclets.
//
// Notes:
//    The interference graph is used by the register allocator to determine which locals
//    cannot share the same underlying Wasm local due to overlapping lifetimes.
//
void WasmRegAlloc::BuildInterference()
{
    // There is no need to build the interference graph
    // if we are not enregistering locals; none will be eligible for reuse.
    if (!willEnregisterLocalVars())
    {
        return;
    }

    VARSET_TP candidateSet = GetCandidateSet(m_compiler);
    for (FuncInfoDsc* const funcInfo : m_compiler->Funcs())
    {
        m_currentFunclet                  = funcInfo->GetFuncletIdx(m_compiler);
        PerFuncletData* const funcletData = m_perFuncletData[m_currentFunclet];
        funcletData->m_candidateSet       = candidateSet;
        BuildFuncInterference(funcInfo, funcletData);
    }

#ifdef DEBUG
    if (m_compiler->verbose)
    {
        DumpInterferenceGraph();
    }
#endif // DEBUG
}

#ifdef DEBUG
//------------------------------------------------------------------------
// DumpInterferenceGraph: Print each funclet's interference graph as
//   per-local adjacency lists.
//
// Notes:
//   Only locals with at least one edge are listed. The edge count is the
//   number of unique (undirected) edges, assuming the graph is symmetric.
//
void WasmRegAlloc::DumpInterferenceGraph()
{
    printf("Interference graph:\n");
    printf("-------------------\n");
    for (FuncInfoDsc* const funcInfo : m_compiler->Funcs())
    {
        unsigned const funcIdx = funcInfo->GetFuncletIdx(m_compiler);
        printf("Funclet %u:\n", funcIdx);
        if (!m_perFuncletData[funcIdx]->WillEnregister(m_compiler))
        {
            printf("  <empty>\n");
            continue;
        }

        InterferenceGraph& graph = m_perFuncletData[funcIdx]->m_interferenceGraph;

        unsigned degreeSum = 0;
        for (unsigned i = 0; i < m_compiler->lvaTrackedCount; i++)
        {
            VARSET_TP row = graph.Row(i);
            if (row != nullptr)
            {
                unsigned const degree = VarSetOps::Count(m_compiler, row);
                degreeSum += degree;
                printf("  V%02u (deg %u):", m_compiler->lvaTrackedIndexToLclNum(i), degree);

                VarSetOps::Iter iter(m_compiler, row);
                unsigned        j;
                while (iter.NextElem(&j))
                {
                    printf(" V%02u", m_compiler->lvaTrackedIndexToLclNum(j));
                }
                printf("\n");
            }
        }

        printf("  %u edges\n", degreeSum / 2);
    }
}
#endif // DEBUG

bool WasmRegAlloc::isReuseCandidate(LclVarDsc* varDsc)
{
    return varDsc->lvIsRegCandidate() && m_compiler->lvaGetLclNum(varDsc) != m_compiler->lvaWasmSpArg;
}

//---------------------------------------
// GetCandidateSet: Return the set of locals that are candidates for register reuse.
//
// Arguments:
//   comp - The compiler instance containing the tracked locals.
//
// Returns:
//   A VARSET_TP representing the set of locals that are candidates for register reuse.
VARSET_TP WasmRegAlloc::GetCandidateSet(Compiler* comp)
{
    VARSET_TP candidateSet = VarSetOps::MakeEmpty(comp);
    for (unsigned i = 0; i < comp->lvaTrackedCount; i++)
    {
        LclVarDsc* varDsc = comp->lvaGetDescByTrackedIndex(i);
        if (isReuseCandidate(varDsc))
        {
            VarSetOps::AddElemD(comp, candidateSet, i);
        }
    }
    return candidateSet;
}

void dumpEdges(Compiler* comp, LclVarDsc* fromDsc, VARSET_TP curLive)
{
    JITDUMP(" edges: ");
    if (VarSetOps::IsEmpty(comp, curLive))
    {
        JITDUMP("(none)");
        return;
    }

    unsigned        count = VarSetOps::Count(comp, curLive);
    VarSetOps::Iter iter(comp, curLive);
    unsigned        elem;
    while (iter.NextElem(&elem))
    {
        count--;
        JITDUMP("V%02u-V%02u%s", comp->lvaTrackedIndexToLclNum(fromDsc->lvVarIndex),
                comp->lvaTrackedIndexToLclNum(elem), count > 0 ? ", " : "")
    }
}

// ----------------------------------------------------------------------------------------------------------
// BuildParamInterference: Update the per-funclet interference graph with parameter interference information.
//
// The basic rule for param interference is that param locals P need to interfere with non-param locals live on entry (L
// = bb0->bbLiveIn \diff P). So, all of P x L should be marked as interfering in the graph. The reason for this is that
// we rely on Wasm's zero-init semantics, where new in-body local declarations are automatically zero-initialized.
// Non-param locals which are live into the first basic block could have a zero value which is observable, so they need
// fresh locals to be safe. They can't share a physical home with a parameter local which could hold the initial value
// passed in that local's ABI slot.
void WasmRegAlloc::BuildParamInterference(FuncInfoDsc* funcInfo, PerFuncletData* funcletData)
{
    // Non-root Funclets do not have their own param locals.
    // They do have physical register params (sp, fp, ?exnobj) which shouldn't be clobbered,
    // but these cases are handled separately.
    if (funcInfo->funKind != FuncKind::FUNC_ROOT)
    {
        return;
    }

    VARSET_TP          paramLocals       = VarSetOps::MakeEmpty(m_compiler);
    InterferenceGraph& interferenceGraph = funcletData->m_interferenceGraph;

    for (unsigned lclNum = 0; lclNum < m_compiler->lvaTrackedCount; lclNum++)
    {
        LclVarDsc* varDsc = m_compiler->lvaGetDescByTrackedIndex(lclNum);

        if (varDsc->lvIsRegCandidate() && (varDsc->lvIsParam || varDsc->lvIsParamRegTarget))
        {
            VarSetOps::AddElemD(m_compiler, paramLocals, lclNum);
        }
    }

    VARSET_TP nonParamliveOnEntry =
        VarSetOps::Diff(m_compiler, funcInfo->GetStartBlock(m_compiler)->bbLiveIn, paramLocals);

    // Non param locals live on entry need to interfere with all param locals, and vice versa.
    VarSetOps::VisitBits(m_compiler, nonParamliveOnEntry, [&](unsigned lclNum) {
        JITDUMP("Non-param live on entry V%04u and interferes with params\n", lclNum);
        interferenceGraph.UnionRow(lclNum, paramLocals);
        return true;
    });

    VarSetOps::VisitBits(m_compiler, paramLocals, [&](unsigned lclNum) {
        interferenceGraph.UnionRow(lclNum, nonParamliveOnEntry);
        return true;
    });
}

// -----------------------------------------------------------------------------------------------------------
// BuildFuncInterference: Build the interference graph for a specific funclet.
//
// Arguments:
//    funcInfo    - The function information descriptor
//    funcletData - The per-funclet data containing the candidate set and interference graph
//
// Notes:
//    This function first builds parameter interference (see BuildParamInterference) and then iterates over all
//    basic blocks, using Chaitin's criteria to build an interference graph. Two locals interfere if they are
//    live in the same block at the same time.
void WasmRegAlloc::BuildFuncInterference(FuncInfoDsc* funcInfo, PerFuncletData* funcletData)
{
#define DUMPUPDATE(comp, pos, node, tag, varnum, curLive)                                                              \
    JITDUMP("%10u: [%06u] ", (pos), (node)->gtTreeID);                                                                 \
    JITDUMP("%s %s V%04u", GenTree::OpName((node)->gtOper), tag, varnum);                                              \
    JITDUMP(" live=");                                                                                                 \
    JITDUMPEXEC(dumpConvertedVarSet((comp), (curLive)));

    if (!funcletData->WillEnregister(m_compiler))
    {
        JITDUMP("No candidates in funclet, skipping interference graph build\n");
        return;
    }

    // First, build parameter interference.
    BuildParamInterference(funcInfo, funcletData);

    auto visitOperandAndContainedNodes = [](GenTree* operand, auto&& visitOperandAndContainedNodes,
                                            auto&& visit) -> void {
        if (operand->isContained())
        {
            for (GenTree* child : operand->Operands())
            {
                visitOperandAndContainedNodes(child, visitOperandAndContainedNodes, visit);
            }
        }
        else
        {
            visit(operand);
        }
    };

    VARSET_TP curLive = VarSetOps::MakeEmpty(m_compiler);

    for (BasicBlock* const block : funcInfo->Blocks(m_compiler))
    {
        VarSetOps::Assign(m_compiler, curLive, block->bbLiveOut);
        VarSetOps::IntersectionD(m_compiler, curLive, funcletData->m_candidateSet);

        JITDUMP("BB%02u ", block->bbNum);
        JITDUMP("liveOut=");
        JITDUMPEXEC(dumpConvertedVarSet(m_compiler, curLive));
        JITDUMP("\n");

#if DEBUG
        unsigned length = 0;
        for (const auto block : LIR::AsRange(block))
        {
            length++;
        }
        unsigned pos = length;
#endif

        // Iterate block's trees in reverse LIR order; This is using Chaitin's criteria
        // to determine interference
        for (GenTree* tree = block->lastNode(); tree != nullptr; tree = tree->gtPrev)
        {
            if (tree->OperIsLocal())
            {
                GenTreeLclVarCommon* lcl = tree->AsLclVarCommon();
                LclVarDsc*           dsc = m_compiler->lvaGetDesc(lcl->GetLclNum());
                if (isReuseCandidate(dsc))
                {
                    assert(tree->OperIs(GT_LCL_VAR, GT_STORE_LCL_VAR));
                    if (tree->OperIs(GT_LCL_VAR))
                    {
                        // Mark that this local needs a register
                        VarSetOps::AddElemD(m_compiler, funcletData->m_needingReg, dsc->lvVarIndex);

                        // Add a use of this local to the current live set if it is a reuse candidate
                        VarSetOps::AddElemD(m_compiler, curLive, dsc->lvVarIndex);
                        DUMPUPDATE(m_compiler, pos, tree, "Use", lcl->GetLclNum(), curLive);
                        JITDUMP("\n");
                    }
                    else if (tree->OperIs(GT_STORE_LCL_VAR))
                    {
                        // Mark that this local needs a register
                        VarSetOps::AddElemD(m_compiler, funcletData->m_needingReg, dsc->lvVarIndex);

                        // We have a def; Record that this local interferes with all other currently live locals,
                        // then remove it from the current block live set.
                        DUMPUPDATE(m_compiler, pos, tree, "Def", lcl->GetLclNum(), curLive);

                        VarSetOps::RemoveElemD(m_compiler, curLive, dsc->lvVarIndex);

                        // Do a fast bit-level update of the interference graph for this local;
                        funcletData->m_interferenceGraph.UnionRow(dsc->lvVarIndex, curLive);

                        JITDUMPEXEC(dumpEdges(m_compiler, dsc, curLive))
                        JITDUMP("\n");
                    }
                }
            }

            if ((tree->gtLIRFlags & LIR::Flags::HasMultiplyUsedLclVar) != LIR::Flags::None)
            {
                // MultiplyUsed GT_LCL_VAR's must extend the range of the underlying local to the consumer.
                // Find which operand(s) of this tree are multiply used locals and add them to the current live set;
                for (GenTree* op : tree->Operands())
                {
                    visitOperandAndContainedNodes(op, visitOperandAndContainedNodes, [&](GenTree* operand) {
                        if (operand->OperIs(GT_LCL_VAR) &&
                            ((operand->gtLIRFlags & LIR::Flags::MultiplyUsed) != LIR::Flags::None))
                        {
                            GenTreeLclVarCommon* lcl = operand->AsLclVarCommon();
                            LclVarDsc*           dsc = m_compiler->lvaGetDesc(lcl->GetLclNum());

                            if (isReuseCandidate(dsc))
                            {
                                // Mark that this local needs a register
                                VarSetOps::AddElemD(m_compiler, funcletData->m_needingReg, dsc->lvVarIndex);

                                VarSetOps::AddElemD(m_compiler, curLive, dsc->lvVarIndex);
                                DUMPUPDATE(m_compiler, pos, tree, "MultiplyUsed", lcl->GetLclNum(), curLive);
                                JITDUMP("\n");
                            }
                        }
                    });
                }
            }
#if DEBUG
            pos--;
#endif
        }

        JITDUMP("End BB%02u ", block->bbNum);
        JITDUMP("liveIn=");
        JITDUMPEXEC(dumpConvertedVarSet(m_compiler, VarSetOps::Intersection(m_compiler, block->bbLiveIn,
                                                                            funcletData->m_candidateSet)));
        JITDUMP("\n");
    }

    // Mirror for symmetry; if the (i, j) entry is set, ensure the (j, i) row is also set.
    VarSetOps::VisitBits(m_compiler, funcletData->m_needingReg, [&](unsigned i) {
        VARSET_TP row = funcletData->m_interferenceGraph.Row(i);
        if (row != nullptr)
        {
            VarSetOps::Iter iter(m_compiler, row);
            unsigned        j;
            while (iter.NextElem(&j))
            {
                funcletData->m_interferenceGraph.SetInterferes(j, i);
            }
        }

        return true;
    });
}

// -----------------------------------------------------------------------------------------------------------
// ComputeIndexBase: Compute the base index for WASM locals for a given function or funclet.
//
// Arguments:
//    funcInfo   - The function information descriptor
//    spVirtReg  - The virtual register representing the stack pointer
//    fpVirtReg  - The virtual register representing the frame pointer
//
// Return Value:
//    The base index to use for allocating WASM locals for this function or funclet.
//
// Notes:
//    For root funclets, the base index is determined by the highest index of argument registers.
//    For all other funclets, the base index accounts for the SP and FP locals, and an additional local for
//    the exception object in filter funclets.
//    The index base is used to determine the starting index for allocating additional WASM locals beyond the
//    pre-determined parameter locals.
unsigned int WasmRegAlloc::ComputeIndexBase(FuncInfoDsc* funcInfo, regNumber spVirtReg, regNumber fpVirtReg)
{
    unsigned int indexBase = 0;
    switch (funcInfo->funKind)
    {
        case FuncKind::FUNC_ROOT:
        {
            for (unsigned argLclNum = 0; argLclNum < m_compiler->info.compArgsCount; argLclNum++)
            {
                const ABIPassingInformation& abiInfo = m_compiler->lvaGetParameterABIInfo(argLclNum);
                for (const ABIPassingSegment& segment : abiInfo.Segments())
                {
                    if (segment.IsPassedInRegister())
                    {
                        WasmValueType argType;
                        regNumber     argReg   = segment.GetRegister();
                        unsigned      argIndex = UnpackWasmReg(argReg, &argType);
                        indexBase              = max(indexBase, argIndex + 1);
                    }
                }
            }
        }
        break;

        case FuncKind::FUNC_HANDLER:
        case FuncKind::FUNC_FILTER:
        {
            assert(spVirtReg != REG_NA && fpVirtReg != REG_NA && spVirtReg != fpVirtReg);
            EHblkDsc* const ehDsc = funcInfo->GetEHDesc(m_compiler);

            // Filter funclets take an additional argument for the exception object. Otherwise,
            // the only args for a funclet should be (SP, FP) = (local 0, local 1)
            indexBase = ehDsc->HasCatchHandler() ? 3 : 2;
        }

        break;

        default:
            unreached();
    }

    return indexBase;
}

// -----------------------------------------------------------------------------------------------------------
// AssignABIRegisters: Assign ABI registers to virtual registers for a given function or funclet.
//
// Arguments:
//    physRegMap      - The physical register bank mapping
//    funcInfo        - The function information descriptor
//    perFuncletData  - The per-funclet data
//    spVirtReg       - The virtual register representing the stack pointer
//    fpVirtReg       - The virtual register representing the frame pointer
//    colorState      - The color state for register allocation
//
// Notes:
//    This function assigns ABI registers to virtual registers based on the funclet kind and ABI information.
//    It may create new in-body locals in the passed in physRegMap if locals passed through parameters cannot reuse
//    their parameter home. In FullOpts, this function will also pre-assign colors to parameter registers, to add
//    constraints for optimized local allocation so that parameters can be safely reused.
void WasmRegAlloc::AssignABIRegisters(PhysicalRegBank* physRegMap,
                                      FuncInfoDsc*     funcInfo,
                                      PerFuncletData*  perFuncletData,
                                      regNumber        spVirtReg,
                                      regNumber        fpVirtReg,
                                      ColorState&      colorState)
{
    const bool inFunclet = funcInfo->funKind != FuncKind::FUNC_ROOT;

    auto canReuseAbiReg = [](regNumber virtReg, regNumber abiReg) {
        return genIsValidReg(virtReg) && (WasmRegToType(virtReg) == WasmRegToType(abiReg));
    };

    auto isABIReg = [&](regNumber virtReg, LclVarDsc* varDsc) {
        if (virtReg == spVirtReg || virtReg == fpVirtReg)
        {
            return true;
        }
        if ((varDsc != nullptr) && varDsc->lvIsRegArg && !varDsc->lvIsStructField)
        {
            return true;
        }
        if ((varDsc != nullptr) && varDsc->lvIsParamRegTarget)
        {
            return true;
        }
        return false;
    };

    auto allocABIReg = [&](regNumber virtReg, LclVarDsc* varDsc) {
        assert(isABIReg(virtReg, varDsc));

        regNumber physReg = REG_NA;
        if (!inFunclet)
        {
            // ABI registers in the main method
            //
            if ((varDsc != nullptr) && varDsc->lvIsRegArg && !varDsc->lvIsStructField)
            {
                unsigned                     lclNum  = m_compiler->lvaGetLclNum(varDsc);
                const ABIPassingInformation& abiInfo = m_compiler->lvaGetParameterABIInfo(lclNum);
                assert(abiInfo.HasExactlyOneRegisterSegment());
                regNumber abiReg = abiInfo.Segment(0).GetRegister();
                if (canReuseAbiReg(virtReg, abiReg))
                {
                    physReg = abiReg;
                    if (varDsc->lvIsRegCandidate() && perFuncletData->WillEnregister(m_compiler))
                    {
                        colorState.ColorParam(WasmRegToType(virtReg), varDsc->lvVarIndex);
                    }
                }
            }
            else if ((varDsc != nullptr) && varDsc->lvIsParamRegTarget)
            {
                unsigned                             lclNum = m_compiler->lvaGetLclNum(varDsc);
                const ParameterRegisterLocalMapping* mapping =
                    m_compiler->FindParameterRegisterLocalMappingByLocal(lclNum, 0);
                assert(mapping != nullptr);
                regNumber abiReg = mapping->RegisterSegment->GetRegister();
                if (canReuseAbiReg(virtReg, abiReg))
                {
                    physReg = abiReg;
                    if (varDsc->lvIsRegCandidate() && perFuncletData->WillEnregister(m_compiler))
                    {
                        colorState.ColorParam(WasmRegToType(virtReg), varDsc->lvVarIndex);
                    }
                }
            }
        }
        else
        {
            // ABI registers in the funclets
            if (virtReg == spVirtReg)
            {
                physReg = MakeWasmReg(0, TypeToWasmValueType(TYP_I_IMPL), /*relative=*/false);
            }
            else if (virtReg == fpVirtReg)
            {
                physReg = MakeWasmReg(1, TypeToWasmValueType(TYP_I_IMPL), /*relative=*/false);
            }
        }

        // If we couldn't reuse the ABI parameter register, allocate
        // a new phys reg now.
        if (physReg == REG_NA)
        {
            physReg = physRegMap[static_cast<unsigned>(WasmRegToType(virtReg))].AllocPhysReg(virtReg,
                                                                                             /*relative=*/true);
        }

        assert(genIsValidReg(physReg));
        if ((varDsc != nullptr) && varDsc->lvIsRegCandidate())
        {
            JITDUMP("Assigning ABI V%02u to register %s\n", m_compiler->lvaTrackedIndexToLclNum(varDsc->lvVarIndex),
                    getRegName(physReg));
            perFuncletData->m_physicalRegAssignments[varDsc->lvVarIndex] = physReg;
            VarSetOps::AddElemD(m_compiler, perFuncletData->m_allocatedRegs, varDsc->lvVarIndex);
        }
        return physReg;
    };

    // Map SP and FP to physical registers.
    //
    if (spVirtReg != REG_NA)
    {
        perFuncletData->m_spReg = allocABIReg(spVirtReg, m_compiler->lvaGetDesc(m_compiler->lvaWasmSpArg));
    }

    if (fpVirtReg != REG_NA)
    {
        perFuncletData->m_fpReg = (spVirtReg == fpVirtReg) ? perFuncletData->m_spReg : allocABIReg(fpVirtReg, nullptr);
    }

    if (funcInfo->funKind == FuncKind::FUNC_ROOT)
    {
        // In the root funclet (main method body),
        // allocate non-FP/SP param and param-reg mapping registers. Funclets
        // don't have their own parameters besides FP, SP, and potentially an exception object.
        for (unsigned lclNum = 0; lclNum < m_compiler->info.compArgsCount; lclNum++)
        {
            if (lclNum == m_compiler->lvaWasmSpArg)
            {
                // SP is already handled separately above, skip it here.
                continue;
            }

            LclVarDsc* varDsc = m_compiler->lvaGetDesc(lclNum);
            if (varDsc->lvIsRegCandidate() && varDsc->lvIsRegArg)
            {
                regNumber reg = allocABIReg(varDsc->GetRegNum(), varDsc);
                assert(genIsValidReg(reg));
            }
        }

        if (m_compiler->m_paramRegLocalMappings != nullptr)
        {
            for (ParameterRegisterLocalMapping& mapping : m_compiler->m_paramRegLocalMappings->BottomUpOrder())
            {
                LclVarDsc* varDsc = m_compiler->lvaGetDesc(mapping.LclNum);
                if (varDsc->lvIsRegCandidate())
                {
                    // Offset should always be 0 on Wasm since promoted fields are not
                    // split across multiple args
                    assert(mapping.Offset == 0);
                    regNumber reg = allocABIReg(varDsc->GetRegNum(), varDsc);
                    assert(genIsValidReg(reg));
                }
            }
        }
    }
}

// -----------------------------------------------------------------------------------------------------------
// AssignRegisters: Assign physical registers to virtual registers for a given funclet.
//
// Arguments:
//    regBankMap       - The physical register bank mapping
//    perFuncletData   - The per-funclet data
//    colorState       - The color state for register allocation
//
// Notes:
//    This function uses a simple greedy algorithm to assign a coloring to the interference graph attached to the
//    perFuncletData. It attempts to greedily use as few colors as possible, declaring new colors if necessary. Each
//    color will be resolved to a physical wasm local: either a new in-body declaration, or a parameter local which can
//    be reused.
//
//    The general algorithm processes candidates in highest to lowest use-count order, so frequently used locals are
//    more likely to get assigned to smaller indices. At each step, we rule out colors that are already assigned to
//    interfering neighbors of the same type (note that locals of different types do not interfere), then attempt to
//    reuse an existing color. If we cannot find a color to reuse, we will create a new one. This step differs
//    significantly from traditional register allocation where the number of colors may be fixed.
void WasmRegAlloc::AssignRegisters(PhysicalRegBank* regBankMap, PerFuncletData* perFuncletData, ColorState& colorState)
{
    if (!perFuncletData->WillEnregister(m_compiler))
    {
        return;
    }

    // Mapping from WasmValueType to the set of locals which have assigned colors
    // for the given WasmValueType.
    VARSET_TP assignedColorMap[(size_t)WasmValueType::Count];
    for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
    {
        assignedColorMap[static_cast<size_t>(type)] = VarSetOps::MakeEmpty(m_compiler);

        // Ensure already assigned colors for ABI locals are marked in the assignedColorMap
        for (unsigned color = 0; color < colorState.Bank(type).ABISegmentEnd; ++color)
        {
            unsigned trackedParamIdx = colorState.GetColorParamIdx(type, static_cast<Color>(color));
            VarSetOps::AddElemD(m_compiler, assignedColorMap[static_cast<size_t>(type)], trackedParamIdx);
            colorState.m_typeAssignments[trackedParamIdx] = type;
        }
    }

    unsigned candidateCountByType[static_cast<size_t>(WasmValueType::Count)] = {};

    // Determine candidates for register assignment
    jitstd::vector<unsigned> candidateOrder(m_compiler->getAllocator(CMK_LSRA));
    VarSetOps::VisitBits(m_compiler, perFuncletData->m_needingReg, [&](unsigned i) {
        // Skip candidates which already have a color or register assigned.
        // We check if the candidate already has a physical register as well,
        // since ABI registers can be pre-assigned register but not marked as coloring targets.
        if (colorState.HasColor(i) || perFuncletData->m_physicalRegAssignments[i] != REG_STK)
        {
            return true;
        }
        LclVarDsc* dsc = m_compiler->lvaGetDescByTrackedIndex(i);
        JITDUMP("Adding Candidate V%02u to list\n", m_compiler->lvaTrackedIndexToLclNum(i));
        candidateOrder.push_back(i);
        candidateCountByType[static_cast<size_t>(WasmRegToType(dsc->GetRegNum()))]++;
        return true;
    });

    // Sort candidates by reference count (descending) and then by tracked index (descending)
    // TODO: Determine ref count vs. weighted ref count preference
    jitstd::sort(candidateOrder.begin(), candidateOrder.end(), [&](unsigned a, unsigned b) {
        unsigned lclARefCnt = m_compiler->lvaGetDescByTrackedIndex(a)->lvRefCnt();
        unsigned lclBRefCnt = m_compiler->lvaGetDescByTrackedIndex(b)->lvRefCnt();
        return (lclARefCnt != lclBRefCnt) ? lclARefCnt > lclBRefCnt : a > b;
    });

    unsigned maxCapacity = 0;
    for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
    {
        maxCapacity = max(maxCapacity, candidateCountByType[static_cast<size_t>(type)] + colorState.Bank(type).Index);
    }
    jitstd::vector<unsigned> forbidden(m_compiler->getAllocator(CMK_LSRA));
    forbidden.resize(maxCapacity, 0);

    BitVec   neighbors    = VarSetOps::MakeEmpty(m_compiler);
    unsigned currentStamp = 1;
    for (unsigned i = 0; i < candidateOrder.size(); ++i)
    {
        JITDUMP("Processing candidate V%02u\n", m_compiler->lvaTrackedIndexToLclNum(candidateOrder[i]));
        assert(perFuncletData->m_physicalRegAssignments[candidateOrder[i]] == REG_STK &&
               !colorState.HasColor(candidateOrder[i]));

        unsigned      candidateIndex = candidateOrder[i];
        LclVarDsc*    varDsc         = m_compiler->lvaGetDescByTrackedIndex(candidateIndex);
        WasmValueType type           = WasmRegToType(varDsc->GetRegNum());

        VARSET_TP interferingRow = perFuncletData->m_interferenceGraph.Row(candidateIndex);
        if (interferingRow != nullptr)
        {
            VarSetOps::Assign(m_compiler, neighbors, assignedColorMap[static_cast<size_t>(type)]);
            VarSetOps::IntersectionD(m_compiler, neighbors, interferingRow);

            // Forbid registers that are already assigned to interfering neighbors of the same value type
            VarSetOps::VisitBits(m_compiler, neighbors, [&](unsigned neighbor) {
                JITDUMP("VISITING: V%02u\n", m_compiler->lvaTrackedIndexToLclNum(neighbor));
                Color         color        = colorState.m_colorAssignments[neighbor];
                WasmValueType neighborType = colorState.m_typeAssignments[neighbor];
                if (color != Color::Invalid && neighborType == type)
                {
                    JITDUMP("Forbidding color %u:%s for candidate V%02u due to neighbor V%02u\n",
                            static_cast<unsigned>(color), WasmValueTypeName(neighborType),
                            m_compiler->lvaTrackedIndexToLclNum(candidateIndex),
                            m_compiler->lvaTrackedIndexToLclNum(neighbor));
                    forbidden[static_cast<unsigned>(color)] = currentStamp;
                }

                return true;
            });
        }

        Color      chosenColor = Color::Invalid;
        ColorBank& colorBank   = colorState.Bank(type);

        for (unsigned color = 0; color < colorBank.Index; ++color)
        {
            assert(color < forbidden.size());
            if (forbidden[color] != currentStamp)
            {
                chosenColor = static_cast<Color>(color);
                break;
            }
        }

        if (chosenColor == Color::Invalid)
        {
            chosenColor = colorBank.NextColor();
        }

        JITDUMP("Assigning color %u:%s -> V%02u\n", static_cast<unsigned>(chosenColor), WasmValueTypeName(type),
                m_compiler->lvaTrackedIndexToLclNum(candidateIndex));
        colorState.m_colorAssignments[candidateIndex] = chosenColor;
        colorState.m_typeAssignments[candidateIndex]  = type;

        // Mark the current candidate as being assigned a color, so we know to
        // check any of its interfering neighbors against its assignment
        VarSetOps::AddElemD(m_compiler, assignedColorMap[static_cast<size_t>(type)], candidateIndex);

        currentStamp++;
    }

    MapColorsToLocals(regBankMap, perFuncletData, colorState, candidateOrder);
    JITDUMP("Finished assigning registers for all candidates\n");
}

// -----------------------------------------------------------------------------------------------------------
// MapColorsToLocals maps the assigned colors from `AssignRegisters` back to physical registers for each type.
//
// Arguments:
//   regBankByType: Array of physical register banks for each type.
//   perFuncletData: Data structure containing per-funclet register allocation information.
//   colorState: Current state of color assignments.
//   candidates: List of candidate local indices to be mapped to physical registers.
//
// Notes:
//   This function will declare new locals for any color which is not already backed by a physical wasm local. In
//   pratice, this means that all colors which do not already correspond to an ABI-related local will get new wasm
//   locals. The newly created locals will have the `relative` bit set, since they still need a precise offset within
//   the wasm local space.
void WasmRegAlloc::MapColorsToLocals(PhysicalRegBank*          regBankByType,
                                     PerFuncletData*           perFuncletData,
                                     ColorState&               colorState,
                                     jitstd::vector<unsigned>& candidates)
{
    jitstd::vector<regNumber>* colorToPhysRegMap[static_cast<unsigned>(WasmValueType::Count)];
    for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
    {
        colorToPhysRegMap[static_cast<size_t>(type)] = new (m_compiler->getAllocator(CMK_LSRA_Interval))
            jitstd::vector<regNumber>(m_compiler->getAllocator(CMK_LSRA_Interval));
        colorToPhysRegMap[static_cast<size_t>(type)]->resize(colorState.Bank(type).Index, REG_NA);
    }

    for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
    {
        PhysicalRegBank&           physRegBank    = regBankByType[static_cast<size_t>(type)];
        ColorBank&                 colorBank      = colorState.Bank(type);
        jitstd::vector<regNumber>& colorToPhysReg = *colorToPhysRegMap[static_cast<size_t>(type)];

        for (unsigned color = 0; color < colorBank.ABISegmentEnd; ++color)
        {
            unsigned trackedParamIdx = colorState.GetColorParamIdx(type, static_cast<Color>(color));
            assert(trackedParamIdx < perFuncletData->m_physicalRegAssignments.size());

            assert(perFuncletData->m_physicalRegAssignments[trackedParamIdx] != REG_STK);
            JITDUMP("Mapping color %u for tracked param index %u (reg = %s)\n", color, trackedParamIdx,
                    getRegName(perFuncletData->m_physicalRegAssignments[trackedParamIdx]));

            regNumber reg         = perFuncletData->m_physicalRegAssignments[trackedParamIdx];
            colorToPhysReg[color] = reg;
        }

        for (unsigned color = colorBank.ABISegmentEnd; color < colorBank.Index; ++color)
        {
            regNumber newReg      = physRegBank.AllocPhysRegByType(type, /*relative*/ true);
            colorToPhysReg[color] = newReg;
            JITDUMP("Mapping color %u -> physical register %s:%s (relative)\n", color, getRegName(newReg),
                    WasmValueTypeName(type));
        }
    }

    for (unsigned i = 0; i < candidates.size(); ++i)
    {
        unsigned   candidateIndex = candidates[i];
        LclVarDsc* dsc            = m_compiler->lvaGetDescByTrackedIndex(candidateIndex);
        if (dsc->lvIsRegCandidate() && perFuncletData->m_physicalRegAssignments[candidateIndex] == REG_STK)
        {
            Color regColor = colorState.m_colorAssignments[candidateIndex];
            assert(regColor != Color::Invalid);

            regNumber virtReg = dsc->GetRegNum();
            assert(genIsValidReg(virtReg));

            jitstd::vector<regNumber>& colorToPhysReg = *colorToPhysRegMap[static_cast<size_t>(WasmRegToType(virtReg))];
            assert(static_cast<unsigned>(regColor) < colorToPhysReg.size());

            regNumber physReg = colorToPhysReg[static_cast<unsigned>(regColor)];
            assert(WasmRegToType(physReg) == WasmRegToType(virtReg));
            perFuncletData->m_physicalRegAssignments[candidateIndex] = physReg;
            VarSetOps::AddElemD(m_compiler, perFuncletData->m_allocatedRegs, candidateIndex);
        }
    }
}

//------------------------------------------------------------------------
// ResolveReferences: Translate virtual registers to physical ones (WASM locals).
//
// And fill-in the references collected earlier.
//
// Notes: This is the original regalloc implementation with a 1-1 mapping between virtual registers and physical wasm
// locals. It doesn't do any local reuse optimizations.
void WasmRegAlloc::ResolveReferences()
{
    // Finish the allocation by allocating temporary registers to virtual registers.
    struct TemporaryRegBank
    {
        regNumber* Regs;
        unsigned   Count;
    };
    TemporaryRegBank temporaryRegMap[static_cast<unsigned>(WasmValueType::Count)];
    for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
    {
        TemporaryRegStack& temporaryRegs          = m_temporaryRegs[static_cast<unsigned>(type)];
        TemporaryRegBank&  allocatedTemporaryRegs = temporaryRegMap[static_cast<unsigned>(type)];
        assert((temporaryRegs.Count == 0) && "Some temporary regs were not consumed/released");

        allocatedTemporaryRegs.Count = temporaryRegs.MaxCount;
        if (allocatedTemporaryRegs.Count == 0)
        {
            continue;
        }

        allocatedTemporaryRegs.Regs = new (m_compiler->getAllocator(CMK_LSRA)) regNumber[allocatedTemporaryRegs.Count];
        for (unsigned i = 0; i < allocatedTemporaryRegs.Count; i++)
        {
            allocatedTemporaryRegs.Regs[i] = AllocateVirtualRegister(type);
        }
    }

    struct PhysicalRegBank
    {
        unsigned DeclaredCount;
        unsigned IndexBase;
        unsigned Index;
    };

    auto canReuseAbiReg = [](regNumber virtReg, regNumber abiReg) {
        return genIsValidReg(virtReg) && (WasmRegToType(virtReg) == WasmRegToType(abiReg));
    };

    // Resolve funclet by funclet, in reverse order, so that we process the main method region last.
    //
    for (FuncInfoDsc* const funcInfo : m_compiler->Funcs().Reverse())
    {
        // Make the funclet index available globally
        //
        m_currentFunclet = funcInfo->GetFuncletIdx(m_compiler);

        PhysicalRegBank virtToPhysRegMap[static_cast<unsigned>(WasmValueType::Count)];
        for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
        {
            VirtualRegStack& virtRegs = m_virtualRegs[static_cast<unsigned>(type)];
            PhysicalRegBank& physRegs = virtToPhysRegMap[static_cast<unsigned>(type)];
            physRegs.DeclaredCount    = virtRegs.Count();
        }

        unsigned              indexBase = 0;
        const bool            inFunclet = funcInfo->funKind != FuncKind::FUNC_ROOT;
        PerFuncletData* const data      = m_perFuncletData[m_currentFunclet];
        regNumber const       spVirtReg = data->m_spReg;
        regNumber const       fpVirtReg = data->m_fpReg;

        switch (funcInfo->funKind)
        {
            case FuncKind::FUNC_ROOT:
            {
                for (unsigned argLclNum = 0; argLclNum < m_compiler->info.compArgsCount; argLclNum++)
                {
                    const ABIPassingInformation& abiInfo = m_compiler->lvaGetParameterABIInfo(argLclNum);
                    for (const ABIPassingSegment& segment : abiInfo.Segments())
                    {
                        if (segment.IsPassedInRegister())
                        {
                            WasmValueType argType;
                            regNumber     argReg   = segment.GetRegister();
                            unsigned      argIndex = UnpackWasmReg(argReg, &argType);
                            indexBase              = max(indexBase, argIndex + 1);

                            LclVarDsc* argVarDsc = m_compiler->lvaGetDesc(argLclNum);
                            if (canReuseAbiReg(argVarDsc->GetRegNum(), argReg) ||
                                (argLclNum == m_compiler->lvaWasmSpArg))
                            {
                                assert(abiInfo.HasExactlyOneRegisterSegment());
                                virtToPhysRegMap[static_cast<unsigned>(argType)].DeclaredCount--;
                            }

                            const ParameterRegisterLocalMapping* mapping =
                                m_compiler->FindParameterRegisterLocalMappingByRegister(argReg);
                            if ((mapping != nullptr) &&
                                canReuseAbiReg(m_compiler->lvaGetDesc(mapping->LclNum)->GetRegNum(), argReg))
                            {
                                virtToPhysRegMap[static_cast<unsigned>(argType)].DeclaredCount--;
                            }
                        }
                    }
                }
            }
            break;

            case FuncKind::FUNC_HANDLER:
            case FuncKind::FUNC_FILTER:
            {
                // TODO-WASM: add ABI information for funclets?
                //
                WasmValueType argType = TypeToWasmValueType(TYP_I_IMPL);

                if (spVirtReg != REG_NA)
                {
                    virtToPhysRegMap[static_cast<unsigned>(argType)].DeclaredCount--;
                }

                if ((fpVirtReg != REG_NA) && (fpVirtReg != spVirtReg))
                {
                    virtToPhysRegMap[static_cast<unsigned>(argType)].DeclaredCount--;
                }

                EHblkDsc* const ehDsc = funcInfo->GetEHDesc(m_compiler);
                indexBase             = ehDsc->HasCatchHandler() ? 3 : 2;
            }

            break;

            default:
                unreached();
        }

        for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
        {
            PhysicalRegBank& physRegs = virtToPhysRegMap[static_cast<unsigned>(type)];
            physRegs.IndexBase        = indexBase;
            physRegs.Index            = indexBase;
            indexBase += physRegs.DeclaredCount;
        }

        // Allocate all our virtual registers to physical ones.
        //
        auto allocPhysReg = [&](regNumber virtReg, LclVarDsc* varDsc) {
            regNumber physReg = REG_NA;

            if (!inFunclet)
            {
                // ABI registers in the main method
                //
                if ((varDsc != nullptr) && varDsc->lvIsRegArg && !varDsc->lvIsStructField)
                {
                    unsigned                     lclNum  = m_compiler->lvaGetLclNum(varDsc);
                    const ABIPassingInformation& abiInfo = m_compiler->lvaGetParameterABIInfo(lclNum);
                    assert(abiInfo.HasExactlyOneRegisterSegment());
                    regNumber abiReg = abiInfo.Segment(0).GetRegister();
                    if (canReuseAbiReg(virtReg, abiReg))
                    {
                        physReg = abiReg;
                    }
                }
                else if ((varDsc != nullptr) && varDsc->lvIsParamRegTarget)
                {
                    unsigned                             lclNum = m_compiler->lvaGetLclNum(varDsc);
                    const ParameterRegisterLocalMapping* mapping =
                        m_compiler->FindParameterRegisterLocalMappingByLocal(lclNum, 0);
                    assert(mapping != nullptr);
                    regNumber abiReg = mapping->RegisterSegment->GetRegister();
                    if (canReuseAbiReg(virtReg, abiReg))
                    {
                        physReg = abiReg;
                    }
                }
            }
            else
            {
                // ABI registers in the funclets
                if (virtReg == spVirtReg)
                {
                    physReg = MakeWasmReg(0, TypeToWasmValueType(TYP_I_IMPL));
                }
                else if (virtReg == fpVirtReg)
                {
                    physReg = MakeWasmReg(1, TypeToWasmValueType(TYP_I_IMPL));
                }
            }

            if (physReg == REG_NA)
            {
                WasmValueType type         = WasmRegToType(virtReg);
                unsigned      physRegIndex = virtToPhysRegMap[static_cast<unsigned>(type)].Index++;
                physReg                    = MakeWasmReg(physRegIndex, type);
            }

            assert(genIsValidReg(physReg));
            if ((varDsc != nullptr) && varDsc->lvIsRegCandidate())
            {
                data->m_physicalRegAssignments[varDsc->lvVarIndex] = physReg;
            }
            return physReg;
        };

        // Map SP and FP to physical registers.
        //
        if (spVirtReg != REG_NA)
        {
            data->m_spReg = allocPhysReg(spVirtReg, m_compiler->lvaGetDesc(m_compiler->lvaWasmSpArg));
        }

        if (fpVirtReg != REG_NA)
        {
            data->m_fpReg = (spVirtReg == fpVirtReg) ? data->m_spReg : allocPhysReg(fpVirtReg, nullptr);
        }

        // Do likewise for the enregistered locals.
        //
        // Note we do not update the LclVarDsc here.
        //
        // We will update the LclVarDsc at the end of this method to be the assignments
        // for the main method.
        //
        // Then when codegen calls back to the allocator via recordVarLocationsAtStartOfBB
        // we will either verify the assignments are correct for the block, or update them
        // using the per-funclet mappings kept in the per-funclet m_physicalRegAssignments.
        //
        for (unsigned varIndex = 0; varIndex < m_compiler->lvaTrackedCount; varIndex++)
        {
            unsigned   lclNum = m_compiler->lvaTrackedIndexToLclNum(varIndex);
            LclVarDsc* varDsc = m_compiler->lvaGetDesc(lclNum);

            if (lclNum == m_compiler->lvaWasmSpArg)
            {
                // Allocation was handled above.
            }
            else if (!varDsc->lvIsRegCandidate())
            {
                continue;
            }
            else
            {
                allocPhysReg(varDsc->GetRegNum(), varDsc);
            }
        }

        for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
        {
            TemporaryRegBank& regs = temporaryRegMap[static_cast<unsigned>(type)];
            for (unsigned i = 0; i < regs.Count; i++)
            {
                regs.Regs[i] = allocPhysReg(regs.Regs[i], nullptr);
            }
        }

        // Now remap all remaining virtual register references.
        unsigned refsCount = data->m_lastVirtualRegRefsCount;
        for (VirtualRegReferences* refs = data->m_virtualRegRefs; refs != nullptr; refs = refs->Prev)
        {
            for (size_t i = 0; i < refsCount; i++)
            {
                GenTree* const node = refs->Nodes[i];

                if (node->OperIs(GT_PHYSREG))
                {
                    assert(node->AsPhysReg()->gtSrcReg == spVirtReg);
                    node->AsPhysReg()->gtSrcReg = data->m_spReg;
                    assert(!genIsValidReg(node->GetRegNum())); // Currently we do not need to multi-use any PHYSREGs.
                    continue;
                }

                // Since we now collect references for nodes with internal registers, we may see
                // cases where the node itself does not have a valid reg.
                //
                regNumber physReg = REG_NA;
                if (node->OperIs(GT_STORE_LCL_VAR))
                {
                    LclVarDsc* const varDsc = m_compiler->lvaGetDesc(node->AsLclVarCommon());
                    physReg                 = data->m_physicalRegAssignments[varDsc->lvVarIndex];
                }
                else if (genIsValidReg(node->GetRegNum()))
                {
                    assert(!node->OperIsLocal() || !m_compiler->lvaGetDesc(node->AsLclVarCommon())->lvIsRegCandidate());
                    WasmValueType type;
                    unsigned      index = UnpackWasmReg(node->GetRegNum(), &type);
                    physReg             = temporaryRegMap[static_cast<unsigned>(type)].Regs[index];
                }

                if (physReg != REG_NA)
                {
                    node->SetRegNum(physReg);
                }

                // If there are internal registers associated with this node, allocate them now.
                //
                InternalRegs* const internalRegs = m_codeGen->internalRegisters.GetAll(node);

                if (internalRegs != nullptr)
                {
                    unsigned count = internalRegs->Count();
                    for (unsigned i = 0; i < count; i++)
                    {
                        WasmValueType type;
                        unsigned      index   = UnpackWasmReg(internalRegs->GetAt(i), &type);
                        regNumber     physReg = temporaryRegMap[static_cast<unsigned>(type)].Regs[index];
                        internalRegs->SetAt(i, physReg);
                    }
                }
            }
            refsCount = ARRAY_SIZE(refs->Nodes);
        }

        // Set up the per-funclet local info Wasm needs
        //
        assert(funcInfo->funWasmLocalDecls == nullptr);

        jitstd::vector<FuncInfoDsc::WasmLocalsDecl>* decls = new (m_compiler->getAllocator(CMK_Codegen))
            jitstd::vector<FuncInfoDsc::WasmLocalsDecl>(m_compiler->getAllocator(CMK_Codegen));
        funcInfo->funWasmLocalDecls = decls;

        for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
        {
            PhysicalRegBank& physRegs = virtToPhysRegMap[static_cast<unsigned>(type)];
            assert(physRegs.Index <= physRegs.IndexBase + physRegs.DeclaredCount);
            if (physRegs.DeclaredCount != 0)
            {
                decls->push_back({type, physRegs.DeclaredCount});
            }
        }

        // Allocate the per-funclet exnref local used to relay caught exceptions
        // from the catch_ref landing to any throw_ref rethrow site in this function.
        //
        if (m_compiler->lvaWasmResumeIP != BAD_VAR_NUM)
        {
            assert(funcInfo->funWasmExnRefLocalIndex == UINT_MAX);
            funcInfo->funWasmExnRefLocalIndex = indexBase;
            decls->push_back({WasmValueType::ExnRef, 1});
        }
    }

    // Set all lcl var assignments to the main method's allocations.
    //
    const jitstd::vector<regNumber>& mainFuncAssignment = m_perFuncletData[ROOT_FUNC_IDX]->m_physicalRegAssignments;
    for (unsigned varIndex = 0; varIndex < m_compiler->lvaTrackedCount; varIndex++)
    {
        LclVarDsc* const varDsc      = m_compiler->lvaGetDescByTrackedIndex(varIndex);
        regNumber const  assignedReg = mainFuncAssignment[varIndex];

        if (genIsValidReg(assignedReg))
        {
            varDsc->SetRegNum(mainFuncAssignment[varIndex]);

            // While register allocations are fixed per-funclet, they are unlikely
            // to agree across all funclets.
            //
            varDsc->lvRegister = !varDsc->lvWasmGCWriteThru && (m_compiler->compFuncCount() == 1);
            varDsc->lvOnFrame  = varDsc->lvWasmGCWriteThru;

            if (varDsc->lvIsParam || varDsc->lvIsParamRegTarget)
            {
                // This is the register codegen will move the local to from its
                // ABI location in main function's prolog.
                //
                varDsc->SetArgInitReg(assignedReg);
            }
        }
    }
}

//----------------------------------------------------------------------------------------------------------------------
// CoalesceAndResolveReferences: Translate virtual registers to physical ones (WASM locals),
// and perform optimized allocation to attempt to coalesce non-interfering virtual registers into the same Wasm locals.
//
// Fill-in the references collected earlier.
//
// Notes:
//   This function has a few main steps:
//     1. Allocate virtual temporary registers for each type.
//     2. For each funclet:
//         a. Allocate temporary registers for the funclet.
//         b. Assign ABI locals their physical wasm locals.
//         c. Assign virtual registers corresponding to JIT locals to wasm locals, attempting to reuse locals where
//         possible (AssignRegisters) d. Resolve remaining virtual register references to physical ones (for example
//         PHYSREG references to the SP)
//     3. Using the main funclet's assignment map, set all JIT locals to their respective homes.
void WasmRegAlloc::CoalesceAndResolveReferences()
{
    // Finish the allocation by allocating temporary registers to virtual registers.
    struct TemporaryRegBank
    {
        regNumber* Regs;
        unsigned   Count;
    };
    TemporaryRegBank temporaryRegMap[static_cast<unsigned>(WasmValueType::Count)];
    for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
    {
        TemporaryRegStack& temporaryRegs          = m_temporaryRegs[static_cast<unsigned>(type)];
        TemporaryRegBank&  allocatedTemporaryRegs = temporaryRegMap[static_cast<unsigned>(type)];
        assert((temporaryRegs.Count == 0) && "Some temporary regs were not consumed/released");

        allocatedTemporaryRegs.Count = temporaryRegs.MaxCount;
        if (allocatedTemporaryRegs.Count == 0)
        {
            continue;
        }

        allocatedTemporaryRegs.Regs = new (m_compiler->getAllocator(CMK_LSRA)) regNumber[allocatedTemporaryRegs.Count];
        for (unsigned i = 0; i < allocatedTemporaryRegs.Count; i++)
        {
            allocatedTemporaryRegs.Regs[i] = AllocateVirtualRegister(type);
        }
    }

    auto mergeAssignments = [&](int destIdx, int srcIdx) {
        PerFuncletData* srcData  = m_perFuncletData[srcIdx];
        PerFuncletData* destData = m_perFuncletData[destIdx];

        VarSetOps::VisitBits(m_compiler, srcData->m_allocatedRegs, [&](unsigned i) {
            regNumber srcAssigned  = srcData->m_physicalRegAssignments[i];
            regNumber destAssigned = destData->m_physicalRegAssignments[i];
            if (srcAssigned != REG_STK && destAssigned == REG_STK)
            {
                destData->m_physicalRegAssignments[i] = srcAssigned;
            }

            return true;
        });
    };

    // Resolve funclet by funclet, in reverse order, so that we process the main method region last.
    //
    for (FuncInfoDsc* const funcInfo : m_compiler->Funcs().Reverse())
    {
        // Make the funclet index available globally
        //
        m_currentFunclet = funcInfo->GetFuncletIdx(m_compiler);

        PhysicalRegBank physRegMap[static_cast<unsigned>(WasmValueType::Count)]{};

        PerFuncletData* const data      = m_perFuncletData[m_currentFunclet];
        regNumber const       spVirtReg = data->m_spReg;
        regNumber const       fpVirtReg = data->m_fpReg;
        unsigned              indexBase = ComputeIndexBase(funcInfo, spVirtReg, fpVirtReg);
        data->m_indexBase               = indexBase;

        ColorState colorState(m_compiler, indexBase, data->WillEnregister(m_compiler));

        AssignABIRegisters(physRegMap, funcInfo, data, spVirtReg, fpVirtReg, colorState);

        // At this point, physRegMap should reflect the declaration count necessary for any extra locals needed
        // for ABI parameters but nothing else. Each new local index remains relative to the final IndexBase, which is
        // unset at this point. We can't set it until we know how many locals we will actually need. Once we have the
        // final local count, we will resolve the indices to their actual physical register assignments.

        AssignRegisters(physRegMap, data, colorState);

        // Allocate temporary regs to physical regs for each wasm value type
        for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
        {
            TemporaryRegBank& regs = temporaryRegMap[static_cast<unsigned>(type)];
            for (unsigned i = 0; i < regs.Count; i++)
            {
                regs.Regs[i] = physRegMap[static_cast<unsigned>(type)].AllocPhysReg(regs.Regs[i], /*relative=*/true);
            }
        }

        // Now we know how many physical registers are needed.
        // We can adjust the IndexBase for each local group to reflect the actual number of
        // physical registers, and re-write the index-relative local indices to reflect the final physical
        // register indices.
        for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
        {
            PhysicalRegBank& physRegs = physRegMap[static_cast<unsigned>(type)];
            physRegs.IndexBase = indexBase; // iteration 0: pre-computed index base from the number of ABI registers
            physRegs.Index += indexBase;
            indexBase += physRegs.DeclaredCount;
        }

        // Resolve relative physical register assignments to their final physical register indices.
        for (unsigned i = 0; i < data->m_physicalRegAssignments.size(); i++)
        {
            if (genIsRelativeReg(data->m_physicalRegAssignments[i]))
            {
                WasmValueType type                = WasmRegToType(data->m_physicalRegAssignments[i]);
                data->m_physicalRegAssignments[i] = ResolveRegOffset(data->m_physicalRegAssignments[i],
                                                                     physRegMap[static_cast<unsigned>(type)].IndexBase);
            }
        }

        // Resolve SP and FP register relative offsets to their actual physical register indices if they haven't
        // been adjusted already
        if (data->m_spReg != REG_NA && genIsRelativeReg(data->m_spReg))
        {
            data->m_spReg =
                ResolveRegOffset(data->m_spReg, physRegMap[static_cast<unsigned>(WasmValueType::I)].IndexBase);
        }

        if (data->m_fpReg != REG_NA && genIsRelativeReg(data->m_fpReg))
        {
            data->m_fpReg =
                ResolveRegOffset(data->m_fpReg, physRegMap[static_cast<unsigned>(WasmValueType::I)].IndexBase);
        }

        // Resolve temporary register banks relative offsets to their actual physical register indices.
        for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
        {
            TemporaryRegBank& regs     = temporaryRegMap[static_cast<unsigned>(type)];
            PhysicalRegBank&  physRegs = physRegMap[static_cast<unsigned>(type)];
            for (unsigned i = 0; i < regs.Count; i++)
            {
                regs.Regs[i] = ResolveRegOffset(regs.Regs[i], physRegs.IndexBase);
            }
        }

        // Now remap all remaining virtual register references.
        unsigned refsCount = data->m_lastVirtualRegRefsCount;
        for (VirtualRegReferences* refs = data->m_virtualRegRefs; refs != nullptr; refs = refs->Prev)
        {
            for (size_t i = 0; i < refsCount; i++)
            {
                GenTree* const node = refs->Nodes[i];

                if (node->OperIs(GT_PHYSREG))
                {
                    assert(node->AsPhysReg()->gtSrcReg == spVirtReg);
                    node->AsPhysReg()->gtSrcReg = data->m_spReg;
                    assert(!genIsValidReg(node->GetRegNum())); // Currently we do not need to multi-use any PHYSREGs.
                    continue;
                }

                // Since we now collect references for nodes with internal registers, we may see
                // cases where the node itself does not have a valid reg.
                //
                regNumber physReg = REG_NA;
                if (node->OperIs(GT_STORE_LCL_VAR))
                {
                    LclVarDsc* const varDsc = m_compiler->lvaGetDesc(node->AsLclVarCommon());
                    physReg                 = data->m_physicalRegAssignments[varDsc->lvVarIndex];
                }
                else if (genIsValidReg(node->GetRegNum()))
                {
                    assert(!node->OperIsLocal() || !m_compiler->lvaGetDesc(node->AsLclVarCommon())->lvIsRegCandidate());
                    WasmValueType type;
                    unsigned      index = UnpackWasmReg(node->GetRegNum(), &type);
                    physReg             = temporaryRegMap[static_cast<unsigned>(type)].Regs[index];
                }

                if (physReg != REG_NA)
                {
                    assert(!genIsRelativeReg(physReg));
                    node->SetRegNum(physReg);
                }

                // If there are internal registers associated with this node, allocate them now.
                //
                InternalRegs* const internalRegs = m_codeGen->internalRegisters.GetAll(node);

                if (internalRegs != nullptr)
                {
                    unsigned count = internalRegs->Count();
                    for (unsigned i = 0; i < count; i++)
                    {
                        WasmValueType type;
                        unsigned      index   = UnpackWasmReg(internalRegs->GetAt(i), &type);
                        regNumber     physReg = temporaryRegMap[static_cast<unsigned>(type)].Regs[index];
                        internalRegs->SetAt(i, physReg);
                    }
                }
            }
            refsCount = ARRAY_SIZE(refs->Nodes);
        }

        // Set up the per-funclet local info Wasm needs
        //
        assert(funcInfo->funWasmLocalDecls == nullptr);

        jitstd::vector<FuncInfoDsc::WasmLocalsDecl>* decls = new (m_compiler->getAllocator(CMK_Codegen))
            jitstd::vector<FuncInfoDsc::WasmLocalsDecl>(m_compiler->getAllocator(CMK_Codegen));
        funcInfo->funWasmLocalDecls = decls;

        for (WasmValueType type = WasmValueType::First; type < WasmValueType::Count; ++type)
        {
            PhysicalRegBank& physRegs = physRegMap[static_cast<unsigned>(type)];
            assert(physRegs.Index <= physRegs.IndexBase + physRegs.DeclaredCount);
            if (physRegs.DeclaredCount != 0)
            {
                decls->push_back({type, physRegs.DeclaredCount});
            }
        }

        // Allocate the per-funclet exnref local used to relay caught exceptions
        // from the catch_ref landing to any throw_ref rethrow site in this function.
        //
        if (m_compiler->lvaWasmResumeIP != BAD_VAR_NUM)
        {
            assert(funcInfo->funWasmExnRefLocalIndex == UINT_MAX);
            funcInfo->funWasmExnRefLocalIndex = indexBase;
            decls->push_back({WasmValueType::ExnRef, 1});
        }
    }

    // Copy any local -> reg mappings in this funclet to the root funclets if they don't exist there already.
    // This allows us to ensure the root funclet knows about all reg assignments,
    // even for locals which may not ever be used in the root funclet.
    for (unsigned i = 0; i < m_compiler->compFuncCount(); i++)
    {
        if (i != ROOT_FUNC_IDX)
        {
            mergeAssignments(ROOT_FUNC_IDX, i);
        }
    }

    // Set all lcl var assignments to the main method's allocations by updating the LclVarDsc. Then when codegen calls
    // back to the allocator via recordVarLocationsAtStartOfBB we will either verify the assignments are correct for the
    // block, or update them using the per-funclet mappings kept in the per-funclet m_physicalRegAssignments.
    const jitstd::vector<regNumber>& mainFuncAssignment = m_perFuncletData[ROOT_FUNC_IDX]->m_physicalRegAssignments;
    for (unsigned varIndex = 0; varIndex < m_compiler->lvaTrackedCount; varIndex++)
    {
        LclVarDsc* const varDsc      = m_compiler->lvaGetDescByTrackedIndex(varIndex);
        regNumber const  assignedReg = mainFuncAssignment[varIndex];

        JITDUMP("Assigning V%02u to register %s\n", m_compiler->lvaTrackedIndexToLclNum(varIndex),
                getRegName(assignedReg));

        if (genIsValidReg(assignedReg))
        {
            assert(!genIsRelativeReg(assignedReg));
            varDsc->SetRegNum(mainFuncAssignment[varIndex]);

            // While register allocations are fixed per-funclet, they are unlikely
            // to agree across all funclets.
            //
            varDsc->lvRegister = !varDsc->lvWasmGCWriteThru && (m_compiler->compFuncCount() == 1);
            varDsc->lvOnFrame  = varDsc->lvWasmGCWriteThru;

            if (varDsc->lvIsParam || varDsc->lvIsParamRegTarget)
            {
                // This is the register codegen will move the local to from its
                // ABI location in main function's prolog.
                //
                varDsc->SetArgInitReg(assignedReg);
            }
        }
    }
}

//------------------------------------------------------------------------
// PublishAllocationResults: Publish the results of register allocation.
//
// Initializes various fields denoting allocation outcomes on the codegen object.
//
void WasmRegAlloc::PublishAllocationResults()
{
    bool usesFramePointer = false;

    for (unsigned i = 0; i < m_compiler->compFuncCount(); i++)
    {
        PerFuncletData* const data = m_perFuncletData[i];

#ifdef DEBUG
        if (i == ROOT_FUNC_IDX)
        {
            if (data->m_spReg != REG_NA)
            {
                JITDUMP("Allocated function SP into: %s\n", getRegName(data->m_spReg));
            }

            if (data->m_fpReg != REG_NA)
            {
                JITDUMP("Allocated function FP into: %s\n", getRegName(data->m_fpReg));
            }
        }
        else
        {
            JITDUMP("Allocated funclet %u SP into %s\n", i, getRegName(data->m_spReg));
            JITDUMP("Allocated funclet %u FP into %s\n", i, getRegName(data->m_fpReg));
        }
#endif // DEBUG

        if (data->m_spReg != REG_NA)
        {
            m_codeGen->SetStackPointerReg(i, data->m_spReg);
        }

        if (data->m_fpReg != REG_NA)
        {
            m_codeGen->SetFramePointerReg(i, data->m_fpReg);
            usesFramePointer = true;
        }
    }

    m_codeGen->setFramePointerUsed(usesFramePointer);

    m_compiler->raMarkStkVars();
    m_compiler->compRegAllocDone = true;
}
