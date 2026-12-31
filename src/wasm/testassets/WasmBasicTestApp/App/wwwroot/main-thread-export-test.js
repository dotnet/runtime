// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { dotnet, exit } from "./_framework/dotnet.js";

try {
    const options = new URLSearchParams(location.search);
    const deadlineTest = options.has("mainInteropDeadline");
    const workerLossTest = options.has("mainInteropWorkerLoss");
    const deferredTest = options.has("mainInteropDeferred");
    const blockingMode = options.get("mainInteropBlockingMode");
    if (blockingMode) dotnet.withConfig({ jsThreadBlockingMode: blockingMode });
    const expectedStarts = workerLossTest ? 1 : 2;
    let owner;
    const Worker = globalThis.Worker;
    if (workerLossTest) {
        globalThis.Worker = class extends Worker {
            constructor(url, options) {
                super(url, options);
                if (options?.name === ".NET runtime owner") owner = this;
            }
        };
    }
    let started = 0;
    let bothStarted;
    const waitingForExit = new Promise(resolve => { bothStarted = resolve; });
    let deadlineExpired;
    const managedDeadline = new Promise(resolve => { deadlineExpired = resolve; });
    let mainWaiting;
    const managedMainWaiting = new Promise(resolve => { mainWaiting = resolve; });
    const runtime = await dotnet.withModuleConfig({
        out(message) {
            if (message === "Export waiting for exit" && ++started === expectedStarts) {
                bothStarted();
            }
            if (message === "Managed reverse import deadline expired") deadlineExpired();
            if (message === "Managed Main waiting for an export") mainWaiting();
            console.log(message);
        },
    }).create().finally(() => {
        if (workerLossTest) globalThis.Worker = Worker;
    });
    assert(crossOriginIsolated, "The page is not cross-origin isolated");
    const heap = runtime.localHeapViewU8();
    assert(heap.buffer instanceof SharedArrayBuffer && !runtime.Module.HEAPU8,
        "The page should see shared memory without hosting the native runtime");
    if (deferredTest) {
        await testDeferred(runtime, managedMainWaiting);
        document.body.dataset.mainThreadExports = "Deferred managed Main exports passed";
    } else {
        assert(await runtime.runMain(undefined, ["MainThreadExportTest"]) === 0, "Main failed");
        if (deadlineTest) {
            await testDeadline(runtime, managedDeadline);
        } else if (workerLossTest) {
            assert(owner, "The test did not capture the runtime owner Worker");
            await testWorkerLoss(runtime, owner, waitingForExit);
        } else if (blockingMode) {
            await testSyncExports(runtime, blockingMode);
        } else {
            await testExports(runtime, heap, waitingForExit);
        }
        document.body.dataset.mainThreadExports = deadlineTest
            ? "Reverse import inherited the parent deadline"
            : workerLossTest ? "Worker loss closed pending interop"
                : blockingMode ? "Window sync exports passed" : "Concurrent managed Main exports passed";
    }
    // The Window facade does not load the native runtime's exit logger.
    console.log("WASM EXIT 0");
} catch (error) {
    document.body.dataset.mainThreadExports = error.stack ?? String(error);
    exit(1, error);
}

