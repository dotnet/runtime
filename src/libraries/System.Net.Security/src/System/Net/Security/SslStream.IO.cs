// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Security
{
    public partial class SslStream
    {
        internal readonly SslAuthenticationOptions _sslAuthenticationOptions = new SslAuthenticationOptions();
        internal new Stream InnerStream => base.InnerStream;
        private NestedState _nestedAuth;
        private bool _isRenego;
        private bool _isReAuthentication;

        private TlsFrameHelper.TlsFrameInfo _lastFrame;

        private object _handshakeLock => _sslAuthenticationOptions;
        private volatile TaskCompletionSource<bool>? _handshakeWaiter;

        private const int HandshakeTypeOffsetSsl2 = 2;                       // Offset of HelloType in Sslv2 and Unified frames
        private const int HandshakeTypeOffsetTls = 5;                        // Offset of HelloType in Sslv3 and TLS frames

        private const int UnknownTlsFrameLength = int.MaxValue;              // frame too short to determine length

        private bool _receivedEOF;

        // Used by Telemetry to ensure we log connection close exactly once
        private enum ConnectionStatus
        {
            NoHandshake = 0,
            HandshakeCompleted = 1, // connection opened
            Disposed = 2, // connection closed
        }

        private ConnectionStatus _connectionOpenedStatus;

        private void SetException(Exception e)
        {
            Debug.Assert(e != null, $"Expected non-null Exception to be passed to {nameof(SetException)}");

            _exception ??= ExceptionDispatchInfo.Capture(e);

            CloseContext();
        }

        //
        // This is to not depend on GC&SafeHandle class if the context is not needed anymore.
        //
        private void CloseInternal()
        {
            _exception = s_disposedSentinel;
            CloseContext();
            ReturnReadBufferIfIdle();

            if (NetSecurityTelemetry.Log.IsEnabled())
            {
                // Set the status to disposed. If it was opened before, log ConnectionClosed
                if (Interlocked.Exchange(ref _connectionOpenedStatus, ConnectionStatus.Disposed) == ConnectionStatus.HandshakeCompleted)
                {
                    NetSecurityTelemetry.Log.ConnectionClosed(GetSslProtocolInternal());
                }
            }
        }

        private void ReturnReadBufferIfIdle()
        {
            // Serialize cleanup attempts from repeated disposal calls.
            lock (_handshakeLock)
            {
                if (Interlocked.CompareExchange(ref _nestedRead, NestedState.StreamDisposed, NestedState.StreamNotInUse) != NestedState.StreamNotInUse)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref _nestedAuth, NestedState.StreamDisposed, NestedState.StreamNotInUse) != NestedState.StreamNotInUse)
                {
                    _nestedRead = NestedState.StreamNotInUse;
                    return;
                }

                if (_buffer.IsValid)
                {
                    _buffer.ReturnBuffer();
                }
                GC.SuppressFinalize(this);
            }
        }

        private void ReturnReadBufferIfDisposed()
        {
            if (Volatile.Read(ref _disposeState) != 0)
            {
                ReturnReadBufferIfIdle();
            }
        }

        //
        // This method assumes that a SSPI context is already in a good shape.
        // For example it is either a fresh context or already authenticated context that needs renegotiation.
        //
        private Task ProcessAuthenticationAsync(bool isAsync = false, CancellationToken cancellationToken = default)
        {
            ThrowIfExceptional();

            if (NetSecurityTelemetry.AnyTelemetryEnabled())
            {
                return ProcessAuthenticationWithTelemetryAsync(isAsync, cancellationToken);
            }
            else
            {
                return isAsync ?
                    ForceAuthenticationAsync<AsyncReadWriteAdapter>(IsServer, null, cancellationToken) :
                    ForceAuthenticationAsync<SyncReadWriteAdapter>(IsServer, null, cancellationToken);
            }
        }

        private async Task ProcessAuthenticationWithTelemetryAsync(bool isAsync, CancellationToken cancellationToken)
        {
            long startingTimestamp;
            if (NetSecurityTelemetry.Log.IsEnabled())
            {
                NetSecurityTelemetry.Log.HandshakeStart(IsServer, _sslAuthenticationOptions.TargetHost);
                startingTimestamp = Stopwatch.GetTimestamp();
            }
            else
            {
                startingTimestamp = 0;
            }

            Activity? activity = NetSecurityTelemetry.StartActivity(this);
            Exception? exception = null;
            try
            {
                Task task = isAsync ?
                    ForceAuthenticationAsync<AsyncReadWriteAdapter>(IsServer, null, cancellationToken) :
                    ForceAuthenticationAsync<SyncReadWriteAdapter>(IsServer, null, cancellationToken);

                await task.ConfigureAwait(false);

                if (startingTimestamp is not 0)
                {
                    // SslStream could already have been disposed at this point, in which case _connectionOpenedStatus == ConnectionStatus.Disposed
                    // Make sure that we increment the open connection counter only if it is guaranteed to be decremented in dispose/finalize
                    bool connectionOpen = Interlocked.CompareExchange(ref _connectionOpenedStatus, ConnectionStatus.HandshakeCompleted, ConnectionStatus.NoHandshake) == ConnectionStatus.NoHandshake;
                    SslProtocols protocol = GetSslProtocolInternal();
                    NetSecurityTelemetry.Log.HandshakeCompleted(protocol, startingTimestamp, connectionOpen);
                }
            }
            catch (Exception ex)
            {
                exception = ex;
                if (startingTimestamp is not 0)
                {
                    NetSecurityTelemetry.Log.HandshakeFailed(IsServer, startingTimestamp, ex.Message);
                }

                throw;
            }
            finally
            {
                NetSecurityTelemetry.StopActivity(activity, exception, this);
            }
        }

        //
        // This is used to reply on re-handshake when received SEC_I_RENEGOTIATE on Read().
        //
        private async Task ReplyOnReAuthenticationAsync<TIOAdapter>(byte[]? buffer, CancellationToken cancellationToken)
            where TIOAdapter : IReadWriteAdapter
        {
            _isReAuthentication = true;
            try
            {
                await ForceAuthenticationAsync<TIOAdapter>(receiveFirst: false, buffer, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _isReAuthentication = false;
                _handshakeWaiter!.SetResult(true);
                _handshakeWaiter = null;
            }
        }

        // This will initiate renegotiation or PHA for Tls1.3
        private async Task RenegotiateAsync<TIOAdapter>(CancellationToken cancellationToken)
            where TIOAdapter : IReadWriteAdapter
        {
            NestedState authState = Interlocked.CompareExchange(ref _nestedAuth, NestedState.StreamInUse, NestedState.StreamNotInUse);
            if (authState != NestedState.StreamNotInUse)
            {
                ObjectDisposedException.ThrowIf(authState == NestedState.StreamDisposed, this);
                throw new InvalidOperationException(SR.Format(SR.net_io_invalidnestedcall, "authenticate"));
            }

            if (Interlocked.CompareExchange(ref _nestedRead, NestedState.StreamInUse, NestedState.StreamNotInUse) != NestedState.StreamNotInUse)
            {
                ObjectDisposedException.ThrowIf(_nestedRead == NestedState.StreamDisposed, this);
                throw new NotSupportedException(SR.Format(SR.net_io_invalidnestedcall, "read"));
            }

            if (Interlocked.Exchange(ref _nestedWrite, NestedState.StreamInUse) != NestedState.StreamNotInUse)
            {
                _nestedRead = NestedState.StreamNotInUse;
                throw new NotSupportedException(SR.Format(SR.net_io_invalidnestedcall, "write"));
            }

            ProtocolToken token = default;
            token.RentBuffer = true;
            try
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
                ThrowIfExceptionalOrNotAuthenticated();

                if (_buffer.ActiveLength > 0)
                {
                    throw new InvalidOperationException(SR.net_ssl_renegotiate_buffer);
                }

                _sslAuthenticationOptions.RemoteCertRequired = true;
                _isRenego = true;


                token = Renegotiate();

                if (token.Size > 0)
                {
                    await TIOAdapter.WriteAsync(InnerStream, token.AsMemory(), cancellationToken).ConfigureAwait(false);
                    await TIOAdapter.FlushAsync(InnerStream, cancellationToken).ConfigureAwait(false);
                }

                token.ReleasePayload();

                if (token.Status.ErrorCode != SecurityStatusPalErrorCode.OK)
                {
                    if (token.Status.ErrorCode == SecurityStatusPalErrorCode.NoRenegotiation)
                    {
                        // Peer does not want to renegotiate. That should keep session usable.
                        return;
                    }

                    throw SslStreamPal.GetException(token.Status);
                }

                do
                {
                    int frameSize = await ReceiveHandshakeFrameAsync<TIOAdapter>(cancellationToken).ConfigureAwait(false);
                    token = ProcessTlsFrame(frameSize);

                    if (token.Size > 0)
                    {
                        await TIOAdapter.WriteAsync(InnerStream, token.AsMemory(), cancellationToken).ConfigureAwait(false);
                        await TIOAdapter.FlushAsync(InnerStream, cancellationToken).ConfigureAwait(false);
                    }
                    token.ReleasePayload();
                }
                while (token.Status.ErrorCode == SecurityStatusPalErrorCode.ContinueNeeded);

                if (token.Failed)
                {
                    Exception? exception = token.GetException();
                    if (exception is not AuthenticationException)
                    {
                        exception = new AuthenticationException(SR.net_auth_SSPI, exception);
                    }

                    // Any alert in the failed token has already been sent to the peer.
                    SendAuthResetSignal(default, ExceptionDispatchInfo.Capture(exception));
                }

                CompleteHandshake(_sslAuthenticationOptions);
            }
            finally
            {
                if (_buffer.ActiveLength == 0)
                {
                    _buffer.ReturnBuffer();
                }

                token.ReleasePayload();

                _nestedRead = NestedState.StreamNotInUse;
                _nestedWrite = NestedState.StreamNotInUse;
                _isRenego = false;
                // We will not release _nestedAuth at this point to prevent another renegotiation attempt.
            }
        }

        // reAuthenticationData is only used on Windows in case of renegotiation.
        private async Task ForceAuthenticationAsync<TIOAdapter>(bool receiveFirst, byte[]? reAuthenticationData, CancellationToken cancellationToken)
            where TIOAdapter : IReadWriteAdapter
        {
            bool handshakeCompleted = false;
            ProtocolToken token = default;

            token.RentBuffer = true;

            if (reAuthenticationData == null)
            {
                // prevent nesting only when authentication functions are called explicitly. e.g. handle renegotiation transparently.
                NestedState authState = Interlocked.CompareExchange(ref _nestedAuth, NestedState.StreamInUse, NestedState.StreamNotInUse);
                if (authState != NestedState.StreamNotInUse)
                {
                    ObjectDisposedException.ThrowIf(authState == NestedState.StreamDisposed, this);
                    throw new InvalidOperationException(SR.Format(SR.net_io_invalidnestedcall, "authenticate"));
                }
            }
            try
            {
                if (reAuthenticationData == null)
                {
                    ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
                }

#if TARGET_APPLE
                if (SslStreamPal.ShouldUseAsyncSecurityContext(_sslAuthenticationOptions))
                {
                    byte[]? dummy = null;
                    if (_sslAuthenticationOptions.IsClient)
                    {
                        AcquireClientCredentials(ref dummy, true);
                    }
                    else if (_sslAuthenticationOptions.ServerCertSelectionDelegate is null &&
                             _sslAuthenticationOptions.CertSelectionDelegate is { } certSelectionDelegate)
                    {
                        // Match legacy SecureTransport PAL: when CertSelectionDelegate is
                        // configured and returns null, surface NotSupportedException
                        // instead of timing out the handshake.
                        var tempCollection = new X509CertificateCollection();
                        if (_sslAuthenticationOptions.CertificateContext?.TargetCertificate is X509Certificate2 ctx)
                        {
                            tempCollection.Add(ctx);
                        }
                        X509Certificate? selected = certSelectionDelegate(this, string.Empty, tempCollection, null, Array.Empty<string>());
                        if (selected is null)
                        {
                            throw new NotSupportedException(SR.net_ssl_io_no_server_cert);
                        }
                    }

                    Task<Exception?> handshakeTask = SslStreamPal.AsyncHandshakeAsync(ref _securityContext, this, cancellationToken);
                    await TIOAdapter.WaitAsync(handshakeTask).ConfigureAwait(false);
                    if (await handshakeTask.ConfigureAwait(false) is Exception ex)
                    {
                        if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, ex, "Async handshake failed");
                        if (ex is ArgumentException or IOException)
                        {
                            throw ex;
                        }
                        throw new AuthenticationException(SR.net_auth_SSPI, ex);
                    }

                    CompleteHandshake(_sslAuthenticationOptions);
                    return;
                }
                else
                {
                    _sslAuthenticationOptions.ForceSyncPal = true;
                }
#endif // TARGET_APPLE

                if (!receiveFirst)
                {
                    token = NextMessage(reAuthenticationData, out int consumed);
                    Debug.Assert(consumed == (reAuthenticationData?.Length ?? 0));

                    if (token.Size > 0)
                    {
                        Debug.Assert(token.Payload != null);
                        await TIOAdapter.WriteAsync(InnerStream, new ReadOnlyMemory<byte>(token.Payload!, 0, token.Size), cancellationToken).ConfigureAwait(false);
                        await TIOAdapter.FlushAsync(InnerStream, cancellationToken).ConfigureAwait(false);
                        if (NetEventSource.Log.IsEnabled())
                            NetEventSource.Log.SentFrame(this, token.Payload);
                    }

                    token.ReleasePayload();

                    if (token.Failed)
                    {
                        // tracing done in NextMessage()
                        throw new AuthenticationException(SR.net_auth_SSPI, token.GetException());
                    }
                    else if (token.Status.ErrorCode == SecurityStatusPalErrorCode.OK)
                    {
                        // We can finish renegotiation without doing any read.
                        handshakeCompleted = true;
                    }
                }

                if (!handshakeCompleted)
                {
                    _buffer.EnsureAvailableSpace(InitialHandshakeBufferSize);
                }

                while (!handshakeCompleted)
                {
                    int frameSize = await ReceiveHandshakeFrameAsync<TIOAdapter>(cancellationToken).ConfigureAwait(false);
                    token = ProcessTlsFrame(frameSize);

                    ReadOnlyMemory<byte> payload = default;
                    if (token.Size > 0)
                    {
                        payload = token.AsMemory();
                    }
                    else if (token.Failed && (_lastFrame.Header.Type == TlsContentType.Handshake || _lastFrame.Header.Type == TlsContentType.ChangeCipherSpec))
                    {
                        // If we failed without OS sending out alert, inject one here to be consistent across platforms.
                        payload = TlsFrameHelper.CreateAlertFrame(_lastFrame.Header.Version, TlsAlertDescription.ProtocolVersion);
                    }

                    if (!payload.IsEmpty)
                    {
                        // If there is message send it out even if call failed. It may contain TLS Alert.
                        await TIOAdapter.WriteAsync(InnerStream, payload, cancellationToken).ConfigureAwait(false);
                        await TIOAdapter.FlushAsync(InnerStream, cancellationToken).ConfigureAwait(false);

                        if (NetEventSource.Log.IsEnabled())
                            NetEventSource.Log.SentFrame(this, payload.Span);
                    }

                    token.ReleasePayload();

                    if (token.Failed)
                    {
                        if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, token.Status);

                        if (_lastFrame.Header.Type == TlsContentType.Alert && _lastFrame.AlertDescription != TlsAlertDescription.CloseNotify &&
                                 token.Status.ErrorCode == SecurityStatusPalErrorCode.IllegalMessage)
                        {
                            // Improve generic message and show details if we failed because of TLS Alert.
                            throw new AuthenticationException(SR.Format(SR.net_auth_tls_alert, _lastFrame.AlertDescription.ToString()), token.GetException());
                        }

                        if (token.Status.ErrorCode == SecurityStatusPalErrorCode.CertValidationFailed && token.GetException() is Exception certException)
                        {
                            // The cert-validation path carries the user-visible exception directly;
                            // throw it without wrapping to preserve parity with the SendAuthResetSignal
                            // path used after handshake completion on all platforms.
                            ExceptionDispatchInfo.Throw(certException);
                        }

                        throw new AuthenticationException(SR.net_auth_SSPI, token.GetException());
                    }
                    else if (token.Status.ErrorCode == SecurityStatusPalErrorCode.OK)
                    {
                        // We can finish renegotiation without doing any read.
                        handshakeCompleted = true;
                    }
                }

                CompleteHandshake(_sslAuthenticationOptions);
            }
            finally
            {
                if (reAuthenticationData == null)
                {
                    _isRenego = false;
                    _nestedAuth = NestedState.StreamNotInUse;
                }

                token.ReleasePayload();

                // reset the cached flag which has potentially outdated value.
                _localClientCertificateUsed = -1;

                if (reAuthenticationData is null)
                {
                    ReturnReadBufferIfDisposed();
                }
            }

