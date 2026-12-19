// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Unit tests for the UI side of the multi-threaded interop transport (interop/mailbox.ts).
// Worker threads play the managed threads, see interop-mailbox-thread.mjs.

import assert from "node:assert/strict";
import test from "node:test";
import { readFile } from "node:fs/promises";
import { SourceTextModule, SyntheticModule } from "node:vm";
import { Worker } from "node:worker_threads";
import ts from "typescript";
import { Flags, Import, Method, Op, SharedHeap } from "./interop-mailbox-thread.mjs";

const threadUrl = new URL("./interop-mailbox-thread.mjs", import.meta.url);
const mailboxUrl = new URL("../libs/System.Runtime.InteropServices.JavaScript.Native/interop/mailbox.ts", import.meta.url);
const mailboxSource = ts.transpileModule(await readFile(mailboxUrl, "utf8"), {
    compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext },
}).outputText;

const JSThreadBlockingMode = {
    PreventSynchronousJSExport: 0,
    ThrowWhenBlockingWait: 1,
    WarnWhenBlockingWait: 2,
    DangerousAllowBlockingWait: 100,
};

async function until(predicate, what, timeoutMs = 10000) {
    const start = performance.now();
    for (; ;) {
        const value = predicate();
        if (value) {
            return value;
        }
        if (performance.now() - start > timeoutMs) {
            throw new Error(`Timed out waiting for ${what}`);
        }
        await new Promise((resolve) => setTimeout(resolve, 5));
    }
}

// A fresh mailbox.ts instance over its own shared memory, with the other interop modules mocked.
async function createRealm(t, config = {}) {
    const memory = new WebAssembly.Memory({ initial: 4, maximum: 64, shared: true });
    const heap = new SharedHeap(memory, true);
    const realm = {
        memory,
        heap,
        ui: heap.createMailbox(),
        main: heap.createMailbox(),
        completion: heap.createMailbox(),
        imports: new Map(),
        reports: [],
        events: [],
        receiverShouldFree: [],
        workers: [],
        mode: undefined,
    };
    realm.interopExports = {
        reservePthreadWorkers() { },
        emscripten_main_thread_process_queued_calls() { },
        SystemInteropJS_InitializeMailboxes(mailboxes, mode) {
            realm.mode = mode;
            const h = heap.i32();
            h[mailboxes >>> 2] = realm.ui;
            h[(mailboxes >>> 2) + 1] = realm.main;
            h[(mailboxes >>> 2) + 2] = realm.completion;
        },
    };
    const mocks = {
        "./cross-module": {
            dotnetApi: { getConfig: () => config },
            dotnetInteropJSExports: realm.interopExports,
            dotnetLogger: {
                warn: (message) => realm.events.push(`warn:${message}`),
                error: (message, error) => {
                    throw new Error(`${message}: ${error?.stack ?? error}`);
                },
            },
            dotnetNativeBrowserExports: { getWasmMemory: () => memory },
            Module: { _malloc: (size) => heap.malloc(size), _free: (ptr) => heap.free(ptr) },
        },
        "./invoke-js": {
            bindJSImportST: () => 1234,
            invokeJSImportST: (fn, args) => realm.imports.get(fn)(args),
            invokeJSFunction: () => assert.fail("unexpected invokeJSFunction"),
        },
        "./gc-handles": { releaseCSOwnedObject: (handle, arg) => realm.events.push(`release:${handle}:${arg}`) },
        "./marshal-to-js": { resolveOrRejectPromise: () => assert.fail("unexpected resolveOrRejectPromise") },
        "./marshal": { setReceiverShouldFree: (args) => realm.receiverShouldFree.push(args) },
        "./cancelable-promise": { cancelPromise: () => assert.fail("unexpected cancelPromise") },
        "./types": { JavaScriptMarshalerArgSize: 32 },
    };
    const module = new SourceTextModule(mailboxSource, { identifier: mailboxUrl.href });
    await module.link((specifier) => {
        const exports = mocks[specifier];
        assert.ok(exports, `unexpected import ${specifier}`);
        const names = Object.keys(exports);
        return new SyntheticModule(names, function () {
            for (const name of names) {
                this.setExport(name, exports[name]);
            }
        }, { identifier: specifier });
    });
    await module.evaluate();
    realm.mailbox = module.namespace;
    t.after(() => Promise.all(realm.workers.map((worker) => worker.terminate())));
    return realm;
}

function start(realm) {
    realm.mailbox.startInteropMailbox();
    realm.held = outstanding(realm);
}

function outstanding(realm) {
    const stats = realm.heap.stats();
    assert.equal(stats.badFrees, 0, "double or invalid free");
    return stats.mallocs - stats.frees;
}

