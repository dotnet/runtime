// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "common.h"
#include "gcenv.h"
#include "Pal.h"
#include "thread.h"
#include "threadstore.h"
#include "thread.inl"
#include "threadstore.inl"
#include "volatile.h"
#include "minipal/time.h"
#include "AsyncStackWalker.h"

#ifdef FEATURE_MULTITHREADING
class AsyncDispatcherTlsLocation
{
    TypeManager *m_typeManager;
    uint32_t m_moduleIndex;
    uint32_t m_typeIndex;
    uintptr_t m_offset;

    static bool Contains(Object *storage, void *slot, uintptr_t *offset)
    {
        if (storage == nullptr || (uintptr_t)slot < (uintptr_t)storage)
        {
            return false;
        }

        uintptr_t relative = (uintptr_t)slot - (uintptr_t)storage;
        if (relative > storage->GetSize() - sizeof(ObjHeader) - sizeof(void *))
        {
            return false;
        }

        *offset = relative;
        return true;
    }

public:

    bool Initialize(Thread *thread, void *slot)
    {
        m_typeManager = nullptr;
        for (InlinedThreadStaticRoot *root = thread->GetInlinedThreadStaticList(); root != nullptr; root = root->m_next)
        {
            if (Contains(root->m_threadStaticsBase, slot, &m_offset))
            {
                m_typeManager = root->m_typeManager;
                return true;
            }
        }

        Array *modules = (Array *)*thread->GetThreadStaticStorage();
        if (modules != nullptr)
        {
            for (m_moduleIndex = 0; m_moduleIndex < modules->GetArrayLength(); ++m_moduleIndex)
            {
                Array *types = ((Array **)modules->GetArrayData())[m_moduleIndex];
                if (types == nullptr)
                {
                    continue;
                }

                for (m_typeIndex = 0; m_typeIndex < types->GetArrayLength(); ++m_typeIndex)
                {
                    if (Contains(((Object **)types->GetArrayData())[m_typeIndex], slot, &m_offset))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    void **Resolve(Thread *thread)
    {
        Object *storage = nullptr;
        if (m_typeManager != nullptr)
        {
            for (InlinedThreadStaticRoot *root = thread->GetInlinedThreadStaticList(); root != nullptr; root = root->m_next)
            {
                if (root->m_typeManager == m_typeManager)
                {
                    storage = root->m_threadStaticsBase;
                    break;
                }
            }
        }
        else
        {
            Array *modules = (Array *)*thread->GetThreadStaticStorage();
            if (modules != nullptr && m_moduleIndex < modules->GetArrayLength())
            {
                Array *types = ((Array **)modules->GetArrayData())[m_moduleIndex];
                if (types != nullptr && m_typeIndex < types->GetArrayLength())
                {
                    storage = ((Object **)types->GetArrayData())[m_typeIndex];
                }
            }
        }

        return storage != nullptr ? (void **)((uint8_t *)storage + m_offset) : nullptr;
    }
};

// Published after the layout before the first capture.
static AsyncDispatcherTlsLocation s_asyncDispatcherTlsLocation;
static bool s_asyncDispatcherTlsLocationInitialized;

bool CaptureAsyncCallstack(Thread *thread, AsyncStackWalkerCaptureContext *context)
{
    ASSERT(ThreadStore::GetSuspendingThread() == ThreadStore::GetCurrentThread());

    if (!VolatileLoad(&s_asyncDispatcherTlsLocationInitialized))
    {
        return false;
    }

    void **slot = s_asyncDispatcherTlsLocation.Resolve(thread);
    PTR_VOID stackLow, stackHigh;
    thread->GetStackBounds(&stackLow, &stackHigh);
    context->CaptureRuntimeAsyncCallstacks(thread->GetOSThreadId(), slot != nullptr ? *slot : nullptr,
        AsyncStackWalkerStackBounds { (uintptr_t)stackLow, (uintptr_t)stackHigh, 0, 0 });
    return true;
}

// Called in cooperative mode, since finding the location reads this thread's thread static storage objects.
EXTERN_C void QCALLTYPE AsyncStackWalker_Initialize(
    const RuntimeAsyncLayout *layout,
    void *tlsSlot)
{
    if (VolatileLoad(&s_asyncDispatcherTlsLocationInitialized))
    {
        return;
    }

    // The location is the same on every thread, but finding it needs a managed caller's pinned slot.
    AsyncDispatcherTlsLocation location;
    if (location.Initialize(ThreadStore::GetCurrentThread(), tlsSlot))
    {
        PublishRuntimeAsyncLayout(*layout);
        s_asyncDispatcherTlsLocation = location;
        VolatileStore(&s_asyncDispatcherTlsLocationInitialized, true);
    }
}

EXTERN_C int32_t QCALLTYPE AsyncStackWalker_CaptureAsyncCallstacks(
    AsyncStackWalkerCaptureContext *context)
{
    if (!VolatileLoad(&s_asyncDispatcherTlsLocationInitialized))
    {
        return 0;
    }

    ThreadStore *threadStore = GetThreadStore();
    Thread *requestingThread = ThreadStore::GetCurrentThread();

    threadStore->LockThreadStore();
    threadStore->SuspendAllThreads(false);

    context->timestamp = minipal_hires_ticks();

    // Threads are suspended; reads of other threads' objects must not trigger a GC.
    ASSERT(!requestingThread->IsDoNotTriggerGcSet());
    requestingThread->SetDoNotTriggerGc();

    FOREACH_THREAD(thread)
    {
        CaptureAsyncCallstack(thread, context);
    }
    END_FOREACH_THREAD

    requestingThread->ClearDoNotTriggerGc();

    threadStore->ResumeAllThreads(false);
    threadStore->UnlockThreadStore();
    return 1;
}
#else // FEATURE_MULTITHREADING
// Without multithreading there are no other threads to capture, so leave the walker uninitialized.
bool CaptureAsyncCallstack(Thread * /* thread */, AsyncStackWalkerCaptureContext * /* context */)
{
    return false;
}

EXTERN_C void QCALLTYPE AsyncStackWalker_Initialize(
    const RuntimeAsyncLayout * /* layout */,
    void * /* tlsSlot */)
{
}

EXTERN_C int32_t QCALLTYPE AsyncStackWalker_CaptureAsyncCallstacks(
    AsyncStackWalkerCaptureContext * /* context */)
{
    return 0;
}
#endif // FEATURE_MULTITHREADING
