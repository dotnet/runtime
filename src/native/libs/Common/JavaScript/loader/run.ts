// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { JsModuleExports, EmscriptenModuleInternal, JsAsset, PromiseCompletionSource } from "./types";

import { dotnetApi, dotnetAssert, dotnetInternals, dotnetBrowserHostExports, dotnetNativeBrowserExports, Module } from "./cross-module";
import { exit, isExited, runtimeState } from "./exit";
import { createPromiseCompletionSource, observeRejection } from "./promise-completion-source";
import { getIcuResourceName, initTimeZone } from "./icu";
import { loaderConfig, validateLoaderConfig } from "./config";
import { startupDownloadsReceived, trackStartupDownload, sealStartupDownloads, fetchAppSettings, fetchStartupAssembly, fetchIcu, fetchNativeSymbols, fetchPdb, fetchSatelliteAssemblies, fetchVfs, fetchMainWasm, loadDotnetModule, loadJSModule, nativeModulePromiseController, verifyAllAssetsDownloaded, callLibraryInitializerOnRuntimeReady, callLibraryInitializerOnRuntimeConfigLoaded, prefetchAllResources, prefetchJSModuleLinks, resolveAllDownloadsQueued } from "./assets";
import { initPolyfillsLoader } from "./polyfills";
import { validateEngineFeatures } from "./bootstrap";
import { loaderCallbacks } from "./callbacks";
import { getAppSettingsAssets } from "../appsettings";

const runMainPromiseController = createPromiseCompletionSource<number>();

// Version 3 publishes only the Emscripten module; the debugger host adapter drives the
// CoreClrWasmDebuggerTransport* native exports and owns buffer marshaling.
type CoreClrDebuggerTransport = {
    version: 3;
    module: typeof Module;
};

type CoreClrDebugGlobal = typeof globalThis & {
    __coreclrWasmDebugMemory?: WebAssembly.Memory;
    __coreclrWasmRuntimeApi?: typeof dotnetApi;
    __coreclrWasmRuntimeInitializing?: boolean;
    __coreclrWasmDebuggerTransport?: CoreClrDebuggerTransport;
};

type DownloadMode = "none" | "cacheOnly" | "intoMemory";
let downloadMode: DownloadMode = "none";
let downloadDeferred: PromiseCompletionSource<void> | undefined;
let downloadedIntoMemory = false;
let configInitialized = false;
let modulesAfterConfigLoadedCache: [JsAsset, Promise<any>][] = [];