async function assertNoLeaks(realm, stillHeld = 0) {
    await until(() => outstanding(realm) === realm.held + stillHeld, "all transport allocations to be freed");
}

async function startThread(realm, role, data = {}) {
    const worker = new Worker(threadUrl, {
        workerData: { memory: realm.memory, uiMailbox: realm.ui, role, ...data, mailbox: data.mailbox ?? realm.heap.createMailbox() },
    });
    realm.workers.push(worker);
    // Worker.threadId is -1 once the thread exits
    const threadId = worker.threadId;
    let ready = false;
    worker.on("message", (message) => {
        if (message.ready) {
            ready = true;
        } else {
            realm.reports.push(message);
        }
    });
    worker.on("error", (error) => realm.reports.push({ error }));
    await until(() => ready, `${role} thread to start`);
    return { threadId };
}

function report(realm, predicate, what) {
    return until(() => {
        const failure = realm.reports.find((r) => r.error);
        if (failure) {
            throw failure.error;
        }
        return realm.reports.find(predicate);
    }, what);
}

function frame(realm, slots, ...values) {
    const args = realm.heap.calloc(slots * 32);
    const h = realm.heap.i32();
    values.forEach((value, i) => h[(args >>> 2) + i] = value);
    return args;
}

test("async posts from many threads arrive once each, in order per thread, and are freed", async (t) => {
    const realm = await createRealm(t);
    start(realm);
    const producers = 4;
    const count = 500;
    for (let id = 1; id <= producers; id++) {
        await startThread(realm, "producer", { producerId: id, count });
    }
    await until(() => realm.events.length === producers * count, "all posts");
    for (let id = 1; id <= producers; id++) {
        const received = realm.events.filter((e) => e.startsWith(`release:${id}:`)).map((e) => Number(e.split(":")[2]));
        assert.deepEqual(received, [...Array(count).keys()]);
    }
    await assertNoLeaks(realm, 4);
});

test("sync JSImport from a managed thread returns its result and writes the frame back", async (t) => {
    const realm = await createRealm(t);
    realm.imports.set(Import.Double, (args) => realm.heap.i32()[args >>> 2] *= 2);
    start(realm);
    await startThread(realm, "importer");
    const result = await report(realm, (r) => "bound" in r, "importer");
    assert.equal(result.bound, 1234);
    assert.equal(result.value, 42);
    await assertNoLeaks(realm, 1);
});

test("sync JSExport from the UI runs on the main managed thread", async (t) => {
    const realm = await createRealm(t);
    start(realm);
    const main = await startThread(realm, "dispatcher", { mailbox: realm.main });
    const args = frame(realm, 3, 41);
    realm.interopExports.SystemInteropJS_CallJSExport(Method.Echo, args);
    assert.equal(realm.heap.i32()[(args >>> 2) + 1], 42);
    const call = await report(realm, (r) => r.arg0 === Method.Echo, "echo");
    assert.equal(call.threadId, main.threadId);
    assert.equal(call.flags, Flags.Sync);
    assert.equal(call.caller, realm.ui);
    await assertNoLeaks(realm, 1);
});

test("nested sync JSExport runs on the managed thread blocked in the JSImport", async (t) => {
    const realm = await createRealm(t);
    realm.imports.set(Import.CallRecordThread, (args) => realm.interopExports.SystemInteropJS_CallJSExport(Method.RecordThread, args));
    start(realm);
    const main = await startThread(realm, "dispatcher", { mailbox: realm.main });

    // UI -> main (sync export) -> UI (sync import, serviced while the UI spins) -> main (nested sync export)
    const args = frame(realm, 3);
    realm.interopExports.SystemInteropJS_CallJSExport(Method.NestedImport, args);
    assert.equal(realm.heap.i32()[(args >>> 2) + 2], main.threadId);

    // another managed thread -> UI (sync import, from the idle loop) -> that same thread (nested sync export)
    const other = await startThread(realm, "nested-importer");
    const nested = await report(realm, (r) => r.arg0 === Method.RecordThread && r.threadId !== main.threadId, "nested export");
    assert.equal(nested.threadId, other.threadId);
    assert.equal(nested.flags, Flags.Sync);
    await assertNoLeaks(realm, 2);
});

test("async requests that arrive while the UI spins run after the sync call returns", async (t) => {
    const realm = await createRealm(t);
    realm.imports.set(Import.Mark, () => realm.events.push("import"));
    start(realm);
    await startThread(realm, "dispatcher", { mailbox: realm.main });
    const args = frame(realm, 3);
    // the main thread posts a release to the UI before the sync import it waits for
    realm.interopExports.SystemInteropJS_CallJSExport(Method.PostThenImport, args);
    realm.events.push("returned");
    await until(() => realm.events.length === 3, "deferred release");
    assert.deepEqual(realm.events, ["import", "returned", "release:99:0"]);
    await assertNoLeaks(realm, 1);
});

