// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace TestCompareNegative
{
    public class Program
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        [Fact]
        public static int CheckCompareNegative()
        {
            bool fail = false;

            if (!Cmn(-4, 4))
            {
                fail = true;
            }

            if (!CmnLSL(-16, 4))
            {
                fail = true;
            }

            if (!CmnLSLSwap(-16, 4))
            {
                fail = true;
            }

            if (!CmnLSR(0xFFFFFFFC, 0x10))
            {
                fail = true;
            }

            if (!CmnASR(-0xA, 0x2800))
            {
                fail = true;
            }

            if (!CmnLargeShift(-0x18, 0x3))
            {
                fail = true;
            }

            if (!CmnLargeShift64Bit(-0x300000000000000, 0x6))
            {
                fail = true;
            }

            if (fail)
            {
                return 101;
            }
            return 100;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool Cmn(int a, int b)
        {
            //ARM64-FULL-LINE: cmn {{w[0-9]+}}, {{w[0-9]+}}
            if (a == -b)
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmnLSL(int a, int b)
        {
            //ARM64-FULL-LINE: cmn {{w[0-9]+}}, {{w[0-9]+}},  LSL #2
            if (a == -(b<<2))
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmnLSLSwap(int a, int b)
        {
            //ARM64-FULL-LINE: cmn {{w[0-9]+}}, {{w[0-9]+}},  LSL #2
            if (-(b<<2) == a)
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmnLSR(uint a, uint b)
        {
            //ARM64-FULL-LINE: cmn {{w[0-9]+}}, {{w[0-9]+}}, LSR #2
            if (a == (uint)-(b>>2))
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmnASR(int a, int b)
        {
            //ARM64-FULL-LINE: cmn {{w[0-9]+}}, {{w[0-9]+}},  ASR #10
            if (a == -(b>>10))
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmnLargeShift(int a, int b)
        {
            //ARM64-FULL-LINE: cmn {{w[0-9]+}}, {{w[0-9]+}},  LSL #3
            if (a == -(b<<35))
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmnLargeShift64Bit(long a, long b)
        {
            //ARM64-FULL-LINE: cmn {{x[0-9]+}}, {{x[0-9]+}},  LSL #55
            if (a == -(b<<247))
            {
                return true;
            }
            return false;
        }

        [Fact]
        public static void ConditionalComparisons()
        {
            foreach (bool left in new[] { false, true })
            {
                foreach (bool right in new[] { false, true })
                {
                    // -((long)int.MinValue << 2) is 2^33. Negating uint.MaxValue after widening yields -4294967295.
                    long scaled = right ? 1L << 33 : 0;
                    Assert.Equal(left && right, BothScaledEqual(left ? 20 : 0, -5, scaled, int.MinValue));
                    Assert.Equal(left || right, EitherEqual(left ? -5 : 0, 5, right ? -4_294_967_295L : 0, uint.MaxValue));
                    Assert.Equal(left && right, MaskAndScaledEqual(left ? 0 : 1, 1, scaled, int.MinValue));

                    // A plain negation can use CCMN directly, leaving the extension on the leading CMN.
                    int value = left ? 0 : int.MinValue;
                    Assert.Equal(left && right, NotEqualAndExtended(value, int.MinValue, right ? 20 : 0, -5));
                    Assert.Equal(left || right, MaskOrNotEqual(left ? 1 : 0, 1, right ? 0 : int.MinValue, int.MinValue));
                }
            }

            // Negating int.MinValue wraps. Only equality can use the addition's zero flag.
            Assert.False(MaskAndLess(0, 1, 0, int.MinValue));
            Assert.True(MaskAndLess(0, 1, 0, -1));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NotEqualAndExtended(int a, int x, int b, int y)
        {
            // ARM64: cmn {{w[0-9]+}}, {{w[0-9]+}}, SXTH #2
            // ARM64-NEXT: ccmn {{w[0-9]+}}, {{w[0-9]+}}, z, eq
            return (a != -x) & (b == -((short)y << 2));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool MaskOrNotEqual(int a, int mask, int b, int y)
        {
            // ARM64: tst
            // ARM64-NEXT: ccmn {{w[0-9]+}}, {{w[0-9]+}}, 0, eq
            return ((a & mask) != 0) | (b != -y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool MaskAndLess(int a, int mask, int b, int y)
        {
            // ARM64: neg
            // ARM64: tst
            // ARM64-NEXT: ccmp
            return ((a & mask) == 0) & (b < -y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool BothScaledEqual(long a, int x, long b, int y)
        {
            // ARM64: cmn     {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            // ARM64-NEXT: ccmn {{x[0-9]+}}, {{x[0-9]+}}, 0, eq
            return (a == -((long)x << 2)) & (b == -((long)y << 2));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EitherEqual(long a, uint x, long b, uint y)
        {
            // ARM64: cmn     {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            // ARM64-NEXT: ccmn {{x[0-9]+}}, {{x[0-9]+}}, z, ne
            return (a == -(long)x) | (b == -(long)y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool MaskAndScaledEqual(long a, int mask, long b, int y)
        {
            // ARM64: tst
            // ARM64-NEXT: ccmn {{x[0-9]+}}, {{x[0-9]+}}, 0, eq
            return ((a & mask) == 0) & (b == -((long)y << 2));
        }

        [Fact]
        public static void ExtendedOperands()
        {
            long[] values =
            {
                long.MinValue, long.MinValue + 1, -68_719_476_736, -34_359_738_360, -4_294_967_295,
                -20, -1, 0, 1, 8, 20, 8_589_934_592, 68_719_476_736, long.MaxValue
            };
            int[] signed = { int.MinValue, -65537, -129, -5, -1, 0, 1, 5, 127, 65535, int.MaxValue };
            uint[] unsigned = { 0, 1, 5, 127, 65535, int.MaxValue, 0x80000000, uint.MaxValue };
            foreach (int index in signed)
            {
                int negated = -((sbyte)index << 4);
                Assert.True(EqualNegatedByte(negated, index));
                Assert.False(EqualNegatedByte(negated + 1, index));
                Assert.True(EqualNegatedHalfword(-(ushort)index, index));
                Assert.False(EqualNegatedHalfword(1, index));
            }

            foreach (long value in values)
            {
                foreach (int index in signed)
                {
                    Assert.Equal(value == unchecked(-(long)index), EqualNegatedSigned(value, index));
                    Assert.Equal(value == unchecked(-((long)index << 2)), EqualNegatedScaledSigned(value, index));
                    Assert.Equal(value != unchecked(-((long)index << 2)), NotEqualNegatedScaledSigned(value, index));
                    Assert.Equal(unchecked(-((long)index << 2)) == value, CommutedNegatedScaledSigned(value, index));
                }
                foreach (uint index in unsigned)
                {
                    Assert.Equal(value == unchecked(-(long)index), EqualNegatedUnsigned(value, index));
                    Assert.Equal(value == unchecked(-((long)index << 3)), EqualNegatedScaledUnsigned(value, index));
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EqualNegatedSigned(long value, int index)
        {
            // ARM64-NOT: sxtw
            // ARM64: cmn     {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return value == -(long)index;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EqualNegatedScaledSigned(long value, int index)
        {
            // ARM64-NOT: sbfiz
            // ARM64: cmn     {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            return value == -((long)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NotEqualNegatedScaledSigned(long value, int index)
        {
            // ARM64-NOT: sbfiz
            // ARM64: cmn     {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            return value != -((long)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CommutedNegatedScaledSigned(long value, int index)
        {
            // ARM64-NOT: sbfiz
            // ARM64: cmn     {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            return -((long)index << 2) == value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EqualNegatedUnsigned(long value, uint index)
        {
            // ARM64-NOT: uxtw
            // ARM64: cmn     {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            return value == -(long)index;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EqualNegatedScaledUnsigned(long value, uint index)
        {
            // ARM64-NOT: ubfiz
            // ARM64: cmn     {{x[0-9]+}}, {{w[0-9]+}}, UXTW #3
            return value == -((long)index << 3);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EqualNegatedByte(int value, int index)
        {
            // ARM64: cmn {{w[0-9]+}}, {{w[0-9]+}}, SXTB #4
            return value == -((sbyte)index << 4);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EqualNegatedHalfword(int value, int index)
        {
            // ARM64: cmn {{w[0-9]+}}, {{w[0-9]+}}, UXTH
            return value == -(ushort)index;
        }

        [Fact]
        public static void SmallExtensions()
        {
            foreach (int index in new[] { int.MinValue, -32769, -129, -1, 0, 1, 128, 32767, 65535, int.MaxValue })
            {
                int negatedByte = -(byte)index;
                Assert.True(EqualNegatedUnsignedByte(negatedByte, index));
                Assert.False(EqualNegatedUnsignedByte(negatedByte + 1, index));

                int negatedShort = -(short)index;
                Assert.True(EqualNegatedShort(negatedShort, index));
                Assert.False(EqualNegatedShort(negatedShort + 1, index));
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EqualNegatedUnsignedByte(int value, int index)
        {
            // ARM64-FULL-LINE: cmn {{w[0-9]+}}, {{w[0-9]+}}, UXTB
            return value == -(byte)index;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EqualNegatedShort(int value, int index)
        {
            // ARM64-FULL-LINE: cmn {{w[0-9]+}}, {{w[0-9]+}}, SXTH
            return value == -(short)index;
        }

        [Fact]
        public static void CheckedOperands()
        {
            Assert.True(CheckedNegation(-1, 1));
            Assert.Throws<OverflowException>(() => CheckedNegation(int.MinValue, int.MinValue));
            Assert.True(CheckedNarrowing(-255, 255));
            Assert.Throws<OverflowException>(() => CheckedNarrowing(0, 256));
            Assert.Throws<OverflowException>(() => CheckedNarrowing(-255, -1));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CheckedNegation(int a, int b)
        {
            // Negating int.MinValue must throw before the comparison.
            // ARM64: bvs
            return a == checked(-b);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CheckedNarrowing(int a, int b)
        {
            // ARM64: bhi
            // ARM64: cmn
            return a == -checked((byte)b);
        }

        [Fact]
        public static void CompetingExtensions()
        {
            foreach (int index in new[] { int.MinValue, -32769, -129, -1, 0, 1, 128, 32767, 65535, int.MaxValue })
            {
                int value = -(sbyte)index;
                Assert.True(BothExtended(value + 65536, index));
                Assert.False(BothExtended(value + 1, index));

                uint word = unchecked((uint)-(long)index);
                long wide = 0x1234567800000000L | (uint)index;
                Assert.Equal(index <= 0, NegatedLeft(wide, word));
                Assert.Equal(index <= 0, NegatedRight(wide, word));
                Assert.Equal(-((long)index << 2) != word, NegatedScaled(wide, word));
                Assert.Equal(-(long)index < word, Ordered(wide, word));
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool BothExtended(int value, int index)
        {
            // ARM64-FULL-LINE: cmn {{w[0-9]+}}, {{w[0-9]+}}, SXTB
            return (short)value == -(sbyte)index;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NegatedLeft(long wide, uint word)
        {
            // ARM64-FULL-LINE: cmn {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return -(long)(int)wide == word;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NegatedRight(long wide, uint word)
        {
            // ARM64-FULL-LINE: cmn {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return word == -(long)(int)wide;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NegatedScaled(long wide, uint word)
        {
            // ARM64-FULL-LINE: cmn {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            return -((long)(int)wide << 2) != word;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Ordered(long wide, uint word)
        {
            // ARM64-NOT: cmn
            // ARM64: cmp
            return -(long)(int)wide < word;
        }
    }
}
