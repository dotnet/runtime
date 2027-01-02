// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#include "interpreter.h"
#include "stackmap.h"

#include <algorithm>

namespace
{
struct CopyPropValue
{
    InterpBasicBlock *pBB;
    InterpInst *pDef;
    InterpInst *pSourceDef;
    int32_t source;
};

bool CanPropagateCopy(const InterpVar& var)
{
    // Call arguments need distinct slots in the call's contiguous argument area.
    return !var.addressExposed && !var.usedAsCallArg && !var.pinned;
}
}

void InterpCompiler::MarkVarLiveCB(int32_t *pVar, void *pData)
{
    static_cast<bool*>(pData)[*pVar] = true;
}

void InterpCompiler::CopyProp()
{
    // Suspension metadata contains implicit variable uses and definitions.
    if (m_varsSize == 0 || m_asyncSuspendDataItems.GetSize() != 0)
        return;

    CopyPropValue *pValues = getAllocator(IMK_CopyProp).allocateZeroed<CopyPropValue>(m_varsSize);
    bool *pLive = getAllocator(IMK_CopyProp).allocateZeroed<bool>(m_varsSize);

    for (InterpBasicBlock *pBB = m_pEntryBB; pBB != nullptr; pBB = pBB->pNextBB)
    {
        INTERP_DUMP("\nCopy propagation for BB%d:\n", pBB->index);

        for (InterpInst *pIns = pBB->pFirstIns; pIns != nullptr; pIns = pIns->pNext)
        {
            int32_t opcode = pIns->opcode;
            if (opcode == INTOP_NOP)
                continue;

            INTERP_DUMP_INS(pIns);

            for (int i = 0; i < g_interpOpSVars[opcode]; i++)
            {
                int32_t var = pIns->sVars[i];
                if (var == CALL_ARGS_SVAR)
                    continue;

                const CopyPropValue &value = pValues[var];
                // The copy must be local to this block; the source only needs to be unchanged since the copy.
                if (value.pBB == pBB && value.source != -1 && pValues[value.source].pDef == value.pSourceDef)
                {
                    INTERP_DUMP("cprop source %d -> %d:\n", var, value.source);
                    pIns->sVars[i] = value.source;
                    INTERP_DUMP_INS_INDENTED(pIns, "    ");
                }
            }

            if (!g_interpOpDVars[opcode])
                continue;

            int32_t dVar = pIns->dVar;
            bool isCopy = opcode == INTOP_MOV_4 || opcode == INTOP_MOV_8 || opcode == INTOP_MOV_VT;
            if (isCopy)
            {
                int32_t sVar = pIns->sVars[0];
                if (dVar == sVar)
                {
                    INTERP_DUMP("remove self-copy:\n");
                    INTERP_DUMP_INS_INDENTED(pIns, "    ");
                    ClearIns(pIns);
                    continue;
                }

                bool compatible = m_pVars[dVar].interpType == m_pVars[sVar].interpType &&
                                  m_pVars[dVar].clsHnd == m_pVars[sVar].clsHnd &&
                                  m_pVars[dVar].size == m_pVars[sVar].size &&
                                  (opcode != INTOP_MOV_VT || pIns->data[0] == m_pVars[dVar].size);
                isCopy = compatible && CanPropagateCopy(m_pVars[dVar]) && CanPropagateCopy(m_pVars[sVar]);
                if (isCopy && m_pVars[dVar].ILGlobal && !m_pVars[sVar].global)
                {
                    InterpInst *pPrev = PrevRealIns(pIns);
                    if (pPrev != nullptr && g_interpOpDVars[pPrev->opcode] && pPrev->dVar == sVar &&
                        pPrev->opcode != INTOP_DEF && !(pPrev->flags & INTERP_INST_FLAG_CALL))
                    {
                        // `tmp = value; local = tmp` becomes `local = value; tmp = local`.
                        // IL vars are treated as globals so can't be removed. Doing this switch
                        // can allow optimizing out the `tmp` var instead.
                        INTERP_DUMP("cprop destination %d -> %d:\n", sVar, dVar);
                        pPrev->dVar = dVar;
                        pValues[dVar] = {pBB, pPrev, nullptr, -1};
                        // Retain a copy for any later uses of the temporary.
                        pIns->dVar = sVar;
                        pIns->sVars[0] = dVar;
                        dVar = sVar;
                        INTERP_DUMP_INS_INDENTED(pPrev, "    ");
                        INTERP_DUMP_INS_INDENTED(pIns, "    ");
                    }
                }
            }

            int32_t source = isCopy ? pIns->sVars[0] : -1;
            InterpInst *pSourceDef = isCopy ? pValues[source].pDef : nullptr;
            pValues[dVar] = {pBB, pIns, pSourceDef, source};
        }

        // Non-global variables occur in only one block, so their live bits need no block reset.
        // Global stores may be observed on successor or exceptional paths and must be retained.
        INTERP_DUMP("Dead moves in BB%d (reverse order):\n", pBB->index);
        for (InterpInst *pIns = pBB->pLastIns; pIns != nullptr; pIns = pIns->pPrev)
        {
            int32_t opcode = pIns->opcode;
            if (g_interpOpDVars[opcode])
            {
                int32_t var = pIns->dVar;
                if (!m_pVars[var].global && !pLive[var] &&
                    opcode >= INTOP_MOV_I4_I1 && opcode <= INTOP_MOV_VT)
                {
                    INTERP_DUMP_INS(pIns);
                    ClearIns(pIns);
                    continue;
                }
                pLive[var] = false;
            }
            ForEachInsSVar(pIns, pLive, &InterpCompiler::MarkVarLiveCB);
        }
    }
}

