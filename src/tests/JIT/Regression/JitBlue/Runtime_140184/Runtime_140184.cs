// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public static class Runtime_140184
{
    struct Pair { public long First; public int Second; }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    static bool Test(Pair p) => &p.First == (long*)&p;

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.True(Test(default));
    }
}
