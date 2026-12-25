// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public class Runtime_135500
{
    [ConditionalFact(typeof(Sve), nameof(Sve.IsSupported))]
    public static void TestEntryPoint()
    {
        Vector<byte> mask = Sve.CreateTrueMaskByte();
        Assert.Equal(0UL, Dec64(0UL, mask));
        Assert.Equal(0UL, Dec32(0U, mask));
        Assert.Equal(ulong.MaxValue, Inc64(ulong.MaxValue, mask));
        Assert.Equal((ulong)uint.MaxValue, Inc32(uint.MaxValue, mask));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong Dec64(ulong x, Vector<byte> m) => Sve.SaturatingDecrementByActiveElementCount(x, m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong Dec32(uint x, Vector<byte> m) => Sve.SaturatingDecrementByActiveElementCount(x, m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong Inc64(ulong x, Vector<byte> m) => Sve.SaturatingIncrementByActiveElementCount(x, m);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong Inc32(uint x, Vector<byte> m) => Sve.SaturatingIncrementByActiveElementCount(x, m);
}
