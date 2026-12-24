// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class Advapi32
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.Advapi32, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool DuplicateTokenEx(
            SafeAccessTokenHandle hExistingToken,
            uint dwDesiredAccess,
            IntPtr lpTokenAttributes,   // LPSECURITY_ATTRIBUTES
            uint ImpersonationLevel,
            uint TokenType,
            ref SafeAccessTokenHandle phNewToken);
    }
}
