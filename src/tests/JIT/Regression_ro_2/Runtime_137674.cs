// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class Runtime_137674
{
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int Test(ReadOnlySpan<int> span, ReadOnlySpan<int> repl)
    {
        int i = 0;
        int sum = 0;
        while (true)
        {
            if (span.Length - i < 0)
            {
                sum += 100;
            }

            if (i >= span.Length)
            {
                return sum;
            }

            sum += span[i];
            i++;
            span = repl;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int TestArray(int[] array, int[] repl)
    {
        int i = 0;
        int sum = 0;
        while (true)
        {
            if (array.Length - i < 0)
            {
                sum += 100;
            }

            if (i >= array.Length)
            {
                return sum;
            }

            sum += array[i];
            i++;
            array = repl;
        }
    }

    private static int[] s_array;
    private static int[] s_repl;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int TestStatic()
    {
        int i = 0;
        int sum = 0;
        while (true)
        {
            int[] array = s_array;
            if (array.Length - i < 0)
            {
                sum += 100;
            }

            if (i >= array.Length)
            {
                return sum;
            }

            sum += array[i];
            i++;
            s_array = s_repl;
        }
    }

    // "A" and "B" both enter the cycle, so it is irreducible.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int TestIrreducible(ReadOnlySpan<int> span, ReadOnlySpan<int> repl, bool enterAtB)
    {
        int i = 0;
        int sum = 0;
        if (enterAtB)
        {
            goto B;
        }

    A:
        sum += 1;
    B:
        if (span.Length - i < 0)
        {
            sum += 100;
        }

        if (i >= span.Length)
        {
            return sum;
        }

        sum += span[i];
        i++;
        span = repl;
        goto A;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int TestIrreducibleArray(int[] array, int[] repl, bool enterAtB)
    {
        int i = 0;
        int sum = 0;
        if (enterAtB)
        {
            goto B;
        }

    A:
        sum += 1;
    B:
        if (array.Length - i < 0)
        {
            sum += 100;
        }

        if (i >= array.Length)
        {
            return sum;
        }

        sum += array[i];
        i++;
        array = repl;
        goto A;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int TestUnsigned(ReadOnlySpan<int> span, ReadOnlySpan<int> repl)
    {
        int i = 0;
        int sum = 0;
        while (true)
        {
            if ((uint)i > (uint)span.Length)
            {
                sum += 100;
            }

            if (i >= span.Length)
            {
                return sum;
            }

            sum += span[i];
            i++;
            span = repl;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int TestSlice(ReadOnlySpan<int> span, ReadOnlySpan<int> repl)
    {
        int i = 0;
        int sum = 0;
        while (true)
        {
            try
            {
                sum += span.Slice(i).Length;
            }
            catch (ArgumentOutOfRangeException)
            {
                sum += 100;
            }

            if (i >= span.Length)
            {
                return sum;
            }

            sum += span[i];
            i++;
            span = repl;
        }
    }

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal(105, Test(new int[] { 5 }, new int[0]));
        Assert.Equal(105, TestArray(new int[] { 5 }, new int[0]));
        Assert.Equal(5, TestArray(new int[] { 5 }, new int[1]));
        Assert.Equal(0, TestArray(new int[0], new int[1]));

        s_array = new int[] { 5 };
        s_repl = new int[0];
        Assert.Equal(105, TestStatic());

        Assert.Equal(107, TestIrreducible(new int[] { 5 }, new int[0], false));
        Assert.Equal(106, TestIrreducible(new int[] { 5 }, new int[0], true));
        Assert.Equal(107, TestIrreducibleArray(new int[] { 5 }, new int[0], false));
        Assert.Equal(106, TestIrreducibleArray(new int[] { 5 }, new int[0], true));

        Assert.Equal(105, TestUnsigned(new int[] { 5 }, new int[0]));
        Assert.Equal(106, TestSlice(new int[] { 5 }, new int[0]));
    }
}
