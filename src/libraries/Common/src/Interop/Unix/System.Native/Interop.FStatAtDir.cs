// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Sys
    {
        [LibraryImport(Libraries.SystemNative, EntryPoint = "SystemNative_FStatAtDir", SetLastError = true)]
        internal static unsafe partial int FStatAtDir(IntPtr dir, byte* path, [MarshalAs(UnmanagedType.Bool)] bool followSymlinks, out FileStatus output);
    }
}
