// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef __EVENTPIPE_ADAPTER_H__
#define __EVENTPIPE_ADAPTER_H__

#if defined(FEATURE_PERFTRACING)

#include <eventpipe/ep.h>
#include <eventpipe/ep-provider.h>
#include <eventpipe/ep-config.h>
#include <eventpipe/ep-event.h>
#include <eventpipe/ep-event-instance.h>
#include <eventpipe/ep-session.h>
#include <eventpipe/ep-session-provider.h>
#include <eventpipe/ep-metadata-generator.h>
#include <eventpipe/ep-event-payload.h>
#include <eventpipe/ep-buffer-manager.h>

class EventPipeProviderConfigurationAdapter final
{
public:
    EventPipeProviderConfigurationAdapter(const COR_PRF_EVENTPIPE_PROVIDER_CONFIG *providerConfigs, uint32_t providerConfigsLen);
    ~EventPipeProviderConfigurationAdapter();

    inline const EventPipeProviderConfiguration * GetProviderConfigs() const
    {
        STATIC_CONTRACT_NOTHROW;
        return m_providerConfigs;
    }

    inline uint32_t GetProviderConfigsLen() const
    {
        STATIC_CONTRACT_NOTHROW;
        return m_providerConfigsLen;
    }

private:
    EventPipeProviderConfiguration *m_providerConfigs;
    uint32_t m_providerConfigsLen;
};

class EventPipeParameterDescAdapter final
{
public:
	EventPipeParameterDescAdapter(COR_PRF_EVENTPIPE_PARAM_DESC *params, uint32_t paramsLen)
	{
		STATIC_CONTRACT_NOTHROW;

#ifdef EP_INLINE_GETTER_SETTER
		static_assert(offsetof(EventPipeParameterDesc, type) == offsetof(COR_PRF_EVENTPIPE_PARAM_DESC, type)
			&& offsetof(EventPipeParameterDesc, element_type) == offsetof(COR_PRF_EVENTPIPE_PARAM_DESC, elementType)
			&& offsetof(EventPipeParameterDesc, name) == offsetof(COR_PRF_EVENTPIPE_PARAM_DESC, name)
			&& sizeof(EventPipeParameterDesc) == sizeof(COR_PRF_EVENTPIPE_PARAM_DESC),
			"Layouts of EventPipeParameterDesc type and COR_PRF_EVENTPIPE_PARAM_DESC type do not match!");
#endif
		m_params = reinterpret_cast<EventPipeParameterDesc *>(params);
		m_paramsLen = paramsLen;
	}

	inline const EventPipeParameterDesc * GetParams() const
	{
		STATIC_CONTRACT_NOTHROW;
		return m_params;
	}

	inline uint32_t GetParamsLen() const
	{
		STATIC_CONTRACT_NOTHROW;
		return m_paramsLen;
	}

private:
	EventPipeParameterDesc *m_params;
	uint32_t m_paramsLen;
};

class EventDataAdapter final
{
public:
	EventDataAdapter(COR_PRF_EVENT_DATA *data, uint32_t dataLen)
	{
		STATIC_CONTRACT_NOTHROW;

#ifdef EP_INLINE_GETTER_SETTER
		static_assert(offsetof(EventData, ptr) == offsetof(COR_PRF_EVENT_DATA, ptr)
			&& offsetof(EventData, size) == offsetof(COR_PRF_EVENT_DATA, size)
			&& sizeof(EventData) == sizeof(COR_PRF_EVENT_DATA),
			"Layouts of EventData type and COR_PRF_EVENT_DATA type do not match!");
#endif
		m_data = reinterpret_cast<EventData *>(data);
		m_dataLen = dataLen;
	}

	inline const EventData * GetData() const
	{
		STATIC_CONTRACT_NOTHROW;
		return m_data;
	}

	inline uint32_t GetDataLen() const
	{
		STATIC_CONTRACT_NOTHROW;
		return m_dataLen;
	}

private:
	EventData *m_data;
	uint32_t m_dataLen;
};

