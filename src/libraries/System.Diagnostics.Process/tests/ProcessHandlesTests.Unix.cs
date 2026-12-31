// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace System.Diagnostics.Tests
{
    public partial class ProcessHandlesTests
    {
        [DllImport("libc", SetLastError = true)]
        private static extern unsafe int dup2(int oldfd, int newfd);

        [DllImport("libc", SetLastError = true)]
        private static extern unsafe int close(int fd);

        [DllImport("libc", SetLastError = true)]
        private static extern unsafe int sysctlbyname(string name, void* oldp, nint* oldlenp, void* newp, nint newlen);

        // Regression test for a bug where SetCloexecForAllFdsFallback() (the fallback used when
        // close_range()/fdwalk() are unavailable, in pal_process.c) bounded its cleanup loop by the
        // *current* RLIMIT_NOFILE soft limit. If a high-numbered fd was opened and RLIMIT_NOFILE was
        // subsequently lowered below it (which does not close the already-open fd, only future opens),
        // the loop would stop short of that fd, leaving FD_CLOEXEC unset on it and leaking it into
        // child processes even though it wasn't in the InheritedHandles allow-list.
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public void HighNumberedFd_NotLeakedAfterLoweringRLimit()
        {
            // Everything below -- including the RLIMIT_NOFILE change -- runs inside a RemoteExecutor-invoked
            // process, so that lowering the fd limit does not affect other tests running concurrently
            // in this test process.
            using RemoteInvokeHandle remoteHandle = RemoteExecutor.Invoke(static () =>
            {
                // Use System.Native rather than P/Invoking getrlimit/setrlimit directly: the width of rlim_t
                // differs between C libraries on 32-bit platforms (musl's is 64 bits on every architecture),
                // and System.Native converts to and from the platform's struct rlimit.
                Interop.Sys.RLimit limit;
                // SAFETY: To be audited
                unsafe
                {
                    if (Interop.Sys.GetRLimit(Interop.Sys.RlimitResources.RLIMIT_NOFILE, out limit) != 0)
                    {
                        throw new Win32Exception(Marshal.GetLastPInvokeError());
                    }
                }

                // Need enough headroom to safely carve out a high fd and then lower the limit below it,
                // while leaving plenty of room for fds this process (and Process.Start machinery) still need.
                const ulong MinRequiredLimit = 512;
                if (limit.CurrentLimit == Interop.Sys.RLIM_INFINITY || limit.CurrentLimit < MinRequiredLimit)
                {
                    return; // Cannot safely construct the scenario on this machine; skip.
                }

                string path = Path.GetTempFileName();
                try
                {
                    using SafeFileHandle fileHandle = File.OpenHandle(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, FileOptions.None);
                    string id = GetSafeFileHandleId(fileHandle);

                    // Duplicate the handle to a high fd number, just below the current soft limit.
                    // dup2() always clears FD_CLOEXEC on the new fd, so it starts out inheritable,
                    // exactly like a raw fd a user opened and wants to keep alive across the limit change.
                    int highFd = (int)(limit.CurrentLimit - 10);
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (dup2((int)fileHandle.DangerousGetHandle(), highFd) < 0)
                        {
                            throw new Win32Exception(Marshal.GetLastWin32Error());
                        }
                    }

                    try
                    {
                        // Lower RLIMIT_NOFILE below highFd. This does not close the already-open highFd,
                        // it only restricts future opens above the new limit.
                        Interop.Sys.RLimit newLimit = limit;
                        newLimit.CurrentLimit = (ulong)highFd - 5;
                        // SAFETY: To be audited
                        unsafe
                        {
                            if (Interop.Sys.SetRLimit(Interop.Sys.RlimitResources.RLIMIT_NOFILE, ref newLimit) != 0)
                            {
                                throw new Win32Exception(Marshal.GetLastPInvokeError());
                            }
                        }

                        RemoteInvokeOptions options = new() { CheckExitCode = true };
                        options.StartInfo.InheritedHandles = []; // restrict all handle inheritance

                        using RemoteInvokeHandle grandchildHandle = RemoteExecutor.Invoke(
                            static (string fdStr, string fileId) =>
                            {
                                int fd = int.Parse(fdStr);
                                using SafeFileHandle handle = new SafeFileHandle((nint)fd, ownsHandle: false);

                                string? childId;
                                try
                                {
                                    childId = GetSafeFileHandleId(handle);
                                }
                                catch (Win32Exception)
                                {
                                    // Not a valid fd in the grandchild process: not leaked, as expected.
                                    return RemoteExecutor.SuccessExitCode;
                                }

                                Assert.NotEqual(fileId, childId);
                                return RemoteExecutor.SuccessExitCode;
                            },
                            highFd.ToString(),
                            id,
                            options);
                    }
                    finally
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            close(highFd);
                        }
                    }
                }
                finally
                {
                    File.Delete(path);
                }
            });
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void StartWithCallback_PosixSpawn_CanRedirectOutput()
        {
            ProcessStartInfo startInfo = new("/bin/sh")
            {
                ArgumentList = { "-c", "echo hello && echo error >&2" },
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using Process process = UnixProcessStartArguments.Start(startInfo, (UnixProcessStartArguments args) =>
            {
                int result;

                // posix_spawn_file_actions_t is a platform-specific struct (80 bytes on glibc x64, 104 bytes on macOS arm64).
                // Use 256 bytes as a conservative safe buffer across platforms; NativeMemory.Alloc provides sufficient native alignment.
                const int PosixSpawnFileActionsSize = 256;
                void* fileActionsBuffer = NativeMemory.Alloc(PosixSpawnFileActionsSize);
                if (fileActionsBuffer is null)
                {
                    throw new OutOfMemoryException();
                }

                try
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        result = posix_spawn_file_actions_init(fileActionsBuffer);
                    }
                    if (result != 0)
                    {
                        throw new Win32Exception(result);
                    }

                    try
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Redirect(fileActionsBuffer, args.StandardInput, 0);
                            Redirect(fileActionsBuffer, args.StandardOutput, 1);
                            Redirect(fileActionsBuffer, args.StandardError, 2);
                        }

                        int pid;
                        // SAFETY: To be audited
                        unsafe
                        {
                            result = posix_spawn(&pid, args.ResolvedPath, fileActionsBuffer, null, args.Arguments, args.EnvironmentVariables);
                        }

                        if (result != 0)
                        {
                            throw new Win32Exception(result);
                        }

                        return pid;
                    }
                    finally
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            posix_spawn_file_actions_destroy(fileActionsBuffer);
                        }
                    }
                }
                finally
                {
                    NativeMemory.Free(fileActionsBuffer);
                }
            });

            (string output, string error) = process.ReadAllText();
            process.WaitForExit(WaitInMS);

            Assert.Equal("hello\n", output);
            Assert.Equal("error\n", error);
            Assert.True(process.HasExited);
            Assert.Equal(0, process.ExitCode);
        }

        private static unsafe void Redirect(void* fileActionsBuffer, nint handle, int fd)
        {
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = posix_spawn_file_actions_adddup2(fileActionsBuffer, (int)handle, fd);
            }
            if (result != 0)
            {
                throw new Win32Exception(result);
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

        [DllImport("libc", SetLastError = false)]
        private static extern unsafe int posix_spawn(int* pid, byte* path, void* file_actions, void* attrp, byte** argv, byte** envp);

        [DllImport("libc", SetLastError = false)]
        private static extern unsafe int posix_spawn_file_actions_init(void* file_actions);

        [DllImport("libc", SetLastError = false)]
        private static extern unsafe int posix_spawn_file_actions_destroy(void* file_actions);

        [DllImport("libc", SetLastError = false)]
        private static extern unsafe int posix_spawn_file_actions_adddup2(void* file_actions, int fd, int newfd);

        private static string GetSafeFileHandleId(SafeFileHandle handle)
        {
            Interop.Sys.FileStatus status;
            // SAFETY: To be audited
            unsafe
            {
                if (Interop.Sys.FStat(handle, out status) != 0)
                {
                    throw new Win32Exception();
                }
            }
            return FormattableString.Invariant($"{status.Dev}:{status.Ino}");
        }
    }
}
