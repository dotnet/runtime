// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { JsModuleExports, JsAsset, AssemblyAsset, WasmAsset, IcuAsset, EmscriptenModuleInternal, WebAssemblyBootResourceType, AssetEntryInternal, PromiseCompletionSource, LoadBootResourceCallback, InstantiateWasmSuccessCallback, SymbolsAsset, AssetBehaviors } from "./types";

import { dotnetAssert, dotnetLogger, dotnetInternals, dotnetBrowserHostExports, dotnetUpdateInternals, dotnetDiagnosticsExports, dotnetNativeBrowserExports, dotnetApi } from "./cross-module";
import { ENVIRONMENT_IS_SHELL, ENVIRONMENT_IS_NODE, ENVIRONMENT_IS_WEB, browserVirtualAppBase } from "./per-module";
import { createPromiseCompletionSource, delay, observeRejection } from "./promise-completion-source";
import { locateFile, makeURLAbsoluteWithApplicationBase } from "./bootstrap";
import { fetchLike, responseLike } from "./polyfills";
import { loaderConfig } from "./config";
import { loaderCallbacks } from "./callbacks";
import type { AppSettings } from "./types";
import { storeAppSettingsBytes } from "../appsettings";

let throttlingPCS: PromiseCompletionSource<void> | undefined;
let currentParallelDownloads = 0;
let downloadedAssetsCount = 0;
let totalAssetsToDownload = 0;
let loadBootResourceCallback: LoadBootResourceCallback | undefined = undefined;
const loadedLazyAssemblies = new Set<string>();
let mainWasmModule: Promise<WebAssembly.Module> | undefined;
const allDownloadsQueuedPCS = createPromiseCompletionSource<void>();

// Count whole downloads, including queueing and retries, rather than occupied throttle slots.
interface StartupDownloadState {
    readonly received: PromiseCompletionSource<void>;
    pending: number;
    sealed: boolean;
}

const startupDownloads: StartupDownloadState = {
    received: createPromiseCompletionSource<void>(),
    pending: 0,
    sealed: false,
};

export const startupDownloadsReceived = observeRejection(startupDownloads.received.promise);

export function trackStartupDownload<T>(download: Promise<T>): Promise<T> {
    dotnetAssert.check(!startupDownloads.sealed, "Cannot track a startup download after sealing");
    ++startupDownloads.pending;
    void download.then(() => {
        --startupDownloads.pending;
        if (startupDownloads.sealed && startupDownloads.pending === 0) {
            startupDownloads.received.resolve();
        }
    }, startupDownloads.received.reject);
    return download;
}

export function sealStartupDownloads(): void {
    startupDownloads.sealed = true;
    if (startupDownloads.pending === 0) {
        startupDownloads.received.resolve();
    }
}

export function resolveAllDownloadsQueued(): void {
    allDownloadsQueuedPCS.resolve();
}

export function setLoadBootResourceCallback(callback: LoadBootResourceCallback | undefined): void {
    loadBootResourceCallback = callback;
}
// Resolves with the virtual path of the composite ReadyToRun owner image once it is instantiated.
export const compositeImageInstantiatedController = createPromiseCompletionSource<string>();
export let nativeWasmReadyTime = 0;
export const nativeModulePromiseController = createPromiseCompletionSource<EmscriptenModuleInternal>(() => {
    dotnetUpdateInternals(dotnetInternals);
});
// abortStartup can reject this before anything awaits it.
observeRejection(nativeModulePromiseController.promise);

function sanitizeUrl(url: string): string {
    const qIdx = url.indexOf("?");
    return qIdx >= 0 ? url.substring(0, qIdx) : url;
}

export async function loadDotnetModule(asset: JsAsset): Promise<JsModuleExports> {
    return loadJSModule(asset);
}

export async function loadJSModule(asset: JsAsset): Promise<any> {
    const assetInternal = asset as AssetEntryInternal;
    let mod: JsModuleExports = await asset.moduleExports;
    if (mod) {
        asset.moduleExports = mod;
    }
    totalAssetsToDownload++;
    if (!mod) {
        if (assetInternal.name && !asset.resolvedUrl) {
            asset.resolvedUrl = locateFile(assetInternal.name, true);
        }
        assetInternal.behavior = "js-module-dotnet";
        if (typeof loadBootResourceCallback === "function") {
            const blazorType = behaviorToBlazorAssetTypeMap[assetInternal.behavior];
            dotnetAssert.check(blazorType, `Unsupported asset behavior: ${assetInternal.behavior}`);
            const customLoadResult = loadBootResourceCallback(blazorType, assetInternal.name, asset.resolvedUrl!, assetInternal.hash ?? "", assetInternal.behavior);
            dotnetAssert.check(typeof customLoadResult === "string", "loadBootResourceCallback for JS modules must return string URL");
            asset.resolvedUrl = makeURLAbsoluteWithApplicationBase(customLoadResult);
        }

        if (!asset.resolvedUrl) throw new Error("Invalid config, resources is not set");
        mod = await import(/* webpackIgnore: true */ asset.resolvedUrl);
        asset.moduleExports = mod;
    }
    onDownloadedAsset(assetInternal);
    return mod;
}

