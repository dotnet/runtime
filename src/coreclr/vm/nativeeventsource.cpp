// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// File: nativeeventsource.cpp
// Abstract: This module implements native part of Event Source support in VM
//
//
//
// ============================================================================

#include "common.h"
#include "nativeeventsource.h"

#if defined(FEATURE_EVENTSOURCE_XPLAT)

extern "C" void QCALLTYPE LogEventSource(_In_z_ int eventID, _In_z_ LPCWSTR eventName, _In_z_ LPCWSTR eventSourceName, _In_z_ LPCWSTR payload, QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;
    BEGIN_QCALL;
    FireEtwEventSource(eventID, eventName, eventSourceName, payload);
    END_QCALL;
}

extern "C" BOOL QCALLTYPE IsEventSourceLoggingEnabled(QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    BOOL retVal = FALSE;

    BEGIN_QCALL;

    retVal = XplatEventLogger::IsEventLoggingEnabled();
    END_QCALL;

    return retVal;
}

extern "C" LPWSTR QCALLTYPE EventSource_GetClrConfig(LPCWSTR configName, QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    LPWSTR ret = NULL;

    BEGIN_QCALL;

    CLRConfig::ConfigStringInfo info;
    info.name = configName;
    info.options = CLRConfig::LookupOptions::Default;
    ret = CLRConfig::GetConfigValue(info);
    END_QCALL;

    return ret;
}

#endif //defined(FEATURE_EVENTSOURCE_XPLAT)

#if defined(FEATURE_PERFTRACING) || defined(TARGET_BROWSER)

#ifdef FEATURE_PERFTRACING
#define NATIVE_RUNTIME_EVENT_QCALL(event) \
    QCALL_CONTRACT;                       \
    BEGIN_QCALL;                          \
    event;                                \
    END_QCALL
#else
// The Browser Production prelink shares CoreLib's QCall imports with Development.
#define NATIVE_RUNTIME_EVENT_QCALL(event) \
    QCALL_CONTRACT;                       \
    *qcallError = 0
#endif // FEATURE_PERFTRACING

// These are native QCalls that call into corresponding FireEtw* events for events that want to be emitted from the managed
// side using NativeRuntimeEventSource.
// Add managed imports in NativeRuntimeEventSource.Events.NativeSinks.Internal.cs and mark the corresponding
// events as manually handled in NativeRuntimeEventSourceGenerator.cs.
// See https://github.com/dotnet/runtime/pull/47829 for an example of how to do this.
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadStart(_In_z_ uint activeWorkerThreadCount, _In_z_ uint retiredWorkerThreadCount, _In_z_ short clrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolWorkerThreadStart(activeWorkerThreadCount, retiredWorkerThreadCount, clrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadStop(_In_z_ uint activeWorkerThreadCount, _In_z_ uint retiredWorkerThreadCount, _In_z_ short clrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolWorkerThreadStop(activeWorkerThreadCount, retiredWorkerThreadCount, clrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadWait(_In_z_ uint activeWorkerThreadCount, _In_z_ uint retiredWorkerThreadCount, _In_z_ short clrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolWorkerThreadWait(activeWorkerThreadCount, retiredWorkerThreadCount, clrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolMinMaxThreads(_In_z_ short minWorkerThreads, _In_z_ short maxWorkerThreads, _In_z_ short minIOCompletionThreads, _In_z_ short maxIOCompletionThreads, _In_z_ short clrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolMinMaxThreads(minWorkerThreads, maxWorkerThreads, minIOCompletionThreads, maxIOCompletionThreads, clrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadAdjustmentSample(_In_z_ double throughput, _In_z_ short clrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolWorkerThreadAdjustmentSample(throughput, clrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadAdjustmentAdjustment(_In_z_ double averageThroughput, _In_z_ uint newWorkerThreadCount, _In_z_ uint reason, _In_z_ short clrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolWorkerThreadAdjustmentAdjustment(averageThroughput, newWorkerThreadCount, reason, clrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadAdjustmentStats(_In_z_ double duration, _In_z_ double throughput, _In_z_ double threadWave, _In_z_ double throughputWave, _In_z_ double throughputErrorEstimate, _In_z_ double AverageThroughputErrorEstimate, _In_z_ double ThroughputRatio, _In_z_ double confidence, _In_z_ double newControlSetting, _In_z_ short newThreadWaveMagnitude, _In_z_ short ClrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolWorkerThreadAdjustmentStats(duration, throughput, threadWave, throughputWave, throughputErrorEstimate, AverageThroughputErrorEstimate, ThroughputRatio, confidence, newControlSetting, newThreadWaveMagnitude, ClrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolIOEnqueue(_In_z_ void* nativeOverlapped, _In_z_ void* overlapped, _In_z_ BOOL multiDequeues, _In_z_ short ClrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolIOEnqueue(nativeOverlapped, overlapped, multiDequeues, ClrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolIODequeue(_In_z_ void* nativeOverlapped, _In_z_ void* overlapped, _In_z_ short ClrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolIODequeue(nativeOverlapped, overlapped, ClrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkingThreadCount(_In_z_ uint count, _In_z_ short ClrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolWorkingThreadCount(count, ClrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolIOPack(_In_z_ void* nativeOverlapped, _In_z_ void* overlapped, _In_z_ short ClrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwThreadPoolIOPack(nativeOverlapped, overlapped, ClrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogContentionLockCreated(void* LockID, void* AssociatedObjectID, uint16_t ClrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwContentionLockCreated(LockID, AssociatedObjectID, ClrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogContentionStart(
    uint8_t ContentionFlags,
    uint16_t ClrInstanceID,
    void* LockID,
    void* AssociatedObjectID,
    uint64_t LockOwnerThreadID,
    QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwContentionStart_V2(ContentionFlags, ClrInstanceID, LockID, AssociatedObjectID, LockOwnerThreadID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogContentionStop(uint8_t ContentionFlags, uint16_t ClrInstanceID, double DurationNs, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwContentionStop_V1(ContentionFlags, ClrInstanceID, DurationNs));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogWaitHandleWaitStart(uint8_t WaitSource, intptr_t AssociatedObjectID, uint16_t ClrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwWaitHandleWaitStart(WaitSource, reinterpret_cast<const void*>(AssociatedObjectID), ClrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogWaitHandleWaitStop(uint16_t ClrInstanceID, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwWaitHandleWaitStop(ClrInstanceID));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogIncreaseMemoryPressure(uint64_t BytesAllocated, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwIncreaseMemoryPressure(BytesAllocated, GetClrInstanceId()));
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogDecreaseMemoryPressure(uint64_t BytesFreed, QCallExceptionStatus* qcallError)
{
    NATIVE_RUNTIME_EVENT_QCALL(FireEtwDecreaseMemoryPressure(BytesFreed, GetClrInstanceId()));
}

#undef NATIVE_RUNTIME_EVENT_QCALL

#endif // defined(FEATURE_PERFTRACING) || defined(TARGET_BROWSER)
