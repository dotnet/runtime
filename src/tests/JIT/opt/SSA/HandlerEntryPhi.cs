// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class HandlerEntryPhi
{
    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal(0, TestThrowInFinally(false));
        Assert.Equal(2, TestThrowInFinally(true));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int TestThrowInFinally(bool throwInFinally)
    {
        int x = 0;
        try
        {
            try
            {
                throw new Exception();
            }
            finally
            {
                ThrowIf(throwInFinally);
                x = 0;
            }
        }
        catch (Exception) when (++x > 0)
        {
            // The filter runs before the finally. If the finally throws before
            // resetting x, the filter runs again and must see the first increment.
            return x;
        }
    }

    // Keep the potentially throwing call and the reset in the same block.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowIf(bool condition)
    {
        if (condition)
        {
            throw new InvalidOperationException();
        }
    }
}
