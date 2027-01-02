// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tests;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace System.Threading.ThreadPools.Tests
{
    public partial class RegisteredWaitTests
    {
        private const int UnexpectedTimeoutMilliseconds = ThreadTestHelpers.UnexpectedTimeoutMilliseconds;
        private const int ExpectedTimeoutMilliseconds = ThreadTestHelpers.ExpectedTimeoutMilliseconds;

        private sealed class InvalidWaitHandle : WaitHandle
        {
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public static void SingleThreadedRegistrationPreservesTimeoutValidation(bool useUnsafe)
        {
            using var handle = new ManualResetEvent(false);
            WaitOrTimerCallback callback = (_, _) => Assert.Fail("The callback must not run.");
            if (useUnsafe)
            {
                Assert.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                    ThreadPool.UnsafeRegisterWaitForSingleObject(handle, callback, null, -2, true));
                Assert.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                    ThreadPool.UnsafeRegisterWaitForSingleObject(handle, callback, null, (uint)int.MaxValue + 1, true));
                Assert.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                    ThreadPool.UnsafeRegisterWaitForSingleObject(handle, callback, null, (long)int.MaxValue + 1, true));
                Assert.Throws<ArgumentOutOfRangeException>("timeout", () =>
                    ThreadPool.UnsafeRegisterWaitForSingleObject(handle, callback, null, TimeSpan.FromMilliseconds(-2), true));
                Assert.Throws<PlatformNotSupportedException>(() =>
                    ThreadPool.UnsafeRegisterWaitForSingleObject(handle, callback, null, 0, true));
                Assert.Throws<PlatformNotSupportedException>(() =>
                    ThreadPool.UnsafeRegisterWaitForSingleObject(handle, callback, null, uint.MaxValue, true));
                Assert.Throws<PlatformNotSupportedException>(() =>
                    ThreadPool.UnsafeRegisterWaitForSingleObject(handle, callback, null, -1L, true));
                Assert.Throws<PlatformNotSupportedException>(() =>
                    ThreadPool.UnsafeRegisterWaitForSingleObject(null, null, null, Timeout.InfiniteTimeSpan, true));
            }
            else
            {
                Assert.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                    ThreadPool.RegisterWaitForSingleObject(handle, callback, null, -2, true));
                Assert.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                    ThreadPool.RegisterWaitForSingleObject(handle, callback, null, (uint)int.MaxValue + 1, true));
                Assert.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                    ThreadPool.RegisterWaitForSingleObject(handle, callback, null, (long)int.MaxValue + 1, true));
                Assert.Throws<ArgumentOutOfRangeException>("timeout", () =>
                    ThreadPool.RegisterWaitForSingleObject(handle, callback, null, TimeSpan.FromMilliseconds(-2), true));
                Assert.Throws<PlatformNotSupportedException>(() =>
                    ThreadPool.RegisterWaitForSingleObject(handle, callback, null, 0, true));
                Assert.Throws<PlatformNotSupportedException>(() =>
                    ThreadPool.RegisterWaitForSingleObject(handle, callback, null, uint.MaxValue, true));
                Assert.Throws<PlatformNotSupportedException>(() =>
                    ThreadPool.RegisterWaitForSingleObject(handle, callback, null, -1L, true));
                Assert.Throws<PlatformNotSupportedException>(() =>
                    ThreadPool.RegisterWaitForSingleObject(null, null, null, Timeout.InfiniteTimeSpan, true));
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/138779", typeof(ThreadPoolTests), nameof(ThreadPoolTests.UseWindowsThreadPool))]
        [InlineData(false)]
        [InlineData(true)]
        public static void RegistrationOfMutexFails(bool named)
        {
            using var mutex = new Mutex(false, named ? $"RegisteredWaitTests_MutexFails-{Guid.NewGuid()}" : null);
            WaitOrTimerCallback callback = (_, _) => Assert.Fail("The callback must not run.");
            Assert.Throws<InvalidOperationException>(() =>
                ThreadPool.RegisterWaitForSingleObject(mutex, callback, null, 0, true));
            Assert.Throws<InvalidOperationException>(() =>
                ThreadPool.UnsafeRegisterWaitForSingleObject(mutex, callback, null, 0, true));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public static void ZeroTimeoutWait(bool initialState)
        {
            using var waitHandle = new AutoResetEvent(initialState);
            using var callbackInvoked = new AutoResetEvent(false);
            bool timedOut = false;
            ThreadPool.RegisterWaitForSingleObject(waitHandle, (_, timedOut2) =>
            {
                timedOut = timedOut2;
                callbackInvoked.Set();
            }, null, 0, true);
            callbackInvoked.CheckedWait();
            Assert.Equal(!initialState, timedOut);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void QueueRegisterPositiveAndFlowTest()
        {
            var asyncLocal = new AsyncLocal<int>();
            asyncLocal.Value = 1;

            var obj = new object();
            var registerWaitEvent = new AutoResetEvent(false);
            var threadDone = new AutoResetEvent(false);
            RegisteredWaitHandle registeredWaitHandle = null;
            Exception backgroundEx = null;
            int backgroundAsyncLocalValue = 0;

            Action<bool, Action> commonBackgroundTest =
                (isRegisteredWaitCallback, test) =>
                {
                    try
                    {
                        if (isRegisteredWaitCallback)
                        {
                            RegisteredWaitHandle toUnregister = registeredWaitHandle;
                            registeredWaitHandle = null;
                            Assert.True(toUnregister.Unregister(threadDone));
                        }
                        test();
                        backgroundAsyncLocalValue = asyncLocal.Value;
                    }
                    catch (Exception ex)
                    {
                        backgroundEx = ex;
                    }
                    finally
                    {
                        if (!isRegisteredWaitCallback)
                        {
                            threadDone.Set();
                        }
                    }
                };
            Action<bool> waitForBackgroundWork =
                isWaitForRegisteredWaitCallback =>
                {
                    if (isWaitForRegisteredWaitCallback)
                    {
                        registerWaitEvent.Set();
                    }
                    threadDone.CheckedWait();
                    if (backgroundEx != null)
                    {
                        throw new AggregateException(backgroundEx);
                    }
                };

            ThreadPool.QueueUserWorkItem(
                state =>
                {
                    commonBackgroundTest(false, () =>
                    {
                        Assert.Same(obj, state);
                    });
                },
                obj);
            waitForBackgroundWork(false);
            Assert.Equal(1, backgroundAsyncLocalValue);

            ThreadPool.UnsafeQueueUserWorkItem(
                state =>
                {
                    commonBackgroundTest(false, () =>
                    {
                        Assert.Same(obj, state);
                    });
                },
                obj);
            waitForBackgroundWork(false);
            Assert.Equal(0, backgroundAsyncLocalValue);

            registeredWaitHandle =
                ThreadPool.RegisterWaitForSingleObject(
                    registerWaitEvent,
                    (state, timedOut) =>
                    {
                        commonBackgroundTest(true, () =>
                        {
                            Assert.Same(obj, state);
                            Assert.False(timedOut);
                        });
                    },
                    obj,
                    UnexpectedTimeoutMilliseconds,
                    false);
            waitForBackgroundWork(true);
            Assert.Equal(1, backgroundAsyncLocalValue);

            registeredWaitHandle =
                ThreadPool.UnsafeRegisterWaitForSingleObject(
                    registerWaitEvent,
                    (state, timedOut) =>
                    {
                        commonBackgroundTest(true, () =>
                        {
                            Assert.Same(obj, state);
                            Assert.False(timedOut);
                        });
                    },
                    obj,
                    UnexpectedTimeoutMilliseconds,
                    false);
            waitForBackgroundWork(true);
            Assert.Equal(0, backgroundAsyncLocalValue);

            // Validate a repeating waithandle with infinite timeout.
            registeredWaitHandle =
                ThreadPool.UnsafeRegisterWaitForSingleObject(
                    registerWaitEvent,
                    (state, timedOut) =>
                    {
                        commonBackgroundTest(true, () =>
                        {
                            Assert.Same(obj, state);
                            Assert.False(timedOut);
                        });
                    },
                    obj,
                    -1,      // Infinite
                    false);  // Execute once
            waitForBackgroundWork(true);
            Assert.Equal(0, backgroundAsyncLocalValue);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void RepeatingTimeoutCallbackCanUnregister()
        {
            using var waitHandle = new ManualResetEvent(false);
            using var registrationReady = new ManualResetEventSlim(false);
            using var unregistered = new ManualResetEvent(false);
            using var callbackReturned = new ManualResetEvent(false);
            RegisteredWaitHandle? registeredWaitHandle = null;
            int timedOut = 0;
            int unregisterSucceeded = 0;

            registeredWaitHandle = ThreadPool.RegisterWaitForSingleObject(
                waitHandle,
                (_, isTimedOut) =>
                {
                    registrationReady.Wait();
                    Volatile.Write(ref timedOut, isTimedOut ? 1 : 0);
                    if (registeredWaitHandle!.Unregister(unregistered))
                    {
                        Volatile.Write(ref unregisterSucceeded, 1);
                    }
                    callbackReturned.Set();
                },
                null,
                1,
                executeOnlyOnce: false);
            registrationReady.Set();

            Assert.True(callbackReturned.WaitOne(UnexpectedTimeoutMilliseconds));
            Assert.True(unregistered.WaitOne(UnexpectedTimeoutMilliseconds));
            Assert.Equal(1, Volatile.Read(ref unregisterSucceeded));
            Assert.Equal(1, Volatile.Read(ref timedOut));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public static void OneShotWaitCanBeReusedWhileCallbackIsRunning(bool timeout)
        {
            using var waitHandle = new AutoResetEvent(false);
            using var callbackStarted = new ManualResetEvent(false);
            using var releaseCallback = new ManualResetEvent(false);
            using var unregistered = new ManualResetEvent(false);
            using var secondUnregistered = new ManualResetEvent(false);
            using var secondCallback = new ManualResetEvent(false);
            int timedOut = -1;
            bool firstUnregistered = false;
            RegisteredWaitHandle? second = null;
            RegisteredWaitHandle first = ThreadPool.RegisterWaitForSingleObject(
                waitHandle,
                (_, isTimedOut) =>
                {
                    Volatile.Write(ref timedOut, isTimedOut ? 1 : 0);
                    callbackStarted.Set();
                    releaseCallback.WaitOne(UnexpectedTimeoutMilliseconds);
                },
                null,
                timeout ? 0 : Timeout.Infinite,
                executeOnlyOnce: true);

            try
            {
                if (!timeout)
                {
                    waitHandle.Set();
                }
                Assert.True(callbackStarted.WaitOne(UnexpectedTimeoutMilliseconds));
                Assert.Equal(timeout ? 1 : 0, Volatile.Read(ref timedOut));

                second = ThreadPool.RegisterWaitForSingleObject(
                    waitHandle, (_, _) => secondCallback.Set(), null, Timeout.Infinite, executeOnlyOnce: true);
                firstUnregistered = first.Unregister(unregistered);
                Assert.True(firstUnregistered);
                Assert.False(unregistered.WaitOne(ExpectedTimeoutMilliseconds));
                waitHandle.Set();
                Assert.True(secondCallback.WaitOne(UnexpectedTimeoutMilliseconds));
            }
            finally
            {
                releaseCallback.Set();
                firstUnregistered |= first.Unregister(unregistered);
                bool secondWasUnregistered = second?.Unregister(secondUnregistered) ?? false;
                if (firstUnregistered)
                {
                    Assert.True(unregistered.WaitOne(UnexpectedTimeoutMilliseconds));
                }
                if (secondWasUnregistered)
                {
                    Assert.True(secondUnregistered.WaitOne(UnexpectedTimeoutMilliseconds));
                }
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(0)]
        [InlineData(1)]
        public static void OneShotSignalAndTimeoutRaceInvokesOnlyOneCallback(int timeout)
        {
            for (int i = 0; i < 100; i++)
            {
                using var waitHandle = new AutoResetEvent(false);
                using var callbackInvoked = new ManualResetEvent(false);
                using var unregistered = new ManualResetEvent(false);
                int callbackCount = 0;
                RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(
                    waitHandle,
                    (_, _) =>
                    {
                        Interlocked.Increment(ref callbackCount);
                        callbackInvoked.Set();
                    },
                    null,
                    timeout,
                    executeOnlyOnce: true);

                try
                {
                    waitHandle.Set();
                    Assert.True(callbackInvoked.WaitOne(UnexpectedTimeoutMilliseconds));
                }
                finally
                {
                    Assert.True(registration.Unregister(unregistered));
                    Assert.True(unregistered.WaitOne(UnexpectedTimeoutMilliseconds));
                }

                Assert.Equal(1, Volatile.Read(ref callbackCount));
            }
        }

        [ConditionalFact(
            typeof(ThreadPoolTests),
            nameof(ThreadPoolTests.IsThreadingAndRemoteExecutorSupported),
            nameof(ThreadPoolTests.UsePortableThreadPool))]
        public static void RepeatingWaitPrefersQueuedSignalOverTimeout()
        {
            RemoteExecutor.Invoke(() =>
            {
                Assert.True(ThreadPool.SetMinThreads(1, 1));
                Assert.True(ThreadPool.SetMaxThreads(1, 1));

                using var blockerStarted = new ManualResetEvent(false);
                using var releaseBlocker = new ManualResetEvent(false);
                using var blockerFinished = new ManualResetEvent(false);
                using var waitEvent = new AutoResetEvent(true);
                using var callbackInvoked = new ManualResetEvent(false);
                using var unregistered = new ManualResetEvent(false);

                ThreadPool.QueueUserWorkItem(_ =>
                {
                    blockerStarted.Set();
                    releaseBlocker.CheckedWait();
                    blockerFinished.Set();
                });

                RegisteredWaitHandle? registration = null;
                int firstTimedOut = -1;
                try
                {
                    blockerStarted.CheckedWait();
                    const int TimeoutMilliseconds = 1000;
                    registration = ThreadPool.RegisterWaitForSingleObject(
                        waitEvent,
                        (_, timedOut) =>
                        {
                            Interlocked.CompareExchange(ref firstTimedOut, timedOut ? 1 : 0, -1);
                            callbackInvoked.Set();
                        },
                        null,
                        TimeoutMilliseconds,
                        executeOnlyOnce: false);

                    // Keep worker dispatch blocked until both the signal and timeout are pending.
                    Thread.Sleep(TimeoutMilliseconds * 2);
                    Assert.False(callbackInvoked.WaitOne(0));
                    releaseBlocker.Set();
                    callbackInvoked.CheckedWait();
                }
                finally
                {
                    releaseBlocker.Set();
                    if (registration is not null)
                    {
                        Assert.True(registration.Unregister(unregistered));
                        unregistered.CheckedWait();
                    }
                    blockerFinished.CheckedWait();
                }

                Assert.Equal(0, Volatile.Read(ref firstTimedOut));
            }).Dispose();
        }

        [ConditionalFact(
            typeof(ThreadPoolTests),
            nameof(ThreadPoolTests.IsThreadingAndRemoteExecutorSupported),
            nameof(ThreadPoolTests.UsePortableThreadPool))]
        public static void UnregisterDoesNotDropQueuedCompletionForSignaledAutoResetEvent()
        {
            RemoteExecutor.Invoke(() =>
            {
                Assert.True(ThreadPool.SetMinThreads(1, 1));
                Assert.True(ThreadPool.SetMaxThreads(1, 1));

                using var blockerEvent = new AutoResetEvent(false);
                using var blockerStarted = new ManualResetEvent(false);
                using var releaseBlocker = new ManualResetEvent(false);
                using var blockerFinished = new ManualResetEvent(false);
                using var waitEvent = new AutoResetEvent(true);
                using var callbackInvoked = new ManualResetEvent(false);
                using var unregistered = new ManualResetEvent(false);

                RegisteredWaitHandle blockerRegistration = ThreadPool.RegisterWaitForSingleObject(
                    blockerEvent,
                    (_, _) =>
                    {
                        blockerStarted.Set();
                        releaseBlocker.CheckedWait();
                        blockerFinished.Set();
                    },
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: true);

                RegisteredWaitHandle? registration = null;
                int callbackCount = 0;
                try
                {
                    blockerEvent.Set();
                    blockerStarted.CheckedWait();

                    registration = ThreadPool.RegisterWaitForSingleObject(
                        waitEvent,
                        (_, _) =>
                        {
                            Interlocked.Increment(ref callbackCount);
                            callbackInvoked.Set();
                        },
                        null,
                        Timeout.Infinite,
                        executeOnlyOnce: true);

                    long deadline = Environment.TickCount64 + UnexpectedTimeoutMilliseconds;
                    while (waitEvent.WaitOne(0))
                    {
                        waitEvent.Set();
                        Assert.True(Environment.TickCount64 < deadline, "The registered wait did not consume the signal.");
                        Thread.Yield();
                    }

                    Assert.True(registration.Unregister(unregistered));
                    Assert.False(callbackInvoked.WaitOne(0));
                }
                finally
                {
                    releaseBlocker.Set();
                    registration?.Unregister(null);
                    blockerRegistration.Unregister(null);
                }

                Assert.True(callbackInvoked.WaitOne(UnexpectedTimeoutMilliseconds));
                Assert.True(blockerFinished.WaitOne(UnexpectedTimeoutMilliseconds));
                Assert.True(unregistered.WaitOne(UnexpectedTimeoutMilliseconds));
                Assert.Equal(1, Volatile.Read(ref callbackCount));
            }).Dispose();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void RepeatingWaitKeepsDisposedHandleAlive()
        {
            using var waitHandle = new AutoResetEvent(false);
            using var signalHandle = new EventWaitHandle(false, EventResetMode.AutoReset);
            signalHandle.SafeWaitHandle.Dispose();
            signalHandle.SafeWaitHandle = new SafeWaitHandle(waitHandle.SafeWaitHandle.DangerousGetHandle(), ownsHandle: false);
            using var callbackInvoked = new AutoResetEvent(false);
            using var unregistered = new ManualResetEvent(false);
            int callbackCount = 0;
            int timeoutCount = 0;
            RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(
                waitHandle,
                (_, timedOut) =>
                {
                    if (timedOut)
                    {
                        Interlocked.Increment(ref timeoutCount);
                    }
                    Interlocked.Increment(ref callbackCount);
                    callbackInvoked.Set();
                },
                null,
                Timeout.Infinite,
                executeOnlyOnce: false);

            try
            {
                waitHandle.Dispose();
                for (int i = 0; i < 2; i++)
                {
                    signalHandle.Set();
                    Assert.True(callbackInvoked.WaitOne(UnexpectedTimeoutMilliseconds));
                }
            }
            finally
            {
                Assert.True(registration.Unregister(unregistered));
                Assert.True(unregistered.WaitOne(UnexpectedTimeoutMilliseconds));
            }

            Assert.Equal(2, Volatile.Read(ref callbackCount));
            Assert.Equal(0, Volatile.Read(ref timeoutCount));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void NonOwningWaitHandleCanBeReusedAfterUnregister()
        {
            using var owner = new AutoResetEvent(false);
            using var waitHandle = new InvalidWaitHandle
            {
                SafeWaitHandle = new SafeWaitHandle(owner.SafeWaitHandle.DangerousGetHandle(), ownsHandle: false)
            };
            using var callbackInvoked = new AutoResetEvent(false);
            using var unregistered = new AutoResetEvent(false);
            int callbackCount = 0;

            for (int i = 0; i < 2; i++)
            {
                RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(
                    waitHandle,
                    (_, _) =>
                    {
                        Interlocked.Increment(ref callbackCount);
                        callbackInvoked.Set();
                    },
                    null,
                    Timeout.Infinite,
                    executeOnlyOnce: false);

                try
                {
                    owner.Set();
                    Assert.True(callbackInvoked.WaitOne(UnexpectedTimeoutMilliseconds));
                }
                finally
                {
                    Assert.True(registration.Unregister(unregistered));
                    Assert.True(unregistered.WaitOne(UnexpectedTimeoutMilliseconds));
                }
            }

            Assert.Equal(2, Volatile.Read(ref callbackCount));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CanceledTimeoutsDoNotFireForReusedWait()
        {
            using var waitHandle = new AutoResetEvent(false);
            using var callbackInvoked = new ManualResetEvent(false);
            using var unregistered = new AutoResetEvent(false);
            int callbackCount = 0;
            int timedOutCount = 0;
            WaitOrTimerCallback callback = (_, timedOut) =>
            {
                if (timedOut)
                {
                    Interlocked.Increment(ref timedOutCount);
                }
                Interlocked.Increment(ref callbackCount);
                callbackInvoked.Set();
            };

            for (int i = 0; i < 100; i++)
            {
                RegisteredWaitHandle registration = ThreadPool.RegisterWaitForSingleObject(
                    waitHandle, callback, null, 1, executeOnlyOnce: true);
                Assert.True(registration.Unregister(unregistered));
                Assert.True(unregistered.WaitOne(UnexpectedTimeoutMilliseconds));
            }

            int previousCallbacks = Volatile.Read(ref callbackCount);
            int previousTimeouts = Volatile.Read(ref timedOutCount);
            callbackInvoked.Reset();
            RegisteredWaitHandle last = ThreadPool.RegisterWaitForSingleObject(
                waitHandle, callback, null, Timeout.Infinite, executeOnlyOnce: true);
            try
            {
                Assert.False(callbackInvoked.WaitOne(ExpectedTimeoutMilliseconds));
                waitHandle.Set();
                Assert.True(callbackInvoked.WaitOne(UnexpectedTimeoutMilliseconds));
            }
            finally
            {
                Assert.True(last.Unregister(unregistered));
                Assert.True(unregistered.WaitOne(UnexpectedTimeoutMilliseconds));
            }

            Assert.Equal(previousCallbacks + 1, Volatile.Read(ref callbackCount));
            Assert.Equal(previousTimeouts, Volatile.Read(ref timedOutCount));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void QueueRegisterNegativeTest()
        {
            Assert.Throws<ArgumentNullException>(() => ThreadPool.QueueUserWorkItem(null));
            Assert.Throws<ArgumentNullException>(() => ThreadPool.UnsafeQueueUserWorkItem(null, null));

            WaitHandle waitHandle = new ManualResetEvent(true);
            WaitOrTimerCallback callback = (state, timedOut) => { };
            Assert.Throws<ArgumentNullException>(() => ThreadPool.RegisterWaitForSingleObject(null, callback, null, 0, true));
            Assert.Throws<ArgumentNullException>(() => ThreadPool.RegisterWaitForSingleObject(waitHandle, null, null, 0, true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                ThreadPool.RegisterWaitForSingleObject(waitHandle, callback, null, -2, true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                ThreadPool.RegisterWaitForSingleObject(waitHandle, callback, null, (long)-2, true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                ThreadPool.RegisterWaitForSingleObject(waitHandle, callback, null, (long)int.MaxValue + 1, true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("timeout", () =>
                ThreadPool.RegisterWaitForSingleObject(waitHandle, callback, null, TimeSpan.FromMilliseconds(-2), true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("timeout", () =>
                ThreadPool.RegisterWaitForSingleObject(
                    waitHandle,
                    callback,
                    null,
                    TimeSpan.FromMilliseconds((double)int.MaxValue + 1),
                    true));

            Assert.Throws<ArgumentNullException>(() => ThreadPool.UnsafeRegisterWaitForSingleObject(null, callback, null, 0, true));
            Assert.Throws<ArgumentNullException>(() => ThreadPool.UnsafeRegisterWaitForSingleObject(waitHandle, null, null, 0, true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                ThreadPool.UnsafeRegisterWaitForSingleObject(waitHandle, callback, null, -2, true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                ThreadPool.UnsafeRegisterWaitForSingleObject(waitHandle, callback, null, (long)-2, true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("millisecondsTimeOutInterval", () =>
                ThreadPool.UnsafeRegisterWaitForSingleObject(waitHandle, callback, null, (long)int.MaxValue + 1, true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("timeout", () =>
                ThreadPool.UnsafeRegisterWaitForSingleObject(waitHandle, callback, null, TimeSpan.FromMilliseconds(-2), true));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("timeout", () =>
                ThreadPool.UnsafeRegisterWaitForSingleObject(
                    waitHandle,
                    callback,
                    null,
                    TimeSpan.FromMilliseconds((double)int.MaxValue + 1),
                    true));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void SignalingRegisteredWaitHandleCallsCallback()
        {
            var waitEvent = new AutoResetEvent(false);
            var waitCallbackInvoked = new AutoResetEvent(false);
            bool timedOut = false;
            ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, timedOut2) =>
            {
                timedOut = timedOut2;
                waitCallbackInvoked.Set();
            }, null, UnexpectedTimeoutMilliseconds, true);

            waitEvent.Set();
            waitCallbackInvoked.CheckedWait();
            Assert.False(timedOut);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void TimingOutRegisteredWaitHandleCallsCallback()
        {
            var waitEvent = new AutoResetEvent(false);
            var waitCallbackInvoked = new AutoResetEvent(false);
            bool timedOut = false;
            ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, timedOut2) =>
            {
                timedOut = timedOut2;
                waitCallbackInvoked.Set();
            }, null, ExpectedTimeoutMilliseconds, true);

            waitCallbackInvoked.CheckedWait();
            Assert.True(timedOut);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void UnregisteringWaitWithInvalidWaitHandleBeforeSignalingDoesNotCallCallback()
        {
            var waitEvent = new AutoResetEvent(false);
            var waitCallbackInvoked = new AutoResetEvent(false);
            var registeredWaitHandle = ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, __) =>
            {
                waitCallbackInvoked.Set();
            }, null, UnexpectedTimeoutMilliseconds, true);

            Assert.True(registeredWaitHandle.Unregister(new InvalidWaitHandle())); // blocking unregister
            waitEvent.Set();
            Assert.False(waitCallbackInvoked.WaitOne(ExpectedTimeoutMilliseconds));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void UnregisteringWaitWithEventBeforeSignalingDoesNotCallCallback()
        {
            var waitEvent = new AutoResetEvent(false);
            var waitUnregistered = new AutoResetEvent(false);
            var waitCallbackInvoked = new AutoResetEvent(false);
            var registeredWaitHandle = ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, __) =>
            {
                waitCallbackInvoked.Set();
            }, null, UnexpectedTimeoutMilliseconds, true);

            Assert.True(registeredWaitHandle.Unregister(waitUnregistered));
            waitUnregistered.CheckedWait();
            waitEvent.Set();
            Assert.False(waitCallbackInvoked.WaitOne(ExpectedTimeoutMilliseconds));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void NonrepeatingWaitFiresOnlyOnce()
        {
            var waitEvent = new AutoResetEvent(false);
            var waitCallbackInvoked = new AutoResetEvent(false);
            bool anyTimedOut = false;
            var registeredWaitHandle = ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, timedOut) =>
            {
                anyTimedOut |= timedOut;
                waitCallbackInvoked.Set();
            }, null, UnexpectedTimeoutMilliseconds, true);

            waitEvent.Set();
            waitCallbackInvoked.CheckedWait();
            waitEvent.Set();
            Assert.False(waitCallbackInvoked.WaitOne(ExpectedTimeoutMilliseconds));
            Assert.False(anyTimedOut);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void RepeatingWaitFiresUntilUnregistered()
        {
            var waitEvent = new AutoResetEvent(false);
            var waitCallbackInvoked = new AutoResetEvent(false);
            bool anyTimedOut = false;
            var registeredWaitHandle = ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, timedOut) =>
            {
                anyTimedOut |= timedOut;
                waitCallbackInvoked.Set();
            }, null, UnexpectedTimeoutMilliseconds, false);

            for (int i = 0; i < 4; ++i)
            {
                waitEvent.Set();
                waitCallbackInvoked.CheckedWait();
            }

            Assert.True(registeredWaitHandle.Unregister(new InvalidWaitHandle())); // blocking unregister
            waitEvent.Set();
            Assert.False(waitCallbackInvoked.WaitOne(ExpectedTimeoutMilliseconds));
            Assert.False(anyTimedOut);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void UnregisterEventSignaledWhenUnregistered()
        {
            var waitEvent = new AutoResetEvent(false);
            var waitCallbackInvoked = new AutoResetEvent(false);
            var waitUnregistered = new AutoResetEvent(false);
            bool timedOut = false;
            WaitOrTimerCallback waitCallback = (_, timedOut2) =>
            {
                timedOut = timedOut2;
                waitCallbackInvoked.Set();
            };

            // executeOnlyOnce = true, no timeout and no callback invocation
            var registeredWaitHandle =
                ThreadPool.RegisterWaitForSingleObject(waitEvent, waitCallback, null, Timeout.Infinite, executeOnlyOnce: true);
            Assert.False(waitCallbackInvoked.WaitOne(ExpectedTimeoutMilliseconds));
            Assert.True(registeredWaitHandle.Unregister(waitUnregistered));
            waitUnregistered.CheckedWait();
            Assert.False(timedOut);

            // executeOnlyOnce = true, no timeout with callback invocation
            registeredWaitHandle =
                ThreadPool.RegisterWaitForSingleObject(waitEvent, waitCallback, null, Timeout.Infinite, executeOnlyOnce: true);
            waitEvent.Set();
            waitCallbackInvoked.CheckedWait();
            Assert.True(registeredWaitHandle.Unregister(waitUnregistered));
            waitUnregistered.CheckedWait();
            Assert.False(timedOut);

            // executeOnlyOnce = true, with timeout
            registeredWaitHandle =
                ThreadPool.RegisterWaitForSingleObject(
                    waitEvent, waitCallback, null, ExpectedTimeoutMilliseconds, executeOnlyOnce: true);
            waitCallbackInvoked.CheckedWait();
            Assert.False(waitCallbackInvoked.WaitOne(ExpectedTimeoutMilliseconds));
            Assert.True(registeredWaitHandle.Unregister(waitUnregistered));
            waitUnregistered.CheckedWait();
            Assert.True(timedOut);
            timedOut = false;

            // executeOnlyOnce = false
            registeredWaitHandle =
                ThreadPool.RegisterWaitForSingleObject(
                    waitEvent, waitCallback, null, UnexpectedTimeoutMilliseconds, executeOnlyOnce: false);
            Assert.False(waitCallbackInvoked.WaitOne(ExpectedTimeoutMilliseconds));
            Assert.True(registeredWaitHandle.Unregister(waitUnregistered));
            waitUnregistered.CheckedWait();
            Assert.False(timedOut);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CanRegisterMoreThan64Waits()
        {
            RegisteredWaitHandle[] registeredWaitHandles = new RegisteredWaitHandle[65];
            WaitOrTimerCallback waitCallback = (_, __) => { };
            for (int i = 0; i < registeredWaitHandles.Length; ++i)
            {
                registeredWaitHandles[i] =
                    ThreadPool.RegisterWaitForSingleObject(
                        new AutoResetEvent(false), waitCallback, null, UnexpectedTimeoutMilliseconds, true);
            }
            for (int i = 0; i < registeredWaitHandles.Length; ++i)
            {
                Assert.True(registeredWaitHandles[i].Unregister(null));
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void StateIsPassedThroughToCallback()
        {
            object state = new object();
            var waitCallbackInvoked = new AutoResetEvent(false);
            object statePassedToCallback = null;
            ThreadPool.RegisterWaitForSingleObject(new AutoResetEvent(true), (callbackState, _) =>
            {
                statePassedToCallback = callbackState;
                waitCallbackInvoked.Set();
            }, state, 0, true);

            waitCallbackInvoked.CheckedWait();
            Assert.Same(state, statePassedToCallback);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void UnregisterWaitHandleIsNotSignaledWhenCallbackIsRunning()
        {
            var waitEvent = new AutoResetEvent(false);
            var waitCallbackProgressMade = new AutoResetEvent(false);
            var completeWaitCallback = new AutoResetEvent(false);
            var waitUnregistered = new AutoResetEvent(false);
            RegisteredWaitHandle registeredWaitHandle = ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, __) =>
            {
                waitCallbackProgressMade.Set();
                completeWaitCallback.WaitOne(UnexpectedTimeoutMilliseconds);
                waitCallbackProgressMade.Set();
            }, null, UnexpectedTimeoutMilliseconds, false);

            waitEvent.Set();
            waitCallbackProgressMade.CheckedWait(); // one callback running
            waitEvent.Set();
            waitCallbackProgressMade.CheckedWait(); // two callbacks running
            Assert.True(registeredWaitHandle.Unregister(waitUnregistered));
            Assert.False(waitUnregistered.WaitOne(ExpectedTimeoutMilliseconds));
            completeWaitCallback.Set(); // complete one callback
            waitCallbackProgressMade.CheckedWait();
            Assert.False(waitUnregistered.WaitOne(ExpectedTimeoutMilliseconds));
            completeWaitCallback.Set(); // complete other callback
            waitCallbackProgressMade.CheckedWait();
            waitUnregistered.CheckedWait();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void BlockingUnregisterBlocksWhileCallbackIsRunning()
        {
            var waitEvent = new AutoResetEvent(false);
            var waitCallbackProgressMade = new AutoResetEvent(false);
            var completeWaitCallback = new AutoResetEvent(false);
            RegisteredWaitHandle registeredWaitHandle = ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, __) =>
            {
                waitCallbackProgressMade.Set();
                completeWaitCallback.WaitOne(UnexpectedTimeoutMilliseconds);
                waitCallbackProgressMade.Set();
            }, null, UnexpectedTimeoutMilliseconds, false);

            waitEvent.Set();
            waitCallbackProgressMade.CheckedWait(); // one callback running
            waitEvent.Set();
            waitCallbackProgressMade.CheckedWait(); // two callbacks running

            Thread t = ThreadTestHelpers.CreateGuardedThread(out Action waitForThread, () =>
                Assert.True(registeredWaitHandle.Unregister(new InvalidWaitHandle())));
            t.IsBackground = true;
            t.Start();

            Assert.False(t.Join(ExpectedTimeoutMilliseconds));
            completeWaitCallback.Set(); // complete one callback
            waitCallbackProgressMade.CheckedWait();
            Assert.False(t.Join(ExpectedTimeoutMilliseconds));
            completeWaitCallback.Set(); // complete other callback
            waitCallbackProgressMade.CheckedWait();
            waitForThread();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CallingUnregisterOnAutomaticallyUnregisteredHandleReturnsTrue()
        {
            var waitCallbackInvoked = new AutoResetEvent(false);
            RegisteredWaitHandle registeredWaitHandle =
                ThreadPool.RegisterWaitForSingleObject(
                    new AutoResetEvent(true),
                    (_, __) => waitCallbackInvoked.Set(),
                    null,
                    UnexpectedTimeoutMilliseconds,
                    true);
            waitCallbackInvoked.CheckedWait();
            Thread.Sleep(ExpectedTimeoutMilliseconds); // wait for callback to exit
            Assert.True(registeredWaitHandle.Unregister(null));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void EventSetAfterUnregisterNotObservedOnWaitThread()
        {
            var waitEvent = new AutoResetEvent(false);
            RegisteredWaitHandle registeredWaitHandle =
                ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, __) => { }, null, UnexpectedTimeoutMilliseconds, true);
            Assert.True(registeredWaitHandle.Unregister(null));
            waitEvent.Set();
            Thread.Sleep(ExpectedTimeoutMilliseconds); // give wait thread a chance to observe the signal
            waitEvent.CheckedWait(); // signal should not have been observed by wait thread
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CanDisposeEventAfterNonblockingUnregister()
        {
            using (var waitEvent = new AutoResetEvent(false))
            {
                RegisteredWaitHandle registeredWaitHandle =
                    ThreadPool.RegisterWaitForSingleObject(waitEvent, (_, __) => { }, null, UnexpectedTimeoutMilliseconds, true);
                Assert.True(registeredWaitHandle.Unregister(null));
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void MultipleRegisteredWaitsUnregisterHandleShiftTest()
        {
            var handlePendingRemoval = new AutoResetEvent(false);
            var completeWaitCallback = new AutoResetEvent(false);
            WaitOrTimerCallback waitCallback = (_, __) =>
            {
                handlePendingRemoval.Set();
                completeWaitCallback.CheckedWait();
            };

            var waitEvent = new AutoResetEvent(false);
            RegisteredWaitHandle registeredWaitHandle =
                ThreadPool.RegisterWaitForSingleObject(waitEvent, waitCallback, null, UnexpectedTimeoutMilliseconds, true);

            var waitEvent2 = new AutoResetEvent(false);
            RegisteredWaitHandle registeredWaitHandle2 =
                ThreadPool.RegisterWaitForSingleObject(waitEvent2, waitCallback, null, UnexpectedTimeoutMilliseconds, true);

            var waitEvent3 = new AutoResetEvent(false);
            RegisteredWaitHandle registeredWaitHandle3 =
                ThreadPool.RegisterWaitForSingleObject(waitEvent3, waitCallback, null, UnexpectedTimeoutMilliseconds, true);

            void SetAndUnregister(AutoResetEvent waitEvent, RegisteredWaitHandle registeredWaitHandle)
            {
                waitEvent.Set();
                handlePendingRemoval.CheckedWait();
                Thread.Sleep(ExpectedTimeoutMilliseconds); // wait for removal
                Assert.True(registeredWaitHandle.Unregister(null));
                completeWaitCallback.Set();
                waitEvent.Dispose();
            }

            SetAndUnregister(waitEvent, registeredWaitHandle);
            SetAndUnregister(waitEvent2, registeredWaitHandle2);

            var waitEvent4 = new AutoResetEvent(false);
            RegisteredWaitHandle registeredWaitHandle4 =
                ThreadPool.RegisterWaitForSingleObject(waitEvent4, waitCallback, null, UnexpectedTimeoutMilliseconds, true);

            SetAndUnregister(waitEvent3, registeredWaitHandle3);
            SetAndUnregister(waitEvent4, registeredWaitHandle4);
        }
    }
}
