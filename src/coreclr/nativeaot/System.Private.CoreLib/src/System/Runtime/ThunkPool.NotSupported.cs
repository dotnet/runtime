// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma warning disable CA1822 // Mark members as static

namespace System.Runtime
{
    internal class ThunksHeap
    {
        public static ThunksHeap CreateThunksHeap()
        {
            throw new PlatformNotSupportedException(SR.PlatformNotSupported_DynamicEntrypoint);
        }

        public IntPtr AllocateThunk()
        {
            throw new PlatformNotSupportedException(SR.PlatformNotSupported_DynamicEntrypoint);
        }

        public void FreeThunk(IntPtr thunkAddress)
        {
            throw new PlatformNotSupportedException(SR.PlatformNotSupported_DynamicEntrypoint);
        }

        public bool TryGetThunkData(IntPtr thunkAddress, out IntPtr context, out IntPtr target)
        {
            throw new PlatformNotSupportedException(SR.PlatformNotSupported_DynamicEntrypoint);
        }

        public void SetThunkData(IntPtr thunkAddress, IntPtr context, IntPtr target)
        {
            throw new PlatformNotSupportedException(SR.PlatformNotSupported_DynamicEntrypoint);
        }
    }
}
#pragma warning restore CA1822
