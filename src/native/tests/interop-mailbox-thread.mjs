// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Shared heap for the mailbox tests and the managed-thread side of the transport. The managed side
// mirrors libs/System.Runtime.InteropServices.JavaScript.Native/interop_mailbox.c; keep them in sync.

import { isMainThread, parentPort, threadId, workerData } from "node:worker_threads";

export const Op = {
    BindJSImport: 1,
    InvokeJSImport: 2,
    InvokeJSFunction: 3,
    ReleaseCSOwnedObject: 4,
    ResolveOrRejectPromise: 5,
    CancelPromise: 6,
    CallJSExport: 16,
    CallDelegate: 17,
    GetManagedStackTrace: 18,
    BindAssemblyExports: 19,
    CompleteTask: 20,
    ReleaseJSOwnedObject: 21,
    PumpMainSyncContext: 22,
};

export const Flags = { Sync: 1, FreeRequest: 2, FreeArg1: 4 };

export const Offsets = { Next: 0, Op: 4, Flags: 8, Caller: 12, Done: 16, Arg0: 20, Arg1: 24, Result: 28, Size: 32 };

// JSExport method handles understood by the main managed thread below.
export const Method = {
    Echo: 1,
    NestedImport: 2,
    RecordThread: 3,
    PostThenImport: 4,
    Posted: 5,
};

// JSImport function handles the tests implement on the UI.
export const Import = {
    Double: 7,
    CallRecordThread: 77,
    Mark: 78,
};

const MallocCount = 1;
const FreeCount = 2;
const BadFreeCount = 3;
const HeapStart = 64;
const BlockHeader = 8;
const Allocated = 1;
const Freed = 2;

// Bump allocator in shared memory, so frees on any thread can be checked for leaks and double frees.
export class SharedHeap {
    constructor(memory, init = false) {
        this.memory = memory;
        if (init) {
            Atomics.store(this.i32(), 0, HeapStart);
        }
    }

    i32() {
        return new Int32Array(this.memory.buffer);
    }

    malloc(size) {
        const bytes = (BlockHeader + size + 7) & ~7;
        const h = this.i32();
        const block = Atomics.add(h, 0, bytes);
        if (block + bytes > this.memory.buffer.byteLength) {
            throw new Error("SharedHeap: out of memory");
        }
        h[block >>> 2] = size;
        Atomics.store(h, (block >>> 2) + 1, Allocated);
        Atomics.add(h, MallocCount, 1);
        return block + BlockHeader;
    }

    calloc(size) {
        const ptr = this.malloc(size);
        new Uint8Array(this.memory.buffer).fill(0, ptr, ptr + size);
        return ptr;
    }

    free(ptr) {
        const h = this.i32();
        if (Atomics.compareExchange(h, ((ptr - BlockHeader) >>> 2) + 1, Allocated, Freed) !== Allocated) {
            Atomics.add(h, BadFreeCount, 1);
            return;
        }
        Atomics.add(h, FreeCount, 1);
    }

    isFreed(ptr) {
        return Atomics.load(this.i32(), ((ptr - BlockHeader) >>> 2) + 1) === Freed;
    }

    stats() {
        const h = this.i32();
        return { mallocs: Atomics.load(h, MallocCount), frees: Atomics.load(h, FreeCount), badFrees: Atomics.load(h, BadFreeCount) };
    }

    // A mailbox is { doorbell, head }.
    createMailbox() {
        return this.calloc(8);
    }
}

export class ManagedThread {
    constructor(heap, uiMailbox, mailbox) {
        this.heap = heap;
        this.uiMailbox = uiMailbox;
        this.mailbox = mailbox;
    }

    ring(mailbox) {
        const h = this.heap.i32();
        Atomics.add(h, mailbox >>> 2, 1);
        Atomics.notify(h, mailbox >>> 2);
    }

    push(mailbox, request) {
        const h = this.heap.i32();
        const head = (mailbox + 4) >>> 2;
        for (; ;) {
            const old = Atomics.load(h, head);
            h[(request + Offsets.Next) >>> 2] = old;
            if (Atomics.compareExchange(h, head, old, request) === old) {
                break;
            }
        }
        this.ring(mailbox);
    }

    takeAll(mailbox) {
        const h = this.heap.i32();
        let lifo = Atomics.exchange(h, (mailbox + 4) >>> 2, 0);
        const requests = [];
        while (lifo) {
            requests.push(lifo);
            lifo = h[(lifo + Offsets.Next) >>> 2];
        }
        return requests.reverse();
    }

    complete(request, result) {
        const h = this.heap.i32();
        const flags = h[(request + Offsets.Flags) >>> 2];
        const caller = h[(request + Offsets.Caller) >>> 2];
        if (flags & Flags.FreeArg1) {
            this.heap.free(h[(request + Offsets.Arg1) >>> 2]);
        }
        if (flags & Flags.FreeRequest) {
            this.heap.free(request);
        } else {
            h[(request + Offsets.Result) >>> 2] = result;
            Atomics.store(h, (request + Offsets.Done) >>> 2, 1);
            Atomics.notify(h, (request + Offsets.Done) >>> 2);
        }
        if (caller) {
            this.ring(caller);
        }
    }

    handle(request) {
        this.complete(request, this.onRequest(request));
    }

