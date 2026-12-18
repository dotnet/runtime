// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

public class Async2EnvStackTrace
{
    [Fact]
    public static void TestEntryPoint()
    {
        AsyncEntry().GetAwaiter().GetResult();
    }

    [System.Runtime.CompilerServices.RuntimeAsyncMethodGeneration(false)]
    private static async Task AsyncEntry()
    {
        (string preAwait, string postAwait) = await OuterMethod();

        // With hiding ON (default), pre-await and post-await traces should
        // both contain only the runtime async method chain.
        Assert.True(
            preAwait.Contains(nameof(MiddleMethod), StringComparison.Ordinal),
            "Expected pre-await trace to contain " + nameof(MiddleMethod) + "." + Environment.NewLine + preAwait);
        Assert.True(
            preAwait.Contains(nameof(OuterMethod), StringComparison.Ordinal),
            "Expected pre-await trace to contain " + nameof(OuterMethod) + "." + Environment.NewLine + preAwait);

        // MiddleMethod captures Environment.StackTrace after InnerMethod completes
        // and MiddleMethod resumes via continuation dispatch.
        Assert.True(
            postAwait.Contains(nameof(MiddleMethod), StringComparison.Ordinal),
            "Expected post-await trace to contain " + nameof(MiddleMethod) + "." + Environment.NewLine + postAwait);

        // OuterMethod is NOT on the physical stack (it's a suspended caller),
        // but runtime async continuation tracking should inject it into the trace.
        Assert.True(
            postAwait.Contains(nameof(OuterMethod), StringComparison.Ordinal),
            "Expected post-await trace to contain " + nameof(OuterMethod) + "." + Environment.NewLine + postAwait);

        // The internal dispatch frame (DispatchContinuations) should be
        // filtered out of the visible stack trace.
        Assert.False(
            postAwait.Contains("DispatchContinuations", StringComparison.Ordinal),
            "Expected Environment.StackTrace not to contain DispatchContinuations." + Environment.NewLine + postAwait);

        // Non-async callers (e.g. AsyncEntry, TestEntryPoint) should be hidden
        // from the pre-await trace, making it consistent with the post-await trace.
        Assert.False(
            preAwait.Contains(nameof(AsyncEntry), StringComparison.Ordinal),
            "Expected pre-await trace not to contain " + nameof(AsyncEntry) + " when hiding is enabled." + Environment.NewLine + preAwait);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(string, string)> OuterMethod()
    {
        return await MiddleMethod();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(string, string)> MiddleMethod()
    {
        // Capture BEFORE the blocking await (physical call stack is intact)
        string preAwait = Environment.StackTrace;

        await InnerMethod();

        // Capture AFTER the blocking await (resumed via DispatchContinuations)
        string postAwait = Environment.StackTrace;

        return (preAwait, postAwait);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task InnerMethod()
    {
        await Task.Delay(1);
    }

    // Mirrors a server pipeline where a synchronous Task-returning method and a delegate sit
    // between async methods, so each layer awaits a separate task rather than calling directly.
    [Fact]
    public static void TestAwaiterChainAcrossTaskBoundaries()
    {
        string trace = ServerLoopAsync().GetAwaiter().GetResult();

        int handlerIndex = trace.IndexOf(nameof(HandlerAsync), StringComparison.Ordinal);
        int middlewareIndex = trace.IndexOf(nameof(MiddlewareAsync), StringComparison.Ordinal);
        int pipelineIndex = trace.IndexOf(nameof(Pipeline), StringComparison.Ordinal);
        int serverLoopIndex = trace.IndexOf(nameof(ServerLoopAsync), StringComparison.Ordinal);

        Assert.True(handlerIndex >= 0, "Expected trace to contain " + nameof(HandlerAsync) + "." + Environment.NewLine + trace);
        Assert.True(middlewareIndex > handlerIndex, "Expected " + nameof(MiddlewareAsync) + " after " + nameof(HandlerAsync) + "." + Environment.NewLine + trace);
        Assert.True(serverLoopIndex > middlewareIndex, "Expected " + nameof(ServerLoopAsync) + " after " + nameof(MiddlewareAsync) + "." + Environment.NewLine + trace);

        // ServerLoopAsync awaits Pipeline through its async thunk. CoreCLR shows the thunk as Pipeline,
        // NativeAOT hides it; when shown it must be in its logical position.
        Assert.True(
            pipelineIndex < 0 || (pipelineIndex > middlewareIndex && pipelineIndex < serverLoopIndex),
            "Expected " + nameof(Pipeline) + " between " + nameof(MiddlewareAsync) + " and " + nameof(ServerLoopAsync) + "." + Environment.NewLine + trace);

        Assert.False(
            trace.Contains("DispatchContinuations", StringComparison.Ordinal),
            "Expected trace not to contain DispatchContinuations." + Environment.NewLine + trace);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string> ServerLoopAsync()
    {
        return await Pipeline();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task<string> Pipeline()
    {
        return MiddlewareAsync(HandlerAsync);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string> MiddlewareAsync(Func<Task<string>> next)
    {
        return await next();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<string> HandlerAsync()
    {
        await Task.Delay(1);
        return Environment.StackTrace;
    }
}