// Allocates the offset for var at the stack position identified by
// *pPos while bumping the pointer to point to the next stack location
int32_t InterpCompiler::AllocVarOffset(int32_t var, int32_t *pPos)
{
    int32_t size, offset;

    offset = *pPos;
    size = m_pVars[var].size;

    size_t align = INTERP_STACK_SLOT_SIZE;

    if (size > (int32_t)INTERP_STACK_SLOT_SIZE)
    {
        assert(m_pVars[var].interpType == InterpTypeVT);
        align = std::clamp(m_compHnd->getClassAlignmentRequirement(m_pVars[var].clsHnd, false), INTERP_STACK_SLOT_SIZE, INTERP_STACK_ALIGNMENT);
    }
    else
    {
        assert(m_pVars[var].interpType != InterpTypeVT || m_compHnd->getClassAlignmentRequirement(m_pVars[var].clsHnd, false) <= INTERP_STACK_SLOT_SIZE);
    }

    offset = (int32_t)ALIGN_UP_TO(offset, align);

    m_pVars[var].offset = offset;

    *pPos = ALIGN_UP_TO(offset + size, INTERP_STACK_SLOT_SIZE);

    return m_pVars[var].offset;
}

// Global vars are variables that are referenced from multiple basic blocks. We reserve
// a dedicated slot for each such variable.
int32_t InterpCompiler::AllocGlobalVarOffset(int var)
{
    return AllocVarOffset(var, &m_totalVarsStackSize);
}

// For a var that is local to the current bblock that we process, as we iterate
// over instructions we mark the first and last intruction using it.
void InterpCompiler::SetVarLiveRange(int32_t var, InterpInst* ins)
{
    // We don't track liveness yet for global vars
    if (m_pVars[var].global)
        return;
    if (m_pVars[var].liveStart == NULL)
        m_pVars[var].liveStart = ins;
    m_pVars[var].liveEnd = ins;
}

void InterpCompiler::SetVarLiveRangeCB(int32_t *pVar, void *pData)
{
    SetVarLiveRange(*pVar, (InterpInst*)pData);
}

void InterpCompiler::InitializeGlobalVar(int32_t var, int bbIndex)
{
    // Check if already handled
    if (m_pVars[var].global)
        return;

    if (m_pVars[var].bbIndex == -1)
    {
        m_pVars[var].bbIndex = bbIndex;
    }
    else if (m_pVars[var].bbIndex != bbIndex)
    {
        AllocGlobalVarOffset(var);
        m_pVars[var].global = true;
        INTERP_DUMP("alloc global var %d to offset %d of size %d\n", var, m_pVars[var].offset, m_pVars[var].size);
    }
}

