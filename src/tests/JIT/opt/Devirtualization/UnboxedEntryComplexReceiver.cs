// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class UnboxedEntryComplexReceiver
{
    private interface IGet
    {
        int Get(int x);
    }

    private static object s_escaped;
    private static int s_made;

    private struct Holder<T> : IGet
    {
        public int Value;

        public int Get(int x)
        {
            // Let the receiver pointer escape so the local box copy stays off.
            s_escaped = typeof(T);
            return x + Value + 1;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static IGet Make<T>()
    {
        s_made++;
        return new Holder<T> { Value = 2 };
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Throwing(bool fail) => fail ? throw new InvalidOperationException() : 5;

    // Receiver construction must run once, before the later argument can throw.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Use<T>(bool fail) => Make<T>().Get(Throwing(fail));

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal(8, Use<string>(false));
        Assert.Equal(1, s_made);
        Assert.Equal(8, Use<object>(false));
        Assert.Equal(2, s_made);
        // The receiver's effect still happens before the throwing argument.
        Assert.Throws<InvalidOperationException>(() => Use<string>(true));
        Assert.Equal(3, s_made);
    }
}
