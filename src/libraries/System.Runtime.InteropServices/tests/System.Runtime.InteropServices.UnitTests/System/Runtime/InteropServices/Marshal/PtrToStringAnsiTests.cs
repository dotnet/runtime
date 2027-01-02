// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public class PtrToStringAnsiTests
    {
        [Theory]
        [InlineData("", 0)]
        [InlineData("hello", 0)]
        [InlineData("hello", 1)]
        [InlineData("hello", 4)]
        public void PtrToStringAnsi_Length_Success(string s, int len)
        {
            IntPtr ptr = Marshal.StringToCoTaskMemAnsi(s);
            try
            {
                string result;
                // SAFETY: To be audited
                unsafe
                {
                    result = Marshal.PtrToStringAnsi(ptr, len);
                }
                Assert.Equal(s.Substring(0, len), result);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeCoTaskMem(ptr);
                }
            }
        }

        [Fact]
        public void PtrToStringAnsi_ZeroPointer_ReturnsNull()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Null(Marshal.PtrToStringAnsi(IntPtr.Zero));
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)]
        public void PtrToStringAnsi_Win32AtomPointer_ReturnsNull()
        {
            // Windows Marshal has specific checks that does not do
            // anything if the ptr is less than 64K.
            // SAFETY: To be audited
            unsafe
            {
                Assert.Null(Marshal.PtrToStringAnsi((IntPtr)1));
            }
        }

        [Fact]
        public void PtrToStringAnsi_ZeroPointer_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("ptr", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.PtrToStringAnsi(IntPtr.Zero, 123);
                }
            });
        }

        [Fact]
        public void PtrToStringAnsi_NegativeLength_ThrowsArgumentOutOfRangeException()
        {
            AssertExtensions.Throws<ArgumentOutOfRangeException, ArgumentException>("len", null, () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.PtrToStringAnsi(new IntPtr(123), -77);
                }
            });
        }
    }
}
