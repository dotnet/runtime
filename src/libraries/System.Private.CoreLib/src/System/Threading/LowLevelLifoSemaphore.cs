// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Internal;

namespace System.Threading
{
    /// <summary>
    /// A LIFO semaphore.
    /// Waits on this semaphore are uninterruptible.
    /// </summary>
    internal sealed partial class LowLevelLifoSemaphore
    {
        // Spinning before parking is governed by three decoupled components:
        //
        // 1. Wake latency estimator (_wakeLatencyUsecScaled):
        //    Tracks an exponential moving average of the time from issuing an OS wake to the woken thread resuming execution
        //    (see RecordWakeLatency). Individual samples are clipped at MaxWakeLatencySampleUsec so scheduler preemptions or
        //    run-queue saturation do not distort the estimate of idle-core wake latency, independent of UnfairSemaphoreSpinLimit.
        //
        // 2. Spin duration controller (_dynamicSpinLimitScaled):
        //    Adapts the per-spin deadline within [SpinLowerLimitScaled, SpinUpperLimitScaled], bounded above by both the
        //    configured absolute ceiling (UnfairSemaphoreSpinLimit, default DefaultMaxSpinLimitUsec; 0 disables spinning) and
        //    SpinUpperLimitWakeFactor times the estimated wake latency (beyond which spinning costs more than parking and waking),
        //    and bounded below by max(MinSpinLimitUsec, W / 2^SpinLowerLimitWakeShift). Signal arrivals in the upper half of the
        //    active spin limit up to the cut-off step the estimate up by a fraction of the wake latency they would save; arrivals
        //    at or past the cut-off step it down by the same fraction of the wasted spin (see RecordSpinArrival). The first
        //    InitialSpinIterations iterations do not read the clock or yield; subsequent iterations yield and check the deadline.
        //
        // 3. Concurrent spinner cap (_spinnerCap):
        //    Limits how many threads spin simultaneously; threads registering beyond the cap immediately transition to parking
        //    without spinning. A refused thread acts as a trial for raising the cap: if an uncapped wake arrives before the
        //    current spin limit and its first dispatch finds work, the cap steps up by one spinner less the spin cost that catch
        //    would have incurred (see TrialCapStep). Conversely, a spin that times out or claims a signal whose dispatch finds
        //    no work steps the cap down by the wasted spin shared across the cap (see WastedSpinCapStep and RecordClaimOutcome).
        //
        // Times are represented in scaled microseconds (microseconds << UsecScaleShift) to preserve fractional steps.
        private const int UsecScaleShift = 3;

        // Wake latency estimator constants.
        private const int DefaultInitialWakeLatencyUsec = 35;
        private const int MaxWakeLatencySampleUsec = 64;
        private const int MaxWakeLatencySampleScaled = MaxWakeLatencySampleUsec << UsecScaleShift;
        private const int WakeLatencyAverageShift = 3;

        // Spin duration controller constants.
        private const int DefaultMaxSpinLimitUsec = 250;
        private const int MinSpinLimitUsec = 4;
        private const int MinSpinLimitScaled = MinSpinLimitUsec << UsecScaleShift;
        private const int SpinLowerLimitWakeShift = 2;
        private const int SpinUpperLimitWakeFactor = 4;
        private const int DynamicSpinLimitStepShift = 4;

        // The first iterations of a spin busy-wait without reading the clock or yielding: with exponential backoff,
        // 6 iterations spin-wait 63-120 units (~2-5 us, matching MinSpinLimitUsec) to catch in-flight hand-offs.
        private const int InitialSpinIterations = 6;

        // Spinner cap constants (fixed-point with SpinnerCapOne representing 1.0 spinner; 1/2^SpinnerCapStepShift spinner per W).
        private const int SpinnerCapShift = 16;
        private const int SpinnerCapOne = 1 << SpinnerCapShift;
        private const int SpinnerCapStepShift = 4;

        // The cooldown roughly serves as detection that the thread did not spend time being blocked.
        // If it woke in under 4 microseconds, it was likely a fast/trivial wake without blocking.
        private const int DefaultWakeCooldown = 4;

