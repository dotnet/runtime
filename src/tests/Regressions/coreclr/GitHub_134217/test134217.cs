// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Xunit;

// On Unix x64, a struct that needs both an integer and a floating point register is passed on the stack to the delegate
// when the delegate object takes the last integer register, but in registers to a static target. The shuffle thunk then
// has to move the floating point arguments too.
public class Test134217
{
    public struct DoubleLong
    {
        public double D;
        public long L;
    }

    public struct FloatFloatInt
    {
        public float F1;
        public float F2;
        public int I;
    }

    public struct Float
    {
        public float F;
    }

    private delegate void CycleDelegate(long l1, long l2, long l3, long l4, long l5, DoubleLong s,
        double d1, double d2, double d3, double d4, double d5, double d6, double d7, double d8);

    private delegate void ShortCycleDelegate(double d1, double d2, double d3, double d4, double d5, double d6, double d7,
        long l1, long l2, long l3, long l4, long l5, DoubleLong s, double d8);

    private delegate void MixedSizesDelegate(int i1, int i2, int i3, int i4, int i5, FloatFloatInt s, Float f);

    // stack[0] -> xmm0 -> xmm1 -> ... -> xmm7 -> stack[0]
    [Fact]
    public static void FloatingPointRegistersInCycle()
    {
        CycleDelegate del = CycleTarget;
        del(1, 2, 3, 4, 5, new DoubleLong { D = 6.5, L = 7 }, 8.5, 9.5, 10.5, 11.5, 12.5, 13.5, 14.5, 15.5);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CycleTarget(long l1, long l2, long l3, long l4, long l5, DoubleLong s,
        double d1, double d2, double d3, double d4, double d5, double d6, double d7, double d8)
    {
        Assert.Equal((1, 2, 3, 4, 5), (l1, l2, l3, l4, l5));
        Assert.Equal((6.5, 7), (s.D, s.L));
        Assert.Equal((8.5, 9.5, 10.5, 11.5), (d1, d2, d3, d4));
        Assert.Equal((12.5, 13.5, 14.5, 15.5), (d5, d6, d7, d8));
    }

    // stack[0] -> xmm7 -> stack[0]
    [Fact]
    public static void LastFloatingPointRegisterInCycle()
    {
        ShortCycleDelegate del = ShortCycleTarget;
        del(1.5, 2.5, 3.5, 4.5, 5.5, 6.5, 7.5, 8, 9, 10, 11, 12, new DoubleLong { D = 13.5, L = 14 }, 15.5);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ShortCycleTarget(double d1, double d2, double d3, double d4, double d5, double d6, double d7,
        long l1, long l2, long l3, long l4, long l5, DoubleLong s, double d8)
    {
        Assert.Equal((1.5, 2.5, 3.5, 4.5, 5.5, 6.5, 7.5), (d1, d2, d3, d4, d5, d6, d7));
        Assert.Equal((8, 9, 10, 11, 12), (l1, l2, l3, l4, l5));
        Assert.Equal((13.5, 14), (s.D, s.L));
        Assert.Equal(15.5, d8);
    }

    // xmm0 holds the 4 bytes of f before the shuffle and the 8 bytes of s.F1 and s.F2 after it.
    [Fact]
    public static void FloatingPointRegisterWithDifferentSizes()
    {
        MixedSizesDelegate del = MixedSizesTarget;
        del(1, 2, 3, 4, 5, new FloatFloatInt { F1 = 6.5f, F2 = 7.5f, I = 8 }, new Float { F = 9.5f });
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MixedSizesTarget(int i1, int i2, int i3, int i4, int i5, FloatFloatInt s, Float f)
    {
        Assert.Equal((1, 2, 3, 4, 5), (i1, i2, i3, i4, i5));
        Assert.Equal((6.5f, 7.5f, 8), (s.F1, s.F2, s.I));
        Assert.Equal(9.5f, f.F);
    }
}
