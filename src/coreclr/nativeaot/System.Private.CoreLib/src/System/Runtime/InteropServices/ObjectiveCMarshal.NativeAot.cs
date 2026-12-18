// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace System.Runtime.InteropServices.ObjectiveC
{
    public static partial class ObjectiveCMarshal
    {
        private static readonly IntPtr[] s_ObjcMessageSendFunctions = new IntPtr[(int)MessageSendFunction.MsgSendSuperStret + 1];
        private static unsafe delegate* unmanaged[SuppressGCTransition]<void*, int> s_IsTrackedReferenceCallback;
        private static unsafe delegate* unmanaged[SuppressGCTransition]<void*, void> s_OnEnteredFinalizerQueueCallback;

        [ThreadStatic]
        private static Exception? t_pendingExceptionObject;

        /// <summary>
        /// Sets a pending exception to be thrown the next time the runtime is entered from an Objective-C msgSend P/Invoke.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <remarks>
        /// If <c>null</c> is supplied any pending exception is discarded.
        /// </remarks>
        public static void SetMessageSendPendingException(Exception? exception)
        {
            t_pendingExceptionObject = exception;
        }

        private static bool TrySetGlobalMessageSendCallback(
            MessageSendFunction msgSendFunction,
            IntPtr func)
        {
            return Interlocked.CompareExchange(ref s_ObjcMessageSendFunctions[(int)msgSendFunction], func, IntPtr.Zero) == IntPtr.Zero;
        }

        internal static bool TryGetGlobalMessageSendCallback(int msgSendFunction, out IntPtr func)
        {
            func = s_ObjcMessageSendFunctions[msgSendFunction];
            return func != IntPtr.Zero;
        }

        [StackTraceHidden]
        internal static void ThrowPendingExceptionObject()
        {
            Exception? ex = t_pendingExceptionObject;
            if (ex != null)
            {
                t_pendingExceptionObject = null;
                ExceptionDispatchInfo.Throw(ex);
            }
        }

        [RuntimeExport("ObjectiveCMarshalTryGetTaggedMemory")]
        private static unsafe bool TryGetTaggedMemory(IntPtr pObj, IntPtr* tagged)
        {
            // We are paused in the GC, so this is safe.
            // SAFETY: To be audited
            unsafe
            {
                object obj = Unsafe.AsRef<object>((void*)&pObj);

                if (!s_objects.TryGetValue(obj, out ObjcTrackingInformation? info))
                {
                    return false;
                }

                *tagged = info._memory;
            }
            return true;
        }

        [RuntimeExport("ObjectiveCMarshalGetIsTrackedReferenceCallback")]
        private static unsafe delegate* unmanaged[SuppressGCTransition]<void*, int> GetIsTrackedReferenceCallback()
        {
            // SAFETY: To be audited
            unsafe
            {
                return s_IsTrackedReferenceCallback;
            }
        }

        [RuntimeExport("ObjectiveCMarshalGetOnEnteredFinalizerQueueCallback")]
        private static unsafe delegate* unmanaged[SuppressGCTransition]<void*, void> GetOnEnteredFinalizerQueueCallback()
        {
            // SAFETY: To be audited
            unsafe
            {
                return s_OnEnteredFinalizerQueueCallback;
            }
        }

        [RuntimeExport("ObjectiveCMarshalGetUnhandledExceptionPropagationHandler")]
#pragma warning disable IDE0060
        private static IntPtr ObjectiveCMarshalGetUnhandledExceptionPropagationHandler(object exceptionObj, IntPtr ip, out IntPtr context)
#pragma warning restore IDE0060
        {
            if (s_unhandledExceptionPropagationHandler == null)
            {
                context = IntPtr.Zero;
                return IntPtr.Zero;
            }

            Exception? ex = exceptionObj as Exception;
            if (ex == null)
                Environment.FailFast("Exceptions must derive from the System.Exception class");

            // TODO: convert IP to RuntimeMethodHandle.
            // https://github.com/dotnet/runtime/issues/80985
            RuntimeMethodHandle lastMethod = default;

            return (IntPtr)s_unhandledExceptionPropagationHandler(ex, lastMethod, out context);
        }

        private static unsafe bool TryInitializeReferenceTracker(
            delegate* unmanaged<void> beginEndCallback,
            delegate* unmanaged<IntPtr, int> isReferencedCallback,
            delegate* unmanaged<IntPtr, void> trackedObjectEnteredFinalization)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (!RuntimeImports.RhRegisterObjectiveCMarshalBeginEndCallback((IntPtr)beginEndCallback))
                {
                    return false;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                s_IsTrackedReferenceCallback = (delegate* unmanaged[SuppressGCTransition]<void*, int>)isReferencedCallback;
                s_OnEnteredFinalizerQueueCallback = (delegate* unmanaged[SuppressGCTransition]<void*, void>)trackedObjectEnteredFinalization;
            }
            return true;
        }

        private static bool IsTrackedReferenceWithFinalizer(object obj)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeHelpers.GetMethodTable(obj)->IsTrackedReferenceWithFinalizer;
            }
        }
    }
}
