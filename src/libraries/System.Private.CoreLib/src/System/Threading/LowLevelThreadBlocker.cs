// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if TARGET_LINUX
// use OS-provided compare-and-wait API.
#define USE_FUTEX
#elif TARGET_WINDOWS
#define USE_FUTEX
#else
// fallback to monitor (condvar+mutex)
#define USE_MONITOR
#endif

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace System.Threading
{
    /// <summary>
    /// Portable lightweight API to block and wake threads.
    /// The blocker is low-level. It is not alertable by APCs and not interruptible by
    /// Thread.Interrupt.
    /// Functionally, the blocker is similar to a counting semaphore with MaxInt max count.
    /// We count Wakes and Wait consumes them or blocks until wake count is != 0.
    /// Waking policy is as fair as provided by the underlying APIs. That is typically
    /// FIFO or close to FIFO, but rarely documented explicitly.
    /// When OS provides a compare-and-wait API, such as futex, we use that.
    /// Otherwise we fallback to a heavier, but more portable condvar/mutex implementation.
    /// </summary>
    internal struct LowLevelThreadBlocker : IDisposable
    {
        private unsafe int* _pState;

#if USE_MONITOR
        private LowLevelMonitor _monitor;
#endif

        public LowLevelThreadBlocker()
        {
            // SAFETY: To be audited
            unsafe
            {
                _pState = (int*)NativeMemory.AlignedAlloc(Internal.PaddingHelpers.CACHE_LINE_SIZE, Internal.PaddingHelpers.CACHE_LINE_SIZE);
                *_pState = 0;
            }

#if USE_MONITOR
            try
            {
                _monitor.Initialize();
            }
            catch
            {
                // SAFETY: To be audited
                unsafe
                {
                    NativeMemory.AlignedFree(_pState);
                    _pState = null;
                }
                throw;
            }
#endif
        }

        public void Dispose()
        {
            // SAFETY: To be audited
            unsafe
            {
                if (_pState == null)
                {
                    return;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                NativeMemory.AlignedFree(_pState);
                _pState = null;
            }

#if USE_MONITOR
            _monitor.Dispose();
#endif
        }

#if USE_MONITOR
        internal void Wait()
        {
            _monitor.Acquire();

            // SAFETY: To be audited
            unsafe
            {
                int originalState = *_pState;
                while (originalState == 0)
                {
                    _monitor.Wait();
                    originalState = *_pState;
                }

                *_pState = originalState - 1;
            }
            _monitor.Release();
        }

        internal bool TimedWait(int timeoutMs)
        {
            Debug.Assert(timeoutMs >= -1);
            if (timeoutMs == -1)
            {
                Wait();
                return true;
            }

            long deadline = Environment.TickCount64 + timeoutMs;
            _monitor.Acquire();

            int originalState;
            // SAFETY: To be audited
            unsafe
            {
                originalState = *_pState;
            }
            while (originalState == 0)
            {
                if (!_monitor.Wait(timeoutMs) ||
                    (timeoutMs = (int)(deadline - Environment.TickCount64)) < 0)
                {
                    _monitor.Release();
                    return false;
                }

                // SAFETY: To be audited
                unsafe
                {
                    originalState = *_pState;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                *_pState = originalState - 1;
            }
            _monitor.Release();
            return true;
        }

        internal void WakeOne()
        {
            _monitor.Acquire();
            // SAFETY: To be audited
            unsafe
            {
                *_pState = *_pState + 1;
            }
            _monitor.Signal_Release();
        }
#else
        internal void Wait()
        {
            while (true)
            {
                int originalState;
                // SAFETY: To be audited
                unsafe
                {
                    originalState = *_pState;
                }
                while (originalState == 0)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        LowLevelFutex.WaitOnAddress(_pState, originalState);
                        originalState = *_pState;
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    if (Interlocked.CompareExchange(ref *_pState, originalState - 1, originalState) == originalState)
                    {
                        return;
                    }
                }
            }
        }

        internal bool TimedWait(int timeoutMs)
        {
            Debug.Assert(timeoutMs >= -1);
            if (timeoutMs == -1)
            {
                Wait();
                return true;
            }

            long deadline = Environment.TickCount64 + timeoutMs;
            while (true)
            {
                int originalState;
                // SAFETY: To be audited
                unsafe
                {
                    originalState = *_pState;
                }
                while (originalState == 0)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!LowLevelFutex.WaitOnAddressTimeout(_pState, originalState, timeoutMs))
                        {
                            return false;
                        }
                    }

                    timeoutMs = (int)(deadline - Environment.TickCount64);
                    if (timeoutMs < 0)
                    {
                        return false;
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        originalState = *_pState;
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    if (Interlocked.CompareExchange(ref *_pState, originalState - 1, originalState) == originalState)
                    {
                        return true;
                    }
                }
            }
        }

        internal void WakeOne()
        {
            // SAFETY: To be audited
            unsafe
            {
                Interlocked.Increment(ref *_pState);
                LowLevelFutex.WakeByAddressSingle(_pState);
            }
        }
#endif
    }
}