    createRequest(op, flags, caller, arg0, arg1) {
        const request = this.heap.calloc(Offsets.Size);
        const h = this.heap.i32();
        h[(request + Offsets.Op) >>> 2] = op;
        h[(request + Offsets.Flags) >>> 2] = flags;
        h[(request + Offsets.Caller) >>> 2] = caller;
        h[(request + Offsets.Arg0) >>> 2] = arg0;
        h[(request + Offsets.Arg1) >>> 2] = arg1;
        return request;
    }

    // SystemInteropJS_PostToUI
    postToUI(op, arg0, arg1) {
        this.push(this.uiMailbox, this.createRequest(op, Flags.FreeRequest, 0, arg0, arg1));
    }

    // SystemInteropJS_DispatchToUI: services sync requests to this thread while waiting, defers the others.
    dispatchToUI(op, arg0, arg1) {
        const request = this.createRequest(op, Flags.Sync, this.mailbox, arg0, arg1);
        this.push(this.uiMailbox, request);
        const deferred = [];
        const doneIndex = (request + Offsets.Done) >>> 2;
        for (; ;) {
            const seen = Atomics.load(this.heap.i32(), this.mailbox >>> 2);
            if (Atomics.load(this.heap.i32(), doneIndex)) {
                break;
            }
            for (const pending of this.takeAll(this.mailbox)) {
                if (this.heap.i32()[(pending + Offsets.Flags) >>> 2] & Flags.Sync) {
                    this.handle(pending);
                } else {
                    deferred.push(pending);
                }
            }
            if (Atomics.load(this.heap.i32(), doneIndex)) {
                break;
            }
            Atomics.wait(this.heap.i32(), this.mailbox >>> 2, seen);
        }
        for (const pending of deferred) {
            this.handle(pending);
        }
        const result = this.heap.i32()[(request + Offsets.Result) >>> 2];
        this.heap.free(request);
        return result;
    }

    // run_dispatcher; never returns.
    run() {
        for (; ;) {
            const seen = Atomics.load(this.heap.i32(), this.mailbox >>> 2);
            for (const pending of this.takeAll(this.mailbox)) {
                this.handle(pending);
            }
            Atomics.wait(this.heap.i32(), this.mailbox >>> 2, seen);
        }
    }
}

// The main managed thread and completion thread behavior the tests rely on.
function onRequest(thread, request) {
    const h = thread.heap.i32();
    const op = h[(request + Offsets.Op) >>> 2];
    const arg0 = h[(request + Offsets.Arg0) >>> 2];
    const args = h[(request + Offsets.Arg1) >>> 2];
    const report = {
        op,
        arg0,
        flags: h[(request + Offsets.Flags) >>> 2],
        caller: h[(request + Offsets.Caller) >>> 2],
        threadId,
    };
    switch (op) {
        case Op.CallJSExport:
            switch (arg0) {
                case Method.Echo:
                    h[(args >>> 2) + 1] = h[args >>> 2] + 1;
                    break;
                case Method.NestedImport:
                    thread.dispatchToUI(Op.InvokeJSImport, Import.CallRecordThread, args);
                    break;
                case Method.RecordThread:
                    h[(args >>> 2) + 2] = threadId;
                    break;
                case Method.PostThenImport:
                    thread.postToUI(Op.ReleaseCSOwnedObject, 99, 0);
                    thread.dispatchToUI(Op.InvokeJSImport, Import.Mark, args);
                    break;
                case Method.Posted:
                    report.value = h[args >>> 2];
                    report.args = args;
                    break;
                default:
                    throw new Error(`Unexpected method ${arg0}`);
            }
            break;
        case Op.CompleteTask:
            report.value = h[args >>> 2];
            report.args = args;
            break;
        case Op.ReleaseJSOwnedObject:
            h[args >>> 2] = -h[args >>> 2];
            break;
        default:
            throw new Error(`Unexpected operation ${op}`);
    }
    parentPort.postMessage(report);
    return 0;
}

if (!isMainThread) {
    const { memory, uiMailbox, mailbox, role, producerId, count } = workerData;
    const thread = new ManagedThread(new SharedHeap(memory), uiMailbox, mailbox);
    thread.onRequest = (request) => onRequest(thread, request);
    parentPort.postMessage({ ready: true });
    switch (role) {
        case "producer":
            for (let i = 0; i < count; i++) {
                thread.postToUI(Op.ReleaseCSOwnedObject, producerId, i);
            }
            break;
        case "importer": {
            const bound = thread.dispatchToUI(Op.BindJSImport, 0, 0);
            const args = thread.heap.calloc(32);
            thread.heap.i32()[args >>> 2] = 21;
            thread.dispatchToUI(Op.InvokeJSImport, Import.Double, args);
            parentPort.postMessage({ bound, value: thread.heap.i32()[args >>> 2] });
            thread.heap.free(args);
            break;
        }
        case "nested-importer": {
            const args = thread.heap.calloc(3 * 32);
            thread.dispatchToUI(Op.InvokeJSImport, Import.CallRecordThread, args);
            thread.heap.free(args);
            break;
        }
        case "dispatcher":
            thread.run();
            break;
        default:
            throw new Error(`Unexpected role ${role}`);
    }
}