test("posted JSExport copies the frame and the managed thread frees the copy", async (t) => {
    const realm = await createRealm(t);
    const args = frame(realm, 3, 5);
    assert.equal(realm.mailbox.tryPostJSExport(Method.Posted, args, 3), false, "no posting before start");
    start(realm);
    const main = await startThread(realm, "dispatcher", { mailbox: realm.main });
    assert.equal(realm.mailbox.tryPostJSExport(Method.Posted, args, 3), true);
    // the UI reuses its stack frame as soon as the call returns
    realm.heap.i32()[args >>> 2] = 6;
    assert.deepEqual(realm.receiverShouldFree, [args]);
    const call = await report(realm, (r) => r.arg0 === Method.Posted, "posted export");
    assert.equal(call.value, 5);
    assert.notEqual(call.args, args);
    assert.equal(call.threadId, main.threadId);
    assert.equal(call.flags, Flags.FreeRequest | Flags.FreeArg1);
    assert.equal(call.caller, 0);
    await until(() => realm.heap.isFreed(call.args), "frame copy to be freed");
    await assertNoLeaks(realm);
});

test("task completions are posted to the completion thread and JS-owned releases wait for it", async (t) => {
    const realm = await createRealm(t);
    start(realm);
    const completion = await startThread(realm, "dispatcher", { mailbox: realm.completion });
    const args = frame(realm, 5, 17);
    realm.interopExports.SystemInteropJS_CompleteTask(args);
    realm.heap.i32()[args >>> 2] = 0;
    const call = await report(realm, (r) => r.op === Op.CompleteTask, "task completion");
    assert.equal(call.value, 17);
    assert.equal(call.threadId, completion.threadId);
    assert.equal(call.flags, Flags.FreeRequest | Flags.FreeArg1);

    const release = frame(realm, 1, 5);
    realm.interopExports.SystemInteropJS_ReleaseJSOwnedObjectByGCHandle(release);
    assert.equal(realm.heap.i32()[release >>> 2], -5);
    await assertNoLeaks(realm, 2);
});

test("the UI sees memory allocated after the heap grows", async (t) => {
    const realm = await createRealm(t);
    start(realm);
    await startThread(realm, "dispatcher", { mailbox: realm.main });
    const oldLength = realm.memory.buffer.byteLength;
    realm.memory.grow(4);
    // move the allocator past the old end, so the request and the frame are only visible through new views
    Atomics.store(realm.heap.i32(), 0, oldLength);
    const args = frame(realm, 3, 99);
    assert.ok(args > oldLength);
    realm.interopExports.SystemInteropJS_CallJSExport(Method.Echo, args);
    assert.equal(realm.heap.i32()[(args >>> 2) + 1], 100);
});

test("jsThreadBlockingMode selects the mode passed to native code and gates sync calls", async (t) => {
    const cases = [
        [{}, JSThreadBlockingMode.PreventSynchronousJSExport],
        [{ debugLevel: 0 }, JSThreadBlockingMode.PreventSynchronousJSExport],
        [{ debugLevel: 1 }, JSThreadBlockingMode.WarnWhenBlockingWait],
        [{ debugLevel: -1 }, JSThreadBlockingMode.WarnWhenBlockingWait],
        [{ debugLevel: 1, jsThreadBlockingMode: "PreventSynchronousJSExport" }, JSThreadBlockingMode.PreventSynchronousJSExport],
        [{ jsThreadBlockingMode: "ThrowWhenBlockingWait" }, JSThreadBlockingMode.ThrowWhenBlockingWait],
        [{ jsThreadBlockingMode: "WarnWhenBlockingWait" }, JSThreadBlockingMode.WarnWhenBlockingWait],
        [{ jsThreadBlockingMode: "DangerousAllowBlockingWait" }, JSThreadBlockingMode.DangerousAllowBlockingWait],
    ];
    for (const [config, expected] of cases) {
        const realm = await createRealm(t, config);
        realm.mailbox.assertSynchronousJSExportAllowed();
        start(realm);
        assert.equal(realm.mode, expected, JSON.stringify(config));
        if (expected === JSThreadBlockingMode.PreventSynchronousJSExport) {
            assert.throws(() => realm.mailbox.assertSynchronousJSExportAllowed(), /Cannot call synchronous C# methods/);
        } else {
            realm.mailbox.assertSynchronousJSExportAllowed();
        }
    }
    const invalid = await createRealm(t, { jsThreadBlockingMode: "Bogus" });
    assert.throws(() => start(invalid), /Invalid jsThreadBlockingMode 'Bogus'/);
});
