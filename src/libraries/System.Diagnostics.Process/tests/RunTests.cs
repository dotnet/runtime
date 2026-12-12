// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace System.Diagnostics.Tests
{
    public class RunTests : ProcessTestBase
    {
        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task Run_ExitCodeIsReturned(bool useAsync, bool killDescendants)
        {
            using Process template = CreateProcess(static () => RemoteExecutor.SuccessExitCode);
            template.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

            ProcessExitStatus exitStatus = useAsync
                ? await Process.RunAsync(template.StartInfo)
                : Process.Run(template.StartInfo);

            Assert.Equal(RemoteExecutor.SuccessExitCode, exitStatus.ExitCode);
            Assert.False(exitStatus.Canceled);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task Run_WithFileName_ExitCodeIsReturned(bool useAsync, bool silent)
        {
            using Process template = CreateProcess(static () => RemoteExecutor.SuccessExitCode);
            List<string>? arguments = Helpers.MapToArgumentList(template.StartInfo);

            ProcessExitStatus exitStatus = useAsync
                ? await Process.RunAsync(template.StartInfo.FileName, arguments, silent)
                : Process.Run(template.StartInfo.FileName, arguments, silent);

            Assert.Equal(RemoteExecutor.SuccessExitCode, exitStatus.ExitCode);
            Assert.False(exitStatus.Canceled);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task Run_WithFileName_OutputIsDiscardedWhenSilent(bool useAsync, bool silent)
        {
            // Process A starts process B that writes large output to stdout and stderr.
            // When silent is true, B's output is redirected to the null device.
            // A's stdout/stderr are redirected so we can verify whether B's output leaked through.
            using Process outerTemplate = CreateProcess((string silentArg) =>
            {
                bool silentValue = bool.Parse(silentArg);

                using Process innerTemplate = CreateProcess(() =>
                {
                    Console.Write(new string('a', 100_000));
                    Console.Error.Write(new string('b', 100_000));
                    return RemoteExecutor.SuccessExitCode;
                });

                List<string>? args = Helpers.MapToArgumentList(innerTemplate.StartInfo);
                ProcessExitStatus status = Process.Run(innerTemplate.StartInfo.FileName, args, silent: silentValue);

                return status.ExitCode;
            }, silent.ToString());

            outerTemplate.StartInfo.RedirectStandardOutput = true;
            outerTemplate.StartInfo.RedirectStandardError = true;

            ProcessTextOutput result = useAsync
                ? await Process.RunAndCaptureTextAsync(outerTemplate.StartInfo)
                : Process.RunAndCaptureText(outerTemplate.StartInfo);

            Assert.Equal(RemoteExecutor.SuccessExitCode, result.ExitStatus.ExitCode);
            Assert.False(result.ExitStatus.Canceled);
            Assert.Equal(silent ? string.Empty : new string('a', 100_000), result.StandardOutput);
            Assert.Equal(silent ? string.Empty : new string('b', 100_000), result.StandardError);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task Run_WithTimeout_ExitCodeIsReturned(bool useAsync, bool killDescendants)
        {
            using Process template = CreateProcess(static () => RemoteExecutor.SuccessExitCode);
            template.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

            ProcessExitStatus exitStatus;
            if (useAsync)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(1));
                exitStatus = await Process.RunAsync(template.StartInfo, cts.Token);
            }
            else
            {
                exitStatus = Process.Run(template.StartInfo, TimeSpan.FromMinutes(1));
            }

            Assert.Equal(RemoteExecutor.SuccessExitCode, exitStatus.ExitCode);
            Assert.False(exitStatus.Canceled);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task Run_WithTimeoutOrCancellation_KillsLongRunningProcess(bool useAsync, bool killDescendants)
        {
            using Process template = CreateSleepProcess((int)TimeSpan.FromHours(1).TotalMilliseconds);
            template.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

            ProcessExitStatus exitStatus;
            if (useAsync)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
                exitStatus = await Process.RunAsync(template.StartInfo, cts.Token);
            }
            else
            {
                exitStatus = Process.Run(template.StartInfo, TimeSpan.FromMilliseconds(100));
            }

            Assert.True(exitStatus.Canceled);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RunAsync_WithTimeout_KillsGrandchildAfterIntermediateProcessExits(bool killDescendants)
        {
            SafeFileHandle.CreateAnonymousPipe(out SafeFileHandle readPipe, out SafeFileHandle writePipe, asyncRead: true);

            using (readPipe)
            using (writePipe)
            {
                using Process parentTemplate = CreateProcess(() =>
                {
                    using Process child = CreateProcess(() =>
                    {
                        using Process grandchild = CreateSleepProcess((int)TimeSpan.FromHours(1).TotalMilliseconds);
                        grandchild.Start();
                        Console.WriteLine(grandchild.Id);

                        return RemoteExecutor.SuccessExitCode;
                    });
                    child.StartInfo.RedirectStandardOutput = true;
                    child.Start();

                    string grandchildPid = child.StandardOutput.ReadLine();
                    Assert.True(child.WaitForExit(WaitInMS));
                    Assert.Equal(RemoteExecutor.SuccessExitCode, child.ExitCode);
                    Console.WriteLine(grandchildPid);

                    Thread.Sleep(Timeout.Infinite);
                    return RemoteExecutor.SuccessExitCode;
                });
                parentTemplate.StartInfo.StandardOutputHandle = writePipe;
                parentTemplate.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

                using CancellationTokenSource cts = new(TimeSpan.FromMilliseconds(WaitInMS));
                Task<ProcessExitStatus> runTask = Process.RunAsync(parentTemplate.StartInfo, cts.Token);
                writePipe.Close();

                using FileStream readStream = new(readPipe, FileAccess.Read, bufferSize: 0, isAsync: readPipe.IsAsync);
                using StreamReader reader = new(readStream);
                string? grandchildPidString = await reader.ReadLineAsync().WaitAsync(TimeSpan.FromMilliseconds(WaitInMS));
                using Process grandchild = Process.GetProcessById(int.Parse(grandchildPidString!));

                try
                {
                    Assert.False(grandchild.HasExited);
                    cts.CancelAfter(TimeSpan.FromMilliseconds(100));

                    ProcessExitStatus status = await runTask.WaitAsync(TimeSpan.FromMilliseconds(WaitInMS));

                    Assert.True(status.Canceled);
                    Assert.Equal(killDescendants, grandchild.WaitForExit(killDescendants ? WaitInMS : 300));
                }
                finally
                {
                    cts.Cancel();
                    grandchild.Kill();
                }
            }
        }

        public static IEnumerable<object[]> RunAsync_WithCancellation_KillsProcessTreeWhenRequested_MemberData()
        {
            foreach (bool captureText in new[] { false, true })
            {
                foreach (bool killDescendants in new[] { false, true })
                {
                    yield return new object[] { captureText, killDescendants, false };

                    if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
                    {
                        yield return new object[] { captureText, killDescendants, true };
                    }
                }
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [MemberData(nameof(RunAsync_WithCancellation_KillsProcessTreeWhenRequested_MemberData))]
        public async Task RunAsync_WithCancellation_KillsProcessTreeWhenRequested(bool captureText, bool killDescendants, bool killOnParentExit)
        {
            const bool AsyncRead = true, AsyncWrite = false;
            // Create a process tree, where each process (outer+inner) inherits the pipe handle.
            // If all of the processes get killed, the pipe will be closed and we can read EOF from the pipe immediately.
            SafeFileHandle.CreateAnonymousPipe(out SafeFileHandle readPipe, out SafeFileHandle writePipe, asyncRead: AsyncRead);
            SafeFileHandle.CreateAnonymousPipe(out SafeFileHandle controlReadPipe, out SafeFileHandle controlWritePipe);

            using (readPipe)
            using (writePipe)
            using (controlReadPipe)
            using (controlWritePipe)
            {
                using Process outerTemplate = CreateProcess((pipeFd, controlFd) =>
                {
                    using Process innerTemplate = CreateProcess((childPipeFd, childControlFd) =>
                    {
                        using FileStream pipe = new(new SafeFileHandle(nint.Parse(childPipeFd), ownsHandle: false),
                            FileAccess.Write, bufferSize: 0, isAsync: AsyncWrite);
                        using FileStream control = new(new SafeFileHandle(nint.Parse(childControlFd), ownsHandle: false),
                            FileAccess.Read, bufferSize: 0);
                        pipe.WriteByte(1);

                        if (control.ReadByte() == 2)
                        {
                            pipe.WriteByte(2);
                        }

                        return RemoteExecutor.SuccessExitCode;
                    }, pipeFd, controlFd);
                    innerTemplate.StartInfo.InheritedHandles =
                        [new SafeFileHandle(nint.Parse(pipeFd), ownsHandle: false),
                         new SafeFileHandle(nint.Parse(controlFd), ownsHandle: false)];
                    innerTemplate.Start();

                    return innerTemplate.WaitForExitStatus().ExitCode;
                }, writePipe.DangerousGetHandle().ToString(), controlReadPipe.DangerousGetHandle().ToString());

                if (captureText)
                {
                    outerTemplate.StartInfo.RedirectStandardOutput = true;
                    outerTemplate.StartInfo.RedirectStandardError = true;
                }
                outerTemplate.StartInfo.InheritedHandles = [writePipe, controlReadPipe];
                outerTemplate.StartInfo.KillOnParentExit = killOnParentExit;
                outerTemplate.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

                using CancellationTokenSource cts = new();

                Task runTask = captureText
                        ? Process.RunAndCaptureTextAsync(outerTemplate.StartInfo, cts.Token)
                        : Process.RunAsync(outerTemplate.StartInfo, cts.Token);

                writePipe.Close(); // close the write end of the pipe so that we can detect when the process tree is killed
                controlReadPipe.Close();
                using FileStream readStream = new(readPipe, FileAccess.Read, bufferSize: 0, isAsync: AsyncRead);
                using FileStream controlStream = new(controlWritePipe, FileAccess.Write, bufferSize: 0);

                try
                {
                    Assert.Equal(1, await readStream.ReadAsync(new byte[1], 0, 1).WaitAsync(TimeSpan.FromMilliseconds(WaitInMS)));
                }
                finally
                {
                    cts.Cancel();
                }

                try
                {
                    if (captureText)
                    {
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await runTask.WaitAsync(TimeSpan.FromMilliseconds(WaitInMS)));
                    }
                    else
                    {
                        ProcessExitStatus status = await ((Task<ProcessExitStatus>)runTask).WaitAsync(TimeSpan.FromMilliseconds(WaitInMS));

                        Assert.NotEqual(0, status.ExitCode);
                        Assert.NotEqual(RemoteExecutor.SuccessExitCode, status.ExitCode);
                        Assert.True(status.Canceled);
                    }

                    if (!killDescendants)
                    {
                        controlStream.WriteByte(2);
                        byte[] response = new byte[1];
                        Assert.Equal(1, await readStream.ReadAsync(response, 0, 1).WaitAsync(TimeSpan.FromMilliseconds(WaitInMS)));
                        Assert.Equal(2, response[0]);
                    }

                    Assert.Equal(0, await readStream.ReadAsync(new byte[1], 0, 1).WaitAsync(TimeSpan.FromMilliseconds(WaitInMS)));
                }
                finally
                {
                    controlStream.Dispose();
                }
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task RunAndCaptureText_CapturesOutput(bool useAsync, bool killDescendants)
        {
            using Process template = CreateProcess(static () =>
            {
                Console.Write("hello");
                Console.Error.Write("world");
                return RemoteExecutor.SuccessExitCode;
            });

            template.StartInfo.RedirectStandardOutput = true;
            template.StartInfo.RedirectStandardError = true;
            template.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

            ProcessTextOutput result = useAsync
                ? await Process.RunAndCaptureTextAsync(template.StartInfo)
                : Process.RunAndCaptureText(template.StartInfo);

            Assert.Equal(RemoteExecutor.SuccessExitCode, result.ExitStatus.ExitCode);
            Assert.False(result.ExitStatus.Canceled);
            Assert.Equal("hello", result.StandardOutput);
            Assert.Equal("world", result.StandardError);
            Assert.True(result.ProcessId > 0);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(null)]
        [InlineData(false)]
        [InlineData(true)]
        public void RunAndCaptureText_InfiniteTimeout_WaitsForExitAfterOutputIsClosed(bool? killDescendants)
        {
            using Process template = CreateProcess(static () =>
            {
                new SafeFileHandle(Console.OpenStandardOutputHandle().DangerousGetHandle(), ownsHandle: true).Dispose();
                new SafeFileHandle(Console.OpenStandardErrorHandle().DangerousGetHandle(), ownsHandle: true).Dispose();
                Thread.Sleep(TimeSpan.FromSeconds(1));
                return RemoteExecutor.SuccessExitCode;
            });

            template.StartInfo.RedirectStandardOutput = true;
            template.StartInfo.RedirectStandardError = true;
            template.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

            ProcessTextOutput result = Process.RunAndCaptureText(template.StartInfo, Timeout.InfiniteTimeSpan);

            Assert.False(result.ExitStatus.Canceled);
            Assert.Equal(RemoteExecutor.SuccessExitCode, result.ExitStatus.ExitCode);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RunAndCaptureText_WithFileName_CapturesOutput(bool useAsync)
        {
            using Process template = CreateProcess(static () =>
            {
                Console.Write("output");
                Console.Error.Write("error");
                return RemoteExecutor.SuccessExitCode;
            });

            List<string>? arguments = Helpers.MapToArgumentList(template.StartInfo);

            ProcessTextOutput result = useAsync
                ? await Process.RunAndCaptureTextAsync(template.StartInfo.FileName, arguments)
                : Process.RunAndCaptureText(template.StartInfo.FileName, arguments);

            Assert.Equal(RemoteExecutor.SuccessExitCode, result.ExitStatus.ExitCode);
            Assert.Equal("output", result.StandardOutput);
            Assert.Equal("error", result.StandardError);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task RunAndCaptureText_EmptyOutput(bool useAsync, bool killDescendants)
        {
            using Process template = CreateProcess(static () => RemoteExecutor.SuccessExitCode);

            template.StartInfo.RedirectStandardOutput = true;
            template.StartInfo.RedirectStandardError = true;
            template.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

            ProcessTextOutput result = useAsync
                ? await Process.RunAndCaptureTextAsync(template.StartInfo)
                : Process.RunAndCaptureText(template.StartInfo);

            Assert.Equal(RemoteExecutor.SuccessExitCode, result.ExitStatus.ExitCode);
            Assert.Equal(string.Empty, result.StandardOutput);
            Assert.Equal(string.Empty, result.StandardError);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task RunAndCaptureText_WithTimeoutOrCancellation_CapturesOutput(bool useAsync, bool killDescendants)
        {
            using Process template = CreateProcess(static () =>
            {
                Console.Write("captured");
                Console.Error.Write("errors");
                return RemoteExecutor.SuccessExitCode;
            });

            template.StartInfo.RedirectStandardOutput = true;
            template.StartInfo.RedirectStandardError = true;
            template.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

            ProcessTextOutput result;
            if (useAsync)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(1));
                result = await Process.RunAndCaptureTextAsync(template.StartInfo, cts.Token);
            }
            else
            {
                result = Process.RunAndCaptureText(template.StartInfo, TimeSpan.FromMinutes(1));
            }

            Assert.Equal(RemoteExecutor.SuccessExitCode, result.ExitStatus.ExitCode);
            Assert.False(result.ExitStatus.Canceled);
            Assert.Equal("captured", result.StandardOutput);
            Assert.Equal("errors", result.StandardError);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public async Task RunAndCaptureText_WithTimeoutOrCancellation_KillsLongRunningProcess(bool useAsync, bool killDescendants)
        {
            using Process template = CreateSleepProcess((int)TimeSpan.FromHours(1).TotalMilliseconds);

            template.StartInfo.RedirectStandardOutput = true;
            template.StartInfo.RedirectStandardError = true;
            template.StartInfo.KillDescendantsOnRunCancellation = killDescendants;

            if (useAsync)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                    await Process.RunAndCaptureTextAsync(template.StartInfo, cts.Token));
            }
            else
            {
                Assert.ThrowsAny<TimeoutException>(() =>
                    Process.RunAndCaptureText(template.StartInfo, TimeSpan.FromMilliseconds(100)));
            }
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void Run_InvalidTimeout_ThrowsBeforeStartingProcess(bool captureText, bool killDescendants)
        {
            ProcessStartInfo startInfo = new(GetTestFilePath())
            {
                RedirectStandardOutput = captureText,
                RedirectStandardError = captureText,
                KillDescendantsOnRunCancellation = killDescendants
            };

            AssertExtensions.Throws<ArgumentOutOfRangeException>("timeout", () =>
            {
                if (captureText)
                {
                    Process.RunAndCaptureText(startInfo, TimeSpan.FromMilliseconds(-2));
                }
                else
                {
                    Process.Run(startInfo, TimeSpan.FromMilliseconds(-2));
                }
            });
        }

        [Theory]
        [InlineData(false, true, false, false)]
        [InlineData(false, false, true, false)]
        [InlineData(false, false, false, true)]
        [InlineData(true, true, false, false)]
        [InlineData(true, false, true, false)]
        [InlineData(true, false, false, true)]
        public async Task Run_Redirected_ThrowsInvalidOperationException(bool useAsync, bool redirectInput, bool redirectOutput, bool redirectError)
        {
            ProcessStartInfo startInfo = new("someprocess")
            {
                RedirectStandardInput = redirectInput,
                RedirectStandardOutput = redirectOutput,
                RedirectStandardError = redirectError
            };

            if (useAsync)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => Process.RunAsync(startInfo));
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => Process.Run(startInfo));
            }
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(false, true, false)]
        [InlineData(false, false, false)]
        [InlineData(true, false, true)]
        [InlineData(true, true, false)]
        [InlineData(true, false, false)]
        public async Task RunAndCaptureText_NotRedirected_ThrowsInvalidOperationException(bool useAsync, bool redirectOutput, bool redirectError)
        {
            ProcessStartInfo startInfo = new("someprocess")
            {
                RedirectStandardOutput = redirectOutput,
                RedirectStandardError = redirectError
            };

            if (useAsync)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => Process.RunAndCaptureTextAsync(startInfo));
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => Process.RunAndCaptureText(startInfo));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Run_NullStartInfo_ThrowsArgumentNullException(bool useAsync)
        {
            if (useAsync)
            {
                await Assert.ThrowsAsync<ArgumentNullException>("startInfo", () => Process.RunAsync((ProcessStartInfo)null!));
            }
            else
            {
                AssertExtensions.Throws<ArgumentNullException>("startInfo", () => Process.Run((ProcessStartInfo)null!));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Run_NullFileName_ThrowsArgumentNullException(bool useAsync)
        {
            if (useAsync)
            {
                await Assert.ThrowsAsync<ArgumentNullException>("fileName", () => Process.RunAsync((string)null!));
            }
            else
            {
                AssertExtensions.Throws<ArgumentNullException>("fileName", () => Process.Run((string)null!));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Run_EmptyFileName_ThrowsArgumentException(bool useAsync)
        {
            if (useAsync)
            {
                await Assert.ThrowsAsync<ArgumentException>("fileName", () => Process.RunAsync(string.Empty));
            }
            else
            {
                AssertExtensions.Throws<ArgumentException>("fileName", () => Process.Run(string.Empty));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RunAndCaptureText_NullStartInfo_ThrowsArgumentNullException(bool useAsync)
        {
            if (useAsync)
            {
                await Assert.ThrowsAsync<ArgumentNullException>("startInfo", () => Process.RunAndCaptureTextAsync((ProcessStartInfo)null!));
            }
            else
            {
                AssertExtensions.Throws<ArgumentNullException>("startInfo", () => Process.RunAndCaptureText((ProcessStartInfo)null!));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RunAndCaptureText_NullFileName_ThrowsArgumentNullException(bool useAsync)
        {
            if (useAsync)
            {
                await Assert.ThrowsAsync<ArgumentNullException>("fileName", () => Process.RunAndCaptureTextAsync((string)null!));
            }
            else
            {
                AssertExtensions.Throws<ArgumentNullException>("fileName", () => Process.RunAndCaptureText((string)null!));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RunAndCaptureText_EmptyFileName_ThrowsArgumentException(bool useAsync)
        {
            if (useAsync)
            {
                await Assert.ThrowsAsync<ArgumentException>("fileName", () => Process.RunAndCaptureTextAsync(string.Empty));
            }
            else
            {
                AssertExtensions.Throws<ArgumentException>("fileName", () => Process.RunAndCaptureText(string.Empty));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Run_UseShellExecute_ThrowsInvalidOperationException(bool useAsync)
        {
            ProcessStartInfo startInfo = new("someprocess") { UseShellExecute = true };

            if (useAsync)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => Process.RunAsync(startInfo));
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => Process.Run(startInfo));
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task RunAndCaptureText_UseShellExecute_ThrowsInvalidOperationException(bool useAsync)
        {
            ProcessStartInfo startInfo = new("someprocess") { UseShellExecute = true };

            if (useAsync)
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => Process.RunAndCaptureTextAsync(startInfo));
            }
            else
            {
                Assert.Throws<InvalidOperationException>(() => Process.RunAndCaptureText(startInfo));
            }
        }

        [Theory]
        [InlineData(nameof(Process.Run))]
        [InlineData(nameof(Process.RunAsync))]
        [InlineData(nameof(Process.RunAndCaptureText))]
        [InlineData(nameof(Process.RunAndCaptureTextAsync))]
        public async Task Run_StartSuspended_ThrowsInvalidOperationException(string methodName)
        {
            ProcessStartInfo startInfo = new("someprocess")
            {
                StartSuspended = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };

            InvalidOperationException exception = await Assert.ThrowsAsync<InvalidOperationException>(() => methodName switch
            {
                nameof(Process.Run) => Task.FromResult<object>(Process.Run(startInfo)),
                nameof(Process.RunAsync) => Process.RunAsync(startInfo),
                nameof(Process.RunAndCaptureText) => Task.FromResult<object>(Process.RunAndCaptureText(startInfo)),
                nameof(Process.RunAndCaptureTextAsync) => Process.RunAndCaptureTextAsync(startInfo),
                _ => throw new ArgumentOutOfRangeException(nameof(methodName)),
            });

            Assert.Contains(nameof(ProcessStartInfo.StartSuspended), exception.Message);
        }
    }
}