#pragma warning disable SYSLIB0058 // Use NegotiatedCipherSuite.
            if (NetEventSource.Log.IsEnabled())
                NetEventSource.Log.SspiSelectedCipherSuite(nameof(ForceAuthenticationAsync),
                                                                    SslProtocol,
                                                                    CipherAlgorithm,
                                                                    CipherStrength,
                                                                    HashAlgorithm,
                                                                    HashStrength,
                                                                    KeyExchangeAlgorithm,
                                                                    KeyExchangeStrength);
#pragma warning restore SYSLIB0058 // Use NegotiatedCipherSuite.
        }

        // This method will make sure we have at least one full TLS frame buffered.
        private async ValueTask<int> ReceiveHandshakeFrameAsync<TIOAdapter>(CancellationToken cancellationToken)
            where TIOAdapter : IReadWriteAdapter
        {
            int frameSize = await EnsureFullTlsFrameAsync<TIOAdapter>(cancellationToken, InitialHandshakeBufferSize).ConfigureAwait(false);

            if (frameSize == 0)
            {
                // We expect to receive at least one frame
                throw new IOException(SR.net_io_eof);
            }

#pragma warning disable CS0618
            int handshakeTypeOffset = _lastFrame.Header.Version == SslProtocols.Ssl2 ? HandshakeTypeOffsetSsl2 : HandshakeTypeOffsetTls;
#pragma warning restore CS0618

            // At this point, we have at least one TLS frame.
            switch (_lastFrame.Header.Type)
            {
                case TlsContentType.Alert:
                    if (TlsFrameHelper.TryGetFrameInfo(_buffer.EncryptedReadOnlySpan, ref _lastFrame))
                    {
                        if (NetEventSource.Log.IsEnabled() && _lastFrame.AlertDescription != TlsAlertDescription.CloseNotify) NetEventSource.Error(this, $"Received TLS alert {_lastFrame.AlertDescription}");
                    }
                    break;
                case TlsContentType.Handshake:
                    if (frameSize <= handshakeTypeOffset)
                    {
                        throw new IOException(SR.net_ssl_io_frame);
                    }

                    if (!_isRenego && _buffer.EncryptedReadOnlySpan[handshakeTypeOffset] == (byte)TlsHandshakeType.ClientHello &&
                        _sslAuthenticationOptions!.IsServer) // guard against malicious endpoints. We should not see ClientHello on client.
                    {
                        TlsFrameHelper.ProcessingOptions options = TlsFrameHelper.ProcessingOptions.ServerName;

                        if (OperatingSystem.IsMacOS() && _sslAuthenticationOptions.IsServer)
                        {
                            // macOS cannot process ALPN on server at the moment.
                            // We fallback to our own process similar to SNI bellow.
                            // This will allocate.
                            options |= TlsFrameHelper.ProcessingOptions.RawApplicationProtocol;
                        }

                        if (NetEventSource.Log.IsEnabled())
                        {
                            options |= TlsFrameHelper.ProcessingOptions.ApplicationProtocol | TlsFrameHelper.ProcessingOptions.Versions;
                        }

                        if (_sslAuthenticationOptions.ServerOptionDelegate != null)
                        {
                            // We need to process supported versions extension to pass it to user callback.
                            options |= TlsFrameHelper.ProcessingOptions.Versions;
                        }

                        // Process SNI from Client Hello message
                        if (!TlsFrameHelper.TryGetFrameInfo(_buffer.EncryptedReadOnlySpan, ref _lastFrame, options))
                        {
                            if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, $"Failed to parse TLS hello.");
                        }

                        if (_lastFrame.HandshakeType == TlsHandshakeType.ClientHello)
                        {
                            // SNI if it exist. Even if we could not parse the hello, we can fall-back to default certificate.
                            if (_lastFrame.TargetName != null)
                            {
                                _sslAuthenticationOptions.TargetHost = _lastFrame.TargetName;
                            }

                            if (_sslAuthenticationOptions.ServerOptionDelegate != null)
                            {
                                SslServerAuthenticationOptions userOptions =
                                    await _sslAuthenticationOptions.ServerOptionDelegate(this, new SslClientHelloInfo(_sslAuthenticationOptions.TargetHost, _lastFrame.SupportedVersions),
                                        _sslAuthenticationOptions.UserState, cancellationToken).ConfigureAwait(false);
                                _sslAuthenticationOptions.UpdateOptions(userOptions);
                            }
                        }

                        if (NetEventSource.Log.IsEnabled())
                        {
                            NetEventSource.Log.ReceivedFrame(this, _lastFrame);
                        }
                    }
                    break;
                case TlsContentType.AppData:
                    // TLS1.3 it is not possible to distinguish between late Handshake and Application Data
                    if (_isRenego && SslProtocol != SslProtocols.Tls13)
                    {
                        throw new InvalidOperationException(SR.net_ssl_renegotiate_data);
                    }
                    break;

            }

            // Per TLS spec, the first message from the client must be ClientHello.
            // If we are the server and haven't started the security context yet
            // (_securityContext == null), reject any frame that is not a ClientHello.
            if (_sslAuthenticationOptions!.IsServer && _securityContext == null)
            {
                bool isClientHello = _lastFrame.Header.Type == TlsContentType.Handshake &&
                    _buffer.EncryptedReadOnlySpan[handshakeTypeOffset] == (byte)TlsHandshakeType.ClientHello;
                if (!isClientHello)
                {
                    throw new AuthenticationException(SR.net_ssl_io_frame);
                }
            }

            return frameSize;
        }

        // Calls crypto on received data. No IO inside.
        private ProtocolToken ProcessTlsFrame(int frameSize)
        {
            Debug.Assert(frameSize > 0);

            int chunkSize = frameSize;

            ReadOnlySpan<byte> availableData = _buffer.EncryptedReadOnlySpan;

            // Often more TLS messages fit into same packet. Get as many complete frames as we can.
            while (availableData.Length - chunkSize > TlsFrameHelper.HeaderSize)
            {
                TlsFrameHeader nextHeader = default;

                // we should always have at least TlsFrameHelper.HeaderSize bytes left, so
                // if TryGetFrameHeader fails, it means the frame is malformed and we should not continue processing.
                if (!TlsFrameHelper.TryGetFrameHeader(availableData.Slice(chunkSize), ref nextHeader))
                {
                    if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, "invalid TLS frame size");
                    throw new AuthenticationException(SR.net_frame_read_size);
                }

                frameSize = nextHeader.Length;

                // Can process more handshake frames in single step or during TLS1.3 post-handshake auth, but we should
                // avoid processing too much so as to preserve API boundary between handshake and I/O.
                if ((nextHeader.Type != TlsContentType.Handshake && nextHeader.Type != TlsContentType.ChangeCipherSpec) && !_isRenego || frameSize > availableData.Length - chunkSize)
                {
                    // We don't have full frame left or we already have app data which needs to be processed by decrypt.
                    break;
                }

                Debug.Assert(frameSize > 0);
                chunkSize += frameSize;
            }

            ProtocolToken token = NextMessage(availableData.Slice(0, chunkSize), out int consumed);
            _buffer.DiscardEncrypted(consumed);
            return token;
        }

        //
        //  This is to reset auth state on remote side.
        //  If this write succeeds we will allow auth retrying.
        //
        private void SendAuthResetSignal(ReadOnlySpan<byte> alert, ExceptionDispatchInfo exception)
        {
            SetException(exception.SourceException);

            if (alert.Length == 0)
            {
                //
                // We don't have an alert to send so cannot retry and fail prematurely.
                //
                exception.Throw();
            }

            InnerStream.Write(alert);

            exception.Throw();
        }

        // - Loads the channel parameters
        // - Optionally verifies the Remote Certificate
        // - Sets HandshakeCompleted flag
        // - Sets the guarding event if other thread is waiting for
        //   handshake completion
        //
        // - Returns false if failed to verify the Remote Cert
        //
        private bool CompleteHandshake(ref ProtocolToken alertToken, out SslPolicyErrors sslPolicyErrors, out X509ChainStatusFlags chainStatus)
        {
            ProcessHandshakeSuccess();

            if (_nestedAuth != NestedState.StreamInUse)
            {
                if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, $"Ignoring unsolicited renegotiated certificate.");
                // ignore certificates received outside of handshake or requested renegotiation.
                sslPolicyErrors = SslPolicyErrors.None;
                chainStatus = X509ChainStatusFlags.NoError;
                return true;
            }

