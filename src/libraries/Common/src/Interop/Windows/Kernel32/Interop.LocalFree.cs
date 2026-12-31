// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Kernel32
    {
        // https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-localfree
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Libraries.Kernel32)]
        // [return: NativeTypeName("HLOCAL")]
        private static unsafe partial nint LocalFree(
            // [NativeTypeName("HLOCAL")]
            nint hMem);

        internal static unsafe void* LocalFree(void* ptr)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (void*)LocalFree((nint)ptr);
            }
        }
    }
}
