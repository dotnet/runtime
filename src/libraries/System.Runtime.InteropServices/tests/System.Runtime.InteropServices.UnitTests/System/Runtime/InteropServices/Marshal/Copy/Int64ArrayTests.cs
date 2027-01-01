// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public class Int64ArrayTests
    {
        [Theory]
        [InlineData(new long[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 })]
        public void CopyTo_Roundtrip_MatchesOriginalInput(long[] values)
        {
            int sizeOfArray = sizeof(long) * values.Length;
            IntPtr ptr = Marshal.AllocCoTaskMem(sizeOfArray);
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Copy(values, 0, ptr, values.Length);
                }

                long[] array1 = new long[values.Length];
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Copy(ptr, array1, 0, values.Length);
                    Assert.Equal<long>(values, array1);

                    Marshal.Copy(values, 2, ptr, values.Length - 4);
                }
                long[] array2 = new long[values.Length];
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Copy(ptr, array2, 2, values.Length - 4);
                }
                Assert.Equal<long>(values.AsSpan(2, values.Length - 4).ToArray(), array2.AsSpan(2, values.Length - 4).ToArray());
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
        public void CopyTo_NullDestination_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("destination", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Copy(new long[10], 0, IntPtr.Zero, 0);
                }
            });
            AssertExtensions.Throws<ArgumentNullException>("destination", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Copy(new IntPtr(1), (long[])null, 0, 0);
                }
            });
        }

        [Fact]
        public void CopyTo_NullSource_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("source", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Copy((long[])null, 0, new IntPtr(1), 0);
                }
            });
            AssertExtensions.Throws<ArgumentNullException>("source", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Copy(IntPtr.Zero, new long[10], 0, 0);
                }
            });
        }

        [Fact]
        public void CopyTo_NegativeStartIndex_ThrowsArgumentOutOfRangeException()
        {
            long[] array = new long[10];
            IntPtr ptr = Marshal.AllocCoTaskMem(sizeof(long) * array.Length);
            try
            {
                AssertExtensions.Throws<ArgumentOutOfRangeException>(null, () =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.Copy(array, -1, ptr, 10);
                    }
                });
                AssertExtensions.Throws<ArgumentOutOfRangeException>("startIndex", () =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.Copy(ptr, array, -1, 10);
                    }
                });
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
        public void CopyTo_NegativeLength_ThrowsArgumentOutOfRangeException()
        {
            long[] array = new long[10];
            IntPtr ptr = Marshal.AllocCoTaskMem(sizeof(long) * array.Length);
            try
            {
                AssertExtensions.Throws<ArgumentOutOfRangeException>(null, () =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.Copy(array, 0, ptr, -1);
                    }
                });
                AssertExtensions.Throws<ArgumentOutOfRangeException>("length", () =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.Copy(ptr, array, 0, -1);
                    }
                });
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

        [Theory]
        [InlineData(0, 11)]
        [InlineData(11, 1)]
        [InlineData(2, 10)]
        public void CopyTo_InvalidStartIndexLength_ThrowsArgumentOutOfRangeException(int startIndex, int length)
        {
            long[] array = new long[10];
            IntPtr ptr = Marshal.AllocCoTaskMem(sizeof(long) * array.Length);
            try
            {
                AssertExtensions.Throws<ArgumentOutOfRangeException>(null, () =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.Copy(array, startIndex, ptr, length);
                    }
                });
                AssertExtensions.Throws<ArgumentOutOfRangeException>(null, () =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.Copy(ptr, array, startIndex, length);
                    }
                });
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
    }
}