export async function callLibraryInitializerOnRuntimeConfigLoaded(asset: JsAsset): Promise<any> {
    const module = await loadJSModule(asset);
    const name = asset.name || asset.resolvedUrl || "unknown";
    try {
        if (typeof module.onRuntimeConfigLoaded === "function") {
            await module.onRuntimeConfigLoaded(loaderConfig);
        }
        return module;
    } catch (err) {
        const message = err instanceof Error ? err.message : String(err);
        throw new Error(`Failed to invoke 'onRuntimeConfigLoaded' on library initializer '${name}': ${message}`, { cause: err });
    }
}

export async function callLibraryInitializerOnRuntimeReady([asset, modulePromise]: [JsAsset, Promise<any>]): Promise<void> {
    const module = await modulePromise;
    const name = asset.name || asset.resolvedUrl || "unknown";
    try {
        if (typeof module.onRuntimeReady === "function") {
            await module.onRuntimeReady(dotnetApi);
        }
    } catch (err) {
        const message = err instanceof Error ? err.message : String(err);
        throw new Error(`Failed to invoke 'onRuntimeReady' on library initializer '${name}': ${message}`, { cause: err });
    }
}

export function fetchMainWasm(asset: WasmAsset): Promise<WebAssembly.Module> {
    totalAssetsToDownload++;
    const assetInternal = asset as AssetEntryInternal;
    if (assetInternal.name && !asset.resolvedUrl) {
        asset.resolvedUrl = locateFile(assetInternal.name);
    }
    assetInternal.behavior = "dotnetwasm";
    // The main module supplies the memory that assemblies need to instantiate.
    assetInternal.priority = true;
    if (!asset.resolvedUrl) throw new Error("Invalid config, resources is not set");
    mainWasmModule = downloadMainWasm(assetInternal);
    return mainWasmModule;
}

// Compile while dotnet.native.js is still loading, and release the download slot once compiled.
async function downloadMainWasm(asset: AssetEntryInternal): Promise<WebAssembly.Module> {
    try {
        const response = await loadResource(asset);
        if (!response || response.ok === false) {
            throw new Error(`Failed to load WebAssembly module. HTTP status: ${response?.status} ${response?.statusText}`);
        }
        if (ENVIRONMENT_IS_WEB && response.headers?.get?.("Content-Type") !== "application/wasm") {
            dotnetLogger.warn("WebAssembly resource does not have the expected content type \"application/wasm\", so falling back to slower ArrayBuffer compilation.");
        }
        return await compileWebcilResponse(response);
    } finally {
        onDownloadedAsset(asset);
    }
}

export async function instantiateMainWasm(imports: WebAssembly.Imports, successCallback: InstantiateWasmSuccessCallback): Promise<void> {
    dotnetAssert.check(mainWasmModule, "Main Wasm download was not initialized");
    const modulePromise = mainWasmModule;
    mainWasmModule = undefined;
    let instance: WebAssembly.Instance;
    let module: WebAssembly.Module;
    try {
        module = await modulePromise;
        instance = await WebAssembly.instantiate(module, imports);
    } catch (err) {
        dotnetApi.exit(1, err);
        throw err;
    }
    successCallback(instance, module);
    nativeWasmReadyTime = performance.now();
}

export async function fetchIcu(asset: IcuAsset): Promise<void> {
    const assetInternal = asset as AssetEntryInternal;
    let bytes;
    try {
        totalAssetsToDownload++;
        if (assetInternal.name && !asset.resolvedUrl) {
            asset.resolvedUrl = locateFile(assetInternal.name);
        }
        assetInternal.behavior = "icu";
        bytes = await trackStartupDownload(fetchBytes(assetInternal));
    } finally {
        onDownloadedAsset(assetInternal);
    }
    if (bytes) {
        await nativeModulePromiseController.promise;
        dotnetBrowserHostExports.loadIcuData(bytes);
    }
}

export function fetchStartupAssembly(asset: AssemblyAsset): Promise<void> {
    return fetchAssembly(asset, true);
}

async function fetchAssembly(asset: AssemblyAsset, trackForStartup = false): Promise<void> {
    const assetInternal = asset as AssetEntryInternal;
    totalAssetsToDownload++;
    dotnetAssert.check(assetInternal.virtualPath, "Assembly asset must have virtualPath");
    const assetNameForUrl = assetInternal.culture
        ? `${assetInternal.culture}/${assetInternal.name}`
        : assetInternal.name;
    if (assetNameForUrl && !asset.resolvedUrl) {
        asset.resolvedUrl = locateFile(assetNameForUrl);
    }

    const isWebcilInWasm = assetInternal.virtualPath?.endsWith(".wasm") ?? false;
    normalizeVirtualPath(assetInternal);

    if (isWebcilInWasm) {
        await fetchWebcil(assetInternal, trackForStartup);
    } else {
        await fetchDll(assetInternal, trackForStartup);
    }
}