        private CacheLineSeparatedCounts _separated;

        // The absolute spin ceiling (UnfairSemaphoreSpinLimit) in scaled microseconds, at least 0.
        private readonly int _maxSpinLimitScaled;
        private readonly short _threadWakeCooldownUsec;
        private readonly Action _onWait;

        // Moving average of wake latency, adaptive spin duration, and fixed-point spinner cap (at least SpinnerCapOne).
        // Updated without locking; benign races only make an estimate slightly stale.
        private int _wakeLatencyUsecScaled;
        private int _dynamicSpinLimitScaled = MinSpinLimitScaled;
        private int _spinnerCap;

        // When we need to block threads we use a linked list of per-thread blockers.
        // When we need to wake a worker, we pop the topmost blocker and release it.
        private sealed class LifoBlockerNode
        {
            internal LifoBlockerNode? _next;
            internal LowLevelThreadBlocker _blocker = new LowLevelThreadBlocker();

            // Timestamp when WakeOneCore issued the wake for this node, or 0 if none.
            internal long _wakeIssuedTimestamp;

            // Timestamp when the preceding spin started or when the spinner cap refused spinning, or 0 if neither preceded parking.
            internal long _waitStartTimestamp;

            // True when _waitStartTimestamp records a spinner-cap refusal rather than a completed spin.
            internal bool _refusedByCap;

            // True if another waiter was pushed above this node before it was woken; LIFO wakes mean earlier signals went to the
            // newer waiter, so this node's wake time does not bound when the first signal arrived.
            internal bool _covered;

            // Positive spinner-cap trial step computed on wake for an uncovered cap refusal, or 0.
            internal int _capStep;

            ~LifoBlockerNode()
            {
                _blocker.Dispose();
            }
        }

        [ThreadStatic]
        private static LifoBlockerNode? t_blockerNode;

        private readonly LowLevelLock _blockerStackLock = new LowLevelLock();
        private LifoBlockerNode? _blockerStack;

        // Sometimes due to races we may see nonzero waiter count, but no blockers to wake.
        // That happens if threads that added themselves to waiter count, have not yet blocked themselves.
        // In such case we increment _racingUnblocks and the waiter will simply
        // decrement the counter and return without blocking.
        private int _racingUnblocks;

        // If a _blockerStackLock is locked by other thread, like someone is inserting itself into blocker list,
        // we cannot proceed with a wake, but we do not want to wait while releasing, thus we do it in two-stages:
        // - we register an intent to wake, then
        // - try waking and if _blockerStackLock is locked the waking becomes
        //   a responsibility of the thread that holds the lock.
        // The main goal here is that the threads who release other threads do not get themselves blocked as
        // the releasers are the hot threads that do the actual work (as opposed to threads who are parking/unparking).
        private int _pendingWake;

        public LowLevelLifoSemaphore(Action onWait)
        {
            _separated = default;
            _onWait = onWait;

            short maxSpinLimitUsec = AppContextConfigHelper.GetInt16ComPlusOrDotNetConfig(
                "System.Threading.ThreadPool.UnfairSemaphoreSpinLimit",
                "ThreadPool_UnfairSemaphoreSpinLimit",
                DefaultMaxSpinLimitUsec,
                false);
            _maxSpinLimitScaled = Math.Max(0, (int)maxSpinLimitUsec) << UsecScaleShift;

            _wakeLatencyUsecScaled = DefaultInitialWakeLatencyUsec << UsecScaleShift;

            _threadWakeCooldownUsec = AppContextConfigHelper.GetInt16ComPlusOrDotNetConfig(
                "System.Threading.ThreadPool.UnfairSemaphoreWakeCooldown",
                "ThreadPool_UnfairSemaphoreWakeCooldown",
                DefaultWakeCooldown,
                false);

            // The spinner cap starts at one spinner; the trials of the threads that it refuses raise it to what spinning is worth.
            _spinnerCap = SpinnerCapOne;
        }

