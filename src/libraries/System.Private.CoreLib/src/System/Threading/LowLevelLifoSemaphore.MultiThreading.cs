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
            // Count the thread as a spinner so signals it can claim do not wake a parked waiter. If registration exceeds the
            // spinner cap, skip spinning and record the refusal timestamp so the subsequent park serves as a cap trial.
            Counts registeredCounts = _separated._counts.InterlockedIncrementSpinnerCount();
            bool refusedByCap = IsBeyondSpinnerCap(registeredCounts);
            long waitStartTick = Stopwatch.GetTimestamp();

            if (!refusedByCap)
            {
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
            }

            // Atomically unregister as a spinner and either claim a signal that arrived since the last check or register as a
            // waiter, ensuring no signal counted against this spinner is left without a wake.
            uint collisionCount = 0;
            while (true)
            {
                Counts counts = _separated._counts;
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
                        if (!refusedByCap)
                        {
                            claimCapStep = RecordSpinClaim(waitStartTick, spinLimitScaled);
                        }

                        return true;
                    }

                    if (!refusedByCap)
                    {
                        RecordSpinRunOut(spinLimitScaled);
                    }

                    if (timeoutMs == 0)
                    {
                        return false;
                    }

                    return WaitAsWaiter(timeoutMs, waitStartTick, refusedByCap, out claimCapStep);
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
