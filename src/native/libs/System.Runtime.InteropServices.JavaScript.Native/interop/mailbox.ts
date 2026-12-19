// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// JS realm side of the cross-thread interop transport, see interop_mailbox.c.
// With threads, managed code never runs on a thread with a JS realm. A realm is either the UI thread,
// paired with the main managed thread, or a JSWebWorker realm pthread, paired with the JSWebWorker managed thread:
// - managed threads send JSImport calls to the realm mailbox and wait for completion;
// - the realm sends JSExport, delegate and stack-trace calls to the managed thread that is
//   blocked on the realm (if any) or to its paired managed thread, and waits;
// - promise completions and releases of JS-owned objects go to the completion thread.
// The realm never blocks its event loop when idle: it waits for its doorbell with Atomics.waitAsync.
// The UI cannot block at all, so it spins while it waits for a managed thread.

import BuildConfiguration from "consts:configuration";

import type { CSFnHandle, GCHandle, JSFnHandle, JSFunctionSignature, JSHandle, JSMarshalerArguments, LoaderConfigInternal } from "./types";

import { dotnetApi, dotnetBrowserUtilsExports, dotnetInteropJSExports, dotnetLogger, dotnetNativeBrowserExports, Module } from "./cross-module";
import { bindJSImportST, invokeJSFunction, invokeJSImportBySignature, invokeJSImportST } from "./invoke-js";
import { forceDisposeProxies, releaseCSOwnedObject } from "./gc-handles";
import { resolveOrRejectPromise } from "./marshal-to-js";
import { jsInteropState, setReceiverShouldFree } from "./marshal";
import { cancelPromise } from "./cancelable-promise";
import { abortInteropTimers } from "./scheduling";
import { JavaScriptMarshalerArgSize } from "./types";

// Keep in sync with interop_mailbox.c.
const enum JSInteropOp {
    BindJSImport = 1,
    InvokeJSImport = 2,
    InvokeJSFunction = 3,
    ReleaseCSOwnedObject = 4,
    ResolveOrRejectPromise = 5,
    CancelPromise = 6,
    InvokeJSImportBySignature = 7,
    InstallRealm = 8,
    UninstallRealm = 9,
    CallJSExport = 16,
    CallDelegate = 17,
    GetManagedStackTrace = 18,
    BindAssemblyExports = 19,
    CompleteTask = 20,
    ReleaseJSOwnedObject = 21,
    PumpSyncContext = 22,
    StopDispatcher = 23,
}

const enum JSInteropFlags {
    Sync = 1,
    FreeRequest = 2,
    FreeArg1 = 4,
}

const enum JSInteropRequestOffsets {
    Next = 0,
    Op = 4,
    Flags = 8,
    Caller = 12,
    Done = 16,
    Arg0 = 20,
    Arg1 = 24,
    Result = 28,
    Size = 32,
}

// Keep in sync with interop_mailbox.c.
const MailboxClosed = 1;
const ResultClosed = -0x80000000;

const CompleteTaskFrameSize = 5;
const SpinWarningMs = 3000;
// A realm worker can block, but it wakes up periodically to report a stall.
const RealmWaitMs = 50;
// Loaded workers kept ready for threads that start while the UI spins, see reservePthreadWorkers.
const PthreadWorkerReserve = 4;

// Keep in sync with JSHostImplementation.JSThreadBlockingMode.
const enum JSThreadBlockingMode {
    PreventSynchronousJSExport = 0,
    ThrowWhenBlockingWait = 1,
    WarnWhenBlockingWait = 2,
    DangerousAllowBlockingWait = 100,
}

// The mailbox of this realm, the UI or a JSWebWorker realm.
let ownMailbox = 0;
// The managed thread paired with this realm: the main managed thread or the JSWebWorker thread.
let pairedMailbox = 0;
let completionMailbox = 0;
let isStarted = false;
let isRealm = false;
let isStopping = false;
let threadBlockingMode = JSThreadBlockingMode.PreventSynchronousJSExport;

let heapBuffer: ArrayBufferLike | undefined;
let heap: Int32Array;
let heapU8: Uint8Array;

