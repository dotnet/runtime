// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Advapi32
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Libraries.Advapi32)]
        internal static unsafe partial int EventWriteString(
            long registrationHandle,
            byte level,
            long keyword,
            [MarshalAs(UnmanagedType.LPStr)] string msg);
    }
}
