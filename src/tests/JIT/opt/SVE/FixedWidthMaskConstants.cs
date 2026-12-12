// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public class FixedWidthMaskConstants
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<int> SelectZero() =>
        Sve.ConditionalSelect(Vector<int>.Zero, new Vector<int>(11), new Vector<int>(22));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<int> SelectNonzero() =>
        Sve.ConditionalSelect(new Vector<int>(1), new Vector<int>(11), new Vector<int>(22));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<int> SelectMixed() =>
        Sve.ConditionalSelect(Vector128.Create(0, 1, int.MinValue, -1).AsVector(),
                              new Vector<int>(11), new Vector<int>(22));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<int> ExpandTrue() => Sve.CompareEqual(Vector<int>.Zero, Vector<int>.Zero);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<int> ExpandFalse() => Sve.CompareEqual(Vector<int>.Zero, new Vector<int>(1));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<int> SelectReinterpretedTrueMask() =>
        Sve.ConditionalSelect((Vector<int>)Sve.CreateTrueMaskInt64(), new Vector<int>(11), new Vector<int>(22));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<byte> ReinterpretTrueMask() => (Vector<byte>)Sve.CreateTrueMaskInt64();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<byte> ReinterpretFalseMask() => (Vector<byte>)Sve.CreateFalseMaskInt64();

    [Fact]
    public static void TestEntryPoint()
    {
        if (!Sve.IsSupported)
        {
            return;
        }

        Vector<int> zero = SelectZero();
        Vector<int> nonzero = SelectNonzero();
        Vector<int> allTrue = ExpandTrue();
        Vector<int> allFalse = ExpandFalse();
        Vector<int> reinterpreted = SelectReinterpretedTrueMask();
        for (int i = 0; i < Vector<int>.Count; i++)
        {
            Assert.Equal(22, zero[i]);
            Assert.Equal(11, nonzero[i]);
            Assert.Equal(-1, allTrue[i]);
            Assert.Equal(0, allFalse[i]);
            Assert.Equal(11, reinterpreted[i]);
        }

        Vector<byte> trueBytes = ReinterpretTrueMask();
        Vector<byte> falseBytes = ReinterpretFalseMask();
        for (int i = 0; i < Vector<byte>.Count; i++)
        {
            Assert.Equal(byte.MaxValue, trueBytes[i]);
            Assert.Equal((byte)0, falseBytes[i]);
        }

        Vector<int> mixed = SelectMixed();
        Assert.Equal(22, mixed[0]);
        Assert.Equal(11, mixed[1]);
        Assert.Equal(11, mixed[2]);
        Assert.Equal(11, mixed[3]);
    }
}