async function fetchWebcil(assetInternal: AssetEntryInternal, trackForStartup: boolean): Promise<void> {
    try {
        assetInternal.behavior = "webcil";
        const download = downloadWebcil(assetInternal);
        const module = await (trackForStartup ? trackStartupDownload(download) : download);
        // Memory exists before Emscripten is ready to allocate the WebCIL payload.
        await nativeModulePromiseController.promise;
        const memory = dotnetNativeBrowserExports.getWasmMemory();
        await dotnetBrowserHostExports.instantiateWebcilModule(module, memory, assetInternal.virtualPath!, assetInternal.tableSize, assetInternal.payloadSize, assetInternal.isBundle);
        if (assetInternal.isCompositeImage) {
            compositeImageInstantiatedController.resolve(assetInternal.virtualPath!);
        }
    } finally {
        onDownloadedAsset(assetInternal);
    }
}

async function downloadWebcil(asset: AssetEntryInternal): Promise<WebAssembly.Module> {
    try {
        const response = await loadResource(asset);
        if (!response || response.ok === false) {
            throw new Error(`Failed to load Webcil module '${asset.virtualPath}'. HTTP status: ${response?.status} ${response?.statusText}`);
        }
        return await compileWebcilResponse(response);
    } finally {
        // The download slot does not need to wait for the runtime's memory.
        releaseDownloadSlot(asset);
    }
}

async function fetchDll(assetInternal: AssetEntryInternal, trackForStartup: boolean): Promise<void> {
    const virtualPath = assetInternal.virtualPath!;
    assetInternal.behavior = "assembly";
    let bytes;
    try {
        const download = fetchBytes(assetInternal);
        bytes = await (trackForStartup ? trackStartupDownload(download) : download);
    } finally {
        onDownloadedAsset(assetInternal);
    }
    await nativeModulePromiseController.promise;
    if (bytes) {
        dotnetBrowserHostExports.registerDllBytes(bytes, virtualPath, assetInternal.shortName!);
    }
}

export async function fetchPdb(asset: AssemblyAsset): Promise<void> {
    const assetInternal = asset as AssetEntryInternal;
    let bytes;
    try {
        totalAssetsToDownload++;
        dotnetAssert.check(assetInternal.virtualPath, "PDB asset must have virtualPath");
        if (assetInternal.name && !asset.resolvedUrl) {
            asset.resolvedUrl = locateFile(assetInternal.name);
        }
        assetInternal.behavior = "pdb";
        assetInternal.isOptional = assetInternal.isOptional || loaderConfig.ignorePdbLoadErrors;

        normalizeVirtualPath(assetInternal);

        bytes = await fetchBytes(assetInternal);
    } finally {
        onDownloadedAsset(assetInternal);
    }
    if (bytes) {
        await nativeModulePromiseController.promise;
        dotnetBrowserHostExports.registerPdbBytes(bytes, assetInternal.virtualPath, assetInternal.shortName!);
    }
}

export async function fetchVfs(asset: AssemblyAsset): Promise<void> {
    const assetInternal = asset as AssetEntryInternal;
    let bytes;
    try {
        totalAssetsToDownload++;
        if (assetInternal.name && !asset.resolvedUrl) {
            asset.resolvedUrl = locateFile(assetInternal.name);
        }
        assetInternal.behavior = "vfs";
        bytes = await trackStartupDownload(fetchBytes(assetInternal));
    } finally {
        onDownloadedAsset(assetInternal);
    }
    if (bytes) {
        await nativeModulePromiseController.promise;
        dotnetBrowserHostExports.installVfsFile(bytes, asset);
    }
}

export async function fetchAppSettings(asset: AppSettings): Promise<void> {
    const assetInternal: AssetEntryInternal = Object.assign(asset, {
        behavior: "appsettings" as const,
        cache: "no-cache" as const,
        useCredentials: true,
    });
    try {
        totalAssetsToDownload++;
        asset.resolvedUrl ??= locateFile(asset.name);
        const bytes = await trackStartupDownload(fetchBytes(assetInternal));
        if (bytes) {
            storeAppSettingsBytes(asset.virtualPath, bytes);
            if (asset.loadIntoVfs) {
                await nativeModulePromiseController.promise;
                dotnetBrowserHostExports.installVfsFile(bytes.slice(), asset);
            }
        }
    } finally {
        onDownloadedAsset(assetInternal);
    }
}

