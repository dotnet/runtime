// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public class Runtime_135498
{
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static ulong Count8(byte p) => Sve.Count8BitElements((SveMaskPattern)p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static ulong Count16(byte p) => Sve.Count16BitElements((SveMaskPattern)p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static ulong Count32(byte p) => Sve.Count32BitElements((SveMaskPattern)p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static ulong Count64(byte p) => Sve.Count64BitElements((SveMaskPattern)p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector<byte> MaskByte(byte p) => Sve.CreateTrueMaskByte((SveMaskPattern)p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector<short> MaskInt16(byte p) => Sve.CreateTrueMaskInt16((SveMaskPattern)p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector<int> MaskInt32(byte p) => Sve.CreateTrueMaskInt32((SveMaskPattern)p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector<long> MaskInt64(byte p) => Sve.CreateTrueMaskInt64((SveMaskPattern)p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector<float> MaskSingle(byte p) => Sve.CreateTrueMaskSingle((SveMaskPattern)p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector<double> MaskDouble(byte p) => Sve.CreateTrueMaskDouble((SveMaskPattern)p);

    [ConditionalTheory(typeof(Sve), nameof(Sve.IsSupported))]
    [InlineData((byte)32)]
    [InlineData((byte)255)]
    public static void TestEntryPoint(byte pattern)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Count8(pattern));
        Assert.Throws<ArgumentOutOfRangeException>(() => Count16(pattern));
        Assert.Throws<ArgumentOutOfRangeException>(() => Count32(pattern));
        Assert.Throws<ArgumentOutOfRangeException>(() => Count64(pattern));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaskByte(pattern));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaskInt16(pattern));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaskInt32(pattern));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaskInt64(pattern));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaskSingle(pattern));
        Assert.Throws<ArgumentOutOfRangeException>(() => MaskDouble(pattern));
    }
}