void InterpCompiler::InitializeGlobalVarCB(int32_t *pVar, void *pData)
{
    InitializeGlobalVar(*pVar, (int)(size_t)pData);
}

void InterpCompiler::InitializeGlobalVars()
{
    assert(!m_globalVarsInitialized);

    InterpBasicBlock *pBB;
    for (pBB = m_pEntryBB; pBB != NULL; pBB = pBB->pNextBB)
    {
        InterpInst *pIns;

        for (pIns = pBB->pFirstIns; pIns != NULL; pIns = pIns->pNext) {

            int32_t opcode = pIns->opcode;
            if (opcode == INTOP_NOP)
                continue;
            if (opcode == INTOP_LDLOCA)
            {
                int var = pIns->sVars[0];
                assert(m_pVars[var].addressExposed);
                // If global flag is set, it means its offset was already allocated
                if (!m_pVars[var].global)
                {
                    AllocGlobalVarOffset(var);
                    m_pVars[var].global = true;
                    INTERP_DUMP("alloc global var %d to offset %d of size %d for ldloca\n", var, m_pVars[var].offset, m_pVars[var].size);
                }
            }
            if ((pIns->flags & INTERP_INST_FLAG_CALL) && pIns->info.pCallInfo != nullptr)
            {
                int32_t *pArg = pIns->info.pCallInfo->pCallArgs;
                if (pArg != nullptr)
                {
                    for (; *pArg != CALL_ARGS_TERMINATOR; pArg++)
                        m_pVars[*pArg].usedAsCallArg = true;
                }
            }
            ForEachInsVar(pIns, (void*)(size_t)pBB->index, &InterpCompiler::InitializeGlobalVarCB);
        }
    }

    m_totalVarsStackSize = ALIGN_UP_TO(m_totalVarsStackSize, INTERP_STACK_ALIGNMENT);
    m_globalVarsInitialized = true;
}

void InterpCompiler::OptimizeCode()
{
    // Copy propagation needs to distinguish block-local variables from globals whose stores must be retained.
    InitializeGlobalVars();
    CopyProp();
}