class EventPipeAdapter final
{
public:
    static bool Enabled();
    static EventPipeSessionID Enable(
        LPCWSTR outputPath,
        uint32_t circularBufferSizeInMB,
        const EventPipeProviderConfigurationAdapter &providerConfigs,
        EventPipeSessionType sessionType,
        EventPipeSerializationFormat format,
        const bool rundownRequested,
        IpcStream *const stream,
        EventPipeSessionSynchronousCallback callback,
        void *callbackAdditionalData);
    static void Disable(EventPipeSessionID id);
    static void StartStreaming(EventPipeSessionID id);
    static EventPipeSession * GetSession(EventPipeSessionID id);
    static bool SignalSession(EventPipeSessionID id);
    static bool WaitForSessionSignal(EventPipeSessionID id, INT32 timeoutMs);
#if defined(TARGET_WASI) && defined(PERFTRACING_DISABLE_THREADS)
    static bool RunWasiJobs();
#endif // TARGET_WASI && PERFTRACING_DISABLE_THREADS
    static FILETIME GetSessionStartTime(EventPipeSession *session);
    static LONGLONG GetSessionStartTimestamp(EventPipeSession *session);
    static void AddProviderToSession(EventPipeSessionProvider *provider, EventPipeSession *session);
    static EventPipeProvider * CreateProvider(const WCHAR* providerName, EventPipeCallback callback, void* callbackContext = nullptr, const EventPipeEventTable *eventTable = nullptr);
    static void DeleteProvider(EventPipeProvider *provider);
    static EventPipeProvider * GetProvider(LPCWSTR providerName);
    static EventPipeSessionProvider * CreateSessionProvider(const EventPipeProviderConfigurationAdapter &providerConfig);
    static HRESULT GetProviderName(const EventPipeProvider *provider, ULONG numNameChars, ULONG *numNameCharsOut, LPWSTR name);
    static EventPipeEvent * AddEvent(
        EventPipeProvider *provider,
        uint32_t eventID,
        LPCWSTR eventName,
        int64_t keywords,
        uint32_t eventVersion,
        EventPipeEventLevel level,
        uint8_t opcode,
        const EventPipeParameterDescAdapter &params,
        bool needStack);
    static EventPipeEvent * AddEvent(
        EventPipeProvider *provider,
        uint32_t eventID,
        int64_t keywords,
        uint32_t eventVersion,
        EventPipeEventLevel level,
        bool needStack,
        BYTE *metadata = NULL,
        uint32_t metadataLen = 0);
    static void WriteEvent(
        EventPipeEvent *epEvent,
        BYTE *data,
        uint32_t dataLen,
        LPCGUID activityId,
        LPCGUID relatedActivityId);
    static void WriteEvent(
        EventPipeEvent *epEvent,
        EventData *data,
        uint32_t dataLen,
        LPCGUID activityId,
        LPCGUID relatedActivityId);
    static void WriteEvent(
        EventPipeEvent *epEvent,
        EventDataAdapter &data,
        LPCGUID activityId,
        LPCGUID relatedActivityId);
    static bool EventIsEnabled(const EventPipeEvent *epEvent);
    static EventPipeEventInstance * GetNextEvent(EventPipeSessionID id);
    static EventPipeProvider * GetEventProvider(EventPipeEventInstance *eventInstance);
    static uint32_t GetEventID(EventPipeEventInstance *eventInstance);
    static uint64_t GetEventThreadID(EventPipeEventInstance *eventInstance);
    static int64_t GetEventTimestamp(EventPipeEventInstance *eventInstance);
    static LPCGUID GetEventActivityID(EventPipeEventInstance *eventInstance);
    static LPCGUID GetEventRelativeActivityID(EventPipeEventInstance *eventInstance);
    static const BYTE * GetEventData(EventPipeEventInstance *eventInstance);
    static uint32_t GetEventDataLen(EventPipeEventInstance *eventInstance);
    static void ResumeSession(EventPipeSession *session);
    static void PauseSession(EventPipeSession *session);
};
// Browser compiles the enabled bodies into its replaceable EventPipe archive.
#ifndef TARGET_BROWSER
#include "eventpipeadapter.inc"
#endif

#endif // FEATURE_PERFTRACING
#endif // __EVENTPIPE_ADAPTER_H__
