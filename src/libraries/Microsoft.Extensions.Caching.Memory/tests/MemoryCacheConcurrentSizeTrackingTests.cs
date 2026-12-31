// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Microsoft.Extensions.Caching.Memory
{
    public class MemoryCacheConcurrentSizeTrackingTests
    {
        // Regression test for the size-tracking double-decrement that drives _cacheSize negative and
        // permanently latches a size-limited cache into rejecting all inserts. Many threads
        // concurrently Set (replace), Get, and Remove a small set of string keys with short
        // expirations under a generous SizeLimit. The working set is a tiny fraction of the limit, so
        // no legitimate capacity rejection can occur. After the storm the tracked size must not be
        // negative and the cache must still retain fresh, non-expiring entries.
        //
        // The workers are LongRunning tasks, which the default scheduler backs with dedicated threads
        // rather than the shared ThreadPool. This prevents the storm from starving timing-sensitive
        // post-eviction callbacks in sibling tests. It runs as OuterLoop because it is a long-running
        // stress test, and ConditionalFact skips platforms without real thread support (e.g. browser/wasm).
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [OuterLoop]
        public void ConcurrentSetReplaceAndRemove_DoesNotDriftSizeNegative_NorLatch()
        {
            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = 200L * 1024 * 1024, // far larger than the working set below
                TrackStatistics = true
            });

            const int KeyCount = 16;
            const int ValueSize = 4096;
            const int IterationsPerThread = 200_000;
            const int SampleMask = 1023; // sample CurrentEstimatedSize roughly every 1024 iterations
            byte[] payload = new byte[ValueSize];
            int threadCount = Math.Min(Math.Max(4, Environment.ProcessorCount), 16);

            long observedMinSize = 0;

            Task[] workers = new Task[threadCount];
            for (int t = 0; t < threadCount; t++)
            {
                int seed = t + 1;
                workers[t] = Task.Factory.StartNew(
                    () =>
                    {
                        Random rnd = new(seed);
                        for (int i = 0; i < IterationsPerThread; i++)
                        {
                            string key = "k" + rnd.Next(KeyCount);
                            int roll = rnd.Next(100);
                            if (roll < 65)
                            {
                                using ICacheEntry entry = cache.CreateEntry(key);
                                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMilliseconds(15);
                                entry.Size = ValueSize;
                                entry.Value = payload;
                            }
                            else if (roll < 85)
                            {
                                cache.TryGetValue(key, out _);
                            }
                            else
                            {
                                cache.Remove(key);
                            }

                            if ((i & SampleMask) == 0)
                            {
                                long? size = cache.GetCurrentStatistics()?.CurrentEstimatedSize;
                                if (size.HasValue && size.Value < Interlocked.Read(ref observedMinSize))
                                {
                                    Interlocked.Exchange(ref observedMinSize, size.Value);
                                }
                            }
                        }
                    },
                    CancellationToken.None,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default);
            }

            Task.WaitAll(workers);

            // Drain the working set so the cache is logically empty.
            for (int k = 0; k < KeyCount; k++)
            {
                cache.Remove("k" + k);
            }
            Thread.Sleep(100);

            Assert.True(observedMinSize >= 0, $"CurrentEstimatedSize drifted negative to {observedMinSize}.");

            long drainedSize = cache.GetCurrentStatistics().CurrentEstimatedSize ?? 0;
            Assert.True(drainedSize >= 0, $"CurrentEstimatedSize is negative after drain: {drainedSize}.");

            // The cache must still retain fresh, non-expiring entries (i.e., it is not latched).
            const int Probe = 512;
            int retained = 0;
            for (int i = 0; i < Probe; i++)
            {
                string key = "fresh-" + i;
                using (ICacheEntry entry = cache.CreateEntry(key))
                {
                    entry.Size = ValueSize;
                    entry.Value = payload;
                }

                if (cache.TryGetValue(key, out _))
                {
                    retained++;
                }
            }

            Assert.Equal(Probe, retained);
        }

        // A same-size replacement skips size accounting and relies on the swap: if a concurrent
        // removal wins, the caller must charge the new entry before falling back to TryAdd, or the
        // tracked size silently under-counts. Hammer shared keys with same-size replacements racing
        // removals, then require the tracked size to equal the exact sum of the surviving entries.
        // Removing the pre-add charge makes this test fail with a negative tracked size
        // (-272, -302, -336 across runs), which is the latch this fix exists to prevent.
        // Passes on main by design; it guards the caller accounting added here, not main's
        // refusal bug - that one is ConcurrentSameSizeReplace_AtExactSizeLimit.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [OuterLoop]
        public void ConcurrentSameSizeReplaceAndRemove_TracksSizeExactly()
        {
            const int KeyCount = 32;
            const int IterationsPerThread = 100_000;
            int threadCount = Math.Min(Math.Max(4, Environment.ProcessorCount), 16);

            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = 1024L * 1024, // far above the working set: no capacity eviction
            });

            // Each key always carries the same size, so every replacement is same-size.
            static long SizeFor(int key) => key + 1;
            for (int k = 0; k < KeyCount; k++)
            {
                cache.Set(k, SizeFor(k), new MemoryCacheEntryOptions { Size = SizeFor(k) });
            }

            Task[] workers = new Task[threadCount];
            for (int t = 0; t < threadCount; t++)
            {
                int seed = t + 1;
                workers[t] = Task.Factory.StartNew(
                    () =>
                    {
                        Random rnd = new(seed);
                        for (int i = 0; i < IterationsPerThread; i++)
                        {
                            int key = rnd.Next(KeyCount);
                            if (rnd.Next(100) < 70)
                            {
                                cache.Set(key, SizeFor(key), new MemoryCacheEntryOptions { Size = SizeFor(key) });
                            }
                            else
                            {
                                cache.Remove(key);
                            }
                        }
                    },
                    CancellationToken.None,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default);
            }

            Task.WaitAll(workers);

            long expectedSize = 0;
            for (int k = 0; k < KeyCount; k++)
            {
                if (cache.TryGetValue(k, out long size))
                {
                    Assert.Equal(SizeFor(k), size);
                    expectedSize += size;
                }
            }

            Assert.Equal(expectedSize, cache.Size);
        }

        // A smaller replacement takes the accounting path: the capacity decision subtracts the
        // prior entry's size, but only the new entry's size is committed to the counter, and the
        // prior decrement belongs to whoever actually removes the prior entry. Racing that
        // replacement against a remove of the same key must therefore never double-decrement:
        // after the storm the tracked size equals the exact sum of the surviving entries.
        // The bound on any over-admission from deciding against a prior entry that was
        // concurrently removed follows from the accounting itself: the counter commits
        // sizeRead + entry.Size, and the prior size is decremented exactly once, by the path
        // that actually removes it. That ownership is established by reasoning; this test
        // guards the final tracked size, not the bound. Removing the charge-before-TryAdd
        // makes it fail with a negative tracked size.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [OuterLoop]
        public void ConcurrentSmallerReplaceAndRemove_TracksSizeExactly()
        {
            const int KeyCount = 32;
            const long LargeSize = 16;
            const long SmallSize = 4;
            const int IterationsPerThread = 100_000;
            int threadCount = Math.Min(Math.Max(4, Environment.ProcessorCount), 16);

            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = KeyCount * LargeSize,
            });

            for (int k = 0; k < KeyCount; k++)
            {
                cache.Set(k, LargeSize, new MemoryCacheEntryOptions { Size = LargeSize });
            }

            Task[] workers = new Task[threadCount];
            for (int t = 0; t < threadCount; t++)
            {
                int seed = t + 1;
                workers[t] = Task.Factory.StartNew(
                    () =>
                    {
                        Random rnd = new(seed);
                        for (int i = 0; i < IterationsPerThread; i++)
                        {
                            int key = rnd.Next(KeyCount);
                            int roll = rnd.Next(100);
                            if (roll < 60)
                            {
                                cache.Set(key, SmallSize, new MemoryCacheEntryOptions { Size = SmallSize });
                            }
                            else if (roll < 80)
                            {
                                cache.Set(key, LargeSize, new MemoryCacheEntryOptions { Size = LargeSize });
                            }
                            else
                            {
                                cache.Remove(key);
                            }
                        }
                    },
                    CancellationToken.None,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default);
            }

            Task.WaitAll(workers);

            long expectedSize = 0;
            for (int k = 0; k < KeyCount; k++)
            {
                if (cache.TryGetValue(k, out long size))
                {
                    Assert.True(size == SmallSize || size == LargeSize);
                    expectedSize += size;
                }
            }

            Assert.Equal(expectedSize, cache.Size);
        }

        // The admission check used to give up after a fixed number of CompareExchange attempts and
        // report "over capacity" when it did. With the working set well under the limit, no entry can
        // be legitimately rejected, so every insert must be admitted and the tracked size must match
        // the sum of the entry sizes exactly.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [OuterLoop]
        public void ConcurrentSet_WithRoomUnderLimit_AdmitsEveryEntryAndTracksSizeExactly()
        {
            const int EntriesPerThread = 20_000;
            const int EntrySize = 8;
            int threadCount = Math.Min(Math.Max(4, Environment.ProcessorCount), 16);
            long expectedSize = (long)threadCount * EntriesPerThread * EntrySize;

            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = expectedSize * 2, // twice the working set, so nothing can be rejected
                TrackStatistics = true
            });

            Task[] workers = new Task[threadCount];
            for (int t = 0; t < threadCount; t++)
            {
                int threadId = t;
                workers[t] = Task.Factory.StartNew(
                    () =>
                    {
                        for (int i = 0; i < EntriesPerThread; i++)
                        {
                            using ICacheEntry entry = cache.CreateEntry((threadId * EntriesPerThread) + i);
                            entry.Size = EntrySize;
                            entry.Value = i;
                        }
                    },
                    TaskCreationOptions.LongRunning);
            }

            Task.WaitAll(workers);

            Assert.Equal(threadCount * EntriesPerThread, cache.Count);
            Assert.Equal(expectedSize, cache.GetCurrentStatistics()!.CurrentEstimatedSize);
        }

        // The working set is far below the limit, so nothing may be rejected, and the tracked size has
        // to match the sum of the entry sizes exactly.
        [ConditionalFact]
        public void Admission_AdmitsEveryEntryAndTracksSizeExactly()
        {
            const int EntryCount = 10_000;
            const int EntrySize = 8;

            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = (long)EntryCount * EntrySize * 2,
                TrackStatistics = true
            });

            for (int i = 0; i < EntryCount; i++)
            {
                using ICacheEntry entry = cache.CreateEntry(i);
                entry.Size = EntrySize;
                entry.Value = i;
            }

            Assert.Equal(EntryCount, cache.Count);
            Assert.Equal((long)EntryCount * EntrySize, cache.Size);
            Assert.Equal((long)EntryCount * EntrySize, cache.GetCurrentStatistics()!.CurrentEstimatedSize);
        }

        // The admission can also answer "does not fit". Nothing about that answer may depend on
        // contention: the entry is refused with Capacity, the tracked size is untouched, and an entry
        // that does fit is still admitted.
        [ConditionalFact]
        public void Admission_RefusesEntryThatDoesNotFitAndAdmitsTheNextOne()
        {
            const int SizeLimit = 10;

            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = SizeLimit,
            });

            // The refusal is asserted on the cache state rather than on the post-eviction callback: the
            // callback is dispatched to the thread pool by design, so waiting for it here would make the
            // test depend on thread pool scheduling instead of on the admission decision.
            cache.Set("too-big", "value", new MemoryCacheEntryOptions { Size = SizeLimit + 1 });

            Assert.False(cache.TryGetValue("too-big", out _));
            Assert.Equal(0, cache.Count);
            Assert.Equal(0, cache.Size);

            cache.Set("fits", "value", new MemoryCacheEntryOptions { Size = SizeLimit });

            Assert.True(cache.TryGetValue("fits", out object? admitted));
            Assert.Equal("value", admitted);
            Assert.Equal(SizeLimit, cache.Size);
        }

        // The same key from several threads. A replace that is admitted must leave the cache holding one
        // entry of that size, and no Set may be reported as a capacity eviction while the cache is far
        // below its limit: a lost race is not a full cache.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [OuterLoop]
        public void ConcurrentReplace_KeepsSizeExactAndEvictsNothing()
        {
            const int ThreadCount = 8;
            const int SetsPerThread = 2_000;
            const int EntrySize = 4;

            ConcurrentQueue<EvictionReason> evictionReasons = new();

            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = 1_000_000, // far larger than the working set below
                TrackStatistics = true
            });

            MemoryCacheEntryOptions options = new() { Size = EntrySize };
            options.RegisterPostEvictionCallback((_, _, reason, _) => evictionReasons.Enqueue(reason));

            Task[] workers = new Task[ThreadCount];
            for (int t = 0; t < ThreadCount; t++)
            {
                int threadId = t;
                workers[t] = Task.Factory.StartNew(
                    () =>
                    {
                        for (int i = 0; i < SetsPerThread; i++)
                        {
                            cache.Set("key", (threadId, i), options);
                        }
                    },
                    TaskCreationOptions.LongRunning);
            }

            Task.WaitAll(workers);

            // The callbacks run on the thread pool, so they are not joined by waiting for the workers.
            WaitForEvictionCallbacksToSettle(evictionReasons);
            Assert.Equal(1, cache.Count);
            Assert.True(cache.TryGetValue("key", out object? retained));
            Assert.IsType<(int, int)>(retained);
            Assert.Equal(EntrySize, cache.Size);
            Assert.DoesNotContain(EvictionReason.Capacity, evictionReasons);
        }

        // The same shape across many keys. Which interleaving an individual Set meets depends on
        // timing; the invariants do not: every entry is counted once, and nothing is evicted for
        // capacity while the cache is far below its limit.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [OuterLoop]
        public void ConcurrentSetReplace_KeepsSizeExactAndEvictsNothing()
        {
            const int KeyCount = 32;
            const int SetsPerThread = 2_000;
            const int EntrySize = 4;

            ConcurrentQueue<EvictionReason> evictionReasons = new();

            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = 1_000_000, // far larger than the working set below
                TrackStatistics = true
            });

            MemoryCacheEntryOptions options = new() { Size = EntrySize };
            options.RegisterPostEvictionCallback((_, _, reason, _) => evictionReasons.Enqueue(reason));

            Task[] workers = new Task[Math.Min(Math.Max(4, Environment.ProcessorCount), 16)];
            for (int t = 0; t < workers.Length; t++)
            {
                int threadId = t;
                workers[t] = Task.Factory.StartNew(
                    () =>
                    {
                        for (int i = 0; i < SetsPerThread; i++)
                        {
                            cache.Set("key" + ((threadId + i) % KeyCount), i, options);
                        }
                    },
                    TaskCreationOptions.LongRunning);
            }

            Task.WaitAll(workers);

            WaitForEvictionCallbacksToSettle(evictionReasons);
            Assert.Equal(KeyCount, cache.Count);
            Assert.Equal((long)KeyCount * EntrySize, cache.Size);
            Assert.DoesNotContain(EvictionReason.Capacity, evictionReasons);
        }

        // An admission must not answer "does not fit" because another write committed first. Every
        // insert here fits on its own and the limit is far above the working set, so a Capacity answer
        // can only come from a decision that was not made against a current total.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [OuterLoop]
        public void Admission_WithConcurrentRemovals_NeverRefusesAnEntryThatFits()
        {
            const int KeyCount = 512;
            const int EntrySize = 4;
            const int SetsPerThread = 5_000;

            ConcurrentQueue<EvictionReason> evictionReasons = new();
            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = (long)KeyCount * EntrySize * 64, // room for every key many times over
                TrackStatistics = true
            });

            MemoryCacheEntryOptions options = new() { Size = EntrySize };
            options.RegisterPostEvictionCallback((_, _, reason, _) => evictionReasons.Enqueue(reason));

            using CancellationTokenSource stop = new();
            Task remover = Task.Factory.StartNew(
                () =>
                {
                    int key = 0;
                    while (!stop.IsCancellationRequested)
                    {
                        cache.Remove(key++ % KeyCount);
                    }
                },
                TaskCreationOptions.LongRunning);

            Task[] workers = new Task[Math.Min(Math.Max(4, Environment.ProcessorCount), 16)];
            for (int t = 0; t < workers.Length; t++)
            {
                int threadId = t;
                workers[t] = Task.Factory.StartNew(
                    () =>
                    {
                        for (int i = 0; i < SetsPerThread; i++)
                        {
                            cache.Set((threadId * 7) + (i % KeyCount), i, options);
                        }
                    },
                    TaskCreationOptions.LongRunning);
            }

            Task.WaitAll(workers);
            stop.Cancel();
            remover.Wait();

            WaitForEvictionCallbacksToSettle(evictionReasons);
            Assert.DoesNotContain(EvictionReason.Capacity, evictionReasons);
        }

        // A replacement is decided against the total with the entry it replaces accounted for, so a
        // replacement that fits at the limit is admitted, and the tracked size ends up as the new
        // entry's size alone.
        [Fact]
        public void Admission_ReplacementThatFitsAtTheLimitIsAdmitted()
        {
            const int SizeLimit = 10;

            using MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = SizeLimit });

            cache.Set("key", "first", new MemoryCacheEntryOptions { Size = 6 });
            cache.Set("key", "second", new MemoryCacheEntryOptions { Size = 5 });

            Assert.True(cache.TryGetValue("key", out object? value));
            Assert.Equal("second", value);
            Assert.Equal(5, cache.Size);
            Assert.Equal(1, cache.Count);
        }

        // Entries that together exactly fill the limit must all be admitted.
        [Fact]
        public void Admission_AdmitsEntriesThatExactlyFillTheLimit()
        {
            const int EntryCount = 64;
            const int EntrySize = 3;
            const long SizeLimit = (long)EntryCount * EntrySize;

            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = SizeLimit,
                TrackStatistics = true
            });

            for (int i = 0; i < EntryCount; i++)
            {
                cache.Set(i, i, new MemoryCacheEntryOptions { Size = EntrySize });
                Assert.True(cache.TryGetValue(i, out _), $"entry {i} was refused while the total was still under the limit");
            }

            Assert.Equal(EntryCount, cache.Count);
            Assert.Equal(SizeLimit, cache.Size);
            Assert.Equal(SizeLimit, cache.GetCurrentStatistics()!.CurrentEstimatedSize);
        }

        // While another writer's size is counted in the total but not yet committed, an entry that
        // does not fit alongside it is refused; once that size is given back, the same Set is admitted.
        // The tracked size is sampled throughout, so a transient negative value cannot hide behind a
        // correct final total.
        [ConditionalFact]
        public void Admission_WithAnInFlightReservation_RefusesUntilTheReservationIsReleased()
        {
            const int SizeLimit = 10;
            const int EntrySize = 7;
            const int Reservation = 4;

            using MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = SizeLimit });

            SizeWatcher watcher = new(cache);
            long minimum;
            try
            {
                // A size counted in the total but not yet committed to the dictionary.
                AddToTrackedSize(cache, Reservation);
                Assert.Equal(Reservation, cache.Size);

                cache.Set("key", "value", new MemoryCacheEntryOptions { Size = EntrySize });

                Assert.False(cache.TryGetValue("key", out _));
                Assert.Equal(Reservation, cache.Size);

                // The other writer finished and gave its size back, so the same Set fits.
                AddToTrackedSize(cache, -Reservation);

                cache.Set("key", "value", new MemoryCacheEntryOptions { Size = EntrySize });

                Assert.True(cache.TryGetValue("key", out object? admitted));
                Assert.Equal("value", admitted);
                Assert.Equal(EntrySize, cache.Size);
            }
            finally
            {
                watcher.Stop();
                minimum = watcher.Minimum;
            }

            Assert.True(minimum >= 0, $"the tracked size reached {minimum}");
        }

        // Samples the tracked size for as long as the test runs, so a transient negative value fails
        // even when the final total is correct. Sampling can miss a dip between two reads. On platforms
        // without threads it samples on the test's own thread instead, at the start and the end.
        private sealed class SizeWatcher
        {
            private readonly MemoryCache _cache;
            private readonly Thread? _thread;
            private volatile bool _stop;
            private long _minimum = long.MaxValue;

            public SizeWatcher(MemoryCache cache)
            {
                _cache = cache;

                if (PlatformDetection.IsMultithreadingSupported)
                {
                    _thread = new Thread(Loop) { IsBackground = true };
                    _thread.Start();
                }
                else
                {
                    Sample();
                }
            }

            public long Minimum => Interlocked.Read(ref _minimum);

            public void Stop()
            {
                _stop = true;
                _thread?.Join();
                Sample();
            }

            private void Loop()
            {
                while (!_stop)
                {
                    Sample();
                }
            }

            private void Sample()
            {
                long size = _cache.Size;
                if (size < Interlocked.Read(ref _minimum))
                {
                    Interlocked.Exchange(ref _minimum, size);
                }
            }
        }

        // Adjusts the tracked size directly, to simulate a size that is counted but not yet committed.
        private static void AddToTrackedSize(MemoryCache cache, long delta)
        {
            object coherentState = typeof(MemoryCache)
                .GetField("_coherentState", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(cache)!;

            // The size lives in a padded struct; reach it through that field.
            FieldInfo padded = coherentState.GetType()
                .GetField("_cacheSizePadded", BindingFlags.Instance | BindingFlags.NonPublic)!;

            object box = padded.GetValue(coherentState)!;
            FieldInfo value = box.GetType().GetField("Value", BindingFlags.Instance | BindingFlags.Public)!;
            value.SetValue(box, (long)value.GetValue(box)! + delta);
            padded.SetValue(coherentState, box);
        }

        // A same-size replacement at the exact size limit must never be refused for capacity: the
        // cache stays exactly at the limit, so any Capacity eviction is a false refusal caused by
        // reading the transient overcount while concurrent replacements have committed their new
        // size but not yet decremented the size of the entries they replaced.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        [OuterLoop]
        public void ConcurrentSameSizeReplace_AtExactSizeLimit_EvictsNothingForCapacity()
        {
            const int EntryCount = 512;
            const int SetsPerWorker = 5_000;

            var evictionReasons = new ConcurrentQueue<EvictionReason>();
            using MemoryCache cache = new(new MemoryCacheOptions
            {
                SizeLimit = EntryCount,
                TrackStatistics = true,
                CompactionPercentage = 0
            });
            MemoryCacheEntryOptions options = new MemoryCacheEntryOptions { Size = 1 }
                .RegisterPostEvictionCallback((_, _, reason, _) => evictionReasons.Enqueue(reason));

            for (int i = 0; i < EntryCount; i++)
            {
                cache.Set(i, i, options);
            }

            int threadCount = Math.Min(Math.Max(4, Environment.ProcessorCount), 16);
            Task[] workers = new Task[threadCount];
            for (int t = 0; t < threadCount; t++)
            {
                int offset = t;
                workers[t] = Task.Factory.StartNew(
                    () =>
                    {
                        for (int i = 0; i < SetsPerWorker; i++)
                        {
                            int key = (offset + i) % EntryCount;
                            cache.Set(key, i, options);
                        }
                    },
                    CancellationToken.None,
                    TaskCreationOptions.LongRunning,
                    TaskScheduler.Default);
            }

            Task.WaitAll(workers);
            WaitForEvictionCallbacksToSettle(evictionReasons);

            Assert.Equal(EntryCount, cache.Count);
            Assert.Equal((long)EntryCount, cache.Size);
            Assert.DoesNotContain(EvictionReason.Capacity, evictionReasons);
        }

        // Eviction callbacks run on the thread pool, so wait for the recorded reasons to settle
        // before asserting on them.
        private static void WaitForEvictionCallbacksToSettle(ConcurrentQueue<EvictionReason> reasons)
        {
            int seen = -1;
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                int count = reasons.Count;
                if (count == seen)
                {
                    return;
                }

                seen = count;
                Thread.Sleep(50);
            }
        }
    }
}
