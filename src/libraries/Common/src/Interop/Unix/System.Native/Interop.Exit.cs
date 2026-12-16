// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal unsafe partial class Sys
    {
        /// <safety>P/Invoke that passes the argument to exit(); exit accepts any int status and no caller-supplied memory is accessed.</safety>
        [DoesNotReturn]
        [LibraryImport(Interop.Libraries.SystemNative, EntryPoint = "SystemNative_Exit")]
        internal static safe partial void Exit(int exitCode);
    }
}
