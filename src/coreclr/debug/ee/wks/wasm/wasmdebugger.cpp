// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "stdafx.h"
#include "../../debugger.h"
#include "dbgtransportsession.h"
#include <emscripten.h>

EXTERN_C const IID IID_IDebugChannel;

namespace
{
class WasmDebuggerByteQueue
{
public:
    bool Enqueue(const BYTE* data, int size)
    {
        if (size < 0)
        {
            return false;
        }
        if (size == 0)
        {
            return true;
        }
        if (data == nullptr || size > INT_MAX - m_count)
        {
            return false;
        }

        if (m_capacity - m_offset - m_count < size && m_offset != 0)
        {
            memmove(m_buffer, m_buffer + m_offset, static_cast<size_t>(m_count));
            m_offset = 0;
        }

        int requiredCapacity = m_count + size;
        if (m_capacity < requiredCapacity)
        {
            int newCapacity = m_capacity == 0 ? 4096 : m_capacity;
            while (newCapacity < requiredCapacity)
            {
                if (newCapacity > INT_MAX / 2)
                {
                    newCapacity = requiredCapacity;
                    break;
                }
                newCapacity *= 2;
            }

            BYTE* newBuffer = new (nothrow) BYTE[newCapacity];
            if (newBuffer == nullptr)
            {
                return false;
            }
            if (m_count != 0)
            {
                memcpy(newBuffer, m_buffer + m_offset, static_cast<size_t>(m_count));
            }
            delete[] m_buffer;
            m_buffer = newBuffer;
            m_capacity = newCapacity;
            m_offset = 0;
        }

        memcpy(m_buffer + m_offset + m_count, data, static_cast<size_t>(size));
        m_count += size;
        return true;
    }

    int Dequeue(BYTE* buffer, int size)
    {
        if (size < 0 || (size != 0 && buffer == nullptr))
        {
            return -1;
        }

        int result = min(size, m_count);
        if (result != 0)
        {
            memcpy(buffer, m_buffer + m_offset, static_cast<size_t>(result));
        }
        m_offset += result;
        m_count -= result;
        if (m_count == 0)
        {
            m_offset = 0;
        }
        return result;
    }

    int GetCount() const
    {
        return m_count;
    }

private:
    BYTE* m_buffer = nullptr;
    int m_capacity = 0;
    int m_offset = 0;
    int m_count = 0;
};

static WasmDebuggerByteQueue s_incomingTransport;
static WasmDebuggerByteQueue s_outgoingTransport;
} // namespace

extern "C" int CoreClrWasmDebuggerTransportEnqueueIncoming(const BYTE* data, int size)
{
    return s_incomingTransport.Enqueue(data, size) ? 1 : 0;
}

extern "C" int CoreClrWasmDebuggerTransportDequeueOutgoing(BYTE* buffer, int size)
{
    return s_outgoingTransport.Dequeue(buffer, size);
}

