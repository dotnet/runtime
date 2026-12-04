// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using SafeNwHandle = Interop.SafeNwHandle;
using SafeCFStringHandle = Microsoft.Win32.SafeHandles.SafeCFStringHandle;
using NetworkFrameworkStatusUpdates = Interop.NetworkFramework.StatusUpdates;
using NwOSStatus = Interop.AppleCrypto.OSStatus;
using ResettableValueTaskSource = System.Net.Quic.ResettableValueTaskSource;

namespace System.Net.Security
{
    /// <summary>
    /// Network Framework-specific SSL/TLS context implementation for macOS.
    /// This class provides secure connection management using Apple's modern
    /// Network Framework APIs while presenting a synchronous interface
    /// consistent with SecureTransport.
    /// </summary>
    internal sealed class SafeDeleteNwContext : SafeDeleteContext
    {
        // AppContext switch to enable Network Framework usage
        internal static bool IsSwitchEnabled => LocalAppContextSwitches.UseNetworkFramework;
        private static readonly Lazy<bool> s_isNetworkFrameworkAvailable = new Lazy<bool>(CheckNetworkFrameworkAvailability);

        private const int InitialReceiveBufferSize = 2 * 1024;

        // backreference to the SslStream instance
        private readonly SslStream _sslStream;
        private Stream TransportStream => _sslStream.InnerStream;
        private SslAuthenticationOptions SslAuthenticationOptions => _sslStream._sslAuthenticationOptions;

        // Underlying nw_connection_t handle
        internal readonly SafeNwHandle ConnectionHandle;
        // nw_framer_t handle for tunneling messages
        private SafeNwHandle? _framerHandle;

        // Temporary storage for data that are available only during callback
        private string[] _acceptableIssuers = Array.Empty<string>();
        internal string[] AcceptableIssuers => _acceptableIssuers;

        // peer certificate chain (obtained from callback once available)
        private SafeX509ChainHandle? _peerCertChainHandle;
        internal SafeX509ChainHandle? PeerX509ChainHandle => _peerCertChainHandle;

        // Provides backreference from native code. This GC handle is expected
        // to be always valid and is only freed once we are sure there will be
        // no more callbacks from the native code
        private readonly GCHandle _thisHandle;

        internal IntPtr StateHandle => _thisHandle.IsAllocated ? GCHandle.ToIntPtr(_thisHandle) : IntPtr.Zero;

        private TaskCompletionSource<Exception?> _handshakeCompletionSource = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
        private Task? _transportReadTask;
        private ResettableValueTaskSource _transportReadTcs = new ResettableValueTaskSource()
        {
            CancellationAction = target =>
            {
                if (target is SafeDeleteNwContext nwContext)
                {
                    nwContext._transportReadTcs.TrySetException(new OperationCanceledException());
                }
            }
        };
        private ArrayBuffer _appReceiveBuffer = new(InitialReceiveBufferSize);
        private readonly object _appDataLock = new object();
        private ResettableValueTaskSource _appReceiveBufferTcs = new ResettableValueTaskSource();
        private Task? _pendingAppReceiveBufferFillTask;
        private bool _nativeAppReceivePending;
        private TaskCompletionSource? _nativeAppReceiveCompletion;
        private bool _nativeAppWritePending;
        private TaskCompletionSource? _nativeAppWriteCompletion;
        private readonly TaskCompletionSource _connectionClosedTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        private CancellationTokenSource _shutdownCts = new CancellationTokenSource();

        private bool _disposed;
        private int _challengeCallbackCompleted;  // 0 = not called, 1 = called
        private IntPtr _selectedClientCertificate;  // Cached result from challenge callback
        // True when the transport reported EOF before NW signalled a clean close_notify;
        // any pending or future app receive should surface as IOException(net_io_eof) rather than 0.
        private volatile bool _transportEofUnclean;

        private ResettableValueTaskSource _appWriteTcs = new ResettableValueTaskSource()
        {
            CancellationAction = target =>
            {
                if (target is SafeDeleteNwContext nwContext)
                {
                    nwContext._appWriteTcs.TrySetException(new OperationCanceledException());
                }
            }
        };

        private TaskCompletionSource? _currentWriteCompletionSource;

        public SafeDeleteNwContext(SslStream stream) : base(IntPtr.Zero)
        {
            _sslStream = stream;
            _thisHandle = GCHandle.Alloc(this, GCHandleType.Normal);
            ConnectionHandle = CreateConnectionHandle(SslAuthenticationOptions, _thisHandle);

            if (ConnectionHandle.IsInvalid)
            {
                throw new Exception("Failed to create Network Framework connection"); // TODO: Make this string resource
            }
        }

