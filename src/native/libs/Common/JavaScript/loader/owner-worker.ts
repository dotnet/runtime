// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { JsAsset, LoaderConfig, LoadBootResourceCallback, PromiseCompletionSource, RuntimeAPI } from "./types";
import { getAppSettingsBytes, getAppSettingsFiles, storeAppSettingsBytes } from "../appsettings";
import { getLoadBootResourceCallback, setWorkerResourceLoader } from "./assets";
import { locateFile, runtimeMainInteropUrl, runtimeOwnerUrl } from "./bootstrap";
import { loaderCallbacks } from "./callbacks";
import { loaderConfig, mergeLoaderConfig } from "./config";
import { dotnetApi, dotnetBrowserHostExports, dotnetNativeBrowserExports, Module } from "./cross-module";
import { exit, runtimeState } from "./exit";
import { createPromiseCompletionSource } from "./promise-completion-source";
import { createRuntime, initializeLoaderConfig, notifyRuntimeReady } from "./run";
import { attachMainInterop } from "./main-interop";
import type { CallScopedImport, SyncCallScopedImport } from "../main-interop-mailbox";
import { callScopedImportModule, initializeMainInteropMailbox, mainInteropMailboxSize, MainInteropWaitMode } from "../main-interop-mailbox";

type ResourceArgs = Parameters<LoadBootResourceCallback>;
type AppSettingsSnapshot = [string, Uint8Array][];
type WorkerError = { message: string; stack?: string; status?: number };
type ResourceReply =
    | { url?: string }
    | { body: ReadableStream<Uint8Array> | null; init: ResponseInit }
    | { error: WorkerError };
type Request =
    | { type: "download" }
    | { type: "create"; interopPort: MessagePort }
    | { type: "runMain" | "runMainAndExit"; assembly?: string; args?: string[] };
type OwnerCommand = Request | { type: "ping" };
type Reply =
    | { type: "downloaded"; appSettings: AppSettingsSnapshot }
    | { type: "ready"; memory: WebAssembly.Memory; mailbox: number; appSettings: AppSettingsSnapshot }
    | { type: "completed"; exitCode: number }
    | { type: "error"; error: WorkerError };
type Notification =
    | { type: "output"; stream: "out" | "err"; text: string }
    | { type: "progress"; loaded: number; total: number }
    | { type: "resource"; args: ResourceArgs; port: MessagePort }
    | { type: "pong" };
type Init = { config: LoaderConfig; port: MessagePort; customResourceLoader: boolean };
type Session = {
    send(request: Request): Promise<Reply>;
    close(reason: Error): void;
    onClose(callback: (reason: Error) => void): void;
};

const startupTimeoutMs = 60_000;
const ownerProbeIntervalMs = 1_000;
const maxMissedOwnerProbes = 5;
let sessionPromise: Promise<Session> | undefined;
let ready: Promise<void> | undefined;
let download: Promise<void> | undefined;

export function createWorkerRuntime(downloadOnly: boolean): Promise<void> {
    if (!downloadOnly) {
        return ready ??= start();
    }
    if (ready) return ready;
    return download ??= preload();

    async function preload() {
        const session = await getSession();
        const reply = await session.send({ type: "download" });
        if (reply.type !== "downloaded") throw new Error("Unexpected .NET runtime Worker download reply.");
        restoreAppSettings(reply.appSettings);
    }

    async function start() {
        await download;
        const session = await getSession();
        const { port1, port2 } = new MessageChannel();
        try {
            const reply = await session.send({ type: "create", interopPort: port2 });
            if (reply.type !== "ready") throw new Error("Unexpected .NET runtime Worker startup reply.");
            const { memory } = reply;
            if (!(memory.buffer instanceof SharedArrayBuffer)) throw new Error("The .NET runtime Worker did not provide shared Wasm memory.");
            restoreAppSettings(reply.appSettings);
            attachRuntime(session, memory, reply.mailbox, port1);
            runtimeState.dotnetReady = true;
            await notifyRuntimeReady();
        } catch (error) {
            port1.close();
            port2.close();
            session.close(asError(error));
            throw error;
        }
    }
}

function getSession(): Promise<Session> {
    return sessionPromise ??= startOwner();
}