#if TARGET_ANDROID
            // On Android, the remote certificate verification can be invoked from Java TrustManager's callback
            // during the handshake process. If that has occurred, we shouldn't run the validation again and
            // return the existing validation result.
            //
            // The Java TrustManager callback is called only when the peer has a certificate. It's possible that
            // the peer didn't provide any certificate (for example when the peer is the client) and the validation
            // result hasn't been set. In that case we still need to run the verification at this point.
            if (TryGetRemoteCertificateValidationResult(out sslPolicyErrors, out chainStatus, ref alertToken, out bool isValid))
            {
                _handshakeCompleted = isValid;
                return isValid;
            }
#endif

            sslPolicyErrors = SslPolicyErrors.None;
#pragma warning disable CS0162 // unreachable code on some platforms
            if (!SslStreamPal.CertValidationInCallback)
            {
                if (!VerifyRemoteCertificate(_sslAuthenticationOptions.CertificateContext?.Trust, ref alertToken, ref sslPolicyErrors, out chainStatus))
                {
                    _handshakeCompleted = false;
                    return false;
                }
            }
            else if (_remoteCertificate is null)
            {
                // CertVerifyCallback was not called during the handshake. This happens when:
                // 1. The session was resumed — the cert is available from the SSL handle
                //    but OpenSSL skips the verify callback.
                // 2. The peer didn't provide a certificate at all.
                // In both cases, run VerifyRemoteCertificate to invoke the user's callback
                // and perform full validation.
                if (!VerifyRemoteCertificate(_sslAuthenticationOptions.CertificateContext?.Trust, ref alertToken, ref sslPolicyErrors, out chainStatus))
                {
                    _handshakeCompleted = false;
                    return false;
                }
            }
            else
            {
                chainStatus = X509ChainStatusFlags.NoError;
            }
