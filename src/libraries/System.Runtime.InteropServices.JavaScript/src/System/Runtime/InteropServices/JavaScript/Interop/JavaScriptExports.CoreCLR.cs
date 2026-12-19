// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.InteropServices.JavaScript
{
    // this maps to src\native\libs\System.Runtime.InteropServices.JavaScript.Native\interop\managed-exports.ts
    // the public methods are protected from trimming by DynamicDependency on JSFunctionBinding.BindJSFunction
    internal static unsafe partial class JavaScriptExports
    {
        [UnmanagedCallersOnly(EntryPoint = "SystemInteropJS_ReleaseJSOwnedObjectByGCHandle")]
        // The JS layer invokes this method when the JS wrapper for a JS owned object has been collected by the JS garbage collector
        // the marshaled signature is: void ReleaseJSOwnedObjectByGCHandle(GCHandle gcHandle)
        public static void ReleaseJSOwnedObjectByGCHandle(JSMarshalerArgument* argumentsBuffer)
        {
            ref JSMarshalerArgument argException = ref argumentsBuffer[0]; // initialized by caller in alloc_stack_frame()
            ref JSMarshalerArgument arg1 = ref argumentsBuffer[2]; // initialized and set by caller

            try
            {
                // when we arrive here, we are on the thread which owns the proxies or on IO thread
                var ctx = argException.ToManagedContext;
                ctx.ReleaseJSOwnedObjectByGCHandle(arg1.slot.Value.GCHandle.Value);
            }
            catch (Exception ex)
            {
                Environment.FailFast($"ReleaseJSOwnedObjectByGCHandle: Unexpected synchronous failure (ManagedThreadId {Environment.CurrentManagedThreadId}): " + ex);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "SystemInteropJS_CallDelegate")]
        // the marshaled signature is: TRes? CallDelegate<T1,T2,T3TRes>(GCHandle callback, T1? arg1, T2? arg2, T3? arg3)
        public static void CallDelegate(JSMarshalerArgument* argumentsBuffer)
        {
            ref JSMarshalerArgument argException = ref argumentsBuffer[0]; // initialized by JS caller in alloc_stack_frame()
            // argResult is initialized by JS caller
            ref JSMarshalerArgument arg1 = ref argumentsBuffer[2];// initialized and set by JS caller
            // arg_2 set by JS caller when there are arguments
            // arg_3 set by JS caller when there are arguments
            // arg_4 set by JS caller when there are arguments
#if FEATURE_WASM_JS_INTEROP_LOCKS
            var blocking = EnterBlockingCheck();
#endif
            try
            {
                GCHandle callback_gc_handle = (GCHandle)arg1.slot.Value.GCHandle.Value;
                if (callback_gc_handle.Target is JSHostImplementation.ToManagedCallback callback)
                {
                    // arg_2, arg_3, arg_4, argResult are processed by the callback
                    callback(argumentsBuffer);
                }
                else
                {
                    throw new InvalidOperationException(SR.NullToManagedCallback);
                }
            }
            catch (Exception ex)
            {
                argException.ToJS(ex);
            }
#if FEATURE_WASM_JS_INTEROP_LOCKS
            finally
            {
                ExitBlockingCheck(blocking);
            }
#endif
        }

        [UnmanagedCallersOnly(EntryPoint = "SystemInteropJS_CompleteTask")]
        // the marshaled signature is: void CompleteTask<T>(GCHandle holder, Exception? exceptionResult, T? result)
        public static void CompleteTask(JSMarshalerArgument* argumentsBuffer)
        {
            ref JSMarshalerArgument argException = ref argumentsBuffer[0]; // initialized by caller in alloc_stack_frame()
            ref JSMarshalerArgument argResult = ref argumentsBuffer[1]; // initialized by caller in alloc_stack_frame()
            ref JSMarshalerArgument arg1 = ref argumentsBuffer[2];// initialized and set by caller
            // arg_2 set by caller when this is SetException call
            // arg_3 set by caller when this is SetResult call

            try
            {
                // when we arrive here, we are on the thread which owns the proxies or on IO thread
                var ctx = argException.ToManagedContext;
                var holder = ctx.GetPromiseHolder(arg1.slot.Value.GCHandle.Value);
                JSHostImplementation.ToManagedCallback callback;

#if FEATURE_WASM_JS_INTEROP_LOCKS
                // The completion thread can get here before the JSImport caller installed the callback.
                lock (ctx)
                {
                    if (holder.Callback == null)
                    {
                        holder.CallbackReady = new ManualResetEventSlim(false);
                    }
                }

                holder.CallbackReady?.Wait();

                lock (ctx)
                {
                    callback = holder.Callback!;
                    ctx.ReleasePromiseHolder(arg1.slot.Value.GCHandle.Value);
                }
#else
                callback = holder.Callback!;
                ctx.ReleasePromiseHolder(arg1.slot.Value.GCHandle.Value);
#endif

                // arg_2, arg_3 are processed by the callback
                // JSProxyContext.PopOperation() is called by the callback
                callback!(argumentsBuffer);
            }
            catch (Exception ex)
            {
                Environment.FailFast($"CompleteTask: Unexpected synchronous failure (ManagedThreadId {Environment.CurrentManagedThreadId}): " + ex);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "SystemInteropJS_GetManagedStackTrace")]
        // the marshaled signature is: string GetManagedStackTrace(GCHandle exception)
        public static void GetManagedStackTrace(JSMarshalerArgument* argumentsBuffer)
        {
            ref JSMarshalerArgument argException = ref argumentsBuffer[0]; // initialized by caller in alloc_stack_frame()
            ref JSMarshalerArgument argResult = ref argumentsBuffer[1]; // used as return value
            ref JSMarshalerArgument arg1 = ref argumentsBuffer[2];// initialized and set by caller
            try
            {
                // when we arrive here, we are on the thread which owns the proxies
                argException.AssertCurrentThreadContext();

                GCHandle exception_gc_handle = (GCHandle)arg1.slot.Value.GCHandle.Value;
                if (exception_gc_handle.Target is Exception exception)
                {
                    argResult.ToJS(exception.StackTrace);
                }
                else
                {
                    throw new InvalidOperationException(SR.UnableToResolveHandleAsException);
                }
            }
            catch (Exception ex)
            {
                argException.ToJS(ex);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "SystemInteropJS_BindAssemblyExports")]
        // the marshaled signature is: Task BindAssemblyExports(string assemblyName)
        public static void BindAssemblyExports(JSMarshalerArgument* argumentsBuffer)
        {
            ref JSMarshalerArgument argException = ref argumentsBuffer[0]; // initialized by caller in alloc_stack_frame()
            ref JSMarshalerArgument argResult = ref argumentsBuffer[1]; // used as return value
            ref JSMarshalerArgument arg1 = ref argumentsBuffer[2];// initialized and set by caller
            try
            {
                string? assemblyName;
                // when we arrive here, we are on the thread which owns the proxies
                argException.AssertCurrentThreadContext();
                arg1.ToManaged(out assemblyName);

                var result = JSHostImplementation.BindAssemblyExports(assemblyName);

                argResult.ToJS(result);
            }
            catch (Exception ex)
            {
                argException.ToJS(ex);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "SystemInteropJS_CallJSExport")]
        public static void CallJSExport(int methodHandle, JSMarshalerArgument* argumentsBuffer)
        {
            ref JSMarshalerArgument argException = ref argumentsBuffer[0]; // initialized by caller in alloc_stack_frame()
            ref JSMarshalerArgument argResult = ref argumentsBuffer[1];
            var ctx = argException.AssertCurrentThreadContext();
#if FEATURE_WASM_JS_INTEROP_LOCKS
            // A Task or DiscardNoWait JSExport posted by the UI, which doesn't wait for it; see invokeJSExportAsync.
            // Nobody reads this buffer after the call; tell the Task marshaler to resolve the pre-created promise separately.
            bool posted = argException.slot.ReceiverShouldFree;
            if (posted)
            {
                argResult.slot.ReceiverShouldFree = true;
            }
            var blocking = posted ? default : EnterBlockingCheck();
            try
#endif
            {
                if (!ctx.TryGetJSExport(methodHandle, out var jsExport))
                {
                    argException.ToJS(new InvalidOperationException("Unable to resolve JSExport by handle"));
                }
                else
                {
                    jsExport(new IntPtr(argumentsBuffer));
                }
            }
#if FEATURE_WASM_JS_INTEROP_LOCKS
            finally
            {
                if (!posted)
                {
                    ExitBlockingCheck(blocking);
                }
            }

            if (posted && argException.slot.Kind != MarshalerKind.None)
            {
                ForwardPostedException(ctx, ref argException, ref argResult);
            }
#endif
        }

#if FEATURE_WASM_JS_INTEROP_LOCKS
        // A posted JSExport failed before its Task was marshaled, e.g. a non-async method threw or an argument failed to marshal.
        private static void ForwardPostedException(JSProxyContext ctx, ref JSMarshalerArgument argException, ref JSMarshalerArgument argResult)
        {
            if (argResult.slot.Kind == MarshalerKind.TaskPreCreated)
            {
                // Reject the promise the UI already returned. The exception payload is owned by this buffer copy, move it.
                Span<JSMarshalerArgument> args = stackalloc JSMarshalerArgument[4];
                args[0].Initialize();
                args[1].Initialize();
                args[2].Initialize();
                args[2].slot.Kind = MarshalerKind.TaskRejected;
                args[2].slot.Value.JSHandle.Value = argResult.slot.Value.JSHandle.Value;
                args[3] = argException;
                args[3].slot.ReceiverShouldFree = false;
                JSFunctionBinding.ResolveOrRejectPromise(ctx, args);
            }
            else if (argException.slot.Kind == MarshalerKind.Exception)
            {
                // DiscardNoWait has nobody to report to, like on Mono. Release what ToJS(Exception) allocated for JS.
                ctx.ReleaseJSOwnedObjectByGCHandle(argException.slot.Value.GCHandle.Value);
                Marshal.FreeHGlobal(argException.slot.Value.IntPtrValue);
            }
        }

        private struct BlockingCheckState
        {
            public bool Throw;
            public bool Warn;
        }

        // Sync JSExports and delegates are called by the UI thread, which spins until they return.
        private static BlockingCheckState EnterBlockingCheck()
        {
            var previous = new BlockingCheckState
            {
                Throw = Thread.ThrowOnBlockingWaitOnJSInteropThread,
                Warn = Thread.WarnOnBlockingWaitOnJSInteropThread,
            };
            switch (JSProxyContext.ThreadBlockingMode)
            {
                case JSHostImplementation.JSThreadBlockingMode.ThrowWhenBlockingWait:
                    Thread.ThrowOnBlockingWaitOnJSInteropThread = true;
                    break;
                case JSHostImplementation.JSThreadBlockingMode.WarnWhenBlockingWait:
                    Thread.WarnOnBlockingWaitOnJSInteropThread = true;
                    break;
            }
            return previous;
        }

        private static void ExitBlockingCheck(BlockingCheckState previous)
        {
            Thread.ThrowOnBlockingWaitOnJSInteropThread = previous.Throw;
            Thread.WarnOnBlockingWaitOnJSInteropThread = previous.Warn;
        }
#endif

#if FEATURE_WASM_JS_INTEROP_LOCKS
        [UnmanagedCallersOnly(EntryPoint = "SystemInteropJS_InstallMainSynchronizationContext")]
        // called by the host on the main managed thread, after the runtime is initialized
        public static void InstallMainSynchronizationContext()
        {
            try
            {
                JSSynchronizationContext.InstallWebWorkerInterop(true, CancellationToken.None);
            }
            catch (Exception ex)
            {
                Environment.FailFast($"InstallMainSynchronizationContext: Unexpected failure (ManagedThreadId {Environment.CurrentManagedThreadId}): " + ex);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "SystemInteropJS_PumpMainSynchronizationContext")]
        // called by the message loop of a managed thread with JS interop, the main thread or a JSWebWorker, see JSSynchronizationContext.SchedulePump
        public static void PumpSynchronizationContext()
        {
            // like the thread pool, an unhandled exception in a posted callback terminates the process
            JSProxyContext.CurrentThreadContext?.SynchronizationContext.Pump();
        }
#endif
    }
}
