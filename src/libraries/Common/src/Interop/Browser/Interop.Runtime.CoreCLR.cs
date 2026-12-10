// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static unsafe partial class Runtime
    {
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_BindJSImportST")]
        public static unsafe partial nint BindJSImportST(void* signature);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_InvokeJSImportST")]
        public static partial void InvokeJSImportST(int importHandle, nint args);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_ReleaseCSOwnedObject")]
        internal static partial void ReleaseCSOwnedObject(nint jsHandle);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_InvokeJSFunction")]
        public static partial void InvokeJSFunction(nint functionHandle, nint data);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_ResolveOrRejectPromise")]
        public static partial void ResolveOrRejectPromise(nint data);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_RegisterGCRoot")]
        public static partial nint RegisterGCRoot(void* start, int bytesSize, IntPtr name);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_DeregisterGCRoot")]
        public static partial void DeregisterGCRoot(nint handle);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_CancelPromise")]
        public static partial void CancelPromise(nint gcHandle);

#if FEATURE_WASM_MANAGED_THREADS
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_ReleaseCSOwnedObjectPost")]
        internal static partial void ReleaseCSOwnedObjectPost(nint targetNativeTID, nint jsHandle);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_InvokeJSFunctionSend")]
        public static partial void InvokeJSFunctionSend(nint targetNativeTID, nint functionHandle, nint data);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_ResolveOrRejectPromisePost")]
        public static partial void ResolveOrRejectPromisePost(nint targetNativeTID, nint data);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_InstallWebWorkerInterop")]
        public static partial void InstallWebWorkerInterop(nint proxyContextGCHandle, void* beforeSyncJSImport, void* afterSyncJSImport, void* pumpHandler);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_UninstallWebWorkerInterop")]
        public static partial void UninstallWebWorkerInterop();
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_InvokeJSImportSync")]
        public static partial void InvokeJSImportSync(nint signature, nint args);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_InvokeJSImportSyncSend")]
        public static partial void InvokeJSImportSyncSend(nint targetNativeTID, nint signature, nint args);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_InvokeJSImportAsyncPost")]
        public static partial void InvokeJSImportAsyncPost(nint targetNativeTID, nint signature, nint args);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_CancelPromisePost")]
        public static partial void CancelPromisePost(nint targetNativeTID, nint taskHolderGCHandle);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_ScheduleSynchronizationContext")]
        public static partial void ScheduleSynchronizationContext(nint targetNativeTID);
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_GetCurrentThreadId")]
        public static partial nint GetCurrentThreadId();
#endif

        // TODO-WASM: delete once we switch to CoreCLR only
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_AssemblyGetEntryPoint")]
        public static partial void AssemblyGetEntryPoint(IntPtr assemblyNamePtr, int auto_insert_breakpoint, void** monoMethodPtrPtr);
    }
}
