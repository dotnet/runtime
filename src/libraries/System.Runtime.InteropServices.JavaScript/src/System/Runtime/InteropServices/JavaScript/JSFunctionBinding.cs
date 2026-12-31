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
    public sealed partial class JSFunctionBinding
    {
        /// <summary>
        /// This API supports JSImport infrastructure and is not intended to be used directly from your code.
        /// </summary>
        internal JSFunctionBinding() { }

        #region intentionally opaque internal structure

        internal unsafe JSBindingHeader* Header;
        internal static volatile uint nextImportHandle = 1;
        internal int ImportHandle;
        internal bool IsAsync;
        internal bool IsDiscardNoWait;
#if DEBUG
        internal string? FunctionName;
#endif

        // The signature buffer, version 3:
        //   | header (32 bytes) | type references: ushort[2 + ArgumentCount], padded to 4 | type table: TypeCount entries | names (UTF-16) |
        // There is one type reference per argument slot: 0 is the exception, 1 the result, 2 and up the arguments.
        // A reference is an index into the type table. Entry 0 is None and means "no child".

        // keep in sync with JSBindingHeaderOffsets in types.ts
        [StructLayout(LayoutKind.Explicit, Pack = 4)]
        internal struct JSBindingHeader
        {
            internal const int JSMarshalerSignatureHeaderSize = 4 * 8;

            [FieldOffset(0)]
            public unsafe int Version;
            [FieldOffset(4)]
            public unsafe int ArgumentCount;
            [FieldOffset(8)]
            public unsafe int ImportHandle;
            [FieldOffset(12)]
            public unsafe ushort TypeTableOffset;
            [FieldOffset(14)]
            public unsafe ushort TypeCount;
            [FieldOffset(16)]
            public unsafe int FunctionNameOffset;
            [FieldOffset(20)]
            public unsafe int FunctionNameLength;
            [FieldOffset(24)]
            public unsafe int ModuleNameOffset;
            [FieldOffset(28)]
            public unsafe int ModuleNameLength;
        }

        // One node of the type tree. The children are references into the same table, and always point backwards.
        // No field is wider than 16 bits, so the entries need only 2-byte alignment, which also keeps the UTF-16 names after the table aligned.
        // keep in sync with JSTypeEntryOffsets and JSTypeEntrySize in types.ts
        [StructLayout(LayoutKind.Explicit, Pack = 2, Size = 10)]
        internal struct JSTypeEntry
        {
            [FieldOffset(0)]
            internal unsafe MarshalerKind Kind;
            // Task result, Func result, or Nullable underlying type
            [FieldOffset(2)]
            internal unsafe ushort Result;
            // array, span or segment element, or delegate argument 1
            [FieldOffset(4)]
            internal unsafe ushort Arg1;
            [FieldOffset(6)]
            internal unsafe ushort Arg2;
            [FieldOffset(8)]
            internal unsafe ushort Arg3;

            internal readonly bool IsSameAs(in JSTypeEntry other)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Kind == other.Kind && Result == other.Result && Arg1 == other.Arg1 && Arg2 == other.Arg2 && Arg3 == other.Arg3;
                }
            }
        }

        internal int ArgumentCount
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Header[0].ArgumentCount;
                }
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                // SAFETY: To be audited
                unsafe
                {
                    Header[0].ArgumentCount = value;
                }
            }
        }

        internal int Version
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Header[0].Version;
                }
            }
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            set
            {
                // SAFETY: To be audited
                unsafe
                {
                    Header[0].Version = value;
                }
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
#if FEATURE_BROWSER_MAIN_INTEROP
        [DynamicDependency(nameof(InvokeWithCallScopedCallback), typeof(JSFunctionBinding))]
#endif
        public static JSFunctionBinding BindJSFunction(string functionName, string moduleName, ReadOnlySpan<JSMarshalerType> signatures)
        {
            if (RuntimeInformation.OSArchitecture is not (Architecture.Wasm or Architecture.Wasm64))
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
            if (RuntimeInformation.OSArchitecture is not (Architecture.Wasm or Architecture.Wasm64))
                throw new PlatformNotSupportedException();

            // this could be called by assembly module initializer from Net7 code-gen
            // on wrong thread, in which case we will bind it to UI thread

            return JSHostImplementation.BindManagedFunction(fullyQualifiedName, signatureHash, signatures);
        }

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static void InvokeJSFunction(JSObject jsFunction, Span<JSMarshalerArgument> arguments)
        {
            jsFunction.AssertNotDisposed();

#if FEATURE_WASM_MANAGED_THREADS
            ref JSMarshalerArgument exc = ref arguments[0];
            exc.slot.CallerNativeTID = JSProxyContext.GetNativeThreadId();

            // if we are on correct thread already, just call it
            if (jsFunction.ProxyContext.IsCurrentThread())
            {
                InvokeJSFunctionCurrent(jsFunction, arguments);
            }
            else
            {
                DispatchJSFunctionSync(jsFunction, arguments);
            }
            // async functions are not implemented
#else
            InvokeJSFunctionCurrent(jsFunction, arguments);
#endif
        }

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static void InvokeJSFunctionCurrent(JSObject jsFunction, Span<JSMarshalerArgument> arguments)
        {
#if FEATURE_WASM_MANAGED_THREADS
            if (jsFunction.ProxyContext.IsPendingSynchronousCall && jsFunction.ProxyContext.IsMainThread)
            {
                throw new PlatformNotSupportedException("Cannot call synchronous JS function from inside a synchronous call to a C# method.");
            }
#endif

            var functionHandle = (int)jsFunction.JSHandle;
            fixed (JSMarshalerArgument* ptr = arguments)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Runtime.InvokeJSFunction(functionHandle, (nint)ptr);
                }
                ref JSMarshalerArgument exceptionArg = ref arguments[0];
                if (exceptionArg.slot.Kind != MarshalerKind.None)
                {
                    JSHostImplementation.ThrowException(ref exceptionArg);
                }
            }
        }


