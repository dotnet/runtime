// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using TestLibrary;
using Xunit;

public static class ThreadPriorityAfterGC
{
    private const int THREAD_MODE_BACKGROUND_BEGIN = 0x00010000;
    private const int THREAD_MODE_BACKGROUND_END = 0x00020000;

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll")]
    private static extern int GetThreadPriority(IntPtr thread);

    [DllImport("kernel32.dll")]
    private static extern bool SetThreadPriority(IntPtr thread, int priority);

    [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsWindows))]
    [InlineData(ThreadPriority.Lowest, false)]
    [InlineData(ThreadPriority.BelowNormal, false)]
    [InlineData(ThreadPriority.Lowest, true)]
    [InlineData(ThreadPriority.Normal, true)]
    public static void ThreadThatTriggersGCKeepsItsPriority(ThreadPriority priority, bool backgroundMode)
    {
        Exception exception = null;
        Thread thread = new(() =>
        {
            try
            {
                if (backgroundMode)
                {
                    Assert.True(SetThreadPriority(GetCurrentThread(), THREAD_MODE_BACKGROUND_BEGIN));
                }

                int osPriority = GetThreadPriority(GetCurrentThread());
                ThreadPriority managedPriority = Thread.CurrentThread.Priority;

                void AssertPriorityUnchanged()
                {
                    Assert.Equal(osPriority, GetThreadPriority(GetCurrentThread()));
                    Assert.Equal(managedPriority, Thread.CurrentThread.Priority);
                }

                // Suspends the runtime without a GC
                GC.GetTotalAllocatedBytes(precise: true);
                AssertPriorityUnchanged();

                GC.Collect();
                AssertPriorityUnchanged();

                // Small and large object allocations trigger GCs on different paths
                AllocateUntilCollection(1_000);
                AssertPriorityUnchanged();

                AllocateUntilCollection(100_000);
                AssertPriorityUnchanged();

                if (backgroundMode)
                {
                    // Fails if the thread is no longer in background mode
                    Assert.True(SetThreadPriority(GetCurrentThread(), THREAD_MODE_BACKGROUND_END));
                }
            }
            catch (Exception e)
            {
                exception = e;
            }
        })
        {
            Priority = priority
        };

        thread.Start();
        thread.Join();

        Assert.Null(exception);
    }

    private static void AllocateUntilCollection(int size)
    {
        int count = GC.CollectionCount(0);
        while (GC.CollectionCount(0) == count)
        {
            GC.KeepAlive(new byte[size]);
        }
    }
}
