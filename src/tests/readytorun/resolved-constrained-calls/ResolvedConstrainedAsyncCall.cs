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

public sealed class Recorder
{
    public Type LastType;
}

// C# binds a public DisposeAsync by pattern, so 'await using' only emits a constrained call for an
// explicit interface implementation.
public struct ExplicitAsyncDisposable<T> : IAsyncDisposable
{
    private readonly Recorder _recorder;

    public ExplicitAsyncDisposable(Recorder recorder) => _recorder = recorder;

    // Completes synchronously so the test does not block on browser, which is single-threaded.
    [MethodImpl(MethodImplOptions.NoInlining)]
    async ValueTask IAsyncDisposable.DisposeAsync()
    {
        await Task.CompletedTask;
        _recorder.LastType = typeof(T);
    }
}

public static class ResolvedConstrainedAsyncCall
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task AwaitUsing(Recorder recorder)
    {
        await using (new ExplicitAsyncDisposable<Marker>(recorder)) { }
    }

    [Fact]
    public static void TestEntryPoint()
    {
        Recorder recorder = new Recorder();
        AwaitUsing(recorder).GetAwaiter().GetResult();
        Assert.Equal(typeof(Marker), recorder.LastType);
    }
}
