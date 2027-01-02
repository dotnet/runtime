// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

// x64, Arm64, LoongArch64 and RISC-V64 shifts read only the low 5 (int) or 6 (long) bits of the
// count, so "x << (64 - n)" is the same as "x << -n". The JIT drops an add or subtract of a
// multiple of the bit size from a shift count. The checks cover the generated code, and the test
// compares every method with the C# result for counts on both sides of the bit size.

public static class ShiftCountWrap
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    static ulong LeftLong(ulong x, int n)
    {
        //X64-NOT: add
        //ARM64-NOT: add
        return x << (64 - n);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static ulong RightLong(ulong x, int n)
    {
        //X64-NOT: add
        //ARM64-NOT: add
        return x >> (64 - n);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static long ArithmeticRightLong(long x, int n)
    {
        //X64-NOT: add
        //ARM64-NOT: add
        return x >> (64 - n);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static uint LeftInt(uint x, int n)
    {
        //X64-NOT: add
        //ARM64-NOT: add
        return x << (32 - n);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static uint RightIntWrapped(uint x, int n)
    {
        //X64-NOT: add
        //ARM64-NOT: add
        return x >> (n + 64);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static ulong LeftLongMinus128(ulong x, int n)
    {
        //X64-NOT: add
        //ARM64-NOT: add
        return x << (n - 128);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static ulong KeepsAdd(ulong x, int n)
    {
        // 32 is not a multiple of 64, so the add stays.
        //X64: add {{[a-z0-9]+}}, 32
        return x << (n + 32);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static ulong Rotate(ulong x, int n)
    {
        // Rotation is still recognized.
        //X64: rol
        //ARM64: ror
        return (x << n) | (x >> (64 - n));
    }

    [Fact]
    public static void TestEntryPoint()
    {
        const ulong value = 0x0123_4567_89AB_CDEF;

        for (int n = -70; n <= 140; n++)
        {
            Assert.Equal(value << (64 - n), LeftLong(value, n));
            Assert.Equal(value >> (64 - n), RightLong(value, n));
            Assert.Equal(unchecked((long)value | long.MinValue) >> (64 - n), ArithmeticRightLong(unchecked((long)value | long.MinValue), n));
            Assert.Equal(0x89AB_CDEFu << (32 - n), LeftInt(0x89AB_CDEFu, n));
            Assert.Equal(0x89AB_CDEFu >> (n + 64), RightIntWrapped(0x89AB_CDEFu, n));
            Assert.Equal(value << (n - 128), LeftLongMinus128(value, n));
            Assert.Equal(value << (n + 32), KeepsAdd(value, n));
            Assert.Equal(ulong.RotateLeft(value, n), Rotate(value, n));
        }
    }
}
