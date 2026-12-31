// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

function assert(condition, message) {
    if (!condition) throw new Error(message);
}

async function instantiate(module, memory, payloadPtr, tableBase, tableSize) {
    const table = new WebAssembly.Table({ initial: tableBase + tableSize, element: "anyfunc" });
    const i32 = (value, mutable = false) => new WebAssembly.Global({ value: "i32", mutable }, value);
    const imports = {
        webcil: {
            memory,
            __memory_base: i32(payloadPtr),
            __table_base: i32(tableBase),
            __indirect_function_table: table,
            __stack_pointer: i32(0, true),
            __async_continuation: i32(0, true),
            __coreclr_wasm_rtlrestorecontext_tag: new WebAssembly.Tag({ parameters: [] }),
        },
    };
    const instance = await WebAssembly.instantiate(module, imports);
    return { table, instance };
}

export async function verify(payloadSize, tableSize) {
    assert(crossOriginIsolated, "The page must be cross-origin isolated.");
    const module = await WebAssembly.compileStreaming(fetch("/composite.wasm"));
    const payloadPtr = 128;
    const tableBase = 11;
    const pages = Math.ceil((payloadPtr + payloadSize) / 65536);
    const memory = new WebAssembly.Memory({ initial: pages, maximum: pages, shared: true });
    const view = new DataView(memory.buffer);
    const { instance, table } = await instantiate(module, memory, payloadPtr, tableBase, tableSize);
    assert(view.getUint32(payloadPtr, true) === 0, "Instantiation wrote the payload before the owner installed it.");
    assert(instance.exports.webcilVersion.value === 3, "Expected the owner-installed wrapper.");

    instance.exports.installWebcilPayload(payloadSize);
    assert(view.getUint32(payloadPtr, true) === 0x4c496257, "Owner did not install the WebCIL payload.");
    assert(view.getUint32(payloadPtr + 28, true) === tableBase, "Owner did not patch the table base.");
    const sentinel = view.getUint8(payloadPtr + payloadSize - 1) ^ 0xff;
    view.setUint8(payloadPtr + payloadSize - 1, sentinel);
    let reinstallRejected = false;
    try {
        instance.exports.installWebcilPayload(payloadSize);
    } catch (error) {
        if (!(error instanceof WebAssembly.RuntimeError)) throw error;
        reinstallRejected = true;
    }
    assert(reinstallRejected, "The owner instance can install the payload more than once.");

    let sizeSlot = tableBase;
    while (sizeSlot < tableBase + tableSize && table.get(sizeSlot) !== instance.exports.getWebcilSize) {
        sizeSlot++;
    }
    assert(sizeSlot < tableBase + tableSize, "The owner table does not contain the size stub.");

    const worker = new Worker(import.meta.url, { type: "module" });
    try {
        const workerPayloadSize = await new Promise((resolve, reject) => {
            const timeout = setTimeout(() => reject(new Error("Timed out waiting for the worker.")), 15000);
            worker.onmessage = ({ data }) => {
                clearTimeout(timeout);
                if (typeof data === "number") resolve(data);
                else reject(new Error(data));
            };
            worker.onerror = event => {
                clearTimeout(timeout);
                reject(new Error(event.message));
            };
            worker.postMessage({ module, memory, payloadPtr, tableBase, tableSize, sizeSlot });
        });
        assert(view.getUint32(payloadPtr + 28, true) === tableBase, "Worker overwrote TableBase.");
        assert(view.getUint8(payloadPtr + payloadSize - 1) === sentinel, "Worker overwrote the payload.");
        return workerPayloadSize;
    } finally {
        worker.terminate();
    }
}

if (typeof document === "undefined") {
    globalThis.onmessage = async ({ data: { module, memory, payloadPtr, tableBase, tableSize, sizeSlot } }) => {
        try {
            const { table, instance } = await instantiate(module, memory, payloadPtr, tableBase, tableSize);
            const size = table.get(sizeSlot);
            assert(size === instance.exports.getWebcilSize, "Worker table did not install the size stub at the same slot.");
            size(0);
            globalThis.postMessage(new DataView(memory.buffer).getUint32(0, true));
        } catch (error) {
            globalThis.postMessage(String(error));
        }
    };
}
