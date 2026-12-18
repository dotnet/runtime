// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;

namespace System.Runtime.InteropServices.ObjectiveC
{
    public static partial class ObjectiveCMarshal
    {
        /// <summary>
        /// Sets a pending exception to be thrown the next time the runtime is entered from an Objective-C msgSend P/Invoke.
        /// </summary>
        /// <param name="exception">The exception.</param>
        /// <remarks>
        /// If <c>null</c> is supplied any pending exception is discarded.
        /// </remarks>
        public static void SetMessageSendPendingException(Exception? exception)
        {
            System.StubHelpers.StubHelpers.SetPendingExceptionObject(exception);
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ObjCMarshal_TrySetGlobalMessageSendCallback")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool TrySetGlobalMessageSendCallback(
            MessageSendFunction msgSendFunction,
            IntPtr func);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ObjCMarshal_TryInitializeReferenceTracker")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool TryInitializeReferenceTracker(
            delegate* unmanaged<void> beginEndCallback,
            delegate* unmanaged<IntPtr, int> isReferencedCallback,
            delegate* unmanaged<IntPtr, void> trackedObjectEnteredFinalization,
            ObjectHandleOnStack objectTrackingInfoTable);

        private static unsafe bool TryInitializeReferenceTracker(
            delegate* unmanaged<void> beginEndCallback,
            delegate* unmanaged<IntPtr, int> isReferencedCallback,
            delegate* unmanaged<IntPtr, void> trackedObjectEnteredFinalization)
        {
            // Make a local of the readonly field because it needs to be passed by ref to a QCall
            // and it is marked as readonly to prevent accidental reassignment.
            ConditionalWeakTable<object, ObjcTrackingInformation> objects = s_objects;
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = TryInitializeReferenceTracker(
                    beginEndCallback,
                    isReferencedCallback,
                    trackedObjectEnteredFinalization,
                    ObjectHandleOnStack.Create(ref objects));
            }
            Debug.Assert(object.ReferenceEquals(objects, s_objects));

            return result;
        }

        private static bool IsTrackedReferenceWithFinalizer(object obj)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeHelpers.GetMethodTable(obj)->IsTrackedReferenceWithFinalizer;
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void* InvokeUnhandledExceptionPropagation(Exception* pExceptionArg, IntPtr methodDesc, IntPtr* pContext, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pContext = IntPtr.Zero;
                }
                if (s_unhandledExceptionPropagationHandler is null)
                    return null;

                RuntimeMethodHandle runtimeHandle = RuntimeMethodHandle.FromIntPtr(methodDesc);
                // SAFETY: To be audited
                unsafe
                {
                    return s_unhandledExceptionPropagationHandler(*pExceptionArg, runtimeHandle, out *pContext);
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
                return null;
            }
        }
    }
}
