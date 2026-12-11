// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

//
// Unmanaged helpers called by the managed finalizer thread.
//
#include "common.h"
#include "gcenv.h"
#include "gcheaputilities.h"

#include "slist.h"
#include "RuntimeInstance.h"
#include "shash.h"

#include "regdisplay.h"
#include "StackFrameIterator.h"

#include "thread.h"
#include "threadstore.h"
#include "threadstore.inl"
#include "thread.inl"

#include "yieldprocessornormalized.h"

GPTR_DECL(Thread, g_pFinalizerThread);

CLREventStatic g_FinalizerEvent;
CLREventStatic g_FinalizerDoneEvent;

#ifdef TARGET_WINDOWS
static CLREventStatic g_lowMemoryNotification;
static bool g_ComAndFlsInitSucceeded = false;
#endif

EXTERN_C void QCALLTYPE ProcessFinalizers();

#ifndef FEATURE_MULTITHREADING
EXTERN_C void QCALLTYPE ProcessFinalizersWorkerIteration();
#endif // !FEATURE_MULTITHREADING

#if !defined(FEATURE_MULTITHREADING) && (defined(TARGET_BROWSER) || defined(TARGET_WASI))
#ifdef TARGET_BROWSER
EXTERN_C void SystemJS_ScheduleFinalization();
#endif // TARGET_BROWSER

#ifdef TARGET_WASI
EXTERN_C void WasiFinalizer_Schedule();
#endif // TARGET_WASI

static void RunFinalizerIterationOnCurrentThread()
{
    ProcessFinalizersWorkerIteration();
}

#ifdef TARGET_BROWSER
EXTERN_C void SystemJS_ExecuteFinalizationCallback()
{
    RunFinalizerIterationOnCurrentThread();
}
#else // TARGET_WASI
EXTERN_C void QCALLTYPE WasiFinalizer_RunWorker()
{
    RunFinalizerIterationOnCurrentThread();
}
#endif // TARGET_BROWSER
#endif // !FEATURE_MULTITHREADING && (TARGET_BROWSER || TARGET_WASI)

#ifdef TARGET_WASI
#ifdef FEATURE_WASM_MANAGED_THREADS
#error "TARGET_WASI finalization requires a single-threaded runtime."
#endif // FEATURE_WASM_MANAGED_THREADS

static Volatile<bool> s_finalizationPending = false;

EXTERN_C void WasiFinalizer_Schedule()
{
    // Called inside the GC; managed callbacks, allocations, and locks are not safe here.
    s_finalizationPending = true;
}

EXTERN_C UInt32_BOOL QCALLTYPE WasiFinalizer_TryClearPending()
{
    bool pending = s_finalizationPending;
    if (pending)
        s_finalizationPending = false;

    return pending ? TRUE : FALSE;
}
#endif // TARGET_WASI

#ifdef FEATURE_MULTITHREADING
// Unmanaged front-end to the finalizer thread. We require this because at the point when this thread is
// created we can't run managed code. Instead this method waits
// for the first finalization request (by which time everything must be up and running) and kicks off the
// managed portion of the thread at that point
uint32_t WINAPI FinalizerStart(void* pContext)
{
#ifdef TARGET_WINDOWS
    g_ComAndFlsInitSucceeded = PalInitComAndFlsSlot();
    // handshake with EE initialization, as now we can attach Thread objects to native threads.
    bool res = g_FinalizerDoneEvent.Set();
    ASSERT(res);

    // if FLS initialization failed do not attach the current thread and just exit instead.
    // we are going to fail the runtime initialization.
    if (!g_ComAndFlsInitSucceeded)
        return 0;
#endif // TARGET_WINDOWS

    CLREventStatic* finalizerEvent = static_cast<CLREventStatic*>(pContext);

    PalSetCurrentThreadName(".NET Finalizer");

    ThreadStore::AttachCurrentThread();
    Thread * pThread = ThreadStore::GetCurrentThread();

    g_pFinalizerThread = PTR_Thread(pThread);

    // Wait for a finalization request.
    uint32_t uResult = finalizerEvent->Wait(INFINITE, false, false);
    ASSERT(uResult == WAIT_OBJECT_0);

    // Since we just consumed the request (and the event is auto-reset) we must set the event again so the
    // managed finalizer code will immediately start processing the queue when we run it.
    bool fResult = finalizerEvent->Set();
    ASSERT(fResult);

    // Run the managed portion of the finalizer. This call will never return.

    ProcessFinalizers();

    ASSERT(!"Finalizer thread should never return");
    return 0;
}
#endif // FEATURE_MULTITHREADING