#if FEATURE_WASM_MANAGED_THREADS
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static void DispatchJSFunctionSync(JSObject jsFunction, Span<JSMarshalerArgument> arguments)
        {
#if FEATURE_WASM_MANAGED_THREADS
            if (jsFunction.ProxyContext.IsPendingSynchronousCall && jsFunction.ProxyContext.IsMainThread)
            {
                throw new PlatformNotSupportedException("Cannot call synchronous JS function from inside a synchronous call to a C# method.");
            }
#endif
            fixed (JSMarshalerArgument* argsPtr = arguments)
            {
                var args = (nint)argsPtr;
                var functionHandle = jsFunction.JSHandle;

                // we already know that we are not on the right thread
                // this will be blocking until resolved by that thread
                // we know that the target has JS interop installed and that it could not block
                // so it could take some time, while target is CPU busy, but not forever
                Interop.Runtime.InvokeJSFunctionSend(jsFunction.ProxyContext.JSNativeTID, functionHandle, args);

                ref JSMarshalerArgument exceptionArg = ref arguments[0];
                if (exceptionArg.slot.Kind != MarshalerKind.None)
                {
                    JSHostImplementation.ThrowException(ref exceptionArg);
                }
            }
        }
#endif

        // A pre-created holder has no JS-side proxy until JS adopts it, so a missed release is
        // invisible to any JS-side census. Read from the leak tests with UnsafeAccessor.
        private static int PromiseHolderCount => JSProxyContext.AssertIsInteropThread().PromiseHolderCount;

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static void InvokeJSImportImpl(JSFunctionBinding signature, Span<JSMarshalerArgument> arguments)
        {
#if FEATURE_BROWSER_MAIN_INTEROP
            if (signature._isCallScopedImport)
            {
                InvokeCallScopedImport(arguments);
                return;
            }

            // Generated stubs cache the binding across threads, but its JS function handle is realm-local.
            if (signature._importThread != Thread.CurrentThread)
            {
                throw new PlatformNotSupportedException(SR.JSImportUnavailableOnThread);
            }
#endif

            ref JSMarshalerArgument exc = ref arguments[0];
            ref JSMarshalerArgument res = ref arguments[1];
#if FEATURE_WASM_MANAGED_THREADS
            var targetContext = JSProxyContext.SealJSImportCapturing();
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
                res.slot.Kind = MarshalerKind.TaskPreCreated;
                // SAFETY: To be audited
                unsafe
                {
                    res.slot.Value.GCHandle.Value = holder.GCHandle;
                }
#if FEATURE_WASM_MANAGED_THREADS
                // SAFETY: To be audited
                unsafe
                {
                    res.slot.Value.IntPtrValue = (IntPtr)holder.State;
                }
#endif
            }
