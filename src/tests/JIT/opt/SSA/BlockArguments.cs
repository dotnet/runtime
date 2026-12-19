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

        return 100;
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
