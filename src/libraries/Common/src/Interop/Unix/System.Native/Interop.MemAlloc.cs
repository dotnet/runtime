// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Sys
    {
        [LibraryImport(Interop.Libraries.SystemNative, EntryPoint = "SystemNative_AlignedAlloc")]
        internal static unsafe partial void* AlignedAlloc(nuint alignment, nuint size);

        [LibraryImport(Interop.Libraries.SystemNative, EntryPoint = "SystemNative_AlignedFree")]
        internal static unsafe partial void AlignedFree(void* ptr);

        [LibraryImport(Interop.Libraries.SystemNative, EntryPoint = "SystemNative_AlignedRealloc")]
        internal static unsafe partial void* AlignedRealloc(void* ptr, nuint alignment, nuint new_size);

        [LibraryImport(Interop.Libraries.SystemNative, EntryPoint = "SystemNative_Calloc")]
        internal static unsafe partial void* Calloc(nuint num, nuint size);

        [LibraryImport(Interop.Libraries.SystemNative, EntryPoint = "SystemNative_Free")]
        internal static unsafe partial void Free(void* ptr);

        [LibraryImport(Interop.Libraries.SystemNative, EntryPoint = "SystemNative_Malloc")]
        internal static unsafe partial void* Malloc(nuint size);

        [LibraryImport(Interop.Libraries.SystemNative, EntryPoint = "SystemNative_Realloc")]
        internal static unsafe partial void* Realloc(void* ptr, nuint new_size);
    }
}