async function testDeferred(runtime, mainWaiting) {
    const windowEntries = [];
    let releaseWindow;
    const windowGate = new Promise(resolve => { releaseWindow = resolve; });
    const untilExit = new Promise(() => { });
    const windowModule = {
        async invoke(id, value, bytes) {
            assert(globalThis === window, "Expected the registered import to run in Window");
            assert(bytes instanceof Uint8Array && bytes.buffer instanceof ArrayBuffer, "Expected an owned byte array");
            if (value === -1) throw new Error("Intentional Window import fault");
            windowEntries.push(value);
            if (value === 1) await windowGate;
            if (value === 4) await untilExit;
            const hex = Array.from(bytes, b => b.toString(16).padStart(2, "0")).join("").toUpperCase();
            return `${id ?? "startup"}:${value}:${hex}`;
        },
    };
    const assembly = runtime.getConfig().mainAssemblyName;
    const exports = await runtime.getAssemblyExports(assembly);
    const { GetEntryAddress } = exports.MainThreadExportTest;
    const { WaitSync } = exports.CallScopedInteropTest;
    throws(() => WaitSync(0), /Synchronous calls to .NET/);
    const entryAddress = (await GetEntryAddress(0)) >>> 2;
    runtime.setModuleImports("main-thread-window-fixture", windowModule);
    const main = runtime.runMain(undefined, ["MainThreadExportTest", "DeferredMainThreadExportTest"]);
    await Promise.race([mainWaiting, main.then(() => { throw new Error("Main exited before an export released it"); })]);
    const { ExchangeWithWindow, RecordEntry, Release, ReleaseMain } = (await runtime.getAssemblyExports(assembly)).MainThreadExportTest;
    const readEntries = () => Atomics.load(runtime.localHeapViewI32(), entryAddress);

    const button = document.createElement("button");
    button.id = "deferred-main-interop-click";
    button.textContent = "Invoke managed exports";
    await new Promise((resolve, reject) => {
        button.addEventListener("click", event => {
            run(event).then(resolve, reject);
        }, { once: true });
        document.body.append(button);
    });

    async function run(event) {
        assert(event.isTrusted, "Expected a trusted click");
        let settled = false;
        const first = RecordEntry(1).finally(() => { settled = true; });
        const second = RecordEntry(2);
        const entered = runtime.INTERNAL.whenPendingManagedCallsStarted();
        // Give the Worker a chance to enter if the calls were incorrectly published during dispatch.
        const deadline = performance.now() + 100;
        while (performance.now() < deadline)
            assert(readEntries() === 0, "Managed code entered during the click");

        await entered;
        assert(readEntries() === 12 && !settled, "The marker must observe both FIFO entries, without waiting for completion");
        assert(await second === 2, "The later call must finish first");
        await Release(0);
        assert(await first === 1, "The first call must retain its result");

        let windowCallSettled = false;
        const pattern = [0x12, 0x80, 0xff];
        const repeats = 2731;
        const input = Uint8Array.from({ length: pattern.length * repeats }, (_, i) => pattern[i % pattern.length]);
        const firstWindowCall = ExchangeWithWindow("one-\u2603", 1, input).finally(() => { windowCallSettled = true; });
        input.fill(0);
        const scalar = RecordEntry(3);
        const secondWindowCall = ExchangeWithWindow("", 2, new Uint8Array([0xa3]));
        await runtime.INTERNAL.whenPendingManagedCallsStarted();
        assert(windowEntries.join(",") === "0,1,2" && readEntries() === 12435 && !windowCallSettled,
            "The marker must observe Window calls in entry order without waiting for replies");
        assert(await scalar === 3, "The scalar transport must remain usable while a Window import is pending");
        assert(await secondWindowCall === ":2:A3", "The later call must receive its result before the first");
        releaseWindow();
        assert(await firstWindowCall === `one-\u2603:1:${"1280FF".repeat(repeats)}`, "The first call must receive the original bytes and string");
        await rejects(ExchangeWithWindow("fault", -1, new Uint8Array()), /Intentional Window import fault/);
        await rejects(ExchangeWithWindow(null, 3, runtime.localHeapViewU8().subarray(0, 1)), /owned byte array/);

        await ReleaseMain(0);
        assert(await main === 0, "Main failed");
        const pending = rejects(ExchangeWithWindow(null, 4, new Uint8Array()), /exited/);
        await runtime.INTERNAL.whenPendingManagedCallsStarted();
        assert(windowEntries.join(",") === "0,1,2,4", "The pending call must have reached its Window import before shutdown");
        const queued = rejects(RecordEntry(3), /exited/);
        const marker = rejects(runtime.INTERNAL.whenPendingManagedCallsStarted(), /exited/);
        stopRuntime(runtime);
        await Promise.all([pending, queued, marker]);
    }
}