export async function fetchSatelliteAssemblies(culturesToLoad: string[]): Promise<void> {
    const satelliteResources = loaderConfig.resources?.satelliteResources;
    if (!satelliteResources) {
        return;
    }

    const promises: Promise<void>[] = [];
    for (const culture of culturesToLoad) {
        if (!Object.prototype.hasOwnProperty.call(satelliteResources, culture)) {
            continue;
        }
        for (const asset of satelliteResources[culture]) {
            const assetInternal = asset as AssetEntryInternal;
            assetInternal.culture = culture;
            promises.push(fetchAssembly(asset));
        }
    }
    await Promise.all(promises);
}

function lazyAssetFileName(virtualPath: string): string {
    return virtualPath.substring(virtualPath.lastIndexOf("/") + 1);
}

export async function fetchLazyAssembly(assemblyNameToLoad: string): Promise<boolean> {
    const lazyAssemblies = loaderConfig.resources?.lazyAssembly;
    if (!lazyAssemblies) {
        throw new Error("No assemblies have been marked as lazy-loadable. Use the 'BlazorWebAssemblyLazyLoad' item group in your project file to enable lazy loading an assembly.");
    }

    let assemblyNameWithoutExtension = assemblyNameToLoad;
    if (assemblyNameToLoad.endsWith(".dll"))
        assemblyNameWithoutExtension = assemblyNameToLoad.substring(0, assemblyNameToLoad.length - 4);
    else if (assemblyNameToLoad.endsWith(".wasm"))
        assemblyNameWithoutExtension = assemblyNameToLoad.substring(0, assemblyNameToLoad.length - 5);

    if (loadedLazyAssemblies.has(assemblyNameWithoutExtension)) {
        return false;
    }

    const assemblyNameToLoadDll = assemblyNameWithoutExtension + ".dll";
    const assemblyNameToLoadWasm = assemblyNameWithoutExtension + ".wasm";

    let dllAsset: AssemblyAsset | null = null;
    for (const asset of lazyAssemblies) {
        const fileName = lazyAssetFileName(asset.virtualPath);
        if (fileName === assemblyNameToLoadDll || fileName === assemblyNameToLoadWasm) {
            dllAsset = asset;
            break;
        }
    }

    if (!dllAsset) {
        throw new Error(`${assemblyNameToLoad} must be marked with 'BlazorWebAssemblyLazyLoad' item group in your project file to allow lazy-loading.`);
    }

    await fetchAssembly(dllAsset);
    loadedLazyAssemblies.add(assemblyNameWithoutExtension);

    if (loaderConfig.debugLevel !== 0) {
        const pdbNameToLoad = assemblyNameWithoutExtension + ".pdb";
        const pdbAssets = loaderConfig.resources?.pdb;
        let pdbAssetToLoad: AssemblyAsset | undefined;
        if (pdbAssets) {
            for (const pdbAsset of pdbAssets) {
                if (lazyAssetFileName(pdbAsset.virtualPath) === pdbNameToLoad) {
                    pdbAssetToLoad = pdbAsset;
                    break;
                }
            }
        }
        if (!pdbAssetToLoad) {
            for (const lazyAsset of lazyAssemblies) {
                if (lazyAssetFileName(lazyAsset.virtualPath) === pdbNameToLoad) {
                    pdbAssetToLoad = lazyAsset as AssemblyAsset;
                    break;
                }
            }
        }
        if (pdbAssetToLoad) {
            await fetchPdb(pdbAssetToLoad);
        }
    }

    return true;
}

export async function fetchNativeSymbols(asset: SymbolsAsset): Promise<void> {
    const assetInternal = asset as AssetEntryInternal;
    let tableText;
    try {
        totalAssetsToDownload++;
        if (assetInternal.name && !asset.resolvedUrl) {
            asset.resolvedUrl = locateFile(assetInternal.name);
        }
        assetInternal.behavior = "symbols";
        assetInternal.isOptional = assetInternal.isOptional || loaderConfig.ignorePdbLoadErrors;
        tableText = await fetchText(assetInternal);
    } finally {
        onDownloadedAsset(assetInternal);
    }
    dotnetDiagnosticsExports.installNativeSymbols(tableText || "");
}

async function fetchBytes(asset: AssetEntryInternal): Promise<Uint8Array | null> {
    dotnetAssert.check(asset && asset.resolvedUrl, "Bad asset.resolvedUrl");
    let response: Response;
    try {
        response = await loadResource(asset);
    } catch (err: any) {
        // Strip .silent flag from download errors so they are properly reported via exit listeners
        const message = err instanceof Error ? err.message : String(err);
        throw new Error(`Failed to load resource '${asset.name}' from '${asset.resolvedUrl}': ${message}`, { cause: err });
    }
    if (!response.ok) {
        if (asset.isOptional) {
            dotnetLogger.warn(`Optional resource '${asset.name}' failed to load from '${asset.resolvedUrl}'. HTTP status: ${response.status} ${response.statusText}`);
            return null;
        }
        throw new Error(`Failed to load resource '${asset.name}' from '${asset.resolvedUrl}'. HTTP status: ${response.status} ${response.statusText}`);
    }
    const buffer = await (asset.buffer || response.arrayBuffer());
    return new Uint8Array(buffer);
}

