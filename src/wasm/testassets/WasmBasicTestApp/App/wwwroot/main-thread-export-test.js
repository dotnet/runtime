// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { dotnet, exit } from "./_framework/dotnet.js";

try {
    let started = 0;
    let bothStarted;
    const waitingForExit = new Promise(resolve => { bothStarted = resolve; });
    const runtime = await dotnet.withModuleConfig({
        out(message) {
            if (message === "Export waiting for exit" && ++started === 2) {
                bothStarted();
            }
            console.log(message);
        },
    }).create();
    assert(crossOriginIsolated, "The page is not cross-origin isolated");
    const heap = runtime.localHeapViewU8();
    assert(heap.buffer instanceof SharedArrayBuffer && !runtime.Module.HEAPU8,
        "The page should see shared memory without hosting the native runtime");
    assert(await runtime.runMain(undefined, ["MainThreadExportTest"]) === 0, "Main failed");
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
    const { MainThreadExportTest: { RoundTrip, Release } } = exports;
    const { OnMain, OnPthread, Unscoped, CaptureDetached, ReleaseDetached, CaptureActive, FinishActive } =
        exports.System.Runtime.InteropServices.JavaScript.CausalPrototype.CausalInteropTest;
    await rejects(Unscoped(7), /CausalImportNoFrame|requires an active call frame/);
    assert(await OnMain(7) === 26, "The callback must return to managed Main");
    const results = await Promise.all([OnPthread(11), OnMain(23), OnPthread(17)]);
    assert(results.join() === "38,74,56", "Concurrent chains must return to their own managed pthreads");
    // Reuse the same slot and Main endpoint so only the generation distinguishes these calls.
    await rejects(OnMain(-3), /Intentional reverse import fault/);
    assert(await OnMain(5) === 20, "A failed or stale chain must not poison the next call");
    assert(await CaptureDetached(13) === 13, "The parent must return before resuming the detached import");
    await rejects(ReleaseDetached(0), /CausalImportFrameNotOwned|does not own this frame/);
    assert(await OnMain(3) === 14, "A detached continuation must not poison the reused slot");

    const activeExport = CaptureActive(-4);
    const pendingImport = await Promise.race([
        activeStarted,
        activeExport.then(() => { throw new Error("Export finished before the import started"); }),
    ]);
    const retired = rejects(FinishActive(21), /CausalImportClosed|failed or closed/);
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
    try {
        runtime.exit(0);
    } catch (error) {
        if (error.status !== 0) throw error;
    }
    await Promise.all(interrupted.map(call => rejects(call, /exited/)));
    await rejects(RoundTrip(1), /exited/);
    document.body.dataset.mainThreadExports = "Concurrent managed Main exports passed";
    // The Window facade does not load the native runtime's exit logger.
    console.log("WASM EXIT 0");
} catch (error) {
    document.body.dataset.mainThreadExports = error.stack ?? String(error);
    exit(1, error);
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
