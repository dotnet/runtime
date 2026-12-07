// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { CharPtr, VfsAsset, VoidPtr, VoidPtrPtr } from "../types";
import { _ems_ } from "../ems-ambient";

import { browserVirtualAppBase, sizeOfPtr } from "../per-module";

const hasInstantiateStreaming = typeof WebAssembly !== "undefined" && typeof WebAssembly.instantiateStreaming === "function";
const loadedAssemblies: Map<string, { ptr: number, length: number }> = new Map();
// The webcil imports of each instantiated ReadyToRun image; its auxiliary modules share them.
const r2rImageImports: Map<string, WebAssembly.Imports> = new Map();
// Self-installing wrapper version; keep in sync with WebcilConstants.WASM_WRAPPER_VERSION_SELF_INSTALLING.
const webcilWrapperVersion = 2;

export function registerPdbBytes(bytes: Uint8Array, virtualPath: string, shortName: string) {
    const sp = _ems_.stackSave();
    try {
        const ptrPtr = _ems_.stackAlloc(sizeOfPtr);
        if (_ems_._posix_memalign(ptrPtr as any, 16, bytes.length)) {
            throw new Error("posix_memalign failed for PDB");
        }

        const ptr = _ems_.HEAPU32[ptrPtr as any >>> 2];
        _ems_.HEAPU8.set(bytes, ptr >>> 0);

        _ems_.dotnetLogger.debug(`Registered PDB '${virtualPath}' (shortName: '${shortName}') at ${ptr.toString(16)} length ${bytes.length}`);
        loadedAssemblies.set(virtualPath, { ptr, length: bytes.length });
        loadedAssemblies.set(shortName, { ptr, length: bytes.length });
    } finally {
        _ems_.stackRestore(sp);
    }
}

export function registerDllBytes(bytes: Uint8Array, virtualPath: string, shortName: string) {
    const sp = _ems_.stackSave();
    try {
        const ptrPtr = _ems_.stackAlloc(sizeOfPtr);
        if (_ems_._posix_memalign(ptrPtr as any, 16, bytes.length)) {
            throw new Error("posix_memalign failed");
        }

        const ptr = _ems_.HEAPU32[ptrPtr as any >>> 2];
        _ems_.HEAPU8.set(bytes, ptr >>> 0);

        _ems_.dotnetLogger.debug(`Registered assembly '${virtualPath}' (shortName: '${shortName}') at ${ptr.toString(16)} length ${bytes.length}`);
        loadedAssemblies.set(virtualPath, { ptr, length: bytes.length });
        loadedAssemblies.set(shortName, { ptr, length: bytes.length });
    } finally {
        _ems_.stackRestore(sp);
    }
}

export async function instantiateWebcilModule(webcilPromise: Promise<Response | WebAssembly.Module>, memory: WebAssembly.Memory, virtualPath: string, tableSize?: number, payloadSize?: number): Promise<void> {
    // Boot-config sizes let us reserve the payload and table ranges before streaming instantiation.
    // Assets without a tableSize are IL-only images.
    if (typeof payloadSize !== "number" || payloadSize === 0) {
        throw new Error(`Webcil asset '${virtualPath}' is missing payloadSize in the boot config.`);
    }
    const tableEntries = typeof tableSize === "number" ? tableSize : 0;

    const input = await webcilPromise;
    const module = input instanceof WebAssembly.Module ? input : undefined;
    const res = module ? undefined : await checkWebcilResponse(Promise.resolve(input as Response), virtualPath);
    let payloadPtr = 0;
    try {
        payloadPtr = allocWebcilPayload(payloadSize);
        const imports: WebAssembly.Imports = { webcil: buildWebcilImports(memory, payloadPtr, tableEntries) };
        let instance: WebAssembly.Instance;
        const contentType = res?.headers?.get?.("Content-Type");
        const streamingOk = hasInstantiateStreaming && typeof globalThis.Response === "function" && res instanceof globalThis.Response && contentType === "application/wasm";
        if (module) {
            instance = await WebAssembly.instantiate(module, imports);
        } else if (streamingOk) {
            instance = (await WebAssembly.instantiateStreaming(res!, imports)).instance;
        } else {
            const data = await res!.arrayBuffer();
            instance = (await WebAssembly.instantiate(data, imports)).instance;
        }
        finishWebcilInstance(instance, payloadPtr, payloadSize, tableEntries, virtualPath);
        if (tableEntries > 0) {
            r2rImageImports.set(virtualPath, imports);
        }
    } catch (err) {
        // Instantiation failed after the payload buffer was allocated; free it to avoid leaking
        // unmanaged memory. (A grown R2R table cannot be shrunk back, but a failed R2R instantiate is fatal.)
        if (payloadPtr !== 0) {
            _ems_._free(payloadPtr as any);
        }
        throw err;
    }
}

