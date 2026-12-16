// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;

namespace System.Threading
{
    /// <summary>
    /// Overlapped subclass adding data needed by ThreadPoolBoundHandle.
    /// </summary>
    internal sealed unsafe class ThreadPoolBoundHandleOverlapped : Overlapped
    {
        private static readonly IOCompletionCallback s_completionCallback = CompletionCallback;

        private readonly IOCompletionCallback _userCallback;
        private readonly ExecutionContext? _executionContext;
        internal readonly object? _userState;
        internal readonly PreAllocatedOverlapped? _preAllocated;

        internal NativeOverlapped* _nativeOverlapped;
        internal ThreadPoolBoundHandle? _boundHandle;
        internal bool _completed;

        public ThreadPoolBoundHandleOverlapped(IOCompletionCallback callback, object? state, object? pinData, PreAllocatedOverlapped? preAllocated, bool flowExecutionContext)
        {
            _userCallback = callback;
            if (flowExecutionContext)
            {
                _executionContext = ExecutionContext.Capture() is { IsDefault: false } ec ? ec : null;
            }
            _userState = state;
            _preAllocated = preAllocated;

            // We capture the ExecutionContext ourselves.
            _nativeOverlapped = UnsafePack(s_completionCallback, pinData);
            _nativeOverlapped->OffsetLow = 0; // CLR reuses NativeOverlapped instances and does not reset these
            _nativeOverlapped->OffsetHigh = 0;
        }

        /// <summary>
        /// Runs the I/O completion callback associated with this <see cref="ThreadPoolBoundHandleOverlapped"/>.
        /// </summary>
        /// <remarks>
        /// Calling this method has the same caveats as calling <see cref="IOCompletionCallbackHelper.PerformSingleIOCompletionCallbackUnsafe"/>.
        /// </remarks>
        public void RunCompletionCallbackUnsafe(uint errorCode, uint numBytes, NativeOverlapped* nativeOverlapped)
        {
            Debug.Assert(Unpack(nativeOverlapped) == this);
            //
            // The Win32 thread pool implementation of ThreadPoolBoundHandle does not permit reuse of NativeOverlapped
            // pointers without freeing them and allocating new a new one.  We need to ensure that code using the CLR
            // ThreadPool implementation follows those rules.
            //
            if (_completed)
                throw new InvalidOperationException(SR.InvalidOperation_NativeOverlappedReused);

            _completed = true;

            if (_boundHandle == null)
                throw new InvalidOperationException(SR.Argument_NativeOverlappedAlreadyFree);

            if (_executionContext is null)
            {
                _userCallback(errorCode, numBytes, nativeOverlapped);
                return;
            }

            ExecutionContext.RunForThreadPoolUnsafe(_executionContext, IOCompletionCallbackHelper.s_executionContextShim, (_userCallback, errorCode, numBytes, (nint)nativeOverlapped));
        }

        private static void CompletionCallback(uint errorCode, uint numBytes, NativeOverlapped* nativeOverlapped)
        {
            ThreadPoolBoundHandleOverlapped overlapped = (ThreadPoolBoundHandleOverlapped)Unpack(nativeOverlapped);
            overlapped.RunCompletionCallbackUnsafe(errorCode, numBytes, nativeOverlapped);
            // No need to reset the ExecutionContext here, since this will be called from PerformSingleIOCompletionCallback,
            // whose callers have the obligation to do so if applicable.
        }
    }
}
