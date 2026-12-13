// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace System.Threading;

internal sealed partial class LowLevelLifoSemaphore
{
    private bool WaitSlow(int timeoutMs, out int claimCapStep)
    {
        RuntimeFeature.ThrowIfBlockingIsNotSupported(timeoutMs);
        claimCapStep = 0;

        int spinLimitScaled = Environment.IsSingleProcessor ? 0 : SpinLimitScaled();
        if (spinLimitScaled > 0)
        {
            // Atomically claim an available signal, register as a spinner if below the spinner cap (so signals it can claim do
            // not wake a parked waiter), or register directly as a waiter when the cap is full (recording the start timestamp so
            // the subsequent wake serves as a cap trial).
            uint collisionCount = 0;
            while (true)
            {
                Counts counts = _separated._counts.ReadAtomic();
                Counts newCounts = counts;
                bool registerAsSpinner = false;

                if (counts.SignalCount != 0)
                {
                    newCounts.DecrementSignalCount();
                }
                else if (counts.SpinnerCount < (Volatile.Read(ref _spinnerCap) >> SpinnerCapShift))
                {
                    newCounts.IncrementSpinnerCount();
                    registerAsSpinner = true;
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
                    if (counts.SignalCount != 0)
                    {
                        return true;
                    }

                    if (!registerAsSpinner)
                    {
                        return WaitAsWaiter(timeoutMs, Stopwatch.GetTimestamp(), refusedByCap: true, out claimCapStep);
                    }

                    break;
                }

                Backoff.Exponential(collisionCount++);
            }

            long waitStartTick = Stopwatch.GetTimestamp();
            long spinLimitTicks = ScaledUsecToTicks(spinLimitScaled);

            // Spin-wait without reading the clock or yielding for InitialSpinIterations, then yield and check the deadline
            // on each subsequent iteration.
            uint iteration = 0;
            while (true)
            {
                Backoff.Exponential(iteration++);

                Counts counts = _separated._counts;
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
                }

                if (iteration > InitialSpinIterations)
                {
                    if (Stopwatch.GetTimestamp() - waitStartTick >= spinLimitTicks)
                    {
                        break;
                    }

                    Thread.UninterruptibleSleep0();
                }
            }

            // Atomically unregister as a spinner and either claim a signal that arrived since the last check or register as a
            // waiter, ensuring no signal counted against this spinner is left without a wake.
            collisionCount = 0;
            while (true)
            {
                Counts counts = _separated._counts.ReadAtomic();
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

                Backoff.Exponential(collisionCount++);
            }
        }

        return WaitNoSpin(timeoutMs);
    }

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
