// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Runtime
    {
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_BindJSImportST")]
        public static unsafe partial nint BindJSImportST(void* signature);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_InvokeJSImportST")]
        public static unsafe partial void InvokeJSImportST(int importHandle, nint args);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_ReleaseCSOwnedObject")]
        internal static unsafe partial void ReleaseCSOwnedObject(nint jsHandle);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_InvokeJSFunction")]
        public static unsafe partial void InvokeJSFunction(nint functionHandle, nint data);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_ResolveOrRejectPromise")]
        public static unsafe partial void ResolveOrRejectPromise(nint data);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_RegisterGCRoot")]
        public static unsafe partial nint RegisterGCRoot(void* start, int bytesSize, IntPtr name);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_DeregisterGCRoot")]
        public static unsafe partial void DeregisterGCRoot(nint handle);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_CancelPromise")]
        public static unsafe partial void CancelPromise(nint gcHandle);

#if FEATURE_BROWSER_MAIN_INTEROP
        internal enum MainPostResult { Posted, Stopping, Failed }

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_PostMainFinalizer")]
        internal static unsafe partial MainPostResult PostMainFinalizer(delegate* unmanaged<nint, void> callback, nint arg);
#endif
    }
}
