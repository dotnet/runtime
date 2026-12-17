// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace ConstrainedCalls;

public sealed class AsyncMarker { }

// C# binds a public DisposeAsync by pattern; an explicit implementation makes 'await using' emit
// 'constrained. ExplicitAsyncDisposable<AsyncMarker> callvirt IAsyncDisposable::DisposeAsync'. Awaiting it
// from a runtime-async method resolves to the async variant of the shared ExplicitAsyncDisposable<__Canon> body.
public struct ExplicitAsyncDisposable<T> : IAsyncDisposable
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await Task.Yield();
        ResolvedConstrainedAsyncCall.DisposeCount++;
    }
}

public static class ResolvedConstrainedAsyncCall
{
    public static int DisposeCount;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task AwaitUsing()
    {
        await using (new ExplicitAsyncDisposable<AsyncMarker>()) { }
    }
}
