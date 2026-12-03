// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { AssetEntryInternal, CharPtrPtr, LoaderConfigInternal, VoidPtr } from "../types";
import { _ems_ } from "../ems-ambient";
import { browserVirtualAppBase, sizeOfPtr } from "../per-module";

const HOST_PROPERTY_RUNTIME_CONTRACT = "HOST_RUNTIME_CONTRACT";
const HOST_PROPERTY_TRUSTED_PLATFORM_ASSEMBLIES = "TRUSTED_PLATFORM_ASSEMBLIES";
const HOST_PROPERTY_ENTRY_ASSEMBLY_NAME = "ENTRY_ASSEMBLY_NAME";
const HOST_PROPERTY_NATIVE_DLL_SEARCH_DIRECTORIES = "NATIVE_DLL_SEARCH_DIRECTORIES";
const HOST_PROPERTY_APP_PATHS = "APP_PATHS";
const APP_CONTEXT_BASE_DIRECTORY = "APP_CONTEXT_BASE_DIRECTORY";
const RUNTIME_IDENTIFIER = "RUNTIME_IDENTIFIER";

function holdEventLoopUntilSettled<T>(promise: Promise<T>): Promise<T> {
    const timer = globalThis.setInterval(() => { }, 1000);
    return promise.finally(() => globalThis.clearInterval(timer));
}

function isThreaded(): boolean {
    return typeof SharedArrayBuffer !== "undefined" && _ems_.wasmMemory.buffer instanceof SharedArrayBuffer;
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
        .filter(asset => !(asset as AssetEntryInternal).isCompositeImage)
        .map(asset => asset.virtualPath.replace(/\.wasm$/, ".dll"));
    const tpa = [...coreAssemblyPaths, ...assemblyPaths].join(":");
    runtimeConfigProperties.set(HOST_PROPERTY_TRUSTED_PLATFORM_ASSEMBLIES, tpa);
    runtimeConfigProperties.set(HOST_PROPERTY_NATIVE_DLL_SEARCH_DIRECTORIES, loaderConfig.virtualWorkingDirectory!);
    runtimeConfigProperties.set(HOST_PROPERTY_APP_PATHS, loaderConfig.virtualWorkingDirectory!);
    runtimeConfigProperties.set(HOST_PROPERTY_ENTRY_ASSEMBLY_NAME, loaderConfig.mainAssemblyName!);
    runtimeConfigProperties.set(APP_CONTEXT_BASE_DIRECTORY, browserVirtualAppBase);
    runtimeConfigProperties.set(RUNTIME_IDENTIFIER, "browser-wasm");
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
        _ems_.dotnetApi.setHeapU32((appctx_keys as any) + (propertyCount * sizeOfPtr), keyPtr);
        _ems_.dotnetApi.setHeapU32((appctx_values as any) + (propertyCount * sizeOfPtr), valuePtr);
        propertyCount++;
        buffers.push(keyPtr as any);
        buffers.push(valuePtr as any);
    }

    const freeBuffers = () => {
        for (const buf of buffers) {
            _ems_._free(buf as any);
        }
    };
    if (isThreaded()) {
        return holdEventLoopUntilSettled(initializeCoreCLROnDeputy(propertyCount, appctx_keys, appctx_values).finally(freeBuffers));
    }

    const res = _ems_._BrowserHost_InitializeDotnet(propertyCount, appctx_keys, appctx_values);
    freeBuffers();
    return res;
}

