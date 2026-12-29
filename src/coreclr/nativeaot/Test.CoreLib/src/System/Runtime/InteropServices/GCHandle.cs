// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices
{
    internal struct GCHandle
    {
        internal static IntPtr AllocHandle(object value, GCHandleType type)
        {
            IntPtr handle = AllocNoThrow(value, type);
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern IntPtr AllocNoThrow(object value, GCHandleType type);
    }
}