async function startOwner(): Promise<Session> {
    if (!globalThis.crossOriginIsolated || typeof SharedArrayBuffer === "undefined") {
        throw new Error("The multithreaded .NET runtime requires cross-origin isolation.");
    }
    if (typeof Worker === "undefined" || typeof Atomics.waitAsync !== "function") {
        throw new Error("The multithreaded .NET runtime requires module Workers and Atomics.waitAsync.");
    }
    await initializeLoaderConfig();

    const config = createOwnerConfig();
    const resourceLoader = getLoadBootResourceCallback();
    const worker = new Worker(runtimeOwnerUrl, { type: "module", name: ".NET runtime owner" });
    const { port1: port, port2: ownerPort } = new MessageChannel();
    let active: PromiseCompletionSource<Reply> | undefined;
    let failure: Error | undefined;
    let closeInterop: ((reason: Error) => void) | undefined;
    let ownerWatchdog: ReturnType<typeof setInterval> | undefined;
    let missedOwnerProbes = 0;

    function close(reason: Error) {
        if (failure) return;
        failure = reason;
        clearInterval(ownerWatchdog);
        active?.reject(reason);
        closeInterop?.(reason);
        port.close();
        worker.terminate();
    }

    worker.onerror = event => {
        event.preventDefault();
        close(new Error(event.message || "The .NET runtime Worker failed to load or stopped unexpectedly."));
    };
    port.onmessageerror = () => close(new Error("Could not receive a message from the .NET runtime Worker."));
    port.onmessage = ({ data }: MessageEvent<Reply | Notification>) => {
        try {
            switch (data.type) {
                case "output":
                    (data.stream === "out" ? Module.print : Module.printErr)(data.text);
                    break;
                case "progress":
                    loaderCallbacks.downloadResourceProgress?.(data.loaded, data.total);
                    break;
                case "resource":
                    void serveResource(data.port, data.args, resourceLoader).catch(error => close(asError(error)));
                    break;
                case "pong":
                    missedOwnerProbes = 0;
                    break;
                case "error":
                    close(restoreError(data.error));
                    break;
                default:
                    if (!active) throw new Error("Unsolicited response from the .NET runtime Worker.");
                    if (data.type === "ready") {
                        ownerWatchdog ??= setInterval(probeOwner, ownerProbeIntervalMs);
                    }
                    active.resolve(data);
                    break;
            }
        } catch (error) {
            close(asError(error));
        }
    };

    try {
        worker.postMessage({ config, port: ownerPort, customResourceLoader: !!resourceLoader } satisfies Init, [ownerPort]);
    } catch (error) {
        ownerPort.close();
        const failure = new Error("Could not send startup configuration to the .NET runtime Worker.", { cause: error });
        close(failure);
        throw failure;
    }

    function probeOwner() {
        // A terminated Worker need not raise an error. Do not infer death from background timer throttling.
        if (document.hidden) {
            missedOwnerProbes = 0;
        } else if (missedOwnerProbes === maxMissedOwnerProbes) {
            close(new Error("The .NET runtime Worker stopped responding."));
        } else {
            missedOwnerProbes++;
            port.postMessage({ type: "ping" } satisfies OwnerCommand);
        }
    }

    async function send(request: Request): Promise<Reply> {
        if (failure) throw failure;
        if (active) throw new Error("A .NET runtime Worker command is already pending.");
        const completion = active = createPromiseCompletionSource<Reply>();
        const timer = request.type === "create" || request.type === "download"
            ? setTimeout(() => close(new Error("The .NET runtime Worker did not finish starting in time.")), startupTimeoutMs)
            : undefined;
        try {
            port.postMessage(request, request.type === "create" ? [request.interopPort] : []);
            return await completion.promise;
        } finally {
            clearTimeout(timer);
            active = undefined;
        }
    }

    return {
        send, close, onClose(callback) {
            if (failure) callback(failure);
            else closeInterop = callback;
        }
    };
}

