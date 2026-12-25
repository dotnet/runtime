// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Security;
using Xunit;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Microsoft.Win32.SafeHandles;

namespace System.Diagnostics.Tests
{
    public partial class ProcessTests : ProcessTestBase
    {
        private static bool IsRemoteExecutorSupportedAndPrivilegedProcess => RemoteExecutor.IsSupported && PlatformDetection.IsPrivilegedProcess;

        [Fact]
        private void TestWindowApisUnix()
        {
            // This tests the hardcoded implementations of these APIs on Unix.
            using (Process p = Process.GetCurrentProcess())
            {
                Assert.True(p.Responding);
                Assert.Equal(string.Empty, p.MainWindowTitle);
                Assert.False(p.CloseMainWindow());
                Assert.Throws<InvalidOperationException>(()=>p.WaitForInputIdle());
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void MainWindowHandle_GetUnix_ReturnsDefaultValue()
        {
            CreateDefaultProcess();

            Assert.Equal(IntPtr.Zero, _process.MainWindowHandle);
        }

        [Fact]
        public void TestProcessOnRemoteMachineUnix()
        {
            Process currentProcess = Process.GetCurrentProcess();

            Assert.Throws<PlatformNotSupportedException>(() => Process.GetProcessesByName(currentProcess.ProcessName, "127.0.0.1"));
            Assert.Throws<PlatformNotSupportedException>(() => Process.GetProcessById(currentProcess.Id, "127.0.0.1"));
        }

        [Theory]
        [MemberData(nameof(MachineName_Remote_TestData))]
        public void GetProcessesByName_RemoteMachineNameUnix_ThrowsPlatformNotSupportedException(string machineName)
        {
            Process currentProcess = Process.GetCurrentProcess();
            Assert.Throws<PlatformNotSupportedException>(() => Process.GetProcessesByName(currentProcess.ProcessName, machineName));
        }

        [Fact]
        public void TestRootGetProcessById()
        {
            Process p = Process.GetProcessById(1);
            Assert.Equal(1, p.Id);
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.FreeBSD)]
        [OuterLoop("Exercises process enumeration while other processes are exiting")]
        public async Task GetProcesses_AndKillTree_WhileProcessesExit()
        {
            using Process current = Process.GetCurrentProcess();
            string processName = current.ProcessName;
            using var stop = new CancellationTokenSource();
            using var started = new ManualResetEventSlim();

            Task churn = Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < 1000 && !stop.IsCancellationRequested; i++)
                    {
                        using Process child = Process.Start("/bin/sh", "-c \"exit 0\"");
                        started.Set();
                        try
                        {
                            Assert.True(child.WaitForExit(WaitInMS));
                            Assert.Equal(0, child.ExitCode);
                        }
                        finally
                        {
                            if (!child.HasExited)
                            {
                                child.Kill();
                                Assert.True(child.WaitForExit(WaitInMS));
                            }
                        }
                    }
                }
                finally
                {
                    started.Set();
                }
            });

            try
            {
                Assert.True(started.Wait(WaitInMS));

                // Exercise both enumeration paths. A process disappearing between the
                // PID list and the individual queries should not invalidate the snapshot.
                for (int i = 0; i < 100; i++)
                {
                    Process[] processes = i % 2 == 0 ? Process.GetProcesses() : Process.GetProcessesByName(processName);
                    try
                    {
                        Assert.Contains(processes, p => p.Id == current.Id);
                    }
                    finally
                    {
                        foreach (Process process in processes)
                        {
                            process.Dispose();
                        }
                    }

                    if (i == 0)
                    {
                        // This also enumerates processes to check whether the target
                        // is an ancestor of the caller. Only terminate our own child.
                        //
                        // Start the process directly to avoid registering it for deferred
                        // test cleanup. We must terminate it before disposing it even if
                        // process-tree termination throws.
                        using Process target = Process.Start("/bin/sleep", "600");

                        try
                        {
                            target.Kill(entireProcessTree: true);
                            Assert.True(target.WaitForExit(WaitInMS));
                        }
                        finally
                        {
                            if (!target.HasExited)
                            {
                                target.Kill();
                                Assert.True(target.WaitForExit(WaitInMS));
                            }
                        }
                    }
                }
            }
            finally
            {
                stop.Cancel();
                await churn;
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void ProcessStart_UseShellExecute_OnLinux_ThrowsIfNoProgramInstalled()
        {
            if (!s_allowedProgramsToRun.Any(program => IsProgramInstalled(program)))
            {
                Console.WriteLine($"None of the following programs were installed on this machine: {string.Join(",", s_allowedProgramsToRun)}.");
                Assert.Throws<Win32Exception>(() => Process.Start(new ProcessStartInfo { UseShellExecute = true, FileName = Environment.CurrentDirectory }));
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux | TestPlatforms.FreeBSD)]
        public void ProcessStart_UseShellExecute_OnUnix_ThrowsWhenNoOpenerOnPath()
        {
            RemoteInvokeOptions options = new RemoteInvokeOptions();
            options.StartInfo.EnvironmentVariables["PATH"] = string.Empty;

            RemoteExecutor.Invoke(() =>
            {
                Win32Exception exception = Assert.Throws<Win32Exception>(() => Process.Start(new ProcessStartInfo { UseShellExecute = true, FileName = Environment.CurrentDirectory }));
                Assert.Equal(Interop.Errors.ERROR_NO_ASSOCIATION, exception.NativeErrorCode);
            }, options).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [OuterLoop("Opens program")]
        [SkipOnPlatform(TestPlatforms.MacCatalyst, "In App Sandbox mode, the process doesn't have read access to the binary.")]
        [SkipOnPlatform(TestPlatforms.iOS | TestPlatforms.tvOS | TestPlatforms.Android | TestPlatforms.Browser, "Not supported on iOS/tvOS/Android/Browser.")]
        public void ProcessStart_DirectoryNameInCurDirectorySameAsFileNameInExecDirectory_Success()
        {
            Directory.CreateDirectory(Path.Combine(TestDirectory, "dotnet"));

            RemoteExecutor.Invoke(StartDotnet, new RemoteInvokeOptions
            {
                StartInfo = new ProcessStartInfo { WorkingDirectory = TestDirectory }
            }).Dispose();

            static void StartDotnet()
            {
                string fileToOpen = "dotnet";
                using (var px = Process.Start(fileToOpen))
                {
                    Assert.NotNull(px);
                }
            }
        }

        [Fact]
        [OuterLoop]
        [SkipOnPlatform(TestPlatforms.iOS | TestPlatforms.tvOS | TestPlatforms.Android | TestPlatforms.Browser, "Not supported on iOS/tvOS/Android/Browser.")]
        public void ProcessStart_UseShellExecute_OnUnix_OpenMissingFile_DoesNotThrow()
        {
            if (OperatingSystem.IsLinux() &&
                s_allowedProgramsToRun.FirstOrDefault(program => IsProgramInstalled(program)) == null)
            {
                return;
            }
            string fileToOpen = Path.Combine(Environment.CurrentDirectory, "_no_such_file.TXT");
            using (var px = Process.Start(new ProcessStartInfo { UseShellExecute = true, FileName = fileToOpen }))
            {
                Assert.NotNull(px);
                px.Kill();
                px.WaitForExit();
                Assert.True(px.HasExited);
            }
        }

        [Theory, InlineData(true), InlineData(false)]
        [OuterLoop("Opens program")]
        [SkipOnPlatform(TestPlatforms.iOS | TestPlatforms.tvOS | TestPlatforms.Android | TestPlatforms.Browser, "Not supported on iOS/tvOS/Android/Browser.")]
        public void ProcessStart_UseShellExecute_OnUnix_SuccessWhenProgramInstalled(bool isFolder)
        {
            string programToOpen = s_allowedProgramsToRun.FirstOrDefault(program => IsProgramInstalled(program));
            string fileToOpen;
            if (isFolder)
            {
                fileToOpen = Environment.CurrentDirectory;
            }
            else
            {
                fileToOpen = GetTestFilePath() + ".txt";
                File.WriteAllText(fileToOpen, $"{nameof(ProcessStart_UseShellExecute_OnUnix_SuccessWhenProgramInstalled)}");
            }

            if (OperatingSystem.IsMacOS() || programToOpen != null)
            {
                using (var px = Process.Start(new ProcessStartInfo { UseShellExecute = true, FileName = fileToOpen }))
                {
                    Assert.NotNull(px);
                    if (!OperatingSystem.IsMacOS()) // on OSX, process name is dotnet for some reason. Refer to https://github.com/dotnet/runtime/issues/23525
                    {
                        // ProcessName may transiently reflect the parent's thread name immediately
                        // after Process.Start if execve() hasn't finished updating it yet, so retry briefly.
                        RetryHelper.Execute(() =>
                        {
                            px.Refresh();
                            Assert.Equal(programToOpen, px.ProcessName);
                        });
                    }
                    px.Kill();
                    px.WaitForExit();
                    Assert.True(px.HasExited);
                }
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Linux)] // test reads /proc/<pid>/stat and /proc/<pid>/cmdline
        public void ProcessNameMatchesScriptName()
        {
            string scriptName = GetTestFileName();
            string filename = Path.Combine(TestDirectory, scriptName);
            File.WriteAllText(filename, $"#!/bin/sh\nsleep 600\n"); // sleep 10 min.
            File.SetUnixFileMode(filename, ExecutablePermissions);

            using SafeFileHandle nullHandle = File.OpenNullHandle();
            ProcessStartInfo psi = new(filename)
            {
                StandardOutputHandle = nullHandle,
                StandardErrorHandle= nullHandle
            };
            using (var process = Process.Start(psi))
            {
                try
                {
                    // The child's procfs state and ProcessName may transiently reflect the parent
                    // immediately after Process.Start if execve() hasn't finished updating them yet, so retry briefly.
                    RetryHelper.Execute(() =>
                    {
                        string stat = File.ReadAllText($"/proc/{process.Id}/stat");
                        Assert.Contains($"({scriptName.Substring(0, 15)})", stat);
                        string cmdline = File.ReadAllText($"/proc/{process.Id}/cmdline");
                        Assert.Equal($"/bin/sh\0{filename}\0", cmdline);

                        process.Refresh();
                        Assert.Equal(scriptName, process.ProcessName);
                    });
                }
                finally
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit();
                }
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void ProcessStart_SkipsNonExecutableFilesInCurrentDirectory()
        {
            const string ScriptName = "script";

            // Create an executable script on PATH
            string pathDir = Path.Combine(TestDirectory, "Path1");
            Directory.CreateDirectory(pathDir);
            WriteScriptFile(pathDir, ScriptName, returnValue: 42);

            // Create a non-executable file named ScriptName in the working directory
            string workDir = Path.Combine(TestDirectory, "WorkDir");
            Directory.CreateDirectory(workDir);
            File.WriteAllText(Path.Combine(workDir, ScriptName), "Not executable");

            RemoteInvokeOptions options = new RemoteInvokeOptions();
            options.StartInfo.EnvironmentVariables["PATH"] = pathDir;
            options.StartInfo.WorkingDirectory = workDir;
            RemoteExecutor.Invoke(() =>
            {
                using (var px = Process.Start(new ProcessStartInfo { FileName = ScriptName }))
                {
                    Assert.NotNull(px);
                    px.WaitForExit();
                    Assert.True(px.HasExited);
                    Assert.Equal(42, px.ExitCode);
                }
            }, options).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void ProcessStart_SkipsNonExecutableFilesOnPATH()
        {
            const string ScriptName = "script";

            // Create a directory named ScriptName.
            string path1 = Path.Combine(TestDirectory, "Path1");
            Directory.CreateDirectory(Path.Combine(path1, ScriptName));

            // Create a non-executable file named ScriptName
            string path2 = Path.Combine(TestDirectory, "Path2");
            Directory.CreateDirectory(path2);
            File.WriteAllText(Path.Combine(path2, ScriptName), "Not executable");

            // Create an executable script named ScriptName
            string path3 = Path.Combine(TestDirectory, "Path3");
            Directory.CreateDirectory(path3);
            string filename = WriteScriptFile(path3, ScriptName, returnValue: 42);

            // Process.Start ScriptName with the above on PATH.
            RemoteInvokeOptions options = new RemoteInvokeOptions();
            options.StartInfo.EnvironmentVariables["PATH"] = $"{path1}:{path2}:{path3}";
            RemoteExecutor.Invoke(() =>
            {
                using (var px = Process.Start(new ProcessStartInfo { FileName = ScriptName }))
                {
                    Assert.NotNull(px);
                    px.WaitForExit();
                    Assert.True(px.HasExited);
                    Assert.Equal(42, px.ExitCode);
                }
            }, options).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)] // s_allowedProgramsToRun is Linux specific
        public void ProcessStart_UseShellExecute_OnUnix_FallsBackWhenNotRealExecutable()
        {
            // Create a script that we'll use to 'open' the file by putting it on PATH
            // with the appropriate name.
            string path = Path.Combine(TestDirectory, "Path");
            Directory.CreateDirectory(path);
            WriteScriptFile(path, s_allowedProgramsToRun[0], returnValue: 42);

            // Create a file that has the x-bit set, but which isn't a valid script.
            string filename = WriteScriptFile(TestDirectory, GetTestFileName(), returnValue: 0);
            File.WriteAllText(filename, $"not a script");
            File.SetUnixFileMode(filename, ExecutablePermissions);

            RemoteInvokeOptions options = new RemoteInvokeOptions();
            options.StartInfo.EnvironmentVariables["PATH"] = path;
            RemoteExecutor.Invoke(fileToOpen =>
            {
                using (var px = Process.Start(new ProcessStartInfo { UseShellExecute = true, FileName = fileToOpen }))
                {
                    Assert.NotNull(px);
                    px.WaitForExit();
                    Assert.True(px.HasExited);
                    Assert.Equal(42, px.ExitCode);
                }
            }, filename, options).Dispose();
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Linux)] // test relies on xdg-open
        public void ProcessStart_UseShellExecute_OnUnix_DocumentFile_IgnoresArguments()
        {
            Assert.Equal("xdg-open", s_allowedProgramsToRun[0]);

            if (!IsProgramInstalled("xdg-open"))
            {
                return;
            }

            // Open a file that doesn't exist with an argument that xdg-open considers invalid.
            var startInfo = new ProcessStartInfo { UseShellExecute = true, FileName = "/nosuchfile", Arguments = "invalid_arg" };
            startInfo.Environment.Remove("DISPLAY"); // Get rid of DISPLAY environment variable as this causes spurious test failures.
            using (var px = Process.Start(startInfo))
            {
                Assert.NotNull(px);
                px.WaitForExit();
                // xdg-open returns different failure exit codes, 1 indicates an error in command line syntax.
                Assert.NotEqual(0, px.ExitCode); // the command failed
                Assert.NotEqual(1, px.ExitCode); // the failure is not due to the invalid argument
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void ProcessStart_UseShellExecute_OnUnix_Executable_PassesArguments()
        {
            string testFilePath = GetTestFilePath();
            Assert.False(File.Exists(testFilePath));

            // Start a process that will create a file pass the filename as Arguments.
            using (var px = Process.Start(new ProcessStartInfo { UseShellExecute = true,
                                                                 FileName = "touch",
                                                                 Arguments = testFilePath }))
            {
                Assert.NotNull(px);
                px.WaitForExit();
                Assert.Equal(0, px.ExitCode);
            }

            Assert.True(File.Exists(testFilePath));
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData((string)null, true)]
        [InlineData("", true)]
        [InlineData("open", true)]
        [InlineData("Open", true)]
        [InlineData("invalid", false)]
        [PlatformSpecific(TestPlatforms.Linux)] // s_allowedProgramsToRun is Linux specific
        public void ProcessStart_UseShellExecute_OnUnix_ValidVerbs(string? verb, bool isValid)
        {
            // Create a script that we'll use to 'open' the file by putting it on PATH
            // with the appropriate name.
            string path = Path.Combine(TestDirectory, "Path");
            Directory.CreateDirectory(path);
            WriteScriptFile(path, s_allowedProgramsToRun[0], returnValue: 42);

            RemoteInvokeOptions options = new RemoteInvokeOptions();
            options.StartInfo.EnvironmentVariables["PATH"] = path;
            RemoteExecutor.Invoke((argVerb, argValid) =>
            {
                if (argVerb == "<null>")
                {
                    argVerb = null;
                }

                var psi = new ProcessStartInfo { UseShellExecute = true, FileName = "/", Verb = argVerb };
                if (bool.Parse(argValid))
                {
                    using (var px = Process.Start(psi))
                    {
                        Assert.NotNull(px);
                        px.WaitForExit();
                        Assert.True(px.HasExited);
                        Assert.Equal(42, px.ExitCode);
                    }
                }
                else
                {
                    Assert.Throws<Win32Exception>(() => Process.Start(psi));
                }
            }, verb ?? "<null>", isValid.ToString(), options).Dispose();
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void ProcessStart_OnLinux_UsesSpecifiedProgram()
        {
            const string Program = "sleep";

            using (var px = Process.Start(Program, "60"))
            {
                try
                {
                    // ProcessName may transiently reflect the parent's thread name immediately
                    // after fork() if execve() hasn't completed yet in the child, so retry briefly.
                    RetryHelper.Execute(() =>
                    {
                        px.Refresh();
                        Assert.Equal(Program, px.ProcessName);
                    });
                }
                finally
                {
                    px.Kill();
                    px.WaitForExit();
                }
                Assert.True(px.HasExited);
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void ProcessStart_OnLinux_UsesSpecifiedProgramUsingArgumentList()
        {
            const string Program = "sleep";

            ProcessStartInfo psi = new ProcessStartInfo(Program);
            psi.ArgumentList.Add("60");
            using (var px = Process.Start(psi))
            {
                try
                {
                    // ProcessName may transiently reflect the parent's thread name immediately
                    // after fork() if execve() hasn't completed yet in the child, so retry briefly.
                    RetryHelper.Execute(() =>
                    {
                        px.Refresh();
                        Assert.Equal(Program, px.ProcessName);
                    });
                }
                finally
                {
                    px.Kill();
                    px.WaitForExit();
                }
                Assert.True(px.HasExited);
            }
        }

        [Theory, InlineData("/usr/bin/open"), InlineData("/usr/bin/nano")]
        [PlatformSpecific(TestPlatforms.OSX | TestPlatforms.MacCatalyst)]
        [OuterLoop("Opens program")]
        public void ProcessStart_OpenFileOnOsx_UsesSpecifiedProgram(string programToOpenWith)
        {
            string fileToOpen = GetTestFilePath() + ".txt";
            File.WriteAllText(fileToOpen, $"{nameof(ProcessStart_OpenFileOnOsx_UsesSpecifiedProgram)}");
            using (var px = Process.Start(programToOpenWith, fileToOpen))
            {
                // Assert.Equal(programToOpenWith, px.ProcessName); // on OSX, process name is dotnet for some reason. Refer to https://github.com/dotnet/runtime/issues/23525
                Console.WriteLine($"in OSX, {nameof(programToOpenWith)} is {programToOpenWith}, while {nameof(px.ProcessName)} is {px.ProcessName}.");
                px.Kill();
                px.WaitForExit();
                Assert.True(px.HasExited);
            }
        }

        [Theory, InlineData("Safari"), InlineData("\"Google Chrome\"")]
        [PlatformSpecific(TestPlatforms.OSX | TestPlatforms.MacCatalyst)]
        [OuterLoop("Opens browser")]
        public void ProcessStart_OpenUrl_UsesSpecifiedApplication(string applicationToOpenWith)
        {
            using (var px = Process.Start("/usr/bin/open", "https://github.com/dotnet/corefx -a " + applicationToOpenWith))
            {
                Assert.NotNull(px);
                px.Kill();
                px.WaitForExit();
                Assert.True(px.HasExited);
            }
        }

        [Theory, InlineData("-a Safari"), InlineData("-a \"Google Chrome\"")]
        [PlatformSpecific(TestPlatforms.OSX | TestPlatforms.MacCatalyst)]
        [OuterLoop("Opens browser")]
        public void ProcessStart_UseShellExecuteTrue_OpenUrl_SuccessfullyReadsArgument(string arguments)
        {
            var startInfo = new ProcessStartInfo { UseShellExecute = true, FileName = "https://github.com/dotnet/corefx", Arguments = arguments };
            using (var px = Process.Start(startInfo))
            {
                Assert.NotNull(px);
                px.Kill();
                px.WaitForExit();
                Assert.True(px.HasExited);
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.OSX)]
        [InlineData(false)]
        [InlineData(true)]
        public void FileDescriptorLimit_RaisedOnStartup_OSX(bool startAboveTarget)
        {
            // On startup the runtime raises the soft RLIMIT_NOFILE to the hard limit, capped at kern.maxfilesperproc,
            // and keeps a soft limit that is already higher. Set the soft limit in a child and check it in a grandchild.
            RemoteExecutor.Invoke(static (string startAboveTargetArg) =>
            {
                Interop.Sys.RLimit limit;
                int maxFilesPerProc;
                nint size = sizeof(int);
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(0, Interop.Sys.GetRLimit(Interop.Sys.RlimitResources.RLIMIT_NOFILE, out limit));
                    Assert.Equal(0, sysctlbyname("kern.maxfilesperproc", &maxFilesPerProc, &size, null, 0));
                }

                ulong target = Math.Min(limit.MaximumLimit, (ulong)maxFilesPerProc);
                ulong expected;
                if (bool.Parse(startAboveTargetArg))
                {
                    if (limit.MaximumLimit <= target + 100)
                    {
                        return; // The hard limit doesn't leave room above the target.
                    }

                    limit.CurrentLimit = expected = target + 100;
                }
                else
                {
                    limit.CurrentLimit = Math.Min(256, limit.MaximumLimit);
                    expected = target;
                }

                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(0, Interop.Sys.SetRLimit(Interop.Sys.RlimitResources.RLIMIT_NOFILE, ref limit));
                }

                RemoteExecutor.Invoke(static (string expectedArg) =>
                {
                    Interop.Sys.RLimit childLimit;
                    // SAFETY: To be audited
                    unsafe
                    {
                        Assert.Equal(0, Interop.Sys.GetRLimit(Interop.Sys.RlimitResources.RLIMIT_NOFILE, out childLimit));
                    }

                    Assert.Equal(ulong.Parse(expectedArg), childLimit.CurrentLimit);
                }, expected.ToString(CultureInfo.InvariantCulture)).Dispose();
            }, startAboveTarget.ToString()).Dispose();
        }

        public static TheoryData<string[]> StartOSXProcessWithArgumentList => new TheoryData<string[]>
        {
            { new string[] { "-a", "Safari" } },
            { new string[] { "-a", "\"Google Chrome\"" } }
        };

        [Theory,
            MemberData(nameof(StartOSXProcessWithArgumentList))]
        [PlatformSpecific(TestPlatforms.OSX | TestPlatforms.MacCatalyst)]
        [OuterLoop("Opens browser")]
        public void ProcessStart_UseShellExecuteTrue_OpenUrl_SuccessfullyReadsArgumentArray(string[] argumentList)
        {
            var startInfo = new ProcessStartInfo { UseShellExecute = true, FileName = "https://github.com/dotnet/corefx"};

            foreach (string item in argumentList)
            {
                startInfo.ArgumentList.Add(item);
            }

            using (var px = Process.Start(startInfo))
            {
                Assert.NotNull(px);
                px.Kill();
                px.WaitForExit();
                Assert.True(px.HasExited);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPrivilegedProcess))]
        public void TestPriorityClassUnix()
        {
            CreateDefaultProcess();

            ProcessPriorityClass priorityClass = _process.PriorityClass;

            _process.PriorityClass = ProcessPriorityClass.Idle;
            Assert.Equal(ProcessPriorityClass.Idle, _process.PriorityClass);

            try
            {
                _process.PriorityClass = ProcessPriorityClass.High;
                Assert.Equal(ProcessPriorityClass.High, _process.PriorityClass);

                _process.PriorityClass = ProcessPriorityClass.Normal;
                Assert.Equal(ProcessPriorityClass.Normal, _process.PriorityClass);

                _process.PriorityClass = priorityClass;
            }
            catch (Win32Exception ex)
            {
                Assert.False(PlatformDetection.IsPrivilegedProcess, $"Failed even though superuser {ex.ToString()}");
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPrivilegedProcess))]
        public void TestBasePriorityOnUnix()
        {
            CreateDefaultProcess();

            ProcessPriorityClass originalPriority = _process.PriorityClass;
            Assert.Equal(ProcessPriorityClass.Normal, originalPriority);
            SetAndCheckBasePriority(ProcessPriorityClass.Idle, 19);

            try
            {
                SetAndCheckBasePriority(ProcessPriorityClass.Normal, 0);
                SetAndCheckBasePriority(ProcessPriorityClass.High, -11);
                _process.PriorityClass = originalPriority;
            }
            catch (Win32Exception ex)
            {
                Assert.False(PlatformDetection.IsPrivilegedProcess, $"Failed even though superuser {ex.ToString()}");
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.iOS | TestPlatforms.tvOS | TestPlatforms.MacCatalyst, "Not supported on iOS, tvOS, or MacCatalyst.")]
        public void TestStartOnUnixWithBadPermissions()
        {
            string path = GetTestFilePath();
            File.Create(path).Dispose();
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

            Win32Exception e = Assert.Throws<Win32Exception>(() => Process.Start(path));
            Assert.NotEqual(0, e.NativeErrorCode);
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.iOS | TestPlatforms.tvOS, "Not supported on iOS or tvOS.")]
        public void TestStartOnUnixWithBadFormat()
        {
            string path = GetTestFilePath();
            File.Create(path).Dispose();
            File.SetUnixFileMode(path, ExecutablePermissions);

            Win32Exception e = Assert.Throws<Win32Exception>(() => Process.Start(path));
            Assert.NotEqual(0, e.NativeErrorCode);
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestStartWithNonExistingUserThrows()
        {
            Process p = CreateProcessPortable(RemotelyInvokable.Dummy);
            p.StartInfo.UserName = "DoesNotExist";
            Assert.Throws<Win32Exception>(() => p.Start());
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void TestExitCodeKilledChild()
        {
            using (Process p = CreateProcessLong())
            {
                p.Start();
                p.Kill();
                p.WaitForExit();

                // SIGKILL may change per platform
                const int SIGKILL = 9; // Linux, macOS, FreeBSD, ...
                Assert.Equal(128 + SIGKILL, p.ExitCode);
            }
        }

        private static int CheckUserAndGroupIds(string userId, string groupId, string groupIdsJoined, string checkGroupsExact)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(userId, getuid().ToString());
                Assert.Equal(userId, geteuid().ToString());
                Assert.Equal(groupId, getgid().ToString());
                Assert.Equal(groupId, getegid().ToString());
            }

            var expectedGroups = new HashSet<uint>(groupIdsJoined.Split(',').Select(s => uint.Parse(s)));

            if (bool.Parse(checkGroupsExact))
            {
                AssertExtensions.Equal(expectedGroups, GetGroups());
            }
            else
            {
                Assert.Subset(expectedGroups, GetGroups());
            }

            return RemoteExecutor.SuccessExitCode;
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "Bionic is not normal Linux, has no normal users/groups")]
        public void TestCheckChildProcessUserAndGroupIds()
        {
            string userName = GetCurrentRealUserName();
            string userId = GetUserId(userName);
            string userGroupId = GetUserGroupId(userName);
            string userGroupIds = GetUserGroupIds(userName);
            // If this test runs as the user, we expect to be able to match the user groups exactly.
            // Except on OSX, where getgrouplist may return a list of groups truncated to NGROUPS_MAX.
            bool checkGroupsExact;
            // SAFETY: To be audited
            unsafe
            {
                checkGroupsExact = userId == geteuid().ToString() &&
                                        !OperatingSystem.IsMacOS();
            }

            // Start as username
            var invokeOptions = new RemoteInvokeOptions();
            invokeOptions.StartInfo.UserName = userName;
            using (RemoteInvokeHandle handle = RemoteExecutor.Invoke(CheckUserAndGroupIds, userId, userGroupId, userGroupIds, checkGroupsExact.ToString(),
                                                            invokeOptions))
            { }
        }

        /// <summary>
        /// Tests when running as root and starting a new process as a normal user,
        /// the new process doesn't have elevated privileges.
        /// </summary>
        [ConditionalTheory(typeof(ProcessTests), nameof(IsRemoteExecutorSupportedAndPrivilegedProcess))]
        [InlineData(true)]
        [InlineData(false)]
        public void TestCheckChildProcessUserAndGroupIdsElevated(bool useRootGroups)
        {
            Func<string, string, int> runsAsRoot = (string username, string useRootGroupsArg) =>
            {
                // Verify we are root
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(0U, getuid());
                    Assert.Equal(0U, geteuid());
                    Assert.Equal(0U, getgid());
                    Assert.Equal(0U, getegid());
                }

                string userId = GetUserId(username);
                string userGroupId = GetUserGroupId(username);
                string userGroupIds = GetUserGroupIds(username);

                if (bool.Parse(useRootGroupsArg))
                {
                    uint rootGroups = 0;
                    int setGroupsRv;
                    // SAFETY: To be audited
                    unsafe
                    {
                        setGroupsRv = setgroups(1, &rootGroups);
                    }
                    Assert.Equal(0, setGroupsRv);
                }

                // On systems with a low value of NGROUPS_MAX (e.g 16 on OSX), the groups may be truncated.
                // On Linux NGROUPS_MAX is 65536, so we expect to see every group.
                bool checkGroupsExact = OperatingSystem.IsLinux();

                // Start as username
                var invokeOptions = new RemoteInvokeOptions();
                invokeOptions.StartInfo.UserName = username;
                using (RemoteInvokeHandle handle = RemoteExecutor.Invoke(CheckUserAndGroupIds, userId, userGroupId, userGroupIds, checkGroupsExact.ToString(), invokeOptions))
                { }

                return RemoteExecutor.SuccessExitCode;
            };

            // Start as root
            string userName = GetCurrentRealUserName();
            using (RemoteInvokeHandle handle = RemoteExecutor.Invoke(runsAsRoot, userName, useRootGroups.ToString(),
                                                            new RemoteInvokeOptions { RunAsSudo = true }))
            { }
        }

        private static string GetUserId(string username)
            => StartAndReadToEnd("id", new[] { "-u", username }).Trim('\n');

        private static string GetUserGroupId(string username)
            => StartAndReadToEnd("id", new[] { "-g", username }).Trim('\n');

        private static string GetUserGroupIds(string username)
        {
            string[] groupIds = StartAndReadToEnd("id", new[] { "-G", username })
                                    .Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(",", groupIds.Select(s => uint.Parse(s)).OrderBy(id => id));
        }

        private static string GetCurrentRealUserName()
        {
            string realUserName = Environment.IsPrivilegedProcess ?
                Environment.GetEnvironmentVariable("SUDO_USER") :
                Environment.UserName;

            Assert.NotNull(realUserName);
            Assert.NotEqual("root", realUserName);

            return realUserName;
        }

        /// <summary>
        /// Tests whether child processes are reaped (cleaning up OS resources)
        /// when they terminate.
        /// </summary>
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)] // Test uses Linux specific '/proc' filesystem
        public async Task TestChildProcessCleanup()
        {
            using (Process process = CreateShortProcess())
            {
                process.Start();
                bool processReaped = await TryWaitProcessReapedAsync(process.Id, timeoutMs: 30000);
                Assert.True(processReaped);
            }
        }

        /// <summary>
        /// Tests whether child processes are reaped (cleaning up OS resources)
        /// when they terminate after the Process was Disposed.
        /// </summary>
        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        [PlatformSpecific(TestPlatforms.Linux)] // Test uses Linux specific '/proc' filesystem
        public async Task TestChildProcessCleanupAfterDispose(bool shortProcess, bool enableEvents)
        {
            // We test using a long and short process. The long process will terminate after Dispose,
            // The short process will terminate at the same time, possibly revealing race conditions.
            int processId = -1;
            using (Process process = shortProcess ? CreateShortProcess() : CreateSleepProcess(durationMs: 500))
            {
                process.Start();
                processId = process.Id;
                if (enableEvents)
                {
                    // Dispose will disable the Exited event.
                    // We enable it to check this doesn't cause issues for process reaping.
                    process.EnableRaisingEvents = true;
                }
            }
            bool processReaped = await TryWaitProcessReapedAsync(processId, timeoutMs: 30000);
            Assert.True(processReaped);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.OSX)]
        [InlineData(false)]
        [InlineData(true)]
        public void WaitForExit_StoppedChild_DoesNotPreventReapingOtherChildren(bool useAsync)
        {
            RemoteExecutor.Invoke(async useAsyncString =>
            {
                const uint StoppedProcessStatus = 4; // SSTOP in sys/proc.h.
                using Process stopped = Process.Start("/bin/sleep", "300");
                using Process exiting = Process.Start("/bin/sleep", "300");
                int stoppedPid = stopped.Id;
                int exitingPid = exiting.Id;
                int killSignal;
                // SAFETY: To be audited
                unsafe
                {
                    killSignal = Interop.Sys.GetPlatformSignalNumber(PosixSignal.SIGKILL);
                }
                using var sigChildReceived = new ManualResetEventSlim();
                using PosixSignalRegistration registration = PosixSignalRegistration.Create(PosixSignal.SIGCHLD, context =>
                {
                    context.Cancel = true;
                    sigChildReceived.Set();
                });

                try
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Assert.Equal(0, Interop.Sys.Kill(stoppedPid, Interop.Sys.GetPlatformSIGSTOP()));
                    }

                    Assert.True(SpinWait.SpinUntil(
                        () => Interop.libproc.GetProcessInfoById(stoppedPid) is { } info &&
                            info.pbsd.pbi_status == StoppedProcessStatus, WaitInMS));

                    sigChildReceived.Reset();
                    // SAFETY: To be audited
                    unsafe
                    {
                        Assert.Equal(0, Interop.Sys.Kill(Environment.ProcessId, Interop.Sys.GetPlatformSignalNumber(PosixSignal.SIGCHLD)));
                        Assert.True(sigChildReceived.Wait(WaitInMS));

                        Assert.Equal(0, Interop.Sys.Kill(exitingPid, killSignal));
                    }
                    if (bool.Parse(useAsyncString))
                    {
                        using var cts = new CancellationTokenSource(WaitInMS);
                        await exiting.WaitForExitAsync(cts.Token);
                    }
                    else
                    {
                        Assert.True(exiting.WaitForExit(WaitInMS));
                    }
                    Assert.True(exiting.HasExited);
                }
                finally
                {
                    // Bypass managed process locks so cleanup also works if the reaper is stuck.
                    // SAFETY: To be audited
                    unsafe
                    {
                        Assert.Equal(0, Interop.Sys.Kill(stoppedPid, killSignal));
                    }
                    Assert.True(stopped.WaitForExit(WaitInMS));
                    exiting.Kill();
                    Assert.True(exiting.WaitForExit(WaitInMS));
                }

                return RemoteExecutor.SuccessExitCode;
            }, useAsync.ToString()).Dispose();
        }

        private static Process CreateShortProcess()
        {
            Process process = new Process();
            process.StartInfo.FileName = "uname";
            return process;
        }

        private static async Task<bool> TryWaitProcessReapedAsync(int pid, int timeoutMs)
        {
            const int SleepTimeMs = 50;
            // When the process is reaped, the '/proc/<pid>' directory to disappears.
            bool procPidExists = true;
            for (int attempt = 0; attempt < (timeoutMs / SleepTimeMs); attempt++)
            {
                procPidExists = Directory.Exists("/proc/" + pid);
                if (procPidExists)
                {
                    await Task.Delay(SleepTimeMs);
                }
                else
                {
                    break;
                }
            }
            return !procPidExists;
        }

        /// <summary>
        /// Tests the ProcessWaitState reference count drops to zero.
        /// </summary>
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public async Task TestProcessWaitStateReferenceCount()
        {
            using (var exitedEventSemaphore = new SemaphoreSlim(0, 1))
            {
                object waitState = null;
                int processId = -1;
                // Process takes a reference
                using (var process = CreateShortProcess())
                {
                    process.EnableRaisingEvents = true;
                    // Exited event takes a reference
                    process.Exited += (o,e) => exitedEventSemaphore.Release();
                    process.Start();

                    processId = process.Id;
                    waitState = GetProcessWaitState(process);

                    process.WaitForExit();

                    Assert.False(GetWaitStateDictionary(childDictionary: false).Contains(processId));
                    Assert.True(GetWaitStateDictionary(childDictionary: true).Contains(processId));
                }
                exitedEventSemaphore.Wait();

                // Child reaping holds a reference too
                int referenceCount = -1;
                const int SleepTimeMs = 50;
                for (int i = 0; i < (30000 / SleepTimeMs); i++)
                {
                    referenceCount = GetWaitStateReferenceCount(waitState);
                    if (referenceCount == 0)
                    {
                        break;
                    }
                    else
                    {
                        // Process was reaped but ProcessWaitState not unrefed yet
                        await Task.Delay(SleepTimeMs);
                    }
                }
                Assert.Equal(0, referenceCount);

                Assert.Equal(0, GetWaitStateReferenceCount(waitState));
                Assert.False(GetWaitStateDictionary(childDictionary: false).Contains(processId));
                Assert.False(GetWaitStateDictionary(childDictionary: true).Contains(processId));
            }
        }

        private static bool IsStressModeEnabledAndRemoteExecutorSupported => TestEnvironment.IsStressModeEnabled && RemoteExecutor.IsSupported;

        /// <summary>
        /// Verifies a new Process instance can refer to a process with a recycled pid for which
        /// there is still an existing Process instance. Operations on the existing instance will
        /// throw since that process has exited.
        /// </summary>
        [ConditionalFact(typeof(ProcessTests), nameof(IsStressModeEnabledAndRemoteExecutorSupported))]
        public void TestProcessRecycledPid()
        {
            const int LinuxPidMaxDefault = 32768;
            var processes = new Dictionary<int, Process>(LinuxPidMaxDefault);
            bool foundRecycled = false;
            for (int i = 0; i < int.MaxValue; i++)
            {
                var process = CreateProcessLong();
                process.Start();

                Process recycled;
                foundRecycled = processes.TryGetValue(process.Id, out recycled);
                if (foundRecycled)
                {
                    Assert.Throws<InvalidOperationException>(() => recycled.Kill());
                }

                process.Kill();
                process.WaitForExit();

                if (foundRecycled)
                {
                    break;
                }
                else
                {
                    processes.Add(process.Id, process);
                }
            }

            Assert.True(foundRecycled);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData("/dev/stdin",  O_RDONLY)]
        [InlineData("/dev/stdout", O_WRONLY)]
        [InlineData("/dev/stderr", O_WRONLY)]
        public void ChildProcessRedirectedIO_FilePathOpenShouldSucceed(string filename, int flags)
        {
            var options = new RemoteInvokeOptions { StartInfo = new ProcessStartInfo { RedirectStandardOutput = true, RedirectStandardInput = true, RedirectStandardError = true }};
            using (RemoteInvokeHandle handle = RemoteExecutor.Invoke(ExecuteChildProcess, filename, flags.ToString(CultureInfo.InvariantCulture), options))
            { }

            static void ExecuteChildProcess(string filename, string flags)
            {
                int result;
                // SAFETY: To be audited
                unsafe
                {
                    result = open(filename, int.Parse(flags, CultureInfo.InvariantCulture));
                }
                Assert.True(result >= 0, $"failed to open file with {result} and errno {Marshal.GetLastWin32Error()}.");
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.OSX)]
        public void TestTotalProcessorTimeMacOs()
        {
            var rUsage = Interop.libproc.proc_pid_rusage(Environment.ProcessId);
            var timeBase = new Interop.libSystem.mach_timebase_info_data_t();
            // SAFETY: To be audited
            unsafe
            {
                Interop.libSystem.mach_timebase_info(&timeBase);
            }

            var nativeUserUs = rUsage.ri_user_time / 1000 * timeBase.numer / timeBase.denom;
            var nativeSystemUs = rUsage.ri_system_time / 1000 * timeBase.numer / timeBase.denom;
            var nativeTotalUs = nativeSystemUs + nativeUserUs;

            var nativeUserTime = TimeSpan.FromMicroseconds(nativeUserUs);
            var nativeSystemTime = TimeSpan.FromMicroseconds(nativeSystemUs);
            var nativeTotalTime = TimeSpan.FromMicroseconds(nativeTotalUs);

            var process = Process.GetCurrentProcess();
            var managedUserTime = process.UserProcessorTime;
            var managedSystemTime = process.PrivilegedProcessorTime;
            var managedTotalTime = process.TotalProcessorTime;

            AssertTime(managedUserTime, nativeUserTime, "user");
            AssertTime(managedSystemTime, nativeSystemTime, "system");
            AssertTime(managedTotalTime, nativeTotalTime, "total");

            void AssertTime(TimeSpan managed, TimeSpan native, string label)
            {
                const double ToleranceInMicroseconds = 20;
                double differenceUs = (managed - native).TotalMicroseconds;
                Assert.True(
                    differenceUs >= -ToleranceInMicroseconds,
                    $"Time '{label}' returned by managed API ({managed}) should be greater or equal to the time returned by native API ({native}) within a tolerance of {ToleranceInMicroseconds} μs.");
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true)]
        [InlineData(false)]
        public async Task Kill_ExitedNonChildProcess_DoesNotThrow(bool killTree)
        {
            // In this test, we kill a process in a way the Process instance
            // is not aware the process has terminated when we invoke Process.Kill.
            DateTime start = DateTime.UtcNow;
            using (Process nonChildProcess = CreateNonChildProcess())
            {
                // Kill the process.
                Assert.True(nonChildProcess.SafeHandle.Signal(PosixSignal.SIGKILL));

                // Wait until the process is reaped.
                while (!nonChildProcess.HasExited)
                {
                    await Task.Delay(100);

                    DateTime now = DateTime.UtcNow;
                    if (start.Ticks + (Helpers.PassingTestTimeoutMilliseconds * 10_000) <= now.Ticks)
                    {
                        Console.WriteLine("{0} Failed to kill process {1} started at {2}", now, nonChildProcess.Id, start);
                        Helpers.DumpAllProcesses();

                        Assert.Fail("test timed out");
                    }
                }

                // Call Process.Kill.
                nonChildProcess.Kill(killTree);
            }

            Process CreateNonChildProcess()
            {
                // Create a process that isn't a direct child.
                int nonChildPid = -1;
                RemoteInvokeHandle createNonChildProcess = RemoteExecutor.Invoke(arg =>
                {
                    RemoteInvokeHandle nonChildProcess = RemoteExecutor.Invoke(
                        // Process that lives as long as the test process.
                        testProcessPid => Process.GetProcessById(int.Parse(testProcessPid)).WaitForExit(), arg,
                        // Don't pass our standard out to the sleepProcess or the ReadToEnd below won't return.
                        new RemoteInvokeOptions { StartInfo = new ProcessStartInfo() { RedirectStandardOutput = true } });

                    using (nonChildProcess)
                    {
                        Console.WriteLine(nonChildProcess.Process.Id);

                        // Don't wait for the process to exit.
                        nonChildProcess.Process = null;
                    }
                }, Process.GetCurrentProcess().Id.ToString(), new RemoteInvokeOptions { StartInfo = new ProcessStartInfo() { RedirectStandardOutput = true } });
                using (createNonChildProcess)
                {
                    nonChildPid = int.Parse(createNonChildProcess.Process.StandardOutput.ReadToEnd());
                }
                return Process.GetProcessById(nonChildPid);
            }
        }

        private static IDictionary GetWaitStateDictionary(bool childDictionary)
        {
            Type waitStateType = Type.GetType("System.Diagnostics.ProcessWaitState, System.Diagnostics.Process")!;
            FieldInfo dictionaryField = waitStateType.GetField(childDictionary ? "s_childProcessWaitStates" : "s_processWaitStates", BindingFlags.NonPublic | BindingFlags.Static);
            return (IDictionary)dictionaryField.GetValue(null);
        }

        private static object GetProcessWaitState(Process p)
        {
            MethodInfo getWaitState = typeof(Process).GetMethod("GetWaitState", BindingFlags.NonPublic | BindingFlags.Instance);
            return getWaitState.Invoke(p, null);
        }

        private static int GetWaitStateReferenceCount(object waitState)
        {
            FieldInfo referenCountField = Type.GetType("System.Diagnostics.ProcessWaitState, System.Diagnostics.Process")!
                .GetField("_outstandingRefCount", BindingFlags.NonPublic | BindingFlags.Instance);
            return (int)referenCountField.GetValue(waitState);
        }

        [DllImport("libc")]
        private static extern unsafe uint geteuid();
        [DllImport("libc")]
        private static extern unsafe uint getuid();
        [DllImport("libc")]
        private static extern unsafe uint getegid();
        [DllImport("libc")]
        private static extern unsafe uint getgid();

        [DllImport("libc", SetLastError = true)]
        private static extern unsafe int getgroups(int size, uint* list);

        [DllImport("libc", SetLastError = true)]
        private static extern unsafe int sysctlbyname(string name, void* oldp, nint* oldlenp, void* newp, nint newlen);

        private static HashSet<uint> GetGroups()
        {
            int maxSize = 128;
            Span<uint> groups = stackalloc uint[maxSize];
            fixed (uint* pGroups = groups)
            {
                int rv;
                // SAFETY: To be audited
                unsafe
                {
                    rv = getgroups(maxSize, pGroups);
                }
                if (rv == -1)
                {
                    // If this throws with EINVAL, maxSize should be increased.
                    throw new Win32Exception();
                }

                // Return this as a HashSet to filter out duplicates.
                var result = new HashSet<uint>(groups.Slice(0, rv).ToArray());
                // according to https://man7.org/linux/man-pages/man2/getgroups.2.html it's not specified
                // if this group is included in the list returned by getgroups
                // SAFETY: To be audited
                unsafe
                {
                    result.Add(getegid());
                }
                return result;
            }
        }

        [DllImport("libc")]
        private static extern unsafe int seteuid(uint euid);

        [DllImport("libc")]
        private static extern unsafe int setgroups(int length, uint* groups);

        [DllImport("libc", SetLastError = true)]
        private static extern unsafe int open(string pathname, int flags);

        private const int O_RDONLY = 0;
        private const int O_WRONLY = 1;
        private static readonly string[] s_allowedProgramsToRun = new string[] { "xdg-open", "gnome-open", "kfmclient" };

        private string WriteScriptFile(string directory, string name, int returnValue)
        {
            string filename = Path.Combine(directory, name);
            File.WriteAllText(filename, $"#!/bin/sh\nexit {returnValue}\n");
            File.SetUnixFileMode(filename, ExecutablePermissions);
            return filename;
        }

        private static string StartAndReadToEnd(string filename, string[] arguments)
        {
            var psi = new ProcessStartInfo
            {
                FileName = filename,
                RedirectStandardOutput = true
            };
            foreach (var arg in arguments)
            {
                psi.ArgumentList.Add(arg);
            }
            using (Process process = Process.Start(psi))
            {
                return process.StandardOutput.ReadToEnd();
            }
        }

        private static void SendSignal(PosixSignal signal, Process process, bool entireProcessGroup = false)
        {
            if (entireProcessGroup)
            {
                // SAFETY: To be audited
                unsafe
                {
                    int signalNumber = Interop.Sys.GetPlatformSignalNumber(signal);
                    Assert.Equal(0, Interop.Sys.Kill(-process.Id, signalNumber));
                }
            }
            else
            {
                Assert.True(process.SafeHandle.Signal(signal));
            }
        }

        private static void ReEnableCtrlCHandlerIfNeeded(PosixSignal signal) { }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [SkipOnPlatform(TestPlatforms.Windows, "SIGCONT is not supported on Windows.")]
        public void ChildProcess_WithParentSignalHandler_CanReceiveSignals()
        {
            // This test verifies that a child process started from a parent that has
            // registered signal handlers can still receive signals correctly.
            // This exercises the posix_spawn path on macOS where the child must
            // cooperate correctly with signal handling in both the parent and child.
            const string SignalReceivedMessage = "Signal received";

            using RemoteInvokeHandle remoteHandle = RemoteExecutor.Invoke(() =>
            {
                // Register a signal handler in the parent process to modify signal state
                using PosixSignalRegistration parentHandler = PosixSignalRegistration.Create(PosixSignal.SIGCONT, (ctx) =>
                {
                    ctx.Cancel = true;
                });

                // Now start a child process from this parent (which has signal handlers registered)
                // and verify the child can receive signals properly
                const string ChildReadyMessage = "Child ready";

                var childOptions = new RemoteInvokeOptions { CheckExitCode = false };
                childOptions.StartInfo.RedirectStandardOutput = true;

                using RemoteInvokeHandle childHandle = RemoteExecutor.Invoke(() =>
                {
                    using ManualResetEvent signalEvent = new ManualResetEvent(false);
                    using PosixSignalRegistration childHandler = PosixSignalRegistration.Create(PosixSignal.SIGCONT, (ctx) =>
                    {
                        Console.WriteLine(SignalReceivedMessage);
                        signalEvent.Set();
                        ctx.Cancel = true;
                    });

                    Console.WriteLine(ChildReadyMessage);
                    Assert.True(signalEvent.WaitOne(WaitInMS));
                }, childOptions);

                AssertRemoteProcessStandardOutputLine(childHandle, ChildReadyMessage, WaitInMS);

                // Send SIGCONT to the child process
                Assert.True(childHandle.Process.SafeHandle.Signal(PosixSignal.SIGCONT));

                Assert.True(childHandle.Process.WaitForExit(WaitInMS));
                Assert.Equal(RemotelyInvokable.SuccessExitCode, childHandle.Process.ExitCode);
            });
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void HandleCount_OtherProcess_MatchesFileDescriptorDirectory()
        {
            const string ChildReadyMessage = "Child ready";

            var options = new RemoteInvokeOptions
            {
                StartInfo = new ProcessStartInfo { RedirectStandardOutput = true, RedirectStandardInput = true }
            };

            using RemoteInvokeHandle handle = RemoteExecutor.Invoke(static () =>
            {
                // Open the standard streams before signaling readiness so that the child
                // does not open or close any more file descriptors while it waits.
                TextReader input = Console.In;
                Console.WriteLine(ChildReadyMessage);
                input.ReadToEnd();
            }, options);

            try
            {
                AssertRemoteProcessStandardOutputLine(handle, ChildReadyMessage, WaitInMS);

                int expected = Directory.GetFiles($"/proc/{handle.Process.Id}/fd", "*", SearchOption.TopDirectoryOnly).Length;
                Assert.Equal(expected, handle.Process.HandleCount);
            }
            finally
            {
                handle.Process.StandardInput.Close();
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void HandleCount_CurrentProcess_IncreasesWhenFilesAreOpened()
        {
            // Run in a separate process as other tests open and close files in the test process.
            RemoteExecutor.Invoke(static () =>
            {
                using Process p = Process.GetCurrentProcess();

                // Warm up the code paths so that nothing is lazily initialized between the measurements.
                OpenAndCloseTwoHandles();
                p.Refresh();
                _ = p.HandleCount;

                p.Refresh();
                int before = p.HandleCount;
                int during;

                using (SafeFileHandle one = File.OpenNullHandle())
                using (SafeFileHandle two = File.OpenNullHandle())
                {
                    p.Refresh();
                    during = p.HandleCount;
                }

                p.Refresh();
                int after = p.HandleCount;

                // Assert only once all of the measurements have been taken. The first call to an assertion
                // method can load assemblies, and each assembly that is loaded holds file descriptors open.
                Assert.Equal(before + 2, during);
                Assert.Equal(before, after);

                static void OpenAndCloseTwoHandles()
                {
                    using SafeFileHandle one = File.OpenNullHandle();
                    using SafeFileHandle two = File.OpenNullHandle();
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void HandleCount_CurrentProcess_MatchesFileDescriptorDirectory_IncludingDirectories()
        {
            // Run in a separate process so that other tests cannot open or close descriptors concurrently.
            RemoteExecutor.Invoke(static () =>
            {
                using Process p = Process.GetCurrentProcess();

                // Hold a directory descriptor open, which a count that filtered out directories would miss.
                // The directory stream is opened by the first call to MoveNext() and kept open until disposed, but
                // only if there are more entries to read. Use a directory that always contains files, rather than
                // one that could be empty (such as the temporary directory), so that the descriptor is held open.
                using IEnumerator<string> directory = Directory.EnumerateFileSystemEntries(AppContext.BaseDirectory).GetEnumerator();
                Assert.True(directory.MoveNext());

                // Warm up the code paths so that nothing is lazily initialized between the measurements.
                _ = p.HandleCount;
                p.Refresh();

                // Enumerating /proc/self/fd opens one additional descriptor (the directory stream) that is listed
                // in its own results, so it is subtracted here. HandleCount excludes the descriptor it opens itself.
                // Directory.GetFiles() is deliberately not used here, unlike in the test for another process, as it
                // does not return entries that refer to directories (including the one held open above and the
                // one for the enumeration itself), and HandleCount now counts them, like handles on Windows.
                int expected = Directory.GetFileSystemEntries("/proc/self/fd").Length - 1;
                int actual = p.HandleCount;

                Assert.Equal(expected, actual);
            }).Dispose();
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void Threads_OtherProcess_AreEmptyWhenFirstAccessedAfterProcessExited()
        {
            Process p = CreateDefaultProcess();

            // Read other information first so that the process information is cached without the threads being read.
            // The value itself is not checked as it can be zero just after the process started on Linux 6.2+.
            _ = p.WorkingSet64;

            p.Kill();

            // Wait for the exit without calling WaitForExit(), which would refresh the cached information.
            Assert.True(SpinWait.SpinUntil(() => p.HasExited, WaitInMS));

            // The process ID may have been recycled, so its threads must not be read after the process exited.
            Assert.Empty(p.Threads.Cast<ProcessThread>());
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void Threads_OtherProcess_AreEmptyWhenProcessIdentityChangedBeforeFirstAccess()
        {
            Process p = CreateDefaultProcess();

            // Read other information first so that the process information is cached without the threads being read.
            // The value itself is not checked as it can be zero just after the process started on Linux 6.2+.
            _ = p.WorkingSet64;

            // Simulate the process ID being reused by a different process, which has a different start time,
            // after the process information was read but before the threads were. The process is still running,
            // so the exit check alone does not detect this.
            object processInfo = typeof(Process).GetField("_processInfo", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(p);
            PropertyInfo startTime = processInfo.GetType().GetProperty("ProcStartTime", BindingFlags.NonPublic | BindingFlags.Instance);
            startTime.SetValue(processInfo, (ulong)startTime.GetValue(processInfo) + 1);

            Assert.False(p.HasExited);
            Assert.Empty(p.Threads.Cast<ProcessThread>());
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void Threads_AreAvailableAfterOtherProcessInformationWasRead()
        {
            using Process p = Process.GetCurrentProcess();

            // Reading the memory properties must not require (or prevent) the thread list being read afterwards.
            Assert.True(p.WorkingSet64 > 0);
            Assert.NotEmpty(p.Threads.Cast<ProcessThread>());

            p.Refresh();
            Assert.NotEmpty(p.Threads.Cast<ProcessThread>());
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void Threads_OtherProcess_AreAvailableAfterOtherProcessInformationWasRead()
        {
            Process p = CreateDefaultProcess();

            // Reading the memory properties must not require (or prevent) the thread list being read afterwards.
            // The value itself is not checked as it can be zero just after the process started on Linux 6.2+.
            _ = p.WorkingSet64;
            Assert.NotEmpty(p.Threads.Cast<ProcessThread>());
        }
    }
}
