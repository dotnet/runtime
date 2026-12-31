// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.Security.Principal;

internal static partial class Interop
{
    [StructLayout(LayoutKind.Sequential, Size = 40)]
    public struct PROCESS_MEMORY_COUNTERS
    {
        public unsafe uint cb;
        public unsafe uint PageFaultCount;
        public unsafe uint PeakWorkingSetSize;
        public unsafe uint WorkingSetSize;
        public unsafe uint QuotaPeakPagedPoolUsage;
        public unsafe uint QuotaPagedPoolUsage;
        public unsafe uint QuotaPeakNonPagedPoolUsage;
        public unsafe uint QuotaNonPagedPoolUsage;
        public unsafe uint PagefileUsage;
        public unsafe uint PeakPagefileUsage;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct STARTUPINFO
    {
        public int cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public int dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct USER_INFO_1
    {
        public string usri1_name;
        public string usri1_password;
        public uint usri1_password_age;
        public uint usri1_priv;
        public string usri1_home_dir;
        public string usri1_comment;
        public uint usri1_flags;
        public string usri1_script_path;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TOKEN_USER
    {
        public SID_AND_ATTRIBUTES User;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct SID_AND_ATTRIBUTES
    {
        public IntPtr Sid;
        public int Attributes;
    }

        
    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern unsafe SafeProcessHandle OpenProcess(int dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern unsafe bool GenerateConsoleCtrlEvent(uint dwCtrlEvent, uint dwProcessGroupId);

    [DllImport("kernel32.dll")]
    public static extern unsafe bool GetProcessWorkingSetSizeEx(SafeProcessHandle hProcess, out IntPtr lpMinimumWorkingSetSize, out IntPtr lpMaximumWorkingSetSize, out uint flags);

    [DllImport("kernel32.dll")]
    internal static extern unsafe bool ProcessIdToSessionId(uint dwProcessId, out uint pSessionId);

    [DllImport("kernel32.dll")]
    public static extern unsafe int GetProcessId(SafeProcessHandle nativeHandle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    public static extern unsafe void GetStartupInfoW(out STARTUPINFO lpStartupInfo);

    [DllImport("kernel32.dll")]
    internal static extern unsafe int GetConsoleCP();

    [DllImport("kernel32.dll")]
    internal static extern unsafe int GetConsoleOutputCP();

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern unsafe int SetConsoleCP(int codePage);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern unsafe int SetConsoleOutputCP(int codePage);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern unsafe int FreeConsole();

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern unsafe int AllocConsole();

    [DllImport("advapi32.dll")]
    internal static extern unsafe bool OpenProcessToken(SafeProcessHandle ProcessHandle, uint DesiredAccess, out SafeProcessHandle TokenHandle);

    [DllImport("advapi32.dll")]
    internal static extern unsafe bool GetTokenInformation(SafeProcessHandle TokenHandle, uint TokenInformationClass, IntPtr TokenInformation, int TokenInformationLength, ref int ReturnLength);

    [DllImport("shell32.dll")]
    internal static extern unsafe int SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

    internal static bool ProcessTokenToSid(SafeProcessHandle token, out SecurityIdentifier sid)
    {
        bool ret = false;
        sid = null;
        IntPtr tu = IntPtr.Zero;
        try
        {
            TOKEN_USER tokUser;
            const int bufLength = 256;

            tu = Marshal.AllocHGlobal(bufLength);
            int cb = bufLength;
            // SAFETY: To be audited
            unsafe
            {
                ret = GetTokenInformation(token, 1, tu, cb, ref cb);
            }
            if (ret)
            {
                // SAFETY: To be audited
                unsafe
                {
                    tokUser = Marshal.PtrToStructure<TOKEN_USER>(tu);
                    sid = new SecurityIdentifier(tokUser.User.Sid);
                }
            }
            return ret;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (tu != IntPtr.Zero)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(tu);
                }
            }
        }
    }

    internal static class ExitCodes
    {
        internal const uint NERR_Success = 0;
        internal const uint NERR_UserNotFound = 2221;
    }
}