// Mailboxes of the managed threads blocked in a sync call that the UI is currently executing.
// A nested JSExport runs on the innermost of them, which is waiting for the UI and services it.
const syncCallers: number[] = [];
// Async requests taken while spinning; they run when the UI returns to its event loop.
let deferred: number[] = [];

// The memory can grow on any thread; refresh the views when the buffer changes.
function heap32(): Int32Array {
    const buffer = dotnetNativeBrowserExports.getWasmMemory().buffer;
    if (buffer !== heapBuffer) {
        heapBuffer = buffer;
        heap = new Int32Array(buffer);
        heapU8 = new Uint8Array(buffer);
    }
    return heap;
}

function ring(mailbox: number): void {
    const h = heap32();
    Atomics.add(h, mailbox >>> 2, 1);
    Atomics.notify(h, mailbox >>> 2);
}

// Returns false when the target mailbox is closed, see close_mailbox in interop_mailbox.c.
function push(mailbox: number, request: number): boolean {
    const h = heap32();
    const head = (mailbox + 4) >>> 2;
    for (; ;) {
        const old = Atomics.load(h, head);
        if (old === MailboxClosed) {
            return false;
        }
        h[(request + JSInteropRequestOffsets.Next) >>> 2] = old;
        if (Atomics.compareExchange(h, head, old, request) === old) {
            break;
        }
    }
    ring(mailbox);
    return true;
}

// Takes all pending requests in FIFO order.
function takeAll(mailbox: number): number[] {
    const h = heap32();
    let lifo = Atomics.exchange(h, (mailbox + 4) >>> 2, 0);
    const requests: number[] = [];
    while (lifo) {
        requests.push(lifo);
        lifo = h[(lifo + JSInteropRequestOffsets.Next) >>> 2];
    }
    return requests.reverse();
}

function complete(request: number, result: number): void {
    const h = heap32();
    if (h[(request + JSInteropRequestOffsets.Flags) >>> 2] & JSInteropFlags.FreeRequest) {
        Module._free(request as any);
        return;
    }
    const caller = h[(request + JSInteropRequestOffsets.Caller) >>> 2];
    h[(request + JSInteropRequestOffsets.Result) >>> 2] = result;
    Atomics.store(h, (request + JSInteropRequestOffsets.Done) >>> 2, 1);
    Atomics.notify(h, (request + JSInteropRequestOffsets.Done) >>> 2);
    if (caller) {
        ring(caller);
    }
}

function handleRequest(request: number): void {
    const h = heap32();
    const op = h[(request + JSInteropRequestOffsets.Op) >>> 2];
    const flags = h[(request + JSInteropRequestOffsets.Flags) >>> 2];
    const caller = h[(request + JSInteropRequestOffsets.Caller) >>> 2];
    const arg0 = h[(request + JSInteropRequestOffsets.Arg0) >>> 2];
    const arg1 = h[(request + JSInteropRequestOffsets.Arg1) >>> 2];
    const isSync = (flags & JSInteropFlags.Sync) !== 0 && caller !== 0;
    let result = 0;
    if (isSync) {
        syncCallers.push(caller);
    }
    try {
        switch (op) {
            case JSInteropOp.BindJSImport:
                result = bindJSImportST(arg0 as any as JSFunctionSignature) as any as number;
                break;
            case JSInteropOp.InvokeJSImport:
                invokeJSImportST(arg0 as any as JSFnHandle, arg1 as any as JSMarshalerArguments);
                break;
            case JSInteropOp.InvokeJSFunction:
                invokeJSFunction(arg0 as any as JSHandle, arg1 as any as JSMarshalerArguments);
                break;
            case JSInteropOp.ReleaseCSOwnedObject:
                releaseCSOwnedObject(arg0 as any as JSHandle, arg1);
                break;
            case JSInteropOp.ResolveOrRejectPromise:
                resolveOrRejectPromise(arg1 as any as JSMarshalerArguments);
                break;
            case JSInteropOp.CancelPromise:
                cancelPromise(arg0 as any as GCHandle);
                break;
            case JSInteropOp.InvokeJSImportBySignature:
                invokeJSImportBySignature(arg0 as any as JSFunctionSignature, arg1 as any as JSMarshalerArguments);
                break;
            case JSInteropOp.InstallRealm:
                jsInteropState.proxyGCHandle = arg0 as any as GCHandle;
                break;
            case JSInteropOp.UninstallRealm:
                uninstallRealm();
                break;
            default:
                throw new Error(`Unexpected interop operation ${op}`);
        }
    } catch (error) {
        // The marshalers report expected exceptions in the arguments buffer; anything else is a bug.
        dotnetLogger.error(`Interop operation ${op} failed on the ${isRealm ? "JSWebWorker" : "UI"} thread`, error);
    } finally {
        if (isSync) {
            syncCallers.pop();
        }
        complete(request, result);
    }
}

