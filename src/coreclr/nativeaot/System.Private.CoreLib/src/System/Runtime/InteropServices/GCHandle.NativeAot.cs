// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices
{
    public partial struct GCHandle
    {
        internal static IntPtr InternalAlloc(object? value, GCHandleType type)
        {
            IntPtr handle = _InternalAlloc(value, type);
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern IntPtr _InternalAlloc(object? value, GCHandleType type);

        internal static IntPtr InternalAllocRefCounted(object value)
        {
            const int HNDTYPE_REFCOUNTED = 5;
            return InternalAlloc(value, (GCHandleType)HNDTYPE_REFCOUNTED);
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern void InternalFree(IntPtr handle);

        internal static unsafe object? InternalGet(IntPtr handle)
        {
#if DEBUG
            // The runtime performs additional checks in debug builds
            return InternalGetWithDebugValidation(handle);
#else
            return Unsafe.As<IntPtr, object?>(ref *(IntPtr*)(nint)handle);
#endif
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern object? InternalGetWithDebugValidation(IntPtr handle);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern void InternalSet(IntPtr handle, object? value);

        internal static IntPtr InternalAllocCrossReference(object value, IntPtr context)
        {
            IntPtr handle = _InternalAllocCrossReference(value, context);
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern IntPtr _InternalAllocCrossReference(object value, IntPtr context);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern bool InternalTryGetCrossReferenceContext(IntPtr handle, out IntPtr context);

#if FEATURE_JAVAMARSHAL
        internal static unsafe object? InternalGetBridgeWait(IntPtr handle)
        {
            object? target = null;

            if (InternalTryGetBridgeWait(handle, ref target))
                return target;

            InternalGetBridgeWait(handle, &target);

            return target;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern bool InternalTryGetBridgeWait(IntPtr handle, ref object? result);

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GCHandle_InternalGetBridgeWait")]
        private static unsafe partial void InternalGetBridgeWait(IntPtr handle, object?* result);
#endif
    }
}