// In the final codegen, each call instruction will receive a single offset as an argument. At this
// offset all the call arguments will be located. This offset will point into the param area. Vars
// allocated here have special constraints compared to normal local/global vars.
//
// For each call instruction, this method computes its args offset. The call offset is computed as
// the max offset of all call offsets on which the call depends. Stack ensures that all call offsets
// on which the call depends are calculated before the call in question, by deferring calls from the
// last to the first one.
//
// This method allocates offsets of resolved calls following a constraint where the base offset
// of a call must be greater than the offset of any argument of other active call args. It first
// removes the call from an array of active calls. If a match is found, the call is removed from
// the array by moving the last entry into its place. Otherwise, it is a call without arguments.
//
// If there are active calls, the call in question is pushed onto the stack as a deferred call.
// The call contains a list of other active calls on which it depends. Those calls need to be
// resolved first in order to determine optimal base offset for the call in question. Otherwise,
// if there are no active calls, we resolve the call in question and deferred calls from the stack.
//
// For better understanding, consider a simple example:
//  a <- _
//  b <- _
//  call1 c <- b
//  d <- _
//  call2 _ <- a c d
//
//   When `a` is defined, call2 becomes an active call, since `a` is part of call2 arguments.
//   When `b` is defined, call1 also becomes an active call,
//   When reaching call1, we attempt to resolve it. The problem with this is that call2 is already
// active, and all arguments of call1 should be placed after any arguments of call2 (in this example
// it would be enough for them to be placed after `a`, but for simplicity we place them after all
// arguments, so after `d` offset). Given call1 offset depends on call2 offset, we initialize its
// callDeps (to call2) and add call1 to the set of currently deferred calls. Call1 is no longer an
// an active call at this point.
//   When reaching call2, we see we have no remaining active calls, so we will resolve its offset.
// Once the offset is resolved, we continue to resolve each remaining call from the deferred list.
// Processing call1, we iterate over each call dependency (in our case just call2) and allocate its
// offset accordingly so it doesn't overlap with any call2 args offsets.
void InterpCompiler::EndActiveCall(InterpInst *call)
{
    // Remove call from array
    m_pActiveCalls->RemoveFirstUnordered(call);

    // Push active call that should be resolved onto the stack
    if (m_pActiveCalls->GetSize())
    {
        TSList<InterpInst*> *callDeps = NULL;
        for (int i = 0; i < m_pActiveCalls->GetSize(); i++)
            callDeps = TSList<InterpInst*>::Push(callDeps, m_pActiveCalls->Get(i), getAllocator(IMK_CallDependencies));
        call->info.pCallInfo->callDeps = callDeps;

        m_pDeferredCalls = TSList<InterpInst*>::Push(m_pDeferredCalls, call, getAllocator(IMK_CallDependencies));
    }
    else
    {
        call->info.pCallInfo->callDeps = NULL;
        // If no other active calls, current active call and all deferred calls can be resolved from the stack
        InterpInst *deferredCall = call;
        while (deferredCall) {
            // `base_offset` is a relative offset (to the start of the call args stack) where the args for this
            // call reside. The deps for a call represent the list of active calls at the moment when the call ends.
            // This means that all deps for a call end after the call in question. Given we iterate over the list
            // of deferred calls from the last to the first one to end, all deps of a call are guaranteed to have
            // been processed at this point.
            int32_t baseOffset = 0;
            for (TSList<InterpInst*> *list = deferredCall->info.pCallInfo->callDeps; list; list = list->pNext)
            {
                int32_t endOffset = list->data->info.pCallInfo->callEndOffset;
                if (endOffset > baseOffset)
                    baseOffset = endOffset;
            }
            deferredCall->info.pCallInfo->callOffset = baseOffset;
            // Compute to offset of each call argument
            int32_t *callArgs = deferredCall->info.pCallInfo->pCallArgs;
            if (callArgs && (*callArgs != -1))
            {
                int32_t var = *callArgs;
                while (var != CALL_ARGS_TERMINATOR)
                {
                    AllocVarOffset(var, &baseOffset);
                    callArgs++;
                    var = *callArgs;
                }
            }
            deferredCall->info.pCallInfo->callEndOffset = ALIGN_UP_TO(baseOffset, INTERP_STACK_ALIGNMENT);

            if (m_pDeferredCalls)
            {
                deferredCall = m_pDeferredCalls->data;
                m_pDeferredCalls = TSList<InterpInst*>::Pop(m_pDeferredCalls);
            }
            else
            {
                deferredCall = NULL;
            }
        }
    }
}

// Remove dead vars from the end of the active vars array and update the current offset
// to point immediately after the first found alive var. The space that used to belong
// to the now dead vars will be reused for future defined local vars in the same bblock.
void InterpCompiler::CompactActiveVars(int32_t *pCurrentOffset)
{
    int32_t size = m_pActiveVars->GetSize();
    if (!size)
        return;
    int32_t i = size - 1;
    while (i >= 0)
    {
        int32_t var = m_pActiveVars->Get(i);
        // If var is alive we can't compact anymore
        if (m_pVars[var].alive)
            return;
        *pCurrentOffset = m_pVars[var].offset;
        m_pActiveVars->RemoveAtUnordered(i);
        i--;
    }
}