#if FEATURE_WASM_MANAGED_THREADS
            else
            {
                if (targetContext.IsPendingSynchronousCall && targetContext.IsMainThread && !signature.IsDiscardNoWait)
                {
                    throw new PlatformNotSupportedException("Cannot call synchronous JS function from inside a synchronous call to a C# method.");
                }
            }
#endif

            if (signature.IsDiscardNoWait)
            {
                arguments[1].slot.Kind = MarshalerKind.DiscardNoWait;
            }

#if FEATURE_WASM_MANAGED_THREADS
            try
            {
                // if we are on correct thread already or this is synchronous call, just call it
                if (targetContext.IsCurrentThread())
                {
                    InvokeJSImportCurrent(signature, arguments);

                    // if js synchronously returned null
                    if (signature.IsAsync && arguments[1].slot.Kind == MarshalerKind.None)
                    {
                        targetContext.ReleasePromiseHolder(preCreatedHolder!.GCHandle);
                        // cleared so the catch below does not release it a second time
                        preCreatedHolder = null;
#if DEBUG
                        throw new InvalidOperationException("null Task/Promise return is not supported");
#endif
                    }
                }
                else if (signature.IsAsync || signature.IsDiscardNoWait)
                {
                    //async
                    DispatchJSImportAsyncPost(signature, targetContext, arguments);
                }
                else
                {
                    //sync
                    DispatchJSImportSyncSend(signature, targetContext, arguments);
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
                if (arguments[1].slot.Kind == MarshalerKind.None)
                {
                    targetContext.ReleasePromiseHolder(preCreatedHolder!.GCHandle);
                }
            }
#endif
        }

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static void InvokeJSImportCurrent(JSFunctionBinding signature, Span<JSMarshalerArgument> arguments)
        {
            fixed (JSMarshalerArgument* args = arguments)
            {
#if FEATURE_WASM_MANAGED_THREADS
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Runtime.InvokeJSImportSync((nint)signature.Header, (nint)args);
                }
#else
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Runtime.InvokeJSImportST(signature.ImportHandle, (nint)args);
                }
#endif
            }

            ref JSMarshalerArgument exceptionArg = ref arguments[0];
            if (exceptionArg.slot.Kind != MarshalerKind.None)
            {
                JSHostImplementation.ThrowException(ref exceptionArg);
            }
        }

