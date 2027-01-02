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
            Assert.Equal(ExpectedNested(n), SumNestedInductionVariables(n));
            Assert.Equal(-ExpectedNested(n), SumNestedSubtractingInductionVariables(n));
            Assert.Equal(ExpectedDifference(n), SumDifferenceOfInductionVariables(n));
            Assert.Equal(ExpectedDecreasing(n), SumDecreasingInductionVariable(n));
            Assert.Equal(ExpectedSubtracting(n), SumSubtractingInductionVariable(n));
        }

        for (int outer = 0; outer <= 8; outer++)
        {
            for (int inner = 0; inner <= 9; inner++)
            {
                Assert.Equal(ExpectedNestedLoops(outer, inner), SumNestedLoopIVs(outer, inner));
            }
        }

        for (int n = 0; n <= 100; n++)
        {
            for (int stop = -1; stop <= n; stop++)
            {
                Assert.Equal(ExpectedMultipleExit(n, stop), SumMultipleExit(n, stop));
            }
        }

        Assert.Equal(-18, SumNegativeDescending());
        Assert.Equal(1, CountSignedUnderflowExit());
        Assert.Equal(1, CountUnsignedUnderflowExit());
        Assert.Equal(0x8000000000000006UL, SumUlongHighBitCountdown());
        Assert.Equal(0x800000000000000cUL, SumUlongHighBitStrideCountdown());

        int[] values = new int[512];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = i * 3;
        }

        Assert.Equal(ExpectedStridedArray(5, 100), SumStridedArray(values, 5, 100));
        Assert.Equal(ExpectedShiftedArray(5, 100), SumShiftedArray(values, 5, 100));
        Assert.Equal(ExpectedShiftedLong(100), SumShiftedLong(100));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumNestedLoopIVs(int outer, int inner)
    {
        int sum = 0;
        for (int i = 0; i < outer; i++)
        {
            for (int j = 0; j < inner; j++)
            {
                sum += (i * 3) + (j * 2);
            }
        }
        return sum;
    }

    private static int ExpectedNestedLoops(int outer, int inner)
    {
        int outerContribution = 3 * inner * outer * (outer - 1) / 2;
        int innerContribution = 2 * outer * inner * (inner - 1) / 2;
        return outerContribution + innerContribution;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumMultipleExit(int n, int stop)
    {
        int sum = 0;
        for (int i = 0; i < n; i++)
        {
            if (i == stop)
            {
                break;
            }

            if ((i & 3) == 1)
            {
                continue;
            }

            sum += i * 5;
        }
        return sum;
    }

    private static int ExpectedMultipleExit(int n, int stop)
    {
        int sum = 0;
        for (int i = 0; i < n && i != stop; i++)
        {
            if ((i & 3) != 1)
            {
                sum += i * 5;
            }
        }
        return sum;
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
    private static int SumNestedInductionVariables(int n)
    {
        int sum = 0;
        int i = 0;
        int j = 0;
        for (int k = 0; k < n; k++)
        {
            j++;
            i += j;
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SumNestedSubtractingInductionVariables(int n)
    {
        int sum = 0;
        int i = 0;
        int j = 0;
        for (int k = 0; k < n; k++)
        {
            j++;
            i -= j;
            sum += i;
        }
        return sum;
    }

    private static int ExpectedNested(int n) => n * (n + 1) * (n + 2) / 6;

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
    private static int SumNegativeDescending()
    {
        int sum = 0;
        for (int i = -3; i > -7; i -= 1)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CountSignedUnderflowExit()
    {
        int count = 0;
        for (int i = int.MinValue; i < int.MinValue + 1; i -= 1)
        {
            count++;
        }
        return count;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CountUnsignedUnderflowExit()
    {
        int count = 0;
        for (uint i = 0; i < 1; i -= 1)
        {
            count++;
        }
        return count;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong SumUlongHighBitCountdown()
    {
        ulong sum = 0;
        for (ulong i = 0x8000000000000003UL; i > 0x8000000000000000UL; i -= 1)
        {
            sum += i;
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ulong SumUlongHighBitStrideCountdown()
    {
        ulong sum = 0;
        for (ulong i = 0x8000000000000006UL; i > 0x8000000000000000UL; i -= 2)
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
    private static int SumShiftedArray(int[] values, int start, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            // Shift counts are masked by the operand width: (i << 32) << 1
            // is equivalent to i << 1. SCEV can fold the redundant shift.
            sum += values[start + ((i << 32) << 1)];
        }
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SumShiftedLong(int count)
    {
        long sum = 0;
        for (int i = 0; i < count; i++)
        {
            // 64 is masked to zero for a 64-bit left operand.
            sum += ((long)i << 64) << 1;
        }
        return sum;
    }

    private static long ExpectedShiftedLong(int count) => (long)count * (count - 1);

    private static int ExpectedShiftedArray(int start, int count)
    {
        // values[index] = index * 3, and the effective index is start + 2*i.
        return 3 * start * count + 3 * count * (count - 1);
    }

    private static int ExpectedStridedArray(int start, int count)
    {
        // values[index] = index * 3, so this is the closed form of
        // Sum((start + 3*i) * 3), for i in [0, count).
        return (3 * start - 6) * count + 9 * count * (count - 1) / 2;
    }

    private static int ExpectedSubtracting(int n) => n * (n + 1);

    private static int ExpectedDecreasing(int n) => (int)((long)n * (n + 1) / 2);

    private static int ExpectedDifference(int n) => (int)(-10L * n - (long)n * (n - 1) / 2);

    private static int Expected(int n) => (int)(3L * n * (n - 1) / 2 + 10L * n);
}
