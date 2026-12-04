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
}
