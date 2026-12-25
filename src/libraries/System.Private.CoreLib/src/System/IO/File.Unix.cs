// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Win32.SafeHandles;

namespace System.IO
{
    public static partial class File
    {
        private const string NullDevicePath = "/dev/null";

        private static SafeFileHandle OpenHandleForRead(string path, FileOptions options, out long fileLength)
        {
            Strategies.FileStreamHelpers.ValidateArguments(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 0, options, preallocationSize: 0);

            SafeFileHandle sfh = SafeFileHandle.OpenReadOnly(Path.GetFullPath(path), options, out fileLength, out _);
            if (fileLength > 0 && !sfh.CanSeek)
            {
                fileLength = 0;
            }

            return sfh;
        }

        private static UnixFileMode GetUnixFileModeCore(string path)
            => FileSystem.GetUnixFileMode(Path.GetFullPath(path));

        private static UnixFileMode GetUnixFileModeCore(SafeFileHandle fileHandle)
            => FileSystem.GetUnixFileMode(fileHandle);

        private static void SetUnixFileModeCore(string path, UnixFileMode mode)
            => FileSystem.SetUnixFileMode(Path.GetFullPath(path), mode);

        private static void SetUnixFileModeCore(SafeFileHandle fileHandle, UnixFileMode mode)
            => FileSystem.SetUnixFileMode(fileHandle, mode);
    }
}
