// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Runtime.InteropServices
{
    internal struct GCHandle
    {
        internal static IntPtr InternalAlloc(object value, GCHandleType type)
        {
            IntPtr handle = _InternalAlloc(value, type);
            if (handle == IntPtr.Zero)
                throw new OutOfMemoryException();
            return handle;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern IntPtr _InternalAlloc(object value, GCHandleType type);
    }
}