        public static bool IsNetworkFrameworkAvailable => IsSwitchEnabled && s_isNetworkFrameworkAvailable.Value;

        internal bool ClientCertificateRequested => _challengeCallbackCompleted == 1 && _selectedClientCertificate != IntPtr.Zero;

        internal async Task<Exception?> HandshakeAsync(CancellationToken cancellationToken)
        {
            Interop.NetworkFramework.Tls.NwConnectionStart(ConnectionHandle, StateHandle);

            using CancellationTokenRegistration registration = cancellationToken.UnsafeRegister(static (state, token) =>
            {
                if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(null, "Handshake cancellation requested");
                ((TaskCompletionSource<Exception?>)state!).TrySetCanceled(token);
            }, _handshakeCompletionSource);

            _transportReadTask = Task.Run(async () =>
            {
                try
                {
                    byte[] buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
                    try
                    {
                        Memory<byte> readBuffer = new Memory<byte>(buffer);

                        while (!_shutdownCts.IsCancellationRequested)
                        {
                            // Read data from the transport stream
                            int bytesRead = await TransportStream.ReadAsync(readBuffer, _shutdownCts.Token).ConfigureAwait(false);

                            if (bytesRead > 0)
                            {
                                // Process the read data
                                await WriteInboundWireDataAsync(readBuffer.Slice(0, bytesRead)).ConfigureAwait(false);
                            }
                            else
                            {
                                lock (_appDataLock)
                                {
                                    if (_disposed)
                                    {
                                        break;
                                    }

                                    // EOF reached, signal completion
                                    _transportReadTcs.TrySetResult(final: true);

                                    // If NW hasn't already signalled a clean TLS close, treat this as
                                    // an unclean EOF (possibly mid-frame) and fault any pending app
                                    // receive directly. NW's pending nw_connection_receive may never
                                    // complete once the framer has buffered a partial TLS record.
                                    if (!_connectionClosedTcs.Task.IsCompleted)
                                    {
                                        _transportEofUnclean = true;
                                        _appReceiveBufferTcs.TrySetException(ExceptionDispatchInfo.SetCurrentStackTrace(new IOException(SR.net_io_eof)));
                                        _handshakeCompletionSource.TrySetException(ExceptionDispatchInfo.SetCurrentStackTrace(new IOException(SR.net_io_eof)));
                                    }

                                    // TODO: can this race with actual handshake completion?
                                    Interop.NetworkFramework.Tls.NwConnectionCancel(ConnectionHandle);
                                }
                                break;
                            }
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }
                }
                catch (OperationCanceledException)
                {
                    // Handle cancellation gracefully
                }
                catch (Exception ex)
                {
                    // Propagate transport stream exceptions to the handshake / pending write.
                    // Swallow on this task so a fire-and-forget Dispose can't surface an
                    // UnobservedTaskException; the exception is observed through the TCSes.
                    _handshakeCompletionSource.TrySetException(ex);
                    _currentWriteCompletionSource?.TrySetException(ex);
                    _appReceiveBufferTcs.TrySetException(ex);
                    if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, $"Transport read loop terminated: {ex}");
                }
            }, cancellationToken);

            return await _handshakeCompletionSource.Task.ConfigureAwait(false);
        }

        internal async Task WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(null, $"App sending {buffer.Length} bytes");

            TaskCompletionSource? transportWriteCompletion = null;
            ValueTask valueTask;
            using MemoryHandle memoryHandle = buffer.Pin();
            lock (_appDataLock)
            {
                ObjectDisposedException.ThrowIf(_disposed || _sslStream.IsDisposed, _sslStream);

                bool success = _appWriteTcs.TryGetValueTask(out valueTask, this, CancellationToken.None);
                Debug.Assert(success, "Concurrent WriteAsync detected");

                if (!valueTask.IsCompleted)
                {
                    transportWriteCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _currentWriteCompletionSource = transportWriteCompletion;
                    _nativeAppWritePending = true;
                    try
                    {
                        unsafe
                        {
                            Interop.NetworkFramework.Tls.NwConnectionSend(ConnectionHandle, StateHandle, memoryHandle.Pointer, buffer.Length, &CompletionCallback);
                        }
                    }
                    catch (Exception ex)
                    {
                        _nativeAppWritePending = false;
                        _currentWriteCompletionSource = null;
                        _appWriteTcs.TrySetException(ex);
                        throw;
                    }
                }
            }

            if (transportWriteCompletion is null)
            {
                await valueTask.ConfigureAwait(false);
                return;
            }

