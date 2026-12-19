// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// GC.GetTotalMemory(false) must never return a negative value.
//
// The value bottoms out in ApproxTotalBytesInUse, which for gen0 computes gen0_size - gen0_frag
// as an unsigned quantity. gen0 fragmentation (free-list + free-object space) is a per-generation
// total that spans every gen0 region, so gen0_size must span every gen0 region as well. When gen0
// retains a region past the ephemeral one (for example a region held in place by a pinned object),
// its span has to be included; otherwise fragmentation exceeds the counted span, the subtraction
// underflows, and the managed API surfaces the wrapped value as a negative long.
//
// This test drives concurrent allocation with a large, continuously-refreshed set of pinned
// objects (to force such retained gen0 regions) while repeatedly probing GetTotalMemory on another
// thread. Without the accounting fix it returns a negative value in well under a second; with the
// fix the value stays non-negative.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using TestLibrary;
using Xunit;

public class GetTotalMemoryConcurrent
{
    private static volatile bool s_stop;

    [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
    public static void TestEntryPoint()
    {
        // A couple of seconds is far more than enough: the unfixed runtime fails almost immediately
        // (typically within the first ~100K probes, well under a second). Even a single allocating
        // thread is sufficient to build the region layout that triggers the miscount, so this does
        // not depend on the number of processors.
        const int DurationSeconds = 2;
        int workers = Math.Max(2, Math.Min(8, Environment.ProcessorCount));

        // Reset in case this ever runs more than once in the same process: the worker threads exit
        // as soon as s_stop is set, so a stale 'true' would leave the heap idle and mask the bug.
        s_stop = false;

        var threads = new Thread[workers];
        for (int i = 0; i < workers; i++)
        {
            threads[i] = new Thread(PinChurn) { IsBackground = true };
            threads[i].Start();
        }

        long probes = 0;
        long minObserved = long.MaxValue;
        long negative = 0;
        bool allStopped = true;
        var sw = Stopwatch.StartNew();
        try
        {
            while (sw.Elapsed.TotalSeconds < DurationSeconds)
            {
                long total = GC.GetTotalMemory(false);
                probes++;
                if (total < minObserved)
                {
                    minObserved = total;
                }

                if (total < 0)
                {
                    negative = total;
                    break;
                }
            }
        }
        finally
        {
            s_stop = true;
            foreach (Thread t in threads)
            {
                if (!t.Join(TimeSpan.FromSeconds(5)))
                {
                    allStopped = false;
                }
            }
        }

        Console.WriteLine($"probes={probes}, min observed={minObserved}, negative={negative}");
        Assert.True(negative >= 0, $"GC.GetTotalMemory(false) returned a negative value: {negative}");
        Assert.True(allStopped, "A worker thread did not stop within the join timeout.");
    }

    [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
    public static void CollectWhileThreadsAreRunning()
    {
        int stop = 0;
        using var started = new CountdownEvent(2);
        var threadIds = new int[2];
        var observedRoots = new int[2];

        Thread StartWorker(int index)
        {
            var thread = new Thread(() =>
            {
                int id = Environment.CurrentManagedThreadId;
                var root = new[] { id };
                threadIds[index] = id;

                bool firstIteration = true;
                while (Volatile.Read(ref stop) == 0)
                {
                    if (index == 0)
                    {
                        GC.KeepAlive(new byte[1024]);
                    }

                    if (firstIteration)
                    {
                        firstIteration = false;
                        started.Signal();
                    }
                }

                observedRoots[index] = root[0];
            }) { IsBackground = true };
            thread.Start();
            return thread;
        }

        Thread allocating = StartWorker(0);
        Thread polling = StartWorker(1);
        bool allocatingStopped;
        bool pollingStopped;
        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(15)), "The workers did not start.");
            for (int i = 0; i < 20; i++)
            {
                GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            }
        }
        finally
        {
            Volatile.Write(ref stop, 1);
            allocatingStopped = allocating.Join(TimeSpan.FromSeconds(15));
            pollingStopped = polling.Join(TimeSpan.FromSeconds(15));
        }

