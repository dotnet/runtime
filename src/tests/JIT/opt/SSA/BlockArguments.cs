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

        int[] offsets = { 1, 5, 6, 1, 11, 5, 1, 6 };
        for (int i = 0; i < offsets.Length; i++)
        {
            if (SwitchAndLoop(i, 0) != 10 * i + offsets[i] || SwitchAndLoop(i, 3) != 10 * i + offsets[i] + 9)
                return 2;
        }

        return 100;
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
