// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Xunit;

namespace System.Threading.Tests
{
    /// <summary>
    /// SemaphoreSlim unit tests
    /// </summary>
    public class SemaphoreSlimTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public static async Task AsyncWaitersWorkWithoutOtherThreads(int waiterCount)
        {
            using SemaphoreSlim semaphore = new(0, waiterCount);
            WaitHandle handle = semaphore.AvailableWaitHandle;
            Task<bool>[] waiters = new Task<bool>[waiterCount];
            for (int i = 0; i < waiters.Length; i++)
            {
                waiters[i] = semaphore.WaitAsync(Timeout.Infinite);
                Assert.False(waiters[i].IsCompleted);
            }

            Assert.Equal(0, semaphore.Release(waiterCount));
            foreach (Task<bool> waiter in waiters)
            {
                Assert.True(await waiter);
            }
            Assert.Equal(0, semaphore.CurrentCount);
            Assert.False(handle.WaitOne(0));
            Assert.False(await semaphore.WaitAsync(0));

            Assert.Equal(0, semaphore.Release());
            Assert.True(handle.WaitOne(0));
            Assert.True(await semaphore.WaitAsync(0));
            Assert.False(handle.WaitOne(0));
        }

        [Fact]
        public static async Task AsyncCancellationDoesNotLosePermits()
        {
            using SemaphoreSlim semaphore = new(0, 1);
            using CancellationTokenSource cancellation = new();
            Task<bool> canceled = semaphore.WaitAsync(Timeout.Infinite, cancellation.Token);
            Task<bool> next = semaphore.WaitAsync(Timeout.Infinite);
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
            Assert.Equal(0, semaphore.Release());
            Assert.True(await next);
            Assert.Equal(0, semaphore.CurrentCount);
            Assert.False(await semaphore.WaitAsync(0));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static async Task AsyncCancellationDuringReleaseDoesNotStrandReleasedWaiters()
        {
            using SemaphoreSlim semaphore = new(0, 3);
            using CancellationTokenSource cancellation = new();
            Task<bool> first = semaphore.WaitAsync(Timeout.Infinite);
            Task<bool> canceled = semaphore.WaitAsync(Timeout.Infinite, cancellation.Token);
            Task<bool> last = semaphore.WaitAsync(Timeout.Infinite);

            // Release takes all three waiters off the list before completing them, and completing the first one hands
            // this continuation to its scheduler synchronously. Canceling there lets the second waiter, on a thread pool
            // thread, try to remove itself while Release still has to complete it and the third one.
            Task continuation = first.ContinueWith(
                static _ => { },
                CancellationToken.None,
                TaskContinuationOptions.None,
                new CallbackOnQueueTaskScheduler(() =>
                {
                    cancellation.Cancel();
                    Thread.Sleep(100);
                }));

            Assert.Equal(0, semaphore.Release(3));
            Assert.True(last.IsCompletedSuccessfully);
            Assert.True(await canceled);
            await continuation;
            Assert.Equal(0, semaphore.CurrentCount);
        }

        private sealed class CallbackOnQueueTaskScheduler(Action onQueueTask) : TaskScheduler
        {
            protected override void QueueTask(Task task)
            {
                onQueueTask();
                TryExecuteTask(task);
            }

            protected override bool TryExecuteTaskInline(Task task, bool taskWasPreviouslyQueued) => false;

            protected override IEnumerable<Task> GetScheduledTasks() => [];
        }

        [Theory]
        [InlineData(0)]
        [InlineData(10)]
        public static async Task AsyncTimeoutDoesNotLosePermits(int millisecondsTimeout)
        {
            using SemaphoreSlim semaphore = new(0, 1);
            Assert.False(await semaphore.WaitAsync(millisecondsTimeout));
            Assert.Equal(0, semaphore.Release());
            Assert.Equal(1, semaphore.CurrentCount);
            Assert.True(await semaphore.WaitAsync(0));
            Assert.Equal(0, semaphore.CurrentCount);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public static async Task SingleThreadedReleaseDuringCancellation(bool registerReleaseFirst)
        {
            using SemaphoreSlim semaphore = new(0, 1);
            using CancellationTokenSource cancellation = new();
            CancellationTokenRegistration registration = default;
            if (registerReleaseFirst)
            {
                registration = cancellation.Token.Register(() => semaphore.Release());
            }

            Task<bool> waiter = semaphore.WaitAsync(Timeout.Infinite, cancellation.Token);
            if (!registerReleaseFirst)
            {
                registration = cancellation.Token.Register(() => semaphore.Release());
            }

            try
            {
                cancellation.Cancel();
                Assert.True(await waiter);
                Assert.Equal(0, semaphore.CurrentCount);
            }
            finally
            {
                registration.Dispose();
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        [InlineData(0, 0)]
        [InlineData(1, 0)]
        [InlineData(0, 1)]
        [InlineData(1, 1)]
        [InlineData(0, -1)]
        [InlineData(1, -1)]
        [InlineData(0, 20)]
        [InlineData(1, 20)]
        public static void SingleThreadedSynchronousWaitHonorsAvailableCount(int count, int millisecondsTimeout)
        {
            using SemaphoreSlim semaphore = new(count, 1);
            WaitHandle handle = semaphore.AvailableWaitHandle;
            if (count != 0)
            {
                Assert.True(semaphore.Wait(millisecondsTimeout));
                Assert.Equal(0, semaphore.CurrentCount);
                Assert.False(handle.WaitOne(0));
                semaphore.Release();
                Assert.True(handle.WaitOne(0));
                Assert.True(semaphore.Wait(TimeSpan.FromMilliseconds(millisecondsTimeout)));
                Assert.False(handle.WaitOne(0));
            }
            else if (millisecondsTimeout != Timeout.Infinite)
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                Assert.False(semaphore.Wait(millisecondsTimeout));
                Assert.InRange(stopwatch.Elapsed.TotalMilliseconds, Math.Max(0, millisecondsTimeout - 1), double.MaxValue);
                stopwatch.Restart();
                Assert.False(semaphore.Wait(TimeSpan.FromMilliseconds(millisecondsTimeout)));
                Assert.InRange(stopwatch.Elapsed.TotalMilliseconds, Math.Max(0, millisecondsTimeout - 1), double.MaxValue);
            }
            else
            {
                Assert.Throws<PlatformNotSupportedException>(() => semaphore.Wait(millisecondsTimeout));
                Assert.Throws<PlatformNotSupportedException>(() => semaphore.Wait(TimeSpan.FromMilliseconds(millisecondsTimeout)));
            }
            Assert.Equal(0, semaphore.CurrentCount);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsBrowser), nameof(PlatformDetection.IsWasmThreadingSupported))]
        [InlineData(0, false, false)]
        [InlineData(20, false, false)]
        [InlineData(0, true, false)]
        [InlineData(20, true, false)]
        [InlineData(0, false, true)]
        [InlineData(20, false, true)]
        [InlineData(0, true, true)]
        [InlineData(20, true, true)]
        public static async Task WaitOnJSInteropThreadHonorsFiniteTimeouts(int millisecondsTimeout, bool queueAsyncWaiter, bool warnOnly)
        {
            using SemaphoreSlim semaphore = new(0, 1);
            Task<bool> asyncWaiter = queueAsyncWaiter ? semaphore.WaitAsync(Timeout.Infinite) : null;
            ThreadTestHelpers.RunWithJSInteropBlockingPolicy(() =>
            {
                Stopwatch stopwatch = Stopwatch.StartNew();
                Assert.False(semaphore.Wait(millisecondsTimeout));
                Assert.InRange(stopwatch.Elapsed.TotalMilliseconds, Math.Max(0, millisecondsTimeout - 1), double.MaxValue);
                stopwatch.Restart();
                Assert.False(semaphore.Wait(TimeSpan.FromMilliseconds(millisecondsTimeout)));
                Assert.InRange(stopwatch.Elapsed.TotalMilliseconds, Math.Max(0, millisecondsTimeout - 1), double.MaxValue);
                if (!warnOnly)
                {
                    Assert.Throws<PlatformNotSupportedException>(() => semaphore.Wait());
                }
            }, warnOnly);
            semaphore.Release();
            if (queueAsyncWaiter)
            {
                Assert.True(await asyncWaiter);
                Assert.Equal(0, semaphore.CurrentCount);
            }
            else
            {
                Assert.True(semaphore.Wait(0));
            }
        }

        /// <summary>
        /// SemaphoreSlim public methods and properties to be tested
        /// </summary>
        private enum SemaphoreSlimActions
        {
            Constructor,
            Wait,
            WaitAsync,
            Release,
            Dispose,
            CurrentCount,
            AvailableWaitHandle
        }

        [Fact]
        public static void RunSemaphoreSlimTest0_Ctor()
        {
            RunSemaphoreSlimTest0_Helper(0, 10, null);
            RunSemaphoreSlimTest0_Helper(5, 10, null);
            RunSemaphoreSlimTest0_Helper(10, 10, null);
        }

        [Fact]
        public static void RunSemaphoreSlimTest0_Ctor_Negative()
        {
            RunSemaphoreSlimTest0_Helper(10, 0, typeof(ArgumentOutOfRangeException));
            RunSemaphoreSlimTest0_Helper(10, -1, typeof(ArgumentOutOfRangeException));
            RunSemaphoreSlimTest0_Helper(-1, 10, typeof(ArgumentOutOfRangeException));
        }

        [Fact]
        public static void RunSemaphoreSlimTest1_Wait()
        {
            // Infinite timeout
            RunSemaphoreSlimTest1_Wait_Helper(10, 10, -1, true, null);
            RunSemaphoreSlimTest1_Wait_Helper(1, 10, -1, true, null);

            // Zero timeout
            RunSemaphoreSlimTest1_Wait_Helper(10, 10, 0, true, null);
            RunSemaphoreSlimTest1_Wait_Helper(1, 10, 0, true, null);
            RunSemaphoreSlimTest1_Wait_Helper(0, 10, 0, false, null);

            // Positive timeout
            RunSemaphoreSlimTest1_Wait_Helper(10, 10, 10, true, null);
            RunSemaphoreSlimTest1_Wait_Helper(1, 10, 10, true, null);
            RunSemaphoreSlimTest1_Wait_Helper(0, 10, 10, false, null);
            RunSemaphoreSlimTest1_Wait_Helper(1, 10, TimeSpan.FromMilliseconds(uint.MaxValue), true, null);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public static void Wait_SingleThreaded()
        {
            using SemaphoreSlim semaphore = new(1, 1);

            semaphore.Wait();
            semaphore.Release();
            semaphore.Wait(CancellationToken.None);
            semaphore.Release();
            Assert.True(semaphore.Wait(1));
            semaphore.Release();
            Assert.True(semaphore.Wait(TimeSpan.FromMilliseconds(1)));
            semaphore.Release();
            Assert.True(semaphore.Wait(0, CancellationToken.None));

            Assert.False(semaphore.Wait(0));
            Assert.False(semaphore.Wait(1));
            Assert.Throws<PlatformNotSupportedException>(() => semaphore.Wait());
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void RunSemaphoreSlimTest1_Wait_NegativeCases()
        {
            // Invalid timeout
            RunSemaphoreSlimTest1_Wait_Helper(10, 10, -10, false, typeof(ArgumentOutOfRangeException));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void RunSemaphoreSlimTest1_WaitAsync()
        {
            // Infinite timeout
            RunSemaphoreSlimTest1_WaitAsync_Helper(10, 10, -1, true, null);
            RunSemaphoreSlimTest1_WaitAsync_Helper(1, 10, -1, true, null);

            // Zero timeout
            RunSemaphoreSlimTest1_WaitAsync_Helper(10, 10, 0, true, null);
            RunSemaphoreSlimTest1_WaitAsync_Helper(1, 10, 0, true, null);
            RunSemaphoreSlimTest1_WaitAsync_Helper(0, 10, 0, false, null);

            // Positive timeout
            RunSemaphoreSlimTest1_WaitAsync_Helper(10, 10, 10, true, null);
            RunSemaphoreSlimTest1_WaitAsync_Helper(1, 10, 10, true, null);
            RunSemaphoreSlimTest1_WaitAsync_Helper(0, 10, 10, false, null);
            RunSemaphoreSlimTest1_WaitAsync_Helper(1, 10, TimeSpan.FromMilliseconds(uint.MaxValue), true, null);
            RunSemaphoreSlimTest1_WaitAsync_Helper(1, 10, TimeSpan.MaxValue, true, null);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/99519", TestPlatforms.Browser)]
        public static void RunSemaphoreSlimTest1_WaitAsync_NegativeCases()
        {
            // Invalid timeout
            RunSemaphoreSlimTest1_WaitAsync_Helper(10, 10, -10, true, typeof(ArgumentOutOfRangeException));
            RunSemaphoreSlimTest1_WaitAsync2();
        }

        [Fact]
        public static void RunSemaphoreSlimTest2_Release()
        {
            // Valid release count
            RunSemaphoreSlimTest2_Release_Helper(5, 10, 1, null);
            RunSemaphoreSlimTest2_Release_Helper(0, 10, 1, null);
            RunSemaphoreSlimTest2_Release_Helper(5, 10, 5, null);
        }

        [Fact]
        public static void RunSemaphoreSlimTest2_Release_NegativeCases()
        {
            // Invalid release count
            RunSemaphoreSlimTest2_Release_Helper(5, 10, 0, typeof(ArgumentOutOfRangeException));
            RunSemaphoreSlimTest2_Release_Helper(5, 10, -1, typeof(ArgumentOutOfRangeException));

            // Semaphore Full
            RunSemaphoreSlimTest2_Release_Helper(10, 10, 1, typeof(SemaphoreFullException));
            RunSemaphoreSlimTest2_Release_Helper(5, 10, 6, typeof(SemaphoreFullException));
            RunSemaphoreSlimTest2_Release_Helper(int.MaxValue - 1, int.MaxValue, 10, typeof(SemaphoreFullException));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void RunSemaphoreSlimTest4_Dispose()
        {
            RunSemaphoreSlimTest4_Dispose_Helper(5, 10, null, null);
            RunSemaphoreSlimTest4_Dispose_Helper(5, 10, SemaphoreSlimActions.CurrentCount, null);
            RunSemaphoreSlimTest4_Dispose_Helper
               (5, 10, SemaphoreSlimActions.Wait, typeof(ObjectDisposedException));
            RunSemaphoreSlimTest4_Dispose_Helper
               (5, 10, SemaphoreSlimActions.WaitAsync, typeof(ObjectDisposedException));
            RunSemaphoreSlimTest4_Dispose_Helper
              (5, 10, SemaphoreSlimActions.Release, typeof(ObjectDisposedException));
            RunSemaphoreSlimTest4_Dispose_Helper
              (5, 10, SemaphoreSlimActions.AvailableWaitHandle, typeof(ObjectDisposedException));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void RunSemaphoreSlimTest5_CurrentCount()
        {
            RunSemaphoreSlimTest5_CurrentCount_Helper(5, 10, null);
            RunSemaphoreSlimTest5_CurrentCount_Helper(5, 10, SemaphoreSlimActions.Wait);
            RunSemaphoreSlimTest5_CurrentCount_Helper(5, 10, SemaphoreSlimActions.WaitAsync);
            RunSemaphoreSlimTest5_CurrentCount_Helper(5, 10, SemaphoreSlimActions.Release);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void RunSemaphoreSlimTest7_AvailableWaitHandle()
        {
            RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(5, 10, null, true);
            RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(0, 10, null, false);

            RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(5, 10, SemaphoreSlimActions.Wait, true);
            RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(1, 10, SemaphoreSlimActions.Wait, false);
            RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(5, 10, SemaphoreSlimActions.Wait, true);

            RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(5, 10, SemaphoreSlimActions.WaitAsync, true);
            RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(1, 10, SemaphoreSlimActions.WaitAsync, false);
            RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(5, 10, SemaphoreSlimActions.WaitAsync, true);
            RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(0, 10, SemaphoreSlimActions.Release, true);
        }

        /// <summary>
        /// Test SemaphoreSlim constructor
        /// </summary>
        /// <param name="initial">The initial semaphore count</param>
        /// <param name="maximum">The maximum semaphore count</param>
        /// <param name="exceptionType">The type of the thrown exception in case of invalid cases,
        /// null for valid cases</param>
        /// <returns>True if the test succeeded, false otherwise</returns>
        private static void RunSemaphoreSlimTest0_Helper(int initial, int maximum, Type exceptionType)
        {
            string methodFailed = "RunSemaphoreSlimTest0_Ctor(" + initial + "," + maximum + "):  FAILED.  ";
            Exception exception = null;
            try
            {
                SemaphoreSlim semaphore = new SemaphoreSlim(initial, maximum);
                Assert.Equal(initial, semaphore.CurrentCount);
            }
            catch (Exception ex)
            {
                Assert.NotNull(exceptionType);
                Assert.IsType(exceptionType, ex);
                exception = ex;
            }
        }

        /// <summary>
        /// Test SemaphoreSlim Wait
        /// </summary>
        /// <param name="initial">The initial semaphore count</param>
        /// <param name="maximum">The maximum semaphore count</param>
        /// <param name="timeout">The timeout parameter for the wait method, it must be either int or TimeSpan</param>
        /// <param name="returnValue">The expected wait return value</param>
        /// <param name="exceptionType">The type of the thrown exception in case of invalid cases,
        /// null for valid cases</param>
        /// <returns>True if the test succeeded, false otherwise</returns>
        private static void RunSemaphoreSlimTest1_Wait_Helper
            (int initial, int maximum, object timeout, bool returnValue, Type exceptionType)
        {
            SemaphoreSlim semaphore = new SemaphoreSlim(initial, maximum);
            try
            {
                bool result = false;
                if (timeout is TimeSpan)
                {
                    result = semaphore.Wait((TimeSpan)timeout);
                }
                else
                {
                    result = semaphore.Wait((int)timeout);
                }
                Assert.Equal(returnValue, result);
                if (result)
                {
                    Assert.Equal(initial - 1, semaphore.CurrentCount);
                }
            }
            catch (Exception ex)
            {
                Assert.NotNull(exceptionType);
                Assert.IsType(exceptionType, ex);
            }
        }

        /// <summary>
        /// Test SemaphoreSlim WaitAsync
        /// </summary>
        /// <param name="initial">The initial semaphore count</param>
        /// <param name="maximum">The maximum semaphore count</param>
        /// <param name="timeout">The timeout parameter for the wait method, it must be either int or TimeSpan</param>
        /// <param name="returnValue">The expected wait return value</param>
        /// <param name="exceptionType">The type of the thrown exception in case of invalid cases,
        /// null for valid cases</param>
        /// <returns>True if the test succeeded, false otherwise</returns>
        private static void RunSemaphoreSlimTest1_WaitAsync_Helper
            (int initial, int maximum, object timeout, bool returnValue, Type exceptionType)
        {
            SemaphoreSlim semaphore = new SemaphoreSlim(initial, maximum);
            try
            {
                bool result = false;
                if (timeout is TimeSpan)
                {
                    result = semaphore.WaitAsync((TimeSpan)timeout).Result;
                }
                else
                {
                    result = semaphore.WaitAsync((int)timeout).Result;
                }
                Assert.Equal(returnValue, result);
                if (result)
                {
                    Assert.Equal(initial - 1, semaphore.CurrentCount);
                }
            }
            catch (Exception ex)
            {
                Assert.NotNull(exceptionType);
                Assert.IsType(exceptionType, ex);
            }
        }

        /// <summary>
        /// Test SemaphoreSlim WaitAsync
        /// The test verifies that SemaphoreSlim.Release() does not execute any user code synchronously.
        /// </summary>
        private static void RunSemaphoreSlimTest1_WaitAsync2()
        {
            SemaphoreSlim semaphore = new SemaphoreSlim(1);
            ThreadLocal<int> counter = new ThreadLocal<int>(() => 0);
            bool nonZeroObserved = false;

            const int asyncActions = 20;
            int remAsyncActions = asyncActions;
            ManualResetEvent mre = new ManualResetEvent(false);

            Action<int> doWorkAsync = async delegate (int i)
            {
                await semaphore.WaitAsync();
                if (counter.Value > 0)
                {
                    nonZeroObserved = true;
                }

                counter.Value = counter.Value + 1;
                semaphore.Release();
                counter.Value = counter.Value - 1;

                if (Interlocked.Decrement(ref remAsyncActions) == 0) mre.Set();
            };

            semaphore.Wait();
            for (int i = 0; i < asyncActions; i++) doWorkAsync(i);
            semaphore.Release();

            mre.WaitOne();

            Assert.False(nonZeroObserved, "RunSemaphoreSlimTest1_WaitAsync2:  FAILED.  SemaphoreSlim.Release() seems to have synchronously invoked a continuation.");
        }

        /// <summary>
        /// Test SemaphoreSlim Release
        /// </summary>
        /// <param name="initial">The initial semaphore count</param>
        /// <param name="maximum">The maximum semaphore count</param>
        /// <param name="releaseCount">The release count for the release method</param>
        /// <param name="exceptionType">The type of the thrown exception in case of invalid cases,
        /// null for valid cases</param>
        /// <returns>True if the test succeeded, false otherwise</returns>
        private static void RunSemaphoreSlimTest2_Release_Helper
           (int initial, int maximum, int releaseCount, Type exceptionType)
        {
            SemaphoreSlim semaphore = new SemaphoreSlim(initial, maximum);
            try
            {
                int oldCount = semaphore.Release(releaseCount);
                Assert.Equal(initial, oldCount);
                Assert.Equal(initial + releaseCount, semaphore.CurrentCount);
            }
            catch (Exception ex)
            {
                Assert.NotNull(exceptionType);
                Assert.IsType(exceptionType, ex);
            }
        }

        /// <summary>
        /// Call specific SemaphoreSlim method or property
        /// </summary>
        /// <param name="semaphore">The SemaphoreSlim instance</param>
        /// <param name="action">The action name</param>
        /// <param name="param">The action parameter, null if it takes no parameters</param>
        /// <returns>The action return value, null if the action returns void</returns>
        private static object CallSemaphoreAction
            (SemaphoreSlim semaphore, SemaphoreSlimActions? action, object param)
        {
            if (action == SemaphoreSlimActions.Wait)
            {
                if (param is TimeSpan)
                {
                    return semaphore.Wait((TimeSpan)param);
                }
                else if (param is int)
                {
                    return semaphore.Wait((int)param);
                }
                semaphore.Wait();
                return null;
            }
            else if (action == SemaphoreSlimActions.WaitAsync)
            {
                if (param is TimeSpan)
                {
                    return semaphore.WaitAsync((TimeSpan)param).Result;
                }
                else if (param is int)
                {
                    return semaphore.WaitAsync((int)param).Result;
                }
                semaphore.WaitAsync().Wait();
                return null;
            }
            else if (action == SemaphoreSlimActions.Release)
            {
                if (param != null)
                {
                    return semaphore.Release((int)param);
                }
                return semaphore.Release();
            }
            else if (action == SemaphoreSlimActions.Dispose)
            {
                semaphore.Dispose();
                return null;
            }
            else if (action == SemaphoreSlimActions.CurrentCount)
            {
                return semaphore.CurrentCount;
            }
            else if (action == SemaphoreSlimActions.AvailableWaitHandle)
            {
                return semaphore.AvailableWaitHandle;
            }

            return null;
        }

        /// <summary>
        /// Test SemaphoreSlim Dispose
        /// </summary>
        /// <param name="initial">The initial semaphore count</param>
        /// <param name="maximum">The maximum semaphore count</param>
        /// <param name="action">SemaphoreSlim action to be called after Dispose</param>
        /// <param name="exceptionType">The type of the thrown exception in case of invalid cases,
        /// null for valid cases</param>
        /// <returns>True if the test succeeded, false otherwise</returns>
        private static void RunSemaphoreSlimTest4_Dispose_Helper(int initial, int maximum, SemaphoreSlimActions? action, Type exceptionType)
        {
            SemaphoreSlim semaphore = new SemaphoreSlim(initial, maximum);
            try
            {
                semaphore.Dispose();
                CallSemaphoreAction(semaphore, action, null);
            }
            catch (Exception ex)
            {
                Assert.NotNull(exceptionType);
                Assert.IsType(exceptionType, ex);
            }
        }

        /// <summary>
        /// Test SemaphoreSlim CurrentCount property
        /// </summary>
        /// <param name="initial">The initial semaphore count</param>
        /// <param name="maximum">The maximum semaphore count</param>
        /// <param name="action">SemaphoreSlim action to be called before CurrentCount</param>
        /// <returns>True if the test succeeded, false otherwise</returns>
        private static void RunSemaphoreSlimTest5_CurrentCount_Helper(int initial, int maximum, SemaphoreSlimActions? action)
        {
            SemaphoreSlim semaphore = new SemaphoreSlim(initial, maximum);

            CallSemaphoreAction(semaphore, action, null);
            if (action == null)
            {
                Assert.Equal(initial, semaphore.CurrentCount);
            }
            else
            {
                Assert.Equal(initial + (action == SemaphoreSlimActions.Release ? 1 : -1), semaphore.CurrentCount);
            }
        }

        /// <summary>
        /// Test SemaphoreSlim AvailableWaitHandle property
        /// </summary>
        /// <param name="initial">The initial semaphore count</param>
        /// <param name="maximum">The maximum semaphore count</param>
        /// <param name="action">SemaphoreSlim action to be called before WaitHandle</param>
        /// <param name="state">The expected wait handle state</param>
        /// <returns>True if the test succeeded, false otherwise</returns>
        private static void RunSemaphoreSlimTest7_AvailableWaitHandle_Helper(int initial, int maximum, SemaphoreSlimActions? action, bool state)
        {
            SemaphoreSlim semaphore = new SemaphoreSlim(initial, maximum);

            CallSemaphoreAction(semaphore, action, null);
            Assert.NotNull(semaphore.AvailableWaitHandle);
            Assert.Equal(state, semaphore.AvailableWaitHandle.WaitOne(0));
        }

        /// <summary>
        /// Test SemaphoreSlim Wait and Release methods concurrently
        /// </summary>
        /// <param name="initial">The initial semaphore count</param>
        /// <param name="maximum">The maximum semaphore count</param>
        /// <param name="waitThreads">Number of the threads that call Wait method</param>
        /// <param name="releaseThreads">Number of the threads that call Release method</param>
        /// <param name="succeededWait">Number of succeeded wait threads</param>
        /// <param name="failedWait">Number of failed wait threads</param>
        /// <param name="finalCount">The final semaphore count</param>
        /// <returns>True if the test succeeded, false otherwise</returns>
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(5, 1000, 50, 50, 50, 0, 5, 1000)]
        [InlineData(0, 1000, 50, 25, 25, 25, 0, 500)]
        [InlineData(0, 1000, 50, 0, 0, 50, 0, 100)]
        public static void RunSemaphoreSlimTest8_ConcWaitAndRelease(int initial, int maximum,
            int waitThreads, int releaseThreads, int succeededWait, int failedWait, int finalCount, int timeout)
        {
            SemaphoreSlim semaphore = new SemaphoreSlim(initial, maximum);
            Task[] threads = new Task[waitThreads + releaseThreads];
            int succeeded = 0;
            int failed = 0;
            ManualResetEvent mre = new ManualResetEvent(false);
            // launch threads
            for (int i = 0; i < threads.Length; i++)
            {
                if (i < waitThreads)
                {
                    // We are creating the Task using TaskCreationOptions.LongRunning to
                    // force usage of another thread (which will be the case on the default scheduler
                    // with its current implementation).  Without this, the release tasks will likely get
                    // queued behind the wait tasks in the pool, making it very likely that the wait tasks
                    // will starve the very tasks that when run would unblock them.
                    threads[i] = new Task(delegate ()
                       {
                           mre.WaitOne();
                           if (semaphore.Wait(timeout))
                           {
                               Interlocked.Increment(ref succeeded);
                           }
                           else
                           {
                               Interlocked.Increment(ref failed);
                           }
                       }, TaskCreationOptions.LongRunning);
                }
                else
                {
                    threads[i] = new Task(delegate ()
                       {
                           mre.WaitOne();
                           semaphore.Release();
                       });
                }
                threads[i].Start(TaskScheduler.Default);
            }

            mre.Set();
            //wait work to be done;
            Task.WaitAll(threads);
            //check the number of succeeded and failed wait
            Assert.Equal(succeededWait, succeeded);
            Assert.Equal(failedWait, failed);
            Assert.Equal(finalCount, semaphore.CurrentCount);
        }

        /// <summary>
        /// Test SemaphoreSlim WaitAsync and Release methods concurrently
        /// </summary>
        /// <param name="initial">The initial semaphore count</param>
        /// <param name="maximum">The maximum semaphore count</param>
        /// <param name="waitThreads">Number of the threads that call Wait method</param>
        /// <param name="releaseThreads">Number of the threads that call Release method</param>
        /// <param name="succeededWait">Number of succeeded wait threads</param>
        /// <param name="failedWait">Number of failed wait threads</param>
        /// <param name="finalCount">The final semaphore count</param>
        /// <returns>True if the test succeeded, false otherwise</returns>
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(5, 1000, 50, 50, 50, 0, 5, 500)]
        [InlineData(0, 1000, 50, 25, 25, 25, 0, 500)]
        [InlineData(0, 1000, 50, 0, 0, 50, 0, 100)]
        public static void RunSemaphoreSlimTest8_ConcWaitAsyncAndRelease(int initial, int maximum,
            int waitThreads, int releaseThreads, int succeededWait, int failedWait, int finalCount, int timeout)
        {
            SemaphoreSlim semaphore = new SemaphoreSlim(initial, maximum);
            Task[] tasks = new Task[waitThreads + releaseThreads];
            int succeeded = 0;
            int failed = 0;
            ManualResetEvent mre = new ManualResetEvent(false);
            // launch threads
            for (int i = 0; i < tasks.Length; i++)
            {
                if (i < waitThreads)
                {
                    tasks[i] = Task.Run(async delegate
                    {
                        mre.WaitOne();
                        if (await semaphore.WaitAsync(timeout))
                        {
                            Interlocked.Increment(ref succeeded);
                        }
                        else
                        {
                            Interlocked.Increment(ref failed);
                        }
                    });
                }
                else
                {
                    tasks[i] = Task.Run(delegate
                    {
                        mre.WaitOne();
                        semaphore.Release();
                    });
                }
            }

            mre.Set();
            //wait work to be done;
            Task.WaitAll(tasks);

            Assert.Equal(succeededWait, succeeded);
            Assert.Equal(failedWait, failed);
            Assert.Equal(finalCount, semaphore.CurrentCount);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(10, 10)]
        [InlineData(1, 10)]
        [InlineData(10, 1)]
        public static void TestConcurrentWaitAndWaitAsync(int syncWaiters, int asyncWaiters)
        {
            int totalWaiters = syncWaiters + asyncWaiters;

            var semaphore = new SemaphoreSlim(0);
            Task[] tasks = new Task[totalWaiters];

            const int ITERS = 10;
            int randSeed = unchecked((int)DateTime.Now.Ticks);
            for (int i = 0; i < syncWaiters; i++)
            {
                tasks[i] = Task.Run(delegate
                {
                    //Random rand = new Random(Interlocked.Increment(ref randSeed));
                    for (int iter = 0; iter < ITERS; iter++)
                    {
                        semaphore.Wait();
                        semaphore.Release();
                    }
                });
            }
            for (int i = syncWaiters; i < totalWaiters; i++)
            {
                tasks[i] = Task.Run(async delegate
                {
                    //Random rand = new Random(Interlocked.Increment(ref randSeed));
                    for (int iter = 0; iter < ITERS; iter++)
                    {
                        await semaphore.WaitAsync();
                        semaphore.Release();
                    }
                });
            }

            semaphore.Release(totalWaiters / 2);
            Task.WaitAll(tasks);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static async Task WaitAsync_AvailableWaitHandle_ConcurrentInit_StaysConsistent()
        {
            // The race only fires during the first AvailableWaitHandle access on a given semaphore
            // (after init, m_waitHandle is non-null and the WaitAsync fast path is excluded). Use a
            // fresh semaphore per iteration so each iteration is a real attempt at the race.
            const int Iterations = 1_000;

            for (int i = 0; i < Iterations; i++)
            {
                var sem = new SemaphoreSlim(1, 1);
                Task accessor = Task.Run(() => sem.AvailableWaitHandle);

                await sem.WaitAsync();
                await accessor;

                // Count is 0; the handle must not be signaled.
                Assert.False(sem.AvailableWaitHandle.WaitOne(0));

                sem.Release();
                sem.Dispose();
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static async Task WaitAsync_ConcurrentFastPath_NeverUnderflows()
        {
            const int Threads = 16, Iterations = 1_000;
            using var sem = new SemaphoreSlim(1, 1);

            await Task.WhenAll(Enumerable.Range(0, Threads).Select(_ => Task.Run(async () =>
            {
                for (int i = 0; i < Iterations; i++)
                {
                    if (await sem.WaitAsync(0))
                        sem.Release();
                }
            })));

            // Every successful WaitAsync(0) is paired with a Release; final count must be exactly 1.
            Assert.Equal(1, sem.CurrentCount);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static async Task WaitCore_ConcurrentWithWaitAsyncFastPath_CountNeverCorrupted()
        {
            // Stresses the CAS loop in WaitCore, which exists because the lock-free WaitAsync
            // fast path can decrement m_currentCount without holding the lock.
            const int Workers = 8, Iterations = 500;
            using var sem = new SemaphoreSlim(1, 1);
            var tasks = new Task[Workers * 2];

            for (int i = 0; i < Workers; i++)
            {
                tasks[i] = Task.Run(() =>
                {
                    for (int j = 0; j < Iterations; j++)
                    {
                        sem.Wait();
                        sem.Release();
                    }
                });
            }
            for (int i = Workers; i < Workers * 2; i++)
            {
                tasks[i] = Task.Run(async () =>
                {
                    for (int j = 0; j < Iterations; j++)
                    {
                        await sem.WaitAsync();
                        sem.Release();
                    }
                });
            }

            await Task.WhenAll(tasks);
            Assert.Equal(1, sem.CurrentCount);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static async Task Release_BulkRelease_ConcurrentWithFastPath_CountStaysCorrect()
        {
            const int Workers = 8, Iterations = 500;
            const int TotalPermits = Workers * Iterations;
            using var sem = new SemaphoreSlim(0);

            Task[] consumers = Enumerable.Range(0, Workers).Select(_ => Task.Run(async () =>
            {
                for (int i = 0; i < Iterations; i++)
                {
                    await sem.WaitAsync();
                }
            })).ToArray();

            Task producer = Task.Run(() =>
            {
                int remaining = TotalPermits;
                while (remaining >= 2)
                {
                    sem.Release(2);
                    remaining -= 2;
                }
                if (remaining > 0)
                {
                    sem.Release();
                }
            });

            await Task.WhenAll(consumers);
            await producer;
            Assert.Equal(0, sem.CurrentCount);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static async Task Release_AsyncWaiterHandoff_RacingFastPath_NeverExceedsMaxCount()
        {
            // Regression test for the lock-free fast path racing Release's async-waiter handoff.
            // Release hands permits to async waiters directly, removing each from the waiter list. If the
            // released count is briefly published into m_currentCount before being reconciled, the lock-free
            // WaitAsync fast path (which reads m_currentCount without the lock) can steal a permit already
            // earmarked for a waiter in that window, double-acquiring and corrupting the count until a later
            // Release overshoots and throws SemaphoreFullException. Every acquire here is paired with a
            // Release, so the single permit must round-trip cleanly with no exception and a final count of 1.
            const int Workers = 8, Iterations = 2_000;
            using var sem = new SemaphoreSlim(1, 1);

            // Blocking acquires: when several land while the permit is held they queue as async waiters,
            // exercising Release's direct async-waiter handoff path.
            Task[] waiters = Enumerable.Range(0, Workers).Select(_ => Task.Run(async () =>
            {
                for (int i = 0; i < Iterations; i++)
                {
                    await sem.WaitAsync();
                    sem.Release();
                }
            })).ToArray();

            // Non-blocking acquires hammer the fast path, racing the handoff window above.
            Task[] pollers = Enumerable.Range(0, Workers).Select(_ => Task.Run(async () =>
            {
                for (int i = 0; i < Iterations; i++)
                {
                    if (await sem.WaitAsync(0))
                        sem.Release();
                }
            })).ToArray();

            // A SemaphoreFullException from any worker propagates through Task.WhenAll and fails the test.
            await Task.WhenAll(waiters.Concat(pollers));
            Assert.Equal(1, sem.CurrentCount);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static async Task WaitAsync_CancellationRacingAcquire_NoCountCorruption()
        {
            // Race cancellation against concurrent WaitAsync acquisitions on a shared semaphore. Multiple
            // workers contend for a single permit while each token is cancelled from a separate thread, so
            // the cancellation genuinely races the wait instead of always preceding it (which, uncontended,
            // would let the fast path complete synchronously before the cancel and never exercise the race).
            // Every wait either acquires the permit (and releases it) or is canceled, so the count must
            // never be corrupted regardless of which outcome wins the race.
            const int Workers = 8, Iterations = 1_000;
            using var sem = new SemaphoreSlim(1, 1);

            await Task.WhenAll(Enumerable.Range(0, Workers).Select(_ => Task.Run(async () =>
            {
                for (int i = 0; i < Iterations; i++)
                {
                    var cts = new CancellationTokenSource();

                    // Cancel from the thread pool (no per-iteration Task allocation) so it races the
                    // WaitAsync below rather than always preceding it.
                    ThreadPool.UnsafeQueueUserWorkItem(static s => ((CancellationTokenSource)s).Cancel(), cts);

                    try
                    {
                        // Completes (acquires the permit) on success, throws on cancellation.
                        await sem.WaitAsync(cts.Token);
                        sem.Release();
                    }
                    catch (OperationCanceledException) { }
                }
            })));

            // No acquire was leaked or double-counted, so the single permit is back.
            Assert.Equal(1, sem.CurrentCount);
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void WaitAsync_Timeout_NoUnhandledException()
        {
            RemoteExecutor.Invoke(async () =>
            {
                Exception error = null;
                TaskScheduler.UnobservedTaskException += (s, e) => Volatile.Write(ref error, e.Exception);

                var sem = new SemaphoreSlim(0);
                for (int i = 0; i < 2; ++i)
                {
                    await sem.WaitAsync(1);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }

                if (Volatile.Read(ref error) is Exception e)
                {
                    throw e;
                }
            }).Dispose();
        }
    }
}