async function fetchText(asset: AssetEntryInternal): Promise<string | null> {
    dotnetAssert.check(asset && asset.resolvedUrl, "Bad asset.resolvedUrl");
    let response: Response;
    try {
        response = await loadResource(asset);
    } catch (err: any) {
        // Strip .silent flag from download errors so they are properly reported via exit listeners
        const message = err instanceof Error ? err.message : String(err);
        throw new Error(`Failed to load resource '${asset.name}' from '${asset.resolvedUrl}': ${message}`, { cause: err });
    }
    if (!response.ok) {
        if (asset.isOptional) {
            dotnetLogger.warn(`Optional resource '${asset.name}' failed to load from '${asset.resolvedUrl}'. HTTP status: ${response.status} ${response.statusText}`);
            return null;
        }
        throw new Error(`Failed to load resource '${asset.name}' from '${asset.resolvedUrl}'. HTTP status: ${response.status} ${response.statusText}`);
    }
    return response.text();
}

function loadResource(asset: AssetEntryInternal): Promise<Response> {
    if (ENVIRONMENT_IS_SHELL || ENVIRONMENT_IS_NODE || asset.resolvedUrl && asset.resolvedUrl.indexOf("file://") !== -1) {
        // no need to retry or throttle local file access
        return loadResourceFetch(asset);
    }
    const retryCachedWasm = asset.behavior === "dotnetwasm" && asset.cache === "force-cache";
    if (!loaderConfig.enableDownloadRetry || (noRetry[asset.behavior] && !retryCachedWasm)) {
        // only throttle, no retry
        return loadResourceThrottle(asset);
    }
    // retry and throttle
    return loadResourceRetry(asset);
}

const noRetryStatusCodes = new Set<number>([400, 401, 403, 404, 405, 406, 409, 410, 411, 413, 414, 415, 422, 426, 501, 505,]);
async function loadResourceRetry(asset: AssetEntryInternal): Promise<Response> {
    let response: Response;
    response = await loadResourceAttempt();
    const retryWithCacheReload = asset.cache === "force-cache";
    if (response.ok || asset.isOptional || (!retryWithCacheReload && noRetryStatusCodes.has(response.status))) {
        return response;
    }
    if (retryWithCacheReload) {
        // A cached failure is not authoritative, even for an otherwise terminal status.
        asset.cache = "reload";
    }
    // second attempt only after all first attempts are queued
    await allDownloadsQueuedPCS.promise;
    if (response.status === 429) {
        // Too Many Requests
        await delay(100);
    }
    dotnetLogger.debug(`Retrying download '${asset.name}'`);
    response = await loadResourceAttempt();
    if (response.ok || noRetryStatusCodes.has(response.status)) {
        return response;
    }
    await delay(100); // wait 100ms before the last retry
    dotnetLogger.debug(`Retrying download (2) '${asset.name}' after delay`);
    response = await loadResourceAttempt();
    if (response.ok) {
        return response;
    }
    throw new Error(`Failed to load resource '${asset.name}' from '${asset.resolvedUrl}' after multiple attempts. Last HTTP status: ${response.status} ${response.statusText}`);

    async function loadResourceAttempt(): Promise<Response> {
        let response: Response;
        try {
            response = await loadResourceThrottle(asset);
            if (!response) {
                response = responseLike(asset.resolvedUrl!, null, {
                    status: 404,
                    statusText: "No response",
                });
            }
        } catch (err: any) {
            response = responseLike(asset.resolvedUrl!, null, {
                status: 500,
                statusText: err.message || "Exception during fetch",
            });
        }
        return response;
    }
}

// in order to prevent net::ERR_INSUFFICIENT_RESOURCES if we start downloading too many files at same time on a device with low resources
// also when downloading in background
async function loadResourceThrottle(asset: AssetEntryInternal): Promise<Response> {
    while (throttlingPCS && !asset.priority) {
        await throttlingPCS.promise;
    }
    try {

        startThrottling(asset);
        const responsePromise = loadResourceFetch(asset);
        const response = await responsePromise;
        dotnetAssert.check(response, "Bad response in loadResourceThrottle");

        const checkEmpty = response.ok && (asset.cache === "force-cache" || asset.cache === "reload") &&
            asset.behavior !== "vfs" && asset.behavior !== "symbols";
        if (checkEmpty && response.headers.get("Content-Length") === "0") {
            throw new Error(`Failed to load resource '${asset.name}': empty response`);
        }
        if (!noBuffer[asset.behavior]) {
            const buffer = await response.arrayBuffer();
            if (checkEmpty && buffer.byteLength === 0) {
                throw new Error(`Failed to load resource '${asset.name}': empty response`);
            }
            if (response.ok) {
                asset.buffer = buffer;
            }
        }
        if (!response.ok || !callerReleasesDownloadSlot[asset.behavior]) {
            finishThrottling(asset);
        }
        return response;
    } catch (err) {
        finishThrottling(asset);
        throw err;
    }
}

