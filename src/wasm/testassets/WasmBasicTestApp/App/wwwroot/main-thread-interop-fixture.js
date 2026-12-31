// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

const retainedObject = {};
const proxyHandle = Symbol.for("wasm cs_owned_jsHandle");

export async function roundTripOnMain(value) {
    const runtime = globalThis.getDotnetRuntime(0);
    const { MainThreadExportTest } = await runtime.getAssemblyExports("WasmBasicTestApp.dll");
    return MainThreadExportTest.RoundTrip(value);
}

export function createProxy() {
    return retainedObject;
}

export function hasProxy() {
    return retainedObject[proxyHandle] !== undefined;
}
