// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;

#if FEATURE_MULTITHREADING
using WorkQueue = System.Collections.Concurrent.ConcurrentQueue<object>;
#else
using WorkQueue = System.Collections.Generic.Queue<object>;
#endif


namespace System.Threading
{
    /// <summary>
    /// Class for creating and managing a threadpool.
    /// </summary>
    internal sealed partial class ThreadPoolWorkQueue
    {
        internal static class WorkStealingQueueList
        {
#pragma warning disable CA1825, IDE0300 // avoid the extra generic instantiation for Array.Empty<T>(); this is the only place we'll ever create this array
            private static WorkStealingQueue[] s_queues = new WorkStealingQueue[0];
#pragma warning restore CA1825, IDE0300

            public static WorkStealingQueue[] Queues => s_queues;

            public static void Add(WorkStealingQueue queue)
            {
                Debug.Assert(queue != null);
                while (true)
                {
                    WorkStealingQueue[] oldQueues = s_queues;
                    Debug.Assert(Array.IndexOf(oldQueues, queue) < 0);

                    var newQueues = new WorkStealingQueue[oldQueues.Length + 1];
                    Array.Copy(oldQueues, newQueues, oldQueues.Length);
                    newQueues[^1] = queue;
                    if (Interlocked.CompareExchange(ref s_queues, newQueues, oldQueues) == oldQueues)
                    {
                        break;
                    }
                }
            }

            public static void Remove(WorkStealingQueue queue)
            {
                Debug.Assert(queue != null);
                while (true)
                {
                    WorkStealingQueue[] oldQueues = s_queues;
                    if (oldQueues.Length == 0)
                    {
                        return;
                    }

                    int pos = Array.IndexOf(oldQueues, queue);
                    if (pos < 0)
                    {
                        Debug.Fail("Should have found the queue");
                        return;
                    }

                    var newQueues = new WorkStealingQueue[oldQueues.Length - 1];
                    if (pos == 0)
                    {
                        Array.Copy(oldQueues, 1, newQueues, 0, newQueues.Length);
                    }
                    else if (pos == oldQueues.Length - 1)
                    {
                        Array.Copy(oldQueues, newQueues, newQueues.Length);
                    }
                    else
                    {
                        Array.Copy(oldQueues, newQueues, pos);
                        Array.Copy(oldQueues, pos + 1, newQueues, pos, newQueues.Length - pos);
                    }

                    if (Interlocked.CompareExchange(ref s_queues, newQueues, oldQueues) == oldQueues)
                    {
                        break;
                    }
                }
            }
        }

        internal sealed class WorkStealingQueue
        {
            private const int INITIAL_SIZE = 32;
            internal volatile object?[] m_array = new object[INITIAL_SIZE]; // SOS's ThreadPool command depends on this name
            private volatile int m_mask = INITIAL_SIZE - 1;

#if DEBUG
            // in debug builds, start at the end so we exercise the index reset logic.
            private const int START_INDEX = int.MaxValue;
#else
            private const int START_INDEX = 0;
#endif

            private volatile int m_headIndex = START_INDEX;
            private volatile int m_tailIndex = START_INDEX;

            private SpinLock m_foreignLock = new SpinLock(enableThreadOwnerTracking: false);

            [StructLayout(LayoutKind.Explicit, Size = Internal.PaddingHelpers.CACHE_LINE_SIZE)]
            private struct CacheLinePadding
            {
#pragma warning disable CA1823, CS0169 // Padding field
                // SAFETY: Empty cache-line padding struct containing only a primitive byte.
                [FieldOffset(0)]
                public safe byte _pad;
#pragma warning restore CA1823, CS0169
            }

#pragma warning disable CA1823, CS0169 // Cache-line padding fields
            // Isolate the hot owner run-next fields on their own cache line so foreign steals
            // against m_array / m_headIndex / m_foreignLock do not false-share with m_runNext.
            private readonly CacheLinePadding _padBeforeRunNext;
#pragma warning restore CA1823, CS0169

            // The most recently queued local work item. The owning thread runs it as soon as its current work item returns.
            // Other threads may only steal it once it has been waiting for at least RunNextStealDelayTicks, or immediately
            // if m_runNextExposed is set (blocking hook, burst, or stalled-work detection).
            private object? m_runNext;

            // Monotonically incremented by the owning thread on every push into m_runNext.
            // Watchers and thieves compare epochs in their own private memory so they NEVER write to this
            // cache line during healthy operation (eliminating RFO cache-line ping-pong).
            private int m_runNextEpoch;

            // 1 when the run-next item may be stolen immediately (owner is blocking, burst > 1 item, or watcher
            // detected a stall). Reset to 0 by the owner on the next push into an empty slot.
            private int m_runNextExposed;

#pragma warning disable CA1823, CS0169 // Cache-line padding fields
            private readonly CacheLinePadding _padAfterRunNext;
#pragma warning restore CA1823, CS0169

            /// <summary>
            /// Places the work item into the run-next slot if it is empty, otherwise exposes the existing slot item
            /// immediately and pushes the new item into the stealable array queue.
            /// </summary>
            /// <returns>
            /// true if the item was placed into the slot; false if it was placed into the queue.
            /// </returns>
            public bool LocalPushRunNext(object obj)
            {
                if (m_runNext is not null)
                {
                    // Queuing a burst (>1 item): expose the existing run-next item immediately so thieves can
                    // pick it up during fan-out / SPSC bursts instead of stranding item #1 for the steal delay.
                    if (m_runNextExposed == 0)
                    {
                        Volatile.Write(ref m_runNextExposed, 1);
                    }

                    LocalPush(obj);
                    return false;
                }

                if (m_runNextExposed != 0)
                {
                    m_runNextExposed = 0;
                }

                m_runNextEpoch++;

                // Only the owning thread ever writes a non-null value into m_runNext, so observing null above
                // guarantees prev is null. The exchange provides the full fence needed before the caller checks
                // for watching/spinning workers or pending thread requests.
                object? prev = Interlocked.Exchange(ref m_runNext, obj);
                Debug.Assert(prev is null);
                return true;
            }

            public bool HasRunNext => Volatile.Read(ref m_runNext) is not null;

            public int RunNextEpoch => Volatile.Read(ref m_runNextEpoch);

            public bool IsRunNextExposed => Volatile.Read(ref m_runNextExposed) != 0;

            public bool HasArrayWork => m_headIndex < m_tailIndex;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public object? TakeRunNext() =>
                m_runNext is not null ? Interlocked.Exchange(ref m_runNext, null) : null;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public object? LocalPopArray() =>
                m_headIndex < m_tailIndex ? LocalPopCore() : null;

            /// <summary>Makes the run-next item, if any, immediately available for stealing.</summary>
            /// <remarks>
            /// This may be called when the owning thread is about to block, including from within operations on this
            /// queue, for instance when SpinLock contention leads to Thread.Sleep. So it must not modify the queue itself;
            /// it only marks the slot as exposed.
            /// </remarks>
            public void ExposeRunNext()
            {
                if (m_runNext is not null && m_runNextExposed == 0)
                {
                    Volatile.Write(ref m_runNextExposed, 1);
                }
            }

