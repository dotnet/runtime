// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "common.h"

#include "AsyncStackWalker.h"
#include <string.h>

static RuntimeAsyncLayout s_layout;

void PublishRuntimeAsyncLayout(const RuntimeAsyncLayout &layout)
{
    s_layout = layout;
}

static uintptr_t GetDiagnosticIP(uint8_t *continuation)
{
    uint8_t *resumeInfo = *(uint8_t **)(continuation + s_layout.continuationResumeInfoOffset);
    return resumeInfo != nullptr ? *(uintptr_t *)(resumeInfo + s_layout.resumeInfoDiagnosticIPOffset) : 0;
}

bool AsyncStackWalkerCaptureContext::StartDispatcher(AsyncStackWalkerDispatcher *entry, uint64_t threadId, void *head,
    AsyncStackWalkerStackBounds &bounds, uint32_t dispatcherSize, AsyncStackWalkerDispatcherKind kind, uint32_t taskOffset)
{
    if (!bounds.Accept((uintptr_t)head, dispatcherSize))
    {
        return false;
    }

    // Both dispatchers publish TLS just before initializing their GC-tracked Task.
    if (*(void **)((uint8_t *)head + taskOffset) == nullptr)
    {
        return false;
    }

    memset(entry, 0, sizeof(*entry));
    entry->threadId = threadId;
    entry->kind = kind;
    entry->frameOffset = frameCount;
    return true;
}

bool AsyncStackWalkerCaptureContext::CaptureRuntimeAsyncCallstack(uint64_t threadId, void *head, AsyncStackWalkerStackBounds &bounds)
{
    AsyncStackWalkerDispatcher entry;
    if (!StartDispatcher(&entry, threadId, head, bounds, s_layout.dispatcherSize,
        AsyncStackWalkerDispatcherKind::RuntimeAsync, s_layout.dispatcherCurrentTaskOffset))
    {
        return false;
    }

    uint8_t *dispatcher = (uint8_t *)head;
    uint8_t *task = *(uint8_t **)(dispatcher + s_layout.dispatcherCurrentTaskOffset);
    // Task ids are assigned lazily, so a task that has only run uninstrumented reports 0 until Task.Id is first read.
    entry.dispatcherId = (uint64_t)(int64_t)*(int32_t *)(task + s_layout.taskIdOffset);

    uint8_t *continuation = *(uint8_t **)(dispatcher + s_layout.dispatcherNextContinuationOffset);
    uint8_t *current = nullptr;
    // GC fields are zero-initialized even on the uninstrumented path; other profiler fields are not.
    if (*(void **)(dispatcher + s_layout.dispatcherContextOffset) != nullptr)
    {
        entry.continuationIndex = *(uint32_t *)(dispatcher + s_layout.dispatcherContinuationIndexOffset) & s_layout.continuationIndexMask;
        current = *(uint8_t **)(dispatcher + s_layout.dispatcherCurrentContinuationOffset);
    }

    // The running continuation may already have cleared its Next (pooled ValueTask continuations do),
    // so its callers come from the dispatcher's saved NextContinuation.
    if (current != nullptr)
    {
        AddFrame(&entry, GetDiagnosticIP(current), 0);
    }

    // Deeper callstacks are truncated, matching the instrumented callstack events.
    while (continuation != nullptr && entry.frameCount < MaxFrames)
    {
        AddFrame(&entry, GetDiagnosticIP(continuation), 0);
        continuation = *(uint8_t **)(continuation + s_layout.continuationNextOffset);
    }

    FinishDispatcher(&entry);
    return true;
}

void AsyncStackWalkerCaptureContext::CaptureRuntimeAsyncCallstacks(uint64_t threadId, void *head, AsyncStackWalkerStackBounds bounds)
{
    uint32_t threadDispatcherCount = dispatcherCount;
    uint32_t threadFrameCount = frameCount;

    while (head != nullptr)
    {
        if (!CaptureRuntimeAsyncCallstack(threadId, head, bounds))
        {
            RollbackThread(threadDispatcherCount, threadFrameCount);
            return;
        }

        head = *(void **)((uint8_t *)head + s_layout.dispatcherNextOffset);
    }
}