function uninstallRealm(): void {
    forceDisposeProxies(true, false);
    abortInteropTimers();
    jsInteropState.proxyGCHandle = undefined;
    if (isRealm) {
        isStopping = true;
    }
}

// Sync request from the realm to a managed thread, servicing sync requests addressed to this realm
// (nested JSImports from any managed thread) while it waits. The UI cannot block, so it spins and also
// services Emscripten's proxied calls, which still include file I/O until WASMFS.
function callManagedSync(target: number, op: JSInteropOp, arg0: number, arg1: number): void {
    const request = Module._malloc(JSInteropRequestOffsets.Size) as any as number;
    heap32();
    heapU8.fill(0, request, request + JSInteropRequestOffsets.Size);
    heap[(request + JSInteropRequestOffsets.Op) >>> 2] = op;
    heap[(request + JSInteropRequestOffsets.Flags) >>> 2] = JSInteropFlags.Sync;
    heap[(request + JSInteropRequestOffsets.Caller) >>> 2] = ownMailbox;
    heap[(request + JSInteropRequestOffsets.Arg0) >>> 2] = arg0;
    heap[(request + JSInteropRequestOffsets.Arg1) >>> 2] = arg1;
    if (!push(target, request)) {
        Module._free(request as any);
        throwStopped();
    }

    const doneIndex = (request + JSInteropRequestOffsets.Done) >>> 2;
    const start = globalThis.performance.now();
    let reported = false;
    while (Atomics.load(heap32(), doneIndex) === 0) {
        const seen = Atomics.load(heap32(), ownMailbox >>> 2);
        for (const pending of takeAll(ownMailbox)) {
            if (heap32()[(pending + JSInteropRequestOffsets.Flags) >>> 2] & JSInteropFlags.Sync) {
                handleRequest(pending);
            } else {
                deferred.push(pending);
            }
        }
        if (isRealm) {
            if (Atomics.load(heap32(), doneIndex) === 0) {
                Atomics.wait(heap32(), ownMailbox >>> 2, seen, RealmWaitMs);
            }
        } else {
            dotnetInteropJSExports.emscripten_main_thread_process_queued_calls();
            (Atomics as any).pause?.();
        }
        if (!reported && globalThis.performance.now() - start > SpinWarningMs) {
            reported = true;
            dotnetLogger.warn(isRealm
                ? `The JSWebWorker thread has been blocked for ${SpinWarningMs} ms by a synchronous call (operation ${op}) to a managed thread.`
                : `The UI thread has been blocked for ${SpinWarningMs} ms by a synchronous call (operation ${op}) to a managed thread. A blocking wait on the main managed thread or a JSExport waiting for a UI promise can deadlock the UI.`);
        }
    }
    const result = heap32()[(request + JSInteropRequestOffsets.Result) >>> 2];
    Module._free(request as any);
    if (result === ResultClosed) {
        throwStopped();
    }
}

function throwStopped(): never {
    throw new Error("The managed thread of this JS realm has stopped.");
}

function exportTarget(): number {
    return syncCallers.length > 0 ? syncCallers[syncCallers.length - 1] : pairedMailbox;
}

