// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public unsafe class LocalMorphBackedge
{
    [Fact]
    public static int TestEntryPoint()
    {
        int x = 1234;
        int y = 5678;
        int* px;
        int** ppx = null;

        for (int i = 100; i < GetUpper(); i++)
        {
            px = &x;

            if (ppx != null)
            {
                *ppx = &y;
            }

            *px = i;
            ppx = &px;
        }

        return x;
    }
	
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int GetUpper() => 102;

    private struct State
    {
        public int X, Y, Z;
    }

    [Fact]
    public static void NestedLoopOverwritesStruct()
    {
        Assert.Equal(9, Sum(new State { Y = 2, Z = 3 }, 4));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Sum(State state, int count)
    {
        state.X = 1;
        int sum = 0;
        for (int i = 0; i < count; i++)
        {
            sum += state.X + state.Y + state.Z;
            for (int j = 0; j <= i; j++)
                state = new State { X = j };
        }

        return sum;
    }
}
