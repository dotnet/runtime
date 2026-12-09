// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Xunit;

public class Runtime_133980
{
    private static int s_counter;

    [Theory]
    [InlineData(5, 5, 1, 1)]
    [InlineData(3, 7, 1, 0)]
    [InlineData(9, 2, -1, 1001)]
    public static void TestEntryPoint(int x, int y, int expectedResult, int expectedCounter)
    {
        s_counter = 0;
        Assert.Equal(expectedResult, Test(x, y));
        Assert.Equal(expectedCounter, s_counter);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void SideEffect() => s_counter++;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int Test(int x, int y)
    {
        if (x != y)
        {
            goto B;
        }

    X:
        SideEffect();
        if (s_counter > 1000)
        {
            return -1;
        }

    B:
        if (x <= y)
        {
            return 1;
        }

        goto X;
    }
}
