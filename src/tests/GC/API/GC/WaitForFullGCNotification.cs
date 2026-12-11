// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using TestLibrary;
using Xunit;

public static class WaitForFullGCNotification
{
    private const int WaitTimeoutMilliseconds = 500;
    private const int ThreadTimeoutMilliseconds = 30_000;

    [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
    [InlineData(true)]
    [InlineData(false)]
    public static void StackRootSurvivesFullCollection(bool waitForApproach)
    {
        int generation = GC.MaxGeneration;
        bool finished = false;

        Thread collector = new(() =>
        {
            // Keep scanning the waiting thread's stack throughout the notification wait.
            while (!Volatile.Read(ref finished))
            {
                GC.Collect(generation, GCCollectionMode.Forced, blocking: true, compacting: true);
                Thread.Sleep(10);
            }
        })
        {
            IsBackground = true
        };

        int countBeforeStart = GC.CollectionCount(generation);
        collector.Start();
        try
        {
            Assert.True(SpinWait.SpinUntil(() => GC.CollectionCount(generation) != countBeforeStart, ThreadTimeoutMilliseconds),
                "No full collection occurred after the collector started.");

            WeakReference tracker = new(null);
            object root = AllocateTrackedRoot(tracker);
            GC.RegisterForFullGCNotification(1, 1);

            int countBeforeWait = GC.CollectionCount(generation);
            GCNotificationStatus status = waitForApproach
                ? GC.WaitForFullGCApproach(WaitTimeoutMilliseconds)
                : GC.WaitForFullGCComplete(WaitTimeoutMilliseconds);
            int countAfterWait = GC.CollectionCount(generation);

            Assert.Equal(GCNotificationStatus.Timeout, status);
            Assert.NotEqual(countBeforeWait, countAfterWait);
            Assert.True(tracker.IsAlive);
            GC.KeepAlive(root);
        }
        finally
        {
            Volatile.Write(ref finished, true);
            GC.CancelFullGCNotification();
            Assert.True(collector.Join(ThreadTimeoutMilliseconds), "The collector did not stop.");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object AllocateTrackedRoot(WeakReference tracker)
    {
        // Exercise the slow allocation path before waiting for a notification.
        object root = new byte[100_000];
        tracker.Target = root;
        return root;
    }
}
