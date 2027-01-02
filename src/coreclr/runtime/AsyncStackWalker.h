// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Captures RuntimeAsync (V2) async callstacks of suspended threads into reference-free buffers.
// Shared by CoreCLR and NativeAOT. Mirrors AsyncStackWalker.CaptureContext.

#ifndef ASYNC_STACK_WALKER_H
#define ASYNC_STACK_WALKER_H

#include <stdint.h>

enum class AsyncStackWalkerDispatcherKind : uint32_t
{
    StateMachine = 1,
    RuntimeAsync = 2,
};

struct AsyncStackWalkerDispatcher
{
    uint64_t threadId;
    uint64_t dispatcherId;
    AsyncStackWalkerDispatcherKind kind;
    uint32_t continuationIndex;
    uint32_t frameOffset;
    uint32_t frameCount;
};

struct AsyncStackWalkerFrame
{
    uint64_t methodId;
    int64_t state;
};

// Offsets are relative to the start of the AsyncDispatcherInfo struct or to the object's MethodTable pointer.
struct RuntimeAsyncLayout
{
    uint32_t dispatcherSize;
    uint32_t dispatcherNextOffset;
    uint32_t dispatcherNextContinuationOffset;
    uint32_t dispatcherCurrentTaskOffset;
    uint32_t dispatcherContextOffset;
    uint32_t dispatcherCurrentContinuationOffset;
    uint32_t dispatcherContinuationIndexOffset;
    uint32_t continuationIndexMask;
    uint32_t continuationNextOffset;
    uint32_t continuationResumeInfoOffset;
    uint32_t resumeInfoDiagnosticIPOffset;
    uint32_t taskIdOffset;
};

// Called once, before the first capture and before the runtime publishes its initialized flag.
// Readers must first observe that flag.
void PublishRuntimeAsyncLayout(const RuntimeAsyncLayout &layout);

// The memory a thread's dispatchers may live in. Outer dispatchers live in outer frames, so each accepted
// dispatcher shrinks its stack's range past itself. This rejects cycles and backward links in corrupted
// chains without a fixed depth limit, even when a chain alternates between stacks.
struct AsyncStackWalkerStackBounds
{
    // The native stack grows down, so outer dispatchers are at higher addresses.
    uintptr_t nativeLow;
    uintptr_t nativeHigh;
    // The interpreter stack, if any, grows up, so outer dispatchers are at lower addresses.
    uintptr_t interpreterLow;
    uintptr_t interpreterHigh;

    bool Accept(uintptr_t address, uint32_t size)
    {
        if (address % sizeof(void *) != 0)
        {
            return false;
        }

        if (address >= nativeLow && address < nativeHigh && nativeHigh - address >= size)
        {
            nativeLow = address + size;
            return true;
        }

        if (address >= interpreterLow && address < interpreterHigh && interpreterHigh - address >= size)
        {
            interpreterHigh = address;
            return true;
        }

        return false;
    }
};

// Dispatchers are innermost first. A thread whose dispatchers can't be fully read is omitted.
// Counts include entries beyond capacity, which are not written, so they report the capacity needed.
struct AsyncStackWalkerCaptureContext
{
    AsyncStackWalkerDispatcher *dispatchers;
    AsyncStackWalkerFrame *frames;
    uint32_t dispatcherCapacity;
    uint32_t frameCapacity;
    uint64_t timestamp;
    uint32_t dispatcherCount;
    uint32_t frameCount;

    // Matches the byte-sized frame count of AsyncEvents callstacks.
    static constexpr uint32_t MaxFrames = 255;
    bool StartDispatcher(AsyncStackWalkerDispatcher *entry, uint64_t threadId, void *head,
        AsyncStackWalkerStackBounds &bounds, uint32_t dispatcherSize, AsyncStackWalkerDispatcherKind kind, uint32_t taskOffset);

    void AddFrame(AsyncStackWalkerDispatcher *entry, uint64_t methodId, int64_t state)
    {
        if (frameCount < frameCapacity)
        {
            frames[frameCount] = { methodId, state };
        }

        ++frameCount;
        ++entry->frameCount;
    }

    void FinishDispatcher(const AsyncStackWalkerDispatcher *entry)
    {
        if (dispatcherCount < dispatcherCapacity)
        {
            dispatchers[dispatcherCount] = *entry;
        }

        ++dispatcherCount;
    }

    // Drops a partially captured thread, keeping the capture consistent for the remaining threads.
    void RollbackThread(uint32_t threadDispatcherCount, uint32_t threadFrameCount)
    {
        dispatcherCount = threadDispatcherCount;
        frameCount = threadFrameCount;
    }

    bool CaptureRuntimeAsyncCallstack(uint64_t threadId, void *head, AsyncStackWalkerStackBounds &bounds);
    void CaptureRuntimeAsyncCallstacks(uint64_t threadId, void *head, AsyncStackWalkerStackBounds bounds);
};

class Thread;

// Implemented by each runtime. Appends one thread's async callstack without allocating or writing the timestamp,
// so other samplers, such as the CPU sample profiler, can capture threads they already visit while the runtime is suspended.
// Must be called by the thread that suspended the runtime, which must not trigger a GC until the capture is consumed.
// Returns false if the async stack walker isn't initialized.
bool CaptureAsyncCallstack(Thread *thread, AsyncStackWalkerCaptureContext *context);

#endif // ASYNC_STACK_WALKER_H
