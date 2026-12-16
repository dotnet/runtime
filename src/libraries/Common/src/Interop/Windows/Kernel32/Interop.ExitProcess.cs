// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static unsafe partial class Kernel32
    {
        /// <safety>P/Invoke that terminates the process with the given exit code; ExitProcess accepts any value and no caller-supplied memory is accessed.</safety>
        [DoesNotReturn]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Libraries.Kernel32, EntryPoint = "ExitProcess")]
        internal static safe partial void ExitProcess(int exitCode);
    }
}