        Assert.True(allocatingStopped && pollingStopped, "A worker did not stop.");
        Assert.NotEqual(threadIds[0], threadIds[1]);
        Assert.Equal(threadIds[0], observedRoots[0]);
        Assert.Equal(threadIds[1], observedRoots[1]);
    }

    [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
    [InlineData(false)]
    [InlineData(true)]
    public static void CollectGen0AfterWorkerWrites(bool bulkCopy)
    {
        const int WorkerCount = 2;
        const int ReferenceCount = 32;
        var destinations = new object[WorkerCount][];
        var witnesses = new WeakReference<object>[WorkerCount][];
        var workers = new Thread[WorkerCount];

        for (int i = 0; i < WorkerCount; i++)
        {
            // LOH destinations are old even if the interpreter pins them as stack roots.
            object[] destination = destinations[i] = new object[32 * 1024];
            var weakReferences = witnesses[i] = new WeakReference<object>[ReferenceCount];
            Assert.Equal(GC.MaxGeneration, GC.GetGeneration(destination));
            workers[i] = new Thread(() => WriteReferences(destination, weakReferences, bulkCopy)) { IsBackground = true };
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true);
        int gen0Collections = GC.CollectionCount(0);
        int gen1Collections = GC.CollectionCount(1);

        foreach (Thread worker in workers)
            worker.Start();
        foreach (Thread worker in workers)
            Assert.True(worker.Join(TimeSpan.FromSeconds(15)), "A write-barrier worker did not stop.");

        // The writers (and the bulk-copy sources) are gone. Only the old arrays root the referents.
        Assert.Equal(gen0Collections, GC.CollectionCount(0));
        GC.Collect(0, GCCollectionMode.Forced, blocking: true);
        Assert.Equal(gen0Collections + 1, GC.CollectionCount(0));
        Assert.Equal(gen1Collections, GC.CollectionCount(1));

        for (int i = 0; i < WorkerCount; i++)
        {
            for (int j = 0; j < ReferenceCount; j++)
            {
                Assert.True(witnesses[i][j].TryGetTarget(out object expected), $"Worker {i}, reference {j} was collected.");
                Assert.Same(expected, destinations[i][j]);
            }
        }
    }

    private static void WriteReferences(object[] destination, WeakReference<object>[] witnesses, bool bulkCopy)
    {
        object[] target = bulkCopy ? new object[witnesses.Length] : destination;
        for (int i = 0; i < witnesses.Length; i++)
        {
            object value = new object();
            witnesses[i] = new WeakReference<object>(value);
            target[i] = value;
        }

        if (bulkCopy)
            Array.Copy(target, destination, target.Length);
    }

    // Keeps a large ring of pinned tiny objects alive, refreshing the oldest one each iteration, and
    // floods gen0 with throwaway garbage in between. The pins prevent their gen0 regions from being
    // compacted, so those regions are swept and retained with large free lists while the live set
    // stays small - exactly the shape that makes gen0 fragmentation exceed the counted gen0 span.
    private static void PinChurn()
    {
        var rng = new Random(Environment.CurrentManagedThreadId);
        const int RingSize = 4096;
        var ring = new GCHandle[RingSize];
        int slot = 0;
        long sink = 0;

        try
        {
            while (!s_stop)
            {
                if (ring[slot].IsAllocated)
                {
                    ring[slot].Free();
                }
                ring[slot] = GCHandle.Alloc(new byte[24], GCHandleType.Pinned);
                slot = (slot + 1) % RingSize;

                for (int j = 0; j < 96; j++)
                {
                    byte[] junk = new byte[rng.Next(8, 256)];
                    sink += junk.Length;
                }
            }
        }
        finally
        {
            for (int i = 0; i < RingSize; i++)
            {
                if (ring[i].IsAllocated)
                {
                    ring[i].Free();
                }
            }
        }

        if (sink == long.MaxValue)
        {
            Console.WriteLine(sink);
        }
    }
}
