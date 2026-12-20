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
                    // -((long)int.MinValue << 2) is 2^33.
                    long scaled = right ? 1L << 33 : 0;
                    Assert.Equal(left && right, MaskAndScaledEqual(left ? 0 : 1, 1, scaled, int.MinValue));
                    Assert.Equal(left || right, MaskOrNotEqual(left ? 1 : 0, 1, right ? 0 : int.MinValue, int.MinValue));
                }
            }

            // Negating int.MinValue wraps. Only equality can use the addition's zero flag.
            Assert.False(MaskAndLess(0, 1, 0, int.MinValue));
            Assert.True(MaskAndLess(0, 1, 0, -1));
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
        private static bool MaskAndScaledEqual(long a, int mask, long b, int y)
        {
            // ARM64: tst
            // ARM64-NEXT: ccmn {{x[0-9]+}}, {{x[0-9]+}}, 0, eq
            return ((a & mask) == 0) & (b == -((long)y << 2));
        }
    }
}
