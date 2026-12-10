// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace System.Diagnostics
{
    public partial class Process
    {
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static ProcessExitStatus RunWithDescendants(ProcessStartInfo startInfo, TimeSpan timeout)
        {
            using SafeProcessHandle processHandle = SafeProcessHandle.Start(startInfo, fallbackToNull: startInfo.StartDetached, createNewProcessGroup: true);
            return processHandle.WaitForExitOrKillOnTimeout(timeout, () => processHandle.SignalGroup(PosixSignal.SIGKILL));
        }

        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static async Task<ProcessExitStatus> RunWithDescendantsAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken)
        {
            using SafeProcessHandle processHandle = SafeProcessHandle.Start(startInfo, fallbackToNull: startInfo.StartDetached, createNewProcessGroup: true);
            return await processHandle.WaitForExitOrKillOnCancellationAsync(cancellationToken, () => processHandle.SignalGroup(PosixSignal.SIGKILL)).ConfigureAwait(false);
        }

        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static ProcessTextOutput RunAndCaptureTextWithDescendants(ProcessStartInfo startInfo, TimeSpan? timeout, long startTimestamp)
        {
            using Process process = StartForCapture(startInfo);
            return RunAndCaptureTextCore(process, timeout, startTimestamp, () => process.SafeHandle.SignalGroup(PosixSignal.SIGKILL));
        }

        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static async Task<ProcessTextOutput> RunAndCaptureTextWithDescendantsAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken)
        {
            using Process process = StartForCapture(startInfo);
            return await RunAndCaptureTextAsyncCore(process, cancellationToken, () => process.SafeHandle.SignalGroup(PosixSignal.SIGKILL)).ConfigureAwait(false);
        }

        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static Process StartForCapture(ProcessStartInfo startInfo)
        {
            Process process = new() { StartInfo = startInfo };
            try
            {
                process.Start(createNewProcessGroup: true);
                return process;
            }
            catch
            {
                if (process._haveProcessHandle)
                {
                    // Preserve the startup exception if stream initialization failed after process creation.
                    try { process.SafeHandle.SignalGroup(PosixSignal.SIGKILL); } catch { }
                }
                process.Dispose();
                throw;
            }
        }
    }
}
