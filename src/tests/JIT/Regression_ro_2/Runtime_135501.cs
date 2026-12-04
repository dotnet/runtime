// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public static unsafe class Runtime_135501
{
    private class Holder
    {
        public (Vector<byte>, Vector<byte>) Table;
    }

    [ConditionalFact(typeof(Sve), nameof(Sve.IsSupported))]
    public static void TestEntryPoint()
    {
        Assert.Throws<IndexOutOfRangeException>(() => Test(new Vector<byte>[1], 5, null, new byte[64]));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void Test(Vector<byte>[] masks, int i, Holder h, byte[] buf)
    {
        fixed (byte* p = buf)
        {
            Sve.StoreAndZip(masks[i], p, h.Table);
        }
    }
}
