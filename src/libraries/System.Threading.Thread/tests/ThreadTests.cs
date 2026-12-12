// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Security.Claims;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Threading.Tests;
using Microsoft.DotNet.RemoteExecutor;
using Xunit;

namespace System.Threading.Threads.Tests
{
    public class DummyClass
    {
        public static string HostRunnerTest = RemoteExecutor.HostRunner;
    }

    public static class ThreadTests
    {
        private const int UnexpectedTimeoutMilliseconds = ThreadTestHelpers.UnexpectedTimeoutMilliseconds;
        private const int ExpectedTimeoutMilliseconds = ThreadTestHelpers.ExpectedTimeoutMilliseconds;

        [ThreadStatic]
        private static int t_threadStaticValue;
        [ThreadStatic]
        private static object t_threadStaticReference;
        private static int s_globalStaticValue;

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [PlatformSpecific(TestPlatforms.AnyUnix | TestPlatforms.Browser)]
        [InlineData(1)]
        [InlineData(4)]
        public static void NativeThreadIds_AreDistinctAndStable(int workerCount)
        {
            using var ready = new CountdownEvent(workerCount);
            using var release = new ManualResetEventSlim();
            ulong currentThreadId = Interop.Sys.GetCurrentThreadId();
            ulong[] threadIds = new ulong[workerCount];
            Action[] waitForThreads = new Action[workerCount];

            for (int i = 0; i < workerCount; i++)
            {
                int index = i;
                Thread thread = ThreadTestHelpers.CreateGuardedThread(out waitForThreads[i], () =>
                {
                    threadIds[index] = Interop.Sys.GetCurrentThreadId();
                    ready.Signal();
                    Assert.True(release.Wait(UnexpectedTimeoutMilliseconds));
                    Assert.Equal(threadIds[index], Interop.Sys.GetCurrentThreadId());
                });
                thread.IsBackground = true;
                thread.Start();
            }

            try
            {
                Assert.True(ready.Wait(UnexpectedTimeoutMilliseconds));
                var uniqueIds = new HashSet<ulong> { currentThreadId };
                Assert.NotEqual(0UL, currentThreadId);
                foreach (ulong threadId in threadIds)
                {
                    Assert.NotEqual(0UL, threadId);
                    Assert.True(uniqueIds.Add(threadId), $"Duplicate native thread ID: {threadId}");
                }
            }
            finally
            {
                release.Set();
                foreach (Action waitForThread in waitForThreads)
                {
                    waitForThread();
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void ConstructorTest()
        {
            const int SmallStackSizeBytes = 128 << 10; // 128 KB
            const int LargeStackSizeBytes = 16 << 20;  // 16 MB

            int pageSizeBytes = Environment.SystemPageSize;

            // Leave some buffer for other data structures that will take some of the allocated stack space
            int stackSizeBufferBytes = pageSizeBytes * 16;

            Action<Thread> startThreadAndJoin =
                t =>
                {
                    t.IsBackground = true;
                    t.Start();
                    Assert.True(t.Join(UnexpectedTimeoutMilliseconds));
                };
            Action<int> verifyStackSize =
                stackSizeBytes =>
                {
                    // Try to stack-allocate an array to verify that close to the expected amount of stack space is actually
                    // available
                    int bufferSizeBytes = Math.Max(SmallStackSizeBytes / 4, stackSizeBytes - stackSizeBufferBytes);
                    unsafe
                    {
                        byte* buffer = stackalloc byte[bufferSizeBytes];
                        for (int i = 0; i < bufferSizeBytes; i += pageSizeBytes)
                        {
                            Volatile.Write(ref buffer[i], 0xff);
                        }
                        Volatile.Write(ref buffer[bufferSizeBytes - 1], 0xff);
                    }
                };
            startThreadAndJoin(new Thread(() => verifyStackSize(0)));
            startThreadAndJoin(new Thread(() => verifyStackSize(0), 0));
            startThreadAndJoin(new Thread(() => verifyStackSize(SmallStackSizeBytes), SmallStackSizeBytes));
            startThreadAndJoin(new Thread(() => verifyStackSize(LargeStackSizeBytes), LargeStackSizeBytes));
            startThreadAndJoin(new Thread(state => verifyStackSize(0)));
            startThreadAndJoin(new Thread(state => verifyStackSize(0), 0));
            startThreadAndJoin(new Thread(state => verifyStackSize(SmallStackSizeBytes), SmallStackSizeBytes));
            startThreadAndJoin(new Thread(state => verifyStackSize(LargeStackSizeBytes), LargeStackSizeBytes));

            Assert.Throws<ArgumentNullException>(() => new Thread((ThreadStart)null));
            Assert.Throws<ArgumentNullException>(() => new Thread((ThreadStart)null, 0));
            Assert.Throws<ArgumentNullException>(() => new Thread((ParameterizedThreadStart)null));
            Assert.Throws<ArgumentNullException>(() => new Thread((ParameterizedThreadStart)null, 0));

            Assert.Throws<ArgumentOutOfRangeException>(() => new Thread(() => { }, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new Thread(state => { }, -1));
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Any & ~TestPlatforms.Browser & ~TestPlatforms.Wasi)]
        [SkipOnCoreClr("GC stress can advance memory-pressure history during the test.", RuntimeTestModes.AnyGCStress)]
        [InlineData(false)]
        [InlineData(true)]
        public static void UnattachedThreadDoesNotRemoveMemoryPressure(bool failConstructor)
        {
            RemoteExecutor.Invoke(static failConstruction =>
            {
                // Losing candidates never run a constructor; failed public constructors also leave no native thread.
                Thread thread = (Thread)RuntimeHelpers.GetUninitializedObject(typeof(Thread));
                if (bool.Parse(failConstruction))
                {
                    ConstructorInfo constructor = typeof(Thread).GetConstructor(new[] { typeof(ThreadStart) });
                    TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() =>
                        constructor.Invoke(thread, new object[] { null }));
                    Assert.IsType<ArgumentNullException>(exception.InnerException);
                }
                GC.SuppressFinalize(thread);

                MethodInfo finalize = typeof(Thread).GetMethod("Finalize", BindingFlags.Instance | BindingFlags.NonPublic);
                Type pressureType = typeof(GC).GetNestedType("MemoryPressure", BindingFlags.NonPublic);
                long[] removed = (long[])pressureType.GetField("s_removePressure", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.RemoveMemoryPressure(1);
                long before = 0;
                foreach (long value in removed)
                {
                    before += value;
                }

                finalize.Invoke(thread, null);
                finalize.Invoke(thread, null);

                long after = 0;
                foreach (long value in removed)
                {
                    after += value;
                }

                Assert.Equal(before, after);
            }, failConstructor.ToString()).Dispose();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public static void ConstructorTest_WithoutMultithreading()
        {
            Assert.Throws<ArgumentNullException>(() => new Thread((ThreadStart)null));
            Assert.Throws<ArgumentNullException>(() => new Thread((ThreadStart)null, 0));
            Assert.Throws<ArgumentNullException>(() => new Thread((ParameterizedThreadStart)null));
            Assert.Throws<ArgumentNullException>(() => new Thread((ParameterizedThreadStart)null, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => new Thread(() => { }, -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => new Thread(state => { }, -1));

            Thread first = new Thread(() => { });
            Thread second = new Thread(state => { });

            Assert.True(first.ManagedThreadId > 1);
            Assert.True(second.ManagedThreadId > 1);
            Assert.NotEqual(first.ManagedThreadId, second.ManagedThreadId);
            Assert.NotEqual(Environment.CurrentManagedThreadId, first.ManagedThreadId);
            Assert.Equal(1, Thread.CurrentThread.ManagedThreadId);

            Thread current = Thread.CurrentThread;
            bool wasBackground = current.IsBackground;
            try
            {
                current.IsBackground = !wasBackground;
                Assert.Equal(!wasBackground, current.IsBackground);
            }
            finally
            {
                current.IsBackground = wasBackground;
            }

            Assert.False(first.IsAlive);
            Assert.Equal(ThreadState.Unstarted, first.ThreadState);
            Assert.False(first.IsBackground);
            first.IsBackground = true;
            Assert.True(first.IsBackground);
            Assert.Equal(ThreadState.Unstarted | ThreadState.Background, first.ThreadState);

            Assert.Equal(ThreadPriority.Normal, first.Priority);
            first.Priority = ThreadPriority.AboveNormal;
            Assert.Equal(ThreadPriority.AboveNormal, first.Priority);
            Assert.Throws<ArgumentOutOfRangeException>(() => first.Priority = (ThreadPriority)int.MaxValue);

            const string ThreadName = "unstarted";
            first.Name = ThreadName;
            Assert.Equal(ThreadName, first.Name);
            first.Name = null;
            Assert.Null(first.Name);

            Assert.Throws<PlatformNotSupportedException>(() => first.Start());
            Assert.Throws<PlatformNotSupportedException>(() => first.Start(new object()));
            Assert.Throws<PlatformNotSupportedException>(() => first.UnsafeStart());
            Assert.Throws<PlatformNotSupportedException>(() => first.UnsafeStart(new object()));
            Assert.Throws<PlatformNotSupportedException>(() => second.Start());
            Assert.Throws<PlatformNotSupportedException>(() => second.Start(new object()));
            Assert.Throws<PlatformNotSupportedException>(() => second.UnsafeStart());
            Assert.Throws<PlatformNotSupportedException>(() => second.UnsafeStart(new object()));
            Assert.Throws<ArgumentNullException>(() => first.CurrentCulture = null);
            Assert.Throws<ArgumentNullException>(() => first.CurrentUICulture = null);
            first.CurrentCulture = CultureInfo.InvariantCulture;
            first.CurrentUICulture = CultureInfo.InvariantCulture;
            Assert.Throws<InvalidOperationException>(() => first.CurrentCulture);
            Assert.Throws<InvalidOperationException>(() => first.CurrentUICulture);
            Assert.Equal(ThreadState.Unstarted | ThreadState.Background, first.ThreadState);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public static void ThreadStaticValuePersistsWhenConstructingThread()
        {
            const int ThreadStaticValue = 1;
            const int GlobalStaticValue = 2;
            const int UpdatedGlobalStaticValue = 3;
            const int UpdatedThreadStaticValue = 4;

            t_threadStaticValue = ThreadStaticValue;
            object reference = new object();
            t_threadStaticReference = reference;
            s_globalStaticValue = GlobalStaticValue;

            _ = new Thread(() => { });
            GC.Collect();

            Assert.Equal(ThreadStaticValue, t_threadStaticValue);
            Assert.Same(reference, t_threadStaticReference);
            Assert.Equal(GlobalStaticValue, s_globalStaticValue);

            s_globalStaticValue = UpdatedGlobalStaticValue;
            Assert.Equal(ThreadStaticValue, t_threadStaticValue);
            Assert.Equal(UpdatedGlobalStaticValue, s_globalStaticValue);

            t_threadStaticValue = UpdatedThreadStaticValue;
            Assert.Equal(UpdatedThreadStaticValue, t_threadStaticValue);
            Assert.Equal(UpdatedGlobalStaticValue, s_globalStaticValue);
            t_threadStaticReference = null;
        }

        public static IEnumerable<object[]> ApartmentStateTest_MemberData()
        {
            yield return
                new object[]
                {
#pragma warning disable 618 // Obsolete members
                    new Func<Thread, ApartmentState>(t => t.ApartmentState),
#pragma warning restore 618 // Obsolete members
                    new Func<Thread, ApartmentState, int>(
                        (t, value) =>
                        {
                            try
                            {
#pragma warning disable 618 // Obsolete members
                                t.ApartmentState = value;
#pragma warning restore 618 // Obsolete members
                                return 0;
                            }
                            catch (ArgumentOutOfRangeException)
                            {
                                return 1;
                            }
                            catch (PlatformNotSupportedException)
                            {
                                return 3;
                            }
                        }),
                    0
                };
            yield return
                new object[]
                {
                    new Func<Thread, ApartmentState>(t => t.GetApartmentState()),
                    new Func<Thread, ApartmentState, int>(
                        (t, value) =>
                        {
                            try
                            {
                                t.SetApartmentState(value);
                                return 0;
                            }
                            catch (ArgumentOutOfRangeException)
                            {
                                return 1;
                            }
                            catch (InvalidOperationException)
                            {
                                return 2;
                            }
                            catch (PlatformNotSupportedException)
                            {
                                return 3;
                            }
                        }),
                    1
                };
            yield return
                new object[]
                {
                    new Func<Thread, ApartmentState>(t => t.GetApartmentState()),
                    new Func<Thread, ApartmentState, int>(
                        (t, value) =>
                        {
                            try
                            {
                                return t.TrySetApartmentState(value) ? 0 : 2;
                            }
                            catch (ArgumentOutOfRangeException)
                            {
                                return 1;
                            }
                            catch (PlatformNotSupportedException)
                            {
                                return 3;
                            }
                        }),
                    2
                };
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWindowsNanoServer), nameof(PlatformDetection.IsNotMobile), nameof(PlatformDetection.HasHostExecutable))]
        [InlineData("STAMain.dll", "GetApartmentStateTest")]
        [InlineData("STAMain.dll", "SetApartmentStateTest")]
        [InlineData("STAMain.dll", "WaitAllNotSupportedOnSta_Test0")]
        [InlineData("STAMain.dll", "WaitAllNotSupportedOnSta_Test1")]
        [InlineData("MTAMain.dll", "GetApartmentStateTest")]
        [InlineData("MTAMain.dll", "SetApartmentStateTest")]
        [InlineData("DefaultApartmentStateMain.dll", "GetApartmentStateTest")]
        [InlineData("DefaultApartmentStateMain.dll", "SetApartmentStateTest")]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/86722", typeof(PlatformDetection), nameof(PlatformDetection.IsReadyToRunCompiled))]
        public static void ApartmentState_AttributePresent(string appName, string testName)
        {
            var psi = new ProcessStartInfo();
            psi.FileName = DummyClass.HostRunnerTest;
            psi.Arguments = $"{appName} {testName}";

            using (Process p = Process.Start(psi))
            {
                p.WaitForExit();
                Assert.Equal(PlatformDetection.IsWindows ? 0 : 2, p.ExitCode);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Windows)]
        public static void ApartmentState_NoAttributePresent_DefaultState_Windows()
        {
            RemoteExecutor.Invoke(() =>
            {
                Assert.Equal(ApartmentState.MTA, Thread.CurrentThread.GetApartmentState());
                AssertExtensions.ThrowsContains<InvalidOperationException>(() => Thread.CurrentThread.SetApartmentState(ApartmentState.STA), "MTA");
                Thread.CurrentThread.SetApartmentState(ApartmentState.MTA);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public static void ApartmentState_NoAttributePresent_DefaultState_Unix()
        {
            RemoteExecutor.Invoke(() =>
            {
                Assert.Equal(ApartmentState.Unknown, Thread.CurrentThread.GetApartmentState());
                Assert.Throws<PlatformNotSupportedException>(() => Thread.CurrentThread.SetApartmentState(ApartmentState.MTA));
            }).Dispose();
        }

        private static bool IsWindowsNanoServerAndRemoteExecutorSupported => PlatformDetection.IsWindowsNanoServer && RemoteExecutor.IsSupported;

        // Thread is always initialized as MTA irrespective of the attribute present.
        [ConditionalFact(typeof(ThreadTests), nameof(IsWindowsNanoServerAndRemoteExecutorSupported))]
        public static void ApartmentState_NoAttributePresent_DefaultState_Nano()
        {
            RemoteExecutor.Invoke(() =>
            {
                Assert.Throws<InvalidOperationException>(() => Thread.CurrentThread.SetApartmentState(ApartmentState.STA));
                Assert.Equal(ApartmentState.MTA, Thread.CurrentThread.GetApartmentState());
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public static void ApartmentState_NoAttributePresent_STA_Unix()
        {
            RemoteExecutor.Invoke(() =>
            {
                Assert.Throws<PlatformNotSupportedException>(() => Thread.CurrentThread.SetApartmentState(ApartmentState.STA));
            }).Dispose();
        }

        [Theory]
        [MemberData(nameof(ApartmentStateTest_MemberData))]
        [PlatformSpecific(TestPlatforms.Windows)]  // Expected behavior differs on Unix and Windows
        public static void GetSetApartmentStateTest_ChangeAfterThreadStarted_Windows(
            Func<Thread, ApartmentState> getApartmentState,
            Func<Thread, ApartmentState, int> setApartmentState,
            int setType /* 0 = ApartmentState setter, 1 = SetApartmentState, 2 = TrySetApartmentState */)
        {
            ThreadTestHelpers.RunTestInBackgroundThread(() =>
            {
                var t = Thread.CurrentThread;
                Assert.Equal(1, setApartmentState(t, ApartmentState.STA - 1));
                Assert.Equal(1, setApartmentState(t, ApartmentState.Unknown + 1));

                Assert.Equal(ApartmentState.MTA, getApartmentState(t));
                Assert.Equal(0, setApartmentState(t, ApartmentState.MTA));
                Assert.Equal(ApartmentState.MTA, getApartmentState(t));
                Assert.Equal(setType == 0 ? 0 : 2, setApartmentState(t, ApartmentState.STA)); // MTA<->STA cannot be changed directly after thread is started
                Assert.Equal(ApartmentState.MTA, getApartmentState(t));

                if (!PlatformDetection.IsWindowsNanoServer)
                {
                    Assert.Equal(0, setApartmentState(t, ApartmentState.Unknown)); // Compat quirk: MTA<->STA can be changed by going through Unknown
                    Assert.Equal(ApartmentState.MTA, getApartmentState(t));
                    Assert.Equal(0, setApartmentState(t, ApartmentState.STA));
                    Assert.Equal(ApartmentState.STA, getApartmentState(t));
                    Assert.Equal(0, setApartmentState(t, ApartmentState.Unknown));
                    Assert.Equal(ApartmentState.MTA, getApartmentState(t));
                    Assert.Equal(0, setApartmentState(t, ApartmentState.MTA));
                    Assert.Equal(ApartmentState.MTA, getApartmentState(t));
                }
            });
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWindowsNanoServer))]
        [MemberData(nameof(ApartmentStateTest_MemberData))]
        [PlatformSpecific(TestPlatforms.Windows)]  // Expected behavior differs on Unix and Windows
        public static void ApartmentStateTest_ChangeBeforeThreadStarted_Windows(
            Func<Thread, ApartmentState> getApartmentState,
            Func<Thread, ApartmentState, int> setApartmentState,
            int setType /* 0 = ApartmentState setter, 1 = SetApartmentState, 2 = TrySetApartmentState */)
        {
            ApartmentState apartmentStateInThread = ApartmentState.Unknown;
            Thread t = null;
            t = new Thread(() => apartmentStateInThread = getApartmentState(t));
            t.IsBackground = true;
            Assert.Equal(0, setApartmentState(t, ApartmentState.STA));
            Assert.Equal(ApartmentState.STA, getApartmentState(t));
            Assert.Equal(setType == 0 ? 0 : 2, setApartmentState(t, ApartmentState.MTA)); // cannot be changed more than once
            Assert.Equal(ApartmentState.STA, getApartmentState(t));
            t.Start();
            Assert.True(t.Join(UnexpectedTimeoutMilliseconds));

            Assert.Equal(ApartmentState.STA, apartmentStateInThread);
        }


        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsWindowsNanoServer))]
        [MemberData(nameof(ApartmentStateTest_MemberData))]
        public static void ApartmentStateTest_ChangeBeforeThreadStarted_Windows_Nano_Server(
            Func<Thread, ApartmentState> getApartmentState,
            Func<Thread, ApartmentState, int> setApartmentState,
            int setType /* 0 = ApartmentState setter, 1 = SetApartmentState, 2 = TrySetApartmentState */)
        {
            ApartmentState apartmentStateInThread = ApartmentState.Unknown;
            Thread t = null;
            t = new Thread(() => apartmentStateInThread = getApartmentState(t));
            t.IsBackground = true;
            Assert.Equal(0, setApartmentState(t, ApartmentState.STA));
            Assert.Equal(ApartmentState.STA, getApartmentState(t));
            Assert.Equal(setType == 0 ? 0 : 2, setApartmentState(t, ApartmentState.MTA)); // cannot be changed more than once
            Assert.Equal(ApartmentState.STA, getApartmentState(t));

            Exception ex = Assert.Throws<ThreadStartException>(() => t.Start()); // Windows Nano Server does not support starting threads in the STA.
            Assert.IsType<PlatformNotSupportedException>(ex.InnerException);
        }



        [Theory]
        [MemberData(nameof(ApartmentStateTest_MemberData))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]  // Expected behavior differs on Unix and Windows
        public static void ApartmentStateTest_Unix(
            Func<Thread, ApartmentState> getApartmentState,
            Func<Thread, ApartmentState, int> setApartmentState,
            int setType /* 0 = ApartmentState setter, 1 = SetApartmentState, 2 = TrySetApartmentState */)
        {
            var t = new Thread(() => { });
            Assert.Equal(ApartmentState.Unknown, getApartmentState(t));
            Assert.Equal(0, setApartmentState(t, ApartmentState.Unknown));

            int expectedFailure;
            switch (setType)
            {
                case 0:
                    expectedFailure = 0; // ApartmentState setter - no exception, but value does not change
                    break;
                case 1:
                    expectedFailure = 3; // SetApartmentState - InvalidOperationException
                    break;
                default:
                    expectedFailure = 2; // TrySetApartmentState - returns false
                    break;
            }
            Assert.Equal(expectedFailure, setApartmentState(t, ApartmentState.STA));
            Assert.Equal(expectedFailure, setApartmentState(t, ApartmentState.MTA));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CurrentCultureTest_DifferentThread()
        {
            CultureInfo culture = (CultureInfo)CultureInfo.CurrentCulture.Clone();
            CultureInfo uiCulture = (CultureInfo)CultureInfo.CurrentCulture.Clone();

            ExceptionDispatchInfo exceptionFromThread = null;
            var t = new Thread(() =>
            {
                try
                {
                    Assert.Same(culture, Thread.CurrentThread.CurrentCulture);
                    Assert.Same(uiCulture, Thread.CurrentThread.CurrentUICulture);
                }
                catch (Exception e)
                {
                    exceptionFromThread = ExceptionDispatchInfo.Capture(e);
                }
            });

            // We allow setting thread culture of unstarted threads to ease .NET Framework migration. It is pattern used
            // in real world .NET Framework apps.
            t.CurrentCulture = culture;
            t.CurrentUICulture = uiCulture;

            // Cannot access culture properties on a thread object from a different thread
            Assert.Throws<InvalidOperationException>(() => t.CurrentCulture);
            Assert.Throws<InvalidOperationException>(() => t.CurrentUICulture);

            t.Start();
            // Cannot access culture properties on a thread object from a different thread once the thread is started
            // .NET Framework allowed this, but it did not work reliably. .NET Core throws instead.
            Assert.Throws<InvalidOperationException>(() => { t.CurrentCulture = culture; });
            Assert.Throws<InvalidOperationException>(() => { t.CurrentUICulture = uiCulture; });
            Assert.Throws<InvalidOperationException>(() => t.CurrentCulture);
            Assert.Throws<InvalidOperationException>(() => t.CurrentUICulture);
            t.Join();

            exceptionFromThread?.Throw();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CurrentCultureTest()
        {
            ThreadTestHelpers.RunTestInBackgroundThread(() =>
            {
                var t = Thread.CurrentThread;
                var originalCulture = CultureInfo.CurrentCulture;
                var originalUICulture = CultureInfo.CurrentUICulture;
                var otherCulture = CultureInfo.InvariantCulture;

                // Culture properties return the same value as those on CultureInfo
                Assert.Equal(originalCulture, t.CurrentCulture);
                Assert.Equal(originalUICulture, t.CurrentUICulture);

                try
                {
                    // Changing culture properties on CultureInfo causes the values of properties on the current thread to change
                    CultureInfo.CurrentCulture = otherCulture;
                    CultureInfo.CurrentUICulture = otherCulture;
                    Assert.Equal(otherCulture, t.CurrentCulture);
                    Assert.Equal(otherCulture, t.CurrentUICulture);

                    // Changing culture properties on the current thread causes new values to be returned, and causes the values of
                    // properties on CultureInfo to change
                    t.CurrentCulture = originalCulture;
                    t.CurrentUICulture = originalUICulture;
                    Assert.Equal(originalCulture, t.CurrentCulture);
                    Assert.Equal(originalUICulture, t.CurrentUICulture);
                    Assert.Equal(originalCulture, CultureInfo.CurrentCulture);
                    Assert.Equal(originalUICulture, CultureInfo.CurrentUICulture);
                }
                finally
                {
                    CultureInfo.CurrentCulture = originalCulture;
                    CultureInfo.CurrentUICulture = originalUICulture;
                }

                Assert.Throws<ArgumentNullException>(() => t.CurrentCulture = null);
                Assert.Throws<ArgumentNullException>(() => t.CurrentUICulture = null);
            });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CurrentPrincipalTest_SkipOnDesktopFramework()
        {
            ThreadTestHelpers.RunTestInBackgroundThread(() => Assert.Null(Thread.CurrentPrincipal));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CurrentPrincipalTest()
        {
            ThreadTestHelpers.RunTestInBackgroundThread(() =>
            {
                var originalPrincipal = Thread.CurrentPrincipal;
                var otherPrincipal =
                    new GenericPrincipal(new GenericIdentity(string.Empty, string.Empty), new string[] { string.Empty });

                Thread.CurrentPrincipal = otherPrincipal;
                Assert.Equal(otherPrincipal, Thread.CurrentPrincipal);

                Thread.CurrentPrincipal = originalPrincipal;
                Assert.Equal(originalPrincipal, Thread.CurrentPrincipal);
            });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CurrentPrincipalContextFlowTest()
        {
            ThreadTestHelpers.RunTestInBackgroundThread(async () =>
            {
                Thread.CurrentPrincipal = new ClaimsPrincipal();

                await Task.Run(async () =>
                {

                    Assert.IsType<ClaimsPrincipal>(Thread.CurrentPrincipal);

                    await Task.Run(async () =>
                    {
                        Assert.IsType<ClaimsPrincipal>(Thread.CurrentPrincipal);

                        Thread.CurrentPrincipal = new GenericPrincipal(new GenericIdentity("name"), new string[0]);

                        await Task.Run(() =>
                        {
                            Assert.IsType<GenericPrincipal>(Thread.CurrentPrincipal);
                        });

                        Assert.IsType<GenericPrincipal>(Thread.CurrentPrincipal);
                    });

                    Assert.IsType<ClaimsPrincipal>(Thread.CurrentPrincipal);
                });

                Assert.IsType<ClaimsPrincipal>(Thread.CurrentPrincipal);
            });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CurrentPrincipalContextFlowTest_NotFlow()
        {
            ThreadTestHelpers.RunTestInBackgroundThread(async () =>
            {
                Thread.CurrentPrincipal = new ClaimsPrincipal();

                Task task;
                using (ExecutionContext.SuppressFlow())
                {
                    Assert.True(ExecutionContext.IsFlowSuppressed());

                    task = Task.Run(() =>
                    {
                        Assert.Null(Thread.CurrentPrincipal);
                        Assert.False(ExecutionContext.IsFlowSuppressed());
                    });
                }

                Assert.False(ExecutionContext.IsFlowSuppressed());

                await task;
            });
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void CurrentPrincipal_SetNull()
        {
            // We run test on remote process because we need to set same principal policy
            // On .NET Framework default principal policy is PrincipalPolicy.UnauthenticatedPrincipal
            RemoteExecutor.Invoke(() =>
            {
                AppDomain.CurrentDomain.SetPrincipalPolicy(PrincipalPolicy.NoPrincipal);

                Assert.Null(Thread.CurrentPrincipal);

                Thread.CurrentPrincipal = null;
                Assert.Null(Thread.CurrentPrincipal);

                Thread.CurrentPrincipal = new ClaimsPrincipal();
                Assert.IsType<ClaimsPrincipal>(Thread.CurrentPrincipal);

                Thread.CurrentPrincipal = null;
                Assert.Null(Thread.CurrentPrincipal);

                Thread.CurrentPrincipal = new ClaimsPrincipal();
                Assert.IsType<ClaimsPrincipal>(Thread.CurrentPrincipal);
            }).Dispose();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void CurrentThreadTest()
        {
            Thread otherThread = null;
            var t = new Thread(() => otherThread = Thread.CurrentThread);
            t.IsBackground = true;
            t.Start();
            Assert.True(t.Join(UnexpectedTimeoutMilliseconds));

            Assert.Equal(t, otherThread);

            var mainThread = Thread.CurrentThread;
            Assert.NotNull(mainThread);
            Assert.NotEqual(mainThread, otherThread);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void ExecutionContextTest()
        {
            ThreadTestHelpers.RunTestInBackgroundThread(
                () => Assert.Equal(ExecutionContext.Capture(), Thread.CurrentThread.ExecutionContext));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void IsAliveTest()
        {
            var isAliveWhenRunning = false;
            Thread t = null;
            t = new Thread(() => isAliveWhenRunning = t.IsAlive);
            t.IsBackground = true;

            Assert.False(t.IsAlive);
            t.Start();
            Assert.True(t.Join(UnexpectedTimeoutMilliseconds));
            Assert.True(isAliveWhenRunning);
            Assert.False(t.IsAlive);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void IsBackgroundTest()
        {
            var t = new Thread(() => { });
            Assert.False(t.IsBackground);
            t.IsBackground = true;
            Assert.True(t.IsBackground);
            t.Start();
            Assert.True(t.Join(UnexpectedTimeoutMilliseconds));

            // Cannot use this property after the thread is dead
            Assert.Throws<ThreadStateException>(() => t.IsBackground);
            Assert.Throws<ThreadStateException>(() => t.IsBackground = false);
            Assert.Throws<ThreadStateException>(() => t.IsBackground = true);

            // Verify that the test process can shut down gracefully with a hung background thread
            t = new Thread(() => Thread.Sleep(Timeout.Infinite));
            t.IsBackground = true;
            t.Start();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void IsThreadPoolThreadTest()
        {
            var isThreadPoolThread = false;
            Thread t = null;
            t = new Thread(() => { isThreadPoolThread = t.IsThreadPoolThread; });
            t.IsBackground = true;
            Assert.False(t.IsThreadPoolThread);

            t.Start();
            Assert.True(t.Join(UnexpectedTimeoutMilliseconds));
            Assert.False(isThreadPoolThread);

            var e = new ManualResetEvent(false);
            ThreadPool.QueueUserWorkItem(
                state =>
                {
                    isThreadPoolThread = Thread.CurrentThread.IsThreadPoolThread;
                    e.Set();
                });
            e.CheckedWait();
            Assert.True(isThreadPoolThread);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void ManagedThreadIdTest()
        {
            var e = new ManualResetEvent(false);
            Action waitForThread;
            var t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, e.CheckedWait);
            t.IsBackground = true;
            t.Start();
            Assert.NotEqual(Environment.CurrentManagedThreadId, t.ManagedThreadId);
            e.Set();
            waitForThread();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void NameTest()
        {
            string name = Guid.NewGuid().ToString("N");
            Action waitForThread;
            var t =
                ThreadTestHelpers.CreateGuardedThread(out waitForThread, () =>
                {
                    var ct = Thread.CurrentThread;
                    Assert.Equal(name, ct.Name);
                    ct.Name = name + "xyz";
                    Assert.Equal(name + "xyz", ct.Name);
                    ct.Name = null;
                    Assert.Null(ct.Name);
                    ct.Name = name;
                    Assert.Equal(name, ct.Name);
                });
            t.IsBackground = true;
            Assert.Null(t.Name);
            t.Name = null;
            Assert.Null(t.Name);
            t.Name = name + "xyz";
            Assert.Equal(name + "xyz", t.Name);
            t.Name = name;
            Assert.Equal(name, t.Name);
            t.Start();
            waitForThread();

            ThreadTestHelpers.RunTestInBackgroundThread(() =>
            {
                var ct = Thread.CurrentThread;
                Assert.Null(ct.Name);
                ct.Name = name;
                Assert.Equal(name, ct.Name);
                ct.Name = name + "xyz";
                Assert.Equal(name + "xyz", ct.Name);
                ct.Name = null;
                Assert.Null(ct.Name);
                ct.Name = name;
                Assert.Equal(name, ct.Name);
            });
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void ThreadNameDoesNotAffectProcessName()
        {
            // On Linux, changing the main thread name affects ProcessName.
            // To avoid that, .NET ignores requests to change the main thread name.
            RemoteExecutor.Invoke(() =>
            {
                const string ThreadName = "my-thread";
                Thread.CurrentThread.Name = ThreadName;
                Assert.Equal(ThreadName, Thread.CurrentThread.Name);
                Assert.NotEqual(ThreadName, Process.GetCurrentProcess().ProcessName);
            }).Dispose();
        }

        [ActiveIssue("https://github.com/dotnet/runtime/issues/72246", typeof(PlatformDetection), nameof(PlatformDetection.IsNativeAot))]
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void PriorityTest()
        {
            var e = new ManualResetEvent(false);
            Action waitForThread;
            var t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, e.CheckedWait);
            t.IsBackground = true;
            Assert.Equal(ThreadPriority.Normal, t.Priority);
            t.Priority = ThreadPriority.AboveNormal;
            Assert.Equal(ThreadPriority.AboveNormal, t.Priority);
            t.Start();
            Assert.Equal(ThreadPriority.AboveNormal, t.Priority);
            t.Priority = ThreadPriority.Normal;
            Assert.Equal(ThreadPriority.Normal, t.Priority);
            e.Set();
            waitForThread();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void ThreadStateTest()
        {
            var e0 = new ManualResetEvent(false);
            var e1 = new AutoResetEvent(false);
            Action waitForThread;
            var t =
                ThreadTestHelpers.CreateGuardedThread(out waitForThread, () =>
                {
                    e0.CheckedWait();
                    ThreadTestHelpers.WaitForConditionWithoutBlocking(() => e1.WaitOne(0));
                });
            Assert.Equal(ThreadState.Unstarted, t.ThreadState);
            t.IsBackground = true;
            Assert.Equal(ThreadState.Unstarted | ThreadState.Background, t.ThreadState);

            t.Start();
            ThreadTestHelpers.WaitForCondition(() => t.ThreadState == (ThreadState.WaitSleepJoin | ThreadState.Background));

            e0.Set();
            ThreadTestHelpers.WaitForCondition(() => t.ThreadState == (ThreadState.Running | ThreadState.Background));

            e1.Set();
            waitForThread();
            Assert.Equal(ThreadState.Stopped, t.ThreadState);

            t = ThreadTestHelpers.CreateGuardedThread(
                    out waitForThread,
                    () => ThreadTestHelpers.WaitForConditionWithoutBlocking(() => e1.WaitOne(0)));
            t.Start();
            ThreadTestHelpers.WaitForCondition(() => t.ThreadState == ThreadState.Running);

            e1.Set();
            waitForThread();
            Assert.Equal(ThreadState.Stopped, t.ThreadState);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void AbortSuspendTest()
        {
            var e = new ManualResetEvent(false);
            Action waitForThread;
            var t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, e.CheckedWait);
            t.IsBackground = true;

            Action verify = () =>
            {
#pragma warning disable SYSLIB0006, 618 // Obsolete: Abort, Suspend, Resume, ResetAbort
                Assert.Throws<PlatformNotSupportedException>(() => t.Abort());
                Assert.Throws<PlatformNotSupportedException>(() => t.Abort(t));
                Assert.Throws<PlatformNotSupportedException>(() => Thread.ResetAbort());
                Assert.Throws<PlatformNotSupportedException>(() => t.Suspend());
                Assert.Throws<PlatformNotSupportedException>(() => t.Resume());
#pragma warning restore SYSLIB0006, 618 // Obsolete: Abort, Suspend, Resume, ResetAbort
            };
            verify();

            t.Start();
            verify();

            e.Set();
            waitForThread();
        }

        private static void VerifyLocalDataSlot(LocalDataStoreSlot slot)
        {
            Assert.NotNull(slot);

            var waitForThreadArray = new Action[2];
            var threadArray = new Thread[2];
            var barrier = new Barrier(threadArray.Length);
            var cancellationTokenSource = new CancellationTokenSource();
            var cancellationToken = cancellationTokenSource.Token;

            Func<bool> barrierSignalAndWait =
                () =>
                {
                    try
                    {
                        Assert.True(barrier.SignalAndWait(UnexpectedTimeoutMilliseconds, cancellationToken));
                    }
                    catch (OperationCanceledException)
                    {
                        return false;
                    }
                    return true;
                };

            Action<int> threadMain =
                threadIndex =>
                {
                    try
                    {
                        Assert.Null(Thread.GetData(slot));
                        if (!barrierSignalAndWait())
                        {
                            return;
                        }

                        if (threadIndex == 0)
                        {
                            Thread.SetData(slot, threadIndex);
                        }
                        if (!barrierSignalAndWait())
                        {
                            return;
                        }

                        if (threadIndex == 0)
                        {
                            Assert.Equal(threadIndex, Thread.GetData(slot));
                        }
                        else
                        {
                            Assert.Null(Thread.GetData(slot));
                        }
                        if (!barrierSignalAndWait())
                        {
                            return;
                        }

                        if (threadIndex != 0)
                        {
                            Thread.SetData(slot, threadIndex);
                        }
                        if (!barrierSignalAndWait())
                        {
                            return;
                        }

                        Assert.Equal(threadIndex, Thread.GetData(slot));
                        if (!barrierSignalAndWait())
                        {
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        cancellationTokenSource.Cancel();
                        throw new TargetInvocationException(ex);
                    }
                };

            for (int i = 0; i < threadArray.Length; ++i)
            {
                threadArray[i] = ThreadTestHelpers.CreateGuardedThread(out waitForThreadArray[i], () => threadMain(i));
                threadArray[i].IsBackground = true;
                threadArray[i].Start();
            }

            foreach (var waitForThread in waitForThreadArray)
            {
                waitForThread();
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void LocalDataSlotTest()
        {
            var slot = Thread.AllocateDataSlot();
            var slot2 = Thread.AllocateDataSlot();
            Assert.NotEqual(slot, slot2);
            VerifyLocalDataSlot(slot);
            VerifyLocalDataSlot(slot2);

            var slotName = "System.Threading.Threads.Tests.LocalDataSlotTest";
            var slotName2 = slotName + ".2";
            var invalidSlotName = slotName + ".Invalid";

            try
            {
                // AllocateNamedDataSlot allocates
                slot = Thread.AllocateNamedDataSlot(slotName);
                AssertExtensions.Throws<ArgumentException>(null, () => Thread.AllocateNamedDataSlot(slotName));
                slot2 = Thread.AllocateNamedDataSlot(slotName2);
                Assert.NotEqual(slot, slot2);
                VerifyLocalDataSlot(slot);
                VerifyLocalDataSlot(slot2);

                // Free the same slot twice, should be fine
                Thread.FreeNamedDataSlot(slotName2);
                Thread.FreeNamedDataSlot(slotName2);
            }
            catch (Exception ex)
            {
                Thread.FreeNamedDataSlot(slotName);
                Thread.FreeNamedDataSlot(slotName2);
                throw new TargetInvocationException(ex);
            }

            try
            {
                // GetNamedDataSlot gets or allocates
                var tempSlot = Thread.GetNamedDataSlot(slotName);
                Assert.Equal(slot, tempSlot);
                tempSlot = Thread.GetNamedDataSlot(slotName2);
                Assert.NotEqual(slot2, tempSlot);
                slot2 = tempSlot;
                Assert.NotEqual(slot, slot2);
                VerifyLocalDataSlot(slot);
                VerifyLocalDataSlot(slot2);
            }
            finally
            {
                Thread.FreeNamedDataSlot(slotName);
                Thread.FreeNamedDataSlot(slotName2);
            }

            try
            {
                // A named slot can be used after the name is freed, since only the name is freed, not the slot
                slot = Thread.AllocateNamedDataSlot(slotName);
                Thread.FreeNamedDataSlot(slotName);
                slot2 = Thread.AllocateNamedDataSlot(slotName); // same name
                Thread.FreeNamedDataSlot(slotName);
                Assert.NotEqual(slot, slot2);
                VerifyLocalDataSlot(slot);
                VerifyLocalDataSlot(slot2);
            }
            finally
            {
                Thread.FreeNamedDataSlot(slotName);
                Thread.FreeNamedDataSlot(slotName2);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void InterruptTest()
        {
            // Interrupting a thread that is not blocked does not do anything, but once the thread starts blocking, it gets
            // interrupted and does not auto-reset the signaled event
            var threadReady = new AutoResetEvent(false);
            var continueThread = new AutoResetEvent(false);
            bool continueThreadBool = false;
            Action waitForThread;
            var t =
                ThreadTestHelpers.CreateGuardedThread(out waitForThread, () =>
                {
                    threadReady.Set();
                    ThreadTestHelpers.WaitForConditionWithoutBlocking(() => Volatile.Read(ref continueThreadBool));
                    threadReady.Set();
                    Assert.Throws<ThreadInterruptedException>(() => continueThread.CheckedWait());
                });
            t.IsBackground = true;
            t.Start();
            threadReady.CheckedWait();
            continueThread.Set();
            t.Interrupt();
            Assert.False(threadReady.WaitOne(ExpectedTimeoutMilliseconds));
            Volatile.Write(ref continueThreadBool, true);
            waitForThread();
            Assert.True(continueThread.WaitOne(0));

            // Interrupting a dead thread does nothing
            t.Interrupt();

            // Interrupting an unstarted thread causes the thread to be interrupted after it is started and starts blocking
            t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, () =>
                    Assert.Throws<ThreadInterruptedException>(() => continueThread.CheckedWait()));
            t.IsBackground = true;
            t.Interrupt();
            t.Start();
            waitForThread();

            // A thread that is already blocked on a synchronization primitive unblocks immediately
            continueThread.Reset();
            t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, () =>
                    Assert.Throws<ThreadInterruptedException>(() => continueThread.CheckedWait()));
            t.IsBackground = true;
            t.Start();
            ThreadTestHelpers.WaitForCondition(() => (t.ThreadState & ThreadState.WaitSleepJoin) != 0);
            t.Interrupt();
            waitForThread();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void InterruptInFinallyBlockTest_SkipOnDesktopFramework()
        {
            // A wait in a finally block can be interrupted. The .NET Framework applies the same rules as thread abort, and
            // does not allow thread interrupt in a finally block. There is nothing special about thread interrupt that requires
            // not allowing it in finally blocks, so this behavior has changed in .NET Core.
            var continueThread = new AutoResetEvent(false);
            Action waitForThread;
            Thread t =
                ThreadTestHelpers.CreateGuardedThread(out waitForThread, () =>
                {
                    try
                    {
                    }
                    finally
                    {
                        Assert.Throws<ThreadInterruptedException>(() => continueThread.CheckedWait());
                    }
                });
            t.IsBackground = true;
            t.Start();
            t.Interrupt();
            waitForThread();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void JoinTest()
        {
            var threadReady = new ManualResetEvent(false);
            var continueThread = new ManualResetEvent(false);
            Action waitForThread;
            var t =
                ThreadTestHelpers.CreateGuardedThread(out waitForThread, () =>
                {
                    threadReady.Set();
                    continueThread.CheckedWait();
                    Thread.Sleep(ExpectedTimeoutMilliseconds);
                });
            t.IsBackground = true;

            Assert.Throws<ArgumentOutOfRangeException>(() => t.Join(-2));
            Assert.Throws<ArgumentOutOfRangeException>(() => t.Join(TimeSpan.FromMilliseconds(-2)));
            Assert.Throws<ArgumentOutOfRangeException>(() => t.Join(TimeSpan.FromMilliseconds((double)int.MaxValue + 1)));

            Assert.Throws<ThreadStateException>(() => t.Join());
            Assert.Throws<ThreadStateException>(() => t.Join(UnexpectedTimeoutMilliseconds));
            Assert.Throws<ThreadStateException>(() => t.Join(TimeSpan.FromMilliseconds(UnexpectedTimeoutMilliseconds)));

            t.Start();
            threadReady.CheckedWait();
            Assert.False(t.Join(ExpectedTimeoutMilliseconds));
            Assert.False(t.Join(TimeSpan.FromMilliseconds(ExpectedTimeoutMilliseconds)));
            continueThread.Set();
            waitForThread();

            Assert.True(t.Join(0));
            Assert.True(t.Join(TimeSpan.Zero));
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowExW(
            int dwExStyle,
            string lpClassName,
            string lpWindowName,
            int dwStyle,
            int x,
            int y,
            int nWidth,
            int nHeight,
            IntPtr hWndParent,
            IntPtr hMenu,
            IntPtr hInstance,
            IntPtr lpParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyWindow(IntPtr hWnd);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeoutW(
            IntPtr hWnd,
            uint Msg,
            UIntPtr wParam,
            IntPtr lParam,
            uint fuFlags,
            uint uTimeout,
            out UIntPtr lpdwResult);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
        private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong) =>
            IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : SetWindowLong32(hWnd, nIndex, dwNewLong);

        [DllImport("user32.dll")]
        private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam);

        private const uint WM_APP = 0x8000;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static IntPtr NestedSleepWndProc(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam)
        {
            if (msg == WM_APP)
            {
                Thread.Sleep(0);
                return (IntPtr)1;
            }

            return DefWindowProcW(hWnd, msg, wParam, lParam);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWindowsNanoServer))]
        [PlatformSpecific(TestPlatforms.Windows)]
        public static void JoinOnStaThreadPumpsMessagesTest()
        {
            const uint WM_NULL = 0x0000;
            const uint SMTO_NORMAL = 0x0000;
            IntPtr hwndMessage = (IntPtr)(-3);

            Exception staException = null;
            var staThread = new Thread(() =>
            {
                try
                {
                    IntPtr hwnd = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, hwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    Assert.NotEqual(IntPtr.Zero, hwnd);
                    try
                    {
                        IntPtr sendResult = IntPtr.Zero;
                        var worker = new Thread(() =>
                        {
                            sendResult = SendMessageTimeoutW(hwnd, WM_NULL, UIntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 5000, out _);
                        })
                        {
                            IsBackground = true
                        };

                        worker.Start();
                        Assert.True(worker.Join(UnexpectedTimeoutMilliseconds));
                        Assert.NotEqual(IntPtr.Zero, sendResult);
                    }
                    finally
                    {
                        DestroyWindow(hwnd);
                    }
                }
                catch (Exception ex)
                {
                    staException = ex;
                }
            })
            {
                IsBackground = true
            };

            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            Assert.True(staThread.Join(UnexpectedTimeoutMilliseconds));
            if (staException is not null)
            {
                ExceptionDispatchInfo.Throw(staException);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsNotWindowsNanoServer))]
        [PlatformSpecific(TestPlatforms.Windows)]
        public static unsafe void JoinOnStaThreadInterruptAfterNestedWaitTest()
        {
            const int GWLP_WNDPROC = -4;
            const uint SMTO_NORMAL = 0x0000;
            IntPtr hwndMessage = (IntPtr)(-3);

            Exception staException = null;
            using var joinInterrupted = new ManualResetEventSlim(false);
            Thread staThread = null;
            staThread = new Thread(() =>
            {
                try
                {
                    IntPtr hwnd = CreateWindowExW(0, "STATIC", null, 0, 0, 0, 0, 0, hwndMessage, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                    Assert.NotEqual(IntPtr.Zero, hwnd);
                    try
                    {
                        delegate* unmanaged[Stdcall]<IntPtr, uint, UIntPtr, IntPtr, IntPtr> wndProc = &NestedSleepWndProc;
                        Assert.NotEqual(IntPtr.Zero, SetWindowLongPtr(hwnd, GWLP_WNDPROC, (IntPtr)wndProc));

                        IntPtr sendResult = IntPtr.Zero;
                        var worker = new Thread(() =>
                        {
                            sendResult = SendMessageTimeoutW(hwnd, WM_APP, UIntPtr.Zero, IntPtr.Zero, SMTO_NORMAL, 5000, out _);
                            staThread.Interrupt();
                            joinInterrupted.Wait(5000);
                        })
                        {
                            IsBackground = true
                        };

                        worker.Start();
                        try
                        {
                            Assert.Throws<ThreadInterruptedException>(() => worker.Join());
                        }
                        finally
                        {
                            joinInterrupted.Set();
                        }

                        Assert.True(worker.Join(UnexpectedTimeoutMilliseconds));
                        Assert.NotEqual(IntPtr.Zero, sendResult);
                        Assert.Equal(0, (int)(Thread.CurrentThread.ThreadState & ThreadState.WaitSleepJoin));
                    }
                    finally
                    {
                        DestroyWindow(hwnd);
                    }
                }
                catch (Exception ex)
                {
                    staException = ex;
                }
            })
            {
                IsBackground = true
            };

            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            Assert.True(staThread.Join(UnexpectedTimeoutMilliseconds));
            if (staException is not null)
            {
                ExceptionDispatchInfo.Throw(staException);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public static void JoinInterruptedTest()
        {
            using var workerRelease = new ManualResetEventSlim(false);
            var worker = new Thread(() => workerRelease.Wait(UnexpectedTimeoutMilliseconds))
            {
                IsBackground = true
            };
            worker.Start();

            try
            {
                // Pending interrupt before entering Join
                Thread.CurrentThread.Interrupt();
                Assert.Throws<ThreadInterruptedException>(() => worker.Join(UnexpectedTimeoutMilliseconds));
                Assert.Equal(0, (int)(Thread.CurrentThread.ThreadState & ThreadState.WaitSleepJoin));

                // Interrupt while blocked in Join
                Thread joiner = ThreadTestHelpers.CreateGuardedThread(out Action waitForJoiner, () =>
                {
                    Assert.Throws<ThreadInterruptedException>(() => worker.Join(UnexpectedTimeoutMilliseconds));
                    Assert.Equal(0, (int)(Thread.CurrentThread.ThreadState & ThreadState.WaitSleepJoin));
                });
                joiner.IsBackground = true;
                joiner.Start();
                ThreadTestHelpers.WaitForCondition(() => (joiner.ThreadState & ThreadState.WaitSleepJoin) != 0);
                joiner.Interrupt();
                waitForJoiner();
            }
            finally
            {
                workerRelease.Set();
                Assert.True(worker.Join(UnexpectedTimeoutMilliseconds));
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        [InlineData(0, false)]
        [InlineData(0, true)]
        [InlineData(10, false)]
        [InlineData(10, true)]
        [InlineData(50, false)]
        [InlineData(50, true)]
        public static void JoinSingleThreadTest(int millisecondsTimeout, bool useTimeSpan)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            bool joined = useTimeSpan
                ? Thread.CurrentThread.Join(TimeSpan.FromMilliseconds(millisecondsTimeout))
                : Thread.CurrentThread.Join(millisecondsTimeout);
            stopwatch.Stop();

            Assert.False(joined);
            // Allow for rounding in the wait subsystem's millisecond timer.
            Assert.InRange(stopwatch.Elapsed.TotalMilliseconds, Math.Max(0, millisecondsTimeout - 1), double.MaxValue);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public static void JoinSingleThreadInvalidTest()
        {
            Thread current = Thread.CurrentThread;
            Assert.Throws<ArgumentOutOfRangeException>(() => current.Join(-2));
            Assert.Throws<ArgumentOutOfRangeException>(() => current.Join(TimeSpan.FromMilliseconds(-2)));
            Assert.Throws<ArgumentOutOfRangeException>(() => current.Join(TimeSpan.FromMilliseconds((double)int.MaxValue + 1)));
            Assert.Throws<PlatformNotSupportedException>(() => current.Join());
            Assert.Throws<PlatformNotSupportedException>(() => current.Join(Timeout.Infinite));
            Assert.Throws<PlatformNotSupportedException>(() => current.Join(Timeout.InfiniteTimeSpan));

            Thread unstarted = new Thread(() => { });
            Assert.Throws<ThreadStateException>(() => unstarted.Join(0));
            Assert.Throws<ThreadStateException>(() => unstarted.Join(10));
            Assert.Throws<ThreadStateException>(() => unstarted.Join(TimeSpan.Zero));
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        [InlineData(0)]
        [InlineData(10)]
        public static void JoinSingleThreadInterruptedTest(int millisecondsTimeout)
        {
            Thread.CurrentThread.Interrupt();
            Assert.Throws<ThreadInterruptedException>(() => Thread.CurrentThread.Join(millisecondsTimeout));
            Assert.False(Thread.CurrentThread.Join(millisecondsTimeout));
        }

        [Fact]
        public static void SleepTest()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Thread.Sleep(-2));
            Assert.Throws<ArgumentOutOfRangeException>(() => Thread.Sleep(TimeSpan.FromMilliseconds(-2)));
            Assert.Throws<ArgumentOutOfRangeException>(() => Thread.Sleep(TimeSpan.FromMilliseconds((double)int.MaxValue + 1)));

            Thread.Sleep(0);

            var stopwatch = Stopwatch.StartNew();
            Thread.Sleep(500);
            stopwatch.Stop();
            Assert.InRange((int)stopwatch.ElapsedMilliseconds, 100, int.MaxValue);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        [InlineData(0, false)]
        [InlineData(0, true)]
        [InlineData(10, false)]
        [InlineData(10, true)]
        [InlineData(50, false)]
        [InlineData(50, true)]
        public static void SleepSingleThreadTest(int millisecondsTimeout, bool useTimeSpan)
        {
            Action sleep = useTimeSpan
                ? () => Thread.Sleep(TimeSpan.FromMilliseconds(millisecondsTimeout))
                : () => Thread.Sleep(millisecondsTimeout);

            Thread.CurrentThread.Interrupt();
            Assert.Throws<ThreadInterruptedException>(sleep);

            Stopwatch stopwatch = Stopwatch.StartNew();
            sleep();
            stopwatch.Stop();

            Assert.InRange(stopwatch.Elapsed.TotalMilliseconds, Math.Max(0, millisecondsTimeout - 1), double.MaxValue);
            Assert.Equal(ThreadState.Running, Thread.CurrentThread.ThreadState & ThreadState.WaitSleepJoin);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsNotMultithreadingSupported))]
        public static void InfiniteSleepWithoutThreadsThrows()
        {
            Assert.Throws<PlatformNotSupportedException>(() => Thread.Sleep(Timeout.Infinite));
            Assert.Throws<PlatformNotSupportedException>(() => Thread.Sleep(Timeout.InfiniteTimeSpan));
            Thread.CurrentThread.Interrupt();
            Assert.Throws<ThreadInterruptedException>(() => Thread.Sleep(Timeout.Infinite));
            Thread.Sleep(0);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public static void StartTest(bool useUnsafeStart)
        {
            void Start(Thread t)
            {
                if (useUnsafeStart)
                {
                    t.UnsafeStart();
                }
                else
                {
                    t.Start();
                }
            }

            void StartParameter(Thread t, object parameter)
            {
                if (useUnsafeStart)
                {
                    t.UnsafeStart(parameter);
                }
                else
                {
                    t.Start(parameter);
                }
            }

            var e = new AutoResetEvent(false);
            Action waitForThread;
            Thread t = null;
            t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, () =>
                {
                    e.CheckedWait();
                    Assert.Same(t, Thread.CurrentThread);
                });
            t.IsBackground = true;
            Assert.Throws<InvalidOperationException>(() => StartParameter(t, null));
            Assert.Throws<InvalidOperationException>(() => StartParameter(t, t));
            Start(t);
            Assert.Throws<ThreadStateException>(() => Start(t));
            e.Set();
            waitForThread();
            Assert.Throws<ThreadStateException>(() => Start(t));

            t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, parameter => e.CheckedWait());
            t.IsBackground = true;
            Start(t);
            Assert.Throws<ThreadStateException>(() => Start(t));
            Assert.Throws<ThreadStateException>(() => StartParameter(t, null));
            Assert.Throws<ThreadStateException>(() => StartParameter(t, t));
            e.Set();
            waitForThread();
            Assert.Throws<ThreadStateException>(() => Start(t));
            Assert.Throws<ThreadStateException>(() => StartParameter(t, null));
            Assert.Throws<ThreadStateException>(() => StartParameter(t, t));

            t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, parameter =>
                {
                    Assert.Null(parameter);
                    Assert.Same(t, Thread.CurrentThread);
                });
            t.IsBackground = true;
            Start(t);
            waitForThread();

            t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, parameter =>
                {
                    Assert.Null(parameter);
                    Assert.Same(t, Thread.CurrentThread);
                });
            t.IsBackground = true;
            StartParameter(t, null);
            waitForThread();

            t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, parameter =>
                {
                    Assert.Same(t, parameter);
                    Assert.Same(t, Thread.CurrentThread);
                });
            t.IsBackground = true;
            StartParameter(t, t);
            waitForThread();

            var al = new AsyncLocal<int>();
            al.Value = 42;
            t = ThreadTestHelpers.CreateGuardedThread(out waitForThread, parameter =>
            {
                if (useUnsafeStart)
                {
                    Assert.Equal(0, al.Value);
                }
                else
                {
                    Assert.Equal(42, al.Value);
                }
            });
            t.IsBackground = true;
            StartParameter(t, t);
            waitForThread();
        }

        [Fact]
        public static void MiscellaneousTest()
        {
            Thread.BeginCriticalRegion();
            Thread.EndCriticalRegion();
            Thread.BeginThreadAffinity();
            Thread.EndThreadAffinity();

#pragma warning disable SYSLIB0003 // obsolete members
            Assert.Throws<InvalidOperationException>(() => Thread.CurrentThread.GetCompressedStack());
            Assert.Throws<InvalidOperationException>(() => Thread.CurrentThread.SetCompressedStack(CompressedStack.Capture()));
#pragma warning restore SYSLIB0003 // obsolete members

            Thread.MemoryBarrier();

            var ad = Thread.GetDomain();
            Assert.NotNull(ad);
            Assert.Equal(AppDomain.CurrentDomain, ad);
            Assert.Equal(ad.Id, Thread.GetDomainID());

            Thread.SpinWait(int.MinValue);
            Thread.SpinWait(-1);
            Thread.SpinWait(0);
            Thread.SpinWait(1);
            Thread.Yield();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Windows)]
        public static void WindowsPrincipalPolicyTest_Windows()
        {
            RemoteExecutor.Invoke(() =>
            {
                AppDomain.CurrentDomain.SetPrincipalPolicy(PrincipalPolicy.WindowsPrincipal);
                Assert.Equal(Environment.UserDomainName + @"\" + Environment.UserName, Thread.CurrentPrincipal.Identity.Name);
            }).Dispose();
        }


        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Windows)]
        public static void WindowsPrincipalPolicyTest_Windows_NewThreads()
        {
            RemoteExecutor.Invoke(() =>
            {
                AppDomain.CurrentDomain.SetPrincipalPolicy(PrincipalPolicy.WindowsPrincipal);

                IPrincipal currentPrincipal = Thread.CurrentPrincipal;

                Assert.NotNull(currentPrincipal);
                Assert.True(currentPrincipal.Identity.IsAuthenticated);

                var first = new Thread(CheckPrincipal);
                first.Start(currentPrincipal);
                first.Join();

                var second = new Thread(CheckPrincipal);
                second.Start(currentPrincipal);
                second.Join();
            }).Dispose();

            static void CheckPrincipal(object principal)
            {
                Assert.True(Thread.CurrentPrincipal.Identity.IsAuthenticated);
                Assert.NotNull(Thread.CurrentPrincipal);
                Assert.Equal((IPrincipal)principal, Thread.CurrentPrincipal);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void NoPrincipalPolicyTest_NewThreads()
        {
            RemoteExecutor.Invoke(() =>
            {
                AppDomain.CurrentDomain.SetPrincipalPolicy(PrincipalPolicy.NoPrincipal);

                Assert.Null(Thread.CurrentPrincipal);

                var first = new Thread(() => Assert.Null(Thread.CurrentPrincipal));
                first.Start();
                first.Join();

                var second = new Thread(() => Assert.Null(Thread.CurrentPrincipal));
                second.Start();
                second.Join();
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Windows)]
        public static void NoPrincipalToWindowsPrincipalPolicyTest_Windows_NewThreads()
        {
            RemoteExecutor.Invoke(() =>
            {
                AppDomain.CurrentDomain.SetPrincipalPolicy(PrincipalPolicy.NoPrincipal);

                Assert.Null(Thread.CurrentPrincipal);

                var first = new Thread(() => Assert.Null(Thread.CurrentPrincipal));
                first.Start();
                first.Join();

                AppDomain.CurrentDomain.SetPrincipalPolicy(PrincipalPolicy.WindowsPrincipal);

                var second = new Thread(CheckPrincipal);
                second.Start(Thread.CurrentPrincipal);
                second.Join();
            }).Dispose();

            static void CheckPrincipal(object principal)
            {
                Assert.True(Thread.CurrentPrincipal.Identity.IsAuthenticated);
                Assert.NotNull(Thread.CurrentPrincipal);
                Assert.Equal((IPrincipal)principal, Thread.CurrentPrincipal);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public static void WindowsPrincipalPolicyTest_Unix()
        {
            RemoteExecutor.Invoke(() =>
            {
                AppDomain.CurrentDomain.SetPrincipalPolicy(PrincipalPolicy.WindowsPrincipal);
                Assert.Throws<PlatformNotSupportedException>(() => Thread.CurrentPrincipal);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void UnauthenticatedPrincipalTest()
        {
            RemoteExecutor.Invoke(() =>
            {
                AppDomain.CurrentDomain.SetPrincipalPolicy(PrincipalPolicy.UnauthenticatedPrincipal);
                Assert.Equal(string.Empty, Thread.CurrentPrincipal.Identity.Name);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public static void DefaultPrincipalPolicyTest()
        {
            RemoteExecutor.Invoke(() =>
            {
                Assert.Null(Thread.CurrentPrincipal);
            }).Dispose();
        }

        [Fact]
        public static void GetCurrentProcessorId()
        {
            Assert.True(Thread.GetCurrentProcessorId() >= 0);
        }
    }
}