async function checkWebcilResponse(webcilPromise: Promise<Response>, virtualPath: string): Promise<Response> {
    const res = await webcilPromise;
    if (!res || res.ok === false) {
        throw new Error(`Failed to load Webcil module '${virtualPath}'. HTTP status: ${(res as Response)?.status} ${(res as Response)?.statusText}`);
    }
    return res;
}

// Instantiates an auxiliary ReadyToRun module of an already instantiated primary image and activates it.
// The auxiliary module has the primary's imports (memory, __memory_base, __table_base, table, ...); its
// ActivateModule export copies its functions into the table slots the primary image reserved for them and
// sets the module's ActivationStatus in the primary image. The runtime then publishes the precompiled
// code on next use, so no VM call is needed.
export async function instantiateAuxiliaryWebcilModule(input: Response | WebAssembly.Module, primaryVirtualPath: string, virtualPath: string): Promise<void> {
    const imports = r2rImageImports.get(primaryVirtualPath);
    if (!imports) {
        throw new Error(`Auxiliary ReadyToRun module '${virtualPath}' requires its primary image '${primaryVirtualPath}' to be instantiated first.`);
    }
    let instance: WebAssembly.Instance;
    if (input instanceof WebAssembly.Module) {
        instance = await WebAssembly.instantiate(input, imports);
    } else {
        const res = await checkWebcilResponse(Promise.resolve(input), virtualPath);
        const contentType = res.headers && res.headers.get ? res.headers.get("Content-Type") : undefined;
        if (hasInstantiateStreaming && typeof globalThis.Response === "function" && res instanceof globalThis.Response && contentType === "application/wasm") {
            instance = (await WebAssembly.instantiateStreaming(res, imports)).instance;
        } else {
            instance = (await WebAssembly.instantiate(await res.arrayBuffer(), imports)).instance;
        }
    }
    const activateModule = instance.exports.ActivateModule as (() => void) | undefined;
    if (typeof activateModule !== "function") {
        throw new Error(`Auxiliary ReadyToRun module '${virtualPath}' does not export ActivateModule.`);
    }
    activateModule();
    _ems_.dotnetLogger.debug(`Activated auxiliary ReadyToRun module '${virtualPath}' of '${primaryVirtualPath}'`);
}

// Allocates a 16-byte-aligned buffer for the Webcil payload. The pointer is heap memory that
// outlives the stack frame, so it can be passed as the __memory_base import.
function allocWebcilPayload(payloadSize: number): number {
    const sp = _ems_.stackSave();
    try {
        const ptrPtr = _ems_.stackAlloc(sizeOfPtr);
        if (_ems_._posix_memalign(ptrPtr as any, 16, payloadSize)) {
            throw new Error("posix_memalign failed for Webcil payload");
        }
        return _ems_.HEAPU32[ptrPtr as any >>> 2];
    } finally {
        _ems_.stackRestore(sp);
    }
}

