// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace TestAdd
{
    public class Program
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        [Fact]
        public static int CheckAdd()
        {
            bool fail = false;

            if (Add(1, 2) != 3)
            {
                fail = true;
            }

            if (AddLSL(5, 5) != 85)
            {
                fail = true;
            }

            if (AddLSLSwap(5, 5) != 85)
            {
                fail = true;
            }

            if (AddLSR(1, 0x20000000) != 2)
            {
                fail = true;
            }

            if (AddASR(-2, 0x4000) != -1)
            {
                fail = true;
            }

            if (AddLargeShift(0x100000, 1) != 0x900000)
            {
                fail = true;
            }

            if (AddLargeShift64Bit(0xAB, 0x19a0000000000) != 0x178)
            {
                fail = true;
            }

            if (Adds(-5, 5) != 1)
            {
                fail = true;
            }

            if (AddsLSL(-0x78000, 0xF) != 1)
            {
                fail = true;
            }

            if (AddsLSLSwap(-0x78000, 0xF) != 1)
            {
                fail = true;
            }

            if (AddsLSR(0, 0x3c0) != 1)
            {
                fail = true;
            }

            if (AddsASR(-1, 0x800) != 1)
            {
                fail = true;
            }

            if (AddsLargeShift(-0xFF, 0x1fe0) != 1)
            {
                fail = true;
            }

            if (AddsLargeShift64Bit(-0x40000000000, 1) != 1)
            {
                fail = true;
            }

            if (!AddsSingleLine(-5, 5))
            {
                fail = true;
            }

            if (!AddsSingleLineLSL(-0x70, 0x7))
            {
                fail = true;
            }

            if (AddsBinOp(-5, 5, 2, -2) != 1)
            {
                fail = true;
            }

            if (!AddsBinOpSingleLine(-5, 5, 4, -2))
            {
                fail = true;
            }

            if (AddExtendedB(0, 0x101) != 1)
            {
                fail = true;
            }

            if (AddExtendedH(0, 0x10001) != 1)
            {
                fail = true;
            }

            if (AddExtendedW(0, 0x100000001) != 1)
            {
                fail = true;
            }

            if (AddExtendedUB(0, 0x101) != 1)
            {
                fail = true;
            }

            if (AddExtendedUH(0, 0x10001) != 1)
            {
                fail = true;
            }

            if (AddExtendedUW(0, 0x100000001) != 1)
            {
                fail = true;
            }

            if (AddGtZero(-3, 4) != 1)
            {
                fail = true;
            }

            if (AddGtZero(3, -3) != 0)
            {
                fail = true;
            }

            if (AddGtZero(-5, -10) != 0)
            {
                fail = true;
            }

            if (AddGtZero(int.MaxValue, 1) != 0)
            {
                fail = true;
            }

            if (AddGtZero(int.MinValue, -1) != 1)
            {
                fail = true;
            }

            if (AddGeZero(1, 1) != 1)
            {
                fail = true;
            }

            if (AddGeZero(0, 0) != 1)
            {
                fail = true;
            }

            if (AddGeZero(-1, -1) != 0)
            {
                fail = true;
            }

            if (AddGeZero(int.MaxValue, 1) != 0)
            {
                fail = true;
            }

            if (AddGeZero(int.MinValue, -1) != 1)
            {
                fail = true;
            }

            if (AddLtZero(1, 1) != 0)
            {
                fail = true;
            }

            if (AddLtZero(0, 0) != 0)
            {
                fail = true;
            }

            if (AddLtZero(-1, -1) != 1)
            {
                fail = true;
            }

            if (AddLtZero(int.MaxValue, 1) != 1)
            {
                fail = true;
            }

            if (AddLtZero(int.MinValue, -1) != 0)
            {
                fail = true;
            }

            if (AddLeZero(1, 1) != 0)
            {
                fail = true;
            }

            if (AddLeZero(0, 0) != 1)
            {
                fail = true;
            }

            if (AddLeZero(-1, -1) != 1)
            {
                fail = true;
            }

            if (AddLeZero(int.MaxValue, 1) != 1)
            {
                fail = true;
            }

            if (AddLeZero(int.MinValue, -1) != 0)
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
        static int Add(int a, int b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            return a + b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddLSL(int a, int b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #4
            return a + (b<<4);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddLSLSwap(int a, int b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #4
            return (b<<4) + a;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static uint AddLSR(uint a, uint b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSR #29
            return a + (b>>29);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddASR(int a, int b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, ASR #14
            return a + (b>>14);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddLargeShift(int a, int b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #23
            return a + (b<<183);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long AddLargeShift64Bit(long a, long b)
        {
            //ARM64-FULL-LINE: add {{x[0-9]+}}, {{x[0-9]+}}, {{x[0-9]+}}, ASR #41
            return a + (b>>169);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long AddExtendedB(int a, int b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, SXTB
            return a + (sbyte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long AddExtendedH(int a, int b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, SXTH
            return a + (short)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long AddExtendedW(long a, long b)
        {
            //ARM64-FULL-LINE: add {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return a + (int)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long AddExtendedUB(int a, int b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, UXTB
            return a + (byte)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long AddExtendedUH(int a, int b)
        {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, UXTH
            return a + (ushort)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long AddExtendedUW(long a, long b)
        {
            //ARM64-FULL-LINE: add {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, UXTW
            return a + (uint)b;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Adds(int a, int b)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            if (a + b == 0) {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddsLSL(int a, int b)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #15
            if (a + (b<<15) == 0) {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddsLSLSwap(int a, int b)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #15
            if ((b<<15) + a == 0) {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddsLSR(uint a, uint b)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSR #6
            if (a + (b>>6) != 0) {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddsASR(int a, int b)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, ASR #11
            if (a + (b>>11) == 0) {
                return 1;
            }
            return -1;
        }

        
        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddsLargeShift(int a, int b)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, ASR #5
            if (a + (b>>133) == 0) {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long AddsLargeShift64Bit(long a, long b)
        {
            //ARM64-FULL-LINE: adds {{x[0-9]+}}, {{x[0-9]+}}, {{x[0-9]+}}, LSL #42
            if (a + (b<<106) == 0) {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool AddsSingleLine(int a, int b)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            return a + b == 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool AddsSingleLineLSL(int a, int b)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, LSL #4
            return a + (b<<4) == 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddsBinOp(int a, int b, int c, int d)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            if ((a + b == 0) == (c + d == 0)) {
                return 1;
            }
            return -1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool AddsBinOpSingleLine(int a, int b, int c, int d)
        {
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: adds {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            return (a + b == 0) | (c + d == 0);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddGtZero(int a, int b) {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, #0
            //ARM64-FULL-LINE: cset {{x[0-9]+}}, gt
            if (a + b > 0) {
                return 1;
            }
            return 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddGeZero(int a, int b) {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, #0
            //ARM64-FULL-LINE: cset {{x[0-9]+}}, ge
            if (a + b >= 0) {
                return 1;
            }
            return 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddLtZero(int a, int b) {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: lsr {{w[0-9]+}}, {{w[0-9]+}}, #31
            if (a + b < 0) {
                return 1;
            }
            return 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int AddLeZero(int a, int b) {
            //ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}
            //ARM64-FULL-LINE: cmp {{w[0-9]+}}, #0
            //ARM64-FULL-LINE: cset {{x[0-9]+}}, le
            if (a + b <= 0) {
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
                    Assert.Equal(unchecked(value + scaled), AddSigned(value, index));
                    Assert.Equal(unchecked(value + scaled), AddSignedCommuted(value, index));
                    Assert.Equal(unchecked(value + (long)index * 32), ShiftTooLarge(value, index));
                }

                foreach (uint index in unsigned)
                {
                    long scaled = (long)index * 4;
                    Assert.Equal(unchecked(value + scaled), AddUnsigned(value, index));
                    Assert.Equal(unchecked(value + scaled) == 0, SumIsZero(value, index));
                    Assert.Equal(unchecked(value + (long)index * 2), ShiftOne(value, index));
                    Assert.Equal(unchecked(value + (long)index * 16), ShiftFour(value, index));
                }
            }

            foreach (int value in signed)
            {
                foreach (int index in signed)
                {
                    Assert.Equal(unchecked(value + (byte)index * 4), AddByte(value, index));
                    Assert.Equal(unchecked(value + (ushort)index * 4), AddUShort(value, index));
                }
            }

            Assert.Equal(long.MaxValue, CheckedAdd(long.MaxValue - 4, 1));
            Assert.Throws<OverflowException>(() => CheckedAdd(long.MaxValue, 1));

            uint[] words = { 0, 0x80000000, uint.MaxValue };
            Assert.Equal(0x1_00000000L, AddWord(1, words, 2));
            Assert.Equal(0x3_FFFFFFFCL, AddScaledWord(0, words, 2));

            Assert.Equal(0x1_00000000L, AddSignedByteAsUInt(1, new sbyte[] { -1 }, 0));
            Assert.Equal(0x1_00000000L, AddLowWord(1, ulong.MaxValue));

            uint loaded = uint.MaxValue;
            Assert.Equal((long)int.MinValue + uint.MaxValue, AddLoaded(int.MinValue, ref loaded));

            int changing = 7;
            Assert.Equal(29, BeforeMutationAdd(ref changing));
            Assert.Equal(8, changing);

            int[] elements = { 10, 20, 30, 40 };
            Assert.Equal(30, Slice(elements, 2)[0]);
            Assert.Equal(30, Element(elements, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => Slice(elements, -1));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddSigned(long value, int index)
        {
            // ARM64-FULL-LINE: add {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            return value + ((long)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddSignedCommuted(long value, int index)
        {
            // ARM64-FULL-LINE: add {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, SXTW #2
            return ((long)index << 2) + value;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddUnsigned(long value, uint index)
        {
            // ARM64-FULL-LINE: add {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, UXTW #2
            return value + ((long)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SumIsZero(long value, uint index)
        {
            // ARM64-FULL-LINE: adds {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, UXTW #2
            return value + ((long)index << 2) == 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long ShiftOne(long value, uint index)
        {
            // ARM64-FULL-LINE: add {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, UXTW #1
            return value + ((long)index << 1);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long ShiftFour(long value, uint index)
        {
            // ARM64-FULL-LINE: add {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, UXTW #4
            return value + ((long)index << 4);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long ShiftTooLarge(long value, int index)
        {
            // The extended-register form only accepts shifts up to four.
            // ARM64: sbfiz {{x[0-9]+}}, {{x[0-9]+}}, #5, #32
            // ARM64: add
            return value + ((long)index << 5);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int AddByte(int value, int index)
        {
            // ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, UXTB #2
            return value + ((byte)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int AddUShort(int value, int index)
        {
            // ARM64-FULL-LINE: add {{w[0-9]+}}, {{w[0-9]+}}, {{w[0-9]+}}, UXTH #2
            return value + ((ushort)index << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long CheckedAdd(long value, uint index) => checked(value + ((long)index << 2));

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddLoaded(int value, ref uint index)
        {
            // ARM64: ldr w[[IDX:[0-9]+]], [x1]
            // ARM64-NEXT: add {{x[0-9]+}}, x[[IDX]], w0, SXTW
            return (long)value + index;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddWord(long value, uint[] words, int i)
        {
            // ARM64-FULL-LINE: add {{x[0-9]+}}, x0, {{x[0-9]+}}
            return value + words[i];
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddScaledWord(long value, uint[] words, int i)
        {
            // ARM64-FULL-LINE: add {{x[0-9]+}}, x0, {{w[0-9]+}}, UXTW #2
            return value + ((long)words[i] << 2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddSignedByteAsUInt(long value, sbyte[] bytes, int i)
        {
            // Sign extension into Wn still clears the upper word of Xn.
            // ARM64: ldrsb w[[BYTE:[0-9]+]],
            // ARM64-NEXT: add {{x[0-9]+}}, x0, x[[BYTE]]
            return value + unchecked((uint)bytes[i]);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddLowWord(long value, ulong bits)
        {
            // The incoming high word can be nonzero.
            // ARM64-FULL-LINE: add {{x[0-9]+}}, x0, w1, UXTW
            return value + unchecked((uint)bits);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long BeforeMutationAdd(ref int index) => ((long)index << 2) + Increment(ref index);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Increment(ref int index)
        {
            index++;
            return 1;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Span<int> Slice(Span<int> span, int index)
        {
            // ARM64-FULL-LINE: add {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, UXTW #2
            return span.Slice(index);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ref int Element(Span<int> span, int index) => ref span[index];

        [Fact]
        public static void CompetingExtensions()
        {
            ulong[] values = { 0, 1, uint.MaxValue, 0x1234567880000000, 0xFFFFFFFF00000001, ulong.MaxValue };
            uint[] counts = { 0, 1, int.MaxValue, uint.MaxValue };
            foreach (ulong wide in values)
            {
                foreach (uint narrow in counts)
                {
                    ulong low = wide & uint.MaxValue;
                    long signedLow = low <= int.MaxValue ? (long)low : (long)low - 0x100000000L;
                    Assert.Equal((low + narrow) ^ wide, AddNarrowedUnsigned(wide, narrow));
                    Assert.Equal((low + narrow) ^ wide, AddNarrowedReversed(wide, narrow));
                    Assert.Equal((signedLow + narrow) ^ (long)wide, AddNarrowedSigned((long)wide, narrow));
                    uint fromMemory = narrow;
                    Assert.Equal((low + narrow) ^ wide, AddLoadedUnsigned(wide, ref fromMemory));
                    Assert.Equal((signedLow + narrow) ^ (long)wide, AddLoadedSigned((long)wide, ref fromMemory));
                    Assert.Equal(signedLow + narrow, AddLoaded((int)wide, ref fromMemory));
                    Assert.Equal((long)unchecked((int)wide * 3) + narrow, AddComputedInt((int)wide, ref fromMemory));
                    Assert.Equal(low + narrow, AddUnsignedInt((uint)wide, ref fromMemory));
                    Assert.Equal((low + narrow) ^ wide ^ (0x1234567800000000UL | narrow),
                        AddBothWide(wide, 0x1234567800000000UL | narrow));
                }
            }

            Assert.Throws<NullReferenceException>(() => AddLoadedUnsigned(0, ref Unsafe.NullRef<uint>()));
            Assert.Throws<NullReferenceException>(() => AddLoadedSigned(0, ref Unsafe.NullRef<uint>()));
            Assert.Equal(0L, AddCheckedNarrowing(-1, 0));
            Assert.Throws<OverflowException>(() => AddCheckedNarrowing(0x100000000, 0));
            Assert.Throws<OverflowException>(() => AddCheckedNarrowing(long.MinValue, 0));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong AddNarrowedUnsigned(ulong wide, uint narrow)
        {
            // Keep the full-width source alive: a standalone zero extension would
            // need a separate register to avoid overwriting its upper bits.
            return ((ulong)(uint)wide + narrow) ^ wide;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong AddNarrowedReversed(ulong wide, uint narrow) => (narrow + (ulong)(uint)wide) ^ wide;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddNarrowedSigned(long wide, uint narrow) => ((long)(int)wide + narrow) ^ wide;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong AddLoadedUnsigned(ulong wide, ref uint narrow)
        {
            // Keep the load's zero extension and contain the extension of wide in ADD.
            // ARM64: ldr     w[[N:[0-9]+]], [x1]
            // ARM64-NEXT: add     x{{[0-9]+}}, x[[N]], w0, UXTW
            return ((ulong)(uint)wide + narrow) ^ wide;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddLoadedSigned(long wide, ref uint narrow)
        {
            // ARM64: ldr     w[[N:[0-9]+]], [x1]
            // ARM64-NEXT: add     x{{[0-9]+}}, x[[N]], w0, SXTW
            return ((long)(int)wide + narrow) ^ wide;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddComputedInt(int value, ref uint narrow)
        {
            // ARM64-NOT: sxtw
            // ARM64: add     {{x[0-9]+}}, {{x[0-9]+}}, {{w[0-9]+}}, SXTW
            return (long)unchecked(value * 3) + narrow;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong AddUnsignedInt(uint value, ref uint narrow)
        {
            // ARM64: ldr     w[[N:[0-9]+]], [x1]
            // ARM64-NEXT: add     x{{[0-9]+}}, x[[N]], w0, UXTW
            return (ulong)value + narrow;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ulong AddBothWide(ulong first, ulong second) => ((ulong)(uint)first + (uint)second) ^ first ^ second;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static long AddCheckedNarrowing(long wide, uint narrow) => ((long)checked((int)wide) + narrow) ^ wide;
    }
}
