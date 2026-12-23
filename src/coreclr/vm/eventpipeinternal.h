// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef __EVENTPIPEINTERNAL_H__
#define __EVENTPIPEINTERNAL_H__

#if defined(FEATURE_PERFTRACING) || defined(TARGET_BROWSER)
// Managed EventSource on Browser still uses thread activity IDs without EventPipe.
enum class ActivityControlCode
{
    EVENT_ACTIVITY_CONTROL_GET_ID = 1,
    EVENT_ACTIVITY_CONTROL_SET_ID = 2,
    EVENT_ACTIVITY_CONTROL_CREATE_ID = 3,
    EVENT_ACTIVITY_CONTROL_GET_SET_ID = 4,
    EVENT_ACTIVITY_CONTROL_CREATE_SET_ID = 5
};

extern "C" int QCALLTYPE EventPipeInternal_EventActivityIdControl(
    UINT32 controlCode,
    GUID *pActivityId,
    QCallExceptionStatus* qcallError);
#endif // defined(FEATURE_PERFTRACING) || defined(TARGET_BROWSER)

#ifdef FEATURE_PERFTRACING

// TODO: Maybe we should move the other types that are used on PInvoke here?

struct EventPipeEventInstanceData
{
    void *ProviderID;
    unsigned int EventID;
    unsigned int ThreadID;
    LARGE_INTEGER TimeStamp;
    GUID ActivityId;
    GUID RelatedActivityId;
    const BYTE *Payload;
    unsigned int PayloadLength;
};

struct EventPipeSessionInfo
{
    FILETIME StartTimeAsUTCFileTime;
    LARGE_INTEGER StartTimeStamp;
    LARGE_INTEGER TimeStampFrequency;
};

//!
//! Sets the sampling rate and enables the event pipe for the specified configuration.
//!
extern "C" UINT64 QCALLTYPE EventPipeInternal_Enable(
    _In_z_ LPCWSTR outputFile,
    EventPipeSerializationFormat format,
    UINT32 circularBufferSizeInMB,
    /* COR_PRF_EVENTPIPE_PROVIDER_CONFIG */ LPCVOID pProviders,
    UINT32 numProviders,
    QCallExceptionStatus* qcallError);

//!
//! Disables the specified session Id.
//!
extern "C" void QCALLTYPE EventPipeInternal_Disable(UINT64 sessionID, QCallExceptionStatus* qcallError);

extern "C" BOOL QCALLTYPE EventPipeInternal_GetSessionInfo(UINT64 sessionID, EventPipeSessionInfo *pSessionInfo, QCallExceptionStatus* qcallError);

extern "C" INT_PTR QCALLTYPE EventPipeInternal_CreateProvider(
    _In_z_ LPCWSTR providerName,
    EventPipeCallback pCallbackFunc,
    void* pCallbackContext,
    QCallExceptionStatus* qcallError);

extern "C" INT_PTR QCALLTYPE EventPipeInternal_DefineEvent(
    INT_PTR provHandle,
    UINT32 eventID,
    int64_t keywords,
    UINT32 eventVersion,
    UINT32 level,
    void *pMetadata,
    UINT32 metadataLength,
    QCallExceptionStatus* qcallError);

extern "C" INT_PTR QCALLTYPE EventPipeInternal_GetProvider(
    _In_z_ LPCWSTR providerName,
    QCallExceptionStatus* qcallError);

extern "C" void QCALLTYPE EventPipeInternal_DeleteProvider(
    INT_PTR provHandle,
    QCallExceptionStatus* qcallError);

extern "C" void QCALLTYPE EventPipeInternal_WriteEventData(
    INT_PTR eventHandle,
    EventData *pEventData,
    UINT32 eventDataCount,
    LPCGUID pActivityId, LPCGUID pRelatedActivityId,
    QCallExceptionStatus* qcallError);

extern "C" BOOL QCALLTYPE EventPipeInternal_GetNextEvent(
    UINT64 sessionID,
    EventPipeEventInstanceData *pInstance,
    QCallExceptionStatus* qcallError);

extern "C" BOOL QCALLTYPE EventPipeInternal_SignalSession(
    UINT64 sessionID,
    QCallExceptionStatus* qcallError);

extern "C" BOOL QCALLTYPE EventPipeInternal_WaitForSessionSignal(
    UINT64 sessionID,
    INT32 timeoutMs,
    QCallExceptionStatus* qcallError);

#if defined(TARGET_WASI) && defined(PERFTRACING_DISABLE_THREADS)
extern "C" CLR_BOOL QCALLTYPE EventPipeInternal_WasiRunJobs(QCallExceptionStatus* qcallError);
#endif // TARGET_WASI && PERFTRACING_DISABLE_THREADS

#endif // FEATURE_PERFTRACING

#endif // __EVENTPIPEINTERNAL_H__
