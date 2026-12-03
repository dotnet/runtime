// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using System.Threading;

namespace System.Runtime.InteropServices.JavaScript
{
    /// <summary>
    /// Represents a bound imported or exported JavaScript function and contains information necessary to invoke it.
    /// This API supports JSImport infrastructure and is not intended to be used directly from your code.
    /// </summary>
    [CLSCompliant(false)]
    [SupportedOSPlatform("browser")]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class JSFunctionBinding
    {
        /// <summary>
        /// This API supports JSImport infrastructure and is not intended to be used directly from your code.
        /// </summary>
        internal JSFunctionBinding() { }

        #region intentionally opaque internal structure

        internal unsafe JSBindingHeader* Header;
        internal unsafe JSBindingType* Sigs;// points to first arg, not exception, not result
        internal static volatile uint nextImportHandle = 1;
        internal int ImportHandle;
        internal bool IsAsync;
        internal bool IsDiscardNoWait;
#if FEATURE_WASM_MANAGED_THREADS
        // HTTP and WebSocket imports of System.Net.*, see JSProxyContext.SealJSImportCapturing
        internal bool IsNetworking;
#endif
#if DEBUG
        internal string? FunctionName;
#endif

        // keep in sync with JSBindingHeaderOffsets in marshal.ts
        [StructLayout(LayoutKind.Explicit, Pack = 4)]
        internal struct JSBindingHeader
        {
            internal const int JSMarshalerSignatureHeaderSize = 4 * 8; // without Exception and Result

            [FieldOffset(0)]
            public int Version;
            [FieldOffset(4)]
            public int ArgumentCount;
            [FieldOffset(8)]
            public int ImportHandle;
            [FieldOffset(16)]
            public int FunctionNameOffset;
            [FieldOffset(20)]
            public int FunctionNameLength;
            [FieldOffset(24)]
            public int ModuleNameOffset;
            [FieldOffset(28)]
            public int ModuleNameLength;
            [FieldOffset(32)]
            public JSBindingType Exception;
            [FieldOffset(64)]
            public JSBindingType Result;
        }

        // keep in sync with JSBindingTypeOffsets in marshal.ts
        [StructLayout(LayoutKind.Explicit, Pack = 4, Size = 32)]
        internal struct JSBindingType
        {
            [FieldOffset(0)]
            internal MarshalerType Type;
            [FieldOffset(16)]
            internal MarshalerType ResultMarshalerType;
            [FieldOffset(20)]
            internal MarshalerType Arg1MarshalerType;
            [FieldOffset(24)]
            internal MarshalerType Arg2MarshalerType;
            [FieldOffset(28)]
            internal MarshalerType Arg3MarshalerType;
        }

        internal unsafe int ArgumentCount
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return Header[0].ArgumentCount;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                Header[0].ArgumentCount = value;
            }
        }

        internal unsafe int Version
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return Header[0].Version;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                Header[0].Version = value;
            }
        }

        internal unsafe JSBindingType Result
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return Header[0].Result;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                Header[0].Result = value;
            }
        }

        internal unsafe JSBindingType Exception
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return Header[0].Exception;
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                Header[0].Exception = value;
            }
        }

        // one based position of args, not exception, not result
        internal unsafe JSBindingType this[int position]
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return Sigs[position - 1];
            }
        }

        #endregion

        /// <summary>
        /// Invokes a previously bound JavaScript function using the provided span to transport argument and return values.
        /// This API supports JSImport infrastructure and is not intended to be used directly from your code.
        /// </summary>
        /// <param name="signature">Generated metadata about the method signature used for marshaling.</param>
        /// <param name="arguments">The intermediate buffer with marshalled arguments.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public static void InvokeJS(JSFunctionBinding signature, Span<JSMarshalerArgument> arguments)
        {
            InvokeJSImportImpl(signature, arguments);
        }

        /// <summary>
        /// Locates and binds a JavaScript function given name and module so that it can later be invoked by managed callers.
        /// This API supports JSImport infrastructure and is not intended to be used directly from your code.
        /// </summary>
        /// <param name="functionName">The name of the exported JavaScript function.</param>
        /// <param name="moduleName">The name of the ES6 module.</param>
        /// <param name="signatures">The metadata about the signature of the marshaled parameters.</param>
        /// <returns>The method metadata.</returns>
        /// <exception cref="PlatformNotSupportedException">The method is executed on an architecture other than WebAssembly.</exception>
        // JavaScriptExports need to be protected from trimming because they are used from C/JS code which IL linker can't see
        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods, "System.Runtime.InteropServices.JavaScript.JavaScriptExports", "System.Runtime.InteropServices.JavaScript")]
        // PromiseHolderCount has no callers here, it is read by the leak tests through UnsafeAccessor
        [DynamicDependency("get_PromiseHolderCount", typeof(JSFunctionBinding))]
        public static JSFunctionBinding BindJSFunction(string functionName, string moduleName, ReadOnlySpan<JSMarshalerType> signatures)
        {
            if (RuntimeInformation.OSArchitecture != Architecture.Wasm)
                throw new PlatformNotSupportedException();

            return BindJSImportImpl(functionName, moduleName, signatures);
        }

        /// <summary>
        /// Binds a specific managed function wrapper so that it can later be invoked by JavaScript callers.
        /// This API supports JSImport infrastructure and is not intended to be used directly from your code.
        /// </summary>
        /// <param name="fullyQualifiedName">The fully qualified name of the exported method.</param>
        /// <param name="signatureHash">The hash of the signature metadata.</param>
        /// <param name="signatures">The metadata about the signature of the marshaled parameters.</param>
        /// <returns>The method metadata.</returns>
        /// <exception cref="PlatformNotSupportedException">The method is executed on architecture other than WebAssembly.</exception>
        public static JSFunctionBinding BindManagedFunction(string fullyQualifiedName, int signatureHash, ReadOnlySpan<JSMarshalerType> signatures)
        {
            if (RuntimeInformation.OSArchitecture != Architecture.Wasm)
                throw new PlatformNotSupportedException();

            // this could be called by assembly module initializer from Net7 code-gen
            // on wrong thread, in which case we will bind it to UI thread

            return JSHostImplementation.BindManagedFunction(fullyQualifiedName, signatureHash, signatures);
        }

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static unsafe void InvokeJSFunction(JSObject jsFunction, Span<JSMarshalerArgument> arguments)
        {
            jsFunction.AssertNotDisposed();

#if FEATURE_WASM_MANAGED_THREADS
            ref JSMarshalerArgument exc = ref arguments[0];
            exc.slot.CallerNativeTID = JSProxyContext.GetNativeThreadId();
            DispatchToRealm(jsFunction.ProxyContext, Interop.Runtime.OpInvokeJSFunction, jsFunction.JSHandle, arguments);
#else
            InvokeJSFunctionCurrent(jsFunction, arguments);
#endif
        }

