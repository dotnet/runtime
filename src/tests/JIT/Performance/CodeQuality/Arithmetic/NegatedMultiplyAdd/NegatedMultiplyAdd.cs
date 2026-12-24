// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class NegatedMultiplyAddTests
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int MulAddInt32(int left, int right, int addend)
    {
        return unchecked((-left * -right) + addend);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long MulAddInt64(long left, long right, long addend)
    {
        return unchecked((-left * -right) + addend);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SubNegatedMulAddInt32(int left, int right, int addend)
    {
        return unchecked(left - (right * -addend));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SubNegatedMulAddInt64(long left, long right, long addend)
    {
        return unchecked(left - (right * -addend));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SubNegatedLeftMulAddInt32(int left, int right, int addend)
    {
        return unchecked(left - (-right * addend));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SubNegatedLeftMulAddInt64(long left, long right, long addend)
    {
        return unchecked(left - (-right * addend));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CheckedSubNegatedMulAddInt32(int left, int right, int addend)
    {
        return checked(left - (right * -addend));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CheckedSubNegatedMulAddInt64(long left, long right, long addend)
    {
        return checked(left - (right * -addend));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int NegatedAddInt32(int left, int right)
    {
        return unchecked((-left) + right);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long NegatedAddInt64(long left, long right)
    {
        return unchecked((-left) + right);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SubNegatedInt32(int left, int right)
    {
        return unchecked(left - (-right));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long SubNegatedInt64(long left, long right)
    {
        return unchecked(left - (-right));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CheckedSubNegatedInt32(int left, int right)
    {
        return checked(left - (-right));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CheckedSubNegatedInt64(long left, long right)
    {
        return checked(left - (-right));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CheckedNegatedAddInt32(int left, int right)
    {
        return checked((-left) + right);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CheckedNegatedAddInt64(long left, long right)
    {
        return checked((-left) + right);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CheckedMulAddInt32(int left, int right, int addend)
    {
        return checked((-left * -right) + addend);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CheckedMulAddInt64(long left, long right, long addend)
    {
        return checked((-left * -right) + addend);
    }

    [Fact]
    public static int TestEntryPoint()
    {
        int[] intValues =
        {
            int.MinValue, int.MinValue + 1, -46341, -3, -2, -1, 0, 1, 2, 3, 46340, int.MaxValue
        };

        foreach (int left in intValues)
        {
            foreach (int right in intValues)
            {
                foreach (int addend in intValues)
                {
                    int actual = MulAddInt32(left, right, addend);
                    int expected = unchecked((left * right) + addend);
                    if (actual != expected)
                    {
                        return -1;
                    }
                }
            }
        }

        foreach (int left in intValues)
        {
            foreach (int right in intValues)
            {
                foreach (int addend in intValues)
                {
                    int actual = SubNegatedMulAddInt32(left, right, addend);
                    int expected = unchecked(left + (right * addend));
                    if (actual != expected ||
                        SubNegatedLeftMulAddInt32(left, right, addend) != expected)
                    {
                        return -1;
                    }
                }
            }
        }

        foreach (int left in intValues)
        {
            foreach (int right in intValues)
            {
                int actual = NegatedAddInt32(left, right);
                int expected = unchecked(right - left);
                if (actual != expected)
                {
                    return -1;
                }
            }
        }

        long[] longValues =
        {
            long.MinValue, long.MinValue + 1, -3037000500L, -3L, -2L, -1L, 0L, 1L, 2L, 3L, 3037000499L, long.MaxValue
        };

        foreach (long left in longValues)
        {
            foreach (long right in longValues)
            {
                foreach (long addend in longValues)
                {
                    long actual = SubNegatedMulAddInt64(left, right, addend);
                    long expected = unchecked(left + (right * addend));
                    if (actual != expected ||
                        SubNegatedLeftMulAddInt64(left, right, addend) != expected)
                    {
                        return -1;
                    }
                }
            }
        }

        foreach (long left in longValues)
        {
            foreach (long right in longValues)
            {
                foreach (long addend in longValues)
                {
                    long actual = MulAddInt64(left, right, addend);
                    long expected = unchecked((left * right) + addend);
                    if (actual != expected)
                    {
                        return -1;
                    }
                }
            }
        }

        foreach (int left in intValues)
        {
            foreach (int right in intValues)
            {
                int actual = SubNegatedInt32(left, right);
                int expected = unchecked(left + right);
                if (actual != expected)
                {
                    return -1;
                }
            }
        }

        foreach (long left in longValues)
        {
            foreach (long right in longValues)
            {
                long actual = NegatedAddInt64(left, right);
                long expected = unchecked(right - left);
                if (actual != expected)
                {
                    return -1;
                }
            }
        }

        foreach (long left in longValues)
        {
            foreach (long right in longValues)
            {
                long actual = SubNegatedInt64(left, right);
                long expected = unchecked(left + right);
                if (actual != expected)
                {
                    return -1;
                }
            }
        }

        // Checked negation of the minimum value must still throw before the enclosing arithmetic operation.
        try
        {
            _ = CheckedSubNegatedInt32(0, int.MinValue);
            return -1;
        }
        catch (OverflowException)
        {
        }

        try
        {
            _ = CheckedSubNegatedInt64(0, long.MinValue);
            return -1;
        }
        catch (OverflowException)
        {
        }

        try
        {
            _ = CheckedNegatedAddInt32(int.MinValue, int.MinValue);
            return -1;
        }
        catch (OverflowException)
        {
        }

        try
        {
            _ = CheckedNegatedAddInt64(long.MinValue, long.MinValue);
            return -1;
        }
        catch (OverflowException)
        {
        }

        try
        {
            _ = CheckedMulAddInt32(int.MinValue, 0, 0);
            return -1;
        }
        catch (OverflowException)
        {
        }

        try
        {
            _ = CheckedMulAddInt64(long.MinValue, 0, 0);
            return -1;
        }
        catch (OverflowException)
        {
        }

        try
        {
            _ = CheckedSubNegatedMulAddInt32(0, 0, int.MinValue);
            return -1;
        }
        catch (OverflowException)
        {
        }

        try
        {
            _ = CheckedSubNegatedMulAddInt64(0, 0, long.MinValue);
            return -1;
        }
        catch (OverflowException)
        {
        }

        return 100;
    }
}
