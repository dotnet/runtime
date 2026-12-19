// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { InternalExchange, InteropJavaScriptExports, InteropJavaScriptExportsTable, JSFnHandle, JSFunctionSignature, JSMarshalerArguments, VoidPtr } from "../interop/types";
import type { GCHandle, JSHandle, CSFnHandle, CharPtr } from "../types";
import { InternalExchangeIndex } from "../types";
import { _ems_ } from "../../Common/JavaScript/ems-ambient";

import GitHash from "consts:gitHash";

// With threads, these run on the calling pthread, which has no JS realm. They forward to the UI realm
// through the interop mailbox; keep the operation numbers in sync with interop_mailbox.c.
// Library functions are serialized at link time, so test the runtime flag rather than a module constant.

export function SystemInteropJS_BindJSImportST(signature: JSFunctionSignature): VoidPtr {
    if (_ems_.DOTNET.wasmEnableThreads && _ems_.ENVIRONMENT_IS_PTHREAD) {
        return _ems_._SystemInteropJS_DispatchToUI(1, signature as any, 0) as any;
    }
    return _ems_.dotnetRuntimeExports.bindJSImportST(signature);
}

export function SystemInteropJS_InvokeJSImportST(functionHandle: JSFnHandle, args: JSMarshalerArguments): void {
    if (_ems_.DOTNET.wasmEnableThreads && _ems_.ENVIRONMENT_IS_PTHREAD) {
        _ems_._SystemInteropJS_DispatchToUI(2, functionHandle as any, args as any);
        return;
    }
    _ems_.dotnetRuntimeExports.invokeJSImportST(functionHandle, args);
}

export function SystemInteropJS_ReleaseCSOwnedObject(jsHandle: JSHandle, handoffs: number): void {
    if (_ems_.DOTNET.wasmEnableThreads && _ems_.ENVIRONMENT_IS_PTHREAD) {
        // The handoff count makes a late release harmless, so JSHandles don't wait for the UI.
        // JSVHandles must be released before the managed side reuses them.
        if ((jsHandle as any) > 0) {
            _ems_._SystemInteropJS_PostToUI(4, jsHandle as any, handoffs);
        } else {
            _ems_._SystemInteropJS_DispatchToUI(4, jsHandle as any, handoffs);
        }
        return;
    }
    _ems_.dotnetRuntimeExports.releaseCSOwnedObject(jsHandle, handoffs);
}

export function SystemInteropJS_ResolveOrRejectPromise(args: JSMarshalerArguments): void {
    if (_ems_.DOTNET.wasmEnableThreads && _ems_.ENVIRONMENT_IS_PTHREAD) {
        _ems_._SystemInteropJS_DispatchToUI(5, 0, args as any);
        return;
    }
    _ems_.dotnetRuntimeExports.resolveOrRejectPromise(args);
}

export function SystemInteropJS_CancelPromise(taskHolderGCHandle: GCHandle): void {
    if (_ems_.DOTNET.wasmEnableThreads && _ems_.ENVIRONMENT_IS_PTHREAD) {
        _ems_._SystemInteropJS_DispatchToUI(6, taskHolderGCHandle as any, 0);
        return;
    }
    _ems_.dotnetRuntimeExports.cancelPromise(taskHolderGCHandle);
}

export function SystemInteropJS_InvokeJSFunction(functionJSSHandle: JSHandle, args: JSMarshalerArguments): void {
    if (_ems_.DOTNET.wasmEnableThreads && _ems_.ENVIRONMENT_IS_PTHREAD) {
        _ems_._SystemInteropJS_DispatchToUI(3, functionJSSHandle as any, args as any);
        return;
    }
    _ems_.dotnetRuntimeExports.invokeJSFunction(functionJSSHandle, args);
}

// Runs on a new JSWebWorker realm pthread, see SystemInteropJS_CreateRealm in interop_mailbox.c.
// The worker has the Emscripten closure but no loader, so the JS modules are initialized here
// with a minimal internals table, the first time the worker hosts a realm.
export function SystemInteropJS_StartRealm(realm: number, managed: number, completion: number, threadBlockingMode: number, runtimeUrlPtr: number): void {
    const start = async () => {
        let internals = _ems_.DOTNET_INTEROP.realmInternals;
        if (!internals) {
            internals = [
                {
                    Module: _ems_.Module,
                    runtimeBuildInfo: { gitHash: _ems_.DOTNET.gitHash, wasmEnableThreads: true },
                    INTERNAL: {},
                    getConfig: () => ({}),
                } as any,
                [], {} as any,
                undefined as any, undefined as any, undefined as any, undefined as any, undefined as any, undefined as any, undefined as any,
            ];
            _ems_.DOTNET.dotnetInitializeModule(internals);
            const browserUtils: any = {};
            _ems_.libBrowserUtilsFn(browserUtils);
            browserUtils.dotnetInitializeModule(internals);
            _ems_.DOTNET_INTEROP.dotnetInitializeModule(internals);

            // the URL is ASCII, it was percent-encoded by the browser
            let runtimeUrl = "";
            for (let i = runtimeUrlPtr; _ems_.HEAPU8[i] !== 0; i++) {
                runtimeUrl += String.fromCharCode(_ems_.HEAPU8[i]);
            }
            const runtimeModule = await import(/*! webpackIgnore: true */runtimeUrl);
            runtimeModule.dotnetInitializeRealm(internals);
            _ems_.DOTNET_INTEROP.realmInternals = internals;
        }
        await _ems_.dotnetRuntimeExports.startRealmMailbox(realm, managed, completion, threadBlockingMode);
    };
    start().catch((error) => {
        // The managed thread keeps waiting for the realm and reports the stall.
        // eslint-disable-next-line no-console
        console.error("DOTNET: Failed to start the JSWebWorker realm", error);
    });
}