class WasmDebuggerChannel final : public IDebugChannel
{
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void** object) override
    {
        if (object == nullptr)
        {
            return E_POINTER;
        }

        if (riid == IID_IUnknown || riid == IID_IDebugChannel)
        {
            *object = static_cast<IDebugChannel*>(this);
            AddRef();
            return S_OK;
        }

        *object = nullptr;
        return E_NOINTERFACE;
    }

    ULONG STDMETHODCALLTYPE AddRef() override
    {
        return static_cast<ULONG>(InterlockedIncrement(&m_refCount));
    }

    ULONG STDMETHODCALLTYPE Release() override
    {
        LONG refCount = InterlockedDecrement(&m_refCount);
        if (refCount == 0)
        {
            delete this;
        }
        return static_cast<ULONG>(refCount);
    }

    HRESULT STDMETHODCALLTYPE WaitForConnection(
        DWORD timeoutMilliseconds,
        BOOL* isConnected) override
    {
        if (isConnected == nullptr)
        {
            return E_POINTER;
        }

        *isConnected = TRUE;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE CloseConnection() override
    {
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE Read(BYTE* buffer, DWORD size) override
    {
        if (size != 0 && buffer == nullptr)
        {
            return E_POINTER;
        }
        if (size > INT_MAX)
        {
            return E_INVALIDARG;
        }

        int read = s_incomingTransport.Dequeue(buffer, static_cast<int>(size));
        return read == static_cast<int>(size) ? S_OK : E_FAIL;
    }

    HRESULT STDMETHODCALLTYPE Write(BYTE* data, DWORD size) override
    {
        if (size != 0 && data == nullptr)
        {
            return E_POINTER;
        }
        if (size > INT_MAX)
        {
            return E_INVALIDARG;
        }

        return s_outgoingTransport.Enqueue(data, static_cast<int>(size)) ? S_OK : E_OUTOFMEMORY;
    }

private:
    LONG m_refCount = 1;
};

static DebuggerIPCEvent s_singleThreadedDebuggerIPCEvent;

HRESULT InitializeSingleThreadedDebuggerTransport(DebuggerRCThread* rcThread)
{
    WasmDebuggerChannel* channel = new (nothrow) WasmDebuggerChannel();
    if (channel == nullptr)
    {
        return E_OUTOFMEMORY;
    }

    g_pDbgTransport = new (nothrow) DbgTransportSession();
    if (g_pDbgTransport == nullptr)
    {
        channel->Release();
        return E_OUTOFMEMORY;
    }

    HRESULT hr = g_pDbgTransport->InitCooperative(rcThread->GetDCB(), channel);
    channel->Release();
    return hr;
}

DebuggerIPCEvent* GetSingleThreadedDebuggerIPCEventBuffer()
{
    return &s_singleThreadedDebuggerIPCEvent;
}

HRESULT SendSingleThreadedDebuggerIPCEvent(DebuggerIPCEvent* event)
{
    _ASSERTE(event == &s_singleThreadedDebuggerIPCEvent);
    if (g_pDbgTransport == nullptr)
    {
        return E_UNEXPECTED;
    }

    if (event->type == DB_IPCE_SYNC_COMPLETE)
    {
        return g_pDbgTransport->SendEvent(event);
    }

    return g_pDbgTransport->SendDebugEvent(event);
}

void Debugger::PauseSingleThreadedDebugger()
{
    WRAPPER_NO_CONTRACT;

    if (!CORDBUnrecoverableError(this))
    {
        emscripten_debugger();
    }

    // A send can fail while the host handles the pause.
    if (CORDBUnrecoverableError(this))
    {
        ResumeThreads(nullptr);
    }
}

extern "C" int CoreClrWasmDebuggerTransportPump()
{
    if (g_pDbgTransport == nullptr || g_pRCThread == nullptr || g_pDebugger == nullptr)
    {
        return E_UNEXPECTED;
    }

    BYTE buffer[4096];
    for (;;)
    {
        if (!g_pDbgTransport->HasPendingEvent())
        {
            // An empty read still resumes bytes the transport kept buffered after its last event.
            int readSize = min(s_incomingTransport.GetCount(), static_cast<int>(sizeof(buffer)));
            if (s_incomingTransport.Dequeue(buffer, readSize) != readSize)
            {
                return E_FAIL;
            }

            HRESULT hr = g_pDbgTransport->ProcessIncomingBytes(buffer, static_cast<DWORD>(readSize));
            if (FAILED(hr) || hr == S_FALSE)
            {
                HRESULT debuggerError = g_pDebugger->GetUnrecoverableError();
                if (FAILED(debuggerError))
                {
                    return debuggerError;
                }

                // To the host, S_FALSE means resume, not idle.
                return hr == S_FALSE ? S_OK : hr;
            }
            if (!g_pDbgTransport->HasPendingEvent())
            {
                if (s_incomingTransport.GetCount() == 0)
                {
                    return S_OK;
                }
                continue;
            }
        }

        DebuggerIPCEvent* event = g_pRCThread->GetIPCEventReceiveBuffer();
        g_pDbgTransport->GetNextEvent(event, CorDBIPC_BUFFER_SIZE);
        HRESULT hr = g_pDebugger->GetUnrecoverableError();
        if (FAILED(hr))
        {
            return hr;
        }

        Debugger::DebuggerLockHolder debuggerLock(g_pDebugger, FALSE);
        DebuggerIPCEventType eventType =
            static_cast<DebuggerIPCEventType>(event->type & DB_IPCE_TYPE_MASK);
        if (!g_pDebugger->IsStopped() && eventType == DB_IPCE_CONTINUE)
        {
            g_pDebugger->ResumeThreads(event->vmAppDomain.GetRawPtr());
            return S_FALSE;
        }
        if (g_pDebugger->IsStopped() &&
            eventType != DB_IPCE_ASYNC_BREAK &&
            eventType != DB_IPCE_ATTACHING &&
            !g_pDebugger->ThreadHoldsLock())
        {
            debuggerLock.Acquire();
        }
        bool wasContinue;
        Thread* currentThread = GetThreadNULLOk();
        if (currentThread != nullptr)
        {
            // Browser debugger evaluation re-enters the runtime on the stopped
            // managed thread, but HandleIPCEvent requires cooperative mode.
            GCX_COOP_THREAD_EXISTS(currentThread);
            wasContinue = HandleIPCEventWrapper(g_pDebugger, event);
        }
        else
        {
            wasContinue = HandleIPCEventWrapper(g_pDebugger, event);
        }
        hr = g_pDebugger->GetUnrecoverableError();
        if (FAILED(hr))
        {
            return hr;
        }
        if (wasContinue)
        {
            return S_FALSE;
        }
    }
}
