// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Threading;
using Xunit;

namespace System.Runtime.InteropServices.JavaScript.Tests
{

    // TODO test:
    // JSExport 2x
    // ProxyContext flow, child thread, child task
    // use JSObject after JSWebWorker finished, especially HTTP
    // event pipe
    // JS setTimeout till after JSWebWorker close
    // synchronous .Wait for JS setTimeout on the same thread -> deadlock problem **7)**

    public class WebWorkerTest : WebWorkerTestBase
    {
        #region Executors

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task Executor_Cancellation(Executor executor)
        {
            var cts = new CancellationTokenSource();

            TaskCompletionSource ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var canceledTask = executor.Execute(() =>
            {
                TaskCompletionSource never = new TaskCompletionSource();
                ready.SetResult();
                return never.Task;
            }, cts.Token);

            await ready.Task;

            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledTask);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task JSDelay_Cancellation(Executor executor)
        {
            var cts = new CancellationTokenSource();
            TaskCompletionSource ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var canceledTask = executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.CreateDelay(), cts.Token);

                var never = WebWorkerTestHelper.JSDelay(int.MaxValue);
                ready.SetResult();
                await never;
            }, cts.Token);

            await ready.Task;

            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledTask);
        }

        [Theory, MemberData(nameof(GetBlockingFriendlyTargetThreads))]
        public async Task JSDelay_Blocking_Wait(Executor executor)
        {
            var cts = new CancellationTokenSource();
            var blockedTask = executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.CreateDelay(), cts.Token);
                var promise = WebWorkerTestHelper.JSDelay(100);
                promise.Wait();
            }, cts.Token);

            await blockedTask;
        }

        [Theory, MemberData(nameof(GetBlockingFriendlyTargetThreads))]
        public async Task JSDelay_Blocking_GetResult(Executor executor)
        {
            var cts = new CancellationTokenSource();
            var blockedTask = executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.CreateDelay(), cts.Token);
                var promise = WebWorkerTestHelper.JSDelay(100);
                promise.GetAwaiter().GetResult();
            }, cts.Token);

            await blockedTask;
        }

        [Fact]
        public async Task JSSynchronizationContext_Send_Post_Items_Cancellation()
        {
            var cts = new CancellationTokenSource();

            ManualResetEventSlim blocker = new ManualResetEventSlim(false);
            TaskCompletionSource never = new TaskCompletionSource();
            TaskCompletionSource canceled = new TaskCompletionSource();
            SynchronizationContext capturedSynchronizationContext = null;
            TaskCompletionSource jswReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource sendReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource postReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var canceledTask = JSWebWorker.RunAsync(() =>
            {
                capturedSynchronizationContext = SynchronizationContext.Current;
                jswReady.SetResult();

                // blocking the worker, so that JSSynchronizationContext could enqueue next tasks
                Thread.ForceBlockingWait(static (b) => ((ManualResetEventSlim)b).Wait(), blocker);

                return never.Task;
            }, cts.Token);

            await jswReady.Task;
            Assert.Equal("System.Runtime.InteropServices.JavaScript.JSSynchronizationContext", capturedSynchronizationContext!.GetType().FullName);

            var shouldNotHitSend = false;
            var shouldNotHitPost = false;
            var hitAfterPost = false;
            var hitAfterSend = false;

            var canceledSend = Task.Run(() =>
            {
                sendReady.SetResult();
                // this will be blocked until blocker.Set()
                try
                {
                    capturedSynchronizationContext.Send(_ =>
                    {
                        // then it should get canceled and not executed
                        shouldNotHitSend = true;
                    }, null);
                }
                catch (Exception ex)
                {
                    return Task.FromException(ex);
                }
                hitAfterSend = true;
                return Task.FromException(new Exception("Should be unreachable"));
            });

            var canceledPost = Task.Run(() =>
            {
                try
                {
                    capturedSynchronizationContext.Post(_ =>
                    {
                        // then it should get canceled and not executed
                        shouldNotHitPost = true;
                    }, null);
                }
                catch (Exception ex)
                {
                    WebWorkerTestHelper.Log("Unexpected exception " + ex);
                    postReady.SetException(ex);
                    return Task.FromException(ex);
                }
                hitAfterPost = true;
                postReady.SetResult();
                return Task.CompletedTask;
            });

            // make sure that jobs got the chance to enqueue
            await postReady.Task;
            await sendReady.Task;
            await Task.Delay(200);

            // this could should be delivered immediately
            cts.Cancel();

            // now we release helpers to use capturedSynchronizationContext
            canceled.SetResult();

            // this will unblock the current pending work item
            blocker.Set();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledSend);
            await canceledPost; // this shouldn't throw

            Assert.False(shouldNotHitSend);
            Assert.False(shouldNotHitPost);
            Assert.True(hitAfterPost);
            Assert.False(hitAfterSend);
        }

        [Fact]
        public async Task JSSynchronizationContext_Send_Post_To_Canceled()
        {
            var cts = new CancellationTokenSource();

            TaskCompletionSource never = new TaskCompletionSource();
            SynchronizationContext capturedSynchronizationContext = null;
            TaskCompletionSource jswReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            JSObject capturedGlobalThis = null;

            var canceledTask = JSWebWorker.RunAsync(() =>
            {
                capturedSynchronizationContext = SynchronizationContext.Current;
                capturedGlobalThis = JSHost.GlobalThis;
                jswReady.SetResult();
                return never.Task;
            }, cts.Token);

            await jswReady.Task;
            Assert.Equal("System.Runtime.InteropServices.JavaScript.JSSynchronizationContext", capturedSynchronizationContext!.GetType().FullName);

            cts.Cancel();

            // give it chance to dispose the thread
            await Task.Delay(100);

            Assert.True(capturedGlobalThis.IsDisposed);

            var shouldNotHitSend = false;
            var shouldNotHitPost = false;

            Assert.Throws<ObjectDisposedException>(() =>
            {
                capturedGlobalThis.HasProperty("document");
            });

            Assert.Throws<ObjectDisposedException>(() =>
            {
                capturedSynchronizationContext.Send(_ =>
                {
                    // then it should get canceled and not executed
                    shouldNotHitSend = true;
                }, null);
            });

            // dropped, not to crash await continuations
            capturedSynchronizationContext.Post(_ =>
            {
                // then it should get canceled and not executed
                shouldNotHitPost = true;
            }, null);
            await Task.Delay(100);

            Assert.False(shouldNotHitSend);
            Assert.False(shouldNotHitPost);
        }

        [Fact]
        public async Task JSObject_Call_Racing_JSWebWorker_Stop()
        {
            for (int i = 0; i < 20; i++)
            {
                using var cts = new CancellationTokenSource();
                var ready = new TaskCompletionSource<JSObject>(TaskCreationOptions.RunContinuationsAsynchronously);
                var never = new TaskCompletionSource();

                var worker = JSWebWorker.RunAsync(() =>
                {
                    ready.SetResult(JSHost.GlobalThis);
                    return never.Task;
                }, cts.Token);
                JSObject workerGlobalThis = await ready.Task;

                // calls from another thread into the realm, until it stops
                var caller = Task.Run(() =>
                {
                    while (true)
                    {
                        try
                        {
                            workerGlobalThis.HasProperty("self");
                        }
                        catch (ObjectDisposedException)
                        {
                            return;
                        }
                    }
                });
                await Task.Delay(i % 5);
                cts.Cancel();

                await caller.WaitAsync(TimeSpan.FromSeconds(30));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker);
            }
        }

        [Fact]
        public async Task JSObject_Of_Different_Realms_In_One_Call_Throws()
        {
            using var cts = CreateTestCaseTimeoutSource();
            JSObject uiGlobalThis = JSHost.GlobalThis;

            await JSWebWorker.RunAsync(() =>
            {
                var ex = Assert.Throws<InvalidOperationException>(() => JSHost.GlobalThis.SetProperty("uiGlobalThis", uiGlobalThis));
                Assert.Contains($"the JSWebWorker of managed thread {Environment.CurrentManagedThreadId}", ex.Message);
                Assert.Contains("the UI thread", ex.Message);
                return Task.CompletedTask;
            }, cts.Token);
        }

        [ActiveIssue("https://github.com/dotnet/runtime/issues/96628#issuecomment-1907602744")]
        [Fact]
        // this will say something like `JSSynchronizationContext is still installed on worker 0x4ff0030.` in the console during shutdown.
        public async Task JSWebWorker_Abandon_Running()
        {
            TaskCompletionSource never = new TaskCompletionSource();
            TaskCompletionSource ready = new TaskCompletionSource();

#pragma warning disable CS4014
            // intentionally not awaiting it
            JSWebWorker.RunAsync(() =>
            {
                ready.SetResult();
                return never.Task;
            }, CancellationToken.None);
#pragma warning restore CS4014

            await ready.Task;

            // it should not get collected
            GC.Collect();

            // it should not prevent mono and the test suite from exiting
        }

        [Fact]
        // this will say something like `JSSynchronizationContext is still installed on worker 0x4ff0030.` in the console during shutdown.
        public async Task JSWebWorker_Abandon_Running_JS()
        {
            TaskCompletionSource ready = new TaskCompletionSource();

#pragma warning disable CS4014
            // intentionally not awaiting it
            JSWebWorker.RunAsync(async () =>
            {
                await WebWorkerTestHelper.CreateDelay();
                var never = WebWorkerTestHelper.JSDelay(int.MaxValue);
                ready.SetResult();
                await never;
            }, CancellationToken.None);
#pragma warning restore CS4014

            await ready.Task;

            // it should not get collected
            GC.Collect();

            // it should not prevent mono and the test suite from exiting
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task Executor_Propagates(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            bool hit = false;
            var failedTask = executor.Execute(() =>
            {
                hit = true;
                throw new InvalidOperationException("Test");
            }, cts.Token);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => failedTask);
            Assert.True(hit);
            Assert.Equal("Test", ex.Message);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task Executor_Propagates_After_Delay(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            bool hit = false;
            var failedTask = executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.CreateDelay(), cts.Token);
                await WebWorkerTestHelper.JSDelay(10);

                hit = true;
                throw new InvalidOperationException("Test");
            }, cts.Token);

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () => await failedTask);
            Assert.True(hit);
            Assert.Equal("Test", ex.Message);
        }

        #endregion

        #region Console, Yield, Delay, Timer

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task ManagedConsole(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(() =>
            {
                Console.WriteLine("C# Hello from ManagedThreadId: " + Environment.CurrentManagedThreadId);
                return Task.CompletedTask;
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task JSConsole(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(() =>
            {
                WebWorkerTestHelper.Log("JS Hello from ManagedThreadId: " + Environment.CurrentManagedThreadId);
                return Task.CompletedTask;
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task NativeThreadId(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.InitializeAsync(), cts.Token);

                // managed code never runs on a pthread with JS event loop, JSWebWorker pairs the managed thread with a JS realm on another pthread,
                // which serves all JSImport calls of the managed thread
                var jsTid = WebWorkerTestHelper.GetTid();
                await Task.Yield();
                Assert.Equal(jsTid, WebWorkerTestHelper.GetTid());

                await WebWorkerTestHelper.DisposeAsync();
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task ThreadingTimer(Executor executor)
        {
            var hit = false;
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                TaskCompletionSource tcs = new TaskCompletionSource();
                WebWorkerTestHelper.Log("ThreadingTimer: Start Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " ManagedThreadId: " + Environment.CurrentManagedThreadId);

                using var timer = new Timer(_ =>
                {
                    Assert.NotEqual(1, Environment.CurrentManagedThreadId);
                    Assert.True(Thread.CurrentThread.IsThreadPoolThread);
                    hit = true;
                    tcs.SetResult();
                }, null, 100, Timeout.Infinite);

                await tcs.Task;
            }, cts.Token);

            WebWorkerTestHelper.Log("ThreadingTimer: End Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " ManagedThreadId: " + Environment.CurrentManagedThreadId);
            Assert.True(hit);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task JSDelay_ContinueWith_Async(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.CreateDelay(), cts.Token);

                await WebWorkerTestHelper.JSDelay(10).ContinueWith(_ =>
                {
                    Assert.True(Thread.CurrentThread.IsThreadPoolThread);
                }, TaskContinuationOptions.RunContinuationsAsynchronously);
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task JSDelay_ContinueWith_Sync(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.CreateDelay(), cts.Token);

                await WebWorkerTestHelper.JSDelay(10).ContinueWith(_ =>
                {
                    Assert.True(Thread.CurrentThread.IsThreadPoolThread);
                }, TaskContinuationOptions.ExecuteSynchronously); // ExecuteSynchronously is ignored
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task JSDelay_ConfigureAwait_True(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.CreateDelay(), cts.Token);

                await WebWorkerTestHelper.JSDelay(10).ConfigureAwait(true);

                executor.AssertAwaitCapturedContext();
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task JSDelay_ConfigureAwait_False(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.CreateDelay(), cts.Token);

                await WebWorkerTestHelper.JSDelay(10).ConfigureAwait(false);

                // resolve/reject on I/O thread -> thread pool
                Assert.True(Thread.CurrentThread.IsThreadPoolThread);
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task ManagedDelay_ContinueWith(Executor executor)
        {
            var hit = false;
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await Task.Delay(10, cts.Token).ContinueWith(_ =>
                {
                    hit = true;
                }, TaskContinuationOptions.ExecuteSynchronously);
            }, cts.Token);
            Assert.True(hit);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task ManagedDelay_ConfigureAwait_True(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await Task.Delay(10, cts.Token).ConfigureAwait(true);

                executor.AssertAwaitCapturedContext();
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreadsAndBlockingCalls))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/99951")]
        public async Task WaitInAsyncAssertsOnlyOnJSWebWorker(Executor executor, NamedCall method)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.InitializeAsync(), cts.Token);

                Exception? exception = null;
                try
                {
                    method.Call(cts.Token);
                }
                catch (Exception ex)
                {
                    exception = ex;
                }

                if (method.IsBlocking && executor.Type == ExecutorType.JSWebWorker)
                {
                    Assert.NotNull(exception);
                    Assert.IsType<PlatformNotSupportedException>(exception);
                }
                else
                {
                    Assert.Null(exception);
                }
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreadsAndBlockingCalls))]
        public async Task WaitAssertsOnSyncCallback(Executor executor, NamedCall method)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.InitializeAsync(), cts.Token);

                Exception? exception = null;
                // the callback will hit Main or JSWebWorker, not the original executor thread
                await WebWorkerTestHelper.CallMeBackSync(() =>
                {
                    // when we are inside of synchronous callback, all blocking .Wait is forbidden
                    try
                    {
                        method.Call(cts.Token);
                    }
                    catch (Exception ex)
                    {
                        exception = ex;
                    }
                });

                if (method.IsBlocking)
                {
                    Assert.NotNull(exception);
                    Assert.IsType<PlatformNotSupportedException>(exception);
                }
                else
                {
                    Assert.Null(exception);
                }
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreadsAndBlockingCalls))]
        public async Task WaitAssertsOnSyncJSExport(Executor executor, NamedCall method)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await executor.StickyAwait(WebWorkerTestHelper.InitializeAsync(), cts.Token);

                WebWorkerTestHelper.CurrentCallback = method;
                WebWorkerTestHelper.CurrentCancellationToken = cts.Token;
                // the callback will hit Main or JSWebWorker, not the original executor thread
                await WebWorkerTestHelper.CallExportBackSync(nameof(WebWorkerTestHelper.CallCurrentCallback));

                if (method.IsBlocking)
                {
                    Assert.NotNull(WebWorkerTestHelper.LastException);
                    Assert.IsType<PlatformNotSupportedException>(WebWorkerTestHelper.LastException);
                }
                else
                {
                    Assert.Null(WebWorkerTestHelper.LastException);
                }
            }, cts.Token);
        }

        [Theory, MemberData(nameof(GetTargetThreads))]
        public async Task ManagedYield(Executor executor)
        {
            using var cts = CreateTestCaseTimeoutSource();
            await executor.Execute(async () =>
            {
                await Task.Yield();

                executor.AssertAwaitCapturedContext();
            }, cts.Token);
        }

        [Fact]
        public async Task FinalizerWorks()
        {
            FinalizerTest.CreateGarbage();
            GC.Collect();
            await Task.Delay(100);
            GC.Collect();
            await Task.Delay(100);
            Assert.True(FinalizerTest.FinalizerHit);
        }

        #endregion

        #region Blocking and deadlock scenarios

        // a sync JSExport called by the UI while the main thread is blocked runs after the main thread resumes
        [Fact]
        public async Task SyncJSExport_While_Main_Blocked()
        {
            using var cts = CreateTestCaseTimeoutSource();
            await new Executor(ExecutorType.Main).Execute(async () =>
            {
                await WebWorkerTestHelper.InitializeAsync();
                int exportThread = 0;
                long exportTimestamp = 0;
                WebWorkerTestHelper.CurrentCancellationToken = cts.Token;
                WebWorkerTestHelper.CurrentCallback = new NamedCall
                {
                    Name = "record",
                    Call = delegate (CancellationToken ct)
                    {
                        exportThread = Environment.CurrentManagedThreadId;
                        exportTimestamp = Stopwatch.GetTimestamp();
                    }
                };

                var callback = WebWorkerTestHelper.CallExportBackSyncAfter(nameof(WebWorkerTestHelper.CallCurrentCallback), 10);
                Thread.Sleep(300);
                long resumed = Stopwatch.GetTimestamp();
                await callback;

                Assert.Null(WebWorkerTestHelper.LastException);
                Assert.Equal(1, exportThread);
                Assert.True(exportTimestamp >= resumed);
            }, cts.Token);
        }

        // more concurrently running threads than the pthread pool prepared at startup
        [Fact]
        public async Task ManyThreads_Beyond_Pool()
        {
            using var cts = CreateTestCaseTimeoutSource();
            const int count = 12;
            using var allStarted = new CountdownEvent(count);
            using var release = new ManualResetEventSlim(false);
            var threads = new Thread[count];
            for (int i = 0; i < count; i++)
            {
                threads[i] = new Thread(() =>
                {
                    allStarted.Signal();
                    release.Wait();
                });
                threads[i].Start();
            }

            await Task.Run(() => Assert.True(allStarted.Wait(TimeSpan.FromSeconds(30))), cts.Token);
            release.Set();
            await Task.Run(() =>
            {
                foreach (var thread in threads)
                {
                    Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
                }
            }, cts.Token);
        }

        // JS promise completions on the main thread don't need a thread pool thread
        [Fact]
        public async Task JSDelay_While_ThreadPool_Saturated()
        {
            using var cts = CreateTestCaseTimeoutSource();
            int workers = Environment.ProcessorCount;
            using var release = new ManualResetEventSlim(false);
            using var allBlocked = new CountdownEvent(workers);
            var blockers = new Task[workers];
            await new Executor(ExecutorType.Main).Execute(async () =>
            {
                await WebWorkerTestHelper.InitializeAsync();
                try
                {
                    for (int i = 0; i < workers; i++)
                    {
                        blockers[i] = Task.Factory.StartNew(() =>
                        {
                            allBlocked.Signal();
                            release.Wait();
                        }, CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
                    }
                    Assert.True(allBlocked.Wait(TimeSpan.FromSeconds(30)));

                    using JSObject module = await JSHost.ImportAsync("PoolBlocked", "../WebWorkerTestHelper.mjs?" + Guid.NewGuid());
                    await WebWorkerTestHelper.JSDelay(10);
                    Assert.Equal(1, Environment.CurrentManagedThreadId);
                }
                finally
                {
                    release.Set();
                }
            }, cts.Token);
            await Task.WhenAll(blockers);
        }

        #endregion

        #region Thread Affinity

        [Theory, MemberData(nameof(GetTargetThreads2x))]
        public async Task JSObject_CapturesAffinity(Executor executor1, Executor executor2)
        {
            using var cts = CreateTestCaseTimeoutSource();

            var e1Job = async (Task e2done, TaskCompletionSource<JSObject> e1State) =>
            {
                await WebWorkerTestHelper.InitializeAsync();

                executor1.AssertAwaitCapturedContext();

                var jsState = await WebWorkerTestHelper.PromiseState();

                // share the state with the E2 continuation
                e1State.SetResult(jsState);

                await e2done;

                // cleanup
                await WebWorkerTestHelper.DisposeAsync();
            };

            var e2Job = async (JSObject e1State) =>
            {
                bool valid = await WebWorkerTestHelper.PromiseValidateState(e1State);
                Assert.True(valid);
            };

            await ActionsInDifferentThreads<JSObject>(executor1, executor2, e1Job, e2Job, cts);
        }

        #endregion

    }
}
