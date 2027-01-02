// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public class Runtime_135510
{
    [ConditionalFact(typeof(Sve), nameof(Sve.IsSupported))]
    public static void TestEntryPoint()
    {
        byte[] thresholds = [10, 1, 2, 3, 4, 5, 6, 7, 3];
        Vector<byte> actual = Test(Vector<byte>.Indices, Vector.Create((byte)100), thresholds);

        for (int i = 0; i < Vector<byte>.Count; i++)
        {
            byte value = (byte)i;
            byte expected = value > thresholds[8] ? value : (byte)100;

            expected = value > thresholds[0] ? (byte)100 : expected;
            expected = value > thresholds[1] ? expected : (byte)100;
            expected = value > thresholds[2] ? (byte)100 : expected;
            expected = value > thresholds[3] ? expected : (byte)100;
            expected = value > thresholds[4] ? (byte)100 : expected;
            expected = value > thresholds[5] ? expected : (byte)100;
            expected = value > thresholds[6] ? (byte)100 : expected;
            expected = value > thresholds[7] ? expected : (byte)100;

            Assert.Equal(expected, actual[i]);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector<byte> Test(Vector<byte> v, Vector<byte> w, byte[] t)
    {
        Vector<byte> m0 = Sve.CompareGreaterThan(v, Vector.Create(t[0]));
        Vector<byte> m1 = Sve.CompareGreaterThan(v, Vector.Create(t[1]));
        Vector<byte> m2 = Sve.CompareGreaterThan(v, Vector.Create(t[2]));
        Vector<byte> m3 = Sve.CompareGreaterThan(v, Vector.Create(t[3]));
        Vector<byte> m4 = Sve.CompareGreaterThan(v, Vector.Create(t[4]));
        Vector<byte> m5 = Sve.CompareGreaterThan(v, Vector.Create(t[5]));
        Vector<byte> m6 = Sve.CompareGreaterThan(v, Vector.Create(t[6]));
        Vector<byte> m7 = Sve.CompareGreaterThan(v, Vector.Create(t[7]));
        Vector<byte> m8 = Sve.CompareGreaterThan(v, Vector.Create(t[8]));
        Vector<byte> r = Sve.ConditionalSelect(m8, v, w);
        r = Sve.ConditionalSelect(m0, w, r);
        r = Sve.ConditionalSelect(m1, r, w);
        r = Sve.ConditionalSelect(m2, r, w);
        r = Sve.ConditionalSelect(m3, r, w);
        r = Sve.ConditionalSelect(m4, w, r);
        r = Sve.ConditionalSelect(m5, r, w);
        r = Sve.ConditionalSelect(m6, w, r);
        r = Sve.ConditionalSelect(m7, r, w);
        return r;
    }
}
