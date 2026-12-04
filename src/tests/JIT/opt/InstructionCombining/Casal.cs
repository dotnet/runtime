// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;

public sealed class Casal
{
    private static long s_value;

    [Fact]
    public static void TestEntryPoint()
    {
        Volatile.Write(ref s_value, 7);
        Assert.Equal(7L, CompareExchangeAcrossCall());
        Assert.Equal(1L, Volatile.Read(ref s_value));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long CompareExchangeAcrossCall()
    {
        // Keep the CAS result live across the call.
        long old = Interlocked.CompareExchange(ref s_value, 1, 7);
        GetTicks();
        return old;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long GetTicks() => DateTime.UtcNow.Ticks;
}
