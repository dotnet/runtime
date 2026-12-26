// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices
{
    public partial struct GCHandle
    {
        internal static IntPtr AllocHandle(object? value, GCHandleType type)
        {
            IntPtr handle = TryAlloc(value, type);
            if (handle == 0)
                handle = AllocWithGCTransition(value, type);
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern IntPtr TryAlloc(object? value, GCHandleType type);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IntPtr AllocWithGCTransition(object? value, GCHandleType type)
            => AllocWithGCTransition(ObjectHandleOnStack.Create(ref value), type);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GCHandle_AllocWithGCTransition")]
        private static partial IntPtr AllocWithGCTransition(ObjectHandleOnStack value, GCHandleType type);

        internal static IntPtr AllocRefCountedHandle(object value)
        {
            const int HNDTYPE_REFCOUNTED = 5;
            return AllocHandle(value, (GCHandleType)HNDTYPE_REFCOUNTED);
        }

        internal static void FreeHandle(IntPtr handle)
        {
            if (!TryFree(handle))
                FreeWithGCTransition(handle);
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern bool TryFree(IntPtr handle);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void FreeWithGCTransition(IntPtr dependentHandle)
            => FreeWithGCTransitionInternal(dependentHandle);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GCHandle_FreeWithGCTransition")]
        private static partial void FreeWithGCTransitionInternal(IntPtr dependentHandle);

#if FEATURE_JAVAMARSHAL
        internal static object? GetTargetWithBridgeWait(IntPtr handle)
        {
            object? target = null;

            if (GCHandle.TryGetTargetWithBridgeWait(handle, ref target))
                return target;

            return GetTargetWithBridgeWaitSlow(handle);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object? GetTargetWithBridgeWaitSlow(IntPtr handle)
        {
            object? target = null;
            GetTargetWithBridgeWait(handle, ObjectHandleOnStack.Create(ref target));
            return target;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern bool TryGetTargetWithBridgeWait(IntPtr handle, ref object? result);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GCHandle_GetTargetWithBridgeWait")]
        private static partial void GetTargetWithBridgeWait(IntPtr handle, ObjectHandleOnStack result);

#endif
#if DEBUG
        // The runtime performs additional checks in debug builds
        internal static object? GetTarget(IntPtr handle) => GetTargetWithDebugValidation(handle);
#else
        internal static unsafe object? GetTarget(IntPtr handle) => *(object*)handle;
#endif

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern object? GetTargetWithDebugValidation(IntPtr handle);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern void SetTarget(IntPtr handle, object? value);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern object? CompareExchangeTarget(IntPtr handle, object? value, object? oldValue);
    }
}
