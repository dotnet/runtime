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
        internal static partial void ReleaseCSOwnedObject(nint jsHandle, int handoffs);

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

#if FEATURE_WASM_JS_INTEROP_LOCKS
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_GetThreadBlockingMode")]
        public static partial int GetThreadBlockingMode();

        // Sync request to the mailbox of a JS realm or a managed thread, see interop_mailbox.c.
        // Returns ResultClosed when the target stopped, for example a JSWebWorker.
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_DispatchToRealm")]
        public static partial int DispatchToRealm(nint mailbox, int op, nint arg0, nint arg1);

        // Fire-and-forget request to the mailbox of a JS realm or a managed thread.
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_PostToRealm")]
        public static partial void PostToRealm(nint mailbox, int op, nint arg0, nint arg1);

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_GetUIMailbox")]
        public static partial nint GetUIMailbox();

        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_GetCurrentMailbox")]
        public static partial nint GetCurrentMailbox();

        // Starts a JS realm pthread paired with the managed thread that owns managedMailbox; returns its mailbox or 0.
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_CreateRealm")]
        public static partial nint CreateRealm(nint managedMailbox);

        // Runs the message loop of the current thread until a StopDispatcher request.
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_RunDispatcher")]
        public static partial void RunDispatcher();

        // Keep in sync with interop_mailbox.c and interop/mailbox.ts.
        internal const int OpBindJSImport = 1;
        internal const int OpInvokeJSImport = 2;
        internal const int OpInvokeJSFunction = 3;
        internal const int OpReleaseCSOwnedObject = 4;
        internal const int OpResolveOrRejectPromise = 5;
        internal const int OpCancelPromise = 6;
        internal const int OpInvokeJSImportBySignature = 7;
        internal const int OpInstallRealm = 8;
        internal const int OpUninstallRealm = 9;
        internal const int OpPumpSyncContext = 22;
        internal const int OpStopDispatcher = 23;

        internal const int ResultClosed = int.MinValue;
#endif

        // TODO-WASM: delete once we switch to CoreCLR only
        [LibraryImport(Libraries.JavaScriptNative, EntryPoint = "SystemInteropJS_AssemblyGetEntryPoint")]
        public static partial void AssemblyGetEntryPoint(IntPtr assemblyNamePtr, int auto_insert_breakpoint, void** monoMethodPtrPtr);
    }
}
