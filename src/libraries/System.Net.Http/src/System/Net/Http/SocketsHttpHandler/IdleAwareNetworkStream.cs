// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;

namespace System.Net.Http
{
    /// <summary>
    /// A <see cref="NetworkStream"/> placed under the <see cref="System.Net.Security.SslStream"/> of a pooled HTTP/1.x connection.
    /// While the connection is idle, uncancelable reads are issued as status-returning socket receives, so that
    /// retiring the connection can complete them with EOF instead of throwing from the aborted receive.
    /// Outside of idle periods, and for any read that is not aborted by retirement, it behaves like <see cref="NetworkStream"/>.
    /// </summary>
    internal sealed class IdleAwareNetworkStream : NetworkStream
    {
        public static bool IsEnabled { get; } =
            (OperatingSystem.IsWindows() && RuntimeSettingParser.QueryRuntimeSettingSwitch(
                "System.Net.Http.SocketsHttpHandler.Http1IdleTlsQuietRetirement",
                "DOTNET_SYSTEM_NET_HTTP_SOCKETSHTTPHANDLER_HTTP1IDLETLSQUIETRETIREMENT",
                false)) ||
            (OperatingSystem.IsLinux() && RuntimeSettingParser.QueryRuntimeSettingSwitch(
                "System.Net.Http.SocketsHttpHandler.Http1IdleTlsQuietRetirement.ExperimentalLinux",
                "DOTNET_SYSTEM_NET_HTTP_SOCKETSHTTPHANDLER_HTTP1IDLETLSQUIETRETIREMENT_EXPERIMENTALLINUX",
                false));

        private readonly Lock _gate = new();
        private IdleReceiveEventArgs? _args;
        private volatile bool _idle;
        private bool _retiring;
        private bool _disposed;
        private bool _inFlight;

        public IdleAwareNetworkStream(Socket socket) : base(socket, ownsSocket: true)
        {
        }

        public void EnterIdle() => _idle = true;

        public void ExitIdle() => _idle = false;

        /// <summary>Irrevocably retires the stream: idle reads now or later complete with EOF, and the owned socket is closed.</summary>
        public void Retire()
        {
            lock (_gate)
            {
                _retiring = true;
            }

            Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            IdleReceiveEventArgs? args = null;
            if (disposing)
            {
                lock (_gate)
                {
                    _disposed = true;
                    if (!_inFlight)
                    {
                        args = _args;
                        _args = null;
                    }
                }
            }

            base.Dispose(disposing);
            args?.Dispose();
        }

        // NetworkStream routes Read(Span)/Write(ReadOnlySpan) of derived types through the array-renting Stream fallback;
        // SslStream's synchronous adapter calls these directly, so mirror NetworkStream's own implementation instead.
        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
            try
            {
                return Socket.Receive(buffer, SocketFlags.None);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                throw new IOException(SR.Format(SR.net_io_readfailure, e.Message), e);
            }
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed), this);
            try
            {
                Socket.Send(buffer, SocketFlags.None);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                throw new IOException(SR.Format(SR.net_io_writefailure, e.Message), e);
            }
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!_idle || cancellationToken.CanBeCanceled)
            {
                return base.ReadAsync(buffer, cancellationToken);
            }

            IdleReceiveEventArgs args;
            lock (_gate)
            {
                if (_retiring)
                {
                    return new ValueTask<int>(0);
                }

                if (_disposed || _inFlight)
                {
                    return base.ReadAsync(buffer, cancellationToken);
                }

                args = _args ??= new IdleReceiveEventArgs(this);
                args.Prepare(buffer);
                _inFlight = true;

                bool pending;
                try
                {
                    pending = Socket.ReceiveAsync(args);
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    _inFlight = false;
                    throw new IOException(SR.Format(SR.net_io_readfailure, e.Message), e);
                }

                if (!pending)
                {
                    _inFlight = false;
                    return args.SocketError == SocketError.Success ?
                        new ValueTask<int>(args.BytesTransferred) :
                        ValueTask.FromException<int>(CreateReadException(args.SocketError));
                }
            }

            return new ValueTask<int>(args, args.Version);
        }

        private void OnReceiveCompleted(IdleReceiveEventArgs args)
        {
            bool retiring;
            bool disposeArgs;
            lock (_gate)
            {
                _inFlight = false;
                retiring = _retiring;
                disposeArgs = _disposed;
                if (disposeArgs)
                {
                    _args = null;
                }
            }

            SocketError error = args.SocketError;
            int bytesTransferred = args.BytesTransferred;
            if (disposeArgs)
            {
                args.ReleaseSocketResources();
            }

            if (error == SocketError.Success)
            {
                args.SetResult(bytesTransferred);
            }
            else if (retiring)
            {
                // The connection was retired while idle; nobody owns this read, so complete it as EOF rather than with the abort.
                args.SetResult(0);
            }
            else
            {
                args.SetException(CreateReadException(error));
            }
        }

        // Same shape as NetworkStream.ReadAsync failures: IOException(net_io_readfailure) wrapping SocketException.
        private static IOException CreateReadException(SocketError error)
        {
            var socketException = new SocketException((int)error);
            return new IOException(SR.Format(SR.net_io_readfailure, socketException.Message), socketException);
        }

        private sealed class IdleReceiveEventArgs : SocketAsyncEventArgs, IValueTaskSource<int>
        {
            private readonly IdleAwareNetworkStream _owner;
            private ManualResetValueTaskSourceCore<int> _core;

            public IdleReceiveEventArgs(IdleAwareNetworkStream owner) : base(unsafeSuppressExecutionContextFlow: true)
            {
                _owner = owner;
            }

            public short Version => _core.Version;

            public void Prepare(Memory<byte> buffer)
            {
                _core.Reset();
                SetBuffer(buffer);
            }

            public void ReleaseSocketResources() => Dispose();

            public void SetResult(int result) => _core.SetResult(result);

            public void SetException(Exception exception) => _core.SetException(exception);

            protected override void OnCompleted(SocketAsyncEventArgs e) => _owner.OnReceiveCompleted(this);

            public int GetResult(short token) => _core.GetResult(token);

            public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);

            public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
                _core.OnCompleted(continuation, state, token, flags);
        }
    }
}