// The arguments live on the UI stack, so the frame is copied and freed by the completion thread.
function postCompletion(op: JSInteropOp, args: JSMarshalerArguments, frameSize: number): void {
    postCopy(completionMailbox, op, 0, args, frameSize);
}

function postCopy(target: number, op: JSInteropOp, arg0: number, args: JSMarshalerArguments, frameSize: number): void {
    const bytes = frameSize * JavaScriptMarshalerArgSize;
    const frame = Module._malloc(bytes) as any as number;
    const request = Module._malloc(JSInteropRequestOffsets.Size) as any as number;
    heap32();
    heapU8.copyWithin(frame, args as any as number, (args as any as number) + bytes);
    heapU8.fill(0, request, request + JSInteropRequestOffsets.Size);
    heap[(request + JSInteropRequestOffsets.Op) >>> 2] = op;
    heap[(request + JSInteropRequestOffsets.Flags) >>> 2] = JSInteropFlags.FreeRequest | JSInteropFlags.FreeArg1;
    heap[(request + JSInteropRequestOffsets.Arg0) >>> 2] = arg0;
    heap[(request + JSInteropRequestOffsets.Arg1) >>> 2] = frame;
    if (!push(target, request)) {
        // the managed thread has stopped, so has the work this request was for
        Module._free(frame as any);
        Module._free(request as any);
    }
}

// Task and DiscardNoWait JSExports don't block the UI, like on Mono: the call is posted and the pre-created
// promise is resolved later by managed code. Returns false without threads, where the call is synchronous.
export function tryPostJSExport(methodHandle: CSFnHandle, args: JSMarshalerArguments, frameSize: number): boolean {
    if (!isStarted) {
        return false;
    }
    // tells managed code that nobody reads the arguments after the call, see JavaScriptExports.CallJSExport
    setReceiverShouldFree(args);
    postCopy(exportTarget(), JSInteropOp.CallJSExport, methodHandle as any as number, args, frameSize);
    return true;
}

// JSThreadBlockingMode.PreventSynchronousJSExport: the UI must not wait for synchronous JSExports and delegates.
// A JSWebWorker realm can block, so it always allows them.
export function assertSynchronousJSExportAllowed(): void {
    if (isStarted && !isRealm && threadBlockingMode === JSThreadBlockingMode.PreventSynchronousJSExport) {
        throw new Error("Cannot call synchronous C# methods.");
    }
}

// With threads, fetch and WebSocket run in the realm of a JSWebWorker or in the networking realm, never on the UI thread,
// see JSProxyContext.SealJSImportCapturing.
export function assertNotNetworkingOnUI(): void {
    if (BuildConfiguration === "Debug" && isStarted && !isRealm) {
        throw new Error("HTTP and WebSocket must not run on the UI thread with threads enabled.");
    }
}

function getThreadBlockingMode(): JSThreadBlockingMode {
    const config = dotnetApi.getConfig() as LoaderConfigInternal;
    switch (config.jsThreadBlockingMode) {
        case undefined:
            // Debug builds warn about blocking waits instead of failing synchronous calls.
            return config.debugLevel !== undefined && config.debugLevel !== 0
                ? JSThreadBlockingMode.WarnWhenBlockingWait
                : JSThreadBlockingMode.PreventSynchronousJSExport;
        case "PreventSynchronousJSExport":
            return JSThreadBlockingMode.PreventSynchronousJSExport;
        case "ThrowWhenBlockingWait":
            return JSThreadBlockingMode.ThrowWhenBlockingWait;
        case "WarnWhenBlockingWait":
            return JSThreadBlockingMode.WarnWhenBlockingWait;
        case "DangerousAllowBlockingWait":
            return JSThreadBlockingMode.DangerousAllowBlockingWait;
        default:
            throw new Error(`Invalid jsThreadBlockingMode '${config.jsThreadBlockingMode}'.`);
    }
}

