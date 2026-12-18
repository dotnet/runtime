// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class Sys
    {
        [LibraryImport(Libraries.SystemNative, EntryPoint = "SystemNative_UsesMemfdForTemporaryFiles")]
        private static partial int UsesMemfdForTemporaryFilesImpl();

        [LibraryImport(Libraries.SystemNative, EntryPoint = "SystemNative_CreateTemporaryFile", SetLastError = true)]
        internal static unsafe partial SafeFileHandle CreateTemporaryFile(byte* pathTemplate);

        internal static bool UsesMemfdForTemporaryFiles => UsesMemfdForTemporaryFilesImpl() == 1;
    }
}
