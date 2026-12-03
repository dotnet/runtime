// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Runtime_136559;

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class Runtime_136559
{
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int TwoArraysOneBasedSubtracted(int[] a, int[] b)
    {
        int sum = 0;
        for (int i = 1; i <= b.Length; i++)
        {
            sum += a[i - 1];
            sum += b[i - 1];
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int DecrementingSubtracted(int[] b)
    {
        int sum = 0;
        for (int i = b.Length; i != -2; i--)
        {
            if (i <= b.Length)
            {
                sum += b[i - 1];
            }
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int ZeroBasedSubtracted(int[] b)
    {
        int sum = 0;
        for (int i = 0; i <= b.Length; i++)
        {
            sum += b[i - 1];
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int OneBasedMinusTwo(int[] b)
    {
        int sum = 0;
        for (int i = 1; i <= b.Length; i++)
        {
            sum += b[i - 2];
        }
        return sum;
    }

    [Fact]
    public static void TestEntryPoint()
    {
        int[] x = [1, 2, 3];
        Assert.Equal(12, TwoArraysOneBasedSubtracted(x, x));
        Assert.Equal(0, TwoArraysOneBasedSubtracted([], []));

        Assert.Throws<IndexOutOfRangeException>(() => TwoArraysOneBasedSubtracted([1], x));
        Assert.Throws<IndexOutOfRangeException>(() => DecrementingSubtracted(x));
        Assert.Throws<IndexOutOfRangeException>(() => ZeroBasedSubtracted(x));
        Assert.Throws<IndexOutOfRangeException>(() => OneBasedMinusTwo(x));
    }
}
