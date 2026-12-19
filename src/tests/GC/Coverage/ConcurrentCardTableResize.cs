// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.Tracing;
using System.Linq;
using System.Threading;
using TestLibrary;
using Xunit;

public class ConcurrentCardTableResize
{
    [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
    public static void CollectAfterMutatorResizesCardTable()
    {
        using var listener = new ResizeListener();
        EventSource runtime = EventSource.GetSources().Single(source => source.Name == "Microsoft-Windows-DotNETRuntime");
        listener.EnableEvents(runtime, EventLevel.Informational, (EventKeywords)1);

        const int AllocationSize = 2 * 1024 * 1024;
        var live = new byte[32][];
        int allocated = 0;
        var worker = new Thread(() =>
        {
            while (allocated < live.Length && !listener.SawResize)
            {
                byte[] buffer = new byte[AllocationSize];
                buffer[0] = (byte)(allocated + 1);
                live[allocated++] = buffer;
            }
        }) { IsBackground = true };

        worker.Start();
        Assert.True(worker.Join(TimeSpan.FromSeconds(30)), "The allocating worker did not stop.");
        Assert.True(SpinWait.SpinUntil(() => listener.SawResize, TimeSpan.FromSeconds(15)),
            $"No card-table resize was observed after {allocated} large allocations.");
        Console.WriteLine($"Observed card-table resize with {allocated} live large allocations.");

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        for (int i = 0; i < allocated; i++)
            Assert.Equal((byte)(i + 1), live[i][0]);
    }

    private sealed class ResizeListener : EventListener
    {
        private int _sawResize;

        public bool SawResize => Volatile.Read(ref _sawResize) != 0;

        protected override void OnEventWritten(EventWrittenEventArgs eventData)
        {
            // The GC-prep suspension on Browser in this workload is the mutator publishing a new card table.
            const int GCSuspendEEBegin = 9;
            const uint SuspendForGCPrep = 6;
            if (eventData.EventId == GCSuspendEEBegin && eventData.Payload?[0] is SuspendForGCPrep)
                Volatile.Write(ref _sawResize, 1);
        }
    }
}
