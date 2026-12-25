// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.Intrinsics.Arm;
using Xunit;

namespace JIT.HardwareIntrinsics.Arm._Sve
{
    public static partial class Program
    {
        static Program()
        {
            JIT.HardwareIntrinsics.Arm.Program.PrintSupportedIsa();
        }

        [Fact]
        public static void WideComparisons()
        {
            if (!Sve.IsSupported)
            {
                return;
            }

            Vector<int> left = new(5);
            Vector<long> matching = new(5);
            Vector<long> greater = new((1L << 32) + 5);

            Assert.Equal(Vector<int>.AllBitsSet, Sve.CompareEqual(left, matching));
            Assert.Equal(Vector<int>.AllBitsSet, Sve.CompareNotEqualTo(left, greater));
            Assert.Equal(Vector<int>.Zero, Sve.CompareGreaterThan(left, greater));
            Assert.Equal(Vector<int>.Zero, Sve.CompareGreaterThanOrEqual(left, greater));
            Assert.Equal(Vector<int>.AllBitsSet, Sve.CompareLessThan(left, greater));
            Assert.Equal(Vector<int>.AllBitsSet, Sve.CompareLessThanOrEqual(left, greater));

            Vector<uint> unsignedLeft = new(uint.MaxValue);
            Vector<ulong> unsignedGreater = new(1UL << 63);

            Assert.Equal(Vector<uint>.Zero, Sve.CompareGreaterThan(unsignedLeft, unsignedGreater));
            Assert.Equal(Vector<uint>.Zero, Sve.CompareGreaterThanOrEqual(unsignedLeft, unsignedGreater));
            Assert.Equal(Vector<uint>.AllBitsSet, Sve.CompareLessThan(unsignedLeft, unsignedGreater));
            Assert.Equal(Vector<uint>.AllBitsSet, Sve.CompareLessThanOrEqual(unsignedLeft, unsignedGreater));

            Assert.Equal(Vector<int>.AllBitsSet, Sve.CompareLessThan(left, new Vector<int>(6)));
        }
    }
}
