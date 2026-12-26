// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

// A loop over a span of delegates whose body has a try/finally, with an inlined copy of an object array
// (and so a GC poll) inside the try. The JIT used to crash in "Insert GC Polls" when it optimized Run.
public static class GCPollInLoopWithUsing
{
    private static int s_values;

    private sealed class Scope : IDisposable
    {
        public void Dispose() { }
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void Run(Scope scope, string text)
    {
        foreach (var f in (ReadOnlySpan<Func<string, string>>)[s => s, s => null, s => s])
        {
            if (f(text) is not { } value)
            {
                continue;
            }

            using (scope)
            {
                Report(text, value);
            }
        }
    }

    private static void Report(params ReadOnlySpan<object> values) => Consume(values.ToArray());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Consume(object[] values) => s_values += values.Length;

    [Fact]
    public static void TestEntryPoint()
    {
        Run(new Scope(), "x");
        Assert.Equal(4, s_values);
    }
}
