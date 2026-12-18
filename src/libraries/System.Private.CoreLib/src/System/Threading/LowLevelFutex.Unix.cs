// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;


namespace System.Threading
{
    // NOTE: Only supported on Linux for now.
    //       Most OS have support for futex-like APIs and should be added in the future.
    //       (ex: OSX has `os_sync_wait_on_address`, but support may vary by OS version)

    /// <summary>
    /// A compare-and-wait synchronization primitive.
    /// Provides simple functionality to block and wake threads.
    /// </summary>
    internal static class LowLevelFutex
    {
        internal static unsafe void WaitOnAddress(int* address, int comparand)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Sys.LowLevelFutex_WaitOnAddress(address, comparand);
            }
        }

        internal static unsafe bool WaitOnAddressTimeout(int* address, int comparand, int milliseconds)
        {
            Debug.Assert(milliseconds >= -1);
            if (milliseconds == -1)
            {
                // SAFETY: To be audited
                unsafe
                {
                    WaitOnAddress(address, comparand);
                }
                return true;
            }

            // SAFETY: To be audited
            unsafe
            {
                return Interop.Sys.LowLevelFutex_WaitOnAddressTimeout(address, comparand, milliseconds);
            }
        }

        internal static unsafe void WakeByAddressSingle(int* address)
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.Sys.LowLevelFutex_WakeByAddressSingle(address);
            }
        }
    }
}