// Builds the `webcil` import object. Every image imports the runtime's memory and the __memory_base
// global its active payload segment is placed at. R2R images (tableSize > 0) also import the runtime's
// stack pointer, exception tag, indirect-call table and __table_base; this also grows the table.
// These import names and the webcilVersion/patchWebcilHeader handshake in finishWebcilInstance are the
// self-installing Webcil-in-Wasm host ABI defined by crossgen's WebCilObjectWriter
// (src/coreclr/tools/Common/Compiler/ObjectWriter/WebCilObjectWriter.cs) and the IL-only wrapper
// (src/tasks/Microsoft.NET.WebAssembly.Webcil/WebcilWasmWrapper.cs). Keep in sync with the corerun host
// (src/coreclr/hosts/corerun/wasm/libCorerun.js, BrowserHost_ExternalAssemblyProbe). The browser
// loader receives payloadSize/tableSize from boot config rather than parsing the wrapper.
function buildWebcilImports(memory: WebAssembly.Memory, payloadPtr: number, tableSize: number): Record<string, WebAssembly.ImportValue> {
    const webcilImports: Record<string, WebAssembly.ImportValue> = {
        memory,
        __memory_base: new WebAssembly.Global({ value: "i32", mutable: false }, payloadPtr),
    };
    if (tableSize > 0) {
        const stackPointer = _ems_.wasmExports?.__stack_pointer;
        const rtlRestoreContextTag = _ems_.wasmExports?.__coreclr_wasm_rtlrestorecontext_tag;
        const asyncContinuation = _ems_.wasmExports?.__async_continuation;
        if (!stackPointer) {
            throw new Error("__stack_pointer was not preserved by the linker or optimizer");
        }
        if (!rtlRestoreContextTag) {
            throw new Error("__coreclr_wasm_rtlrestorecontext_tag was not preserved by the linker or optimizer");
        }
        if (!asyncContinuation) {
            throw new Error("__async_continuation was not preserved by the linker or optimizer");
        }
        const tableStartIndex = _ems_.wasmTable.length;
        _ems_.wasmTable.grow(tableSize);
        webcilImports.__stack_pointer = stackPointer;
        webcilImports.__coreclr_wasm_rtlrestorecontext_tag = rtlRestoreContextTag as unknown as WebAssembly.ImportValue;
        webcilImports.__async_continuation = asyncContinuation as unknown as WebAssembly.ImportValue;
        webcilImports.__indirect_function_table = _ems_.wasmTable;
        webcilImports.__table_base = new WebAssembly.Global({ value: "i32", mutable: false }, tableStartIndex);
    }
    return webcilImports;
}

// Records the table base for R2R images and registers the loaded image for
// BrowserHost_ExternalAssemblyProbe. The engine has already installed the payload (and table slice)
// from the module's active segments during instantiation.
function finishWebcilInstance(instance: WebAssembly.Instance, payloadPtr: number, payloadSize: number, tableSize: number, virtualPath: string): void {
    const webcilVersion = (instance.exports.webcilVersion as WebAssembly.Global).value;
    if (webcilVersion !== webcilWrapperVersion) {
        throw new Error(`Webcil asset '${virtualPath}' has unsupported Webcil wrapper version ${webcilVersion}; expected ${webcilWrapperVersion}.`);
    }

    if (tableSize > 0) {
        // The header's tableBase field lives in linear memory, so no segment can supply it.
        const patchWebcilHeader = instance.exports.patchWebcilHeader as ((ptr: number, size: number) => void) | undefined;
        if (typeof patchWebcilHeader !== "function") {
            throw new Error(`Webcil R2R asset '${virtualPath}' does not export patchWebcilHeader.`);
        }
        patchWebcilHeader(payloadPtr, payloadSize);
    }

    const name = virtualPath.startsWith(browserVirtualAppBase)
        ? virtualPath.substring(browserVirtualAppBase.length)
        : virtualPath.substring(virtualPath.lastIndexOf("/") + 1);
    _ems_.dotnetLogger.debug(`Registered Webcil assembly '${virtualPath}' (name: '${name}') at ${payloadPtr.toString(16)} length ${payloadSize}`);
    loadedAssemblies.set(virtualPath, { ptr: payloadPtr, length: payloadSize });
    loadedAssemblies.set(name, { ptr: payloadPtr, length: payloadSize });
}

export function BrowserHost_ExternalAssemblyProbe(pathPtr: CharPtr, outDataStartPtr: VoidPtrPtr, outSize: VoidPtr): boolean {
    const path = _ems_.UTF8ArrayToString(_ems_.dotnetApi.localHeapViewU8(), pathPtr as any);
    let assembly = loadedAssemblies.get(path);
    if (!assembly) {
        const lastSlash = path.lastIndexOf("/");
        if (lastSlash >= 0) {
            assembly = loadedAssemblies.get(path.substring(lastSlash + 1));
        }
    }
    if (assembly) {
        _ems_.HEAPU32[outDataStartPtr as any >>> 2] = assembly.ptr;
        // int64_t target
        _ems_.HEAPU32[outSize as any >>> 2] = assembly.length;
        _ems_.HEAPU32[((outSize as any) + 4) >>> 2] = 0;
        return true;
    }
    _ems_.dotnetLogger.debug(`Assembly not found: '${path}'`);
    _ems_.HEAPU32[outDataStartPtr as any >>> 2] = 0;
    _ems_.HEAPU32[outSize as any >>> 2] = 0;
    _ems_.HEAPU32[((outSize as any) + 4) >>> 2] = 0;
    return false;
}

