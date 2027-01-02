// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;

namespace System.Runtime.InteropServices.JavaScript
{
    public partial class JSObject
    {
        internal nint JSHandle;
        internal JSProxyContext ProxyContext;

        public SynchronizationContext SynchronizationContext
        {
            get
            {
#if FEATURE_WASM_MANAGED_THREADS
                return ProxyContext.SynchronizationContext;
#else
                throw new PlatformNotSupportedException();
#endif
            }
        }

        internal bool _isDisposed;

        internal JSObject(IntPtr jsHandle, JSProxyContext ctx)
        {
            ProxyContext = ctx;
            JSHandle = jsHandle;
        }

        /// <inheritdoc />
        public override bool Equals([NotNullWhen(true)] object? obj) => obj is JSObject other && JSHandle == other.JSHandle;

        /// <inheritdoc />
        public override int GetHashCode() => (int)JSHandle;

        /// <inheritdoc />
        public override string ToString() => $"(js-obj js '{JSHandle}')";

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal void AssertNotDisposed()
        {
#if FEATURE_WASM_MANAGED_THREADS
            lock (ProxyContext)
#endif
            {
                ObjectDisposedException.ThrowIf(IsDisposed, this);
            }
        }

        internal void DisposeImpl(bool skipJsCleanup = false, bool isFinalizing = false)
        {
            if (!_isDisposed)
            {
                JSProxyContext.ReleaseCSOwnedObject(this, skipJsCleanup, isFinalizing);
            }
        }

        ~JSObject()
        {
#if FEATURE_BROWSER_MAIN_INTEROP
            // Only Main owns the handle table. Leave both the proxy bookkeeping
            // and JS handle release there, including the finalizer's reacquisition check.
            unsafe
            {
                GCHandle handle = GCHandle.Alloc(this);
                Interop.Runtime.MainPostResult posted = Interop.Runtime.PostMainFinalizer(&FinalizeOnMain, GCHandle.ToIntPtr(handle));
                if (posted != Interop.Runtime.MainPostResult.Posted)
                {
                    handle.Free();
                    // The realm and its handles are discarded when Main stops.
                    if (posted != Interop.Runtime.MainPostResult.Stopping)
                        Environment.FailFast("Failed to post JSObject finalization to managed Main.");
                }
            }
#else
            DisposeImpl(isFinalizing: true);
#endif
        }

#if FEATURE_BROWSER_MAIN_INTEROP
        [UnmanagedCallersOnly]
        private static void FinalizeOnMain(nint arg)
        {
            GCHandle handle = GCHandle.FromIntPtr(arg);
            var proxy = (JSObject)handle.Target!;
            handle.Free();
            proxy.DisposeImpl(isFinalizing: true);
        }
#endif

        /// <summary>
        /// Releases any resources used by the proxy and discards the reference to its target JavaScript object.
        /// </summary>
        public void Dispose()
        {
            DisposeImpl();
        }
    }
}
