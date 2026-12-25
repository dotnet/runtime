// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Win32.SafeHandles;

namespace System.IO
{
    public static partial class File
    {
        private const string NullDevicePath = "NUL";

        private static SafeFileHandle OpenHandleForRead(string path, FileOptions options, out long fileLength)
        {
            SafeFileHandle sfh = OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read, options);
            try
            {
                fileLength = sfh.CanSeek ? sfh.GetFileLength() : 0;
                return sfh;
            }
            catch
            {
                sfh.Dispose();
                throw;
            }
        }

        private static UnixFileMode GetUnixFileModeCore(string path)
            => throw new PlatformNotSupportedException(SR.PlatformNotSupported_UnixFileMode);

        private static UnixFileMode GetUnixFileModeCore(SafeFileHandle fileHandle)
            => throw new PlatformNotSupportedException(SR.PlatformNotSupported_UnixFileMode);

        private static void SetUnixFileModeCore(string path, UnixFileMode mode)
            => throw new PlatformNotSupportedException(SR.PlatformNotSupported_UnixFileMode);

        private static void SetUnixFileModeCore(SafeFileHandle fileHandle, UnixFileMode mode)
            => throw new PlatformNotSupportedException(SR.PlatformNotSupported_UnixFileMode);
    }
}