async function runIdleLoop(): Promise<void> {
    while (!isStopping) {
        const doorbell = ownMailbox >>> 2;
        const seen = Atomics.load(heap32(), doorbell);
        const pending = deferred;
        deferred = [];
        for (const request of pending) {
            handleRequest(request);
        }
        for (const request of takeAll(ownMailbox)) {
            handleRequest(request);
        }
        if (isStopping) {
            break;
        }
        if (Atomics.load(heap32(), doorbell) !== seen) {
            continue;
        }
        if (typeof Atomics.waitAsync === "function") {
            const wait = Atomics.waitAsync(heap32(), doorbell, seen);
            if (wait.async) {
                await wait.value;
            }
        } else {
            await new Promise((resolve) => globalThis.setTimeout(resolve, 1));
        }
    }
}

function installOverrides(): void {
    dotnetInteropJSExports.SystemInteropJS_CallJSExport = (methodHandle: CSFnHandle, args: JSMarshalerArguments) =>
        callManagedSync(exportTarget(), JSInteropOp.CallJSExport, methodHandle as any as number, args as any as number);
    dotnetInteropJSExports.SystemInteropJS_CallDelegate = (args: JSMarshalerArguments) =>
        callManagedSync(exportTarget(), JSInteropOp.CallDelegate, 0, args as any as number);
    dotnetInteropJSExports.SystemInteropJS_GetManagedStackTrace = (args: JSMarshalerArguments) =>
        callManagedSync(exportTarget(), JSInteropOp.GetManagedStackTrace, 0, args as any as number);
    dotnetInteropJSExports.SystemInteropJS_BindAssemblyExports = (args: JSMarshalerArguments) =>
        callManagedSync(exportTarget(), JSInteropOp.BindAssemblyExports, 0, args as any as number);
    dotnetInteropJSExports.SystemInteropJS_CompleteTask = (args: JSMarshalerArguments) =>
        postCompletion(JSInteropOp.CompleteTask, args, CompleteTaskFrameSize);
    // Must stay synchronous: the caller frees the GCVHandle right after the call returns.
    dotnetInteropJSExports.SystemInteropJS_ReleaseJSOwnedObjectByGCHandle = (args: JSMarshalerArguments) =>
        callManagedSync(completionMailbox, JSInteropOp.ReleaseJSOwnedObject, 0, args as any as number);
}

// Called once the Wasm instance is ready, before the main managed thread starts.
export function startInteropMailbox(): void {
    if (isStarted) {
        return;
    }
    isStarted = true;
    threadBlockingMode = getThreadBlockingMode();
    dotnetInteropJSExports.reservePthreadWorkers(PthreadWorkerReserve);
    const mailboxes = Module._malloc(3 * 4) as any as number;
    // dotnet.runtime.js is loaded again by JSWebWorker realms; the native side takes ownership of the string.
    const runtimeUrl = dotnetBrowserUtilsExports.stringToUTF8Ptr(import.meta.url);
    dotnetInteropJSExports.SystemInteropJS_InitializeMailboxes(mailboxes as any, threadBlockingMode, runtimeUrl);
    const h = heap32();
    ownMailbox = h[mailboxes >>> 2];
    pairedMailbox = h[(mailboxes >>> 2) + 1];
    completionMailbox = h[(mailboxes >>> 2) + 2];
    Module._free(mailboxes as any);

    installOverrides();
    runIdleLoop();
}

// Runs the mailbox of a JSWebWorker realm pthread until UNINSTALL_REALM, then exits the pthread.
// The worker may be reused for another realm later, so the module state is reset.
export async function startRealmMailbox(realm: number, managed: number, completion: number, blockingMode: number): Promise<void> {
    isStarted = true;
    isRealm = true;
    isStopping = false;
    ownMailbox = realm;
    pairedMailbox = managed;
    completionMailbox = completion;
    threadBlockingMode = blockingMode;
    syncCallers.length = 0;
    deferred = [];
    installOverrides();
    try {
        await runIdleLoop();
    } catch (error) {
        dotnetLogger.error("JSWebWorker realm failed", error);
    }
    isStarted = false;
    try {
        dotnetInteropJSExports.SystemInteropJS_ExitRealm();
    } catch (error) {
        // pthread_exit unwinds the JS stack
        if (error !== "unwind") {
            throw error;
        }
    }
}
