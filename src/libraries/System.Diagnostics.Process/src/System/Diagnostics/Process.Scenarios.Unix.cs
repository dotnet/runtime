// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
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
            using PosixSignalRegistration? ctrlCForwarder = RegisterCtrlCForwarder(startInfo, processHandle);
            return processHandle.WaitForExitOrKillOnTimeout(timeout, () => processHandle.SignalGroup(PosixSignal.SIGKILL));
        }

        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static async Task<ProcessExitStatus> RunWithDescendantsAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken)
        {
            using SafeProcessHandle processHandle = SafeProcessHandle.Start(startInfo, fallbackToNull: startInfo.StartDetached, createNewProcessGroup: true);
            using PosixSignalRegistration? ctrlCForwarder = RegisterCtrlCForwarder(startInfo, processHandle);
            return await processHandle.WaitForExitOrKillOnCancellationAsync(cancellationToken, () => processHandle.SignalGroup(PosixSignal.SIGKILL)).ConfigureAwait(false);
        }

        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static ProcessTextOutput RunAndCaptureTextWithDescendants(ProcessStartInfo startInfo, TimeSpan timeout, long startTimestamp)
        {
            using Process process = StartForCapture(startInfo);
            using PosixSignalRegistration? ctrlCForwarder = RegisterCtrlCForwarder(startInfo, process.SafeHandle);
            return RunAndCaptureTextCore(process, timeout, startTimestamp, () => process.SafeHandle.SignalGroup(PosixSignal.SIGKILL));
        }

        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static async Task<ProcessTextOutput> RunAndCaptureTextWithDescendantsAsync(ProcessStartInfo startInfo, CancellationToken cancellationToken)
        {
            using Process process = StartForCapture(startInfo);
            using PosixSignalRegistration? ctrlCForwarder = RegisterCtrlCForwarder(startInfo, process.SafeHandle);
            return await RunAndCaptureTextAsyncCore(process, cancellationToken, () => process.SafeHandle.SignalGroup(PosixSignal.SIGKILL)).ConfigureAwait(false);
        }

        // Starting the child in a new process group without transferring terminal foreground ownership
        // leaves it in a background process group, so terminal-generated Ctrl+C (SIGINT) is delivered
        // only to the parent's foreground process group. Forward SIGINT to the child's process group
        // while the run is active, unless StartDetached requested an independent session.
        [UnsupportedOSPlatform("ios")]
        [UnsupportedOSPlatform("tvos")]
        [SupportedOSPlatform("maccatalyst")]
        private static PosixSignalRegistration? RegisterCtrlCForwarder(ProcessStartInfo startInfo, SafeProcessHandle processHandle)
        {
            if (startInfo.StartDetached || OperatingSystem.IsAndroid() || OperatingSystem.IsMacCatalyst())
            {
                return null;
            }

            return PosixSignalRegistration.Create(PosixSignal.SIGINT, _ =>
            {
                bool refAdded = false;
                try
                {
                    processHandle.DangerousAddRef(ref refAdded);
                    processHandle.SignalGroup(PosixSignal.SIGINT);
                }
                catch (Exception ex) when (ex is ObjectDisposedException or Win32Exception)
                {
                }
                finally
                {
                    if (refAdded)
                    {
                        processHandle.DangerousRelease();
                    }
                }
            });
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
