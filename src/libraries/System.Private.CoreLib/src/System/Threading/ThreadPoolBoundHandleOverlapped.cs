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
        internal readonly object? _userState;
        internal readonly PreAllocatedOverlapped? _preAllocated;

        internal NativeOverlapped* NativeOverlapped
        {
            get
            {
                Debug.Assert(_pNativeOverlapped is not null);
                return _pNativeOverlapped;
            }
        }

        internal ThreadPoolBoundHandle? _boundHandle;
        internal bool _completed;

        public ThreadPoolBoundHandleOverlapped(IOCompletionCallback callback, object? state, object? pinData, PreAllocatedOverlapped? preAllocated, bool flowExecutionContext)
        {
            _userState = state;
            _preAllocated = preAllocated;

            _ = PackCore(callback, pinData, flowExecutionContext);
            Debug.Assert(_pNativeOverlapped is not null);
        }

        internal override void PerformCallbackUnsafe(uint errorCode, uint numBytes)
        {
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

            base.PerformCallbackUnsafe(errorCode, numBytes);
        }
    }
}
