// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
#ifdef FEATURE_INTERPRETER_DIRECT_CALLS
#include "interpreter.h"
#endif
#include "gcinfoencoder.h"

#ifndef FEATURE_INTERPRETER_DIRECT_CALLS
#include "interpreter.h"
#endif
#include "stackmap.h"

#include <algorithm>
#include <inttypes.h>

#include <new> // for std::bad_alloc

static const StackType g_stackTypeFromInterpType[] =
{
    StackTypeI4, // I1
    StackTypeI4, // U1
    StackTypeI4, // I2
    StackTypeI4, // U2
    StackTypeI4, // I4
    StackTypeI8, // I8
    StackTypeR4, // R4
    StackTypeR8, // R8
    StackTypeO,  // O
    StackTypeVT, // VT
    StackTypeByRef, // ByRef
};

static const InterpType g_interpTypeFromStackType[] =
{
    InterpTypeI4,       // I4,
    InterpTypeI8,       // I8,
    InterpTypeR4,       // R4,
    InterpTypeR8,       // R8,
    InterpTypeO,        // O,
    InterpTypeVT,       // VT,
    InterpTypeByRef,    // MP,
    InterpTypeI,        // F
    InterpTypeByRef,    // LocalVariableAddress, The result of ldloca or ldarga is a byref per spec, but is also permitted to be treated as a nint in some cases. Keep track of that here.
};

// Used by assertAbort
thread_local COMP_HANDLE t_InterpJitInfoTls = nullptr;

static const char *g_stackTypeString[] = { "I4", "I8", "R4", "R8", "O ", "VT", "MP", "F ", "TP" };

const char* CorInfoHelperToName(CorInfoHelpFunc helper);

#ifdef PERFTRACING_DISABLE_THREADS
bool InterpCompiler::s_samplingProfilerEnabled = false;
#ifdef TARGET_BROWSER
bool InterpCompiler::s_browserProfilerEnabled = false;
#endif
#endif // PERFTRACING_DISABLE_THREADS
bool InterpCompiler::s_interpPgoEnabled = false;

#if MEASURE_MEM_ALLOC
#include <minipal/mutex.h>

// Memory statistics infrastructure
// Uses a minipal_mutex for thread-safe access to aggregate statistics
static minipal_mutex s_interpStatsMutex;
static bool s_interpStatsMutexInitialized = false;

InterpCompiler::InterpAggregateMemStats InterpCompiler::s_aggStats;
InterpCompiler::InterpMemStats InterpCompiler::s_maxStats;
bool InterpCompiler::s_dspMemStats = false;

// Histogram bucket boundaries (in KB)
static unsigned s_memAllocHistBuckets[] = {64, 128, 192, 256, 512, 1024, 4096, 8192, 0};
static unsigned s_memUsedHistBuckets[] = {16, 32, 64, 128, 192, 256, 512, 1024, 4096, 8192, 0};

Histogram InterpCompiler::s_memAllocHist(s_memAllocHistBuckets);
Histogram InterpCompiler::s_memUsedHist(s_memUsedHistBuckets);

void InterpCompiler::initMemStats()
{
    if (!s_interpStatsMutexInitialized)
    {
        minipal_mutex_init(&s_interpStatsMutex);

        // Check config value for displaying stats
        s_dspMemStats = (InterpConfig.DisplayMemStats() != 0);
        s_interpStatsMutexInitialized = true;
    }
}

void InterpCompiler::finishMemStats()
{
    m_arenaAllocator->finishMemStats();
    const auto& stats = m_arenaAllocator->getStats();

    // Record histogram data (in KB, rounded up)
    s_memAllocHist.record((unsigned)((stats.nraTotalSizeAlloc + 1023) / 1024));
    s_memUsedHist.record((unsigned)((stats.nraTotalSizeUsed + 1023) / 1024));

    // Ensure the mutex is initialized before locking.
    // This should always be true since initMemStats() is called during interpreter initialization,
    // but we check here as a safety measure.
    if (!s_interpStatsMutexInitialized)
    {
        return;
    }

    minipal::MutexHolder lock(s_interpStatsMutex);
    s_aggStats.Add(stats);

    if (stats.allocSz > s_maxStats.allocSz)
    {
        s_maxStats = stats;
    }
}

void InterpCompiler::dumpAggregateMemStats(FILE* file)
{
    fprintf(file, "\nInterpreter Memory Statistics:\n");
    fprintf(file, "==============================\n");
    s_aggStats.Print(file);
}

void InterpCompiler::dumpMaxMemStats(FILE* file)
{
    fprintf(file, "\nLargest method allocation:\n");
    s_maxStats.Print(file);
}

void InterpCompiler::dumpMemStatsHistograms(FILE* file)
{
    fprintf(file, "\n");
    fprintf(file, "---------------------------------------------------\n");
    fprintf(file, "Distribution of total memory allocated per method (in KB):\n");
    s_memAllocHist.dump(file);

    fprintf(file, "\n");
    fprintf(file, "---------------------------------------------------\n");
    fprintf(file, "Distribution of total memory used      per method (in KB):\n");
    s_memUsedHist.dump(file);
}
#endif // MEASURE_MEM_ALLOC

void InterpCompiler::dumpMethodMemStats()
{
#if MEASURE_MEM_ALLOC
    finishMemStats();
#endif // MEASURE_MEM_ALLOC

#ifdef DEBUG
    if (IsInterpDumpActive())
    {
#if MEASURE_MEM_ALLOC
        if (InterpConfig.InterpDumpMemStats())
        {
            printf("\nMethod memory stats:\n");
            m_arenaAllocator->getStats().Print(stdout);
        }
        else
        {
            printf("\n(Set DOTNET_InterpDumpMemStats=1 to see per-method memory stats)\n");
        }
#endif // MEASURE_MEM_ALLOC
    }
    else
    {
#if MEASURE_MEM_ALLOC
        if (InterpConfig.DisplayMemStats() > 1)
        {
            printf("Allocations for %s\n", m_methodName.GetUnderlyingArray());
            m_arenaAllocator->getStats().Print(stdout);
        }
#endif // MEASURE_MEM_ALLOC
    }
#endif // DEBUG
}

/*****************************************************************************/
#ifdef DEBUG
thread_local bool t_interpDump;
#endif // DEBUG

bool IsInterpDumpActive()
{
#ifdef DEBUG
    return t_interpDump;
#else // !DEBUG
    return false;
#endif // DEBUG
}

void AssertOpCodeNotImplemented(const uint8_t *ip, size_t offset)
{
#ifdef DEBUG
    fprintf(stderr, "IL_%04x %-10s - opcode not supported yet\n",
                (int32_t)(offset),
                CEEOpName(CEEDecodeOpcode(&ip)));
#endif // DEBUG
    BADCODE("opcode not implemented");
}

void* MemPoolAllocator::Alloc(size_t sz) const
{
    if (sz == 0)
    {
        sz = sizeof(void*); // Arena allocator does not support zero-length allocations, so allocate something of minimum size instead.
    }

    // allocate is non-const; cast away constness of m_allocator to avoid an extra copy per allocation.
    auto* allocator = const_cast<InterpAllocator*>(&m_allocator);
    return allocator->allocate<int8_t>(sz);
}
void MemPoolAllocator::Free(void* ptr) const { /* no-op */ }

void* MallocAllocator::Alloc(size_t sz) const
{
    void* mem = malloc(sz);
    if (mem == nullptr)
        NOMEM();
    return mem;
}
void MallocAllocator::Free(void* ptr) const
{
    free(ptr);
}


size_t GetGenericLookupOffset(const CORINFO_RUNTIME_LOOKUP *pLookup, uint32_t index)
{
    if (pLookup->indirections == CORINFO_USEHELPER)
        return 0;
    else if (index < pLookup->indirections)
        return pLookup->offsets[index];
    else
        return 0;
}

void InterpCompiler::CopyToInterpGenericLookup(InterpGenericLookup* dst, const CORINFO_RUNTIME_LOOKUP *src)
{
    if (src->testForNull || src->indirections == CORINFO_USEHELPER)
    {
        dst->signature = src->signature;
    }
    else
    {
        dst->signature = nullptr;
    }

    if (src->indirections == CORINFO_USEHELPER)
        dst->indirections = InterpGenericLookup_UseHelper;
    else
        dst->indirections = src->indirections;

    assert(CORINFO_MAXINDIRECTIONS == sizeof(dst->offsets)/sizeof(dst->offsets[0]));

    if (GetGenericLookupOffset(src, 0) > UINT16_MAX || GetGenericLookupOffset(src, 1) > UINT16_MAX ||
        GetGenericLookupOffset(src, 2) > UINT16_MAX || GetGenericLookupOffset(src, 3) > UINT16_MAX)
    {
#ifdef DEBUG
        if (IsInterpDumpActive())
        {
            printf("CopyToInterpGenericLookup: Offsets too large for generic lookup, unable to compile\n");
            printf("  Indirections: %d\n", (int)src->indirections);
            printf("  Offsets: %zu %zu %zu %zu\n",
                src->offsets[0], src->offsets[1], src->offsets[2], src->offsets[3]);
        }
#endif // DEBUG
        NO_WAY("CopyToInterpGenericLookup: Offsets too large for generic lookup");
    }

    if (dst->indirections == InterpGenericLookup_UseHelper)
    {
        if (dst->signature == NULL)
        {
            NO_WAY("CopyToInterpGenericLookup: Helper lookup must have a signature");
        }
        dst->sizeOffset = 0;
        dst->offsets[0] = 0;
        dst->offsets[1] = 0;
        dst->offsets[2] = 0;
        dst->offsets[3] = 0;
    }
    else
    {
        dst->sizeOffset = src->sizeOffset;
        dst->offsets[0] = (uint16_t)GetGenericLookupOffset(src, 0);
        dst->offsets[1] = (uint16_t)GetGenericLookupOffset(src, 1);
        dst->offsets[2] = (uint16_t)GetGenericLookupOffset(src, 2);
        dst->offsets[3] = (uint16_t)GetGenericLookupOffset(src, 3);
    }
    assert(!src->indirectFirstOffset);
    assert(!src->indirectSecondOffset);
}

// Temporary allocator for method data during compilation.
// Data allocated here is copied to the final unified allocation during FinalizeMethodData.
void* InterpCompiler::AllocMethodData(size_t numBytes)
{
    return getAllocator(IMK_MethodData).allocate<uint8_t>(numBytes);
}

static int GetDataLen(int opcode)
{
    int length = g_interpOpLen[opcode];
    int numSVars = g_interpOpSVars[opcode];
    int numDVars = g_interpOpDVars[opcode];

    return length - 1 - numSVars - numDVars;
}

InterpInst* InterpCompiler::AddIns(int opcode)
{
    return AddInsExplicit(opcode, GetDataLen(opcode));
}

InterpInst* InterpCompiler::AddInsExplicit(int opcode, int dataLen)
{
    InterpInst *ins = NewIns(opcode, dataLen);
    ins->pPrev = m_pCBB->pLastIns;
    if (m_pCBB->pLastIns)
        m_pCBB->pLastIns->pNext = ins;
    else
        m_pCBB->pFirstIns = ins;
    m_pCBB->pLastIns = ins;
    return ins;
}

InterpInst* InterpCompiler::NewIns(int opcode, int dataLen)
{
    int insSize = sizeof(InterpInst) + sizeof(uint32_t) * dataLen;
    InterpInst *ins = (InterpInst*)getAllocator(IMK_Instruction).allocateZeroed<char>(insSize);
    ins->opcode = opcode;
    ins->ilOffset = m_currentILOffset;
    if (m_isFirstInstForEmptyILStack && !InterpOpIsEmitNop(opcode))
    {
        // This is the first instruction we are emitting for this IL offset and the stack is empty, which
        // implies the IL stack is empty too.
        ins->flags |= INTERP_INST_FLAG_EMPTY_IL_STACK;
        m_isFirstInstForEmptyILStack = false;
    }
    m_pLastNewIns = ins;
    return ins;
}

InterpInst* InterpCompiler::InsertInsBB(InterpBasicBlock *pBB, InterpInst *pPrevIns, int opcode)
{
    InterpInst *ins = NewIns(opcode, GetDataLen(opcode));

    ins->pPrev = pPrevIns;

    if (pPrevIns)
    {
        ins->pNext = pPrevIns->pNext;
        pPrevIns->pNext = ins;
    }
    else
    {
        ins->pNext = pBB->pFirstIns;
        pBB->pFirstIns = ins;
    }

    if (ins->pNext == NULL)
    {
        pBB->pLastIns = ins;
    }
    else
    {
        ins->pNext->pPrev = ins;
    }

    return ins;
}

// Inserts a new instruction after prevIns. prevIns must be in cbb
InterpInst* InterpCompiler::InsertIns(InterpInst *pPrevIns, int opcode)
{
    return InsertInsBB(m_pCBB, pPrevIns, opcode);
}

InterpInst* InterpCompiler::FirstRealIns(InterpBasicBlock *pBB)
{
    InterpInst *ins = pBB->pFirstIns;
    if (!ins || !InsIsNop(ins))
        return ins;
    while (ins && InsIsNop(ins))
        ins = ins->pNext;
    return ins;
}

InterpInst* InterpCompiler::NextRealIns(InterpInst *ins)
{
    ins = ins->pNext;
    while (ins && InsIsNop(ins))
        ins = ins->pNext;
    return ins;
}

InterpInst* InterpCompiler::PrevRealIns(InterpInst *ins)
{
    ins = ins->pPrev;
    while (ins && InsIsNop(ins))
        ins = ins->pPrev;
    return ins;
}

void InterpCompiler::ClearIns(InterpInst *ins)
{
    ins->opcode = INTOP_NOP;
}

bool InterpCompiler::InsIsNop(InterpInst *ins)
{
    return ins->opcode == INTOP_NOP;
}

int32_t InterpCompiler::GetInsLength(InterpInst *ins)
{
    int len = g_interpOpLen[ins->opcode];
    if (len == 0)
    {
        assert(ins->opcode == INTOP_SWITCH);
        len = 3 + ins->data[0];
    }

    return len;
}

void InterpCompiler::ForEachInsSVar(InterpInst *ins, void *pData, void (InterpCompiler::*callback)(int32_t*, void*))
{
    int numSVars = g_interpOpSVars[ins->opcode];
    if (numSVars)
    {
        for (int i = 0; i < numSVars; i++)
        {
            if (ins->sVars [i] == CALL_ARGS_SVAR)
            {
                if (ins->info.pCallInfo && ins->info.pCallInfo->pCallArgs) {
                    int32_t *callArgs = ins->info.pCallInfo->pCallArgs;
                    while (*callArgs != CALL_ARGS_TERMINATOR)
                    {
                        (this->*callback) (callArgs, pData);
                        callArgs++;
                    }
                }
            }
            else
            {
                (this->*callback) (&ins->sVars[i], pData);
            }
        }
    }
}

void InterpCompiler::ForEachInsVar(InterpInst *ins, void *pData, void (InterpCompiler::*callback)(int32_t*, void*))
{
    ForEachInsSVar(ins, pData, callback);

    if (g_interpOpDVars [ins->opcode])
        (this->*callback) (&ins->dVar, pData);
}


InterpBasicBlock* InterpCompiler::AllocBB(int32_t ilOffset)
{
    InterpBasicBlock *bb = new (getAllocator(IMK_BasicBlock)) InterpBasicBlock(m_BBCount, ilOffset);
    m_BBCount++;

    return bb;
}

InterpBasicBlock* InterpCompiler::GetBB(int32_t ilOffset)
{
    InterpBasicBlock *bb = m_ppOffsetToBB [ilOffset];

    if (!bb)
    {
        bb = AllocBB(ilOffset);

        uint32_t stackHeight;
        StackInfo* stack;
        // In some cases while linearly processing the IL, we may discover that we predicted the wrong stack state for a given IL merge point.
        // In those cases, we will restart the compilation, and on the retry we will have the correct stack state information available here.
        if (m_pRetryData->GetOverrideILMergePointStackType(ilOffset, &stackHeight, &stack))
        {
            bb->stackHeight = stackHeight;
            bb->pStackState = new (getAllocator(IMK_StackInfo)) StackInfo[stackHeight];
            memcpy(bb->pStackState, stack, sizeof(StackInfo) * stackHeight);
            for (uint32_t i = 0; i < stackHeight; i++)
            {
                int size = INTERP_STACK_SLOT_SIZE;
                if (bb->pStackState[i].GetStackType() == StackTypeVT)
                {
                    size = m_compHnd->getClassSize(bb->pStackState[i].clsHnd);
                }
                int32_t var = CreateVarExplicit(g_interpTypeFromStackType[bb->pStackState[i].GetStackType()], bb->pStackState[i].clsHnd, size);
                AllocGlobalVarOffset(var);
                m_pVars[var].global = true;

                bb->pStackState[i].var = var;
                INTERP_DUMP("Using StackType %s for stack height %d with var %d\n", g_stackTypeString[bb->pStackState[i].GetStackType()], (int)i, var);
            }
        }

        m_ppOffsetToBB[ilOffset] = bb;
    }

    return bb;
}

// Same implementation as JIT
static inline uint32_t LeadingZeroCount(uint32_t value)
{
    if (value == 0)
    {
        return 32;
    }

#if defined(_MSC_VER)
    unsigned long result;
    ::_BitScanReverse(&result, value);
    return 31 ^ static_cast<uint32_t>(result);
#else
    int32_t result = __builtin_clz(value);
    return static_cast<uint32_t>(result);
#endif
}


int GetBBLinksCapacity(int links)
{
    if (links <= 2)
        return links;
    // Return the next power of 2 bigger or equal to links
    uint32_t leadingZeroes = LeadingZeroCount(links - 1);
    return 1 << (32 - leadingZeroes);
}


void InterpCompiler::LinkBBs(InterpBasicBlock *from, InterpBasicBlock *to)
{
    int i;
    bool found = false;

    for (i = 0; i < from->outCount; i++)
    {
        if (to == from->ppOutBBs[i])
        {
            found = true;
            break;
        }
    }
    if (!found)
    {
        int prevCapacity = GetBBLinksCapacity(from->outCount);
        int newCapacity = GetBBLinksCapacity(from->outCount + 1);
        if (newCapacity > prevCapacity)
        {
            InterpBasicBlock **newa = getAllocator(IMK_BasicBlock).allocateZeroed<InterpBasicBlock*>(newCapacity);
            if (from->outCount != 0)
            {
                memcpy(newa, from->ppOutBBs, from->outCount * sizeof(InterpBasicBlock*));
            }
            from->ppOutBBs = newa;
        }
        from->ppOutBBs [from->outCount] = to;
        from->outCount++;
    }

    found = false;
    for (i = 0; i < to->inCount; i++)
    {
        if (from == to->ppInBBs [i])
        {
            found = true;
            break;
        }
    }

    if (!found) {
        int prevCapacity = GetBBLinksCapacity(to->inCount);
        int newCapacity = GetBBLinksCapacity(to->inCount + 1);
        if (newCapacity > prevCapacity) {
            InterpBasicBlock **newa = getAllocator(IMK_BasicBlock).allocateZeroed<InterpBasicBlock*>(newCapacity);
            if (to->inCount != 0) {
                memcpy(newa, to->ppInBBs, to->inCount * sizeof(InterpBasicBlock*));
            }
            to->ppInBBs = newa;
        }
        to->ppInBBs [to->inCount] = from;
        to->inCount++;
    }
}

// array must contain ref
static void RemoveBBRef(InterpBasicBlock **array, InterpBasicBlock *ref, int len)
{
    int i = 0;
    while (array[i] != ref)
    {
        i++;
    }
    i++;
    while (i < len)
    {
        array[i - 1] = array[i];
        i++;
    }
}

void InterpCompiler::UnlinkBBs(InterpBasicBlock *from, InterpBasicBlock *to)
{
    RemoveBBRef(from->ppOutBBs, to, from->outCount);
    from->outCount--;
    RemoveBBRef(to->ppInBBs, from, to->inCount);
    to->inCount--;
}

// These are moves between vars, operating only on the interpreter stack
int32_t InterpCompiler::InterpGetMovForType(InterpType interpType, bool signExtend)
{
    switch (interpType)
    {
        case InterpTypeI1:
        case InterpTypeU1:
        case InterpTypeI2:
        case InterpTypeU2:
            if (signExtend)
                return INTOP_MOV_I4_I1 + interpType;
            else
                return INTOP_MOV_4;
        case InterpTypeI4:
        case InterpTypeR4:
            return INTOP_MOV_4;
        case InterpTypeI8:
        case InterpTypeR8:
            return INTOP_MOV_8;
        case InterpTypeO:
        case InterpTypeByRef:
            return INTOP_MOV_P;
        case InterpTypeVT:
            return INTOP_MOV_VT;
        default:
            assert(0);
    }
    return -1;
}

// This method needs to be called when the current basic blocks ends and execution can
// continue into pTargetBB. When the stack state of a basic block is initialized, the vars
// associated with the stack state are set. When another bblock will continue execution
// into this bblock, it will first have to emit moves from the vars in its stack state
// to the vars of the target bblock stack state.
void InterpCompiler::EmitBBEndVarMoves(InterpBasicBlock *pTargetBB)
{
    if (pTargetBB->stackHeight <= 0)
        return;

    assert(m_ppOffsetToBB[pTargetBB->ilOffset] == pTargetBB);

    for (int i = 0; i < pTargetBB->stackHeight; i++)
    {
        int32_t sVar = m_pStackBase[i].var;
        int32_t dVar = pTargetBB->pStackState[i].var;
        if (sVar != dVar)
        {
            InterpType interpType = g_interpTypeFromStackType[m_pStackBase[i].GetStackType()];
            InterpType interpDestType = g_interpTypeFromStackType[pTargetBB->pStackState[i].GetStackType()];
            int32_t movOp;
            if (interpType != interpDestType)
            {
                if (interpType == InterpTypeR4 && interpDestType == InterpTypeR8)
                {
                    movOp = INTOP_CONV_R8_R4;
                }
                else if (interpType == InterpTypeR8 && interpDestType == InterpTypeR4)
                {
                    // Data-loss conversion on IL stack merge point. We will need to restart compilation, but for now, emit a conv to continue processing, but update the stack data to reflect the change we need to make.
                    // in the next retry of compilation.
                    movOp = INTOP_CONV_R4_R8;
                    pTargetBB->pStackState[i] = StackInfo(StackTypeR8, nullptr, pTargetBB->pStackState[i].var);
                    m_pRetryData->SetOverrideILMergePointStack(pTargetBB->ilOffset, pTargetBB->stackHeight, pTargetBB->pStackState);
                }
                else if (interpType == InterpTypeI && interpDestType == InterpTypeByRef)
                {
                    movOp = InterpGetMovForType(interpDestType, false);
                }
                else if (interpType == InterpTypeByRef && interpDestType == InterpTypeI)
                {
                    // GC pointer conversion on IL stack merge point. We will need to restart compilation, but for now, emit a mov to continue processing, but update the stack data to reflect the change we need to make.
                    // in the next retry of compilation.
                    movOp = InterpGetMovForType(interpType, false);
                    pTargetBB->pStackState[i] = StackInfo(StackTypeByRef, nullptr, pTargetBB->pStackState[i].var);
                    m_pRetryData->SetOverrideILMergePointStack(pTargetBB->ilOffset, pTargetBB->stackHeight, pTargetBB->pStackState);
                }
#ifdef TARGET_64BIT
                // nint and int32 can be used interchangeably. Add implicit conversions.
                else if (interpType == InterpTypeI4 && ((interpDestType == InterpTypeI8) || (interpDestType == InterpTypeByRef)))
                {
                    movOp = INTOP_CONV_I8_I4;
                }
                else if ((interpType == InterpTypeI8 || interpType == InterpTypeByRef) && interpDestType == InterpTypeI4)
                {
                    // Data-loss conversion on IL stack merge point. We will need to restart compilation, but for now, emit a mov to continue processing, but update the stack data to reflect the change we need to make.
                    // in the next retry of compilation.
                    movOp = INTOP_MOV_8;
                    pTargetBB->pStackState[i] = StackInfo(g_stackTypeFromInterpType[interpType], nullptr, pTargetBB->pStackState[i].var);
                    m_pRetryData->SetOverrideILMergePointStack(pTargetBB->ilOffset, pTargetBB->stackHeight, pTargetBB->pStackState);
                }
#endif // TARGET_64BIT
                else
                {
                    BADCODE("Incompatible types on stack between basic blocks");
                }
            }
            else
            {
                movOp = InterpGetMovForType(interpType, false);
            }

            AddIns(movOp);
            m_pLastNewIns->SetSVar(sVar);
            m_pLastNewIns->SetDVar(dVar);

            if (interpType == InterpTypeVT)
            {
                assert(m_pVars[sVar].size == m_pVars[dVar].size);
                m_pLastNewIns->data[0] = m_pVars[sVar].size;
            }
        }
    }
}

static void MergeStackTypeInfo(StackInfo *pState1, StackInfo *pState2, int len)
{
    // Discard type information if we have type conflicts for stack contents
    for (int i = 0; i < len; i++)
    {
        if (pState1[i].clsHnd != pState2[i].clsHnd)
        {
            pState1[i].clsHnd = NULL;
            pState2[i].clsHnd = NULL;
        }
    }
}

// Initializes stack state at entry to bb, based on the current stack state
void InterpCompiler::InitBBStackState(InterpBasicBlock *pBB)
{
    if (pBB->stackHeight >= 0)
    {
        // Already initialized, update stack information
        MergeStackTypeInfo(m_pStackBase, pBB->pStackState, pBB->stackHeight);
    }
    else
    {
        pBB->stackHeight = (int32_t)(m_pStackPointer - m_pStackBase);
        if (pBB->stackHeight > 0)
        {
            pBB->pStackState = new (getAllocator(IMK_StackInfo)) StackInfo[pBB->stackHeight];
            memcpy(pBB->pStackState, m_pStackBase, pBB->stackHeight * sizeof(StackInfo));
        }
    }
}


int32_t InterpCompiler::CreateVarExplicit(InterpType interpType, CORINFO_CLASS_HANDLE clsHnd, int size)
{
    if (interpType == InterpTypeVT)
    {
        assert(clsHnd != NULL);
    }

    if (m_varsSize == m_varsCapacity) {
        InterpVar* oldVars = m_pVars;
        int32_t oldCapacity = m_varsCapacity;

        m_varsCapacity *= 2;
        if (m_varsCapacity < 16)
            m_varsCapacity = 16;
        
        m_pVars = getAllocator(IMK_Var).allocateZeroed<InterpVar>(m_varsCapacity);
        if (oldVars != NULL)
        {
            memcpy(m_pVars, oldVars, oldCapacity * sizeof(InterpVar));
        }
    }
    InterpVar *var = &m_pVars[m_varsSize];

    new (var) InterpVar(interpType, clsHnd, size);

    m_varsSize++;
    return m_varsSize - 1;
}

void InterpCompiler::EnsureStack(int additional)
{
    int32_t currentSize = (int32_t)(m_pStackPointer - m_pStackBase);

    if ((additional + currentSize) > m_stackCapacity) {
        int32_t oldCapacity = m_stackCapacity;
        StackInfo* oldStackBase = m_pStackBase;

        m_stackCapacity *= 2;
        if (m_stackCapacity < 4)
            m_stackCapacity = 4;
        
        m_pStackBase = new (getAllocator(IMK_StackInfo)) StackInfo[m_stackCapacity];
        if (oldStackBase != NULL)
        {
            memcpy(m_pStackBase, oldStackBase, oldCapacity * sizeof(StackInfo));
        }
        m_pStackPointer = m_pStackBase + currentSize;
    }
}

#define CHECK_STACK(n)         CheckStackHelper(n)
#define INVALID_CODE_RET_VOID  BADCODE("Invalid code detected")

void InterpCompiler::CheckStackHelper(int n)
{
    int32_t currentSize = (int32_t)(m_pStackPointer - m_pStackBase);
    if (currentSize < n)
    {
        BADCODE("Stack underflow");
    }
}

void InterpCompiler::CheckStackExact(int n)
{
    int32_t currentSize = (int32_t)(m_pStackPointer - m_pStackBase);
    if (currentSize < n)
    {
        BADCODE("Stack underflow");
    }
    else if (currentSize > n)
    {
        BADCODE("Stack contains extra data");
    }
}

void InterpCompiler::PushTypeExplicit(StackType stackType, CORINFO_CLASS_HANDLE clsHnd, int size)
{
    EnsureStack(1);
    int32_t var = CreateVarExplicit(g_interpTypeFromStackType[stackType], clsHnd, size);
    new (m_pStackPointer) StackInfo(stackType, clsHnd, var);
    m_pStackPointer++;
}

void InterpCompiler::PushStackType(StackType stackType, CORINFO_CLASS_HANDLE clsHnd)
{
    if (stackType == StackTypeVT)
    {
        assert(clsHnd != NULL);
        int size = m_compHnd->getClassSize(clsHnd);
        PushTypeExplicit(stackType, clsHnd, size);
    }
    else
    {
        // We don't really care about the exact size for non-valuetypes
        PushTypeExplicit(stackType, clsHnd, INTERP_STACK_SLOT_SIZE);
    }
}

void InterpCompiler::PushInterpType(InterpType interpType, CORINFO_CLASS_HANDLE clsHnd)
{
    PushStackType(g_stackTypeFromInterpType[interpType], clsHnd);
}

void InterpCompiler::PushTypeVT(CORINFO_CLASS_HANDLE clsHnd, int size)
{
    PushTypeExplicit(StackTypeVT, clsHnd, size);
}


int32_t InterpCompiler::ComputeCodeSize()
{
    int32_t codeSize = 0;

    for (InterpBasicBlock *bb = m_pEntryBB; bb != NULL; bb = bb->pNextBB)
    {
        for (InterpInst *ins = bb->pFirstIns; ins != NULL; ins = ins->pNext)
        {
            codeSize += GetInsLength(ins);
        }
    }
    return codeSize;
}

int32_t InterpCompiler::GetLiveStartOffset(int32_t var)
{
    if (m_pVars[var].global)
    {
        return 0;
    }
    else
    {
        assert(m_pVars[var].liveStart != NULL);
        // The value of the var is not valid at the start of the instruction that sets it.
        // We don't set it as the start of the next instruction because a live range needs
        // to have start != end, which wouldn't be the case if the var is always dead. Ignoring
        // the live range for such a var could be problematic if this var is the return of a call,
        // with its address being passed directly to the a jit-ed method.
        return m_pVars[var].liveStart->nativeOffset + GetInsLength(m_pVars[var].liveStart) - 1;
    }
}

int32_t InterpCompiler::GetLiveEndOffset(int32_t var)
{
    if (m_pVars[var].global)
    {
        return m_methodCodeSize;
    }
    else
    {
        assert(m_pVars[var].liveEnd != NULL);
        return m_pVars[var].liveEnd->nativeOffset + GetInsLength(m_pVars[var].liveEnd);
    }
}

static uint32_t ConvertOffset(int32_t offset)
{
    // FIXME Once the VM moved the InterpMethod* to code header, we don't need to add a pointer size to the offset
    return offset * sizeof(int32_t) + sizeof(void*);
}

int32_t* InterpCompiler::EmitCodeIns(int32_t *ip, InterpInst *ins, TArray<Reloc*, MemPoolAllocator> *relocs)
{
    ins->nativeOffset = (int32_t)(ip - m_pMethodCode);

    int32_t opcode = ins->opcode;
    int32_t *startIp = ip;

    *ip++ = opcode;


    if (opcode == INTOP_DEBUG_METHOD_ENTER)
    {
        // Save pointer to the operand slot (startIp[1]) so we can patch it
        // with the first seq point's native offset once it's emitted.
        m_pDebugMethodEnterSeqPointSlot = startIp + 1;
    }
    else if ((opcode == INTOP_DEBUG_SEQ_POINT) && (m_pDebugMethodEnterSeqPointSlot != nullptr))
    {
        // Patch the INTOP_DEBUG_METHOD_ENTER with the native offset of the first emitted sequence point,
        // so that the debugger can recognize it as the method entry point.
        *m_pDebugMethodEnterSeqPointSlot = ins->nativeOffset;
        m_pDebugMethodEnterSeqPointSlot = nullptr;
    }

    // Set to true if the instruction was completely reverted.
    bool isReverted = false;

    if (opcode == INTOP_HANDLE_CONTINUATION_SUSPEND)
    {
        InterpAsyncSuspendData* pSuspendData = (InterpAsyncSuspendData*)GetDataItemAtIndex(ins->data[0]);
        // Store as native offset from the start of the method (including the InterpByteCodeStart header)
        // so it matches OffsetMapping.nativeOffset and AsyncSuspensionPoint.DiagnosticNativeOffset.
        pSuspendData->resumeInfo.DiagnosticIP = sizeof(InterpByteCodeStart) + ((size_t)startIp - (size_t)m_pMethodCode);

        // SUSPEND occupies 3 int32_t slots; the matching RESUME starts immediately after.
        size_t resumeOffset = sizeof(InterpByteCodeStart) + ((size_t)(startIp - m_pMethodCode) + 3) * sizeof(int32_t);
        m_suspensionPointIPOffsets.Set(pSuspendData->suspensionPointIndex, (int32_t)resumeOffset);
    }

    if (opcode == INTOP_SWITCH)
    {
        int32_t numLabels = ins->data [0];
        *ip++ = m_pVars[ins->sVars[0]].offset;
        *ip++ = numLabels;
        // Add relocation for each label
        for (int32_t i = 0; i < numLabels; i++)
        {
            Reloc *reloc = new (getAllocator(IMK_Reloc)) Reloc(RelocSwitch, (int32_t)(ip - m_pMethodCode), ins->info.ppTargetBBTable[i], 0);
            relocs->Add(reloc);
            *ip++ = (int32_t)0xdeadbeef;
        }
    }
    else if (InterpOpIsUncondBranch(opcode) || InterpOpIsCondBranch(opcode) || (opcode == INTOP_LEAVE_CATCH) || (opcode == INTOP_CALL_FINALLY))
    {
        int32_t brBaseOffset = (int32_t)(startIp - m_pMethodCode);
        for (int i = 0; i < g_interpOpSVars[opcode]; i++)
            *ip++ = m_pVars[ins->sVars[i]].offset;

        if (ins->info.pTargetBB->nativeOffset >= 0)
        {
            *ip++ = ins->info.pTargetBB->nativeOffset - brBaseOffset;
        }
        else if (opcode == INTOP_BR && ins->info.pTargetBB == m_pCBB->pNextBB && ins->info.pTargetBB->overlappingEHClauseCount == m_pCBB->overlappingEHClauseCount)
        {
            // Ignore branch to the next basic block if it is on the same clause depth. Revert the added INTOP_BR.
            isReverted = true;
            ip--;
        }
        else
        {
            // We don't know yet the IR offset of the target, add a reloc instead
            Reloc *reloc = new (getAllocator(IMK_Reloc)) Reloc(RelocLongBranch, brBaseOffset, ins->info.pTargetBB, g_interpOpSVars[opcode]);
            relocs->Add(reloc);
            *ip++ = (int32_t)0xdeadbeef;
        }
    }
    else if (opcode == INTOP_MOV_SRC_OFF)
    {
        // This opcode reuses the MOV opcodes, which are normally used to copy the
        // contents of one var to the other, in order to copy a containing field
        // of the source var (which is a vt) to another var.
        int32_t fOffset = ins->data[0];
        InterpType fType = (InterpType)ins->data[1];
        int32_t fSize = ins->data[2];
        // Revert opcode emit
        ip--;

        int destOffset = m_pVars[ins->dVar].offset;
        int srcOffset = m_pVars[ins->sVars[0]].offset;
        srcOffset += fOffset;
        if (fSize)
            opcode = INTOP_MOV_VT;
        else
            opcode = InterpGetMovForType(fType, true);
        *ip++ = opcode;
        *ip++ = destOffset;
        *ip++ = srcOffset;
        if (opcode == INTOP_MOV_VT)
            *ip++ = fSize;

        // NOTE: It is important to patch the opcode of the insn so that live end offsets are computed correctly.
        // Otherwise the live end offset will be computed using the size of mov_src_off instead of the actual move,
        //  which will break gc live range computations.
        ins->opcode = opcode;
        ins->data[0] = fSize;
    }
    else if (opcode == INTOP_LDIND_THIS_OFFSET)
    {
        // Revert opcode emit
        ip--;

        opcode = INTOP_LDIND_I;
        *ip++ = opcode;
        *ip++ = m_pVars[ins->dVar].offset;
        *ip++ = m_pVars[ins->sVars[0]].offset;
        *ip++ = m_pVars[0].offset;

        ins->opcode = opcode;
        ins->data[0] = m_pVars[0].offset;
    }
    else if (opcode == INTOP_LDLOCA)
    {
        // This opcode references a var, int sVars[0], but it is not registered as a source for it
        // aka g_interpOpSVars[INTOP_LDLOCA] is 0.
        *ip++ = m_pVars[ins->dVar].offset;
        *ip++ = m_pVars[ins->sVars[0]].offset;
    }
    else
    {
        // Default code emit for an instruction. The opcode was already emitted above.
        // We emit the offset for the instruction destination, then for every single source
        // variable we emit another offset. Finally, we will emit any additional data needed
        // by the instruction.
        if (g_interpOpDVars[opcode])
            *ip++ = m_pVars[ins->dVar].offset;

        if (g_interpOpSVars[opcode])
        {
            for (int i = 0; i < g_interpOpSVars[opcode]; i++)
            {
                if (ins->sVars[i] == CALL_ARGS_SVAR)
                {
                    *ip++ = m_paramAreaOffset + ins->info.pCallInfo->callOffset;
                }
                else
                {
                    *ip++ = m_pVars[ins->sVars[i]].offset;
                }
            }
        }

        int left = GetInsLength(ins) - (int32_t)(ip - startIp);
        // Emit the rest of the data
        for (int i = 0; i < left; i++)
            *ip++ = ins->data[i];
    }

    if ((ins->ilOffset != -1) && !isReverted)
    {
        assert(ins->ilOffset >= 0);
        assert(ins->nativeOffset >= 0);
        uint32_t ilOffset = ins->ilOffset;

        // For synchronized methods, we inject "IL" instructions after the end of the method. We can't report these to the diagnostic infra in any real way, so just don't report them.

        if (ilOffset < (uint32_t)m_ILCodeSizeFromILHeader)
        {
            uint32_t nativeOffset = ConvertOffset(ins->nativeOffset);
            // Only emit mapping entries at IL offsets where the evaluation stack is empty
            if ((ins->flags & INTERP_INST_FLAG_EMPTY_IL_STACK) &&
                ((m_ILToNativeMapSize == 0) || (m_pILToNativeMap[m_ILToNativeMapSize - 1].ilOffset != ilOffset)))
            {
                // This code assumes that instructions for the same IL offset are emitted in a single run without
                // any other IL offsets in between and that they don't repeat again after the run ends.
#ifdef DEBUG
                // Use a side table for fast checking of whether or not we've emitted this IL offset before.
                // Walking the m_pILToNativeMap can be slow for excessively large functions
                if (m_pNativeMapIndexToILOffset == NULL)
                {
                    m_pNativeMapIndexToILOffset = getAllocator(IMK_NativeToILMapping).allocateZeroed<int32_t>(m_ILCodeSize);
                }

                assert(m_pNativeMapIndexToILOffset[ilOffset] == 0);
                m_pNativeMapIndexToILOffset[ilOffset] = m_ILToNativeMapSize;
#endif // DEBUG

                // Since we can have at most one entry per IL offset,
                // this map cannot possibly use more entries than the size of the IL code
                assert(m_ILToNativeMapSize < m_ILCodeSize);

                m_pILToNativeMap[m_ILToNativeMapSize].ilOffset = ilOffset;
                m_pILToNativeMap[m_ILToNativeMapSize].nativeOffset = nativeOffset;
                m_pILToNativeMap[m_ILToNativeMapSize].source = ICorDebugInfo::STACK_EMPTY;
                m_ILToNativeMapSize++;
            }

            if (ins->flags & INTERP_INST_FLAG_DBG_CALL_INSTRUCTION)
            {
                InterpCallReturnInfo info;
                info.ilOffset             = ilOffset;
                info.postCallNativeOffset = ConvertOffset(ins->nativeOffset + GetInsLength(ins));
                info.returnValueVarOffset = m_pVars[ins->dVar].offset;
                m_callReturnInfos.Add(info);
            }
        }
    }

    return ip;
}

void InterpCompiler::PatchRelocations(TArray<Reloc*, MemPoolAllocator> *relocs)
{
    int32_t size = relocs->GetSize();

    for (int32_t i = 0; i < size; i++)
    {
        Reloc *reloc = relocs->Get(i);
        if (reloc->pTargetBB->nativeOffset < 0)
            BADCODE("jump with invalid offset");

        int32_t offset = reloc->pTargetBB->nativeOffset - reloc->offset;
        int32_t *pSlot = NULL;

        if (reloc->type == RelocLongBranch)
            pSlot = m_pMethodCode + reloc->offset + reloc->skip + 1;
        else if (reloc->type == RelocSwitch)
            pSlot = m_pMethodCode + reloc->offset;
        else
            assert(0);

        assert(*pSlot == (int32_t)0xdeadbeef);
        *pSlot = offset;
    }
}

int32_t *InterpCompiler::EmitBBCode(int32_t *ip, InterpBasicBlock *bb, TArray<Reloc*, MemPoolAllocator> *relocs)
{
    m_pCBB = bb;
    m_pCBB->nativeOffset = (int32_t)(ip - m_pMethodCode);

    for (InterpInst *ins = bb->pFirstIns; ins != NULL; ins = ins->pNext)
    {
        if (InterpOpIsEmitNop(ins->opcode))
        {
            ins->nativeOffset = (int32_t)(ip - m_pMethodCode);
            if (m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_DEBUG_CODE))
            {
                // FIXME We should avoid removing these instructions in the first place. I believe
                // this only needs to be handled by emitting INTOP_DEBUG_SEQ_POINT for CEE_POP.
                //
                // Emit a debug sequence point so that eliminated IL instructions
                // still occupy a bytecode slot. This ensures return addresses after
                // calls land within the call's native offset range rather than on
                // the next statement boundary.
                *ip++ = INTOP_DEBUG_SEQ_POINT;
            }
            continue;
        }

        ip = EmitCodeIns(ip, ins, relocs);
    }

    m_pCBB->nativeEndOffset = (int32_t)(ip - m_pMethodCode);

    return ip;
}

void ValidateEmittedSequenceTermination(InterpInst *lastIns)
{
    if (lastIns == NULL)
        return;

    if (InterpOpIsUncondBranch(lastIns->opcode) ||
        InterpOpIsReturn(lastIns->opcode) ||
        (lastIns->opcode == INTOP_THROW) ||
        (lastIns->opcode == INTOP_THROW_PNSE) ||
        (lastIns->opcode == INTOP_CALL_TAIL) ||
        (lastIns->opcode == INTOP_CALLI_TAIL) ||
        (lastIns->opcode == INTOP_CALLVIRT_TAIL) ||
        (lastIns->opcode == INTOP_RETHROW) ||
        (lastIns->opcode == INTOP_LEAVE_FILTER) ||
        (lastIns->opcode == INTOP_LEAVE_CATCH))
    {
        // Valid terminating instruction
        return;
    }

    BADCODE("Emitted code sequence does not end with a terminating instruction");
}

void InterpCompiler::EmitCode()
{
    TArray<Reloc*, MemPoolAllocator> relocs(GetMemPoolAllocator(IMK_Reloc));
    int32_t codeSize = ComputeCodeSize();
    m_pMethodCode = (int32_t*)getAllocator(IMK_InterpCode).allocate<int32_t>(codeSize);

    // This will eventually be freed by the VM, using freeArray.
    // If we fail before handing them to the VM, there is logic in the InterpCompiler destructor to free it.
    m_pILToNativeMap = (ICorDebugInfo::OffsetMapping*)m_compHnd->allocateArray(m_ILCodeSize * sizeof(ICorDebugInfo::OffsetMapping));

    // Pre-size the suspension-point IP-offset table so EmitCodeIns can write entries by index
    // instead of relying on emission order (BB emission can reorder in EH waves).
    if (m_asyncSuspendDataItems.GetSize() > 0)
        m_suspensionPointIPOffsets.GrowBy(m_asyncSuspendDataItems.GetSize());

    // For each BB, compute the number of EH clauses that overlap with it.
    for (unsigned int i = 0; i < getEHcount(m_methodInfo); i++)
    {
        CORINFO_EH_CLAUSE clause;
        getEHinfo(m_methodInfo, i, &clause);
        for (InterpBasicBlock *bb = m_pEntryBB; bb != NULL; bb = bb->pNextBB)
        {
            if (bb->isLeaveChainIsland && clause.HandlerOffset == (uint32_t)bb->ilOffset)
            {
                // Leave chain islands are not part of any EH clause, but their IL offset may be
               continue;
            }

            if (clause.HandlerOffset <= (uint32_t)bb->ilOffset && (clause.HandlerOffset + clause.HandlerLength) > (uint32_t)bb->ilOffset)
            {
                INTERP_DUMP("BB %d with ilOffset %x overlaps EH clause %d (handler)\n", bb->index, bb->ilOffset, i);
                bb->overlappingEHClauseCount++;
            }

            if (clause.Flags == CORINFO_EH_CLAUSE_FILTER && clause.FilterOffset <= (uint32_t)bb->ilOffset && clause.HandlerOffset > (uint32_t)bb->ilOffset)
            {
                INTERP_DUMP("BB %d with ilOffset %x overlaps EH clause %d (filter)\n", bb->index, bb->ilOffset, i);
                bb->overlappingEHClauseCount++;
            }
        }
    }

    // Emit all the code in waves. First emit all blocks that are not inside any EH clauses.
    // Then emit blocks that are inside of a single EH clause, then ones that are inside of
    // two EH clauses, etc.
    // The goal is to move all clauses to the end of the method code recursively so that
    // no handler is inside of a try block.
    int32_t *ip = m_pMethodCode;
    bool emittedBlock;
    int clauseDepth = 0;
    do
    {
        emittedBlock = false;
        InterpInst *lastEmittedIns = NULL;
        for (InterpBasicBlock *bb = m_pEntryBB; bb != NULL; bb = bb->pNextBB)
        {
            if (bb->overlappingEHClauseCount == clauseDepth)
            {
                ip = EmitBBCode(ip, bb, &relocs);
                lastEmittedIns = bb->pLastIns;
                emittedBlock = true;
            }
        }

        ValidateEmittedSequenceTermination(lastEmittedIns);

        clauseDepth++;
    }
    while (emittedBlock);

    m_methodCodeSize = (int32_t)(ip - m_pMethodCode);

    PatchRelocations(&relocs);

    int32_t callReturnCount = m_callReturnInfos.GetSize();
    int32_t totalVarCount = m_numILVars + callReturnCount;
    if (totalVarCount > 0)
    {
        // This will eventually be freed by the VM, using freeArray.
        ICorDebugInfo::NativeVarInfo* eeVars = (ICorDebugInfo::NativeVarInfo*)m_compHnd->allocateArray(totalVarCount * sizeof(ICorDebugInfo::NativeVarInfo));

        int j = 0;
        for (int i = 0; i < m_numILVars; i++)
        {
            assert(m_pVars[i].ILGlobal);
            eeVars[j].startOffset          = ConvertOffset(GetLiveStartOffset(i)); // This is where the variable mapping is start to become valid
            eeVars[j].endOffset            = ConvertOffset(GetLiveEndOffset(i));   // This is where the variable mapping is cease to become valid
            eeVars[j].varNumber            = j;                                    // This is the index of the variable in [arg] + [local]
            eeVars[j].loc.vlType           = ICorDebugInfo::VLT_STK;               // This is a stack slot
            eeVars[j].loc.vlStk.vlsBaseReg = ICorDebugInfo::REGNUM_FP;             // This specifies which register this offset is based off
            eeVars[j].loc.vlStk.vlsOffset  = m_pVars[i].offset;                    // This specifies starting from the offset, how much offset is this from
            j++;
        }

        // Append a CALL_RETURN_ILNUM entry per managed call site so the debugger can read the
        // return value when stepping out of the callee.
        for (int i = 0; i < callReturnCount; i++)
        {
            const InterpCallReturnInfo& callReturn = m_callReturnInfos.Get(i);
            eeVars[j].startOffset             = callReturn.postCallNativeOffset;
            eeVars[j].endOffset               = callReturn.postCallNativeOffset + 1; // implicit, recomputed on decode
            eeVars[j].varNumber               = (uint32_t)ICorDebugInfo::CALL_RETURN_ILNUM;
            eeVars[j].callReturnValueILOffset = callReturn.ilOffset;
            eeVars[j].loc.vlType              = ICorDebugInfo::VLT_STK;
            eeVars[j].loc.vlStk.vlsBaseReg    = ICorDebugInfo::REGNUM_FP;
            eeVars[j].loc.vlStk.vlsOffset     = callReturn.returnValueVarOffset;
            j++;
        }

        m_compHnd->setVars(m_methodInfo->ftn, totalVarCount, eeVars);
    }

    if (m_ILToNativeMapSize == 0 && m_pILToNativeMap != NULL)
    {
        m_compHnd->freeArray(m_pILToNativeMap);
        m_pILToNativeMap = NULL;
    }
    m_compHnd->setBoundaries(m_methodInfo->ftn, m_ILToNativeMapSize, m_pILToNativeMap);
    m_pILToNativeMap = NULL; // Ownership transferred to the VM

    ReportAsyncDebugInfo();
}

void InterpCompiler::ReportAsyncDebugInfo()
{
    int32_t numSuspensionPoints = m_asyncDebugSuspensionPoints.GetSize();
    if (numSuspensionPoints == 0)
        return;

    for (int32_t i = 0; i < numSuspensionPoints; i++)
    {
        m_asyncDebugSuspensionPoints.GetUnderlyingArray()[i].DiagnosticNativeOffset =
            (uint32_t)m_asyncSuspendDataItems.Get(i)->resumeInfo.DiagnosticIP;
    }

    ICorDebugInfo::AsyncInfo asyncInfo;
    asyncInfo.NumSuspensionPoints = (uint32_t)numSuspensionPoints;

    size_t spBytes = (size_t)numSuspensionPoints * sizeof(ICorDebugInfo::AsyncSuspensionPoint);
    ICorDebugInfo::AsyncSuspensionPoint* hostSuspensionPoints =
        (ICorDebugInfo::AsyncSuspensionPoint*)m_compHnd->allocateArray(spBytes);
    memcpy(hostSuspensionPoints, m_asyncDebugSuspensionPoints.GetUnderlyingArray(), spBytes);

    int32_t numVars = m_asyncDebugContinuationVars.GetSize();
    ICorDebugInfo::AsyncContinuationVarInfo* hostVars = NULL;
    if (numVars > 0)
    {
        size_t vBytes = (size_t)numVars * sizeof(ICorDebugInfo::AsyncContinuationVarInfo);
        hostVars = (ICorDebugInfo::AsyncContinuationVarInfo*)m_compHnd->allocateArray(vBytes);
        memcpy(hostVars, m_asyncDebugContinuationVars.GetUnderlyingArray(), vBytes);
    }

    m_compHnd->reportAsyncDebugInfo(&asyncInfo, hostSuspensionPoints, hostVars, (uint32_t)numVars);
}

#ifdef FEATURE_INTERPRETER
class InterpGcSlotAllocator
{
    InterpCompiler *m_compiler;
    InterpreterGcInfoEncoder *m_encoder;
    // [pObjects, pByrefs]
    GcSlotId *m_slotTables[2];

    struct ConservativeRange
    {
        ConservativeRange(uint32_t start, uint32_t end)
            : startOffset(start), endOffset(end) {}

        ConservativeRange* next = nullptr;
        uint32_t startOffset;
        uint32_t endOffset;

        bool OverlapsOrAdjacentTo(uint32_t startOther, uint32_t endOther) const
        {
            assert (startOther < endOther);

            return !(endOffset < startOther || startOffset > endOther);
        }

        void MergeWith(uint32_t startOther, uint32_t endOther)
        {
            // This can only be called with overlapping or adjacent ranges
            if (startOffset <= startOther)
            {
                assert(endOffset >= startOther);
            }
            else
            {
                assert(endOffset >= startOther);
            }
            endOffset = endOffset > endOther ? endOffset : endOther;
            startOffset = startOffset < startOther ? startOffset : startOther;
        }
    };

    struct ConservativeRanges
    {
        ConservativeRanges(InterpCompiler* pCompiler) : m_liveRanges(pCompiler->GetMemPoolAllocator(IMK_ConservativeRange))
        {
        }

        TArray<ConservativeRange, MemPoolAllocator> m_liveRanges;

        void InsertRange(uint32_t start, uint32_t end)
        {
            ConservativeRange newRange(start, end);

            if (m_liveRanges.GetSize() != 0)
            {
                // Find the first range which has a start offset greater or equal to the new ranges start offset

                int32_t hiBound = m_liveRanges.GetSize();
                int32_t loBound = 0;
                while (loBound < hiBound)
                {
                    int32_t mid = (loBound + hiBound) / 2;
                    ConservativeRange existingRange = m_liveRanges.Get(mid);
                    if (existingRange.startOffset >= start)
                    {
                        hiBound = mid;
                    }
                    else
                    {
                        loBound = mid + 1;
                    }
                }
                int32_t iFirstRangeWithGreaterStartOffset = hiBound;

                // The range before the first range which is greater, may overlap with the new range, so subtract 1 if possible
                int32_t iFirstInterestingRange = iFirstRangeWithGreaterStartOffset > 0 ? iFirstRangeWithGreaterStartOffset - 1: 0;

                for (int32_t i = iFirstInterestingRange; i < m_liveRanges.GetSize(); i++)
                {
                    ConservativeRange existingRange = m_liveRanges.Get(i);
                    if (existingRange.OverlapsOrAdjacentTo(start, end))
                    {
                        ConservativeRange updatedRange = existingRange;
                        INTERP_DUMP("Merging with existing range [%04x - %04x]\n", existingRange.startOffset, existingRange.endOffset);
                        updatedRange.MergeWith(start, end);
                        while ((i + 1 < m_liveRanges.GetSize()) && m_liveRanges.Get(i + 1).OverlapsOrAdjacentTo(start, end))
                        {
                            ConservativeRange otherExistingRange = m_liveRanges.Get(i + 1);
                            INTERP_DUMP("Merging with existing range [%04x - %04x]\n", otherExistingRange.startOffset, otherExistingRange.endOffset);
                            updatedRange.MergeWith(otherExistingRange.startOffset, otherExistingRange.endOffset);
                            m_liveRanges.RemoveAt(i + 1);
                        }
                        INTERP_DUMP("Final merged range [%04x - %04x]\n", updatedRange.startOffset, updatedRange.endOffset);
                        m_liveRanges.Set(i, updatedRange);
                        return;
                    }

                    if (existingRange.startOffset > start)
                    {
                        // If we reach here, the new range is disjoint from all existing ranges, and we've found the right place to insert
                        m_liveRanges.InsertAt(i, newRange);
                        return;
                    }
                }

            }
            // If we reach here, the new range is disjoint from all existing ranges, and should be added at the end of the list
            m_liveRanges.Add(newRange);
        }
    };

    TArray<ConservativeRanges*, MemPoolAllocator> m_conservativeRanges;

    unsigned m_slotTableSize;

    GcSlotId* LocateGcSlotTableEntry(uint32_t offsetBytes, GcSlotFlags flags)
    {
        GcSlotId *slotTable = m_slotTables[(flags & GC_SLOT_INTERIOR) == GC_SLOT_INTERIOR];
        uint32_t slotIndex = offsetBytes / sizeof(void *);
        assert(slotIndex < m_slotTableSize);
        return &slotTable[slotIndex];
    }

public:
    InterpGcSlotAllocator(InterpCompiler *compiler, InterpreterGcInfoEncoder *encoder)
        : m_compiler(compiler)
        , m_encoder(encoder)
        , m_conservativeRanges(compiler->GetMemPoolAllocator(IMK_ConservativeRange))
        , m_slotTableSize(compiler->m_totalVarsStackSize / sizeof(void *))
    {
        for (int i = 0; i < 2; i++)
        {
            m_slotTables[i] = m_slotTableSize > 0 ? new (compiler->getAllocatorGC()) GcSlotId[m_slotTableSize] : NULL;
            // 0 is a valid slot id so default-initialize all the slots to 0xFFFFFFFF
            memset(m_slotTables[i], 0xFF, sizeof(GcSlotId) * m_slotTableSize);
        }
        m_conservativeRanges.GrowBy(m_slotTableSize);
    }

    void AllocateOrReuseGcSlot(uint32_t offsetBytes, GcSlotFlags flags)
    {
        GcSlotId *pSlot = LocateGcSlotTableEntry(offsetBytes, flags);
        bool allocateNewSlot = *pSlot == ((GcSlotId)-1);

        if (allocateNewSlot)
        {
            // Important to pass GC_FRAMEREG_REL, the default is broken due to GET_CALLER_SP being unimplemented
            *pSlot = m_encoder->GetStackSlotId(offsetBytes, flags, GC_FRAMEREG_REL);
        }
        else
        {
            assert((flags & GC_SLOT_UNTRACKED) == 0);
        }

        INTERP_DUMP(
            "%s %s%s%sgcslot %u at %u\n",
            allocateNewSlot ? "Allocated" : "Reused",
            (flags & GC_SLOT_UNTRACKED) ? "global " : "",
            (flags & GC_SLOT_INTERIOR) ? "interior " : "",
            (flags & GC_SLOT_PINNED) ? "pinned " : "",
            *pSlot,
            offsetBytes
        );
    }

    void ReportLiveRange(uint32_t offsetBytes, GcSlotFlags flags, int32_t varIndex)
    {
        GcSlotId *pSlot = LocateGcSlotTableEntry(offsetBytes, flags);
        assert(varIndex < m_compiler->m_varsSize);

        InterpVar *pVar = &m_compiler->m_pVars[varIndex];
        if (pVar->global)
            return;

        GcSlotId slot = *pSlot;
        assert(slot != ((GcSlotId)-1));
        assert(pVar->liveStart);
        assert(pVar->liveEnd);
        uint32_t startOffset = ConvertOffset(m_compiler->GetLiveStartOffset(varIndex)),
            endOffset = ConvertOffset(m_compiler->GetLiveEndOffset(varIndex));
        INTERP_DUMP(
            "Slot %u (%s var #%d offset %u) live [IR_%04x - IR_%04x] [%04x - %04x]\n",
            slot, pVar->global ? "global" : "local",
            varIndex, pVar->offset,
            m_compiler->GetLiveStartOffset(varIndex), m_compiler->GetLiveEndOffset(varIndex),
            startOffset, endOffset
        );

        uint32_t slotIndex = offsetBytes / sizeof(void *);
        if (m_conservativeRanges.Get(slotIndex) == nullptr)
        {
            m_conservativeRanges.Set(slotIndex, new (m_compiler->getAllocatorGC()) ConservativeRanges(m_compiler));
        }
        m_conservativeRanges.Get(slotIndex)->InsertRange(startOffset, endOffset);
    }

    void ReportConservativeRangesToGCEncoder()
    {
        uint32_t maxEndOffset = ConvertOffset(m_compiler->m_methodCodeSize);
        for (uint32_t iSlot = 0; iSlot < m_slotTableSize; iSlot++)
        {
            ConservativeRanges* ranges = m_conservativeRanges.Get(iSlot);
            if (ranges == nullptr)
                continue;

            if (ranges->m_liveRanges.GetSize() == 0)
                continue;

            GcSlotId* pSlot = LocateGcSlotTableEntry(iSlot * sizeof(void *), GC_SLOT_INTERIOR);
            assert(pSlot != nullptr && *pSlot != (GcSlotId)-1);

            for(int32_t iRange = 0; iRange < ranges->m_liveRanges.GetSize(); iRange++)
            {
                ConservativeRange range = ranges->m_liveRanges.Get(iRange);

                INTERP_DUMP(
                    "Conservative range for slot %u at %u [%04x - %04x]\n",
                    *pSlot,
                    (unsigned)(iSlot * sizeof(void *)),
                    range.startOffset,
                    range.endOffset + 1
                );
                m_encoder->SetSlotState(range.startOffset, *pSlot, GC_SLOT_LIVE);

                // Conservatively assume that the lifetime of a slot extends to just past the end of what
                // the lifetime analysis has determined. This is due to an inaccuracy of reporting in the
                // interpreter execution path, where if the instruction may call another function, or may
                // cause an exception, the ip may be moved forward to the next instruction before the variable
                // actually ceases to be in use.
                //
                // TODO-Interp, Since this reporting for call arguments is double reporting once the call happens, it
                // is only safe since outgoing argument reporting is done via conservative reporting, but it also means
                // that we could add an optimization to the reporting algorithm so that if a callee of the function
                // takes ownership of the stack, then we could not do the conservative reporting for the range
                // in the caller's stack. This would likely reduce the conservative reporting being done by
                // functions up the stack in the interpreter case, such that we don't have excessive conservative
                // reporting causing substantial pinning overhead.
                uint32_t endOffset = range.endOffset + 1;

                if (endOffset > maxEndOffset)
                {
                    // The GcInfoEncoder should not report slots beyond the method's end
                    endOffset = maxEndOffset;
                    assert(endOffset == range.endOffset);
                }
                m_encoder->SetSlotState(endOffset, *pSlot, GC_SLOT_DEAD);
            }
        }
    }
};
#endif

void InterpCompiler::BuildGCInfo(InterpMethod *pInterpMethod)
{
#ifdef FEATURE_INTERPRETER
    CompIAllocatorT<InterpMemKindTraits>* pAllocator = new (getAllocatorGC()) CompIAllocatorT<InterpMemKindTraits>(getAllocatorGC());
    InterpreterGcInfoEncoder* gcInfoEncoder = new (getAllocatorGC()) InterpreterGcInfoEncoder(m_compHnd, m_methodInfo, pAllocator, NOMEM);
    InterpGcSlotAllocator slotAllocator (this, gcInfoEncoder);

    gcInfoEncoder->SetCodeLength(ConvertOffset(m_methodCodeSize));
    gcInfoEncoder->SetStackBaseRegister(0);
    gcInfoEncoder->DefineInterruptibleRange(0, ConvertOffset(m_methodCodeSize));

    if (pInterpMethod->unmanagedCallersOnly)
    {
        gcInfoEncoder->SetReversePInvokeFrameSlot(0);
    }

    GENERIC_CONTEXTPARAM_TYPE paramType;

    switch (m_methodInfo->options & CORINFO_GENERICS_CTXT_MASK)
    {
        case CORINFO_GENERICS_CTXT_FROM_METHODDESC:
            paramType = GENERIC_CONTEXTPARAM_MD;
            break;
        case CORINFO_GENERICS_CTXT_FROM_METHODTABLE:
            paramType = GENERIC_CONTEXTPARAM_MT;
            break;
        case CORINFO_GENERICS_CTXT_FROM_THIS:
        case 0:
            paramType = GENERIC_CONTEXTPARAM_NONE;
            break;
        default:
            paramType = GENERIC_CONTEXTPARAM_NONE;
            assert(!"Unexpected generic context parameter type");
            break;
    }

    gcInfoEncoder->SetSizeOfStackOutgoingAndScratchArea(0);

    if (m_compHnd->getMethodAttribs(m_methodInfo->ftn) & CORINFO_FLG_SHAREDINST)
    {
        if ((m_methodInfo->options & CORINFO_GENERICS_CTXT_MASK) != CORINFO_GENERICS_CTXT_FROM_THIS)
        {
            assert(paramType != GENERIC_CONTEXTPARAM_NONE);

            int32_t genericArgStackOffset = m_pVars[getParamArgIndex()].offset;
            INTERP_DUMP("SetGenericsInstContextStackSlot at %u\n", (unsigned)genericArgStackOffset);
            gcInfoEncoder->SetPrologSize(4); // Size of 1 instruction
            gcInfoEncoder->SetStackBaseRegister(0);
            gcInfoEncoder->SetGenericsInstContextStackSlot(genericArgStackOffset, paramType);
        }
        else
        {
            assert((paramType == GENERIC_CONTEXTPARAM_NONE));
        }
    }
    else
    {
        assert((paramType == GENERIC_CONTEXTPARAM_NONE));
    }

    INTERP_DUMP("Allocating gcinfo slots for %u vars\n", m_varsSize);

    // We have 2 different types of slots that we allocate. We allocate all global vars as untracked
    // (otherwise known as always live throughout the function) and temporaries are allocated as tracked
    // locals. The untracked locals, we report with precise GC information about what they are.
    // The tracked locals are reported with conservative GC information and a slightly expanded lifetime(hence
    // why they are reported conservatively). See comment in ReportConservativeRangesToGCEncoder for the details.
    //
    // For catch/finally/fault funclets, since the GC reporting only uses the leaf funclet, and funclets actually
    // share the exact same portion of the data stack, there is no additional complexity for funclets.
    //
    // For filter funclets the correctness of this algorithm is much more nuanced. Filter funclets do NOT share
    // the same data stack frame, and would require additional handling to ensure correct GC reporting, EXCEPT
    // for the fact that the compiler computes the offsets of temporary vars used in the filter funclet as if they
    // were shared with the parent function stack AND the start of every filter funclet begins by setting the entire
    // possible utilized memory space of that frame with zeros. This results in the filter funclet attempting to report all
    // of the local variables of the parent frame, which would normally be a problem, but since the frame is physically
    // separate it will not cause double reporting faults, and because the frame is zero'd it won't generate unsafe
    // memory access.

    for (int32_t i = 0; i < m_varsSize; i++)
    {
        InterpVar *pVar = &m_pVars[i];

        if (pVar->offset == UNALLOCATED_VAR_OFFSET)
        {
            // This variable is not actually allocated, so skip it
            // This can happen for EH clause variables that are never used
            continue;
        }
        GcSlotFlags flags = pVar->global
            ? (GcSlotFlags)GC_SLOT_UNTRACKED
            : (GcSlotFlags)(GC_SLOT_INTERIOR | GC_SLOT_PINNED);

        // The 'this' pointer may have a shadow copy, or it may not. If it does not have a shadow copy, handle accordingly below.
        if (m_shadowCopyOfThisPointerHasVar && !m_shadowCopyOfThisPointerActuallyNeeded)
        {
            // Don't report the original this pointer var, we'll report the shadow copy instead
            // which is forced to have the same offset
            if (i == 0)
                continue;
        }

        switch (pVar->interpType) {
            case InterpTypeO:
                break;
            case InterpTypeByRef:
                flags = (GcSlotFlags)(flags | GC_SLOT_INTERIOR);
                break;
            case InterpTypeVT:
            {
                InterpreterStackMap *stackMap = GetInterpreterStackMap(pVar->clsHnd);
                for (unsigned j = 0; j < stackMap->m_slotCount; j++)
                {
                    InterpreterStackMapSlot slotInfo = stackMap->m_slots[j];
                    unsigned fieldOffset = pVar->offset + slotInfo.m_offsetBytes;
                    GcSlotFlags fieldFlags = (GcSlotFlags)(flags | slotInfo.m_gcSlotFlags);
                    slotAllocator.AllocateOrReuseGcSlot(fieldOffset, fieldFlags);
                    if (!pVar->global)
                    {
                        slotAllocator.ReportLiveRange(fieldOffset, fieldFlags, i);
                    }
                }

                // Don't perform the regular allocateGcSlot call
                continue;
            }
            default:
                // Neither an object, interior pointer, or vt, so no slot needed
                continue;
        }

        if (pVar->pinned)
            flags = (GcSlotFlags)(flags | GC_SLOT_PINNED);

        slotAllocator.AllocateOrReuseGcSlot(pVar->offset, flags);
        if (!pVar->global)
        {
            slotAllocator.ReportLiveRange(pVar->offset, flags, i);
        }
    }

    gcInfoEncoder->FinalizeSlotIds();
    slotAllocator.ReportConservativeRangesToGCEncoder();
    gcInfoEncoder->Build();

    // GC Encoder automatically puts the GC info in the right spot using ICorJitInfo::allocGCInfo(size_t)
    gcInfoEncoder->Emit();
#endif // FEATURE_INTERPRETER
}

void InterpCompiler::GetNativeRangeForClause(uint32_t startILOffset, uint32_t endILOffset, int32_t *nativeStartOffset, int32_t* nativeEndOffset)
{
    InterpBasicBlock* pStartBB = m_ppOffsetToBB[startILOffset];
    assert(pStartBB != NULL);

    InterpBasicBlock* pEndBB = pStartBB;

    for (InterpBasicBlock* pBB = pStartBB->pNextBB; (pBB != NULL) && ((uint32_t)pBB->ilOffset < endILOffset); pBB = pBB->pNextBB)
    {
        if (pBB->overlappingEHClauseCount == pStartBB->overlappingEHClauseCount)
        {
            pEndBB = pBB;
        }
    }

    *nativeStartOffset = pStartBB->nativeOffset;
    *nativeEndOffset = pEndBB->nativeEndOffset;
}

void InterpCompiler::getEHinfo(CORINFO_METHOD_INFO* methodInfo, unsigned int index, CORINFO_EH_CLAUSE* ehClause)
{
    if (methodInfo == m_methodInfo)
    {
        if (m_isSynchronized)
        {
            // Logically we append the synchronized finally clause at the end of the EH clauses, as it holds all of the methodbody within its try region, and nested eh clauses are required to be before their containing clauses.
            if (index == methodInfo->EHcount)
            {
                ehClause->Flags = CORINFO_EH_CLAUSE_FINALLY;
                ehClause->TryOffset = 0;
                ehClause->TryLength = (uint32_t)m_ILCodeSizeFromILHeader;
                ehClause->HandlerOffset = (uint32_t)m_synchronizedFinallyStartOffset;
                ehClause->HandlerLength = (uint32_t)(m_synchronizedOrAsyncPostFinallyOffset - m_synchronizedFinallyStartOffset);
                ehClause->ClassToken = 0;
                return;
            }
        }
        else if (m_isAsyncMethodWithContextSaveRestore)
        {
            // Logically we append the async finally clause at the end of the EH clauses, as it holds all of the methodbody within its try region, and nested eh clauses are required to be before their containing clauses.
            if (index == methodInfo->EHcount)
            {
                ehClause->Flags = CORINFO_EH_CLAUSE_FINALLY;
                ehClause->TryOffset = 0;
                ehClause->TryLength = (uint32_t)m_ILCodeSizeFromILHeader;
                ehClause->HandlerOffset = (uint32_t)m_asyncFinallyStartOffset;
                ehClause->HandlerLength = (uint32_t)(m_synchronizedOrAsyncPostFinallyOffset - m_asyncFinallyStartOffset);
                ehClause->ClassToken = 0;
                return;
            }
        }
    }

    m_compHnd->getEHinfo(methodInfo->ftn, index, ehClause);
}

unsigned int InterpCompiler::getEHcount(CORINFO_METHOD_INFO* methodInfo)
{
    unsigned int count = methodInfo->EHcount;
    if (methodInfo == m_methodInfo)
    {
        if (m_isSynchronized)
        {
            count++;
        }
        else if (m_isAsyncMethodWithContextSaveRestore)
        {
            count++;
        }
    }
    return count;
}

unsigned int InterpCompiler::getILCodeSize(CORINFO_METHOD_INFO* methodInfo)
{
    if (methodInfo == m_methodInfo)
    {
        return m_ILCodeSize;
    }
    return methodInfo->ILCodeSize;
}

uint8_t* InterpCompiler::getILCode(CORINFO_METHOD_INFO* methodInfo)
{
    if (methodInfo == m_methodInfo)
    {
        return m_pILCode;
    }
    return methodInfo->ILCode;
}


void InterpCompiler::BuildEHInfo()
{
    uint32_t lastTryILOffset = 0;
    uint32_t lastTryILLength = 0;

    INTERP_DUMP("EH info:\n");

    // The runtime expects the clauses of a try region with multiple catch / filter handlers to be contiguous. In the IL,
    // the clauses of a try that is nested in one of these handlers can be between them, so move each clause next to the
    // previous clause of the same try region. The order of other clauses doesn't change.
    TArray<CORINFO_EH_CLAUSE, MemPoolAllocator> clauses(GetMemPoolAllocator(IMK_EHClause));
    for (unsigned int i = 0; i < getEHcount(m_methodInfo); i++)
    {
        CORINFO_EH_CLAUSE clause;
        getEHinfo(m_methodInfo, i, &clause);

        if (m_ppOffsetToBB[clause.TryOffset] == NULL)
        {
            INTERP_DUMP("  Unreachable try region at IL offset %x\n", clause.TryOffset);
            continue;
        }

        int32_t index = clauses.GetSize();
        for (int32_t j = clauses.GetSize() - 1; j >= 0; j--)
        {
            const CORINFO_EH_CLAUSE& other = clauses.GetUnderlyingArray()[j];
            if ((other.TryOffset == clause.TryOffset) && (other.TryLength == clause.TryLength))
            {
                index = j + 1;
                break;
            }
        }
        clauses.InsertAt(index, clause);
    }

    if (clauses.GetSize() == 0)
    {
        INTERP_DUMP("  None\n");
        return;
    }

    m_compHnd->setEHcount(clauses.GetSize());

#ifdef DEBUG
    INTERP_DUMP("   BB overlapping EH clause counts:\n");
    if (t_interpDump)
    {
        for (InterpBasicBlock* pBB = GetBB(0); (pBB != NULL); pBB = pBB->pNextBB)
        {
            INTERP_DUMP("BB:%d has overlappingEHClauseCount=%d and ilOffset=%x\n", pBB->index, pBB->overlappingEHClauseCount, pBB->ilOffset);
        }
    }
#endif

    for (int32_t i = 0; i < clauses.GetSize(); i++)
    {
        CORINFO_EH_CLAUSE clause = clauses.Get(i);
        CORINFO_EH_CLAUSE nativeClause;

        int32_t tryStartNativeOffset;
        int32_t tryEndNativeOffset;
        GetNativeRangeForClause(clause.TryOffset, clause.TryOffset + clause.TryLength, &tryStartNativeOffset, &tryEndNativeOffset);

        int32_t handlerStartNativeOffset;
        int32_t handlerEndNativeOffset;
        GetNativeRangeForClause(clause.HandlerOffset, clause.HandlerOffset + clause.HandlerLength, &handlerStartNativeOffset, &handlerEndNativeOffset);

        nativeClause.TryOffset = ConvertOffset(tryStartNativeOffset);
        nativeClause.TryLength = ConvertOffset(tryEndNativeOffset);

        nativeClause.HandlerOffset = ConvertOffset(handlerStartNativeOffset);
        nativeClause.HandlerLength = ConvertOffset(handlerEndNativeOffset);
        InterpBasicBlock* pFilterStartBB = NULL;
        if (clause.Flags == CORINFO_EH_CLAUSE_FILTER)
        {
            pFilterStartBB = m_ppOffsetToBB[clause.FilterOffset];
            nativeClause.FilterOffset = ConvertOffset(pFilterStartBB->nativeOffset);
        }
        else
        {
            nativeClause.ClassToken = clause.ClassToken;
        }

        nativeClause.Flags = clause.Flags;

        // A try region can have multiple catch / filter handlers. All except of the first one need to be marked by
        // the COR_ILEXCEPTION_CLAUSE_SAMETRY flag so that runtime can distinguish this case from a case when
        // the native try region is the same for multiple clauses, but the IL try region is different.
        if ((lastTryILOffset == clause.TryOffset) && (lastTryILLength == clause.TryLength))
        {
            nativeClause.Flags = (CORINFO_EH_CLAUSE_FLAGS)((int)nativeClause.Flags | COR_ILEXCEPTION_CLAUSE_SAMETRY);
        }

        lastTryILOffset = clause.TryOffset;
        lastTryILLength = clause.TryLength;

        m_compHnd->setEHinfo(i, &nativeClause);

        INTERP_DUMP("  try [IR_%04x(%x), IR_%04x(%x)) ", tryStartNativeOffset, clause.TryOffset, tryEndNativeOffset, clause.TryOffset + clause.TryLength);
        if (clause.Flags == CORINFO_EH_CLAUSE_FILTER)
        {
            INTERP_DUMP("filter IR_%04x(%x), handler [IR_%04x(%x), IR_%04x(%x))%s\n", pFilterStartBB->nativeOffset, clause.FilterOffset, handlerStartNativeOffset, clause.HandlerOffset, handlerEndNativeOffset, clause.HandlerOffset + clause.HandlerLength, ((int)nativeClause.Flags & COR_ILEXCEPTION_CLAUSE_SAMETRY) ? " (same try)" : "");
        }
        else if (clause.Flags == CORINFO_EH_CLAUSE_FINALLY)
        {
            INTERP_DUMP("finally handler [IR_%04x(%x), IR_%04x(%x))\n", handlerStartNativeOffset, clause.HandlerOffset, handlerEndNativeOffset, clause.HandlerOffset + clause.HandlerLength);
        }
        else if (clause.Flags == CORINFO_EH_CLAUSE_FAULT)
        {
            INTERP_DUMP("fault handler [IR_%04x(%x), IR_%04x(%x))\n", handlerStartNativeOffset, clause.HandlerOffset, handlerEndNativeOffset, clause.HandlerOffset + clause.HandlerLength);
        }
        else
        {
            INTERP_DUMP("catch handler [IR_%04x(%x), IR_%04x(%x))%s\n", handlerStartNativeOffset, clause.HandlerOffset, handlerEndNativeOffset, clause.HandlerOffset + clause.HandlerLength, ((int)nativeClause.Flags & COR_ILEXCEPTION_CLAUSE_SAMETRY) ? " (same try)" : "");
        }
    }
}

void InterpCompiler::PrepareInterpMethod()
{
    // Store method data for later finalization
    m_initLocals = (m_methodInfo->options & CORINFO_OPT_INIT_LOCALS) != 0;
    m_unmanagedCallersOnly = m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_REVERSE_PINVOKE);
    m_publishSecretStubParam = (m_hiddenArgumentVar >= 0) && m_unmanagedCallersOnly;

    // Reserve space in the builder for each section
    // Bytecode section
    m_methodDataBuilder.SetBytecodeSize(m_methodCodeSize * sizeof(int32_t));

    // InterpMethod section
    m_methodDataBuilder.AllocateInterpMethod();

    // DataItems section
    int numDataItems = m_dataItems.GetSize();
    if (numDataItems > 0)
    {
        m_methodDataBuilder.AllocateDataItems(numDataItems);
    }

    // AsyncSuspendData section - reserve space for all async suspend data
    for (int32_t i = 0; i < m_asyncSuspendDataItems.GetSize(); i++)
    {
        m_methodDataBuilder.AllocateAsyncSuspendData();
    }

    // IntervalMaps section - reserve space tracked via m_varIntervalMaps
    for (int32_t i = 0; i < m_varIntervalMaps.GetSize(); i++)
    {
        // Count entries in this interval map (terminated by entry with countBytes == 0)
        InterpIntervalMapEntry* pMap = *m_varIntervalMaps.Get(i);
        int32_t count = 0;
        while (pMap[count].countBytes != 0)
        {
            count++;
        }
        count++; // Include the terminator entry
        m_methodDataBuilder.AllocateIntervalMap(count);
    }

    if (m_asyncSuspendDataItems.GetSize() > 0)
    {
        m_methodDataBuilder.AllocateInSection(InterpMethodDataSection::IntervalMaps,
            (uint32_t)m_asyncSuspendDataItems.GetSize() * (uint32_t)sizeof(int32_t));
    }
}

int32_t* InterpCompiler::GetCode(int32_t *pCodeSize)
{
    *pCodeSize = m_methodCodeSize;
    return m_pMethodCode;
}

uint32_t InterpCompiler::GetTotalAllocationSize()
{
    return m_methodDataBuilder.GetTotalSize();
}

InterpMethod* InterpCompiler::FinalizeMethodData(void* baseAddressRW, void* baseAddressRX)
{
    uint8_t* rwBase = (uint8_t*)baseAddressRW;
    uint8_t* rxBase = (uint8_t*)baseAddressRX;

    // Get section offsets
    uint32_t headerOffset = m_methodDataBuilder.GetSectionOffset(InterpMethodDataSection::Header);
    uint32_t bytecodeOffset = m_methodDataBuilder.GetSectionOffset(InterpMethodDataSection::Bytecode);
    uint32_t interpMethodOffset = m_methodDataBuilder.GetSectionOffset(InterpMethodDataSection::InterpMethod);
    uint32_t dataItemsOffset = m_methodDataBuilder.GetSectionOffset(InterpMethodDataSection::DataItems);
    uint32_t asyncSuspendDataOffset = m_methodDataBuilder.GetSectionOffset(InterpMethodDataSection::AsyncSuspendData);
    uint32_t intervalMapsOffset = m_methodDataBuilder.GetSectionOffset(InterpMethodDataSection::IntervalMaps);

    const uint32_t bytecodeSectionSize = m_methodDataBuilder.GetSectionSize(InterpMethodDataSection::Bytecode);
    const uint32_t interpMethodSectionSize = m_methodDataBuilder.GetSectionSize(InterpMethodDataSection::InterpMethod);
    const uint32_t dataItemsSectionSize = m_methodDataBuilder.GetSectionSize(InterpMethodDataSection::DataItems);
    const uint32_t asyncSuspendDataSectionSize = m_methodDataBuilder.GetSectionSize(InterpMethodDataSection::AsyncSuspendData);
    const uint32_t intervalMapsSectionSize = m_methodDataBuilder.GetSectionSize(InterpMethodDataSection::IntervalMaps);

    assert((uint64_t)m_methodCodeSize * sizeof(int32_t) <= bytecodeSectionSize);
    assert(sizeof(InterpMethod) <= interpMethodSectionSize);

    // Copy bytecode
    memcpy(rwBase + bytecodeOffset, m_pMethodCode, m_methodCodeSize * sizeof(int32_t));

    // Calculate data items pointer in final allocation
    int numDataItems = m_dataItems.GetSize();
    void** pDataItems = (numDataItems > 0) ? (void**)(rxBase + dataItemsOffset) : nullptr;

    assert((uint64_t)numDataItems * sizeof(void*) <= dataItemsSectionSize);

    // Copy data items
    if (numDataItems > 0)
    {
        void** pDataItemsRW = (void**)(rwBase + dataItemsOffset);
        for (int i = 0; i < numDataItems; i++)
        {
            pDataItemsRW[i] = m_dataItems.Get(i);
        }
    }

    // Construct InterpMethod in the final allocation
    InterpMethod* pMethodRW = (InterpMethod*)(rwBase + interpMethodOffset);
    InterpMethod* pMethodRX = (InterpMethod*)(rxBase + interpMethodOffset);
    new (pMethodRW) InterpMethod(m_methodHnd, m_ILLocalsOffset, m_totalVarsStackSize, pDataItems,
                                  m_initLocals, m_unmanagedCallersOnly, m_publishSecretStubParam,
                                  m_methodCodeSize);
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
    assert(m_pEntrySafepointIns != nullptr);
    pMethodRW->auxiliaryEntryOpcodeIndex = m_pEntrySafepointIns->nativeOffset;
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES

    // Copy async suspend data and fix up pointers
    uint32_t currentAsyncOffset = asyncSuspendDataOffset;
    uint32_t currentIntervalMapOffset = intervalMapsOffset;
    const uint32_t asyncSuspendDataSectionEnd = asyncSuspendDataOffset + asyncSuspendDataSectionSize;
    const uint32_t intervalMapsSectionEnd = intervalMapsOffset + intervalMapsSectionSize;
    
    InterpByteCodeStart* pByteCodeStart = (InterpByteCodeStart*)rxBase;
    
    for (int32_t i = 0; i < m_asyncSuspendDataItems.GetSize(); i++)
    {
        assert(currentAsyncOffset + sizeof(InterpAsyncSuspendData) <= asyncSuspendDataSectionEnd);

        InterpAsyncSuspendData* srcData = m_asyncSuspendDataItems.Get(i);
        InterpAsyncSuspendData* dstDataRW = (InterpAsyncSuspendData*)(rwBase + currentAsyncOffset);
        
        // Copy the struct
        memcpy(dstDataRW, srcData, sizeof(InterpAsyncSuspendData));
        
        // Fix up the methodStartIP to point to the final bytecode start
        dstDataRW->methodStartIP = pByteCodeStart;
        dstDataRW->resumeInfo.DiagnosticIP += (TARGET_SIZE_T)pByteCodeStart;
        
        // Fix up interval map pointers if they exist
        // Note: The interval maps were allocated via AllocMethodData in the old model,
        // we need to copy them to the new allocation and fix up the pointers
        if (srcData->liveLocalsIntervals != nullptr)
        {
            // Count entries
            int32_t count = 0;
            while (srcData->liveLocalsIntervals[count].countBytes != 0) count++;
            count++; // Include terminator

            uint32_t mapSize = (uint32_t)count * sizeof(InterpIntervalMapEntry);
            assert(currentIntervalMapOffset + mapSize <= intervalMapsSectionEnd);
            
            InterpIntervalMapEntry* dstMapRW = (InterpIntervalMapEntry*)(rwBase + currentIntervalMapOffset);
            InterpIntervalMapEntry* dstMapRX = (InterpIntervalMapEntry*)(rxBase + currentIntervalMapOffset);
            memcpy(dstMapRW, srcData->liveLocalsIntervals, mapSize);
            dstDataRW->liveLocalsIntervals = dstMapRX;
            currentIntervalMapOffset += mapSize;
        }
        
        if (srcData->zeroedLocalsIntervals != nullptr)
        {
            // Count entries
            int32_t count = 0;
            while (srcData->zeroedLocalsIntervals[count].countBytes != 0) count++;
            count++; // Include terminator

            uint32_t mapSize = (uint32_t)count * sizeof(InterpIntervalMapEntry);
            assert(currentIntervalMapOffset + mapSize <= intervalMapsSectionEnd);
            
            InterpIntervalMapEntry* dstMapRW = (InterpIntervalMapEntry*)(rwBase + currentIntervalMapOffset);
            InterpIntervalMapEntry* dstMapRX = (InterpIntervalMapEntry*)(rxBase + currentIntervalMapOffset);
            memcpy(dstMapRW, srcData->zeroedLocalsIntervals, mapSize);
            dstDataRW->zeroedLocalsIntervals = dstMapRX;
            currentIntervalMapOffset += mapSize;
        }

        currentAsyncOffset += sizeof(InterpAsyncSuspendData);
    }

    {
        int32_t numSuspensionPoints = m_asyncSuspendDataItems.GetSize();
        InterpMethod* pInterpMethodRW = (InterpMethod*)(rwBase + interpMethodOffset);
        if (numSuspensionPoints > 0)
        {
            uint32_t tableSize = (uint32_t)numSuspensionPoints * (uint32_t)sizeof(int32_t);
            assert(currentIntervalMapOffset + tableSize <= intervalMapsSectionEnd);
            assert(m_suspensionPointIPOffsets.GetSize() == numSuspensionPoints);

            int32_t* tableRW = (int32_t*)(rwBase + currentIntervalMapOffset);
            int32_t* tableRX = (int32_t*)(rxBase + currentIntervalMapOffset);
            for (int32_t i = 0; i < numSuspensionPoints; i++)
            {
                tableRW[i] = m_suspensionPointIPOffsets.Get(i);
            }
            pInterpMethodRW->numSuspensionPoints = numSuspensionPoints;
            pInterpMethodRW->suspensionPointIPOffsets = tableRX;
            currentIntervalMapOffset += tableSize;
        }
        else
        {
            pInterpMethodRW->numSuspensionPoints = 0;
            pInterpMethodRW->suspensionPointIPOffsets = NULL;
        }
    }

    assert(currentAsyncOffset <= asyncSuspendDataSectionEnd);
    assert(currentIntervalMapOffset <= intervalMapsSectionEnd);

    // Fix up data item pointers that reference async suspend data
    // These pointers were recorded during compilation and now need to point to the final locations
    if (numDataItems > 0)
    {
        void** pDataItemsRW = (void**)(rwBase + dataItemsOffset);
        for (int32_t i = 0; i < m_dataItemAsyncSuspendRefs.GetSize(); i++)
        {
            DataItemAsyncSuspendRef ref = m_dataItemAsyncSuspendRefs.Get(i);
            // Calculate the final address of this async suspend data in the RX allocation
            InterpAsyncSuspendData* finalAddr = (InterpAsyncSuspendData*)(rxBase + asyncSuspendDataOffset + 
                                                                          ref.asyncSuspendDataIndex * sizeof(InterpAsyncSuspendData));
            pDataItemsRW[ref.dataItemIndex] = finalAddr;
        }
    }

    // Write the InterpMethod pointer to the header (InterpByteCodeStart)
    *(InterpMethod**)(rwBase + headerOffset) = pMethodRX;

    // Record the finalized base addresses in the method data builder
    m_methodDataBuilder.Finalize(baseAddressRW, baseAddressRX);

    return pMethodRX;
}

InterpreterStackMap* InterpCompiler::GetInterpreterStackMap(CORINFO_CLASS_HANDLE classHandle)
{
    InterpreterStackMap* result = nullptr;
    if (!dn_simdhash_ptr_ptr_try_get_value(m_stackmapsByClass.GetValue(), classHandle, (void **)&result))
    {
        result = new (getAllocator(IMK_StackMap)) InterpreterStackMap(m_compHnd, classHandle, getAllocator(IMK_StackMap));
        checkAddedNew(dn_simdhash_ptr_ptr_try_add(m_stackmapsByClass.GetValue(), classHandle, result));
    }
    return result;
}

static void InterpreterCompilerBreak()
{
    assert(!"InterpreterCompilerBreak reached");
}

InterpCompiler::InterpCompiler(COMP_HANDLE compHnd,
                               CORINFO_METHOD_INFO* methodInfo, InterpreterRetryData* pRetryData,
                               InterpArenaAllocator *arenaAllocator)
    : m_arenaAllocator(arenaAllocator)
    , m_methodDataBuilder()
    , m_stackmapsByClass(getAllocator(IMK_StackMapHash))
    , m_pRetryData(pRetryData)
    , m_pInitLocalsIns(nullptr)
    , m_hiddenArgumentVar(-1)
    , m_nextCallGenericContextVar(-1)
    , m_nextCallAsyncContinuationVar(-1)
    , m_leavesTable(GetMemPoolAllocator(IMK_EHClause))
    , m_dataItems(GetMemPoolAllocator(IMK_DataItem))
    , m_asyncSuspendDataItems(GetMemPoolAllocator(IMK_DataItem))
    , m_suspensionPointIPOffsets(GetMemPoolAllocator(IMK_DataItem))
    , m_asyncDebugSuspensionPoints(GetMemPoolAllocator(IMK_DataItem))
    , m_asyncDebugContinuationVars(GetMemPoolAllocator(IMK_DataItem))
    , m_dataItemAsyncSuspendRefs(GetMemPoolAllocator(IMK_DataItem))
    , m_initLocals(false)
    , m_unmanagedCallersOnly(false)
    , m_publishSecretStubParam(false)
    , m_callReturnInfos(GetMemPoolAllocator(IMK_NativeToILMapping))
    , m_globalVarsWithRefsStackTop(0)
    , m_varIntervalMaps(GetMemPoolAllocator(IMK_IntervalMap))
#ifdef DEBUG
    , m_dumpScope(InterpConfig.InterpDump().contains(compHnd, methodInfo->ftn, compHnd->getMethodClass(methodInfo->ftn), &methodInfo->args))
    , m_methodName(GetMallocAllocator())
    , m_pointerToNameMap(getAllocator(IMK_DebugOnly))
#endif
{
    m_genericLookupToDataItemIndex.Init(&m_dataItems, this);

    // Fill in the thread-local used for assertions
    t_InterpJitInfoTls = compHnd;

    m_methodHnd = methodInfo->ftn;
    m_compScopeHnd = methodInfo->scope;
    m_compHnd = compHnd;
    m_methodInfo = methodInfo;
    m_classHnd   = compHnd->getMethodClass(m_methodHnd);
    DWORD jitFlagsSize = m_compHnd->getJitFlags(&m_corJitFlags, sizeof(m_corJitFlags));
    assert(jitFlagsSize == sizeof(m_corJitFlags));

#ifdef PERFTRACING_DISABLE_THREADS
    m_emitSamplingProfiler = s_samplingProfilerEnabled
        && InterpConfig.WasmPerformanceInstrumentation().contains(compHnd, m_methodHnd, m_classHnd, &m_methodInfo->args);

#ifdef TARGET_BROWSER
    m_emitBrowserProfiler = s_browserProfilerEnabled
        && InterpConfig.WasmPerformanceInstrumentation().contains(compHnd, m_methodHnd, m_classHnd, &m_methodInfo->args);
#endif
#endif // PERFTRACING_DISABLE_THREADS

    m_emitInterpPGO = s_interpPgoEnabled
        && (InterpConfig.InterpPGOMethods().isEmpty()
            || InterpConfig.InterpPGOMethods().contains(compHnd, m_methodHnd, m_classHnd, &m_methodInfo->args));

#ifdef DEBUG
    m_methodName = ::PrintMethodName(compHnd, m_classHnd, m_methodHnd, &m_methodInfo->args,
                            /* includeAssembly */ false,
                            /* includeClass */ true,
                            /* includeClassInstantiation */ true,
                            /* includeMethodInstantiation */ true,
                            /* includeSignature */ true,
                            /* includeReturnType */ false,
                            /* includeThis */ false);
#endif
}

InterpCompiler::~InterpCompiler()
{
    // Clean up allocated memory if non-null
    m_compHnd->freeArray(m_pILToNativeMap);
}

void InterpCompiler::FixLocallocRet()
{
    assert(m_hasLocalloc);

    for (InterpBasicBlock *bb = m_pEntryBB; bb != NULL; bb = bb->pNextBB)
    {
        for (InterpInst *ins = bb->pFirstIns; ins != NULL; ins = ins->pNext)
        {
            // Small integer returns always take the cleanup path in the execution loop.
            switch (ins->opcode)
            {
                case INTOP_RET:
                    ins->opcode = INTOP_RET_LOCALLOC;
                    break;
                case INTOP_RET_VOID:
                    ins->opcode = INTOP_RET_VOID_LOCALLOC;
                    break;
                case INTOP_RET_VT:
                    ins->opcode = INTOP_RET_VT_LOCALLOC;
                    break;
            }
        }
    }
}

bool InterpCompiler::CompileMethod()
{
#ifdef DEBUG
    if (IsInterpDumpActive() || InterpConfig.InterpList())
    {
        printf("Interpreter compile method %s\n", m_methodName.GetUnderlyingArray());
    }
#endif
#ifdef DEBUG
    if (InterpConfig.InterpBreak().contains(m_compHnd, m_methodInfo->ftn, m_classHnd, &m_methodInfo->args))
    {
        InterpreterCompilerBreak();
    }
#endif

    if (m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_PROF_ENTERLEAVE))
    {
        NO_WAY("Interpreter does not support profiling enter/leave hooks\n");
    }

    m_isSynchronized = m_compHnd->getMethodAttribs(m_methodHnd) & CORINFO_FLG_SYNCH;
    if (m_isSynchronized)
    {
        INTERP_DUMP("Method is synchronized\n");
    }

    m_isAsyncMethodWithContextSaveRestore = m_methodInfo->options & CORINFO_ASYNC_SAVE_CONTEXTS;
    if (m_isAsyncMethodWithContextSaveRestore)
    {
        INTERP_DUMP("Method is async with context save/restore\n");
    }

    m_isAsyncVersionOfSyncMethod = m_methodInfo->options & CORINFO_ASYNC_VERSION;
    if (m_isAsyncVersionOfSyncMethod)
    {
        INTERP_DUMP("Method is an async version of a synchronous method; IL belongs to synchronous method\n");
    }

    CreateILVars();

    GenerateCode(m_methodInfo);

    if (m_pRetryData->NeedsRetry())
    {
        INTERP_DUMP("Retrying compilation due to %s\n", m_pRetryData->GetReasonString());
        return false;
    }

    if (m_hasLocalloc)
        FixLocallocRet();

#ifdef DEBUG
    if (IsInterpDumpActive())
    {
        printf("\nUnoptimized IR:\n");
        PrintCode();
    }
#endif

    if (m_emitInterpPGO)
        InstrumentBlockCounts();

    AllocOffsets();
    PatchInitLocals(m_methodInfo);

    EmitCode();

#ifdef DEBUG
    if (IsInterpDumpActive())
    {
        printf("\nCompiled method: ");
        PrintMethodName(m_methodHnd);
        printf("\nLocals size %d\n", m_totalVarsStackSize);
        PrintCompiledCode();
        printf("\n");
    }
#endif

    PrepareInterpMethod();
    return true;
}

void InterpCompiler::PatchInitLocals(CORINFO_METHOD_INFO* methodInfo)
{
    // We may have global vars containing managed pointers or interior pointers, so we need
    //  to zero the region of the stack containing global vars, not just IL locals. Now that
    //  offset allocation has occurred we know where the global vars end, so we can expand
    //  the initlocals opcode that was originally generated to also zero them.
    int32_t startOffset = m_pInitLocalsIns->data[0];
    int32_t totalSize = m_globalVarsWithRefsStackTop - startOffset;
    if (totalSize > m_pInitLocalsIns->data[1])
    {
        INTERP_DUMP(
            "Expanding initlocals from [%d-%d] to [%d-%d]\n",
            startOffset, startOffset + m_pInitLocalsIns->data[1],
            startOffset, startOffset + totalSize
        );
        m_pInitLocalsIns->data[1] = totalSize;
    }
    else
    {
        INTERP_DUMP(
            "Not expanding initlocals from [%d-%d] for global vars stack top of %d\n",
            startOffset, startOffset + m_pInitLocalsIns->data[1],
            m_globalVarsWithRefsStackTop
        );
    }
}

// Adds a conversion instruction for the value pointed to by sp, also updating the stack information
void InterpCompiler::EmitConv(StackInfo *sp, StackType type, InterpOpcode convOp)
{
    InterpInst *newInst = AddIns(convOp);

    newInst->SetSVar(sp->var);
    int32_t var = CreateVarExplicit(g_interpTypeFromStackType[type], NULL, INTERP_STACK_SLOT_SIZE);
    new (sp) StackInfo(type, NULL, var);
    newInst->SetDVar(var);

    // NOTE: We rely on m_pLastNewIns == newInst upon return from this function. Make sure you preserve that if you change anything.
}

static InterpType GetInterpType(CorInfoType corInfoType)
{
    switch (corInfoType)
    {
        case CORINFO_TYPE_BYTE:
            return InterpTypeI1;
        case CORINFO_TYPE_UBYTE:
        case CORINFO_TYPE_BOOL:
            return InterpTypeU1;
        case CORINFO_TYPE_CHAR:
        case CORINFO_TYPE_USHORT:
            return InterpTypeU2;
        case CORINFO_TYPE_SHORT:
            return InterpTypeI2;
        case CORINFO_TYPE_INT:
        case CORINFO_TYPE_UINT:
            return InterpTypeI4;
        case CORINFO_TYPE_LONG:
        case CORINFO_TYPE_ULONG:
            return InterpTypeI8;
        case CORINFO_TYPE_NATIVEINT:
        case CORINFO_TYPE_NATIVEUINT:
            return InterpTypeI;
        case CORINFO_TYPE_FLOAT:
            return InterpTypeR4;
        case CORINFO_TYPE_DOUBLE:
            return InterpTypeR8;
        case CORINFO_TYPE_CLASS:
            return InterpTypeO;
        case CORINFO_TYPE_PTR:
            return InterpTypeI;
        case CORINFO_TYPE_BYREF:
            return InterpTypeByRef;
        case CORINFO_TYPE_VALUECLASS:
            return InterpTypeVT;
        case CORINFO_TYPE_VOID:
            return InterpTypeVoid;
        default:
            assert(!"Unimplemented CorInfoType");
            break;
    }
    return InterpTypeVoid;
}

int32_t InterpCompiler::GetInterpTypeStackSize(CORINFO_CLASS_HANDLE clsHnd, InterpType interpType, int32_t *pAlign)
{
    int32_t size, align;
    if (interpType == InterpTypeVT)
    {
        size = m_compHnd->getClassSize(clsHnd);

        // All vars are stored at least at 8 byte aligned offsets
        // We do not align beyond the stack alignment
        // (This is relevant for structs with very high alignment requirements,
        // where we align within struct layout, but the structs are not actually
        // aligned on the stack)
        align = std::clamp(m_compHnd->getClassAlignmentRequirement(clsHnd, false), INTERP_STACK_SLOT_SIZE, INTERP_STACK_ALIGNMENT);
    }
    else
    {
        size = INTERP_STACK_SLOT_SIZE; // not really
        align = INTERP_STACK_SLOT_SIZE;
    }
    *pAlign = align;
    return size;
}

void InterpCompiler::CreateILVars()
{
    bool hasThis = m_methodInfo->args.hasThis();
    bool hasParamArg = m_methodInfo->args.hasTypeArg();
    bool hasContinuationArg = m_methodInfo->args.isAsyncCall();
    bool hasThisPointerShadowCopyAsParamIndex = false;
    if (((m_methodInfo->options & CORINFO_GENERICS_CTXT_MASK) == CORINFO_GENERICS_CTXT_FROM_THIS) || (m_isSynchronized && hasThis))
    {
        hasThisPointerShadowCopyAsParamIndex = true;
        m_shadowCopyOfThisPointerHasVar = true;
    }
    int32_t paramArgIndex = hasParamArg ? hasThis ? 1 : 0 : INT_MAX;
    int32_t offset;
    int numArgs = hasThis + m_methodInfo->args.numArgs;
    int numILLocals = m_methodInfo->locals.numArgs;
    m_numILVars = numArgs + numILLocals;

    // add some starting extra space for new vars
    m_varsCapacity = m_numILVars + getEHcount(m_methodInfo) + 64;
    m_pVars = getAllocator(IMK_Var).allocateZeroed<InterpVar>(m_varsCapacity);
    m_varsSize = m_numILVars + hasParamArg + hasContinuationArg + (hasThisPointerShadowCopyAsParamIndex ? 1 : 0) + (m_isAsyncMethodWithContextSaveRestore ? 3 : 0) + getEHcount(m_methodInfo);

    offset = 0;

    INTERP_DUMP("\nCreate IL Vars:\n");

    // NOTE: There is special handling for the param arg, which is stored after the IL locals in the m_pVars array.
    // The param arg is not part of the set of arguments defined by the IL method signature, but instead is needed
    // to support shared generics codegen, and to be able to determine which exact intantiation of a method is in use.
    // The param arg is stashed into the m_pVars array at an unnatural index relative to its position in the physical stack
    // so that when parsing the MSIL byte stream it is simple to determine the index of the normal argumentes
    // and IL locals, by just knowing the number of IL defined arguments. This allows all of the special handling for
    // the param arg to be localized to this function, and the small set of helper functions that directly use it.

    CORINFO_ARG_LIST_HANDLE sigArg = m_methodInfo->args.args;

    int argIndexOffset = 0;
    if (hasThis)
    {
        CORINFO_CLASS_HANDLE argClass = m_compHnd->getMethodClass(m_methodInfo->ftn);
        InterpType interpType = m_compHnd->isValueClass(argClass) ? InterpTypeByRef : InterpTypeO;
        if (hasThisPointerShadowCopyAsParamIndex)
        {
            assert(interpType == InterpTypeO);
            assert(!hasParamArg); // We don't support both a param arg and a this pointer shadow copy
            m_paramArgIndex = m_numILVars; // The param arg is stored after the IL locals in the m_pVars array
            INTERP_DUMP("Set m_paramArgIndex to %d for hasThisPointerShadowCopyAsParamIndex\n", m_paramArgIndex);
        }

        int thisVar = hasThisPointerShadowCopyAsParamIndex ? m_paramArgIndex : 0;
        CreateNextLocalVar(thisVar, argClass, interpType, &offset);
        INTERP_DUMP("alloc this var(var %d) to offset %d\n", thisVar, m_pVars[thisVar].offset);
        argIndexOffset++;
    }

    if (hasParamArg)
    {
        m_paramArgIndex = m_numILVars; // The param arg is stored after the IL locals in the m_pVars array
        CreateNextLocalVar(m_paramArgIndex, NULL, InterpTypeI, &offset);
        INTERP_DUMP("alloc param var(var %d) to offset %d\n", m_paramArgIndex, m_pVars[m_paramArgIndex].offset);
    }

    if (hasContinuationArg)
    {
        m_continuationArgIndex = (hasParamArg || hasThisPointerShadowCopyAsParamIndex) ? m_numILVars + 1 : m_numILVars;
        CreateNextLocalVar(m_continuationArgIndex, NULL, InterpTypeO, &offset);
        INTERP_DUMP("alloc continuation var(var %d) to offset %d\n", m_continuationArgIndex, m_pVars[m_continuationArgIndex].offset);
    }

    for (int i = argIndexOffset; i < numArgs; i++)
    {
        CORINFO_CLASS_HANDLE argClass;
        CorInfoTypeWithMod argCorTypeWithMod = m_compHnd->getArgType(&m_methodInfo->args, sigArg, &argClass);
        CorInfoType argCorType = strip(argCorTypeWithMod);
        if ((argCorTypeWithMod & CORINFO_TYPE_MOD_SECRET_STUB_ARGUMENT) != 0)
        {
            if (argCorType != CORINFO_TYPE_NATIVEINT)
            {
                BADCODE("SecretStubArgument modifier must be applied to a native int parameter");
            }

            if (m_hiddenArgumentVar >= 0)
            {
                BADCODE("Duplicate SecretStubArgument modifier");
            }

            m_hiddenArgumentVar = i;
        }
        InterpType interpType = GetInterpType(argCorType);
        sigArg = m_compHnd->getArgNext(sigArg);
        CreateNextLocalVar(i, argClass, interpType, &offset);
        INTERP_DUMP("alloc arg var %d var (var %d) to offset %d\n", i, i, m_pVars[i].offset);
    }
    offset = ALIGN_UP_TO(offset, INTERP_STACK_ALIGNMENT);

    sigArg = m_methodInfo->locals.args;
    m_ILLocalsOffset = offset;
    int index = numArgs;

    for (int i = 0; i < numILLocals; i++) {
        CORINFO_CLASS_HANDLE argClass;
        CorInfoTypeWithMod argCorTypeWithFlags = m_compHnd->getArgType(&m_methodInfo->locals, sigArg, &argClass);
        CorInfoType argCorType = strip(argCorTypeWithFlags);
        bool pinned = (argCorTypeWithFlags & CORINFO_TYPE_MOD_PINNED) == CORINFO_TYPE_MOD_PINNED;
        InterpType interpType = GetInterpType(argCorType);
        CreateNextLocalVar(index, argClass, interpType, &offset, pinned);
        INTERP_DUMP("alloc il local var %d var (var %d) to offset %d\n", i, index, m_pVars[index].offset);
        sigArg = m_compHnd->getArgNext(sigArg);
        index++;
    }

    if (hasParamArg)
    {
        // The param arg is stored after the IL locals in the m_pVars array
        assert(index == m_paramArgIndex);
        index++;
    }

    if (hasThisPointerShadowCopyAsParamIndex)
    {
        // This is the allocation of memory space for the shadow copy of the this pointer, operations like starg 0, and ldarga 0 will operate on this copy
        CORINFO_CLASS_HANDLE argClass = m_compHnd->getMethodClass(m_methodInfo->ftn);
        CreateNextLocalVar(0, argClass, InterpTypeO, &offset);
        m_shadowThisVar = index;
        INTERP_DUMP("alloc shadow this var (var %d) to offset %d\n", m_shadowThisVar, m_pVars[0].offset);
        index++; // We need to account for the shadow copy in the variable index
    }

    if (hasContinuationArg)
    {
        assert(index == m_continuationArgIndex);
        index++;
    }

    if (m_isAsyncMethodWithContextSaveRestore)
    {
        m_threadObjVarIndex = index;
        CreateNextLocalVar(index, NULL, InterpTypeO, &offset);
        INTERP_DUMP("alloc Async Thread (var %d) to offset %d\n", m_threadObjVarIndex, m_pVars[m_threadObjVarIndex].offset);
        index++;

        m_execContextVarIndex = index;
        CreateNextLocalVar(index, NULL, InterpTypeO, &offset);
        INTERP_DUMP("alloc ExecutableContextVar (var %d) to offset %d\n", m_execContextVarIndex, m_pVars[m_execContextVarIndex].offset);
        index++;

        m_syncContextVarIndex = index;
        CreateNextLocalVar(index, NULL, InterpTypeO, &offset);
        INTERP_DUMP("alloc SyncContextVar (var %d) to offset %d\n", m_syncContextVarIndex, m_pVars[m_syncContextVarIndex].offset);
        index++;
    }

    offset = ALIGN_UP_TO(offset, INTERP_STACK_ALIGNMENT);
    m_ILLocalsSize = offset - m_ILLocalsOffset;

    INTERP_DUMP("\nCreate clause Vars:\n");

    m_clauseVarsIndex = index;

    for (unsigned int i = 0; i < getEHcount(m_methodInfo); i++)
    {
        // These aren't actually global vars, but we alloc them here so that they are located in predictable spots on the
        // list of vars so we can refer to them easily
        int32_t dummyAlign;
        new (&m_pVars[index]) InterpVar(InterpTypeO, NULL, GetInterpTypeStackSize(NULL, InterpTypeO, &dummyAlign));
        INTERP_DUMP("alloc EH clause var %d\n", index);
        index++;
    }
    assert(index == m_varsSize);

    m_totalVarsStackSize = offset;
}

void InterpCompiler::CreateNextLocalVar(int iArgToSet, CORINFO_CLASS_HANDLE argClass, InterpType interpType, int32_t *pOffset, bool pinned)
{
    int32_t align;
    int32_t size = GetInterpTypeStackSize(argClass, interpType, &align);

    new (&m_pVars[iArgToSet]) InterpVar(interpType, argClass, size);

    m_pVars[iArgToSet].global = true;
    m_pVars[iArgToSet].ILGlobal = true;
    m_pVars[iArgToSet].size = size;
    *pOffset = ALIGN_UP_TO(*pOffset, align);
    m_pVars[iArgToSet].offset = *pOffset;
    m_pVars[iArgToSet].pinned = pinned;
    *pOffset += size;
}

// Create finally call island basic blocks for all try regions with finally clauses that the leave exits.
// That means when the leaveOffset is inside the try region and the target is outside of it.
// These finally call island blocks are used for non-exceptional finally execution.
// The linked list of finally and catch call island blocks is stored in the pLeaveChainIslandBB field of the finally / catch basic block.
// The pLeaveChainIslandBB in the actual island block points to the outer try region's finally call island block / outer catch region's catch call island block.
void InterpCompiler::CreateLeaveChainIslandBasicBlocks(CORINFO_METHOD_INFO* methodInfo, int32_t leaveOffset, InterpBasicBlock* pLeaveTargetBB)
{
    bool firstLeaveChainIsland = true;
    InterpBasicBlock* pInnerLeaveChainIslandBB = NULL;
    for (unsigned int i = 0; i < getEHcount(methodInfo); i++)
    {
        bool isFinallyCallIsland = false;
        CORINFO_EH_CLAUSE clause;
        getEHinfo(methodInfo, i, &clause);

        // Check IL correctness for filter clauses
        if (clause.Flags == CORINFO_EH_CLAUSE_FILTER && (uint32_t)leaveOffset >= clause.FilterOffset && (uint32_t)leaveOffset < clause.HandlerOffset)
        {
            if ((uint32_t)pLeaveTargetBB->ilOffset < clause.FilterOffset || (uint32_t)pLeaveTargetBB->ilOffset >= clause.HandlerOffset)
            {
                BADCODE("Leave out of filter clause is not allowed");
            }
        }

        if (clause.Flags == CORINFO_EH_CLAUSE_FINALLY)
        {
            // Only try regions in which the leave instruction is located are considered.
            if ((uint32_t)leaveOffset < clause.TryOffset || (uint32_t)leaveOffset >= (clause.TryOffset + clause.TryLength))
            {
                continue;
            }

            // If the leave target is inside the try region, we don't need to create a finally call island block.
            if ((uint32_t)pLeaveTargetBB->ilOffset >= clause.TryOffset && (uint32_t)pLeaveTargetBB->ilOffset < (clause.TryOffset + clause.TryLength))
            {
                continue;
            }

            isFinallyCallIsland = true;
        }
        else if ((clause.Flags == CORINFO_EH_CLAUSE_NONE) || (clause.Flags & CORINFO_EH_CLAUSE_FILTER) != 0)
        {
            // This is a catch
            // If the leave instruction is outside of this catch handler, there is nothing to do for this catch
            if ((uint32_t)leaveOffset < clause.HandlerOffset || (uint32_t)leaveOffset >= (clause.HandlerOffset + clause.HandlerLength))
            {
                continue;
            }

            // If the leave target is inside the catch region, there is nothing more to do for this catch
            if ((uint32_t)pLeaveTargetBB->ilOffset >= clause.HandlerOffset && (uint32_t)pLeaveTargetBB->ilOffset < (clause.HandlerOffset + clause.HandlerLength))
            {
                continue;
            }
        }
        else
        {
            assert(clause.Flags == CORINFO_EH_CLAUSE_FAULT);
            continue;
        }

        // We have found a leave that goes out of a try region with a finally or out of a catch handler

        InterpBasicBlock* pHandlerBB = GetBB(clause.HandlerOffset);
        InterpBasicBlock* pLeaveChainIslandBB = NULL;

        InterpBasicBlock** ppLastBBNext = &pHandlerBB->pLeaveChainIslandBB;
        while (*ppLastBBNext != NULL)
        {
            if ((*ppLastBBNext)->pLeaveTargetBB == pLeaveTargetBB)
            {
                // We already have finally call island block for the leave target
                pLeaveChainIslandBB = (*ppLastBBNext);
                break;
            }
            ppLastBBNext = &((*ppLastBBNext)->pNextBB);
        }

        if (pLeaveChainIslandBB == NULL)
        {
            pLeaveChainIslandBB = AllocBB(clause.HandlerOffset);
            pLeaveChainIslandBB->pLeaveTargetBB = pLeaveTargetBB;
            pLeaveChainIslandBB->isLeaveChainIsland = true;
            *ppLastBBNext = pLeaveChainIslandBB;
        }

        pLeaveChainIslandBB->isFinallyCallIsland = isFinallyCallIsland;

        if (pInnerLeaveChainIslandBB != NULL)
        {
            pInnerLeaveChainIslandBB->pLeaveChainIslandBB = pLeaveChainIslandBB;
        }
        pInnerLeaveChainIslandBB = pLeaveChainIslandBB;

        if (firstLeaveChainIsland)
        {
            // The leaves table entry points to the first finally call island block
            firstLeaveChainIsland = false;

            LeavesTableEntry leavesEntry;
            leavesEntry.ilOffset = leaveOffset;
            leavesEntry.pLeaveChainIslandBB = pLeaveChainIslandBB;
            m_leavesTable.Add(leavesEntry);
        }
    }
}

void InterpCompiler::CreateBasicBlocks(CORINFO_METHOD_INFO* methodInfo)
{
    int32_t codeSize = getILCodeSize(methodInfo);
    uint8_t *codeStart = getILCode(methodInfo);
    const uint8_t *codeEnd = codeStart + codeSize;
    const uint8_t *ip = codeStart;

    m_ppOffsetToBB = getAllocator(IMK_BasicBlock).allocateZeroed<InterpBasicBlock*>(codeSize + 1);
    GetBB(0);

    while (ip < codeEnd)
    {
        int32_t insOffset = (int32_t)(ip - codeStart);
        OPCODE opcode = CEEDecodeOpcode(&ip);
        OPCODE_FORMAT opArgs = g_CEEOpArgs[opcode];
        int32_t target;
        InterpBasicBlock *pTargetBB;

        switch (opArgs)
        {
        case InlineNone:
            ip++;
            if (opcode == CEE_RET)
            {
                if ((m_isSynchronized || m_isAsyncMethodWithContextSaveRestore) && insOffset < m_ILCodeSizeFromILHeader)
                {
                    // This is a ret instruction coming from the initial IL of a synchronized or async method.
                    CreateLeaveChainIslandBasicBlocks(methodInfo, insOffset, GetBB(m_synchronizedOrAsyncPostFinallyOffset));
                }

                // The instruction AFTER a ret is always a different basic block if it exists.
                GetBB((int32_t)(ip - codeStart));
            }
            break;
        case InlineString:
        case InlineType:
        case InlineField:
        case InlineMethod:
        case InlineTok:
        case InlineSig:
        case ShortInlineR:
        case InlineI:
            ip += 5;
            break;
        case InlineVar:
            ip += 3;
            break;
        case ShortInlineVar:
        case ShortInlineI:
            ip += 2;
            break;
        case ShortInlineBrTarget:
            target = insOffset + 2 + (int8_t)ip [1];
            if (target >= codeSize)
                BADCODE("ShortInlineBrTarget out of bounds");
            pTargetBB = GetBB(target);
            if (opcode == CEE_LEAVE_S)
            {
                CreateLeaveChainIslandBasicBlocks(methodInfo, insOffset, pTargetBB);
            }
            ip += 2;
            GetBB((int32_t)(ip - codeStart));
            break;
        case InlineBrTarget:
            target = insOffset + 5 + getI4LittleEndian(ip + 1);
            if (target >= codeSize)
                BADCODE("Branch target out of bounds");
            pTargetBB = GetBB(target);
            if (opcode == CEE_LEAVE)
            {
                CreateLeaveChainIslandBasicBlocks(methodInfo, insOffset, pTargetBB);
            }
            ip += 5;
            GetBB((int32_t)(ip - codeStart));
            break;
        case InlineSwitch: {
            uint32_t n = getI4LittleEndian(ip + 1);
            ip += 5;
            insOffset += 5 + 4 * n;
            target = insOffset;
            if (target >= codeSize)
                BADCODE("Switch instruction is too big");
            GetBB(target);
            for (uint32_t i = 0; i < n; i++)
            {
                target = insOffset + getI4LittleEndian(ip);
                if (target >= codeSize)
                    BADCODE("Switch target out of bounds");
                GetBB(target);
                ip += 4;
            }
            GetBB((int32_t)(ip - codeStart));
            break;
        }
        case InlineR:
        case InlineI8:
            ip += 9;
            break;
        default:
            assert(0);
        }
        if (opcode == CEE_THROW || opcode == CEE_ENDFINALLY || opcode == CEE_RETHROW || opcode == CEE_JMP)
            GetBB((int32_t)(ip - codeStart));
    }
}

void InterpCompiler::InitializeClauseBuildingBlocks(CORINFO_METHOD_INFO* methodInfo)
{
    int32_t codeSize = getILCodeSize(methodInfo);
    uint8_t *codeStart = getILCode(methodInfo);
    uint8_t *codeEnd = codeStart + codeSize;

    for (unsigned int i = 0; i < getEHcount(methodInfo); i++)
    {
        CORINFO_EH_CLAUSE clause;
        getEHinfo(methodInfo, i, &clause);

        if ((codeStart + clause.TryOffset) > codeEnd ||
                (codeStart + clause.TryOffset + clause.TryLength) > codeEnd)
        {
            BADCODE("Invalid try region in EH clause");
        }

        InterpBasicBlock* pTryBB = GetBB(clause.TryOffset);

        if ((codeStart + clause.HandlerOffset) > codeEnd ||
                (codeStart + clause.HandlerOffset + clause.HandlerLength) > codeEnd)
        {
            BADCODE("Invalid handler region in EH clause");
        }

        InterpBasicBlock* pHandlerBB = GetBB(clause.HandlerOffset);

        // Find and mark all basic blocks that are part of the handler region.
        for (uint32_t j = clause.HandlerOffset; j < (clause.HandlerOffset + clause.HandlerLength); j++)
        {
            InterpBasicBlock* pBB = m_ppOffsetToBB[j];
            if (pBB != NULL && pBB->clauseType == BBClauseNone)
            {
                if ((clause.Flags == CORINFO_EH_CLAUSE_NONE) || (clause.Flags == CORINFO_EH_CLAUSE_FILTER))
                {
                    pBB->clauseType = BBClauseCatch;
                }
                else
                {
                    assert((clause.Flags == CORINFO_EH_CLAUSE_FINALLY) || (clause.Flags == CORINFO_EH_CLAUSE_FAULT));
                    pBB->clauseType = BBClauseFinally;
                }
            }
        }

        if (clause.Flags == CORINFO_EH_CLAUSE_FILTER)
        {
            // Filter offsets refer to the original IL, not any synthesized epilogue.
            if (clause.FilterOffset >= static_cast<uint32_t>(m_ILCodeSizeFromILHeader))
                BADCODE("Invalid filter region in EH clause");

            // The filter funclet is always stored right before its handler funclet.
            // So the filter end offset is equal to the start offset of the handler funclet.
            InterpBasicBlock* pFilterBB = GetBB(clause.FilterOffset);
            pFilterBB->isFilterOrCatchFuncletEntry = true;
            pFilterBB->clauseVarIndex = m_clauseVarsIndex + i;

            // Initialize the filter stack state. It initially contains the exception object.
            pFilterBB->stackHeight = 1;
            pFilterBB->pStackState = new (getAllocator(IMK_StackInfo)) StackInfo(StackTypeO, NULL, pFilterBB->clauseVarIndex);

            // Find and mark all basic blocks that are part of the filter region.
            for (uint32_t j = clause.FilterOffset; j < clause.HandlerOffset; j++)
            {
                InterpBasicBlock* pBB = m_ppOffsetToBB[j];
                if (pBB != NULL && pBB->clauseType == BBClauseNone)
                {
                    pBB->clauseType = BBClauseFilter;
                }
            }
        }
        else if (clause.Flags == CORINFO_EH_CLAUSE_FINALLY|| clause.Flags == CORINFO_EH_CLAUSE_FAULT)
        {
            InterpBasicBlock* pFinallyBB = GetBB(clause.HandlerOffset);

            // Initialize finally handler stack state to empty.
            pFinallyBB->stackHeight = 0;
        }

        if (clause.Flags == CORINFO_EH_CLAUSE_NONE || clause.Flags == CORINFO_EH_CLAUSE_FILTER)
        {
            InterpBasicBlock* pCatchBB = GetBB(clause.HandlerOffset);
            pCatchBB->isFilterOrCatchFuncletEntry = true;
            pCatchBB->clauseVarIndex = m_clauseVarsIndex + i;

            // Initialize the catch / filtered handler stack state. It initially contains the exception object.
            pCatchBB->stackHeight = 1;
            pCatchBB->pStackState = new (getAllocator(IMK_StackInfo)) StackInfo(StackTypeO, NULL, pCatchBB->clauseVarIndex);
        }
    }

    // Now that we have classified all the basic blocks, we can set the clause type for the finally call / catch leave island blocks.
    // We set it to the same type as the basic block after the finally / catch handler.
    for (unsigned int i = 0; i < getEHcount(methodInfo); i++)
    {
        CORINFO_EH_CLAUSE clause;
        getEHinfo(methodInfo, i, &clause);

        InterpBasicBlock* pFinallyBB = GetBB(clause.HandlerOffset);

        InterpBasicBlock* pLeaveChainIslandBB = pFinallyBB->pLeaveChainIslandBB;
        while (pLeaveChainIslandBB != NULL)
        {
            InterpBasicBlock* pAfterFinallyBB = m_ppOffsetToBB[clause.HandlerOffset + clause.HandlerLength];
            assert(pAfterFinallyBB != NULL);
            pLeaveChainIslandBB->clauseType = pAfterFinallyBB->clauseType;
            pLeaveChainIslandBB = pLeaveChainIslandBB->pNextBB;
        }
    }
}

void InterpCompiler::EmitBranchToBB(InterpOpcode opcode, InterpBasicBlock *pTargetBB)
{
    EmitBBEndVarMoves(pTargetBB);
    InitBBStackState(pTargetBB);

    AddIns(opcode);
    m_pLastNewIns->info.pTargetBB = pTargetBB;
}

// Emit a loop safepoint and, when enabled, a profiler sampling point
void InterpCompiler::EmitLoopSafepoint()
{
    AddIns(INTOP_SAFEPOINT);
#ifdef PERFTRACING_DISABLE_THREADS
    if (m_emitSamplingProfiler)
        AddIns(INTOP_PROF_SAMPLEPOINT);
#endif // PERFTRACING_DISABLE_THREADS
}

// ilOffset represents relative branch offset
void InterpCompiler::EmitBranch(InterpOpcode opcode, int32_t ilOffset)
{
    int32_t target = (int32_t)(m_ip - m_pILCode) + ilOffset;
    if (target < 0 || target >= m_ILCodeSize)
        BADCODE("code jumps to outer space");

    // Back edge, including a branch to itself, emit safepoint
    if (ilOffset <= 0)
        EmitLoopSafepoint();

    InterpBasicBlock *pTargetBB = m_ppOffsetToBB[target];
    if (pTargetBB == NULL)
        BADCODE("code jumps to invalid offset");

    if (ilOffset <= 0)
        pTargetBB->isBackwardBranchTarget = true;

    EmitBranchToBB(opcode, pTargetBB);
}

void InterpCompiler::EmitOneArgBranch(InterpOpcode opcode, int32_t ilOffset, int insSize)
{
    CHECK_STACK(1);
    StackType argType = (m_pStackPointer[-1].GetStackType() == StackTypeO || m_pStackPointer[-1].GetStackType() == StackTypeByRef) ? StackTypeI : m_pStackPointer[-1].GetStackType();
    // offset the opcode to obtain the type specific I4/I8/R4/R8 variant.
    InterpOpcode opcodeArgType = (InterpOpcode)(opcode + argType - StackTypeI4);
    m_pStackPointer--;
    if (ilOffset)
    {
        EmitBranch(opcodeArgType, ilOffset + insSize);
        m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
    }
    else
    {
        AddIns(INTOP_NOP);
    }
}

// Determines whether I4 to I8 promotion should use zero-extension (for unsigned operations)
// or sign-extension (for signed operations), based on the opcode.
InterpOpcode InterpOpForWideningArgForImplicitUpcast(InterpOpcode opcode)
{
    switch (opcode)
    {
        case INTOP_BNE_UN_I4:
        case INTOP_BLE_UN_I4:
        case INTOP_BLT_UN_I4:
        case INTOP_BGE_UN_I4:
        case INTOP_BGT_UN_I4:
        case INTOP_ADD_OVF_UN_I4:
        case INTOP_SUB_OVF_UN_I4:
        case INTOP_MUL_OVF_UN_I4:
            return INTOP_CONV_U8_U4;
        default:
            return INTOP_CONV_I8_I4;
    }
}

void InterpCompiler::EmitTwoArgBranch(InterpOpcode opcode, int32_t ilOffset, int insSize)
{
    CHECK_STACK(2);
    StackType argType1 = (m_pStackPointer[-1].GetStackType() == StackTypeO || m_pStackPointer[-1].GetStackType() == StackTypeByRef) ? StackTypeI : m_pStackPointer[-1].GetStackType();
    StackType argType2 = (m_pStackPointer[-2].GetStackType() == StackTypeO || m_pStackPointer[-2].GetStackType() == StackTypeByRef) ? StackTypeI : m_pStackPointer[-2].GetStackType();

    // Since branch opcodes only compare args of the same type, handle implicit conversions before
    // emitting the conditional branch
    if (argType1 == StackTypeI4 && argType2 == StackTypeI8)
    {
        EmitConv(m_pStackPointer - 1, StackTypeI8, InterpOpForWideningArgForImplicitUpcast(opcode));
        argType1 = StackTypeI8;
    }
    else if (argType1 == StackTypeI8 && argType2 == StackTypeI4)
    {
        EmitConv(m_pStackPointer - 2, StackTypeI8, InterpOpForWideningArgForImplicitUpcast(opcode));
    }
    else if (argType1 == StackTypeR4 && argType2 == StackTypeR8)
    {
        EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
        argType1 = StackTypeR8;
    }
    else if (argType1 == StackTypeR8 && argType2 == StackTypeR4)
    {
        EmitConv(m_pStackPointer - 2, StackTypeR8, INTOP_CONV_R8_R4);
    }
    else if (argType1 != argType2)
    {
        BADCODE("Branch compare args must be of the same type");
    }

    // offset the opcode to obtain the type specific I4/I8/R4/R8 variant.
    InterpOpcode opcodeArgType = (InterpOpcode)(opcode + argType1 - StackTypeI4);
    m_pStackPointer -= 2;

    if (ilOffset)
    {
        EmitBranch(opcodeArgType, ilOffset + insSize);
        m_pLastNewIns->SetSVars2(m_pStackPointer[0].var, m_pStackPointer[1].var);
    }
    else
    {
        AddIns(INTOP_NOP);
    }
}

static inline int32_t GetILArgVar(uint32_t argIndex, uint32_t numArgs)
{
    if (argIndex >= numArgs)
    {
        BADCODE("Invalid argument number");
    }
    return static_cast<int32_t>(argIndex);
}

static inline int32_t GetILLocalVar(uint32_t localIndex, uint32_t numArgs, uint32_t numLocals)
{
    if (localIndex >= numLocals)
    {
        BADCODE("Invalid local number");
    }
    return static_cast<int32_t>(numArgs + localIndex);
}

void InterpCompiler::EmitLoadVar(int32_t var)
{
    InterpType interpType = m_pVars[var].interpType;
    CORINFO_CLASS_HANDLE clsHnd = m_pVars[var].clsHnd;

    if (m_pCBB->clauseType == BBClauseFilter)
    {
        assert(m_pVars[var].ILGlobal);
        AddIns(INTOP_LOAD_FRAMEVAR);
        PushInterpType(InterpTypeI, NULL);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        if (var == 0 && m_shadowCopyOfThisPointerHasVar)
        {
            // When a shadow copy variable exists for `this`, its final offset (either 0 or the shadow slot)
            // is only decided at the end of GenerateCode. Defer resolving m_pVars[0].offset until EmitCodeIns.
            assert(interpType == InterpTypeO);
            m_pStackPointer--;
            AddIns(INTOP_LDIND_THIS_OFFSET);
            m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
            PushInterpType(interpType, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        }
        else
        {
            EmitLdind(interpType, clsHnd, m_pVars[var].offset);
        }
        return;
    }

    int32_t size = m_pVars[var].size;

    if (interpType == InterpTypeVT)
        PushTypeVT(clsHnd, size);
    else
        PushInterpType(interpType, clsHnd);

    AddIns(InterpGetMovForType(interpType, true));
    m_pLastNewIns->SetSVar(var);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
    if (interpType == InterpTypeVT)
        m_pLastNewIns->data[0] = size;
}

void InterpCompiler::EmitStoreVar(int32_t var)
{
    // Check for the unusual case of storing to the this pointer variable within a generic method which uses the this pointer as a generic context arg
    if (var == 0 && m_shadowCopyOfThisPointerHasVar)
    {
        m_shadowCopyOfThisPointerActuallyNeeded = true;
    }

    InterpType interpType = m_pVars[var].interpType;
    CHECK_STACK(1);

    if (m_pCBB->clauseType == BBClauseFilter)
    {
        AddIns(INTOP_LOAD_FRAMEVAR);
        PushInterpType(InterpTypeI, NULL);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        EmitStind(interpType, m_pVars[var].clsHnd, m_pVars[var].offset, true /* reverseSVarOrder */, false /* enableImplicitArgConversionRules */);
        return;
    }

#ifdef TARGET_64BIT
    // nint and int32 can be used interchangeably. Add implicit conversions.
    if (m_pStackPointer[-1].GetStackType() == StackTypeI4 && g_stackTypeFromInterpType[interpType] == StackTypeI8)
        EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_I4);
#endif
    if (m_pStackPointer[-1].GetStackType() == StackTypeR4 && g_stackTypeFromInterpType[interpType] == StackTypeR8)
        EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
    else if (m_pStackPointer[-1].GetStackType() == StackTypeR8 && g_stackTypeFromInterpType[interpType] == StackTypeR4)
        EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_R8);

    m_pStackPointer--;
    AddIns(InterpGetMovForType(interpType, false));
    m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
    m_pLastNewIns->SetDVar(var);
    if (interpType == InterpTypeVT)
        m_pLastNewIns->data[0] = m_pVars[var].size;
}

void InterpCompiler::EmitLeave(int32_t ilOffset, int32_t target)
{
    if (target < 0 || target >= m_ILCodeSize)
    {
        BADCODE("Invalid leave target");
    }
    InterpBasicBlock *pTargetBB = m_ppOffsetToBB[target];

    // Mark a backward leave target as a loop head here, while pTargetBB is still the real IL block: below it
    // may be redirected to a finally call island, which shares its IL offset with another block.
    if (target <= ilOffset && pTargetBB != NULL)
        pTargetBB->isBackwardBranchTarget = true;

    if (target <= ilOffset)
        EmitLoopSafepoint();

    m_pStackPointer = m_pStackBase;

    // The leave will jump:
    // * directly to its target if it doesn't jump out of any try regions with finally.
    // * to a finally call island of the first try region with finally that it jumps out of.

    for (int i = 0; i < m_leavesTable.GetSize(); i++)
    {
        if (m_leavesTable.Get(i).ilOffset == ilOffset)
        {
            // There is a finally call island for this leave, so we will jump to it
            // instead of the target. The chain of these islands will end up on
            // the target in the end.
            // NOTE: we need to use basic block to branch and not an IL offset extracted
            // from the building block, because the finally call islands share the same IL
            // offset with another block of original code in front of which it is injected.
            // The EmitBranch would to that block instead of the finally call island.
            pTargetBB = m_leavesTable.Get(i).pLeaveChainIslandBB;
            break;
        }
    }

    if (pTargetBB == NULL)
    {
        NO_WAY("Leave target basic block does not exist");
    }

    // When the first island is a catch leave island, the leave exits that catch here: INTOP_LEAVE_CATCH ends the
    // catch funclet and the execution resumes after the catch at the island. The island is outside the catch's own
    // try region and inside every try region that encloses it, so a thread abort raised again at the resume point
    // reaches the handlers of the enclosing try regions. Otherwise, emit a plain branch to the island or the target.
    bool isCatchLeave = pTargetBB->isLeaveChainIsland && !pTargetBB->isFinallyCallIsland;
    EmitBranchToBB(isCatchLeave ? INTOP_LEAVE_CATCH : INTOP_BR, pTargetBB);
}

void InterpCompiler::EmitBinaryArithmeticOp(int32_t opBase)
{
    CHECK_STACK(2);
    StackType type1 = m_pStackPointer[-2].GetStackType();
    StackType type2 = m_pStackPointer[-1].GetStackType();

    // ECMA-335 III.1.5 Tables III.2 and III.7 allow byref operands only for add/sub and their unsigned
    // overflow checking variants. The signed overflow checking variants reject byrefs.
    bool isByRefCompatibleAdd = (opBase == INTOP_ADD_I4) || (opBase == INTOP_ADD_OVF_UN_I4);
    bool isByRefCompatibleSub = (opBase == INTOP_SUB_I4) || (opBase == INTOP_SUB_OVF_UN_I4);

    if (isByRefCompatibleSub && type1 == StackTypeByRef && type2 == StackTypeByRef)
    {
        // This case (byref - byref) should not be converted to StackTypeI.
    }
    else
    {
        if (type1 == StackTypeByRef)
        {
            m_pStackPointer[-2].BashStackTypeToI_ForLocalVariableAddress();
            type1 = m_pStackPointer[-2].GetStackType();
        }
        if (type2 == StackTypeByRef)
        {
            m_pStackPointer[-1].BashStackTypeToI_ForLocalVariableAddress();
            type2 = m_pStackPointer[-1].GetStackType();
        }
    }

    StackType typeRes;

    if (isByRefCompatibleAdd && (type1 == StackTypeByRef || type2 == StackTypeByRef))
    {
        if (type1 == type2)
            INVALID_CODE_RET_VOID;
        if (type1 == StackTypeByRef)
        {
            if (type2 == StackTypeI4)
            {
#ifdef TARGET_64BIT
                EmitConv(m_pStackPointer - 1, StackTypeI8, InterpOpForWideningArgForImplicitUpcast((InterpOpcode)opBase));
                type2 = StackTypeI8;
#endif
                typeRes = StackTypeByRef;
            }
            else if (type2 == StackTypeI)
            {
                typeRes = StackTypeByRef;
            }
            else
            {
                INVALID_CODE_RET_VOID;
            }
        }
        else
        {
            // type2 == StackTypeByRef
            if (type1 == StackTypeI4)
            {
#ifdef TARGET_64BIT
                EmitConv(m_pStackPointer - 2, StackTypeI8, InterpOpForWideningArgForImplicitUpcast((InterpOpcode)opBase));
                type1 = StackTypeI8;
#endif
                typeRes = StackTypeByRef;
            }
            else if (type1 == StackTypeI)
            {
                typeRes = StackTypeByRef;
            }
            else
            {
                INVALID_CODE_RET_VOID;
            }
        }
    }
    else if (isByRefCompatibleSub && ((type1 == StackTypeByRef) || (type2 == StackTypeByRef)))
    {
        if (type2 == StackTypeI4)
        {
#ifdef TARGET_64BIT
            EmitConv(m_pStackPointer - 1, StackTypeI8, InterpOpForWideningArgForImplicitUpcast((InterpOpcode)opBase));
            type2 = StackTypeI8;
#endif
            typeRes = StackTypeByRef;
        }
        else if (type2 == StackTypeI)
        {
            typeRes = StackTypeByRef;
        }
        else if (type2 == StackTypeByRef)
        {
            typeRes = StackTypeI;
        }
        else
        {
            INVALID_CODE_RET_VOID;
        }
    }
    else
    {
        if (type1 == StackTypeI8 && type2 == StackTypeI4)
        {
            EmitConv(m_pStackPointer - 1, StackTypeI8, InterpOpForWideningArgForImplicitUpcast((InterpOpcode)opBase));
            type2 = StackTypeI8;
        }
        else if (type1 == StackTypeI4 && type2 == StackTypeI8)
        {
            EmitConv(m_pStackPointer - 2, StackTypeI8, InterpOpForWideningArgForImplicitUpcast((InterpOpcode)opBase));
            type1 = StackTypeI8;
        }
        if (type1 == StackTypeR8 && type2 == StackTypeR4)
        {
            EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
            type2 = StackTypeR8;
        }
        else if (type1 == StackTypeR4 && type2 == StackTypeR8)
        {
            EmitConv(m_pStackPointer - 2, StackTypeR8, INTOP_CONV_R8_R4);
            type1 = StackTypeR8;
        }
        if (type1 != type2)
            INVALID_CODE_RET_VOID;

        typeRes = type1;
    }

    // The argument opcode is for the base _I4 instruction. Depending on the type of the result
    // we compute the specific variant, _I4/_I8/_R4 or R8.
    int32_t typeOffset = ((typeRes == StackTypeByRef) ? StackTypeI : typeRes) - StackTypeI4;
    int32_t finalOpcode = opBase + typeOffset;

    m_pStackPointer -= 2;
    AddIns(finalOpcode);
    m_pLastNewIns->SetSVars2(m_pStackPointer[0].var, m_pStackPointer[1].var);
    PushStackType(typeRes, NULL);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
}

void InterpCompiler::EmitUnaryArithmeticOp(int32_t opBase)
{
    CHECK_STACK(1);
    m_pStackPointer[-1].BashStackTypeToI_ForLocalVariableAddress();
    StackType stackType = m_pStackPointer[-1].GetStackType();
    int32_t finalOpcode = opBase + (stackType - StackTypeI4);

    if (stackType == StackTypeByRef || stackType == StackTypeO)
        INVALID_CODE_RET_VOID;
    if (opBase == INTOP_NOT_I4 && (stackType != StackTypeI4 && stackType != StackTypeI8))
        INVALID_CODE_RET_VOID;

    m_pStackPointer--;
    AddIns(finalOpcode);
    m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
    PushStackType(stackType, NULL);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
}

void InterpCompiler::EmitShiftOp(int32_t opBase)
{
    CHECK_STACK(2);
    m_pStackPointer[-1].BashStackTypeToI_ForLocalVariableAddress();
    m_pStackPointer[-2].BashStackTypeToI_ForLocalVariableAddress();
    StackType stackType = m_pStackPointer[-2].GetStackType();
    StackType shiftAmountType = m_pStackPointer[-1].GetStackType();
    int32_t typeOffset = stackType - StackTypeI4;
    int32_t finalOpcode = opBase + typeOffset;

    if ((stackType != StackTypeI4 && stackType != StackTypeI8) ||
            (shiftAmountType != StackTypeI4 && shiftAmountType != StackTypeI))
        INVALID_CODE_RET_VOID;

    m_pStackPointer -= 2;
    AddIns(finalOpcode);
    m_pLastNewIns->SetSVars2(m_pStackPointer[0].var, m_pStackPointer[1].var);
    PushStackType(stackType, NULL);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
}

void InterpCompiler::EmitCompareOp(int32_t opBase)
{
    CHECK_STACK(2);
    if (m_pStackPointer[-1].GetStackType() == StackTypeO || m_pStackPointer[-1].GetStackType() == StackTypeByRef)
    {
        AddIns(opBase + StackTypeI - StackTypeI4);
    }
    else
    {
        if (m_pStackPointer[-1].GetStackType() == StackTypeR4 && m_pStackPointer[-2].GetStackType() == StackTypeR8)
            EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
        if (m_pStackPointer[-1].GetStackType() == StackTypeR8 && m_pStackPointer[-2].GetStackType() == StackTypeR4)
            EmitConv(m_pStackPointer - 2, StackTypeR8, INTOP_CONV_R8_R4);

#ifdef TARGET_64BIT
        // Support comparisons between I and I4 by inserting an implicit conversion to I8
        if (m_pStackPointer[-1].GetStackType() == StackTypeI4 && m_pStackPointer[-2].GetStackType() == StackTypeI8)
            EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_I4);
        if (m_pStackPointer[-1].GetStackType() == StackTypeI8 && m_pStackPointer[-2].GetStackType() == StackTypeI4)
            EmitConv(m_pStackPointer - 2, StackTypeI8, INTOP_CONV_I8_I4);
#endif
        AddIns(opBase + m_pStackPointer[-1].GetStackType() - StackTypeI4);
    }
    m_pStackPointer -= 2;
    m_pLastNewIns->SetSVars2(m_pStackPointer[0].var, m_pStackPointer[1].var);
    PushStackType(StackTypeI4, NULL);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
}

void* InterpCompiler::GetDataItemAtIndex(int32_t index)
{
    if (index < 0 || index >= m_dataItems.GetSize())
    {
        assert(!"Invalid data item index");
        return NULL;
    }
    return m_dataItems.Get(index);
}

void* InterpCompiler::GetAddrOfDataItemAtIndex(int32_t index)
{
    if (index < 0 || index >= m_dataItems.GetSize())
    {
        assert(!"Invalid data item index");
        return NULL;
    }
    return (void*)&m_dataItems.GetUnderlyingArray()[index];
}

int32_t InterpCompiler::GetMethodDataItemIndex(CORINFO_METHOD_HANDLE mHandle)
{
    return GetDataItemIndex((void*)mHandle);
}

int32_t InterpCompiler::GetDataForHelperFtn(CorInfoHelpFunc ftn)
{
    // Interpreter-TODO: Find an existing data item index for this helper if possible and reuse it
    CORINFO_CONST_LOOKUP ftnLookup;
    m_compHnd->getHelperFtn(ftn, &ftnLookup, nullptr);

#ifdef DEBUG
    if (!PointerInNameMap(ftnLookup.addr))
    {
        const char* name = CorInfoHelperToName(ftn);
        if (name)
            AddPointerToNameMap(ftnLookup.addr, name);
    }
#endif

    static_assert(sizeof(InterpHelperData) == sizeof(int32_t), "InterpHelperData must be the same size as an int32_t");

    InterpHelperData result{};
    result.accessType = ftnLookup.accessType;
    int32_t dataItemIndex = GetDataItemIndex(ftnLookup.addr);
    result.addressDataItemIndex = dataItemIndex;

    if (((int32_t)result.addressDataItemIndex != dataItemIndex) || ((InfoAccessType)result.accessType != ftnLookup.accessType))
        NO_WAY("Over/underflow in GetDataForHelperFtn");

    int32_t packed;
    memcpy(&packed, &result, sizeof(result));
    return packed;
}

static int32_t GetLdindForType(InterpType interpType)
{
    switch (interpType)
    {
        case InterpTypeI1: return INTOP_LDIND_I1;
        case InterpTypeU1: return INTOP_LDIND_U1;
        case InterpTypeI2: return INTOP_LDIND_I2;
        case InterpTypeU2: return INTOP_LDIND_U2;
        case InterpTypeI4: return INTOP_LDIND_I4;
        case InterpTypeI8: return INTOP_LDIND_I8;
        case InterpTypeR4: return INTOP_LDIND_R4;
        case InterpTypeR8: return INTOP_LDIND_R8;
        case InterpTypeO: return INTOP_LDIND_I;
        case InterpTypeVT: return INTOP_LDIND_VT;
        case InterpTypeByRef: return INTOP_LDIND_I;
        default:
            assert(0);
    }
    return -1;
}

static int32_t GetRetForType(InterpType interpType)
{
    switch (interpType)
    {
        case InterpTypeI1: return INTOP_RET_I1;
        case InterpTypeU1: return INTOP_RET_U1;
        case InterpTypeI2: return INTOP_RET_I2;
        case InterpTypeU2: return INTOP_RET_U2;
        default: return INTOP_RET;
    }
}

static bool DoesValueTypeContainGCRefs(COMP_HANDLE compHnd, CORINFO_CLASS_HANDLE clsHnd)
{
    unsigned size = compHnd->getClassSize(clsHnd);
    // getClassGClayout assumes it's given a buffer of exactly this size
    unsigned maxGcPtrs = (size + sizeof(void *) - 1) / sizeof(void *);
    BYTE *gcLayout = (BYTE *)alloca(maxGcPtrs + 1);
    uint32_t numGCRefs = compHnd->getClassGClayout(clsHnd, gcLayout);

    return numGCRefs > 0;
}

void InterpCompiler::ConvertFloatingPointStackEntryToStackType(StackInfo* entry, StackType type)
{
    if (entry->GetStackType() != type)
    {
        if (entry->GetStackType() != StackTypeR4 && entry->GetStackType() != StackTypeR8)
            NO_WAY("ConvertFloatingPointStackEntryToStackType: entry is not floating point");

        if (type == StackTypeR8 && entry->GetStackType() == StackTypeR4)
        {
            EmitConv(entry, StackTypeR8, INTOP_CONV_R8_R4);
        }
        else if (type == StackTypeR4 && entry->GetStackType() == StackTypeR8)
        {
            EmitConv(entry, StackTypeR4, INTOP_CONV_R4_R8);
        }
    }
}

const CORINFO_OBJECT_HANDLE NO_OBJECT_HANDLE = nullptr;

void InterpCompiler::EmitPushSyncObject()
{
    if (m_compHnd->getMethodAttribs(m_methodHnd) & CORINFO_FLG_STATIC)
    {
        CORINFO_LOOKUP_KIND kind;
        m_compHnd->getLocationOfThisType(m_methodHnd, &kind);

        if (!kind.needsRuntimeLookup)
        {
            CORINFO_OBJECT_HANDLE ptr = m_compHnd->getRuntimeTypePointer(m_classHnd);
            if (ptr != NO_OBJECT_HANDLE)
            {
                PushInterpType(InterpTypeO, NULL);
                AddIns(INTOP_LDPTR);
                m_pLastNewIns->data[0] = GetDataItemIndex(ptr);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            }
            else
            {
                CORINFO_GENERICHANDLE_RESULT classHandleValue;
                classHandleValue.handleType = CORINFO_HANDLETYPE_CLASS;
                classHandleValue.compileTimeHandle = CORINFO_GENERIC_HANDLE(m_classHnd);
                classHandleValue.lookup.runtimeLookup = { 0 };
                classHandleValue.lookup.lookupKind.needsRuntimeLookup = false;
                classHandleValue.lookup.constLookup.accessType = IAT_VALUE;
                classHandleValue.lookup.constLookup.addr = (void*)m_classHnd;

                EmitPushHelperCall(CORINFO_HELP_GETSYNCFROMCLASSHANDLE, classHandleValue, StackTypeO, NULL);
            }
        }
        else
        {
            int32_t classHandleVar = -1;
            assert(m_paramArgIndex != -1);

            switch (kind.runtimeLookupKind)
            {
                case CORINFO_LOOKUP_THISOBJ:
                {
                    NO_WAY("Should never get this for static method.");
                    break;
                }

                case CORINFO_LOOKUP_CLASSPARAM:
                {
                    // In this case, the hidden param is the class handle.
                    classHandleVar = m_paramArgIndex;
                    break;
                }

                case CORINFO_LOOKUP_METHODPARAM:
                {
                    AddIns(INTOP_CALL_HELPER_P_S);
                    m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_GETCLASSFROMMETHODPARAM);
                    m_pLastNewIns->SetSVar(getParamArgIndex());
                    PushInterpType(InterpTypeI, NULL);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                    classHandleVar = m_pStackPointer[-1].var;
                    m_pStackPointer--;
                    break;
                }

                default:
                {
                    NO_WAY("Unknown LOOKUP_KIND");
                    break;
                }
            }

            assert(classHandleVar != -1);

            // Given the class handle, get the pointer to the Monitor.
            AddIns(INTOP_CALL_HELPER_P_S);
            m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_GETSYNCFROMCLASSHANDLE);
            m_pLastNewIns->SetSVar(classHandleVar);
            PushInterpType(InterpTypeO, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        }
    }
    else
    {
        assert(m_shadowCopyOfThisPointerHasVar);
        assert(m_shadowThisVar != -1);

        AddIns(INTOP_NULLCHECK);
        m_pLastNewIns->SetSVar(m_shadowThisVar);
        EmitLoadVar(m_shadowThisVar);
    }
}


bool InterpCompiler::EmitNamedIntrinsicCall(NamedIntrinsic ni, bool nonVirtualCall, CORINFO_CLASS_HANDLE clsHnd, CORINFO_METHOD_HANDLE method, CORINFO_SIG_INFO sig)
{
    bool mustExpand = (method == m_methodHnd) && nonVirtualCall;
    if (!mustExpand && (ni == NI_Illegal))
        return false;

    switch (ni)
    {
        case NI_System_Runtime_CompilerServices_AsyncHelpers_Await:
        case NI_System_Threading_Tasks_Task_ConfigureAwait:
        case NI_System_Threading_Tasks_ValueTask__ctor:
        case NI_System_Threading_Tasks_ValueTask_AsTask:
        case NI_System_Threading_Tasks_ValueTask_1__ctor:
        case NI_System_Threading_Tasks_ValueTask_1_AsTask:
            // These should never be expanded here. They are simply needed for recognition elsewhere.
            return false;
        case NI_System_Runtime_CompilerServices_AsyncHelpers_AsyncSuspend:
            if (!m_methodInfo->args.isAsyncCall())
            {
                BADCODE("AsyncSuspend should only be used in async methods");
            }
            AddIns(INTOP_SET_CONTINUATION);
            m_pLastNewIns->SetSVar(m_pStackPointer[-1].var);
            m_pStackPointer--;
            AddIns(INTOP_RET_EXISTING_CONTINUATION);
            return true;
        case NI_System_Runtime_CompilerServices_AsyncHelpers_TailAwait:
            if ((m_methodInfo->options & CORINFO_ASYNC_SAVE_CONTEXTS) != 0)
            {
                BADCODE("TailAwait is not supported in async methods that capture contexts");
            }
            m_nextAwaitIsTail = true;
            return true;
        case NI_System_Runtime_CompilerServices_AsyncHelpers_AsyncCallContinuation:
            if (m_methodInfo->args.isAsyncCall())
            {
                BADCODE("AsyncCallContinuation should not be used in async methods");
            }
            AddIns(INTOP_GET_CONTINUATION);
            PushStackType(StackTypeO, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            return true;

        case NI_IsSupported_False:
        case NI_IsSupported_True:
            AddIns(INTOP_LDC_I4);
            m_pLastNewIns->data[0] = ni == NI_IsSupported_True;
            PushStackType(StackTypeI4, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            return true;

        case NI_PRIMITIVE_ConvertToIntegerNative:
        {
            CHECK_STACK(1);
            InterpType targetType = GetInterpType(sig.retType);
            CORINFO_ARG_LIST_HANDLE args;
            args = sig.args;
            CORINFO_CLASS_HANDLE argClsHnd;
            CorInfoType sourceCorElementType = strip(m_compHnd->getArgType(&sig, args, &argClsHnd));
            InterpType sourceType;
            if (sourceCorElementType == CORINFO_TYPE_FLOAT)
            {
                sourceType = InterpTypeR4;
            }
            else if (sourceCorElementType == CORINFO_TYPE_DOUBLE)
            {
                sourceType = InterpTypeR8;
            }
            else
            {
                NO_WAY("ConvertToIntegerNative: source type is not floating point");
            }

            if (g_stackTypeFromInterpType[targetType] != StackTypeI4 &&
                g_stackTypeFromInterpType[targetType] != StackTypeI8)
            {
                // The intrinsic is must expand only when the target type is primitive. For other types (e.g. int128),
                // use the compiled method.
                return false;
            }

            InterpOpcode convOp;

            // Interpreter-TODO: In theory this should use the "native" variants of the conversion opcodes which are likely faster
            // than the ones with cross-platform consistent behavior; however, that is quite a lot of new opcodes for probably little gain, so
            // for now we just use the consistent ones like normal conversions.
            switch (sig.retType)
            {
                case CORINFO_TYPE_INT:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_I4_R4 : INTOP_CONV_I4_R8; break;
                case CORINFO_TYPE_UINT:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_U4_R4 : INTOP_CONV_U4_R8; break;
                case CORINFO_TYPE_LONG:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_I8_R4 : INTOP_CONV_I8_R8; break;
                case CORINFO_TYPE_ULONG:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_U8_R4 : INTOP_CONV_U8_R8; break;
                case CORINFO_TYPE_SHORT:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_I2_R4 : INTOP_CONV_I2_R8; break;
                case CORINFO_TYPE_CHAR:
                case CORINFO_TYPE_USHORT:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_U2_R4 : INTOP_CONV_U2_R8; break;
                case CORINFO_TYPE_BYTE:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_I1_R4 : INTOP_CONV_I1_R8; break;
                case CORINFO_TYPE_UBYTE:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_U1_R4 : INTOP_CONV_U1_R8; break;
#ifdef TARGET_64BIT
                case CORINFO_TYPE_NATIVEINT:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_I8_R4 : INTOP_CONV_I8_R8; break;
                case CORINFO_TYPE_NATIVEUINT:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_U8_R4 : INTOP_CONV_U8_R8; break;
#else
                case CORINFO_TYPE_NATIVEINT:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_I4_R4 : INTOP_CONV_I4_R8; break;
                case CORINFO_TYPE_NATIVEUINT:
                    convOp = (sourceType == InterpTypeR4) ? INTOP_CONV_U4_R4 : INTOP_CONV_U4_R8; break;
#endif
                default:
                    goto FAIL_TO_EXPAND_INTRINSIC;
            }

            EmitConv(m_pStackPointer - 1, g_stackTypeFromInterpType[targetType], convOp);
            return true;
        }

        case NI_System_Math_MinNative:
        case NI_System_Math_MaxNative:
        {
            CHECK_STACK(2);
            CorInfoType elementType = sig.retType;
            if (elementType != CORINFO_TYPE_FLOAT && elementType != CORINFO_TYPE_DOUBLE)
            {
                goto FAIL_TO_EXPAND_INTRINSIC;
            }
            InterpType type = GetInterpType(elementType);
            ConvertFloatingPointStackEntryToStackType(&m_pStackPointer[-2], g_stackTypeFromInterpType[type]);
            ConvertFloatingPointStackEntryToStackType(&m_pStackPointer[-1], g_stackTypeFromInterpType[type]);

            int32_t left = m_pStackPointer[-2].var;
            int32_t right = m_pStackPointer[-1].var;
            m_pStackPointer -= 2;
            int32_t opcode;
            if (elementType == CORINFO_TYPE_FLOAT)
            {
                opcode = ni == NI_System_Math_MaxNative ? INTOP_MAX_NATIVE_R4 : INTOP_MIN_NATIVE_R4;
            }
            else
            {
                opcode = ni == NI_System_Math_MaxNative ? INTOP_MAX_NATIVE_R8 : INTOP_MIN_NATIVE_R8;
            }
            AddIns(opcode);
            m_pLastNewIns->SetSVars2(left, right);
            PushInterpType(type, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            return true;
        }

        case NI_System_Math_MultiplyAddEstimate:
        {
            CHECK_STACK(3);
            InterpType estimateType = GetInterpType(sig.retType);
            if (estimateType != InterpTypeR4 && estimateType != InterpTypeR8)
            {
                goto FAIL_TO_EXPAND_INTRINSIC;
            }
            ConvertFloatingPointStackEntryToStackType(&m_pStackPointer[-1], g_stackTypeFromInterpType[estimateType]);
            ConvertFloatingPointStackEntryToStackType(&m_pStackPointer[-2], g_stackTypeFromInterpType[estimateType]);
            ConvertFloatingPointStackEntryToStackType(&m_pStackPointer[-3], g_stackTypeFromInterpType[estimateType]);

            int32_t mulA = m_pStackPointer[-3].var;
            int32_t mulB = m_pStackPointer[-2].var;
            int32_t addC = m_pStackPointer[-1].var;
            m_pStackPointer -= 3;

            AddIns(estimateType == InterpTypeR4 ? INTOP_MUL_R4 : INTOP_MUL_R8);
            m_pLastNewIns->SetSVars2(mulA, mulB);
            PushInterpType(estimateType, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

            int32_t mulTemp = m_pStackPointer[-1].var;
            m_pStackPointer--;

            AddIns(estimateType == InterpTypeR4 ? INTOP_ADD_R4 : INTOP_ADD_R8);
            m_pLastNewIns->SetSVars2(mulTemp, addC);
            PushInterpType(estimateType, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            return true;
        }
        case NI_System_Math_ReciprocalSqrtEstimate:
            FALLTHROUGH;

        case NI_System_Math_Sqrt:
        {
            CHECK_STACK(1);
            m_pStackPointer--;
            InterpType estimateType = GetInterpType(sig.retType);
            ConvertFloatingPointStackEntryToStackType(&m_pStackPointer[0], g_stackTypeFromInterpType[estimateType]);

            int32_t argumentVar = m_pStackPointer[0].var;
            AddIns(estimateType == InterpTypeR4 ? INTOP_SQRT_R4 : INTOP_SQRT_R8);
            m_pLastNewIns->SetSVar(argumentVar);
            PushInterpType(estimateType, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            if (ni == NI_System_Math_Sqrt)
            {
                return true;
            }
            else
            {
                // This is the ReciprocalSqrtEstimate intrinsic. We need to compute 1.0 / sqrt(x)
                goto RECIPROCAL_ESTIMATE;
            }
        }

        case NI_System_Math_ReciprocalEstimate:
        RECIPROCAL_ESTIMATE:
        {
            CHECK_STACK(1);
            m_pStackPointer--;
            InterpType estimateType = GetInterpType(sig.retType);
            ConvertFloatingPointStackEntryToStackType(&m_pStackPointer[0], g_stackTypeFromInterpType[estimateType]);
            int32_t argumentVar = m_pStackPointer[0].var;

            if (estimateType == InterpTypeR4)
            {
                AddIns(INTOP_LDC_R4);
                PushInterpType(InterpTypeR4, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                float val = 1.0f;
                int32_t val1Float = *(int32_t*)&val;
                m_pLastNewIns->data[0] = val1Float;
            }
            else
            {
                AddIns(INTOP_LDC_R8);
                PushInterpType(InterpTypeR8, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                double val = 1.0;
                int64_t val1Double = *(int64_t*)&val;
                m_pLastNewIns->data[0] = (int32_t)val1Double;
                m_pLastNewIns->data[1] = (int32_t)(val1Double >> 32);
            }
            int32_t oneVar = m_pStackPointer[-1].var;
            m_pStackPointer--;
            AddIns(estimateType == InterpTypeR4 ? INTOP_DIV_R4 : INTOP_DIV_R8);
            m_pLastNewIns->SetSVars2(oneVar, argumentVar);
            PushInterpType(estimateType, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            return true;
        }

        case NI_Throw_PlatformNotSupportedException:
        {
            // This NI is used in places where a method is not supported on the current platform. We
            // need to adjust the IL stack as if the method was actually called, so pop the arguments and push a return value.
            int numArgsFromStack = sig.totalILArgs();
            CHECK_STACK(numArgsFromStack);
            m_pStackPointer -= numArgsFromStack;
            if (sig.retType != CORINFO_TYPE_VOID)
            {
                InterpType retType = GetInterpType(sig.retType);
                CORINFO_CLASS_HANDLE clsHnd = NULL;
                if (sig.retType == CORINFO_TYPE_VALUECLASS)
                {
                    clsHnd = sig.retTypeClass;
                }
                PushInterpType(retType, clsHnd);
                AddIns(INTOP_DEF);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            }

            AddIns(INTOP_THROW_PNSE);
            return true;
        }
        case NI_System_Runtime_CompilerServices_StaticsHelpers_VolatileReadAsByref:
        {
            CHECK_STACK(1);

            m_pStackPointer--;
            int32_t addrVar = m_pStackPointer[0].var;

            InterpType retType = GetInterpType(sig.retType);
            int32_t opcode = GetLdindForType(retType);
            AddIns(opcode);
            m_pLastNewIns->SetSVar(addrVar);

            CORINFO_CLASS_HANDLE clsHnd = NULL;
            if (sig.retType == CORINFO_TYPE_CLASS)
            {
                clsHnd = sig.retTypeClass;
            }
            PushInterpType(retType, clsHnd);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

            // Acquire barrier after the load
            AddIns(INTOP_MEMBAR);
            return true;
        }

        case NI_System_Threading_Interlocked_MemoryBarrier:
        case NI_System_Threading_Volatile_ReadBarrier:
        case NI_System_Threading_Volatile_WriteBarrier:
            AddIns(INTOP_MEMBAR);
            return true;

        case NI_System_Runtime_CompilerServices_RuntimeHelpers_GetMethodTable:
        {
            CHECK_STACK(1);
            m_pStackPointer--;
            AddIns(INTOP_LDIND_I);
            m_pLastNewIns->data[0] = 0;
            m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
            PushStackType(StackTypeI, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            return true;
        }

        case NI_System_Runtime_CompilerServices_RuntimeHelpers_SetNextCallGenericContext:
        {
            CHECK_STACK(1);
            m_pStackPointer--;
            m_nextCallGenericContextVar = m_pStackPointer[0].var;
            return true;
        }

        case NI_System_Runtime_CompilerServices_RuntimeHelpers_SetNextCallAsyncContinuation:
        {
            CHECK_STACK(1);
            m_pStackPointer--;
            m_nextCallAsyncContinuationVar = m_pStackPointer[0].var;
            return true;
        }

        case NI_System_Threading_Interlocked_CompareExchange:
        {
            CHECK_STACK(3);
            InterpType retType = GetInterpType(sig.retType);

            int32_t opcode;
            switch (retType)
            {
                case InterpTypeI1:
                case InterpTypeU1:
                    opcode = INTOP_COMPARE_EXCHANGE_U1;
                    break;
                case InterpTypeI2:
                case InterpTypeU2:
                    opcode = INTOP_COMPARE_EXCHANGE_U2;
                    break;
                case InterpTypeI4:
                    opcode = INTOP_COMPARE_EXCHANGE_I4;
                    break;
                case InterpTypeI8:
                    opcode = INTOP_COMPARE_EXCHANGE_I8;
                    break;
                default:
                    goto FAIL_TO_EXPAND_INTRINSIC;
            }

            AddIns(opcode);
            m_pStackPointer -= 3;

            int32_t addrVar = m_pStackPointer[0].var;
            int32_t valueVar = m_pStackPointer[1].var;
            int32_t comparandVar = m_pStackPointer[2].var;

            PushInterpType(retType, nullptr);
            m_pLastNewIns->SetSVars3(addrVar, valueVar, comparandVar);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

            switch (retType)
            {
                case InterpTypeI1:
                    // The exchange returns the original value as an U1 zero extended to U4, but we need to return it as an I4
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I1_I4);
                    break;
                case InterpTypeI2:
                    // The exchange returns the original value as an U2 zero extended to U4, but we need to return it as an I4
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I2_I4);
                    break;
                default:
                    // Nothing is needed
                    break;
            }
            return true;
        }

        case NI_System_Threading_Interlocked_Exchange:
        {
            CHECK_STACK(2);
            InterpType retType = GetInterpType(sig.retType);

            int32_t opcode;
            switch (retType)
            {
                case InterpTypeI1:
                case InterpTypeU1:
                    opcode = INTOP_EXCHANGE_U1;
                    break;
                case InterpTypeI2:
                case InterpTypeU2:
                    opcode = INTOP_EXCHANGE_U2;
                    break;
                case InterpTypeI4:
                    opcode = INTOP_EXCHANGE_I4;
                    break;
                case InterpTypeI8:
                    opcode = INTOP_EXCHANGE_I8;
                    break;
                default:
                    goto FAIL_TO_EXPAND_INTRINSIC;
            }

            AddIns(opcode);
            m_pStackPointer -= 2;

            int32_t addrVar = m_pStackPointer[0].var;
            int32_t valueVar = m_pStackPointer[1].var;

            PushInterpType(retType, nullptr);
            m_pLastNewIns->SetSVars2(addrVar, valueVar);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

            switch (retType)
            {
                case InterpTypeI1:
                    // The exchange returns the original value as an U1 zero extended to U4, but we need to return it as an I4
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I1_I4);
                    break;
                case InterpTypeI2:
                    // The exchange returns the original value as an U2 zero extended to U4, but we need to return it as an I4
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I2_I4);
                    break;
                default:
                    // Nothing is needed
                    break;
            }
            return true;
        }

        case NI_System_Threading_Interlocked_ExchangeAdd:
        {
            CHECK_STACK(2);
            InterpType retType = GetInterpType(sig.retType);

            int32_t opcode;
            switch (retType)
            {
                case InterpTypeI4:
                    opcode = INTOP_EXCHANGEADD_I4;
                    break;
                case InterpTypeI8:
                    opcode = INTOP_EXCHANGEADD_I8;
                    break;
                default:
                    goto FAIL_TO_EXPAND_INTRINSIC;
            }

            AddIns(opcode);
            m_pStackPointer -= 2;

            int32_t addrVar = m_pStackPointer[0].var;
            int32_t valueVar = m_pStackPointer[1].var;

            PushInterpType(retType, nullptr);
            m_pLastNewIns->SetSVars2(addrVar, valueVar);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            return true;
        }

        case NI_System_Runtime_CompilerServices_RuntimeHelpers_IsRuntimeAsync:
        {
            int32_t result = m_methodInfo->args.isAsyncCall() ? 1 : 0;

            AddIns(INTOP_LDC_I4);
            m_pLastNewIns->data[0] = result;

            PushInterpType(InterpTypeI4, nullptr);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

            return true;
        }

        case NI_System_Runtime_CompilerServices_RuntimeHelpers_IsReferenceOrContainsReferences:
        {
            CORINFO_CLASS_HANDLE clsHnd = sig.sigInst.methInst[0];
            bool isValueType = (m_compHnd->getClassAttribs(clsHnd) & CORINFO_FLG_VALUECLASS) != 0;
            bool hasGCRefs = false;

            if (isValueType)
            {
                hasGCRefs = DoesValueTypeContainGCRefs(m_compHnd, clsHnd);
            }

            int32_t result = (!isValueType || hasGCRefs) ? 1 : 0;

            AddIns(INTOP_LDC_I4);
            m_pLastNewIns->data[0] = result;

            PushInterpType(InterpTypeI4, nullptr);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

            return true;
        }
        case NI_System_Runtime_InteropService_MemoryMarshal_GetArrayDataReference:
        {
            if (sig.sigInst.methInstCount != 1)
            {
                goto FAIL_TO_EXPAND_INTRINSIC;
            }
            CHECK_STACK(1);

            m_pStackPointer--;
            int32_t arrayVar = m_pStackPointer[0].var;

            AddIns(INTOP_NULLCHECK);
            m_pLastNewIns->SetSVar(arrayVar);

            AddIns(INTOP_ADD_P_IMM);
            m_pLastNewIns->SetSVar(arrayVar);
            m_pLastNewIns->data[0] = OFFSETOF__CORINFO_Array__data;

            PushInterpType(InterpTypeByRef, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

            return true;
        }

        case NI_System_Threading_Thread_FastPollGC:
            AddIns(INTOP_SAFEPOINT);
            return true;

        case NI_System_Type_GetTypeFromHandle:
        case NI_System_Type_op_Equality:
        case NI_System_Type_op_Inequality:
        case NI_System_Type_get_IsValueType:
            // These intrinsics are handled in the il peeps path, and do not need to produce warnings here.
            return false;

        case NI_System_StubHelpers_NextCallReturnAddress:
            // This intrinsic can only reach here if it is not followed by a POP, and in that case it is not supported by the interpreter.
            // So we must skip compiling it. It should only appear in the case of tail-call stubs, and those are currently only supported by the JIT, so
            // we presumably have a JIT available to implement this intrinsic.
            SKIPCODE("NextCallReturnAddress intrinsic not supported in interpreter when not followed by POP");
            return false;

        default:
        {
            FAIL_TO_EXPAND_INTRINSIC:
#ifdef DEBUG
            if (IsInterpDumpActive() || mustExpand)
            {
                const char* className = NULL;
                const char* namespaceName = NULL;
                const char* methodName = m_compHnd->getMethodNameFromMetadata(method, &className, &namespaceName, NULL, 0);
                printf("WARNING: Intrinsic not implemented in EmitNamedIntrinsicCall: %d (for %s.%s.%s)\n", ni, namespaceName, className, methodName);
            }
#endif
            if (mustExpand)
                NO_WAY("EmitNamedIntrinsicCall not implemented must-expand intrinsic");
            return false;
        }
    }
}

void InterpCompiler::ResolveToken(uint32_t token, CorInfoTokenKind tokenKind, CORINFO_RESOLVED_TOKEN *pResolvedToken)
{
    pResolvedToken->tokenScope = m_compScopeHnd;
    pResolvedToken->tokenContext = METHOD_BEING_COMPILED_CONTEXT();
    pResolvedToken->token = token;
    pResolvedToken->tokenType = tokenKind;
    m_compHnd->resolveToken(pResolvedToken);
}

CORINFO_METHOD_HANDLE InterpCompiler::ResolveMethodToken(uint32_t token)
{
    CORINFO_RESOLVED_TOKEN resolvedToken;

    ResolveToken(token, CORINFO_TOKENKIND_Method, &resolvedToken);

    return resolvedToken.hMethod;
}

CORINFO_CLASS_HANDLE InterpCompiler::ResolveClassToken(uint32_t token)
{
    CORINFO_RESOLVED_TOKEN resolvedToken;

    ResolveToken(token, CORINFO_TOKENKIND_Class, &resolvedToken);

    return resolvedToken.hClass;
}

CORINFO_CLASS_HANDLE InterpCompiler::getClassFromContext(CORINFO_CONTEXT_HANDLE context)
{
    if (context == METHOD_BEING_COMPILED_CONTEXT())
    {
        return m_compHnd->getMethodClass(m_methodHnd); // This really should be just a field access, but we don't have that field in the InterpCompiler now
    }

    if (((SIZE_T)context & CORINFO_CONTEXTFLAGS_MASK) == CORINFO_CONTEXTFLAGS_CLASS)
    {
        return CORINFO_CLASS_HANDLE((SIZE_T)context & ~CORINFO_CONTEXTFLAGS_MASK);
    }
    else
    {
        return m_compHnd->getMethodClass(CORINFO_METHOD_HANDLE((SIZE_T)context & ~CORINFO_CONTEXTFLAGS_MASK));
    }
}

int32_t InterpCompiler::getParamArgIndex()
{
    return m_paramArgIndex;
}

InterpCompiler::InterpEmbedGenericResult InterpCompiler::EmitGenericHandle(CORINFO_RESOLVED_TOKEN* resolvedToken, GenericHandleEmbedOptions options)
{
    CORINFO_GENERICHANDLE_RESULT embedInfo;
    InterpEmbedGenericResult result;
    m_compHnd->embedGenericHandle(resolvedToken, HasFlag(options, GenericHandleEmbedOptions::EmbedParent), m_methodInfo->ftn, &embedInfo);
    if (HasFlag(options, GenericHandleEmbedOptions::VarOnly) || embedInfo.lookup.lookupKind.needsRuntimeLookup)
    {
        result.var = EmitGenericHandleAsVar(embedInfo);
    }
    else
    {
        assert(embedInfo.lookup.constLookup.accessType == IAT_VALUE);
        result.dataItemIndex = GetDataItemIndex(embedInfo.lookup.constLookup.handle);
    }
    return result;
}

InterpCompiler::GenericHandleData InterpCompiler::GenericHandleToGenericHandleData(const CORINFO_GENERICHANDLE_RESULT& embedInfo)
{
    if (embedInfo.lookup.lookupKind.needsRuntimeLookup)
    {
        CORINFO_RUNTIME_LOOKUP_KIND runtimeLookupKind = embedInfo.lookup.lookupKind.runtimeLookupKind;
        InterpGenericLookup runtimeLookup;

        if (runtimeLookupKind == CORINFO_LOOKUP_METHODPARAM)
        {
            runtimeLookup.lookupType = InterpGenericLookupType::Method;
        }
        else if (runtimeLookupKind == CORINFO_LOOKUP_THISOBJ)
        {
            runtimeLookup.lookupType = InterpGenericLookupType::This;
        }
        else
        {
            runtimeLookup.lookupType = InterpGenericLookupType::Class;
        }
        CopyToInterpGenericLookup(&runtimeLookup, &embedInfo.lookup.runtimeLookup);
        return GenericHandleData(getParamArgIndex(), GetDataItemIndex(runtimeLookup));
    }
    else
    {
        return GenericHandleData(GetDataItemIndex(embedInfo.lookup.constLookup.handle));
    }
}

void InterpCompiler::EmitPushHelperCall_2(const CorInfoHelpFunc ftn, const CORINFO_GENERICHANDLE_RESULT& arg1, int arg2, StackType resultStackType, CORINFO_CLASS_HANDLE clsHndStack)
{
    PushStackType(resultStackType, clsHndStack);
    int32_t resultVar = m_pStackPointer[-1].var;

    GenericHandleData handleData = GenericHandleToGenericHandleData(arg1);

    if (handleData.argType == HelperArgType::GenericResolution)
    {
        AddIns(INTOP_CALL_HELPER_P_GS);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(ftn);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVars2(handleData.genericVar, arg2);
        m_pLastNewIns->SetDVar(resultVar);
    }
    else
    {
        AddIns(INTOP_CALL_HELPER_P_PS);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(ftn);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVar(arg2);
        m_pLastNewIns->SetDVar(resultVar);
    }
}

void InterpCompiler::EmitPushUnboxAny(const CORINFO_GENERICHANDLE_RESULT& arg1, int arg2, StackType resultStackType, CORINFO_CLASS_HANDLE clsHndStack)
{
    PushStackType(resultStackType, clsHndStack);
    int32_t resultVar = m_pStackPointer[-1].var;

    PushStackType(StackTypeByRef, NULL);
    int32_t intermediateVar = m_pStackPointer[-1].var;
    m_pStackPointer--;

    GenericHandleData handleData = GenericHandleToGenericHandleData(arg1);

    if (handleData.argType == HelperArgType::GenericResolution)
    {
        AddIns(INTOP_UNBOX_ANY_GENERIC);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_UNBOX);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVars2(handleData.genericVar, arg2);
        m_pLastNewIns->SetDVar(intermediateVar);

        AddIns(INTOP_UNBOX_END_GENERIC);
        m_pLastNewIns->data[0] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVars2(handleData.genericVar, intermediateVar);
        m_pLastNewIns->SetDVar(resultVar);
    }
    else
    {
        AddIns(INTOP_UNBOX_ANY);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_UNBOX);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVar(arg2);
        m_pLastNewIns->SetDVar(intermediateVar);

        AddIns(INTOP_UNBOX_END);
        m_pLastNewIns->data[0] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVar(intermediateVar);
        m_pLastNewIns->SetDVar(resultVar);
    }
}

void InterpCompiler::EmitPushUnboxAnyNullable(const CORINFO_GENERICHANDLE_RESULT& arg1, int arg2, StackType resultStackType, CORINFO_CLASS_HANDLE clsHndStack)
{
    PushStackType(resultStackType, clsHndStack);
    int32_t resultVar = m_pStackPointer[-1].var;

    GenericHandleData handleData = GenericHandleToGenericHandleData(arg1);

    if (handleData.argType == HelperArgType::GenericResolution)
    {
        AddIns(INTOP_CALL_HELPER_V_AGS);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_UNBOX_NULLABLE);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVars2(handleData.genericVar, arg2);
        m_pLastNewIns->SetDVar(resultVar);
    }
    else
    {
        AddIns(INTOP_CALL_HELPER_V_APS);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_UNBOX_NULLABLE);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVar(arg2);
        m_pLastNewIns->SetDVar(resultVar);
    }
}

void InterpCompiler::EmitPushHelperCall_Addr2(const CorInfoHelpFunc ftn, const CORINFO_GENERICHANDLE_RESULT& arg1, int arg2, StackType resultStackType, CORINFO_CLASS_HANDLE clsHndStack)
{
    PushStackType(resultStackType, clsHndStack);
    int32_t resultVar = m_pStackPointer[-1].var;

    GenericHandleData handleData = GenericHandleToGenericHandleData(arg1);

    if (handleData.argType == HelperArgType::GenericResolution)
    {
        AddIns(INTOP_CALL_HELPER_P_GA);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(ftn);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVars2(handleData.genericVar, arg2);
        m_pLastNewIns->SetDVar(resultVar);
    }
    else
    {
        AddIns(INTOP_CALL_HELPER_P_PA);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(ftn);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVar(arg2);
        m_pLastNewIns->SetDVar(resultVar);
    }
}

void InterpCompiler::EmitPushHelperCall(const CorInfoHelpFunc ftn, const CORINFO_GENERICHANDLE_RESULT& arg1, StackType resultStackType, CORINFO_CLASS_HANDLE clsHndStack)
{
    PushStackType(resultStackType, clsHndStack);
    int32_t resultVar = m_pStackPointer[-1].var;

    GenericHandleData handleData = GenericHandleToGenericHandleData(arg1);

    if (handleData.argType == HelperArgType::GenericResolution)
    {
        AddIns(INTOP_CALL_HELPER_P_G);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(ftn);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVar(handleData.genericVar);
        m_pLastNewIns->SetDVar(resultVar);
    }
    else
    {
        AddIns(INTOP_CALL_HELPER_P_P);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(ftn);
        m_pLastNewIns->data[1] = handleData.dataItemIndex;

        m_pLastNewIns->SetDVar(resultVar);
    }
}

void InterpCompiler::EmitPushCORINFO_LOOKUP(const CORINFO_LOOKUP& lookup)
{
    PushStackType(StackTypeI, NULL);
    int32_t resultVar = m_pStackPointer[-1].var;

    CORINFO_RUNTIME_LOOKUP_KIND runtimeLookupKind = lookup.lookupKind.runtimeLookupKind;
    InterpGenericLookup runtimeLookup;
    if (runtimeLookupKind == CORINFO_LOOKUP_METHODPARAM)
    {
        runtimeLookup.lookupType = InterpGenericLookupType::Method;
    }
    else if (runtimeLookupKind == CORINFO_LOOKUP_THISOBJ)
    {
        runtimeLookup.lookupType = InterpGenericLookupType::This;
    }
    else
    {
        runtimeLookup.lookupType = InterpGenericLookupType::Class;
    }
    CopyToInterpGenericLookup(&runtimeLookup, &lookup.runtimeLookup);
    AddIns(INTOP_GENERICLOOKUP);
    m_pLastNewIns->data[0] = GetDataItemIndex(runtimeLookup);

    m_pLastNewIns->SetSVar(getParamArgIndex());
    m_pLastNewIns->SetDVar(resultVar);
}

int32_t InterpCompiler::EmitGenericHandleAsVar(const CORINFO_GENERICHANDLE_RESULT &embedInfo)
{
    PushStackType(StackTypeI, NULL);
    int32_t resultVar = m_pStackPointer[-1].var;
    m_pStackPointer--;

    GenericHandleData handleData = GenericHandleToGenericHandleData(embedInfo);

    if (handleData.argType == HelperArgType::GenericResolution)
    {
        AddIns(INTOP_GENERICLOOKUP);
        m_pLastNewIns->data[0] = handleData.dataItemIndex;

        m_pLastNewIns->SetSVar(handleData.genericVar);
        m_pLastNewIns->SetDVar(resultVar);
    }
    else
    {
        AddIns(INTOP_LDPTR);
        m_pLastNewIns->data[0] = handleData.dataItemIndex;

        m_pLastNewIns->SetDVar(resultVar);
    }

    return resultVar;
}

void InterpCompiler::EmitPushLdvirtftn(int thisVar, CORINFO_RESOLVED_TOKEN* pResolvedToken, CORINFO_CALL_INFO* pCallInfo)
{
    const bool isInterface = (pCallInfo->classFlags & CORINFO_FLG_INTERFACE) == CORINFO_FLG_INTERFACE;

    if ((pCallInfo->methodFlags & CORINFO_FLG_EnC) && !isInterface)
    {
        NO_WAY("Virtual call to a function added via EnC is not supported");
    }

    // Get the exact descriptor for the static callsite
    CORINFO_GENERICHANDLE_RESULT embedInfo;
    m_compHnd->embedGenericHandle(pResolvedToken, true, m_methodInfo->ftn, &embedInfo);
    assert(embedInfo.compileTimeHandle != NULL);
    int32_t typeVar = EmitGenericHandleAsVar(embedInfo);

    m_compHnd->embedGenericHandle(pResolvedToken, false, m_methodInfo->ftn, &embedInfo);
    assert(embedInfo.compileTimeHandle != NULL);
    int32_t methodVar = EmitGenericHandleAsVar(embedInfo);

    CORINFO_METHOD_HANDLE getVirtualFunctionPtrHelper;
    m_compHnd->getHelperFtn(CORINFO_HELP_VIRTUAL_FUNC_PTR, NULL, &getVirtualFunctionPtrHelper);
    assert(getVirtualFunctionPtrHelper != NULL);

    PushInterpType(InterpTypeI, NULL);
    int32_t dVar = m_pStackPointer[-1].var;

    int32_t *callArgs = getAllocator(IMK_CallInfo).allocate<int32_t>(3 + 1);
    callArgs[0] = thisVar;
    callArgs[1] = typeVar;
    callArgs[2] = methodVar;
    callArgs[3] = CALL_ARGS_TERMINATOR;

    AddIns(INTOP_CALL);
    m_pLastNewIns->data[0] = GetMethodDataItemIndex(getVirtualFunctionPtrHelper);
    m_pLastNewIns->SetDVar(dVar);
    m_pLastNewIns->SetSVar(CALL_ARGS_SVAR);
    m_pLastNewIns->flags |= INTERP_INST_FLAG_CALL;
    m_pLastNewIns->info.pCallInfo = new (getAllocator(IMK_CallInfo)) InterpCallInfo();
    m_pLastNewIns->info.pCallInfo->pCallArgs = callArgs;
}

bool InterpCompiler::DisallowTailCall(CORINFO_SIG_INFO* callerSig, CORINFO_SIG_INFO* calleeSig)
{
    // We allow only the return value types to differ between caller and callee as long as their stack types are the same.
    // In principle we could allow more differences (e.g. I8 coercion to I4, or O to I) but for now we keep it simple.
    if (callerSig->retType != calleeSig->retType)
    {
        if (g_stackTypeFromInterpType[GetInterpType(callerSig->retType)] != g_stackTypeFromInterpType[GetInterpType(calleeSig->retType)])
        {
            return true;
        }
    }
    else if (callerSig->retType == CORINFO_TYPE_VALUECLASS && callerSig->retTypeClass != calleeSig->retTypeClass)
    {
        return true;
    }
    if (callerSig->isAsyncCall())
    {
        // Disallow tail calls from async methods for now
        return true;
    }
    if (m_isSynchronized)
    {
        // Disallow tail calls from synchronized methods
        return true;
    }
    if (m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_REVERSE_PINVOKE))
    {
        // Disallow tail calls from reverse pinvoke methods
        return true;
    }
    return false;
}

void InterpCompiler::EmitCalli(bool isTailCall, void* calliCookie, int callIFunctionPointerVar, CORINFO_SIG_INFO* callSiteSig)
{
    AddIns(isTailCall ? INTOP_CALLI_TAIL : INTOP_CALLI);
    m_pLastNewIns->data[0] = GetDataItemIndex(calliCookie);
    // data[1] is set to 1 if the calli is calling a pinvoke, 0 otherwise
    bool suppressGCTransition = false;
    CorInfoCallConv callConv = (CorInfoCallConv)(callSiteSig->callConv & IMAGE_CEE_CS_CALLCONV_MASK);
    bool isPInvoke = (callConv != CORINFO_CALLCONV_DEFAULT && callConv != CORINFO_CALLCONV_VARARG);
    if (isPInvoke)
    {
        if (m_compHnd->pInvokeMarshalingRequired(NULL, callSiteSig))
        {
            // If we remove this restriction, we should handle the track transitions scenario by forcing a 
            // p/invoke marshaling calli stub even when not needed.
            BADCODE("PInvoke marshalling for calli is not supported in interpreted code");
        }
        m_compHnd->getUnmanagedCallConv(nullptr, callSiteSig, &suppressGCTransition);
    }
    m_pLastNewIns->data[1] = (suppressGCTransition ? (int32_t)CalliFlags::SuppressGCTransition : 0) |
                             (isPInvoke ? (int32_t)CalliFlags::PInvoke : 0);
    m_pLastNewIns->SetSVars2(CALL_ARGS_SVAR, callIFunctionPointerVar);
}

void InterpCompiler::EmitCanAccessCallout(CORINFO_RESOLVED_TOKEN *pResolvedToken)
{
    CORINFO_HELPER_DESC calloutHelper;
    CorInfoIsAccessAllowedResult accessAllowed =
        m_compHnd->canAccessClass(pResolvedToken, m_methodHnd, &calloutHelper);

    // Inject call to callsite callout helper
    EmitCallsiteCallout(accessAllowed, &calloutHelper);
}

void InterpCompiler::EmitCallsiteCallout(CorInfoIsAccessAllowedResult accessAllowed, CORINFO_HELPER_DESC* calloutDesc)
{
    if (accessAllowed == CORINFO_ACCESS_ILLEGAL)
    {
        int32_t svars[CORINFO_ACCESS_ALLOWED_MAX_ARGS];

        for (unsigned i = 0; i < calloutDesc->numArgs; i++)
        {
            void *value = NULL;
            void *pValue = NULL;

            switch (calloutDesc->args[i].argType)
            {
                case CORINFO_HELPER_ARG_TYPE_Class:
                    value = (void*)m_compHnd->embedClassHandle(calloutDesc->args[i].classHandle, &pValue);
                    break;
                case CORINFO_HELPER_ARG_TYPE_Method:
                    value = (void*)m_compHnd->embedMethodHandle(calloutDesc->args[i].methodHandle, &pValue);
                    break;
                default:
                    NO_WAY("Callsite callout with unsupported arg type");
            }

            if (value == NULL)
            {
                if (pValue == NULL)
                {
                    NO_WAY("Callsite callout with unsupported arg type");
                }

                AddIns(INTOP_LDPTR);
                m_pLastNewIns->data[0] = GetDataItemIndex(pValue);
                PushInterpType(InterpTypeI, nullptr);
                int tempVar = m_pStackPointer[-1].var;
                m_pLastNewIns->SetDVar(tempVar);

                // Now we generate an LDIND_I to get the actual value out of the ref
                AddIns(INTOP_LDIND_I);
                m_pLastNewIns->data[0] = 0;
                m_pLastNewIns->SetSVar(tempVar);
                m_pStackPointer--;
                PushInterpType(InterpTypeI, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_pStackPointer--;
                svars[i] = m_pStackPointer[0].var;
            }
            else
            {
                AddIns(INTOP_LDPTR);
                m_pLastNewIns->data[0] = GetDataItemIndex(value);
                PushInterpType(InterpTypeI, nullptr);
                svars[i] = m_pStackPointer[-1].var;
                m_pLastNewIns->SetDVar(svars[i]);
                m_pStackPointer--;
            }
        }
        if (calloutDesc->numArgs == 2)
        {
            AddIns(INTOP_CALL_HELPER_V_SS);
            m_pLastNewIns->SetSVars2(svars[0], svars[1]);
        }
        else if (calloutDesc->numArgs == 3)
        {
            AddIns(INTOP_CALL_HELPER_V_SSS);
            m_pLastNewIns->SetSVars3(svars[0], svars[1], svars[2]);
        }
        else
        {
            NO_WAY("Callsite callout with unsupported number of args");
        }
        m_pLastNewIns->data[0] = GetDataForHelperFtn(calloutDesc->helperNum);
    }
}

static OpcodePeepElement peepRuntimeAsyncCall[] = {
    // Call or CallVirt at the start (at offset 0)
    { 5, CEE_CALL },
    { 10, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallConfigureAwaitTask[] = {
    // Call or CallVirt at the start (at offset 0)
    // LDC_I4_0 or LDC_I4_1 goes here (at offset 5)
    { 6, CEE_CALLVIRT},
    { 11, CEE_CALL },
    { 16, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallConfigureAwaitValueTask_L_L[] = {
    // Call or CallVirt at the start (at offset 0)
    { 5, CEE_STLOC},
    { 9, CEE_LDLOCA },
    // LDC_I4_0 or LDC_I4_1 goes here (at offset 13
    { 14, CEE_CALL},
    { 19, CEE_CALL },
    { 24, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallConfigureAwaitValueTask_S_L[] = {
    // Call or CallVirt at the start (at offset 0)
    { 5, CEE_STLOC_S },
    { 7, CEE_LDLOCA },
    // LDC_I4_0 or LDC_I4_1 goes here (at offset 11)
    { 12, CEE_CALL },
    { 17, CEE_CALL },
    { 22, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallConfigureAwaitValueTask_L_S[] = {
    // Call or CallVirt at the start (at offset 0)
    { 5, CEE_STLOC},
    { 9, CEE_LDLOCA_S },
    // LDC_I4_0 or LDC_I4_1 goes here (at offset 11)
    { 12, CEE_CALL},
    { 17, CEE_CALL },
    { 22, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallConfigureAwaitValueTask_S_S[] = {
    // Call or CallVirt at the start (at offset 0)
    { 5, CEE_STLOC_S},
    { 7, CEE_LDLOCA_S },
    // LDC_I4_0 or LDC_I4_1 goes here (at offset 9)
    { 10, CEE_CALL},
    { 15, CEE_CALL },
    { 20, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallConfigureAwaitValueTask_EXACT_S[] = {
    // Call or CallVirt at the start (at offset 0)
    // STLOC_0, STLOC_1, STLOC_2, or STLOC_3 goes here (at offset 5)
    { 6, CEE_LDLOCA_S },
    // LDC_I4_0 or LDC_I4_1 goes here (at offset 8)
    { 9, CEE_CALL},
    { 14, CEE_CALL },
    { 19, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallConfigureAwaitValueTask_EXACT_L[] = {
    // Call or CallVirt at the start (at offset 0)
    // STLOC_0, STLOC_1, STLOC_2, or STLOC_3 goes here (at offset 5)
    { 6, CEE_LDLOCA },
    // LDC_I4_0 or LDC_I4_1 goes here (at offset 10)
    { 11, CEE_CALL},
    { 16, CEE_CALL },
    { 21, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallRetInAsyncVersion[] = {
    // call or callvirt at the start
    { 5, CEE_RET },
    { 6, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallNewobjRetInAsyncVersion[] = {
    // call or callvirt at the start
    { 5, CEE_NEWOBJ },
    { 10, CEE_RET },
    { 11, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallAsTaskRetInAsyncVersion_L_L[] = {
    // call or callvirt at the start
    { 5, CEE_STLOC },
    { 9, CEE_LDLOCA },
    { 13, CEE_CALL },
    { 18, CEE_RET },
    { 19, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallAsTaskRetInAsyncVersion_S_L[] = {
    // call or callvirt at the start
    { 5, CEE_STLOC_S },
    { 7, CEE_LDLOCA },
    { 11, CEE_CALL },
    { 16, CEE_RET },
    { 17, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallAsTaskRetInAsyncVersion_L_S[] = {
    // call or callvirt at the start
    { 5, CEE_STLOC },
    { 9, CEE_LDLOCA_S },
    { 11, CEE_CALL },
    { 16, CEE_RET },
    { 17, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallAsTaskRetInAsyncVersion_S_S[] = {
    // call or callvirt at the start
    { 5, CEE_STLOC_S },
    { 7, CEE_LDLOCA_S },
    { 9, CEE_CALL },
    { 14, CEE_RET },
    { 15, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallAsTaskRetInAsyncVersion_EXACT_L[] = {
    // call or callvirt at the start
    // STLOC_0, STLOC_1, STLOC_2, or STLOC_3 goes here (at offset 5)
    { 6, CEE_LDLOCA },
    { 10, CEE_CALL },
    { 15, CEE_RET },
    { 16, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncCallAsTaskRetInAsyncVersion_EXACT_S[] = {
    // call or callvirt at the start
    // STLOC_0, STLOC_1, STLOC_2, or STLOC_3 goes here (at offset 5)
    { 6, CEE_LDLOCA_S },
    { 8, CEE_CALL },
    { 13, CEE_RET },
    { 14, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepRuntimeAsyncJmpInAsyncVersion[] = {
    { 0, CEE_JMP },
    { 5, CEE_ILLEGAL } // End marker
};

class InterpAsyncCallPeeps
{
    OpcodePeep peepCall = { peepRuntimeAsyncCall, &InterpCompiler::IsRuntimeAsyncCall, &InterpCompiler::ApplyRuntimeAsyncCall, "Call" };
    OpcodePeep peepCallConfigureAwaitTask = { peepRuntimeAsyncCallConfigureAwaitTask, &InterpCompiler::IsRuntimeAsyncCallConfigureAwaitTask, &InterpCompiler::ApplyRuntimeAsyncCall, "CallConfigureAwaitTask" };
    OpcodePeep peepCallConfigureAwaitValueTask_L_L = { peepRuntimeAsyncCallConfigureAwaitValueTask_L_L, &InterpCompiler::IsRuntimeAsyncCallConfigureAwaitValueTask, &InterpCompiler::ApplyRuntimeAsyncCall, "CallConfigureAwaitValueTask_L_L" };
    OpcodePeep peepCallConfigureAwaitValueTask_S_L = { peepRuntimeAsyncCallConfigureAwaitValueTask_S_L, &InterpCompiler::IsRuntimeAsyncCallConfigureAwaitValueTask, &InterpCompiler::ApplyRuntimeAsyncCall, "CallConfigureAwaitValueTask_S_L" };
    OpcodePeep peepCallConfigureAwaitValueTask_L_S = { peepRuntimeAsyncCallConfigureAwaitValueTask_L_S, &InterpCompiler::IsRuntimeAsyncCallConfigureAwaitValueTask, &InterpCompiler::ApplyRuntimeAsyncCall, "CallConfigureAwaitValueTask_L_S" };
    OpcodePeep peepCallConfigureAwaitValueTask_S_S = { peepRuntimeAsyncCallConfigureAwaitValueTask_S_S, &InterpCompiler::IsRuntimeAsyncCallConfigureAwaitValueTask, &InterpCompiler::ApplyRuntimeAsyncCall, "CallConfigureAwaitValueTask_S_S" };
    OpcodePeep peepCallConfigureAwaitValueTask_EXACT_S = { peepRuntimeAsyncCallConfigureAwaitValueTask_EXACT_S, &InterpCompiler::IsRuntimeAsyncCallConfigureAwaitValueTaskExactStLoc, &InterpCompiler::ApplyRuntimeAsyncCall, "CallConfigureAwaitValueTask_EXACT_S" };
    OpcodePeep peepCallConfigureAwaitValueTask_EXACT_L = { peepRuntimeAsyncCallConfigureAwaitValueTask_EXACT_L, &InterpCompiler::IsRuntimeAsyncCallConfigureAwaitValueTaskExactStLoc, &InterpCompiler::ApplyRuntimeAsyncCall, "CallConfigureAwaitValueTask_EXACT_L" };

    OpcodePeep peepCallRetInAsyncVersion = { peepRuntimeAsyncCallRetInAsyncVersion, &InterpCompiler::IsRuntimeAsyncCallRetOrJmpInAsyncVersion, &InterpCompiler::ApplyAsyncVersionPeepSkipToRet, "CallRetInAsyncVersion" };
    OpcodePeep peepCallNewobjRetInAsyncVersion = { peepRuntimeAsyncCallNewobjRetInAsyncVersion, &InterpCompiler::IsRuntimeAsyncCallNewobjRetInAsyncVersion, &InterpCompiler::ApplyAsyncVersionPeepSkipToRet, "CallNewobjRetInAsyncVersion" };
    OpcodePeep peepCallAsTaskRetInAsyncVersion_L_L = { peepRuntimeAsyncCallAsTaskRetInAsyncVersion_L_L, &InterpCompiler::IsRuntimeAsyncCallAsTaskRetInAsyncVersion, &InterpCompiler::ApplyAsyncVersionPeepSkipToRet, "CallAsTaskRetInAsyncVersion_L_L" };
    OpcodePeep peepCallAsTaskRetInAsyncVersion_S_L = { peepRuntimeAsyncCallAsTaskRetInAsyncVersion_S_L, &InterpCompiler::IsRuntimeAsyncCallAsTaskRetInAsyncVersion, &InterpCompiler::ApplyAsyncVersionPeepSkipToRet, "CallAsTaskRetInAsyncVersion_S_L" };
    OpcodePeep peepCallAsTaskRetInAsyncVersion_L_S = { peepRuntimeAsyncCallAsTaskRetInAsyncVersion_L_S, &InterpCompiler::IsRuntimeAsyncCallAsTaskRetInAsyncVersion, &InterpCompiler::ApplyAsyncVersionPeepSkipToRet, "CallAsTaskRetInAsyncVersion_L_S" };
    OpcodePeep peepCallAsTaskRetInAsyncVersion_S_S = { peepRuntimeAsyncCallAsTaskRetInAsyncVersion_S_S, &InterpCompiler::IsRuntimeAsyncCallAsTaskRetInAsyncVersion, &InterpCompiler::ApplyAsyncVersionPeepSkipToRet, "CallAsTaskRetInAsyncVersion_S_S" };
    OpcodePeep peepCallAsTaskRetInAsyncVersion_EXACT_S = { peepRuntimeAsyncCallAsTaskRetInAsyncVersion_EXACT_S, &InterpCompiler::IsRuntimeAsyncCallAsTaskRetInAsyncVersionExact, &InterpCompiler::ApplyAsyncVersionPeepSkipToRet, "CallAsTaskRetInAsyncVersion_EXACT_S" };
    OpcodePeep peepCallAsTaskRetInAsyncVersion_EXACT_L = { peepRuntimeAsyncCallAsTaskRetInAsyncVersion_EXACT_L, &InterpCompiler::IsRuntimeAsyncCallAsTaskRetInAsyncVersionExact, &InterpCompiler::ApplyAsyncVersionPeepSkipToRet, "CallAsTaskRetInAsyncVersion_EXACT_L" };
    OpcodePeep peepJmpInAsyncVersion = { peepRuntimeAsyncJmpInAsyncVersion, &InterpCompiler::IsRuntimeAsyncCallRetOrJmpInAsyncVersion, &InterpCompiler::ApplyRuntimeAsyncCall, "JmpInAsyncVersion" };

public:
    OpcodePeep* Peeps[9] = {
        &peepCall,
        &peepCallConfigureAwaitTask,
        &peepCallConfigureAwaitValueTask_L_L,
        &peepCallConfigureAwaitValueTask_S_L,
        &peepCallConfigureAwaitValueTask_L_S,
        &peepCallConfigureAwaitValueTask_S_S,
        &peepCallConfigureAwaitValueTask_EXACT_S,
        &peepCallConfigureAwaitValueTask_EXACT_L,
        NULL };

    OpcodePeep* AsyncVersionPeeps[10] = {
        &peepCallRetInAsyncVersion,
        &peepCallNewobjRetInAsyncVersion,
        &peepCallAsTaskRetInAsyncVersion_L_L,
        &peepCallAsTaskRetInAsyncVersion_S_L,
        &peepCallAsTaskRetInAsyncVersion_L_S,
        &peepCallAsTaskRetInAsyncVersion_S_S,
        &peepCallAsTaskRetInAsyncVersion_EXACT_S,
        &peepCallAsTaskRetInAsyncVersion_EXACT_L,
        &peepJmpInAsyncVersion,
        NULL };

    bool FindAndApplyPeep(InterpCompiler* compiler, bool isAsyncVersionOfSyncMethod)
    {
#ifdef DEBUG
        if (!InterpConfig.JitOptimizeAwait())
            return false;
#endif // DEBUG
        if (isAsyncVersionOfSyncMethod)
        {
            if (compiler->m_isSynchronized)
            {
                return false;
            }

            return compiler->FindAndApplyPeep(AsyncVersionPeeps);
        }

        return compiler->FindAndApplyPeep(Peeps);
    }
} AsyncCallPeeps;

void InterpCompiler::EmitDup()
{
    CHECK_STACK(1);
    int32_t svar = m_pStackPointer[-1].var;
    InterpType interpType = m_pVars[svar].interpType;
    if (interpType == InterpTypeVT)
    {
        int32_t size = m_pVars[svar].size;
        AddIns(INTOP_MOV_VT);
        m_pLastNewIns->SetSVar(svar);
        PushTypeVT(m_pVars[svar].clsHnd, size);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        m_pLastNewIns->data[0] = size;
    }
    else
    {
        // Use the type of the stack entry rather than the type of its var, since the stack type
        // may have been changed in place (e.g. a byref converted to native int by conv.u).
        AddIns(InterpGetMovForType(interpType, false));
        m_pLastNewIns->SetSVar(svar);
        PushStackType(m_pStackPointer[-1].GetStackType(), m_pStackPointer[-1].clsHnd);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
    }
}

void InterpCompiler::EmitLdftn(CORINFO_RESOLVED_TOKEN* pResolvedToken, bool isVirtual)
{
    if (isVirtual)
    {
        CHECK_STACK(1);
    }

    CORINFO_CALL_INFO callInfo;
    memset(&callInfo, 0, sizeof(callInfo));

    CORINFO_CALLINFO_FLAGS callInfoFlags;
    if (isVirtual)
    {
        callInfoFlags = (CORINFO_CALLINFO_FLAGS)(CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_CALLVIRT | CORINFO_CALLINFO_LDFTN);
    }
    else
    {
        callInfoFlags = (CORINFO_CALLINFO_FLAGS)(CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_LDFTN);
    }
    m_compHnd->getCallInfo(pResolvedToken, m_pConstrainedToken, m_methodInfo->ftn, callInfoFlags, &callInfo);
    m_pConstrainedToken = NULL;

    // This check really only applies to intrinsic Array.Address methods
    if (callInfo.sig.callConv & CORINFO_CALLCONV_PARAMTYPE)
    {
        NO_WAY("Currently do not support LDFTN of Parameterized functions");
    }

    // Inject call to callsite callout helper
    EmitCallsiteCallout(callInfo.accessAllowed, &callInfo.callsiteCalloutHelper);

    if (isVirtual)
    {
        m_pStackPointer--;
        int thisVar = m_pStackPointer[0].var;

        if (!(callInfo.methodFlags & (CORINFO_FLG_FINAL | CORINFO_FLG_STATIC) || !(callInfo.methodFlags & CORINFO_FLG_VIRTUAL)))
        {
            EmitPushLdvirtftn(thisVar, pResolvedToken, &callInfo);
            return;
        }

        // A direct lookup still needs ldvirtftn's null check on the receiver.
        AddIns(INTOP_NULLCHECK);
        m_pLastNewIns->SetSVar(thisVar);
    }

    // Fall through to non-virtual case

    if (callInfo.kind == CORINFO_CALL)
    {
        CORINFO_CONST_LOOKUP embedInfo;
        m_compHnd->getFunctionFixedEntryPoint(callInfo.hMethod, true, &embedInfo);

        switch (embedInfo.accessType)
        {
        case IAT_VALUE:
            AddIns(INTOP_LDPTR);
            break;
        case IAT_PVALUE:
            AddIns(INTOP_LDPTR_DEREF);
            break;
        default:
            assert(!"Unexpected access type for function pointer");
        }
        PushInterpType(InterpTypeI, NULL);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        m_pLastNewIns->data[0] = GetDataItemIndex(embedInfo.handle);
    }
    else
    {
        EmitPushCORINFO_LOOKUP(callInfo.codePointerLookup);
    }
}

void InterpCompiler::EmitLoadPointer(intptr_t ptrValue)
{
    if (sizeof(intptr_t) == 4)
    {
        AddIns(INTOP_LDC_I4);
        m_pLastNewIns->data[0] = (int32_t)ptrValue;
        PushStackType(StackTypeI4, NULL);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
    }
    else
    {
        AddIns(INTOP_LDC_I8);
        m_pLastNewIns->data[0] = (int32_t)(ptrValue & 0xFFFFFFFF);
        m_pLastNewIns->data[1] = (int32_t)((ptrValue >> 32) & 0xFFFFFFFF);
        PushStackType(StackTypeI8, NULL);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
    }
}

void InterpCompiler::CheckForPInvokeThisCallWithNoArgs(CORINFO_SIG_INFO* sigInfo, CORINFO_METHOD_HANDLE methodHnd)
{
    if (sigInfo->numArgs == 0)
    {
        CorInfoCallConv callConv = (CorInfoCallConv)(sigInfo->callConv & IMAGE_CEE_CS_CALLCONV_MASK);
        bool isPInvoke = methodHnd != NULL || (callConv != CORINFO_CALLCONV_DEFAULT && callConv != CORINFO_CALLCONV_VARARG);
        if (isPInvoke)
        {
            bool suppressGCTransition = false;
            CorInfoCallConvExtension unmanagedCallConv = m_compHnd->getUnmanagedCallConv(methodHnd, sigInfo, &suppressGCTransition);
            if (callConvIsInstanceMethodCallConv(unmanagedCallConv))
            {
                BADCODE("thiscall with 0 arguments");
            }
        }
    }
}

void InterpCompiler::EmitCall(CORINFO_RESOLVED_TOKEN* pConstrainedToken, bool readonly, bool tailcall, bool newObj, bool isCalli)
{
    uint32_t token = getU4LittleEndian(m_ip + 1);

    // These are intrinsic tokens used within the interpreter to implement synchronized methods
    if (token == INTERP_CALL_SYNCHRONIZED_MONITOR_EXIT)
    {
        if (!m_isSynchronized)
            NO_WAY("INTERP_CALL_SYNCHRONIZED_MONITOR_EXIT used in a non-synchronized method");

        EmitPushSyncObject();
        int32_t syncObjVar = m_pStackPointer[-1].var;
        m_pStackPointer--;

        AddIns(INTOP_CALL_HELPER_V_SA);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_MON_EXIT);
        m_pLastNewIns->SetSVars2(syncObjVar, m_synchronizedFlagVarIndex);
        m_ip += 5;
        return;
    }
    else if (token == INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC)
    {
        if (!m_isSynchronized && !m_isAsyncMethodWithContextSaveRestore)
            NO_WAY("INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC used in a non-synchronized or async method");

        // Code inside for-loops, for example, is not emitted in the first pass, so we can reach the async
        // epilog with m_synchronizedOrAsyncRetValVarIndex uninitialized.
        CreateSynchronizedRetValVar();

        INTERP_DUMP("INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC with ret val var V%d\n", (int)m_synchronizedOrAsyncRetValVarIndex);
        if (m_synchronizedOrAsyncRetValVarIndex != -1)
        {
            EmitLoadVar(m_synchronizedOrAsyncRetValVarIndex);
        }
        m_ip += 5;
        return;
    }
    else if (token == INTERP_RESTORE_CONTEXTS_FOR_ASYNC_METHOD)
    {
        if (!m_isAsyncMethodWithContextSaveRestore)
        {
            NO_WAY("INTERP_RESTORE_CONTEXTS_FOR_ASYNC_METHOD used in a non-async method");
        }

        AddIns(INTOP_CZERO_I);
        m_pLastNewIns->SetSVar(m_continuationArgIndex);
        PushInterpType(InterpTypeI4, NULL);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        int32_t isResumedArg = m_pStackPointer[-1].var;
        m_pStackPointer--;

        // Create a new dummy var to serve as the dVar of the call
        // FIXME Consider adding special dVar type (ex -1), that is
        // resolved to null offset. The opcode shouldn't really write to it
        PushStackType(StackTypeI4, NULL);
        m_pStackPointer--;
        int32_t dVar = m_pStackPointer[0].var;

        CORINFO_ASYNC_INFO asyncInfo;
        m_compHnd->getAsyncInfo(&asyncInfo);

        AddIns(INTOP_CALL);
        m_pLastNewIns->data[0] = GetMethodDataItemIndex(asyncInfo.restoreContextsMethHnd);
        m_pLastNewIns->SetDVar(dVar);
        m_pLastNewIns->SetSVar(CALL_ARGS_SVAR);

        m_pLastNewIns->flags |= INTERP_INST_FLAG_CALL;
        m_pLastNewIns->info.pCallInfo = new (getAllocator(IMK_CallInfo)) InterpCallInfo();
        int32_t numArgs = 4;
        int32_t *callArgs = getAllocator(IMK_CallInfo).allocate<int32_t>(numArgs + 1);
        callArgs[0] = isResumedArg;
        callArgs[1] = m_threadObjVarIndex;
        callArgs[2] = m_execContextVarIndex;
        callArgs[3] = m_syncContextVarIndex;
        callArgs[4] = CALL_ARGS_TERMINATOR;
        m_pLastNewIns->info.pCallInfo->pCallArgs = callArgs;

        m_ip += 5;
        return;
    }

    bool isVirtual = (*m_ip == CEE_CALLVIRT);
    bool isDelegateInvoke = false;
    bool isJmp = (*m_ip == CEE_JMP);

    CORINFO_RESOLVED_TOKEN resolvedCallToken;
    CORINFO_CALL_INFO callInfo;
    bool doCallInsteadOfNew = false;

    int32_t callIFunctionPointerVar = -1;
    void* calliCookie = NULL;

    ContinuationContextHandling continuationContextHandling = ContinuationContextHandling::None;
    bool isValueTaskAdaptedToTask = false;
    bool isVoidAwait = false;
    bool discardAwaitResult = false;

    if (isCalli)
    {
        // Suppress uninitialized use warning.
        memset(&resolvedCallToken, 0, sizeof(resolvedCallToken));
        memset(&callInfo, 0, sizeof(callInfo));

        resolvedCallToken.token        = token;
        resolvedCallToken.tokenContext = METHOD_BEING_COMPILED_CONTEXT();
        resolvedCallToken.tokenScope   = m_methodInfo->scope;

        m_compHnd->findSig(m_methodInfo->scope, token, METHOD_BEING_COMPILED_CONTEXT(), &callInfo.sig);
        if (callInfo.sig.isVarArg())
        {
            BADCODE("Vararg methods are not supported in interpreted code");
        }

        CheckForPInvokeThisCallWithNoArgs(&callInfo.sig, NULL);

        callIFunctionPointerVar = m_pStackPointer[-1].var;
        m_pStackPointer--;
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
        // Get cookie for unmanaged calli. For managed calli, the cookie will be NULL
        // and the interpreter will resolve the call at runtime from the PortableEntryPoint's MethodDesc.
        CorInfoCallConv callConv = (CorInfoCallConv)(callInfo.sig.callConv & IMAGE_CEE_CS_CALLCONV_MASK);
        bool isUnmanaged = (callConv != CORINFO_CALLCONV_DEFAULT && callConv != CORINFO_CALLCONV_VARARG);
        if (isUnmanaged)
        {
            calliCookie = m_compHnd->GetCookieForInterpreterCalliSig(&callInfo.sig);
        }
#else
        calliCookie = m_compHnd->GetCookieForInterpreterCalliSig(&callInfo.sig);
#endif
        m_ip += 5;
    }
    else
    {
        // We expect state to be reset before we call into peeps
        assert(!m_asyncVersionIsTailCalling);
        assert(!m_isValueTaskAdaptedToTask);

        if (!newObj && m_methodInfo->args.isAsyncCall() && AsyncCallPeeps.FindAndApplyPeep(this, m_isAsyncVersionOfSyncMethod))
        {
            resolvedCallToken = m_resolvedAsyncCallToken;
            continuationContextHandling = m_currentContinuationContextHandling;
            isValueTaskAdaptedToTask = m_isValueTaskAdaptedToTask;
            m_isValueTaskAdaptedToTask = false;
            isVoidAwait = m_isVoidAwait;
            m_isVoidAwait = false;
        }
        else
        {
            ResolveToken(token, newObj ? CORINFO_TOKENKIND_NewObj : CORINFO_TOKENKIND_Method, &resolvedCallToken);
            continuationContextHandling = ContinuationContextHandling::None;
            m_ip += 5;
        }

        if (newObj)
        {
            // The jit is expected to call the getNewHelper api to trigger a set of validations
            bool hasSideEffects = false;
            m_compHnd->getNewHelper(resolvedCallToken.hClass, &hasSideEffects);
        }

        CORINFO_CALLINFO_FLAGS flags = (CORINFO_CALLINFO_FLAGS)(CORINFO_CALLINFO_ALLOWINSTPARAM | CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_DISALLOW_STUB);
        if (isVirtual)
            flags = (CORINFO_CALLINFO_FLAGS)(flags | CORINFO_CALLINFO_CALLVIRT);

        m_compHnd->getCallInfo(&resolvedCallToken, pConstrainedToken, m_methodInfo->ftn, flags, &callInfo);

        discardAwaitResult = isVoidAwait && (callInfo.sig.retType != CORINFO_TYPE_VOID);

        if (continuationContextHandling != ContinuationContextHandling::None && !callInfo.sig.isAsyncCall())
        {
            BADCODE("We're trying to emit an async call, but the async resolved context didn't find one");
        }

        if (callInfo.sig.isVarArg())
        {
            BADCODE("Vararg methods are not supported in interpreted code");
        }

        if (isJmp)
        {
            if (callInfo.sig.numArgs != m_methodInfo->args.numArgs ||
                callInfo.sig.retType != m_methodInfo->args.retType ||
                callInfo.sig.callConv != m_methodInfo->args.callConv)
            {
                BADCODE("Incompatible target for CEE_JMP");
            }
        }

        // Inject call to callsite callout helper
        EmitCallsiteCallout(callInfo.accessAllowed, &callInfo.callsiteCalloutHelper);

        if (callInfo.methodFlags & CORINFO_FLG_INTRINSIC)
        {
            NamedIntrinsic ni = GetNamedIntrinsic(m_compHnd, m_methodHnd, callInfo.hMethod);
            if ((ni == NI_System_StubHelpers_NextCallReturnAddress) && (m_ip[0] == CEE_POP))
            {
                // Call to System.StubHelpers.NextCallReturnAddress followed by CEE_POP is a special case that we handle
                // as a no-op.
                m_ip += 1; // Skip the call and the CEE_POP
                return;
            }

            // If we are being asked explicitly to compile an intrinsic for interpreting, we need to forcibly enable
            //  intrinsics for the recursive call. Otherwise we will just recurse infinitely and overflow stack.
            //  This expansion can produce value that is inconsistent with the value seen by JIT/R2R code that can
            //  cause user code to misbehave. This is by design. One-off method Interpretation is for internal use only.
            bool isMustExpand = (callInfo.hMethod == m_methodHnd) || (
                    ni == NI_System_StubHelpers_NextCallReturnAddress ||
                    ni == NI_System_Runtime_CompilerServices_RuntimeHelpers_SetNextCallGenericContext ||
                    ni == NI_System_Runtime_CompilerServices_RuntimeHelpers_SetNextCallAsyncContinuation ||
                    ni == NI_System_Runtime_CompilerServices_RuntimeHelpers_IsRuntimeAsync ||
                    ni == NI_System_Runtime_CompilerServices_AsyncHelpers_AsyncCallContinuation ||
                    ni == NI_System_Runtime_CompilerServices_AsyncHelpers_AsyncSuspend ||
                    ni == NI_System_Runtime_CompilerServices_AsyncHelpers_TailAwait);
            if ((InterpConfig.InterpMode() == 3) || isMustExpand)
            {
                if (EmitNamedIntrinsicCall(ni, callInfo.kind == CORINFO_CALL, resolvedCallToken.hClass, callInfo.hMethod, callInfo.sig))
                {
                    return;
                }
            }
        }

        if (callInfo.methodFlags & CORINFO_FLG_DELEGATE_INVOKE)
        {
            isDelegateInvoke = true;
        }

        if (callInfo.thisTransform != CORINFO_NO_THIS_TRANSFORM)
        {
            assert(pConstrainedToken != NULL);
            StackInfo *pThisStackInfo = m_pStackPointer - callInfo.sig.numArgs - 1;
            if (callInfo.thisTransform == CORINFO_BOX_THIS)
            {
                CORINFO_GENERICHANDLE_RESULT embedInfo;
                m_compHnd->embedGenericHandle(pConstrainedToken, false, m_methodInfo->ftn, &embedInfo);
                EmitBox(pThisStackInfo, embedInfo, true);
            }
            else
            {
                assert(callInfo.thisTransform == CORINFO_DEREF_THIS);
                AddIns(INTOP_LDIND_I);
                m_pLastNewIns->SetSVar(pThisStackInfo->var);
                m_pLastNewIns->data[0] = 0;
                int32_t var = CreateVarExplicit(InterpTypeO, pConstrainedToken->hClass, INTERP_STACK_SLOT_SIZE);
                new (pThisStackInfo) StackInfo(StackTypeO, pConstrainedToken->hClass, var);
                m_pLastNewIns->SetDVar(pThisStackInfo->var);
            }
        }

#if DEBUG
        if (InterpConfig.InterpHaltOnCall().contains(m_compHnd, resolvedCallToken.hMethod, resolvedCallToken.hClass, nullptr))
            assert(!"HaltOnCall");
#endif
    }

    if (tailcall && (
        DisallowTailCall(&m_methodInfo->args, &callInfo.sig) // Disallow tail-calls for code gen reasons
        || !m_compHnd->canTailCall(m_methodHnd, // Disallow tail calls due to rules specified by the VM
                                   isCalli ? (CORINFO_METHOD_HANDLE)NULL : callInfo.hMethod, // The method we are attempting to call logically
                                   isCalli ? (CORINFO_METHOD_HANDLE)NULL : (callInfo.kind == CORINFO_CALL ? callInfo.hMethod : (CORINFO_METHOD_HANDLE)NULL),
                                   true) // The method we are calling exactly. We only know this if it's a non-virtual call
        || (!isJmp && *m_ip != CEE_RET) // Disallow tailcalls that are not immediately before a ret
        ))
    {
        if (isJmp)
        {
            BADCODE("Incompatible target for CEE_JMP tail call");
        }
        tailcall = false;
    }

    if (newObj && (callInfo.classFlags & CORINFO_FLG_VAROBJSIZE))
    {
        // This is a variable size object which means "System.String".
        // For these, we just call the resolved method directly, but don't actually pass a this pointer to it.
        doCallInsteadOfNew = true;
    }

    bool isPInvoke = callInfo.methodFlags & CORINFO_FLG_PINVOKE;
    bool isMarshaledPInvoke = isPInvoke && m_compHnd->pInvokeMarshalingRequired(callInfo.hMethod, &callInfo.sig);

    if (isPInvoke && m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_PROF_NO_PINVOKE_INLINE))
    {
        // If the method is a pinvoke il stub, we can inline pinvokes
        if (!(m_compHnd->getMethodAttribs(m_methodInfo->ftn) & CORINFO_FLG_PINVOKE))
        {
            // Otherwise, we have to treat it as a marshaled pinvoke
            isMarshaledPInvoke = true;
        }
    }

    if (isPInvoke && !isMarshaledPInvoke)
    {
        CheckForPInvokeThisCallWithNoArgs(&callInfo.sig, callInfo.hMethod);
    }

    // Process sVars
    int numArgsFromStack = callInfo.sig.numArgs + (newObj ? 0 : callInfo.sig.hasImplicitThis());
    int newObjThisArgLocation = newObj && !doCallInsteadOfNew ? 0 : INT_MAX;
    int numArgs = numArgsFromStack + (newObjThisArgLocation == 0);

    int extraParamArgLocation = INT_MAX;
    int continuationArgLocation = INT_MAX;
    if (callInfo.sig.hasTypeArg())
    {
        extraParamArgLocation = callInfo.sig.hasImplicitThis() ? 1 : 0;
        numArgs++;
    }

    if (callInfo.sig.isAsyncCall())
    {
        continuationArgLocation = callInfo.sig.hasTypeArg() ? extraParamArgLocation + 1 : (callInfo.sig.hasThis() ? 1 : 0);
        numArgs++;
    }

    int32_t *callArgs = getAllocator(IMK_CallInfo).allocate<int32_t>(numArgs + 1);
    CORINFO_ARG_LIST_HANDLE args;
    args = callInfo.sig.args;

    if (isJmp)
    {
        assert(tailcall || m_isAsyncVersionOfSyncMethod);
        // CEE_JMP is simulated as a tail call, so we need to load the current method's args
        for (int i = 0; i < numArgsFromStack; i++)
        {
            EmitLoadVar(i);
        }
    }

    for (int iActualArg = 0, iLogicalArg = 0; iActualArg < numArgs; iActualArg++)
    {
        if (iActualArg == extraParamArgLocation)
        {
            // This is the extra type argument, which is not on the logical IL stack
            // Skip it for now. We will fill it in later.
        }
        else if (iActualArg == continuationArgLocation)
        {
            // This is the async continuation argument, which is not on the logical IL stack
            // Skip it for now. We will fill it in later.
        }
        else if (iActualArg == newObjThisArgLocation)
        {
            // This is the newObj arg type argument, which is not on the logical IL stack
            // Skip it for now. We will fill it in later.
        }
        else
        {
            int iCurrentStackArg = iLogicalArg - numArgsFromStack;
            if (iLogicalArg != 0 || !callInfo.sig.hasImplicitThis() || newObj)
            {
                CORINFO_CLASS_HANDLE classHandle;

                // Implement the implicit argument conversion rules of III.1.6
                switch (m_pStackPointer[iCurrentStackArg].GetStackType())
                {
                case StackTypeR4:
                    if (strip(m_compHnd->getArgType(&callInfo.sig, args, &classHandle)) == CORINFO_TYPE_DOUBLE)
                    {
                        EmitConv(m_pStackPointer + iCurrentStackArg, StackTypeR8, INTOP_CONV_R8_R4);
                    }
                    break;
                case StackTypeR8:
                    if (strip(m_compHnd->getArgType(&callInfo.sig, args, &classHandle)) == CORINFO_TYPE_FLOAT)
                    {
                        EmitConv(m_pStackPointer + iCurrentStackArg, StackTypeR4, INTOP_CONV_R4_R8);
                    }
                    break;
                case StackTypeI4:
                    switch (strip(m_compHnd->getArgType(&callInfo.sig, args, &classHandle)))
                    {
#ifdef TARGET_64BIT
                    case CORINFO_TYPE_NATIVEINT:
                    case CORINFO_TYPE_NATIVEUINT:
                        EmitConv(m_pStackPointer + iCurrentStackArg, StackTypeI8, INTOP_CONV_I8_I4); // This subtly differs from the published ECMA spec, and is what is defined in the Ecma-335-Augments.md document
                        break;
#endif // TARGET_64BIT
                    case CORINFO_TYPE_BYTE:
                        EmitConv(m_pStackPointer + iCurrentStackArg, StackTypeI4, INTOP_CONV_I1_I4);
                        break;
                    case CORINFO_TYPE_BOOL:
                    case CORINFO_TYPE_UBYTE:
                        EmitConv(m_pStackPointer + iCurrentStackArg, StackTypeI4, INTOP_CONV_U1_I4);
                        break;
                    case CORINFO_TYPE_SHORT:
                        EmitConv(m_pStackPointer + iCurrentStackArg, StackTypeI4, INTOP_CONV_I2_I4);
                        break;
                    case CORINFO_TYPE_USHORT:
                    case CORINFO_TYPE_CHAR:
                        EmitConv(m_pStackPointer + iCurrentStackArg, StackTypeI4, INTOP_CONV_U2_I4);
                        break;
                    default:
                        // No conversion/extension needed.
                        break;
                    }
                    break;
                    // TODO-Interp, for 64bit Big endian platforms, we may need to implement the
                    // truncation rules for NativeInt/NativeUInt to I4/U4. However, on little-endian
                    // platforms, the interpreter calling convention will naturally produce the
                    // truncation, so there is no additional code necessary.
                default:
                    // No conversion/extension needed.
                    break;
                }
                args = m_compHnd->getArgNext(args);
            }
            callArgs[iActualArg] = m_pStackPointer [iCurrentStackArg].var;
            iLogicalArg++;
        }
    }
    m_pStackPointer -= numArgsFromStack;
    callArgs[numArgs] = CALL_ARGS_TERMINATOR;

    GenericHandleData newObjData;
    int32_t newObjThisVar = -1;
    int32_t newObjDVar = -1;
    InterpType ctorType = InterpTypeO;
    int32_t vtsize = 0;
    bool injectRet = false;

    bool resultIsNewObjToVTWithCopy = false;

    if (newObjThisArgLocation != INT_MAX)
    {
        ctorType = GetInterpType(m_compHnd->asCorInfoType(resolvedCallToken.hClass));
        if (ctorType != InterpTypeO)
        {
            vtsize = m_compHnd->getClassSize(resolvedCallToken.hClass);
            if (ctorType == InterpTypeVT)
            {
                PushTypeVT(resolvedCallToken.hClass, vtsize);
            }
            else
            {
                // For VT types with a specific InterpType, push that instead
                PushInterpType(ctorType, NULL);
            }
            PushInterpType(InterpTypeByRef, NULL);
        }
        else
        {
            PushInterpType(ctorType, resolvedCallToken.hClass);
            PushInterpType(ctorType, resolvedCallToken.hClass);

            CORINFO_GENERICHANDLE_RESULT newObjGenericHandleEmbedInfo;
            m_compHnd->embedGenericHandle(&resolvedCallToken, true, m_methodInfo->ftn, &newObjGenericHandleEmbedInfo);
            newObjData = GenericHandleToGenericHandleData(newObjGenericHandleEmbedInfo);
        }
        newObjDVar = m_pStackPointer[-2].var;
        newObjThisVar = m_pStackPointer[-1].var;
        m_pStackPointer--;
        // Consider this arg as being defined, although newobj defines it
        AddIns(INTOP_DEF);
        m_pLastNewIns->SetDVar(newObjThisVar);

        if (ctorType == InterpTypeVT)
        {
            resultIsNewObjToVTWithCopy = true;
            AllocGlobalVarOffset(newObjDVar);
            m_pVars[newObjDVar].global = true;
            INTERP_DUMP("alloc global var %d to offset %d of size %d\n", newObjDVar, m_pVars[newObjDVar].offset, m_pVars[newObjDVar].size);
        }

        callArgs[newObjThisArgLocation] = newObjThisVar;
    }

    if (extraParamArgLocation != INT_MAX)
    {
        int contextParamVar = -1;

        if (m_nextCallGenericContextVar >= 0)
        {
            contextParamVar = m_nextCallGenericContextVar;
            m_nextCallGenericContextVar = -1;
        }
        else
        {
            // Instantiated generic method
            CORINFO_CONTEXT_HANDLE exactContextHnd = callInfo.contextHandle;
            if (((SIZE_T)exactContextHnd & CORINFO_CONTEXTFLAGS_MASK) == CORINFO_CONTEXTFLAGS_METHOD)
            {
                assert(exactContextHnd != METHOD_BEING_COMPILED_CONTEXT());

                CORINFO_METHOD_HANDLE exactMethodHandle =
                    (CORINFO_METHOD_HANDLE)((SIZE_T)exactContextHnd & ~CORINFO_CONTEXTFLAGS_MASK);
                DeclarePointerIsMethod(exactMethodHandle);

                if (!callInfo.exactContextNeedsRuntimeLookup)
                {
                    PushStackType(StackTypeI, NULL);
                    m_pStackPointer--;
                    contextParamVar = m_pStackPointer[0].var;
                    AddIns(INTOP_LDPTR);
                    m_pLastNewIns->SetDVar(contextParamVar);
                    m_pLastNewIns->data[0] = GetDataItemIndex((void*)exactMethodHandle);
                }
                else
                {
                    contextParamVar = EmitGenericHandle(&resolvedCallToken, GenericHandleEmbedOptions::VarOnly).var;
                }
            }
            // otherwise must be an instance method in a generic struct,
            // a static method in a generic type, or a runtime-generated array method
            else
            {
                assert(((SIZE_T)exactContextHnd & CORINFO_CONTEXTFLAGS_MASK) == CORINFO_CONTEXTFLAGS_CLASS);
                CORINFO_CLASS_HANDLE exactClassHandle = getClassFromContext(exactContextHnd);
                DeclarePointerIsClass(exactClassHandle);

                if ((callInfo.classFlags & CORINFO_FLG_ARRAY) && readonly)
                {
                    PushStackType(StackTypeI, NULL);
                    m_pStackPointer--;
                    contextParamVar = m_pStackPointer[0].var;
                    // We indicate "readonly" to the Address operation by using a null
                    // instParam.
                    AddIns(INTOP_LDPTR);
                    m_pLastNewIns->SetDVar(contextParamVar);
                    m_pLastNewIns->data[0] = GetDataItemIndex(NULL);
                }
                else if (!callInfo.exactContextNeedsRuntimeLookup)
                {
                    PushStackType(StackTypeI, NULL);
                    m_pStackPointer--;
                    contextParamVar = m_pStackPointer[0].var;
                    AddIns(INTOP_LDPTR);
                    m_pLastNewIns->SetDVar(contextParamVar);
                    m_pLastNewIns->data[0] = GetDataItemIndex((void*)exactClassHandle);
                }
                else
                {
                    contextParamVar = EmitGenericHandle(&resolvedCallToken, GenericHandleEmbedOptions::VarOnly | GenericHandleEmbedOptions::EmbedParent).var;
                }
            }
        }
        callArgs[extraParamArgLocation] = contextParamVar;
    }

    if (continuationArgLocation != INT_MAX)
    {
        PushStackType(StackTypeO, NULL);
        m_pStackPointer--;
        int32_t continuationArg = m_pStackPointer[0].var;

        if (m_nextCallAsyncContinuationVar == -1)
        {
            AddIns(INTOP_LDNULL);
            m_pLastNewIns->SetDVar(continuationArg);
        }
        else
        {
            AddIns(INTOP_MOV_P);
            m_pLastNewIns->SetSVar(m_nextCallAsyncContinuationVar);
            m_pLastNewIns->SetDVar(continuationArg);
            m_nextCallAsyncContinuationVar = -1;
        }
        callArgs[continuationArgLocation] = continuationArg;
    }

    // Process dVar
    int32_t dVar;
    if (newObjDVar != -1)
    {
        dVar = newObjDVar;
    }
    else if (doCallInsteadOfNew)
    {
        PushInterpType(InterpTypeO, NULL);
        dVar = m_pStackPointer[-1].var;
    }
    else if (callInfo.sig.retType != CORINFO_TYPE_VOID)
    {
        InterpType interpType = GetInterpType(callInfo.sig.retType);

        if (interpType == InterpTypeVT)
        {
            int32_t size = m_compHnd->getClassSize(callInfo.sig.retTypeClass);
            PushTypeVT(callInfo.sig.retTypeClass, size);
        }
        else
        {
            PushInterpType(interpType, NULL);
        }
        dVar = m_pStackPointer[-1].var;
    }
    else
    {
        // Create a new dummy var to serve as the dVar of the call
        // FIXME Consider adding special dVar type (ex -1), that is
        // resolved to null offset. The opcode shouldn't really write to it
        PushStackType(StackTypeI4, NULL);
        m_pStackPointer--;
        dVar = m_pStackPointer[0].var;
    }

    // Emit call instruction
    switch (callInfo.kind)
    {
        case CORINFO_CALL:
            if (newObj && !doCallInsteadOfNew)
            {
                if (ctorType != InterpTypeO)
                {
                    // If this is a newobj for a value type, we need to call the constructor
                    // and then copy the value type to the stack.
                    AddIns(INTOP_NEWOBJ_VT);
                    m_pLastNewIns->data[1] = (int32_t)ALIGN_UP_TO(vtsize, INTERP_STACK_SLOT_SIZE);
                }
                else
                {
                    if (newObjData.argType == HelperArgType::GenericResolution)
                    {
                        // newobj of type known only through a generic dictionary lookup.
                        AddIns(INTOP_NEWOBJ_GENERIC);
                        m_pLastNewIns->SetSVars2(CALL_ARGS_SVAR, newObjData.genericVar);
                        m_pLastNewIns->data[1] = newObjData.dataItemIndex;
                    }
                    else
                    {
                        // Normal newobj call
                        AddIns(INTOP_NEWOBJ);
                        m_pLastNewIns->data[1] = newObjData.dataItemIndex;
                    }
                }
                m_pLastNewIns->data[0] = GetDataItemIndex(callInfo.hMethod);
            }
            else if ((callInfo.classFlags & CORINFO_FLG_ARRAY) && newObj)
            {
                CORINFO_GENERICHANDLE_RESULT newObjGenericHandleEmbedInfo;
                m_compHnd->embedGenericHandle(&resolvedCallToken, true, m_methodInfo->ftn, &newObjGenericHandleEmbedInfo);
                newObjData = GenericHandleToGenericHandleData(newObjGenericHandleEmbedInfo);

                if (newObjData.argType == HelperArgType::GenericResolution)
                {
                    AddIns(INTOP_NEWMDARR_GENERIC);
                    m_pLastNewIns->SetSVars2(CALL_ARGS_SVAR, newObjData.genericVar);
                    m_pLastNewIns->data[0] = newObjData.dataItemIndex;
                    m_pLastNewIns->data[1] = callInfo.sig.numArgs;
                }
                else
                {
                    AddIns(INTOP_NEWMDARR);
                    DeclarePointerIsClass(resolvedCallToken.hClass);
                    m_pLastNewIns->data[0] = GetDataItemIndex(resolvedCallToken.hClass);
                    m_pLastNewIns->data[1] = callInfo.sig.numArgs;
                }
            }
            else if (isCalli)
            {
                EmitCalli(tailcall, calliCookie, callIFunctionPointerVar, &callInfo.sig);
            }
            else
            {
                // Tail call target needs to be IL
                if (tailcall && isPInvoke && !isMarshaledPInvoke)
                {
                    tailcall = false;
                    // We need to inject ret after a jmp when we can't use a tail call
                    injectRet = isJmp;
                }

                // Normal call
                InterpOpcode opcode;
                if (isDelegateInvoke)
                {
                    assert(!isPInvoke && !isMarshaledPInvoke);
                    if (tailcall)
                        opcode = INTOP_CALLDELEGATE_TAIL;
                    else
                        opcode = INTOP_CALLDELEGATE;
                }
                else if (tailcall)
                {
                    opcode = INTOP_CALL_TAIL;
                }
                else
                {
                    opcode = (isPInvoke && !isMarshaledPInvoke) ? INTOP_CALL_PINVOKE : INTOP_CALL;
                }

                if (callInfo.nullInstanceCheck)
                {
                    // If the call is a normal call, we need to check for null instance
                    // before the call.
                    if (opcode == INTOP_CALL)
                    {
                        // There is an optimized form of this for the INTOP_CALL opcode as it is so very common
                        opcode = INTOP_CALL_NULLCHECK;
                    }
                    else
                    {
                        // Otherwise, insert an explicit null check instruction
                        AddIns(INTOP_NULLCHECK);
                        m_pLastNewIns->SetSVar(callArgs[0]);
                    }
                }
                AddIns(opcode);
                m_pLastNewIns->data[0] = GetMethodDataItemIndex(callInfo.hMethod);
                if (isPInvoke && !isMarshaledPInvoke)
                {
                    CORINFO_CONST_LOOKUP lookup;
                    m_compHnd->getAddressOfPInvokeTarget(callInfo.hMethod, &lookup);
                    m_pLastNewIns->data[1] = GetDataItemIndex(lookup.addr);
                    if (lookup.accessType == IAT_PPVALUE)
                        NO_WAY("IAT_PPVALUE pinvokes not implemented in interpreter");
                    bool suppressGCTransition = false;
                    m_compHnd->getUnmanagedCallConv(callInfo.hMethod, nullptr, &suppressGCTransition);
                    m_pLastNewIns->data[2] =
                        ((lookup.accessType == IAT_PVALUE) ? (int32_t)PInvokeCallFlags::Indirect : 0) |
                        (suppressGCTransition ? (int32_t)PInvokeCallFlags::SuppressGCTransition : 0);
                }
                else if (opcode == INTOP_CALLDELEGATE || opcode == INTOP_CALLDELEGATE_TAIL)
                {
                    int32_t sizeOfArgsUpto16ByteAlignment = 0;
                    int32_t targetArgsSize = 0;
                    bool found16ByteAligned = false;
                    for (int argIndex = 1; argIndex < numArgs; argIndex++)
                    {
                        int32_t argAlignment = INTERP_STACK_SLOT_SIZE;
                        int32_t size = GetInterpTypeStackSize(m_pVars[callArgs[argIndex]].clsHnd, m_pVars[callArgs[argIndex]].interpType, &argAlignment);
                        size = ALIGN_UP_TO(size, INTERP_STACK_SLOT_SIZE);
                        if (!found16ByteAligned)
                        {
                            if (argAlignment == INTERP_STACK_ALIGNMENT)
                            {
                                found16ByteAligned = true;
                            }
                            else
                            {
                                sizeOfArgsUpto16ByteAlignment += size;
                            }
                        }
                        targetArgsSize = ALIGN_UP_TO(targetArgsSize, argAlignment);
                        targetArgsSize += size;
                    }
                    m_pLastNewIns->data[1] = sizeOfArgsUpto16ByteAlignment;
                    m_pLastNewIns->data[2] = targetArgsSize;
                }
            }
            break;

        case CORINFO_CALL_CODE_POINTER:
        {
            if (callInfo.nullInstanceCheck)
            {
                // If the call is a normal call, we need to check for null instance
                // before the call.
                AddIns(INTOP_NULLCHECK);
                m_pLastNewIns->SetSVar(callArgs[0]);
            }

            EmitPushCORINFO_LOOKUP(callInfo.codePointerLookup);
            m_pStackPointer--;
            int codePointerLookupResult = m_pStackPointer[0].var;

#ifdef FEATURE_PORTABLE_ENTRYPOINTS
            calliCookie = NULL;
#else
            calliCookie = m_compHnd->GetCookieForInterpreterCalliSig(&callInfo.sig);
#endif

            EmitCalli(tailcall, calliCookie, codePointerLookupResult, &callInfo.sig);

            // These calli calls cannot be pinvoke calls.
            assert(!((m_pLastNewIns->data[1] & (int32_t)CalliFlags::PInvoke) != 0));
            break;
        }
        case CORINFO_VIRTUALCALL_VTABLE:
        {
            // Traditional virtual call. In theory we could optimize this to using the vtable
            AddIns(tailcall ? INTOP_CALLVIRT_TAIL : INTOP_CALLVIRT);
            m_pLastNewIns->data[0] = GetDataItemIndex(callInfo.hMethod);
            // Reserved slots for caching DispatchToken and its hash
            m_pLastNewIns->data[1] = GetNewDataItemIndex(nullptr);
            int32_t secondCache = GetNewDataItemIndex(nullptr);
#ifdef DEBUG
            assert(secondCache == (m_pLastNewIns->data[1] + 1));
#endif
            break;
        }
        case CORINFO_VIRTUALCALL_LDVIRTFTN:
            if ((callInfo.sig.sigInst.methInstCount != 0) || (m_compHnd->getClassAttribs(m_compHnd->getMethodClass(callInfo.hMethod)) & CORINFO_FLG_SHAREDINST))
            {
                assert(extraParamArgLocation == INT_MAX);
                // We should not have a type argument for the ldvirtftn path since we don't know
                // the exact method to call until the ldvirtftn is resolved, and that only
                // produces a function pointer.

                // We need to copy the this argument to the target function to another var,
                // since var's which are passed to call instructions are destroyed (unless
                // they are global, and there is no reason to promote the this arg to a global)
                AddIns(INTOP_MOV_P);
                m_pLastNewIns->SetSVar(callArgs[0]);
                PushInterpType(InterpTypeO, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                int thisVarForLdvirtftn = m_pStackPointer[-1].var;
                m_pStackPointer--;

                EmitPushLdvirtftn(thisVarForLdvirtftn, &resolvedCallToken, &callInfo);
                m_pStackPointer--;
                int synthesizedLdvirtftnPtrVar = m_pStackPointer[0].var;

#ifdef FEATURE_PORTABLE_ENTRYPOINTS
                calliCookie = NULL;
#else
                calliCookie = m_compHnd->GetCookieForInterpreterCalliSig(&callInfo.sig);
#endif

                EmitCalli(tailcall, calliCookie, synthesizedLdvirtftnPtrVar, &callInfo.sig);
            }
            else
            {
                AddIns(tailcall ? INTOP_CALLVIRT_TAIL : INTOP_CALLVIRT);
                m_pLastNewIns->data[0] = GetDataItemIndex(callInfo.hMethod);
                m_pLastNewIns->data[1] = GetNewDataItemIndex(nullptr);
                int32_t secondCache = GetNewDataItemIndex(nullptr);
#ifdef DEBUG
                assert(secondCache == (m_pLastNewIns->data[1] + 1));
#endif
            }
            break;

        case CORINFO_VIRTUALCALL_STUB:
            // This case should never happen
            assert(!"Unexpected call kind");
        break;
    }

    m_pLastNewIns->SetDVar(dVar);
    m_pLastNewIns->SetSVar(CALL_ARGS_SVAR);

    m_pLastNewIns->flags |= INTERP_INST_FLAG_CALL;
    if (!tailcall && !newObj && !isCalli && callInfo.sig.retType != CORINFO_TYPE_VOID)
        m_pLastNewIns->flags |= INTERP_INST_FLAG_DBG_CALL_INSTRUCTION;
    m_pLastNewIns->info.pCallInfo = new (getAllocator(IMK_CallInfo)) InterpCallInfo();
    m_pLastNewIns->info.pCallInfo->pCallArgs = callArgs;

    if (injectRet)
    {
        // Jmp to PInvoke was converted to normal pinvoke, so we need to inject a ret after the call
        InterpType retType = GetInterpType(m_methodInfo->args.retType);
        switch (retType)
        {
            case InterpTypeVT:
            {
                AddIns(INTOP_RET_VT);
                m_pLastNewIns->SetSVar(dVar);
                m_pLastNewIns->data[0] = m_pVars[dVar].size;
                break;
            }
            case InterpTypeVoid:
                AddIns(INTOP_RET_VOID);
                break;
            default:
                AddIns(GetRetForType(retType));
                m_pLastNewIns->SetSVar(dVar);
                break;
        }
    }

    if (resultIsNewObjToVTWithCopy)
    {
        // For compliance with the exact letter of the ECMA spec, the result of a newobj to a valuetype must be computed
        // by creating an instance of the valuetype, calling the constructor on that instance, and then copying the initialized
        // value to the logical IL stack. This is done in case the constructor for the valuetype exposes the `this` pointer, and
        // then something else captures that this pointer, and mutates the valuetype after the constructor returns. To prevent this
        // from being generally unsafe, we need to make the temporary initial copy of the valuetype to be in a variable which has
        // memory which will always be an instance of the newobj type, and to match RyuJit behavior that it is never possible to modify
        // a valuetype on the IL evaluation stack we need to copy from there to the evaluation stack after running the constructor.

        assert(m_pStackPointer[-1].var == newObjDVar);
        assert(m_pVars[newObjDVar].global);

        // For newobj to VT with copy, we need to copy the value type from the global var to the stack
        m_pStackPointer--;

        assert(m_pVars[newObjDVar].interpType == InterpTypeVT);
        PushTypeVT(m_pVars[newObjDVar].clsHnd, m_pVars[newObjDVar].size);
        AddIns(InterpGetMovForType(InterpTypeVT, true));
        m_pLastNewIns->SetSVar(newObjDVar);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        m_pLastNewIns->data[0] = m_pVars[newObjDVar].size;
    }

    if (callInfo.sig.isAsyncCall() && m_methodInfo->args.isAsyncCall()) // Async2 functions may need to suspend
    {
        EmitSuspend(callInfo.sig.retType, continuationContextHandling, isValueTaskAdaptedToTask);
    }

    if (discardAwaitResult)
    {
        INTERP_DUMP("Discarding unused result after folded task await\n");
        m_pStackPointer--;
    }
}

void InterpCompiler::EmitRet(CORINFO_METHOD_INFO* methodInfo)
{
    CORINFO_SIG_INFO sig = methodInfo->args;
    InterpType retType = GetInterpType(sig.retType);

    // Wrap top of stack in await. For async versions that are synchronized,
    // only wrap the outer most return in await.
    if (m_isAsyncVersionOfSyncMethod && (!m_isSynchronized || m_currentILOffset >= m_ILCodeSizeFromILHeader))
    {
        if (m_asyncVersionIsTailCalling)
        {
            m_asyncVersionIsTailCalling = false;

            if (retType == InterpTypeVoid && m_pStackPointer > m_pStackBase)
            {
                INTERP_DUMP("Popping stack for Task<T> in void-returning async version\n");
                // For covariant cases like a tailcall to a Task<int>-returning
                // callee from a Task-returning function we will have a
                // superfluous value on the stack after the call.
                m_pStackPointer--;
            }
        }
        else
        {
            CheckStackExact(1);

            INTERP_DUMP("Wrapping top of stack in await\n");
            WrapTopOfStackInAwait();
        }
    }

    if ((retType != InterpTypeVoid) && (retType != InterpTypeByRef))
    {
        CheckStackExact(1);
        m_pStackPointer[-1].BashStackTypeToI_ForLocalVariableAddress();
    }

    if ((m_isSynchronized || m_isAsyncMethodWithContextSaveRestore) && m_currentILOffset < m_ILCodeSizeFromILHeader)
    {
        // We are in a synchronized/async method, but we need to go through the finally/fault first
        int32_t ilOffset = (int32_t)(m_ip - m_pILCode);
        int32_t target = m_synchronizedOrAsyncPostFinallyOffset;

        CreateSynchronizedRetValVar();

        if ((retType != InterpTypeVoid) || m_isAsyncVersionOfSyncMethod)
        {
            CheckStackExact(1);
            INTERP_DUMP("Store to ret val var V%d\n", m_synchronizedOrAsyncRetValVarIndex);
            EmitStoreVar(m_synchronizedOrAsyncRetValVarIndex);
        }
        else
        {
            CheckStackExact(0);
        }
        EmitLeave(ilOffset, target);
        return;
    }

#ifdef PERFTRACING_DISABLE_THREADS
#ifdef TARGET_BROWSER
    if (m_emitBrowserProfiler)
        AddIns(INTOP_PROF_LEAVE);
#endif // TARGET_BROWSER
#endif // PERFTRACING_DISABLE_THREADS

    if (m_methodInfo->args.isAsyncCall())
    {
        // We're doing a standard return. Set the continuation return to NULL.
        AddIns(INTOP_SET_CONTINUATION_NULL);
    }

    if (retType == InterpTypeVoid)
    {
        CheckStackExact(0);
        AddIns(INTOP_RET_VOID);
    }
    else if (retType == InterpTypeVT)
    {
        CheckStackExact(1);
        AddIns(INTOP_RET_VT);
        m_pStackPointer--;
        int32_t retVar = m_pStackPointer[0].var;
        m_pLastNewIns->SetSVar(retVar);
        m_pLastNewIns->data[0] = m_pVars[retVar].size;
    }
    else
    {
        CheckStackExact(1);

#ifdef TARGET_64BIT
        // nint and int32 can be used interchangeably. Add implicit conversions.
        if (m_pStackPointer[-1].GetStackType() == StackTypeI4 && g_stackTypeFromInterpType[retType] == StackTypeI8)
            EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_I4);
#endif
        if (m_pStackPointer[-1].GetStackType() == StackTypeR4 && g_stackTypeFromInterpType[retType] == StackTypeR8)
            EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
        else if (m_pStackPointer[-1].GetStackType() == StackTypeR8 && g_stackTypeFromInterpType[retType] == StackTypeR4)
            EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_R8);

        if (m_pStackPointer[-1].GetStackType() != g_stackTypeFromInterpType[retType])
        {
            StackType retStackType = g_stackTypeFromInterpType[retType];
            StackType stackType = m_pStackPointer[-1].GetStackType();

            if (stackType == StackTypeI && (retStackType == StackTypeO || retStackType == StackTypeByRef))
            {
                // Allow implicit conversion from nint to ref or byref
            }
            else if (retStackType == StackTypeI && (stackType == StackTypeO || stackType == StackTypeByRef))
            {
                // Allow implicit conversion from ref or byref to nint
            }
#ifdef TARGET_64BIT
            else if (retStackType == StackTypeI4 && stackType == StackTypeI8)
            {
                // nint and int32 can be used interchangeably. Add implicit conversions.
                // Allow implicit conversion from int64 to int32 which is just a truncation
            }
#endif
            else
            {
                BADCODE("return type mismatch");
            }
        }

        AddIns(GetRetForType(retType));
        m_pStackPointer--;
        m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
    }
}

void InterpCompiler::WrapTopOfStackInAwait()
{
    CORINFO_LOOKUP instArgLookup;
    CORINFO_CONTEXT_HANDLE contextHandle;
    CORINFO_METHOD_HANDLE awaitMethod = m_compHnd->getAwaitReturnCall(m_methodHnd, &contextHandle, &instArgLookup);

    CORINFO_SIG_INFO awaitSig;
    m_compHnd->getMethodSig(awaitMethod, &awaitSig, nullptr);

    assert(awaitSig.isAsyncCall());
    assert(awaitSig.numArgs == 1);
    assert(!awaitSig.hasThis());

    // Pop the awaitable off the stack; it becomes the last argument.
    int32_t awaitableVar = m_pStackPointer[-1].var;
    m_pStackPointer--;

    int extraParamArgLocation = awaitSig.hasTypeArg() ? 0 : INT_MAX;
    int continuationArgLocation = awaitSig.hasTypeArg() ? 1 : 0;
    int numArgs = 1 + (awaitSig.hasTypeArg() ? 1 : 0) + 1; // task + (optional inst) + continuation

    int32_t* callArgs = getAllocator(IMK_CallInfo).allocate<int32_t>(numArgs + 1);

    if (awaitSig.hasTypeArg())
    {
        int32_t instParamVar;
        if (instArgLookup.lookupKind.needsRuntimeLookup)
        {
            EmitPushCORINFO_LOOKUP(instArgLookup);
            m_pStackPointer--;
            instParamVar = m_pStackPointer[0].var;
        }
        else
        {
            assert(instArgLookup.constLookup.accessType == IAT_VALUE);
            PushStackType(StackTypeI, NULL);
            m_pStackPointer--;
            instParamVar = m_pStackPointer[0].var;
            AddIns(INTOP_LDPTR);
            m_pLastNewIns->SetDVar(instParamVar);
            m_pLastNewIns->data[0] = GetDataItemIndex(instArgLookup.constLookup.handle);
        }
        callArgs[extraParamArgLocation] = instParamVar;
    }

    // Continuation arg: pass null; the suspend logic emitted below sets it up.
    PushStackType(StackTypeO, NULL);
    m_pStackPointer--;
    int32_t continuationArg = m_pStackPointer[0].var;
    AddIns(INTOP_LDNULL);
    m_pLastNewIns->SetDVar(continuationArg);
    callArgs[continuationArgLocation] = continuationArg;

    callArgs[numArgs - 1] = awaitableVar;
    callArgs[numArgs] = CALL_ARGS_TERMINATOR;

    // Result var. Must be on top of the stack so EmitSuspend treats it as the
    // return value of the call (and not as an unrelated live stack var).
    int32_t dVar;
    if (awaitSig.retType != CORINFO_TYPE_VOID)
    {
        InterpType interpType = GetInterpType(awaitSig.retType);
        if (interpType == InterpTypeVT)
        {
            int32_t size = m_compHnd->getClassSize(awaitSig.retTypeClass);
            PushTypeVT(awaitSig.retTypeClass, size);
        }
        else
        {
            PushInterpType(interpType, NULL);
        }
        dVar = m_pStackPointer[-1].var;
    }
    else
    {
        // Create a new dummy var to serve as the dVar of the call.
        PushStackType(StackTypeI4, NULL);
        m_pStackPointer--;
        dVar = m_pStackPointer[0].var;
    }

    AddIns(INTOP_CALL);
    m_pLastNewIns->data[0] = GetMethodDataItemIndex(awaitMethod);
    m_pLastNewIns->SetDVar(dVar);
    m_pLastNewIns->SetSVar(CALL_ARGS_SVAR);
    m_pLastNewIns->flags |= INTERP_INST_FLAG_CALL;
    m_pLastNewIns->info.pCallInfo = new (getAllocator(IMK_CallInfo)) InterpCallInfo();
    m_pLastNewIns->info.pCallInfo->pCallArgs = callArgs;

    EmitSuspend(awaitSig.retType, ContinuationContextHandling::None, /* isValueTaskAdaptedToTask */ false);
}

static void SetSlotToTrue(TArray<bool, MemPoolAllocator> &gcRefMap, int32_t slotOffset)
{
    assert(slotOffset % sizeof(void*) == 0);
    int32_t slotIndex = slotOffset / sizeof(void*);
    while (gcRefMap.GetSize() <= slotIndex)
    {
        int32_t growSize = gcRefMap.GetSize();
        if (growSize < 16)
            growSize = 16;
        gcRefMap.GrowBy(growSize);
    }
    gcRefMap.Set(slotIndex, true);
}

void InterpCompiler::EmitSuspend(CorInfoType callRetType, ContinuationContextHandling continuationContextHandling, bool isValueTaskAdaptedToTask)
{
    if (m_nextAwaitIsTail)
    {
        AddIns(INTOP_RET_EXISTING_CONTINUATION);
        m_nextAwaitIsTail = false;
        return;
    }

    unsigned genericContextFlags = m_methodInfo->options & CORINFO_GENERICS_CTXT_MASK;
    bool needsKeepAlive = (genericContextFlags & (CORINFO_GENERICS_CTXT_FROM_METHODDESC |
                                                  CORINFO_GENERICS_CTXT_FROM_METHODTABLE)) != 0;

    // Compute the number of EH clauses that overlap with this BB.
    if (m_pCBB->enclosingTryBlockCount == -1)
    {
        int32_t enclosingTryBlockCount = 0;
        for (unsigned int i = 0; i < getEHcount(m_methodInfo); i++)
        {
            CORINFO_EH_CLAUSE clause;
            getEHinfo(m_methodInfo, i, &clause);
            if (clause.TryOffset <= (uint32_t)m_pCBB->ilOffset && (clause.TryOffset + clause.TryLength) > (uint32_t)m_pCBB->ilOffset)
            {
                enclosingTryBlockCount++;
            }
        }
        m_pCBB->enclosingTryBlockCount = enclosingTryBlockCount;
    }
    bool needsEHHandling = m_pCBB->enclosingTryBlockCount > (m_isAsyncMethodWithContextSaveRestore ? 1 : 0);

    bool captureContinuationContext = continuationContextHandling == ContinuationContextHandling::ContinueOnCapturedContext;

    // 1. For each IL var that is live across the await/continuation point. Add it to the list of live vars
    // 2. For each stack var that is live other than the return value from the call
    //    - Create a new stack var, and move the value to it with the appopriate MOV intop. Then replace the var on the stack with the new var.
    //    - Put the new var in the list of live vars.
    // 3. Iterate the list of live vars that we just produced. If any of them are GC Byref types or structure types which are byreflike, add them to a list of vars to be zeroed and remove them from the list of live vars.
    // 4. Walk the list of live vars and assume that each one is laid out sequentially in memory where each var is aligned at at least INTERP_STACK_SLOT_SIZE. Based on that assumption build a bool array of what locations in memory are GC references.
    // 5. using the getContinuationType api on m_compHnd and the bool array from step 4, get the continuation type handle.
    // 6. Build an InterpAsyncSuspendData structure based on the list of live vars and the list of vars to be zeroed.
    // 7. Emit the INTOP_HANDLE_CONTINUATION instruction with the index of a pointer to the InterpAsyncSuspendData structure.

    TArray<int32_t, MemPoolAllocator> liveVars(GetMemPoolAllocator(IMK_AsyncSuspend));
    TArray<int32_t, MemPoolAllocator> varsToZero(GetMemPoolAllocator(IMK_AsyncSuspend));
    int32_t debugVarsStartCount = m_asyncDebugContinuationVars.GetSize();

    // Step 2: Handle live stack vars (excluding return value)
    int32_t stackDepth = (int32_t)(m_pStackPointer - m_pStackBase);
    int32_t returnValueVar = -1;
    if (stackDepth > 0 && callRetType != CORINFO_TYPE_VOID)
    {
        // The return value var is written explicitly during resume, it is not included in the set of liveVars
        returnValueVar = m_pStackPointer[-1].var;
    }

    // Step 1: Collect live IL vars
    for (int32_t i = 0; i < m_continuationArgIndex; i++)
    {
        // Check if this IL var is live across the continuation point
        // For simplicity, we consider all IL vars as potentially live
        // A more sophisticated implementation would use dataflow analysis
        assert(m_pVars[i].ILGlobal);
        liveVars.Add(i);
    }

    for (int32_t i = 0; i < stackDepth; i++)
    {
        int32_t stackVar = m_pStackBase[i].var;
        if (stackVar != returnValueVar)
        {
            // Create a new var and emit a move instruction
            InterpType interpType = m_pVars[stackVar].interpType;
            CORINFO_CLASS_HANDLE clsHnd = m_pVars[stackVar].clsHnd;
            int32_t size = m_pVars[stackVar].size;
            int32_t newVar = CreateVarExplicit(interpType, clsHnd, size);

            // Emit move from old var to new var
            AddIns(InterpGetMovForType(interpType, false));
            m_pLastNewIns->SetSVar(stackVar);
            m_pLastNewIns->SetDVar(newVar);
            if (interpType == InterpTypeVT)
            {
                m_pLastNewIns->data[0] = size;
            }

            // Replace the var on the stack with the new var
            m_pStackBase[i].var = newVar;
            liveVars.Add(newVar);
        }
    }

    // Step 3: Identify byref and byref-like types to be zeroed
    for (int32_t i = 0; i < liveVars.GetSize(); i++)
    {
        int32_t var = liveVars.Get(i);
        InterpType interpType = m_pVars[var].interpType;
        CORINFO_CLASS_HANDLE clsHnd = m_pVars[var].clsHnd;

        bool shouldZero = false;
        if (interpType == InterpTypeByRef)
        {
            shouldZero = true;
        }
        else if (interpType == InterpTypeVT && clsHnd != NULL)
        {
            // Check if this is a byref-like struct
            DWORD classAttribs = m_compHnd->getClassAttribs(clsHnd);
            if (classAttribs & CORINFO_FLG_BYREF_LIKE)
            {
                shouldZero = true;
            }
        }

        if (shouldZero)
        {
            varsToZero.Add(var);
            liveVars.RemoveAt(i);
            i--; // Adjust index after removal
        }
    }

    // Step 4: Build GC reference map

    // Calculate number of pointer-sized slots
    TArray<bool, MemPoolAllocator> objRefSlots(GetMemPoolAllocator(IMK_AsyncSuspend));

    // Fill in the GC reference map
    int32_t currentOffset = 0;
    int32_t returnValueDataStartOffset = 0;

    uint32_t flags = 0;
    auto encodeIndex = [&flags](unsigned offset, unsigned firstBit, unsigned numBits) {
        assert(numBits < 32);
        assert((offset % TARGET_POINTER_SIZE) == 0);
        unsigned index = 1 + offset / TARGET_POINTER_SIZE;
        unsigned mask  = (1u << numBits) - 1;

        assert((index & mask) == index);
        flags |= index << firstBit;
    };

    for (int32_t i = -4; i < liveVars.GetSize(); i++)
    {
        int32_t var;

        if (i == -4)
        {
            INTERP_DUMP("Allocate ExecutionContext at offset %d\n", currentOffset);
            SetSlotToTrue(objRefSlots, currentOffset);
            encodeIndex(currentOffset, CORINFO_CONTINUATION_EXECUTION_CONTEXT_INDEX_FIRST_BIT, CORINFO_CONTINUATION_EXECUTION_CONTEXT_INDEX_NUM_BITS);
            currentOffset += sizeof(void*); // Align to pointer size to match the expected layout
            continue;
        }
        if (i == -3)
        {
            if (!captureContinuationContext)
                continue;
            INTERP_DUMP("Allocate ContinuationContext at offset %d\n", currentOffset);
            SetSlotToTrue(objRefSlots, currentOffset);
            encodeIndex(currentOffset, CORINFO_CONTINUATION_CONTEXT_INDEX_FIRST_BIT, CORINFO_CONTINUATION_CONTEXT_INDEX_NUM_BITS);
            currentOffset += sizeof(void*); // Align to pointer size to match the expected layout
            continue;
        }
        if (i == -2)
        {
            if (!needsEHHandling)
                continue;
            INTERP_DUMP("Allocate EH at offset %d\n", currentOffset);
            SetSlotToTrue(objRefSlots, currentOffset);
            encodeIndex(currentOffset, CORINFO_CONTINUATION_EXCEPTION_INDEX_FIRST_BIT, CORINFO_CONTINUATION_EXCEPTION_INDEX_NUM_BITS);
            currentOffset += sizeof(void*); // Align to pointer size to match the expected layout
            continue;
        }
        if (i == -1)
        {
            returnValueDataStartOffset = currentOffset;
            // Always encode the would-be result offset as it is the basis for
            // where interpreter data is copied from, even when there is no
            // result
            encodeIndex(currentOffset, CORINFO_CONTINUATION_RESULT_INDEX_FIRST_BIT, CORINFO_CONTINUATION_RESULT_INDEX_NUM_BITS);
            // Handle return value first
            if (returnValueVar == -1)
                continue;
            var = returnValueVar;
            INTERP_DUMP("returnValueVar is  %d\n", returnValueVar);
        }
        else
        {
            var = liveVars.Get(i);
            if (var == returnValueVar)
                continue;
        }
        InterpType interpType = m_pVars[var].interpType;
        CORINFO_CLASS_HANDLE clsHnd = m_pVars[var].clsHnd;
        
        int32_t alignUNUSED;
        int32_t size = GetInterpTypeStackSize(clsHnd, interpType, &alignUNUSED);

        // Since we're representing copying out of the continuation into interpreter stack frames
        // which are always aligned to INTERP_STACK_SLOT_SIZE, we need to ensure that each
        // var takes up at least that much space.
        size = ALIGN_UP_TO(size, INTERP_STACK_SLOT_SIZE);

        INTERP_DUMP("Allocate var %d at data offset %d (size %d) (offsetFromStartOfReturnValue = %d)\n", var, currentOffset, size, currentOffset - returnValueDataStartOffset);

        if (var >= 0 && var != returnValueVar)
        {
            uint32_t debugVarNum = UINT32_MAX;
            if (var < m_numILVars)
            {
                debugVarNum = (uint32_t)var;
            }
            else if (var == m_paramArgIndex && m_methodInfo->args.hasTypeArg())
            {
                debugVarNum = (uint32_t)ICorDebugInfo::TYPECTXT_ILNUM;
            }
            if (debugVarNum != UINT32_MAX)
            {
                ICorDebugInfo::AsyncContinuationVarInfo varInf;
                varInf.VarNumber = debugVarNum;
                varInf.Offset = (uint32_t)(currentOffset + OFFSETOF__CORINFO_Continuation__data);
                m_asyncDebugContinuationVars.Add(varInf);
            }
        }

        if (interpType == InterpTypeO)
        {
            // Mark as GC reference
            SetSlotToTrue(objRefSlots, currentOffset);
        }
        else if (interpType == InterpTypeVT)
        {
            assert(clsHnd != NULL);
            InterpreterStackMap* stackMap = GetInterpreterStackMap(clsHnd);

            for (unsigned j = 0; j < stackMap->m_slotCount; j++)
            {
                InterpreterStackMapSlot slotInfo = stackMap->m_slots[j];
                SetSlotToTrue(objRefSlots, currentOffset + slotInfo.m_offsetBytes);
            }
        }
        
        currentOffset += size;
    }

    int32_t keepAliveOffset = 0;
    if (needsKeepAlive)
    {
        // Mark keep-alive pointer as a GC reference
        keepAliveOffset = currentOffset;
        INTERP_DUMP("Allocate KeepAlive at offset %d\n", currentOffset);
        SetSlotToTrue(objRefSlots, currentOffset);
        currentOffset += sizeof(void*);
    }

    // Tail of the data may not have had any object refs to grow objRefSlots, finish growing it now
    int32_t numSlotsExpected = currentOffset / sizeof(void*);
    if (objRefSlots.GetSize() < numSlotsExpected)
    {
        objRefSlots.GrowBy(numSlotsExpected - objRefSlots.GetSize());
    }

    // Step 5: Get continuation type handle
    CORINFO_CLASS_HANDLE continuationTypeHnd = m_compHnd->getContinuationType(
        currentOffset,
        objRefSlots.GetUnderlyingArray(),
        (currentOffset / sizeof(void*)) * sizeof(bool)
    );

    // Step 6: Build InterpAsyncSuspendData structure
    if (m_asyncResumeFuncPtr == NULL)
    {
        m_compHnd->getAsyncResumptionStub(&m_asyncResumeFuncPtr);
        assert(m_asyncResumeFuncPtr != NULL);
    }

    InterpAsyncSuspendData* suspendData = (InterpAsyncSuspendData*)AllocMethodData(sizeof(InterpAsyncSuspendData));
    int32_t suspensionPointIndex = m_asyncSuspendDataItems.GetSize();
    m_asyncSuspendDataItems.Add(suspendData);
    suspendData->suspensionPointIndex = suspensionPointIndex;
    CORINFO_ASYNC_INFO asyncInfo;
    m_compHnd->getAsyncInfo(&asyncInfo);
    
    GetDataForHelperFtn(CORINFO_HELP_ALLOC_CONTINUATION);
    suspendData->continuationTypeHnd = continuationTypeHnd;
    AllocateIntervalMapData_ForVars(&suspendData->liveLocalsIntervals, liveVars);
    AllocateIntervalMapData_ForVars(&suspendData->zeroedLocalsIntervals, varsToZero);

    if (continuationContextHandling == ContinuationContextHandling::ContinueOnThreadPool)
    {
        flags |= CORINFO_CONTINUATION_CONTINUE_ON_THREAD_POOL;
    }

    if (isValueTaskAdaptedToTask)
    {
        flags |= CORINFO_CONTINUATION_VALUETASK_ADAPTED_TO_TASK;
    }

    suspendData->flags = (CorInfoContinuationFlags)flags;

    // Allocation helpers add this offset to RuntimeHelpers.GetRawData, which points past the MethodTable.
    suspendData->keepAliveOffset =
        keepAliveOffset + OFFSETOF__CORINFO_Continuation__data - SIZEOF__CORINFO_Object;
    suspendData->captureSyncContextMethod = asyncInfo.captureContinuationContextMethHnd;
    suspendData->restoreContextsOnSuspensionMethod = asyncInfo.restoreContextsOnSuspensionMethHnd;
    suspendData->resumeInfo.Resume = (size_t)m_asyncResumeFuncPtr;
    suspendData->resumeInfo.DiagnosticIP = (size_t)NULL;
    suspendData->methodStartIP = 0; // This is filled in by logic later in emission once we know the final address of the method
    suspendData->continuationArgOffset = m_pVars[m_continuationArgIndex].offset;

    if (returnValueVar != -1)
    {
        int32_t alignDummy;
        int32_t size = GetInterpTypeStackSize(m_pVars[returnValueVar].clsHnd, m_pVars[returnValueVar].interpType, &alignDummy);
        suspendData->returnValueContinuationDataSize = ALIGN_UP_TO(size, INTERP_STACK_SLOT_SIZE);
    }
    else
    {
        suspendData->returnValueContinuationDataSize = 0;
    }

    // Patched up in UpdateLocalIntervalMaps to hold the actual offset of the var
    suspendData->returnValueVarStackOffset = returnValueVar;

    {
        ICorDebugInfo::AsyncSuspensionPoint sp;
        sp.DiagnosticNativeOffset = (uint32_t)suspendData->resumeInfo.DiagnosticIP;
        sp.NumContinuationVars = (uint32_t)(m_asyncDebugContinuationVars.GetSize() - debugVarsStartCount);
        m_asyncDebugSuspensionPoints.Add(sp);
        assert(m_asyncDebugSuspensionPoints.GetSize() - 1 == suspensionPointIndex);
    }

    suspendData->asyncMethodReturnType = NULL;
    switch (m_methodInfo->args.retType)
    {
        case CORINFO_TYPE_VALUECLASS:
            suspendData->asyncMethodReturnType = m_methodInfo->args.retTypeClass;
            suspendData->asyncMethodReturnTypePrimitiveSize = 0;
            break;
        case CORINFO_TYPE_CLASS:
            suspendData->asyncMethodReturnType = m_compHnd->getBuiltinClass(CLASSID_SYSTEM_OBJECT);
            suspendData->asyncMethodReturnTypePrimitiveSize = 0;
            break;
        case CORINFO_TYPE_BYTE:
        case CORINFO_TYPE_UBYTE:
            suspendData->asyncMethodReturnTypePrimitiveSize = 1;
            break;
        case CORINFO_TYPE_SHORT:
        case CORINFO_TYPE_USHORT:
            suspendData->asyncMethodReturnTypePrimitiveSize = 2;
            break;
        case CORINFO_TYPE_INT:
        case CORINFO_TYPE_UINT:
            suspendData->asyncMethodReturnTypePrimitiveSize = 4;
            break;
        case CORINFO_TYPE_LONG:
        case CORINFO_TYPE_ULONG:
            suspendData->asyncMethodReturnTypePrimitiveSize = 8;
            break;
        case CORINFO_TYPE_FLOAT:
            suspendData->asyncMethodReturnTypePrimitiveSize = 4;
            break;
        case CORINFO_TYPE_DOUBLE:
            suspendData->asyncMethodReturnTypePrimitiveSize = 8;
            break;
        case CORINFO_TYPE_BOOL:
            suspendData->asyncMethodReturnTypePrimitiveSize = 1;
            break;
        case CORINFO_TYPE_CHAR:
            suspendData->asyncMethodReturnTypePrimitiveSize = 2;
            break;
        case CORINFO_TYPE_BYREF:
            BADCODE("ByRef return types not supported for async methods");
            break;
        case CORINFO_TYPE_NATIVEINT:
        case CORINFO_TYPE_NATIVEUINT:
            suspendData->asyncMethodReturnTypePrimitiveSize = sizeof(void*);
            break;

        case CORINFO_TYPE_VOID:
            suspendData->asyncMethodReturnType = NULL;
            suspendData->asyncMethodReturnTypePrimitiveSize = 0;
            break;
        case CORINFO_TYPE_PTR:
            suspendData->asyncMethodReturnTypePrimitiveSize = sizeof(void*);
            break;

        default:
            // Other types are not supported
            BADCODE("Unsupported async method return type");
            break;
    }

    // Step 7: Emit the INTOP_HANDLE_CONTINUATION instruction

    CorInfoHelpFunc helperFuncForAllocatingContinuation = CORINFO_HELP_ALLOC_CONTINUATION;
    int handleContinuationOpcode = INTOP_HANDLE_CONTINUATION;
    int32_t varGenericContext = -1;

    if (needsKeepAlive)
    {
        handleContinuationOpcode = INTOP_HANDLE_CONTINUATION_GENERIC;
        switch (genericContextFlags)
        {
        case CORINFO_GENERICS_CTXT_FROM_METHODTABLE:
            helperFuncForAllocatingContinuation = CORINFO_HELP_ALLOC_CONTINUATION_CLASS;
            varGenericContext = getParamArgIndex();
            break;
        case CORINFO_GENERICS_CTXT_FROM_METHODDESC:
        {
            helperFuncForAllocatingContinuation = CORINFO_HELP_ALLOC_CONTINUATION_METHOD;
            varGenericContext = getParamArgIndex();
            break;
        }
        default:
            assert(0);
            break;
        }
    }

    AddIns(handleContinuationOpcode);
    int32_t suspendDataIndex = GetDataItemIndex(suspendData);
    
    // Track this data item -> async suspend data reference for fixup during finalization
    DataItemAsyncSuspendRef ref;
    ref.dataItemIndex = suspendDataIndex;
    ref.asyncSuspendDataIndex = m_asyncSuspendDataItems.GetSize() - 1;  // suspendData was just added
    m_dataItemAsyncSuspendRefs.Add(ref);
    
    m_pLastNewIns->data[0] = suspendDataIndex;
    m_pLastNewIns->data[1] = GetDataForHelperFtn(helperFuncForAllocatingContinuation);
    PushInterpType(InterpTypeO, NULL);
    int32_t varAllocatedContinuation = m_pStackPointer[-1].var;
    m_pStackPointer--;

    if (handleContinuationOpcode == INTOP_HANDLE_CONTINUATION_GENERIC)
    {
        m_pLastNewIns->SetSVar(varGenericContext);
    }
    m_pLastNewIns->SetDVar(varAllocatedContinuation);

    AddIns(INTOP_CAPTURE_CONTEXT_ON_SUSPEND);
    m_pLastNewIns->data[0] = suspendDataIndex;
    m_pLastNewIns->SetSVar(varAllocatedContinuation);
    PushInterpType(InterpTypeI, NULL);
    int32_t unusedRetVal = m_pStackPointer[-1].var;
    m_pStackPointer--;
    m_pLastNewIns->SetDVar(unusedRetVal);

    if (m_isAsyncMethodWithContextSaveRestore)
    {
        // Save the current execution context into the continuation
        AddIns(INTOP_RESTORE_CONTEXTS_ON_SUSPEND);
        m_pLastNewIns->data[0] = suspendDataIndex;
        m_pLastNewIns->SetSVars3(varAllocatedContinuation, m_continuationArgIndex, m_execContextVarIndex /* We know the sync context immediately follows */);
        PushInterpType(InterpTypeO, NULL);
        varAllocatedContinuation = m_pStackPointer[-1].var;
        m_pStackPointer--;
        m_pLastNewIns->SetDVar(varAllocatedContinuation);
    }

    // Add return pad for allocation helper call. This will fill in the continuation with the needed data, and actually suspend the method.
    AddIns(INTOP_HANDLE_CONTINUATION_SUSPEND);
    m_pLastNewIns->data[0] = suspendDataIndex;
    m_pLastNewIns->SetSVar(varAllocatedContinuation);

    // Add location to resume to. The implementation of this opcode will:
    // - restore the data captured
    // - If there is an exception, throw it
    // - if there is a captured exec context, call the restoration function. 
    AddIns(INTOP_HANDLE_CONTINUATION_RESUME);
    m_pLastNewIns->data[0] = suspendDataIndex;

    // Once we've resumed, if the return type is a primitive integral type which
    // isn't an I4/U4 but is represented as such on the evaluation stack, sign/zero
    // extend it to the proper size.
    switch (callRetType)
    {
        case CORINFO_TYPE_UBYTE:
        case CORINFO_TYPE_BOOL:
            EmitConv(&m_pStackPointer[-1], StackTypeI4, INTOP_CONV_U1_I4);
            break;
        case CORINFO_TYPE_BYTE:
            EmitConv(&m_pStackPointer[-1], StackTypeI4, INTOP_CONV_I1_I4);
            break;
        case CORINFO_TYPE_USHORT:
        case CORINFO_TYPE_CHAR:
            EmitConv(&m_pStackPointer[-1], StackTypeI4, INTOP_CONV_U2_I4);
            break;
        case CORINFO_TYPE_SHORT:
            EmitConv(&m_pStackPointer[-1], StackTypeI4, INTOP_CONV_I2_I4);
            break;
        default:
            // Other types do not need extension
            break;
    }
}

InterpIntervalMapEntry InterpCompiler::ComputeNextIntervalMapEntry_ForVars(const TArray<int32_t, MemPoolAllocator> &vars, int32_t *pNextIndex)
{
    if (*pNextIndex == vars.GetSize())
    {
        InterpIntervalMapEntry endEntry;
        endEntry.startOffset = 0;
        endEntry.countBytes = 0;
        return endEntry;
    }

    InterpIntervalMapEntry entry;
    entry.startOffset = vars.Get((*pNextIndex)++);
    int32_t lastOffset = entry.startOffset;

    while (*pNextIndex < vars.GetSize() && vars.Get(*pNextIndex) == (lastOffset + 1))
    {
        lastOffset++;
        (*pNextIndex)++;
    }

    entry.countBytes = lastOffset - entry.startOffset + 1;
    return entry;
}

void InterpCompiler::AllocateIntervalMapData_ForVars(InterpIntervalMapEntry** ppIntervalMap, const TArray<int32_t, MemPoolAllocator> &vars)
{
    int32_t intervalCount = 1;
    int32_t nextIndex = 0;
    while (ComputeNextIntervalMapEntry_ForVars(vars, &nextIndex).countBytes != 0)
    {
        intervalCount++;
    }
    nextIndex = 0;

    *ppIntervalMap = getAllocator(IMK_IntervalMap).allocateZeroed<InterpIntervalMapEntry>(intervalCount);
    for (int32_t intervalMapIndex = 0; intervalMapIndex < intervalCount; intervalMapIndex++)
    {
        (*ppIntervalMap)[intervalMapIndex] = ComputeNextIntervalMapEntry_ForVars(vars, &nextIndex);
    }

    assert((*ppIntervalMap)[intervalCount - 1].countBytes == 0);

    m_varIntervalMaps.Add(ppIntervalMap);
}

void InterpCompiler::GetVarSizeAndOffset(const InterpIntervalMapEntry* pVarIntervalMap, int32_t entryIndex, int32_t internalIndex, uint32_t* pVarSize, uint32_t* pVarOffset)
{
    int32_t var = pVarIntervalMap[entryIndex].startOffset + internalIndex;

    *pVarOffset = m_pVars[var].offset;
    *pVarSize = ALIGN_UP_TO(m_pVars[var].size, INTERP_STACK_SLOT_SIZE);
}

bool IncrementVarIntervalMapIndices(const InterpIntervalMapEntry* pVarIntervalMap, int32_t *pEntryIndex, int32_t *pInternalIndex)
{
    if (pVarIntervalMap[*pEntryIndex].countBytes == 0)
    {
        // Fully incremented
        return false;
    }

    (*pInternalIndex)++;
    if (*pInternalIndex >= (int32_t)pVarIntervalMap[*pEntryIndex].countBytes)
    {
        (*pEntryIndex)++;
        *pInternalIndex = 0;
        if (pVarIntervalMap[*pEntryIndex].countBytes == 0)
        {
            // Fully incremented
            return false;
        }
    }

    return true;
}

InterpIntervalMapEntry InterpCompiler::ComputeNextIntervalMapEntry_ForOffsets(const InterpIntervalMapEntry* pVarIntervalMap, int32_t *pNextIndex, int32_t *pInternalIndex)
{
    if (pVarIntervalMap[*pNextIndex].countBytes == 0)
    {
        InterpIntervalMapEntry endEntry;
        endEntry.startOffset = 0;
        endEntry.countBytes = 0;
        return endEntry;
    }

    InterpIntervalMapEntry entry;
    GetVarSizeAndOffset(pVarIntervalMap, *pNextIndex, *pInternalIndex, &entry.countBytes, &entry.startOffset);

    while (IncrementVarIntervalMapIndices(pVarIntervalMap, pNextIndex, pInternalIndex))
    {
        uint32_t nextOffsetIfMerging = entry.startOffset + entry.countBytes;
        uint32_t nextOffset;
        uint32_t nextSize;
        GetVarSizeAndOffset(pVarIntervalMap, *pNextIndex, *pInternalIndex, &nextSize, &nextOffset);
        if (nextOffset != nextOffsetIfMerging)
        {
            break;
        }
        entry.countBytes += nextSize;
    }

    return entry;
}

void InterpCompiler::ConvertToIntervalMapData_ForOffsets(InterpIntervalMapEntry** ppIntervalMap)
{
    const InterpIntervalMapEntry* const pVarIntervalMap = *ppIntervalMap;

    int32_t intervalCount = 1;
    int32_t nextIndex = 0;
    int32_t nextIndexInternal = 0;
    while (ComputeNextIntervalMapEntry_ForOffsets(pVarIntervalMap, &nextIndex, &nextIndexInternal).countBytes != 0)
    {
        intervalCount++;
    }
    nextIndex = 0;
    nextIndexInternal = 0;

    size_t size = sizeof(InterpIntervalMapEntry) * intervalCount;
    *ppIntervalMap = (InterpIntervalMapEntry*)AllocMethodData(size);
    for (int32_t intervalMapIndex = 0; intervalMapIndex < intervalCount; intervalMapIndex++)
    {
        (*ppIntervalMap)[intervalMapIndex] = ComputeNextIntervalMapEntry_ForOffsets(pVarIntervalMap, &nextIndex, &nextIndexInternal);
    }

    assert((*ppIntervalMap)[intervalCount - 1].countBytes == 0);
}

void InterpCompiler::UpdateLocalIntervalMaps()
{
    for (int32_t i = 0; i < m_varIntervalMaps.GetSize(); i++)
    {
        ConvertToIntervalMapData_ForOffsets(m_varIntervalMaps.Get(i));
    }

    // Fix up return value var stack offsets for async suspend data
    for (int32_t i = 0; i < m_asyncSuspendDataItems.GetSize(); i++)
    {
        InterpAsyncSuspendData* suspendData = m_asyncSuspendDataItems.Get(i);
        int32_t varIndex = suspendData->returnValueVarStackOffset;
        if (varIndex != -1)
        {
            if (!m_pVars[varIndex].global && m_pVars[varIndex].liveStart == m_pVars[varIndex].liveEnd)
            {
                // The return result of the async call is not used by the method, so the allocated
                // stack offset will be immediately reused by any vars that become live. Keep the
                // continuation layout unchanged, but mark the return value stack offset as invalid
                // so resume skips copying the stored result back to the interpreter stack.
                suspendData->returnValueVarStackOffset = -1;
            }
            else
            {
                suspendData->returnValueVarStackOffset = m_pVars[varIndex].offset;
            }
        }
    }
}

static int32_t GetStindForType(InterpType interpType)
{
    switch (interpType)
    {
        case InterpTypeI1: return INTOP_STIND_I1;
        case InterpTypeU1: return INTOP_STIND_U1;
        case InterpTypeI2: return INTOP_STIND_I2;
        case InterpTypeU2: return INTOP_STIND_U2;
        case InterpTypeI4: return INTOP_STIND_I4;
        case InterpTypeI8: return INTOP_STIND_I8;
        case InterpTypeR4: return INTOP_STIND_R4;
        case InterpTypeR8: return INTOP_STIND_R8;
        case InterpTypeO: return INTOP_STIND_O;
        case InterpTypeVT: return INTOP_STIND_VT;
        case InterpTypeByRef: return INTOP_STIND_I;
        default:
            assert(0);
    }
    return -1;
}

static int32_t GetStelemForType(InterpType interpType)
{
    switch (interpType)
    {
        case InterpTypeI1: return INTOP_STELEM_I1;
        case InterpTypeU1: return INTOP_STELEM_U1;
        case InterpTypeI2: return INTOP_STELEM_I2;
        case InterpTypeU2: return INTOP_STELEM_U2;
        case InterpTypeI4: return INTOP_STELEM_I4;
        case InterpTypeI8: return INTOP_STELEM_I8;
        case InterpTypeR4: return INTOP_STELEM_R4;
        case InterpTypeR8: return INTOP_STELEM_R8;
        case InterpTypeO: return INTOP_STELEM_REF;
        default:
            assert(0);
    }
    return -1;
}

void InterpCompiler::EmitLdind(InterpType interpType, CORINFO_CLASS_HANDLE clsHnd, int32_t offset)
{
    // Address is at the top of the stack
    m_pStackPointer--;
    int32_t opcode = GetLdindForType(interpType);
    AddIns(opcode);
    m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
    m_pLastNewIns->data[0] = offset;
    if (interpType == InterpTypeVT)
    {
        int size = m_compHnd->getClassSize(clsHnd);
        m_pLastNewIns->data[1] = size;
        PushTypeVT(clsHnd, size);
    }
    else
    {
        PushInterpType(interpType, NULL);
    }
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
}

void InterpCompiler::EmitStind(InterpType interpType, CORINFO_CLASS_HANDLE clsHnd, int32_t offset, bool reverseSVarOrder, bool enableImplicitArgConversionRules)
{
    int stackIndexValue;
    int stackIndexAddress;
    if (!reverseSVarOrder)
    {
        stackIndexAddress = -2;
        stackIndexValue = -1;
    }
    else
    {
        stackIndexAddress = -1;
        stackIndexValue = -2;
    }

    if (interpType == InterpTypeR4 && m_pStackPointer[stackIndexValue].GetStackType() == StackTypeR8)
    {
        EmitConv(m_pStackPointer + stackIndexValue, StackTypeR4, INTOP_CONV_R4_R8);
    }
    else if (interpType == InterpTypeR8 && m_pStackPointer[stackIndexValue].GetStackType() == StackTypeR4)
    {
        EmitConv(m_pStackPointer + stackIndexValue, StackTypeR8, INTOP_CONV_R8_R4);
    }
    else if (enableImplicitArgConversionRules && interpType == InterpTypeI8 && m_pStackPointer[stackIndexValue].GetStackType() == StackTypeI4) // This subtly differs from the published ECMA spec for section III.1.6, and is what is defined in the Ecma-335-Augments.md document
    {
        EmitConv(m_pStackPointer + stackIndexValue, StackTypeI8, INTOP_CONV_I8_I4);
    }

    // stack contains address and then the value to be stored
    // or in the reverse order if the flag is set
    if (interpType == InterpTypeVT)
    {
        if (GetInterpreterStackMap(clsHnd)->m_slotCount)
        {
            AddIns(INTOP_STIND_VT);
            m_pLastNewIns->data[1] = GetDataItemIndex(clsHnd);
        }
        else
        {
            AddIns(INTOP_STIND_VT_NOREF);
            m_pLastNewIns->data[1] = m_compHnd->getClassSize(clsHnd);
        }
    }
    else
    {
        AddIns(GetStindForType(interpType));
    }

    m_pLastNewIns->data[0] = offset;

    m_pLastNewIns->SetSVars2(m_pStackPointer[stackIndexAddress].var, m_pStackPointer[stackIndexValue].var);
    m_pStackPointer -= 2;
}

void InterpCompiler::EmitNintIndexCheck(StackInfo *spArray, StackInfo *spIndex)
{
    // In the rare case when array is indexed by nint instead of int, we emit an extra check
    // to ensure the nint value fits in int32_t
    AddIns(INTOP_CONV_NI);
    m_pLastNewIns->SetSVars2(spArray->var, spIndex->var);
    int32_t var = CreateVarExplicit(g_interpTypeFromStackType[StackTypeI4], NULL, INTERP_STACK_SLOT_SIZE);
    new (spIndex) StackInfo(StackTypeI4, NULL, var);
    m_pLastNewIns->SetDVar(var);
}

void InterpCompiler::EmitLdelem(int32_t opcode, InterpType interpType)
{
    // handle nint index case
    if (m_pStackPointer[-1].GetStackType() == StackTypeI8)
    {
        EmitNintIndexCheck(m_pStackPointer - 2, m_pStackPointer - 1);
    }
    m_pStackPointer -= 2;
    AddIns(opcode);
    m_pLastNewIns->SetSVars2(m_pStackPointer[0].var, m_pStackPointer[1].var);
    PushInterpType(interpType, NULL);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
}

void InterpCompiler::EmitStelem(InterpType interpType)
{
    // handle nint index case
    if (m_pStackPointer[-2].GetStackType() == StackTypeI8)
    {
        EmitNintIndexCheck(m_pStackPointer - 3, m_pStackPointer - 2);
    }

    m_pStackPointer[-1].BashStackTypeToI_ForLocalVariableAddress();
#ifdef TARGET_64BIT
    // nint and int32 can be used interchangeably. Add implicit conversions.
    if (m_pStackPointer[-1].GetStackType() == StackTypeI4 && g_stackTypeFromInterpType[interpType] == StackTypeI8)
        EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_I4);
#endif

    // Handle floating point conversions
    if (m_pStackPointer[-1].GetStackType() == StackTypeR4 && g_stackTypeFromInterpType[interpType] == StackTypeR8)
        EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
    else if (m_pStackPointer[-1].GetStackType() == StackTypeR8 && g_stackTypeFromInterpType[interpType] == StackTypeR4)
        EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_R8);

    m_pStackPointer -= 3;

    int32_t opcode = GetStelemForType(interpType);
    AddIns(opcode);
    m_pLastNewIns->SetSVars3(m_pStackPointer[0].var, m_pStackPointer[1].var, m_pStackPointer[2].var);
}

#if defined(TARGET_ARM64) && defined(TARGET_WINDOWS)
// WORKAROUND: https://developercommunity.visualstudio.com/t/noreturn-function-called-from-a-function/11035707
#pragma optimize("", off)
#endif
void InterpCompiler::EmitStaticFieldAddress(CORINFO_FIELD_INFO *pFieldInfo, CORINFO_RESOLVED_TOKEN *pResolvedToken)
{
    bool isBoxedStatic  = (pFieldInfo->fieldFlags & CORINFO_FLG_FIELD_STATIC_IN_HEAP) != 0;
    if ((pFieldInfo->fieldFlags & CORINFO_FLG_FIELD_INITCLASS) != 0)
    {
        CORINFO_GENERICHANDLE_RESULT embedInfo;
        m_compHnd->embedGenericHandle(pResolvedToken, true, m_methodInfo->ftn, &embedInfo);
        EmitPushHelperCall(CORINFO_HELP_INITCLASS, embedInfo, StackTypeI, NULL);
        m_pStackPointer--; // The InitClass helper doesn't actually return anything, so we pop the stack
    }

    switch (pFieldInfo->fieldAccessor)
    {
        case CORINFO_FIELD_STATIC_ADDRESS:
        case CORINFO_FIELD_STATIC_RVA_ADDRESS:
        {
            // const field address
            assert(pFieldInfo->fieldLookup.accessType == IAT_VALUE);
            AddIns(INTOP_LDPTR);
            PushInterpType(InterpTypeByRef, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            m_pLastNewIns->data[0] = GetDataItemIndex(pFieldInfo->fieldLookup.addr);
            break;
        }
        case CORINFO_FIELD_STATIC_TLS_MANAGED:
        case CORINFO_FIELD_STATIC_SHARED_STATIC_HELPER:
        {
            void *helperArg = NULL;
            switch (pFieldInfo->helper)
            {
                case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED:
                case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_OPTIMIZED:
                case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED2:
                case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED2_NOJITOPT:
                    helperArg = (void*)(size_t)m_compHnd->getThreadLocalFieldInfo(pResolvedToken->hField, false);
                    break;
                case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED:
                case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_OPTIMIZED:
                    helperArg = (void*)(size_t)m_compHnd->getThreadLocalFieldInfo(pResolvedToken->hField, true);
                    break;
                case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE_NOCTOR:
                case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE_NOCTOR:
                case CORINFO_HELP_GETDYNAMIC_GCTHREADSTATIC_BASE:
                case CORINFO_HELP_GETDYNAMIC_NONGCTHREADSTATIC_BASE:
                    helperArg = (void*)m_compHnd->getClassThreadStaticDynamicInfo(pResolvedToken->hClass);
                    break;
                case CORINFO_HELP_GETDYNAMIC_GCSTATIC_BASE:
                case CORINFO_HELP_GETDYNAMIC_NONGCSTATIC_BASE:
                case CORINFO_HELP_GETPINNED_GCSTATIC_BASE:
                case CORINFO_HELP_GETPINNED_NONGCSTATIC_BASE:
                case CORINFO_HELP_GETDYNAMIC_GCSTATIC_BASE_NOCTOR:
                case CORINFO_HELP_GETDYNAMIC_NONGCSTATIC_BASE_NOCTOR:
                case CORINFO_HELP_GETPINNED_GCSTATIC_BASE_NOCTOR:
                case CORINFO_HELP_GETPINNED_NONGCSTATIC_BASE_NOCTOR:
                    helperArg = (void*)m_compHnd->getClassStaticDynamicInfo(pResolvedToken->hClass);
                    break;

                default:
                    // TODO
                    assert(0);
                    break;
            }
            // Call helper to obtain thread static base address
            AddIns(INTOP_CALL_HELPER_P_P);
            m_pLastNewIns->data[0] = GetDataForHelperFtn(pFieldInfo->helper);
            m_pLastNewIns->data[1] = GetDataItemIndex(helperArg);
            PushInterpType(InterpTypeByRef, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

            // Add field offset
            m_pStackPointer--;
            AddIns(INTOP_ADD_P_IMM);
            m_pLastNewIns->data[0] = (int32_t)pFieldInfo->offset;
            m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
            PushInterpType(InterpTypeByRef, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            break;
        }
        case CORINFO_FIELD_STATIC_GENERICS_STATIC_HELPER:
        {
            CORINFO_GENERICHANDLE_RESULT embedInfo;
            m_compHnd->embedGenericHandle(pResolvedToken, true, m_methodInfo->ftn, &embedInfo);
            EmitPushHelperCall(pFieldInfo->helper, embedInfo, StackTypeByRef, NULL);

            // Add field offset
            m_pStackPointer--;
            AddIns(INTOP_ADD_P_IMM);
            m_pLastNewIns->data[0] = (int32_t)pFieldInfo->offset;
            m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
            PushInterpType(InterpTypeByRef, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            break;
        }
        case CORINFO_FIELD_STATIC_TLS:
        case CORINFO_FIELD_STATIC_ADDR_HELPER:
        {
            AddIns(INTOP_CALL_HELPER_P_P);
            m_pLastNewIns->data[0] = GetDataForHelperFtn(pFieldInfo->helper);
            m_pLastNewIns->data[1] = GetDataItemIndex(pResolvedToken->hField);
            PushInterpType(InterpTypeByRef, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            break;
        }
        default:
            BADCODE("Unsupported static field accessor");
            break;
    }

    if (isBoxedStatic)
    {
        // Obtain boxed instance ref
        m_pStackPointer--;
        AddIns(INTOP_LDIND_I);
        m_pLastNewIns->data[0] = 0;
        m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
        PushInterpType(InterpTypeO, NULL);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

        // Skip method table word
        m_pStackPointer--;
        AddIns(INTOP_ADD_P_IMM);
        m_pLastNewIns->data[0] = sizeof(void*);
        m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
        PushInterpType(InterpTypeByRef, NULL);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
    }
}
#if defined(TARGET_ARM64) && defined(TARGET_WINDOWS)
// WORKAROUND: https://developercommunity.visualstudio.com/t/noreturn-function-called-from-a-function/11035707
#pragma optimize( "", on )
#endif

void InterpCompiler::EmitStaticFieldAccess(InterpType interpFieldType, CORINFO_FIELD_INFO *pFieldInfo, CORINFO_RESOLVED_TOKEN *pResolvedToken, bool isLoad)
{
    switch (pFieldInfo->fieldAccessor)
    {
        case CORINFO_FIELD_INTRINSIC_ZERO:
            AddIns(INTOP_LDNULL);
            PushInterpType(InterpTypeI, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            break;
        case CORINFO_FIELD_INTRINSIC_EMPTY_STRING:
        {
            void *emptyString;
            InfoAccessType iat = m_compHnd->emptyStringLiteral(&emptyString);
            assert(iat == IAT_VALUE);
            AddIns(INTOP_LDPTR);
            PushInterpType(InterpTypeO, m_compHnd->getBuiltinClass(CLASSID_STRING));
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            m_pLastNewIns->data[0] = GetDataItemIndex(emptyString);
            break;
        }
        case CORINFO_FIELD_INTRINSIC_ISLITTLEENDIAN:
            // This is a field that is used to determine the endianness of the system
            AddIns(INTOP_LDC_I4);
#if BIGENDIAN
            m_pLastNewIns->data[0] = 0;
#else
            m_pLastNewIns->data[0] = 1;
#endif
            PushInterpType(InterpTypeI4, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            break;
        default:
            EmitStaticFieldAddress(pFieldInfo, pResolvedToken);
            if (isLoad)
                EmitLdind(interpFieldType, pFieldInfo->structType, 0);
            else
                EmitStind(interpFieldType, pFieldInfo->structType, 0, true, true /* enableImplicitArgConversionRules */);
            break;
    }
}

void InterpCompiler::EmitLdLocA(int32_t var)
{
    // Check for the unusual case of taking the address of the this pointer variable within a generic method which uses the this pointer as a generic context arg
    if (var == 0 && m_shadowCopyOfThisPointerHasVar)
    {
        m_shadowCopyOfThisPointerActuallyNeeded = true;
    }

    if (m_pCBB->clauseType == BBClauseFilter)
    {
        AddIns(INTOP_LOAD_FRAMEVAR);
        PushInterpType(InterpTypeI, NULL);
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        AddIns(INTOP_ADD_P_IMM);
        m_pLastNewIns->data[0] = m_pVars[var].offset;
        m_pLastNewIns->SetSVar(m_pStackPointer[-1].var);
        m_pStackPointer--;
        PushInterpType(InterpTypeByRef, NULL);
        m_pStackPointer[-1].SetAsLocalVariableAddress();
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        return;
    }

    AddIns(INTOP_LDLOCA);
    m_pLastNewIns->SetSVar(var);
    PushInterpType(InterpTypeByRef, NULL);
    m_pStackPointer[-1].SetAsLocalVariableAddress();
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
}

void InterpCompiler::EmitBox(StackInfo* pStackInfo, const CORINFO_GENERICHANDLE_RESULT &boxType, bool argByRef)
{
    CorInfoHelpFunc helpFunc = m_compHnd->getBoxHelper((CORINFO_CLASS_HANDLE)boxType.compileTimeHandle);
    DeclarePointerIsClass((CORINFO_CLASS_HANDLE)boxType.compileTimeHandle);
    if (argByRef)
    {
        EmitPushHelperCall_2(helpFunc, boxType, pStackInfo->var, StackTypeO, (CORINFO_CLASS_HANDLE)boxType.compileTimeHandle);
    }
    else
    {
        EmitPushHelperCall_Addr2(helpFunc, boxType, pStackInfo->var, StackTypeO, (CORINFO_CLASS_HANDLE)boxType.compileTimeHandle);
    }
    *pStackInfo = m_pStackPointer[-1];
    m_pStackPointer--;
}

constexpr uint8_t getLittleEndianByte(uint32_t value, int byteNum)
{
    return (value >> (byteNum * 8)) & 0xFF;
}

// Peeps
static OpcodePeepElement peepTypeEqualityCheckOpcodes[] = {
    { 0, CEE_LDTOKEN },
    { 5, CEE_CALL },
    { 10, CEE_LDTOKEN },
    { 15, CEE_CALL },
    { 20, CEE_CALL },
    { 25, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepConvRUn_R4Opcodes[] = {
    { 0, CEE_CONV_R_UN },
    { 1, CEE_CONV_R4 },
    { 2, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepStLdLoc0[] = {
    { 0, CEE_STLOC_0 },
    { 1, CEE_LDLOC_0 },
    { 2, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepStLdLoc1[] = {
    { 0, CEE_STLOC_1 },
    { 1, CEE_LDLOC_1 },
    { 2, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepStLdLoc2[] = {
    { 0, CEE_STLOC_2 },
    { 1, CEE_LDLOC_2 },
    { 2, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepStLdLoc3[] = {
    { 0, CEE_STLOC_3 },
    { 1, CEE_LDLOC_3 },
    { 2, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepStLdLoc_S[] = {
    { 0, CEE_STLOC_S },
    { 2, CEE_LDLOC_S },
    { 4, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepStLdLoc[] = {
    { 0, CEE_STLOC },
    { 4, CEE_LDLOC },
    { 8, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxUnboxOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_UNBOX_ANY },
    { 10, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxBrFalseOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_BRFALSE },
    { 10, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxBrFalseSOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_BRFALSE_S },
    { 7, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxBrTrueOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_BRTRUE },
    { 10, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxBrTrueSOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_BRTRUE_S },
    { 7, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxLdNullCeqOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_LDNULL },
    { 6, CEE_CEQ },
    { 8, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxLdNullCgtUnOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_LDNULL },
    { 6, CEE_CGT_UN },
    { 8, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxIsInstOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_ISINST },
    { 10, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxIsInstBrFalseOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_ISINST },
    { 10, CEE_BRFALSE },
    { 15, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxIsInstBrFalseSOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_ISINST },
    { 10, CEE_BRFALSE_S },
    { 12, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxIsInstBrTrueOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_ISINST },
    { 10, CEE_BRTRUE },
    { 15, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxIsInstBrTrueSOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_ISINST },
    { 10, CEE_BRTRUE_S },
    { 12, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxIsInstLdNullCgtUnOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_ISINST },
    { 10, CEE_LDNULL },
    { 11, CEE_CGT_UN },
    { 13, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepBoxIsInstUnboxAnyOpcodes[] = {
    { 0, CEE_BOX },
    { 5, CEE_ISINST },
    { 10, CEE_UNBOX_ANY },
    { 15, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepTypeValueTypeOpcodesOpcodes[] =  {
    { 0, CEE_LDTOKEN },
    { 5, CEE_CALL },
    { 10, CEE_CALL },
    { 15, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepInstanceLdftnDelegateOpcodes[] = {
    { 0, CEE_LDFTN },
    { 6, CEE_NEWOBJ},
    { 11, CEE_ILLEGAL } // End marker
};

static OpcodePeepElement peepInstanceLdVirtftnDelegateOpcodes[] = {
    { 0, CEE_DUP },
    { 1, CEE_LDVIRTFTN },
    { 7, CEE_NEWOBJ},
    { 12, CEE_ILLEGAL } // End marker
};

class InterpILOpcodePeeps
{
public:
    OpcodePeep peepTypeEqualityCheck = { peepTypeEqualityCheckOpcodes, &InterpCompiler::IsTypeEqualityCheckPeep, &InterpCompiler::ApplyTypeEqualityCheckPeep, "TypeEqualityCheck" };
    OpcodePeep peepConvRUn_R4 = { peepConvRUn_R4Opcodes, &InterpCompiler::IsConvRUnR4Peep, &InterpCompiler::ApplyConvRUnR4Peep, "ConvRUn_R4" };
    OpcodePeep peepStoreLoad0 = { peepStLdLoc0, &InterpCompiler::IsStoreLoadPeep, &InterpCompiler::ApplyStoreLoadPeep, "StoreLoad0" };
    OpcodePeep peepStoreLoad1 = { peepStLdLoc1, &InterpCompiler::IsStoreLoadPeep, &InterpCompiler::ApplyStoreLoadPeep, "StoreLoad1" };
    OpcodePeep peepStoreLoad2 = { peepStLdLoc2, &InterpCompiler::IsStoreLoadPeep, &InterpCompiler::ApplyStoreLoadPeep, "StoreLoad2" };
    OpcodePeep peepStoreLoad3 = { peepStLdLoc3, &InterpCompiler::IsStoreLoadPeep, &InterpCompiler::ApplyStoreLoadPeep, "StoreLoad3" };
    OpcodePeep peepStoreLoadS = { peepStLdLoc_S, &InterpCompiler::IsStoreLoadPeep, &InterpCompiler::ApplyStoreLoadPeep, "StoreLoadS" };
    OpcodePeep peepStoreLoad = { peepStLdLoc, &InterpCompiler::IsStoreLoadPeep, &InterpCompiler::ApplyStoreLoadPeep, "StoreLoad" };
    OpcodePeep peepBoxUnbox = { peepBoxUnboxOpcodes, &InterpCompiler::IsBoxUnboxPeep, &InterpCompiler::ApplyBoxUnboxPeep, "BoxUnbox" };
    OpcodePeep peepBoxBrFalse = { peepBoxBrFalseOpcodes, &InterpCompiler::IsBoxBrTrueFalsePeep, &InterpCompiler::ApplyBoxBrTrueFalsePeep, "BoxBrFalse" };
    OpcodePeep peepBoxBrFalseS = { peepBoxBrFalseSOpcodes, &InterpCompiler::IsBoxBrTrueFalsePeep, &InterpCompiler::ApplyBoxBrTrueFalsePeep, "BoxBrFalseS" };
    OpcodePeep peepBoxBrTrue = { peepBoxBrTrueOpcodes, &InterpCompiler::IsBoxBrTrueFalsePeep, &InterpCompiler::ApplyBoxBrTrueFalsePeep, "BoxBrTrue" };
    OpcodePeep peepBoxBrTrueS = { peepBoxBrTrueSOpcodes, &InterpCompiler::IsBoxBrTrueFalsePeep, &InterpCompiler::ApplyBoxBrTrueFalsePeep, "BoxBrTrueS" };
    OpcodePeep peepBoxLdNullCeq = { peepBoxLdNullCeqOpcodes, &InterpCompiler::IsBoxBrTrueFalsePeep, &InterpCompiler::ApplyBoxLdNullPeep, "BoxLdNullCeq" };
    OpcodePeep peepBoxLdNullCgtUn = { peepBoxLdNullCgtUnOpcodes, &InterpCompiler::IsBoxBrTrueFalsePeep, &InterpCompiler::ApplyBoxLdNullPeep, "BoxLdNullCgtUn" };
    OpcodePeep peepBoxIsInst = { peepBoxIsInstOpcodes, &InterpCompiler::IsBoxIsInstPeep, &InterpCompiler::ApplyBoxIsInstPeep, "BoxIsInst" };
    OpcodePeep peepBoxIsInstBrFalse = { peepBoxIsInstBrFalseSOpcodes, &InterpCompiler::IsBoxIsInstBrTrueFalsePeep, &InterpCompiler::ApplyBoxIsInstBrTrueFalsePeep, "BoxIsInstBrFalse" };
    OpcodePeep peepBoxIsInstBrFalseS = { peepBoxIsInstBrFalseSOpcodes, &InterpCompiler::IsBoxIsInstBrTrueFalsePeep, &InterpCompiler::ApplyBoxIsInstBrTrueFalsePeep, "BoxIsInstBrFalseS" };
    OpcodePeep peepBoxIsInstBrTrue = { peepBoxIsInstBrTrueOpcodes, &InterpCompiler::IsBoxIsInstBrTrueFalsePeep, &InterpCompiler::ApplyBoxIsInstBrTrueFalsePeep, "BoxIsInstBrTrue" };
    OpcodePeep peepBoxIsInstBrTrueS = { peepBoxIsInstBrTrueSOpcodes, &InterpCompiler::IsBoxIsInstBrTrueFalsePeep, &InterpCompiler::ApplyBoxIsInstBrTrueFalsePeep, "BoxIsInstBrTrueS" };
    OpcodePeep peepBoxIsInstLdNullCgtUn = { peepBoxIsInstLdNullCgtUnOpcodes, &InterpCompiler::IsBoxIsInstLdNullCgtUnPeep, &InterpCompiler::ApplyBoxIsInstLdNullCgtUnPeep, "BoxIsInstLdNullCgtUn" };
    OpcodePeep peepBoxIsInstUnboxAny = { peepBoxIsInstUnboxAnyOpcodes, &InterpCompiler::IsBoxIsInstUnboxAnyPeep, &InterpCompiler::ApplyBoxIsInstUnboxAnyPeep, "BoxIsInstUnboxAny" };
    OpcodePeep peepTypeValueType = { peepTypeValueTypeOpcodesOpcodes, &InterpCompiler::IsTypeValueTypePeep, &InterpCompiler::ApplyTypeValueTypePeep, "TypeValueType" };
    OpcodePeep peepLdftnDelegateCtor = { peepInstanceLdftnDelegateOpcodes, &InterpCompiler::IsLdftnDelegateCtorPeep, &InterpCompiler::ApplyLdftnDelegateCtorPeep, "LdftnDelegateCtor" };
    OpcodePeep peepLdvirtftnDelegateCtor = { peepInstanceLdVirtftnDelegateOpcodes, &InterpCompiler::IsLdftnDelegateCtorPeep, &InterpCompiler::ApplyLdftnDelegateCtorPeep, "LdvirtftnDelegateCtor" };

public:
    OpcodePeep* Peeps[26] = {
        &peepTypeEqualityCheck,
        &peepConvRUn_R4, // This peep is not an optimization. It is for correctness.
        &peepStoreLoad,
        &peepStoreLoad1,
        &peepStoreLoad2,
        &peepStoreLoad3,
        &peepStoreLoadS,
        &peepStoreLoad0,
        &peepBoxUnbox,
        &peepBoxBrFalse,
        &peepBoxBrFalseS,
        &peepBoxBrTrue,
        &peepBoxBrTrueS,
        &peepBoxLdNullCeq,
        &peepBoxLdNullCgtUn,
        // The BoxIsInst peep must be before the other peeps that start with BoxIsInst
        // It applies only to Box used on non-ByRefLike types
        &peepBoxIsInst,
        &peepBoxIsInstBrFalse,
        &peepBoxIsInstBrFalseS,
        &peepBoxIsInstBrTrue,
        &peepBoxIsInstBrTrueS,
        &peepBoxIsInstLdNullCgtUn,
        &peepBoxIsInstUnboxAny,
        &peepTypeValueType,
        &peepLdftnDelegateCtor,
        &peepLdvirtftnDelegateCtor,
        NULL };

    bool FindAndApplyPeep(InterpCompiler* compiler)
    {
        return compiler->FindAndApplyPeep(Peeps);
    }
} ILOpcodePeeps;

struct LdftnDelegateCtorPeepInfo
{
    CORINFO_RESOLVED_TOKEN ldftnResolvedToken;
    CORINFO_RESOLVED_TOKEN newObjResolvedToken;
    bool isLdVirtFtn = false;
    DelegateCtorArgs ctorData;
    CORINFO_METHOD_HANDLE alternateCtor = NULL;
};

bool InterpCompiler::IsLdftnDelegateCtorPeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    LdftnDelegateCtorPeepInfo peepInfo;
    int ldftnOpcodeIndex = 0;

    if (pattern[0].opcode == CEE_DUP)
    {
        peepInfo.isLdVirtFtn = true;
        ldftnOpcodeIndex = 1;
    }
    ResolveToken(getU4LittleEndian(ip + pattern[ldftnOpcodeIndex].offsetIntoPeep + 2), CORINFO_TOKENKIND_Method, &peepInfo.ldftnResolvedToken);
    if (peepInfo.ldftnResolvedToken.hMethod == NULL)
    {
        return false;
    }

    ResolveToken(getU4LittleEndian(ip + pattern[ldftnOpcodeIndex + 1].offsetIntoPeep + 1), CORINFO_TOKENKIND_NewObj, &peepInfo.newObjResolvedToken);
    if (peepInfo.newObjResolvedToken.hMethod == NULL)
    {
        return false;
    }

    if ((m_compHnd->getClassAttribs(peepInfo.newObjResolvedToken.hClass) & CORINFO_FLG_DELEGATE) == 0)
    {
        return false;
    }

    // The jit is expected to call the getNewHelper api to trigger a set of validations
    bool hasSideEffects = false;
    m_compHnd->getNewHelper(peepInfo.newObjResolvedToken.hClass, &hasSideEffects);

    peepInfo.ctorData.pMethod = m_methodInfo->ftn;
    peepInfo.ctorData.pArg3   = nullptr;
    peepInfo.ctorData.pArg4   = nullptr;
    peepInfo.ctorData.pArg5   = nullptr;

    peepInfo.alternateCtor = m_compHnd->GetDelegateCtor(peepInfo.newObjResolvedToken.hMethod, peepInfo.newObjResolvedToken.hClass, peepInfo.ldftnResolvedToken.hMethod, &peepInfo.ctorData);
    if (peepInfo.alternateCtor == peepInfo.newObjResolvedToken.hMethod)
    {
        return false;
    }

    LdftnDelegateCtorPeepInfo *pPeepInfo = new (getAllocator(IMK_DelegateCtorPeep)) LdftnDelegateCtorPeepInfo();
    *pPeepInfo = peepInfo;
    *ppComputedInfo = pPeepInfo;
    return true;
}

int InterpCompiler::ApplyLdftnDelegateCtorPeep(const uint8_t* ip, OpcodePeepElement* pattern, void* pComputedInfo)
{
    LdftnDelegateCtorPeepInfo *peepInfo = (LdftnDelegateCtorPeepInfo*)pComputedInfo;
    // If there is a virtual load scenario, implement the dup
    if (pattern[0].opcode == CEE_DUP)
    {
        EmitDup();
    }

    // Do the function pointer load
    EmitLdftn(&peepInfo->ldftnResolvedToken, peepInfo->isLdVirtFtn);

    // Load any extra args needed for the alternate delegate constructor
    int extraArgCount = 0;
    if (peepInfo->ctorData.pArg3 != NULL)
    {
        EmitLoadPointer((intptr_t)peepInfo->ctorData.pArg3);
        extraArgCount++;
        if (peepInfo->ctorData.pArg4 != NULL)
        {
            EmitLoadPointer((intptr_t)peepInfo->ctorData.pArg4);
            extraArgCount++;
            if (peepInfo->ctorData.pArg5 != NULL)
            {
                EmitLoadPointer((intptr_t)peepInfo->ctorData.pArg5);
                extraArgCount++;
            }
        }
    }

    // Then emit the call to the alternate constructor

    CORINFO_CALL_INFO callInfo;
    CORINFO_CALLINFO_FLAGS flags = (CORINFO_CALLINFO_FLAGS)(CORINFO_CALLINFO_ALLOWINSTPARAM | CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_DISALLOW_STUB);
    m_compHnd->getCallInfo(&peepInfo->newObjResolvedToken, NULL, m_methodInfo->ftn, flags, &callInfo);

    // Inject call to callsite callout helper
    EmitCallsiteCallout(callInfo.accessAllowed, &callInfo.callsiteCalloutHelper);

    // Setup the arguments for the call
    int32_t *callArgs = getAllocator(IMK_CallInfo).allocate<int32_t>(3 + extraArgCount + 1);
    callArgs[3 + extraArgCount] = CALL_ARGS_TERMINATOR;
    for (int i = 0; i < 2 + extraArgCount; i++)
    {
        callArgs[2 + extraArgCount - i] = m_pStackPointer[-1].var;
        m_pStackPointer--;
    }

    PushInterpType(InterpTypeO, NULL);
    PushInterpType(InterpTypeO, NULL);
    CORINFO_GENERICHANDLE_RESULT newObjGenericHandleEmbedInfo;
    m_compHnd->embedGenericHandle(&peepInfo->newObjResolvedToken, true, m_methodInfo->ftn, &newObjGenericHandleEmbedInfo);
    GenericHandleData newObjData = GenericHandleToGenericHandleData(newObjGenericHandleEmbedInfo);

    int32_t newObjDVar = m_pStackPointer[-2].var;
    int32_t newObjThisVar = m_pStackPointer[-1].var;
    m_pStackPointer--;
    AddIns(INTOP_DEF);
    m_pLastNewIns->SetDVar(newObjThisVar);
    callArgs[0] = newObjThisVar;

    if (newObjData.argType == HelperArgType::GenericResolution)
    {
        // newobj of type known only through a generic dictionary lookup.
        AddIns(INTOP_NEWOBJ_GENERIC);
        m_pLastNewIns->SetSVars2(CALL_ARGS_SVAR, newObjData.genericVar);
        m_pLastNewIns->data[1] = newObjData.dataItemIndex;
    }
    else
    {
        // Normal newobj call
        AddIns(INTOP_NEWOBJ);
        m_pLastNewIns->data[1] = newObjData.dataItemIndex;
    }

    m_pLastNewIns->data[0] = GetDataItemIndex(peepInfo->alternateCtor);
    m_pLastNewIns->SetDVar(newObjDVar);
    m_pLastNewIns->SetSVar(CALL_ARGS_SVAR);

    m_pLastNewIns->flags |= INTERP_INST_FLAG_CALL;
    m_pLastNewIns->info.pCallInfo = new (getAllocator(IMK_CallInfo)) InterpCallInfo();
    m_pLastNewIns->info.pCallInfo->pCallArgs = callArgs;

    return -1;
}

bool InterpCompiler::ResolveAsyncCallToken(const uint8_t* ip, const CORINFO_RESOLVED_TOKEN* awaitToken)
{
    ResolveToken(getU4LittleEndian(ip + 1), CORINFO_TOKENKIND_Await, &m_resolvedAsyncCallToken);
    if (m_resolvedAsyncCallToken.hMethod == NULL)
    {
        return false;
    }

    // In normal cases a Task<T>-returning function is followed by 'T AsyncHelpers.Await(Task<T>)'.
    // However, it is also legal IL to follow it up with 'void AsyncHelpers.Await(Task)'. Such IL may occur
    // in C# code like `await (Task)Foo()`.
    // In the latter case, the IL does not expect a pushed IL entry, but we are going to push one as part
    // of handling the call.
    // To differentiate the cases we can look for a MethodSpec token since that unequivocally means
    // 'T AsyncHelpers.Await(Task<T>)'; if not seen then this is the void overload and we know to discard
    // the additional IL entry.
    m_isVoidAwait = (awaitToken != NULL) && (TypeFromToken(awaitToken->token) != mdtMethodSpec);
    return true;
}

bool InterpCompiler::IsRuntimeAsyncCall(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    CORINFO_RESOLVED_TOKEN awaitResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[0].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &awaitResolvedToken);
    if (!m_compHnd->isIntrinsic(awaitResolvedToken.hMethod) ||
        GetNamedIntrinsic(m_compHnd, m_methodHnd, awaitResolvedToken.hMethod) != NI_System_Runtime_CompilerServices_AsyncHelpers_Await)
    {
        return false;
    }

    if (!ResolveAsyncCallToken(ip, &awaitResolvedToken))
    {
        return false;
    }
    m_currentContinuationContextHandling = ContinuationContextHandling::ContinueOnCapturedContext;
    return true;
}

bool InterpCompiler::IsRuntimeAsyncCallConfigureAwaitTask(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    // IL pattern:
    // # CALL | CALLVIRT at offset 0
    // # LDC_I4_0 | LDC_I4_1
    // CALLVIRT
    // CALL

    switch (*(ip + pattern[0].offsetIntoPeep - 1))
    {
        case CEE_LDC_I4_0:
            m_currentContinuationContextHandling = ContinuationContextHandling::ContinueOnThreadPool;
            break;
        case CEE_LDC_I4_1:
            m_currentContinuationContextHandling = ContinuationContextHandling::ContinueOnCapturedContext;
            break;
        default:
            return false;
    }

    CORINFO_RESOLVED_TOKEN configureAwaitResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[0].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &configureAwaitResolvedToken);
    if (!m_compHnd->isIntrinsic(configureAwaitResolvedToken.hMethod) ||
        GetNamedIntrinsic(m_compHnd, m_methodHnd, configureAwaitResolvedToken.hMethod) != NI_System_Threading_Tasks_Task_ConfigureAwait)
    {
        return false;
    }

    CORINFO_RESOLVED_TOKEN awaitResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[1].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &awaitResolvedToken);
    if (!m_compHnd->isIntrinsic(awaitResolvedToken.hMethod) ||
        GetNamedIntrinsic(m_compHnd, m_methodHnd, awaitResolvedToken.hMethod) != NI_System_Runtime_CompilerServices_AsyncHelpers_Await)
    {
        return false;
    }

    return ResolveAsyncCallToken(ip, &awaitResolvedToken);
}

bool InterpCompiler::IsRuntimeAsyncCallConfigureAwaitValueTaskExactStLoc(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    // IL pattern:
    // # CALL | CALLVIRT at offset 0
    // # STLOC_0 | STLOC_1 | STLOC_2 | STLOC_3
    // LDLOCA | LDLOCA_S
    // # LDC_I4_0 | LDC_I4_1
    // CALL
    // CALL

    uint32_t stLocVar = 0;
    uint32_t ldlocaVar = 0;

    switch (*(ip + pattern[0].offsetIntoPeep - 1))
    {
        case CEE_STLOC_0:
            stLocVar = 0;
            break;
        case CEE_STLOC_1:
            stLocVar = 1;
            break;
        case CEE_STLOC_2:
            stLocVar = 2;
            break;
        case CEE_STLOC_3:
            stLocVar = 3;
            break;
        default:
            return false;
    }

    switch (*(ip + pattern[0].offsetIntoPeep))
    {
        case CEE_LDLOCA_S:
            ldlocaVar = (ip + pattern[0].offsetIntoPeep)[1];
            break;
        default:
            // Must be LDLOCA
            ldlocaVar = getU2LittleEndian(ip + pattern[0].offsetIntoPeep + 2);
            break;
    }

    if (ldlocaVar != stLocVar || stLocVar >= m_methodInfo->locals.numArgs)
    {
        return false;
    }

    switch (*(ip + pattern[1].offsetIntoPeep - 1))
    {
        case CEE_LDC_I4_0:
            m_currentContinuationContextHandling = ContinuationContextHandling::ContinueOnThreadPool;
            break;
        case CEE_LDC_I4_1:
            m_currentContinuationContextHandling = ContinuationContextHandling::ContinueOnCapturedContext;
            break;
        default:
            return false;
    }

    CORINFO_RESOLVED_TOKEN configureAwaitResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[1].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &configureAwaitResolvedToken);
    if (!m_compHnd->isIntrinsic(configureAwaitResolvedToken.hMethod) ||
        GetNamedIntrinsic(m_compHnd, m_methodHnd, configureAwaitResolvedToken.hMethod) != NI_System_Threading_Tasks_Task_ConfigureAwait)
    {
        return false;
    }

    CORINFO_RESOLVED_TOKEN awaitResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[2].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &awaitResolvedToken);
    if (!m_compHnd->isIntrinsic(awaitResolvedToken.hMethod) ||
        GetNamedIntrinsic(m_compHnd, m_methodHnd, awaitResolvedToken.hMethod) != NI_System_Runtime_CompilerServices_AsyncHelpers_Await)
    {
        return false;
    }

    return ResolveAsyncCallToken(ip, &awaitResolvedToken);
}

bool InterpCompiler::IsRuntimeAsyncCallConfigureAwaitValueTask(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    // IL pattern:
    // # CALL | CALLVIRT at offset 0
    // STLOC | STLOC_S
    // LDLOCA | LDLOCA_S
    // # LDC_I4_0 | LDC_I4_1
    // CALL
    // CALL

    uint32_t stLocVar = 0;
    uint32_t ldlocaVar = 0;

    switch (*(ip + pattern[0].offsetIntoPeep))
    {
        case CEE_STLOC_S:
            stLocVar = (ip + pattern[0].offsetIntoPeep)[1];
            break;
        default:
            // Must be STLOC
            stLocVar = getU2LittleEndian(ip + pattern[0].offsetIntoPeep + 2);
            break;
    }

    switch (*(ip + pattern[1].offsetIntoPeep))
    {
        case CEE_LDLOCA_S:
            ldlocaVar = (ip + pattern[1].offsetIntoPeep)[1];
            break;
        default:
            // Must be LDLOCA
            ldlocaVar = getU2LittleEndian(ip + pattern[1].offsetIntoPeep + 2);
            break;
    }

    if (ldlocaVar != stLocVar || stLocVar >= m_methodInfo->locals.numArgs)
    {
        return false;
    }

    switch (*(ip + pattern[2].offsetIntoPeep - 1))
    {
        case CEE_LDC_I4_0:
            m_currentContinuationContextHandling = ContinuationContextHandling::ContinueOnThreadPool;
            break;
        case CEE_LDC_I4_1:
            m_currentContinuationContextHandling = ContinuationContextHandling::ContinueOnCapturedContext;
            break;
        default:
            return false;
    }

    CORINFO_RESOLVED_TOKEN configureAwaitResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[2].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &configureAwaitResolvedToken);
    if (!m_compHnd->isIntrinsic(configureAwaitResolvedToken.hMethod) ||
        GetNamedIntrinsic(m_compHnd, m_methodHnd, configureAwaitResolvedToken.hMethod) != NI_System_Threading_Tasks_Task_ConfigureAwait)
    {
        return false;
    }

    CORINFO_RESOLVED_TOKEN awaitResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[3].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &awaitResolvedToken);
    if (!m_compHnd->isIntrinsic(awaitResolvedToken.hMethod) ||
        GetNamedIntrinsic(m_compHnd, m_methodHnd, awaitResolvedToken.hMethod) != NI_System_Runtime_CompilerServices_AsyncHelpers_Await)
    {
        return false;
    }

    return ResolveAsyncCallToken(ip, &awaitResolvedToken);
}

bool InterpCompiler::IsRuntimeAsyncCallRetOrJmpInAsyncVersion(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    if (!ResolveAsyncCallToken(ip))
    {
        return false;
    }

    m_currentContinuationContextHandling = ContinuationContextHandling::None;
    m_asyncVersionIsTailCalling = true;
    return true;
}

int InterpCompiler::ApplyAsyncVersionPeepSkipToRet(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    while (pattern->opcode != CEE_RET)
    {
        assert(pattern->opcode != CEE_ILLEGAL);
        pattern++;
    }

    return pattern->offsetIntoPeep;
}

bool InterpCompiler::IsRuntimeAsyncCallNewobjRetInAsyncVersion(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    CORINFO_RESOLVED_TOKEN ctorResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[0].offsetIntoPeep + 1), CORINFO_TOKENKIND_NewObj, &ctorResolvedToken);
    if (!m_compHnd->isIntrinsic(ctorResolvedToken.hMethod))
    {
        return false;
    }

    NamedIntrinsic ni = GetNamedIntrinsic(m_compHnd, m_methodHnd, ctorResolvedToken.hMethod);
    if (ni != NI_System_Threading_Tasks_ValueTask__ctor && ni != NI_System_Threading_Tasks_ValueTask_1__ctor)
    {
        return false;
    }

    CORINFO_SIG_INFO sig;
    m_compHnd->getMethodSig(ctorResolvedToken.hMethod, &sig, nullptr);

    if (sig.numArgs != 1)
    {
        return false;
    }

    if (m_methodInfo->args.retType != CORINFO_TYPE_VOID)
    {
        // Since we validated that this instance is being returned
        // this can only be ValueTask<T> at this point.
        assert((sig.sigInst.classInstCount == 1) && (sig.sigInst.methInstCount == 0));
        CORINFO_CLASS_HANDLE paramClass = m_compHnd->getArgClass(&sig, sig.args);
        if (paramClass == sig.sigInst.classInst[0])
        {
            // This is "class ValueTask<T> { ValueTask(T value) }" overload
            // which is not what we are looking for
            return false;
        }
    }

    if (!ResolveAsyncCallToken(ip))
    {
        return false;
    }

    m_currentContinuationContextHandling = ContinuationContextHandling::None;
    m_asyncVersionIsTailCalling = true;
    return true;
}

bool InterpCompiler::IsRuntimeAsyncCallAsTaskRetInAsyncVersion(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    uint32_t stLocVar = 0;
    uint32_t ldlocaVar = 0;

    switch (*(ip + pattern[0].offsetIntoPeep))
    {
        case CEE_STLOC_S:
            stLocVar = (ip + pattern[0].offsetIntoPeep)[1];
            break;
        default:
            // Must be STLOC
            stLocVar = getU2LittleEndian(ip + pattern[0].offsetIntoPeep + 2);
            break;
    }

    switch (*(ip + pattern[1].offsetIntoPeep))
    {
        case CEE_LDLOCA_S:
            ldlocaVar = (ip + pattern[1].offsetIntoPeep)[1];
            break;
        default:
            // Must be LDLOCA
            ldlocaVar = getU2LittleEndian(ip + pattern[1].offsetIntoPeep + 2);
            break;
    }

    if (ldlocaVar != stLocVar || stLocVar >= m_methodInfo->locals.numArgs)
    {
        return false;
    }

    CORINFO_RESOLVED_TOKEN asTaskResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[2].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &asTaskResolvedToken);
    if (!m_compHnd->isIntrinsic(asTaskResolvedToken.hMethod))
    {
        return false;
    }

    NamedIntrinsic ni = GetNamedIntrinsic(m_compHnd, m_methodHnd, asTaskResolvedToken.hMethod);
    if (ni != NI_System_Threading_Tasks_ValueTask_AsTask && ni != NI_System_Threading_Tasks_ValueTask_1_AsTask)
    {
        return false;
    }

    if (!ResolveAsyncCallToken(ip))
    {
        return false;
    }

    m_currentContinuationContextHandling = ContinuationContextHandling::None;
    m_asyncVersionIsTailCalling = true;
    m_isValueTaskAdaptedToTask = true;
    return true;
}

bool InterpCompiler::IsRuntimeAsyncCallAsTaskRetInAsyncVersionExact(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    // IL pattern:
    // CALL | CALLVIRT at offset 0
    // # STLOC_0 | STLOC_1 | STLOC_2 | STLOC_3 at offset 5
    // # LDLOCA | LDLOCA_S at offset 6
    // # CALL
    // # RET

    uint32_t stLocVar = 0;
    uint32_t ldlocaVar = 0;

    switch (*(ip + pattern[0].offsetIntoPeep - 1))
    {
        case CEE_STLOC_0:
            stLocVar = 0;
            break;
        case CEE_STLOC_1:
            stLocVar = 1;
            break;
        case CEE_STLOC_2:
            stLocVar = 2;
            break;
        case CEE_STLOC_3:
            stLocVar = 3;
            break;
        default:
            return false;
    }

    switch (*(ip + pattern[0].offsetIntoPeep))
    {
        case CEE_LDLOCA_S:
            ldlocaVar = (ip + pattern[0].offsetIntoPeep)[1];
            break;
        default:
            // Must be LDLOCA
            ldlocaVar = getU2LittleEndian(ip + pattern[0].offsetIntoPeep + 2);
            break;
    }

    if (ldlocaVar != stLocVar || stLocVar >= m_methodInfo->locals.numArgs)
    {
        return false;
    }

    CORINFO_RESOLVED_TOKEN asTaskResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[1].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &asTaskResolvedToken);
    if (!m_compHnd->isIntrinsic(asTaskResolvedToken.hMethod))
    {
        return false;
    }

    NamedIntrinsic ni = GetNamedIntrinsic(m_compHnd, m_methodHnd, asTaskResolvedToken.hMethod);
    if (ni != NI_System_Threading_Tasks_ValueTask_AsTask && ni != NI_System_Threading_Tasks_ValueTask_1_AsTask)
    {
        return false;
    }

    if (!ResolveAsyncCallToken(ip))
    {
        return false;
    }

    m_currentContinuationContextHandling = ContinuationContextHandling::None;
    m_asyncVersionIsTailCalling = true;
    m_isValueTaskAdaptedToTask = true;
    return true;
}

int InterpCompiler::ApplyConvRUnR4Peep(const uint8_t* ip, OpcodePeepElement* peep, void* computedInfo)
{
    // Replace with CONV_R4_UN
    CHECK_STACK(1);
    m_pStackPointer[-1].BashStackTypeToI_ForConvert();
    switch (m_pStackPointer[-1].GetStackType())
    {
    case StackTypeR4:
        break;
    case StackTypeR8:
        EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_R8);
        break;
    case StackTypeI8:
        EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_UN_I8);
        break;
    case StackTypeI4:
        EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_UN_I4);
        break;
    default:
        BADCODE("conv.r.un operand must be R4, R8, I4 or I8");
        break;
    }

    return -1;
}

bool InterpCompiler::FindAndApplyPeep(OpcodePeep* Peeps[])
{
    const uint8_t* ip = m_ip;

    for (int i = 0; Peeps[i] != NULL; i++)
    {
        OpcodePeep *peep = Peeps[i];
        bool skipToNextPeep = false;

        // Check to see if peep applies to the current block just looking at the IL streams
        // starting at the current ip.
        int iPeepOpCode = 0;
        for (; peep->pattern[iPeepOpCode].opcode != CEE_ILLEGAL; iPeepOpCode++)
        {
            const uint8_t *ipForOpcode = ip + peep->pattern[iPeepOpCode].offsetIntoPeep;

            if (ipForOpcode >= m_pILCode + m_ILCodeSize)
            {
                // Ran off the end of the IL code
                skipToNextPeep = true;
                break;
            }

            if (peep->pattern[iPeepOpCode].opcode != CEEDecodeOpcode(&ipForOpcode))
            {
                // Opcode does not match
                skipToNextPeep = true;
                break;
            }
        }
        if (skipToNextPeep)
            continue;

        // Peeps don't necessarily contain all the opcodes that should match. The opcodes that we
        // are matching in the peep have not been reached yet by the compiler, so we don't have
        // the `m_ppOffsetToBB` offset initialized for them, since this is initialized only for
        // the first instruction in the bblock. We therefore need to scan all offsets looking for
        // a new bblock.
        int32_t startOffset = (int32_t)(ip - m_pILCode);
        int32_t endOffset = startOffset + peep->pattern[iPeepOpCode].offsetIntoPeep;
        for (int32_t ilOffset = startOffset + 1; ilOffset < endOffset; ilOffset++)
        {
            InterpBasicBlock *pNewBB = m_ppOffsetToBB[ilOffset];
            if (pNewBB != NULL && m_pCBB != pNewBB)
            {
                skipToNextPeep = true;
                break;
            }
        }
        if (skipToNextPeep)
            continue;

        // The IL opcode pattern matches, now to check the more non-opcode conditions
        void* computedInfo;
        if ((this->*(peep->CheckIfTokensAllowPeepToBeUsedFunc))(ip, peep->pattern, &computedInfo))
        {
            INTERP_DUMP("Applying peep: %s\n", peep->Name);
            // The peep applies, so apply it
            int skip = (this->*(peep->ApplyPeepFunc))(ip, peep->pattern, computedInfo);
            if (skip == -1)
            {
                skip = (int)peep->GetPeepSize();
            }
            m_ip = ip + skip;
            return true;
        }
    }
    return false;
}

bool InterpCompiler::IsTypeEqualityCheckPeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    // We need to check that the two ldtokens are for the same type

    CORINFO_RESOLVED_TOKEN firstResolvedToken;
    assert(pattern[0].opcode == CEE_LDTOKEN);
    ResolveToken(getU4LittleEndian(ip + pattern[0].offsetIntoPeep + 1), CORINFO_TOKENKIND_Ldtoken, &firstResolvedToken);

    CORINFO_RESOLVED_TOKEN secondResolvedToken;
    assert(pattern[2].opcode == CEE_LDTOKEN);
    ResolveToken(getU4LittleEndian(ip + pattern[2].offsetIntoPeep + 1), CORINFO_TOKENKIND_Ldtoken, &secondResolvedToken);

    if (firstResolvedToken.hField != NULL || secondResolvedToken.hField != NULL)
    {
        // We only handle type tokens
        return false;
    }
    if (firstResolvedToken.hMethod != NULL || secondResolvedToken.hMethod != NULL)
    {
        // We only handle type tokens
        return false;
    }
    TypeCompareState compareResult = m_compHnd->compareTypesForEquality(firstResolvedToken.hClass, secondResolvedToken.hClass);
    if (compareResult == TypeCompareState::May)
    {
        // We can't optimize this if we can't prove the types are the same or different
        return false;
    }

    // Check to see that the calls to System.Type System.Type::GetTypeFromHandle(valuetype System.RuntimeTypeHandle) are the expected ones
    assert(pattern[1].opcode == CEE_CALL);
    assert(pattern[3].opcode == CEE_CALL);
    mdToken tkCallGetTypeFromHandleToken = getU4LittleEndian(ip + pattern[1].offsetIntoPeep + 1);
    if (tkCallGetTypeFromHandleToken != getU4LittleEndian(ip + pattern[3].offsetIntoPeep + 1))
    {
        // GetTypeFromHandle calls are not the same
        return false;
    }
    CORINFO_RESOLVED_TOKEN getTypeFromHandleResolvedToken;
    ResolveToken(tkCallGetTypeFromHandleToken, CORINFO_TOKENKIND_Method, &getTypeFromHandleResolvedToken);
    CORINFO_CALLINFO_FLAGS flags = (CORINFO_CALLINFO_FLAGS)(CORINFO_CALLINFO_ALLOWINSTPARAM | CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_DISALLOW_STUB);

    CORINFO_CALL_INFO callInfo;
    m_compHnd->getCallInfo(&getTypeFromHandleResolvedToken, NULL, m_methodInfo->ftn, flags, &callInfo);
    if (!(callInfo.methodFlags & CORINFO_FLG_INTRINSIC))
    {
        // The call is not intrinsic, so we can't optimize it
        return false;
    }

    NamedIntrinsic ni = GetNamedIntrinsic(m_compHnd, m_methodHnd, callInfo.hMethod);
    if (ni != NI_System_Type_GetTypeFromHandle)
    {
        // The call is not System.Type::GetTypeFromHandle
        return false;
    }

    CORINFO_RESOLVED_TOKEN typeEqualityCheckFunctionResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[4].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &typeEqualityCheckFunctionResolvedToken);
    m_compHnd->getCallInfo(&typeEqualityCheckFunctionResolvedToken, NULL, m_methodInfo->ftn, flags, &callInfo);
    ni = GetNamedIntrinsic(m_compHnd, m_methodHnd, callInfo.hMethod);

    if ((ni != NI_System_Type_op_Equality) && (ni != NI_System_Type_op_Inequality))
    {
        // The call is not System.Type::op_Equality or System.Type::op_Inequality
        return false;
    }

    if (compareResult == TypeCompareState::MustNot)
    {
        // The types are definitely not equal, so we can optimize this to a constant result
        *ppComputedInfo = (void*)(size_t)((ni == NI_System_Type_op_Equality) ? 0 : 1);
        return true;
    }
    else
    {
        assert(compareResult == TypeCompareState::Must);
        // The types are definitely equal, so we can optimize this to a constant result
        *ppComputedInfo = (void*)(size_t)((ni == NI_System_Type_op_Equality) ? 1 : 0);
        return true;
    }
}

int InterpCompiler::ApplyTypeEqualityCheckPeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    int resultValue = (int)(size_t)computedInfo;

    // We are going to replace the entire peep with a single ldc.i4 of the result value
    int32_t peepSize = pattern[5].offsetIntoPeep; // Offset of end marker is the size of the peep
    AddIns(INTOP_LDC_I4);
    m_pLastNewIns->data[0] = resultValue;
    PushInterpType(InterpTypeI4, NULL);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

    return -1;
}

bool InterpCompiler::IsStoreLoadPeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    if (m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_DEBUG_CODE))
    {
        return false; // Don't optimize in debug code, this can remove needed sequence points
    }

    int localVar = 0;

    switch(pattern[0].opcode)
    {
        case CEE_STLOC_0: localVar = 0; break;
        case CEE_STLOC_1: localVar = 1; break;
        case CEE_STLOC_2: localVar = 2; break;
        case CEE_STLOC_3: localVar = 3; break;
        case CEE_STLOC_S: localVar = ip[1]; break;
        case CEE_STLOC: localVar = getU2LittleEndian(ip + 2); break;
        default:
            assert(!"Unexpected opcode in store/load peep");
            return false;
    }

    int secondLocalVar = 0;

    switch(pattern[1].opcode)
    {
        case CEE_LDLOC_0: secondLocalVar = 0; break;
        case CEE_LDLOC_1: secondLocalVar = 1; break;
        case CEE_LDLOC_2: secondLocalVar = 2; break;
        case CEE_LDLOC_3: secondLocalVar = 3; break;
        case CEE_LDLOC_S: secondLocalVar = ip[pattern[1].offsetIntoPeep + 1]; break;
        case CEE_LDLOC: secondLocalVar = getU2LittleEndian(ip + pattern[1].offsetIntoPeep + 2); break;
        default:
            assert(!"Unexpected opcode in store/load peep");
            return false;
    }

    if (localVar != secondLocalVar || static_cast<uint32_t>(localVar) >= m_methodInfo->locals.numArgs)
    {
        return false;
    }

    int numArgs = m_methodInfo->args.totalILArgs();
    int varsArg = numArgs + localVar; // Adjust for args
    InterpType interpType = m_pVars[varsArg].interpType;

    if (m_pStackPointer[-1].GetStackType() != g_stackTypeFromInterpType[interpType])
    {
        switch (g_stackTypeFromInterpType[interpType])
        {
            case StackTypeO:
            case StackTypeByRef:
                return false; // We may be changing GC representation, so don't optimize this.

#ifdef TARGET_64BIT
            case StackTypeI8:
                if (m_pStackPointer[-1].GetStackType() == StackTypeI4)
                {
                    // This is actually permitted due to implicit conversion rules
                }
                else
                {
                    if (m_pStackPointer[-1].IsLocalVariableAddress())
                    {
                        // Transient pointers can be treated as I
                    }
                    else
                    {
                        // We are changing GC representation, so don't optimize this.
                        return false;
                    }
                }
                break;
            case StackTypeI4:
                return false;
#else
            case StackTypeI8:
                return false;
            case StackTypeI4:
                if (m_pStackPointer[-1].IsLocalVariableAddress())
                {
                    // Transient pointers can be treated as I
                }
                else
                {
                    // We are changing GC representation, so don't optimize this.
                    return false;
                }
                break;
#endif
            case StackTypeR4:
            case StackTypeR8:
                switch (m_pStackPointer[-1].GetStackType())
                {
                    case StackTypeR4:
                    case StackTypeR8:
                        // Floating point conversions are ok
                        break;
                    default:
                        return false; // We may be changing representation, so don't optimize this.
                }
                break;
            default:
                return false; // We may be changing representation, so don't optimize this.
        }
    }

    *ppComputedInfo = (void*)(size_t)localVar;
    return true;
}

int InterpCompiler::ApplyStoreLoadPeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    // We are going to replace the entire peep with just storing to the local variable, and possibly coercing the type if needed.
    int localVar = (int)(size_t)computedInfo;
    int numArgs = m_methodInfo->args.totalILArgs();
    localVar = numArgs + localVar; // Adjust for args

    InterpType interpType = m_pVars[localVar].interpType;

    // Convert var on top of stack to the type of the local variable if needed
#ifdef TARGET_64BIT
    // nint and int32 can be used interchangeably. Add implicit conversions.
    if (m_pStackPointer[-1].GetStackType() == StackTypeI4 && g_stackTypeFromInterpType[interpType] == StackTypeI8)
        EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_I4);
#endif

    // Handle floating point conversions
    if (m_pStackPointer[-1].GetStackType() == StackTypeR4 && g_stackTypeFromInterpType[interpType] == StackTypeR8)
        EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
    else if (m_pStackPointer[-1].GetStackType() == StackTypeR8 && g_stackTypeFromInterpType[interpType] == StackTypeR4)
        EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_R8);

    // stloc/ldloc is not a no-op if the InterpType is different as it may cause truncation/sign-extension for I1/U1/I2/U2 types
    switch (interpType)
    {
        case InterpTypeI1:
            EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I1_I4);
            break;
        case InterpTypeU1:
            EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U1_I4);
            break;
        case InterpTypeI2:
            EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I2_I4);
            break;
        case InterpTypeU2:
            EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U2_I4);
            break;
        default:
            // No zero/sign extension needed
            break;
    }

    if (m_pStackPointer[-1].GetStackType() != g_stackTypeFromInterpType[interpType])
    {
        if (m_pStackPointer[-1].GetStackType() == StackTypeI && (interpType == InterpTypeByRef || interpType == InterpTypeO))
        {
            // Sometime we have a pointer instead of a ByRef or object reference. That's ok.
        }
        else if (m_pStackPointer[-1].GetStackType() == StackTypeByRef && g_stackTypeFromInterpType[interpType] == StackTypeI)
        {
            m_pStackPointer[-1].BashStackTypeToI_ForLocalVariableAddress();
            if (m_pStackPointer[-1].GetStackType() != StackTypeI)
            {
                // We should have been able to convert ByRef to I
                BADCODE("Incompatible types in store/load peep");
            }
        }
        else
        {
            // We should have handled all the legal cases above
            BADCODE("Incompatible types in store/load peep");
        }
    }

    StackInfo topOfStackInfo = m_pStackPointer[-1];
    EmitStoreVar(localVar);

    // Push the value back on the stack
    EnsureStack(1);
    *m_pStackPointer = topOfStackInfo;
    m_pStackPointer++;

    return -1;
}

bool InterpCompiler::IsBoxUnboxPeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    const uint8_t* ipForBox = ip + pattern[0].offsetIntoPeep + 1;
    const uint8_t* ipForUnboxAny = ip + pattern[1].offsetIntoPeep + 1;

    CORINFO_RESOLVED_TOKEN boxResolvedToken;
    assert(pattern[0].opcode == CEE_BOX);
    ResolveToken(getU4LittleEndian(ip + pattern[0].offsetIntoPeep + 1), CORINFO_TOKENKIND_Box, &boxResolvedToken);

    CORINFO_RESOLVED_TOKEN unboxAnyResolvedToken;
    assert(pattern[1].opcode == CEE_UNBOX_ANY);
    ResolveToken(getU4LittleEndian(ip + pattern[1].offsetIntoPeep + 1), CORINFO_TOKENKIND_Class, &unboxAnyResolvedToken);

    CORINFO_HELPER_DESC calloutHelper;
    CorInfoIsAccessAllowedResult accessAllowed =
        m_compHnd->canAccessClass(&boxResolvedToken, m_methodHnd, &calloutHelper);
    if (accessAllowed != CORINFO_ACCESS_ALLOWED)
    {
        // We can't optimize this if we can't access the type
        return false;
    }

    TypeCompareState compareResult = m_compHnd->compareTypesForEquality(boxResolvedToken.hClass, unboxAnyResolvedToken.hClass);
    if (compareResult == TypeCompareState::Must)
    {
        // We optimize this if we can prove the types are the same
        return true;
    }

    if (compareResult == TypeCompareState::May)
    {
        // We can't optimize this if we can't prove the types are the same or different
        return false;
    }

    // An attempt to catch cases where we mix enums and primitives, e.g.:
    //   (IntEnum)(object)myInt
    //   (byte)(object)myByteEnum
    //
    CorInfoType typ = m_compHnd->getTypeForPrimitiveValueClass(boxResolvedToken.hClass);
    if ((typ >= CORINFO_TYPE_BYTE) && (typ <= CORINFO_TYPE_ULONG) &&
        (m_compHnd->getTypeForPrimitiveValueClass(unboxAnyResolvedToken.hClass) == typ))
    {
        return true;
    }

    // TODO: handle the Nullable cases that Compiler::impBoxPatternMatch handles for box/unbox.any scenario

    return false;
}

int InterpCompiler::ApplyBoxUnboxPeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    AddIns(INTOP_NOP);
    return -1;
}

bool InterpCompiler::IsBoxBrTrueFalsePeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    const uint8_t* ipForBox = ip + pattern[0].offsetIntoPeep;

    CORINFO_RESOLVED_TOKEN boxResolvedToken;
    assert(pattern[0].opcode == CEE_BOX);
    ResolveToken(getU4LittleEndian(ipForBox + 1), CORINFO_TOKENKIND_Box, &boxResolvedToken);

    if (!m_compHnd->isValueClass(boxResolvedToken.hClass))
    {
        return false;
    }

    CorInfoHelpFunc boxHelper = CORINFO_HELP_BOX;
    if ((m_compHnd->getClassAttribs(boxResolvedToken.hClass) & CORINFO_FLG_BYREF_LIKE) == 0)
    {
        boxHelper = m_compHnd->getBoxHelper(boxResolvedToken.hClass);
    }

    bool isNullable = boxHelper == CORINFO_HELP_BOX_NULLABLE;
    *ppComputedInfo = isNullable ? boxResolvedToken.hClass : nullptr;

    return boxHelper == CORINFO_HELP_BOX || isNullable;
}

int InterpCompiler::ApplyBoxBrTrueFalsePeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    m_pStackPointer--;
    if (computedInfo != nullptr)
    {
        // A boxed nullable is non-null exactly when its hasValue field is set.
        AddIns(INTOP_MOV_SRC_OFF);
        m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
        m_pLastNewIns->data[0] = OFFSETOF__CORINFO_NullableOfT__hasValue;
        m_pLastNewIns->data[1] = InterpTypeU1;
        m_pLastNewIns->data[2] = 0;
    }
    else
    {
        AddIns(INTOP_LDC_I4);
        m_pLastNewIns->data[0] = 1;
    }
    PushInterpType(InterpTypeI4, NULL);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

    // Skip the CEE_BOX, keep the branch
    return pattern[1].offsetIntoPeep;
}

int InterpCompiler::ApplyBoxLdNullPeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    ApplyBoxBrTrueFalsePeep(ip, pattern, computedInfo);
    // The box was replaced with an integer, so replace ldnull with integer zero for the comparison too.
    AddIns(INTOP_LDC_I4);
    m_pLastNewIns->data[0] = 0;
    PushInterpType(InterpTypeI4, nullptr);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

    return pattern[2].offsetIntoPeep;
}

bool InterpCompiler::IsBoxIsInstPeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    const uint8_t* ipForBox = ip + pattern[0].offsetIntoPeep;

    CORINFO_RESOLVED_TOKEN boxResolvedToken;
    assert(pattern[0].opcode == CEE_BOX);
    ResolveToken(getU4LittleEndian(ipForBox + 1), CORINFO_TOKENKIND_Box, &boxResolvedToken);

    if (!m_compHnd->isValueClass(boxResolvedToken.hClass))
    {
        return false;
    }

    if ((m_compHnd->getClassAttribs(boxResolvedToken.hClass) & CORINFO_FLG_BYREF_LIKE) != 0)
    {
        return false;
    }

    if (m_compHnd->getBoxHelper(boxResolvedToken.hClass) == CORINFO_HELP_BOX)
    {
        const uint8_t* ipForIsInst = ip + pattern[1].offsetIntoPeep;
        CORINFO_RESOLVED_TOKEN isInstResolvedToken;

        assert(pattern[1].opcode == CEE_ISINST);
        ResolveToken(getU4LittleEndian(ipForIsInst + 1), CORINFO_TOKENKIND_Casting, &isInstResolvedToken);
        return m_compHnd->compareTypesForCast(boxResolvedToken.hClass, isInstResolvedToken.hClass) == TypeCompareState::MustNot;
    }

    return false;
}

int InterpCompiler::ApplyBoxIsInstPeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    // Replace BOX; ISINST; by null
    m_pStackPointer--;
    AddIns(INTOP_LDNULL);
    PushStackType(StackTypeO, NULL);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

    return -1;
}

bool InterpCompiler::IsBoxIsInstBrTrueFalsePeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    const uint8_t* ipForBox = ip + pattern[0].offsetIntoPeep;

    CORINFO_RESOLVED_TOKEN boxResolvedToken;
    assert(pattern[0].opcode == CEE_BOX);
    ResolveToken(getU4LittleEndian(ipForBox + 1), CORINFO_TOKENKIND_Box, &boxResolvedToken);

    if (!m_compHnd->isValueClass(boxResolvedToken.hClass))
    {
        return false;
    }

    CorInfoHelpFunc foldAsHelper;
    if ((m_compHnd->getClassAttribs(boxResolvedToken.hClass) & CORINFO_FLG_BYREF_LIKE) != 0)
    {
        // Treat ByRefLike types as if they were regular boxing operations
        // so they can be elided.
        foldAsHelper = CORINFO_HELP_BOX;
    }
    else
    {
        foldAsHelper = m_compHnd->getBoxHelper(boxResolvedToken.hClass);
    }

    if (foldAsHelper == CORINFO_HELP_BOX)
    {
        const uint8_t* ipForIsInst = ip + pattern[1].offsetIntoPeep;
        CORINFO_RESOLVED_TOKEN isInstResolvedToken;

        assert(pattern[1].opcode == CEE_ISINST);
        ResolveToken(getU4LittleEndian(ipForIsInst + 1), CORINFO_TOKENKIND_Casting, &isInstResolvedToken);
        TypeCompareState castResult = m_compHnd->compareTypesForCast(boxResolvedToken.hClass, isInstResolvedToken.hClass);

        if (castResult != TypeCompareState::May)
        {
            *ppComputedInfo = (void*)(size_t)((castResult == TypeCompareState::Must) ? 1 : 0);
            return true;
        }
    }
    // TODO: consider handling the case when foldAsHelper == CORINFO_HELP_BOX_NULLABLE like Compiler::impBoxPatternMatch

    return false;
}

int InterpCompiler::ApplyBoxIsInstBrTrueFalsePeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    // Replace BOX; ISINST; BRTRUE/BRFALSE; by ldc.i4 0/1; BRTRUE/BRFALSE
    m_pStackPointer--;
    AddIns(INTOP_LDC_I4);
    PushStackType(StackTypeI4, NULL);
    m_pLastNewIns->data[0] = (int)(size_t)computedInfo;
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

    // Skip the CEE_BOX, CEE_ISINST, keep the branch
    return pattern[2].offsetIntoPeep;
}

bool InterpCompiler::IsBoxIsInstLdNullCgtUnPeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    const uint8_t* ipForBox = ip + pattern[0].offsetIntoPeep;

    CORINFO_RESOLVED_TOKEN boxResolvedToken;
    assert(pattern[0].opcode == CEE_BOX);
    ResolveToken(getU4LittleEndian(ipForBox + 1), CORINFO_TOKENKIND_Box, &boxResolvedToken);

    if (!m_compHnd->isValueClass(boxResolvedToken.hClass))
    {
        return false;
    }

    if ((m_compHnd->getClassAttribs(boxResolvedToken.hClass) & CORINFO_FLG_BYREF_LIKE) != 0)
    {
        return false;
    }

    CorInfoHelpFunc foldAsHelper = m_compHnd->getBoxHelper(boxResolvedToken.hClass);

    if (foldAsHelper == CORINFO_HELP_BOX)
    {
        const uint8_t* ipForIsInst = ip + pattern[1].offsetIntoPeep;
        CORINFO_RESOLVED_TOKEN isInstResolvedToken;

        assert(pattern[1].opcode == CEE_ISINST);
        ResolveToken(getU4LittleEndian(ipForIsInst + 1), CORINFO_TOKENKIND_Casting, &isInstResolvedToken);
        TypeCompareState castResult = m_compHnd->compareTypesForCast(boxResolvedToken.hClass, isInstResolvedToken.hClass);

        if (castResult != TypeCompareState::May)
        {
            *ppComputedInfo = (void*)(size_t)((castResult == TypeCompareState::Must) ? 1 : 0);
            return true;
        }
    }
    // TODO: consider handling the case when foldAsHelper == CORINFO_HELP_BOX_NULLABLE like Compiler::impBoxPatternMatch

    return false;
}

int InterpCompiler::ApplyBoxIsInstLdNullCgtUnPeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    // Replace the whole BOX; ISINST; LDNULL; CGT_UN sequence
    m_pStackPointer--;
    AddIns(INTOP_LDC_I4);
    PushStackType(StackTypeI4, NULL);
    m_pLastNewIns->data[0] = (int)(size_t)computedInfo;
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

    return -1;
}

bool InterpCompiler::IsBoxIsInstUnboxAnyPeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    const uint8_t* ipForBox = ip + pattern[0].offsetIntoPeep;
    const uint8_t* ipForIsInst = ip + pattern[1].offsetIntoPeep;

    CORINFO_RESOLVED_TOKEN boxResolvedToken;
    assert(pattern[0].opcode == CEE_BOX);
    ResolveToken(getU4LittleEndian(ipForBox + 1), CORINFO_TOKENKIND_Box, &boxResolvedToken);

    CORINFO_RESOLVED_TOKEN isInstResolvedToken;
    assert(pattern[1].opcode == CEE_ISINST);
    ResolveToken(getU4LittleEndian(ipForIsInst + 1), CORINFO_TOKENKIND_Casting, &isInstResolvedToken);

    if (m_compHnd->compareTypesForEquality(isInstResolvedToken.hClass, boxResolvedToken.hClass) == TypeCompareState::Must)
    {
        const uint8_t* ipForUnbox = ip + pattern[2].offsetIntoPeep;
        CORINFO_RESOLVED_TOKEN unboxResolvedToken = {};
        ResolveToken(getU4LittleEndian(ipForUnbox + 1), CORINFO_TOKENKIND_Class, &unboxResolvedToken);

        // If so, box + isinst + unbox.any is a nop.
        if (m_compHnd->compareTypesForEquality(unboxResolvedToken.hClass, boxResolvedToken.hClass) == TypeCompareState::Must)
        {
            return true;
        }
    }

    return false;
}

int InterpCompiler::ApplyBoxIsInstUnboxAnyPeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    // Replace the whole BOX; ISINST; UNBOX.ANY sequence by NOP
    AddIns(INTOP_NOP);
    return -1;
}

bool InterpCompiler::IsTypeValueTypePeep(const uint8_t* ip, OpcodePeepElement* pattern, void** ppComputedInfo)
{
    const uint8_t* ipForLdtoken = ip + pattern[0].offsetIntoPeep + 1;

    CORINFO_RESOLVED_TOKEN resolvedToken;
    assert(pattern[0].opcode == CEE_LDTOKEN);
    ResolveToken(getU4LittleEndian(ip + pattern[0].offsetIntoPeep + 1), CORINFO_TOKENKIND_Ldtoken, &resolvedToken);

    if (resolvedToken.hField != NULL)
    {
        // We only handle type tokens
        return false;
    }
    if (resolvedToken.hMethod != NULL)
    {
        // We only handle type tokens
        return false;
    }
    bool isValueType = m_compHnd->isValueClass(resolvedToken.hClass);

    // Check to see that the call to System.Type System.Type::GetTypeFromHandle(valuetype System.RuntimeTypeHandle) is the expected one
    assert(pattern[1].opcode == CEE_CALL);
    CORINFO_RESOLVED_TOKEN getTypeFromHandleResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[1].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &getTypeFromHandleResolvedToken);
    CORINFO_CALLINFO_FLAGS flags = (CORINFO_CALLINFO_FLAGS)(CORINFO_CALLINFO_ALLOWINSTPARAM | CORINFO_CALLINFO_SECURITYCHECKS | CORINFO_CALLINFO_DISALLOW_STUB);

    CORINFO_CALL_INFO callInfo;
    m_compHnd->getCallInfo(&getTypeFromHandleResolvedToken, NULL, m_methodInfo->ftn, flags, &callInfo);
    if (!(callInfo.methodFlags & CORINFO_FLG_INTRINSIC))
    {
        // The call is not intrinsic, so we can't optimize it
        return false;
    }

    NamedIntrinsic ni = GetNamedIntrinsic(m_compHnd, m_methodHnd, callInfo.hMethod);
    if (ni != NI_System_Type_GetTypeFromHandle)
    {
        // The call is not System.Type::GetTypeFromHandle
        return false;
    }

    // We need to check that the call to System.Boolean System.Type::get_IsValueType() is the expected one
    assert(pattern[2].opcode == CEE_CALL);
    CORINFO_RESOLVED_TOKEN isValueTypeFunctionResolvedToken;
    ResolveToken(getU4LittleEndian(ip + pattern[2].offsetIntoPeep + 1), CORINFO_TOKENKIND_Method, &isValueTypeFunctionResolvedToken);
    m_compHnd->getCallInfo(&isValueTypeFunctionResolvedToken, NULL, m_methodInfo->ftn, flags, &callInfo);
    ni = GetNamedIntrinsic(m_compHnd, m_methodHnd, callInfo.hMethod);
    if (ni != NI_System_Type_get_IsValueType)
    {
        // The call is not System.Type::get_IsValueType
        return false;
    }
    *ppComputedInfo = (void*)(size_t)(isValueType ? 1 : 0);
    return true;
}

int InterpCompiler::ApplyTypeValueTypePeep(const uint8_t* ip, OpcodePeepElement* pattern, void* computedInfo)
{
    int resultValue = (int)(size_t)computedInfo;

    // We are going to replace the entire peep with a single ldc.i4 of the result value
    int32_t peepSize = pattern[3].offsetIntoPeep; // Offset of end marker is the size of the peep

    AddIns(INTOP_LDC_I4);
    m_pLastNewIns->data[0] = resultValue;
    PushInterpType(InterpTypeI4, NULL);
    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

    return -1;
}

void InterpCompiler::CreateSynchronizedRetValVar()
{
    if (m_synchronizedOrAsyncRetValVarIndex != -1)
    {
        return;
    }

    if (m_methodInfo->args.retType == CORINFO_TYPE_VOID && !m_isAsyncVersionOfSyncMethod)
    {
        return;
    }

    InterpType retType;
    CORINFO_CLASS_HANDLE retClsHnd = NULL;
    if (m_isAsyncVersionOfSyncMethod)
    {
        // The actual type of the return value will be the Task<T> or
        // ValueTask<T> type, so get it from the await call signature
        CORINFO_LOOKUP instArg;
        CORINFO_CONTEXT_HANDLE contextHandle;
        CORINFO_METHOD_HANDLE awaitCall = m_compHnd->getAwaitReturnCall(m_methodHnd, &contextHandle, &instArg);
        CORINFO_SIG_INFO awaitCallSig;
        m_compHnd->getMethodSig(awaitCall, &awaitCallSig, nullptr);

        CORINFO_CLASS_HANDLE vcTypeRet;
        CorInfoType paramType = strip(m_compHnd->getArgType(&awaitCallSig, awaitCallSig.args, &vcTypeRet));

        retType = GetInterpType(paramType);
        retClsHnd = (retType == InterpTypeVT) ? vcTypeRet : NULL;
    }
    else
    {
        retType = GetInterpType(m_methodInfo->args.retType);
        retClsHnd = (retType == InterpTypeVT) ? m_methodInfo->args.retTypeClass : NULL;
    }

    PushInterpType(retType, retClsHnd);
    m_synchronizedOrAsyncRetValVarIndex = m_pStackPointer[-1].var;
    m_pStackPointer--;
    INTERP_DUMP("Created ret val var V%d\n", m_synchronizedOrAsyncRetValVarIndex);
}

// Instrument the method entry and loop heads with block-count PGO probes. The counters are allocated by
// allocPgoInstrumentationBySchema (native PgoManager memory), so they persist independently of
// EventPipe session lifetime; the accumulated profile is flushed to the trace as
// JitInstrumentationDataVerbose events, which dotnet-pgo consumes to build an .mibc.
void InterpCompiler::InstrumentBlockCounts()
{
    // Probe the same points as the sampling profiler - method entry and loop heads (targets of backward
    // branches) - but with an exact counter rather than a sample. This yields exact method invocation and
    // loop trip counts; acyclic branch structure is deliberately not profiled here, since mapping the
    // interpreter's blocks onto the JIT's is approximate at best (#130517).
    // Clones (funclet / leave-chain islands) and blocks removed by optimization are skipped, so every schema
    // entry carries a unique IL offset, matching what getPgoInstrumentationResults and dotnet-pgo expect.
    TArray<InterpBasicBlock*, MemPoolAllocator> blocks(GetMemPoolAllocator(IMK_DataItem));
    for (InterpBasicBlock *bb = m_pEntryBB; bb != NULL; bb = bb->pNextBB)
    {
        if (bb->ilOffset < 0 || bb->ilOffset >= m_ILCodeSizeFromILHeader || m_ppOffsetToBB[bb->ilOffset] != bb)
            continue;
        if (bb->ilOffset == 0 || bb->isBackwardBranchTarget)
            blocks.Add(bb);
    }

    int32_t numBlocks = blocks.GetSize();
    if (numBlocks == 0)
        return;

    // One 4-byte block counter per block.
    TArray<ICorJitInfo::PgoInstrumentationSchema, MemPoolAllocator> schema(GetMemPoolAllocator(IMK_DataItem));
    for (int32_t i = 0; i < numBlocks; i++)
    {
        ICorJitInfo::PgoInstrumentationSchema schemaElem;
        schemaElem.Offset = 0;
        schemaElem.InstrumentationKind = ICorJitInfo::PgoInstrumentationKind::BasicBlockIntCount;
        schemaElem.ILOffset = blocks.Get(i)->ilOffset;
        schemaElem.Count = 1;
        schemaElem.Other = 0;
        schema.Add(schemaElem);
    }

    ICorJitInfo::PgoInstrumentationSchema *pSchema = schema.GetUnderlyingArray();
    uint8_t *pInstrumentationData = NULL;
    HRESULT hr = m_compHnd->allocPgoInstrumentationBySchema(m_methodHnd, pSchema, (uint32_t)numBlocks, &pInstrumentationData);
    if (FAILED(hr) || pInstrumentationData == NULL)
    {
        INTERP_DUMP("InstrumentBlockCounts: allocPgoInstrumentationBySchema failed (hr=0x%08x)\n", hr);
        return;
    }

    // Insert an INTOP_PGO_COUNT probe at the start of each block, pointing at its counter.
    for (int32_t i = 0; i < numBlocks; i++)
    {
        uint32_t *pCounter = (uint32_t*)(pInstrumentationData + pSchema[i].Offset);
        InterpInst *ins = InsertInsBB(blocks.Get(i), NULL, INTOP_PGO_COUNT);
        // Probe is a pure counter increment with no IL mapping; keep it out of the debug maps.
        ins->ilOffset = -1;
        ins->data[0] = GetDataItemIndex((void*)pCounter);
    }
}

void InterpCompiler::GenerateCode(CORINFO_METHOD_INFO* methodInfo)
{
    bool readonly = false;
    bool tailcall = false;
    bool volatile_ = false;
    CORINFO_RESOLVED_TOKEN constrainedToken;
    const uint8_t *codeEnd;
    if (m_methodInfo->args.hasExplicitThis())
    {
        BADCODE("Explicit this is only supported for calls");
    }
    uint32_t numArgs = m_methodInfo->args.totalILArgs();
    uint32_t numLocals = m_methodInfo->locals.numArgs;
    bool emittedBBlocks, linkBBlocks, needsRetryEmit;
    m_pILCode = methodInfo->ILCode;
    m_ILCodeSizeFromILHeader = m_ILCodeSize = (int32_t)methodInfo->ILCodeSize;

    if (m_isSynchronized)
    {
        INTERP_DUMP("Synchronized method - adding extra IL opcodes for monitor enter/exit\n");

        // Synchronized methods are methods implemented by adding a try/finally in the method
        // which takes the lock on entry and releases it on exit. To integrate this into the interpreter, we actually
        // add a set of extra "IL" opcodes at the end of the method which do the monitor finally and actual return
        // logic. We also add a variable to hold the flag indicating the lock was taken.

        uint8_t opCodesForSynchronizedMethodFinally[] = { CEE_CALL,
                                                          getLittleEndianByte(INTERP_CALL_SYNCHRONIZED_MONITOR_EXIT, 0),
                                                          getLittleEndianByte(INTERP_CALL_SYNCHRONIZED_MONITOR_EXIT, 1),
                                                          getLittleEndianByte(INTERP_CALL_SYNCHRONIZED_MONITOR_EXIT, 2),
                                                          getLittleEndianByte(INTERP_CALL_SYNCHRONIZED_MONITOR_EXIT, 3),
                                                          CEE_ENDFINALLY};

        uint8_t opCodesForSynchronizedMethodEpilog[] = { CEE_CALL,
                                                          getLittleEndianByte(INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC, 0),
                                                          getLittleEndianByte(INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC, 1),
                                                          getLittleEndianByte(INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC, 2),
                                                          getLittleEndianByte(INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC, 3),
                                                          CEE_RET };

        m_synchronizedFinallyStartOffset = m_ILCodeSize;
        m_synchronizedOrAsyncPostFinallyOffset = m_ILCodeSize + sizeof(opCodesForSynchronizedMethodFinally);
        int32_t newILCodeSize = m_ILCodeSize + sizeof(opCodesForSynchronizedMethodFinally) + sizeof(opCodesForSynchronizedMethodEpilog);
        // We need to realloc the IL code buffer to hold the extra opcodes

        uint8_t* newILCode = getAllocator(IMK_ILCode).allocate<uint8_t>(newILCodeSize);
        if (m_ILCodeSize != 0)
        {
            memcpy(newILCode, m_pILCode, m_ILCodeSize);
        }
        memcpy(newILCode + m_synchronizedFinallyStartOffset, opCodesForSynchronizedMethodFinally, sizeof(opCodesForSynchronizedMethodFinally));
        memcpy(newILCode + m_synchronizedOrAsyncPostFinallyOffset, opCodesForSynchronizedMethodEpilog, sizeof(opCodesForSynchronizedMethodEpilog));
        m_pILCode = newILCode;
        m_ILCodeSize = newILCodeSize;

        // Update the MethodInfo so that the various bits of logic in the compiler always get the updated IL code
        m_methodInfo->ILCodeSize = newILCodeSize;
        m_methodInfo->ILCode = m_pILCode;
    }
    else if (m_isAsyncMethodWithContextSaveRestore)
    {
        INTERP_DUMP("Synchronized method - adding extra IL opcodes for async save/restore\n");

        // Async methods are methods implemented by adding a try/finally in the method
        // which captures contexts on entry and restores them on exit. To integrate this into the interpreter, we actually
        // add a set of extra "IL" opcodes at the end of the method which do the monitor finally and actual return
        // logic.

        uint8_t opCodesForAsyncMethodFinally[] = { CEE_CALL,
                                                          getLittleEndianByte(INTERP_RESTORE_CONTEXTS_FOR_ASYNC_METHOD, 0),
                                                          getLittleEndianByte(INTERP_RESTORE_CONTEXTS_FOR_ASYNC_METHOD, 1),
                                                          getLittleEndianByte(INTERP_RESTORE_CONTEXTS_FOR_ASYNC_METHOD, 2),
                                                          getLittleEndianByte(INTERP_RESTORE_CONTEXTS_FOR_ASYNC_METHOD, 3),
                                                          CEE_ENDFINALLY};

        uint8_t opCodesForAsyncMethodEpilog[] = { CEE_CALL,
                                                          getLittleEndianByte(INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC, 0),
                                                          getLittleEndianByte(INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC, 1),
                                                          getLittleEndianByte(INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC, 2),
                                                          getLittleEndianByte(INTERP_LOAD_RETURN_VALUE_FOR_SYNCHRONIZED_OR_ASYNC, 3),
                                                          CEE_RET };

        m_asyncFinallyStartOffset = m_ILCodeSize;
        m_synchronizedOrAsyncPostFinallyOffset = m_ILCodeSize + sizeof(opCodesForAsyncMethodFinally);
        int32_t newILCodeSize = m_ILCodeSize + sizeof(opCodesForAsyncMethodFinally) + sizeof(opCodesForAsyncMethodEpilog);
        // We need to realloc the IL code buffer to hold the extra opcodes

        uint8_t* newILCode = getAllocator(IMK_ILCode).allocate<uint8_t>(newILCodeSize);
        if (m_ILCodeSize != 0)
        {
            memcpy(newILCode, m_pILCode, m_ILCodeSize);
        }
        memcpy(newILCode + m_asyncFinallyStartOffset, opCodesForAsyncMethodFinally, sizeof(opCodesForAsyncMethodFinally));
        memcpy(newILCode + m_synchronizedOrAsyncPostFinallyOffset, opCodesForAsyncMethodEpilog, sizeof(opCodesForAsyncMethodEpilog));
        m_pILCode = newILCode;
        m_ILCodeSize = newILCodeSize;

        // Update the MethodInfo so that the various bits of logic in the compiler always get the updated IL code
        m_methodInfo->ILCodeSize = newILCodeSize;
        m_methodInfo->ILCode = m_pILCode;
    }

    m_ip = m_pILCode;

    m_stackCapacity = methodInfo->maxStack + 1;
    m_pStackBase = m_pStackPointer = new (getAllocator(IMK_StackInfo)) StackInfo[m_stackCapacity];

    m_pEntryBB = AllocBB(0);
    m_pEntryBB->emitState = BBStateEmitting;
    m_pEntryBB->stackHeight = 0;
    m_pCBB = m_pEntryBB;

    InterpBasicBlock *pFirstFuncletBB = NULL;
    InterpBasicBlock *pLastFuncletBB = NULL;

    CreateBasicBlocks(methodInfo);
    InitializeClauseBuildingBlocks(methodInfo);

    m_currentILOffset = -1;

#if DEBUG
    if (InterpConfig.InterpHalt().contains(m_compHnd, m_methodHnd, m_classHnd, &m_methodInfo->args))
        AddIns(INTOP_HALT);
#endif

    if (m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_DEBUG_CODE))
    {
        InterpInst *methodEnter = AddIns(INTOP_DEBUG_METHOD_ENTER);
        methodEnter->data[0] = -1; // placeholder, patched during emit when first seq point is found
    }

    // We need to always generate this opcode because even if we have no IL locals, we may have
    //  global vars which contain managed pointers or interior pointers
    m_pInitLocalsIns = AddIns(INTOP_INITLOCALS);
    // if (methodInfo->options & CORINFO_OPT_INIT_LOCALS)
    // FIXME: We can't currently skip zeroing locals because we don't have accurate liveness for global refs and byrefs
    m_pInitLocalsIns->data[0] = m_ILLocalsOffset;
    m_pInitLocalsIns->data[1] = m_ILLocalsSize;

    codeEnd = m_ip + m_ILCodeSize;

    // Safepoint at each method entry. This could be done as part of a call, rather than
    // adding an opcode.
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
    // Reserve a second word so methods with an auxiliary activation flag can be patched before publication.
    m_pEntrySafepointIns = AddIns(INTOP_SAFEPOINT_AND_SKIP);
    m_pEntrySafepointIns->data[0] = 0;
#else
    AddIns(INTOP_SAFEPOINT);
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
#ifdef PERFTRACING_DISABLE_THREADS
    if (m_emitSamplingProfiler)
        AddIns(INTOP_PROF_SAMPLEPOINT);
#ifdef TARGET_BROWSER
    if (m_emitBrowserProfiler)
    {
        AddIns(INTOP_PROF_ENTER);
        m_pLastNewIns->data[0] = GetMethodDataItemIndex(m_methodHnd);
    }
#endif // TARGET_BROWSER
#endif // PERFTRACING_DISABLE_THREADS

    if (m_continuationArgIndex != -1)
    {
        AddIns(INTOP_CHECK_FOR_CONTINUATION);
        m_pLastNewIns->SetSVar(m_continuationArgIndex);
    }

    if ((m_hiddenArgumentVar >= 0) &&
        m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_REVERSE_PINVOKE))
    {
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
        assert(!"Generating INTOP_STORESTUBCONTEXT on invalid platform");
#else
        AddIns(INTOP_STORESTUBCONTEXT);
        m_pLastNewIns->SetDVar(m_hiddenArgumentVar);
#endif
    }

    CorInfoInitClassResult initOnFunctionStart = m_compHnd->initClass(NULL, NULL, METHOD_BEING_COMPILED_CONTEXT());
    if ((initOnFunctionStart & CORINFO_INITCLASS_USE_HELPER) == CORINFO_INITCLASS_USE_HELPER)
    {
        // This happens if the method is on a type which is not beforefieldinit,
        // and the type is not initialized at the start of the method.

        CORINFO_LOOKUP_KIND kind;
        m_compHnd->getLocationOfThisType(m_methodHnd, &kind);

        if (!kind.needsRuntimeLookup)
        {
            AddIns(INTOP_CALL_HELPER_P_P);
            m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_INITCLASS);
            m_pLastNewIns->data[1] = GetDataItemIndex(m_classHnd);
            PushInterpType(InterpTypeI, NULL);
            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
            m_pStackPointer--;
        }
        else
        {
            switch (kind.runtimeLookupKind)
            {
            case CORINFO_LOOKUP_CLASSPARAM:
                AddIns(INTOP_CALL_HELPER_P_S);
                m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_INITCLASS);
                m_pLastNewIns->SetSVar(getParamArgIndex());
                PushInterpType(InterpTypeI, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_pStackPointer--;
                break;
            case CORINFO_LOOKUP_THISOBJ:
            {
                AddIns(INTOP_LDIND_I);
                m_pLastNewIns->data[0] = 0; // The offset is 0 for the this pointer
                m_pLastNewIns->SetSVar(getParamArgIndex());
                PushInterpType(InterpTypeI, NULL);
                int thisObjMethodTablePtrVar = m_pStackPointer[-1].var;
                m_pLastNewIns->SetDVar(thisObjMethodTablePtrVar);
                m_pStackPointer--;

                AddIns(INTOP_CALL_HELPER_P_SP);
                m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_INITINSTCLASS);
                m_pLastNewIns->data[1] = GetDataItemIndex(m_methodHnd);
                m_pLastNewIns->SetSVar(thisObjMethodTablePtrVar);
                PushInterpType(InterpTypeI, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_pStackPointer--;
                break;
            }
            case CORINFO_LOOKUP_METHODPARAM:
            {
                AddIns(INTOP_CALL_HELPER_P_PS);
                m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_INITINSTCLASS);
                m_pLastNewIns->data[1] = GetDataItemIndex(0);
                m_pLastNewIns->SetSVar(getParamArgIndex());
                PushInterpType(InterpTypeI, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_pStackPointer--;
                break;
            }
            default:
                assert(0);
                break;
            }
        }
    }

    if (m_isSynchronized)
    {
        EmitPushSyncObject();
        int32_t syncObjVar = m_pStackPointer[-1].var;
        m_pStackPointer--;
        PushInterpType(InterpTypeI1, NULL);
        m_synchronizedFlagVarIndex = m_pStackPointer[-1].var;
        m_pStackPointer--;

        AddIns(INTOP_CALL_HELPER_V_SA);
        m_pLastNewIns->data[0] = GetDataForHelperFtn(CORINFO_HELP_MON_ENTER);
        m_pLastNewIns->SetSVars2(syncObjVar, m_synchronizedFlagVarIndex);
    }

    if (m_isAsyncMethodWithContextSaveRestore)
    {
        // Load the address of the thread/execution context/sync context locals, and call AsyncHelpers.CaptureContexts
        AddIns(INTOP_LDLOCA);
        m_pLastNewIns->SetSVar(m_threadObjVarIndex);
        PushInterpType(InterpTypeByRef, NULL);
        m_pStackPointer[-1].SetAsLocalVariableAddress();
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        int32_t threadAddressVar = m_pStackPointer[-1].var;
        m_pStackPointer--;

        AddIns(INTOP_LDLOCA);
        m_pLastNewIns->SetSVar(m_execContextVarIndex);
        PushInterpType(InterpTypeByRef, NULL);
        m_pStackPointer[-1].SetAsLocalVariableAddress();
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        int32_t execContextAddressVar = m_pStackPointer[-1].var;
        m_pStackPointer--;

        AddIns(INTOP_LDLOCA);
        m_pLastNewIns->SetSVar(m_syncContextVarIndex);
        PushInterpType(InterpTypeByRef, NULL);
        m_pStackPointer[-1].SetAsLocalVariableAddress();
        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
        int32_t syncContextAddressVar = m_pStackPointer[-1].var;
        m_pStackPointer--;

        CORINFO_ASYNC_INFO asyncInfo;

        m_compHnd->getAsyncInfo(&asyncInfo);

        // Create a new dummy var to serve as the dVar of the call
        // FIXME Consider adding special dVar type (ex -1), that is
        // resolved to null offset. The opcode shouldn't really write to it
        PushStackType(StackTypeI4, NULL);
        m_pStackPointer--;
        int32_t dVar = m_pStackPointer[0].var;

        AddIns(INTOP_CALL);
        m_pLastNewIns->data[0] = GetMethodDataItemIndex(asyncInfo.captureContextsMethHnd);
        m_pLastNewIns->SetDVar(dVar);
        m_pLastNewIns->SetSVar(CALL_ARGS_SVAR);

        m_pLastNewIns->flags |= INTERP_INST_FLAG_CALL;
        m_pLastNewIns->info.pCallInfo = new (getAllocator(IMK_CallInfo)) InterpCallInfo();
        int32_t numArgs = 3;
        int32_t *callArgs = getAllocator(IMK_CallInfo).allocate<int32_t>(numArgs + 1);
        callArgs[0] = threadAddressVar;
        callArgs[1] = execContextAddressVar;
        callArgs[2] = syncContextAddressVar;
        callArgs[3] = CALL_ARGS_TERMINATOR;
        m_pLastNewIns->info.pCallInfo->pCallArgs = callArgs;
    }

    linkBBlocks = true;
    needsRetryEmit = false;

retry_emit:
    emittedBBlocks = false;
    while (m_ip < codeEnd)
    {
        int32_t insOffset = (int32_t)(m_ip - m_pILCode);
        m_currentILOffset = insOffset;

        InterpBasicBlock *pNewBB = m_ppOffsetToBB[insOffset];
        if (pNewBB != NULL && m_pCBB != pNewBB)
        {
            INTERP_DUMP("BB%d (IL_%04x):\n", pNewBB->index, pNewBB->ilOffset);
            // If we were emitting into previous bblock, we are finished now
            if (m_pCBB->emitState == BBStateEmitting)
                m_pCBB->emitState = BBStateEmitted;
            // If the new bblock was already emitted, skip its instructions
            if (pNewBB->emitState == BBStateEmitted)
            {
                if (linkBBlocks)
                {
                    LinkBBs(m_pCBB, pNewBB);
                    // Further emitting can only start at a point where the bblock is not fallthrough
                    linkBBlocks = false;
                }
                // If the bblock was fully emitted it means we already iterated at least once over
                // all instructions so we have `pNextBB` initialized, unless it is the last bblock.
                // Skip through all emitted bblocks.
                m_pCBB = pNewBB;
                while (m_pCBB->pNextBB && m_pCBB->pNextBB->emitState == BBStateEmitted)
                    m_pCBB = m_pCBB->pNextBB;

                if (m_pCBB->pNextBB)
                    m_ip = m_pILCode + m_pCBB->pNextBB->ilOffset;
                else
                    m_ip = codeEnd;

                continue;
            }
            else
            {
                assert (pNewBB->emitState == BBStateNotEmitted);
            }

            InterpBasicBlock *pPrevBB = m_pCBB;
            InterpBasicBlock *pPrevBB2 = m_pCBB;

            pPrevBB = GenerateCodeForLeaveChainIslands(pNewBB, pPrevBB);

            if (pPrevBB != pPrevBB2 && !pPrevBB->pNextBB)
            {
                INTERP_DUMP("Chaining generated BB%d -> BB%d\n" , pPrevBB->index, pNewBB->index);
                pPrevBB->pNextBB = pNewBB;
                assert(!linkBBlocks);
            }

            m_pCBB = pPrevBB;

            // We are starting a new basic block. Change cbb and link them together
            if (linkBBlocks)
            {
                // By default we link cbb with the new starting bblock, unless the previous
                // instruction is an unconditional branch (BR, LEAVE, ENDFINALLY)
                LinkBBs(m_pCBB, pNewBB);
                EmitBBEndVarMoves(pNewBB);
                pNewBB->emitState = BBStateEmitting;
                emittedBBlocks = true;
                if (pNewBB->stackHeight >= 0)
                {
                    MergeStackTypeInfo(m_pStackBase, pNewBB->pStackState, pNewBB->stackHeight);
                    // This is relevant only for copying the vars associated with the values on the stack
                    if (pNewBB->stackHeight != 0)
                    {
                        memcpy(m_pStackBase, pNewBB->pStackState, pNewBB->stackHeight * sizeof(StackInfo));
                    }
                    m_pStackPointer = m_pStackBase + pNewBB->stackHeight;
                }
                else
                {
                    // This bblock has not been branched to yet. Initialize its stack state
                    InitBBStackState(pNewBB);
                }
                // linkBBlocks remains true, which is the default
            }
            else
            {
                if (pNewBB->stackHeight >= 0)
                {
                    // This is relevant only for copying the vars associated with the values on the stack
                    if (pNewBB->stackHeight != 0)
                    {
                        memcpy (m_pStackBase, pNewBB->pStackState, pNewBB->stackHeight * sizeof(StackInfo));
                    }
                    m_pStackPointer = m_pStackBase + pNewBB->stackHeight;
                    pNewBB->emitState = BBStateEmitting;
                    emittedBBlocks = true;
                    linkBBlocks = true;
                }
                else
                {
                    INTERP_DUMP("BB%d without initialized stack\n", pNewBB->index);
                    assert(pNewBB->emitState == BBStateNotEmitted);
                    needsRetryEmit = true;
                    // linking to its next bblock, if its the case, will only happen
                    // after we actually emit the bblock
                    linkBBlocks = false;
                    // If we had pNewBB->pNextBB initialized, here we could skip to its il offset directly.
                    // We will just skip all instructions instead, since it doesn't seem that problematic.
                }
            }

            if (!m_pCBB->pNextBB)
            {
                INTERP_DUMP("Chaining BB%d -> BB%d\n" , m_pCBB->index, pNewBB->index);
                m_pCBB->pNextBB = pNewBB;
            }

            m_pCBB = pNewBB;
            if (m_pCBB->isFilterOrCatchFuncletEntry && (m_pCBB->emitState == BBStateEmitting))
            {
                AddIns(INTOP_LOAD_EXCEPTION);
                m_pLastNewIns->SetDVar(m_pCBB->clauseVarIndex);

                // To allow filter clauses in generic methods to access the generic argument,
                // we copy that argument variable from the parent frame to the filter's frame.
                // The target variable offset is the same as the one in the parent frame.
                if ((m_pCBB->clauseType == BBClauseFilter) && (m_paramArgIndex != -1))
                {
                    AddIns(INTOP_LOAD_FRAMEVAR);
                    PushInterpType(InterpTypeI, NULL);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

                    m_pStackPointer--;
                    int32_t opcode = GetLdindForType(m_pVars[m_paramArgIndex].interpType);
                    AddIns(opcode);
                    m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
                    m_pLastNewIns->SetDVar(m_paramArgIndex);
                    m_pLastNewIns->data[0] = m_pVars[m_paramArgIndex].offset;
                }
            }
        }

        int32_t opcodeSize = CEEOpcodeSize(m_ip, codeEnd);
        if (m_pCBB->emitState != BBStateEmitting)
        {
            // If we are not really emitting, just skip the instructions in the bblock
            m_ip += opcodeSize;
            continue;
        }

        m_ppOffsetToBB[insOffset] = m_pCBB;

#ifdef DEBUG
        if (IsInterpDumpActive())
        {
            const uint8_t *ip = m_ip;
            printf("IL_%04x %-10s, sp %d, %s",
                (int32_t)(m_ip - m_pILCode),
                CEEOpName(CEEDecodeOpcode(&ip)), (int32_t)(m_pStackPointer - m_pStackBase),
                m_pStackPointer > m_pStackBase ? g_stackTypeString[m_pStackPointer[-1].GetStackType()] : "  ");
            if (m_pStackPointer > m_pStackBase &&
                    (m_pStackPointer[-1].GetStackType() == StackTypeO || m_pStackPointer[-1].GetStackType() == StackTypeVT) &&
                    m_pStackPointer[-1].clsHnd != NULL)
                PrintClassName(m_pStackPointer[-1].clsHnd);
            printf("\n");
        }
#endif

        // Check for IL opcode peephole optimizations

        if (ILOpcodePeeps.FindAndApplyPeep(this))
            continue;


        // Empty stack at the beginning of the IL instruction implies IL stack being empty too
        m_isFirstInstForEmptyILStack = (m_pStackPointer - m_pStackBase) == 0;

        uint8_t opcode = *m_ip;
        switch (opcode)
        {
            case CEE_NOP:
                // In debug builds, emit a sequence point so the debugger can bind
                // breakpoints on IL offsets like opening `{` of a method body.
                if (m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_DEBUG_CODE))
                {
                    AddIns(INTOP_DEBUG_SEQ_POINT);
                }
                m_ip++;
                break;
            case CEE_LDC_I4_M1:
            case CEE_LDC_I4_0:
            case CEE_LDC_I4_1:
            case CEE_LDC_I4_2:
            case CEE_LDC_I4_3:
            case CEE_LDC_I4_4:
            case CEE_LDC_I4_5:
            case CEE_LDC_I4_6:
            case CEE_LDC_I4_7:
            case CEE_LDC_I4_8:
                AddIns(INTOP_LDC_I4);
                m_pLastNewIns->data[0] = opcode - CEE_LDC_I4_0;
                PushStackType(StackTypeI4, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_ip++;
                break;
            case CEE_LDC_I4_S:
                AddIns(INTOP_LDC_I4);
                m_pLastNewIns->data[0] = (int8_t)m_ip[1];
                PushStackType(StackTypeI4, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_ip += 2;
                break;
            case CEE_LDC_I4:
                AddIns(INTOP_LDC_I4);
                m_pLastNewIns->data[0] = getI4LittleEndian(m_ip + 1);
                PushStackType(StackTypeI4, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_ip += 5;
                break;
            case CEE_LDC_I8:
            {
                int64_t val = getI8LittleEndian(m_ip + 1);
                AddIns(INTOP_LDC_I8);
                PushInterpType(InterpTypeI8, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_pLastNewIns->data[0] = (int32_t)val;
                m_pLastNewIns->data[1] = (int32_t)(val >> 32);
                m_ip += 9;
                break;
            }
            case CEE_LDC_R4:
            {
                int32_t val = getI4LittleEndian(m_ip + 1);
                AddIns(INTOP_LDC_R4);
                PushInterpType(InterpTypeR4, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_pLastNewIns->data[0] = val;
                m_ip += 5;
                break;
            }
            case CEE_LDC_R8:
            {
                int64_t val = getI8LittleEndian(m_ip + 1);
                AddIns(INTOP_LDC_R8);
                PushInterpType(InterpTypeR8, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_pLastNewIns->data[0] = (int32_t)val;
                m_pLastNewIns->data[1] = (int32_t)(val >> 32);
                m_ip += 9;
                break;
            }
            case CEE_LDNULL:
                AddIns(INTOP_LDNULL);
                PushStackType(StackTypeO, NULL);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_ip++;
                break;
            case CEE_LDSTR:
            {
                int32_t token = getI4LittleEndian(m_ip + 1);
                void *str;
                InfoAccessType accessType = m_compHnd->constructStringLiteral(m_compScopeHnd, token, &str);
                // str should be forever pinned, so we can include its ref inside interpreter code
                AddIns(INTOP_LDPTR);
                m_pLastNewIns->data[0] = GetDataItemIndex(str);

                if (accessType == IAT_PVALUE)
                {
                    // IAT_PVALUE means str is a `ref string` not a `String` so the LDPTR produced an I
                    PushInterpType(InterpTypeI, nullptr);
                    int tempVar = m_pStackPointer[-1].var;
                    m_pLastNewIns->SetDVar(tempVar);

                    // Now we generate an LDIND_I to get the actual string out of the ref
                    AddIns(INTOP_LDIND_I);
                    // LDIND offset
                    m_pLastNewIns->data[0] = 0;
                    m_pLastNewIns->SetSVar(tempVar);
                    m_pStackPointer--;
                }
                else
                {
                    assert(accessType == IAT_VALUE);
                    DeclarePointerIsString(str);
                }

                PushInterpType(InterpTypeO, m_compHnd->getBuiltinClass(CLASSID_STRING));
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_ip += 5;
                break;
            }
            case CEE_LDARG_S:
                EmitLoadVar(GetILArgVar(m_ip[1], numArgs));
                m_ip += 2;
                break;
            case CEE_LDARG_0:
            case CEE_LDARG_1:
            case CEE_LDARG_2:
            case CEE_LDARG_3:
                EmitLoadVar(GetILArgVar(*m_ip - CEE_LDARG_0, numArgs));
                m_ip++;
                break;
            case CEE_LDARGA_S:
                EmitLdLocA(GetILArgVar(m_ip[1], numArgs));
                m_ip += 2;
                break;
            case CEE_STARG_S:
                EmitStoreVar(GetILArgVar(m_ip[1], numArgs));
                m_ip += 2;
                break;
            case CEE_LDLOC_S:
                EmitLoadVar(GetILLocalVar(m_ip[1], numArgs, numLocals));
                m_ip += 2;
                break;
            case CEE_LDLOC_0:
            case CEE_LDLOC_1:
            case CEE_LDLOC_2:
            case CEE_LDLOC_3:
                EmitLoadVar(GetILLocalVar(*m_ip - CEE_LDLOC_0, numArgs, numLocals));
                m_ip++;
                break;
            case CEE_LDLOCA_S:
                EmitLdLocA(GetILLocalVar(m_ip[1], numArgs, numLocals));
                m_ip += 2;
                break;
            case CEE_STLOC_S:
                EmitStoreVar(GetILLocalVar(m_ip[1], numArgs, numLocals));
                m_ip += 2;
                break;
            case CEE_STLOC_0:
            case CEE_STLOC_1:
            case CEE_STLOC_2:
            case CEE_STLOC_3:
                EmitStoreVar(GetILLocalVar(*m_ip - CEE_STLOC_0, numArgs, numLocals));
                m_ip++;
                break;

            case CEE_LDOBJ:
            case CEE_STOBJ:
            {
                CHECK_STACK(*m_ip == CEE_LDOBJ ? 1 : 2);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(getU4LittleEndian(m_ip + 1), CORINFO_TOKENKIND_Class, &resolvedToken);
                InterpType interpType = GetInterpType(m_compHnd->asCorInfoType(resolvedToken.hClass));
                if (*m_ip == CEE_LDOBJ)
                {
                    EmitLdind(interpType, resolvedToken.hClass, 0);
                }
                else
                {
                    EmitStind(interpType, resolvedToken.hClass, 0, false, false /* enableImplicitArgConversionRules */);
                }
                m_ip += 5;
                break;
            }

            case CEE_CPOBJ:
            {
                CHECK_STACK(2);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(getU4LittleEndian(m_ip + 1), CORINFO_TOKENKIND_Class, &resolvedToken);
                InterpType interpType = GetInterpType(m_compHnd->asCorInfoType(resolvedToken.hClass));
                EmitLdind(interpType, resolvedToken.hClass, 0);
                EmitStind(interpType, resolvedToken.hClass, 0, false, false /* enableImplicitArgConversionRules */);
                m_ip += 5;
                break;
            }

            case CEE_RET:
            {
                EmitRet(methodInfo);
                m_ip++;
                linkBBlocks = false;
                break;
            }

            case CEE_CKFINITE:
            {
                CHECK_STACK(1);
                int sVar = m_pStackPointer[-1].var;
                StackType argType = m_pStackPointer[-1].GetStackType();
                switch (argType)
                {
                    case StackTypeR4:
                        AddIns(INTOP_CKFINITE_R4);
                        break;
                    case StackTypeR8:
                        AddIns(INTOP_CKFINITE_R8);
                        break;
                    default:
                        BADCODE("ckfinite operand must be R4 or R8");
                        break;
                }
                m_pStackPointer--;
                PushStackType(argType, nullptr);
                m_pLastNewIns->SetSVar(sVar);
                m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                m_ip++;
                break;
            }

            case CEE_CONV_U1:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U1_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U1_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U1_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U1_I8);
                    break;
                default:
                    BADCODE("conv.u1 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_I1:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I1_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I1_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I1_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I1_I8);
                    break;
                default:
                    BADCODE("conv.i1 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_U2:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U2_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U2_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U2_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U2_I8);
                    break;
                default:
                    BADCODE("conv.u2 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_I2:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I2_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I2_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I2_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I2_I8);
                    break;
                default:
                    BADCODE("conv.i2 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_U:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR8:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_U8_R8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_U4_R8);
#endif
                    break;
                case StackTypeR4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_U8_R4);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_U4_R4);
#endif
                    break;
                case StackTypeI4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_I8_U4);
#endif
                    break;
                case StackTypeI8:
#ifndef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_MOV_8);
#endif
                    break;
                case StackTypeByRef:
                case StackTypeO:
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_MOV_8);
                    break;
                default:
                    BADCODE("conv.u operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            case CEE_CONV_I:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR8:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_I8_R8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_I4_R8);
#endif
                    break;
                case StackTypeR4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_I8_R4);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_I4_R4);
#endif
                    break;
                case StackTypeI4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_I8_I4);
#endif
                    break;
                case StackTypeO:
                case StackTypeByRef:
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_MOV_8);
                    break;
                case StackTypeI8:
#ifndef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_MOV_8);
#endif
                    break;
                default:
                    BADCODE("conv.i operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            case CEE_CONV_U4:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U4_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U4_R8);
                    break;
                case StackTypeI4:
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_MOV_8);
                    break;
                case StackTypeByRef:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_MOV_P);
                    break;
                default:
                    BADCODE("conv.u4 operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            case CEE_CONV_I4:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I4_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I4_R8);
                    break;
                case StackTypeI4:
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_MOV_8);
                    break;
                case StackTypeByRef:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_MOV_P);
                    break;
                default:
                    BADCODE("conv.i4 operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            case CEE_CONV_I8:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_R8);
                    break;
                case StackTypeI4: {
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_I4);
                    break;
                }
                case StackTypeI8:
                    break;
                case StackTypeByRef:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_MOV_8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_I4);
#endif
                    break;
                default:
                    BADCODE("conv.i8 operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            case CEE_CONV_R4:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_R8);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_I8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_I4);
                    break;
                case StackTypeR4:
                    break;
                default:
                    BADCODE("conv.r4 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_R8:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_I8);
                    break;
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
                    break;
                case StackTypeR8:
                    break;
                default:
                    BADCODE("conv.r8 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_U8:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_U4);
                    break;
                case StackTypeI8:
                    break;
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_U8_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_U8_R8);
                    break;
                case StackTypeByRef:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_MOV_8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_U4);
#endif
                    break;
                default:
                    BADCODE("conv.u8 operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            case CEE_CONV_R_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
                    break;
                case StackTypeR8:
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_UN_I8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_UN_I4);
                    break;
                default:
                    BADCODE("conv.r8 operand must be R4, R8, I4 or I8");
                    break;
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_I1:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I1_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I1_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I1_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I1_I8);
                    break;
                default:
                    BADCODE("conv.ovf.i1 operand must be R4, R8, I4 or I8");
                    break;
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U1:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U1_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U1_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U1_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U1_I8);
                    break;
                default:
                    BADCODE("conv.ovf.u1 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_I2:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I2_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I2_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I2_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I2_I8);
                    break;
                default:
                    BADCODE("conv.ovf.i2 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U2:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U2_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U2_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U2_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U2_I8);
                    break;
                default:
                    BADCODE("conv.ovf.u2 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_I4:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I4_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I4_R8);
                    break;
                case StackTypeI4:
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I4_I8);
                    break;
                default:
                    BADCODE("conv.ovf.i4 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U4:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U4_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U4_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U4_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U4_I8);
                    break;
                default:
                    BADCODE("conv.ovf.u4 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_I8:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_I8_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_I8_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_I4);
                    break;
                case StackTypeI8:
                    break;
                default:
                    BADCODE("conv.ovf.i8 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U8:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_U8_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_U8_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_U8_I4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_U8_I8);
                    break;
                default:
                    BADCODE("conv.ovf.u8 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_I:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I8_R4);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I4_R4);
#endif
                    break;
                case StackTypeR8:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I8_R8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I4_R8);
#endif
                    break;
                case StackTypeI4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_I8_I4);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_MOV_4);
#endif
                    break;
                case StackTypeI8:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_MOV_8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I4_I8);
#endif
                    break;
                default:
                    BADCODE("conv.ovf.i operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U8_R4);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U4_R4);
#endif
                    break;
                case StackTypeR8:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U8_R8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U4_R8);
#endif
                    break;
                case StackTypeI4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U8_I4);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U4_I4);
#endif
                    break;
                case StackTypeI8:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U8_I8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U4_I8);
#endif
                    break;
                default:
                    BADCODE("conv.ovf.u operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            // NOTE for the below cases: The spec does not say what it means to do a '.un' conversion with a FP operand.
            // The JIT currently clears the unsigned flag when encountering a fp operand, so the below implementation
            //  does the equivalent by manually duplicating the conversions from the non-.un opcodes.
            case CEE_CONV_OVF_I1_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I1_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I1_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I1_U4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I1_U8);
                    break;
                default:
                    BADCODE("conv.ovf.i1 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U1_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U1_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U1_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U1_U4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U1_U8);
                    break;
                default:
                    BADCODE("conv.ovf.u1 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_I2_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I2_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I2_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I2_U4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I2_U8);
                    break;
                default:
                    BADCODE("conv.ovf.i2 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U2_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U2_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U2_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U2_U4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U2_U8);
                    break;
                default:
                    BADCODE("conv.ovf.u2 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_I4_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I4_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I4_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I4_U4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_I4_U8);
                    break;
                default:
                    BADCODE("conv.ovf.i4 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U4_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U4_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U4_R8);
                    break;
                case StackTypeI4:
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_OVF_U4_U8);
                    break;
                default:
                    BADCODE("conv.ovf.u4 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_I8_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_I8_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_I8_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_U4);
                    break;
                case StackTypeI8:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_I8_U8);
                    break;
                default:
                    BADCODE("conv.ovf.i8 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U8_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_U8_R4);
                    break;
                case StackTypeR8:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_OVF_U8_R8);
                    break;
                case StackTypeI4:
                    EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_U8_U4);
                    break;
                case StackTypeI8:
                    break;
                default:
                    BADCODE("conv.ovf.u8 operand must be R4, R8, I4 or I8");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_I_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I8_R4);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I4_R4);
#endif
                    break;
                case StackTypeR8:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I8_R8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I4_R8);
#endif
                    break;
                case StackTypeI4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_I8_U4);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I4_U4);
#endif
                    break;
                case StackTypeI8:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I8_U8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_I4_U8);
#endif
                    break;
                default:
                    BADCODE("conv.ovf.i operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            case CEE_CONV_OVF_U_UN:
                CHECK_STACK(1);
                m_pStackPointer[-1].BashStackTypeToI_ForConvert();
                switch (m_pStackPointer[-1].GetStackType())
                {
                case StackTypeR4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U8_R4);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U4_R4);
#endif
                    break;
                case StackTypeR8:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U8_R8);
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U4_R8);
#endif
                    break;
                case StackTypeI4:
#ifdef TARGET_64BIT
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_U8_U4);
#else
#endif
                    break;
                case StackTypeI8:
#ifdef TARGET_64BIT
#else
                    EmitConv(m_pStackPointer - 1, StackTypeI, INTOP_CONV_OVF_U4_U8);
#endif
                    break;
                default:
                    BADCODE("conv.ovf.u operand must be R4, R8, I4, I8, O or ByRef");
                }
                m_ip++;
                break;
            case CEE_SWITCH:
            {
                m_ip++;
                uint32_t n = getU4LittleEndian(m_ip);
                // Format of switch instruction is opcode + srcVal + n + T1 + T2 + ... + Tn
                m_ip += 4;
                const uint8_t *nextIp = m_ip + n * 4;
                m_pStackPointer--;

                // Empty switch (n=0) is a no-op that just consumes the stack value.
                if (n == 0)
                    break;

                InterpBasicBlock **targetBBTable = getAllocator(IMK_SwitchTable).allocate<InterpBasicBlock*>(n);
                uint32_t *targetOffsets = getAllocator(IMK_SwitchTable).allocate<uint32_t>(n);
                bool hasBackwardTarget = false;

                for (uint32_t i = 0; i < n; i++)
                {
                    int32_t offset = getU4LittleEndian(m_ip);
                    uint32_t target = (uint32_t)(nextIp - m_pILCode + offset);
                    InterpBasicBlock *targetBB = m_ppOffsetToBB[target];
                    assert(targetBB);
                    // Offsets are relative to the instruction after the switch, so a negative one is a
                    // backward branch, i.e. a loop head.
                    if (offset < 0)
                    {
                        targetBB->isBackwardBranchTarget = true;
                        hasBackwardTarget = true;
                    }
                    targetOffsets[i] = target;
                    targetBBTable[i] = targetBB;
                    m_ip += 4;
                }

                // Sort the targetOffsets array so that we can easily skip duplicates
                qsort(targetOffsets, n, sizeof(uint32_t), [](const void* a, const void* b) {
                    uint32_t valA = *(const uint32_t*)a;
                    uint32_t valB = *(const uint32_t*)b;
                    return (valA < valB) ? -1 : (valA > valB) ? 1 : 0;
                });

                // Setup so that we can safely branch to each target
                uint32_t lastOffset = UINT32_MAX;
                for (uint32_t i = 0; i < n; i++)
                {
                    if (targetOffsets[i] != lastOffset)
                    {
                        lastOffset = targetOffsets[i];
                        InterpBasicBlock *targetBB = m_ppOffsetToBB[targetOffsets[i]];
                        assert(targetBB);
                        EmitBBEndVarMoves(targetBB);
                        InitBBStackState(targetBB);
                        LinkBBs(m_pCBB, targetBB);
                    }
                }

                if (hasBackwardTarget)
                    EmitLoopSafepoint();

#ifdef TARGET_64BIT
                if (m_pStackPointer->GetStackType() == StackTypeI)
                {
                    // Emit a saturating conversion from U8 to U4
                    EmitConv(m_pStackPointer, StackTypeI4, INTOP_CONV_U4_U8_SAT);
                }
#endif // TARGET_64BIT

                AddInsExplicit(INTOP_SWITCH, n + 3);
                m_pLastNewIns->data[0] = n;
                m_pLastNewIns->SetSVar(m_pStackPointer->var);
                m_pLastNewIns->info.ppTargetBBTable = targetBBTable;
                break;
            }
            case CEE_BR:
            {
                int32_t offset = getI4LittleEndian(m_ip + 1);
                if (offset)
                {
                    EmitBranch(INTOP_BR, 5 + offset);
                    linkBBlocks = false;
                }
                else if (m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_DEBUG_CODE))
                {
                    // In debug builds, emit a sequence point for branches with offset 0 to create sequence point.
                    // This allows debugger stepping to stop at "return;" statements that compile to
                    // "br <next_instruction>" followed by "ret".
                    AddIns(INTOP_DEBUG_SEQ_POINT);
                }
                m_ip += 5;
                break;
            }
            case CEE_BR_S:
            {
                int32_t offset = (int8_t)m_ip [1];
                if (offset)
                {
                    EmitBranch(INTOP_BR, 2 + (int8_t)m_ip [1]);
                    linkBBlocks = false;
                }
                else if (m_corJitFlags.IsSet(CORJIT_FLAGS::CORJIT_FLAG_DEBUG_CODE))
                {
                    // In debug builds, emit a sequence point for branches with offset 0 to create sequence point.
                    // This allows debugger stepping to stop at "return;" statements that compile to
                    // "br.s <next_instruction>" followed by "ret".
                    AddIns(INTOP_DEBUG_SEQ_POINT);
                }
                m_ip += 2;
                break;
            }
            case CEE_BRFALSE:
                EmitOneArgBranch(INTOP_BRFALSE_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BRFALSE_S:
                EmitOneArgBranch(INTOP_BRFALSE_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BRTRUE:
                EmitOneArgBranch(INTOP_BRTRUE_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BRTRUE_S:
                EmitOneArgBranch(INTOP_BRTRUE_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BEQ:
                EmitTwoArgBranch(INTOP_BEQ_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BEQ_S:
                EmitTwoArgBranch(INTOP_BEQ_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BGE:
                EmitTwoArgBranch(INTOP_BGE_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BGE_S:
                EmitTwoArgBranch(INTOP_BGE_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BGT:
                EmitTwoArgBranch(INTOP_BGT_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BGT_S:
                EmitTwoArgBranch(INTOP_BGT_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BLT:
                EmitTwoArgBranch(INTOP_BLT_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BLT_S:
                EmitTwoArgBranch(INTOP_BLT_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BLE:
                EmitTwoArgBranch(INTOP_BLE_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BLE_S:
                EmitTwoArgBranch(INTOP_BLE_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BNE_UN:
                EmitTwoArgBranch(INTOP_BNE_UN_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BNE_UN_S:
                EmitTwoArgBranch(INTOP_BNE_UN_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BGE_UN:
                EmitTwoArgBranch(INTOP_BGE_UN_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BGE_UN_S:
                EmitTwoArgBranch(INTOP_BGE_UN_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BGT_UN:
                EmitTwoArgBranch(INTOP_BGT_UN_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BGT_UN_S:
                EmitTwoArgBranch(INTOP_BGT_UN_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BLE_UN:
                EmitTwoArgBranch(INTOP_BLE_UN_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BLE_UN_S:
                EmitTwoArgBranch(INTOP_BLE_UN_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;
            case CEE_BLT_UN:
                EmitTwoArgBranch(INTOP_BLT_UN_I4, getI4LittleEndian(m_ip + 1), 5);
                m_ip += 5;
                break;
            case CEE_BLT_UN_S:
                EmitTwoArgBranch(INTOP_BLT_UN_I4, (int8_t)m_ip [1], 2);
                m_ip += 2;
                break;

            case CEE_ADD:
                EmitBinaryArithmeticOp(INTOP_ADD_I4);
                m_ip++;
                break;
            case CEE_ADD_OVF:
                EmitBinaryArithmeticOp(INTOP_ADD_OVF_I4);
                m_ip++;
                break;
            case CEE_ADD_OVF_UN:
                EmitBinaryArithmeticOp(INTOP_ADD_OVF_UN_I4);
                m_ip++;
                break;
            case CEE_SUB:
                EmitBinaryArithmeticOp(INTOP_SUB_I4);
                m_ip++;
                break;
            case CEE_SUB_OVF:
                EmitBinaryArithmeticOp(INTOP_SUB_OVF_I4);
                m_ip++;
                break;
            case CEE_SUB_OVF_UN:
                EmitBinaryArithmeticOp(INTOP_SUB_OVF_UN_I4);
                m_ip++;
                break;
            case CEE_MUL:
                EmitBinaryArithmeticOp(INTOP_MUL_I4);
                m_ip++;
                break;
            case CEE_MUL_OVF:
                EmitBinaryArithmeticOp(INTOP_MUL_OVF_I4);
                m_ip++;
                break;
            case CEE_MUL_OVF_UN:
                EmitBinaryArithmeticOp(INTOP_MUL_OVF_UN_I4);
                m_ip++;
                break;
            case CEE_DIV:
                EmitBinaryArithmeticOp(INTOP_DIV_I4);
                m_ip++;
                break;
            case CEE_DIV_UN:
                EmitBinaryArithmeticOp(INTOP_DIV_UN_I4);
                m_ip++;
                break;
            case CEE_REM:
                EmitBinaryArithmeticOp(INTOP_REM_I4);
                m_ip++;
                break;
            case CEE_REM_UN:
                EmitBinaryArithmeticOp(INTOP_REM_UN_I4);
                m_ip++;
                break;
            case CEE_AND:
                EmitBinaryArithmeticOp(INTOP_AND_I4);
                m_ip++;
                break;
            case CEE_OR:
                EmitBinaryArithmeticOp(INTOP_OR_I4);
                m_ip++;
                break;
            case CEE_XOR:
                EmitBinaryArithmeticOp(INTOP_XOR_I4);
                m_ip++;
                break;
            case CEE_SHL:
                EmitShiftOp(INTOP_SHL_I4);
                m_ip++;
                break;
            case CEE_SHR:
                EmitShiftOp(INTOP_SHR_I4);
                m_ip++;
                break;
            case CEE_SHR_UN:
                EmitShiftOp(INTOP_SHR_UN_I4);
                m_ip++;
                break;
            case CEE_NEG:
                EmitUnaryArithmeticOp(INTOP_NEG_I4);
                m_ip++;
                break;
            case CEE_NOT:
                EmitUnaryArithmeticOp(INTOP_NOT_I4);
                m_ip++;
                break;
            case CEE_JMP:
            {
                CHECK_STACK(0);
                if (m_pCBB->clauseType != BBClauseNone)
                {
                    // CEE_JMP inside a funclet is not allowed
                    BADCODE("CEE_JMP inside funclet");
                }
                if (m_isSynchronized || m_isAsyncMethodWithContextSaveRestore)
                {
                    BADCODE("CEE_JMP in synchronized or async method");
                }
                // We currently do not support tailcalls out of async methods, so we emit jmp as just
                // a normal call in this case.
                bool isTailCall = !m_isAsyncVersionOfSyncMethod;
                EmitCall(m_pConstrainedToken, readonly, isTailCall /* tailcall */, false /*newObj*/, false /*isCalli*/);
                EmitRet(methodInfo); // The tail-call infrastructure in the interpreter is not 100% guaranteed to do a 
                           // tail-call, so inject the ret logic here to cover that case.
                linkBBlocks = false;
                break;
            }
            case CEE_CALLVIRT:
            case CEE_CALL:
                EmitCall(m_pConstrainedToken, readonly, tailcall, false /*newObj*/, false /*isCalli*/);
                m_pConstrainedToken = NULL;
                readonly = false;
                tailcall = false;
                break;
            case CEE_CALLI:
                EmitCall(NULL /*pConstrainedToken*/, false /* readonly*/, tailcall /* tailcall*/, false /*newObj*/, true /*isCalli*/);
                m_pConstrainedToken = NULL;
                readonly = false;
                tailcall = false;
                break;
            case CEE_NEWOBJ:
            {
                EmitCall(NULL /*pConstrainedToken*/, false /* readonly*/, false /* tailcall*/, true /*newObj*/, false /*isCalli*/);
                m_pConstrainedToken = NULL;
                readonly = false;
                tailcall = false;
                break;
            }
            case CEE_DUP:
            {
                EmitDup();
                m_ip++;
                break;
            }
            case CEE_POP:
                CHECK_STACK(1);
                AddIns(INTOP_NOP);
                m_pStackPointer--;
                m_ip++;
                break;
            case CEE_LDFLDA:
            {
                CORINFO_RESOLVED_TOKEN resolvedToken;
                CORINFO_FIELD_INFO fieldInfo;
                uint32_t token = getU4LittleEndian(m_ip + 1);
                ResolveToken(token, CORINFO_TOKENKIND_Field, &resolvedToken);
                m_compHnd->getFieldInfo(&resolvedToken, m_methodHnd, CORINFO_ACCESS_ADDRESS, &fieldInfo);

                // Inject call to callsite callout helper
                EmitCallsiteCallout(fieldInfo.accessAllowed, &fieldInfo.accessCalloutHelper);

                bool isStatic = !!(fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC);

                if (isStatic)
                {
                    // Pop unused object reference
                    m_pStackPointer--;
                    EmitStaticFieldAddress(&fieldInfo, &resolvedToken);
                }
                else if (fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE_ADDR_HELPER)
                {
                    m_pStackPointer--;
                    AddIns(INTOP_CALL_HELPER_P_SP);
                    m_pLastNewIns->data[0] = GetDataForHelperFtn(fieldInfo.helper);
                    m_pLastNewIns->data[1] = GetDataItemIndex(resolvedToken.hField);
                    m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
                    PushInterpType(InterpTypeByRef, NULL);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                }
                else
                {
                    assert(fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE);
                    m_pStackPointer--;
                    AddIns(INTOP_LDFLDA);
                    m_pLastNewIns->data[0] = (int32_t)fieldInfo.offset;
                    m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
                    PushInterpType(InterpTypeByRef, NULL);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                }

                m_ip += 5;
                break;
            }
            case CEE_LDFLD:
            {
                CHECK_STACK(1);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                CORINFO_FIELD_INFO fieldInfo;
                uint32_t token = getU4LittleEndian(m_ip + 1);
                ResolveToken(token, CORINFO_TOKENKIND_Field, &resolvedToken);
                m_compHnd->getFieldInfo(&resolvedToken, m_methodHnd, CORINFO_ACCESS_GET, &fieldInfo);

                // Inject call to callsite callout helper
                EmitCallsiteCallout(fieldInfo.accessAllowed, &fieldInfo.accessCalloutHelper);

                CorInfoType fieldType = fieldInfo.fieldType;
                bool isStatic = !!(fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC);
                InterpType interpFieldType = GetInterpType(fieldType);

                if (isStatic)
                {
                    // Pop unused object reference
                    m_pStackPointer--;
                    EmitStaticFieldAccess(interpFieldType, &fieldInfo, &resolvedToken, true);
                }
                else if (fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE_ADDR_HELPER)
                {
                    m_pStackPointer--;
                    AddIns(INTOP_CALL_HELPER_P_SP);
                    m_pLastNewIns->data[0] = GetDataForHelperFtn(fieldInfo.helper);
                    m_pLastNewIns->data[1] = GetDataItemIndex(resolvedToken.hField);
                    m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
                    PushInterpType(InterpTypeByRef, NULL);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                    EmitLdind(interpFieldType, fieldInfo.structType, 0);
                }
                else
                {
                    assert(fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE);
                    m_pStackPointer--;
                    int sizeDataIndexOffset = 0;
                    if (m_pStackPointer[0].GetStackType() == StackTypeVT)
                    {
                        sizeDataIndexOffset = 1;
                        AddIns(INTOP_MOV_SRC_OFF);
                        m_pLastNewIns->data[1] = interpFieldType;
                    }
                    else
                    {
                        int32_t opcode = GetLdindForType(interpFieldType);
                        AddIns(opcode);
                    }
                    m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
                    m_pLastNewIns->data[0] = (int32_t)fieldInfo.offset;
                    if (interpFieldType == InterpTypeVT)
                    {
                        CORINFO_CLASS_HANDLE fieldClass = fieldInfo.structType;
                        int size = m_compHnd->getClassSize(fieldClass);
                        m_pLastNewIns->data[1 + sizeDataIndexOffset] = size;
                        PushTypeVT(fieldClass, size);
                    }
                    else
                    {
                        PushInterpType(interpFieldType, NULL);
                    }
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                }

                m_ip += 5;
                if (volatile_)
                {
                    // Acquire membar
                    AddIns(INTOP_MEMBAR);
                    volatile_ = false;
                }
                break;
            }
            case CEE_STFLD:
            {
                CHECK_STACK(2);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                CORINFO_FIELD_INFO fieldInfo;
                uint32_t token = getU4LittleEndian(m_ip + 1);
                ResolveToken(token, CORINFO_TOKENKIND_Field, &resolvedToken);
                m_compHnd->getFieldInfo(&resolvedToken, m_methodHnd, CORINFO_ACCESS_SET, &fieldInfo);

                // Inject call to callsite callout helper
                EmitCallsiteCallout(fieldInfo.accessAllowed, &fieldInfo.accessCalloutHelper);

                CorInfoType fieldType = fieldInfo.fieldType;
                bool isStatic = !!(fieldInfo.fieldFlags & CORINFO_FLG_FIELD_STATIC);
                InterpType interpFieldType = GetInterpType(fieldType);

                if (volatile_)
                {
                    // Release memory barrier
                    AddIns(INTOP_MEMBAR);
                    volatile_ = false;
                }

                if (isStatic)
                {
                    EmitStaticFieldAccess(interpFieldType, &fieldInfo, &resolvedToken, false);
                    // Pop the unused object reference
                    m_pStackPointer--;
                }
                else if (fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE_ADDR_HELPER)
                {
                    AddIns(INTOP_CALL_HELPER_P_SP);
                    m_pLastNewIns->data[0] = GetDataForHelperFtn(fieldInfo.helper);
                    m_pLastNewIns->data[1] = GetDataItemIndex(resolvedToken.hField);
                    m_pLastNewIns->SetSVar(m_pStackPointer[-2].var);
                    PushInterpType(InterpTypeByRef, NULL);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                    EmitStind(interpFieldType, fieldInfo.structType, 0, true, true /* enableImplicitArgConversionRules */);
                    m_pStackPointer--;
                }
                else
                {
                    assert(fieldInfo.fieldAccessor == CORINFO_FIELD_INSTANCE);
                    EmitStind(interpFieldType, fieldInfo.structType, fieldInfo.offset, false, true /* enableImplicitArgConversionRules */);
                }
                m_ip += 5;

                break;
            }
            case CEE_LDSFLDA:
            {
                CORINFO_RESOLVED_TOKEN resolvedToken;
                CORINFO_FIELD_INFO fieldInfo;
                uint32_t token = getU4LittleEndian(m_ip + 1);
                ResolveToken(token, CORINFO_TOKENKIND_Field, &resolvedToken);
                m_compHnd->getFieldInfo(&resolvedToken, m_methodHnd, CORINFO_ACCESS_ADDRESS, &fieldInfo);

                // Inject call to callsite callout helper
                EmitCallsiteCallout(fieldInfo.accessAllowed, &fieldInfo.accessCalloutHelper);

                EmitStaticFieldAddress(&fieldInfo, &resolvedToken);

                m_ip += 5;
                break;
            }
            case CEE_LDSFLD:
            {
                CORINFO_RESOLVED_TOKEN resolvedToken;
                CORINFO_FIELD_INFO fieldInfo;
                uint32_t token = getU4LittleEndian(m_ip + 1);
                ResolveToken(token, CORINFO_TOKENKIND_Field, &resolvedToken);
                m_compHnd->getFieldInfo(&resolvedToken, m_methodHnd, CORINFO_ACCESS_GET, &fieldInfo);

                // Inject call to callsite callout helper
                EmitCallsiteCallout(fieldInfo.accessAllowed, &fieldInfo.accessCalloutHelper);

                CorInfoType fieldType = fieldInfo.fieldType;
                InterpType interpFieldType = GetInterpType(fieldType);

                EmitStaticFieldAccess(interpFieldType, &fieldInfo, &resolvedToken, true);

                if (volatile_)
                {
                    // Acquire memory barrier
                    AddIns(INTOP_MEMBAR);
                    volatile_ = false;
                }
                m_ip += 5;
                break;
            }
            case CEE_STSFLD:
            {
                CHECK_STACK(1);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                CORINFO_FIELD_INFO fieldInfo;
                uint32_t token = getU4LittleEndian(m_ip + 1);
                ResolveToken(token, CORINFO_TOKENKIND_Field, &resolvedToken);
                m_compHnd->getFieldInfo(&resolvedToken, m_methodHnd, CORINFO_ACCESS_SET, &fieldInfo);

                // Inject call to callsite callout helper
                EmitCallsiteCallout(fieldInfo.accessAllowed, &fieldInfo.accessCalloutHelper);

                CorInfoType fieldType = fieldInfo.fieldType;
                InterpType interpFieldType = GetInterpType(fieldType);

                if (volatile_)
                {
                    // Release memory barrier
                    AddIns(INTOP_MEMBAR);
                    volatile_ = false;
                }

                EmitStaticFieldAccess(interpFieldType, &fieldInfo, &resolvedToken, false);
                m_ip += 5;
                break;
            }
            case CEE_LDIND_I1:
            case CEE_LDIND_U1:
            case CEE_LDIND_I2:
            case CEE_LDIND_U2:
            case CEE_LDIND_I4:
            case CEE_LDIND_U4:
            case CEE_LDIND_I8:
            case CEE_LDIND_I:
            case CEE_LDIND_R4:
            case CEE_LDIND_R8:
            case CEE_LDIND_REF:
            {
                InterpType interpType = InterpTypeVoid;
                switch(opcode)
                {
                    case CEE_LDIND_I1:
                        interpType = InterpTypeI1;
                        break;
                    case CEE_LDIND_U1:
                        interpType = InterpTypeU1;
                        break;
                    case CEE_LDIND_I2:
                        interpType = InterpTypeI2;
                        break;
                    case CEE_LDIND_U2:
                        interpType = InterpTypeU2;
                        break;
                    case CEE_LDIND_I4:
                    case CEE_LDIND_U4:
                        interpType = InterpTypeI4;
                        break;
                    case CEE_LDIND_I8:
                        interpType = InterpTypeI8;
                        break;
                    case CEE_LDIND_I:
                        interpType = InterpTypeI;
                        break;
                    case CEE_LDIND_R4:
                        interpType = InterpTypeR4;
                        break;
                    case CEE_LDIND_R8:
                        interpType = InterpTypeR8;
                        break;
                    case CEE_LDIND_REF:
                        interpType = InterpTypeO;
                        break;
                    default:
                        assert(0);
                }
                EmitLdind(interpType, NULL, 0);
                if (volatile_)
                {
                    // Acquire memory barrier
                    AddIns(INTOP_MEMBAR);
                    volatile_ = false;
                }
                m_ip++;
                break;
            }
            case CEE_STIND_I1:
            case CEE_STIND_I2:
            case CEE_STIND_I4:
            case CEE_STIND_I8:
            case CEE_STIND_I:
            case CEE_STIND_R4:
            case CEE_STIND_R8:
            case CEE_STIND_REF:
            {
                m_pStackPointer[-1].BashStackTypeToI_ForLocalVariableAddress();
                InterpType interpType = InterpTypeVoid;
                switch(opcode)
                {
                    case CEE_STIND_I1:
                        interpType = InterpTypeI1;
                        break;
                    case CEE_STIND_I2:
                        interpType = InterpTypeI2;
                        break;
                    case CEE_STIND_I4:
                        interpType = InterpTypeI4;
                        break;
                    case CEE_STIND_I8:
                        interpType = InterpTypeI8;
                        break;
                    case CEE_STIND_I:
                        interpType = InterpTypeI;
                        break;
                    case CEE_STIND_R4:
                        interpType = InterpTypeR4;
                        break;
                    case CEE_STIND_R8:
                        interpType = InterpTypeR8;
                        break;
                    case CEE_STIND_REF:
                        interpType = InterpTypeO;
                        break;
                    default:
                        assert(0);
                }
                if (volatile_)
                {
                    // Release memory barrier
                    AddIns(INTOP_MEMBAR);
                    volatile_ = false;
                }
                EmitStind(interpType, NULL, 0, false, false /* enableImplicitArgConversionRules */);
                m_ip++;
                break;
            }
            case CEE_MKREFANY:
            {
                uint32_t token = getU4LittleEndian(m_ip + 1);
                int32_t addressVar = m_pStackPointer[-1].var;
                m_pStackPointer--;

                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(token, CORINFO_TOKENKIND_Class, &resolvedToken);

                EmitCanAccessCallout(&resolvedToken);

                CORINFO_GENERICHANDLE_RESULT embedInfo;
                m_compHnd->embedGenericHandle(&resolvedToken, true, m_methodInfo->ftn, &embedInfo);
                assert(embedInfo.compileTimeHandle != NULL);
                int32_t typeVar = EmitGenericHandleAsVar(embedInfo);

                PushInterpType(InterpTypeVT, m_compHnd->getBuiltinClass(CLASSID_TYPED_BYREF));

                int32_t typedByRefVar = m_pStackPointer[-1].var;

                AddIns(INTOP_DEF);
                m_pLastNewIns->SetDVar(typedByRefVar);

                AddIns(INTOP_LDLOCA);
                m_pLastNewIns->SetSVar(typedByRefVar);
                PushInterpType(InterpTypeByRef, NULL);
                int byrefOfTypedRefVar = m_pStackPointer[-1].var;
                m_pLastNewIns->SetDVar(byrefOfTypedRefVar);
                m_pStackPointer--;

                AddIns(GetStindForType(InterpTypeByRef));
                m_pLastNewIns->data[0] = OFFSETOF__CORINFO_TypedReference__dataPtr;
                m_pLastNewIns->SetSVars2(byrefOfTypedRefVar, addressVar);

                AddIns(GetStindForType(InterpTypeI));
                m_pLastNewIns->data[0] = OFFSETOF__CORINFO_TypedReference__type;
                m_pLastNewIns->SetSVars2(byrefOfTypedRefVar, typeVar);
                m_ip += 5;
                break;
            }
            case CEE_REFANYVAL:
            {
                uint32_t token = getU4LittleEndian(m_ip + 1);
                int32_t typedRefVar = m_pStackPointer[-1].var;
                m_pStackPointer--;

                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(token, CORINFO_TOKENKIND_Class, &resolvedToken);
                CORINFO_GENERICHANDLE_RESULT embedInfo;
                m_compHnd->embedGenericHandle(&resolvedToken, true, m_methodInfo->ftn, &embedInfo);
                assert(embedInfo.compileTimeHandle != NULL);
                int32_t typeVar = EmitGenericHandleAsVar(embedInfo);

                CORINFO_METHOD_HANDLE getRefAnyHelper;
                m_compHnd->getHelperFtn(CORINFO_HELP_GETREFANY, NULL, &getRefAnyHelper);
                assert(getRefAnyHelper != NULL);

                PushInterpType(InterpTypeByRef, NULL);
                int32_t dVar = m_pStackPointer[-1].var;

                int32_t *callArgs = getAllocator(IMK_CallInfo).allocate<int32_t>(2 + 1);
                callArgs[0] = typeVar;
                callArgs[1] = typedRefVar;
                callArgs[2] = CALL_ARGS_TERMINATOR;

                AddIns(INTOP_CALL);
                m_pLastNewIns->data[0] = GetMethodDataItemIndex(getRefAnyHelper);
                m_pLastNewIns->SetDVar(dVar);
                m_pLastNewIns->SetSVar(CALL_ARGS_SVAR);
                m_pLastNewIns->flags |= INTERP_INST_FLAG_CALL;
                m_pLastNewIns->info.pCallInfo = new (getAllocator(IMK_CallInfo)) InterpCallInfo();
                m_pLastNewIns->info.pCallInfo->pCallArgs = callArgs;

                m_ip += 5;
                break;
            }
            case CEE_PREFIX1:
                m_ip++;
                switch (*m_ip + 256)
                {
                    case CEE_REFANYTYPE:
                    {
                        int32_t typedByRefVar = m_pStackPointer[-1].var;
                        m_pStackPointer--;
                        PushInterpType(InterpTypeI, NULL);
                        int32_t classHandleVar = m_pStackPointer[-1].var;
                        m_pStackPointer--;

                        AddIns(INTOP_MOV_SRC_OFF);
                        m_pLastNewIns->data[0] = (int32_t)OFFSETOF__CORINFO_TypedReference__type;
                        m_pLastNewIns->data[1] = InterpTypeI;
                        m_pLastNewIns->data[2] = 0;
                        m_pLastNewIns->SetSVar(typedByRefVar);
                        m_pLastNewIns->SetDVar(classHandleVar);

                        AddIns(INTOP_GET_RUNTIME_TYPE_FROM_HANDLE);
                        m_pLastNewIns->SetSVar(classHandleVar);
                        PushInterpType(InterpTypeVT, m_compHnd->getBuiltinClass(CLASSID_TYPE_HANDLE));
                        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

                        m_ip += 1;
                        break;
                    }
                    case CEE_LDARG:
                        EmitLoadVar(GetILArgVar(getU2LittleEndian(m_ip + 1), numArgs));
                        m_ip += 3;
                        break;
                    case CEE_LDARGA:
                        EmitLdLocA(GetILArgVar(getU2LittleEndian(m_ip + 1), numArgs));
                        m_ip += 3;
                        break;
                    case CEE_STARG:
                        EmitStoreVar(GetILArgVar(getU2LittleEndian(m_ip + 1), numArgs));
                        m_ip += 3;
                        break;
                    case CEE_LDLOC:
                        EmitLoadVar(GetILLocalVar(getU2LittleEndian(m_ip + 1), numArgs, numLocals));
                        m_ip += 3;
                        break;
                    case CEE_LDLOCA:
                        EmitLdLocA(GetILLocalVar(getU2LittleEndian(m_ip + 1), numArgs, numLocals));
                        m_ip += 3;
                        break;
                    case CEE_STLOC:
                        EmitStoreVar(GetILLocalVar(getU2LittleEndian(m_ip + 1), numArgs, numLocals));
                        m_ip += 3;
                        break;
                    case CEE_CEQ:
                        EmitCompareOp(INTOP_CEQ_I4);
                        m_ip++;
                        break;
                    case CEE_CGT:
                        EmitCompareOp(INTOP_CGT_I4);
                        m_ip++;
                        break;
                    case CEE_CGT_UN:
                        EmitCompareOp(INTOP_CGT_UN_I4);
                        m_ip++;
                        break;
                    case CEE_CLT:
                        EmitCompareOp(INTOP_CLT_I4);
                        m_ip++;
                        break;
                    case CEE_CLT_UN:
                        EmitCompareOp(INTOP_CLT_UN_I4);
                        m_ip++;
                        break;
                    case CEE_CONSTRAINED:
                    {
                        uint32_t token = getU4LittleEndian(m_ip + 1);

                        ResolveToken(token, CORINFO_TOKENKIND_Constrained, &constrainedToken);

                        m_pConstrainedToken = &constrainedToken;
                        m_ip += 5;
                        break;
                    }
                    case CEE_READONLY:
                        readonly = true;
                        m_ip++;
                        break;
                    case CEE_TAILCALL:
                        tailcall = true;
                        m_ip++;
                        break;
                    case CEE_VOLATILE:
                        volatile_ = true;
                        m_ip++;
                        break;
                    case CEE_UNALIGNED:
                        m_ip += 2;
                        break;
                    case CEE_INITOBJ:
                    {
                        CHECK_STACK(1);
                        CORINFO_CLASS_HANDLE clsHnd = ResolveClassToken(getU4LittleEndian(m_ip + 1));
                        if (m_compHnd->isValueClass(clsHnd))
                        {
                            m_pStackPointer--;
                            AddIns(INTOP_ZEROBLK_IMM);
                            m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
                            m_pLastNewIns->data[0] = m_compHnd->getClassSize(clsHnd);
                        }
                        else
                        {
                            AddIns(INTOP_LDNULL);
                            PushInterpType(InterpTypeO, NULL);
                            m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);

                            AddIns(INTOP_STIND_O);
                            m_pStackPointer -= 2;
                            m_pLastNewIns->SetSVars2(m_pStackPointer[0].var, m_pStackPointer[1].var);
                        }
                        m_ip += 5;
                        break;
                    }
                    case CEE_LOCALLOC:
                        CHECK_STACK(1);
                        if (m_pCBB->clauseType != BBClauseNone)
                        {
                            // Localloc inside a funclet is not allowed
                            BADCODE("CEE_LOCALLOC inside funclet");
                        }
                        m_hasLocalloc = true;
#if TARGET_64BIT
                        // Length is natural unsigned int
                        if (m_pStackPointer[-1].GetStackType() == StackTypeI4)
                        {
                            // The localloc instruction allocates size (type native unsigned int or U4) bytes from the local dynamic memory pool ...
                            // So the size is currently U4 and needs to be promoted to U8
                            EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_U8_U4);
                            assert(m_pStackPointer[-1].GetStackType() == StackTypeI8);
                        }
#endif
                        AddIns(INTOP_LOCALLOC);
                        m_pStackPointer--;
                        if (m_pStackPointer != m_pStackBase)
                        {
                            BADCODE("CEE_LOCALLOC not at stack base + 1");
                        }

                        m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
                        PushStackType(StackTypeI, NULL);
                        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                        m_ip++;
                        break;
                    case CEE_SIZEOF:
                    {
                        CORINFO_CLASS_HANDLE clsHnd = ResolveClassToken(getU4LittleEndian(m_ip + 1));
                        AddIns(INTOP_LDC_I4);
                        m_pLastNewIns->data[0] = m_compHnd->getClassSize(clsHnd);
                        PushStackType(StackTypeI4, NULL);
                        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                        m_ip += 5;
                        break;
                    }
                    case CEE_ENDFILTER:
                        AddIns(INTOP_LEAVE_FILTER);
                        m_pStackPointer--;
                        m_pLastNewIns->SetSVar(m_pStackPointer[0].var);
                        m_ip++;
                        linkBBlocks = false;
                        break;
                    case CEE_RETHROW:
                        AddIns(INTOP_RETHROW);
                        m_ip++;
                        linkBBlocks = false;
                        break;

                    case CEE_LDVIRTFTN:
                    {
                        CHECK_STACK(1);
                        CORINFO_RESOLVED_TOKEN resolvedToken;
                        uint32_t token = getU4LittleEndian(m_ip + 1);
                        ResolveToken(token, CORINFO_TOKENKIND_Method, &resolvedToken);
                        EmitLdftn(&resolvedToken, true);
                        m_ip += 5;
                        break;
                    }
                    case CEE_LDFTN:
                    {
                        CORINFO_RESOLVED_TOKEN resolvedToken;
                        uint32_t token = getU4LittleEndian(m_ip + 1);
                        ResolveToken(token, CORINFO_TOKENKIND_Method, &resolvedToken);
                        EmitLdftn(&resolvedToken, false);
                        m_ip += 5;
                        break;
                    }
                    case CEE_INITBLK:
                    {
                        if (volatile_)
                        {
                            AddIns(INTOP_MEMBAR);
                            volatile_ = false;
                        }

                        CHECK_STACK(3);
                        AddIns(INTOP_INITBLK);
                        m_pStackPointer -= 3;
                        m_pLastNewIns->SetSVars3(m_pStackPointer[0].var, m_pStackPointer[1].var, m_pStackPointer[2].var);
                        m_ip++;
                        break;
                    }
                    case CEE_CPBLK:
                        CHECK_STACK(3);
                        if (volatile_)
                        {
                            AddIns(INTOP_MEMBAR);
                            volatile_ = false;
                        }
                        AddIns(INTOP_CPBLK);
                        m_pStackPointer -= 3;
                        m_pLastNewIns->SetSVars3(m_pStackPointer[0].var, m_pStackPointer[1].var, m_pStackPointer[2].var);
                        m_ip++;
                        break;
                    default:
                    {
                        const uint8_t *ip = m_ip - 1;
                        AssertOpCodeNotImplemented(ip, ip - m_pILCode);
                        break;
                    }
                }
                break;

            case CEE_ENDFINALLY:
            {
                if (m_pCBB->clauseType != BBClauseFinally)
                {
                    BADCODE("endfinally not in a finally block");
                }
                AddIns(INTOP_RET_VOID);
                m_ip++;
                linkBBlocks = false;
                break;
            }
            case CEE_LEAVE:
            case CEE_LEAVE_S:
            {
                int32_t ilOffset = (int32_t)(m_ip - m_pILCode);
                int32_t target = (opcode == CEE_LEAVE) ? ilOffset + 5 + *(int32_t*)(m_ip + 1) : (ilOffset + 2 + (int8_t)m_ip[1]);
                EmitLeave(ilOffset, target);

                m_ip += (opcode == CEE_LEAVE) ? 5 : 2;
                linkBBlocks = false;
                break;
            }

            case CEE_THROW:
                AddIns(INTOP_THROW);
                m_pLastNewIns->SetSVar(m_pStackPointer[-1].var);
                m_ip += 1;
                linkBBlocks = false;
                break;

            case CEE_BOX:
            {
                uint32_t token = getU4LittleEndian(m_ip + 1);
                CHECK_STACK(1);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(token, CORINFO_TOKENKIND_Box, &resolvedToken);

                EmitCanAccessCallout(&resolvedToken);

                if (m_compHnd->isValueClass(resolvedToken.hClass))
                {
                    CorInfoType asCorInfoType = m_compHnd->asCorInfoType(m_compHnd->getTypeForBox(resolvedToken.hClass));
                    if (asCorInfoType == CORINFO_TYPE_FLOAT && m_pStackPointer[-1].GetStackType() == StackTypeR8)
                    {
                        EmitConv(m_pStackPointer - 1, StackTypeR4, INTOP_CONV_R4_R8);
                    }
                    else if (asCorInfoType == CORINFO_TYPE_DOUBLE && m_pStackPointer[-1].GetStackType() == StackTypeR4)
                    {
                        EmitConv(m_pStackPointer - 1, StackTypeR8, INTOP_CONV_R8_R4);
                    }
#ifdef TARGET_64BIT
                    // nint and int32 can be used interchangeably. Add implicit conversions.
                    else if (asCorInfoType == CORINFO_TYPE_NATIVEINT && m_pStackPointer[-1].GetStackType() == StackTypeI4)
                    {
                        EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_I4);
                    }
                    else if (asCorInfoType == CORINFO_TYPE_NATIVEUINT && m_pStackPointer[-1].GetStackType() == StackTypeI4)
                    {
                        EmitConv(m_pStackPointer - 1, StackTypeI8, INTOP_CONV_I8_U4);
                    }
#endif // TARGET_64BIT
                    CORINFO_GENERICHANDLE_RESULT embedInfo;
                    m_compHnd->embedGenericHandle(&resolvedToken, false, m_methodInfo->ftn, &embedInfo);
                    m_pStackPointer -= 1;
                    EmitBox(m_pStackPointer, embedInfo, false);
                    m_pStackPointer++;
                }
                m_ip += 5;
                break;
            }

            case CEE_UNBOX:
            case CEE_UNBOX_ANY:
            {
                uint32_t token = getU4LittleEndian(m_ip + 1);
                CHECK_STACK(1);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(token, CORINFO_TOKENKIND_Class, &resolvedToken);

                EmitCanAccessCallout(&resolvedToken);

                CORINFO_GENERICHANDLE_RESULT embedInfo;
                m_compHnd->embedGenericHandle(&resolvedToken, false, m_methodInfo->ftn, &embedInfo);
                DeclarePointerIsClass((CORINFO_CLASS_HANDLE)embedInfo.compileTimeHandle);

                m_pStackPointer--;
                if (*m_ip == CEE_UNBOX)
                {
                    if (!m_compHnd->isValueClass(resolvedToken.hClass))
                    {
                        NO_WAY("Unbox of a reference type is not valid");
                    }

                    CorInfoHelpFunc helpFunc = m_compHnd->getUnBoxHelper((CORINFO_CLASS_HANDLE)embedInfo.compileTimeHandle);
                    if (helpFunc == CORINFO_HELP_UNBOX)
                    {
                        EmitPushHelperCall_2(helpFunc, embedInfo, m_pStackPointer[0].var, StackTypeByRef, (CORINFO_CLASS_HANDLE)embedInfo.compileTimeHandle);
                    }
                    else
                    {
                        // NOTE: what we do here doesn't comply with the ECMA spec, see
                        // https://github.com/dotnet/runtime/issues/86203#issuecomment-1546709542

                        // Unbox nullable helper returns a struct type.
                        // We need to spill it to a temp so than can take the address of it.

                        EmitPushUnboxAnyNullable(embedInfo, m_pStackPointer[0].var, g_stackTypeFromInterpType[GetInterpType(m_compHnd->asCorInfoType(resolvedToken.hClass))], resolvedToken.hClass);
                        m_pStackPointer--;
                        EmitLdLocA(m_pStackPointer[0].var);
                    }
                }
                else
                {
                    if (!m_compHnd->isValueClass(resolvedToken.hClass))
                    {
                        // Unbox.any of a reference type is just a cast
                        CorInfoHelpFunc castingHelper = m_compHnd->getCastingHelper(&resolvedToken, true /* throwing */);

                        CORINFO_GENERICHANDLE_RESULT embedInfo;
                        InterpEmbedGenericResult result;
                        m_compHnd->embedGenericHandle(&resolvedToken, false, m_methodInfo->ftn, &embedInfo);

                        EmitPushHelperCall_2(castingHelper, embedInfo, m_pStackPointer[0].var, g_stackTypeFromInterpType[InterpTypeO], NULL);
                    }
                    else
                    {
                        CorInfoHelpFunc helpFunc = m_compHnd->getUnBoxHelper((CORINFO_CLASS_HANDLE)embedInfo.compileTimeHandle);

                        if (helpFunc == CORINFO_HELP_UNBOX)
                        {
                            EmitPushUnboxAny(embedInfo, m_pStackPointer[0].var, g_stackTypeFromInterpType[GetInterpType(m_compHnd->asCorInfoType(resolvedToken.hClass))], resolvedToken.hClass);
                            switch (GetInterpType(m_compHnd->asCorInfoType(resolvedToken.hClass)))
                            {
                                case InterpTypeI1:
                                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I1_I4);
                                    break;
                                case InterpTypeU1:
                                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U1_I4);
                                    break;
                                case InterpTypeI2:
                                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_I2_I4);
                                    break;
                                case InterpTypeU2:
                                    EmitConv(m_pStackPointer - 1, StackTypeI4, INTOP_CONV_U2_I4);
                                    break;
                                default:
                                    // No conversion needed
                                    break;
                            }
                        }
                        else
                        {
                            EmitPushUnboxAnyNullable(embedInfo, m_pStackPointer[0].var, g_stackTypeFromInterpType[GetInterpType(m_compHnd->asCorInfoType(resolvedToken.hClass))], resolvedToken.hClass);
                        }
                    }
                }
                m_ip += 5;
                break;
            }
            case CEE_NEWARR:
            {
                CHECK_STACK(1);

                uint32_t token = getU4LittleEndian(m_ip + 1);

                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(token, CORINFO_TOKENKIND_Newarr, &resolvedToken);

                EmitCanAccessCallout(&resolvedToken);

                CORINFO_CLASS_HANDLE arrayClsHnd = resolvedToken.hClass;
                CorInfoHelpFunc helpFunc = m_compHnd->getNewArrHelper(arrayClsHnd);
                DeclarePointerIsClass(arrayClsHnd);

                m_pStackPointer--;
                int newArrLenVar = m_pStackPointer[0].var;
                PushInterpType(InterpTypeO, NULL);

                if (m_compHnd->getClassAttribs(arrayClsHnd) & CORINFO_FLG_SHAREDINST)
                {
                    CORINFO_GENERICHANDLE_RESULT embedInfo;
                    m_compHnd->embedGenericHandle(&resolvedToken, false, m_methodInfo->ftn, &embedInfo);

                    GenericHandleData handleData = GenericHandleToGenericHandleData(embedInfo);
                    assert(handleData.argType == HelperArgType::GenericResolution);


                    AddIns(INTOP_NEWARR_GENERIC);
                    m_pLastNewIns->data[0] = GetDataForHelperFtn(helpFunc);
                    m_pLastNewIns->data[1] = handleData.dataItemIndex;

                    m_pLastNewIns->SetSVars2(handleData.genericVar, newArrLenVar);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                }
                else
                {
                    AddIns(INTOP_NEWARR);
                    m_pLastNewIns->data[0] = GetDataItemIndex(arrayClsHnd);
                    m_pLastNewIns->data[1] = GetDataForHelperFtn(helpFunc);

                    m_pLastNewIns->SetSVar(newArrLenVar);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                }

                m_ip += 5;
                break;
            }
            case CEE_LDLEN:
            {
                CHECK_STACK(1);
                EmitLdind(InterpTypeI4, NULL, OFFSETOF__CORINFO_Array__length);
                m_ip++;
                break;
            }
            case CEE_LDELEM_I1:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_I1, InterpTypeI4);
                m_ip++;
                break;
            }
            case CEE_LDELEM_U1:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_U1, InterpTypeI4);
                m_ip++;
                break;
            }
            case CEE_LDELEM_I2:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_I2, InterpTypeI4);
                m_ip++;
                break;
            }
            case CEE_LDELEM_U2:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_U2, InterpTypeI4);
                m_ip++;
                break;
            }
            case CEE_LDELEM_I4:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_I4, InterpTypeI4);
                m_ip++;
                break;
            }
            case CEE_LDELEM_U4:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_I4, InterpTypeI4);
                m_ip++;
                break;
            }
            case CEE_LDELEM_I8:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_I8, InterpTypeI8);
                m_ip++;
                break;
            }
            case CEE_LDELEM_I:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_I, InterpTypeI);
                m_ip++;
                break;
            }
            case CEE_LDELEM_R4:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_R4, InterpTypeR4);
                m_ip++;
                break;
            }
            case CEE_LDELEM_R8:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_R8, InterpTypeR8);
                m_ip++;
                break;
            }
            case CEE_LDELEM_REF:
            {
                CHECK_STACK(2);
                EmitLdelem(INTOP_LDELEM_REF, InterpTypeO);
                m_ip++;
                break;
            }
            case CEE_LDELEM:
            {
                CHECK_STACK(2);

                uint32_t token = getU4LittleEndian(m_ip + 1);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(token, CORINFO_TOKENKIND_Class, &resolvedToken);

                CORINFO_CLASS_HANDLE elemClsHnd = resolvedToken.hClass;
                CorInfoType elemCorType = m_compHnd->asCorInfoType(elemClsHnd);
                InterpType elemInterpType = GetInterpType(elemCorType);

                switch (elemInterpType)
                {
                    case InterpTypeI1:
                        EmitLdelem(INTOP_LDELEM_I1, InterpTypeI4);
                        break;
                    case InterpTypeU1:
                        EmitLdelem(INTOP_LDELEM_U1, InterpTypeI4);
                        break;
                    case InterpTypeI2:
                        EmitLdelem(INTOP_LDELEM_I2, InterpTypeI4);
                        break;
                    case InterpTypeU2:
                        EmitLdelem(INTOP_LDELEM_U2, InterpTypeI4);
                        break;
                    case InterpTypeI4:
                        EmitLdelem(INTOP_LDELEM_I4, InterpTypeI4);
                        break;
                    case InterpTypeI8:
                        EmitLdelem(INTOP_LDELEM_I8, InterpTypeI8);
                        break;
                    case InterpTypeR4:
                        EmitLdelem(INTOP_LDELEM_R4, InterpTypeR4);
                        break;
                    case InterpTypeR8:
                        EmitLdelem(INTOP_LDELEM_R8, InterpTypeR8);
                        break;
                    case InterpTypeO:
                        EmitLdelem(INTOP_LDELEM_REF, InterpTypeO);
                        break;
                    case InterpTypeVT:
                    {
                        int size = m_compHnd->getClassSize(elemClsHnd);
                        m_pStackPointer -= 2;
                        AddIns(INTOP_LDELEM_VT);
                        m_pLastNewIns->SetSVars2(m_pStackPointer[0].var, m_pStackPointer[1].var);
                        PushTypeVT(elemClsHnd, size);
                        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                        m_pLastNewIns->data[0] = size;
                        break;
                    }
                    default:
                        BADCODE("Unsupported element type for LDELEM");
                }

                m_ip += 5;
                break;
            }
            case CEE_LDELEMA:
            {
                // TODO: Support multi-dimensional arrays
                CHECK_STACK(2);

                uint32_t token = getU4LittleEndian(m_ip + 1);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(token, CORINFO_TOKENKIND_Class, &resolvedToken);

                CORINFO_CLASS_HANDLE elemClsHnd = resolvedToken.hClass;
                CorInfoType elemCorType = m_compHnd->asCorInfoType(elemClsHnd);

                m_pStackPointer -= 2;

                // handle nint index
                if (m_pStackPointer[1].GetStackType() == StackTypeI8)
                {
                    EmitNintIndexCheck(m_pStackPointer, m_pStackPointer + 1);
                }

                if ((elemCorType == CORINFO_TYPE_CLASS) && !readonly)
                {
                    CORINFO_GENERICHANDLE_RESULT embedInfo;
                    m_compHnd->embedGenericHandle(&resolvedToken, false, m_methodInfo->ftn, &embedInfo);
                    DeclarePointerIsClass((CORINFO_CLASS_HANDLE)embedInfo.compileTimeHandle);

                    if (embedInfo.lookup.lookupKind.needsRuntimeLookup)
                    {
                        GenericHandleData handleData = GenericHandleToGenericHandleData(embedInfo);

                        AddIns(INTOP_LDELEMA_REF_GENERIC);
                        m_pLastNewIns->SetSVars3(m_pStackPointer[0].var, m_pStackPointer[1].var, handleData.genericVar);
                        PushInterpType(InterpTypeByRef, elemClsHnd);
                        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                        m_pLastNewIns->data[0] = handleData.dataItemIndex;
                    }
                    else
                    {
                        AddIns(INTOP_LDELEMA_REF);
                        m_pLastNewIns->SetSVars2(m_pStackPointer[0].var, m_pStackPointer[1].var);
                        PushInterpType(InterpTypeByRef, elemClsHnd);
                        m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                        m_pLastNewIns->data[0] = GetDataItemIndex(elemClsHnd);
                    }
                }
                else
                {
                    readonly = false; // If readonly was set, it is no longer needed as its been handled.
                    AddIns(INTOP_LDELEMA);
                    m_pLastNewIns->SetSVars2(m_pStackPointer[0].var, m_pStackPointer[1].var);
                    PushInterpType(InterpTypeByRef, elemClsHnd);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                    m_pLastNewIns->data[0] = m_compHnd->getClassSize(elemClsHnd);
                }

                m_ip += 5;
                break;
            }
            case CEE_STELEM_I:
            {
                CHECK_STACK(3);
                EmitStelem(InterpTypeI);
                m_ip++;
                break;
            }
            case CEE_STELEM_I1:
            {
                CHECK_STACK(3);
                EmitStelem(InterpTypeI1);
                m_ip++;
                break;
            }
            case CEE_STELEM_I2:
            {
                CHECK_STACK(3);
                EmitStelem(InterpTypeI2);
                m_ip++;
                break;
            }
            case CEE_STELEM_I4:
            {
                CHECK_STACK(3);
                EmitStelem(InterpTypeI4);
                m_ip++;
                break;
            }
            case CEE_STELEM_I8:
            {
                CHECK_STACK(3);
                EmitStelem(InterpTypeI8);
                m_ip++;
                break;
            }
            case CEE_STELEM_R4:
            {
                CHECK_STACK(3);
                EmitStelem(InterpTypeR4);
                m_ip++;
                break;
            }
            case CEE_STELEM_R8:
            {
                CHECK_STACK(3);
                EmitStelem(InterpTypeR8);
                m_ip++;
                break;
            }
            case CEE_STELEM_REF:
            {
                CHECK_STACK(3);
                EmitStelem(InterpTypeO);
                m_ip++;
                break;
            }
            case CEE_STELEM:
            {
                CHECK_STACK(3);

                uint32_t token = getU4LittleEndian(m_ip + 1);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(token, CORINFO_TOKENKIND_Class, &resolvedToken);

                CORINFO_CLASS_HANDLE elemClsHnd = resolvedToken.hClass;
                CorInfoType elemCorType = m_compHnd->asCorInfoType(elemClsHnd);
                InterpType elemInterpType = GetInterpType(elemCorType);

                switch (elemInterpType)
                {
                    case InterpTypeI1:
                        EmitStelem(InterpTypeI1);
                        break;
                    case InterpTypeU1:
                        EmitStelem(InterpTypeU1);
                        break;
                    case InterpTypeU2:
                        EmitStelem(InterpTypeU2);
                        break;
                    case InterpTypeI2:
                        EmitStelem(InterpTypeI2);
                        break;
                    case InterpTypeI4:
                        EmitStelem(InterpTypeI4);
                        break;
                    case InterpTypeI8:
                        EmitStelem(InterpTypeI8);
                        break;
                    case InterpTypeR4:
                        EmitStelem(InterpTypeR4);
                        break;
                    case InterpTypeR8:
                        EmitStelem(InterpTypeR8);
                        break;
                    case InterpTypeO:
                        EmitStelem(InterpTypeO);
                        break;
                    case InterpTypeVT:
                    {
                        int size = m_compHnd->getClassSize(elemClsHnd);
                        bool hasRefs = GetInterpreterStackMap(elemClsHnd)->m_slotCount > 0;
                        m_pStackPointer -= 3;
                        if (hasRefs)
                        {
                            AddIns(INTOP_STELEM_VT);
                            m_pLastNewIns->SetSVars3(m_pStackPointer[0].var, m_pStackPointer[1].var, m_pStackPointer[2].var);
                            m_pLastNewIns->data[0] = size;
                            m_pLastNewIns->data[1] = GetDataItemIndex(elemClsHnd);
                        }
                        else
                        {
                            AddIns(INTOP_STELEM_VT_NOREF);
                            m_pLastNewIns->SetSVars3(m_pStackPointer[0].var, m_pStackPointer[1].var, m_pStackPointer[2].var);
                            m_pLastNewIns->data[0] = size;
                        }
                        break;
                    }
                    default:
                        BADCODE("Unsupported element type for STELEM");
                }

                m_ip += 5;
                break;
            }
            case CEE_LDTOKEN:
            {
                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(getU4LittleEndian(m_ip + 1), CORINFO_TOKENKIND_Ldtoken, &resolvedToken);

                CORINFO_GENERICHANDLE_RESULT embedInfo;
                m_compHnd->embedGenericHandle(&resolvedToken, false, m_methodInfo->ftn, &embedInfo);

                // see jit/importer.cpp CEE_LDTOKEN
                CORINFO_CLASS_HANDLE clsHnd = m_compHnd->getTokenTypeAsHandle(&resolvedToken);
                CorInfoHelpFunc       helper = CORINFO_HELP_UNDEF;
                if (resolvedToken.hField)
                {
                    helper = CORINFO_HELP_FIELDDESC_TO_STUBRUNTIMEFIELD;
                }
                else if (resolvedToken.hMethod)
                {
                    DeclarePointerIsMethod(resolvedToken.hMethod);
                    helper = CORINFO_HELP_METHODDESC_TO_STUBRUNTIMEMETHOD;
                }
                else if (resolvedToken.hClass)
                {
                    DeclarePointerIsClass(resolvedToken.hClass);
                    int32_t typeVar = EmitGenericHandleAsVar(embedInfo);
                    PushInterpType(InterpTypeVT, clsHnd);
                    AddIns(INTOP_GET_RUNTIME_TYPE_FROM_HANDLE);
                    m_pLastNewIns->SetSVar(typeVar);
                    m_pLastNewIns->SetDVar(m_pStackPointer[-1].var);
                }
                else
                {
                    helper = CORINFO_HELP_FAIL_FAST;
                    assert(!"Token not resolved or resolved to unexpected type");
                }

                if (helper != CORINFO_HELP_UNDEF)
                {
                    EmitPushHelperCall(helper, embedInfo, StackTypeVT, clsHnd);
                }

                m_ip += 5;
                break;
            }

            case CEE_ISINST:
            case CEE_CASTCLASS:
            {
                CHECK_STACK(1);
                CORINFO_RESOLVED_TOKEN resolvedToken;
                ResolveToken(getU4LittleEndian(m_ip + 1), CORINFO_TOKENKIND_Casting, &resolvedToken);

                EmitCanAccessCallout(&resolvedToken);

                CorInfoHelpFunc castingHelper = m_compHnd->getCastingHelper(&resolvedToken, *m_ip == CEE_CASTCLASS /* throwing */);

                CORINFO_GENERICHANDLE_RESULT embedInfo;
                InterpEmbedGenericResult result;
                m_compHnd->embedGenericHandle(&resolvedToken, false, m_methodInfo->ftn, &embedInfo);
                m_pStackPointer--;
                DeclarePointerIsClass((CORINFO_CLASS_HANDLE)embedInfo.compileTimeHandle);
                EmitPushHelperCall_2(castingHelper, embedInfo, m_pStackPointer[0].var, g_stackTypeFromInterpType[InterpTypeO], NULL);
                m_ip += 5;
                break;
            }

            default:
            {
                AssertOpCodeNotImplemented(m_ip, m_ip - m_pILCode);
                break;
            }
        }
    }

    if (m_pCBB->emitState == BBStateEmitting)
        m_pCBB->emitState = BBStateEmitted;

    // If no bblocks were emitted during the last iteration, there is no point to try again
    // Some bblocks are just unreachable in the code.
    if (needsRetryEmit && emittedBBlocks)
    {
        m_ip = m_pILCode;
        m_pCBB = m_pEntryBB;

        linkBBlocks = false;
        needsRetryEmit = false;
        INTERP_DUMP("retry emit\n");
        goto retry_emit;
    }


    if (m_shadowCopyOfThisPointerActuallyNeeded)
    {
        InterpInst *pFirstIns = FirstRealIns(m_pEntryBB);
        InterpInst *pMovInst = InsertIns(pFirstIns, INTOP_MOV_P);
        // If this flag is set, then we need to handle the case where an IL instruction may change the
        // value of the this pointer during the execution of the method. We do that by operating on a
        // local copy of the this pointer instead of the original this pointer for most operations.

        // When this mitigation is enabled, the param arg is the actual input this pointer,
        // and the arg 0 is the local copy of the this pointer.
        pMovInst->SetSVar(getParamArgIndex());
        pMovInst->SetDVar(0);
        pMovInst->ilOffset = pFirstIns->ilOffset; // Match the IL offset of the first real instruction
    }
    else if (m_shadowCopyOfThisPointerHasVar)
    {
        m_pVars[0].offset = 0; // Reset the this pointer offset to 0, since we won't actually need the shadow copy of the this pointer
        // This will result in an unused local var slot on the stack, and two "var"s which point to the same location.
    }

    UnlinkUnreachableBBlocks();
}

InterpBasicBlock *InterpCompiler::GenerateCodeForLeaveChainIslands(InterpBasicBlock *pNewBB, InterpBasicBlock *pPrevBB)
{
    InterpBasicBlock *pLeaveChainIslandBB = pNewBB->pLeaveChainIslandBB;

    while (pLeaveChainIslandBB != NULL)
    {
        INTERP_DUMP("Injecting %s island BB%d\n", pLeaveChainIslandBB->isFinallyCallIsland ? "finally call" : "catch leave", pLeaveChainIslandBB->index);
        if (pLeaveChainIslandBB->emitState != BBStateEmitted)
        {
            // Set the finally call island BB as current so that the instructions are emitted into it
            m_pCBB = pLeaveChainIslandBB;
            m_pStackPointer = m_pStackBase;
            InitBBStackState(m_pCBB);
            if (pLeaveChainIslandBB->isFinallyCallIsland)
            {
                EmitBranchToBB(INTOP_CALL_FINALLY, pNewBB); // The pNewBB is the finally BB
                m_pLastNewIns->ilOffset = -1;
            }

            // A catch leave island is where the execution resumes after its catch, which ends with the
            // INTOP_LEAVE_CATCH to the island. So the branch out of an island is a plain INTOP_BR, unless it goes
            // into the catch leave island of an outer catch that the leave also exits.

            // Try to get the next finally call (for an outer try's finally) / catch leave island block (for an outer catch)
            if (pLeaveChainIslandBB->pLeaveChainIslandBB)
            {
                // Branch to the next finally call island (at an outer try block) / catch leave island (for an outer catch)
                InterpBasicBlock *pNextIslandBB = pLeaveChainIslandBB->pLeaveChainIslandBB;
                EmitBranchToBB(pNextIslandBB->isFinallyCallIsland ? INTOP_BR : INTOP_LEAVE_CATCH, pNextIslandBB);
            }
            else
            {
                // This is the last finally call / catch leave island, so we need to emit a branch to the leave target
                EmitBranchToBB(INTOP_BR, pLeaveChainIslandBB->pLeaveTargetBB);
            }
            m_pLastNewIns->ilOffset = -1;
            m_pCBB->emitState = BBStateEmitted;
            INTERP_DUMP("Chaining BB%d -> BB%d\n", pPrevBB->index, pLeaveChainIslandBB->index);
        }
        assert(pPrevBB->pNextBB == NULL || pPrevBB->pNextBB == pLeaveChainIslandBB);
        pPrevBB->pNextBB = pLeaveChainIslandBB;
        pPrevBB = pLeaveChainIslandBB;
        pLeaveChainIslandBB = pLeaveChainIslandBB->pNextBB;
    }

    return pPrevBB;
}
void InterpCompiler::UnlinkUnreachableBBlocks()
{
    // Unlink unreachable bblocks, prevBB is always an emitted bblock
    InterpBasicBlock *prevBB = m_pEntryBB;
    InterpBasicBlock *nextBB = prevBB->pNextBB;
    while (nextBB != NULL)
    {
        if (nextBB->emitState == BBStateNotEmitted)
        {
            m_ppOffsetToBB[nextBB->ilOffset] = NULL;
            prevBB->pNextBB = nextBB->pNextBB;
            nextBB = prevBB->pNextBB;
        }
        else
        {
            prevBB = nextBB;
            nextBB = nextBB->pNextBB;
        }
    }
}

void InterpreterRetryData::SetOverrideILMergePointStack(int32_t ilOffset, uint32_t stackHeight, StackInfo *pStackInfo)
{
    assert(stackHeight > 0);
    SetNeedsRetry("IL stack type override change at merge point");

    INTERP_DUMP("  Override IL merge point stack at IL offset 0x%X, stack depth %u: ", ilOffset, stackHeight);

    uint32_t key = (uint32_t)ilOffset;
    StackInfo* value = new (getAllocator(IMK_RetryData)) StackInfo[stackHeight];

    for (uint32_t i = 0; i < stackHeight; i++)
    {
        value[i] = pStackInfo[i];
        value[i].var = (int)stackHeight; // Encode the stack depth in the var field
    }

    void* oldValue;
    if (dn_simdhash_u32_ptr_try_get_value(m_ilMergePointStackTypes.GetValue(), key, &oldValue))
    {
        assert(((StackInfo*)oldValue)[0].var == (int)stackHeight);
        uint8_t success = dn_simdhash_u32_ptr_try_replace_value(m_ilMergePointStackTypes.GetValue(), key, value);
        if (!success)
        {
            NOMEM();
        }
    }
    else
    {
        checkAddedNew(dn_simdhash_u32_ptr_try_add(m_ilMergePointStackTypes.GetValue(), key, value));
    }
}

bool InterpreterRetryData::GetOverrideILMergePointStackType(int32_t ilOffset, uint32_t* stackHeight, StackInfo** stack)
{
    if (!m_ilMergePointStackTypes.HasValue())
    {
        return false;
    }

    uint32_t key = (uint32_t)ilOffset;
    void* value;
    if (dn_simdhash_u32_ptr_try_get_value(m_ilMergePointStackTypes.GetValue(), key, &value))
    {
        INTERP_DUMP("  Found override IL merge point stack at IL offset 0x%X, stack depth %u\n", ilOffset, (uint32_t)((StackInfo*)value)[0].var);
        *stack = (StackInfo*)value;
        *stackHeight = (uint32_t)((StackInfo*)value)[0].var;
        return true;
    }
    else
    {
        return false;
    }
}

#ifdef DEBUG
static void DumpClassName(CORINFO_CLASS_HANDLE cls, COMP_HANDLE compHnd)
{
    char className[100];
    compHnd->printClassName(cls, className, 100, nullptr);
    printf("%s", className);
}

void InterpCompiler::PrintClassName(CORINFO_CLASS_HANDLE cls)
{
    DumpClassName(cls, m_compHnd);
}

static void DumpMethodName(CORINFO_METHOD_HANDLE method, COMP_HANDLE compHnd)
{
    CORINFO_CLASS_HANDLE cls = compHnd->getMethodClass(method);

    CORINFO_SIG_INFO sig;
    compHnd->getMethodSig(method, &sig, cls);

    TArray<char, MallocAllocator> methodName = ::PrintMethodName(compHnd, cls, method, &sig,
                            /* includeAssembly */ false,
                            /* includeClass */ true,
                            /* includeClassInstantiation */ true,
                            /* includeMethodInstantiation */ true,
                            /* includeSignature */ true,
                            /* includeReturnType */ false,
                            /* includeThis */ false);

    printf(".%s", methodName.GetUnderlyingArray());
}

void InterpCompiler::PrintMethodName(CORINFO_METHOD_HANDLE method)
{
    DumpMethodName(method, m_compHnd);
}

void InterpCompiler::PrintCode()
{
    for (InterpBasicBlock *pBB = m_pEntryBB; pBB != NULL; pBB = pBB->pNextBB)
        PrintBBCode(pBB);
}

void InterpCompiler::PrintBBCode(InterpBasicBlock *pBB)
{
    printf("BB%d:\n", pBB->index);
    for (InterpInst *ins = pBB->pFirstIns; ins != NULL; ins = ins->pNext)
    {
        PrintIns(ins);
        printf("\n");
    }
}

void InterpCompiler::PrintIns(InterpInst *ins)
{
    int32_t opcode = ins->opcode;
    if (ins->ilOffset == -1)
        printf("IL_----: %-14s", InterpOpName(opcode));
    else
        printf("IL_%04x: %-14s", ins->ilOffset, InterpOpName(opcode));

    if (g_interpOpDVars[opcode] > 0)
        printf(" [%d <-", ins->dVar);
    else
        printf(" [nil <-");

    if (g_interpOpSVars[opcode] > 0)
    {
        for (int i = 0; i < g_interpOpSVars[opcode]; i++)
        {
            if (ins->sVars[i] == CALL_ARGS_SVAR)
            {
                printf(" c:");
                if (ins->info.pCallInfo && ins->info.pCallInfo->pCallArgs)
                {
                    int *callArgs = ins->info.pCallInfo->pCallArgs;
                    while (*callArgs != CALL_ARGS_TERMINATOR)
                    {
                        printf(" %d", *callArgs);
                        callArgs++;
                    }
                }
                if (i + 1 < g_interpOpSVars[opcode])
                {
                    printf(":");
                }
            }
            else
            {
                printf(" %d", ins->sVars[i]);
            }
        }
        printf("],");
    }
    else
    {
        printf(" nil],");
    }

    // LDLOCA has special semantics, it has data in sVars[0], but it doesn't have any sVars
    if (opcode == INTOP_LDLOCA)
        printf(" %d", ins->sVars[0]);
    else
        PrintInsData(ins, ins->ilOffset, &ins->data[0], ins->opcode);
}

static const char* s_jitHelperNames[CORINFO_HELP_COUNT] = {
#define JITHELPER(code, pfnHelper, binderId)        #code,
#define DYNAMICJITHELPER(code, pfnHelper, binderId) #code,
#include "jithelpers.h"
#include "compiler.h"
};

const char* CorInfoHelperToName(CorInfoHelpFunc helper)
{
    if (helper < 0 || helper >= CORINFO_HELP_COUNT)
        return "UnknownHelper";

    return s_jitHelperNames[helper];
}

void PrintInterpGenericLookup(InterpGenericLookup* lookup)
{
    const char *lookupType;
    if (lookup->lookupType == InterpGenericLookupType::Class)
        lookupType = "Class";
    else if (lookup->lookupType == InterpGenericLookupType::Method)
        lookupType = "Method";
    else if (lookup->lookupType == InterpGenericLookupType::This)
        lookupType = "This";
    else
        lookupType = "Unknown";

    printf("%s,%p[", lookupType, lookup->signature);
    if (lookup->indirections == 0)
    {
        printf("UseContextMethodTableOrMethodDescDirectly");
    }
    else if (lookup->indirections == InterpGenericLookup_UseHelper)
    {
        printf("UseHelper");
    }
    else
    {
        for (int i = 0; i < lookup->indirections; i++)
        {
            if (i > 0)
                printf(",");

            printf("%d", (int)lookup->offsets[i]);
        }
    }
    printf("]");
    if (lookup->sizeOffset != CORINFO_NO_SIZE_CHECK)
    {
        printf(" sizeOffset=%d", (int)lookup->sizeOffset);
    }
}

static void DumpNameInPointerMap(void* ptr, dn_simdhash_ptr_ptr_t* pPointerMap, COMP_HANDLE compHnd)
{
    const char *name;
    if (dn_simdhash_ptr_ptr_try_get_value(pPointerMap, ptr, (void**)&name))
    {
        if (name == PointerIsMethodHandle)
        {
            if (compHnd)
            {
                printf("(");
                DumpMethodName((CORINFO_METHOD_HANDLE)((size_t)ptr), compHnd);
                printf(")");
            }
        }
        else if (name == PointerIsClassHandle)
        {
            if (compHnd)
            {
                printf("(");
                DumpClassName((CORINFO_CLASS_HANDLE)((size_t)ptr), compHnd);
                printf(")");
            }
        }
        else if (name == PointerIsStringLiteral)
        {
            printf("(\"");
            CORINFO_String* stringPtr = (CORINFO_String*)ptr;
            unsigned i = 0;
            for (; i < stringPtr->stringLen && i < 50; i++)
            {
                char16_t c16 = stringPtr->chars[i];
                if (c16 > 0x7F)
                {
                    printf("?");
                    continue;
                }
                char c = (char)c16;
                if (c == '\n')
                    printf("\\n");
                else if (c == '\r')
                    printf("\\r");
                else if (c == '\t')
                    printf("\\t");
                else if (c == '\"')
                    printf("\\\"");
                else if (c == '\\')
                    printf("\\\\");
                else if (isprint((unsigned char)c))
                    printf("%c", c);
                else
                    printf("\\x%02x", (unsigned char)c);
            }
            printf("\"");
            if (i < stringPtr->stringLen)
            {
                printf("...");
            }
            printf(")");
        }
        else
        {
            printf("(%s)", name);
        }
    }
}

static void DumpPointer(void* pointer,
    dn_simdhash_ptr_ptr_t* pPointerMap = nullptr, COMP_HANDLE compHnd = nullptr)
{
    printf("%p ", pointer);
    if (pPointerMap != nullptr)
    {
        DumpNameInPointerMap(pointer, pPointerMap, compHnd);
    }
}

static void DumpHelperFtn(int32_t _data, void** pDataItems,
    dn_simdhash_ptr_ptr_t* pPointerMap = nullptr, COMP_HANDLE compHnd = nullptr)
{
    InterpHelperData data{};
    memcpy(&data, &_data, sizeof(_data));

    void *helperAddr = pDataItems[data.addressDataItemIndex];
    DumpPointer(helperAddr, pPointerMap, compHnd);

    switch (data.accessType) {
        case IAT_PVALUE:
            printf("(indirect) ");
            break;
        case IAT_PPVALUE:
            printf("(double-indirect) ");
            break;
        case IAT_VALUE:
            printf("(direct) ");
            break;
        default:
            printf("(corrupted) ");
            break;
    }
}

void PrintLocalIntervals(InterpIntervalMapEntry* pIntervals)
{
    printf("[");
    while(pIntervals->countBytes != 0)
    {
        printf("{%d, %d},", pIntervals->startOffset, pIntervals->startOffset + pIntervals->countBytes - 1);
        pIntervals++;
    }
    printf("]");
}

static void DumpInterpAsyncSuspendData(InterpAsyncSuspendData* pSuspendInfo)
{
    printf(" AsyncSuspendData[");
    printf("continuationTypeHnd=%p", pSuspendInfo->continuationTypeHnd);
    printf(", flags=%d", pSuspendInfo->flags);
    printf(", liveLocalsIntervals=");
    PrintLocalIntervals(pSuspendInfo->liveLocalsIntervals);
    printf(", zeroedLocalsIntervals=");
    PrintLocalIntervals(pSuspendInfo->zeroedLocalsIntervals);
    printf(", keepAliveOffset=%d", pSuspendInfo->keepAliveOffset);
    printf("]");
}

static void DumpInsData(InterpInst *ins, int32_t insOffset, const int32_t *pData, int32_t opcode, void** pDataItems,
    dn_simdhash_ptr_ptr_t* pPointerMap = nullptr, COMP_HANDLE compHnd = nullptr)
{
    switch (g_interpOpArgType[opcode]) {
        case InterpOpNoArgs:
            break;
        case InterpOpInt:
            printf(" %d", *pData);
            break;
        case InterpOpLongInt:
        {
            int64_t i64 = (int64_t)pData[0] + ((int64_t)pData[1] << 32);
            printf(" %" PRId64, i64);
            break;
        }
        case InterpOpFloat:
        {
            printf(" %g", *(float*)pData);
            break;
        }
        case InterpOpDouble:
        {
            int64_t i64 = (int64_t)pData[0] + ((int64_t)pData[1] << 32);
            printf(" %g", *(double*)&i64);
            break;
        }
        case InterpOpTwoInts:
            printf(" %d,%d", *pData, *(pData + 1));
            break;
        case InterpOpThreeInts:
            printf(" %d,%d,%d", *pData, *(pData + 1), *(pData + 2));
            break;
        case InterpOpBranch:
            if (ins)
                printf(" BB%d", ins->info.pTargetBB->index);
            else
                printf(" IR_%04x", insOffset + *pData);
            break;
        case InterpOpLdPtr:
            {
                DumpPointer(pDataItems[pData[0]], pPointerMap, compHnd);
                break;
            }
        case InterpOpGenericHelperFtn:
            {
                DumpHelperFtn(pData[0], pDataItems, pPointerMap, compHnd);
                InterpGenericLookup *pGenericLookup = (InterpGenericLookup*)&pDataItems[pData[1]];
                PrintInterpGenericLookup(pGenericLookup);
                break;
            }
        case InterpOpGenericLookup:
            {
                InterpGenericLookup *pGenericLookup = (InterpGenericLookup*)&pDataItems[pData[0]];
                PrintInterpGenericLookup(pGenericLookup);
            }
            break;
        case InterpOpSwitch:
        {
            int32_t n = *pData;
            printf(" (");
            for (int i = 0; i < n; i++)
            {
                if (i > 0)
                    printf(", ");

                if (ins)
                    printf("BB%d", ins->info.ppTargetBBTable[i]->index);
                else
                    printf("IR_%04x", insOffset + 3 + i + *(pData + 1 + i));
            }
            printf(")");
            break;
        }
        case InterpOpMethodHandle:
        {
            CORINFO_METHOD_HANDLE mh = (CORINFO_METHOD_HANDLE)((size_t)pDataItems[*pData]);
            printf(" ");
            if (compHnd)
                DumpMethodName(mh, compHnd);
            else
                DumpPointer(pDataItems[*pData]);
            break;
        }
        case InterpOpClassHandle:
        {
            CORINFO_CLASS_HANDLE ch = (CORINFO_CLASS_HANDLE)((size_t)pDataItems[*pData]);
            printf(" ");
            if (compHnd)
                DumpClassName(ch, compHnd);
            else
                DumpPointer(pDataItems[*pData]);
            break;
        }
        case InterpOpHelperFtnNoArgs:
        {
            DumpHelperFtn(pData[0], pDataItems, pPointerMap, compHnd);
            break;
        }
        case InterpOpHelperFtn:
        {
            DumpHelperFtn(pData[0], pDataItems, pPointerMap, compHnd);
            if (GetDataLen(opcode) > 1) {
                printf(", ");
                DumpPointer(pDataItems[pData[1]], pPointerMap, compHnd);
            }
            break;
        }
        case InterpOpPointerHelperFtn:
        {
            DumpPointer(pDataItems[pData[0]], pPointerMap, compHnd);
            printf(", ");
            DumpHelperFtn(pData[1], pDataItems, pPointerMap, compHnd);
            break;
        }
        case InterpOpPointerInt:
        {
            DumpPointer(pDataItems[pData[0]], pPointerMap, compHnd);
            printf(", %d", pData[1]);
            break;
        }
        case InterpOpGenericLookupInt:
        {
            InterpGenericLookup *pGenericLookup = (InterpGenericLookup*)&pDataItems[pData[0]];
            PrintInterpGenericLookup(pGenericLookup);
            printf(", %d", pData[1]);
            break;
        }
        case InterpOpHandleContinuation:
        {
            DumpInterpAsyncSuspendData((InterpAsyncSuspendData*)pDataItems[pData[0]]);
            printf(", ");
            DumpHelperFtn(pData[1], pDataItems, pPointerMap, compHnd);
            break;
        }
        case InterpOpHandleContinuationPt2:
        {
            DumpInterpAsyncSuspendData((InterpAsyncSuspendData*)pDataItems[pData[0]]);
            break;
        }
        default:
            assert(0);
            break;
    }
}

void InterpCompiler::PrintInsData(InterpInst *ins, int32_t insOffset, const int32_t *pData, int32_t opcode)
{
    DumpInsData(ins, insOffset, pData, opcode, m_dataItems.GetUnderlyingArray(),
                m_pointerToNameMap.GetValue(), m_compHnd);
}

static void DumpCompiledIns(const int32_t *ip, const int32_t *start, void** pDataItems,
    dn_simdhash_ptr_ptr_t* pPointerMap = nullptr, COMP_HANDLE compHnd = nullptr)
{
    int32_t opcode = *ip;
    int32_t insOffset = (int32_t)(ip - start);

    printf("%04x: IR_%04x: %-14s", (int32_t)ConvertOffset(insOffset), insOffset, InterpOpName(opcode));
    ip++;

    if (g_interpOpDVars[opcode] > 0)
        printf(" [%d <-", *ip++);
    else
        printf(" [nil <-");

    if (g_interpOpSVars[opcode] > 0)
    {
        for (int i = 0; i < g_interpOpSVars[opcode]; i++)
            printf(" %d", *ip++);
        printf("],");
    }
    else
    {
        printf(" nil],");
    }

    DumpInsData(NULL, insOffset, ip, opcode, pDataItems, pPointerMap, compHnd);
    printf("\n");
}

static void DumpCompiledCode(const int32_t *code, int32_t codeSizeInSlots, void** pDataItems,
    dn_simdhash_ptr_ptr_t* pPointerMap = nullptr, COMP_HANDLE compHnd = nullptr)
{
    const int32_t *ip = code;
    const int32_t *end = code + codeSizeInSlots;

    while (ip < end)
    {
        DumpCompiledIns(ip, code, pDataItems, pPointerMap, compHnd);
        ip = InterpNextOp(ip);
    }

    printf("End of method: %04x: IR_%04x\n", (int32_t)ConvertOffset((int32_t)(ip - code)), (int32_t)(ip - code));
}

void InterpCompiler::PrintCompiledCode()
{
    DumpCompiledCode(m_pMethodCode, m_methodCodeSize, m_dataItems.GetUnderlyingArray(),
                     m_pointerToNameMap.GetValue(), m_compHnd);
}

extern "C" void InterpDumpIR(const InterpByteCodeStart *startIp)
{
    InterpMethod *pMethod = startIp->Method;
    const int32_t *code = startIp->GetByteCodes();

    printf("Dumping interpreter IR at %p (method %p)\n", startIp, pMethod->methodHnd);
    DumpCompiledCode(code, pMethod->codeSize, pMethod->pDataItems);
}
#endif

extern "C" void assertAbort(const char* why, const char* file, unsigned line)
{
    if (t_InterpJitInfoTls) {
        if (!t_InterpJitInfoTls->doAssert(file, line, why))
            return;
    }

#ifdef _MSC_VER
    __debugbreak();
#else // _MSC_VER
#ifdef TARGET_APPLE
    __builtin_debugtrap();
#else // TARGET_APPLE
    __builtin_trap();
#endif // TARGET_APPLE
#endif // _MSC_VER
}
