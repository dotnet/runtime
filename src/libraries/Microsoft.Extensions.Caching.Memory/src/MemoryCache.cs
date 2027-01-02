// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Metrics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.Caching.Memory
{
    /// <summary>
    /// Implements <see cref="IMemoryCache"/> using a dictionary to
    /// store its entries.
    /// </summary>
    public class MemoryCache : IMemoryCache
    {
        internal readonly ILogger _logger;

        private readonly MemoryCacheOptions _options;

        private readonly List<Stats>? _allStats;
        private long _accumulatedHits;
        private long _accumulatedMisses;
        private long _accumulatedEvictions;
        private readonly ThreadLocal<StatsHandler>? _stats;
        private CoherentState _coherentState;
        private bool _disposed;
        private DateTime _lastExpirationScan;

        /// <summary>
        /// Creates a new <see cref="MemoryCache"/> instance.
        /// </summary>
        /// <param name="optionsAccessor">The options of the cache.</param>
        public MemoryCache(IOptions<MemoryCacheOptions> optionsAccessor)
            : this(optionsAccessor, NullLoggerFactory.Instance) { }

        /// <summary>
        /// Creates a new <see cref="MemoryCache"/> instance.
        /// </summary>
        /// <param name="optionsAccessor">The options of the cache.</param>
        /// <param name="loggerFactory">The factory used to create loggers.</param>
        public MemoryCache(IOptions<MemoryCacheOptions> optionsAccessor, ILoggerFactory? loggerFactory)
            : this(optionsAccessor, loggerFactory, meterFactory: null) { }

        /// <summary>
        /// Creates a new <see cref="MemoryCache"/> instance.
        /// </summary>
        /// <param name="optionsAccessor">The options of the cache.</param>
        /// <param name="loggerFactory">The factory used to create loggers.</param>
        /// <param name="meterFactory">The factory used to create meters for metrics collection.</param>
        public MemoryCache(IOptions<MemoryCacheOptions> optionsAccessor, ILoggerFactory? loggerFactory, IMeterFactory? meterFactory)
        {
            ArgumentNullException.ThrowIfNull(optionsAccessor);

            _options = optionsAccessor.Value;
            _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<MemoryCache>();

            _coherentState = new CoherentState();

            if (_options.TrackStatistics)
            {
                _allStats = new List<Stats>();
                _stats = new ThreadLocal<StatsHandler>(() => new StatsHandler(this));

                Meter meter = meterFactory?.Create(new MeterOptions("Microsoft.Extensions.Caching.Memory.MemoryCache")
                {
                    Tags = [new("dotnet.cache.name", _options.Name)]
                }) ?? SharedMeter.Instance;
                InitializeMetrics(meter);
            }

            _lastExpirationScan = UtcNow;
            TrackLinkedCacheEntries = _options.TrackLinkedCacheEntries; // we store the setting now so it's consistent for entire MemoryCache lifetime
        }

        private DateTime UtcNow => _options.Clock?.UtcNow.UtcDateTime ?? DateTime.UtcNow;

        /// <summary>
        /// Cleans up the background collection events.
        /// </summary>
        ~MemoryCache() => Dispose(false);

        /// <summary>
        /// Gets the count of the current entries for diagnostic purposes.
        /// </summary>
        public int Count => _coherentState.Count;

        /// <summary>
        /// Gets an enumerable of the all the keys in the <see cref="MemoryCache"/>.
        /// </summary>
        public IEnumerable<object> Keys
            => _coherentState.GetAllKeys();

        /// <summary>
        /// Internal accessor for Size for testing only.
        ///
        /// Note that this is only eventually consistent with the contents of the collection.
        /// See comment on <see cref="CoherentState"/>.
        /// </summary>
        internal long Size => _coherentState.Size;

        internal bool TrackLinkedCacheEntries { get; }

        /// <inheritdoc />
        public ICacheEntry CreateEntry(object key)
        {
            CheckDisposed();
            ArgumentNullException.ThrowIfNull(key);

            return new CacheEntry(key, this);
        }

        internal void SetEntry(CacheEntry entry)
        {
            // Size accounting adds entry.Size here and subtracts it again on removal, so the entry must
            // already be frozen against further size changes by the time it gets here. CacheEntry.Dispose
            // sets _isDisposed before calling in, which is what makes those two reads agree.
            Debug.Assert(entry.IsDisposed, "Entry must be disposed before it is committed to the cache.");

            if (_disposed)
            {
                // No-op instead of throwing since this is called during CacheEntry.Dispose
                return;
            }

            if (_options.HasSizeLimit && entry.Size < 0)
            {
                throw new InvalidOperationException(SR.Format(SR.CacheEntryHasEmptySize, nameof(entry.Size), nameof(_options.SizeLimit)));
            }

            DateTime utcNow = UtcNow;

            // Applying the option's absolute expiration only if it's not already smaller.
            // This can be the case if a dependent cache entry has a smaller value, and
            // it was set by cascading it to its parent.
            if (entry.AbsoluteExpirationRelativeToNow.Ticks > 0)
            {
                long absoluteExpiration = (utcNow + entry.AbsoluteExpirationRelativeToNow).Ticks;
                if ((ulong)absoluteExpiration < (ulong)entry.AbsoluteExpirationTicks)
                {
                    entry.AbsoluteExpirationTicks = absoluteExpiration;
                }
            }

            // Initialize the last access timestamp at the time the entry is added
            entry.LastAccessed = utcNow;

            CoherentState coherentState = _coherentState; // Clear() can update the reference in the meantime
            if (coherentState.TryGetValue(entry.Key, out CacheEntry? priorEntry))
            {
                priorEntry.SetExpired(EvictionReason.Replaced);
            }

            if (entry.CheckExpired(utcNow))
            {
                entry.InvokeEvictionCallbacks();
                if (priorEntry != null)
                {
                    coherentState.RemoveEntry(priorEntry, _options);
                }
            }
            else if (!UpdateCacheSizeExceedsCapacity(entry, priorEntry, coherentState, out bool entrySizeCommitted))
            {
                bool entryAdded;
                if (priorEntry == null)
                {
                    // Try to add the new entry if no previous entries exist.
                    entryAdded = coherentState.TryAdd(entry.Key, entry);
                }
                else
                {
                    // Try to update with the new entry if a previous entries exist.
                    entryAdded = coherentState.TryUpdate(entry.Key, entry, priorEntry);

                    if (entryAdded)
                    {
                        if (_options.HasSizeLimit && entrySizeCommitted)
                        {
                            // The prior entry was atomically replaced by this entry via TryUpdate, so
                            // no other path can also remove (and decrement) it. Decrement its size here
                            // exactly once, tied to the swap we performed. Doing this speculatively
                            // inside UpdateCacheSizeExceedsCapacity (before the swap) races with a
                            // concurrent RemoveEntry of the prior entry and double-counts the decrement,
                            // drifting CacheSize negative and permanently blocking all future inserts.
                            Interlocked.Add(ref coherentState.CacheSize, -priorEntry.Size);
                        }
                    }
                    else
                    {
                        // The update will fail if the previous entry was removed after retrieval.
                        // Adding the new entry will succeed only if no entry has been added since.
                        // This guarantees removing an old entry does not prevent adding a new entry.
                        // The prior entry's size is decremented by whichever path removed it, not here.
                        if (_options.HasSizeLimit && !entrySizeCommitted)
                        {
                            // Same-size replacement that UpdateCacheSizeExceedsCapacity admitted
                            // without committing entry.Size, on the assumption the swap above
                            // would make it net-zero. The swap lost, so this entry is not yet
                            // accounted: commit its size before TryAdd so the tracked total
                            // only ever overcounts transiently. If TryAdd fails, the rollback
                            // below removes exactly this increment.
                            Interlocked.Add(ref coherentState.CacheSize, entry.Size);
                            entrySizeCommitted = true;
                        }
                        entryAdded = coherentState.TryAdd(entry.Key, entry);
                    }
                }

                if (entryAdded)
                {
                    entry.AttachTokens();
                }
                else
                {
                    if (_options.HasSizeLimit && entrySizeCommitted)
                    {
                        // Entry could not be added, roll back the size increment for this entry only.
                        Interlocked.Add(ref coherentState.CacheSize, -entry.Size);
                    }
                    entry.SetExpired(EvictionReason.Replaced);
                    entry.InvokeEvictionCallbacks();
                }

                priorEntry?.InvokeEvictionCallbacks();
            }
            else
            {
                entry.SetExpired(EvictionReason.Capacity);
                TriggerOvercapacityCompaction();
                entry.InvokeEvictionCallbacks();
                if (priorEntry != null)
                {
                    coherentState.RemoveEntry(priorEntry, _options);
                }
            }

            StartScanForExpiredItemsIfNeeded(utcNow);
        }

        /// <inheritdoc />
        public bool TryGetValue(object key, out object? result)
        {
            ArgumentNullException.ThrowIfNull(key);

            CheckDisposed();
            CoherentState coherentState = _coherentState; // Clear() can update the reference in the meantime
            coherentState.TryGetValue(key, out CacheEntry? entry); // note we rely on documented "default when fails" contract re the out
            return PostProcessTryGetValue(coherentState, entry, out result);
        }

#if NET
        /// <summary>
        /// Gets the item associated with this key if present.
        /// </summary>
        /// <param name="key">A character span corresponding to a <see cref="string"/> identifying the requested entry.</param>
        /// <param name="value">The located value or null.</param>
        /// <returns>True if the key was found.</returns>
        /// <remarks>This method allows values with <see cref="string"/> keys to be queried by content without allocating a new <see cref="string"/> instance.</remarks>
        [OverloadResolutionPriority(1)]
        public bool TryGetValue(ReadOnlySpan<char> key, out object? value)
        {
            CheckDisposed();
            CoherentState coherentState = _coherentState; // Clear() can update the reference in the meantime
            coherentState.TryGetValue(key, out CacheEntry? entry); // note we rely on documented "default when fails" contract re the out
            return PostProcessTryGetValue(coherentState, entry, out value);
        }

        /// <summary>
        /// Gets the item associated with this key if present.
        /// </summary>
        /// <param name="key">A character span corresponding to a <see cref="string"/> identifying the requested entry.</param>
        /// <param name="value">The located value or null.</param>
        /// <returns>True if the key was found.</returns>
        /// <remarks>This method allows values with <see cref="string"/> keys to be queried by content without allocating a new <see cref="string"/> instance.</remarks>
        [OverloadResolutionPriority(1)]
        public bool TryGetValue<TItem>(ReadOnlySpan<char> key, out TItem? value)
        {
            // this implementation intentionally based on (and consistent with) CacheExtensions.TryGetValue<TItem>
            if (TryGetValue(key, out object? untyped))
            {
                if (untyped == null)
                {
                    value = default;
                    return true;
                }

                if (untyped is TItem item)
                {
                    value = item;
                    return true;
                }
            }

            value = default;
            return false;

        }
#endif

        private bool PostProcessTryGetValue(CoherentState coherentState, CacheEntry? entry, out object? result)
        {
            // shared "get value" logic
            DateTime utcNow = UtcNow;
            if (entry is not null)
            {
                // Check if expired due to expiration tokens, timers, etc. and if so, remove it.
                // Allow a stale Replaced value to be returned due to concurrent calls to SetExpired during SetEntry.
                if (!entry.CheckExpired(utcNow) || entry.EvictionReason == EvictionReason.Replaced)
                {
                    entry.LastAccessed = utcNow;
                    result = entry.Value;

                    if (TrackLinkedCacheEntries)
                    {
                        // When this entry is retrieved in the scope of creating another entry,
                        // that entry needs a copy of these expiration tokens.
                        entry.PropagateOptionsToCurrent();
                    }

                    StartScanForExpiredItemsIfNeeded(utcNow);
                    // Hit
                    if (_stats is not null)
                    {
                        if (IntPtr.Size == 4)
                            Interlocked.Increment(ref GetStats().Hits);
                        else
                            GetStats().Hits++;
                    }

                    return true;
                }
                else
                {
                    // TODO: For efficiency queue this up for batch removal
                    if (coherentState.RemoveEntry(entry, _options) && _allStats is not null)
                    {
                        Interlocked.Increment(ref _accumulatedEvictions);
                    }
                }
            }

            StartScanForExpiredItemsIfNeeded(utcNow);

            result = null;
            // Miss
            if (_stats is not null)
            {
                if (IntPtr.Size == 4)
                    Interlocked.Increment(ref GetStats().Misses);
                else
                    GetStats().Misses++;
            }

            return false;
        }

        /// <inheritdoc />
        public void Remove(object key)
        {
            ArgumentNullException.ThrowIfNull(key);

            CheckDisposed();

            CoherentState coherentState = _coherentState; // Clear() can update the reference in the meantime

            if (coherentState.TryRemove(key, out CacheEntry? entry))
            {
                if (_options.HasSizeLimit)
                {
                    Interlocked.Add(ref coherentState.CacheSize, -entry.Size);
                }

                entry.SetExpired(EvictionReason.Removed);
                entry.InvokeEvictionCallbacks();
            }

            StartScanForExpiredItemsIfNeeded(UtcNow);
        }

        /// <summary>
        /// Removes all keys and values from the cache.
        /// </summary>
        public void Clear()
        {
            CheckDisposed();

            CoherentState oldState = Interlocked.Exchange(ref _coherentState, new CoherentState());
            foreach (CacheEntry entry in oldState.GetAllValues())
            {
                entry.SetExpired(EvictionReason.Removed);
                entry.InvokeEvictionCallbacks();
            }
        }

        /// <summary>
        /// Gets a snapshot of the current statistics for the memory cache.
        /// </summary>
        /// <returns>Returns <see langword="null"/> if statistics are not being tracked because <see cref="MemoryCacheOptions.TrackStatistics" /> is <see langword="false"/>.</returns>
        public MemoryCacheStatistics? GetCurrentStatistics()
        {
            if (_allStats is not null)
            {
                (long hit, long miss) sumTotal = Sum();
                return new MemoryCacheStatistics()
                {
                    TotalMisses = sumTotal.miss,
                    TotalHits = sumTotal.hit,
                    CurrentEntryCount = Count,
                    CurrentEstimatedSize = _options.HasSizeLimit ? Size : null,
                    TotalEvictions = Interlocked.Read(ref _accumulatedEvictions)
                };
            }

            return null;
        }

        internal void EntryExpired(CacheEntry entry)
        {
            // TODO: For efficiency consider processing these expirations in batches.
            if (_coherentState.RemoveEntry(entry, _options) && _allStats is not null)
            {
                Interlocked.Increment(ref _accumulatedEvictions);
            }

            StartScanForExpiredItemsIfNeeded(UtcNow);
        }

        // Called by multiple actions to see how long it's been since we last checked for expired items.
        // If sufficient time has elapsed then a scan is initiated on a background task.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void StartScanForExpiredItemsIfNeeded(DateTime utcNow)
        {
            if (_options.ExpirationScanFrequency < utcNow - _lastExpirationScan)
            {
                ScheduleTask(utcNow);
            }

            void ScheduleTask(DateTime utcNow)
            {
                _lastExpirationScan = utcNow;
                Task.Factory.StartNew(state => ((MemoryCache)state!).ScanForExpiredItems(), this,
                    CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
            }
        }

        private (long, long) Sum()
        {
            lock (_allStats!)
            {
                long hits = _accumulatedHits;
                long misses = _accumulatedMisses;

                foreach (Stats stats in _allStats)
                {
                    hits += Volatile.Read(ref stats.Hits);
                    misses += Volatile.Read(ref stats.Misses);
                }

                return (hits, misses);
            }
        }

        private Stats GetStats() => _stats!.Value!.Stats;

        internal sealed class StatsHandler
        {
            public StatsHandler(MemoryCache memoryCache)
            {
                Stats = new Stats(memoryCache);
            }

            public Stats Stats { get; private set; }

            ~StatsHandler() => Stats.RemoveFromStats();
        }


        internal sealed class Stats
        {
            private readonly MemoryCache _memoryCache;
            public long Hits;
            public long Misses;
            public int Index;

            public Stats(MemoryCache memoryCache)
            {
                _memoryCache = memoryCache;
                _memoryCache.AddToStats(this);
            }

            internal void RemoveFromStats() => _memoryCache.RemoveFromStats(this);
        }

        private void RemoveFromStats(Stats current)
        {
            lock (_allStats!)
            {
                _accumulatedHits += Volatile.Read(ref current.Hits);
                _accumulatedMisses += Volatile.Read(ref current.Misses);
                int indexToOverwrite = current.Index;
                int lastIndex = _allStats.Count - 1;

                if (indexToOverwrite < lastIndex)
                {
                    _allStats[indexToOverwrite] = _allStats[lastIndex];
                    _allStats[indexToOverwrite].Index = indexToOverwrite;
                }

                _allStats.RemoveAt(lastIndex);
                _allStats.TrimExcess();
            }
        }

        private void AddToStats(Stats current)
        {
            lock (_allStats!)
            {
                current.Index = _allStats.Count;
                _allStats.Add(current);
            }
        }

        private void ScanForExpiredItems()
        {
            DateTime utcNow = _lastExpirationScan = UtcNow;

            CoherentState coherentState = _coherentState; // Clear() can update the reference in the meantime

            foreach (CacheEntry entry in coherentState.GetAllValues())
            {
                if (entry.CheckExpired(utcNow))
                {
                    if (coherentState.RemoveEntry(entry, _options) && _allStats is not null)
                    {
                        Interlocked.Increment(ref _accumulatedEvictions);
                    }
                }
            }
        }

        /// <summary>
        /// Determines if increasing the cache size by the size of the
        /// entry would cause it to exceed any size limit on the cache.
        /// When the entry fits, its size is committed to the tracked total
        /// here, before the caller swaps it into the dictionary.
        /// </summary>
        /// <param name="entry">The entry being added.</param>
        /// <param name="priorEntry">The entry being replaced, if any.</param>
        /// <param name="coherentState">The cache state whose tracked total is updated.</param>
        /// <param name="entrySizeCommitted">
        /// <see langword="true" /> if this method committed <paramref name="entry"/>'s
        /// size to the tracked total, so the caller must decrement the replaced
        /// entry's size after a successful swap and roll this increment back if
        /// the entry is not added. <see langword="false" /> when nothing was
        /// committed: no size limit, a same-size replacement (net-zero, accounted
        /// by the caller only if its swap loses), or the entry was refused.
        /// </param>
        /// <returns>
        /// <see langword="true" /> if increasing the cache size would
        /// cause it to exceed the size limit; otherwise, <see langword="false" />.
        /// </returns>
        private bool UpdateCacheSizeExceedsCapacity(CacheEntry entry, CacheEntry? priorEntry, CoherentState coherentState, out bool entrySizeCommitted)
        {
            long sizeLimit = _options.SizeLimitValue;
            entrySizeCommitted = false;
            if (sizeLimit < 0)
            {
                return false;
            }

            if (priorEntry != null && entry.Size == priorEntry.Size)
            {
                // Same-size replacement: the net size change is zero, so there is nothing
                // to commit here and nothing for the caller to decrement if its swap wins.
                // That decision is only safe tied to the swap: if the swap loses, the prior
                // entry's decrement belongs to whichever path removed it, and the caller
                // commits entry.Size itself before falling back to TryAdd (see SetEntry).
                // Admit unconditionally, even if the total currently reads over the
                // limit: this replacement does not grow the cache, so refusing it would
                // only evict a live entry without protecting the limit.
                return false;
            }

            long priorSize = priorEntry?.Size ?? 0;
            long sizeRead = coherentState.Size;
            SpinWait spinWait = default;
            int rechecks = 0;

            // Retry against the latest total until the entry fits or this read shows it does not.
            // Giving up after a fixed number of attempts would report a lost race as over capacity.
            while (true)
            {
                // The capacity decision still accounts for the prior entry being replaced (its size is
                // freed by the replace), so a same-or-smaller replacement at the size limit is admitted.
                // However, only the new entry's size is committed to CacheSize here. The prior entry's
                // size is decremented by the caller, atomically with the dictionary swap that actually
                // removes it. Decrementing the prior size here (before the swap) races with a concurrent
                // RemoveEntry of the same prior entry and double-counts the decrement, drifting
                // CacheSize negative and permanently blocking all future inserts.
                long sizeAfterReplace = sizeRead + entry.Size - priorSize;

                if ((ulong)sizeAfterReplace > (ulong)sizeLimit)
                {
                    // A same-or-smaller replacement does not grow the cache, yet it can still
                    // read over the limit: concurrent replacements commit their new size
                    // before decrementing the size of the entries they replaced, so the
                    // tracked total transiently overcounts. The read can also be genuinely
                    // over the limit (other inserts landed first, or the entry being
                    // replaced is no longer the one that was read). Re-read the total a
                    // bounded number of times before refusing so the transient case is not
                    // reported as a full cache; the yield in SpinOnce lets the pending
                    // decrements drain. 64 rechecks cover the decrements that can be in
                    // flight at high thread counts while keeping the added latency of a
                    // legitimate refusal bounded: worst case it pays the same escalating
                    // SpinWait backoff 64 times before refusing, instead of refusing on
                    // the first read. A growing entry is refused immediately and never
                    // pays for rechecks.
                    if (entry.Size > priorSize || rechecks >= 64)
                    {
                        // Exceeds the limit (or overflow); return true without updating the cache size.
                        return true;
                    }

                    rechecks++;
                    spinWait.SpinOnce();
                    sizeRead = coherentState.Size;
                    continue;
                }

                long committedSize = sizeRead + entry.Size;
                long original = Interlocked.CompareExchange(ref coherentState.CacheSize, committedSize, sizeRead);
                if (sizeRead == original)
                {
                    entrySizeCommitted = true;
                    return false;
                }

                // Lost the race: another writer committed first, so retry against the new total.
                sizeRead = original;
                spinWait.SpinOnce();
            }
        }

        private int lockFlag;

        private void TriggerOvercapacityCompaction()
        {
            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug("Overcapacity compaction triggered");

            // If no threads are currently running compact - enter lock and start compact
            // If there is already a thread that is running compact - do nothing
            if (Interlocked.CompareExchange(ref lockFlag, 1, 0) == 0)
                // Spawn background thread for compaction
                ThreadPool.UnsafeQueueUserWorkItem(static s =>
                {
                    try
                    {
                        ((MemoryCache)s!).OvercapacityCompaction();
                    }
                    finally
                    {
                        ((MemoryCache)s!).lockFlag = 0; // Release the lock
                    }
                }, this);
        }

        private void OvercapacityCompaction()
        {
            CoherentState coherentState = _coherentState; // Clear() can update the reference in the meantime
            long currentSize = coherentState.Size;

            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug($"Overcapacity compaction executing. Current size {currentSize}");

            long sizeLimit = _options.SizeLimitValue;
            if (sizeLimit >= 0)
            {
                long lowWatermark = sizeLimit - (long)(sizeLimit * _options.CompactionPercentage);
                if (currentSize > lowWatermark)
                {
                    Compact(currentSize - (long)lowWatermark, entry => entry.Size, coherentState);
                }
            }

            if (_logger.IsEnabled(LogLevel.Debug))
                _logger.LogDebug($"Overcapacity compaction executed. New size {coherentState.Size}");
        }

        /// Remove at least the given percentage (0.10 for 10%) of the total entries (or estimated memory?), according to the following policy:
        /// 1. Remove all expired items.
        /// 2. Bucket by CacheItemPriority.
        /// 3. Least recently used objects.
        /// ?. Items with the soonest absolute expiration.
        /// ?. Items with the soonest sliding expiration.
        /// ?. Larger objects - estimated by object graph size, inaccurate.
        public void Compact(double percentage)
        {
            CoherentState coherentState = _coherentState; // Clear() can update the reference in the meantime
            int removalCountTarget = (int)(coherentState.Count * percentage);
            Compact(removalCountTarget, _ => 1, coherentState);
        }

        private void Compact(long removalSizeTarget, Func<CacheEntry, long> computeEntrySize, CoherentState coherentState)
        {
            var entriesToRemove = new List<CacheEntry>();
            // cache LastAccessed outside of the CacheEntry so it is stable during compaction
            var lowPriEntries = new List<(CacheEntry entry, DateTime lastAccessed)>();
            var normalPriEntries = new List<(CacheEntry entry, DateTime lastAccessed)>();
            var highPriEntries = new List<(CacheEntry entry, DateTime lastAccessed)>();
            long removedSize = 0;

            // Sort items by expired & priority status
            DateTime utcNow = UtcNow;
            foreach (CacheEntry entry in coherentState.GetAllValues())
            {
                if (entry.CheckExpired(utcNow))
                {
                    entriesToRemove.Add(entry);
                    removedSize += computeEntrySize(entry);
                }
                else
                {
                    switch (entry.Priority)
                    {
                        case CacheItemPriority.Low:
                            lowPriEntries.Add((entry, entry.LastAccessed));
                            break;
                        case CacheItemPriority.Normal:
                            normalPriEntries.Add((entry, entry.LastAccessed));
                            break;
                        case CacheItemPriority.High:
                            highPriEntries.Add((entry, entry.LastAccessed));
                            break;
                        case CacheItemPriority.NeverRemove:
                            break;
                        default:
                            throw new NotSupportedException("Not implemented: " + entry.Priority);
                    }
                }
            }

            ExpirePriorityBucket(ref removedSize, removalSizeTarget, computeEntrySize, entriesToRemove, lowPriEntries);
            ExpirePriorityBucket(ref removedSize, removalSizeTarget, computeEntrySize, entriesToRemove, normalPriEntries);
            ExpirePriorityBucket(ref removedSize, removalSizeTarget, computeEntrySize, entriesToRemove, highPriEntries);

            int actuallyRemoved = 0;
            foreach (CacheEntry entry in entriesToRemove)
            {
                if (coherentState.RemoveEntry(entry, _options))
                {
                    actuallyRemoved++;
                }
            }

            if (actuallyRemoved > 0 && _allStats is not null)
            {
                Interlocked.Add(ref _accumulatedEvictions, actuallyRemoved);
            }

            // Policy:
            // 1. Least recently used objects.
            // ?. Items with the soonest absolute expiration.
            // ?. Items with the soonest sliding expiration.
            // ?. Larger objects - estimated by object graph size, inaccurate.
            static void ExpirePriorityBucket(ref long removedSize, long removalSizeTarget, Func<CacheEntry, long> computeEntrySize, List<CacheEntry> entriesToRemove, List<(CacheEntry Entry, DateTime LastAccessed)> priorityEntries)
            {
                // Do we meet our quota by just removing expired entries?
                if (removalSizeTarget <= removedSize)
                {
                    // No-op, we've met quota
                    return;
                }

                // Expire enough entries to reach our goal
                // TODO: Refine policy

                // LRU
                priorityEntries.Sort(static (e1, e2) => e1.LastAccessed.CompareTo(e2.LastAccessed));
                foreach ((CacheEntry entry, _) in priorityEntries)
                {
                    entry.SetExpired(EvictionReason.Capacity);
                    entriesToRemove.Add(entry);
                    removedSize += computeEntrySize(entry);

                    if (removalSizeTarget <= removedSize)
                    {
                        break;
                    }
                }
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Dispose(true);
        }

        /// <summary>
        /// Disposes the cache and clears all entries.
        /// </summary>
        /// <param name="disposing"><see langword="true" /> to dispose the object resources; <see langword="false" /> to take no action.</param>
        protected virtual void Dispose(bool disposing)
        {
            if (!_disposed)
            {
                if (disposing)
                {
                    _stats?.Dispose();
                    GC.SuppressFinalize(this);
                }

                _disposed = true;
            }
        }

        private void CheckDisposed()
        {
            if (_disposed)
            {
                Throw();
            }

            [DoesNotReturn]
            static void Throw() => throw new ObjectDisposedException(typeof(MemoryCache).FullName);
        }

        /// <summary>
        /// Wrapper for the memory cache entries collection.
        ///
        /// Entries may have various sizes. If a size limit has been set, the cache keeps track of the aggregate of all the entries' sizes
        /// in order to trigger compaction when the size limit is exceeded.
        ///
        /// For performance reasons, the size is not updated atomically with the collection, but is only made eventually consistent.
        ///
        /// When the memory cache is cleared, it replaces the backing collection entirely. This may occur in parallel with operations
        /// like add, set, remove, and compact which may modify the collection and thus its overall size.
        ///
        /// To keep the overall size eventually consistent, therefore, the collection and the overall size are wrapped in this CoherentState
        /// object. Individual operations take a local reference to this wrapper object while they work, and make size updates to this object.
        /// Clearing the cache simply replaces the object, so that any still in progress updates do not affect the overall size value for
        /// the new backing collection.
        /// </summary>
        private sealed class CoherentState
        {
#if NET
            private readonly ConcurrentDictionary<string, CacheEntry> _stringEntries = [];
#else
            private readonly ConcurrentDictionary<string, CacheEntry> _stringEntries = new ConcurrentDictionary<string, CacheEntry>(StringKeyComparer.Instance);
#endif
            private readonly ConcurrentDictionary<object, CacheEntry> _nonStringEntries = [];

#if NET
            private readonly ConcurrentDictionary<string, CacheEntry>.AlternateLookup<ReadOnlySpan<char>> _stringAltLookup;

            public CoherentState()
            {
                _stringAltLookup = _stringEntries.GetAlternateLookup<ReadOnlySpan<char>>();
            }
#endif

            // CacheSize is Interlocked-updated on every Set/Remove when SizeLimit is set, while
            // _stringEntries/_nonStringEntries are read on every TryGetValue; the padding keeps the
            // write-hot atomic off the line holding those read-mostly references. It has to live in
            // a struct -- layout attributes on a class only affect marshaling, and the runtime
            // reorders class fields freely. 64 is the size of a cache line on many systems; larger
            // ones may see a little more false sharing.
            private CacheSizePadded _cacheSizePadded;

            [StructLayout(LayoutKind.Explicit, Size = 128)]
            private struct CacheSizePadded
            {
                [FieldOffset(64)] public unsafe long Value;
            }

            internal ref long CacheSize
            {
                get
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return ref _cacheSizePadded.Value;
                    }
                }
            }

            internal bool TryGetValue(object key, [NotNullWhen(true)] out CacheEntry? entry)
                => key is string s ? _stringEntries.TryGetValue(s, out entry) : _nonStringEntries.TryGetValue(key, out entry);

#if NET
            internal bool TryGetValue(ReadOnlySpan<char> key, [NotNullWhen(true)] out CacheEntry? entry)
                => _stringAltLookup.TryGetValue(key, out entry);
#endif


            internal bool TryRemove(object key, [NotNullWhen(true)] out CacheEntry? entry)
                => key is string s ? _stringEntries.TryRemove(s, out entry) : _nonStringEntries.TryRemove(key, out entry);

            internal bool TryAdd(object key, CacheEntry entry)
                => key is string s ? _stringEntries.TryAdd(s, entry) : _nonStringEntries.TryAdd(key, entry);

            internal bool TryUpdate(object key, CacheEntry entry, CacheEntry comparison)
                => key is string s ? _stringEntries.TryUpdate(s, entry, comparison) : _nonStringEntries.TryUpdate(key, entry, comparison);

            public IEnumerable<CacheEntry> GetAllValues()
            {
                // note this mimics the outgoing code in that we don't just access
                // .Values, which has additional overheads; this is only used for rare
                // calls - compaction, clear, etc - so the additional overhead of a
                // generated enumerator is not alarming
                foreach (KeyValuePair<string, CacheEntry> entry in _stringEntries)
                {
                    yield return entry.Value;
                }
                foreach (KeyValuePair<object, CacheEntry> entry in _nonStringEntries)
                {
                    yield return entry.Value;
                }
            }

            public IEnumerable<object> GetAllKeys()
            {
                foreach (KeyValuePair<string, CacheEntry> pairs in _stringEntries)
                {
                    yield return pairs.Key;
                }
                foreach (KeyValuePair<object, CacheEntry> pairs in _nonStringEntries)
                {
                    yield return pairs.Key;
                }
            }

            internal int Count => _stringEntries.Count + _nonStringEntries.Count;

            internal long Size => Volatile.Read(ref CacheSize);

            internal bool RemoveEntry(CacheEntry entry, MemoryCacheOptions options)
            {
#if NET
                if (entry.Key is string s ? _stringEntries.TryRemove(KeyValuePair.Create(s, entry))
                    : _nonStringEntries.TryRemove(KeyValuePair.Create(entry.Key, entry)))
#else
                if (entry.Key is string s ? ((ICollection<KeyValuePair<string, CacheEntry>>)_stringEntries).Remove(new KeyValuePair<string, CacheEntry>(s, entry))
                    : ((ICollection<KeyValuePair<object, CacheEntry>>)_nonStringEntries).Remove(new KeyValuePair<object, CacheEntry>(entry.Key, entry)))
#endif
                {
                    if (options.HasSizeLimit)
                    {
                        Interlocked.Add(ref CacheSize, -entry.Size);
                    }
                    entry.InvokeEvictionCallbacks();
                    return true;
                }

                return false;
            }

#if !NET
            // on .NET Core, the inbuilt comparer has Marvin built in;
            // otherwise, we need a custom comparer that manually implements Marvin
            private sealed class StringKeyComparer : IEqualityComparer<string>, IEqualityComparer
            {
                private StringKeyComparer() { }

                internal static readonly IEqualityComparer<string> Instance = new StringKeyComparer();

                // special-case string keys and use Marvin hashing
                public int GetHashCode(string? s) => s is null ? 0
                    : Marvin.ComputeHash32(MemoryMarshal.AsBytes(s.AsSpan()), Marvin.DefaultSeed);

                public bool Equals(string? x, string? y)
                    => string.Equals(x, y);

                bool IEqualityComparer.Equals(object x, object y)
                    => object.Equals(x, y);

                int IEqualityComparer.GetHashCode(object obj)
                    => obj is string s ? GetHashCode(s) : 0;
            }
#endif
        }

        private void InitializeMetrics(Meter meter)
        {
            // Use a weak reference for `this` to avoid keeping it alive indefinitely
            // due to it being captured in the instrument's lambda and hence kept alive by the Meter.
            WeakReference<MemoryCache> weakThis = new(this);
            KeyValuePair<string, object?> cacheNameTag = new("dotnet.cache.name", _options.Name);

            meter.CreateObservableCounter("dotnet.cache.requests",
                () =>
                {
                    if (!weakThis.TryGetTarget(out MemoryCache? cache) || cache._disposed)
                    {
                        return [];
                    }

                    MemoryCacheStatistics? stats = cache.GetCurrentStatistics();
                    return stats is null
                        ? []
                        : new Measurement<long>[]
                        {
                            new(stats.TotalHits, cacheNameTag, new("dotnet.cache.request.result", "hit")),
                            new(stats.TotalMisses, cacheNameTag, new("dotnet.cache.request.result", "miss")),
                        };
                },
                unit: "{request}",
                description: "Total cache requests.");

            meter.CreateObservableCounter<long>("dotnet.cache.evictions",
                () =>
                {
                    if (!weakThis.TryGetTarget(out MemoryCache? cache) || cache._disposed)
                    {
                        return [];
                    }

                    MemoryCacheStatistics? stats = cache.GetCurrentStatistics();
                    return stats is null
                        ? []
                        : [new Measurement<long>(stats.TotalEvictions, cacheNameTag)];
                },
                unit: "{eviction}",
                description: "Total cache evictions.");

            meter.CreateObservableUpDownCounter<long>("dotnet.cache.entries",
                () =>
                {
                    if (!weakThis.TryGetTarget(out MemoryCache? cache) || cache._disposed)
                    {
                        return [];
                    }

                    MemoryCacheStatistics? stats = cache.GetCurrentStatistics();
                    return stats is null
                        ? []
                        : [new Measurement<long>(stats.CurrentEntryCount, cacheNameTag)];
                },
                unit: "{entry}",
                description: "Current number of cache entries.");

            meter.CreateObservableGauge<long>("dotnet.cache.estimated_size",
                () =>
                {
                    if (!weakThis.TryGetTarget(out MemoryCache? cache) || cache._disposed)
                    {
                        return [];
                    }

                    MemoryCacheStatistics? stats = cache.GetCurrentStatistics();
                    return stats?.CurrentEstimatedSize is long size
                        ? [new Measurement<long>(size, cacheNameTag)]
                        : [];
                },
                unit: "1",
                description: "Estimated size of the cache in application-defined units.");
        }

        private sealed class SharedMeter : Meter
        {
            public static Meter Instance { get; } = new SharedMeter();

            private SharedMeter()
                : base("Microsoft.Extensions.Caching.Memory.MemoryCache")
            {
            }

            protected override void Dispose(bool disposing)
            {
                // NOP to prevent disposing the global instance.
            }
        }
    }
}
