// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks.Sources;

namespace System.IO.Pipes
{
    public abstract partial class PipeStream : Stream
    {
        internal abstract class PipeValueTaskSource : IValueTaskSource<int>, IValueTaskSource
        {
            internal static readonly IOCompletionCallback s_ioCallback = /* SAFETY: To be audited */ unsafe((IOCompletionCallback)IOCallback);

            internal readonly PreAllocatedOverlapped _preallocatedOverlapped;
            internal PipeStream? _pipeStream; // null while the instance is cached for reuse
            internal MemoryHandle _memoryHandle;
            internal ManualResetValueTaskSourceCore<int> _source; // mutable struct; do not make this readonly
            internal unsafe NativeOverlapped* _overlapped;
            internal CancellationTokenRegistration _cancellationRegistration;
            /// <summary>
            /// 0 when the operation hasn't been scheduled, non-zero when either the operation has completed,
            /// in which case its value is a packed combination of the error code and number of bytes, or when
            /// the read/write call has finished scheduling the async operation.
            /// </summary>
            internal ulong _result;

            protected PipeValueTaskSource(PipeStream pipeStream)
            {
                _pipeStream = pipeStream;
                _source.RunContinuationsAsynchronously = true;
                _preallocatedOverlapped = PreAllocatedOverlapped.UnsafeCreate(s_ioCallback, this, null);
            }

            internal void Dispose()
            {
                ReleaseResources();
                _preallocatedOverlapped.Dispose();
            }

            internal void PrepareForOperation(ReadOnlyMemory<byte> memory = default)
            {
                _result = 0;
                _memoryHandle = memory.Pin();
                Debug.Assert(_pipeStream is not null);
                // SAFETY: To be audited
                unsafe
                {
                    _overlapped = _pipeStream._threadPoolBinding!.AllocateNativeOverlapped(_preallocatedOverlapped);
                }
            }

            public ValueTaskSourceStatus GetStatus(short token) => _source.GetStatus(token);
            public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) => _source.OnCompleted(continuation, state, token, flags);
            void IValueTaskSource.GetResult(short token) => GetResult(token);
            public int GetResult(short token)
            {
                try
                {
                    return _source.GetResult(token);
                }
                finally
                {
                    // Return the instance for reuse only when this call consumed the result of a completed operation.
                    // Getting a stale result (the instance may already be used by another operation) or the result
                    // of an operation that is still in progress must not affect the instance.
                    if (token == _source.Version && _source.GetStatus(token) != ValueTaskSourceStatus.Pending)
                    {
                        // The cached instance is rooted by its PreAllocatedOverlapped, so it must not reference the stream
                        // or the cancellation token source the operation was registered with.
                        // Otherwise, the stream and its handle could never be collected.
                        _cancellationRegistration = default;
                        PipeStream? pipeStream = _pipeStream;
                        Debug.Assert(pipeStream is not null);
                        _pipeStream = null;
                        pipeStream.TryToReuse(this);
                    }
                }
            }

            internal short Version => _source.Version;

