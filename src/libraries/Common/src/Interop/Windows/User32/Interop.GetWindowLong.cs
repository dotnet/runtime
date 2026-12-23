// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class User32
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Libraries.User32, EntryPoint = "GetWindowLongW")]
        public static unsafe partial int GetWindowLong(IntPtr hWnd, int uCmd);
    }
}
