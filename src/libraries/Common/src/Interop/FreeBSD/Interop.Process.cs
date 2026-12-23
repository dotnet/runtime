// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

#pragma warning disable CA1823 // analyzer incorrectly flags fixed buffer length const (https://github.com/dotnet/roslyn/issues/37593)

internal static partial class Interop
{
    internal static partial class FreeBSDProcess
    {
        private const ulong SecondsToNanoseconds = 1000000000;
        private const ulong MicroSecondsToNanoSeconds = 1000;

        // Constants from sys/sysctl.h
        private const int KERN_PROC_PATHNAME = 12;

        /// <summary>
        /// Queries the OS for the list of all running processes and returns the PID for each
        /// </summary>
        /// <returns>Returns a list of PIDs corresponding to all running processes</returns>
        internal static int[] ListAllPids()
        {
            int numProcesses;
            kinfo_proc* entries;
            // SAFETY: To be audited
            unsafe
            {
                entries = GetProcInfo(0, false, out numProcesses);
            }
            try
            {
                if (numProcesses <= 0)
                {
                    throw new Win32Exception(SR.CantGetAllPids);
                }

                int[]? pids;
                // SAFETY: To be audited
                unsafe
                {
                    var list = new ReadOnlySpan<kinfo_proc>(entries, numProcesses);
                    pids = new int[numProcesses];

                    // walk through process list and skip kernel threads
                    int idx = 0;
                    for (int i = 0; i < list.Length; i++)
                    {
                        if (list[i].ki_ppid == 0)
                        {
                            // skip kernel threads
                            numProcesses -= 1;
                        }
                        else
                        {
                            pids[idx] = list[i].ki_pid;
                            idx += 1;
                        }
                    }
                }

                // Remove extra elements
                Array.Resize<int>(ref pids, numProcesses);
                return pids;
            }
            finally
            {
                NativeMemory.Free(entries);
            }
        }


        /// <summary>
        /// Gets executable name for process given it's PID
        /// </summary>
        /// <param name="pid">The PID of the process</param>
        public static string GetProcPath(int pid)
        {
            ReadOnlySpan<int> sysctlName = [CTL_KERN, KERN_PROC, KERN_PROC_PATHNAME, pid];
            byte* pBuffer = null;
            uint bytesLength = 0;

            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Sys.Sysctl(sysctlName, ref pBuffer, ref bytesLength);
                    return System.Text.Encoding.UTF8.GetString(pBuffer, (int)bytesLength - 1);
                }
            }
            finally
            {
                NativeMemory.Free(pBuffer);
            }
        }

        /// <summary>Gets the parent process ID of a given process</summary>
        /// <param name="pid">The PID (process ID) of the process</param>
        public static int GetParentPid(int pid)
        {
            int count;
            kinfo_proc* processInfo;
            // SAFETY: To be audited
            unsafe
            {
                processInfo = GetProcInfo(pid, false, out count);
            }
            try
            {
                if (count <= 0)
                {
                    throw new Win32Exception(SR.ProcessInformationUnavailable);
                }

                // SAFETY: To be audited
                unsafe
                {
                    return processInfo->ki_ppid;
                }
            }
            finally
            {
                NativeMemory.Free(processInfo);
            }
        }

        /// <summary>
        /// Gets the process information for a given process
        /// </summary>
        /// <param name="pid">The PID (process ID) of the process</param>
        /// <returns>
        /// Returns a valid ProcessInfo struct for valid processes that the caller
        /// has permission to access; otherwise, returns null
        /// </returns>
        public static ProcessInfo? GetProcessInfoById(int pid)
        {
            // Negative PIDs are invalid
            ArgumentOutOfRangeException.ThrowIfNegative(pid);

            ProcessInfo info;

            kinfo_proc* kinfo = null;
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    kinfo = GetProcInfo(pid, true, out int count, allowMissingProcess: true);

                    // The process may have exited between the time its PID was enumerated and now,
                    // in which case no entries are returned. Report it as not found rather than failing.
                    if (count < 1)
                    {
                        return null;
                    }

                    var process = new ReadOnlySpan<kinfo_proc>(kinfo, count);

                    // Get the process information for the specified pid
                    info = new ProcessInfo();

                    ReadOnlySpan<byte> comm = kinfo->ki_comm;
                    int nul = comm.IndexOf((byte)0);
                    info.ProcessName = Encoding.UTF8.GetString(nul >= 0 ? comm[..nul] : comm);
                    info.BasePriority = kinfo->ki_nice;
                    info.VirtualBytes = (long)kinfo->ki_size;
                    info.WorkingSet = kinfo->ki_rssize;
                    info.SessionId = kinfo->ki_sid;

                    for (int i = 0; i < process.Length; i++)
                    {
                        var ti = new ThreadInfo()
                        {
                            _processId = pid,
                            _threadId = (ulong)process[i].ki_tid,
                            _basePriority = process[i].ki_nice,
                            _startAddress = process[i].ki_tdaddr
                        };
                        info._threadInfoList.Add(ti);
                    }
                }
            }
            finally
            {
                NativeMemory.Free(kinfo);
            }

            return info;
        }

        /// <summary>
        /// Gets the process information for a given process
        /// </summary>
        /// <param name="pid">The PID (process ID) of the process</param>
        /// <param name="tid">The TID (thread ID) of the process</param>
        /// <returns>
        /// Returns basic info about thread. If tis is 0, it will return
        /// info for process e.g. main thread.
        /// </returns>
        public static Process.proc_stats GetThreadInfo(int pid, int tid)
        {
            Process.proc_stats ret = default;
            int count;

            kinfo_proc* info;
            // SAFETY: To be audited
            unsafe
            {
                info = GetProcInfo(pid, (tid != 0), out count);
            }
            try
            {
                if (info != null && count >= 1)
                {
                    if (tid == 0)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            ret.startTime = (int)info->ki_start.tv_sec;
                            ret.nice = info->ki_nice;
                            ret.userTime = (ulong)info->ki_rusage.ru_utime.tv_sec * SecondsToNanoseconds + (ulong)info->ki_rusage.ru_utime.tv_usec * MicroSecondsToNanoSeconds;
                            ret.systemTime = (ulong)info->ki_rusage.ru_stime.tv_sec * SecondsToNanoseconds + (ulong)info->ki_rusage.ru_stime.tv_usec * MicroSecondsToNanoSeconds;
                        }
                    }
                    else
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            var list = new ReadOnlySpan<kinfo_proc>(info, count);
                            for (int i = 0; i < list.Length; i++)
                            {
                                if (list[i].ki_tid == tid)
                                {
                                    ret.startTime = (int)list[i].ki_start.tv_sec;
                                    ret.nice = list[i].ki_nice;
                                    ret.userTime = (ulong)list[i].ki_rusage.ru_utime.tv_sec * SecondsToNanoseconds + (ulong)list[i].ki_rusage.ru_utime.tv_usec * MicroSecondsToNanoSeconds;
                                    ret.systemTime = (ulong)list[i].ki_rusage.ru_stime.tv_sec * SecondsToNanoseconds + (ulong)list[i].ki_rusage.ru_stime.tv_usec * MicroSecondsToNanoSeconds;
                                    break;
                                }
                            }
                        }
                    }
                }
            }
            finally
            {
                NativeMemory.Free(info);
            }

            return ret;
        }
    }
}