function startThrottling(asset: AssetEntryInternal) {
    asset.inprogress = true;
    ++currentParallelDownloads;
    if (currentParallelDownloads === loaderConfig.maxParallelDownloads) {
        dotnetLogger.debug("Throttling further parallel downloads");
        throttlingPCS = createPromiseCompletionSource<void>();
    }
}

function finishThrottling(asset: AssetEntryInternal) {
    dotnetAssert.check(asset.inprogress, "Asset is not in progress in finishThrottling");
    asset.inprogress = false;
    --currentParallelDownloads;
    if (throttlingPCS && currentParallelDownloads == loaderConfig.maxParallelDownloads! - 1) {
        dotnetLogger.debug("Resuming more parallel downloads");
        const oldThrottlingPCS = throttlingPCS;
        throttlingPCS = undefined;
        oldThrottlingPCS.resolve();
    }
}

async function loadResourceFetch(asset: AssetEntryInternal): Promise<Response> {
    const expectedContentType = behaviorToContentTypeMap[asset.behavior];
    dotnetAssert.check(expectedContentType, `Unsupported asset behavior: ${asset.behavior}`);
    if (asset.buffer) {
        const arrayBuffer = await asset.buffer;
        return responseLike(asset.resolvedUrl!, arrayBuffer, {
            status: 200,
            statusText: "OK",
            headers: {
                "Content-Length": arrayBuffer.byteLength.toString(),
                "Content-Type": expectedContentType,
            }
        });
    }
    if (asset.pendingDownload) {
        return asset.pendingDownload.response;
    }
    if (typeof loadBootResourceCallback === "function") {
        const blazorType = behaviorToBlazorAssetTypeMap[asset.behavior];
        dotnetAssert.check(blazorType, `Unsupported asset behavior: ${asset.behavior}`);
        const customLoadResult = loadBootResourceCallback(blazorType, asset.name, asset.resolvedUrl!, asset.hash ?? "", asset.behavior);
        if (typeof customLoadResult === "string") {
            asset.resolvedUrl = makeURLAbsoluteWithApplicationBase(customLoadResult);
        } else if (customLoadResult !== null && typeof customLoadResult === "object") {
            return customLoadResult as any;
        }
    }
    dotnetAssert.check(asset.resolvedUrl, "Bad asset.resolvedUrl");
    const fetchOptions: RequestInit = {};

    if (asset.cache) {
        // If the asset definition specifies a cache mode, use it.
        fetchOptions.cache = asset.cache;
    } else if (!loaderConfig.disableNoCacheFetch) {
        // Otherwise, for backwards compatibility use "no-cache" setting unless disabled by the user.
        // https://github.com/dotnet/runtime/issues/74815
        fetchOptions.cache = "no-cache";
    }

    if (asset.useCredentials) {
        // Include credentials so the server can allow download / provide user specific file
        fetchOptions.credentials = "include";
    } else {
        // `disableIntegrityCheck` is to give developers an easy opt-out from the integrity check
        if (!loaderConfig.disableIntegrityCheck && asset.hash) {
            // Any other resource than configuration should provide integrity check
            fetchOptions.integrity = asset.hash;
        }
    }

    dotnetLogger.debug(`Attempting to download '${sanitizeUrl(asset.resolvedUrl!)}'`);
    if (asset.cacheOnly) {
        // Probe the HTTP cache without going to the network; only valid for same-origin requests.
        fetchOptions.cache = "only-if-cached";
        fetchOptions.mode = "same-origin";
        return globalThis.fetch(asset.resolvedUrl!, fetchOptions);
    }
    return fetchLike(asset.resolvedUrl!, fetchOptions, expectedContentType);
}

function onDownloadedAsset(asset: AssetEntryInternal, reportProgress = true): void {
    releaseDownloadSlot(asset);
    if (reportProgress) {
        ++downloadedAssetsCount;
        loaderCallbacks.downloadResourceProgress?.(downloadedAssetsCount, totalAssetsToDownload);
    }
    // release memory
    asset.buffer = null!;
    asset.pendingDownload = undefined;
}

// Prepares a background asset that is not part of the startup download progress.
export function prepareBackgroundWebcilAsset(asset: AssemblyAsset, registersImage = false): AssetEntryInternal {
    const assetInternal = asset as AssetEntryInternal;
    if (assetInternal.name && !asset.resolvedUrl) {
        asset.resolvedUrl = locateFile(assetInternal.name);
    }
    if (registersImage) {
        normalizeVirtualPath(assetInternal);
    }
    assetInternal.behavior = "webcil";
    return assetInternal;
}

