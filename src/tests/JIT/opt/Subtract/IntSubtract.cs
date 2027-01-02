// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;
using Limbs = (ulong A, ulong B, ulong C, ulong D);

namespace CodeGenTests
{
    public static class IntSubtract
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        static sbyte Int8_Subtract(sbyte x, sbyte y)
        {
            // X64-NOT: movsx

            // X64:      sub
            // X64-NEXT: movsx

            return (sbyte)(x - y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static byte UInt8_Subtract(byte x, byte y)
        {
            // X64-NOT: movzx

            // X64:      sub
            // X64-NEXT: movzx

            return (byte)(x - y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static short Int16_Subtract(short x, short y)
        {
            // X64-NOT: movsx

            // X64:      sub
            // X64-NEXT: movsx

            // X64-NOT: cwde

            return (short)(x - y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ushort UInt16_Subtract(ushort x, ushort y)
        {
            // X64-NOT: movzx

            // X64:      sub
            // X64-NEXT: movzx

            return (ushort)(x - y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Int32_Subtract(int x, int y)
        {
            // X64-NOT: movsx
            
            // X64: sub
            
            // X64-NOT: movsx

            return x - y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static uint UInt32_Subtract(uint x, uint y)
        {
            // X64-NOT: movzx
            
            // X64: sub
            
            // X64-NOT: movzx

            return x - y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long Int64_Subtract(long x, long y)
        {
            // X64-NOT: movsx
            
            // X64: sub
            
            // X64-NOT: movsx

            return x - y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ulong UInt64_Subtract(ulong x, ulong y)
        {
            // X64-NOT: movzx
            
            // X64: sub
            
            // X64-NOT: movzx

            return x - y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ulong UInt64_SubtractWithBorrow(ulong x, ulong y, ulong high, out ulong low)
        {
            // X64: sub
            // X64: sbb
            // ARM64: subs
            // ARM64: sbc
            low = x - y;
            return high - (x < y ? 1UL : 0UL);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static UInt128 UInt128_Subtract(UInt128 x, UInt128 y)
        {
            // X64: sub
            // X64: sbb
            // ARM64: subs
            // ARM64: sbc
            return x - y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Int128 Int128_Negate(Int128 x)
        {
            // X64: neg
            // X64: sbb
            // ARM64: negs
            // ARM64: sbc
            return -x;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int RemainingLength(int length, int start)
        {
            // X64: sub
            // X64-NOT: cmp
            // X64: jb
            // ARM64: subs
            // ARM64-NOT: cmp
            // ARM64: blo
            int remaining = length - start;
            if ((uint)start > (uint)length)
                throw new ArgumentOutOfRangeException(nameof(start));
            return remaining;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ulong SubtractLimb(ulong x, ulong y, ulong borrow, out ulong high)
        {
            ulong difference = x - y;
            ulong first = difference > x ? 1UL : 0UL;
            ulong low = difference - borrow;
            high = first + (low > difference ? 1UL : 0UL);
            return low;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Limbs UInt256_Subtract(Limbs x, Limbs y)
        {
            // X64: sub
            // X64-NOT: setb
            // X64-COUNT-3: sbb
            // ARM64: subs
            // ARM64-COUNT-2: sbcs
            // ARM64: sbc
            ulong a = SubtractLimb(x.A, y.A, 0, out ulong borrow);
            ulong b = SubtractLimb(x.B, y.B, borrow, out borrow);
            ulong c = SubtractLimb(x.C, y.C, borrow, out borrow);
            return (a, b, c, x.D - y.D - borrow);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ulong SubtractLoop(Span<ulong> left, ReadOnlySpan<ulong> right)
        {
            // X64: sbb
            // X64-NOT: setb
            // X64: dec
            // X64: jne
            // X64: setb
            // ARM64: sbcs
            // ARM64-NOT: cset
            // ARM64: cbnz
            // ARM64: cset
            left = left[..right.Length];
            ulong borrow = 0;
            for (int i = 0; i < right.Length; i++)
            {
                ulong diff = SubtractLimb(left[i], right[i], borrow, out borrow);
                left[i] = diff;
            }
            return borrow;
        }

        [Fact]
        public static int TestEntryPoint()
        {
            // Int8
            if (Int8_Subtract(SByte.MinValue, 15) != 113)
                return 0;

            if (Int8_Subtract(15, SByte.MaxValue) != -112)
                return 0;

            // UInt8
            if (UInt8_Subtract(Byte.MinValue, 15) != 241)
                return 0;

            if (UInt8_Subtract(15, Byte.MaxValue) != 16)
                return 0;

            // Int16
            if (Int16_Subtract(Int16.MinValue, 15) != 32753)
                return 0;

            if (Int16_Subtract(15, Int16.MaxValue) != -32752)
                return 0;

            // UInt16
            if (UInt16_Subtract(UInt16.MinValue, 15) != 65521)
                return 0;

            if (UInt16_Subtract(15, UInt16.MaxValue) != 16)
                return 0;

            // Int32
            if (Int32_Subtract(Int32.MinValue, 15) != 2147483633)
                return 0;

            if (Int32_Subtract(15, Int32.MaxValue) != -2147483632)
                return 0;

            // UInt32
            if (UInt32_Subtract(UInt32.MinValue, 15) != 4294967281)
                return 0;

            if (UInt32_Subtract(15, UInt32.MaxValue) != 16)
                return 0;

            // Int64
            if (Int64_Subtract(Int64.MinValue, 15) != 9223372036854775793)
                return 0;

            if (Int64_Subtract(15, Int64.MaxValue) != -9223372036854775792)
                return 0;

            // UInt64
            if (UInt64_Subtract(UInt64.MinValue, 15) != 18446744073709551601)
                return 0;

            if (UInt64_Subtract(15, UInt64.MaxValue) != 16)
                return 0;

            const ulong Max = UInt64.MaxValue;
            Assert.Equal((4UL, Max), (UInt64_SubtractWithBorrow(0, 1, 5, out ulong low), low));
            Assert.Equal((5UL, 0UL), (UInt64_SubtractWithBorrow(1, 1, 5, out low), low));

            Assert.Equal(new UInt128(1, Max), UInt128_Subtract(new UInt128(4, 0), new UInt128(2, 1)));
            Assert.Equal(Int128.NegativeOne, Int128_Negate(1));
            Assert.Equal(new Int128(Max, 0), Int128_Negate(new Int128(1, 0)));
            Assert.Equal((Max, Max - 1, Max, 7UL), UInt256_Subtract((0, 0, 0, 10), (1, 1, 0, 2)));

            Assert.Equal(0, RemainingLength(7, 7));
            Assert.Equal(3, RemainingLength(7, 4));
            Assert.Throws<ArgumentOutOfRangeException>(() => RemainingLength(7, -1));

            Span<ulong> limbs = [0, 0, 2, 0];
            Assert.Equal(1UL, SubtractLoop(limbs, [1, 0, 0, 1]));
            Assert.Equal<ulong>([Max, Max, 1, Max], limbs);
            Assert.Equal(0UL, SubtractLoop(limbs, [1]));
            Assert.Equal(Max - 1, limbs[0]);
            Assert.Equal(0UL, SubtractLoop([], []));

            return 100;
        }
    }
}
