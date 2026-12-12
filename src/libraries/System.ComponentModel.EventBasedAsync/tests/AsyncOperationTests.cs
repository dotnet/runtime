// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace System.ComponentModel.EventBasedAsync.Tests
{
    public class AsyncOperationTests
    {
        private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

        [Fact]
        public static Task Noop()
        {
            return Task.Run(async () =>
            {
                var operation = new TestAsyncOperation(_ => Task.CompletedTask);
                AsyncCompletedEventArgs result = await operation.WaitAsync();
                Assert.False(result.Cancelled);
                Assert.Null(result.Error);
            });
        }

        [Fact]
        public static Task ThrowAfterAsyncComplete()
        {
            return Task.Run(async () =>
            {
                var operation = new TestAsyncOperation(_ => Task.CompletedTask);
                Assert.Null((await operation.WaitAsync()).Error);

                SendOrPostCallback noopCallback = state => { };
                Assert.Throws<InvalidOperationException>(() => operation.AsyncOperation.Post(noopCallback, null));
                Assert.Throws<InvalidOperationException>(() => operation.AsyncOperation.PostOperationCompleted(noopCallback, null));
                Assert.Throws<InvalidOperationException>(() => operation.AsyncOperation.OperationCompleted());
            });
        }

        [Fact]
        public static Task ThrowAfterSynchronousComplete()
        {
            return Task.Run(() =>
            {
                var operation = AsyncOperationManager.CreateOperation(null);
                operation.OperationCompleted();

                SendOrPostCallback noopCallback = state => { };
                Assert.Throws<InvalidOperationException>(() => operation.Post(noopCallback, null));
                Assert.Throws<InvalidOperationException>(() => operation.PostOperationCompleted(noopCallback, null));
                Assert.Throws<InvalidOperationException>(() => operation.OperationCompleted());
            });
        }

        [Fact]
        public static Task Cancel()
        {
            return Task.Run(async () =>
            {
                var operation = new TestAsyncOperation(completion => completion);
                operation.Cancel();
                AsyncCompletedEventArgs result = await operation.WaitAsync();
                Assert.True(result.Cancelled);
                Assert.Null(result.Error);
            });
        }

        [Fact]
        public static Task Throw()
        {
            return Task.Run(async () =>
            {
                var error = new TestException("Test throw");
                var operation = new TestAsyncOperation(_ => throw error);
                AsyncCompletedEventArgs result = await operation.WaitAsync();
                Assert.Same(error, result.Error);
            });
        }

        [Fact]
        public static void PostNullDelegate()
        {
            // the xUnit SynchronizationContext - AsyncTestSyncContext interferes with the current SynchronizationContext
            // used by AsyncOperation when there is exception thrown -> the SC.OperationCompleted() is not called.
            // use  new SC here to avoid this issue
            var original = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);

                // Pass a non-null state just to emphasize we're only testing passing a null delegate
                var state = new object();
                var operation = AsyncOperationManager.CreateOperation(state);
                Assert.Throws<ArgumentNullException>(() => operation.Post(null, state));
                Assert.Throws<ArgumentNullException>(() => operation.PostOperationCompleted(null, state));
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(original);
            }
        }

        // A simple wrapper for AsyncOperation which executes the specified delegate and a completion handler asynchronously.
        private sealed class TestAsyncOperation
        {
            private readonly object _operationId = new object();
            private readonly TaskCompletionSource<object> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private readonly Task _worker;
            private int _completionPosted;

            public AsyncOperation AsyncOperation { get; }

            public TestAsyncOperation(Func<Task, Task> executeAsync)
            {
                AsyncOperation = AsyncOperationManager.CreateOperation(_operationId);
                Assert.Same(_operationId, AsyncOperation.UserSuppliedState);
                Assert.Same(AsyncOperationManager.SynchronizationContext, AsyncOperation.SynchronizationContext);

                var worker = new TaskCompletionSource<Task>(TaskCreationOptions.RunContinuationsAsynchronously);
                AsyncOperation.Post(state => worker.SetResult(ExecuteWorkerAsync(state, executeAsync)), _operationId);
                _worker = worker.Task.Unwrap();
            }

            public async Task<AsyncCompletedEventArgs> WaitAsync()
            {
                await _worker.WaitAsync(s_timeout);
                var result = Assert.IsType<AsyncCompletedEventArgs>(await _completion.Task.WaitAsync(s_timeout));
                Assert.Same(_operationId, result.UserState);
                return result;
            }

            public void Cancel() => PostCompletion(cancelled: true);

            private async Task ExecuteWorkerAsync(object operationId, Func<Task, Task> executeAsync)
            {
                Assert.Same(_operationId, operationId);

                Exception exception = null;

                try
                {
                    await executeAsync(_completion.Task);
                }
                catch (Exception e)
                {
                    exception = e;
                }

                PostCompletion(exception: exception);
            }

            private void PostCompletion(Exception exception = null, bool cancelled = false)
            {
                if (Interlocked.Exchange(ref _completionPosted, 1) == 0)
                {
                    AsyncOperation.PostOperationCompleted(
                        _completion.SetResult,
                        new AsyncCompletedEventArgs(exception, cancelled, _operationId));
                }
            }
        }
    }
}