async function initializeCoreCLROnDeputy(propertyCount: number, appctx_keys: CharPtrPtr, appctx_values: CharPtrPtr): Promise<number> {
    const config = _ems_.dotnetApi.getConfig() as LoaderConfigInternal;
    config.pthreadPoolInitialSize ??= 7;
    config.pthreadPoolUnusedSize ??= 1;
    config.jsThreadBlockingMode ??= "PreventSynchronousJSExport";

    for (let i = 0; i < config.pthreadPoolInitialSize; i++) {
        _ems_.PThread.allocateUnusedWorker();
    }
    await Promise.all(_ems_.PThread.unusedWorkers.map(worker => _ems_.PThread.loadWasmModuleToWorker(worker)));
    (_ems_.Module as any).dotnetPThreadPoolUnusedSize = config.pthreadPoolUnusedSize;

    const argSize = 32;
    let interopArgs = 0;
    if ([...config.resources!.coreAssembly, ...config.resources!.assembly].some(asset => /System\.Runtime\.InteropServices\.JavaScript\.(dll|wasm)$/.test(asset.virtualPath))) {
        const blockingModes = { PreventSynchronousJSExport: 0, ThrowWhenBlockingWait: 1, WarnWhenBlockingWait: 2, DangerousAllowBlockingWait: 100 };
        const blockingMode = blockingModes[config.jsThreadBlockingMode];
        if (blockingMode === undefined) {
            throw new Error(`Invalid jsThreadBlockingMode '${config.jsThreadBlockingMode}'`);
        }
        interopArgs = _ems_._malloc(4 * argSize) as any;
        _ems_.dotnetBrowserUtilsExports.zeroRegion(interopArgs as any, 4 * argSize);
        _ems_.dotnetApi.setHeapI32((interopArgs + 2 * argSize) as any, _ems_._pthread_self());
        _ems_.dotnetApi.setHeapI32((interopArgs + 3 * argSize) as any, blockingMode);
    }

    const completed = new Promise<number>(resolve => {
        _ems_.BROWSER_HOST.initializeDotnetCompleted = (result, deputyThread, ioThread) => {
            (_ems_.Module as any).dotnetDeputyThread = deputyThread;
            (_ems_.Module as any).dotnetIoThread = ioThread;
            if (result === 0 && interopArgs) {
                (_ems_.Module as any).dotnetProxyContextHandle = _ems_.dotnetApi.getHeapI32((interopArgs + argSize + 4) as any);
            }
            resolve(result);
        };
    });
    const started = _ems_._BrowserHost_StartInitializeDotnet(propertyCount, appctx_keys, appctx_values, interopArgs);
    const result = started === 0 ? await completed : started;
    _ems_._free(interopArgs as any);
    return result;
}

let isMainRunning = false;

export async function runMain(mainAssemblyName?: string, args?: string[]): Promise<number> {
    if (isMainRunning && isThreaded()) {
        throw new Error("runMain was called while a previous call is still running");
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

        const threaded = isThreaded();
        const sp = _ems_.stackSave();
        const argsvPtr: number = _ems_.stackAlloc((args.length + 1) * sizeOfPtr) as any;
        const ptrs: VoidPtr[] = [];
        try {

            for (let i = 0; i < args.length; i++) {
                const ptr = _ems_.dotnetBrowserUtilsExports.stringToUTF8Ptr(args[i]) as any;
                ptrs.push(ptr);
                _ems_.HEAPU32[(argsvPtr >>> 2) + i] = ptr;
            }
            const runMainPromise = _ems_.dotnetLoaderExports.getRunMainPromise();
            isMainRunning = true;
            const mainStopped = () => { isMainRunning = false; };
            runMainPromise.then(mainStopped, mainStopped);
            _ems_.EXITSTATUS = threaded
                ? _ems_._BrowserHost_PostExecuteAssembly((_ems_.Module as any).dotnetDeputyThread, mainAssemblyNamePtr, args.length, argsvPtr)
                : _ems_._BrowserHost_ExecuteAssembly(mainAssemblyNamePtr, args.length, argsvPtr);
            for (const ptr of ptrs) {
                _ems_._free(ptr);
            }

            if (_ems_.EXITSTATUS == -1) {
                const reason = new Error("Failed to execute assembly");
                _ems_.dotnetApi.exit(-1, reason);
                throw reason;
            }

            return threaded ? holdEventLoopUntilSettled(runMainPromise) : runMainPromise;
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

