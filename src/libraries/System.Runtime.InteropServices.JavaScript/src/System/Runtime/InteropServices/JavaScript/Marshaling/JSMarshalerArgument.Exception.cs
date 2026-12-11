// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices.JavaScript
{
    public partial struct JSMarshalerArgument
    {
        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToManaged(out Exception? value)
        {
            if (slot.Kind == MarshalerKind.None)
            {
                value = null;
                return;
            }
            if (slot.Kind == MarshalerKind.Exception)
            {
                // this is managed exception round-trip
#pragma warning disable CS8600 // Converting null literal or possible null value to non-nullable type.
                value = (Exception)((GCHandle)slot.GCHandle).Target;
#pragma warning restore CS8600 // Converting null literal or possible null value to non-nullable type.
                return;
            }

            JSObject? jsException = null;
            if (slot.JSHandle != IntPtr.Zero)
            {
                // this is JSException round-trip
                var ctx = ToManagedContext;
                jsException = ctx.CreateCSOwnedProxy(slot.JSHandle);
            }

            string? message;
            ToManaged(out message);

            value = new JSException(message!, jsException);
        }

        /// <summary>
        /// Implementation of the argument marshaling.
        /// It's used by JSImport code generator and should not be used by developers in source code.
        /// </summary>
        /// <param name="value">The value to be marshaled.</param>
#if !DEBUG
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
#endif
        public void ToJS(Exception? value)
        {
            if (value == null)
            {
                slot.Kind = MarshalerKind.None;
            }
            else
            {
                Exception cpy = value;
                if (cpy is AggregateException ae && ae.InnerExceptions.Count == 1)
                {
                    cpy = ae.InnerExceptions[0];
                }

                var jse = cpy as JSException;
                if (jse != null && jse.jsException != null)
                {
                    var jsException = jse.jsException;
                    jsException.AssertNotDisposed();
#if FEATURE_WASM_MANAGED_THREADS
                    var ctx = jsException.ProxyContext;

                    if (JSProxyContext.CapturingState == JSProxyContext.JSImportOperationState.JSImportParams)
                    {
                        JSProxyContext.CaptureContextFromParameter(ctx);
                        slot.ContextHandle = ctx.ContextHandle;
                    }
                    else if (slot.ContextHandle != ctx.ContextHandle)
                    {
                        Environment.FailFast($"ContextHandle mismatch, ManagedThreadId: {Environment.CurrentManagedThreadId}. {Environment.NewLine} {Environment.StackTrace}");
                    }
#endif
                    // this is JSException roundtrip
                    slot.Kind = MarshalerKind.JSException;
                    slot.JSHandle = jsException.JSHandle;
                }
                else
                {
#if ENABLE_JS_INTEROP_BY_VALUE
                    // offset 4 carries the exception's GCHandle, so the message can't go through the string cache
                    ToJSByValue(cpy.Message);
#else
                    ToJS(cpy.Message);
#endif
                    slot.Kind = MarshalerKind.Exception;

                    var ctx = ToJSContext;
                    slot.GCHandle = ctx.GetJSOwnedObjectGCHandle(cpy);
                }
            }
        }
    }
}
