// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class Runtime_138344
{
    private enum E : byte
    {
        A = 1
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Enum Box(int x) => (E)x;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static bool Test(int x) => E.A.HasFlag(Box(x));

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.True(Test(0x101));
    }
}