        public bool Wait(int timeoutMs, out int claimCapStep)
        {
            Debug.Assert(timeoutMs >= -1);

            // Try one-shot acquire first
            Counts counts = _separated._counts;
            if (counts.SignalCount != 0)
            {
                Counts newCounts = counts;
                newCounts.DecrementSignalCount();
                Counts countsBeforeUpdate = _separated._counts.InterlockedCompareExchange(newCounts, counts);
                if (countsBeforeUpdate == counts)
                {
                    // we've consumed a signal
                    claimCapStep = 0;
                    return true;
                }
            }

            return WaitSlow(timeoutMs, out claimCapStep);
        }

        public bool WaitNoSpin(int timeoutMs)
        {
            if (timeoutMs == 0)
            {
                return false;
            }

            Counts counts = _separated._counts.InterlockedIncrementWaiterCount();

            // If there are pending signals, we may end in a condition that requires
            // waking a waiter.
            // Perhaps the current thread will be such waiter, but we should still
            // go through wait/wake routine (vs. just claiming the signal) as the
            // caller wants to park the thread.
            MaybeWakeWaiter(counts);

            return WaitAsWaiter(timeoutMs, waitStartTimestamp: 0, refusedByCap: false, out _);
        }

        // If we have signals and have waiters, we need to make sure at least one is waking.
        // We wake one waiter at a time. If it finds a signal it will wake another worker, unless other workers consume
        // the additional signals first.

        // It is generally unusual to have > 1 signal. That only happens when the count of desired workers had a forced change.
        // In any case, we would prefer that extra signals be consumed by active workers, but must guarantee that signals
        // are consumed eventually thus we release waiters one by one.
        //
        // A spinning thread claims a signal within a few microseconds, so a waiter is woken only for the signals beyond one per
        // spinner. A spinner that stops spinning claims a signal or becomes a waiter in the same update, so the signals it was
        // counted for are not left without a wake.
        private static bool HasWaitersToWake(Counts counts) =>
            counts.CountOfWaitersSignaledToWake == 0 &&
            counts.SignalCount > counts.SpinnerCount &&
            counts.WaiterCount > 0;

