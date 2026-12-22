// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

// Value numbering gives equivalent loop header phis the same value number, and
// redundant branch opts can reason about a loop header compare along a back edge.
// A value flowing around the back edge describes the previous iteration, so these
// must not be confused with the same values in the current iteration.
public class LoopHeaderPhis
{
    [Fact]
    public static void TestEntryPoint()
    {
        int[] a = { 1, 2, 3, 4, 5, 6, 7 };

        Assert.Equal(0, StaleCompare(10, 5));
        Assert.Equal(0, StaleCompareTight(10));
        Assert.Equal(4, VaryingLoad(new[] { 1, 2, 2, 3, 3, 3 }));
        Assert.Equal(28, EquivalentPhis(a));
        Assert.Equal(84L, EquivalentPhisFromMemory(a));
        Assert.Equal(85L, DifferentEntryValues(a));
        Assert.Equal(90L, DifferentBackEdgeValues(a));
        Assert.Equal(1, FirstIteration(5));
        Assert.Equal(0, FirstIteration(0));
    }

    // y holds x + 1 from the previous iteration, which is never x + 1 in this one.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int StaleCompare(int x, int n)
    {
        int y = -100;
        int hits = 0;
        for (int i = 0; i < n; i++)
        {
            if (y == x + 1) hits++;
            y = x + 1;
            x = x - 1;
        }
        return hits;
    }

    // As above, with a loop small enough for the header compare to be jump threaded.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int StaleCompareTight(int x)
    {
        int y = 0;
        while (x != 0)
        {
            if (y == x + 1) return -1;
            y = x + 1;
            x = x - 1;
        }
        return x;
    }

    // prev holds a[k + 1] from the previous iteration, which is a[k] in this one.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int VaryingLoad(int[] a)
    {
        int prev = -1;
        int count = 0;
        int k = 0;
        while (k < a.Length - 1)
        {
            if (prev == a[k]) count++;
            prev = a[k + 1];
            k++;
        }
        return count;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int EquivalentPhis(int[] a)
    {
        int i = 0;
        int j = 0;
        int sum = 0;
        while (i < a.Length)
        {
            sum += a[j];
            i++;
            j = i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static long EquivalentPhisFromMemory(int[] a)
    {
        int p = 0;
        int q = 0;
        long sum = 0;
        for (int k = 0; k < a.Length; k++)
        {
            sum += p * 3 + q;
            int t = a[k];
            p = t;
            q = t;
        }
        return sum;
    }

    // Same back edge values as above, but p and q differ on entry.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static long DifferentEntryValues(int[] a)
    {
        int p = 0;
        int q = 1;
        long sum = 0;
        for (int k = 0; k < a.Length; k++)
        {
            sum += p * 3 + q;
            int t = a[k];
            p = t;
            q = t;
        }
        return sum;
    }

    // Same entry values as EquivalentPhisFromMemory, but p and q differ on the back edge.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static long DifferentBackEdgeValues(int[] a)
    {
        int p = 0;
        int q = 0;
        long sum = 0;
        for (int k = 0; k < a.Length; k++)
        {
            sum += p * 3 + q;
            int t = a[k];
            p = t;
            q = t + 1;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int FirstIteration(int n)
    {
        object o = null;
        int count = 0;
        int i = 0;
        while (i < n)
        {
            if (o == null)
            {
                count++;
            }
            o = new object();
            i++;
        }
        return count;
    }
}