export function loadBackgroundResource(asset: AssetEntryInternal, cacheOnly: boolean): Promise<Response> {
    if (!cacheOnly) {
        return loadResource(asset);
    }
    asset.cacheOnly = true;
    return loadResourceThrottle(asset).finally(() => {
        asset.cacheOnly = false;
    });
}

export function releaseBackgroundResource(asset: AssetEntryInternal): void {
    onDownloadedAsset(asset, false);
}

// Frees the download slot of a "webcil" or "dotnetwasm" asset once its response body has been consumed.
export function releaseDownloadSlot(asset: AssetEntryInternal): void {
    if (asset.inprogress) {
        finishThrottling(asset);
    }
}

// Consumes the response body by compiling it; the module is instantiated later, once its imports exist.
export async function compileWebcilResponse(response: Response): Promise<WebAssembly.Module> {
    const contentType = response.headers?.get?.("Content-Type");
    if (typeof WebAssembly.compileStreaming === "function" && typeof globalThis.Response === "function" &&
        response instanceof globalThis.Response && contentType === "application/wasm") {
        return WebAssembly.compileStreaming(response);
    }
    return WebAssembly.compile(await response.arrayBuffer());
}

export function verifyAllAssetsDownloaded(): void {
    dotnetAssert.check(downloadedAssetsCount === totalAssetsToDownload, `Not all assets were downloaded. Downloaded ${downloadedAssetsCount} out of ${totalAssetsToDownload}`);
}

function normalizeVirtualPath(asset: AssetEntryInternal): void {
    dotnetAssert.check(asset.virtualPath, "Asset must have virtualPath");
    // Component stubs probe for the composite owner by its crossgen2 name (<entry>.r2r.wasm), so it keeps
    // its .wasm virtual path; it is not a managed assembly (see initializeCoreCLR's TPA).
    if (!asset.isCompositeImage && !asset.isBundle) {
        asset.virtualPath = asset.virtualPath!.replace(/\.wasm$/, ".dll");
    }
    asset.virtualPath = asset.virtualPath.startsWith("/")
        ? asset.virtualPath
        : asset.culture
            ? `${browserVirtualAppBase}${asset.culture}/${asset.virtualPath}`
            : browserVirtualAppBase + asset.virtualPath;
    asset.shortName = asset.virtualPath.startsWith(browserVirtualAppBase)
        ? asset.virtualPath.substring(browserVirtualAppBase.length)
        : asset.virtualPath.substring(asset.virtualPath.lastIndexOf("/") + 1);
}

const behaviorToBlazorAssetTypeMap: { [key: string]: WebAssemblyBootResourceType | undefined } = {
    "resource": "assembly",
    "assembly": "assembly",
    "pdb": "pdb",
    "icu": "globalization",
    "vfs": "configuration",
    "appsettings": "configuration",
    "manifest": "manifest",
    "symbols": "pdb",
    "dotnetwasm": "dotnetwasm",
    "webcil": "assembly",
    "js-module-dotnet": "dotnetjs",
    "js-module-native": "dotnetjs",
    "js-module-runtime": "dotnetjs"
};

const behaviorToContentTypeMap: { [key: string]: string | undefined } = {
    "resource": "application/octet-stream",
    "assembly": "application/octet-stream",
    "pdb": "application/octet-stream",
    "icu": "application/octet-stream",
    "vfs": "application/octet-stream",
    "appsettings": "application/json",
    "manifest": "application/json",
    "symbols": "text/plain; charset=utf-8",
    "dotnetwasm": "application/wasm",
    "webcil": "application/wasm",
};

const noRetry: { [key: string]: number | undefined } = {
    "dotnetwasm": 1,
    "symbols": 1,
};

const noBuffer: { [key: string]: number | undefined } = {
    "dotnetwasm": 1,
    "symbols": 1,
    "webcil": 1,
};

const callerReleasesDownloadSlot: { [key: string]: number | undefined } = {
    "dotnetwasm": 1,
    "webcil": 1,
};