function attachRuntime(session: Session, memory: WebAssembly.Memory, mailbox: number, port: MessagePort): void {
    let callScopedImport: CallScopedImport | undefined;
    let syncCallScopedImport: SyncCallScopedImport | undefined;
    const deferManagedCalls = loaderConfig.jsThreadBlockingMode === "PreventSynchronousJSExport";
    const waitMode = loaderConfig.jsThreadBlockingMode === "ThrowWhenBlockingWait" ? MainInteropWaitMode.Throw
        : loaderConfig.jsThreadBlockingMode === "WarnWhenBlockingWait" ? MainInteropWaitMode.Warn
            : loaderConfig.jsThreadBlockingMode === "DangerousAllowBlockingWait" ? MainInteropWaitMode.Dangerous
                : MainInteropWaitMode.Async;
    const interop = attachMainInterop(memory, mailbox, port, () => callScopedImport, () => syncCallScopedImport, deferManagedCalls, waitMode);
    session.onClose(interop.close);
    dotnetApi.INTERNAL.whenPendingManagedCallsStarted = interop.whenPendingManagedCallsStarted;
    function localExit(code: number, reason?: unknown): never {
        session.close(reason instanceof Error ? reason : new Error(`The .NET runtime exited with code ${code}.`));
        exit(code, reason);
        throw new Error("The .NET runtime exited.");
    }
    async function run(type: "runMain" | "runMainAndExit", assembly?: string, args?: string[]): Promise<number> {
        const registrations = interop.whenWindowModulesRegistered();
        if (registrations) await registrations;
        const reply = await session.send({ type, assembly, args });
        if (reply.type !== "completed") throw new Error("Unexpected .NET runtime Worker Main reply.");
        if (type === "runMainAndExit") {
            const reason = Object.assign(new Error(`The .NET runtime exited with code ${reply.exitCode}.`), { status: reply.exitCode });
            try {
                localExit(reply.exitCode, reason);
            } catch (error) {
                if (error !== reason) throw error;
            }
        }
        return reply.exitCode;
    }

    Object.assign(dotnetApi, {
        runMain: (assembly, args) => run("runMain", assembly, args),
        runMainAndExit: (assembly, args) => run("runMainAndExit", assembly, args),
        exit: localExit,
        getAssemblyExports: interop.getAssemblyExports,
        setModuleImports(moduleName, imports: unknown) {
            if (typeof moduleName !== "string" || !moduleName) throw new TypeError("Expected a .NET module import name.");
            if (typeof imports !== "object" || imports === null) throw new TypeError("Expected a .NET module import object.");
            if (moduleName !== callScopedImportModule) {
                interop.registerWindowModule(moduleName, imports);
                return;
            }
            const { invoke, invokeSync } = imports as { invoke?: CallScopedImport; invokeSync?: SyncCallScopedImport };
            if ((typeof invoke !== "function" && typeof invokeSync !== "function")
                || (invoke !== undefined && typeof invoke !== "function")
                || (invokeSync !== undefined && typeof invokeSync !== "function")) {
                throw new TypeError("Expected a typed .NET call-scoped import.");
            }
            callScopedImport = invoke;
            syncCallScopedImport = invokeSync;
        },
        localHeapViewI8: () => new Int8Array(memory.buffer),
        localHeapViewI16: () => new Int16Array(memory.buffer),
        localHeapViewI32: () => new Int32Array(memory.buffer),
        localHeapViewI64Big: () => new BigInt64Array(memory.buffer),
        localHeapViewU8: () => new Uint8Array(memory.buffer),
        localHeapViewU16: () => new Uint16Array(memory.buffer),
        localHeapViewU32: () => new Uint32Array(memory.buffer),
        localHeapViewF32: () => new Float32Array(memory.buffer),
        localHeapViewF64: () => new Float64Array(memory.buffer),
    } satisfies Partial<RuntimeAPI>);
}

const nativeModules = ["jsModuleNative", "jsModuleRuntime", "jsModuleDiagnostics"] as const;

function createOwnerConfig(): LoaderConfig {
    const resources = {
        ...loaderConfig.resources!,
        modulesAfterConfigLoaded: [],
        modulesAfterRuntimeReady: [],
    };
    for (const kind of nativeModules) {
        resources[kind] = resources[kind]?.map(({ moduleExports: _, ...asset }) => asset) ?? [];
    }
    return { ...loaderConfig, resources };
}

export function listenForOwnerStartup(bootConfig: LoaderConfig): void {
    globalThis.addEventListener("message", function onInit(event: MessageEvent<Init>) {
        globalThis.removeEventListener("message", onInit);
        const { config, port, customResourceLoader } = event.data;
        function fail(error: unknown) {
            port.postMessage({ type: "error", error: serializeError(error) } satisfies Reply);
        }
        try {
            for (const kind of nativeModules) {
                for (const asset of config.resources?.[kind] ?? []) {
                    const original: JsAsset | undefined = bootConfig.resources?.[kind]?.find(candidate => candidate.name === asset.name);
                    if (original?.resolvedUrl === asset.resolvedUrl) asset.moduleExports = original?.moduleExports;
                }
            }
            mergeLoaderConfig(config);
            const forward = (stream: "out" | "err", text: string) => port.postMessage({ type: "output", stream, text } satisfies Notification);
            Module.out = text => forward("out", text);
            Module.err = text => forward("err", text);
            loaderCallbacks.downloadResourceProgress = (loaded, total) => port.postMessage({ type: "progress", loaded, total } satisfies Notification);
            if (customResourceLoader) setWorkerResourceLoader((...args) => requestResource(port, args));
            port.onmessageerror = () => fail(new Error("Could not receive a command from the .NET runtime loader."));
            port.onmessage = ({ data }: MessageEvent<OwnerCommand>) => {
                if (data.type === "ping") {
                    port.postMessage({ type: "pong" } satisfies Notification);
                } else {
                    void execute(data).then(result => port.postMessage(result), fail);
                }
            };
        } catch (error) {
            fail(error);
        }
    });
}

