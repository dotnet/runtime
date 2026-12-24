// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System.Threading
{
    internal sealed unsafe partial class IOCompletionCallbackHelper
    {
        private readonly IOCompletionCallback _ioCompletionCallback;
        private readonly ExecutionContext _executionContext;

        public IOCompletionCallbackHelper(IOCompletionCallback ioCompletionCallback, ExecutionContext executionContext)
        {
            _ioCompletionCallback = ioCompletionCallback;
            _executionContext = executionContext;
        }

        internal static readonly Action<(IOCompletionCallback Callback, uint ErrorCode, uint NumBytes, nint Overlapped)> s_executionContextShim = IOCompletionCallback_Context;
        private static void IOCompletionCallback_Context((IOCompletionCallback Callback, uint ErrorCode, uint NumBytes, nint Overlapped) state)
        {
            state.Callback(state.ErrorCode, state.NumBytes, (NativeOverlapped*)state.Overlapped);
        }

        /// <summary>
        /// Runs the I/O completion callback associated with the given <see cref="NativeOverlapped"/>.
        /// </summary>
        /// <remarks>
        /// This method may change the execution context of the current thread.
        /// When calling it from a place other than the end of a thread pool work item, you must call
        /// <see cref="ExecutionContext.ResetThreadPoolThread"/> afterwards.
        /// </remarks>
        public static void PerformSingleIOCompletionCallbackUnsafe(uint errorCode, uint numBytes, NativeOverlapped* pNativeOverlapped)
        {
            Debug.Assert(pNativeOverlapped != null);

            Overlapped overlapped = Overlapped.GetOverlappedFromNative(pNativeOverlapped);
            object? callback = overlapped._callback;
            if (callback is IOCompletionCallback iocb)
            {
                // We got here because of UnsafePack (or) Pack with EC flow suppressed
                iocb(errorCode, numBytes, pNativeOverlapped);
                return;
            }

            if (callback == null)
            {
                // A callback was not provided
                return;
            }

            // We got here because of Pack
            Debug.Assert(callback is IOCompletionCallbackHelper);
            var helper = (IOCompletionCallbackHelper)callback;
            ExecutionContext.RunForThreadPoolUnsafe(helper._executionContext, s_executionContextShim, (helper._ioCompletionCallback, errorCode, numBytes, (nint)pNativeOverlapped));
        }
    }
}