export const gitHash = GitHash;
export function dotnetInitializeModule(internals: InternalExchange): void {
    if (!Array.isArray(internals)) throw new Error("Expected internals to be an array");
    const runtimeApi = internals[InternalExchangeIndex.RuntimeAPI];
    if (typeof runtimeApi !== "object") throw new Error("Expected internals to have RuntimeAPI");

    if (runtimeApi.runtimeBuildInfo.gitHash && runtimeApi.runtimeBuildInfo.gitHash !== _ems_.DOTNET_INTEROP.gitHash) {
        throw new Error(`Mismatched git hashes between loader and runtime. Loader: ${runtimeApi.runtimeBuildInfo.gitHash}, DOTNET_INTEROP: ${_ems_.DOTNET_INTEROP.gitHash}`);
    }

    internals[InternalExchangeIndex.InteropJavaScriptExportsTable] = interopJavaScriptExportsToTable({
        SystemInteropJS_GetManagedStackTrace: (args: JSMarshalerArguments) => _ems_._SystemInteropJS_GetManagedStackTrace(args),
        SystemInteropJS_CallDelegate: (args: JSMarshalerArguments) => _ems_._SystemInteropJS_CallDelegate(args),
        SystemInteropJS_CompleteTask: (args: JSMarshalerArguments) => _ems_._SystemInteropJS_CompleteTask(args),
        SystemInteropJS_ReleaseJSOwnedObjectByGCHandle: (args: JSMarshalerArguments) => _ems_._SystemInteropJS_ReleaseJSOwnedObjectByGCHandle(args),
        SystemInteropJS_BindAssemblyExports: (args: JSMarshalerArguments) => _ems_._SystemInteropJS_BindAssemblyExports(args),
        SystemInteropJS_CallJSExport: (methodHandle: CSFnHandle, args: JSMarshalerArguments) => _ems_._SystemInteropJS_CallJSExport(methodHandle, args),
        SystemInteropJS_InitializeMailboxes: (mailboxes: VoidPtr, threadBlockingMode: number, runtimeUrl: CharPtr) => _ems_._SystemInteropJS_InitializeMailboxes(mailboxes, threadBlockingMode, runtimeUrl),
        emscripten_main_thread_process_queued_calls: () => _ems_._emscripten_main_thread_process_queued_calls(),
        reservePthreadWorkers,
        SystemInteropJS_ExitRealm: () => _ems_._SystemInteropJS_ExitRealm(),
    });
    function interopJavaScriptExportsToTable(map: InteropJavaScriptExports): InteropJavaScriptExportsTable {
        // keep in sync with interopJavaScriptExportsFromTable()
        return [
            map.SystemInteropJS_GetManagedStackTrace,
            map.SystemInteropJS_CallDelegate,
            map.SystemInteropJS_CompleteTask,
            map.SystemInteropJS_ReleaseJSOwnedObjectByGCHandle,
            map.SystemInteropJS_BindAssemblyExports,
            map.SystemInteropJS_CallJSExport,
            map.SystemInteropJS_InitializeMailboxes,
            map.emscripten_main_thread_process_queued_calls,
            map.reservePthreadWorkers,
            map.SystemInteropJS_ExitRealm,
        ];
    }
    // Chrome starts a new worker only after the UI returns to its event loop, but the UI spins while it waits
    // for a sync call to a managed thread, and that call may start a thread. Keep loaded workers in reserve:
    // whenever a pthread takes a worker, allocate a replacement and queue it behind the loaded ones.
    function reservePthreadWorkers(reserve: number): void {
        if (!_ems_.DOTNET.wasmEnableThreads) {
            return;
        }
        const pthread = _ems_.PThread;
        const getNewWorker = pthread.getNewWorker;
        const refill = () => {
            while (pthread.unusedWorkers.length < reserve) {
                const worker = pthread.allocateUnusedWorker();
                // getNewWorker pops from the end, so move the worker that is not loaded yet to the front
                pthread.unusedWorkers.unshift(pthread.unusedWorkers.pop()!);
                pthread.loadWasmModuleToWorker(worker);
            }
        };
        pthread.getNewWorker = () => {
            const worker = getNewWorker();
            refill();
            return worker;
        };
        refill();
    }
    _ems_.dotnetUpdateInternals(internals, _ems_.dotnetUpdateInternalsSubscriber);
}
