// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Xunit;

public class BlockArguments
{
    [Fact]
    public static int TestEntryPoint()
    {
        if (CompareInputs(0) != 101 || CompareInputs(1) != 203 || CompareInputs(2) != 101)
            return 1;

        if (ForwardArguments(true, true, 4, 7) != 23 ||
            ForwardArguments(false, true, 4, 7) != 47 ||
            ForwardArguments(false, false, 4, 7) != -1 ||
            ForwardArguments(false, false, 0, 7) != 7)
            return 3;

        int[] offsets = { 1, 5, 6, 1, 11, 5, 1, 6 };
        for (int i = 0; i < offsets.Length; i++)
        {
            if (SwitchAndLoop(i, 0) != 10 * i + offsets[i] || SwitchAndLoop(i, 3) != 10 * i + offsets[i] + 9)
                return 2;
        }

        int[] values = { 7, 11, 13 };
        if (ReadAtJoin(values, true, 2) != 13 || ReadAtJoin(values, false, 1) != 11 ||
            ReadAtJoin(values, true, -1) != -1 || ReadAtJoin(values, false, -1) != 7)
            return 4;

        try
        {
            ReadAtJoin(values, false, values.Length);
            return 6;
        }
        catch (System.IndexOutOfRangeException)
        {
        }

        if (SwapOnBackedge(values, 0) != 7 || SwapOnBackedge(values, 1) != 11 ||
            SwapOnBackedge(values, 2) != 7 || SwapOnBackedge(values, 9) != 11)
            return 5;

        if (ThreadAfterLoop(values, 0) != 32 || ThreadAfterLoop(values, 1) != 30 ||
            ThreadAfterLoop(values, 2) != 32 || ThreadAfterLoop(System.Array.Empty<int>(), 1) != -1)
            return 7;

        if (ThreadInLoop(values) != 3 || ThreadInLoop(new[] { 1, 0, 1, 1 }) != -2)
            return 8;

        if (IncrementalJoin(true, 60, 3, 5) != 565 || IncrementalJoin(false, 60, 3, 5) != 802)
            return 9;

        if (Repeat(7, 5) != 35 || Repeat(0, 7) != 0 ||
            NestedSum(values, 3) != 102 || NestedSum(values, 0) != 0 ||
            NestedSum(System.Array.Empty<int>(), 2) != 0)
            return 10;

        if (FoldedUse(0, 1, null) != 101 || FoldedUse(1, 2, new object()) != 203 || FoldedUse(-1, 0, null) != 101)
            return 11;

        try
        {
            FoldedUse(0, 0, null);
            return 12;
        }
        catch (System.DivideByZeroException)
        {
        }

        if (PartialThread(true, 5) != 17 || PartialThread(false, 0) != 17 ||
            PartialThread(false, 5) != 10 || PartialThread(false, -3) != -6)
            return 13;

        if (SplitParameters(true, 5) != 67 || SplitParameters(true, -5) != 23 || SplitParameters(false, 5) != -11)
            return 14;

        if (BothSuccessors(true, 5) != 7 || BothSuccessors(false, 5) != -9)
            return 15;

        int[] data = { 2, -3, 5, -7, 11 };
        if (ThreadLoopUse(data) != 20 || ThreadLoopUse(new[] { -1, 0, 3 }) != 5)
            return 16;

        int cell = 0;
        if (ThreadLoopBody(data, ref cell) != 33 || cell != 12 ||
            ThreadLoopBody(data, ref data[2]) != 32 || data[2] != 12)
            return 17;

        if (ThreadLoopExit(data) != 2 || ThreadLoopExit(new[] { 3, 7 }) != 10)
            return 18;

        if (SplitAndRejoin(true, 5) != 87 || SplitAndRejoin(false, 5) != 139)
            return 19;

        if (SplitThroughFinally(true, 5) != 24 || SplitThroughFinally(false, 5) != 25)
            return 20;

        return 100;
    }