async function testSyncExports(runtime, mode) {
    const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    const { OnMainSync, WaitSync, WaitInCallback, WaitAsyncDispatch, DelaySync } =
        exports.CallScopedInteropTest;
    assert(await WaitAsyncDispatch(13) === 13, "The mode must not affect async dispatch");
    let staleCallback;
    runtime.setModuleImports("dotnet:main-interop", {
        invokeSync(value, callback) {
            throws(() => OnMainSync(0), /active call-scoped callback/);
            staleCallback = callback;
            if (value === -1) throw new Error("Intentional synchronous import fault");
            const result = callback(value + 2);
            assert(typeof result === "number", "The callback must return before the Window import continues");
            return result - 1;
        },
    });
    assert(OnMainSync(7) === 26, "Expected a synchronous result from the initiating pthread");
    throws(() => staleCallback(0), /Only one callback/);
    throws(() => OnMainSync(-1), /Intentional synchronous import fault/);
    assert(OnMainSync(3) === 14, "The slot must remain usable after the import throws");
    if (mode === "ThrowWhenBlockingWait") {
        const blockingWaitError = /Blocking wait is not supported|WasmThreads_BlockingWaitNotSupportedOnJSInterop/;
        throws(() => WaitSync(17), blockingWaitError);
        throws(() => WaitInCallback(17), blockingWaitError);
    } else {
        assert(WaitSync(17) === 17, "The guarded managed wait should be allowed");
        assert(WaitInCallback(17) === 18, "The guarded wait should also be allowed on callback");
    }
    assert(await WaitAsyncDispatch(19) === 19, "The managed wait policy must not leak into a later async export");
    if (mode === "DangerousAllowBlockingWait") {
        const start = performance.now();
        throws(() => DelaySync(2000), /timed out/);
        assert(performance.now() - start < 1500, "A slow export must release Window before managed work finishes");
    }
}

function throws(invoke, pattern) {
    try {
        invoke();
    } catch (error) {
        assert(pattern.test(String(error)), `Unexpected error: ${error}`);
        return;
    }
    throw new Error(`Expected a synchronous error matching ${pattern}`);
}

async function testExports(runtime, heap, waitingForExit) {
    let staleCallback;
    let activeEntered;
    const activeStarted = new Promise(resolve => { activeEntered = resolve; });
    runtime.setModuleImports("dotnet:main-interop", {
        async invoke(value, callback) {
            if (value === -3) {
                staleCallback = callback;
                throw new Error("Intentional reverse import fault");
            }
            if (value === -4) return new Promise(complete => activeEntered({ callback, complete }));
            if (value === 5) await rejects(staleCallback(999), /no longer active/);
            return (await callback(value + 2)) - 1;
        },
    });
    const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    const { MainThreadExportTest: { RoundTrip, Release, RealmLocalImport, FinalizeProxy } } = exports;
    assert(await RealmLocalImport(-17) === 17, "The fixture and cached import must run on managed Main");
    assert(await FinalizeProxy(18) === 18, "The finalizer must release its JS handle on managed Main");
    const { OnMain, OnPthread, Unscoped, CaptureDetached, ReleaseDetached, CaptureActive, FinishActive } =
        exports.CallScopedInteropTest;
    await rejects(Unscoped(7), /CallScopedImportNoFrame|requires an active call frame/);
    assert(await OnMain(7) === 26, "The callback must return to managed Main");
    const results = await Promise.all([OnPthread(11), OnMain(23), OnPthread(17)]);
    assert(results.join() === "38,74,56", "Concurrent chains must return to their own managed pthreads");
    // Reuse the same slot and Main endpoint so only the generation distinguishes these calls.
    await rejects(OnMain(-3), /Intentional reverse import fault/);
    assert(await OnMain(5) === 20, "A failed or stale chain must not poison the next call");
    assert(await CaptureDetached(13) === 13, "The parent must return before resuming the detached import");
    await rejects(ReleaseDetached(0), /CallScopedImportFrameNotOwned|does not own this frame/);
    assert(await OnMain(3) === 14, "A detached continuation must not poison the reused slot");

    const activeExport = CaptureActive(-4);
    const pendingImport = await Promise.race([
        activeStarted,
        activeExport.then(() => { throw new Error("Export finished before the import started"); }),
    ]);
    const retired = rejects(FinishActive(21), /CallScopedImportClosed|failed or closed/);
    assert(await activeExport === 21, "The parent must finish without waiting for the Window import");
    await retired;
    await rejects(pendingImport.callback(999), /no longer active/);
    pendingImport.complete(999);
    assert(await OnMain(4) === 17, "The late Window result must not affect the reused slot");

    let settled = false;
    const gated = RoundTrip(41).finally(() => { settled = true; });
    const fast = RoundTrip(10);
    const fault = rejects(RoundTrip(-1), /Intentional export fault/);
    const cancel = rejects(RoundTrip(-2), /cancel/i);
    await rejects(Release(0), /mailbox is full/);
    assert(await fast === 11 && !settled, "The later call must finish before the gated call");
    await Promise.all([fault, cancel]);
    assert(await RoundTrip(62) === 63 && runtime.localHeapViewU8().length > heap.length,
        "A pending call must survive shared memory growth");
    assert(!settled && await Release(19) === 18 && await gated === 42,
        "The overflow call must not run, and the gated reply must retain its identity");

    const interrupted = [RoundTrip(61), RoundTrip(61)];
    await Promise.race([
        waitingForExit,
        Promise.race(interrupted).then(() => { throw new Error("Export finished before runtime exit"); }),
    ]);
    stopRuntime(runtime);
    await Promise.all(interrupted.map(call => rejects(call, /exited/)));
    await rejects(RoundTrip(1), /exited/);
}

