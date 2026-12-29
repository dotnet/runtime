// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Threading;

namespace System.Runtime.InteropServices.JavaScript
{
    /// <summary>
    /// Contains the storage and type information for an argument or return value on the native stack.
    /// This API supports JSImport infrastructure and is not intended to be used directly from your code.
    /// </summary>
    [SupportedOSPlatform("browser")]
    [CLSCompliant(false)]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public partial struct JSMarshalerArgument
    {
        internal JSMarshalerArgumentImpl slot;

        // keep in sync with JSMarshalerArgumentOffsets in marshal.ts
        // The layout uses pointer-sized fields rather than fixed offsets, so the same assembly matches
        // both wasm (size 32) and wasm64 (size 56).
        [StructLayout(LayoutKind.Sequential)]
        internal struct JSMarshalerArgumentImpl
        {
            internal JSMarshalerArgumentValue Value;

            internal int Length;

            /// <summary>
            /// Discriminators
            /// </summary>
            internal MarshalerKind Kind;
            internal MarshalerKind ElementKind;

            internal IntPtr ContextHandle;

            internal bool ReceiverShouldFree; // note this is 1 byte

            internal IntPtr CallerNativeTID;

            internal IntPtr SyncDoneSemaphorePtr;
        }

        [StructLayout(LayoutKind.Explicit)]
        internal struct JSMarshalerArgumentValue
        {
            [FieldOffset(0)]
            internal unsafe bool BooleanValue;  // note this is 1 byte
            [FieldOffset(0)]
            internal unsafe byte ByteValue;
            [FieldOffset(0)]
            internal unsafe char CharValue;
            [FieldOffset(0)]
            internal unsafe short Int16Value;
            [FieldOffset(0)]
            internal unsafe int Int32Value;
            [FieldOffset(0)]
            internal unsafe long Int64Value;// must be aligned to 8 because of HEAPI64 alignment
            [FieldOffset(0)]
            internal unsafe float SingleValue;
            [FieldOffset(0)]
            internal unsafe double DoubleValue;// must be aligned to 8 because of Module.HEAPF64 view alignment
            [FieldOffset(0)]
            internal unsafe IntPtr IntPtrValue;

            // The JS or GC handle follows the first pointer-sized slot, so its offset depends on the pointer size.
            // Both names map to the same storage.
            [FieldOffset(0)]
            internal unsafe JSMarshalerArgumentHandle JSHandle;
            [FieldOffset(0)]
            internal unsafe JSMarshalerArgumentHandle GCHandle;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct JSMarshalerArgumentHandle
        {
            private IntPtr _intPtrValue;
            internal IntPtr Value;
        }

        /// <summary>
        /// This API supports JSImport infrastructure and is not intended to be used directly from your code.
        /// </summary>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void Initialize()
        {
            slot.Kind = MarshalerKind.None;
#if FEATURE_WASM_MANAGED_THREADS
            // we know that this is at the start of some JSImport call, but we don't know yet what would be the target thread
            // also this is called multiple times
            JSProxyContext.JSImportWithUnknownContext();
            slot.ContextHandle = IntPtr.Zero;
#endif
            slot.ReceiverShouldFree = false;
        }

#if FEATURE_WASM_MANAGED_THREADS
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal void InitializeWithContext(JSProxyContext knownProxyContext)
        {
            slot.Kind = MarshalerKind.None;
            slot.ContextHandle = knownProxyContext.ContextHandle;
            slot.ReceiverShouldFree = false;
        }
#endif
        // this is always called from ToManaged() marshaler
#pragma warning disable CA1822 // Mark members as static
        internal JSProxyContext ToManagedContext
#pragma warning restore CA1822 // Mark members as static
        {
            get
            {
#if !FEATURE_WASM_MANAGED_THREADS
                return JSProxyContext.MainThreadContext;
#else
                // ContextHandle always has to be set
                // during JSImport, this is marshaling result/exception and it would be set by:
                //    - InvokeJSImport implementation
                //    - ActionJS.InvokeJS
                //    - ResolveVoidPromise/ResolvePromise/RejectPromise
                // during JSExport, this is marshaling parameters and it would be set by:
                //    - alloc_stack_frame
                //    - set_js_handle/set_gc_handle
                if (slot.ContextHandle == IntPtr.Zero)
                {
                    Environment.FailFast($"ContextHandle not set (ManagedThreadId {Environment.CurrentManagedThreadId}): {Environment.NewLine} {Environment.StackTrace}");
                }
                var proxyContextGCHandle = (GCHandle)slot.ContextHandle;
                var argumentContext = (JSProxyContext)proxyContextGCHandle.Target!;
                return argumentContext;
#endif
            }
        }

        // this is always called from ToJS() marshaler
#pragma warning disable CA1822 // Mark members as static
        internal JSProxyContext ToJSContext
#pragma warning restore CA1822 // Mark members as static
        {
            get
            {
#if !FEATURE_WASM_MANAGED_THREADS
                return JSProxyContext.MainThreadContext;
#else
                if (JSProxyContext.CapturingState == JSProxyContext.JSImportOperationState.JSImportParams)
                {
                    // we are called from ToJS, during JSImport
                    // we need to check for captured or default context
                    return JSProxyContext.CurrentOperationContext;
                }
                // ContextHandle must be set be set by JS side of JSExport, and we are marshaling result of JSExport
                var proxyContextGCHandle = slot.ContextHandle;
                if (proxyContextGCHandle == IntPtr.Zero)
                {
                    Environment.FailFast($"ContextHandle not set, ManagedThreadId: {Environment.CurrentManagedThreadId}. {Environment.NewLine} {Environment.StackTrace}");
                }
                var argumentContext = (JSProxyContext)((GCHandle)proxyContextGCHandle).Target!;
                return argumentContext;
#endif
            }
        }

        // make sure that we are on a thread with JS interop and that it matches the target of the argument
#pragma warning disable CA1822 // Mark members as static
        internal JSProxyContext AssertCurrentThreadContext()
#pragma warning restore CA1822 // Mark members as static
        {
#if !FEATURE_WASM_MANAGED_THREADS
            return JSProxyContext.MainThreadContext;
#else
            var currentThreadContext = JSProxyContext.CurrentThreadContext;
            if (currentThreadContext == null)
            {
                Environment.FailFast($"Must be called on same thread with JS interop, ManagedThreadId: {Environment.CurrentManagedThreadId}. {Environment.NewLine} {Environment.StackTrace}");
            }
            if (slot.ContextHandle != currentThreadContext.ContextHandle)
            {
                Environment.FailFast($"Must be called on same thread which created the stack frame, ManagedThreadId: {Environment.CurrentManagedThreadId}. {Environment.NewLine} {Environment.StackTrace}");
            }
            return currentThreadContext;
#endif
        }
    }
}