            try
            {
                await valueTask.ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _currentWriteCompletionSource = null;
                transportWriteCompletion.TrySetException(ex);
            }

            // Wait for the transport write to complete
            await transportWriteCompletion.Task.ConfigureAwait(false);

            [UnmanagedCallersOnly]
            static unsafe void CompletionCallback(IntPtr context, Interop.NetworkFramework.NetworkFrameworkError* error)
            {
                SafeDeleteNwContext thisContext = ResolveThisHandle(context);
                if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(thisContext, $"Completing WriteAsync", nameof(WriteAsync));

                lock (thisContext._appDataLock)
                {
                    try
                    {
                        if (error != null)
                        {
                            thisContext._appWriteTcs.TrySetException(Interop.NetworkFramework.CreateExceptionForNetworkFrameworkError(in *error));
                        }
                        else
                        {
                            thisContext._appWriteTcs.TrySetResult();
                        }
                    }
                    catch (Exception ex)
                    {
                        thisContext._appWriteTcs.TrySetException(ex);
                        if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(thisContext, ex);
                    }
                    finally
                    {
                        thisContext._nativeAppWritePending = false;
                        thisContext._nativeAppWriteCompletion?.TrySetResult();
                    }
                }
            }
        }

        internal ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            lock (_appDataLock)
            {
                ObjectDisposedException.ThrowIf(_disposed || _sslStream.IsDisposed, _sslStream);
                if (_pendingAppReceiveBufferFillTask == null && _appReceiveBuffer.ActiveLength > 0)
                {
                    return ValueTask.FromResult(ReadBufferedAppData(buffer));
                }
            }

            return ReadAsyncInternal(buffer, cancellationToken);

            async ValueTask<int> ReadAsyncInternal(Memory<byte> buffer, CancellationToken cancellationToken)
            {
                // Create a linked token that respects both the user's cancellation token and our shutdown token
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdownCts.Token);

