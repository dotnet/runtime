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

        return 100;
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
