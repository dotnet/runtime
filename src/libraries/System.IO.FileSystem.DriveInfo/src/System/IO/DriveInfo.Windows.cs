// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace System.IO
{
    public sealed partial class DriveInfo
    {
        private static string NormalizeDriveName(string driveName)
        {
            return DriveInfoInternal.NormalizeDriveName(driveName);
        }

        public DriveType DriveType
        {
            get
            {
                // GetDriveType can't fail
                // SAFETY: To be audited
                unsafe
                {
                    return (DriveType)Interop.Kernel32.GetDriveType(Name);
                }
            }
        }

        public string DriveFormat
        {
            get
            {
                char* fileSystemName = stackalloc char[Interop.Kernel32.MAX_PATH + 1];

                using (DisableMediaInsertionPrompt.Create())
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!Interop.Kernel32.GetVolumeInformation(Name, null, 0, null, null, out int fileSystemFlags, fileSystemName, Interop.Kernel32.MAX_PATH + 1))
                        {
                            throw Error.GetExceptionForLastWin32DriveError(Name);
                        }
                    }
                }
                // SAFETY: To be audited
                unsafe
                {
                    return new string(fileSystemName);
                }
            }
        }

        public long AvailableFreeSpace
        {
            get
            {
                long userBytes, totalBytes, freeBytes;

                using (DisableMediaInsertionPrompt.Create())
                {
                    bool r;
                    // SAFETY: To be audited
                    unsafe
                    {
                        r = Interop.Kernel32.GetDiskFreeSpaceEx(Name, out userBytes, out totalBytes, out freeBytes);
                    }
                    if (!r)
                        throw Error.GetExceptionForLastWin32DriveError(Name);
                }
                return userBytes;
            }
        }

        public long TotalFreeSpace
        {
            get
            {
                long userBytes, totalBytes, freeBytes;

                using (DisableMediaInsertionPrompt.Create())
                {
                    bool r;
                    // SAFETY: To be audited
                    unsafe
                    {
                        r = Interop.Kernel32.GetDiskFreeSpaceEx(Name, out userBytes, out totalBytes, out freeBytes);
                    }
                    if (!r)
                        throw Error.GetExceptionForLastWin32DriveError(Name);
                }
                return freeBytes;
            }
        }

        public long TotalSize
        {
            get
            {
                // Don't cache this, to handle variable sized floppy drives
                // or other various removable media drives.
                long userBytes, totalBytes, freeBytes;

                using (DisableMediaInsertionPrompt.Create())
                {
                    bool r;
                    // SAFETY: To be audited
                    unsafe
                    {
                        r = Interop.Kernel32.GetDiskFreeSpaceEx(Name, out userBytes, out totalBytes, out freeBytes);
                    }
                    if (!r)
                        throw Error.GetExceptionForLastWin32DriveError(Name);
                }
                return totalBytes;
            }
        }

        public static DriveInfo[] GetDrives()
        {
            string[] drives = DriveInfoInternal.GetLogicalDrives();
            DriveInfo[] result = new DriveInfo[drives.Length];
            for (int i = 0; i < drives.Length; i++)
            {
                result[i] = new DriveInfo(drives[i]);
            }
            return result;
        }

        // Null is a valid volume label.
        [AllowNull]
        public string VolumeLabel
        {
            get
            {
                char* volumeName = stackalloc char[Interop.Kernel32.MAX_PATH + 1];

                using (DisableMediaInsertionPrompt.Create())
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!Interop.Kernel32.GetVolumeInformation(Name, volumeName, Interop.Kernel32.MAX_PATH + 1, null, null, out int fileSystemFlags, null, 0))
                        {
                            throw Error.GetExceptionForLastWin32DriveError(Name);
                        }
                    }
                }

                // SAFETY: To be audited
                unsafe
                {
                    return new string(volumeName);
                }
            }
            [SupportedOSPlatform("windows")]
            set
            {
                using (DisableMediaInsertionPrompt.Create())
                {
                    bool r;
                    // SAFETY: To be audited
                    unsafe
                    {
                        r = Interop.Kernel32.SetVolumeLabel(Name, value);
                    }
                    if (!r)
                    {
                        int errorCode = Marshal.GetLastPInvokeError();
                        // Provide better message
                        if (errorCode == Interop.Errors.ERROR_ACCESS_DENIED)
                            throw new UnauthorizedAccessException(SR.InvalidOperation_SetVolumeLabelFailed);
                        throw Error.GetExceptionForWin32DriveError(errorCode, Name);
                    }
                }
            }
        }
    }
}