// many things happen in parallel here, but order matters for performance!
// ideally we want to utilize network and CPU at the same time
export async function createRuntime(downloadOnly: boolean, httpCacheOnly: boolean = false): Promise<any> {
    if (!loaderConfig.resources || !loaderConfig.resources.coreAssembly) throw new Error("Invalid config, resources is not set");
    try {
        runtimeState.creatingRuntime = true;

        // Re-entrancy guard: await any in-flight download, skip if already at requested level
        if (downloadOnly) {
            if (downloadDeferred) {
                await downloadDeferred.promise;
            }
            if (downloadMode === "intoMemory" || (httpCacheOnly && downloadMode === "cacheOnly")) {
                return;
            }
            downloadDeferred = createPromiseCompletionSource<void>();
        }

        // Fast path: download() already loaded everything into memory, create() just needs to init
        if (downloadedIntoMemory && !downloadOnly) {
            Module.runtimeKeepalivePush();
            await initializeCoreCLR();
            pauseForCoreClrDebugger();

            await loaderCallbacks.dotnetReady?.();

            const resources = loaderConfig.resources;
            // modulesAfterRuntimeReady were only prefetched during download(), now load and call onRuntimeReady.
            const modulesAfterRuntimeReadyPromises: [JsAsset, Promise<any>][] = normalizeCollection(resources.modulesAfterRuntimeReady).map((a) => [a, loadJSModule(a)]);
            // modulesAfterConfigLoaded were loaded during download() — call onRuntimeReady for them too.
            await Promise.all([...modulesAfterConfigLoadedCache, ...modulesAfterRuntimeReadyPromises].map(callLibraryInitializerOnRuntimeReady));
            return;
        }

        const resources = loaderConfig.resources;

        // Run config initialization once: callbacks, modulesAfterConfigLoaded, polyfills.
        // This must happen before any asset fetches so that URL overrides take effect.
        let modulesAfterConfigLoadedPromises: [JsAsset, Promise<any>][] = [];
        if (!configInitialized) {
            await validateEngineFeatures();

            for (const callback of [...loaderCallbacks.configLoaded]) {
                await callback(loaderConfig);
            }
            validateLoaderConfig();

            modulesAfterConfigLoadedPromises = normalizeCollection(resources.modulesAfterConfigLoaded).map((a) => [a, callLibraryInitializerOnRuntimeConfigLoaded(a)]);
            await Promise.all(modulesAfterConfigLoadedPromises.map(([, p]) => p));

            // Wire user-provided out/err overrides to Emscripten's print/printErr.
            // This must happen before the native module loads so Emscripten picks them up.
            if (!Module.out) {
                // eslint-disable-next-line no-console
                Module.out = console.log.bind(console);
            }
            if (!Module.err) {
                // eslint-disable-next-line no-console
                Module.err = console.error.bind(console);
            }
            if (!Module.print) {
                Module.print = Module.out;
            }
            if (!Module.printErr) {
                Module.printErr = Module.err;
            }

            // after config-loaded callbacks that could install polyfills, our polyfills can be initialized
            await initPolyfillsLoader();

            configInitialized = true;
            modulesAfterConfigLoadedCache = modulesAfterConfigLoadedPromises;
        }

        const appsettings = getAppSettingsAssets(loaderConfig);

        // HTTP cache only path: just fetch all resources into browser cache and discard
        if (downloadOnly && httpCacheOnly) {
            await prefetchAllResources(appsettings);
            downloadMode = "cacheOnly";
            downloadDeferred?.resolve(undefined as unknown as void);
            return;
        }

        if (resources.jsModuleDiagnostics && resources.jsModuleDiagnostics.length > 0) {
            const diagnosticsModule = await loadDotnetModule(resources.jsModuleDiagnostics[0]);
            diagnosticsModule.dotnetInitializeModule<void>(dotnetInternals);
            if (resources.wasmSymbols && resources.wasmSymbols.length > 0) {
                await fetchNativeSymbols(resources.wasmSymbols[0]);
            }
        }
        const nativeModulePromise: Promise<JsModuleExports> = trackStartupDownload(loadDotnetModule(resources.jsModuleNative[0]));
        const runtimeModulePromise: Promise<JsModuleExports> = trackStartupDownload(loadDotnetModule(resources.jsModuleRuntime[0]));
        trackStartupDownload(fetchMainWasm(resources.wasmNative[0]));

        const coreAssembliesPromise = forEachResource(resources.coreAssembly, fetchStartupAssembly);

        const icuResourceName = getIcuResourceName();
        const icuDataPromise = forEachResource(resources.icu, fetchIcu, asset => asset.name === icuResourceName);

        const assembliesPromise = forEachResource(resources.assembly, fetchStartupAssembly);
        const satelliteResourcesPromise = loaderConfig.loadAllSatelliteResources && resources.satelliteResources
            ? fetchSatelliteAssemblies(Object.keys(resources.satelliteResources))
            : Promise.resolve();

        const vfsPromise = forEachResource(resources.vfs, fetchVfs);
        const appsettingsPromise = forEachResource(appsettings, fetchAppSettings);
        sealStartupDownloads();

        // WASM-TODO: also check that the debugger is linked in and check feature flags
        const isDebuggingSupported = loaderConfig.debugLevel != 0;
        const corePDBsPromise = forEachResource(resources.corePdb, fetchPdb, () => isDebuggingSupported);
        const pdbsPromise = forEachResource(resources.pdb, fetchPdb, () => isDebuggingSupported);

        // Signal that all first-attempt asset fetches queued above via forEachResource/fetch* have been queued.
        // Retry logic waits on this before attempting second downloads for those asset fetches.
        resolveAllDownloadsQueued();

        // Intl is relatively expensive, so detect the time zone only after the downloads are queued.
        // It has to run before the native module is initialized, because the host then copies the environment variables.
        initTimeZone();

        // In download-only mode, just add prefetch hints for runtime-ready modules so create() loads them from cache.
        // In create mode, load them now so onRuntimeReady can be called later.
        let modulesAfterRuntimeReadyPromises: [JsAsset, Promise<any>][] = [];
        if (downloadOnly) {
            prefetchJSModuleLinks(normalizeCollection(resources.modulesAfterRuntimeReady));
        } else {
            // Awaited only after the runtime is ready.
            modulesAfterRuntimeReadyPromises = normalizeCollection(resources.modulesAfterRuntimeReady).map((a) => [a, observeRejection(loadJSModule(a))]);
        }

        const coreAssetsReady = Promise.all([coreAssembliesPromise, vfsPromise, appsettingsPromise, icuDataPromise]);
        const nativeAndCoreReady = prepareNativeAndCore(nativeModulePromise, runtimeModulePromise, coreAssetsReady, downloadOnly);

        // Await every startup promise together so a failure in one doesn't leave the others unobserved.
        const [{ runtimeModuleReady }] = await Promise.all([nativeAndCoreReady, coreAssetsReady, startupDownloadsReceived, assembliesPromise, satelliteResourcesPromise, pdbsPromise, corePDBsPromise]);
        await runtimeModuleReady;

        verifyAllAssetsDownloaded();

        if (downloadOnly) {
            downloadMode = "intoMemory";
            downloadedIntoMemory = true;
            downloadDeferred?.resolve(undefined as unknown as void);
            return;
        }

        pauseForCoreClrDebugger();

        await loaderCallbacks.dotnetReady?.();

        await Promise.all([...modulesAfterConfigLoadedPromises, ...modulesAfterRuntimeReadyPromises].map(callLibraryInitializerOnRuntimeReady));

    } catch (err) {
        downloadDeferred?.reject(err);
        exit(1, err);
    } finally {
        runtimeState.creatingRuntime = false;
    }
}
export function abortStartup(reason: any): void {
    if (runtimeState.creatingRuntime) {
        nativeModulePromiseController.reject(reason);
    }
}