            public void LocalPush(object obj)
            {
                int tail = m_tailIndex;

                // We're going to increment the tail; if we'll overflow, then we need to reset our counts
                if (tail == int.MaxValue)
                {
                    tail = LocalPush_HandleTailOverflow();
                }

                // When there are at least 2 elements' worth of space, we can take the fast path.
                if (tail < m_headIndex + m_mask)
                {
                    m_array[tail & m_mask] = obj;
                    // The following write makes the slot to "appear" in the queue.
                    // It must happen after the write of the item, and it does, since m_tailIndex is volatile.
                    // NOTE: we also must be sure this write is not delayed past our check for a
                    // pending thread request.
                    m_tailIndex = tail + 1;
                }
                else
                {
                    // We need to contend with foreign pops, so we lock.
                    bool lockTaken = false;
                    try
                    {
                        m_foreignLock.Enter(ref lockTaken);

                        int head = m_headIndex;
                        int count = m_tailIndex - m_headIndex;

                        // If there is still space (one left), just add the element.
                        if (count >= m_mask)
                        {
                            // We're full; expand the queue by doubling its size.
                            var newArray = new object?[m_array.Length << 1];
                            for (int i = 0; i < m_array.Length; i++)
                                newArray[i] = m_array[(i + head) & m_mask];

                            // Reset the field values, incl. the mask.
                            m_array = newArray;
                            m_headIndex = 0;
                            m_tailIndex = tail = count;
                            m_mask = (m_mask << 1) | 1;
                        }

                        m_array[tail & m_mask] = obj;
                        // The following write makes the slot to "appear" in the queue.
                        // It must happen after the write of the item, and it does, since m_tailIndex is volatile.
                        // NOTE: we also must be sure this write is not delayed past our check for a
                        // pending thread request.
                        m_tailIndex = tail + 1;
                    }
                    finally
                    {
                        if (lockTaken)
                            m_foreignLock.Exit(useMemoryBarrier: false);
                    }
                }

                // Our caller will check for a thread request now (with an ordinary read),
                // make sure the check happens after the new slot appears in the queue.
                Interlocked.MemoryBarrier();
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            private int LocalPush_HandleTailOverflow()
            {
                bool lockTaken = false;
                try
                {
                    m_foreignLock.Enter(ref lockTaken);

                    int tail = m_tailIndex;
                    if (tail == int.MaxValue)
                    {
                        //
                        // Rather than resetting to zero, we'll just mask off the bits we don't care about.
                        // This way we don't need to rearrange the items already in the queue; they'll be found
                        // correctly exactly where they are.  One subtlety here is that we need to make sure that
                        // if head is currently < tail, it remains that way.  This happens to just fall out from
                        // the bit-masking, because we only do this if tail == int.MaxValue, meaning that all
                        // bits are set, so all of the bits we're keeping will also be set.  Thus it's impossible
                        // for the head to end up > than the tail, since you can't set any more bits than all of
                        // them.
                        //
                        m_headIndex &= m_mask;
                        m_tailIndex = tail = m_tailIndex & m_mask;
                        Debug.Assert(m_headIndex <= m_tailIndex);
                    }

                    return tail;
                }
                finally
                {
                    if (lockTaken)
                        m_foreignLock.Exit(useMemoryBarrier: true);
                }
            }

            public bool LocalFindAndPop(object obj)
            {
                if (m_runNext == obj && Interlocked.CompareExchange(ref m_runNext, null, obj) == obj)
                {
                    return true;
                }

                // Fast path: check the tail. If equal, we can skip the lock.
                if (m_array[(m_tailIndex - 1) & m_mask] == obj)
                {
                    // Pop from the array specifically, LocalPop would take the run-next item first
                    object? unused = m_headIndex < m_tailIndex ? LocalPopCore() : null;
                    Debug.Assert(unused == null || unused == obj);
                    return unused != null;
                }

                // Else, do an O(N) search for the work item. The theory of work stealing and our
                // inlining logic is that most waits will happen on recently queued work.  And
                // since recently queued work will be close to the tail end (which is where we
                // begin our search), we will likely find it quickly.  In the worst case, we
                // will traverse the whole local queue; this is typically not going to be a
                // problem (although degenerate cases are clearly an issue) because local work
                // queues tend to be somewhat shallow in length, and because if we fail to find
                // the work item, we are about to block anyway (which is very expensive).
                for (int i = m_tailIndex - 2; i >= m_headIndex; i--)
                {
                    if (m_array[i & m_mask] == obj)
                    {
                        // If we found the element, block out steals to avoid interference.
                        bool lockTaken = false;
                        try
                        {
                            m_foreignLock.Enter(ref lockTaken);

                            // If we encountered a race condition, bail.
                            if (m_array[i & m_mask] == null)
                                return false;

                            // Otherwise, null out the element.
                            Volatile.Write(ref m_array[i & m_mask], null);

                            // And then check to see if we can fix up the indexes (if we're at
                            // the edge).  If we can't, we just leave nulls in the array and they'll
                            // get filtered out eventually (but may lead to superfluous resizing).
                            if (i == m_tailIndex)
                                m_tailIndex--;
                            else if (i == m_headIndex)
                                m_headIndex++;

                            return true;
                        }
                        finally
                        {
                            if (lockTaken)
                                m_foreignLock.Exit(useMemoryBarrier: false);
                        }
                    }
                }

                return false;
            }

            public object? LocalPop() => TakeRunNext() ?? (m_headIndex < m_tailIndex ? LocalPopCore() : null);

            private object? LocalPopCore()
            {
                while (true)
                {
                    int tail = m_tailIndex;
                    if (m_headIndex >= tail)
                    {
                        return null;
                    }

                    // Decrement the tail using a fence to ensure subsequent read doesn't come before.
                    tail--;
                    Interlocked.Exchange(ref m_tailIndex, tail);

                    // If there is no interaction with a take, we can head down the fast path.
                    if (m_headIndex <= tail)
                    {
                        int idx = tail & m_mask;
                        object? obj = Volatile.Read(ref m_array[idx]);

                        // Check for nulls in the array.
                        if (obj == null) continue;

                        m_array[idx] = null;
                        return obj;
                    }
                    else
                    {
                        // Interaction with takes: 0 or 1 elements left.
                        bool lockTaken = false;
                        try
                        {
                            m_foreignLock.Enter(ref lockTaken);

                            if (m_headIndex <= tail)
                            {
                                // Element still available. Take it.
                                int idx = tail & m_mask;
                                object? obj = Volatile.Read(ref m_array[idx]);

                                // Check for nulls in the array.
                                if (obj == null) continue;

                                m_array[idx] = null;
                                return obj;
                            }
                            else
                            {
                                // If we encountered a race condition and element was stolen, restore the tail.
                                m_tailIndex = tail + 1;
                                return null;
                            }
                        }
                        finally
                        {
                            if (lockTaken)
                                m_foreignLock.Exit(useMemoryBarrier: false);
                        }
                    }
                }
            }

            public bool CanSteal => m_headIndex < m_tailIndex || m_runNext is not null;

            public object? TrySteal(ref bool missedSteal, ThreadPoolWorkQueueThreadLocals thiefTl)
            {
                while (true)
                {
                    if (m_headIndex >= m_tailIndex)
                    {
                        return TryStealRunNext(ref missedSteal, thiefTl);
                    }

                    {
                        bool taken = false;
                        try
                        {
                            m_foreignLock.TryEnter(ref taken);
                            if (taken)
                            {
                                // Increment head, and ensure read of tail doesn't move before it (fence).
                                int head = m_headIndex;
                                Interlocked.Exchange(ref m_headIndex, head + 1);

                                if (head < m_tailIndex)
                                {
                                    int idx = head & m_mask;
                                    object? obj = Volatile.Read(ref m_array[idx]);

                                    // Check for nulls in the array.
                                    if (obj == null) continue;

                                    m_array[idx] = null;
                                    return obj;
                                }
                                else
                                {
                                    // Failed, restore head.
                                    // This write must complete before we return with a missed steal and check if
                                    // there is a pending thread request because the thread that responds
                                    // to the request must see the write to not conclude that the queue is empty.
                                    Interlocked.Exchange(ref m_headIndex, head);
                                }
                            }
                        }
                        finally
                        {
                            if (taken)
                                m_foreignLock.Exit(useMemoryBarrier: false);
                        }

                        missedSteal = true;
                    }

                    return null;
                }
            }

            private object? TryStealRunNext(ref bool missedSteal, ThreadPoolWorkQueueThreadLocals thiefTl)
            {
                object? runNext = Volatile.Read(ref m_runNext);
                if (runNext is null)
                {
                    return null;
                }

                bool canStealNow = Volatile.Read(ref m_runNextExposed) != 0 || s_runNextStealDelayTicks == 0;
                if (!canStealNow)
                {
                    int epoch = Volatile.Read(ref m_runNextEpoch);
                    long now = Stopwatch.GetTimestamp();
                    if (ReferenceEquals(thiefTl.lastSeenRunNextQueue, this) && thiefTl.lastSeenRunNextEpoch == epoch)
                    {
                        canStealNow = (now - thiefTl.lastSeenRunNextTimestamp) >= s_runNextStealDelayTicks;
                    }
                    else
                    {
                        thiefTl.lastSeenRunNextQueue = this;
                        thiefTl.lastSeenRunNextEpoch = epoch;
                        thiefTl.lastSeenRunNextTimestamp = now;
                    }
                }

                if (canStealNow)
                {
                    if (Interlocked.CompareExchange(ref m_runNext, null, runNext) == runNext)
                    {
                        return runNext;
                    }

                    // Raced with the owner or another thief
                    missedSteal = true;
                }
                else if (!ThreadPoolWorkQueue.s_deferWorkerRequests)
                {
                    // Too early to steal. Someone needs to look again. When worker requests are deferred, the owner is
                    // responsible for the item, with stalled work detection as a backstop, so there is no need to keep
                    // waking threads that would only find the item too early to steal.
                    missedSteal = true;
                }

                return null;
            }

            public int Count
            {
                get
                {
                    bool lockTaken = false;
                    try
                    {
                        m_foreignLock.Enter(ref lockTaken);
                        return Math.Max(0, m_tailIndex - m_headIndex) + (m_runNext is not null ? 1 : 0);
                    }
                    finally
                    {
                        if (lockTaken)
                        {
                            m_foreignLock.Exit(useMemoryBarrier: false);
                        }
                    }
                }
            }
        }

#if CORECLR
        // This config var can be used to enable an experimental mode that may reduce the effects of some priority inversion
        // issues seen in cases involving a lot of sync-over-async. See EnqueueForPrioritizationExperiment() for more
        // information. The mode is experimental and may change in the future.
        internal static readonly bool s_prioritizationExperiment =
            AppContextConfigHelper.GetBooleanConfig(
                "System.Threading.ThreadPool.PrioritizationExperiment",
                "DOTNET_ThreadPool_PrioritizationExperiment",
                defaultValue: false);
#endif

        // When enabled, the most recently queued local work item is held in a run-next slot that is protected from stealing
        // for a short time. See WorkStealingQueue.LocalPushRunNext.
        internal static readonly bool s_runNextEnabled =
            AppContextConfigHelper.GetBooleanConfig("System.Threading.ThreadPool.RunNext", "DOTNET_ThreadPool_RunNext");

        // When enabled (requires the run-next slot), queueing a work item into an empty run-next slot from a worker thread
        // that is dispatching work does not request another worker thread. The owning thread will run the item when its
        // current work item returns. If the owning thread blocks, it exposes the item and requests a worker; if it stays
        // busy, stalled work detection by spinning workers and the gate thread requests a worker.
        internal static readonly bool s_deferWorkerRequests =
#if CORECLR && FEATURE_MULTITHREADING
            s_runNextEnabled &&
#if TARGET_WINDOWS
            !ThreadPool.UseWindowsThreadPool &&
#endif
            AppContextConfigHelper.GetBooleanConfig("System.Threading.ThreadPool.DeferWorkerRequests", "DOTNET_ThreadPool_DeferWorkerRequests");
#else
            false;
#endif

        // When enabled, Dispatch only requests another worker after its first dequeue if there is visible work left.
        internal static readonly bool s_lazyDispatchRequest =
            s_deferWorkerRequests &&
            AppContextConfigHelper.GetBooleanConfig("System.Threading.ThreadPool.LazyDispatchRequest", "DOTNET_ThreadPool_LazyDispatchRequest");

