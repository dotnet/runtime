// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Sys
    {
        // SAFETY: Reads a global setting.
        [LibraryImport(Libraries.SystemNative, EntryPoint = "SystemNative_GetSignalForBreak")]
        [SuppressGCTransition]
        internal static safe partial int GetSignalForBreak();

        [LibraryImport(Libraries.SystemNative, EntryPoint = "SystemNative_SetSignalForBreak")]
        internal static unsafe partial int SetSignalForBreak(int signalForBreak);
    }
}
