// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;

namespace System.Net.Http
{
    /// <summary>
    /// A <see cref="NetworkStream"/> placed under the <see cref="System.Net.Security.SslStream"/> of a pooled HTTP/1.x connection.
    /// While the connection is idle, uncancelable reads are issued as status-returning socket receives, so that
    /// retiring the connection can complete the receive it aborts with EOF instead of throwing.
    /// Other receive errors are reported as <see cref="NetworkStream"/> reports them, and after retirement further idle reads return EOF without I/O.
    /// Outside of idle periods it uses <see cref="NetworkStream"/>'s asynchronous reads; its synchronous span overloads mirror <see cref="NetworkStream"/>'s.
    /// </summary>
    internal sealed class IdleAwareNetworkStream : NetworkStream
    {
        // The idle receive's completion statuses on retirement have only been validated on Windows and Linux.
        public static bool IsSupported => OperatingSystem.IsWindows() || OperatingSystem.IsLinux();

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

        /// <summary>Irrevocably retires the stream: the idle read aborted by closing the owned socket, and any later idle read, complete with EOF.</summary>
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
                    args.ClearBuffer();
                    throw new IOException(SR.Format(SR.net_io_readfailure, e.Message), e);
                }

                if (!pending)
                {
                    _inFlight = false;
                    SocketError syncError = args.SocketError;
                    int syncBytesTransferred = args.BytesTransferred;
                    args.ClearBuffer();
                    return syncError == SocketError.Success ?
                        new ValueTask<int>(syncBytesTransferred) :
                        ValueTask.FromException<int>(CreateReadException(syncError));
                }
            }

            return new ValueTask<int>(args, args.Version);
        }

        private void OnReceiveCompleted(IdleReceiveEventArgs args)
        {
            SocketError error;
            int bytesTransferred;
            bool retiring;
            bool disposeArgs;
            lock (_gate)
            {
                error = args.SocketError;
                bytesTransferred = args.BytesTransferred;

                // Don't keep the caller's buffer (typically SslStream's pooled buffer) reachable after the read completes.
                args.ClearBuffer();

                _inFlight = false;
                retiring = _retiring;
                disposeArgs = _disposed;
                if (disposeArgs)
                {
                    _args = null;
                }
            }

            if (disposeArgs)
            {
                args.ReleaseSocketResources();
            }

            if (error == SocketError.Success)
            {
                args.SetResult(bytesTransferred);
            }
            else if (retiring && error == SocketError.OperationAborted)
            {
                // Retirement closed the socket under this idle read, which nobody owns; complete it as EOF rather than with the abort.
                // Any other error, such as a reset delivered by the peer, is reported as usual.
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
            Exception socketException = ExceptionDispatchInfo.SetCurrentStackTrace(new SocketException((int)error));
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

            public void ClearBuffer() => SetBuffer(Memory<byte>.Empty);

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
