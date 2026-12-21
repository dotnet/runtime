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
    const { MainThreadExportTest: { RoundTrip, Release } } =
        await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);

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