void InterpCompiler::AllocOffsets()
{
    InterpBasicBlock *pBB;
    m_pActiveVars = new (getAllocator(IMK_AllocOffsets)) TArray<int32_t, MemPoolAllocator>(GetMemPoolAllocator(IMK_AllocOffsets));
    m_pActiveCalls = new (getAllocator(IMK_AllocOffsets)) TArray<InterpInst*, MemPoolAllocator>(GetMemPoolAllocator(IMK_AllocOffsets));
    m_pDeferredCalls = NULL;

    if (!m_globalVarsInitialized)
        InitializeGlobalVars();

    INTERP_DUMP("\nAllocating var offsets\n");

    int finalVarsStackSize = m_totalVarsStackSize,
        globalVarsWithRefsStackTop = m_totalVarsStackSize;

    // We now have the top of stack offset. All local regs are allocated after this offset, with each basic block
    for (pBB = m_pEntryBB; pBB != NULL; pBB = pBB->pNextBB)
    {
        InterpInst *pIns;
        int insIndex = 0;

        INTERP_DUMP("BB%d\n", pBB->index);

        // All data structs should be left empty after a bblock iteration
        assert(m_pActiveVars->GetSize() == 0);
        assert(m_pActiveCalls->GetSize() == 0);
        assert(m_pDeferredCalls == NULL);

        for (pIns = pBB->pFirstIns; pIns != NULL; pIns = pIns->pNext)
        {
            if (pIns->opcode == INTOP_NOP)
                continue;

            if (pIns->flags & INTERP_INST_FLAG_CALL)
            {
                if (pIns->info.pCallInfo && pIns->info.pCallInfo->pCallArgs)
                {
                    int32_t *callArgs = pIns->info.pCallInfo->pCallArgs;
                    int32_t var = *callArgs;

                    while (var != -1)
                    {
                        if (m_pVars[var].global)
                        {
                            // Global vars can't be allocated on the call args stack, since the constraint is that
                            // call args vars die after the call. This isn't necessarily true for global vars.
                            // We need to copy the var into a new tmp var
                            int newVar = CreateVarExplicit(m_pVars[var].interpType, m_pVars[var].clsHnd, m_pVars[var].size);
                            m_pVars[newVar].call = pIns;
                            m_pVars[newVar].callArgs = true;

                            int32_t opcode = InterpGetMovForType(m_pVars[newVar].interpType, false);
                            InterpInst *newInst = InsertInsBB(pBB, pIns->pPrev, opcode);
                            // The InsertInsBB assigns m_currentILOffset to ins->ilOffset, which is incorrect for
                            // instructions injected here. Copy the ilOffset from the call instruction instead.
                            newInst->ilOffset = pIns->ilOffset;

                            newInst->SetDVar(newVar);
                            newInst->SetSVar(var);
                            if (opcode == INTOP_MOV_VT)
                                newInst->data[0] = m_pVars[var].size;
                            // The arg of the call is no longer global
                            *callArgs = newVar;
                            // Also update liveness for this instruction
                            ForEachInsVar(newInst, newInst, &InterpCompiler::SetVarLiveRangeCB);
                            insIndex++;
                        }
                        else
                        {
                            // Flag this var as it has special storage on the call args stack
                            m_pVars[var].call = pIns;
                            m_pVars[var].callArgs = true;
                        }
                        callArgs++;
                        var = *callArgs;
                    }
                }
            }
            // Set liveStart and liveEnd for every referenced local that is not global
            ForEachInsVar(pIns, pIns, &InterpCompiler::SetVarLiveRangeCB);
            insIndex++;
        }
        int32_t currentOffset = m_totalVarsStackSize;

        insIndex = 0;
        for (pIns = pBB->pFirstIns; pIns != NULL; pIns = pIns->pNext) {
            int32_t opcode = pIns->opcode;
            bool isCall = pIns->flags & INTERP_INST_FLAG_CALL;

            if (opcode == INTOP_NOP)
                continue;

#ifdef DEBUG
            if (IsInterpDumpActive())
            {
                printf("\tins_index %d\t", insIndex);
                PrintIns(pIns);
                printf("\n");
            }
#endif

            // Expire source vars. We first mark them as not alive and then compact the array
            for (int i = 0; i < g_interpOpSVars[opcode]; i++)
            {
                int32_t var = pIns->sVars[i];
                if (var == CALL_ARGS_SVAR)
                    continue;
                if (!m_pVars[var].global && m_pVars[var].liveEnd == pIns)
                {
                    // Mark the var as no longer being alive
                    assert(!m_pVars[var].callArgs);
                    m_pVars[var].alive = false;
                }
            }

            // If this instruction defines a var that lives on another call's arg stack, that call
            // becomes active now. This is done before ending the current call so that a call whose
            // result feeds another call's args depends on it, and the two arg areas do not overlap.
            //
            // Otherwise a call's return buffer could be allocated on top of its own arguments, and
            // compiled callees are allowed to use the return buffer as scratch space.
            //
            if (g_interpOpDVars[opcode] && m_pVars[pIns->dVar].callArgs)
            {
                InterpInst *destCall = m_pVars[pIns->dVar].call;
                // Check if already added
                if (!(destCall->flags & INTERP_INST_FLAG_ACTIVE_CALL))
                {
                    m_pActiveCalls->Add(destCall);
                    // Mark a flag on it so we don't have to lookup the array with every argument store.
                    destCall->flags |= INTERP_INST_FLAG_ACTIVE_CALL;
                }
            }

            if (isCall)
                EndActiveCall(pIns);

            CompactActiveVars(&currentOffset);

            // Alloc dreg local starting at the stack_offset
            if (g_interpOpDVars[opcode])
            {
                int32_t var = pIns->dVar;

                if (!m_pVars[var].callArgs && !m_pVars[var].global && m_pVars[var].offset == -1)
                {
                    AllocVarOffset(var, &currentOffset);
                    INTERP_DUMP("alloc var %d to offset %d\n", var, m_pVars[var].offset);

                    if (currentOffset > finalVarsStackSize)
                        finalVarsStackSize = currentOffset;

                    if (m_pVars[var].liveEnd != pIns)
                    {
                        // If dVar is still used in the basic block, add it to the active list
                        m_pActiveVars->Add(var);
                        m_pVars[var].alive = true;
                    }
                    else
                    {
                        // Otherwise dealloc it
                        currentOffset = m_pVars[var].offset;
                    }
                }
            }

#ifdef DEBUG
            if (IsInterpDumpActive())
            {
                printf("active vars:");
                for (int i = 0; i < m_pActiveVars->GetSize(); i++)
                {
                    int32_t var = m_pActiveVars->Get(i);
                    if (m_pVars[var].alive)
                    {
                        printf(" %d (end ", var);
                        PrintIns(m_pVars[var].liveEnd);
                        printf("),");
                    }
                }
                printf("\n");
            }
#endif
            insIndex++;
        }
    }
    finalVarsStackSize = ALIGN_UP_TO(finalVarsStackSize, INTERP_STACK_ALIGNMENT);

    // Iterate over all call args locals, update their final offset (aka add td->total_locals_size to them)
    // then also update td->total_locals_size to account for this space.
    m_paramAreaOffset = finalVarsStackSize;
    for (int32_t i = 0; i < m_varsSize; i++)
    {
        InterpVar *pVar = &m_pVars[i];
        // These are allocated separately at the end of the stack
        if (pVar->callArgs)
        {
            pVar->offset += m_paramAreaOffset;
            int32_t topOffset = pVar->offset + pVar->size;
            if (finalVarsStackSize < topOffset)
                finalVarsStackSize = topOffset;
        }

        // For any global vars that might contain managed pointers we need to maintain a 'global stack top'
        //  which specifies what stack region we need to zero at method entry in order to avoid reporting
        //  garbage pointers to the GC when it does a stackwalk
        // Non-global vars have accurate liveness ranges we report to the GC, so we don't care about them
        if (
            pVar->global && (
                (pVar->interpType == InterpTypeO) ||
                (pVar->interpType == InterpTypeByRef) ||
                (
                    (pVar->interpType == InterpTypeVT) &&
                    (GetInterpreterStackMap(pVar->clsHnd)->m_slotCount > 0)
                )
            )
        )
        {
            int32_t endOfVar = pVar->offset + pVar->size;
            if (endOfVar > globalVarsWithRefsStackTop)
                globalVarsWithRefsStackTop = endOfVar;
        }
    }

    m_globalVarsWithRefsStackTop = globalVarsWithRefsStackTop;
    m_totalVarsStackSize = ALIGN_UP_TO(finalVarsStackSize, INTERP_STACK_ALIGNMENT);

    UpdateLocalIntervalMaps();
}