#pragma warning restore CS0162 // unreachable code on some platforms

            _handshakeCompleted = true;
            return true;
        }

        private void CompleteHandshake(SslAuthenticationOptions sslAuthenticationOptions)
        {
            ProtocolToken alertToken = default;
            if (!CompleteHandshake(ref alertToken, out SslPolicyErrors sslPolicyErrors, out X509ChainStatusFlags chainStatus))
            {
                SendAuthResetSignal(new ReadOnlySpan<byte>(alertToken.Payload), ExceptionDispatchInfo.Capture(CreateCertificateValidationException(sslAuthenticationOptions, sslPolicyErrors, chainStatus)));
            }
        }

        internal static Exception CreateCertificateValidationException(SslAuthenticationOptions options, SslPolicyErrors sslPolicyErrors, X509ChainStatusFlags chainStatus)
        {
            if (options.CertValidationDelegate != null)
            {
                // there may be some chain errors but the decision was made by custom callback. Details should be tracing if enabled.
                return ExceptionDispatchInfo.SetCurrentStackTrace(new AuthenticationException(SR.net_ssl_io_cert_custom_validation, null));
            }
            else if (sslPolicyErrors == SslPolicyErrors.RemoteCertificateChainErrors && chainStatus != X509ChainStatusFlags.NoError)
            {
                // We failed only because of chain and we have some insight.
                return ExceptionDispatchInfo.SetCurrentStackTrace(new AuthenticationException(SR.Format(SR.net_ssl_io_cert_chain_validation, chainStatus), null));
            }
            else
            {
                // Simple add sslPolicyErrors as crude info.
                return ExceptionDispatchInfo.SetCurrentStackTrace(new AuthenticationException(SR.Format(SR.net_ssl_io_cert_validation, sslPolicyErrors), null));
            }
        }

        private async ValueTask WriteAsyncChunked<TIOAdapter>(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
            where TIOAdapter : IReadWriteAdapter
        {
            do
            {
                int chunkBytes = Math.Min(buffer.Length, MaxDataSize);
                await WriteSingleChunk<TIOAdapter>(buffer.Slice(0, chunkBytes), cancellationToken).ConfigureAwait(false);
                buffer = buffer.Slice(chunkBytes);
            } while (buffer.Length != 0);
        }

        private ValueTask WriteSingleChunk<TIOAdapter>(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
            where TIOAdapter : IReadWriteAdapter
        {
            ProtocolToken token;
            while (true)
            {
                token = EncryptData(buffer);
                // TryAgain should be rare, when renegotiation happens exactly when we want to write.
                if (token.Status.ErrorCode != SecurityStatusPalErrorCode.TryAgain)
                {
                    break;
                }

                // We failed to encrypt because renegotiation is pending.
                TaskCompletionSource<bool>? waiter = _handshakeWaiter;
                if (waiter != null)
                {
                    Task waiterTask = TIOAdapter.WaitAsync(waiter);
                    // We finished synchronously waiting for renegotiation. We can try again immediately.
                    if (waiterTask.IsCompletedSuccessfully)
                    {
                        continue;
                    }

                    // We need to wait asynchronously as well as for the write when EncryptData is finished.
                    return WaitAndWriteAsync(buffer, waiterTask, cancellationToken);
                }
            }

            if (token.Status.ErrorCode != SecurityStatusPalErrorCode.OK)
            {
                token.ReleasePayload();
                return ValueTask.FromException(ExceptionDispatchInfo.SetCurrentStackTrace(new IOException(SR.net_io_encrypt, SslStreamPal.GetException(token.Status))));
            }

            ValueTask t = TIOAdapter.WriteAsync(InnerStream, token.AsMemory(), cancellationToken);
            if (t.IsCompletedSuccessfully)
            {
                token.ReleasePayload();
                return t;
            }
            else
            {
                return CompleteWriteAsync(t, token);
            }

            async ValueTask WaitAndWriteAsync(ReadOnlyMemory<byte> buffer, Task waitTask, CancellationToken cancellationToken)
            {
                ProtocolToken token = default;
                try
                {
                    // Wait for renegotiation to finish.
                    await waitTask.ConfigureAwait(false);

                    token = EncryptData(buffer);
                    if (token.Status.ErrorCode == SecurityStatusPalErrorCode.TryAgain)
                    {
                        // Call WriteSingleChunk() recursively to avoid code duplication.
                        // This should be extremely rare in cases when second renegotiation happens concurrently with Write.
                        await WriteSingleChunk<TIOAdapter>(buffer, cancellationToken).ConfigureAwait(false);
                    }
                    else if (token.Status.ErrorCode == SecurityStatusPalErrorCode.OK)
                    {
                        await TIOAdapter.WriteAsync(InnerStream, token.AsMemory(), cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        throw new IOException(SR.net_io_encrypt, SslStreamPal.GetException(token.Status));
                    }
                }
                finally
                {
                    token.ReleasePayload();
                }
            }

            static async ValueTask CompleteWriteAsync(ValueTask writeTask, ProtocolToken token)
            {
                try
                {
                    await writeTask.ConfigureAwait(false);
                }
                finally
                {
                    token.ReleasePayload();
                }
            }
        }

        ~SslStream()
        {
            Dispose(disposing: false);
        }

        private void ReturnReadBufferIfEmpty()
        {
            if (_buffer.ActiveLength == 0)
            {
                _buffer.ReturnBuffer();
            }
        }

        private bool HaveFullTlsFrame(out int frameSize)
        {
            frameSize = GetFrameSize(_buffer.EncryptedReadOnlySpan);
            return _buffer.EncryptedLength >= frameSize;
        }

        [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
        [RuntimeAsyncMethodGeneration(false)]
        private async ValueTask<int> EnsureFullTlsFrameAsync<TIOAdapter>(CancellationToken cancellationToken, int estimatedSize)
            where TIOAdapter : IReadWriteAdapter
        {
            if (HaveFullTlsFrame(out int frameSize))
            {
                return frameSize;
            }

            await TIOAdapter.ReadAsync(InnerStream, Memory<byte>.Empty, cancellationToken).ConfigureAwait(false);

            // If we don't have enough data to determine the frame size, use the provided estimate
            // (e.g. a full TLS frame for reads, and a somewhat shorter frame for handshake / renegotiation).
            // If we do know the frame size, ensure we have space for the whole frame.
            _buffer.EnsureAvailableSpace(frameSize == UnknownTlsFrameLength ?
                estimatedSize :
                frameSize - _buffer.EncryptedLength);

            while (_buffer.EncryptedLength < frameSize)
            {
                // there should be space left to read into
                Debug.Assert(_buffer.AvailableLength > 0, "_buffer.AvailableBytes > 0");

                // We either don't have full frame or we don't have enough data to even determine the size.
                int bytesRead = await TIOAdapter.ReadAsync(InnerStream, _buffer.AvailableMemory, cancellationToken).ConfigureAwait(false);
                if (bytesRead == 0)
                {
                    if (_buffer.EncryptedLength != 0)
                    {
                        // we got EOF in middle of TLS frame. Treat that as error.
                        throw new IOException(SR.net_io_eof);
                    }

                    return 0;
                }

                _buffer.Commit(bytesRead);
                if (frameSize == UnknownTlsFrameLength && _buffer.EncryptedLength >= TlsFrameHelper.HeaderSize)
                {
                    // recalculate frame size if needed e.g. we could not get it before.
                    frameSize = GetFrameSize(_buffer.EncryptedReadOnlySpan);
                    _buffer.EnsureAvailableSpace(frameSize - _buffer.EncryptedLength);
                }
            }

            return frameSize;
        }

        [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
        [RuntimeAsyncMethodGeneration(false)]
        private async ValueTask<int> ReadAsyncInternal<TIOAdapter>(Memory<byte> buffer, CancellationToken cancellationToken)
            where TIOAdapter : IReadWriteAdapter
        {
            // Throw first if we already have exception.
            // Check for disposal is not atomic so we will check again below.
            ThrowIfExceptionalOrNotAuthenticated();

            if (Interlocked.CompareExchange(ref _nestedRead, NestedState.StreamInUse, NestedState.StreamNotInUse) != NestedState.StreamNotInUse)
            {
                ObjectDisposedException.ThrowIf(_nestedRead == NestedState.StreamDisposed, this);
                throw new NotSupportedException(SR.Format(SR.net_io_invalidnestedcall, "read"));
            }

            try
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);

#if TARGET_APPLE
                if (SslStreamPal.IsAsyncSecurityContext(_securityContext!))
                {
                    ValueTask<int> task = SslStreamPal.AsyncReadAsync(_securityContext!, buffer, cancellationToken);
                    return await TIOAdapter.WaitAsync(task).ConfigureAwait(false);
                }
#endif // TARGET_APPLE

                int processedLength = 0;
                int nextTlsFrameLength = UnknownTlsFrameLength;

                if (_buffer.DecryptedLength != 0)
                {
                    processedLength = CopyDecryptedData(buffer);
                    if (processedLength == buffer.Length || !HaveFullTlsFrame(out nextTlsFrameLength))
                    {
                        // We either filled whole buffer or used all buffered frames.
                        return processedLength;
                    }

                    buffer = buffer.Slice(processedLength);
                }

                if (_receivedEOF && nextTlsFrameLength == UnknownTlsFrameLength)
                {
                    // there should be no frames waiting for processing
                    Debug.Assert(_buffer.EncryptedLength == 0);
                    // We received close_notify during a previous read.
                    return 0;
                }

                Debug.Assert(_buffer.DecryptedLength == 0);

                while (true)
                {
                    int payloadBytes = await EnsureFullTlsFrameAsync<TIOAdapter>(cancellationToken, ReadBufferSize).ConfigureAwait(false);
                    if (payloadBytes == 0)
                    {
                        throw new EndOfStreamException(SR.net_io_eof);
                    }

                    // Pass the user buffer to DecryptData so PALs that support it can decrypt directly
                    // into the destination, avoiding a CopyDecryptedData memcpy. When the renegotiate
                    // path is in flight we suppress the direct path by passing an empty span - the PAL
                    // will fall back to in-place decrypt and the existing CopyDecryptedData path runs.
                    Span<byte> destination = _handshakeWaiter == null ? buffer.Span : default;
                    SecurityStatusPal status = DecryptData(payloadBytes, destination, out int directWritten);

                    if (status.ErrorCode != SecurityStatusPalErrorCode.OK)
                    {
                        byte[]? extraBuffer = null;
                        if (_buffer.DecryptedLength != 0)
                        {
                            extraBuffer = new byte[_buffer.DecryptedLength];
                            _buffer.DecryptedSpan.CopyTo(extraBuffer);

                            _buffer.Discard(_buffer.DecryptedLength);
                        }

                        if (NetEventSource.Log.IsEnabled())
                            NetEventSource.Info(null, $"***Processing an error Status = {status}");

                        if (status.ErrorCode == SecurityStatusPalErrorCode.Renegotiate)
                        {
                            // We determined above that we will not process it.
                            if (_handshakeWaiter == null)
                            {
                                throw new IOException(SR.net_ssl_io_renego);
                            }
                            await ReplyOnReAuthenticationAsync<TIOAdapter>(extraBuffer, cancellationToken).ConfigureAwait(false);
                        }
                        else if (status.ErrorCode == SecurityStatusPalErrorCode.ContextExpired)
                        {
                            _receivedEOF = true;
                            break;
                        }
                        else
                        {
                            throw new IOException(SR.net_io_decrypt, SslStreamPal.GetException(status));
                        }
                    }

                    if (directWritten > 0)
                    {
                        processedLength += directWritten;
                        buffer = buffer.Slice(directWritten);
                        if (buffer.IsEmpty)
                        {
                            break;
                        }
                    }
                    else if (_buffer.DecryptedLength > 0)
                    {
                        // This will either copy data from rented buffer or adjust final buffer as needed.
                        // In both cases _decryptedBytesOffset and _decryptedBytesCount will be updated as needed.
                        int copyLength = CopyDecryptedData(buffer);
                        processedLength += copyLength;
                        if (copyLength == buffer.Length)
                        {
                            // We have more decrypted data after we filled provided buffer.
                            break;
                        }

                        buffer = buffer.Slice(copyLength);
                    }

                    if (processedLength == 0)
                    {
                        // We did not get any real data so far.
                        continue;
                    }

                    if (!HaveFullTlsFrame(out payloadBytes))
                    {
                        // We don't have another frame to process but we have some data to return to caller.
                        break;
                    }

                    TlsFrameHelper.TryGetFrameHeader(_buffer.EncryptedReadOnlySpan, ref _lastFrame.Header);
                    if (_lastFrame.Header.Type != TlsContentType.AppData)
                    {
                        // Alerts, handshake and anything else will be processed separately.
                        // This may not be necessary but it improves compatibility with older versions.
                        break;
                    }
                }

                return processedLength;
            }
            catch (Exception e)
            {
                if (e is IOException || (e is OperationCanceledException && cancellationToken.IsCancellationRequested))
                {
                    throw;
                }

                throw new IOException(SR.net_io_read, e);
            }
            finally
            {
                ReturnReadBufferIfEmpty();
                _nestedRead = NestedState.StreamNotInUse;
                ReturnReadBufferIfDisposed();
            }
        }

        private async ValueTask TryShutdownOnDisposeAsync<TIOAdapter>()
            where TIOAdapter : IReadWriteAdapter
        {
            try
            {
                // A timed-out write cannot be stopped on an arbitrary stream. Don't start one on a transport the caller will reuse.
                if (!LeaveInnerStreamOpen && IsAuthenticated && !_shutdown)
                {
                    Task shutdownTask = Task.Run(() => ShutdownAsyncInternal<TIOAdapter>(isDisposing: true).AsTask());
                    try
                    {
                        await shutdownTask.WaitAsync(s_disposeShutdownTimeout).ConfigureAwait(false);
                    }
                    catch (TimeoutException)
                    {
                        // A stream write may outlive the timeout; observe any fault it eventually produces.
                        _ = shutdownTask.ContinueWith(
                            static task => { _ = task.Exception; },
                            CancellationToken.None,
                            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                            TaskScheduler.Default);
                        throw;
                    }
                }
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or NotSupportedException or OperationCanceledException
                or TimeoutException or Win32Exception or CryptographicException or AuthenticationException
#if TARGET_APPLE
                or Interop.AppleCrypto.SslException
#elif TARGET_ANDROID
                or Interop.AndroidCrypto.SslException
#elif !TARGET_WINDOWS
                or Interop.OpenSsl.SslException
#endif
                )
            {
                if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, e);
            }
        }

        private async ValueTask ShutdownAsyncInternal<TIOAdapter>(bool isDisposing)
            where TIOAdapter : IReadWriteAdapter
        {
            if (Interlocked.CompareExchange(ref _nestedWrite, NestedState.StreamInUse, NestedState.StreamNotInUse) != NestedState.StreamNotInUse)
            {
                if (isDisposing)
                {
                    return;
                }

                throw new NotSupportedException(SR.Format(SR.net_io_invalidnestedcall, "write"));
            }

            ProtocolToken token = default;
#if TARGET_APPLE
            bool useAsyncSecurityContext = false;
#endif
            try
            {
                lock (_handshakeLock)
                {
                    if (isDisposing && (!IsAuthenticated || _shutdown || _handshakeWaiter is not null || _isRenego))
                    {
                        return;
                    }

                    ThrowIfExceptionalOrNotAuthenticatedOrShutdown();
#if TARGET_APPLE
                    if (SslStreamPal.IsAsyncSecurityContext(_securityContext!))
                    {
                        useAsyncSecurityContext = true;
                    }
                    else
#endif
                    {
                        token = CreateShutdownToken();
                    }
                    _shutdown = true;

                    if (isDisposing)
                    {
                        _exception = s_disposedSentinel;
                    }
                }

#if TARGET_APPLE
                if (useAsyncSecurityContext)
                {
                    await SslStreamPal.AsyncShutdownAsync(_securityContext!).ConfigureAwait(false);
                    return;
                }
#endif

                if (token.Size > 0)
                {
                    await TIOAdapter.WriteAsync(InnerStream, token.AsMemory(), default).ConfigureAwait(false);
                }
            }
            finally
            {
                token.ReleasePayload();
                if (isDisposing)
                {
                    _exception = s_disposedSentinel;
                }
                _nestedWrite = NestedState.StreamNotInUse;
            }
        }

        private async ValueTask WriteAsyncInternal<TIOAdapter>(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
            where TIOAdapter : IReadWriteAdapter
        {
            ThrowIfExceptionalOrNotAuthenticatedOrShutdown();

            if (buffer.Length == 0 && !SslStreamPal.CanEncryptEmptyMessage)
            {
                // If it's an empty message and the PAL doesn't support that, we're done.
                return;
            }

            if (Interlocked.Exchange(ref _nestedWrite, NestedState.StreamInUse) == NestedState.StreamInUse)
            {
                throw new NotSupportedException(SR.Format(SR.net_io_invalidnestedcall, "write"));
            }

            try
            {
                // Disposal or shutdown may have started after the initial state check.
                if (_shutdown || _exception is not null)
                {
                    ThrowIfExceptionalOrNotAuthenticatedOrShutdown();
                }

#if TARGET_APPLE
                if (SslStreamPal.IsAsyncSecurityContext(_securityContext!))
                {
                    Task task = SslStreamPal.AsyncWriteAsync(_securityContext!, buffer, cancellationToken);
                    await TIOAdapter.WaitAsync(task).ConfigureAwait(false);
                    return;
                }
#endif // TARGET_APPLE

                ValueTask t = buffer.Length < MaxDataSize ?
                    WriteSingleChunk<TIOAdapter>(buffer, cancellationToken) :
                    WriteAsyncChunked<TIOAdapter>(buffer, cancellationToken);
                await t.ConfigureAwait(false);
            }
            catch (Exception e)
            {
                if (e is IOException || (e is OperationCanceledException && cancellationToken.IsCancellationRequested))
                {
                    throw;
                }

                throw new IOException(SR.net_io_write, e);
            }
            finally
            {
                _nestedWrite = NestedState.StreamNotInUse;
            }
        }

        private int CopyDecryptedData(Memory<byte> buffer)
        {
            Debug.Assert(_buffer.DecryptedLength > 0);

            int copyBytes = Math.Min(_buffer.DecryptedLength, buffer.Length);
            if (copyBytes != 0)
            {
                _buffer.DecryptedReadOnlySpanSliced(copyBytes).CopyTo(buffer.Span);
                _buffer.Discard(copyBytes);
            }

            return copyBytes;
        }

        // Returns TLS Frame size including header size.
        private int GetFrameSize(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length < TlsFrameHelper.HeaderSize)
            {
                return UnknownTlsFrameLength;
            }

            if (!TlsFrameHelper.TryGetFrameHeader(buffer, ref _lastFrame.Header))
            {
                if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, "invalid TLS frame size");
                throw new AuthenticationException(SR.net_frame_read_size);
            }

            return _lastFrame.Header.Length;
        }
    }
}
