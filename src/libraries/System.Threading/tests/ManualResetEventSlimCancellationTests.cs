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
            CancellationTokenSource[] sources = new CancellationTokenSource[4];
            Task[] cancelled = new Task[4];
            Task[] live = new Task[4];
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    sources[i] = new CancellationTokenSource();
                    CancellationToken token = sources[i].Token;
                    cancelled[i] = Task.Run(() => EnsureOperationCanceledExceptionThrown(() => mres.Wait(token), token));
                    live[i] = Task.Run(() => mres.Wait(CancellationToken.None));
                }
                for (int i = 0; i < 4; i++)
                {
                    sources[i].Cancel();
                }
                Assert.True(Task.WaitAll(cancelled, TimeSpan.FromSeconds(10)), "A waiter stayed blocked after its token was cancelled.");
            }
            finally
            {
                mres.Set();
                Assert.True(Task.WaitAll(live, TimeSpan.FromSeconds(10)), "A live waiter stayed blocked after the event was set.");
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
