// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace System.Diagnostics.Tests
{
    public partial class ProcessHandlesTests
    {
        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void ProcessStartedWithInvalidHandles_ConsoleReportsInvalidHandles()
        {
            using Process process = CreateProcess(() =>
            {
                Assert.True(Console.OpenStandardInputHandle().IsInvalid);
                Assert.True(Console.OpenStandardOutputHandle().IsInvalid);
                Assert.True(Console.OpenStandardErrorHandle().IsInvalid);

                return RemoteExecutor.SuccessExitCode;
            });

            Assert.Equal(RemoteExecutor.SuccessExitCode, RunWithInvalidHandles(process.StartInfo));
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void ProcessStartedWithInvalidHandles_CanStartChildProcessWithDerivedInvalidHandles(bool restrictHandles, bool killOnParentExit)
        {
            using Process process = CreateProcess((inheritanceArg, killArg) =>
            {
                using (Process childProcess = CreateProcess(() =>
                {
                    Assert.True(Console.OpenStandardInputHandle().IsInvalid);
                    Assert.True(Console.OpenStandardOutputHandle().IsInvalid);
                    Assert.True(Console.OpenStandardErrorHandle().IsInvalid);

                    return RemoteExecutor.SuccessExitCode;
                }))
                {
                    childProcess.StartInfo.InheritedHandles = bool.Parse(inheritanceArg) ? [] : null;
                    childProcess.StartInfo.KillOnParentExit = bool.Parse(killArg);
                    childProcess.Start();

                    try
                    {
                        childProcess.WaitForExit(WaitInMS);
                        return childProcess.ExitCode;
                    }
                    finally
                    {
                        childProcess.Kill();
                    }
                }
            }, restrictHandles.ToString(), killOnParentExit.ToString());

            Assert.Equal(RemoteExecutor.SuccessExitCode, RunWithInvalidHandles(process.StartInfo));
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public void ProcessStartedWithInvalidHandles_CanRedirectOutput(bool restrictHandles)
        {
            using Process process = CreateProcess(arg =>
            {
                using (Process childProcess = CreateProcess(() =>
                {
                    Assert.True(Console.OpenStandardInputHandle().IsInvalid);
                    Assert.False(Console.OpenStandardOutputHandle().IsInvalid);
                    Assert.True(Console.OpenStandardErrorHandle().IsInvalid);

                    Console.Write("hello");

                    return RemoteExecutor.SuccessExitCode;
                }))
                {
                    childProcess.StartInfo.RedirectStandardOutput = true;
                    childProcess.StartInfo.InheritedHandles = bool.Parse(arg) ? [] : null;
                    childProcess.Start();

                    try
                    {
                        Assert.Equal("hello", childProcess.StandardOutput.ReadToEnd());
                        childProcess.WaitForExit(WaitInMS);
                        return childProcess.ExitCode;
                    }
                    finally
                    {
                        childProcess.Kill();
                    }
                }
            }, restrictHandles.ToString());

            Assert.Equal(RemoteExecutor.SuccessExitCode, RunWithInvalidHandles(process.StartInfo));
        }

        [Fact]
        public void StartWithCallback_CreateProcess_CanRedirectOutput()
        {
            ProcessStartInfo startInfo = new("cmd")
            {
                ArgumentList = { "/c", "echo hello && echo error 1>&2" },
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using Process process = WindowsProcessStartArguments.Start(startInfo, (WindowsProcessStartArguments args) =>
            {
                Interop.Kernel32.STARTUPINFOEX startupInfoEx = default;
                Interop.Kernel32.PROCESS_INFORMATION processInfo = default;
                Interop.Kernel32.SECURITY_ATTRIBUTES unused_SecAttrs = default;

                startupInfoEx.StartupInfo.cb = sizeof(Interop.Kernel32.STARTUPINFOEX);
                startupInfoEx.StartupInfo.hStdInput = args.StandardInput;
                startupInfoEx.StartupInfo.hStdOutput = args.StandardOutput;
                startupInfoEx.StartupInfo.hStdError = args.StandardError;
                startupInfoEx.StartupInfo.dwFlags = Interop.Advapi32.StartupInfoOptions.STARTF_USESTDHANDLES;

                // SAFETY: To be audited
                unsafe
                {
                    bool retVal = Interop.Kernel32.CreateProcess(
                        null,
                        args.Arguments,
                        ref unused_SecAttrs,
                        ref unused_SecAttrs,
                        bInheritHandles: true,
                        Interop.Kernel32.EXTENDED_STARTUPINFO_PRESENT,
                        args.EnvironmentVariables,
                        null,
                        &startupInfoEx,
                        &processInfo
                    );

                    if (!retVal)
                    {
                        throw new Win32Exception();
                    }

                    Interop.Kernel32.CloseHandle(processInfo.hThread);
                }

                return processInfo.hProcess;
            });

            (string output, string error) = process.ReadAllText();
            process.WaitForExit(WaitInMS);

            Assert.Equal("hello \r\n", output);
            Assert.Equal("error \r\n", error);
            Assert.Equal(0, process.ExitCode);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(true)]
        [InlineData(false)]
        public void ChildProcess_CanBreakAwayFromJob(bool killOnParentExit)
        {
            using Process process = CreateProcess(() =>
            {
                using (Process grandChild = CreateProcess(() =>
                {
                    return RemoteExecutor.SuccessExitCode;
                }))
                {
                    ProcessStartInfo grandChildStartInfo = grandChild.StartInfo;

                    using Process started = WindowsProcessStartArguments.Start(grandChildStartInfo, (WindowsProcessStartArguments args) =>
                    {
                        Interop.Kernel32.STARTUPINFOEX startupInfoEx = default;
                        Interop.Kernel32.PROCESS_INFORMATION processInfo = default;
                        Interop.Kernel32.SECURITY_ATTRIBUTES unused_SecAttrs = default;

                        startupInfoEx.StartupInfo.cb = sizeof(Interop.Kernel32.STARTUPINFOEX);
                        startupInfoEx.StartupInfo.hStdInput = args.StandardInput;
                        startupInfoEx.StartupInfo.hStdOutput = args.StandardOutput;
                        startupInfoEx.StartupInfo.hStdError = args.StandardError;
                        startupInfoEx.StartupInfo.dwFlags = Interop.Advapi32.StartupInfoOptions.STARTF_USESTDHANDLES;

                        int creationFlags = Interop.Kernel32.CREATE_BREAKAWAY_FROM_JOB | Interop.Kernel32.EXTENDED_STARTUPINFO_PRESENT;
                        // SAFETY: To be audited
                        unsafe
                        {
                            if (args.EnvironmentVariables != null)
                            {
                                creationFlags |= Interop.Advapi32.StartupInfoOptions.CREATE_UNICODE_ENVIRONMENT;
                            }

                            if (!Interop.Kernel32.CreateProcess(
                                null,
                                args.Arguments,
                                ref unused_SecAttrs,
                                ref unused_SecAttrs,
                                bInheritHandles: true,
                                creationFlags,
                                args.EnvironmentVariables,
                                null,
                                &startupInfoEx,
                                &processInfo
                            ))
                            {
                                throw new Win32Exception();
                            }

                            Interop.Kernel32.CloseHandle(processInfo.hThread);
                        }

                        return processInfo.hProcess;
                    });

                    try
                    {
                        Assert.True(started.WaitForExit(WaitInMS));
                        return started.ExitCode;
                    }
                    finally
                    {
                        started.Kill();
                    }
                }
            });

            process.StartInfo.KillOnParentExit = killOnParentExit;
            process.Start();

            try
            {
                Assert.True(process.WaitForExit(WaitInMS));
                Assert.Equal(RemoteExecutor.SuccessExitCode, process.ExitCode);
            }
            finally
            {
                process.Kill();
            }
        }

        private int RunWithInvalidHandles(ProcessStartInfo startInfo)
        {
            const nint INVALID_HANDLE_VALUE = -1;

            // RemoteExector has provided us with the right path and arguments,
            // we just need to add the terminating null character.
            string arguments = $"\"{startInfo.FileName}\" {startInfo.Arguments}\0";

            Interop.Kernel32.STARTUPINFOEX startupInfoEx = default;
            Interop.Kernel32.PROCESS_INFORMATION processInfo = default;
            Interop.Kernel32.SECURITY_ATTRIBUTES unused_SecAttrs = default;

            startupInfoEx.StartupInfo.cb = sizeof(Interop.Kernel32.STARTUPINFOEX);
            startupInfoEx.StartupInfo.hStdInput = INVALID_HANDLE_VALUE;
            startupInfoEx.StartupInfo.hStdOutput = INVALID_HANDLE_VALUE;
            startupInfoEx.StartupInfo.hStdError = INVALID_HANDLE_VALUE;

            // If STARTF_USESTDHANDLES is not set, the new process will inherit the standard handles.
            startupInfoEx.StartupInfo.dwFlags = Interop.Advapi32.StartupInfoOptions.STARTF_USESTDHANDLES;

            bool retVal = false;
            fixed (char* commandLinePtr = arguments)
            {
                // SAFETY: To be audited
                unsafe
                {
                    retVal = Interop.Kernel32.CreateProcess(
                        null,
                        commandLinePtr,
                        ref unused_SecAttrs,
                        ref unused_SecAttrs,
                        bInheritHandles: false,
                        Interop.Kernel32.EXTENDED_STARTUPINFO_PRESENT,
                        null,
                        null,
                        &startupInfoEx,
                        &processInfo
                    );
                }

                if (!retVal)
                {
                    throw new Win32Exception();
                }
            }

            try
            {
                using SafeProcessHandle safeProcessHandle = new(processInfo.hProcess, ownsHandle: true);

                try
                {
                    ProcessExitStatus exitStatus = safeProcessHandle.WaitForExitOrKillOnTimeout(TimeSpan.FromMilliseconds(WaitInMS));
                    return exitStatus.ExitCode;
                }
                finally
                {
                    safeProcessHandle.Kill();
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Kernel32.CloseHandle(processInfo.hThread);
                }
            }
        }

        private static string GetSafeFileHandleId(SafeFileHandle handle)
        {
            const int MaxPath = 32_767;
            char[] buffer = new char[MaxPath];
            uint result;
            fixed (char* ptr = buffer)
            {
                // SAFETY: To be audited
                unsafe
                {
                    result = Interop.Kernel32.GetFinalPathNameByHandle(handle, ptr, (uint)MaxPath, Interop.Kernel32.FILE_NAME_NORMALIZED);
                }
            }

            if (result == 0)
            {
                throw new Win32Exception();
            }

            return new string(buffer, 0, (int)result);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public void CreateAnonymousPipe_RestrictedToken(bool asyncRead, bool asyncWrite)
        {
            RemoteExecutor.Invoke(static (asyncReadStr, asyncWriteStr) =>
            {
                bool asyncRead = bool.Parse(asyncReadStr);
                bool asyncWrite = bool.Parse(asyncWriteStr);

                RunWithRestrictedToken(() =>
                {
                    SafeFileHandle.CreateAnonymousPipe(out SafeFileHandle readHandle, out SafeFileHandle writeHandle, asyncRead, asyncWrite);

                    using (readHandle)
                    using (writeHandle)
                    {
                        using FileStream writeStream = new(writeHandle, FileAccess.Write, bufferSize: 1, isAsync: asyncWrite);
                        using FileStream readStream = new(readHandle, FileAccess.Read, bufferSize: 1, isAsync: asyncRead);

                        byte[] expected = "hello"u8.ToArray();
                        writeStream.Write(expected);

                        byte[] actual = new byte[expected.Length];
                        readStream.ReadExactly(actual);
                        Assert.Equal(expected, actual);
                    }
                });
            }, asyncRead.ToString(), asyncWrite.ToString()).Dispose();
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public void RedirectOutputAndError_RestrictedToken(bool largeDefaultDacl)
        {
            RemoteExecutor.Invoke(static largeDefaultDaclStr =>
            {
                bool largeDefaultDacl = bool.Parse(largeDefaultDaclStr);

                RunWithRestrictedToken(() =>
                {
                    ProcessTextOutput result = Process.RunAndCaptureText(
                        Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                        ["/c", "echo Hello from stdout&& echo Error from stderr 1>&2"],
                        TimeSpan.FromMilliseconds(WaitInMS));

                    Assert.Equal(0, result.ExitStatus.ExitCode);
                    Assert.Equal("Hello from stdout\r\n", result.StandardOutput);
                    Assert.Equal("Error from stderr \r\n", result.StandardError);
                }, largeDefaultDacl);
            }, largeDefaultDacl.ToString()).Dispose();
        }

        private static void RunWithRestrictedToken(Action action, bool largeDefaultDacl = false)
        {
            const uint TOKEN_DUPLICATE = 0x0002;
            const uint TOKEN_IMPERSONATE = 0x0004;
            const uint TOKEN_QUERY = 0x0008;
            const uint TOKEN_ADJUST_DEFAULT = 0x0080;
            const uint TokenDefaultDacl = 6;
            const uint SDDL_REVISION_1 = 1;
            const int SecurityImpersonation = 2;
            const int TokenImpersonation = 2;

            nint processToken = 0;
            nint restrictedToken = 0;
            nint impersonationToken = 0;
            nint everyoneSid = 0;
            nint authenticatedUsersSid = 0;
            nint usersSid = 0;
            nint securityDescriptor = 0;

            unsafe
            {
                try
                {
                    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_DUPLICATE | TOKEN_QUERY | TOKEN_ADJUST_DEFAULT, out processToken))
                    {
                        throw new Win32Exception();
                    }

                    if (!ConvertStringSidToSidW("S-1-1-0", out everyoneSid) ||
                        !ConvertStringSidToSidW("S-1-5-11", out authenticatedUsersSid) ||
                        !ConvertStringSidToSidW("S-1-5-32-545", out usersSid))
                    {
                        throw new Win32Exception();
                    }

                    SID_AND_ATTRIBUTES* sidsToRestrict = stackalloc SID_AND_ATTRIBUTES[3];
                    sidsToRestrict[0] = new() { Sid = everyoneSid, Attributes = 0 };
                    sidsToRestrict[1] = new() { Sid = authenticatedUsersSid, Attributes = 0 };
                    sidsToRestrict[2] = new() { Sid = usersSid, Attributes = 0 };
                    if (!CreateRestrictedToken(processToken, 0, 0, null, 0, null, 3, sidsToRestrict, out restrictedToken))
                    {
                        throw new Win32Exception();
                    }

                    string sddl = largeDefaultDacl
                        ? "D:(A;;GA;;;WD)(A;;GA;;;AU)(A;;GA;;;BU)(A;;GA;;;WD)(A;;GA;;;AU)(A;;GA;;;BU)(A;;GA;;;WD)(A;;GA;;;AU)(A;;GA;;;BU)(A;;GA;;;WD)(A;;GA;;;AU)(A;;GA;;;BU)(A;;GA;;;WD)(A;;GA;;;AU)(A;;GA;;;BU)(A;;GA;;;WD)"
                        : "D:(A;;GA;;;WD)";
                    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, SDDL_REVISION_1, out securityDescriptor, 0))
                    {
                        throw new Win32Exception();
                    }

                    if (!GetSecurityDescriptorDacl(securityDescriptor, out bool daclPresent, out nint dacl, out _) || !daclPresent)
                    {
                        throw new Win32Exception();
                    }

                    if (!SetTokenInformation(restrictedToken, TokenDefaultDacl, &dacl, (uint)sizeof(nint)))
                    {
                        throw new Win32Exception();
                    }

                    if (!DuplicateTokenEx(restrictedToken, TOKEN_IMPERSONATE | TOKEN_QUERY, 0, SecurityImpersonation, TokenImpersonation, out impersonationToken))
                    {
                        throw new Win32Exception();
                    }

                    if (!SetThreadToken(0, impersonationToken))
                    {
                        throw new Win32Exception();
                    }

                    try
                    {
                        action();
                    }
                    finally
                    {
                        SetThreadToken(0, 0);
                    }
                }
                finally
                {
                    if (impersonationToken != 0) Interop.Kernel32.CloseHandle(impersonationToken);
                    if (restrictedToken != 0) Interop.Kernel32.CloseHandle(restrictedToken);
                    if (processToken != 0) Interop.Kernel32.CloseHandle(processToken);
                    if (everyoneSid != 0) LocalFree(everyoneSid);
                    if (authenticatedUsersSid != 0) LocalFree(authenticatedUsersSid);
                    if (usersSid != 0) LocalFree(usersSid);
                    if (securityDescriptor != 0) LocalFree(securityDescriptor);
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SID_AND_ATTRIBUTES
        {
            public nint Sid;
            public uint Attributes;
        }

        [DllImport("kernel32.dll")]
        private static extern unsafe nint GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern unsafe nint LocalFree(nint hMem);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern unsafe bool OpenProcessToken(nint ProcessHandle, uint DesiredAccess, out nint TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern unsafe bool ConvertStringSidToSidW(string StringSid, out nint Sid);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern unsafe bool CreateRestrictedToken(
            nint ExistingTokenHandle,
            uint Flags,
            uint DisableSidCount,
            void* SidsToDisable,
            uint DeletePrivilegeCount,
            void* PrivilegesToDelete,
            uint RestrictedSidCount,
            SID_AND_ATTRIBUTES* SidsToRestrict,
            out nint NewTokenHandle);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern unsafe bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
            string StringSecurityDescriptor,
            uint StringSDRevision,
            out nint SecurityDescriptor,
            nint SecurityDescriptorSize);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern unsafe bool GetSecurityDescriptorDacl(
            nint pSecurityDescriptor,
            out bool lpbDaclPresent,
            out nint pDacl,
            out bool lpbDaclDefaulted);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern unsafe bool SetTokenInformation(
            nint TokenHandle,
            uint TokenInformationClass,
            void* TokenInformation,
            uint TokenInformationLength);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern unsafe bool DuplicateTokenEx(
            nint hExistingToken,
            uint dwDesiredAccess,
            nint lpTokenAttributes,
            int ImpersonationLevel,
            int TokenType,
            out nint phNewToken);

        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern unsafe bool SetThreadToken(nint Thread, nint Token);
    }
}
