// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using Xunit;

namespace Runtime_135512;

public static unsafe class Runtime_135512
{
    [ConditionalFact(typeof(Sve), nameof(Sve.IsSupported))]
    public static void TestEntryPoint()
    {
        int[] intArr = new int[Vector<int>.Count];
        Vector<int> intOffsets = Vector<int>.Indices * sizeof(int);
        Assert.Equal(Sve.CreateTrueMaskInt32(), GatherInt32(intArr, intOffsets));

        long[] longArr = new long[Vector<long>.Count];
        Vector<long> longOffsets = Vector<long>.Indices * sizeof(long);
        Assert.Equal(Sve.CreateTrueMaskInt64(), GatherInt64(longArr, longOffsets));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Clobber() => Sve.SetFfr(Vector<int>.Zero);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector<int> GatherInt32(int[] arr, Vector<int> offsets)
    {
        Sve.SetFfr(Sve.CreateTrueMaskInt32());
        Clobber();
        fixed (int* p = arr)
        {
            Sve.GatherVectorWithByteOffsetFirstFaulting(Sve.CreateTrueMaskInt32(), p, offsets);
        }

        return Sve.GetFfrInt32();
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector<long> GatherInt64(long[] arr, Vector<long> offsets)
    {
        Sve.SetFfr(Sve.CreateTrueMaskInt64());
        Clobber();
        fixed (long* p = arr)
        {
            Sve.GatherVectorWithByteOffsetFirstFaulting(Sve.CreateTrueMaskInt64(), p, offsets);
        }

        return Sve.GetFfrInt64();
    }
}