bool RhInitializeFinalization()
{
#ifdef FEATURE_MULTITHREADING
    // Allocate the events the GC expects the finalizer thread to have. The g_FinalizerEvent event is signalled
    // by the GC whenever it completes a collection where it found otherwise unreachable finalizable objects.
    // The g_FinalizerDoneEvent is set by the finalizer thread every time it wakes up and drains the
    // queue of finalizable objects. It's mainly used by GC.WaitForPendingFinalizers().
    if (!g_FinalizerEvent.CreateAutoEventNoThrow(false))
        return false;
    if (!g_FinalizerDoneEvent.CreateManualEventNoThrow(false))
        return false;
#ifdef TARGET_WINDOWS
    HANDLE lowMemoryNotification = PalCreateLowMemoryResourceNotification();
    if (lowMemoryNotification != NULL)
    {
        bool success = g_lowMemoryNotification.CreateFromOSHandle(lowMemoryNotification);
        CloseHandle(lowMemoryNotification);
        if (!success)
            return false;
    }
#endif

    // Create the finalizer thread itself.
    if (!PalStartFinalizerThread(FinalizerStart, &g_FinalizerEvent))
        return false;
#else // FEATURE_MULTITHREADING
    // The thread is not attached until the first managed entry.
    g_pFinalizerThread = PTR_Thread(ThreadStore::RawGetCurrentThread());
#endif // FEATURE_MULTITHREADING

    return true;
}

#ifdef TARGET_WINDOWS
bool RhWaitForFinalizerThreadStart()
{
    g_FinalizerDoneEvent.Wait(INFINITE, FALSE, false);
    g_FinalizerDoneEvent.Reset();
    return g_ComAndFlsInitSucceeded;
}
#endif

void RhEnableFinalization()
{
#ifdef FEATURE_MULTITHREADING
    g_FinalizerEvent.Set();
#elif defined(TARGET_BROWSER)
    SystemJS_ScheduleFinalization();
#else // TARGET_WASI
    WasiFinalizer_Schedule();
#endif // FEATURE_MULTITHREADING
}

static int32_t g_fullGcCountSeenByFinalization;

// Indicate that the current round of finalizations is complete.
EXTERN_C void QCALLTYPE GC_SignalFinalizationComplete(uint32_t fcount, int32_t observedFullGcCount)
{
    FireEtwGCFinalizersEnd_V1(fcount, GetClrInstanceId());

    g_fullGcCountSeenByFinalization = observedFullGcCount;

#ifdef FEATURE_MULTITHREADING
    g_FinalizerDoneEvent.Set();

    if (YieldProcessorNormalization::IsMeasurementScheduled())
    {
        YieldProcessorNormalization::PerformMeasurement();
    }
#endif // FEATURE_MULTITHREADING
}

EXTERN_C void QCALLTYPE GC_WaitForPendingFinalizers(UInt32_BOOL allowReentrantWait)
{
    // This must be called via p/invoke rather than RuntimeImport since it blocks and could starve the GC if
    // called in cooperative mode.
    ASSERT(!ThreadStore::GetCurrentThread()->IsCurrentThreadInCooperativeMode());

#ifdef FEATURE_MULTITHREADING
    // Can't call this from the finalizer thread itself.
    if (ThreadStore::GetCurrentThread() != g_pFinalizerThread)
    {
        // We may see a completion of finalization cycle that might not see objects that became
        // F-reachable in recent GCs. In such case we want to wait for a completion of another cycle.
        // However, since an object cannot be prevented from promoting, one can only rely on Full GCs
        // to collect unreferenced objects deterministically. Thus we only care about Full GCs here.
        int desiredFullGcCount =
            GCHeapUtilities::GetGCHeap()->CollectionCount(GCHeapUtilities::GetGCHeap()->GetMaxGeneration());

    tryAgain:
        // Clear any current indication that a finalization pass is finished and wake the finalizer thread up
        // (if there's no work to do it'll set the done event immediately).
        g_FinalizerDoneEvent.Reset();
        g_FinalizerEvent.Set();

        // Wait for the finalizer thread to get back to us.
        g_FinalizerDoneEvent.Wait(INFINITE, false, allowReentrantWait);

        // we use unsigned math here as the collection counts, which are size_t internally,
        // can in theory overflow an int and wrap around.
        // unsigned math would have more defined/portable behavior in such case
        if ((int)((unsigned int)desiredFullGcCount - (unsigned int)g_fullGcCountSeenByFinalization) > 0)
        {
            // There were some Full GCs happening before we started waiting and possibly not seen by the
            // last finalization cycle. This is rare, but we need to be sure we have seen those,
            // so we try one more time.
            goto tryAgain;
        }
    }
#else // !FEATURE_MULTITHREADING
    // The sole thread also runs application code, so thread identity cannot detect recursive waits.
    static thread_local bool s_inDrain = false;
    if (s_inDrain)
    {
        return;
    }
    s_inDrain = true;

    ProcessFinalizersWorkerIteration();

    s_inDrain = false;
#endif // FEATURE_MULTITHREADING
}

