// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class ScevAddRecCombine
{
    [Fact]
    public static void TestEntryPoint()
    {
        for (int n = 0; n <= 100; n++)
        {
            Assert.Equal(Expected(n), SumTwoInductionVariables(n));
            Assert.Equal(ExpectedDifference(n), SumDifferenceOfInductionVariables(n));
            Assert.Equal(ExpectedDecreasing(n), SumDecreasingInductionVariable(n));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumTwoInductionVariables(int n)
    {
        int sum = 0;

        for (int i = 0, j = 10; i < n; i++, j += 2)
        {
            // Both operands are affine recurrences in the same loop:
            // i = {0,+,1} and j = {10,+,2}.
            // Their sum is another affine recurrence: {10,+,3}.
            sum += i + j;
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumDifferenceOfInductionVariables(int n)
    {
        int sum = 0;

        for (int i = 0, j = 10; i < n; i++, j += 2)
        {
            // The difference of two affine recurrences is affine as well:
            // {0,+,1} - {10,+,2} = {-10,+,-1}.
            sum += i - j;
        }

        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumDecreasingInductionVariable(int n)
    {
        int sum = 0;

        for (int i = n; i > 0; i--)
        {
            sum += i;
        }

        return sum;
    }

    private static int ExpectedDecreasing(int n)
    {
        return (int)((long)n * (n + 1) / 2);
    }

    private static int ExpectedDifference(int n)
    {
        // Sum(-10 - i), for i in [0, n).
        return (int)(-10L * n - (long)n * (n - 1) / 2);
    }

    private static int Expected(int n)
    {
        // Sum(3*i + 10), for i in [0, n).
        return (int)(3L * n * (n - 1) / 2 + 10L * n);
    }
}
