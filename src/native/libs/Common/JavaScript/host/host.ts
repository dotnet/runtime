// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { AssetEntryInternal, CharPtrPtr, VoidPtr } from "../types";
import { _ems_ } from "../ems-ambient";
import { browserVirtualAppBase, sizeOfPtr } from "../per-module";
import { getBundledAssemblyPaths } from "./assets";
import { writePointer } from "./pointers";
import Wasm64 from "consts:wasm64";

import WasmEnableThreads from "consts:wasmEnableThreads";

const HOST_PROPERTY_RUNTIME_CONTRACT = "HOST_RUNTIME_CONTRACT";
const HOST_PROPERTY_TRUSTED_PLATFORM_ASSEMBLIES = "TRUSTED_PLATFORM_ASSEMBLIES";
const HOST_PROPERTY_ENTRY_ASSEMBLY_NAME = "ENTRY_ASSEMBLY_NAME";
const HOST_PROPERTY_NATIVE_DLL_SEARCH_DIRECTORIES = "NATIVE_DLL_SEARCH_DIRECTORIES";
const HOST_PROPERTY_APP_PATHS = "APP_PATHS";
const APP_CONTEXT_BASE_DIRECTORY = "APP_CONTEXT_BASE_DIRECTORY";
const RUNTIME_IDENTIFIER = "RUNTIME_IDENTIFIER";

// Keep in sync with browserhost.cpp and JSInteropRequest in interop_mailbox.c.
const BROWSER_HOST_OP_INITIALIZE = 64;
const BROWSER_HOST_OP_EXECUTE_ASSEMBLY = 65;
const REQUEST_DONE_OFFSET = 16;
const REQUEST_RESULT_OFFSET = 28;

// With threads, the UI thread never runs managed code: the host operation runs on the main managed
// thread and the UI waits for it without blocking its event loop.
async function runOnMainManagedThread(op: number, arg0: number, pointer0: VoidPtr, pointer1: VoidPtr): Promise<number> {
    _ems_.dotnetRuntimeExports.startInteropMailbox();
    _ems_._BrowserHost_StartMainThread();
    const pair = _ems_._malloc(2 * sizeOfPtr) as any as number;
    _ems_.dotnetApi.setHeapU32(pair as any, pointer0);
    _ems_.dotnetApi.setHeapU32((pair + sizeOfPtr) as any, pointer1);
    const request = _ems_._SystemInteropJS_PostToMainThread(op, arg0, pair) as any as number;
    const doneIndex = (request + REQUEST_DONE_OFFSET) >>> 2;
    const heap = () => new Int32Array(_ems_.wasmMemory.buffer);
    while (Atomics.load(heap(), doneIndex) === 0) {
        if (typeof Atomics.waitAsync === "function") {
            const wait = Atomics.waitAsync(heap(), doneIndex, 0);
            if (wait.async) {
                await wait.value;
            }
        } else {
            await new Promise((resolve) => globalThis.setTimeout(resolve, 1));
        }
    }
    const result = heap()[(request + REQUEST_RESULT_OFFSET) >>> 2];
    _ems_._free(request as any);
    _ems_._free(pair as any);
    return result;
}

export function initializeCoreCLR(): number | Promise<number> {
    const loaderConfig = _ems_.dotnetApi.getConfig();
    const hostContractPtr = _ems_._BrowserHost_CreateHostContract();
    const runtimeConfigProperties = new Map<string, string>();
    if (loaderConfig.runtimeConfig?.runtimeOptions?.configProperties) {
        for (const [key, value] of Object.entries(loaderConfig.runtimeConfig?.runtimeOptions?.configProperties)) {
            runtimeConfigProperties.set(key, "" + value);
        }
    }

    const assemblyPaths = loaderConfig.resources!.assembly.map(asset => asset.virtualPath.replace(/\.wasm$/, ".dll"));
    const coreAssemblyPaths = loaderConfig.resources!.coreAssembly
        .filter(asset => !(asset as AssetEntryInternal).isCompositeImage && !(asset as AssetEntryInternal).isBundle)
        .map(asset => asset.virtualPath.replace(/\.wasm$/, ".dll"));
    const tpa = [...coreAssemblyPaths, ...getBundledAssemblyPaths(), ...assemblyPaths].join(":");
    runtimeConfigProperties.set(HOST_PROPERTY_TRUSTED_PLATFORM_ASSEMBLIES, tpa);
    runtimeConfigProperties.set(HOST_PROPERTY_NATIVE_DLL_SEARCH_DIRECTORIES, loaderConfig.virtualWorkingDirectory!);
    runtimeConfigProperties.set(HOST_PROPERTY_APP_PATHS, loaderConfig.virtualWorkingDirectory!);
    runtimeConfigProperties.set(HOST_PROPERTY_ENTRY_ASSEMBLY_NAME, loaderConfig.mainAssemblyName!);
    runtimeConfigProperties.set(APP_CONTEXT_BASE_DIRECTORY, browserVirtualAppBase);
    runtimeConfigProperties.set(RUNTIME_IDENTIFIER, Wasm64 ? "browser-wasm64" : "browser-wasm");
    runtimeConfigProperties.set(HOST_PROPERTY_RUNTIME_CONTRACT, `0x${(hostContractPtr as unknown as number).toString(16)}`);

    const buffers: VoidPtr[] = [];
    const appctx_keys = _ems_._malloc(sizeOfPtr * runtimeConfigProperties.size) as any as CharPtrPtr;
    const appctx_values = _ems_._malloc(sizeOfPtr * runtimeConfigProperties.size) as any as CharPtrPtr;
    buffers.push(appctx_keys as any);
    buffers.push(appctx_values as any);

    let propertyCount = 0;
    for (const [key, value] of runtimeConfigProperties.entries()) {
        const keyPtr = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(key);
        const valuePtr = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(value);
        if (Wasm64) {
            writePointer((appctx_keys as any) + (propertyCount * sizeOfPtr), keyPtr as any);
            writePointer((appctx_values as any) + (propertyCount * sizeOfPtr), valuePtr as any);
        } else {
            _ems_.dotnetApi.setHeapU32((appctx_keys as any) + (propertyCount * sizeOfPtr), keyPtr);
            _ems_.dotnetApi.setHeapU32((appctx_values as any) + (propertyCount * sizeOfPtr), valuePtr);
        }
        propertyCount++;
        buffers.push(keyPtr as any);
        buffers.push(valuePtr as any);
    }

    if (WasmEnableThreads) {
        return runOnMainManagedThread(BROWSER_HOST_OP_INITIALIZE, propertyCount, appctx_keys as any, appctx_values as any).then((res) => {
            for (const buf of buffers) {
                _ems_._free(buf as any);
            }
            return res;
        });
    }

    const res = _ems_._BrowserHost_InitializeDotnet(propertyCount, appctx_keys, appctx_values);
    for (const buf of buffers) {
        _ems_._free(buf as any);
    }
    return res;
}

