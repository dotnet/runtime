// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public class FreeHGlobalTests
    {
        [Fact]
        public void FreeHGlobal_ValidPointer_Success()
        {
            IntPtr mem = Marshal.AllocHGlobal(10);
            // SAFETY: To be audited
            unsafe
            {
                Marshal.FreeHGlobal(mem);
            }
        }

        [Fact]
        public void FreeHGlobal_Zero_Nop()
        {
            // SAFETY: To be audited
            unsafe
            {
                Marshal.FreeHGlobal(IntPtr.Zero);
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)]
        public void FreeHGlobal_Win32Atom_Nop()
        {
            // Windows Marshal has specific checks that do not free
            // anything if the ptr is less than 64K.
            // SAFETY: To be audited
            unsafe
            {
                Marshal.FreeHGlobal((IntPtr)1);
            }
        }
    }
}
