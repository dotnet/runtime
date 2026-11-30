// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

// An awaited constrained call in a runtime-async method resolves to the async variant of the shared
// target. Crossgen2 imports that variant without the constrained type; check that it still runs with
// the exact generic context.

public sealed class Marker { }

// C# binds a public DisposeAsync by pattern, so 'await using' only emits a constrained call for an
// explicit interface implementation.
public struct ExplicitAsyncDisposable<T> : IAsyncDisposable
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await Task.Yield();
        ResolvedConstrainedAsyncCall.LastType = typeof(T);
    }
}

public static class ResolvedConstrainedAsyncCall
{
    public static Type LastType;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task AwaitUsing()
    {
        await using (new ExplicitAsyncDisposable<Marker>()) { }
    }

    [Fact]
    public static void TestEntryPoint()
    {
        LastType = null;
        AwaitUsing().GetAwaiter().GetResult();
        Assert.Equal(typeof(Marker), LastType);
    }
}
