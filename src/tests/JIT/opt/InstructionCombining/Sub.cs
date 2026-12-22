// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace TestSub
{
    public class Program
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        [Fact]
        public static int CheckSub()
        {
            bool fail = false;

            if (Sub(5, 2) != 3)
            {
                fail = true;
            }

            if (SubLSL(100, 2) != 84)
            {
                fail = true;
            }

            if (SubLSR(10, 64) != 6)
            {
                fail = true;
            }

            if (SubASR(10, 320) != 5)
            {
                fail = true;
            }

            if (SubLargeShift(0x40000F, 1) != 0xF)
            {
                fail = true;
            }

            if (SubLargeShift64Bit(0x40000000000ACE, 1) != 0xACE)
            {
                fail = true;
            }

            if (Subs(15, 15) != 1)
            {
                fail = true;
            }

            if (SubsLSL(14, 7) != 1)
            {
                fail = true;
            }

            if (SubsLSR(1, 0x80000000) != 1)
            {
                fail = true;
            }

            if (SubsASR(27, 0x1B00000) != 1)
            {
                fail = true;
            }

            if (SubsLargeShift(4, 2) != 1)
            {
                fail = true;
            }

            if (SubsLargeShift64Bit(0x300000000, 3) != 1)
            {
                fail = true;
            }

            if (!SubsSingleLine(8, 8))
            {
                fail = true;
            }

            if (!SubsSingleLineLSL(32, 8))
            {
                fail = true;
            }

            if (SubsBinOp(8, 1, 5, 10) != 1)
            {
                fail = true;
            }

            if (!SubsBinOpSingleLine(8, 7, 9, 9))
            {
                fail = true;
            }

            if (SubExtendedB(1, 0x1001) != 0)
            {
                fail = true;
            }
            if (SubExtendedH(1, 0x10001) != 0)
            {
                fail = true;
            }
            if (SubExtendedW(1, 0x100000001) != 0)
            {
                fail = true;
            }

            if (SubExtendedUB(1, 0x1001) != 0)
            {
                fail = true;
            }
            if (SubExtendedUH(1, 0x10001) != 0)
            {
                fail = true;
            }
            if (SubExtendedUW(1, 0x100000001) != 0)
            {
                fail = true;
            }

            if (SubGtZero(5, 3) != 1)
            {
                fail = true;
            }

            if (SubGtZero(3, 3) != 0)
            {
                fail = true;
            }

            if (SubGtZero(2, 4) != 0)
            {
                fail = true;
            }

            if (SubGtZero(int.MinValue, 1) != 1)
            {
                fail = true;
            }

            if (SubGtZero(int.MaxValue, -1) != 0)
            {
                fail = true;
            }

            if (SubGeZero(5, 3) != 1)
            {
                fail = true;
            }

            if (SubGeZero(3, 3) != 1)
            {
                fail = true;
            }

            if (SubGeZero(2, 4) != 0)
            {
                fail = true;
            }

            if (SubGeZero(int.MinValue, 1) != 1)
            {
                fail = true;
            }

            if (SubGeZero(int.MaxValue, -1) != 0)
            {
                fail = true;
            }

            if (SubLtZero(5, 3) != 0)
            {
                fail = true;
            }

            if (SubLtZero(3, 3) != 0)
            {
                fail = true;
            }

            if (SubLtZero(2, 4) != 1)
            {
                fail = true;
            }

            if (SubLtZero(int.MinValue, 1) != 0)
            {
                fail = true;
            }

            if (SubLtZero(int.MaxValue, -1) != 1)
            {
                fail = true;
            }

            if (SubLeZero(5, 3) != 0)
            {
                fail = true;
            }

            if (SubLeZero(3, 3) != 1)
            {
                fail = true;
            }

            if (SubLeZero(2, 4) != 1)
            {
                fail = true;
            }

            if (SubLeZero(int.MinValue, 1) != 0)
            {
                fail = true;
            }

            if (SubLeZero(int.MaxValue, -1) != 1)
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
        static int Sub(int a, int b)
        {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            return a - b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubLSL(int a, int b)
        {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #3
            return a - (b << 3);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static uint SubLSR(uint a, uint b)
        {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSR #4
            return a - (b >> 4);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubASR(int a, int b)
        {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, ASR #6
            return a - (b >> 6);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubLargeShift(int a, int b)
        {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #22
            return a - (b << 118);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long SubLargeShift64Bit(long a, long b)
        {
            //ARM64-FULL-LINE: sub {{x[0-9]+}}, {{x[0-9]+}}, {{x[0-9]+}}, LSL #54
            return a - (b << 118);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long SubExtendedB(int a, int b)
        {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, SXTB
            return a - (sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long SubExtendedH(int a, int b)
        {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, SXTH
            return a - (short)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long SubExtendedW(long a, long b)
        {
            //ARM64-FULL-LINE: sub {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return a - (int)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long SubExtendedUB(int a, int b)
        {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, UXTB
            return a - (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long SubExtendedUH(int a, int b)
        {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, UXTH
            return a - (ushort)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long SubExtendedUW(long a, long b)
        {
            //ARM64-FULL-LINE: sub {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            return a - (uint)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Subs(int a, int b)
        {
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            if (a - b == 0)
            {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubsLSL(int a, int b)
        {
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #1
            if (a - (b << 1) == 0)
            {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubsLSR(uint a, uint b)
        {
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSR #31
            if (a - (b >> 31) == 0)
            {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubsASR(int a, int b)
        {
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, ASR #20
            if (a - (b >> 20) == 0)
            {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubsLargeShift(int a, int b)
        {
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #1
            if (a - (b << 33) == 0)
            {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubsLargeShift64Bit(long a, long b)
        {
            //ARM64-FULL-LINE: subs {{x[0-9]+}}, {{x[0-9]+}}, {{x[0-9]+}}, LSL #32
            if (a - (b << 96) == 0)
            {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool SubsSingleLine(int a, int b)
        {
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            return a - b == 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool SubsSingleLineLSL(int a, int b)
        {
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #2
            return a - (b << 2) == 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubsBinOp(int a, int b, int c, int d)
        {
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #3
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, ASR #1
            if ((a - (b << 3) == 0) == (c - (d >> 1) == 0))
            {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool SubsBinOpSingleLine(int a, int b, int c, int d)
        {
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: subs {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            return (a - b == 0) | (c - d == 0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubGtZero(int a, int b) {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, #0
            //ARM64-FULL-LINE: cset {{x[0-9]+}}, gt
            if (a - b > 0) {
                return 1;
            }
            return 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubGeZero(int a, int b) {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, #0
            //ARM64-FULL-LINE: cset {{x[0-9]+}}, ge
            if (a - b >= 0) {
                return 1;
            }
            return 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubLtZero(int a, int b) {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: lsr {{w[0-9]+}}, {{w[0-9]+}}, #31
            if (a - b < 0) {
                return 1;
            }
            return 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int SubLeZero(int a, int b) {
            //ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, #0
            //ARM64-FULL-LINE: cset {{x[0-9]+}}, le
            if (a - b <= 0) {
                return 1;
            }
            return 0;
        }

        [Fact]
        public static void ExtendedOperands()
        {
            long[] values = { long.MinValue, long.MinValue + 1, -68719476736, -1, 0, 1, 68719476736, long.MaxValue };
            int[] signed = { int.MinValue, -65537, -129, -1, 0, 1, 127, 65535, int.MaxValue };
            uint[] unsigned = { 0, 1, 127, 65535, int.MaxValue, 0x80000000, uint.MaxValue };

            foreach (long value in values)
            {
                foreach (int index in signed)
                {
                    long scaled = (long)index * 4;
                    Assert.Equal(unchecked(value - scaled), SubSigned(value, index));
                    Assert.Equal(unchecked(value - scaled) == 0, DifferenceIsZero(value, index));
                }

                foreach (uint index in unsigned)
                {
                    long scaled = (long)index * 4;
                    Assert.Equal(unchecked(value - scaled), SubUnsigned(value, index));
                    Assert.Equal(unchecked(scaled - value), ReverseSubUnsigned(value, index));
                    Assert.Equal(unchecked(value - (long)index * 8), ShiftThree(value, index));
                }
            }

            foreach (int value in signed)
            {
                foreach (int index in signed)
                {
                    Assert.Equal(unchecked(value - (sbyte)index * 4), SubSByte(value, index));
                    Assert.Equal(unchecked(value - (short)index * 4), SubShort(value, index));
                }
            }

            Assert.Equal(long.MinValue, CheckedSub(long.MinValue + 4, 1));
            Assert.Throws<OverflowException>(() => CheckedSub(long.MinValue, 1));

            uint[] words = { 0, 0x80000000, uint.MaxValue };
            Assert.Equal(-0x80000000L, SubWord(0, words, 1));

            uint loaded = uint.MaxValue;
            Assert.Equal((long)int.MinValue - uint.MaxValue, SubLoaded(int.MinValue, ref loaded));

            int changing = 7;
            Assert.Equal(27, BeforeMutation(ref changing));
            Assert.Equal(8, changing);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long SubSigned(long value, int index)
        {
            // ARM64-FULL-LINE: sub {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            return value - ((long)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long SubUnsigned(long value, uint index)
        {
            // ARM64-FULL-LINE: sub {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, UXTW #2
            return value - ((long)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long ReverseSubUnsigned(long value, uint index)
        {
            // SUB can only extend its right operand.
            // ARM64: ubfiz {{x[0-9]+}}, {{x[0-9]+}}, #2, #32
            // ARM64: sub
            return ((long)index << 2) - value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool DifferenceIsZero(long value, int index)
        {
            // ARM64-FULL-LINE: subs {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            return value - ((long)index << 2) == 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long ShiftThree(long value, uint index)
        {
            // ARM64-FULL-LINE: sub {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, UXTW #3
            return value - ((long)index << 3);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int SubSByte(int value, int index)
        {
            // ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, SXTB #2
            return value - ((sbyte)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int SubShort(int value, int index)
        {
            // ARM64-FULL-LINE: sub {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, SXTH #2
            return value - ((short)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long CheckedSub(long value, uint index) => checked(value - ((long)index << 2));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long SubWord(long value, uint[] words, int i)
        {
            // ARM64-FULL-LINE: sub {{x[0-9]+}}, x0, {{x[0-9]+}}
            return value - words[i];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long SubLoaded(int value, ref uint index) => (long)value - index;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long BeforeMutation(ref int index) => ((long)index << 2) - Increment(ref index);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Increment(ref int index)
        {
            index++;
            return 1;
        }
    }
}
