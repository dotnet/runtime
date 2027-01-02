// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// The Browser Production prelink compiles native tracing out, but it shares CoreLib and the
// browser JavaScript with the Development prelink. It is only selected when EventSourceSupport
// is disabled, so managed code never calls these exports; they only satisfy the link.

#include "common.h"

#if defined(TARGET_BROWSER) && !defined(FEATURE_PERFTRACING)

#include "nativeeventsource.h"

extern "C" int QCALLTYPE EventPipeInternal_EventActivityIdControl(UINT32, GUID*, QCallExceptionStatus*)
{
    QCALL_CONTRACT;
    return 1;
}

extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadStart(uint, uint, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadStop(uint, uint, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadWait(uint, uint, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolMinMaxThreads(short, short, short, short, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadAdjustmentSample(double, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadAdjustmentAdjustment(double, uint, uint, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkerThreadAdjustmentStats(double, double, double, double, double, double, double, double, double, short, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolIOEnqueue(void*, void*, BOOL, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolIODequeue(void*, void*, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolWorkingThreadCount(uint, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogThreadPoolIOPack(void*, void*, short, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogContentionLockCreated(void*, void*, uint16_t, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogContentionStart(uint8_t, uint16_t, void*, void*, uint64_t, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogContentionStop(uint8_t, uint16_t, double, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogWaitHandleWaitStart(uint8_t, intptr_t, uint16_t, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogWaitHandleWaitStop(uint16_t, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogIncreaseMemoryPressure(uint64_t, QCallExceptionStatus*) { QCALL_CONTRACT; }
extern "C" void QCALLTYPE NativeRuntimeEventSource_LogDecreaseMemoryPressure(uint64_t, QCallExceptionStatus*) { QCALL_CONTRACT; }

extern "C" const char* SystemJS_GetMethodName(void*)
{
    return nullptr;
}

#endif // TARGET_BROWSER && !FEATURE_PERFTRACING