async function testDeadline(runtime, managedDeadline) {
    let entered;
    const importStarted = new Promise(resolve => { entered = resolve; });
    runtime.setModuleImports("dotnet:main-interop", {
        invoke(value, callback) {
            assert(value === 7, "Unexpected reverse import argument");
            return new Promise(complete => entered({ callback, complete }));
        },
    });
    const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    const { OnPthreadAfterDelay } = exports.CallScopedInteropTest;
    const requestStarted = performance.now();
    const expired = rejects(OnPthreadAfterDelay(15_000), /The \.NET JSExport request timed out\./);
    const pending = await Promise.race([
        importStarted,
        expired.then(() => { throw new Error("Export timed out before it entered the Window import"); }),
    ]);
    await expired;
    await managedDeadline;
    const elapsed = performance.now() - requestStarted;
    assert(elapsed >= 59_000 && elapsed < 70_000, `Expected one 60-second parent budget, elapsed ${elapsed} ms`);
    await rejects(pending.callback(999), /no longer active/);
    pending.complete(999);
    await rejects(OnPthreadAfterDelay(0), /The \.NET JSExport request timed out\./);
    stopRuntime(runtime);
}

async function testWorkerLoss(runtime, owner, exportStarted) {
    let entered;
    const importStarted = new Promise(resolve => { entered = resolve; });
    runtime.setModuleImports("dotnet:main-interop", {
        invoke(value, callback) {
            assert(value === 7, "Unexpected reverse import argument");
            return new Promise(complete => entered({ callback, complete }));
        },
    });
    const assembly = runtime.getConfig().mainAssemblyName;
    const exports = await runtime.getAssemblyExports(assembly);
    const { RoundTrip } = exports.MainThreadExportTest;
    const { OnPthread } = exports.CallScopedInteropTest;
    const workerLost = /The \.NET runtime Worker stopped responding\./;
    const exportsRejected = Promise.all([rejects(RoundTrip(61), workerLost), rejects(OnPthread(7), workerLost)]);
    const [, pending] = await Promise.race([
        Promise.all([exportStarted, importStarted]),
        exportsRejected.then(() => { throw new Error("Exports finished before the Worker stopped"); }),
    ]);

    owner.terminate();
    let timeout;
    try {
        await Promise.race([
            exportsRejected,
            new Promise((_, reject) => {
                timeout = setTimeout(() => reject(new Error("Owner Worker loss did not promptly reject the pending exports")), 10_000);
            }),
        ]);
    } finally {
        clearTimeout(timeout);
    }
    await rejects(pending.callback(999), /no longer active/);
    pending.complete(999);
    await rejects(RoundTrip(1), workerLost);
    await rejects(runtime.getAssemblyExports(assembly), workerLost);
}

function stopRuntime(runtime) {
    try {
        runtime.exit(0);
    } catch (error) {
        if (error.status !== 0) throw error;
    }
}

function assert(condition, message) {
    if (!condition) throw new Error(message);
}

async function rejects(promise, expected) {
    try {
        await promise;
    } catch (error) {
        if (expected.test(error.message)) return;
        throw error;
    }
    throw new Error(`Expected rejection matching ${expected}`);
}
