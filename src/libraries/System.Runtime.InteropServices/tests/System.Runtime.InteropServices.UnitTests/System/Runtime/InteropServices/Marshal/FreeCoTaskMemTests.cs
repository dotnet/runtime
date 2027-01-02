// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public class FreeCoTaskMemTests
    {
        [Fact]
        public void FreeCoTaskMem_ValidPointer_Success()
        {
            IntPtr mem = Marshal.AllocCoTaskMem(10);
            // SAFETY: To be audited
            unsafe
            {
                Marshal.FreeCoTaskMem(mem);
            }
        }

        [Fact]
        public void FreeCoTaskMem_Zero_Nop()
        {
            // SAFETY: To be audited
            unsafe
            {
                Marshal.FreeCoTaskMem(IntPtr.Zero);
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)]
        public void FreeCoTaskMem_Win32Atom_Nop()
        {
            // Windows Marshal has specific checks that do not free
            // anything if the ptr is less than 64K.
            // SAFETY: To be audited
            unsafe
            {
                Marshal.FreeCoTaskMem((IntPtr)1);
            }
        }
    }
}
