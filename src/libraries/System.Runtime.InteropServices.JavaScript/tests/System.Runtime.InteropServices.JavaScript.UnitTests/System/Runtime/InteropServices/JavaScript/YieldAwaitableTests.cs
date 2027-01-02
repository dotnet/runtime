// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.InteropServices.JavaScript.Tests
{
    public class YieldAwaitableTests : IAsyncLifetime
    {
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task TaskYieldsToBrowserLoop(bool useAwaiter)
        {
            Thread callingThread = Thread.CurrentThread;
            string? contextType = SynchronizationContext.Current?.GetType().FullName;
            (Thread Thread, bool TimerRan, bool MicrotaskRan) result;
            JavaScriptTestHelper.BeforeYield();

            if (useAwaiter)
            {
                var completion = new TaskCompletionSource<(Thread, bool, bool)>();
                Task.Yield().GetAwaiter().OnCompleted(() => completion.SetResult(CaptureResult()));
                result = await completion.Task;
            }
            else
            {
                await Task.Yield();
                result = CaptureResult();
            }

            Assert.Same(callingThread, result.Thread);
            Assert.True(result.TimerRan && result.MicrotaskRan,
                $"Expected the timer and microtask before the continuation. Timer: {result.TimerRan}, microtask: {result.MicrotaskRan}, context: {contextType}.");

            static (Thread, bool, bool) CaptureResult() =>
                (Thread.CurrentThread, JavaScriptTestHelper.IsSetTimeoutHit(), JavaScriptTestHelper.IsPromiseThenHit());
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public async Task TaskDelay0DoesNotYieldToBrowserLoop()
        {
            JavaScriptTestHelper.BeforeYield();
            await Task.Delay(0);
            Assert.False(JavaScriptTestHelper.IsSetTimeoutHit());
            Assert.False(JavaScriptTestHelper.IsPromiseThenHit());
        }

        [Fact]
        public async Task TaskDelay1YieldsToBrowserLoop()
        {
            JavaScriptTestHelper.BeforeYield();
            await Task.Delay(1);
            Assert.True(JavaScriptTestHelper.IsSetTimeoutHit());
            Assert.True(JavaScriptTestHelper.IsPromiseThenHit());
        }

        public async Task InitializeAsync()
        {
            await JavaScriptTestHelper.InitializeAsync();
            await Task.Delay(100);
        }

        public async Task DisposeAsync()
        {
            await JavaScriptTestHelper.DisposeAsync();
        }
    }
}
