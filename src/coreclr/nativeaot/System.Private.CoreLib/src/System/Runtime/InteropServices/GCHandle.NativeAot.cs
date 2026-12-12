// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices
{
    public partial struct GCHandle
    {
        internal static IntPtr AllocHandle(object? value, GCHandleType type)
        {
            IntPtr handle = AllocNoThrow(value, type);
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern IntPtr AllocNoThrow(object? value, GCHandleType type);

        internal static IntPtr AllocRefCountedHandle(object value)
        {
            const int HNDTYPE_REFCOUNTED = 5;
            return AllocHandle(value, (GCHandleType)HNDTYPE_REFCOUNTED);
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern void FreeHandle(IntPtr handle);

        internal static unsafe object? GetTarget(IntPtr handle)
        {
#if DEBUG
            // The runtime performs additional checks in debug builds
            return GetTargetWithDebugValidation(handle);
#else
            return Unsafe.As<IntPtr, object?>(ref *(IntPtr*)(nint)handle);
#endif
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern object? GetTargetWithDebugValidation(IntPtr handle);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern void SetTarget(IntPtr handle, object? value);

        internal static IntPtr AllocCrossReferenceHandle(object value, IntPtr context)
        {
            IntPtr handle = AllocCrossReferenceNoThrow(value, context);
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern IntPtr AllocCrossReferenceNoThrow(object value, IntPtr context);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern bool TryGetCrossReferenceContext(IntPtr handle, out IntPtr context);

#if FEATURE_JAVAMARSHAL
        internal static object? GetTargetWithBridgeWait(IntPtr handle)
        {
            object? target = null;

            if (TryGetTargetWithBridgeWait(handle, ref target))
                return target;

            return GetTargetWithBridgeWaitSlow(handle);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static unsafe object? GetTargetWithBridgeWaitSlow(IntPtr handle)
        {
            object? target = null;
            GetTargetWithBridgeWait(handle, &target);
            return target;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern bool TryGetTargetWithBridgeWait(IntPtr handle, ref object? result);

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GCHandle_GetTargetWithBridgeWait")]
        private static unsafe partial void GetTargetWithBridgeWait(IntPtr handle, object?* result);
#endif
    }
}