// Fetches all data resources into the browser HTTP cache without loading them into memory.
// JS modules get <link rel="prefetch"> hints instead of fetch() since they use import().
export async function prefetchAllResources(appsettings?: AppSettings[]): Promise<void> {
    const resources = loaderConfig.resources;
    if (!resources) return;

    const maxParallel = loaderConfig.maxParallelDownloads ?? 16;
    const pending: Promise<void>[] = [];
    const queue: { url: string; hash?: string | null | ""; name: string; behavior: AssetBehaviors }[] = [];

    function enqueueAsset(asset: { name?: string; resolvedUrl?: string; hash?: string | null | "" }, behavior: AssetBehaviors): void {
        if (!asset.resolvedUrl && asset.name) {
            asset.resolvedUrl = locateFile(asset.name);
        }
        if (asset.resolvedUrl && asset.name) {
            queue.push({ url: asset.resolvedUrl, hash: asset.hash, name: asset.name, behavior });
        }
    }

    // Data assets: fetch and discard
    if (resources.coreAssembly) resources.coreAssembly.forEach(a => enqueueAsset(a, "assembly"));
    if (resources.assembly) resources.assembly.forEach(a => enqueueAsset(a, "assembly"));
    if (resources.vfs) resources.vfs.forEach(a => enqueueAsset(a, "vfs"));
    if (appsettings) appsettings.forEach(a => enqueueAsset(a, "appsettings"));
    if (resources.icu) resources.icu.forEach(a => enqueueAsset(a, "icu"));
    if (resources.wasmNative) resources.wasmNative.forEach(a => enqueueAsset(a, "dotnetwasm"));
    if (resources.corePdb) resources.corePdb.forEach(a => enqueueAsset(a, "pdb"));
    if (resources.pdb) resources.pdb.forEach(a => enqueueAsset(a, "pdb"));
    if (resources.wasmSymbols) resources.wasmSymbols.forEach(a => enqueueAsset(a, "symbols"));
    if (resources.r2rAuxiliary) resources.r2rAuxiliary.forEach(a => enqueueAsset(a, "webcil"));
    if (resources.r2rAssembly) resources.r2rAssembly.forEach(a => enqueueAsset(a, "webcil"));
    // Satellite resources
    if (loaderConfig.loadAllSatelliteResources && resources.satelliteResources) {
        for (const culture of Object.keys(resources.satelliteResources)) {
            for (const asset of resources.satelliteResources[culture]) {
                if (!asset.resolvedUrl && asset.name) {
                    asset.resolvedUrl = locateFile(`${culture}/${asset.name}`);
                }
                enqueueAsset(asset, "assembly");
            }
        }
    }

    // JS modules: add <link rel="prefetch"> in web environments
    prefetchJSModuleLinks([
        ...(resources.jsModuleNative || []),
        ...(resources.jsModuleRuntime || []),
        ...(resources.jsModuleDiagnostics || []),
        ...(resources.modulesAfterConfigLoaded || []),
        ...(resources.modulesAfterRuntimeReady || []),
    ]);

    // Fetch data assets with throttling
    let index = 0;
    async function worker(): Promise<void> {
        while (index < queue.length) {
            const item = queue[index++];
            try {
                await prefetchUrl(item.url, item.hash, item.name, item.behavior);
            } catch {
                // Best-effort cache warming — individual failures are non-fatal.
                // The subsequent create() call will handle retries and error reporting.
            }
        }
    }
    const workerCount = Math.min(maxParallel, queue.length);
    for (let i = 0; i < workerCount; i++) {
        pending.push(worker());
    }
    await Promise.all(pending);
}

export function prefetchJSModuleLinks(modules: JsAsset[]): void {
    if (!ENVIRONMENT_IS_WEB) return;
    const document = globalThis.document;
    const documentHead = document?.head;
    if (!document || !documentHead) return;
    for (const mod of modules) {
        if (!mod.resolvedUrl && mod.name) {
            mod.resolvedUrl = locateFile(mod.name, true);
        }
        if (mod.resolvedUrl) {
            const link = document.createElement("link");
            link.rel = "prefetch";
            link.href = mod.resolvedUrl;
            link.as = "script";
            documentHead.appendChild(link);
        }
    }
}

async function prefetchUrl(url: string, hash?: string | null | "", name?: string, behavior?: AssetBehaviors): Promise<void> {
    // Respect loadBootResourceCallback so prefetch goes through the same custom loader as create()
    if (typeof loadBootResourceCallback === "function" && behavior && name) {
        const blazorType = behaviorToBlazorAssetTypeMap[behavior];
        if (blazorType) {
            const customLoadResult = loadBootResourceCallback(blazorType, name, url, hash ?? "", behavior);
            if (typeof customLoadResult === "string") {
                url = makeURLAbsoluteWithApplicationBase(customLoadResult);
            } else if (customLoadResult != null && typeof customLoadResult === "object") {
                // Custom loader returned a Response promise — await and discard
                const response = await (customLoadResult as Promise<Response>);
                if (typeof response?.arrayBuffer === "function") {
                    await response.arrayBuffer();
                }
                return;
            }
        }
    }
    const fetchOptions: RequestInit = {};
    if (behavior === "appsettings") {
        fetchOptions.cache = "no-cache";
        fetchOptions.credentials = "include";
    }
    if (!loaderConfig.disableNoCacheFetch) {
        fetchOptions.cache = "no-cache";
    }
    if (!loaderConfig.disableIntegrityCheck && hash) {
        fetchOptions.integrity = hash;
    }
    const response = await fetchLike(url, fetchOptions);
    if (response.ok) {
        // Read the body to ensure the response is fully received into cache
        await response.arrayBuffer();
    }
}