        internal static readonly long s_runNextStealDelayTicks = MicrosecondsToTicks(
            AppContextConfigHelper.GetInt32Config("System.Threading.ThreadPool.RunNextStealDelayUs", "DOTNET_ThreadPool_RunNextStealDelayUs", 5, allowNegative: false));

        internal static readonly long s_stalledWorkTicks = MicrosecondsToTicks(
            AppContextConfigHelper.GetInt32Config("System.Threading.ThreadPool.StalledWorkUs", "DOTNET_ThreadPool_StalledWorkUs", 50, allowNegative: false));

        private static long MicrosecondsToTicks(int us) => Stopwatch.Frequency * us / 1_000_000;

        private static long s_lastStalledWorkCheckTimestamp;

        internal const int WorkerSpinAction_None = 0;
        internal const int WorkerSpinAction_Spin = 1;
        internal const int WorkerSpinAction_SleepWatch = 2;
        internal const int WorkerSpinAction_WorkRequested = 3;

        // Fairness bounds so tight run-next chains cannot starve local array or global queue work items.
        private const int MaxConsecutiveRunNext = 32;
        private const int GlobalQueueCheckMask = 63; // check global queues every 64 dispatches (like Go's schedtick % 61)
        private const int AdaptiveDeferSkipCount = 4;

        private struct QueueWatchState
        {
            public WorkStealingQueue? Queue;
            public int LastRunNextEpoch;
            public long RunNextFirstSeen;
            public bool RunNextProgressed;
        }

        private static int s_watcherScanLock;
        private static QueueWatchState[] s_watcherStates = [];