        private void MaybeWakeWaiter(Counts counts)
        {
            if (!HasWaitersToWake(counts))
            {
                // No waiters to wake. This is the most common case.
                return;
            }

            MaybeWakeWaiterSlow(counts);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void MaybeWakeWaiterSlow(Counts counts)
        {
            Debug.Assert(HasWaitersToWake(counts));

            uint collisionCount = 0;
            do
            {
                Counts newCounts = counts;
                newCounts.AddCountOfWaitersSignaledToWake(1);
                Debug.Assert(newCounts.CountOfWaitersSignaledToWake == 1);
                Counts countsBeforeUpdate = _separated._counts.InterlockedCompareExchange(newCounts, counts);
                if (countsBeforeUpdate == counts)
                {
                    WakeOne();
                    break;
                }

                if (!HasWaitersToWake(countsBeforeUpdate))
                    break;

                // CAS collision, but still have waiters to wake, try again.
                Backoff.Exponential(collisionCount++);
                counts = _separated._counts.ReadAtomic();
            }
            while (HasWaitersToWake(counts));
        }

        private bool WaitAsWaiter(int timeoutMs, long waitStartTimestamp, bool refusedByCap, out int claimCapStep)
        {
            Debug.Assert(timeoutMs > 0 || timeoutMs == -1);

            _onWait();

            while (true)
            {
                long waitStartTick = Stopwatch.GetTimestamp();

                // In the context of this semaphore the purpose of timeoutMs is just to age out
                // workers that have not been woken for very long time.
                // We do not need to reduce the timeout after spurious wakes as that will only result
                // in workers that are woken spuriously to eventually exit and be replaced by new workers.
                if (!Block(timeoutMs, waitStartTimestamp, refusedByCap, out claimCapStep))
                {
                    // Unregister the waiter, but do not decrement wake count, the thread did not observe a wake.
                    _separated._counts.InterlockedDecrementWaiterCount();
                    return false;
                }

                // A re-park after a spurious wake no longer directly follows the initial spin or cap refusal.
                waitStartTimestamp = 0;
                refusedByCap = false;

                // The thread could not obtain work for quite a while. We will require a 4 usec
                // cooldown before reintroducing the thread. The sleep/wake transition typically
                // takes care of the wait, but the blocker has fast wake paths and the underlying
                // OS API may have trivial/spinning wake paths as well and fast wakeups can happen
                // and are hard to avoid completely.
                // So, if a fast wake happened when parking was desired, we hold up the thread a bit
                // before releasing.
                long cooldown = Stopwatch.Frequency * _threadWakeCooldownUsec / 1000000;
                while (Stopwatch.GetTimestamp() - waitStartTick < cooldown)
                {
                    Thread.UninterruptibleSleep0();
                    Thread.SpinWait(1);
                }

                uint collisionCount = 0;
                while (true)
                {
                    Counts counts = _separated._counts;
                    Counts newCounts = counts;

                    Debug.Assert(counts.WaiterCount != 0);

                    // we consumed a wake, decrement the count
                    Debug.Assert(counts.CountOfWaitersSignaledToWake == 1);
                    newCounts.DecrementCountOfWaitersSignaledToWake();

                    // If there is a signal, try claiming it and stop waiting.
                    if (newCounts.SignalCount != 0)
                    {
                        newCounts.DecrementSignalCount();
                        newCounts.DecrementWaiterCount();
                    }

                    Counts countsBeforeUpdate = _separated._counts.InterlockedCompareExchange(newCounts, counts);
                    if (countsBeforeUpdate == counts)
                    {
                        if (counts.SignalCount != 0)
                        {
                            // success

                            // If there are remaining signals, wake another waiter to ensure signals are eventually consumed.
                            // In a saturated pool there may be little new semaphore traffic, and we'd otherwise keep
                            // sleeping workers counted as running for too long.
                            MaybeWakeWaiter(newCounts);
                            return true;
                        }

                        // We've consumed a wake, but there was no signal.
                        // The semaphore is unfair and spurious/stolen wakes can happen.
                        // We will have to wait again.
                        claimCapStep = 0;
                        break;
                    }

                    // CAS collision, try again.
                    Backoff.Exponential(collisionCount++);
                }
            }
        }

        public void Signal()
        {
            // Increment signal count. This enables one-shot acquire.
            Counts counts = _separated._counts.InterlockedIncrementSignalCount();
            MaybeWakeWaiter(counts);
        }

        private bool Block(int timeoutMs, long waitStartTimestamp, bool refusedByCap, out int claimCapStep)
        {
            Debug.Assert(timeoutMs >= -1);
            claimCapStep = 0;

            LifoBlockerNode? blockerNode = t_blockerNode;
            if (blockerNode is null)
            {
                try
                {
                    t_blockerNode = blockerNode = new LifoBlockerNode();
                }
                catch (OutOfMemoryException)
                {
                    // Treat OOM as a timeout.
                    // The thread will try to exit.
                    return false;
                }
            }

            _blockerStackLock.Acquire();
            if (_racingUnblocks != 0)
            {
                Debug.Assert(_blockerStack is null);
                Debug.Assert(_racingUnblocks > 0);
                _racingUnblocks--;
                blockerNode = null;
            }
            else
            {
                // Published under _blockerStackLock for the thread that pops this node in WakeOneCore.
                blockerNode._waitStartTimestamp = waitStartTimestamp;
                blockerNode._refusedByCap = refusedByCap;
                blockerNode._covered = false;
                if (_blockerStack is not null)
                {
                    _blockerStack._covered = true;
                }

                blockerNode._next = _blockerStack;
                _blockerStack = blockerNode;
            }

            _blockerStackLock.Release();

            // LowLevelLock release is a full fence thus ordinary read of _pendingWake is ok
            if (_pendingWake > 0)
                WakeOneCore();

            if (blockerNode is not null)
            {
#if TARGET_WINDOWS
                // Disable the priority boost that Windows would normally apply
                // when this thread is unblocked. The semaphore is used to park workers.
                // A transient priority boost on wake provides no benefit here and can
                // result in woken thread preempting already working threads.
                // GetCurrentThread() returns a pseudo-handle (-2) that is valid
                // only on the calling thread and does not need to be closed.
                Interop.Kernel32.SetThreadPriorityBoost(Interop.Kernel32.GetCurrentThread(), bDisablePriorityBoost: true);
#endif

                try
                {
                    while (!blockerNode._blocker.TimedWait(timeoutMs))
                    {
                        if (TryRemove(blockerNode))
                        {
                            return false;
                        }

                        // We timed out, but our waiter is already popped. Someone is waking
                        // our blocker. This is a very rare case.
                        // We can't leave or the wake could be lost, so let's wait again.
                        // The blocker is likely woken already, but give it some extra time,
                        // just so we do not keep coming here again.
                        timeoutMs = 10;
                    }

                    RecordWakeLatency(blockerNode);

                    claimCapStep = blockerNode._capStep;
                    blockerNode._capStep = 0;
                }
                finally
                {
#if TARGET_WINDOWS
                    // restore the default.
                    Interop.Kernel32.SetThreadPriorityBoost(Interop.Kernel32.GetCurrentThread(), bDisablePriorityBoost: false);
#endif
                }
            }

            return true;
        }

        private void WakeOne()
        {
            // Use Interlocked. This assignment must happen before trying to acquire the _blockerStackLock
            int origWake = Interlocked.Exchange(ref _pendingWake, 1);
            Debug.Assert(origWake == 0);
            WakeOneCore();
        }

        // Turn any pending wakes into actual thread wakes, but use TryAcquire to acquire the _blockerStackLock.
        // If someone acquires _blockerStackLock, it becomes its responsibility to check for pending wakes after
        // releasing and call here if needed.
        private void WakeOneCore()
        {
            while (true)
            {
                if (!_blockerStackLock.TryAcquire())
                {
                    // The lock holder will pick up _pendingWake on release.
                    // NOTE: both setting _pendingWake and releasing the lock are done via full fence atomic
                    // operations, thus the holder is guaranteed to observe the wake that it is blocking.
                    return;
                }

                if (_pendingWake == 0)
                {
                    _blockerStackLock.Release();

                    // Loop: handle any wakes that arrived while we were holding the lock
                    //       it is highly unlikely, but not impossible.
                    //
                    // LowLevelLock release is a full fence thus ordinary read of _pendingWake is ok
                    if (_pendingWake != 0)
                        continue;

                    // no pending wakes
                    return;
                }

                // We use only one pending wake at a time and this is the only place when we clear it.
                // We are also holding the _blockerStackLock and whoever we are unparking cannot acknowledge
                // the wake while we are holding the lock.
                // Until the wake is acknowledged _pendingWake cannot be changed by any thread except the current.
                // Therefore we can use an ordinary --
                Debug.Assert(_pendingWake == 1);
                _pendingWake--;

                LifoBlockerNode? top = _blockerStack;
                if (top is not null)
                {
                    _blockerStack = top._next;
                    top._next = null;
                }
                else
                {
                    _racingUnblocks++;
                    Debug.Assert(_racingUnblocks != ushort.MaxValue);
                }

                // No new wakes can be pended while we are holding the lock for the purpose of
                // clearing an existing pending wake.
                // Thus we do not check _pendingWake after releasing the lock in this case.
                Debug.Assert(_pendingWake == 0);
                _blockerStackLock.Release();

                if (top is not null)
                {
                    if (_maxSpinLimitScaled == 0)
                    {
                        top._blocker.WakeOne();
                    }
                    else
                    {
                        // Read pre-park fields and publish wake metadata before releasing the blocker, as the woken thread
                        // may immediately reuse the node for a subsequent park.
                        long now = Stopwatch.GetTimestamp();
                        long waitStart = top._waitStartTimestamp;
                        bool refusedByCap = top._refusedByCap;
                        bool covered = top._covered;

                        top._capStep = waitStart != 0 && refusedByCap && !covered ? TrialCapStep(now - waitStart) : 0;
                        top._wakeIssuedTimestamp = now;
                        top._blocker.WakeOne();

                        if (waitStart != 0 && !refusedByCap)
                        {
                            RecordSpinArrival(now - waitStart, covered);
                        }
                    }
                }

                return;
            }
        }

        // Used when waiter times out
        private bool TryRemove(LifoBlockerNode node)
        {
            bool removed = false;
            _blockerStackLock.Acquire();

            LifoBlockerNode? current = _blockerStack;
            if (current == node)
            {
                _blockerStack = node._next;
                node._next = null;
                removed = true;
            }
            else
            {
                while (current is not null)
                {
                    if (current._next == node)
                    {
                        current._next = node._next;
                        node._next = null;
                        removed = true;
                        break;
                    }

                    current = current._next;
                }
            }

            _blockerStackLock.Release();

            // LowLevelLock release is a full fence thus ordinary read of _pendingWake is ok
            if (_pendingWake > 0)
                WakeOneCore();

            return removed;
        }

        // --- Wake latency estimation ---

        // Updates the moving average of wake latency when a thread returns from an OS wake. Samples are clipped at
        // MaxWakeLatencySampleScaled so scheduler preemptions do not skew the estimate of idle-core wake cost.
        private void RecordWakeLatency(LifoBlockerNode node)
        {
            long issued = node._wakeIssuedTimestamp;
            if (issued == 0)
            {
                return;
            }

            node._wakeIssuedTimestamp = 0;

            int sampleScaled = Math.Min(ToScaledUsec(Stopwatch.GetTimestamp() - issued), MaxWakeLatencySampleScaled);
            int scaled = _wakeLatencyUsecScaled;
            _wakeLatencyUsecScaled = scaled - (scaled >> WakeLatencyAverageShift) + (sampleScaled >> WakeLatencyAverageShift);
        }

        // Converts a Stopwatch interval to scaled microseconds, clamping at one second to prevent 64-bit multiplication overflow.
        private static int ToScaledUsec(long ticks) =>
            (int)(Math.Clamp(ticks, 0, Stopwatch.Frequency) * (1_000_000L << UsecScaleShift) / Stopwatch.Frequency);

        // --- Spin duration control ---

        // Floor of the adaptive spin duration: max(MinSpinLimitUsec, W / 2^SpinLowerLimitWakeShift), capped at _maxSpinLimitScaled.
        // Keeping the floor proportional to W prevents request-response workloads from collapsing into a sticky low-spin state
        // when missed spins add wake latency to subsequent inter-arrival times.
        private int SpinLowerLimitScaled() =>
            Math.Min(_maxSpinLimitScaled, Math.Max(MinSpinLimitScaled, _wakeLatencyUsecScaled >> SpinLowerLimitWakeShift));

        // Cut-off of pointless spinning: SpinUpperLimitWakeFactor * W, capped at _maxSpinLimitScaled.
        private int SpinUpperLimitScaled() =>
            Math.Min(_maxSpinLimitScaled, _wakeLatencyUsecScaled * SpinUpperLimitWakeFactor);

        // Active spin limit for a spin starting now, or 0 when spinning is disabled.
        private int SpinLimitScaled() =>
            _maxSpinLimitScaled == 0 ? 0 : Math.Max(SpinLowerLimitScaled(), Math.Min(_dynamicSpinLimitScaled, SpinUpperLimitScaled()));

        // Updates _dynamicSpinLimitScaled from the time between spin start and signal arrival (claim time for a successful spin,
        // or wake-issue time for a spin that timed out and parked). Arrivals in (limit / 2, upper) step up by W / 16; arrivals
        // at or past upper step down by limit / 16 unless the parked node was covered by a newer LIFO waiter (which consumed any
        // intermediate signals, so this node's wake time does not bound when the first signal arrived).
        private void RecordSpinArrival(long arrivalTicks, bool covered = false)
        {
            int arrival = ToScaledUsec(arrivalTicks);
            int lower = SpinLowerLimitScaled();
            int upper = Math.Max(lower, SpinUpperLimitScaled());
            int limit = Math.Clamp(_dynamicSpinLimitScaled, lower, upper);

            int newLimit;
            if (arrival >= upper)
            {
                if (covered)
                {
                    return;
                }

                newLimit = Math.Max(lower, limit - Math.Max(1, limit >> DynamicSpinLimitStepShift));
            }
            else if (arrival > limit / 2)
            {
                newLimit = Math.Min(upper, limit + Math.Max(1, _wakeLatencyUsecScaled >> DynamicSpinLimitStepShift));
            }
            else
            {
                return;
            }

            if (newLimit != _dynamicSpinLimitScaled)
            {
                _dynamicSpinLimitScaled = newLimit;
            }
        }

        // --- Concurrent spinner cap control ---

        private bool IsBeyondSpinnerCap(Counts registeredCounts) =>
            registeredCounts.SpinnerCount > (_spinnerCap >> SpinnerCapShift);

        // Applies the deferred spinner-cap adjustment once the worker's first dispatch after claiming a signal completes:
        // a cap-refused trial that found work steps the cap up (capStep > 0); a spin claim that found no work steps it down (capStep < 0).
        internal void RecordClaimOutcome(int capStep, bool empty)
        {
            if (capStep > 0 ? !empty : empty)
            {
                MoveSpinnerCap(capStep);
            }
        }

        private void RecordSpinRunOut(int spinLimitScaled) => MoveSpinnerCap(WastedSpinCapStep(spinLimitScaled));

        private int CapStepWakeLatencyScaled() => Math.Max(1 << UsecScaleShift, _wakeLatencyUsecScaled);

        // Negative cap step for wastedScaled of unproductive spinning, shared across the current integer cap.
        private int WastedSpinCapStep(int wastedScaled)
        {
            long divisor = (long)CapStepWakeLatencyScaled() * Math.Max(1, _spinnerCap >> SpinnerCapShift);
            return -(int)Math.Clamp((long)wastedScaled * (SpinnerCapOne >> SpinnerCapStepShift) / divisor, 1, int.MaxValue);
        }

        // Positive cap step when an uncovered cap-refused thread is woken within the current spin limit: one spinner (SpinnerCapOne)
        // discounted by the spin cost (1/2^SpinnerCapStepShift spinner per W) that catching the signal by spinning would have spent.
        private int TrialCapStep(long arrivalTicks)
        {
            int arrival = ToScaledUsec(arrivalTicks);
            if (arrival >= SpinLimitScaled())
            {
                return 0;
            }

            int spinCost = (int)((long)arrival * (SpinnerCapOne >> SpinnerCapStepShift) / CapStepWakeLatencyScaled());
            return Math.Max(0, SpinnerCapOne - spinCost);
        }

        private void MoveSpinnerCap(int capStep)
        {
            int cap = _spinnerCap;
            int newCap = (int)Math.Clamp((long)cap + capStep, SpinnerCapOne, int.MaxValue);
            if (newCap != cap)
            {
                _spinnerCap = newCap;
            }
        }

        private struct Counts : IEquatable<Counts>
        {
            private const byte SignalCountShift = 0;
            private const byte WaiterCountShift = 16;
            private const byte CountOfWaitersSignaledToWakeShift = 32;
            private const byte SpinnerCountShift = 48;

            private ulong _data;

            private Counts(ulong data) => _data = data;

            private ushort GetUInt16Value(byte shift) => (ushort)(_data >> shift);

            public ushort SignalCount
            {
                get => GetUInt16Value(SignalCountShift);
            }

            public Counts InterlockedIncrementSignalCount()
            {
                var countsAfterUpdate = new Counts(Interlocked.Add(ref _data, 1ul << SignalCountShift));
                Debug.Assert(countsAfterUpdate.SignalCount != ushort.MaxValue); // overflow check
                return countsAfterUpdate;
            }

            public void DecrementSignalCount()
            {
                Debug.Assert(SignalCount != 0);
                _data -= (ulong)1 << SignalCountShift;
            }

            public ushort WaiterCount
            {
                get => GetUInt16Value(WaiterCountShift);
            }

            public void DecrementWaiterCount()
            {
                Debug.Assert(WaiterCount != 0);
                _data -= (ulong)1 << WaiterCountShift;
            }

            public void IncrementWaiterCount()
            {
                _data += (ulong)1 << WaiterCountShift;
                Debug.Assert(WaiterCount != 0);
            }

            public void InterlockedDecrementWaiterCount()
            {
                var countsAfterUpdate = new Counts(Interlocked.Add(ref _data, unchecked((ulong)-1) << WaiterCountShift));
                Debug.Assert(countsAfterUpdate.WaiterCount != ushort.MaxValue); // underflow check
            }

            public Counts InterlockedIncrementWaiterCount()
            {
                var countsAfterUpdate = new Counts(Interlocked.Add(ref _data, unchecked((ulong)1) << WaiterCountShift));
                Debug.Assert(countsAfterUpdate.WaiterCount != ushort.MaxValue); // overflow check
                return countsAfterUpdate;
            }

            public ushort CountOfWaitersSignaledToWake
            {
                get => GetUInt16Value(CountOfWaitersSignaledToWakeShift);
            }

            public void AddCountOfWaitersSignaledToWake(uint value)
            {
                _data += (ulong)value << CountOfWaitersSignaledToWakeShift;
                var countsAfterUpdate = new Counts(_data);
                Debug.Assert(countsAfterUpdate.CountOfWaitersSignaledToWake != ushort.MaxValue); // overflow check
            }

            public void DecrementCountOfWaitersSignaledToWake()
            {
                Debug.Assert(CountOfWaitersSignaledToWake != 0);
                _data -= (ulong)1 << CountOfWaitersSignaledToWakeShift;
            }

            public ushort SpinnerCount
            {
                get => GetUInt16Value(SpinnerCountShift);
            }

            public void DecrementSpinnerCount()
            {
                Debug.Assert(SpinnerCount != 0);
                _data -= (ulong)1 << SpinnerCountShift;
            }

            public Counts InterlockedIncrementSpinnerCount()
            {
                var countsAfterUpdate = new Counts(Interlocked.Add(ref _data, 1ul << SpinnerCountShift));
                Debug.Assert(countsAfterUpdate.SpinnerCount != 0); // overflow check
                return countsAfterUpdate;
            }

            // A plain read of the 64-bit field can tear on 32-bit platforms.
            public readonly Counts ReadAtomic() =>
#if TARGET_64BIT
                new Counts(_data);
#else
                new Counts(Volatile.Read(in _data));
#endif

            public Counts InterlockedCompareExchange(Counts newCounts, Counts oldCounts) =>
                new Counts(Interlocked.CompareExchange(ref _data, newCounts._data, oldCounts._data));

            public static bool operator ==(Counts lhs, Counts rhs) => lhs.Equals(rhs);
            public static bool operator !=(Counts lhs, Counts rhs) => !lhs.Equals(rhs);

            public override bool Equals([NotNullWhen(true)] object? obj) => obj is Counts other && Equals(other);
            public bool Equals(Counts other) => _data == other._data;
            public override int GetHashCode() => (int)_data + (int)(_data >> 32);
        }

        [StructLayout(LayoutKind.Explicit, Size = 2 * PaddingHelpers.CACHE_LINE_SIZE)]
        private struct CacheLineSeparatedCounts
        {
            /// <safety>The struct's single field is cache-line padded and overlaps nothing; Counts wraps only a ulong, so accessing it cannot forge a managed reference or read out of bounds.</safety>
            [FieldOffset(PaddingHelpers.CACHE_LINE_SIZE)]
            public safe Counts _counts;
        }
    }
}
