// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Experimental deferred loading of the whole composite ReadyToRun image. The VM starts with the component
// assemblies interpreted; the composite image is queued after the eager assets, compiled while startup
// proceeds, and attached to the loaded component modules once the VM is running. Methods switch to the
// precompiled code on next use.
//
// On a reload with a confirmed HTTP cache hit, the composite image is instead installed before the VM
// initializes, so the app starts natively (set DOTNET_WASM_DEFERRED_R2R_NATIVE_FIRST=0 to always defer).

import type { AssetEntryInternal } from "./types";

import { dotnetBrowserHostExports, dotnetLogger } from "./cross-module";
import { exit, isExited, runtimeState } from "./exit";
import { createPromiseCompletionSource, delay } from "./promise-completion-source";
import { loaderConfig } from "./config";
import { loadBackgroundResource, nativeModulePromiseController, nativeWasmReadyTime, prepareBackgroundWebcilAsset, releaseBackgroundResource, wasmMemoryPromiseController } from "./assets";
import { ENVIRONMENT_IS_WEB } from "./per-module";

type DeferredR2RState = {
    status: "disabled" | "pending" | "downloading" | "activating" | "completed" | "failed" | "exited",
    activationMode: "lazy" | "eager",
    startupMode: "disabled" | "deferred" | "cached-native",
    cacheStatus: string,
    eagerReadyTime: number,
    nativeWasmReadyTime: number,
    downloadQueuedTime: number,
    downloadStartedTime: number,
    compiledTime: number,
    instantiatedTime: number,
    completedTime: number,
    activationAttempts: number,
    publishedMethods: number,
    interpreterOnlyMethods: number,
    interpreterSuspensions: number,
};

const state: DeferredR2RState = {
    status: "disabled",
    activationMode: "lazy",
    startupMode: "disabled",
    cacheStatus: "not-checked",
    eagerReadyTime: 0,
    nativeWasmReadyTime: 0,
    downloadQueuedTime: 0,
    downloadStartedTime: 0,
    compiledTime: 0,
    instantiatedTime: 0,
    completedTime: 0,
    activationAttempts: 0,
    publishedMethods: 0,
    interpreterOnlyMethods: 0,
    interpreterSuspensions: 0,
};

// Resolved once the VM is running and all eager assemblies are registered.
const activationGate = createPromiseCompletionSource<void>();
// Resolved once a cached image is installed for native-first startup.
const cachedImageInstalled = createPromiseCompletionSource<void>();
cachedImageInstalled.promise.catch(() => { /* observed by beforeInitializeCoreCLR */ });
let activationPromise: Promise<void> | undefined;
let cacheHitPromise: Promise<boolean> | undefined;
let history: { storage: Storage, key: string, hash: string } | undefined;

export function getDeferredR2RState(): DeferredR2RState {
    state.nativeWasmReadyTime = nativeWasmReadyTime;
    if (state.status !== "disabled" && state.startupMode !== "cached-native" && runtimeState.dotnetReady && !isExited()) {
        Object.assign(state, dotnetBrowserHostExports.getDeferredR2RStats());
    }
    return { ...state };
}

export async function waitForDeferredR2R(): Promise<void> {
    if (!activationPromise) throw new Error("Deferred ReadyToRun loading has not been started.");
    await activationPromise;
}

export function hasDeferredR2R(): boolean {
    return !!loaderConfig.resources?.r2rAssembly?.length;
}

export function markDeferredR2REagerAssetsReady(): void {
    if (state.eagerReadyTime === 0) state.eagerReadyTime = performance.now();
}

// Queues the composite image download behind the eager assets that are already queued.
export function queueDeferredR2R(): void {
    const assets = loaderConfig.resources?.r2rAssembly;
    if (!assets?.length || activationPromise) return;
    const internal = assets[0] as AssetEntryInternal;
    if (assets.length !== 1 || !internal.isCompositeImage || !internal.tableSize || !internal.payloadSize) {
        throw new Error("Deferred ReadyToRun requires exactly one composite Webcil image with payload and table sizes.");
    }
    const asset = prepareBackgroundWebcilAsset(assets[0], true);
    state.status = "pending";
    state.startupMode = "deferred";
    state.downloadQueuedTime = performance.now();

    const nativeFirst = loaderConfig.environmentVariables?.DOTNET_WASM_DEFERRED_R2R_NATIVE_FIRST !== "0";
    const probeCache = nativeFirst && readHistory();
    if (!nativeFirst) state.cacheStatus = "not-probed";
    const cacheHit = createPromiseCompletionSource<boolean>();
    cacheHitPromise = cacheHit.promise;
    activationPromise = load(asset, probeCache, cacheHit);
    activationPromise.catch(error => {
        cacheHit.resolve(false);
        cachedImageInstalled.reject(error);
        if (isExited()) {
            state.status = "exited";
            return;
        }
        state.status = "failed";
        updateHistory(false);
        dotnetLogger.error("Deferred ReadyToRun activation failed", error);
        setTimeout(() => exit(1, error), 0);
    });
}

