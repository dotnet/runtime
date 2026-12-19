// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Quic;

namespace System.Net.Quic;

internal sealed partial class MsQuicApi
{
    public unsafe void SetContext(MsQuicSafeHandle handle, void* context)
    {
        bool success = false;
        try
        {
            handle.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                ApiTable->SetContext(handle.QuicHandle, context);
            }
        }
        finally
        {
            if (success)
            {
                handle.DangerousRelease();
            }
        }
    }

    public unsafe void* GetContext(MsQuicSafeHandle handle)
    {
        bool success = false;
        try
        {
            handle.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->GetContext(handle.QuicHandle);
            }
        }
        finally
        {
            if (success)
            {
                handle.DangerousRelease();
            }
        }
    }

    public unsafe void SetCallbackHandler(MsQuicSafeHandle handle, void* callback, void* context)
    {
        bool success = false;
        try
        {
            handle.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                ApiTable->SetCallbackHandler(handle.QuicHandle, callback, context);
            }
        }
        finally
        {
            if (success)
            {
                handle.DangerousRelease();
            }
        }
    }

    public unsafe int SetParam(MsQuicSafeHandle handle, uint param, uint bufferLength, void* buffer)
    {
        bool success = false;
        try
        {
            handle.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->SetParam(handle.QuicHandle, param, bufferLength, buffer);
            }
        }
        finally
        {
            if (success)
            {
                handle.DangerousRelease();
            }
        }
    }

    public unsafe int GetParam(MsQuicSafeHandle handle, uint param, uint* bufferLength, void* buffer)
    {
        bool success = false;
        try
        {
            handle.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->GetParam(handle.QuicHandle, param, bufferLength, buffer);
            }
        }
        finally
        {
            if (success)
            {
                handle.DangerousRelease();
            }
        }
    }

    public void RegistrationShutdown(MsQuicSafeHandle registration, QUIC_CONNECTION_SHUTDOWN_FLAGS flags, ulong code)
    {
        bool success = false;
        try
        {
            registration.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                ApiTable->RegistrationShutdown(registration.QuicHandle, flags, code);
            }
        }
        finally
        {
            if (success)
            {
                registration.DangerousRelease();
            }
        }
    }

    public unsafe int ConfigurationOpen(MsQuicSafeHandle registration, QUIC_BUFFER* alpnBuffers, uint alpnBuffersCount, QUIC_SETTINGS* settings, uint settingsSize, void* context, QUIC_HANDLE** configuration)
    {
        bool success = false;
        try
        {
            registration.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->ConfigurationOpen(registration.QuicHandle, alpnBuffers, alpnBuffersCount, settings, settingsSize, context, configuration);
            }
        }
        finally
        {
            if (success)
            {
                registration.DangerousRelease();
            }
        }
    }

    public unsafe int ConfigurationLoadCredential(MsQuicSafeHandle configuration, QUIC_CREDENTIAL_CONFIG* config)
    {
        bool success = false;
        try
        {
            configuration.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->ConfigurationLoadCredential(configuration.QuicHandle, config);
            }
        }
        finally
        {
            if (success)
            {
                configuration.DangerousRelease();
            }
        }
    }

    public unsafe int ListenerOpen(MsQuicSafeHandle registration, delegate* unmanaged[Cdecl]<QUIC_HANDLE*, void*, QUIC_LISTENER_EVENT*, int> callback, void* context, QUIC_HANDLE** listener)
    {
        bool success = false;
        try
        {
            registration.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->ListenerOpen(registration.QuicHandle, callback, context, listener);
            }
        }
        finally
        {
            if (success)
            {
                registration.DangerousRelease();
            }
        }
    }

    public unsafe int ListenerStart(MsQuicSafeHandle listener, QUIC_BUFFER* alpnBuffers, uint alpnBuffersCount, QuicAddr* localAddress)
    {
        bool success = false;
        try
        {
            listener.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->ListenerStart(listener.QuicHandle, alpnBuffers, alpnBuffersCount, localAddress);
            }
        }
        finally
        {
            if (success)
            {
                listener.DangerousRelease();
            }
        }
    }

    public void ListenerStop(MsQuicSafeHandle listener)
    {
        bool success = false;
        try
        {
            listener.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                ApiTable->ListenerStop(listener.QuicHandle);
            }
        }
        finally
        {
            if (success)
            {
                listener.DangerousRelease();
            }
        }
    }

    public unsafe int ConnectionOpen(MsQuicSafeHandle registration, delegate* unmanaged[Cdecl]<QUIC_HANDLE*, void*, QUIC_CONNECTION_EVENT*, int> callback, void* context, QUIC_HANDLE** connection)
    {
        bool success = false;
        try
        {
            registration.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->ConnectionOpen(registration.QuicHandle, callback, context, connection);
            }
        }
        finally
        {
            if (success)
            {
                registration.DangerousRelease();
            }
        }
    }

    public void ConnectionShutdown(MsQuicSafeHandle connection, QUIC_CONNECTION_SHUTDOWN_FLAGS flags, ulong code)
    {
        bool success = false;
        try
        {
            connection.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                ApiTable->ConnectionShutdown(connection.QuicHandle, flags, code);
            }
        }
        finally
        {
            if (success)
            {
                connection.DangerousRelease();
            }
        }
    }

    public unsafe int ConnectionStart(MsQuicSafeHandle connection, MsQuicSafeHandle configuration, ushort family, sbyte* serverName, ushort serverPort)
    {
        bool connectionSuccess = false;
        bool configurationSuccess = false;
        try
        {
            connection.DangerousAddRef(ref connectionSuccess);
            configuration.DangerousAddRef(ref configurationSuccess);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->ConnectionStart(connection.QuicHandle, configuration.QuicHandle, family, serverName, serverPort);
            }
        }
        finally
        {
            if (connectionSuccess)
            {
                connection.DangerousRelease();
            }
            if (configurationSuccess)
            {
                configuration.DangerousRelease();
            }
        }
    }

    public int ConnectionSetConfiguration(MsQuicSafeHandle connection, MsQuicSafeHandle configuration)
    {
        bool connectionSuccess = false;
        bool configurationSuccess = false;
        try
        {
            connection.DangerousAddRef(ref connectionSuccess);
            configuration.DangerousAddRef(ref configurationSuccess);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->ConnectionSetConfiguration(connection.QuicHandle, configuration.QuicHandle);
            }
        }
        finally
        {
            if (connectionSuccess)
            {
                connection.DangerousRelease();
            }
            if (configurationSuccess)
            {
                configuration.DangerousRelease();
            }
        }
    }

    public unsafe int StreamOpen(MsQuicSafeHandle connection, QUIC_STREAM_OPEN_FLAGS flags, delegate* unmanaged[Cdecl]<QUIC_HANDLE*, void*, QUIC_STREAM_EVENT*, int> callback, void* context, QUIC_HANDLE** stream)
    {
        bool success = false;
        try
        {
            connection.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->StreamOpen(connection.QuicHandle, flags, callback, context, stream);
            }
        }
        finally
        {
            if (success)
            {
                connection.DangerousRelease();
            }
        }
    }

    public int StreamStart(MsQuicSafeHandle stream, QUIC_STREAM_START_FLAGS flags)
    {
        bool success = false;
        try
        {
            stream.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->StreamStart(stream.QuicHandle, flags);
            }
        }
        finally
        {
            if (success)
            {
                stream.DangerousRelease();
            }
        }
    }

    public int StreamShutdown(MsQuicSafeHandle stream, QUIC_STREAM_SHUTDOWN_FLAGS flags, ulong code)
    {
        bool success = false;
        try
        {
            stream.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->StreamShutdown(stream.QuicHandle, flags, code);
            }
        }
        finally
        {
            if (success)
            {
                stream.DangerousRelease();
            }
        }
    }

    public unsafe int StreamSend(MsQuicSafeHandle stream, QUIC_BUFFER* buffers, uint buffersCount, QUIC_SEND_FLAGS flags, void* context)
    {
        bool success = false;
        try
        {
            stream.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->StreamSend(stream.QuicHandle, buffers, buffersCount, flags, context);
            }
        }
        finally
        {
            if (success)
            {
                stream.DangerousRelease();
            }
        }
    }

    public void StreamReceiveComplete(MsQuicSafeHandle stream, ulong length)
    {
        bool success = false;
        try
        {
            stream.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                ApiTable->StreamReceiveComplete(stream.QuicHandle, length);
            }
        }
        finally
        {
            if (success)
            {
                stream.DangerousRelease();
            }
        }
    }

    public int StreamReceiveSetEnabled(MsQuicSafeHandle stream, byte enabled)
    {
        bool success = false;
        try
        {
            stream.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->StreamReceiveSetEnabled(stream.QuicHandle, enabled);
            }
        }
        finally
        {
            if (success)
            {
                stream.DangerousRelease();
            }
        }
    }

    public unsafe int DatagramSend(MsQuicSafeHandle connection, QUIC_BUFFER* buffers, uint buffersCount, QUIC_SEND_FLAGS flags, void* context)
    {
        bool success = false;
        try
        {
            connection.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->DatagramSend(connection.QuicHandle, buffers, buffersCount, flags, context);
            }
        }
        finally
        {
            if (success)
            {
                connection.DangerousRelease();
            }
        }
    }

    public int ConnectionResumptionTicketValidationComplete(MsQuicSafeHandle connection, byte result)
    {
        bool success = false;
        try
        {
            connection.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->ConnectionResumptionTicketValidationComplete(connection.QuicHandle, result);
            }
        }
        finally
        {
            if (success)
            {
                connection.DangerousRelease();
            }
        }
    }

    public int ConnectionCertificateValidationComplete(MsQuicSafeHandle connection, byte result, QUIC_TLS_ALERT_CODES alert)
    {
        bool success = false;
        try
        {
            connection.DangerousAddRef(ref success);
            // SAFETY: To be audited
            unsafe
            {
                return ApiTable->ConnectionCertificateValidationComplete(connection.QuicHandle, result, alert);
            }
        }
        finally
        {
            if (success)
            {
                connection.DangerousRelease();
            }
        }
    }
}
