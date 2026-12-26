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
        for (int start = -10; start <= 10; start++)
        {
            for (int n = 0; n <= 20; n++)
            {
                Assert.Equal(ExpectedVariableStart(start, n), SumVariableStartInductionVariables(start, n));
            }
        }

        for (int n = 0; n <= 100; n++)
        {
            Assert.Equal(Expected(n), SumTwoInductionVariables(n));
            Assert.Equal(ExpectedDifference(n), SumDifferenceOfInductionVariables(n));
            Assert.Equal(ExpectedDecreasing(n), SumDecreasingInductionVariable(n));
            Assert.Equal(ExpectedSubtracting(n), SumSubtractingInductionVariable(n));
            Assert.Equal(ExpectedConstantStride(n), SumConstantStrideInductionVariable(n));
            Assert.Equal(ExpectedNonZeroStart(n), SumNonZeroStartInductionVariables(n));
            Assert.Equal(ExpectedNotEqualExit(n), SumNotEqualExit(n));
            Assert.Equal(ExpectedNotEqualExit(n), SumNotEqualExitNonNegative(n));
            Assert.Equal(ExpectedEqualExit(n), SumEqualExit(n));
            Assert.Equal((long)n * (n - 1) / 2, SumLongNotEqualExit(n));
        }

        int[] values = new int[512];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = i * 3;
        }

        Assert.Equal(ExpectedStridedArray(5, 100), SumStridedArray(values, 5, 100));
        Assert.Equal(ExpectedNestedOffsetArray(5, 100), SumNestedOffsetArray(values, 5, 100));
        Assert.Throws<IndexOutOfRangeException>(() => SumStridedArray(values, 5, 200));
        Assert.Equal(57, SumEqualStrideIncreasing());
        Assert.Equal(75, SumEqualStrideDecreasing());
        Assert.Equal(0xFFFFFFFDu, SumUnsignedAcrossSignBit());
        Assert.Throws<OverflowException>(CheckedIncrementPastMax);
        Assert.Equal(3, UncheckedWrapCount());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumTwoInductionVariables(int n)
    {
        int sum = 0;
        for (int i = 0, j = 10; i < n; i++, j += 2)
        {
            // {0,+,1} + {10,+,2} = {10,+,3}.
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
            // {0,+,1} - {10,+,2} = {-10,+,-1}.
            sum += i - j;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumNonZeroStartInductionVariables(int n)
    {
        int sum = 0;
        for (int i = 7, j = 7; i < 7 + n * 2; i += 2, j += 4)
        {
            // Both affine recurrences share a non-zero start. Their steps
            // have a common divisor, allowing one IV to be rephrased.
            sum += i + j;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumVariableStartInductionVariables(int start, int n)
    {
        int sum = 0;
        for (int i = start, j = start; i < start + n * 2; i += 2, j += 4)
        {
            sum += i + j;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumNotEqualExit(int n)
    {
        int sum = 0;
        for (int i = 0; i != n; i++)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumNotEqualExitNonNegative(int n)
    {
        if (n < 0)
        {
            return 0;
        }

        int sum = 0;
        for (int i = 0; i != n; i++)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumEqualExit(int n)
    {
        int sum = 0;
        for (int i = 0; i == n; i++)
        {
            sum += 17 + i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SumLongNotEqualExit(long n)
    {
        long sum = 0;
        for (long i = 0; i != n; i++)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumEqualStrideIncreasing()
    {
        int sum = 0;
        for (int i = 2; i != 20; i += 3)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumEqualStrideDecreasing()
    {
        int sum = 0;
        for (int i = 20; i != 2; i -= 3)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static uint SumUnsignedAcrossSignBit()
    {
        uint sum = 0;
        for (uint i = 0x7FFFFFFEu; i != 0x80000000u; i++)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int UncheckedWrapCount()
    {
        unchecked
        {
            int count = 0;
            for (int i = int.MaxValue - 1; i != int.MinValue + 1; i++)
            {
                count++;
            }
            return count;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckedIncrementPastMax()
    {
        checked
        {
            for (int i = int.MaxValue; i <= int.MaxValue; i++)
            {
            }
        }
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

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumSubtractingInductionVariable(int n)
    {
        int sum = 0;
        for (int i = n * 2; i > 0; i -= 2)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumConstantStrideInductionVariable(int n)
    {
        int sum = 0;
        for (int i = 0; i < n; i += 3)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumStridedArray(int[] values, int start, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            sum += values[start + (i * 3) - 2];
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumNestedOffsetArray(int[] values, int start, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            // Keep the constant offset nested under the scaled index.
            sum += values[start + ((i * 3) + 4)];
        }
        return sum;
    }

    private static int ExpectedStridedArray(int start, int count)
    {
        // values[index] = index * 3, so this is the closed form of
        // Sum((start + 3*i) * 3), for i in [0, count).
        return (3 * start - 6) * count + 9 * count * (count - 1) / 2;
    }

    private static int ExpectedNestedOffsetArray(int start, int count)
    {
        // Sum((start + 3*i + 4) * 3), for i in [0, count).
        return (3 * start + 12) * count + 9 * count * (count - 1) / 2;
    }

    private static int ExpectedNonZeroStart(int n)
    {
        // Both IVs advance once per iteration; the loop runs n times.
        int sum = 0;
        for (int k = 0; k < n; k++)
        {
            sum += (7 + 2 * k) + (7 + 4 * k);
        }
        return sum;
    }

    private static int ExpectedVariableStart(int start, int n) => 2 * start * n + 3 * n * (n - 1);

    private static int ExpectedNotEqualExit(int n) => n * (n - 1) / 2;

    private static int ExpectedEqualExit(int n) => n == 0 ? 17 : 0;

    private static int ExpectedConstantStride(int n)
    {
        int count = (n + 2) / 3;
        return 3 * count * (count - 1) / 2;
    }

    private static int ExpectedSubtracting(int n) => n * (n + 1);

    private static int ExpectedDecreasing(int n) => (int)((long)n * (n + 1) / 2);

    private static int ExpectedDifference(int n) => (int)(-10L * n - (long)n * (n - 1) / 2);

    private static int Expected(int n) => (int)(3L * n * (n - 1) / 2 + 10L * n);
}
