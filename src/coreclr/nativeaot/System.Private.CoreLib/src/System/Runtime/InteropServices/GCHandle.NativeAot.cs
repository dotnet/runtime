// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices
{
    public partial struct GCHandle
    {
        internal static IntPtr AllocHandle(object? value, GCHandleType type)
        {
            IntPtr handle;
            // SAFETY: To be audited
            unsafe
            {
                handle = AllocNoThrow(value, type);
            }
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe IntPtr AllocNoThrow(object? value, GCHandleType type);

        internal static IntPtr AllocRefCountedHandle(object value)
        {
            const int HNDTYPE_REFCOUNTED = 5;
            return AllocHandle(value, (GCHandleType)HNDTYPE_REFCOUNTED);
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe void FreeHandle(IntPtr handle);

        internal static object? GetTarget(IntPtr handle)
        {
#if DEBUG
            // The runtime performs additional checks in debug builds
            // SAFETY: To be audited
            unsafe
            {
                return GetTargetWithDebugValidation(handle);
            }
#else
            // SAFETY: To be audited
            unsafe
            {
                return Unsafe.As<IntPtr, object?>(ref *(IntPtr*)(nint)handle);
            }
#endif
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe object? GetTargetWithDebugValidation(IntPtr handle);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe void SetTarget(IntPtr handle, object? value);

        internal static IntPtr AllocCrossReferenceHandle(object value, IntPtr context)
        {
            IntPtr handle;
            // SAFETY: To be audited
            unsafe
            {
                handle = AllocCrossReferenceNoThrow(value, context);
            }
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe IntPtr AllocCrossReferenceNoThrow(object value, IntPtr context);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool TryGetCrossReferenceContext(IntPtr handle, out IntPtr context);

#if FEATURE_JAVAMARSHAL
        internal static object? GetTargetWithBridgeWait(IntPtr handle)
        {
            object? target = null;

            // SAFETY: To be audited
            unsafe
            {
                if (TryGetTargetWithBridgeWait(handle, ref target))
                    return target;
            }

            return GetTargetWithBridgeWaitSlow(handle);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object? GetTargetWithBridgeWaitSlow(IntPtr handle)
        {
            object? target = null;
            // SAFETY: To be audited
            unsafe
            {
                GetTargetWithBridgeWait(handle, &target);
            }
            return target;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe bool TryGetTargetWithBridgeWait(IntPtr handle, ref object? result);

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GCHandle_GetTargetWithBridgeWait")]
        private static unsafe partial void GetTargetWithBridgeWait(IntPtr handle, object?* result);
#endif
    }
}
