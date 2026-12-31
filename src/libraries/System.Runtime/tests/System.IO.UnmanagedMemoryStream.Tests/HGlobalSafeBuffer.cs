// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using Xunit;

namespace System.IO.Tests
{
    internal sealed class HGlobalSafeBuffer : SafeBuffer
    {
        internal HGlobalSafeBuffer(int capacity) : base(true)
        {
            SetHandle(Marshal.AllocHGlobal(capacity));
            Initialize((ulong)capacity);
        }

        protected override bool ReleaseHandle()
        {
            // SAFETY: To be audited
            unsafe
            {
                Marshal.FreeHGlobal(handle);
            }
            return true;
        }
    }
}
