// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

internal partial class Interop
{
    internal static partial class Kernel32
    {
        // SAFETY: Writes the thread's last-error value; any value is valid.
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Libraries.Kernel32)]
        [SuppressGCTransition]
        internal static safe partial void SetLastError(int errorCode);
    }
}