                if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, "Internal buffer empty, refilling.");

                // Since the native nw_connection_receive is asynchronous and
                // not cancellable, we save reference to the pending task. In
                // case of cancellation, we cancel only waiting on the task, and
                // on the next ReadAsync call, we don't issue another native
                // nw_connection_receive call, but rather wait for the pending
                // task to complete.
                Task pendingFill;
                lock (_appDataLock)
                {
                    ObjectDisposedException.ThrowIf(_disposed || _sslStream.IsDisposed, _sslStream);
                    pendingFill = _pendingAppReceiveBufferFillTask ??= FillAppDataBufferAsync();
                }

                try
                {
                    // Wait for the pending task to complete, which will fill the buffer
                    await pendingFill.WaitAsync(linkedCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Throw with correct cancellation token if cancellation was
                    // requested by user
                    cancellationToken.ThrowIfCancellationRequested();

                    // otherwise we are tearing down the connection, simulate EOS
                    Debug.Assert(_shutdownCts.IsCancellationRequested, "Expected shutdown cancellation token to be triggered");

                    lock (_appDataLock)
                    {
                        ObjectDisposedException.ThrowIf(_disposed || _sslStream.IsDisposed, _sslStream);
                        if (_appReceiveBuffer.ActiveLength > 0)
                        {
                            return ReadBufferedAppData(buffer);
                        }

                        if (_transportEofUnclean)
                        {
                            throw new IOException(SR.net_io_eof);
                        }

                        // Keep the pending task until the native receive callback finishes.
                        return 0;
                    }
                }
                // other exception types are expected to be fatal and it is okay to not
                // clear the pending task and rethrow the same exception

                lock (_appDataLock)
                {
                    ObjectDisposedException.ThrowIf(_disposed || _sslStream.IsDisposed, _sslStream);
                    _pendingAppReceiveBufferFillTask = null;

                    if (_appReceiveBuffer.ActiveLength == 0)
                    {
                        if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, "ReadAsync returning 0 bytes, end of stream reached");
                        _appReceiveBufferTcs.TrySetResult(final: true);
                        return 0; // EOF
                    }

                    return ReadBufferedAppData(buffer);
                }
            }
        }

        private int ReadBufferedAppData(Memory<byte> buffer)
        {
            Debug.Assert(Monitor.IsEntered(_appDataLock));
            int length = Math.Min(_appReceiveBuffer.ActiveLength, buffer.Length);
            _appReceiveBuffer.ActiveSpan.Slice(0, length).CopyTo(buffer.Span);
            _appReceiveBuffer.Discard(length);
            if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, $"Read {length} bytes");
            return length;
        }

        private Task FillAppDataBufferAsync()
        {
            Debug.Assert(Monitor.IsEntered(_appDataLock));
            bool success = _appReceiveBufferTcs.TryGetValueTask(out ValueTask valueTask, this, CancellationToken.None);
            Debug.Assert(success, "Concurrent FillAppDataBufferAsync detected");

            if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, $"Waiting for read from connection");
            if (!valueTask.IsCompleted)
            {
                _nativeAppReceivePending = true;
                try
                {
                    unsafe
                    {
                        Interop.NetworkFramework.Tls.NwConnectionReceive(ConnectionHandle, StateHandle, 16 * 1024, &CompletionCallback);
                    }
                }
                catch (Exception ex)
                {
                    _nativeAppReceivePending = false;
                    _appReceiveBufferTcs.TrySetException(ex);
                    throw;
                }
            }

            return _pendingAppReceiveBufferFillTask = valueTask.AsTask();

            [UnmanagedCallersOnly]
            static unsafe void CompletionCallback(IntPtr context, Interop.NetworkFramework.NetworkFrameworkError* error, byte* data, int length)
            {
                SafeDeleteNwContext thisContext = ResolveThisHandle(context);
                Debug.Assert(thisContext != null, "Expected thisContext to be non-null");

                if (NetEventSource.Log.IsEnabled())
                    NetEventSource.Info(thisContext, $"Completing ConnectionRead, status: {(error != null ? error->ErrorCode : 0)}, len: {length}", nameof(FillAppDataBufferAsync));

                lock (thisContext._appDataLock)
                {
                    try
                    {
                        if (thisContext._disposed)
                        {
                            thisContext._appReceiveBufferTcs.TrySetException(new ObjectDisposedException(nameof(SafeDeleteNwContext)));
                        }
                        else if (error != null && error->ErrorCode != 0)
                        {
                            if (error->ErrorDomain == (int)Interop.NetworkFramework.NetworkFrameworkErrorDomain.POSIX &&
                                error->ErrorCode == (int)Interop.NetworkFramework.NWErrorDomainPOSIX.OperationCanceled)
                            {
                                if (thisContext._transportEofUnclean)
                                {
                                    if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(thisContext, "Connection read cancelled after unclean transport EOF");
                                    thisContext._appReceiveBufferTcs.TrySetException(ExceptionDispatchInfo.SetCurrentStackTrace(new IOException(SR.net_io_eof)));
                                }
                                else
                                {
                                    thisContext._appReceiveBufferTcs.TrySetResult();
                                }
                            }
                            else
                            {
                                thisContext._appReceiveBufferTcs.TrySetException(ExceptionDispatchInfo.SetCurrentStackTrace(Interop.NetworkFramework.CreateExceptionForNetworkFrameworkError(in *error)));
                            }
                        }
                        else
                        {
                            ref ArrayBuffer receiveBuffer = ref thisContext._appReceiveBuffer;
                            receiveBuffer.EnsureAvailableSpace(length);
                            new Span<byte>(data, length).CopyTo(receiveBuffer.AvailableSpan);
                            receiveBuffer.Commit(length);
                            thisContext._appReceiveBufferTcs.TrySetResult();
                        }
                    }
                    catch (Exception ex)
                    {
                        thisContext._appReceiveBufferTcs.TrySetException(ex);
                        if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(thisContext, ex);
                    }
                    finally
                    {
                        thisContext._nativeAppReceivePending = false;
                        thisContext._nativeAppReceiveCompletion?.TrySetResult();
                    }
                }
            }
        }

        internal void Shutdown()
        {
            if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, $"Shutting down Network Framework context");
            _shutdownCts.Cancel();
            Interop.NetworkFramework.Tls.NwConnectionCancel(ConnectionHandle);
        }

        private static bool CheckNetworkFrameworkAvailability()
        {
            try
            {
                unsafe
                {
                    // Call Init with null callbacks to check if Network Framework is available
                    if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(null, "Checking Network Framework availability...");
                    return !Interop.NetworkFramework.Tls.Init(&StatusUpdateCallback, &WriteOutboundWireData, &ChallengeCallback);
                }
            }
            catch
            {
                return false;
            }
        }

        private static SafeNwHandle CreateConnectionHandle(SslAuthenticationOptions options, GCHandle thisHandle)
        {
            int alpnLength = GetAlpnProtocolListSerializedLength(options.ApplicationProtocols);

            SslProtocols minProtocol = SslProtocols.None;
            SslProtocols maxProtocol = SslProtocols.None;

            if (options.EnabledSslProtocols != SslProtocols.None)
            {
                (minProtocol, maxProtocol) = GetMinMaxProtocols(options.EnabledSslProtocols);
            }

            byte[]? alpnBuffer = null;
            try
            {
                const int StackAllocThreshold = 256;
                Span<byte> alpn = alpnLength == 0
                    ? Span<byte>.Empty
                    : alpnLength <= StackAllocThreshold
                        ? stackalloc byte[StackAllocThreshold]
                        : (alpnBuffer = ArrayPool<byte>.Shared.Rent(alpnLength));

                if (alpnLength > 0)
                {
                    SerializeAlpnProtocolList(options.ApplicationProtocols!, alpn.Slice(0, alpnLength));
                }

                Span<uint> ciphers = options.CipherSuitesPolicy is null
                   ? Span<uint>.Empty
                   : options.CipherSuitesPolicy.Pal.TlsCipherSuites;

                string idnHost = TargetHostNameHelper.NormalizeHostName(options.TargetHost);

                // For server-side TLS, hand the SecIdentityRef of the server certificate down to the
                // native layer. On macOS, X509Certificate2.Handle returns the SecIdentityRef when the
                // certificate has an associated private key.
                IntPtr serverIdentity = options.IsServer
                    ? options.CertificateContext?.TargetCertificate.Handle ?? IntPtr.Zero
                    : IntPtr.Zero;

                unsafe
                {
                    fixed (byte* alpnPtr = alpn)
                    fixed (uint* ciphersPtr = ciphers)
                    {
                        return Interop.NetworkFramework.Tls.NwConnectionCreate(options.IsServer, GCHandle.ToIntPtr(thisHandle), idnHost, alpnPtr, alpnLength, minProtocol, maxProtocol, ciphersPtr, ciphers.Length, serverIdentity);
                    }
                }
            }
            finally
            {
                if (alpnBuffer != null)
                {
                    ArrayPool<byte>.Shared.Return(alpnBuffer);
                }
            }

            //
            // Native API accepts only a single ALPN protocol at a time
            // (null-terminated string). We serialize all used app protocols
            // into a single buffer in the format <len><protocol><0>
            //

            static int GetAlpnProtocolListSerializedLength(List<SslApplicationProtocol>? applicationProtocols)
            {
                if (applicationProtocols is null)
                {
                    return 0;
                }

                int protocolSize = 0;
                int wireSize = 0;

                foreach (SslApplicationProtocol protocol in applicationProtocols)
                {
                    protocolSize += protocol.Protocol.Length + 2;

                    wireSize += protocol.Protocol.Length + 1;
                    if (wireSize > ushort.MaxValue)
                    {
                        throw new ArgumentException(SR.net_ssl_app_protocols_invalid, nameof(applicationProtocols));
                    }
                }

                return protocolSize;
            }

            static void SerializeAlpnProtocolList(List<SslApplicationProtocol> applicationProtocols, Span<byte> buffer)
            {
                Debug.Assert(GetAlpnProtocolListSerializedLength(applicationProtocols) == buffer.Length);

                int offset = 0;

                foreach (SslApplicationProtocol protocol in applicationProtocols)
                {
                    buffer[offset] = (byte)protocol.Protocol.Length; // preffix len
                    protocol.Protocol.Span.CopyTo(buffer.Slice(offset + 1)); // ALPN
                    buffer[offset + protocol.Protocol.Length + 1] = 0; // null-terminator

                    offset += protocol.Protocol.Length + 2;
                }
            }

            static (SslProtocols, SslProtocols) GetMinMaxProtocols(SslProtocols protocols)
            {
                ReadOnlySpan<SslProtocols> orderedProtocols = [
#pragma warning disable 0618
                    SslProtocols.Ssl2,
                    SslProtocols.Ssl3,
#pragma warning restore 0618
#pragma warning disable SYSLIB0039 // TLS 1.0 and 1.1 are obsolete
                    SslProtocols.Tls,
                    SslProtocols.Tls11,
#pragma warning restore SYSLIB0039
                    SslProtocols.Tls12,
                    SslProtocols.Tls13
                ];

                (int minIndex, int maxIndex) = protocols.ValidateContiguous(orderedProtocols);
                SslProtocols minProtocolId = orderedProtocols[minIndex];
                SslProtocols maxProtocolId = orderedProtocols[maxIndex];

                return (minProtocolId, maxProtocolId);
            }
        }

        protected override void Dispose(bool disposing)
        {
            Task? pendingNativeReceive = null;
            Task? pendingNativeWrite = null;
            bool disposeContext = false;
            if (disposing)
            {
                lock (_appDataLock)
                {
                    if (!_disposed)
                    {
                        _disposed = true;
                        disposeContext = true;
                        if (_nativeAppReceivePending)
                        {
                            pendingNativeReceive = (_nativeAppReceiveCompletion ??=
                                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
                        }
                        if (_nativeAppWritePending)
                        {
                            pendingNativeWrite = (_nativeAppWriteCompletion ??=
                                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
                        }
                    }
                }
            }

            if (disposeContext)
            {
                Shutdown();

                // A transport read can ignore cancellation; in that case its task
                // keeps the context alive until any in-flight framer input completes.
                bool transportCompleted = true;
                if (_transportReadTask is Task transportTask)
                {
                    try
                    {
                        transportCompleted = transportTask.Wait(TimeSpan.FromMilliseconds(250));
                    }
                    catch (AggregateException ex)
                    {
                        if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, ex);
                        transportCompleted = transportTask.IsCompleted;
                    }
                }

                lock (_appDataLock)
                {
                    _appReceiveBuffer.Dispose();
                }

                // wait for callback signalling connection has been truly closed.
                _connectionClosedTcs.Task.GetAwaiter().GetResult();
                // Complete all pending operations with ObjectDisposedException
                var disposedException = new ObjectDisposedException(nameof(SafeDeleteNwContext));

                _appReceiveBufferTcs.TrySetException(disposedException);
                _handshakeCompletionSource.TrySetException(disposedException);

                // Complete any pending writes with disposed exception
                TaskCompletionSource? writeCompletion = _currentWriteCompletionSource;
                if (writeCompletion != null)
                {
                    _currentWriteCompletionSource = null;
                    writeCompletion.TrySetException(new ObjectDisposedException(nameof(SafeDeleteNwContext)));
                }

                ConnectionHandle?.Dispose();
                _framerHandle?.Dispose();
                _peerCertChainHandle?.Dispose();
                _shutdownCts?.Dispose();

                // Native callbacks still need the GCHandle even when their managed operations
                // have already faulted. The transport task also keeps framer input pinned.
                Task? pendingCallbacks = pendingNativeReceive;
                if (pendingNativeWrite is not null)
                {
                    pendingCallbacks = pendingCallbacks is null ? pendingNativeWrite : Task.WhenAll(pendingCallbacks, pendingNativeWrite);
                }
                if (!transportCompleted)
                {
                    pendingCallbacks = pendingCallbacks is null ? _transportReadTask : Task.WhenAll(pendingCallbacks, _transportReadTask!);
                }

                if (pendingCallbacks is null || pendingCallbacks.IsCompleted)
                {
                    if (_thisHandle.IsAllocated)
                    {
                        _thisHandle.Free();
                    }
                }
                else
                {
                    GCHandle handleToFree = _thisHandle;
                    pendingCallbacks.ContinueWith(static (_, state) =>
                    {
                        GCHandle h = (GCHandle)state!;
                        if (h.IsAllocated)
                        {
                            h.Free();
                        }
                    }, handleToFree, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                }
            }
            base.Dispose(disposing);
        }

        private static SafeDeleteNwContext ResolveThisHandle(IntPtr thisHandle)
        {
            GCHandle handle = GCHandle.FromIntPtr(thisHandle);
            return (SafeDeleteNwContext)handle.Target!;
        }

        [UnmanagedCallersOnly]
        private static unsafe void WriteOutboundWireData(IntPtr thisHandle, byte* data, ulong dataLength)
        {
            SafeDeleteNwContext? nwContext = null;
            try
            {
                nwContext = ResolveThisHandle(thisHandle);
                Debug.Assert(dataLength <= int.MaxValue);

                nwContext.WriteOutboundWireData(new ReadOnlySpan<byte>(data, (int)dataLength));
            }
            catch (Exception e)
            {
                if (NetEventSource.Log.IsEnabled())
                {
                    NetEventSource.Error(nwContext, $"WriteOutboundWireData Failed: {e.Message}");
                }

                // Complete the write operation with the exception
                TaskCompletionSource? writeCompletion = nwContext?._currentWriteCompletionSource;
                if (writeCompletion != null)
                {
                    nwContext?._currentWriteCompletionSource = null;
                    writeCompletion.TrySetException(e);
                }
            }
            finally
            {
                nwContext?._currentWriteCompletionSource?.TrySetResult();
                nwContext?._currentWriteCompletionSource = null;
            }
        }

        [UnmanagedCallersOnly]
        private static IntPtr ChallengeCallback(IntPtr thisHandle, IntPtr acceptableIssuersHandle)
        {
            try
            {
                SafeDeleteNwContext nwContext = ResolveThisHandle(thisHandle);

                // the callback may end up being called multiple times for some reason.
                // check if we've already processed the challenge callback
                if (Interlocked.CompareExchange(ref nwContext._challengeCallbackCompleted, 1, 0) != 0)
                {
                    if (NetEventSource.Log.IsEnabled())
                    {
                        NetEventSource.Info(nwContext, $"ChallengeCallback already processed, returning cached result: {nwContext._selectedClientCertificate}");
                    }
                    return nwContext._selectedClientCertificate;
                }

                nwContext._acceptableIssuers = ExtractAcceptableIssuers(acceptableIssuersHandle);
                Debug.Assert(nwContext._peerCertChainHandle != null, "Peer certificate chain handle should be set before challenge callback");

                byte[]? dummy = null;
                nwContext._sslStream.AcquireClientCredentials(ref dummy, true);
                return nwContext._selectedClientCertificate = nwContext.SslAuthenticationOptions.CertificateContext?.TargetCertificate.Handle ?? IntPtr.Zero;
            }
            catch (Exception ex)
            {
                if (NetEventSource.Log.IsEnabled())
                {
                    NetEventSource.Error(null, $"ChallengeCallback exception: {ex}");
                }
                return IntPtr.Zero;
            }
        }

        private void WriteOutboundWireData(ReadOnlySpan<byte> data)
        {
            if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, $"Sending {data.Length} bytes");

            TransportStream.Write(data);
        }

        private async Task WriteInboundWireDataAsync(ReadOnlyMemory<byte> buf)
        {
            if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, $"Receiving {buf.Length} bytes");

            if (buf.Length > 0)
            {
                // the data needs to be pinned until the callback fires
                using MemoryHandle memoryHandle = buf.Pin();
                ValueTask valueTask;

                lock (_appDataLock)
                {
                    if (_disposed || _framerHandle is null)
                    {
                        return;
                    }

                    bool success = _transportReadTcs.TryGetValueTask(out valueTask, this, CancellationToken.None);
                    Debug.Assert(success, "Concurrent WriteInboundWireDataAsync detected");

                    if (!valueTask.IsCompleted)
                    {
                        try
                        {
                            unsafe
                            {
                                if (Interop.NetworkFramework.Tls.NwFramerDeliverInput(_framerHandle, StateHandle, (byte*)memoryHandle.Pointer, buf.Length, &CompletionCallback) != 0)
                                {
                                    _transportReadTcs.TrySetException(new IOException(SR.net_io_eof));
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _transportReadTcs.TrySetException(ex);
                            throw;
                        }
                    }
                }

                await valueTask.ConfigureAwait(false);
            }

            [UnmanagedCallersOnly]
            static unsafe void CompletionCallback(IntPtr context, Interop.NetworkFramework.NetworkFrameworkError* error)
            {
                Debug.Assert(error == null || error->ErrorCode == 0, $"CompletionCallback called with error {(error != null ? error->ErrorCode : 0)}");

                SafeDeleteNwContext thisContext = ResolveThisHandle(context);
                Debug.Assert(thisContext != null, "Expected thisContext to be non-null");

                lock (thisContext._appDataLock)
                {
                    thisContext._transportReadTcs.TrySetResult();
                }
            }
        }

        public override bool IsInvalid => ConnectionHandle is null || ConnectionHandle.IsInvalid || (_framerHandle?.IsInvalid ?? true);

        [UnmanagedCallersOnly]
        private static unsafe void StatusUpdateCallback(IntPtr thisHandle, NetworkFrameworkStatusUpdates statusUpdate, IntPtr data, IntPtr data2, Interop.NetworkFramework.NetworkFrameworkError* error)
        {
            try
            {
                SafeDeleteNwContext? nwContext = null;

                if (thisHandle != IntPtr.Zero)
                {
                    nwContext = ResolveThisHandle(thisHandle);
                }

                if (nwContext == null)
                {
                    Debug.Assert(statusUpdate == NetworkFrameworkStatusUpdates.DebugLog,
                        "StatusUpdateCallback called with null thisHandle, but not a DebugLog update");
                }

                if (NetEventSource.Log.IsEnabled() && statusUpdate != NetworkFrameworkStatusUpdates.DebugLog)
                    NetEventSource.Info(nwContext, $"Received status update: {statusUpdate}");

                switch (statusUpdate)
                {
                    case NetworkFrameworkStatusUpdates.FramerStart:
                        nwContext!.FramerStartCallback(new SafeNwHandle(Interop.NetworkFramework.Retain(data), true));
                        break;
                    case NetworkFrameworkStatusUpdates.HandshakeFinished:
                        nwContext!.HandshakeFinished();
                        break;
                    case NetworkFrameworkStatusUpdates.ConnectionFailed:
                        Debug.Assert(error != null, "ConnectionFailed should have an error");
                        nwContext!.ConnectionFailed(in *error);
                        break;
                    case NetworkFrameworkStatusUpdates.ConnectionCancelled:
                        nwContext!.ConnectionClosed();
                        break;
                    case NetworkFrameworkStatusUpdates.CertificateAvailable:
                        global::System.Runtime.InteropServices.Marshalling.SafeHandleMarshaller<global::Microsoft.Win32.SafeHandles.SafeX509ChainHandle>.ManagedToUnmanagedOut marshaller = new();
                        marshaller.FromUnmanaged(data);
                        nwContext!.CertificateAvailable(marshaller.ToManaged());
                        marshaller.Free();
                        break;
                    case NetworkFrameworkStatusUpdates.DebugLog:
                        if (NetEventSource.Log.IsEnabled())
                            NetEventSource.Info(nwContext, Marshal.PtrToStringAnsi(data)!, "Native");
                        break;
                    default: // We shouldn't hit here.
                        if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(nwContext, $"Unknown status update: {statusUpdate}");
                        Debug.Assert(false);
                        break;
                }
            }
            catch (Exception ex)
            {
                if (NetEventSource.Log.IsEnabled())
                {
                    NetEventSource.Error(null, $"StatusUpdateCallback failed for {statusUpdate}: {ex}");
                }
            }
        }
        private void FramerStartCallback(SafeNwHandle framerHandle)
        {
            _framerHandle = framerHandle;
        }

        private void HandshakeFinished()
        {
            if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, "TLS handshake completed successfully");
            _handshakeCompletionSource.TrySetResult(null);
        }

        private void ConnectionFailed(in Interop.NetworkFramework.NetworkFrameworkError error)
        {
            Exception ex = Interop.NetworkFramework.CreateExceptionForNetworkFrameworkError(in error);
            if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, $"TLS handshake failed with error: {ex.Message}");
            _handshakeCompletionSource.TrySetResult(ExceptionDispatchInfo.SetCurrentStackTrace(ex));
        }

        private void ConnectionClosed()
        {
            if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, "Connection was cancelled");
            _connectionClosedTcs.TrySetResult();
            _handshakeCompletionSource.TrySetResult(ExceptionDispatchInfo.SetCurrentStackTrace(
                new IOException(SR.net_io_eof)));
            // Complete any pending writes with connection closed exception
            TaskCompletionSource? writeCompletion = _currentWriteCompletionSource;
            if (writeCompletion != null)
            {
                _currentWriteCompletionSource = null;
                writeCompletion.TrySetException(new IOException(SR.net_io_eof));
            }
        }

        private void CertificateAvailable(SafeX509ChainHandle peerCertChainHandle)
        {
            _peerCertChainHandle = peerCertChainHandle;
        }

        private static string[] ExtractAcceptableIssuers(IntPtr acceptableIssuersHandle)
        {
            if (acceptableIssuersHandle == IntPtr.Zero)
            {
                return Array.Empty<string>();
            }

            var issuers = new List<string>();

            try
            {
                using var arrayHandle = new Microsoft.Win32.SafeHandles.SafeCFArrayHandle(acceptableIssuersHandle, ownsHandle: false);
                int count = (int)Interop.CoreFoundation.CFArrayGetCount(arrayHandle);

                for (int i = 0; i < count; i++)
                {
                    IntPtr dataRef = Interop.CoreFoundation.CFArrayGetValueAtIndex(arrayHandle, i);
                    if (dataRef != IntPtr.Zero)
                    {
                        // Create a non-owning handle for the CFData
                        using var dataHandle = new Microsoft.Win32.SafeHandles.SafeCFDataHandle(dataRef, ownsHandle: false);
                        // Get the DER-encoded DN data
                        byte[] derData = Interop.CoreFoundation.CFGetData(dataHandle);

                        if (derData.Length > 0)
                        {
                            // Convert DER-encoded DN to string using X500DistinguishedName
                            try
                            {
                                X500DistinguishedName dn = new X500DistinguishedName(derData);
                                string issuerDn = dn.Name;
                                issuers.Add(issuerDn);
                            }
                            catch (Exception ex)
                            {
                                if (NetEventSource.Log.IsEnabled())
                                {
                                    NetEventSource.Error(null, $"Failed to parse DN at index {i}: {ex.Message}");
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                if (NetEventSource.Log.IsEnabled())
                {
                    NetEventSource.Error(null, $"Failed to extract acceptable issuers: {ex.Message}");
                }
            }

            return issuers.ToArray();
        }
    }
}