#if !FEATURE_WASM_MANAGED_THREADS
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static unsafe void InvokeJSFunctionCurrent(JSObject jsFunction, Span<JSMarshalerArgument> arguments)
        {
            var functionHandle = (int)jsFunction.JSHandle;
            fixed (JSMarshalerArgument* ptr = arguments)
            {
                Interop.Runtime.InvokeJSFunction(functionHandle, (nint)ptr);
                ref JSMarshalerArgument exceptionArg = ref arguments[0];
                if (exceptionArg.slot.Type != MarshalerType.None)
                {
                    JSHostImplementation.ThrowException(ref exceptionArg);
                }
            }
        }
#else
        // Blocks until the JS realm of the target context handles the call. While waiting, this thread
        // handles synchronous calls from that realm, so JS can call back into this thread.
        private static unsafe void DispatchToRealm(JSProxyContext targetContext, int op, nint arg0, Span<JSMarshalerArgument> arguments)
        {
            ObjectDisposedException.ThrowIf(targetContext._isDisposed || targetContext._isRealmUninstalled, targetContext);
            int result;
            fixed (JSMarshalerArgument* ptr = arguments)
            {
                result = Interop.Runtime.DispatchToRealm(targetContext.JSNativeTID, op, arg0, (nint)ptr);
            }
            // the JSWebWorker stopped after the check above
            ObjectDisposedException.ThrowIf(result == Interop.Runtime.ResultClosed, targetContext);
            ref JSMarshalerArgument exceptionArg = ref arguments[0];
            if (exceptionArg.slot.Type != MarshalerType.None)
            {
                JSHostImplementation.ThrowException(ref exceptionArg);
            }
        }
