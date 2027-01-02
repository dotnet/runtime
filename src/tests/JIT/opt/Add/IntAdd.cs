// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;
using Limbs = (ulong A, ulong B, ulong C, ulong D);

namespace CodeGenTests
{
    public static class IntAdd
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        static sbyte Int8_Add(sbyte x, sbyte y)
        {
            // X64-NOT: movsx

            // X64:      add
            // X64-NEXT: movsx

            return (sbyte)(x + y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static byte UInt8_Add(byte x, byte y)
        {
            // X64-NOT: movzx

            // X64:      add
            // X64-NEXT: movzx

            return (byte)(x + y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static short Int16_Add(short x, short y)
        {
            // X64-NOT: movsx

            // X64:      add
            // X64-NEXT: movsx

            // X64-NOT: cwde

            return (short)(x + y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ushort UInt16_Add(ushort x, ushort y)
        {
            // X64-NOT: movzx

            // X64:      add
            // X64-NEXT: movzx

            return (ushort)(x + y);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Int32_Add(int x, int y)
        {
            // X64: lea

            return x + y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static uint UInt32_Add(uint x, uint y)
        {
            // X64: lea

            return x + y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long Int64_Add(long x, long y)
        {
            // X64: lea

            return x + y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ulong UInt64_Add(ulong x, ulong y)
        {
            // X64: lea

            return x + y;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static uint UInt32_IncrementWithCarry(uint x, uint high, out uint low)
        {
            // X64: add
            // X64: adc
            // ARM64: adds
            // ARM64: adc
            uint sum = x + 1;
            high += sum < x ? 1u : 0u;
            low = sum;
            return high;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static UInt128 UInt128_Add(UInt128 x, UInt128 y)
        {
            // X64: add
            // X64: adc
            // ARM64: adds
            // ARM64: adc
            return x + y;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ulong AddLimb(ulong x, ulong y, ulong carry, out ulong high)
        {
            ulong sum = x + y;
            ulong first = sum < x ? 1UL : 0UL;
            ulong low = sum + carry;
            high = first + (low < sum ? 1UL : 0UL);
            return low;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (ulong, ulong, ulong) UInt128_AddWithCarry(UInt128 x, UInt128 y, ulong carry)
        {
            ulong low = AddLimb((ulong)x, (ulong)y, carry, out carry);
            ulong high = AddLimb((ulong)(x >> 64), (ulong)(y >> 64), carry, out carry);
            return (low, high, carry);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Limbs UInt256_Add(Limbs x, Limbs y)
        {
            // X64: add
            // X64-NOT: setb
            // X64-COUNT-3: adc
            // ARM64: adds
            // ARM64-COUNT-2: adcs
            // ARM64: adc
            ulong a = AddLimb(x.A, y.A, 0, out ulong carry);
            ulong b = AddLimb(x.B, y.B, carry, out carry);
            ulong c = AddLimb(x.C, y.C, carry, out carry);
            return (a, b, c, x.D + y.D + carry);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ulong AddLoop(Span<ulong> left, ReadOnlySpan<ulong> right)
        {
            // X64: adc
            // X64-NOT: setb
            // X64: dec
            // X64: jne
            // X64: setb
            // ARM64: adcs
            // ARM64-NOT: cset
            // ARM64: cbnz
            // ARM64: cset
            left = left[..right.Length];
            ulong carry = 1;
            for (int i = 0; i < right.Length; i++)
            {
                ulong sum = AddLimb(left[i], right[i], carry, out carry);
                left[i] = sum;
            }
            return carry;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ChangeOperand(ref ulong x, ulong mask) => x ^= mask;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ulong UInt64_CarryAcrossCall(ulong x, ulong y, ulong mask)
        {
            ulong sum = x + y;
            ulong carry = sum < x ? 1UL : 0UL;
            ChangeOperand(ref x, mask);
            return x + carry + (sum < x ? 1UL : 0UL);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static ulong UInt64_MultiplyAdd(ulong x, ulong y, ulong multiplier, ulong carry, ref ulong low, ref ulong high)
        {
            // X64: {{mulx? |call .*BigMul}}
            // X64: adc
            // X64: {{mulx? |call .*BigMul}}
            // X64: adc
            // ARM64: adds
            // ARM64: adc
            UInt128 p0 = Math.BigMul(x, multiplier) + low + carry;
            low = (ulong)p0;
            UInt128 p1 = Math.BigMul(y, multiplier) + high + (ulong)(p0 >> 64);
            high = (ulong)p1;
            return (ulong)(p1 >> 64);
        }

        [Fact]
        public static int TestEntryPoint()
        {
            // Int8
            if (Int8_Add(SByte.MaxValue, 15) != -114)
                return 0;

            if (Int8_Add(15, SByte.MaxValue) != -114)
                return 0;

            // UInt8
            if (UInt8_Add(Byte.MaxValue, 15) != 14)
                return 0;

            if (UInt8_Add(15, Byte.MaxValue) != 14)
                return 0;

            // Int16
            if (Int16_Add(Int16.MaxValue, 15) != -32754)
                return 0;

            if (Int16_Add(15, Int16.MaxValue) != -32754)
                return 0;

            // UInt16
            if (UInt16_Add(UInt16.MaxValue, 15) != 14)
                return 0;

            if (UInt16_Add(15, UInt16.MaxValue) != 14)
                return 0;

            // Int32
            if (Int32_Add(Int32.MaxValue, 15) != -2147483634)
                return 0;

            if (Int32_Add(15, Int32.MaxValue) != -2147483634)
                return 0;

            // UInt32
            if (UInt32_Add(UInt32.MaxValue, 15) != 14)
                return 0;

            if (UInt32_Add(15, UInt32.MaxValue) != 14)
                return 0;

            // Int64
            if (Int64_Add(Int64.MaxValue, 15) != -9223372036854775794)
                return 0;

            if (Int64_Add(15, Int64.MaxValue) != -9223372036854775794)
                return 0;

            // UInt64
            if (UInt64_Add(UInt64.MaxValue, 15) != 14)
                return 0;

            if (UInt64_Add(15, UInt64.MaxValue) != 14)
                return 0;

            Assert.Equal((8u, 0u), (UInt32_IncrementWithCarry(UInt32.MaxValue, 7, out uint low), low));
            Assert.Equal((7u, 1u), (UInt32_IncrementWithCarry(0, 7, out low), low));

            const ulong Max = UInt64.MaxValue;
            Assert.Equal(new UInt128(4, 0), UInt128_Add(new UInt128(1, Max), new UInt128(2, 1)));

            // A full-width input can carry out of both additions.
            Assert.Equal((Max - 2, 0UL, 2UL), UInt128_AddWithCarry(UInt128.MaxValue, UInt128.MaxValue, Max));
            Assert.Equal((0UL, Max, 0UL, 11UL), UInt256_Add((Max, Max, 0, 6), (1, Max, Max, 4)));

            Span<ulong> limbs = [Max, Max, 1, Max];
            Assert.Equal(1UL, AddLoop(limbs, [0, 0, 0, 1]));
            Assert.Equal<ulong>([0, 0, 2, 0], limbs);
            Assert.Equal(0UL, AddLoop(limbs, [0]));
            Assert.Equal(1UL, limbs[0]);
            Assert.Equal(1UL, AddLoop([], []));

            Assert.Equal(1UL, UInt64_CarryAcrossCall(Max, 1, Max));
            Assert.Equal(3UL, UInt64_CarryAcrossCall(0, 1, 2));

            // Both additions produce a carry.
            ulong lo = Max, hi = Max;
            Assert.Equal((Max - 1, 2UL, Max), (UInt64_MultiplyAdd(Max - 1, Max, Max - 1, Max, ref lo, ref hi), lo, hi));

            // Only the second addition carries.
            lo = hi = 0;
            Assert.Equal((2UL, 1UL, Max - 3), (UInt64_MultiplyAdd(Max, 2, Max, 0, ref lo, ref hi), lo, hi));

            // The second addend must see the first store.
            lo = 5;
            Assert.Equal((0UL, 26UL), (UInt64_MultiplyAdd(3, 4, 2, 7, ref lo, ref lo), lo));

            return 100;
        }
    }
}