    // Only the negative path is known to produce zero. The other
    // path must still use the current iteration's value after threading.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ThreadLoopUse(int[] data)
    {
        int sum = 0;
        for (int i = 0; i < data.Length; i++)
        {
            int value = data[i];
            int x = 0;
            if (value >= 0)
                x = value;

            if (x == 0)
                sum++;
            else
                sum += x;
        }

        return sum;
    }

    // Both arms stay in the loop. The memory state and the accumulator
    // are carried into the next iteration, and cell may alias a future read.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ThreadLoopBody(int[] data, ref int cell)
    {
        int sum = 0;
        for (int i = 0; i < data.Length; i++)
        {
            int value = data[i];
            int x, y;
            if (value > 0)
            {
                cell = value + 1;
                x = 1;
                y = 5;
            }
            else
            {
                cell = value - 1;
                x = 8;
                y = 3;
            }

            if (x < y)
                sum += cell;
            else
                sum -= cell;
        }

        return sum;
    }

    // As in ThreadLoopUse, but the shortcut leaves the loop.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ThreadLoopExit(int[] data)
    {
        int sum = 0;
        for (int i = 0; i < data.Length; i++)
        {
            int value = data[i];
            int x = 0;
            if (value >= 0)
                x = value;

            if (x == 0)
                break;

            sum += x;
        }

        return sum;
    }

    // The known predecessor bypasses the test and returns a constant.
    // The other path still needs the definition at the original join.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int PartialThread(bool known, int value)
    {
        int x = 0;
        if (!known)
            x = value;

        if (x == 0)
            return 17;

        return 2 * x;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Offset(int value, int offset) => value + offset;

    // Threading bypasses the join completely. The first two parameters
    // are live only on the true path and the third only on the false path.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SplitParameters(bool first, int value)
    {
        int x, y, z;
        if (first)
        {
            if (value > 0)
            {
                x = Offset(value, 1);
                y = Offset(value, 2);
                z = Offset(value, 3);
            }
            else
            {
                x = Offset(value, 7);
                y = Offset(value, 8);
                z = Offset(value, 9);
            }
        }
        else
        {
            x = Offset(value, 4);
            y = Offset(value, 5);
            z = Offset(value, 6);
        }

        if (first)
            return 10 * x + y;

        return -z;
    }

    // Each successor needs a separate name after bypassing the join.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int BothSuccessors(bool first, int value)
    {
        int x;
        if (first)
            x = Offset(value, 2);
        else
            x = Offset(value, 4);

        if (first)
            return x;

        return -x;
    }

    // Each arm reads x. The last use needs another parameter where
    // the two paths rejoin, even though neither arm assigns to x.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SplitAndRejoin(bool first, int value)
    {
        int x = first ? Offset(value, 2) : Offset(value, 4);
        int y;
        if (first)
            y = Offset(x, 1);
        else
            y = Offset(x, 4);

        return 10 * y + x;
    }

    // The value flows through the normal continuation of a finally.
    // The handler also reads it, but the protected region never defines it.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SplitThroughFinally(bool first, int value)
    {
        int x;
        if (first)
            x = Offset(value, 2);
        else
            x = Offset(value, 4);

        int y;
        if (first)
        {
            y = Offset(x, 1);
            try
            {
                y = Offset(y, 2);
            }
            finally
            {
                y = Offset(y, x);
            }
        }
        else
        {
            y = Offset(x, 7);
        }

        return x + y;
    }

    // Folding the inner branch removes both uses. The interface check
    // can disappear, but the division must still throw on the original path.
    // Threading the final comparison keeps SSA live through the update.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int FoldedUse(int choice, int divisor, object input)
    {
        if (choice >= 0)
        {
            System.IDisposable item = input as System.IDisposable;
            int value = 42 / divisor;
            if (choice < 0)
                return item == null ? value : -1;
        }

        int x, y;
        if (choice == 0)
        {
            x = 1;
            y = 5;
        }
        else if (choice == 1)
        {
            x = 8;
            y = 3;
        }
        else
        {
            x = 4;
            y = 9;
        }

        return x < y ? 101 : 203;
    }

    // Counting down materializes a use of count in the preheader and
    // removes the old counter. The sum still needs its backedge argument.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Repeat(int count, int value)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
            sum += value;
        return sum;
    }

