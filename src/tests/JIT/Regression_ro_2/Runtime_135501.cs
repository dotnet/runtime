// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public static unsafe class Runtime_135501
{
    private class Holder
    {
        public (Vector<byte>, Vector<byte>) Table;
        public (Vector128<byte>, Vector128<byte>) Table128;
        public double Value;
    }

    [ConditionalFact(typeof(Sve), nameof(Sve.IsSupported))]
    public static void TestEntryPoint()
    {
        Assert.Throws<IndexOutOfRangeException>(() => Test(new Vector<byte>[1], 5, null, new byte[64]));
    }

    [ConditionalFact(typeof(AdvSimd.Arm64), nameof(AdvSimd.Arm64.IsSupported))]
    public static void TestAdvSimdStore()
    {
        Assert.Throws<IndexOutOfRangeException>(() => AdvSimdStore(new nint[1], 5, null));
    }

    [ConditionalFact(typeof(AdvSimd.Arm64), nameof(AdvSimd.Arm64.IsSupported))]
    public static void TestAdvSimdStoreVectorAndZip()
    {
        Assert.Throws<IndexOutOfRangeException>(() => AdvSimdStoreVectorAndZip(new nint[1], 5, null));
    }

    [ConditionalFact(typeof(AdvSimd.Arm64), nameof(AdvSimd.Arm64.IsSupported))]
    public static void TestAdvSimdStoreSelectedScalar()
    {
        Assert.Throws<IndexOutOfRangeException>(() => AdvSimdStoreSelectedScalar(new nint[1], 5, null));
    }

    [ConditionalFact(typeof(AdvSimd.Arm64), nameof(AdvSimd.Arm64.IsSupported))]
    public static void TestAdvSimdLoadAndInsertScalar()
    {
        Assert.Throws<IndexOutOfRangeException>(() => AdvSimdLoadAndInsertScalar(new int[1], 5, null, new byte[64]));
    }

    [ConditionalFact(typeof(AdvSimd.Arm64), nameof(AdvSimd.Arm64.IsSupported))]
    public static void TestAdvSimdVectorTableLookup()
    {
        Assert.Throws<IndexOutOfRangeException>(() => AdvSimdVectorTableLookup(new int[1], 5, null));
    }

    [ConditionalFact(typeof(AdvSimd), nameof(AdvSimd.IsSupported))]
    public static void TestAdvSimdVectorTableLookupExtension()
    {
        Assert.Throws<IndexOutOfRangeException>(() => AdvSimdVectorTableLookupExtension(new Vector64<byte>[1], 5, null));
    }

    [Fact]
    public static void TestMinNumber()
    {
        Assert.Throws<IndexOutOfRangeException>(() => MinNumber(new int[1], 5, null));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void Test(Vector<byte>[] masks, int i, Holder h, byte[] buf)
    {
        fixed (byte* p = buf)
        {
            Sve.StoreAndZip(masks[i], p, h.Table);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void AdvSimdStore(nint[] addrs, int i, Holder h)
    {
        AdvSimd.Arm64.Store((byte*)addrs[i], h.Table128);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void AdvSimdStoreVectorAndZip(nint[] addrs, int i, Holder h)
    {
        AdvSimd.Arm64.StoreVectorAndZip((byte*)addrs[i], h.Table128);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void AdvSimdStoreSelectedScalar(nint[] addrs, int i, Holder h)
    {
        AdvSimd.Arm64.StoreSelectedScalar((byte*)addrs[i], h.Table128, 0);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void AdvSimdLoadAndInsertScalar(int[] arr, int i, Holder h, byte[] buf)
    {
        fixed (byte* p = buf)
        {
            Consume(arr[i], AdvSimd.Arm64.LoadAndInsertScalar(h.Table128, 0, p));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void AdvSimdVectorTableLookup(int[] arr, int i, Holder h)
    {
        Consume(arr[i], AdvSimd.Arm64.VectorTableLookup(h.Table128, Vector128<byte>.Zero));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector64<byte> AdvSimdVectorTableLookupExtension(Vector64<byte>[] defaults, int i, Holder h)
    {
        return AdvSimd.VectorTableLookupExtension(defaults[i], h.Table128, Vector64<byte>.Zero);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void MinNumber(int[] arr, int i, Holder h)
    {
        Consume(arr[i], double.MinNumber(1.0, h.Value));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Consume<T>(int first, T second)
    {
    }
}
