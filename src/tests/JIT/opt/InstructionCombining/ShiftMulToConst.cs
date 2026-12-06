// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public static class ShiftMulToConst
{
    private const ulong Prime = 889523592379UL;
    private static int s_calls;

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal(unchecked(ulong.MaxValue * (Prime << 24)), Hash(ulong.MaxValue));
        Assert.Equal(unchecked(ulong.MaxValue * (Prime << 24)), HashCommuted(ulong.MaxValue));
        Assert.Equal(-88, MultiplyInt(-1));
        Assert.Equal(0x80000008u, MultiplyUInt(1));
        Assert.Equal(0, MultiplyToZero());
        Assert.Equal(1, s_calls);
        Assert.Equal(176L, MultiplyLongImmediate(2));
        Assert.Equal(0x1600000000L, MultiplyLongWide(2));
        Assert.Throws<OverflowException>(() => MultiplyChecked(1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong Hash(ulong x)
    {
        // X64-NOT: shl
        // X64: mov {{r[a-z0-9]+}}, 0xD1FFAB1E
        // X64-NOT: shl
        // X64: imul
        // X64-NOT: shl
        return unchecked((x << 24) * Prime);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong HashCommuted(ulong x)
    {
        // X64-NOT: shl
        // X64: mov {{r[a-z0-9]+}}, 0xD1FFAB1E
        // X64-NOT: shl
        // X64: imul
        // X64-NOT: shl
        return unchecked(Prime * (x << 24));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int MultiplyInt(int x)
    {
        // X64-NOT: shl
        // X64: imul {{.*}}, 88
        // X64-NOT: shl
        return unchecked((x << 35) * 11);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static uint MultiplyUInt(uint x) => unchecked((x << -29) * 0x30000001u);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CountCall()
    {
        s_calls++;
        return 3;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int MultiplyToZero() => unchecked((CountCall() << 30) * 4);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MultiplyLongImmediate(long x)
    {
        // X64-NOT: shl
        // X64: imul {{.*}}, 88
        // X64-NOT: shl
        return unchecked((x << 67) * 11L);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MultiplyLongWide(long x)
    {
        // X64: shl
        // X64: imul {{.*}}, 11
        return unchecked((x << 32) * 11L);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int MultiplyChecked(int x) => checked((x << 30) * 4);
}