#endif

        // A pre-created holder has no JS-side proxy until JS adopts it, so a missed release is
        // invisible to any JS-side census. Read from the leak tests with UnsafeAccessor.
        private static int PromiseHolderCount => JSProxyContext.AssertIsInteropThread().PromiseHolderCount;

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static unsafe void InvokeJSImportImpl(JSFunctionBinding signature, Span<JSMarshalerArgument> arguments)
        {
            ref JSMarshalerArgument exc = ref arguments[0];
            ref JSMarshalerArgument res = ref arguments[1];
#if FEATURE_WASM_MANAGED_THREADS
            var targetContext = JSProxyContext.SealJSImportCapturing(signature.IsNetworking);
            exc.slot.CallerNativeTID = JSProxyContext.GetNativeThreadId();
            exc.slot.ContextHandle = targetContext.ContextHandle;
            res.slot.ContextHandle = targetContext.ContextHandle;
#else
            var targetContext = JSProxyContext.MainThreadContext;
#endif

            JSHostImplementation.PromiseHolder? preCreatedHolder = null;
            if (signature.IsAsync)
            {
                // pre-allocate the result handle and Task
                var holder = targetContext.CreatePromiseHolder();
                preCreatedHolder = holder;
                res.slot.Type = MarshalerType.TaskPreCreated;
                res.slot.GCHandle = holder.GCHandle;
            }

            if (signature.IsDiscardNoWait)
            {
                arguments[1].slot.Type = MarshalerType.DiscardNoWait;
            }

#if FEATURE_WASM_MANAGED_THREADS
            try
            {
                // The JS realm binds the import on the first call, see invokeJSImportBySignature in invoke-js.ts.
                // Async imports are dispatched synchronously too: the call returns as soon as JS returns the promise.
                DispatchToRealm(targetContext, Interop.Runtime.OpInvokeJSImportBySignature, (nint)signature.Header, arguments);

                // if js synchronously returned null
                if (signature.IsAsync && arguments[1].slot.Type == MarshalerType.None)
                {
                    targetContext.ReleasePromiseHolder(preCreatedHolder!.GCHandle);
                    // cleared so the catch below does not release it a second time
                    preCreatedHolder = null;
                }
            }
            catch
            {
                // JS threw before it could take ownership of the pre-created holder
                if (preCreatedHolder != null)
                {
                    targetContext.ReleasePromiseHolder(preCreatedHolder.GCHandle);
                }
                throw;
            }
#else
            try
            {
                InvokeJSImportCurrent(signature, arguments);
            }
            catch
            {
                // JS threw before it could take ownership of the pre-created holder
                if (preCreatedHolder != null)
                {
                    targetContext.ReleasePromiseHolder(preCreatedHolder.GCHandle);
                }
                throw;
            }

            if (signature.IsAsync)
            {
                // if js synchronously returned null
                if (arguments[1].slot.Type == MarshalerType.None)
                {
                    targetContext.ReleasePromiseHolder(preCreatedHolder!.GCHandle);
                }
            }
#endif
        }

#if !FEATURE_WASM_MANAGED_THREADS
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static unsafe void InvokeJSImportCurrent(JSFunctionBinding signature, Span<JSMarshalerArgument> arguments)
        {
            fixed (JSMarshalerArgument* args = arguments)
            {
                Interop.Runtime.InvokeJSImportST(signature.ImportHandle, (nint)args);
            }

            ref JSMarshalerArgument exceptionArg = ref arguments[0];
            if (exceptionArg.slot.Type != MarshalerType.None)
            {
                JSHostImplementation.ThrowException(ref exceptionArg);
            }
        }
#endif

        internal static unsafe JSFunctionBinding BindJSImportImpl(string functionName, string moduleName, ReadOnlySpan<JSMarshalerType> signatures)
        {
            var signature = JSHostImplementation.GetMethodSignature(signatures, functionName, moduleName);

#if !FEATURE_WASM_MANAGED_THREADS

            nint exceptionPtr = Interop.Runtime.BindJSImportST(signature.Header);
            JSHostImplementation.FreeMethodSignatureBuffer(signature);
            if (exceptionPtr != IntPtr.Zero)
            {
                var message = Marshal.PtrToStringUni(exceptionPtr)!;
                NativeMemory.Free((void*)exceptionPtr);
                throw new JSException(message);
            }

#endif

            return signature;
        }

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static unsafe void ResolveOrRejectPromise(JSProxyContext targetContext, Span<JSMarshalerArgument> arguments)
        {
            ref JSMarshalerArgument exc = ref arguments[0];
#if FEATURE_WASM_MANAGED_THREADS
            exc.slot.CallerNativeTID = JSProxyContext.GetNativeThreadId();
            DispatchToRealm(targetContext, Interop.Runtime.OpResolveOrRejectPromise, 0, arguments);
#else
            fixed (JSMarshalerArgument* ptr = arguments)
            {
                Interop.Runtime.ResolveOrRejectPromise((nint)ptr);
                if (exc.slot.Type != MarshalerType.None)
                {
                    JSHostImplementation.ThrowException(ref exc);
                }
            }
#endif
        }
    }
}
