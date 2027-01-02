// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { AssetEntryInternal, CharPtr, CharPtrPtr, VoidPtr } from "../types";
import type { MainInteropPortMessage } from "../main-interop-channel";
import { _ems_ } from "../ems-ambient";
import { browserVirtualAppBase, sizeOfPtr } from "../per-module";
import { getBundledAssemblyPaths } from "./assets";
import { writePointer } from "./pointers";
import Wasm64 from "consts:wasm64";
import WasmEnableThreads from "consts:wasmEnableThreads";
import { delay, observeRejection } from "../loader/promise-completion-source";

const HOST_PROPERTY_RUNTIME_CONTRACT = "HOST_RUNTIME_CONTRACT";
const HOST_PROPERTY_TRUSTED_PLATFORM_ASSEMBLIES = "TRUSTED_PLATFORM_ASSEMBLIES";
const HOST_PROPERTY_ENTRY_ASSEMBLY_NAME = "ENTRY_ASSEMBLY_NAME";
const HOST_PROPERTY_NATIVE_DLL_SEARCH_DIRECTORIES = "NATIVE_DLL_SEARCH_DIRECTORIES";
const HOST_PROPERTY_APP_PATHS = "APP_PATHS";
const APP_CONTEXT_BASE_DIRECTORY = "APP_CONTEXT_BASE_DIRECTORY";
const RUNTIME_IDENTIFIER = "RUNTIME_IDENTIFIER";

let resolveMainRequest: ((status: number) => void) | undefined;
let mainStarted = false;

export function BrowserHost_NotifyMainRequest(status: number): void {
    const resolve = resolveMainRequest;
    if (!resolve) {
        throw new Error("No pending managed Main request.");
    }
    resolveMainRequest = undefined;
    resolve(status);
}

function postMainRequest(operation: string, post: () => number): Promise<number> {
    if (resolveMainRequest) {
        throw new Error("A managed Main request is already pending.");
    }
    return new Promise<number>((resolve, reject) => {
        resolveMainRequest = resolve;
        try {
            const status = post();
            if (status !== 0) {
                throw new Error(`${operation} failed with pthread error ${status}.`);
            }
        } catch (error) {
            resolveMainRequest = undefined;
            reject(error);
        }
    });
}

export async function initializeCoreCLR(): Promise<number> {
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
    runtimeConfigProperties.set(RUNTIME_IDENTIFIER, WasmEnableThreads ? "browser-threads-wasm" : Wasm64 ? "browser-wasm64" : "browser-wasm");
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

    try {
        if (WasmEnableThreads) {
            const status = await postMainRequest("Starting managed Main", () => _ems_._BrowserHost_StartMainThread(propertyCount, appctx_keys, appctx_values));
            if (status !== 0) {
                await joinMainThread();
            }
            return status;
        }
        return _ems_._BrowserHost_InitializeDotnet(propertyCount, appctx_keys, appctx_values);
    } finally {
        for (const buf of buffers) {
            _ems_._free(buf);
        }
    }
}

export async function startMainInterop(mailbox: number, loaderUrl: string, runtimeUrl: string, port: MessagePort): Promise<void> {
    if (!WasmEnableThreads) throw new Error("The runtime has no managed Main Worker.");
    const loader = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(loaderUrl);
    const runtime = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(runtimeUrl);
    try {
        const status = await postMainRequest("Starting managed Main interop", () => _ems_._BrowserHost_StartMainInterop(mailbox, loader, runtime));
        if (status !== 0) throw new Error("Could not initialize JavaScript interop on managed Main.");
        const worker = _ems_.PThread.pthreads[_ems_._BrowserHost_GetMainThread() >>> 0];
        if (!worker) throw new Error("Could not find the managed Main Worker.");
        worker.postMessage({ dotnetMainInteropPort: port } satisfies MainInteropPortMessage, [port]);
    } finally {
        _ems_._free(loader as unknown as VoidPtr);
        _ems_._free(runtime as unknown as VoidPtr);
    }
}

function claimMainThread(): void {
    if (mainStarted) {
        throw new Error("Managed Main can only be run once.");
    }
    mainStarted = true;
}

async function runMainOnPthread(mainAssemblyName?: string, args: string[] = []): Promise<number> {
    mainAssemblyName ||= _ems_.dotnetApi.getConfig().mainAssemblyName!;
    if (!mainAssemblyName.endsWith(".dll")) {
        mainAssemblyName += ".dll";
    }
    const result = observeRejection(_ems_.dotnetLoaderExports.getRunMainPromise());
    const buffers: (CharPtr | VoidPtr)[] = [];
    try {
        const path = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(mainAssemblyName);
        buffers.push(path);
        const argv = _ems_._malloc((args.length + 1) * sizeOfPtr);
        if (!argv) {
            throw new Error("Failed to allocate managed Main arguments.");
        }
        buffers.push(argv);
        for (let i = 0; i < args.length; i++) {
            const arg = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(args[i]);
            buffers.push(arg);
            _ems_.HEAPU32[(Number(argv) >>> 2) + i] = Number(arg);
        }
        _ems_.HEAPU32[(Number(argv) >>> 2) + args.length] = 0;
        const status = await postMainRequest("Invoking managed Main", () => _ems_._BrowserHost_PostMainAssembly(path, args.length, argv));
        if (status !== 0) {
            throw new Error("Failed to execute assembly on managed Main.");
        }
    } finally {
        for (const buffer of buffers) {
            _ems_._free(buffer as unknown as VoidPtr);
        }
    }
    return result;
}

async function stopMainThread(): Promise<void> {
    if (!_ems_._BrowserHost_StopMainThread()) {
        throw new Error("Failed to request managed Main shutdown.");
    }
    await joinMainThread();
}

async function joinMainThread(): Promise<void> {
    let status: number;
    while ((status = _ems_._BrowserHost_TryJoinMainThread()) === 1) {
        await delay(1);
    }
    if (status !== 0) {
        throw new Error(`Failed to join managed Main: pthread error ${-status}.`);
    }
}

export async function runMain(mainAssemblyName?: string, args?: string[]): Promise<number> {
    if (WasmEnableThreads) {
        claimMainThread();
        return runMainOnPthread(mainAssemblyName, args);
    }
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
    let exitCode: number;
    if (WasmEnableThreads) {
        claimMainThread();
        try {
            exitCode = await runMainOnPthread(mainAssemblyName, args);
        } catch (error) {
            try {
                await stopMainThread();
            } catch (shutdownError) {
                error = new AggregateError([error, shutdownError], "Managed Main and its shutdown failed.");
            }
            _ems_.dotnetApi.exit(1, error);
            throw error;
        }
        try {
            await stopMainThread();
        } catch (error) {
            _ems_.dotnetApi.exit(1, error);
            throw error;
        }
    } else {
        exitCode = await runMain(mainAssemblyName, args);
    }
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