        /// <summary>
        /// Returns whether any worker's local queue currently holds a run-next work item.
        /// </summary>
        internal static bool HasAnyDeferredWork()
        {
            foreach (WorkStealingQueue queue in WorkStealingQueueList.Queues)
            {
                if (queue.HasRunNext)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Called by spinning/watching worker threads. Requests a worker if there is stealable or stalled local work.
        /// Uses watcher-private state so healthy hot workers never suffer cache-line invalidations from watchers.
        /// </summary>
        /// <param name="stopping">
        /// true if the calling thread was the last spinner/watcher and is about to stop. In that case a worker is
        /// requested if there is any deferred work, since nobody else would be watching it.
        /// </param>
        internal static int OnWorkerSpin(bool stopping)
        {
            Debug.Assert(s_deferWorkerRequests);

            WorkStealingQueue[] queues = WorkStealingQueueList.Queues;
            if (stopping)
            {
                foreach (WorkStealingQueue queue in queues)
                {
                    if (queue.HasRunNext || queue.HasArrayWork)
                    {
                        ThreadPool.EnsureWorkerRequested();
                        return WorkerSpinAction_WorkRequested;
                    }
                }

                return WorkerSpinAction_None;
            }

            if (Interlocked.Exchange(ref s_watcherScanLock, 1) != 0)
            {
                return WorkerSpinAction_None;
            }

            try
            {
                return ScanQueuesForStalledWork(queues);
            }
            finally
            {
                Volatile.Write(ref s_watcherScanLock, 0);
            }
        }

        private static int ScanQueuesForStalledWork(WorkStealingQueue[] queues)
        {
            int len = queues.Length;
            QueueWatchState[] states = s_watcherStates;
            if (states.Length < len)
            {
                Array.Resize(ref states, len);
                s_watcherStates = states;
            }

            long now = Stopwatch.GetTimestamp();
            bool hasDeferredWork = false;
            bool anyUnprogressed = false;

            for (int i = 0; i < len; i++)
            {
                WorkStealingQueue queue = queues[i];
                if (queue.HasArrayWork)
                {
                    ThreadPool.EnsureWorkerRequested();
                    return WorkerSpinAction_WorkRequested;
                }

                ref QueueWatchState state = ref states[i];
                int epoch = queue.RunNextEpoch;

                if (!queue.HasRunNext)
                {
                    // If this queue was actively churning through run-next items and its epoch advanced since our
                    // last observation, we just happened to peek during the brief execution window between pop and push.
                    // Keep SleepWatch active so we don't thrash park/wake every 1ms while the chain is still hot.
                    if (ReferenceEquals(state.Queue, queue) && state.RunNextProgressed && state.LastRunNextEpoch != epoch)
                    {
                        state.LastRunNextEpoch = epoch;
                        state.RunNextFirstSeen = now;
                        hasDeferredWork = true;
                    }
                    else if (ReferenceEquals(state.Queue, queue) && state.RunNextFirstSeen != 0)
                    {
                        state.RunNextFirstSeen = 0;
                        state.RunNextProgressed = false;
                    }

                    continue;
                }

                hasDeferredWork = true;

                if (queue.IsRunNextExposed)
                {
                    ThreadPool.EnsureWorkerRequested();
                    state.RunNextFirstSeen = 0;
                    state.RunNextProgressed = false;
                    return WorkerSpinAction_WorkRequested;
                }

                if (!ReferenceEquals(state.Queue, queue) || state.RunNextFirstSeen == 0)
                {
                    state.Queue = queue;
                    state.LastRunNextEpoch = epoch;
                    state.RunNextFirstSeen = now;
                    state.RunNextProgressed = false;
                    anyUnprogressed = true;
                }
                else if (state.LastRunNextEpoch != epoch)
                {
                    // Owner popped and pushed a newer item: actively making progress.
                    state.LastRunNextEpoch = epoch;
                    state.RunNextFirstSeen = now;
                    state.RunNextProgressed = true;
                }
                else if (now - state.RunNextFirstSeen >= s_stalledWorkTicks)
                {
                    // Same item has been waiting longer than StalledWorkUs: expose it and wake a worker.
                    queue.ExposeRunNext();
                    ThreadPool.EnsureWorkerRequested();
                    state.RunNextFirstSeen = 0;
                    state.RunNextProgressed = false;
                    return WorkerSpinAction_WorkRequested;
                }
                else if (!state.RunNextProgressed)
                {
                    anyUnprogressed = true;
                }
            }

            if (!hasDeferredWork)
            {
                return WorkerSpinAction_None;
            }

            return anyUnprogressed ? WorkerSpinAction_Spin : WorkerSpinAction_SleepWatch;
        }

        /// <summary>
        /// Requests a worker thread if any thread's local queue holds work that has been waiting for too long. Called
        /// periodically by the gate thread, as a last resort.
        /// </summary>
        /// <returns>true if a worker was requested.</returns>
        internal static bool CheckForStalledWork()
        {
            Debug.Assert(s_deferWorkerRequests);

            long now = Stopwatch.GetTimestamp();
            long last = s_lastStalledWorkCheckTimestamp;
            if (now - last < s_stalledWorkTicks / 2 ||
                Interlocked.CompareExchange(ref s_lastStalledWorkCheckTimestamp, now, last) != last)
            {
                return false;
            }

            if (Interlocked.Exchange(ref s_watcherScanLock, 1) != 0)
            {
                return false;
            }

            try
            {
                return ScanQueuesForStalledWork(WorkStealingQueueList.Queues) == WorkerSpinAction_WorkRequested;
            }
            finally
            {
                Volatile.Write(ref s_watcherScanLock, 0);
            }
        }

        /// <summary>
        /// Called before the current thread blocks. If the thread is a thread pool worker holding a deferred run-next work
        /// item, exposes it to other threads and requests a worker.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void NotifyThreadBlocking()
        {
            if (s_deferWorkerRequests &&
                ThreadPoolWorkQueueThreadLocals.threadLocals is ThreadPoolWorkQueueThreadLocals tl &&
                tl.workStealingQueue.CanSteal)
            {
                NotifyThreadBlockingSlow(tl);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void NotifyThreadBlockingSlow(ThreadPoolWorkQueueThreadLocals tl)
        {
            tl.workStealingQueue.ExposeRunNext();
            ThreadPool.EnsureWorkerRequested();
        }

        private const int ProcessorsPerAssignableWorkItemQueue = 16;
        private static readonly int s_assignableWorkItemQueueCount =
            Environment.ProcessorCount <= 32 ? 0 :
                (Environment.ProcessorCount + (ProcessorsPerAssignableWorkItemQueue - 1)) / ProcessorsPerAssignableWorkItemQueue;

        private bool _loggingEnabled;

        // SOS's ThreadPool command depends on the following names
        internal readonly WorkQueue workItems = new WorkQueue();
        internal readonly WorkQueue highPriorityWorkItems = new WorkQueue();

#if CORECLR
        internal readonly WorkQueue lowPriorityWorkItems =
            s_prioritizationExperiment ? new WorkQueue() : null!;
#endif

        // SOS's ThreadPool command depends on the following name. The global queue doesn't scale well beyond a point of
        // concurrency. Some additional queues may be added and assigned to a limited number of worker threads if necessary to
        // help with limiting the concurrency level.
        internal readonly WorkQueue[] _assignableWorkItemQueues =
            new WorkQueue[s_assignableWorkItemQueueCount];

        private readonly LowLevelLock _queueAssignmentLock = new();
        private readonly int[] _assignedWorkItemQueueThreadCounts =
            s_assignableWorkItemQueueCount > 0 ? new int[s_assignableWorkItemQueueCount] : [];

        public ThreadPoolWorkQueue()
        {
            for (int i = 0; i < s_assignableWorkItemQueueCount; i++)
            {
                _assignableWorkItemQueues[i] = new WorkQueue();
            }

            RefreshLoggingEnabled();
        }

        private void AssignWorkItemQueue(ThreadPoolWorkQueueThreadLocals tl)
        {
            Debug.Assert(s_assignableWorkItemQueueCount > 0);

            _queueAssignmentLock.Acquire();

            // Determine the first queue that has not yet been assigned to the limit of worker threads
            int queueIndex = -1;
            int minCount = int.MaxValue;
            int minCountQueueIndex = 0;
            for (int i = 0; i < s_assignableWorkItemQueueCount; i++)
            {
                int count = _assignedWorkItemQueueThreadCounts[i];
                Debug.Assert(count >= 0);
                if (count < ProcessorsPerAssignableWorkItemQueue)
                {
                    queueIndex = i;
                    _assignedWorkItemQueueThreadCounts[queueIndex] = count + 1;
                    break;
                }

                if (count < minCount)
                {
                    minCount = count;
                    minCountQueueIndex = i;
                }
            }

            if (queueIndex < 0)
            {
                // All queues have been fully assigned. Choose the queue that has been assigned to the least number of worker
                // threads.
                queueIndex = minCountQueueIndex;
                _assignedWorkItemQueueThreadCounts[queueIndex]++;
            }

            _queueAssignmentLock.Release();

            tl.queueIndex = queueIndex;
            tl.assignedGlobalWorkItemQueue = _assignableWorkItemQueues[queueIndex];
        }

        private void TryReassignWorkItemQueue(ThreadPoolWorkQueueThreadLocals tl)
        {
            Debug.Assert(s_assignableWorkItemQueueCount > 0);

            // Dispatch assigns a queue before dispatching any work, and only unassigns it on its way out,
            // so a queue is always assigned when this is called.
            int queueIndex = tl.queueIndex;
            Debug.Assert(queueIndex >= 0);
            if (queueIndex == 0)
            {
                return;
            }

            if (!_queueAssignmentLock.TryAcquire())
            {
                return;
            }

            // If the currently assigned queue is assigned to other worker threads, try to reassign an earlier queue to this
            // worker thread if the earlier queue is not assigned to the limit of worker threads
            Debug.Assert(_assignedWorkItemQueueThreadCounts[queueIndex] >= 0);
            if (_assignedWorkItemQueueThreadCounts[queueIndex] > 1)
            {
                for (int i = 0; i < queueIndex; i++)
                {
                    if (_assignedWorkItemQueueThreadCounts[i] < ProcessorsPerAssignableWorkItemQueue)
                    {
                        _assignedWorkItemQueueThreadCounts[queueIndex]--;
                        queueIndex = i;
                        _assignedWorkItemQueueThreadCounts[queueIndex]++;
                        break;
                    }
                }
            }

            _queueAssignmentLock.Release();

            tl.queueIndex = queueIndex;
            tl.assignedGlobalWorkItemQueue = _assignableWorkItemQueues[queueIndex];
        }

        private void UnassignWorkItemQueue(ThreadPoolWorkQueueThreadLocals tl)
        {
            Debug.Assert(s_assignableWorkItemQueueCount > 0);

            int queueIndex = tl.queueIndex;
            if (queueIndex == -1)
            {
                // a queue was never assigned
                return;
            }

            _queueAssignmentLock.Acquire();
            int newCount = --_assignedWorkItemQueueThreadCounts[queueIndex];
            _queueAssignmentLock.Release();

            Debug.Assert(newCount >= 0);
            if (newCount > 0)
            {
                return;
            }

            // This queue is not assigned to any other worker threads. Move its work items to the global queue to prevent them
            // from being starved for a long duration.
            bool movedWorkItem = false;
            WorkQueue queue = tl.assignedGlobalWorkItemQueue;
            while (_assignedWorkItemQueueThreadCounts[queueIndex] <= 0 && queue.TryDequeue(out object? workItem))
            {
                workItems.Enqueue(workItem);
                movedWorkItem = true;
            }

            if (movedWorkItem)
            {
                ThreadPool.EnsureWorkerRequested();
            }

            // unassigned state
            tl.queueIndex = -1;
            tl.assignedGlobalWorkItemQueue = workItems;
        }

        public ThreadPoolWorkQueueThreadLocals GetOrCreateThreadLocals() =>
            ThreadPoolWorkQueueThreadLocals.threadLocals ?? CreateThreadLocals();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private ThreadPoolWorkQueueThreadLocals CreateThreadLocals()
        {
            Debug.Assert(ThreadPoolWorkQueueThreadLocals.threadLocals == null);

            return ThreadPoolWorkQueueThreadLocals.threadLocals = new ThreadPoolWorkQueueThreadLocals(this);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void RefreshLoggingEnabled()
        {
            if (!FrameworkEventSource.Log.IsEnabled())
            {
                if (_loggingEnabled)
                {
                    _loggingEnabled = false;
                }
                return;
            }

            RefreshLoggingEnabledFull();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public void RefreshLoggingEnabledFull()
        {
            _loggingEnabled = FrameworkEventSource.Log.IsEnabled(EventLevel.Verbose, FrameworkEventSource.Keywords.ThreadPool | FrameworkEventSource.Keywords.ThreadTransfer);
        }

        public void Enqueue(object callback, bool forceGlobal)
        {
            Debug.Assert((callback is IThreadPoolWorkItem) ^ (callback is Task));

            if (_loggingEnabled && FrameworkEventSource.Log.IsEnabled())
                FrameworkEventSource.Log.ThreadPoolEnqueueWorkObject(callback);

#if CORECLR
            if (s_prioritizationExperiment)
            {
                EnqueueForPrioritizationExperiment(callback, forceGlobal);
            }
            else
#endif
            {
                ThreadPoolWorkQueueThreadLocals? tl;
                if (!forceGlobal && (tl = ThreadPoolWorkQueueThreadLocals.threadLocals) != null)
                {
                    if (!s_runNextEnabled)
                    {
                        tl.workStealingQueue.LocalPush(callback);
                    }
                    else if (tl.workStealingQueue.LocalPushRunNext(callback) && s_deferWorkerRequests)
                    {
                        // Adaptive deferral: if this worker recently had its run-next item stolen (because it
                        // ran long CPU work or blocked), temporarily skip deferring so continuations wake
                        // immediately without waiting for stall detection.
                        if (tl.deferSkipCount > 0)
                        {
                            tl.deferSkipCount--;
                            tl.workStealingQueue.ExposeRunNext();
                        }
                        else
                        {
                            tl.pushedRunNext = true;

                            // Thread locals only exist on worker threads, which only run user code from Dispatch, so this
                            // thread will run the item when its current work item returns. If this thread stays busy, a
                            // watching worker detects the stalled item and requests a worker for it. If there is no watching
                            // worker, request one. The exchange in LocalPushRunNext is a full fence, see
                            // LowLevelLifoSemaphore.StopSpinning.
#if CORECLR && FEATURE_MULTITHREADING
                            if (PortableThreadPool.HasSpinningWorkers)
                            {
                                return;
                            }
#endif
                        }
                    }
                }
                else
                {
                    WorkQueue queue =
                        s_assignableWorkItemQueueCount > 0 && (tl = ThreadPoolWorkQueueThreadLocals.threadLocals) != null
                            ? tl.assignedGlobalWorkItemQueue
                            : workItems;
                    queue.Enqueue(callback);
                }
            }

            ThreadPool.EnsureWorkerRequested();
        }

#if CORECLR
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void EnqueueForPrioritizationExperiment(object callback, bool forceGlobal)
        {
            ThreadPoolWorkQueueThreadLocals? tl = ThreadPoolWorkQueueThreadLocals.threadLocals;
            if (!forceGlobal && tl != null)
            {
                tl.workStealingQueue.LocalPush(callback);
                return;
            }

            WorkQueue queue;

            // This is a rough and experimental attempt at identifying work items that should be lower priority than other
            // global work items (even ones that haven't been queued yet), and to queue them to a low-priority global queue that
            // is checked after all other global queues. In some cases, a work item may queue another work item that is part of
            // the same set of work. For global work items, the second work item would typically get queued behind other global
            // work items. In some cases involving a lot of sync-over-async, that can significantly delay worker threads from
            // getting unblocked.
            if (tl == null && callback is QueueUserWorkItemCallbackBase)
            {
                queue = lowPriorityWorkItems;
            }
            else if (s_assignableWorkItemQueueCount > 0 && tl != null)
            {
                queue = tl.assignedGlobalWorkItemQueue;
            }
            else
            {
                queue = workItems;
            }

            queue.Enqueue(callback);
        }
#endif

        public void EnqueueAtHighPriority(object workItem)
        {
            Debug.Assert((workItem is IThreadPoolWorkItem) ^ (workItem is Task));

            if (_loggingEnabled && FrameworkEventSource.Log.IsEnabled())
                FrameworkEventSource.Log.ThreadPoolEnqueueWorkObject(workItem);

            highPriorityWorkItems.Enqueue(workItem);

            ThreadPool.EnsureWorkerRequested();
        }

        internal static void TransferAllLocalWorkItemsToHighPriorityGlobalQueue()
        {
            // If there's no local queue, there's nothing to transfer.
            if (ThreadPoolWorkQueueThreadLocals.threadLocals is ThreadPoolWorkQueueThreadLocals tl)
            {
                TransferAllLocalWorkItemsToHighPriorityGlobalQueue(tl);
            }
        }

        internal static void TransferAllLocalWorkItemsToHighPriorityGlobalQueue(ThreadPoolWorkQueueThreadLocals tl)
        {
            // Pop each work item off the local queue and push it onto the global. This is a
            // bounded loop as no other thread is allowed to push into this thread's queue.
            ThreadPoolWorkQueue queue = ThreadPool.s_workQueue;
            bool ensureWorkerRequest = false;
            while (tl.workStealingQueue.LocalPop() is object workItem)
            {
                // A work item had been removed temporarily and other threads may have missed stealing it, so ensure that
                // there will be a thread request
                ensureWorkerRequest = true;

                // If there's an unexpected exception here that happens to get handled, the lost work item, or missing thread
                // request, etc., may lead to other issues. A fail-fast or try-finally here could reduce the effect of such
                // uncommon issues to various degrees, but it's also uncommon to check for unexpected exceptions.
                try
                {
                    queue.highPriorityWorkItems.Enqueue(workItem);
                }
                catch (OutOfMemoryException)
                {
                    // This is not expected to throw under normal circumstances
                    tl.workStealingQueue.LocalPush(workItem);

                    break;
                }
            }

            if (ensureWorkerRequest)
            {
                ThreadPool.EnsureWorkerRequested();
            }
        }

        internal static bool LocalFindAndPop(object callback)
        {
            ThreadPoolWorkQueueThreadLocals? tl = ThreadPoolWorkQueueThreadLocals.threadLocals;
            return tl != null && tl.workStealingQueue.LocalFindAndPop(callback);
        }

        public object? Dequeue(ThreadPoolWorkQueueThreadLocals tl, ref bool missedSteal)
        {
            object? workItem;
            WorkStealingQueue localWsq = tl.workStealingQueue;

            if (s_runNextEnabled)
            {
                bool hadPushedRunNext = tl.pushedRunNext;
                if (hadPushedRunNext)
                {
                    tl.pushedRunNext = false;
                }

                // Fairness: periodically poll global/high-priority queues (every 64 dispatches) and cap consecutive
                // run-next pops so a tight continuation chain cannot starve global or local-array work items.
                bool forceFairPoll = ((++tl.dispatchTick & GlobalQueueCheckMask) == 0) ||
                    (tl.consecutiveRunNextCount >= MaxConsecutiveRunNext);

                if (forceFairPoll)
                {
                    tl.consecutiveRunNextCount = 0;
                    if (TryDequeueGlobal(tl, out workItem))
                    {
                        // If we still have a run-next item while switching to global work, expose it so another
                        // worker can steal it if the global item takes a long time.
                        if (localWsq.HasRunNext)
                        {
                            localWsq.ExposeRunNext();
                        }
                        return workItem;
                    }

                    workItem = localWsq.LocalPopArray();
                    if (workItem != null)
                    {
                        return workItem;
                    }
                }

                // Fast path: check run-next slot first.
                workItem = localWsq.TakeRunNext();
                if (workItem != null)
                {
                    tl.consecutiveRunNextCount++;
                    return workItem;
                }

                // If we pushed into run-next during the previous work item and it's already gone, another thread
                // stole it (meaning our work item ran long or blocked). Skip deferring for the next few enqueues.
                if (hadPushedRunNext)
                {
                    tl.deferSkipCount = AdaptiveDeferSkipCount;
                }

                tl.consecutiveRunNextCount = 0;

                workItem = localWsq.LocalPopArray();
                if (workItem != null)
                {
                    return workItem;
                }

                if (!forceFairPoll && TryDequeueGlobal(tl, out workItem))
                {
                    return workItem;
                }
            }
            else
            {
                // Check for local work items
                workItem = localWsq.LocalPop();
                if (workItem != null)
                {
                    return workItem;
                }

                if (TryDequeueGlobal(tl, out workItem))
                {
                    return workItem;
                }
            }

            // Try to steal from other threads' local work items
            {
                uint randomValue = tl.random.NextUInt32();
                WorkStealingQueue[] queues = WorkStealingQueueList.Queues;
                int c = queues.Length;
                Debug.Assert(c > 0, "There must at least be a queue for this thread.");
                int maxIndex = c - 1;
                for (int i = (int)(randomValue % (uint)c); c > 0; i = i < maxIndex ? i + 1 : 0, c--)
                {
                    WorkStealingQueue otherQueue = queues[i];
                    if (otherQueue != localWsq && otherQueue.CanSteal)
                    {
                        workItem = otherQueue.TrySteal(ref missedSteal, tl);
                        if (workItem != null)
                        {
                            return workItem;
                        }
                    }
                }
            }

            return null;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryDequeueGlobal(ThreadPoolWorkQueueThreadLocals tl, [MaybeNullWhen(false)] out object workItem)
        {
            // Check for high-priority work items
            if (tl.isProcessingHighPriorityWorkItems)
            {
                if (highPriorityWorkItems.TryDequeue(out workItem))
                {
                    return true;
                }

                tl.isProcessingHighPriorityWorkItems = false;
            }
#if FEATURE_MULTITHREADING
            else if (!highPriorityWorkItems.IsEmpty &&
#else
            else if (highPriorityWorkItems.Count == 0 &&
#endif
                TryStartProcessingHighPriorityWorkItemsAndDequeue(tl, out workItem))
            {
                return true;
            }

            // Check for work items from the assigned global queue
            if (s_assignableWorkItemQueueCount > 0 && tl.assignedGlobalWorkItemQueue.TryDequeue(out workItem))
            {
                return true;
            }

            // Check for work items from the global queue
            if (workItems.TryDequeue(out workItem))
            {
                return true;
            }

            // Check for work items in other assignable global queues
            if (s_assignableWorkItemQueueCount > 0)
            {
                uint randomValue = tl.random.NextUInt32();
                int queueIndex = tl.queueIndex;
                int c = s_assignableWorkItemQueueCount;
                int maxIndex = c - 1;
                for (int i = (int)(randomValue % (uint)c); c > 0; i = i < maxIndex ? i + 1 : 0, c--)
                {
                    if (i != queueIndex && _assignableWorkItemQueues[i].TryDequeue(out workItem))
                    {
                        return true;
                    }
                }
            }

#if CORECLR
            // Check for low-priority work items
            if (s_prioritizationExperiment && lowPriorityWorkItems.TryDequeue(out workItem))
            {
                return true;
            }
#endif

            workItem = null;
            return false;
        }

        private bool HasVisibleWork(ThreadPoolWorkQueueThreadLocals tl)
        {
            if (tl.workStealingQueue.CanSteal || !IsEmpty(highPriorityWorkItems) || !IsEmpty(workItems))
            {
                return true;
            }

#if CORECLR
            if (s_prioritizationExperiment && !IsEmpty(lowPriorityWorkItems))
            {
                return true;
            }
#endif

            foreach (WorkQueue queue in _assignableWorkItemQueues)
            {
                if (!IsEmpty(queue))
                {
                    return true;
                }
            }

            return false;

#if FEATURE_MULTITHREADING
            static bool IsEmpty(WorkQueue queue) => queue.IsEmpty;
#else
            static bool IsEmpty(WorkQueue queue) => queue.Count == 0;
#endif
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private bool TryStartProcessingHighPriorityWorkItemsAndDequeue(
            ThreadPoolWorkQueueThreadLocals tl,
            [MaybeNullWhen(false)] out object workItem)
        {
            Debug.Assert(!tl.isProcessingHighPriorityWorkItems);

            if (!highPriorityWorkItems.TryDequeue(out workItem))
            {
                return false;
            }

            tl.isProcessingHighPriorityWorkItems = true;
            return true;
        }

        public static long LocalCount
        {
            get
            {
                long count = 0;
                foreach (WorkStealingQueue workStealingQueue in WorkStealingQueueList.Queues)
                {
                    count += workStealingQueue.Count;
                }
                return count;
            }
        }

        public long GlobalCount
        {
            get
            {
                long count = (long)highPriorityWorkItems.Count + workItems.Count;
#if CORECLR
                if (s_prioritizationExperiment)
                {
                    count += lowPriorityWorkItems.Count;
                }
#endif

                for (int i = 0; i < s_assignableWorkItemQueueCount; i++)
                {
                    count += _assignableWorkItemQueues[i].Count;
                }

                return count;
            }
        }

        // Time in ms for which ThreadPoolWorkQueue.Dispatch keeps executing normal work items before either returning from
        // Dispatch (if YieldFromDispatchLoop is true), or performing periodic activities
        public const uint DispatchQuantumMs = 30;

        public enum DispatchResult
        {
            Spurious = 0,   // the thread was invited, but there was no work in the queue.
            Regular = 1,   // this thread did as much work as was available or its quantum expired.
            ShouldStop = 2, // this thread stopped working early.
        }

        /// <summary>
        /// Dispatches work items to this thread.
        /// </summary>
        internal static DispatchResult Dispatch()
        {
            ThreadPoolWorkQueue workQueue = ThreadPool.s_workQueue;
            ThreadPoolWorkQueueThreadLocals tl = workQueue.GetOrCreateThreadLocals();

            if (s_assignableWorkItemQueueCount > 0)
            {
                workQueue.AssignWorkItemQueue(tl);
            }

            bool missedSteal = false;
            object? workItem = workQueue.Dequeue(tl, ref missedSteal);
            if (workItem == null)
            {
                if (s_assignableWorkItemQueueCount > 0)
                {
                    workQueue.UnassignWorkItemQueue(tl);
                }

                // Missing a steal means there may be an item that we were unable to get.
                // Effectively, we failed to fulfill our promise to check the queues for work.
                // We need to make sure someone will do another pass.
                if (missedSteal)
                {
                    ThreadPool.EnsureWorkerRequested();
                }

                // The thread found no work.
                return DispatchResult.Spurious;
            }


            // The workitems that are currently in the queues could have asked only for one worker.
            // We are going to process a workitem, which may take unknown time or even block.
            // In a worst case the current workitem will indirectly depend on progress of other
            // items and that would lead to a deadlock if no one else checks the queue.
            // We must ensure at least one more worker is coming if the queue is not empty.
            //
            // When worker requests may be deferred, only request a worker if there is visible work left in this thread's
            // queue or the global queues. Work left in other threads' local queues is either going to be run by the
            // owning thread when its current work item returns, or picked up by stalled work detection.
            if (!s_lazyDispatchRequest || missedSteal || workQueue.HasVisibleWork(tl))
            {
                ThreadPool.EnsureWorkerRequested();
            }

            //
            // After this point, this method is no longer responsible for ensuring thread requests except for missed steals
            //

            // Has the desire for logging changed since the last time we entered?
            workQueue.RefreshLoggingEnabled();

            ThreadInt64PersistentCounter.ThreadLocalNode? threadLocalCompletionCountNode = tl.threadLocalCompletionCountNode;
            Thread currentThread = tl.currentThread;

            // Start on clean ExecutionContext and SynchronizationContext
            currentThread._executionContext = null;
            currentThread._synchronizationContext = null;

            //
            // Save the start time
            //
            int startTickCount = Environment.TickCount;
            WorkStealingQueue localWsq = tl.workStealingQueue;

            //
            // Loop until our quantum expires or there is no work.
            //
            while (true)
            {
                if (workItem == null)
                {
                    if (s_runNextEnabled &&
                        (((tl.dispatchTick + 1) & GlobalQueueCheckMask) != 0) &&
                        tl.consecutiveRunNextCount < MaxConsecutiveRunNext)
                    {
                        workItem = localWsq.TakeRunNext();
                        if (workItem != null)
                        {
                            tl.dispatchTick++;
                            tl.pushedRunNext = false;
                            tl.consecutiveRunNextCount++;
                            goto HaveWorkItem;
                        }
                    }

                    missedSteal = false;
                    workItem = workQueue.Dequeue(tl, ref missedSteal);

                    if (workItem == null)
                    {
                        if (s_assignableWorkItemQueueCount > 0)
                        {
                            workQueue.UnassignWorkItemQueue(tl);
                        }

                        //
                        // No work.
                        // If we missed a steal, though, there may be more work in the queue.
                        // Instead of looping around and trying again, we'll just request another thread.  Hopefully the thread
                        // that owns the contended work-stealing queue will pick up its own workitems in the meantime,
                        // which will be more efficient than this thread doing it anyway.
                        //
                        if (missedSteal)
                        {
                            ThreadPool.EnsureWorkerRequested();
                        }

                        return DispatchResult.Regular;
                    }
                }

            HaveWorkItem:
                if (workQueue._loggingEnabled && FrameworkEventSource.Log.IsEnabled())
                {
                    FrameworkEventSource.Log.ThreadPoolDequeueWorkObject(workItem);
                }

                //
                // Execute the workitem outside of any finally blocks, so that it can be aborted if needed.
                //
#if FEATURE_OBJCMARSHAL
                if (AutoreleasePool.EnableAutoreleasePool)
                {
                    DispatchItemWithAutoreleasePool(workItem, currentThread);
                }
                else
#endif
#pragma warning disable CS0162 // Unreachable code detected. EnableWorkerTracking may be a constant in some runtimes.
                if (ThreadPool.EnableWorkerTracking)
                {
                    DispatchWorkItemWithWorkerTracking(workItem, currentThread);
                }
                else
                {
                    DispatchWorkItem(workItem, currentThread);
                }
#pragma warning restore CS0162

                // Release refs
                workItem = null;

                // Return to clean ExecutionContext and SynchronizationContext. This may call user code (AsyncLocal value
                // change notifications).
                ExecutionContext.ResetThreadPoolThread(currentThread);

                // Reset thread state after all user code for the work item has completed
                currentThread.ResetThreadPoolThread();

                // Fast-path amortization for consecutive run-next hops: avoid calling Environment.TickCount
                // (a vDSO/syscall on Unix) and reading shared ThreadCounts on every tiny continuation hop.
                // Any non-run-next item, stolen/long item (which resets consecutiveRunNextCount to 0), or every
                // 16th consecutive run-next item performs the full NotifyWorkItemComplete and quantum check.
                if (s_deferWorkerRequests && (tl.consecutiveRunNextCount & 15) != 0 && threadLocalCompletionCountNode is not null)
                {
                    threadLocalCompletionCountNode.Increment();
                    continue;
                }

                //
                // Notify the VM that we executed this workitem.  This is also our opportunity to ask whether Hill Climbing wants
                // us to return the thread to the pool or not.
                //
                int currentTickCount = Environment.TickCount;
                if (!ThreadPool.NotifyWorkItemComplete(threadLocalCompletionCountNode!, currentTickCount))
                {
                    // This thread is being parked and may remain inactive for a while. Transfer any thread-local work items
                    // to ensure that they would not be heavily delayed. Tell the caller that this thread was requested to stop
                    // processing work items.
                    ThreadPoolWorkQueue.TransferAllLocalWorkItemsToHighPriorityGlobalQueue(tl);
                    tl.isProcessingHighPriorityWorkItems = false;
                    if (s_assignableWorkItemQueueCount > 0)
                    {
                        workQueue.UnassignWorkItemQueue(tl);
                    }

                    return DispatchResult.ShouldStop;
                }

                // Check if the dispatch quantum has expired
                if ((uint)(currentTickCount - startTickCount) < DispatchQuantumMs)
                {
                    continue;
                }

                // The quantum expired, do any necessary periodic activities

                if (ThreadPool.YieldFromDispatchLoop(currentTickCount))
                {
                    // The runtime-specific thread pool implementation requires the Dispatch loop to return to the VM
                    // periodically to let it perform its own work
                    tl.isProcessingHighPriorityWorkItems = false;
                    if (s_assignableWorkItemQueueCount > 0)
                    {
                        workQueue.UnassignWorkItemQueue(tl);
                    }
                    return DispatchResult.Regular;
                }

                if (s_assignableWorkItemQueueCount > 0)
                {
                    // Due to hill climbing, over time arbitrary worker threads may stop working and eventually unbalance the
                    // queue assignments. Periodically try to reassign a queue to keep the assigned queues busy.
                    // The queue itself was already assigned when this Dispatch call started.
                    workQueue.TryReassignWorkItemQueue(tl);
                }

                // This method will continue to dispatch work items. Refresh the start tick count for the next dispatch
                // quantum and do some periodic activities.
                startTickCount = currentTickCount;

                // Periodically refresh whether logging is enabled
                workQueue.RefreshLoggingEnabled();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DispatchWorkItemWithWorkerTracking(object workItem, Thread currentThread)
        {
            Debug.Assert(ThreadPool.EnableWorkerTracking);
            Debug.Assert(currentThread == Thread.CurrentThread);

            bool reportedStatus = false;
            try
            {
                ThreadPool.ReportThreadStatus(isWorking: true);
                reportedStatus = true;
                DispatchWorkItem(workItem, currentThread);
            }
            finally
            {
                if (reportedStatus)
                    ThreadPool.ReportThreadStatus(isWorking: false);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void DispatchWorkItem(object workItem, Thread currentThread)
        {
            if (workItem is Task task)
            {
                // Task workitems catch their exceptions for later observation
                // We do not need to pass unhandled ones to ExceptionHandling.s_handler
                task.ExecuteDirectly(currentThread);
            }
            else
            {
                Debug.Assert(workItem is IThreadPoolWorkItem);
                try
                {
                    Unsafe.As<IThreadPoolWorkItem>(workItem).Execute();
                }
                catch (Exception ex) when (ExceptionHandling.IsHandledByGlobalHandler(ex))
                {
                    // the handler returned "true" means the exception is now "handled" and we should continue.
                }
            }
        }
    }

    // Holds a WorkStealingQueue, and removes it from the list when this object is no longer referenced.
    internal sealed class ThreadPoolWorkQueueThreadLocals
    {
        [ThreadStatic]
        public static ThreadPoolWorkQueueThreadLocals? threadLocals;

        public bool isProcessingHighPriorityWorkItems;
        public bool pushedRunNext;
        public int deferSkipCount;
        public int consecutiveRunNextCount;
        public int dispatchTick;
        public ThreadPoolWorkQueue.WorkStealingQueue? lastSeenRunNextQueue;
        public int lastSeenRunNextEpoch;
        public long lastSeenRunNextTimestamp;
        public int queueIndex;
        public WorkQueue assignedGlobalWorkItemQueue;
        public readonly ThreadPoolWorkQueue workQueue;
        public readonly ThreadPoolWorkQueue.WorkStealingQueue workStealingQueue;
        public readonly Thread currentThread;
        public readonly ThreadInt64PersistentCounter.ThreadLocalNode? threadLocalCompletionCountNode;
        public readonly Random.XoshiroImpl random = new Random.XoshiroImpl();

        public ThreadPoolWorkQueueThreadLocals(ThreadPoolWorkQueue tpq)
        {
            assignedGlobalWorkItemQueue = tpq.workItems;
            queueIndex = -1;
            workQueue = tpq;
            workStealingQueue = new ThreadPoolWorkQueue.WorkStealingQueue();
            ThreadPoolWorkQueue.WorkStealingQueueList.Add(workStealingQueue);
            currentThread = Thread.CurrentThread;
            threadLocalCompletionCountNode = ThreadPool.GetOrCreateThreadLocalCompletionCountNode();
        }


        ~ThreadPoolWorkQueueThreadLocals()
        {
            // Transfer any pending workitems into the global queue so that they will be executed by another thread
            if (null != workStealingQueue)
            {
                ThreadPoolWorkQueue.TransferAllLocalWorkItemsToHighPriorityGlobalQueue(this);
                ThreadPoolWorkQueue.WorkStealingQueueList.Remove(workStealingQueue);
            }
        }
    }

    public delegate void WaitCallback(object? state);

    public delegate void WaitOrTimerCallback(object? state, bool timedOut);  // signaled or timed out

    internal abstract class QueueUserWorkItemCallbackBase : IThreadPoolWorkItem
    {
#if DEBUG
        private bool _executed;

        ~QueueUserWorkItemCallbackBase()
        {
            Interlocked.MemoryBarrier(); // ensure that an old cached value is not read below
            Debug.Assert(_executed, "A QueueUserWorkItemCallback was never called!");
        }
#endif

        public virtual void Execute()
        {
#if DEBUG
            GC.SuppressFinalize(this);
            Debug.Assert(!Interlocked.Exchange(ref _executed, true), "A QueueUserWorkItemCallback was called twice!");
#endif
        }
    }

    internal sealed class QueueUserWorkItemCallback : QueueUserWorkItemCallbackBase
    {
        private WaitCallback? _callback; // SOS's ThreadPool command depends on this name
        private readonly object? _state;
        private readonly ExecutionContext _context;

        private static readonly Action<QueueUserWorkItemCallback> s_executionContextShim = quwi =>
        {
            Debug.Assert(quwi._callback != null);
            WaitCallback callback = quwi._callback;
            quwi._callback = null;

            callback(quwi._state);
        };

        internal QueueUserWorkItemCallback(WaitCallback callback, object? state, ExecutionContext context)
        {
            Debug.Assert(context != null);

            _callback = callback;
            _state = state;
            _context = context;
        }

        public override void Execute()
        {
            base.Execute();

            ExecutionContext.RunForThreadPoolUnsafe(_context, s_executionContextShim, this);
        }
    }

    internal sealed class QueueUserWorkItemCallback<TState> : QueueUserWorkItemCallbackBase
    {
        private Action<TState>? _callback; // SOS's ThreadPool command depends on this name
        private readonly TState _state;
        private readonly ExecutionContext _context;

        internal QueueUserWorkItemCallback(Action<TState> callback, TState state, ExecutionContext context)
        {
            Debug.Assert(callback != null);

            _callback = callback;
            _state = state;
            _context = context;
        }

        public override void Execute()
        {
            base.Execute();

            Debug.Assert(_callback != null);
            Action<TState> callback = _callback;
            _callback = null;

            ExecutionContext.RunForThreadPoolUnsafe(_context, callback, in _state);
        }
    }

    internal sealed class QueueUserWorkItemCallbackDefaultContext : QueueUserWorkItemCallbackBase
    {
        private WaitCallback? _callback; // SOS's ThreadPool command depends on this name
        private readonly object? _state;

        internal QueueUserWorkItemCallbackDefaultContext(WaitCallback callback, object? state)
        {
            Debug.Assert(callback != null);

            _callback = callback;
            _state = state;
        }

        public override void Execute()
        {
            ExecutionContext.CheckThreadPoolAndContextsAreDefault();
            base.Execute();

            Debug.Assert(_callback != null);
            WaitCallback callback = _callback;
            _callback = null;

            callback(_state);

            // ThreadPoolWorkQueue.Dispatch will handle notifications and reset EC and SyncCtx back to default
        }
    }

    internal sealed class QueueUserWorkItemCallbackDefaultContext<TState> : QueueUserWorkItemCallbackBase
    {
        private Action<TState>? _callback; // SOS's ThreadPool command depends on this name
        private readonly TState _state;

        internal QueueUserWorkItemCallbackDefaultContext(Action<TState> callback, TState state)
        {
            Debug.Assert(callback != null);

            _callback = callback;
            _state = state;
        }

        public override void Execute()
        {
            ExecutionContext.CheckThreadPoolAndContextsAreDefault();
            base.Execute();

            Debug.Assert(_callback != null);
            Action<TState> callback = _callback;
            _callback = null;

            callback(_state);

            // ThreadPoolWorkQueue.Dispatch will handle notifications and reset EC and SyncCtx back to default
        }
    }

    internal sealed class _ThreadPoolWaitOrTimerCallback
    {
        private readonly WaitOrTimerCallback _waitOrTimerCallback;
        private readonly ExecutionContext? _executionContext;
        private readonly object? _state;
        private static readonly ContextCallback _ccbt = new ContextCallback(WaitOrTimerCallback_Context_t);
        private static readonly ContextCallback _ccbf = new ContextCallback(WaitOrTimerCallback_Context_f);

        internal _ThreadPoolWaitOrTimerCallback(WaitOrTimerCallback waitOrTimerCallback, object? state, bool flowExecutionContext)
        {
            _waitOrTimerCallback = waitOrTimerCallback;
            _state = state;

            if (flowExecutionContext)
            {
                // capture the exection context
                _executionContext = ExecutionContext.Capture();
            }
        }

        private static void WaitOrTimerCallback_Context_t(object? state) =>
            WaitOrTimerCallback_Context(state, timedOut: true);

        private static void WaitOrTimerCallback_Context_f(object? state) =>
            WaitOrTimerCallback_Context(state, timedOut: false);

        private static void WaitOrTimerCallback_Context(object? state, bool timedOut)
        {
            _ThreadPoolWaitOrTimerCallback helper = (_ThreadPoolWaitOrTimerCallback)state!;
            helper._waitOrTimerCallback(helper._state, timedOut);
        }

        // call back helper
        internal static void PerformWaitOrTimerCallback(_ThreadPoolWaitOrTimerCallback helper, bool timedOut)
        {
            Debug.Assert(helper != null, "Null state passed to PerformWaitOrTimerCallback!");
            // call directly if it is an unsafe call OR EC flow is suppressed
            ExecutionContext? context = helper._executionContext;
            if (context == null)
            {
                WaitOrTimerCallback callback = helper._waitOrTimerCallback;
                callback(helper._state, timedOut);
            }
            else
            {
                ExecutionContext.Run(context, timedOut ? _ccbt : _ccbf, helper);
            }
        }
    }

    public static partial class ThreadPool
    {
        internal const string WorkerThreadName = ".NET TP Worker";

        internal static readonly ThreadPoolWorkQueue s_workQueue = new ThreadPoolWorkQueue();

        /// <summary>Shim used to invoke <see cref="IAsyncStateMachineBox.MoveNext"/> of the supplied <see cref="IAsyncStateMachineBox"/>.</summary>
        internal static readonly Action<object?> s_invokeAsyncStateMachineBox = static state =>
        {
            if (state is IAsyncStateMachineBox box)
            {
                box.MoveNext();
            }
            else
            {
                ThrowHelper.ThrowUnexpectedStateForKnownCallback(state);
            }
        };

        /// <summary>Shim used to invoke <see cref="Task.ExecuteDirectly"/> of a supplied <see cref="Task"/>.</summary>
        internal static readonly Action<object?> s_dispatchRuntimeAsyncContinuationsCallback = static state =>
        {
            if (state is Task t)
            {
                t.ExecuteDirectly(null);
            }
            else
            {
                ThrowHelper.ThrowUnexpectedStateForKnownCallback(state);
            }
        };

        internal static bool EnableWorkerTracking => IsWorkerTrackingEnabledInConfig && EventSource.IsSupported;

#if !FEATURE_WASM_MANAGED_THREADS
        [UnsupportedOSPlatform("browser")]
#endif
        [CLSCompliant(false)]
        public static RegisteredWaitHandle RegisterWaitForSingleObject(
             WaitHandle waitObject,
             WaitOrTimerCallback callBack,
             object? state,
             uint millisecondsTimeOutInterval,
             bool executeOnlyOnce    // NOTE: we do not allow other options that allow the callback to be queued as an APC
             )
        {
            if (millisecondsTimeOutInterval > (uint)int.MaxValue && millisecondsTimeOutInterval != uint.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(millisecondsTimeOutInterval), SR.ArgumentOutOfRange_LessEqualToIntegerMaxVal);

#if !FEATURE_MULTITHREADING
            throw new PlatformNotSupportedException();
#else
            return RegisterWaitForSingleObject(waitObject, callBack, state, millisecondsTimeOutInterval, executeOnlyOnce, true);
#endif
        }

#if !FEATURE_WASM_MANAGED_THREADS
        [UnsupportedOSPlatform("browser")]
#endif
        [CLSCompliant(false)]
        public static RegisteredWaitHandle UnsafeRegisterWaitForSingleObject(
             WaitHandle waitObject,
             WaitOrTimerCallback callBack,
             object? state,
             uint millisecondsTimeOutInterval,
             bool executeOnlyOnce    // NOTE: we do not allow other options that allow the callback to be queued as an APC
             )
        {
            if (millisecondsTimeOutInterval > (uint)int.MaxValue && millisecondsTimeOutInterval != uint.MaxValue)
                throw new ArgumentOutOfRangeException(nameof(millisecondsTimeOutInterval), SR.ArgumentOutOfRange_NeedNonNegOrNegative1);

#if !FEATURE_MULTITHREADING
            throw new PlatformNotSupportedException();
#else
            return RegisterWaitForSingleObject(waitObject, callBack, state, millisecondsTimeOutInterval, executeOnlyOnce, false);
#endif
        }

#if !FEATURE_WASM_MANAGED_THREADS
        [UnsupportedOSPlatform("browser")]
#endif
        public static RegisteredWaitHandle RegisterWaitForSingleObject(
             WaitHandle waitObject,
             WaitOrTimerCallback callBack,
             object? state,
             int millisecondsTimeOutInterval,
             bool executeOnlyOnce    // NOTE: we do not allow other options that allow the callback to be queued as an APC
             )
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeOutInterval, -1);
#if !FEATURE_MULTITHREADING
            throw new PlatformNotSupportedException();
#else
            return RegisterWaitForSingleObject(waitObject, callBack, state, (uint)millisecondsTimeOutInterval, executeOnlyOnce, true);
#endif
        }

#if !FEATURE_WASM_MANAGED_THREADS
        [UnsupportedOSPlatform("browser")]
#endif
        public static RegisteredWaitHandle UnsafeRegisterWaitForSingleObject(
             WaitHandle waitObject,
             WaitOrTimerCallback callBack,
             object? state,
             int millisecondsTimeOutInterval,
             bool executeOnlyOnce    // NOTE: we do not allow other options that allow the callback to be queued as an APC
             )
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeOutInterval, -1);

            return RegisterWaitForSingleObject(waitObject, callBack, state, (uint)millisecondsTimeOutInterval, executeOnlyOnce, false);
        }

#if !FEATURE_WASM_MANAGED_THREADS
        [UnsupportedOSPlatform("browser")]
#endif
        public static RegisteredWaitHandle RegisterWaitForSingleObject(
            WaitHandle waitObject,
            WaitOrTimerCallback callBack,
            object? state,
            long millisecondsTimeOutInterval,
            bool executeOnlyOnce    // NOTE: we do not allow other options that allow the callback to be queued as an APC
        )
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeOutInterval, -1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(millisecondsTimeOutInterval, int.MaxValue);
#if !FEATURE_MULTITHREADING
            throw new PlatformNotSupportedException();
#else
            return RegisterWaitForSingleObject(waitObject, callBack, state, (uint)millisecondsTimeOutInterval, executeOnlyOnce, true);
#endif
        }

#if !FEATURE_WASM_MANAGED_THREADS
        [UnsupportedOSPlatform("browser")]
#endif
        public static RegisteredWaitHandle UnsafeRegisterWaitForSingleObject(
            WaitHandle waitObject,
            WaitOrTimerCallback callBack,
            object? state,
            long millisecondsTimeOutInterval,
            bool executeOnlyOnce    // NOTE: we do not allow other options that allow the callback to be queued as an APC
        )
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeOutInterval, -1);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(millisecondsTimeOutInterval, int.MaxValue);
#if !FEATURE_MULTITHREADING
            throw new PlatformNotSupportedException();
#else
            return RegisterWaitForSingleObject(waitObject, callBack, state, (uint)millisecondsTimeOutInterval, executeOnlyOnce, false);
#endif
        }

#if !FEATURE_WASM_MANAGED_THREADS
        [UnsupportedOSPlatform("browser")]
#endif
        public static RegisteredWaitHandle RegisterWaitForSingleObject(
                          WaitHandle waitObject,
                          WaitOrTimerCallback callBack,
                          object? state,
                          TimeSpan timeout,
                          bool executeOnlyOnce
                          )
        {
            long tm = (long)timeout.TotalMilliseconds;

            ArgumentOutOfRangeException.ThrowIfLessThan(tm, -1, nameof(timeout));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(tm, int.MaxValue, nameof(timeout));

#if !FEATURE_MULTITHREADING
            throw new PlatformNotSupportedException();
#else
            return RegisterWaitForSingleObject(waitObject, callBack, state, (uint)tm, executeOnlyOnce, true);
#endif
        }

#if !FEATURE_WASM_MANAGED_THREADS
        [UnsupportedOSPlatform("browser")]
#endif
        public static RegisteredWaitHandle UnsafeRegisterWaitForSingleObject(
                          WaitHandle waitObject,
                          WaitOrTimerCallback callBack,
                          object? state,
                          TimeSpan timeout,
                          bool executeOnlyOnce
                          )
        {
            long tm = (long)timeout.TotalMilliseconds;

            ArgumentOutOfRangeException.ThrowIfLessThan(tm, -1, nameof(timeout));
            ArgumentOutOfRangeException.ThrowIfGreaterThan(tm, int.MaxValue, nameof(timeout));
#if !FEATURE_MULTITHREADING
            throw new PlatformNotSupportedException();
#else
            return RegisterWaitForSingleObject(waitObject, callBack, state, (uint)tm, executeOnlyOnce, false);
#endif
        }

        public static bool QueueUserWorkItem(WaitCallback callBack) =>
            QueueUserWorkItem(callBack, null);

        public static bool QueueUserWorkItem(WaitCallback callBack, object? state)
        {
            if (callBack == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.callBack);
            }

            ExecutionContext? context = ExecutionContext.Capture();

            object tpcallBack = (context == null || context.IsDefault) ?
                new QueueUserWorkItemCallbackDefaultContext(callBack, state) :
                (object)new QueueUserWorkItemCallback(callBack, state, context);

            s_workQueue.Enqueue(tpcallBack, forceGlobal: true);

            return true;
        }

        public static bool QueueUserWorkItem<TState>(Action<TState> callBack, TState state, bool preferLocal)
        {
            if (callBack == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.callBack);
            }

            ExecutionContext? context = ExecutionContext.Capture();

            object tpcallBack = (context == null || context.IsDefault) ?
                new QueueUserWorkItemCallbackDefaultContext<TState>(callBack, state) :
                (object)new QueueUserWorkItemCallback<TState>(callBack, state, context);

            s_workQueue.Enqueue(tpcallBack, forceGlobal: !preferLocal);

            return true;
        }

        public static bool UnsafeQueueUserWorkItem<TState>(Action<TState> callBack, TState state, bool preferLocal)
        {
            if (callBack == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.callBack);
            }

            // If the callback is the runtime-provided invocation of an IAsyncStateMachineBox,
            // then we can queue the Task state directly to the ThreadPool instead of
            // wrapping it in a QueueUserWorkItemCallback.
            //
            // This occurs when user code queues its provided continuation to the ThreadPool;
            // internally we call UnsafeQueueUserWorkItemInternal directly for Tasks.
            if (ReferenceEquals(callBack, s_invokeAsyncStateMachineBox))
            {
                if (state is not IAsyncStateMachineBox)
                {
                    // The provided state must be the internal IAsyncStateMachineBox (Task) type
                    ThrowHelper.ThrowUnexpectedStateForKnownCallback(state);
                }

                UnsafeQueueUserWorkItemInternal((object)state, preferLocal);
                return true;
            }

            // Similarly, for runtime async, user code may call with the
            // runtime async callback directly.
            if (ReferenceEquals(callBack, s_dispatchRuntimeAsyncContinuationsCallback))
            {
                if (state is not Task)
                {
                    // The provided state must be the internal RuntimeAsyncTask (Task)
                    ThrowHelper.ThrowUnexpectedStateForKnownCallback(state);
                }

                UnsafeQueueUserWorkItemInternal((object)state, preferLocal);
                return true;
            }

            s_workQueue.Enqueue(
                new QueueUserWorkItemCallbackDefaultContext<TState>(callBack, state), forceGlobal: !preferLocal);

            return true;
        }

        public static bool UnsafeQueueUserWorkItem(WaitCallback callBack, object? state)
        {
            if (callBack == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.callBack);
            }

            object tpcallBack = new QueueUserWorkItemCallbackDefaultContext(callBack, state);

            s_workQueue.Enqueue(tpcallBack, forceGlobal: true);

            return true;
        }

        public static bool UnsafeQueueUserWorkItem(IThreadPoolWorkItem callBack, bool preferLocal)
        {
            if (callBack == null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.callBack);
            }
            if (callBack is Task)
            {
                // Prevent code from queueing a derived Task that also implements the interface,
                // as that would bypass Task.Start and its safety checks.
                ThrowHelper.ThrowArgumentOutOfRangeException(ExceptionArgument.callBack);
            }

            UnsafeQueueUserWorkItemInternal(callBack, preferLocal);
            return true;
        }

        internal static void UnsafeQueueUserWorkItemInternal(object callBack, bool preferLocal) =>
            s_workQueue.Enqueue(callBack, forceGlobal: !preferLocal);
        internal static void UnsafeQueueHighPriorityWorkItemInternal(IThreadPoolWorkItem callBack) =>
            s_workQueue.EnqueueAtHighPriority(callBack);

        // This method tries to take the target callback out of the current thread's queue.
        internal static bool TryPopCustomWorkItem(object workItem)
        {
            Debug.Assert(null != workItem);
            return ThreadPoolWorkQueue.LocalFindAndPop(workItem);
        }

        // Get all workitems.  Called by TaskScheduler in its debugger hooks.
        internal static IEnumerable<object> GetQueuedWorkItems()
        {
            // Enumerate high-priority queue
            foreach (object workItem in s_workQueue.highPriorityWorkItems)
            {
                yield return workItem;
            }

            // Enumerate assignable global queues
            foreach (WorkQueue queue in s_workQueue._assignableWorkItemQueues)
            {
                foreach (object workItem in queue)
                {
                    yield return workItem;
                }
            }

            // Enumerate global queue
            foreach (object workItem in s_workQueue.workItems)
            {
                yield return workItem;
            }

#if CORECLR
            if (ThreadPoolWorkQueue.s_prioritizationExperiment)
            {
                // Enumerate low-priority global queue
                foreach (object workItem in s_workQueue.lowPriorityWorkItems)
                {
                    yield return workItem;
                }
            }
#endif

            // Enumerate each local queue
            foreach (ThreadPoolWorkQueue.WorkStealingQueue wsq in ThreadPoolWorkQueue.WorkStealingQueueList.Queues)
            {
                if (wsq != null && wsq.m_array != null)
                {
                    object?[] items = wsq.m_array;
                    for (int i = 0; i < items.Length; i++)
                    {
                        object? item = items[i];
                        if (item != null)
                        {
                            yield return item;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Gets the number of work items that are currently queued to be processed.
        /// </summary>
        /// <remarks>
        /// For a thread pool implementation that may have different types of work items, the count includes all types that can
        /// be tracked, which may only be the user work items including tasks. Some implementations may also include queued
        /// timer and wait callbacks in the count. On Windows, the count is unlikely to include the number of pending IO
        /// completions, as they get posted directly to an IO completion port.
        /// </remarks>
        public static long PendingWorkItemCount
        {
            get
            {
                ThreadPoolWorkQueue workQueue = s_workQueue;
                return ThreadPoolWorkQueue.LocalCount + workQueue.GlobalCount;
            }
        }
    }
}
