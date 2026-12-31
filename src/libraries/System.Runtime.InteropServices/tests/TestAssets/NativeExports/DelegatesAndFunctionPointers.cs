// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

namespace NativeExports
{
    public static class DelegatesAndFunctionPointers
    {
        [UnmanagedCallersOnly(EntryPoint = "invoke_callback_after_gc")]
        public static unsafe void InvokeCallbackAfterGCCollect(delegate* unmanaged<void> fptr)
        {
            // We are at the mercy of the GC to verify our delegate has been retain
            // across the native function call. This is a best effort validation.
            for (int i = 0; i < 5; ++i)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            // If the corresponding Delegate was collected, the runtime will rudely abort.
            // SAFETY: To be audited
            unsafe
            {
                fptr();
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "invoke_managed_callback_after_gc")]
        public static unsafe void InvokeManagedCallbackAfterGCCollect(void* fptr)
        {
            // We are at the mercy of the GC to verify our delegate has been retain
            // across the native function call. This is a best effort validation.
            for (int i = 0; i < 5; ++i)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            // If the corresponding Delegate was collected, the runtime will rudely abort.
            // SAFETY: To be audited
            unsafe
            {
                ((delegate*<void>)fptr)();
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "invoke_callback_blittable_args")]
        public static unsafe int InvokeCallbackWithBlittableArgument(delegate* unmanaged<int, int, int> fptr, int a, int b)
        {
            // SAFETY: To be audited
            unsafe
            {
                return fptr(a, b);
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "invoke_managed_callback_blittable_args")]
        public static unsafe int InvokeManagedCallbackWithBlittableArgument(void* fptr, int a, int b)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ((delegate*<int, int, int>)fptr)(a, b);
            }
        }
    }
}
