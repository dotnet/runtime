// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Xunit;

namespace System.Threading.Tests
{
    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
    public static class ManualResetEventCancellationTests
    {
        [Fact]
        public static void CancelBeforeWait()
        {
            ManualResetEventSlim mres = new ManualResetEventSlim();
            CancellationTokenSource cs = new CancellationTokenSource();
            cs.Cancel();
            CancellationToken ct = cs.Token;

            const int millisec = 100;
            TimeSpan timeSpan = new TimeSpan(100);

            EnsureOperationCanceledExceptionThrown(() => mres.Wait(ct), ct);
            EnsureOperationCanceledExceptionThrown(() => mres.Wait(millisec, ct), ct);
            EnsureOperationCanceledExceptionThrown(() => mres.Wait(timeSpan, ct), ct);
            mres.Dispose();
        }

        [Fact]
        public static void CancelAfterWait()
        {
            CancellationTokenSource cancellationTokenSource = new CancellationTokenSource();
            CancellationToken cancellationToken = cancellationTokenSource.Token;

            ManualResetEventSlim mres = new ManualResetEventSlim();

            Task.Run(
                () =>
                {
                    for (int i = 0; i < 400; i++) ;
                    cancellationTokenSource.Cancel();
                }
                );

            //Now wait.. the wait should abort and an exception should be thrown
            EnsureOperationCanceledExceptionThrown(() => mres.Wait(cancellationToken), cancellationToken);

            // the token should not have any listeners.
            // currently we don't expose this.. but it was verified manually
        }

        [Fact]
        public static void CancelWaitersOneByOne()
        {
            // Regression test for https://github.com/dotnet/runtime/issues/138999:
            // cancelling waiters one by one used to leave one blocked until the
            // event was set, when a cancellation arrived after the waiter's token
            // check and before it started waiting.
            for (int round = 0; round < 200; round++)
            {
                using ManualResetEventSlim mres = new ManualResetEventSlim();
                // Each cancellable waiter signals this just before it calls
                // Wait, so no token is cancelled until all four waiters have
                // started and are about to enter Wait. Without this, the
                // tokens could be cancelled before any waiter had started,
                // and the waits would throw at the entry check in WaitCore
                // without ever exercising the lost-wakeup path.
                using CountdownEvent ready = new CountdownEvent(4);
                CancellationTokenSource[] sources = new CancellationTokenSource[4];
                Task[] cancelled = new Task[4];
                Task[] live = new Task[4];
                try
                {
                    for (int i = 0; i < 4; i++)
                    {
                        sources[i] = new CancellationTokenSource();
                        CancellationToken token = sources[i].Token;
                        cancelled[i] = Task.Run(() =>
                        {
                            ready.Signal();
                            EnsureOperationCanceledExceptionThrown(() => mres.Wait(token), token);
                        });
                        live[i] = Task.Run(() => mres.Wait(CancellationToken.None));
                    }

                    // Bounded wait for the waiters to be ready. Cancel
                    // immediately afterwards, with no extra delay: the
                    // cancellation must land while the waiters are entering
                    // Wait, in the window between WaitCore's top-of-loop token
                    // check and Lock.Wait that the fix closes. Waiting longer
                    // would let them block first, after which the cancellation
                    // callback's PulseAll would wake them even without the fix.
                    Assert.True(ready.Wait(TimeSpan.FromSeconds(10)), "Not all waiters started within 10 seconds.");

                    for (int i = 0; i < 4; i++)
                    {
                        sources[i].Cancel();
                    }
                    Assert.True(Task.WaitAll(cancelled, TimeSpan.FromSeconds(10)), "A waiter stayed blocked after its token was cancelled.");
                }
                finally
                {
                    mres.Set();
                // Join the cancelled waiters too, before disposing their sources
                // below. If the try block failed while a cancelled waiter was still
                // blocked, setting the event lets it finish instead of leaking a
                // blocked task. WaitAll then faults with an AggregateException from
                // the cancelled tasks; that is expected here, so swallow it rather
                // than let cleanup mask the original failure. Filter out nulls in
                // case the try block failed before every task was created.
                try
                {
                    Task.WaitAll(Array.FindAll(cancelled, task => task != null), TimeSpan.FromSeconds(10));
                }
                catch (AggregateException)
                {
                }
                    Assert.True(Task.WaitAll(Array.FindAll(live, task => task != null), TimeSpan.FromSeconds(10)), "A live waiter stayed blocked after the event was set.");
                    foreach (CancellationTokenSource source in sources)
                    {
                        source?.Dispose();
                    }
                }
            }
        }

        private static void EnsureOperationCanceledExceptionThrown(Action action, CancellationToken token)
        {
            OperationCanceledException operationCanceledEx =
                Assert.Throws<OperationCanceledException>(action);
            Assert.Equal(token, operationCanceledEx.CancellationToken);
        }
    }
}
