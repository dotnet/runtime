// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public class AllocHGlobalTests
    {
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(100)]
        public void AllocHGlobal_IntPtr_ReadableWritable(int size)
        {
            IntPtr p = Marshal.AllocHGlobal((IntPtr)size);
            Assert.NotEqual(IntPtr.Zero, p);
            try
            {
                for (int i = 0; i < size; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.WriteByte(p + i, (byte)i);
                    }
                }

                for (int i = 0; i < size; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Assert.Equal((byte)i, Marshal.ReadByte(p + i));
                    }
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(p);
                }
            }
        }

        [Fact]
        public void AllocHGlobal_NegativeSize_ThrowsOutOfMemoryException()
        {
            Assert.Throws<OutOfMemoryException>(() => Marshal.AllocHGlobal(-1));
            Assert.Throws<OutOfMemoryException>(() => Marshal.AllocHGlobal((IntPtr)(-1)));
        }
    }
}
