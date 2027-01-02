// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public unsafe class Runtime_138386
{
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static (Vector128<byte>, Vector128<byte>) Load128x2(Vector128<byte> a, Vector128<byte> b, byte idx, byte* p)
        => AdvSimd.Arm64.LoadAndInsertScalar((a, b), idx, p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static (Vector128<byte>, Vector128<byte>, Vector128<byte>) Load128x3(Vector128<byte> a, Vector128<byte> b, Vector128<byte> c, byte idx, byte* p)
        => AdvSimd.Arm64.LoadAndInsertScalar((a, b, c), idx, p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static (Vector128<byte>, Vector128<byte>, Vector128<byte>, Vector128<byte>) Load128x4(Vector128<byte> a, Vector128<byte> b, Vector128<byte> c, Vector128<byte> d, byte idx, byte* p)
        => AdvSimd.Arm64.LoadAndInsertScalar((a, b, c, d), idx, p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static (Vector128<double>, Vector128<double>) Load128x2Double(Vector128<double> a, Vector128<double> b, byte idx, double* p)
        => AdvSimd.Arm64.LoadAndInsertScalar((a, b), idx, p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static (Vector64<byte>, Vector64<byte>) Load64x2(Vector64<byte> a, Vector64<byte> b, byte idx, byte* p)
        => AdvSimd.LoadAndInsertScalar((a, b), idx, p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static (Vector64<byte>, Vector64<byte>, Vector64<byte>) Load64x3(Vector64<byte> a, Vector64<byte> b, Vector64<byte> c, byte idx, byte* p)
        => AdvSimd.LoadAndInsertScalar((a, b, c), idx, p);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static (Vector64<byte>, Vector64<byte>, Vector64<byte>, Vector64<byte>) Load64x4(Vector64<byte> a, Vector64<byte> b, Vector64<byte> c, Vector64<byte> d, byte idx, byte* p)
        => AdvSimd.LoadAndInsertScalar((a, b, c, d), idx, p);

    [ConditionalTheory(typeof(AdvSimd.Arm64), nameof(AdvSimd.Arm64.IsSupported))]
    [InlineData((byte)16)]
    [InlineData((byte)40)]
    [InlineData((byte)255)]
    public static void TestVector128ByteOutOfRange(byte idx)
    {
        byte[] data = new byte[32];

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            fixed (byte* p = data)
            {
                Load128x2(Vector128<byte>.Zero, Vector128<byte>.Zero, idx, p);
            }
        });

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            fixed (byte* p = data)
            {
                Load128x3(Vector128<byte>.Zero, Vector128<byte>.Zero, Vector128<byte>.Zero, idx, p);
            }
        });

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            fixed (byte* p = data)
            {
                Load128x4(Vector128<byte>.Zero, Vector128<byte>.Zero, Vector128<byte>.Zero, Vector128<byte>.Zero, idx, p);
            }
        });
    }

    [ConditionalTheory(typeof(AdvSimd.Arm64), nameof(AdvSimd.Arm64.IsSupported))]
    [InlineData((byte)2)]
    [InlineData((byte)255)]
    public static void TestVector128DoubleOutOfRange(byte idx)
    {
        double[] data = new double[4];

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            fixed (double* p = data)
            {
                Load128x2Double(Vector128<double>.Zero, Vector128<double>.Zero, idx, p);
            }
        });
    }

    [ConditionalTheory(typeof(AdvSimd), nameof(AdvSimd.IsSupported))]
    [InlineData((byte)8)]
    [InlineData((byte)16)]
    [InlineData((byte)255)]
    public static void TestVector64ByteOutOfRange(byte idx)
    {
        byte[] data = new byte[32];

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            fixed (byte* p = data)
            {
                Load64x2(Vector64<byte>.Zero, Vector64<byte>.Zero, idx, p);
            }
        });

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            fixed (byte* p = data)
            {
                Load64x3(Vector64<byte>.Zero, Vector64<byte>.Zero, Vector64<byte>.Zero, idx, p);
            }
        });

        Assert.Throws<ArgumentOutOfRangeException>(() =>
        {
            fixed (byte* p = data)
            {
                Load64x4(Vector64<byte>.Zero, Vector64<byte>.Zero, Vector64<byte>.Zero, Vector64<byte>.Zero, idx, p);
            }
        });
    }
}
