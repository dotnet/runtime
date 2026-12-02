// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Experimental deferred loading of auxiliary ReadyToRun modules. Crossgen2 places profile-cold method
// bodies of the composite image into an auxiliary module; the runtime interprets those methods until
// the module's ActivationStatus is set, and then switches to the precompiled code on next use.
//
// On a cold visit the auxiliary module is queued after the eager assets, compiled while startup proceeds,
// and activated as soon as both it and the primary composite image are instantiated.
// On a reload with a confirmed HTTP cache hit, it is activated before the VM initializes instead
// (set DOTNET_WASM_AUX_R2R_NATIVE_FIRST=0 to always use the deferred path).

import type { AssetEntryInternal } from "./types";

import { dotnetBrowserHostExports, dotnetLogger } from "./cross-module";
import { exit, isExited } from "./exit";
import { createPromiseCompletionSource, delay } from "./promise-completion-source";
import { loaderConfig } from "./config";
import { compositeImageInstantiatedController, loadBackgroundResource, nativeWasmReadyTime, prepareBackgroundWebcilAsset, releaseBackgroundResource } from "./assets";
import { ENVIRONMENT_IS_WEB } from "./per-module";

type AuxiliaryR2RState = {
    status: "disabled" | "pending" | "downloading" | "activating" | "completed" | "failed" | "exited",
    activationMode: "lazy" | "eager",
    startupMode: "disabled" | "auxiliary" | "cached-native",
    cacheStatus: string,
    eagerReadyTime: number,
    nativeWasmReadyTime: number,
    downloadQueuedTime: number,
    downloadStartedTime: number,
    compiledTime: number,
    instantiatedTime: number,
    completedTime: number,
    publishedMethods: number,
};

const state: AuxiliaryR2RState = {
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
    // The runtime publishes precompiled code lazily on next use, so there is no batch count to report.
    publishedMethods: 0,
};

let activationPromise: Promise<void> | undefined;
let cacheHitPromise: Promise<boolean> | undefined;
let history: { storage: Storage, key: string, hash: string } | undefined;

export function getAuxiliaryR2RState(): AuxiliaryR2RState {
    state.nativeWasmReadyTime = nativeWasmReadyTime;
    return { ...state };
}

export async function waitForAuxiliaryR2R(): Promise<void> {
    if (!activationPromise) throw new Error("Auxiliary ReadyToRun loading has not been started.");
    await activationPromise;
}

export function markEagerAssetsReady(): void {
    if (state.eagerReadyTime === 0) state.eagerReadyTime = performance.now();
}

// Queues the auxiliary module download behind the eager assets that are already queued.
export function queueAuxiliaryR2R(): void {
    const assets = loaderConfig.resources?.r2rAuxiliary;
    if (!assets?.length || activationPromise) return;
    if (assets.length !== 1) {
        throw new Error("Auxiliary ReadyToRun loading supports exactly one auxiliary module.");
    }
    const asset = prepareBackgroundWebcilAsset(assets[0]);
    state.status = "pending";
    state.startupMode = "auxiliary";
    state.downloadQueuedTime = performance.now();

    const nativeFirst = loaderConfig.environmentVariables?.DOTNET_WASM_AUX_R2R_NATIVE_FIRST !== "0";
    const probeCache = nativeFirst && readHistory();
    const cacheHit = createPromiseCompletionSource<boolean>();
    cacheHitPromise = cacheHit.promise;
    activationPromise = load(asset, probeCache, cacheHit);
    activationPromise.catch(error => {
        cacheHit.resolve(false);
        if (isExited()) {
            state.status = "exited";
            return;
        }
        state.status = "failed";
        updateHistory(false);
        dotnetLogger.error("Auxiliary ReadyToRun activation failed", error);
        setTimeout(() => exit(1, error), 0);
    });
}

// On a confirmed cache hit, waits for the auxiliary module to be activated before the VM initializes.
export async function beforeInitializeCoreCLR(): Promise<void> {
    if (!cacheHitPromise || !await cacheHitPromise) return;
    state.startupMode = "cached-native";
    state.activationMode = "eager";
    await activationPromise;
}

async function load(asset: AssetEntryInternal, probeCache: boolean, cacheHit: { resolve: (hit: boolean) => void }): Promise<void> {
    let response: Response | undefined;
    try {
        if (probeCache) {
            response = await probe(asset);
        } else {
            state.cacheStatus = "not-probed";
        }
        cacheHit.resolve(response !== undefined);

        state.status = "downloading";
        state.downloadStartedTime = performance.now();
        if (!response) {
            response = await loadBackgroundResource(asset, false);
            if (!response.ok) {
                throw new Error(`Failed to load auxiliary ReadyToRun module '${asset.name}'. HTTP status: ${response.status} ${response.statusText}`);
            }
        }

        // Compile while the primary composite image may still be loading, then instantiate against it.
        let input: Response | WebAssembly.Module = response;
        let primaryVirtualPath = compositeImageInstantiatedController.isDone ? await compositeImageInstantiatedController.promise : undefined;
        if (primaryVirtualPath === undefined) {
            input = await compile(response);
            state.compiledTime = performance.now();
            primaryVirtualPath = await compositeImageInstantiatedController.promise;
        }
        if (state.startupMode !== "cached-native") {
            // Leave the current startup task before installing code into the shared table.
            await delay(0);
        }
        if (isExited()) throw new Error("Runtime exited before auxiliary ReadyToRun activation.");
        state.status = "activating";
        await dotnetBrowserHostExports.instantiateAuxiliaryWebcilModule(input, primaryVirtualPath, asset.name);
        state.instantiatedTime = performance.now();
        if (state.compiledTime === 0) state.compiledTime = state.instantiatedTime;
    } finally {
        releaseBackgroundResource(asset);
    }
    state.status = "completed";
    state.completedTime = performance.now();
    updateHistory(true);
}

async function compile(response: Response): Promise<WebAssembly.Module> {
    const contentType = response.headers?.get("Content-Type");
    if (typeof WebAssembly.compileStreaming === "function" && typeof globalThis.Response === "function" &&
        response instanceof globalThis.Response && contentType === "application/wasm") {
        return WebAssembly.compileStreaming(response);
    }
    return WebAssembly.compile(await response.arrayBuffer());
}

// Returns the cached response, or undefined when the module is not in the HTTP cache.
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
        const key = `dotnet-r2r-auxiliary:v1:${new URL(".", globalThis.document.baseURI).href}:${loaderConfig.mainAssemblyName}`;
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
