// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Kernel32
    {
        /// <safety>P/Invoke that suspends the current thread; any millisecond count is valid (0 yields, INFINITE waits forever) and no caller-supplied memory is accessed.</safety>
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Libraries.Kernel32)]
        internal static safe partial void Sleep(uint milliseconds);
    }
}