export async function runMain(mainAssemblyName?: string, args?: string[]): Promise<number> {
    try {
        const config = _ems_.dotnetApi.getConfig();
        if (!mainAssemblyName) {
            mainAssemblyName = config.mainAssemblyName!;
        }
        if (!mainAssemblyName.endsWith(".dll")) {
            mainAssemblyName += ".dll";
        }
        const mainAssemblyNamePtr = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(mainAssemblyName) as any;

        args ??= [];

        if (WasmEnableThreads) {
            // The argument buffers must outlive this UI stack frame while Main runs on another thread.
            const argsvPtr = _ems_._malloc((args.length + 1) * sizeOfPtr) as any as number;
            const ptrs: VoidPtr[] = [];
            for (let i = 0; i < args.length; i++) {
                const ptr = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(args[i]) as any;
                ptrs.push(ptr);
                _ems_.dotnetApi.setHeapU32((argsvPtr + i * sizeOfPtr) as any, ptr);
            }
            _ems_.EXITSTATUS = await runOnMainManagedThread(BROWSER_HOST_OP_EXECUTE_ASSEMBLY, args.length, mainAssemblyNamePtr, argsvPtr as any);
            for (const ptr of ptrs) {
                _ems_._free(ptr as any);
            }
            _ems_._free(argsvPtr as any);
            _ems_._free(mainAssemblyNamePtr);
            if (_ems_.EXITSTATUS == -1) {
                const reason = new Error("Failed to execute assembly");
                _ems_.dotnetApi.exit(-1, reason);
                throw reason;
            }
            return _ems_.dotnetLoaderExports.getRunMainPromise();
        }

        const sp = _ems_.stackSave();
        const argsvPtr: number = _ems_.stackAlloc((args.length + 1) * sizeOfPtr) as any;
        const ptrs: VoidPtr[] = [];
        try {

            for (let i = 0; i < args.length; i++) {
                const ptr = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(args[i]) as any;
                ptrs.push(ptr);
                if (Wasm64) {
                    writePointer(argsvPtr + i * sizeOfPtr, ptr);
                } else {
                    _ems_.HEAPU32[(argsvPtr >>> 2) + i] = ptr;
                }
            }
            _ems_.EXITSTATUS = _ems_._BrowserHost_ExecuteAssembly(mainAssemblyNamePtr, args.length, argsvPtr);
            for (const ptr of ptrs) {
                _ems_._free(ptr);
            }

            if (_ems_.EXITSTATUS == -1) {
                const reason = new Error("Failed to execute assembly");
                _ems_.dotnetApi.exit(-1, reason);
                throw reason;
            }

            return _ems_.dotnetLoaderExports.getRunMainPromise();
        } finally {
            _ems_.stackRestore(sp);
        }
    } catch (error: any) {
        // do not propagate ExitStatus exception
        if (!error || typeof error.status !== "number") {
            _ems_.dotnetApi.exit(1, error);
            throw error;
        }
        return error.status;
    }
}

export async function runMainAndExit(mainAssemblyName?: string, args?: string[]): Promise<number> {
    const exitCode = await runMain(mainAssemblyName, args);
    try {
        _ems_.dotnetApi.exit(exitCode, null);
    } catch (error: any) {
        // do not propagate ExitStatus exception
        if (!error || typeof error.status !== "number") {
            _ems_.dotnetApi.exit(1, error);
            throw error;
        }
        return error.status;
    }
    return exitCode;
}

