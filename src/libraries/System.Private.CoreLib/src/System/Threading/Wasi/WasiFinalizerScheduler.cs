// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Threading
{
    // Bridges the CoreCLR finalizer machinery to the WASI event loop.
    // EnableFinalization runs inside the GC, so it cannot re-enter managed
    // code or the ThreadPool directly. Instead the native side sets an
    // atomic flag (WasiFinalizer_Schedule) that WasiEventLoop drains at a
    // safe point via TryClearPending + RunWorker.
    internal static partial class WasiFinalizerScheduler
    {
#if CORECLR
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
#endif
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "WasiFinalizer_TryClearPending")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool TryClearPendingFinalization();

#if CORECLR
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
#endif
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "WasiFinalizer_RunWorker")]
        internal static unsafe partial void ExecuteFinalizationCallback();

        internal static void DrainIfPending()
        {
            // SAFETY: To be audited
            unsafe
            {
                if (TryClearPendingFinalization())
                {
                    ExecuteFinalizationCallback();
                }
            }
        }
    }
}