// Returns true when the VM should start with the composite image deferred. On a confirmed cache hit,
// waits for the image to be installed so the VM starts with it attached instead.
export async function beforeInitializeCoreCLR(): Promise<boolean> {
    if (!cacheHitPromise) return false;
    if (!await cacheHitPromise) return true;
    state.startupMode = "cached-native";
    state.activationMode = "eager";
    await cachedImageInstalled.promise;
    return false;
}

export function resolveDeferredR2RActivationGate(): void {
    activationGate.resolve();
}

export function rejectDeferredR2RActivationGate(reason: any): void {
    if (activationPromise) activationGate.reject(reason);
}

async function load(asset: AssetEntryInternal, probeCache: boolean, cacheHit: { resolve: (hit: boolean) => void }): Promise<void> {
    try {
        let response: Response | undefined;
        if (probeCache) {
            response = await probe(asset);
        }
        cacheHit.resolve(response !== undefined);

        state.status = "downloading";
        state.downloadStartedTime = performance.now();
        if (response) {
            // Native-first: install before the VM initializes; the component modules attach it as they load.
            await nativeModulePromiseController.promise;
            await install(asset, response);
            state.compiledTime = state.instantiatedTime;
            cachedImageInstalled.resolve();
            await activationGate.promise;
        } else {
            response = await loadBackgroundResource(asset, false);
            if (!response.ok) {
                throw new Error(`Failed to load deferred ReadyToRun image '${asset.name}'. HTTP status: ${response.status} ${response.statusText}`);
            }
            const module = await compile(response);
            state.compiledTime = performance.now();
            await activationGate.promise;
            // Leave the current startup task before installing code into the shared table.
            await delay(0);
            await install(asset, module);
            await delay(0);
            if (isExited()) throw new Error("Runtime exited during deferred ReadyToRun activation.");
            dotnetBrowserHostExports.activateDeferredR2R();
        }
    } finally {
        releaseBackgroundResource(asset);
    }
    state.status = "completed";
    state.completedTime = performance.now();
    updateHistory(true);
}

async function install(asset: AssetEntryInternal, input: Response | WebAssembly.Module): Promise<void> {
    if (isExited()) throw new Error("Runtime exited before deferred ReadyToRun instantiation.");
    state.status = "activating";
    const memory = await wasmMemoryPromiseController.promise;
    await dotnetBrowserHostExports.instantiateWebcilModule(Promise.resolve(input), memory, asset.virtualPath!, asset.tableSize, asset.payloadSize);
    state.instantiatedTime = performance.now();
}

async function compile(response: Response): Promise<WebAssembly.Module> {
    const contentType = response.headers?.get("Content-Type");
    if (typeof WebAssembly.compileStreaming === "function" && typeof globalThis.Response === "function" &&
        response instanceof globalThis.Response && contentType === "application/wasm") {
        return WebAssembly.compileStreaming(response);
    }
    return WebAssembly.compile(await response.arrayBuffer());
}

// Returns the cached response, or undefined when the image is not in the HTTP cache.
async function probe(asset: AssetEntryInternal): Promise<Response | undefined> {
    const url = new URL(asset.resolvedUrl!, globalThis.document.baseURI);
    if (asset.cache !== "force-cache" || asset.pendingDownload || asset.buffer ||
        globalThis.navigator.serviceWorker?.controller || url.origin !== globalThis.location.origin ||
        (url.protocol !== "http:" && url.protocol !== "https:")) {
        state.cacheStatus = "cache-unavailable";
        return undefined;
    }
    try {
        const response = await loadBackgroundResource(asset, true);
        if (response.ok) {
            state.cacheStatus = "cache-hit";
            return response;
        }
        state.cacheStatus = response.status === 504 ? "cache-miss" : "cache-response-error";
    } catch (error) {
        if (!(error instanceof TypeError)) throw error;
        state.cacheStatus = "cache-probe-error";
    }
    updateHistory(false);
    return undefined;
}

// The history only says that a previous visit activated this exact build; the HTTP cache probe decides.
function readHistory(): boolean {
    if (!ENVIRONMENT_IS_WEB || !loaderConfig.resources?.hash) {
        state.cacheStatus = "history-unavailable";
        return false;
    }
    try {
        const storage = globalThis.localStorage;
        const key = `dotnet-deferred-r2r:v1:${new URL(".", globalThis.document.baseURI).href}:${loaderConfig.mainAssemblyName}`;
        history = { storage, key, hash: loaderConfig.resources.hash };
        const matches = storage.getItem(key) === history.hash;
        state.cacheStatus = matches ? "history-hit" : "history-miss";
        return matches;
    } catch (error) {
        if (!(error instanceof DOMException)) throw error;
        history = undefined;
        state.cacheStatus = "storage-unavailable";
        return false;
    }
}

function updateHistory(success: boolean): void {
    if (!history) return;
    try {
        const { storage, key, hash } = history;
        if (success) storage.setItem(key, hash);
        else if (storage.getItem(key) === hash) storage.removeItem(key);
    } catch (error) {
        if (!(error instanceof DOMException)) throw error;
    }
}
