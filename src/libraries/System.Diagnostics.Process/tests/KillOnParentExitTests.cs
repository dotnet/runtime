// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace System.Diagnostics.Tests
{
    [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
    public class KillOnParentExitTests : ProcessTestBase
    {
        [Fact]
        public void KillOnParentExit_DefaultsToFalse()
        {
            ProcessStartInfo startInfo = new();

            Assert.False(startInfo.KillOnParentExit);
        }

        [Fact]
        public void KillOnParentExit_CanBeSetToTrue()
        {
            ProcessStartInfo startInfo = new()
            {
                KillOnParentExit = true
            };

            Assert.True(startInfo.KillOnParentExit);
        }

        [Fact]
        public void KillOnParentExit_WithUseShellExecute_Throws()
        {
            ProcessStartInfo startInfo = new("dummy")
            {
                KillOnParentExit = true,
                UseShellExecute = true
            };

            Assert.Throws<InvalidOperationException>(() => Process.Start(startInfo));
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void KillOnParentExit_ProcessStartsAndExitsNormally()
        {
            using Process process = CreateProcess(static () => RemoteExecutor.SuccessExitCode);
            process.StartInfo.KillOnParentExit = true;
            process.Start();

            Assert.True(process.WaitForExit(WaitInMS));
            Assert.Equal(RemoteExecutor.SuccessExitCode, process.ExitCode);
        }

        [PlatformSpecific(TestPlatforms.Windows)]
        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void KillOnParentExit_ProcessStartsAfterParentJoinsAdditionalJob(bool startSuspended, bool restrictInheritance)
        {
            using RemoteInvokeHandle handle = RemoteExecutor.Invoke((startSuspendedString, restrictInheritanceString) =>
            {
                using (Process seed = CreateProcess(static () => RemoteExecutor.SuccessExitCode))
                {
                    seed.StartInfo.KillOnParentExit = true;
                    seed.Start();

                    Assert.True(seed.WaitForExit(WaitInMS));
                    Assert.Equal(RemoteExecutor.SuccessExitCode, seed.ExitCode);
                }

                using SafeFileHandle job = AssignCurrentProcessToNewJob();

                using Process child = CreateProcess(static () => RemoteExecutor.SuccessExitCode);
                child.StartInfo.KillOnParentExit = true;
                child.StartInfo.StartSuspended = bool.Parse(startSuspendedString);
                child.StartInfo.InheritedHandles = bool.Parse(restrictInheritanceString) ? [] : null;
                child.Start();

                if (child.StartInfo.StartSuspended)
                {
                    child.SafeHandle.Resume();
                }

                Assert.True(child.WaitForExit(WaitInMS));
                Assert.Equal(RemoteExecutor.SuccessExitCode, child.ExitCode);

                return RemoteExecutor.SuccessExitCode;
            }, startSuspended.ToString(), restrictInheritance.ToString());
        }

        [PlatformSpecific(TestPlatforms.Windows)]
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void KillOnParentExit_KillsChildrenFromBeforeAndAfterParentJoinsAdditionalJob()
        {
            RemoteInvokeOptions options = new() { CheckExitCode = false };
            options.StartInfo.RedirectStandardInput = true;
            options.StartInfo.RedirectStandardOutput = true;

            using RemoteInvokeHandle parentHandle = RemoteExecutor.Invoke(
                () =>
                {
                    using Process firstChild = CreateProcessLong();
                    firstChild.StartInfo.KillOnParentExit = true;
                    firstChild.Start();
                    Console.WriteLine(firstChild.Id);

                    using SafeFileHandle job = AssignCurrentProcessToNewJob();

                    using Process secondChild = CreateProcessLong();
                    secondChild.StartInfo.KillOnParentExit = true;
                    secondChild.Start();
                    Console.WriteLine(secondChild.Id);

                    _ = Console.ReadLine();
                },
                options);

            int firstChildPid = int.Parse(parentHandle.Process.StandardOutput.ReadLine());
            int secondChildPid = int.Parse(parentHandle.Process.StandardOutput.ReadLine());
            using Process firstChild = Process.GetProcessById(firstChildPid);
            using Process secondChild = Process.GetProcessById(secondChildPid);

            try
            {
                parentHandle.Process.StandardInput.WriteLine("Exit.");

                Assert.True(parentHandle.Process.WaitForExit(WaitInMS));
                Assert.True(firstChild.WaitForExit(WaitInMS));
                Assert.True(secondChild.WaitForExit(WaitInMS));
            }
            finally
            {
                firstChild.Kill();
                secondChild.Kill();
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, false)] // (false, true) is tested by ProcessHandleTests
        public void KillOnParentExit_KillsTheChild_WhenParentExits(bool enabled, bool restrictInheritance)
        {
            RemoteInvokeOptions remoteInvokeOptions = new() { CheckExitCode = false };
            remoteInvokeOptions.StartInfo.RedirectStandardOutput = true;
            remoteInvokeOptions.StartInfo.RedirectStandardInput = true;

            using RemoteInvokeHandle childHandle = RemoteExecutor.Invoke(
                (enabledStr, limitInheritanceStr) =>
                {
                    using Process grandChild = CreateProcessLong();
                    grandChild.StartInfo.KillOnParentExit = bool.Parse(enabledStr);
                    grandChild.StartInfo.InheritedHandles = bool.Parse(limitInheritanceStr) ? [] : null;

                    grandChild.Start();
                    Console.WriteLine(grandChild.Id);

                    // This will block the child until parent provides input.
                    _ = Console.ReadLine();
                },
                enabled.ToString(),
                restrictInheritance.ToString(),
                remoteInvokeOptions);

            int grandChildPid = int.Parse(childHandle.Process.StandardOutput.ReadLine());

            // Obtain a Process instance before the child exits to avoid PID reuse issues.
            using Process grandchild = Process.GetProcessById(grandChildPid);

            try
            {
                childHandle.Process.StandardInput.WriteLine("You can exit now.");

                Assert.True(childHandle.Process.WaitForExit(WaitInMS));
                // Use shorter wait time when the process is expected to survive
                Assert.Equal(enabled, grandchild.WaitForExit(enabled ? WaitInMS : 300));
            }
            finally
            {
                grandchild.Kill();
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, false)] // (false, true) is tested by ProcessHandleTests
        public void KillOnParentExit_KillsTheChild_WhenParentIsKilled(bool enabled, bool restrictInheritance)
        {
            RemoteInvokeOptions remoteInvokeOptions = new() { CheckExitCode = false };
            remoteInvokeOptions.StartInfo.RedirectStandardOutput = true;
            remoteInvokeOptions.StartInfo.RedirectStandardInput = true;

            using RemoteInvokeHandle childHandle = RemoteExecutor.Invoke(
                (enabledStr, limitInheritanceStr) =>
                {
                    using Process grandChild = CreateProcessLong();
                    grandChild.StartInfo.KillOnParentExit = bool.Parse(enabledStr);
                    grandChild.StartInfo.InheritedHandles = bool.Parse(limitInheritanceStr) ? [] : null;

                    grandChild.Start();
                    Console.WriteLine(grandChild.Id);

                    // This will block the child until parent kills it.
                    _ = Console.ReadLine();
                },
                enabled.ToString(),
                restrictInheritance.ToString(),
                remoteInvokeOptions);

            int grandChildPid = int.Parse(childHandle.Process.StandardOutput.ReadLine());

            // Obtain a Process instance before the child is killed to avoid PID reuse issues.
            using Process grandchild = Process.GetProcessById(grandChildPid);

            try
            {
                childHandle.Process.Kill();

                Assert.True(childHandle.Process.WaitForExit(WaitInMS));
                Assert.NotEqual(0, childHandle.Process.ExitCode);
                // Use shorter wait time when the process is expected to survive
                Assert.Equal(enabled, grandchild.WaitForExit(enabled ? WaitInMS : 300));
            }
            finally
            {
                grandchild.Kill();
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true)]
        [InlineData(false)]
        public void KillEntireProcessTree_KillsGrandchild_WhenIntermediateChildHasKillOnParentExit(bool enabled)
        {
            // Mimics the scenario: Process A -> Process B (KillOnParentExit) -> Process C
            // Killing A with entireProcessTree:true should kill C regardless of KillOnParentExit setting.
            RemoteInvokeOptions parentOptions = new() { CheckExitCode = false };
            parentOptions.StartInfo.RedirectStandardOutput = true;
            parentOptions.StartInfo.RedirectStandardInput = true;

            using RemoteInvokeHandle parentHandle = RemoteExecutor.Invoke(
                (enabledStr) =>
                {
                    // This is "Process A". Start "Process B" with KillOnParentExit.
                    // Process B will start "Process C" and report C's PID.
                    using Process child = CreateProcess(() =>
                    {
                        // This is "Process B". Start "Process C" (long-running, no KillOnParentExit).
                        using Process grandChild = CreateProcessLong();
                        grandChild.Start();
                        Console.WriteLine(grandChild.Id);

                        // Block until killed
                        Thread.Sleep(Timeout.Infinite);
                        return RemoteExecutor.SuccessExitCode;
                    });
                    child.StartInfo.KillOnParentExit = bool.Parse(enabledStr);
                    child.StartInfo.RedirectStandardOutput = true;
                    child.Start();

                    // Read grandchild PID from Process B and forward to test
                    string grandChildPidStr = child.StandardOutput.ReadLine();
                    Console.WriteLine(grandChildPidStr);

                    // Block until killed
                    Thread.Sleep(Timeout.Infinite);
                },
                enabled.ToString(),
                parentOptions);

            int grandChildPid = int.Parse(parentHandle.Process.StandardOutput.ReadLine());
            using Process grandchild = Process.GetProcessById(grandChildPid);

            try
            {
                // Kill Process A with entireProcessTree: true
                parentHandle.Process.Kill(entireProcessTree: true);

                Assert.True(parentHandle.Process.WaitForExit(WaitInMS));
                // The grandchild (Process C) should also be killed
                Assert.True(grandchild.WaitForExit(WaitInMS));
            }
            finally
            {
                grandchild.Kill();
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, false)] // (false, true) is tested by ProcessHandleTests
        [OuterLoop("May create a memory dump")]
        public void KillOnParentExit_KillsTheChild_WhenParentCrashes(bool enabled, bool restrictInheritance)
        {
            RemoteInvokeOptions remoteInvokeOptions = new() { CheckExitCode = false };
            remoteInvokeOptions.StartInfo.RedirectStandardOutput = true;
            remoteInvokeOptions.StartInfo.RedirectStandardInput = true;

            using RemoteInvokeHandle childHandle = RemoteExecutor.Invoke(
                (enabledStr, limitInheritanceStr) =>
                {
                    using Process grandChild = CreateProcessLong();
                    grandChild.StartInfo.KillOnParentExit = bool.Parse(enabledStr);
                    grandChild.StartInfo.InheritedHandles = bool.Parse(limitInheritanceStr) ? [] : null;

                    grandChild.Start();
                    Console.WriteLine(grandChild.Id);

                    // This will block the child until parent writes input.
                    _ = Console.ReadLine();

                    // Guaranteed Access Violation - write to null pointer
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.WriteInt32(IntPtr.Zero, 42);
                    }
                },
                enabled.ToString(),
                restrictInheritance.ToString(),
                remoteInvokeOptions);

            int grandChildPid = int.Parse(childHandle.Process.StandardOutput.ReadLine());

            // Obtain a Process instance before the child crashes to avoid PID reuse issues.
            using Process grandchild = Process.GetProcessById(grandChildPid);

            try
            {
                childHandle.Process.StandardInput.WriteLine("One AccessViolationException please.");

                Assert.True(childHandle.Process.WaitForExit(WaitInMS));
                Assert.NotEqual(0, childHandle.Process.ExitCode);
                // Use shorter wait time when the process is expected to survive
                Assert.Equal(enabled, grandchild.WaitForExit(enabled ? WaitInMS : 300));
            }
            finally
            {
                grandchild.Kill();
            }
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern unsafe SafeFileHandle CreateJobObjectW(IntPtr jobAttributes, IntPtr name);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern unsafe bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);

        private static SafeFileHandle AssignCurrentProcessToNewJob()
        {
            SafeFileHandle job;
            // SAFETY: To be audited
            unsafe
            {
                job = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
            }
            if (job.IsInvalid)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }

            using Process currentProcess = Process.GetCurrentProcess();
            // SAFETY: To be audited
            unsafe
            {
                if (!AssignProcessToJobObject(job, currentProcess.SafeHandle))
                {
                    int error = Marshal.GetLastPInvokeError();
                    job.Dispose();
                    throw new Win32Exception(error);
                }
            }

            return job;
        }
    }
}
