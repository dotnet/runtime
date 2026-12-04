// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

public class Async2SynchronizationContext
{
    [Fact]
    public static async Task TestSyncContextContinue()
    {
        SynchronizationContext.SetSynchronizationContext(new MySyncContext());
        await TestSyncContextContinueAsync();
    }

    private static async Task TestSyncContextContinueAsync()
    {
        MySyncContext context = (MySyncContext)SynchronizationContext.Current;
        await WrappedYieldToThreadPool(suspend: false);
        Assert.Same(context, SynchronizationContext.Current);

        await WrappedYieldToThreadPool(suspend: true);
        Assert.Same(context, SynchronizationContext.Current);

        await WrappedYieldToThreadPool(suspend: true).ConfigureAwait(true);
        Assert.Same(context, SynchronizationContext.Current);

        await WrappedYieldToThreadPool(suspend: false).ConfigureAwait(false);
        Assert.Same(context, SynchronizationContext.Current);

        // Currently disabled since ConfigureAwait does not become a runtime async call,
        // and this has a race condition until it does (where the callee finishes before
        // we check IsCompleted on the awaiter).
        //await WrappedYieldToThreadPool(suspend: true).ConfigureAwait(false);
        //Assert.Null(SynchronizationContext.Current);
        //
        //await WrappedYieldToThreadWithCustomSyncContext();
        //Assert.Null(SynchronizationContext.Current);
    }

    private static async Task WrappedYieldToThreadPool(bool suspend)
    {
        if (suspend)
        {
            await Task.Yield();
        }
    }

    private static async Task WrappedYieldToThreadWithCustomSyncContext()
    {
        Assert.Null(SynchronizationContext.Current);
        await new YieldToThreadWithCustomSyncContext();
        Assert.True(SynchronizationContext.Current is MySyncContext { });
    }

    private class MySyncContext : SynchronizationContext
    {
        public int NumPosts;

        public override void Post(SendOrPostCallback d, object state)
        {
            NumPosts++;
            ThreadPool.UnsafeQueueUserWorkItem(_ =>
            {
                SynchronizationContext prevContext = Current;
                try
                {
                    SetSynchronizationContext(this);
                    d(state);
                }
                finally
                {
                    SetSynchronizationContext(prevContext);
                }
            }, null);
        }
    }

    private struct YieldToThreadWithCustomSyncContext : ICriticalNotifyCompletion
    {
        public YieldToThreadWithCustomSyncContext GetAwaiter() => this;

        public void UnsafeOnCompleted(Action continuation)
        {
            new Thread(state =>
            {
                SynchronizationContext.SetSynchronizationContext(new MySyncContext());
                continuation();
            }).Start();
        }

        public void OnCompleted(Action continuation)
        {
            throw new NotImplementedException();
        }

        public bool IsCompleted => false;

        public void GetResult() { }
    }

    [Fact]
    public static async Task TestSyncContextSaveRestore()
    {
        SynchronizationContext.SetSynchronizationContext(new SyncContextWithoutRestore());
        await TestSyncContextSaveRestoreAsync();
    }

    private static async Task TestSyncContextSaveRestoreAsync()
    {
        Assert.True(SynchronizationContext.Current is SyncContextWithoutRestore);
        await ClearSyncContext();
        Assert.True(SynchronizationContext.Current is SyncContextWithoutRestore);
    }

    private static async Task ClearSyncContext()
    {
        SynchronizationContext.SetSynchronizationContext(null);
    }

    [Fact]
    public static async Task TestSyncContextNotRestored()
    {
        SynchronizationContext.SetSynchronizationContext(new SyncContextWithoutRestore());
        await TestSyncContextNotRestoredAsync();
    }

    private static async Task TestSyncContextNotRestoredAsync()
    {
        Assert.True(SynchronizationContext.Current is SyncContextWithoutRestore);
        await SuspendThenClearSyncContext();
        Assert.Null(SynchronizationContext.Current);
    }

    private static async Task SuspendThenClearSyncContext()
    {
        Assert.True(SynchronizationContext.Current is SyncContextWithoutRestore);
        SyncContextWithoutRestore syncCtx = (SyncContextWithoutRestore)SyncContextWithoutRestore.Current;
        Assert.Equal(0, syncCtx.NumPosts);

        await Task.Yield();
        Assert.Null(SynchronizationContext.Current);
        Assert.Equal(1, syncCtx.NumPosts);
    }