async function prepareNativeAndCore(
    nativeModulePromise: Promise<JsModuleExports>,
    runtimeModulePromise: Promise<JsModuleExports>,
    coreAssetsReady: Promise<unknown>,
    downloadOnly: boolean
): Promise<{ runtimeModuleReady: Promise<void> }> {
    // createRuntime may already have exited because a sibling download failed; don't keep starting up.
    const nativeModule = await nativeModulePromise;
    throwIfExited();
    const modulePromise = nativeModule.dotnetInitializeModule<EmscriptenModuleInternal>(dotnetInternals);
    nativeModulePromiseController.propagateFrom(modulePromise);

    const runtimeModule = await runtimeModulePromise;
    throwIfExited();
    const runtimeModuleReady = runtimeModule.dotnetInitializeModule<void>(dotnetInternals);

    await nativeModulePromiseController.promise;
    runtimeState.nativeReady = true;
    await coreAssetsReady;
    throwIfExited();

    if (!downloadOnly) {
        Module.runtimeKeepalivePush();
        await initializeCoreCLR();
    }
    return { runtimeModuleReady };
}

function throwIfExited(): void {
    if (isExited()) {
        throw runtimeState.exitReason;
    }
}

function initializeCoreClrDebuggerTransport(): void {
    if (!("_CoreClrWasmDebuggerTransportPump" in Module)) {
        return;
    }

    const coreClrDebugGlobal = globalThis as CoreClrDebugGlobal;
    coreClrDebugGlobal.__coreclrWasmDebugMemory = dotnetNativeBrowserExports.getWasmMemory();
    coreClrDebugGlobal.__coreclrWasmDebuggerTransport = Object.freeze({ version: 3, module: Module });
}

function pauseForCoreClrDebugger(): void {
    const coreClrDebugGlobal = globalThis as CoreClrDebugGlobal;
    if (coreClrDebugGlobal.__coreclrWasmDebuggerTransport?.module !== Module) {
        return;
    }

    coreClrDebugGlobal.__coreclrWasmRuntimeApi = dotnetApi;
    coreClrDebugGlobal.__coreclrWasmRuntimeInitializing = true;
    // eslint-disable-next-line no-debugger
    debugger;
    coreClrDebugGlobal.__coreclrWasmRuntimeInitializing = false;
}

async function initializeCoreCLR(): Promise<void> {
    dotnetAssert.check(!runtimeState.dotnetReady, "CoreCLR should be initialized just once");
    initializeCoreClrDebuggerTransport();
    const res = dotnetBrowserHostExports.initializeCoreCLR();
    if (res != 0) {
        const reason = new Error("Failed to initialize CoreCLR");
        runMainPromiseController.reject(reason);
        exit(res, reason);
    }
    runtimeState.dotnetReady = true;
}

export function resolveRunMainPromise(exitCode: number): void {
    runMainPromiseController.resolve(exitCode);
}

export function rejectRunMainPromise(reason: any): void {
    runMainPromiseController.reject(reason);
}

export function getRunMainPromise(): Promise<number> {
    return runMainPromiseController.promise;
}

function forEachResource<T, R>(collection: T[] | undefined, callback: (item: T) => Promise<R>, filter?: (item: T) => boolean): Promise<R[]> {
    if (!collection) {
        return Promise.resolve([]);
    }
    const filteredCollection = filter ? collection.filter(filter) : collection;
    return Promise.all(filteredCollection.map(callback));
}

function normalizeCollection<T>(collection: T[] | undefined): T[] {
    if (!collection) {
        return [];
    }
    return collection;
}