async function execute(request: Request): Promise<Reply> {
    switch (request.type) {
        case "download":
        case "create": {
            await createRuntime(request.type === "download");
            const appSettings: AppSettingsSnapshot = getAppSettingsFiles().map(name => [name, getAppSettingsBytes(name)!]);
            if (request.type === "download") return { type: "downloaded", appSettings };
            const ptr = Module._malloc(mainInteropMailboxSize);
            if (!ptr) throw new Error("Could not allocate the .NET JSExport mailbox.");
            const mailbox = Number(ptr) >>> 0;
            const memory = dotnetNativeBrowserExports.getWasmMemory();
            try {
                initializeMainInteropMailbox(memory, mailbox);
                await startMainInterop(mailbox, request.interopPort);
            } catch (error) {
                Module._free(ptr);
                throw error;
            }
            // The Main Worker can still be writing a result when the session is closed.
            // The mailbox is retained until the owner and its pthreads are terminated.
            return { type: "ready", memory, mailbox, appSettings };
        }
        case "runMain":
        case "runMainAndExit":
            return { type: "completed", exitCode: await dotnetApi[request.type](request.assembly, request.args) };
    }
}

function startMainInterop(mailbox: number, port: MessagePort): Promise<void> {
    const asset = loaderConfig.resources!.jsModuleRuntime[0];
    const runtimeUrl = asset.resolvedUrl ?? (asset.name && locateFile(asset.name, true));
    if (!runtimeUrl) throw new Error("The .NET runtime JavaScript module has no URL for managed Main interop.");
    return dotnetBrowserHostExports.startMainInterop(mailbox, runtimeMainInteropUrl, runtimeUrl, port);
}

function restoreAppSettings(settings: AppSettingsSnapshot) {
    for (const [name, bytes] of settings) storeAppSettingsBytes(name, bytes);
}

async function serveResource(port: MessagePort, args: ResourceArgs, loader?: LoadBootResourceCallback): Promise<void> {
    try {
        const result = await loader?.(...args);
        if (typeof result === "string") {
            const url = new URL(result, globalThis.document?.baseURI ?? globalThis.location.href).href;
            port.postMessage({ url } satisfies ResourceReply);
        } else if (result instanceof Response) {
            const init = { status: result.status, statusText: result.statusText, headers: Array.from(result.headers) };
            port.postMessage({ body: result.body, init } satisfies ResourceReply, result.body ? [result.body] : []);
        } else if (result == null) {
            port.postMessage({} satisfies ResourceReply);
        } else {
            throw new Error("The .NET runtime Worker resource loader must return a URL or Response, not a loaded module.");
        }
    } catch (error) {
        port.postMessage({ error: serializeError(error) } satisfies ResourceReply);
    } finally {
        port.close();
    }
}

async function requestResource(owner: MessagePort, args: ResourceArgs): Promise<string | Response | undefined> {
    const { port1, port2 } = new MessageChannel();
    const completion = createPromiseCompletionSource<ResourceReply>();
    port1.onmessage = ({ data }: MessageEvent<ResourceReply>) => completion.resolve(data);
    port1.onmessageerror = () => completion.reject(new Error("Could not receive a resource from the .NET runtime loader."));
    try {
        owner.postMessage({ type: "resource", args, port: port2 } satisfies Notification, [port2]);
        const reply = await completion.promise;
        if ("error" in reply) throw restoreError(reply.error);
        return "init" in reply ? new Response(reply.body, reply.init) : reply.url;
    } finally {
        port1.close();
    }
}

function asError(reason: unknown): Error {
    return reason instanceof Error ? reason : new Error(String(reason));
}

function serializeError(reason: unknown): WorkerError {
    const error = asError(reason);
    return {
        message: error.message,
        stack: error.stack,
        status: "status" in error && typeof error.status === "number" ? error.status : undefined,
    };
}

function restoreError(error: WorkerError): Error {
    return Object.assign(new Error(error.message), error);
}
