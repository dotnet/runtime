// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Threading;

internal sealed partial class LowLevelLifoSemaphore
{
    private bool WaitSlow(int timeoutMs)
    {
        RuntimeFeature.ThrowIfBlockingIsNotSupported(timeoutMs);

        int spinsRemaining = Environment.IsSingleProcessor ? 0 : _maxSpinCount;
        if (spinsRemaining <= 0)
        {
            return WaitNoSpin(timeoutMs);
        }

        if (_onSpin is null)
        {
            uint iter = 0;
            while (spinsRemaining > 0)
            {
                spinsRemaining -= Backoff.Exponential(iter++);
                if (TryAcquireSignal())
                {
                    return true;
                }
            }

            return WaitNoSpin(timeoutMs);
        }

        Interlocked.Increment(ref _spinnerState._spinnerCount);

        bool isExtendedSpinner = false;
        bool watcherNotifiedWait = false;
        long watcherStartMs = 0;
        uint iteration = 0;
        while (true)
        {
            if (spinsRemaining > 0)
            {
                spinsRemaining -= Backoff.Exponential(iteration++);

                // Record initial observation early and check periodically (~every 15-20us) if no watcher is active,
                // skipping the first few nanosecond backoff steps so short bursts don't pay scan overhead.
                if (iteration >= 4 && (iteration & 3) == 0 && Volatile.Read(ref _spinnerState._extendedSpinner) == 0)
                {
                    if (_onSpin(false) == ThreadPoolWorkQueue.WorkerSpinAction_WorkRequested && TryAcquireSignal())
                    {
                        StopSpinning(isExtendedSpinner);
                        return true;
                    }
                }

                if (TryAcquireSignal())
                {
                    StopSpinning(isExtendedSpinner);
                    return true;
                }

                if (spinsRemaining > 0)
                {
                    continue;
                }
            }
            else
            {
                // Extended watcher in short Spin phase (waiting for a potentially stalled item to reach StalledWorkUs).
                Backoff.Exponential(iteration++);

                if (TryAcquireSignal())
                {
                    StopSpinning(isExtendedSpinner);
                    return true;
                }
            }

            if (!isExtendedSpinner && Volatile.Read(ref _spinnerState._extendedSpinner) != 0)
            {
                // Another thread is already watching deferred work; park normally.
                break;
            }

            int spinAction = _onSpin(false);
            if (spinAction == ThreadPoolWorkQueue.WorkerSpinAction_WorkRequested)
            {
                if (TryAcquireSignal())
                {
                    StopSpinning(isExtendedSpinner);
                    return true;
                }
            }
            else if (spinAction == ThreadPoolWorkQueue.WorkerSpinAction_None)
            {
                break;
            }

            if (!isExtendedSpinner)
            {
                if (Interlocked.Exchange(ref _spinnerState._extendedSpinner, 1) != 0)
                {
                    // Another thread claimed the watcher role first.
                    break;
                }

                isExtendedSpinner = true;
            }

            if (spinAction == ThreadPoolWorkQueue.WorkerSpinAction_SleepWatch && _watcherSleepUs > 0)
            {
                if (watcherStartMs == 0 && timeoutMs > 0)
                {
                    watcherStartMs = Environment.TickCount64;
                }

                if (!watcherNotifiedWait)
                {
                    _onWait();
                    watcherNotifiedWait = true;
                }

                // Park interruptibly for _watcherSleepUs (default 100us on Unix, ~500us high-res timer on Windows):
                // - Any Signal() (global work, burst, blocking hook) wakes us immediately (~3-5us).
                // - Otherwise we wake at microsecond granularity to catch mid-chain stalls at ~5-6% CPU instead of 100% spinning.
                if (WaitNoSpinForWatcherUs(_watcherSleepUs))
                {
                    StopSpinning(isExtendedSpinner: true);
                    return true;
                }

                if (timeoutMs > 0 && Environment.TickCount64 - watcherStartMs >= timeoutMs)
                {
                    StopSpinning(isExtendedSpinner: true);
                    return false;
                }
            }
        }

        bool requestedOnStop = StopSpinning(isExtendedSpinner);
        if (requestedOnStop && TryAcquireSignal())
        {
            return true;
        }

        int remainingTimeoutMs = timeoutMs;
        if (watcherStartMs != 0 && timeoutMs > 0)
        {
            long remaining = timeoutMs - (Environment.TickCount64 - watcherStartMs);
            if (remaining <= 0)
            {
                return requestedOnStop ? WaitNoSpin(1) : false;
            }
            remainingTimeoutMs = (int)remaining;
        }

        return WaitNoSpinCore(remainingTimeoutMs, notifyOnWait: !watcherNotifiedWait, isMicroseconds: false);
    }

    private bool StopSpinning(bool isExtendedSpinner)
    {
        if (isExtendedSpinner)
        {
            Volatile.Write(ref _spinnerState._extendedSpinner, 0);
        }

        // The decrement is a full fence. Callers that skip signaling the semaphore because there is a spinner
        // check for spinners after publishing their work, so either they see that there are no spinners, or the
        // callback below sees their work.
        if (Interlocked.Decrement(ref _spinnerState._spinnerCount) == 0 && _onSpin is not null)
        {
            return _onSpin(true) == ThreadPoolWorkQueue.WorkerSpinAction_WorkRequested;
        }

        return false;
    }
}