export function loadIcuData(bytes: Uint8Array) {
    const sp = _ems_.stackSave();
    try {
        const ptrPtr = _ems_.stackAlloc(sizeOfPtr);
        if (_ems_._posix_memalign(ptrPtr as any, 16, bytes.length)) {
            throw new Error("posix_memalign failed for ICU data");
        }

        const ptr = _ems_.HEAPU32[ptrPtr as any >>> 2];
        _ems_.HEAPU8.set(bytes, ptr >>> 0);

        const result = _ems_._wasm_load_icu_data(ptr as unknown as VoidPtr);
        if (!result) {
            throw new Error("Failed to initialize ICU data");
        }
    } finally {
        _ems_.stackRestore(sp);
    }
}

export function installVfsFile(bytes: Uint8Array, asset: VfsAsset) {
    const virtualName: string = typeof (asset.virtualPath) === "string"
        ? asset.virtualPath
        : asset.name;
    const lastSlash = virtualName.lastIndexOf("/");
    let parentDirectory = (lastSlash > 0)
        ? virtualName.substring(0, lastSlash)
        : browserVirtualAppBase;
    let fileName = (lastSlash > 0)
        ? virtualName.substring(lastSlash + 1)
        : virtualName;
    if (fileName.startsWith("/")) {
        fileName = fileName.substring(1);
    }
    if (!parentDirectory.startsWith("/")) {
        parentDirectory = browserVirtualAppBase + parentDirectory;
    }

    _ems_.dotnetLogger.debug(`Creating file '${fileName}' in directory '${parentDirectory}'`);
    _ems_.FS.createPath("/", parentDirectory, true, true);
    _ems_.FS.createDataFile(parentDirectory, fileName, bytes, true /* canRead */, true /* canWrite */, true /* canOwn */);
}

export async function instantiateWasm(wasmPromise: Promise<Response | WebAssembly.Module>, imports: WebAssembly.Imports): Promise<{ instance: WebAssembly.Instance; module: WebAssembly.Module; }> {
    let instance: WebAssembly.Instance;
    let module: WebAssembly.Module;
    try {
        const input = await wasmPromise;
        if (input instanceof WebAssembly.Module) {
            module = input;
            instance = await WebAssembly.instantiate(module, imports);
            return { instance, module };
        }
        const res = await checkResponseOk(Promise.resolve(input));
        if (!hasInstantiateStreaming || !res.isStreamingOk) {
            const data = await res.arrayBuffer();
            module = await WebAssembly.compile(data);
            instance = await WebAssembly.instantiate(module, imports);
        } else {
            const instantiated = await WebAssembly.instantiateStreaming(res, imports);
            instance = instantiated.instance;
            module = instantiated.module;
        }
        return { instance, module };
    } catch (err) {
        _ems_.dotnetApi.exit(1, err);
        throw err;
    }

    async function checkResponseOk(wasmPromise: Promise<Response> | undefined): Promise<Response & { isStreamingOk?: boolean }> {
        _ems_.dotnetAssert.check(wasmPromise, "WASM binary promise was not initialized");
        const res = (await wasmPromise) as Response & { isStreamingOk?: boolean };
        if (!res || res.ok === false) {
            throw new Error(`Failed to load WebAssembly module. HTTP status: ${res?.status} ${res?.statusText}`);
        }
        res.isStreamingOk = typeof globalThis.Response === "function" && res instanceof globalThis.Response;
        const contentType = res.headers && res.headers.get ? res.headers.get("Content-Type") : undefined;
        if (_ems_.ENVIRONMENT_IS_WEB && contentType !== "application/wasm") {
            _ems_.dotnetLogger.warn("WebAssembly resource does not have the expected content type \"application/wasm\", so falling back to slower ArrayBuffer instantiation.");
            res.isStreamingOk = false;
        }
        return res;
    }
}
