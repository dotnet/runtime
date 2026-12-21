// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class MemorySsaTests
{
    private static int _intStatic;

    [Fact]
    public static int TestEntryPoint()
    {
        if (ProblemWithHandlerPhis(new int[0]))
            return 101;

        int[] values = new int[1];
        for (int i = 0; i <= 10; i++)
        {
            int local = 0;
            if (MergeStores(i, values, ref local) != (i < 9 ? 2 * i + 1 : 42 + (i - 9)))
                return 102;
            if (MergeStores(i, values, ref values[0]) != (i < 9 ? 2 * i + 1 : 17 + (i - 9)))
                return 103;
        }

        if (ForwardToMerge(true, true, 1, 3, 2) != 21 || ForwardToMerge(false, true, 1, 2, 2) != 32 ||
            ForwardToMerge(false, false, 0, 1, 2) != 33 || ForwardToMerge(false, false, 1, 3, 2) != -1)
            return 104;

        if (ForwardToRead(true, 1) != 22 || ForwardToRead(false, 0) != 33 || ForwardToRead(false, 1) != -1)
            return 105;

        if (ForwardToReturn(true, 1) != -1 || _intStatic != 22 ||
            ForwardToReturn(false, 0) != -1 || _intStatic != 33 || ForwardToReturn(false, 1) != 33)
            return 106;

        int separate = 7;
        if (ForwardToDiamond(true, 1, true, values, ref values[0]) != 44 ||
            ForwardToDiamond(true, 1, false, values, ref values[0]) != 44 ||
            ForwardToDiamond(true, 1, false, values, ref separate) != 29 ||
            ForwardToDiamond(false, 0, true, values, ref values[0]) != 66 ||
            ForwardToDiamond(false, 0, false, values, ref separate) != 40 ||
            ForwardToDiamond(false, 1, false, values, ref separate) != -1)
            return 107;

        if (ForwardToJoin(true, 1) != 23 || ForwardToJoin(false, 0) != 34 || ForwardToJoin(false, 1) != 35)
            return 108;

        Cell cell = new Cell { Value = 5 };
        if (ForwardField(true, cell, cell) != 8 || cell.Value != 8 ||
            ForwardField(false, cell, cell) != -12 || cell.Value != 12 ||
            ForwardField(true, cell, new Cell()) != 15 || cell.Value != 12)
            return 109;

        if (ForwardFieldAfterLoopRemoval(4, cell) != -4 || cell.Value != 7)
            return 110;

        return 100;
    }

    private sealed class Cell
    {
        public int Value;
    }

    // RBO removes the first loop and threads the repeated parity test in the second.
    // The field stores still carry the second loop's original VN loop index.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ForwardFieldAfterLoopRemoval(int count, Cell cell)
    {
        if (count <= 0)
            return 0;

        if (count <= 0)
        {
            do
            {
                cell.Value++;
            }
            while (cell.Value < count);
        }

        int result = 0;
        for (int i = 0; i < count; i++)
        {
            if ((i & 1) == 0)
                cell.Value = i + 3;
            else
                cell.Value = i + 4;

            if ((i & 1) == 0)
                result += cell.Value;
            else
                result -= cell.Value;
        }

        return result;
    }

    // Threading leaves a single reaching store for each load. Reading
    // through an alias must see the value stored on the selected path.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ForwardField(bool first, Cell from, Cell to)
    {
        if (first)
            to.Value = from.Value + 3;
        else
            to.Value = from.Value + 4;

        if (first)
            return to.Value;

        return -to.Value;
    }

    // Only one arm receives the shortcut. Its new memory name meets
    // the original name from the other arm at the final load.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ForwardToJoin(bool known, int value)
    {
        _intStatic = 22;
        int flag = 0;
        if (!known)
        {
            _intStatic = 33;
            flag = value;
        }

        int delta;
        if (flag == 0)
            delta = 1;
        else
            delta = 2;

        return _intStatic + delta;
    }

    // The shortcut changes the reaching memory name through both arms
    // of a diamond. The byref at the join can alias the element we wrote.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ForwardToDiamond(bool known, int value, bool first, int[] values, ref int other)
    {
        values[0] = 22;
        int flag = 0;
        if (!known)
        {
            values[0] = 33;
            flag = value;
        }

        if (flag != 0)
            return -1;

        int selected;
        if (first)
            selected = values[0];
        else
            selected = other;

        return selected + values[0];
    }

    // The direct path gives Target a memory merge before jump threading.
    // The shortcut for known must carry the store of 22 into that merge.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ForwardToMerge(bool direct, bool known, int value, int x, int limit)
    {
        if (direct)
        {
            _intStatic = 11;
            goto Target;
        }

        _intStatic = 22;
        int flag = 0;
        if (!known)
        {
            _intStatic = 33;
            flag = value;
        }

        if (flag != 0)
            return -1;

    Target:
        if (x < limit)
            return _intStatic;

        // Removing the redundant second test leaves selected with one input.
        // Folding the unsigned comparison must preserve the store at the join.
        int selected = x;
        if (x < limit)
            selected = -1;

        _intStatic += 10;
        if ((uint)x > (uint)selected)
            return -2;

        return _intStatic;
    }

    // Without the direct path the load needs a new memory merge.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ForwardToRead(bool known, int value)
    {
        _intStatic = 22;
        int flag = 0;
        if (!known)
        {
            _intStatic = 33;
            flag = value;
        }

        if (flag != 0)
            return -1;

        return _intStatic;
    }

    // The shortcut now reaches a return that does not read memory.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ForwardToReturn(bool known, int value)
    {
        _intStatic = 22;
        int flag = 0;
        if (!known)
        {
            _intStatic = 33;
            flag = value;
        }

        if (flag == 0)
            return -1;

        return _intStatic;
    }

    // The last two paths share an outgoing memory name. The byref store
    // preceding the switch can also change the array element.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int MergeStores(int choice, int[] values, ref int other)
    {
        values[0] = 42;
        other = 17;
        switch (choice)
        {
            case 0: values[0] = 1; break;
            case 1: values[0] = 2; break;
            case 2: values[0] = 3; break;
            case 3: values[0] = 4; break;
            case 4: values[0] = 5; break;
            case 5: values[0] = 6; break;
            case 6: values[0] = 7; break;
            case 7: values[0] = 8; break;
            case 8: values[0] = 9; break;
            case 9: choice = 0; break;
            default: choice = 1; break;
        }

        return values[0] + choice;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool ProblemWithHandlerPhis(int[] x)
    {
        _intStatic = 2;

        try
        {
            _intStatic = 1;
            _ = x[0];
            _intStatic = 2;
        }        
        catch (Exception)
        {
            // Memory PHIs in handlers must consider all intermediate states
            // that might arise from stores between throwing expressions.
            if (_intStatic == 2)
            {
                return true;
            }
        }

        return false;
    }
}