            internal void RegisterForCancellation(CancellationToken cancellationToken)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Debug.Assert(_overlapped != null);
                }
                if (cancellationToken.CanBeCanceled)
                {
                    try
                    {
                        _cancellationRegistration = cancellationToken.UnsafeRegister(static (s, token) =>
                        {
                            PipeValueTaskSource vts = (PipeValueTaskSource)s!;
                            Debug.Assert(vts._pipeStream is not null);
                            if (vts._pipeStream.InternalHandle is { IsClosed: false } handle)
                            {
                                try
                                {
                                    // SAFETY: To be audited
                                    unsafe
                                    {
                                        Interop.Kernel32.CancelIoEx(handle, vts._overlapped);
                                    }
                                    // Ignore all failures: no matter whether it succeeds or fails, completion is handled via the IOCallback.
                                }
                                catch (ObjectDisposedException) { } // in case the SafeHandle is (erroneously) closed concurrently
                            }
                        }, this);
                    }
                    catch (OutOfMemoryException)
                    {
                        // Just in case trying to register OOMs, we ignore it in order to
                        // protect the higher-level calling code that would proceed to unpin
                        // memory that might be actively used by an in-flight async operation.
                    }
                }
            }

            internal void ReleaseResources()
            {
                // Ensure that any cancellation callback has either completed or will never run, so that
                // we don't try to access an overlapped for this operation after it's already been freed.
                _cancellationRegistration.Dispose();

                // Unpin any pinned buffer.
                _memoryHandle.Dispose();

                // Free the overlapped.
                // SAFETY: To be audited
                unsafe
                {
                    if (_overlapped != null)
                    {
                        Debug.Assert(_pipeStream is not null);
                        _pipeStream._threadPoolBinding!.FreeNativeOverlapped(_overlapped);
                        _overlapped = null;
                    }
                }
            }

            // After calling Read/WriteFile to start the asynchronous operation, the caller may configure cancellation,
            // and only after that should we allow for completing the operation, as completion needs to factor in work
            // done by that cancellation registration, e.g. unregistering.  As such, we use _result to both track who's
            // responsible for calling Complete and for passing the necessary data between parties.

            /// <summary>Invoked when the async operation finished being scheduled.</summary>
            internal void FinishedScheduling()
            {
                // Set the value to 1.  If it was already non-0, then the asynchronous operation already completed but
                // didn't call Complete, so we call Complete here.  The read result value is the data (packed) necessary
                // to make the call.
                ulong result = Interlocked.Exchange(ref _result, 1);
                if (result != 0)
                {
                    Complete(errorCode: (uint)result, numBytes: (uint)(result >> 32) & 0x7FFFFFFF);
                }
            }

            /// <summary>Invoked when the asynchronous operation has completed asynchronously.</summary>
            private static unsafe void IOCallback(uint errorCode, uint numBytes, NativeOverlapped* pOverlapped)
            {
                PipeValueTaskSource? vts;
                // SAFETY: To be audited
                unsafe
                {
                    vts = (PipeValueTaskSource?)ThreadPoolBoundHandle.GetNativeOverlappedState(pOverlapped);
                    Debug.Assert(vts is not null);
                    Debug.Assert(vts._overlapped == pOverlapped, "Overlaps don't match");
                }

                // Set the value to a packed combination of the error code and number of bytes (plus a high-bit 1
                // to ensure the value we're setting is non-zero).  If it was already non-0 (the common case), then
                // the call site already finished scheduling the async operation, in which case we're ready to complete.
                Debug.Assert(numBytes < int.MaxValue);
                if (Interlocked.Exchange(ref vts._result, (1ul << 63) | ((ulong)numBytes << 32) | errorCode) != 0)
                {
                    vts.Complete(errorCode, numBytes);
                }
            }

            private void Complete(uint errorCode, uint numBytes)
            {
                ReleaseResources();
                CompleteCore(errorCode, numBytes);
            }

            private protected abstract void CompleteCore(uint errorCode, uint numBytes);
        }

        internal sealed class ReadWriteValueTaskSource : PipeValueTaskSource
        {
            internal readonly bool _isWrite;

            internal ReadWriteValueTaskSource(PipeStream stream, bool isWrite) : base(stream) => _isWrite = isWrite;

            private protected override void CompleteCore(uint errorCode, uint numBytes)
            {
                Debug.Assert(_pipeStream is not null);

                if (!_isWrite)
                {
                    bool messageCompletion = true;

                    switch (errorCode)
                    {
                        case Interop.Errors.ERROR_BROKEN_PIPE:
                        case Interop.Errors.ERROR_PIPE_NOT_CONNECTED:
                        case Interop.Errors.ERROR_NO_DATA:
                            errorCode = 0;
                            break;

                        case Interop.Errors.ERROR_MORE_DATA:
                            errorCode = 0;
                            messageCompletion = false;
                            break;
                    }

                    _pipeStream.UpdateMessageCompletion(messageCompletion);
                }

                switch (errorCode)
                {
                    case 0:
                        // Success
                        _source.SetResult((int)numBytes);
                        break;

                    case Interop.Errors.ERROR_OPERATION_ABORTED:
                        // Cancellation
                        CancellationToken ct = _cancellationRegistration.Token;
                        _source.SetException(ct.IsCancellationRequested ? new OperationCanceledException(ct) : new OperationCanceledException());
                        break;

                    default:
                        // Failure
                        _source.SetException(_pipeStream.WinIOError((int)errorCode));
                        break;
                }
            }
        }

        internal sealed class ConnectionValueTaskSource : PipeValueTaskSource
        {
            internal ConnectionValueTaskSource(NamedPipeServerStream server) : base(server) { }

            private protected override void CompleteCore(uint errorCode, uint numBytes)
            {
                Debug.Assert(_pipeStream is not null);

                switch (errorCode)
                {
                    case 0:
                    case Interop.Errors.ERROR_PIPE_CONNECTED: // special case for when the client has already connected to us
                        // Success
                        _pipeStream.State = PipeState.Connected;
                        _source.SetResult((int)numBytes);
                        break;

                    case Interop.Errors.ERROR_OPERATION_ABORTED:
                        // Cancellation
                        CancellationToken ct = _cancellationRegistration.Token;
                        _source.SetException(ct.CanBeCanceled && !ct.IsCancellationRequested ? Error.GetOperationAborted() : new OperationCanceledException(ct));
                        break;

                    default:
                        // Failure
                        _source.SetException(Win32Marshal.GetExceptionForWin32Error((int)errorCode));
                        break;
                }
            }
        }
    }
}
