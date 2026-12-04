// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "jitpch.h"

#if defined(_MSC_VER)
#pragma hdrstop
#endif // defined(_MSC_VER)

// Define the names for JitMemKindTraits
const char* const JitMemKindTraits::Names[] = {
#define CompMemKindMacro(kind) #kind,
#include "compmemkind.h"
};

//------------------------------------------------------------------------
// JitMemKindTraits::allocateHostMemory:
//    Allocates memory from the host (or the OS if `bypassHostAllocator()`
//    returns `true`).
//
// Arguments:
//    size - The number of bytes to allocate.
//    pActualSize - The number of bytes actually allocated.
//
// Return Value:
//    A pointer to the allocated memory.
void* JitMemKindTraits::allocateHostMemory(size_t size, size_t* pActualSize)
{
#if defined(DEBUG)
    if (bypassHostAllocator())
    {
        *pActualSize = size;
        if (size == 0)
        {
            size = 1;
        }
        void* p = malloc(size);
        if (p == nullptr)
        {
            NOMEM();
        }
        return p;
    }
#endif // !defined(DEBUG)

    return g_jitHost->allocateSlab(size, pActualSize);
}

//------------------------------------------------------------------------
// JitMemKindTraits::freeHostMemory:
//    Frees memory allocated by a previous call to `allocateHostMemory`.
//
// Arguments:
//    block - A pointer to the memory to free.
//    size - The size of the block.
void JitMemKindTraits::freeHostMemory(void* block, size_t size)
{
#if defined(DEBUG)
    if (bypassHostAllocator())
    {
        free(block);
        return;
    }
#endif // !defined(DEBUG)

    g_jitHost->freeSlab(block, size);
}

#if MEASURE_MEM_ALLOC
ClrCriticalSection   JitMemStatsInfo::s_statsLock(CrstLeafLock, CRST_DEFAULT);
JitAggregateMemStats JitMemStatsInfo::s_aggStats;
JitMemStats          JitMemStatsInfo::s_maxStats;

void JitMemStatsInfo::finishMemStats(ArenaAllocator* arena)
{
    arena->finishMemStats();

    std::lock_guard<ClrCriticalSection> statsLock(s_statsLock);
    JitMemStats&  stats = arena->getStats();
    s_aggStats.Add(stats);
    if (stats.allocSz > s_maxStats.allocSz)
    {
        s_maxStats = stats;
    }
}

void JitMemStatsInfo::dumpAggregateMemStats(FILE* file)
{
    s_aggStats.Print(file);
}

void JitMemStatsInfo::dumpMaxMemStats(FILE* file)
{
    s_maxStats.Print(file);
}
#endif // MEASURE_MEM_ALLOC
