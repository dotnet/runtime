// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// UI realm side of the cross-thread interop transport, see interop_mailbox.c.
// With threads, managed code never runs on the UI thread:
// - managed threads post JSImport calls to the UI mailbox and wait for completion;
// - the UI posts JSExport, delegate and stack-trace calls to the managed thread that is
//   blocked on the UI (if any) or to the main managed thread, and spin-waits;
// - promise completions and releases of JS-owned objects go to the completion thread.
// The UI never blocks its event loop: when idle it waits for its doorbell with Atomics.waitAsync.

import type { CSFnHandle, GCHandle, JSFnHandle, JSFunctionSignature, JSHandle, JSMarshalerArguments, LoaderConfigInternal } from "./types";

import { dotnetApi, dotnetInteropJSExports, dotnetLogger, dotnetNativeBrowserExports, Module } from "./cross-module";
import { bindJSImportST, invokeJSFunction, invokeJSImportST } from "./invoke-js";
import { releaseCSOwnedObject } from "./gc-handles";
import { resolveOrRejectPromise } from "./marshal-to-js";
import { setReceiverShouldFree } from "./marshal";
import { cancelPromise } from "./cancelable-promise";
import { JavaScriptMarshalerArgSize } from "./types";

// Keep in sync with interop_mailbox.c.
const enum JSInteropOp {
    BindJSImport = 1,
    InvokeJSImport = 2,
    InvokeJSFunction = 3,
    ReleaseCSOwnedObject = 4,
    ResolveOrRejectPromise = 5,
    CancelPromise = 6,
    CallJSExport = 16,
    CallDelegate = 17,
    GetManagedStackTrace = 18,
    BindAssemblyExports = 19,
    CompleteTask = 20,
    ReleaseJSOwnedObject = 21,
    PumpMainSyncContext = 22,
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

const CompleteTaskFrameSize = 5;
const SpinWarningMs = 3000;
// Loaded workers kept ready for threads that start while the UI spins, see reservePthreadWorkers.
const PthreadWorkerReserve = 4;

// Keep in sync with JSHostImplementation.JSThreadBlockingMode.
const enum JSThreadBlockingMode {
    PreventSynchronousJSExport = 0,
    ThrowWhenBlockingWait = 1,
    WarnWhenBlockingWait = 2,
    DangerousAllowBlockingWait = 100,
}

let uiMailbox = 0;
let mainMailbox = 0;
let completionMailbox = 0;
let isStarted = false;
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

function push(mailbox: number, request: number): void {
    const h = heap32();
    const head = (mailbox + 4) >>> 2;
    for (; ;) {
        const old = Atomics.load(h, head);
        h[(request + JSInteropRequestOffsets.Next) >>> 2] = old;
        if (Atomics.compareExchange(h, head, old, request) === old) {
            break;
        }
    }
    ring(mailbox);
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
            default:
                throw new Error(`Unexpected interop operation ${op}`);
        }
    } catch (error) {
        // The marshalers report expected exceptions in the arguments buffer; anything else is a bug.
        dotnetLogger.error(`Interop operation ${op} failed on the UI thread`, error);
    } finally {
        if (isSync) {
            syncCallers.pop();
        }
        complete(request, result);
    }
}

// Sync request from the UI to a managed thread. The UI cannot block, so it spins, servicing sync
// requests addressed to the UI (nested JSImports from any managed thread) and Emscripten's
// proxied calls, which still include file I/O until WASMFS.
function callManagedSync(target: number, op: JSInteropOp, arg0: number, arg1: number): void {
    const request = Module._malloc(JSInteropRequestOffsets.Size) as any as number;
    heap32();
    heapU8.fill(0, request, request + JSInteropRequestOffsets.Size);
    heap[(request + JSInteropRequestOffsets.Op) >>> 2] = op;
    heap[(request + JSInteropRequestOffsets.Flags) >>> 2] = JSInteropFlags.Sync;
    heap[(request + JSInteropRequestOffsets.Caller) >>> 2] = uiMailbox;
    heap[(request + JSInteropRequestOffsets.Arg0) >>> 2] = arg0;
    heap[(request + JSInteropRequestOffsets.Arg1) >>> 2] = arg1;
    push(target, request);

    const doneIndex = (request + JSInteropRequestOffsets.Done) >>> 2;
    const start = globalThis.performance.now();
    let reported = false;
    while (Atomics.load(heap32(), doneIndex) === 0) {
        for (const pending of takeAll(uiMailbox)) {
            if (heap32()[(pending + JSInteropRequestOffsets.Flags) >>> 2] & JSInteropFlags.Sync) {
                handleRequest(pending);
            } else {
                deferred.push(pending);
            }
        }
        dotnetInteropJSExports.emscripten_main_thread_process_queued_calls();
        (Atomics as any).pause?.();
        if (!reported && globalThis.performance.now() - start > SpinWarningMs) {
            reported = true;
            dotnetLogger.warn(`The UI thread has been blocked for ${SpinWarningMs} ms by a synchronous call (operation ${op}) to a managed thread. A blocking wait on the main managed thread or a JSExport waiting for a UI promise can deadlock the UI.`);
        }
    }
    Module._free(request as any);
}

function exportTarget(): number {
    return syncCallers.length > 0 ? syncCallers[syncCallers.length - 1] : mainMailbox;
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
    push(target, request);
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
export function assertSynchronousJSExportAllowed(): void {
    if (isStarted && threadBlockingMode === JSThreadBlockingMode.PreventSynchronousJSExport) {
        throw new Error("Cannot call synchronous C# methods.");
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
    for (; ;) {
        const doorbell = uiMailbox >>> 2;
        const seen = Atomics.load(heap32(), doorbell);
        const pending = deferred;
        deferred = [];
        for (const request of pending) {
            handleRequest(request);
        }
        for (const request of takeAll(uiMailbox)) {
            handleRequest(request);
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

// Called once the Wasm instance is ready, before the main managed thread starts.
export function startInteropMailbox(): void {
    if (isStarted) {
        return;
    }
    isStarted = true;
    threadBlockingMode = getThreadBlockingMode();
    dotnetInteropJSExports.reservePthreadWorkers(PthreadWorkerReserve);
    const mailboxes = Module._malloc(3 * 4) as any as number;
    dotnetInteropJSExports.SystemInteropJS_InitializeMailboxes(mailboxes as any, threadBlockingMode);
    const h = heap32();
    uiMailbox = h[mailboxes >>> 2];
    mainMailbox = h[(mailboxes >>> 2) + 1];
    completionMailbox = h[(mailboxes >>> 2) + 2];
    Module._free(mailboxes as any);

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

    runIdleLoop();
}
