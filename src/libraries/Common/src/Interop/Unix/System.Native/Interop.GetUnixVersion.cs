// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Text;

internal static partial class Interop
{
    internal static partial class Sys
    {
        [LibraryImport(Libraries.SystemNative, EntryPoint = "SystemNative_GetUnixVersion", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        private static unsafe partial int GetUnixVersion(byte[] version, ref int capacity);

        internal static string GetUnixVersion()
        {
            // max value of _UTSNAME_LENGTH on known Unix platforms is 1024.
            const int _UTSNAME_LENGTH = 1024;
            int capacity = _UTSNAME_LENGTH + 1; // +1 for null terminator
            var version = new byte[capacity];

            bool success;
            // SAFETY: To be audited
            unsafe
            {
                success = GetUnixVersion(version, ref capacity) == 0;
            }
            if (!success)
            {
                // Check if the function failed due to insufficient buffer.
                if (capacity > version.Length)
                {
                    version = new byte[capacity];
                    // SAFETY: To be audited
                    unsafe
                    {
                        success = GetUnixVersion(version, ref capacity) == 0;
                    }
                }
            }

            if (!success)
            {
                return string.Empty;
            }

            Debug.Assert(Array.IndexOf<byte>(version, 0) >= 0);
            // SAFETY: To be audited
            unsafe
            {
                fixed (byte* ptr = version)
                {
                    return Utf8StringMarshaller.ConvertToManaged(ptr)!;
                }
            }
        }
    }
}