#if FEATURE_WASM_MANAGED_THREADS

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static void DispatchJSImportSyncSend(JSFunctionBinding signature, JSProxyContext targetContext, Span<JSMarshalerArgument> arguments)
        {
            fixed (JSMarshalerArgument* argsPtr = arguments)
            {
                var args = (nint)argsPtr;
                nint sig;
                // SAFETY: To be audited
                unsafe
                {
                    sig = (nint)signature.Header;
                }

                ref JSMarshalerArgument exc = ref arguments[0];

                // we already know that we are not on the right thread
                // this will be blocking until resolved by that thread
                Interop.Runtime.InvokeJSImportSyncSend(targetContext.JSNativeTID, sig, args);

                if (exc.slot.Kind != MarshalerKind.None)
                {
                    JSHostImplementation.ThrowException(ref exc);
                }
            }
        }

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static void DispatchJSImportAsyncPost(JSFunctionBinding signature, JSProxyContext targetContext, Span<JSMarshalerArgument> arguments)
        {
            // meaning JS side needs to dispose it
            ref JSMarshalerArgument exc = ref arguments[0];
            exc.slot.ReceiverShouldFree = true;

            var bytes = sizeof(JSMarshalerArgument) * arguments.Length;
            void* cpy;
            nint sig;
            // SAFETY: To be audited
            unsafe
            {
                cpy = NativeMemory.Alloc((nuint)bytes);
                arguments.CopyTo(new Span<JSMarshalerArgument>(cpy, arguments.Length));
                sig = (nint)signature.Header;
            }

            // we already know that we are not on the right thread
            // this will return quickly after sending the message
            // async
            Interop.Runtime.InvokeJSImportAsyncPost(targetContext.JSNativeTID, sig, (nint)cpy);

        }

#endif

        internal static JSFunctionBinding BindJSImportImpl(string functionName, string moduleName, ReadOnlySpan<JSMarshalerType> signatures)
        {
#if FEATURE_BROWSER_MAIN_INTEROP
            if (moduleName == "dotnet:main-interop")
            {
                return BindCallScopedImport(functionName, signatures);
            }
#endif

            var signature = JSHostImplementation.GetMethodSignature(signatures, functionName, moduleName);

#if !FEATURE_WASM_MANAGED_THREADS

            nint exceptionPtr;
            unsafe
            {
                exceptionPtr = Interop.Runtime.BindJSImportST(signature.Header);
            }
            JSHostImplementation.FreeMethodSignatureBuffer(signature);

#if FEATURE_BROWSER_MAIN_INTEROP
            if (exceptionPtr == -1)
            {
                throw new PlatformNotSupportedException(SR.JSImportUnavailableOnThread);
            }
#endif
            if (exceptionPtr != IntPtr.Zero)
            {
                var message = Marshal.PtrToStringUni(exceptionPtr)!;
                // SAFETY: To be audited
                unsafe
                {
                    NativeMemory.Free((void*)exceptionPtr);
                }
                throw new JSException(message);
            }

#if FEATURE_BROWSER_MAIN_INTEROP
            signature._importThread = Thread.CurrentThread;
#endif
#endif

            return signature;
        }

#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        internal static void ResolveOrRejectPromise(JSProxyContext targetContext, Span<JSMarshalerArgument> arguments)
        {
            ref JSMarshalerArgument exc = ref arguments[0];
#if FEATURE_WASM_MANAGED_THREADS
            exc.slot.CallerNativeTID = JSProxyContext.GetNativeThreadId();

            if (targetContext.IsCurrentThread())
#endif
            {
                fixed (JSMarshalerArgument* ptr = arguments)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Interop.Runtime.ResolveOrRejectPromise((nint)ptr);
                    }
                    if (exc.slot.Kind != MarshalerKind.None)
                    {
                        JSHostImplementation.ThrowException(ref exc);
                    }
                }
            }
#if FEATURE_WASM_MANAGED_THREADS
            else
            {
                // meaning JS side needs to dispose it
                exc.slot.ReceiverShouldFree = true;

                // this copy is freed in SystemInteropJS_ResolveOrRejectPromise
                var bytes = sizeof(JSMarshalerArgument) * arguments.Length;
                void* cpy;
                // SAFETY: To be audited
                unsafe
                {
                    cpy = NativeMemory.Alloc((nuint)bytes);
                    arguments.CopyTo(new Span<JSMarshalerArgument>(cpy, arguments.Length));
                }

                // async
                Interop.Runtime.ResolveOrRejectPromisePost(targetContext.JSNativeTID, (nint)cpy);

                // this never throws directly
            }
#endif
        }
    }
}