    // Strength reduction introduces an address IV in the inner loop.
    // Keep the outer counter and the sum live across the inner loop.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int NestedSum(int[] data, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            for (int j = 0; j < data.Length; j++)
                sum += data[j] + i;
        }
        return sum;
    }

    // CSE can add a parameter for each quotient at the join. Growing the
    // incoming argument rows must preserve the original result parameter.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Mix(int a, int b, int c) => 3 * a + 5 * b + 7 * c;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int IncrementalJoin(bool first, int a, int b, int c)
    {
        int result;
        if (first)
            result = Mix(a / b, a / c, 1);
        else
            result = Mix(2, a / c, a / b);

        return Mix(result, a / b, a / c);
    }

    // Only the final branch is threaded. The loop's result is live through
    // both shortcuts, but none of the redirected edges touch the loop.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ThreadAfterLoop(int[] values, int choice)
    {
        int sum = 0;
        for (int i = 0; i < values.Length; i++)
            sum += values[i];

        int x, y;
        if (choice == 0)
        {
            x = 1;
            y = 5;
        }
        else if (choice == 1)
        {
            x = 8;
            y = 3;
        }
        else
        {
            x = 4;
            y = 9;
        }

        return x < y ? sum + 1 : sum - 1;
    }

    // Here the merge and the comparison execute on each iteration.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ThreadInLoop(int[] values)
    {
        int sum = 0;
        for (int i = 0; i < values.Length; i++)
        {
            int x, y;
            if (values[i] == 1)
            {
                x = 8;
                y = 3;
            }
            else if (values[i] == 7)
            {
                x = 1;
                y = 5;
            }
            else
            {
                x = 4;
                y = 9;
            }

            sum += x < y ? 1 : -1;
        }
        return sum;
    }

    // The true edge establishes the full range. The other edge only
    // establishes the lower bound. Keep the upper bound check at the join.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadAtJoin(int[] values, bool check, int index)
    {
        int selected;
        if (check)
        {
            if ((uint)index >= (uint)values.Length)
                return -1;
            selected = index;
        }
        else
        {
            selected = index < 0 ? 0 : index;
        }

        return values[selected];
    }

    // Each loop parameter depends on the other's previous value.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SwapOnBackedge(int[] values, int count)
    {
        int left = 0;
        int right = 1;
        for (int i = 0; i < count; i++)
            (left, right) = (right, left);

        return values[left];
    }

    // Both operands depend on the incoming edge. The first and last paths
    // have the same ordering, with different values for both parameters.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CompareInputs(int choice)
    {
        int x, y;
        if (choice == 0)
        {
            x = 1;
            y = 5;
        }
        else if (choice == 1)
        {
            x = 8;
            y = 3;
        }
        else
        {
            x = 4;
            y = 9;
        }

        return x < y ? 101 : 203;
    }

    // The branch on value has both a known and an ambiguous incoming
    // value. Bypassing it must pass x and y to the join on the new edge.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ForwardArguments(bool direct, bool known, int x, int y)
    {
        if (direct)
        {
            x = 2;
            y = 3;
            goto Target;
        }

        int value = 0;
        if (!known)
            value = x;

        if (value != 0)
            return -1;

    Target:
        return 10 * x + y;
    }

    // Duplicate switch targets share one argument vector. The loop header
    // also receives a backedge on which both values change.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int SwitchAndLoop(int choice, int count)
    {
        int x = choice * 10;
        int y = 1;
        switch (choice)
        {
            case 0:
            case 3:
            case 6:
                break;
            case 1:
            case 5:
                x += 6;
                y = -1;
                break;
            case 2:
            case 7:
                x += 4;
                y = 2;
                break;
            default:
                x += 13;
                y = -2;
                break;
        }

        for (int i = 0; i < count; i++)
        {
            x += y;
            y = 3;
        }

        return x + y;
    }
}
