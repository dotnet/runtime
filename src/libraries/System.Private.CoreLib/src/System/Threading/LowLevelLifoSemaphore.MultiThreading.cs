// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace System.Threading;

internal sealed partial class LowLevelLifoSemaphore
{
    // Let a lone spinner poll frequently while spreading out competing polls as more spinners arrive.
    private const uint BackoffSpinsPerSpinner = 8;

    // After the initial spins, the processor is yielded once at least SpinsPerYield spins have accumulated since the last yield.
    private const int SpinsPerYield = 64;

    private bool WaitSlow(int timeoutMs, out int claimCapStep)
    {
        RuntimeFeature.ThrowIfBlockingIsNotSupported(timeoutMs);
        claimCapStep = 0;

        if (!Environment.IsSingleProcessor && _maxSpinLimitScaled != 0)
        {
            // Atomically register as a spinner if below the spinner cap (so signals it can claim do not wake a parked waiter),
            // otherwise claim an available signal, or register directly as a waiter when the cap is full (recording the start
            // timestamp so the subsequent wake serves as a cap trial). Below the cap, a pending signal is claimed by the first
            // poll of the spin loop, which records the claim, rather than here: claiming it here would return a thread that
            // just found no work to the work queues sooner, where it competes with the active worker for continuations.
            int spinnerCap = Volatile.Read(ref _spinnerCap) >> SpinnerCapShift;
            Counts counts = _separated._counts.ReadAtomic();
            uint collisionCount = 0;
            while (true)
            {
                Counts newCounts = counts;
                if (counts.SpinnerCount < spinnerCap)
                {
                    newCounts.IncrementSpinnerCount();
                }
                else if (counts.SignalCount != 0)
                {
                    newCounts.DecrementSignalCount();
                }
                else if (timeoutMs != 0)
                {
                    newCounts.IncrementWaiterCount();
                }
                else
                {
                    return false;
                }

                Counts countsBeforeUpdate = _separated._counts.InterlockedCompareExchange(newCounts, counts);
                if (countsBeforeUpdate == counts)
                {
                    if (counts.SpinnerCount < spinnerCap)
                    {
                        counts = newCounts;
                        break;
                    }

                    if (counts.SignalCount != 0)
                    {
                        return true;
                    }

                    return WaitAsWaiter(timeoutMs, Stopwatch.GetTimestamp(), refusedByCap: true, out claimCapStep);
                }

                if (countsBeforeUpdate.SignalCount == 0)
                {
                    Backoff.Exponential(collisionCount++);
                    counts = _separated._counts.ReadAtomic();
                }
                else
                {
                    counts = countsBeforeUpdate;
                }
            }

            long waitStartTick = Stopwatch.GetTimestamp();
            int spinLimitScaled = SpinLimitScaled();
            long spinLimitTicks = ScaledUsecToTicks(spinLimitScaled);

            // Poll without reading the clock or yielding for InitialSpins, then check the deadline on each subsequent poll
            // and yield once per SpinsPerYield spins. The backoff ceiling follows the spinner count last observed.
            int initialSpins = InitialSpins;
            int spinsSinceYield = 0;
            uint iteration = 0;
            while (true)
            {
                int spins = Backoff.Exponential(iteration++, BackoffSpinsPerSpinner * counts.SpinnerCount);
                initialSpins -= spins;
                spinsSinceYield += spins;

                counts = _separated._counts.ReadAtomic();
                if (counts.SignalCount != 0)
                {
                    Counts newCounts = counts;
                    newCounts.DecrementSignalCount();
                    newCounts.DecrementSpinnerCount();
                    Counts countsBeforeUpdate = _separated._counts.InterlockedCompareExchange(newCounts, counts);
                    if (countsBeforeUpdate == counts)
                    {
                        claimCapStep = RecordSpinClaim(waitStartTick, spinLimitScaled);
                        return true;
                    }

                    counts = countsBeforeUpdate;
                }

                if (initialSpins > 0)
                {
                    continue;
                }

                if (Stopwatch.GetTimestamp() - waitStartTick >= spinLimitTicks)
                {
                    break;
                }

                if (spinsSinceYield >= SpinsPerYield)
                {
                    spinsSinceYield = 0;
                    Thread.UninterruptibleSleep0();
                }
            }

            return UnregisterSpinner(timeoutMs, waitStartTick, spinLimitScaled, out claimCapStep);
        }

        return WaitNoSpin(timeoutMs);
    }

    // Atomically unregisters a timed-out spinner and either claims a signal that arrived since the last check or registers as a
    // waiter, ensuring no signal counted against this spinner is left without a wake.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool UnregisterSpinner(int timeoutMs, long waitStartTick, int spinLimitScaled, out int claimCapStep)
    {
        claimCapStep = 0;
        Counts counts = _separated._counts.ReadAtomic();
        uint collisionCount = 0;
        while (true)
        {
            Counts newCounts = counts;
            newCounts.DecrementSpinnerCount();
            if (counts.SignalCount != 0)
            {
                newCounts.DecrementSignalCount();
            }
            else if (timeoutMs != 0)
            {
                newCounts.IncrementWaiterCount();
            }

            Counts countsBeforeUpdate = _separated._counts.InterlockedCompareExchange(newCounts, counts);
            if (countsBeforeUpdate == counts)
            {
                if (counts.SignalCount != 0)
                {
                    claimCapStep = RecordSpinClaim(waitStartTick, spinLimitScaled);
                    return true;
                }

                RecordSpinRunOut(spinLimitScaled);

                if (timeoutMs == 0)
                {
                    return false;
                }

                return WaitAsWaiter(timeoutMs, waitStartTick, refusedByCap: false, out claimCapStep);
            }

            if (countsBeforeUpdate.SignalCount == 0)
            {
                Backoff.Exponential(collisionCount++);
                counts = _separated._counts.ReadAtomic();
            }
            else
            {
                counts = countsBeforeUpdate;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int RecordSpinClaim(long spinStartTick, int spinLimitScaled)
    {
        long arrivalTicks = Stopwatch.GetTimestamp() - spinStartTick;
        RecordSpinArrival(arrivalTicks);

        // Cap the charged spin time at spinLimitScaled so off-CPU preemption time is not counted as wasted spinning.
        return WastedSpinCapStep(Math.Max(1, Math.Min(ToScaledUsec(arrivalTicks), spinLimitScaled)));
    }

    // Converts scaled microseconds to a Stopwatch interval.
    private static long ScaledUsecToTicks(int scaled) =>
        Stopwatch.Frequency * scaled / (1_000_000L << UsecScaleShift);
}