// Block the current thread until at least one object needs to be finalized (returns true) or memory is low
// (returns false and the finalizer thread should initiate a garbage collection).
EXTERN_C UInt32_BOOL QCALLTYPE GC_WaitForFinalizerRequest()
{
    IGCHeap * pHeap = GCHeapUtilities::GetGCHeap();

#ifdef FEATURE_MULTITHREADING
    // We can wait for two events; finalization queue has been populated and low memory resource notification.
    // But if the latter is signalled we shouldn't wait on it again immediately -- if the garbage collection
    // the finalizer thread initiates as a result is not sufficient to remove the low memory condition the
    // event will still be signalled and we'll end up looping doing cpu intensive collections, which won't
    // help the situation at all and could make it worse. So we remember whether the last event we reported
    // was low memory and if so we'll wait at least two seconds (the CLR value) on just a finalization
    // request.
    static bool fLastEventWasLowMemory = false;

    // Wait in a loop because we may have to retry if we decide to only wait for finalization events but the
    // two second timeout expires.
    do
    {
#ifdef TARGET_WINDOWS
        HANDLE lowMemEvent = g_lowMemoryNotification.IsValid()
            ? (HANDLE)g_lowMemoryNotification.GetOSEvent()
            : NULL;
#else
        HANDLE lowMemEvent = NULL;
#endif
        HANDLE  rgWaitHandles[] = { g_FinalizerEvent.GetOSEvent(), lowMemEvent };
        uint32_t  cWaitHandles = (fLastEventWasLowMemory || (lowMemEvent == NULL)) ? 1 : 2;
        uint32_t  uTimeout = fLastEventWasLowMemory ? 2000 : INFINITE;

#ifdef TARGET_WINDOWS
        uint32_t uResult = WaitForMultipleObjectsEx(cWaitHandles, rgWaitHandles, false, uTimeout, false);
#else
        ASSERT(cWaitHandles == 1);
        uint32_t uResult = g_FinalizerEvent.Wait(uTimeout);
#endif

        switch (uResult)
        {
        case WAIT_OBJECT_0:
#endif // FEATURE_MULTITHREADING
            // At least one object is ready for finalization.
            {
                // Process pending finalizer work items from the GC first.
                FinalizerWorkItem* pWork = pHeap->GetExtraWorkForFinalization();
                while (pWork != NULL)
                {
                    FinalizerWorkItem* pNext = pWork->next;
                    pWork->callback(pWork);
                    pWork = pNext;
                }
            }
            FireEtwGCFinalizersBegin_V1(GetClrInstanceId());
            return TRUE;

#ifdef FEATURE_MULTITHREADING
        case WAIT_OBJECT_0 + 1:
            // Memory is low, tell the finalizer thread to garbage collect.
            ASSERT(!fLastEventWasLowMemory);
            fLastEventWasLowMemory = true;
            return FALSE;

        case WAIT_TIMEOUT:
            // We were waiting only for finalization events but didn't get one within the timeout period. Go
            // back to waiting for any event.
            ASSERT(fLastEventWasLowMemory);
            fLastEventWasLowMemory = false;
            break;

        default:
            ASSERT(!"Unexpected event wait result");
            return FALSE;
        }
    } while (true);
#endif // FEATURE_MULTITHREADING
}

//
// The following helpers are special in that they interact with internal GC state or directly manipulate
// managed references so they're called with a special co-operative p/invoke.
//

// Fetch next object which needs finalization or return null if we've reached the end of the list.
FCIMPL0(OBJECTREF, GC_GetNextFinalizableObject)
{
    while (true)
    {
        // Get the next finalizable object. If we get back NULL we've reached the end of the list.
        OBJECTREF refNext = GCHeapUtilities::GetGCHeap()->GetNextFinalizable();
        if (refNext == NULL)
            return NULL;

        // The queue may contain objects which have been marked as finalized already (via GC.SuppressFinalize()
        // for instance). Skip finalization for these but reset the flag so that the object can be put back on
        // the list with RegisterForFinalization().
        if (refNext->GetHeader()->GetBits() & BIT_SBLK_FINALIZER_RUN)
        {
            refNext->GetHeader()->ClrBit(BIT_SBLK_FINALIZER_RUN);
            continue;
        }

        // We've found the first finalizable object, return it to the caller.
        return refNext;
    }
}
FCIMPLEND

FCIMPL0(FC_BOOL_RET, Thread_CurrentThreadIsFinalizerThread)
{
    FC_RETURN_BOOL(ThreadStore::GetCurrentThread() == g_pFinalizerThread);
}
FCIMPLEND