    private class SyncContextWithoutRestore : SynchronizationContext
    {
        public int NumPosts;

        public override void Post(SendOrPostCallback d, object state)
        {
            NumPosts++;
            ThreadPool.UnsafeQueueUserWorkItem(_ =>
            {
                d(state);
            }, null);
        }
    }

    [Fact]
    public static async Task TestContinueOnCorrectSyncContextAsync()
    {
        MySyncContext context1 = new MySyncContext();
        MySyncContext context2 = new MySyncContext();

        SynchronizationContext.SetSynchronizationContext(context1);
        await SetContext(context2, suspend: false);
        Assert.True(SynchronizationContext.Current == context1);

        await SetContext(context2, suspend: true);
        Assert.True(SynchronizationContext.Current == context1);
    }

    private static async Task SetContext(SynchronizationContext context, bool suspend)
    {
        SynchronizationContext.SetSynchronizationContext(context);

        if (suspend)
            await Task.Yield();
    }

    [Fact]
    public static async Task TestNoSyncContextInRuntimeCallableThunk()
    {
        SynchronizationContext.SetSynchronizationContext(new MySyncContext());
        Task task = TestNoSyncContextInRuntimeCallableThunkAsync();
#pragma warning disable xUnit1030 // Keep the test's own continuation from posting to the context under test.
        await task.ConfigureAwait(false);
#pragma warning restore xUnit1030
    }

    private static async Task TestNoSyncContextInRuntimeCallableThunkAsync()
    {
        MySyncContext syncCtx = (MySyncContext)SynchronizationContext.Current;
        await Task.Delay(100).ConfigureAwait(false);
        Assert.Equal(0, syncCtx.NumPosts);
    }

    [Fact]
    public static async Task TestAsyncToSyncContextSwitchAsync()
    {
        MySyncContext context1 = new MySyncContext();
        MySyncContext context2 = new MySyncContext();
        SynchronizationContext.SetSynchronizationContext(context1);
        await SyncMethodThatSwitchesContext(context2);
        Assert.Same(context2, SynchronizationContext.Current);
    }

    private static Task SyncMethodThatSwitchesContext(MySyncContext context)
    {
        SynchronizationContext.SetSynchronizationContext(context);
        return Task.CompletedTask;
    }

    [Fact]
    public static async Task TestTransparentAwaitPostsFromCompletingThread()
    {
        ThreadRecordingSyncContext context = new ThreadRecordingSyncContext();
        SynchronizationContext.SetSynchronizationContext(context);
        await TestTransparentAwaitPostsFromCompletingThreadAsync(context);
    }

    // Awaiting a non-async Task-returning method goes through its async variant thunk, which awaits the task
    // transparently. Like classic async, the resumption must be posted to the captured context by the thread that
    // completes the task, not after a hop through the thread pool, which may be saturated.
    private static async Task TestTransparentAwaitPostsFromCompletingThreadAsync(ThreadRecordingSyncContext context)
    {
        for (int delayMs = 10; ; delayMs *= 2)
        {
            TaskCompletionSource tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Thread completer = new Thread(() =>
            {
                Thread.Sleep(delayMs);
                tcs.SetResult();
            });
            int postsBefore = context.NumPosts;
            completer.Start();

            await ReturnTaskNotAsync(tcs.Task);

            Assert.Same(context, SynchronizationContext.Current);
            if (context.NumPosts > postsBefore)
            {
                Assert.Equal(postsBefore + 1, context.NumPosts);
                Assert.Equal(completer.ManagedThreadId, context.LastPostThreadId);
                return;
            }

            // The task completed before the await suspended; retry with a longer delay.
            Assert.True(delayMs < 10_000);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Task ReturnTaskNotAsync(Task task) => task;

    private class ThreadRecordingSyncContext : SynchronizationContext
    {
        public volatile int NumPosts;
        public volatile int LastPostThreadId;

        public override void Post(SendOrPostCallback d, object state)
        {
            LastPostThreadId = Environment.CurrentManagedThreadId;
            NumPosts++;
            ThreadPool.UnsafeQueueUserWorkItem(_ =>
            {
                SynchronizationContext prevContext = Current;
                try
                {
                    SetSynchronizationContext(this);
                    d(state);
                }
                finally
                {
                    SetSynchronizationContext(prevContext);
                }
            }, null);
        }
    }
}
