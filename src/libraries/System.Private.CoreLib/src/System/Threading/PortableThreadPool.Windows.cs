// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace System.Threading
{
    internal sealed partial class PortableThreadPool
    {
        private static partial class WorkerThread
        {
            private static bool IsIOPending
            {
                get
                {
                    Interop.BOOL isIOPending;
                    bool success;
                    // SAFETY: To be audited
                    unsafe
                    {
                        success =
                            Interop.Kernel32.GetThreadIOPendingFlag(Interop.Kernel32.GetCurrentThread(), out isIOPending);
                    }
                    Debug.Assert(success);
                    return !success || isIOPending != Interop.BOOL.FALSE;
                }
            }
        }

        private struct CpuUtilizationReader
        {
            public long _idleTime;
            public long _kernelTime;
            public long _userTime;

            public int CurrentUtilization
            {
                get
                {
                    long idleTime;
                    long kernelTime;
                    long userTime;
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!Interop.Kernel32.GetSystemTimes(out idleTime, out kernelTime, out userTime))
                        {
                            return 0;
                        }
                    }

                    long cpuTotalTime = ((long)userTime - _userTime) + ((long)kernelTime - _kernelTime);
                    long cpuBusyTime = cpuTotalTime - ((long)idleTime - _idleTime);

                    _kernelTime = (long)kernelTime;
                    _userTime = (long)userTime;
                    _idleTime = (long)idleTime;

                    if (cpuTotalTime > 0 && cpuBusyTime > 0)
                    {
                        long reading = cpuBusyTime * 100 / cpuTotalTime;
                        reading = Math.Min(reading, 100);
                        Debug.Assert(0 <= reading);
                        return (int)reading;
                    }
                    return 0;
                }
            }
        }
    }
}
