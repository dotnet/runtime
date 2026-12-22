// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace TestCompare
{
    public class Program
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        [Fact]
        public static int CheckCompare()
        {
            bool fail = false;

            if (!Cmp(12, 12))
            {
                fail = true;
            }

            if (!CmpLSL(12, 3))
            {
                fail = true;
            }

            if (!CmpLSLSwap(12, 3))
            {
                fail = true;
            }

            if (!CmpLSR(5, 0xa00))
            {
                fail = true;
            }

            if (!CmpASR(7, 0x380))
            {
                fail = true;
            }

            if (!CmpLargeShift(0x500000, 0xA))
            {
                fail = true;
            }

            if (!CmpLargeShift64Bit(0x580000000000000, 0xB))
            {
                fail = true;
            }

            if (!CmpLargeShift64BitSwap(0x580000000000000, 0xB))
            {
                fail = true;
            }

            if (!CmpOptimizeBoolsReturn(5, 3, 10))
            {
                fail = true;
            }

            if (!CmpOptimizeBoolsReturnOr(2, 3, 4))
            {
                fail = true;
            }

            if (CmpOptimizeBoolsIf(5, 3, 10) != 1)
            {
                fail = true;
            }

            if (CmpOptimizeBoolsIfOr(2, 3, 4) != 1)
            {
                fail = true;
            }

            if (!CmpMultipleOptimizeBools(1, 2, 3, 3, 5, 4))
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
        static bool Cmp(int a, int b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}
            if (a == b)
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpLSL(int a, int b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, LSL #2
            if (a == (b<<2))
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpLSLSwap(int a, int b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, LSL #2
            if ((b<<2) == a)
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpLSR(uint a, uint b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, LSR #9
            if (a == (b>>9))
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpASR(int a, int b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, ASR #7
            if (a == (b>>7))
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpLargeShift(int a, int b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, LSL #19
            if (a == (b<<115))
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpLargeShift64Bit(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{x[0-9]+}}, LSL #55
            if (a == (b<<119))
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpLargeShift64BitSwap(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{x[0-9]+}}, LSL #55
            if ((b<<119) == a)
            {
                return true;
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpOptimizeBoolsReturn(int a, int lower, int upper)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: ccmp {{w[0-9]+}}, {{w[0-9]+}}, 0, ge
            //ARM64-FULL-LINE: cset {{x[0-9]+}}, le
            return a >= lower && a <= upper;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpOptimizeBoolsReturnOr(int a, int lower, int upper)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: ccmp {{w[0-9]+}}, {{w[0-9]+}}, nzc, lt
            //ARM64-FULL-LINE: cset {{x[0-9]+}}, le
            return a >= lower || a <= upper;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int CmpOptimizeBoolsIf(int a, int lower, int upper)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: ccmp {{w[0-9]+}}, {{w[0-9]+}}, 0, ge
            //ARM64-FULL-LINE: csel {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, gt
            if (a >= lower && a <= upper)
            {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int CmpOptimizeBoolsIfOr(int a, int lower, int upper)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: ccmp {{w[0-9]+}}, {{w[0-9]+}}, nzc, lt
            //ARM64-FULL-LINE: csel {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, gt
            if (a >= lower || a <= upper)
            {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool CmpMultipleOptimizeBools(int a, int b, int c, int d, int e, int f)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: ccmp {{w[0-9]+}}, {{w[0-9]+}}, 0, lt
            //ARM64-FULL-LINE: ccmp {{w[0-9]+}}, {{w[0-9]+}}, nzc, le
            //ARM64-FULL-LINE: cset {{x[0-9]+}}, gt
            return (a < b) && (c <= d) && (e > f);
        }

        static int result = 100;
        static int failCtr = 0;

        [MethodImpl(MethodImplOptions.NoInlining)]
        [Fact]
        public static int CheckCompareExtend()
        {
            // Signed / Unsigned
            AssertTrue(SByteByte(12, 12));
            AssertFalse(SByteByte(-12, 34));

            AssertTrue(ShortByte(12, 12));
            AssertFalse(ShortByte(-12, 12));

            AssertTrue(ShortUShort(12, 12));
            AssertFalse(ShortUShort(-12, 12));

            AssertTrue(IntByte(12, 12));
            AssertFalse(IntByte(-12, 34));

            AssertTrue(IntUShort(12, 12));
            AssertFalse(IntUShort(-12, 34));

            AssertTrue(IntUInt(12, 12));
            AssertFalse(IntUInt(-12, 34));

            AssertTrue(LongByte(12, 12));
            AssertFalse(LongByte(-12, 34));

            AssertTrue(LongUShort(12, 12));
            AssertFalse(LongUShort(-12, 34));

            AssertTrue(LongUInt(12, 12));
            AssertFalse(LongUInt(-12, 34));

            // Signed / Signed
            AssertTrue(SByteSByte(12, 12));
            AssertFalse(SByteSByte(12, 34));

            AssertTrue(ShortSByte(12, 12));
            AssertFalse(ShortSByte(-1234, -12));

            AssertTrue(ShortShort(1234, 1234));
            AssertFalse(ShortShort(1234, 3456));

            AssertTrue(IntSByte(12, 12));
            AssertFalse(IntSByte(-12, -34));

            AssertTrue(IntShort(1234, 1234));
            AssertFalse(IntShort(1234, -1234));

            AssertTrue(LongSByte(12, 12));
            AssertFalse(LongSByte(12, -34));

            AssertTrue(LongShort(12, 12));
            AssertFalse(LongShort(-12, 34));

            AssertTrue(LongInt(12, 12));
            AssertFalse(LongInt(12, -34));

            // Unsigned / Signed
            AssertTrue(ByteSByte(12, 12));
            AssertFalse(ByteSByte(12, -12));

            AssertTrue(UShortSByte(12, 12));
            AssertFalse(UShortSByte(12, -12));

            AssertTrue(UShortShort(1234, 1234));
            AssertFalse(UShortShort(1234, -1234));

            AssertTrue(UIntSByte(12, 12));
            AssertFalse(UIntSByte(12, -12));

            AssertTrue(UIntShort(1234, 1234));
            AssertFalse(UIntShort(1234, -1234));

            AssertTrue(UIntInt(1234, 1234));
            AssertFalse(UIntInt(1234, -1234));

            AssertTrue(ULongSByte(12, 12));
            AssertFalse(ULongSByte(12, -12));

            AssertTrue(ULongShort(1234, 1234));
            AssertFalse(ULongShort(1234, -1234));

            AssertTrue(ULongInt(1234, 1234));
            AssertFalse(ULongInt(1234, -1234));

            // Unsigned / Unsigned
            AssertTrue(ByteByte(12, 12));
            AssertFalse(ByteByte(12, 34));

            AssertTrue(UShortByte(12, 12));
            AssertFalse(UShortByte(12, 34));

            AssertTrue(UShortUShort(1234, 1234));
            AssertFalse(UShortUShort(1234, 3456));

            AssertTrue(UIntByte(12, 12));
            AssertFalse(UIntByte(12, 34));

            AssertTrue(UIntUShort(1234, 1234));
            AssertFalse(UIntUShort(1234, 3456));

            AssertTrue(ULongByte(12, 12));
            AssertFalse(ULongByte(12, 34));

            AssertTrue(ULongShort(1234, 1234));
            AssertFalse(ULongShort(1234, -3456));

            AssertTrue(ULongUShort(1234, 1234));
            AssertFalse(ULongUShort(1234, 3456));

            AssertTrue(ULongUInt(1234, 1234));
            AssertFalse(ULongUInt(1234, 3456));

            return result + failCtr;
        }

        static void AssertTrue(bool b)
        {
            if (!b)
            {
                failCtr += 1;
            }
        }

        static void AssertFalse(bool b)
        {
            AssertTrue(!b);
        }


        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ByteByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTB
            return (byte)a == (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ByteSByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, SXTB
            return (byte)a == (sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool SByteSByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, SXTB
            return (sbyte)a == (sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool SByteByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTB
            return (sbyte)a == (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ShortByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTB
            return (short)a == (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ShortSByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, SXTB
            return (short)a == (sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ShortShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, SXTH
            return (short)a == (short)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ShortUShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTH
            return (short)a == (ushort)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UShortByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTB
            return (ushort)a == (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UShortSByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, SXTB
            return (ushort)a == (sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UShortShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, SXTH
            return (ushort)a == (short)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UShortUShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTH
            return (ushort)a == (ushort)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IntByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTB
            return (int)a == (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IntSByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, SXTB
            return (int)a == (sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IntShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, SXTH
            return (int)a == (short)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IntUShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTH
            return (int)a == (ushort)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IntUInt(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return (int)a == (uint)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UIntByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTB
            return (uint)a == (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UIntUShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTH
            return (uint)a == (ushort)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UIntSByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return (uint)a == (sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UIntShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return (uint)a == (short)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool UIntInt(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return (uint)a == (int)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool LongByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            return a == (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool LongSByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return a == (sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool LongShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return a == (short)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool LongUShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            return a == (ushort)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool LongInt(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return a == (int)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool LongUInt(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            return a == (uint)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ULongByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            return (ulong)a == (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ULongSByte(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return (ulong)a == (ulong)(sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ULongShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return (ulong)a == (ulong)(short)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ULongUShort(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            return (ulong)a == (ushort)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ULongInt(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return (ulong)a == (ulong)(int)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool ULongUInt(long a, long b)
        {
            //ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            return (ulong)a == (uint)b;
        }

        [Fact]
        public static void ExtendedOperandComparisons()
        {
            long[] values = { long.MinValue, long.MinValue + 1, -68719476736, -1, 0, 1, 68719476736, long.MaxValue };
            int[] signed = { int.MinValue, -65537, -129, -1, 0, 1, 127, 65535, int.MaxValue };
            uint[] unsigned = { 0, 1, 127, 65535, int.MaxValue, 0x80000000, uint.MaxValue };

            foreach (long value in values)
            {
                foreach (int index in signed)
                {
                    long scaled = (long)index * 4;
                    Assert.Equal(scaled < value ? 11 : 22, SelectLessSigned(value, index, 11, 22));
                    Assert.Equal(value < scaled, LessSigned(value, index));
                    Assert.Equal(value != scaled, NotEqualSigned(value, index));
                }

                foreach (uint index in unsigned)
                {
                    long scaled = (long)index * 4;
                    Assert.Equal(value < scaled, LessUnsigned(value, index));
                    Assert.Equal(scaled < value, SwappedLessUnsigned(value, index));
                    Assert.Equal(value == scaled, EqualUnsigned(value, index));
                    Assert.Equal(unchecked((ulong)value) < (ulong)scaled, UnsignedComparison(unchecked((ulong)value), index));
                }
            }

            foreach (int value in signed)
            {
                for (int i = 0; i < unsigned.Length; i++)
                {
                    long limit = unsigned[i];
                    int key = value;
                    Assert.Equal(value <= limit ? value : 0, KeyWithinLimit(ref key, unsigned, i));
                    Assert.Equal(limit <= value, LoadedLessOrEqual(unsigned, i, value));
                }

                foreach (int index in signed)
                {
                    Assert.Equal(value < (byte)index * 4, CompareByte(value, index));
                    Assert.Equal(value < (sbyte)index * 4, CompareSByte(value, index));
                }
            }

            Assert.True(LessByte(254, new byte[] { 255 }, 0));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int SelectLessSigned(long value, int index, int ifLess, int otherwise)
        {
            // Folding the left operand into CMP reverses the condition used by CSEL.
            // ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            // ARM64-FULL-LINE: csel {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, gt
            return ((long)index << 2) < value ? ifLess : otherwise;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int KeyWithinLimit(ref int key, uint[] limits, int index)
        {
            // Reuse the key so the comparison can fold its sign extension
            // while the indexed load zero-extends the limit.
            // ARM64-NOT: sxtw
            // ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return key <= limits[index] ? key : 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LoadedLessOrEqual(uint[] limits, int index, int value)
        {
            // ARM64-NOT: sxtw
            // ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return limits[index] <= value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LessSigned(long value, int index)
        {
            // ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            return value < ((long)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LessUnsigned(long value, uint index)
        {
            // ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, UXTW #2
            return value < ((long)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SwappedLessUnsigned(long value, uint index)
        {
            // ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, UXTW #2
            return ((long)index << 2) < value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool EqualUnsigned(long value, uint index)
        {
            // ARM64-FULL-LINE: cmp {{x[0-9]+}}, {{w[0-9]+}}, UXTW #2
            return value == ((long)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool NotEqualSigned(long value, int index) => value != ((long)index << 2);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool UnsignedComparison(ulong value, uint index) => value < ((ulong)index << 2);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CompareByte(int value, int index)
        {
            // ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, UXTB #2
            return value < ((byte)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool CompareSByte(int value, int index)
        {
            // ARM64-FULL-LINE: cmp {{w[0-9]+}}, {{w[0-9]+}}, SXTB #2
            return value < ((sbyte)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool LessByte(long value, byte[] bytes, int i)
        {
            // ARM64-FULL-LINE: cmp x0, {{x[0-9]+}}
            return value < bytes[i];
        }
    }
}
