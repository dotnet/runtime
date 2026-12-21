// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;
using AsyncResult = System.Threading.UnixHandleAsyncContext.AsyncResult;
using OnCompletedResult = System.Threading.UnixHandleAsyncContext.OnCompletedResult;
using SyncResult = System.Threading.UnixHandleAsyncContext.SyncResult;

namespace Microsoft.Win32.SafeHandles
{
    public sealed partial class SafePipeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private const int DefaultInvalidHandle = -1;

        private NullableBool _isBlocking;
        private UnixHandleAsyncContext? _asyncContext;
        private UnixHandleAsyncContext.Operation? _cachedOp;

        private ReadOperation RentReadOperation()
            => Interlocked.Exchange(ref _cachedOp, null) is ReadOperation cached ? cached : new ReadOperation(this);

        private WriteOperation RentWriteOperation()
            => Interlocked.Exchange(ref _cachedOp, null) is WriteOperation cached ? cached : new WriteOperation(this);

        private void ReturnReadOperation(ReadOperation op)
        {
            op.Reset();
            Volatile.Write(ref _cachedOp, op);
        }

        private void ReturnWriteOperation(WriteOperation op)
        {
            op.Reset();
            Volatile.Write(ref _cachedOp, op);
        }

        private bool IsBlocking
        {
            get
            {
                NullableBool isBlocking = _isBlocking;
                if (isBlocking == NullableBool.Undefined)
                {
                    bool nonBlocking;
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (Interop.Sys.Fcntl.GetIsNonBlocking(this, out nonBlocking) != 0)
                        {
                            throw Interop.GetExceptionForIoErrno(Interop.Sys.GetLastErrorInfo());
                        }
                    }

                    _isBlocking = isBlocking = nonBlocking ? NullableBool.False : NullableBool.True;
                }

                return isBlocking == NullableBool.True;
            }
        }

        private void SetHandleNonBlocking()
        {
            if (_isBlocking != NullableBool.False)
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (Interop.Sys.Fcntl.SetIsNonBlocking(this, 1) != 0)
                    {
                        throw Interop.GetExceptionForIoErrno(Interop.Sys.GetLastErrorInfo());
                    }
                }
                _isBlocking = NullableBool.False;
            }
        }

        private UnixHandleAsyncContext AsyncContext
        {
            get
            {
                if (_asyncContext == null)
                {
                    SetHandleNonBlocking();
                    // The context doesn't hold disposable resources until first use.
                    Interlocked.CompareExchange(ref _asyncContext, new UnixHandleAsyncContext(this), null);
                }
                return _asyncContext!;
            }
        }

        internal SafePipeHandle(Socket namedPipeSocket) : base(ownsHandle: true)
        {
            Debug.Assert(namedPipeSocket != null);

            _isBlocking = namedPipeSocket.Blocking ? NullableBool.True : NullableBool.False;

            SafeHandle socketHandle = namedPipeSocket.SafeHandle;
            base.SetHandle(socketHandle.DangerousGetHandle());
            socketHandle.SetHandleAsInvalid();
            namedPipeSocket.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            // If _asyncContext is null, it might get assigned but it isn't usable because we called base.Dispose.
            // If there was a context that was used, this disposes it.
            _asyncContext?.AbortAndDispose();
        }

        protected override bool ReleaseHandle()
        {
            // SAFETY: To be audited
            unsafe
            {
                return (long)handle >= 0 && Interop.Sys.Close(handle) == 0;
            }
        }

        public override bool IsInvalid
        {
            get { return (long)handle < 0; }
        }

        internal new void SetHandle(IntPtr descriptor)
        {
            base.SetHandle(descriptor);
        }

        internal int GetSocketBufferSize(SocketOptionName optionName)
        {
            int value;
            int optLen = sizeof(int);
            Interop.Error error;
            // SAFETY: To be audited
            unsafe
            {
                error = Interop.Sys.GetSockOpt(this, SocketOptionLevel.Socket, optionName, (byte*)&value, &optLen);
            }
            return error == Interop.Error.SUCCESS ? value : 0;
        }

        internal int Read(Span<byte> buffer, PipeStream? stream)
        {
            int sequenceNumber = 0;
            bool isBlocking = IsBlocking;

            bool doSync = isBlocking || AsyncContext.IsReadReady(out sequenceNumber);
            if (doSync)
            {
                if (TryCompleteRead(buffer, stream, out var result))
                {
                    CheckPipeCall(result.ErrorInfo);
                    return result.BytesRead;
                }
                if (isBlocking)
                {
                    if (AsyncContext.IsReadReady(out sequenceNumber) && TryCompleteRead(buffer, stream, out result))
                    {
                        CheckPipeCall(result.ErrorInfo);
                        return result.BytesRead;
                    }
                }
            }

            ReadOperation op = RentReadOperation();
            fixed (byte* bufPtr = &MemoryMarshal.GetReference(buffer))
            {
                // SAFETY: To be audited
                unsafe
                {
                    op.Init(bufPtr, buffer.Length, stream);
                }

                SyncResult result = AsyncContext.Read(op, sequenceNumber, timeout: -1);

                if (result == SyncResult.Completed)
                {
                    int bytesRead = op.BytesRead;
                    Exception? exception = op.Exception;

                    ReturnReadOperation(op);

                    if (exception != null)
                    {
                        throw exception;
                    }
                    return bytesRead;
                }

                throw new OperationCanceledException();
            }
        }

        internal ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken, PipeStream? stream)
        {
            if (AsyncContext.IsReadReady(out int sequenceNumber) &&
                TryCompleteRead(destination.Span, stream, out var readResult))
            {
                return readResult.ErrorInfo.Error != Interop.Error.SUCCESS
                    ? ValueTask.FromException<int>(Interop.GetExceptionForIoErrno(readResult.ErrorInfo))
                    : new ValueTask<int>(readResult.BytesRead);
            }

            ReadOperation op = RentReadOperation();
            op.Init(destination, cancellationToken, stream);

            AsyncResult result = AsyncContext.StartAsyncRead(op, sequenceNumber, cancellationToken);

            if (result == AsyncResult.Pending)
            {
                return new ValueTask<int>(op, op.Version);
            }
            else if (result == AsyncResult.Completed)
            {
                int bytesRead = op.BytesRead;
                Exception? exception = op.Exception;

                ReturnReadOperation(op);

                return exception != null
                    ? ValueTask.FromException<int>(exception)
                    : new ValueTask<int>(bytesRead);
            }

            throw new OperationCanceledException();
        }

        internal void Write(ReadOnlySpan<byte> buffer, PipeStream? stream)
        {
            int sequenceNumber = 0;
            bool isBlocking = IsBlocking;

            bool doSync = isBlocking || AsyncContext.IsWriteReady(out sequenceNumber);
            while (doSync)
            {
                if (TryCompleteWrite(buffer, stream, out int bytesWritten, out Interop.ErrorInfo errorInfo))
                {
                    CheckPipeCall(errorInfo);
                    return;
                }

                buffer = buffer.Slice(bytesWritten);

                if (!isBlocking)
                {
                    break;
                }
                isBlocking = false;
                doSync = AsyncContext.IsWriteReady(out sequenceNumber);
            }

            WriteOperation op = RentWriteOperation();
            fixed (byte* bufPtr = &MemoryMarshal.GetReference(buffer))
            {
                // SAFETY: To be audited
                unsafe
                {
                    op.Init(bufPtr, buffer.Length, stream);
                }

                SyncResult result = AsyncContext.Write(op, sequenceNumber, timeout: -1);

                if (result == SyncResult.Completed)
                {
                    Exception? exception = op.Exception;

                    ReturnWriteOperation(op);

                    if (exception != null)
                    {
                        throw exception;
                    }
                    return;
                }

                throw new OperationCanceledException();
            }
        }

        internal ValueTask WriteAsync(ReadOnlyMemory<byte> source, CancellationToken cancellationToken, PipeStream? stream)
        {
            int bytesWritten = 0;
            if (AsyncContext.IsWriteReady(out int sequenceNumber) &&
                TryCompleteWrite(source.Span, stream, out bytesWritten, out Interop.ErrorInfo writeResult))
            {
                return writeResult.Error != Interop.Error.SUCCESS
                    ? ValueTask.FromException(Interop.GetExceptionForIoErrno(writeResult))
                    : default;
            }

            WriteOperation op = RentWriteOperation();
            op.Init(source.Slice(bytesWritten), cancellationToken, stream);

            AsyncResult result = AsyncContext.StartAsyncWrite(op, sequenceNumber, cancellationToken);

            if (result == AsyncResult.Pending)
            {
                return new ValueTask(op, op.Version);
            }
            else if (result == AsyncResult.Completed)
            {
                Exception? exception = op.Exception;
                ReturnWriteOperation(op);

                return exception != null
                    ? ValueTask.FromException(exception)
                    : default;
            }

            throw new OperationCanceledException();
        }

        private sealed class ReadOperation : UnixHandleAsyncContext.Operation, IValueTaskSource<int>
        {
            private readonly SafePipeHandle _owner;
            internal int BytesRead;
            internal Exception? Exception;
            private ManualResetValueTaskSourceCore<int> _mrvtsc;
            private Memory<byte> _buffer;
            private unsafe byte* _syncBuffer;
            private int _syncBufferLength;
            private PipeStream? _stream;
            private CancellationToken _cancellationToken;

            internal ReadOperation(SafePipeHandle owner)
                => _owner = owner;

            internal short Version
                => _mrvtsc.Version;

            internal unsafe void Init(byte* syncBuffer, int syncBufferLength, PipeStream? stream)
            {
                // SAFETY: To be audited
                unsafe
                {
                    _syncBuffer = syncBuffer;
                }
                _syncBufferLength = syncBufferLength;
                _stream = stream;
            }

            internal void Init(Memory<byte> buffer, CancellationToken cancellationToken, PipeStream? stream)
            {
                _buffer = buffer;
                _cancellationToken = cancellationToken;
                _stream = stream;
            }

            internal void Reset()
            {
                _buffer = default;
                // SAFETY: To be audited
                unsafe
                {
                    _syncBuffer = null;
                }
                _stream = null;
                _cancellationToken = default;
                Exception = null;
                _mrvtsc.Reset();
            }

            protected override bool TryCompleteOperation()
            {
                (int BytesRead, Interop.ErrorInfo ErrorInfo) readResult;

                // SAFETY: To be audited
                unsafe
                {
                    if (_syncBuffer != null)
                    {
                        Debug.Assert(_syncBufferLength > 0);
                        if (!_owner.TryCompleteRead(_syncBuffer, _syncBufferLength, _stream, out readResult))
                        {
                            return false;
                        }
                    }
                    else
                    {
                        Span<byte> span = _buffer.Span;
                        Debug.Assert(!span.IsEmpty);

                        fixed (byte* bufPtr = &MemoryMarshal.GetReference(span))
                        {
                            if (!_owner.TryCompleteRead(bufPtr, span.Length, _stream, out readResult))
                            {
                                return false;
                            }
                        }
                    }
                }

                BytesRead = readResult.BytesRead;
                if (readResult.ErrorInfo.Error != Interop.Error.SUCCESS)
                {
                    Exception = Interop.GetExceptionForIoErrno(readResult.ErrorInfo);
                }
                return true;
            }

            protected override void OnCompleted(OnCompletedResult result)
            {
                if (result == OnCompletedResult.Completed)
                {
                    if (Exception != null)
                    {
                        _mrvtsc.SetException(Exception);
                    }
                    else
                    {
                        _mrvtsc.SetResult(BytesRead);
                    }
                }
                else
                {
                    Debug.Assert(result is OnCompletedResult.Canceled or OnCompletedResult.Aborted);
                    _buffer = default;
                    // SAFETY: To be audited
                    unsafe
                    {
                        _syncBuffer = null;
                    }
                    _stream = null;
                    _mrvtsc.SetException(result == OnCompletedResult.Canceled
                        ? new OperationCanceledException(_cancellationToken)
                        : new OperationCanceledException());
                }
            }

            ValueTaskSourceStatus IValueTaskSource<int>.GetStatus(short token)
                => _mrvtsc.GetStatus(token);

            void IValueTaskSource<int>.OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
                => _mrvtsc.OnCompleted(continuation, state, token, flags);

            int IValueTaskSource<int>.GetResult(short token)
            {
                bool canPool = _mrvtsc.GetStatus(token) != ValueTaskSourceStatus.Canceled;
                try
                {
                    return _mrvtsc.GetResult(token);
                }
                finally
                {
                    if (canPool)
                    {
                        _owner.ReturnReadOperation(this);
                    }
                }
            }
        }

        private sealed class WriteOperation : UnixHandleAsyncContext.Operation, IValueTaskSource
        {
            private readonly SafePipeHandle _owner;
            internal Exception? Exception;
            private ManualResetValueTaskSourceCore<bool> _mrvtsc;
            private ReadOnlyMemory<byte> _buffer;
            private unsafe byte* _syncBuffer;
            private int _syncRemaining;
            private PipeStream? _stream;
            private CancellationToken _cancellationToken;

            internal WriteOperation(SafePipeHandle owner)
                => _owner = owner;

            internal short Version
                => _mrvtsc.Version;

            internal unsafe void Init(byte* syncBuffer, int syncRemaining, PipeStream? stream)
            {
                // SAFETY: To be audited
                unsafe
                {
                    _syncBuffer = syncBuffer;
                }
                _syncRemaining = syncRemaining;
                _stream = stream;
            }

            internal void Init(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken, PipeStream? stream)
            {
                _buffer = buffer;
                _cancellationToken = cancellationToken;
                _stream = stream;
            }

            internal void Reset()
            {
                _buffer = default;
                // SAFETY: To be audited
                unsafe
                {
                    _syncBuffer = null;
                }
                _stream = null;
                _cancellationToken = default;
                Exception = null;
                _mrvtsc.Reset();
            }

            protected override bool TryCompleteOperation()
            {
                Interop.ErrorInfo errorInfo;

                // SAFETY: To be audited
                unsafe
                {
                    if (_syncBuffer != null)
                    {
                        Debug.Assert(_syncRemaining > 0);

                        if (!_owner.TryCompleteWrite(_syncBuffer, _syncRemaining, _stream, out int bytesWritten, out errorInfo))
                        {
                            _syncBuffer += bytesWritten;
                            _syncRemaining -= bytesWritten;
                            return false;
                        }
                    }
                    else
                    {
                        ReadOnlySpan<byte> span = _buffer.Span;
                        Debug.Assert(!span.IsEmpty);

                        fixed (byte* bufPtr = &MemoryMarshal.GetReference(span))
                        {
                            if (!_owner.TryCompleteWrite(bufPtr, span.Length, _stream, out int bytesWritten, out errorInfo))
                            {
                                _buffer = _buffer.Slice(bytesWritten);
                                return false;
                            }
                        }
                    }
                }

                if (errorInfo.Error != Interop.Error.SUCCESS)
                {
                    Exception = Interop.GetExceptionForIoErrno(errorInfo);
                }
                return true;
            }

            protected override void OnCompleted(OnCompletedResult result)
            {
                if (result == OnCompletedResult.Completed)
                {
                    if (Exception != null)
                    {
                        _mrvtsc.SetException(Exception);
                    }
                    else
                    {
                        _mrvtsc.SetResult(default);
                    }
                }
                else
                {
                    Debug.Assert(result is OnCompletedResult.Canceled or OnCompletedResult.Aborted);
                    _buffer = default;
                    // SAFETY: To be audited
                    unsafe
                    {
                        _syncBuffer = null;
                    }
                    _stream = null;
                    _mrvtsc.SetException(result == OnCompletedResult.Canceled
                        ? new OperationCanceledException(_cancellationToken)
                        : new OperationCanceledException());
                }
            }

            ValueTaskSourceStatus IValueTaskSource.GetStatus(short token)
                => _mrvtsc.GetStatus(token);

            void IValueTaskSource.OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags)
                => _mrvtsc.OnCompleted(continuation, state, token, flags);

            void IValueTaskSource.GetResult(short token)
            {
                bool canPool = _mrvtsc.GetStatus(token) != ValueTaskSourceStatus.Canceled;
                try
                {
                    _mrvtsc.GetResult(token);
                }
                finally
                {
                    if (canPool)
                    {
                        _owner.ReturnWriteOperation(this);
                    }
                }
            }
        }

        private bool TryCompleteRead(Span<byte> buffer, PipeStream? stream, out (int BytesRead, Interop.ErrorInfo ErrorInfo) result)
        {
            fixed (byte* bufPtr = &MemoryMarshal.GetReference(buffer))
            {
                // SAFETY: To be audited
                unsafe
                {
                    return TryCompleteRead(bufPtr, buffer.Length, stream, out result);
                }
            }
        }

        private unsafe bool TryCompleteRead(byte* buffer, int length, PipeStream? stream, out (int BytesRead, Interop.ErrorInfo ErrorInfo) result)
        {
            int bytesRead;
            // SAFETY: To be audited
            unsafe
            {
                bytesRead = Interop.Sys.Read(this, buffer, length);
            }
            if (bytesRead < 0)
            {
                Interop.ErrorInfo errorInfo = Interop.Sys.GetLastErrorInfo();
                if (IsPending(errorInfo))
                {
                    result = default;
                    return false;
                }
                SetPipeStreamBrokenOnEPIPE(stream, errorInfo);
                result = (-1, errorInfo);
                return true;
            }

            result = (bytesRead, default);
            return true;
        }

        private bool TryCompleteWrite(ReadOnlySpan<byte> buffer, PipeStream? stream, out int bytesWritten, out Interop.ErrorInfo errorInfo)
        {
            fixed (byte* bufPtr = &MemoryMarshal.GetReference(buffer))
            {
                // SAFETY: To be audited
                unsafe
                {
                    return TryCompleteWrite(bufPtr, buffer.Length, stream, out bytesWritten, out errorInfo);
                }
            }
        }

        private unsafe bool TryCompleteWrite(byte* buffer, int length, PipeStream? stream, out int bytesWritten, out Interop.ErrorInfo errorInfo)
        {
            int totalBytesWritten = 0;
            while (true)
            {
                int written;
                // SAFETY: To be audited
                unsafe
                {
                    written = Interop.Sys.Write(this, buffer, length);
                }
                if (written < 0)
                {
                    errorInfo = Interop.Sys.GetLastErrorInfo();
                    bytesWritten = totalBytesWritten;
                    if (!IsPending(errorInfo))
                    {
                        SetPipeStreamBrokenOnEPIPE(stream, errorInfo);
                        return true;
                    }
                    return false;
                }

                totalBytesWritten += written;
                length -= written;
                if (length == 0)
                {
                    errorInfo = default;
                    bytesWritten = totalBytesWritten;
                    return true;
                }

                buffer += written;
            }
        }

        private static void SetPipeStreamBrokenOnEPIPE(PipeStream? stream, Interop.ErrorInfo errorInfo)
        {
            if (errorInfo.Error == Interop.Error.EPIPE && stream != null)
                stream.State = PipeState.Broken;
        }

        private static void CheckPipeCall(Interop.ErrorInfo errorInfo)
        {
            if (errorInfo.Error != Interop.Error.SUCCESS)
            {
                throw Interop.GetExceptionForIoErrno(errorInfo);
            }
        }

        private static bool IsPending(Interop.ErrorInfo errorInfo)
            => errorInfo.Error is Interop.Error.EAGAIN or Interop.Error.EWOULDBLOCK;
    }
}
