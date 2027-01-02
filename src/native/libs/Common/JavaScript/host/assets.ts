// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { CharPtr, VfsAsset, VoidPtr, VoidPtrPtr } from "../types";
import { _ems_ } from "../ems-ambient";

import { browserVirtualAppBase, sizeOfPtr } from "../per-module";
import { readPointer, writePointer } from "./pointers";
import Wasm64 from "consts:wasm64";

const loadedAssemblies: Map<string, { ptr: number, length: number }> = new Map();
const bundledAssemblyPaths: string[] = [];
// Self-installing wrapper version; keep in sync with WebcilConstants.WASM_WRAPPER_VERSION_SELF_INSTALLING.
const webcilWrapperVersion = 2;
const ownerInstalledWebcilWrapperVersion = 3;

export interface ThreadedR2RImage {
    readonly module: WebAssembly.Module;
    readonly payloadPtr: number;
    readonly tableBase: number;
    readonly tableSize: number;
}

export function registerPdbBytes(bytes: Uint8Array, virtualPath: string, shortName: string) {
    const sp = _ems_.stackSave();
    try {
        const ptrPtr = _ems_.stackAlloc(sizeOfPtr);
        if (_ems_._posix_memalign(ptrPtr as any, 16, bytes.length)) {
            throw new Error("posix_memalign failed for PDB");
        }

        const ptr = readPointer(ptrPtr as any);
        _ems_.HEAPU8.set(bytes, ptr);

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

        const ptr = readPointer(ptrPtr as any);
        _ems_.HEAPU8.set(bytes, ptr);

        _ems_.dotnetLogger.debug(`Registered assembly '${virtualPath}' (shortName: '${shortName}') at ${ptr.toString(16)} length ${bytes.length}`);
        loadedAssemblies.set(virtualPath, { ptr, length: bytes.length });
        loadedAssemblies.set(shortName, { ptr, length: bytes.length });
    } finally {
        _ems_.stackRestore(sp);
    }
}

export async function instantiateWebcilModule(module: WebAssembly.Module, memory: WebAssembly.Memory, virtualPath: string, tableSize?: number, payloadSize?: number, isBundle?: boolean): Promise<void> {
    // Boot-config sizes let us reserve the payload and table ranges before instantiation.
    // Assets without a tableSize are IL-only images.
    if (typeof payloadSize !== "number" || payloadSize === 0) {
        throw new Error(`Webcil asset '${virtualPath}' is missing payloadSize in the boot config.`);
    }
    const tableEntries = typeof tableSize === "number" ? tableSize : 0;
    if (isBundle && tableEntries !== 0) {
        throw new Error(`Webcil bundle '${virtualPath}' cannot require a function table.`);
    }

    let payloadPtr = 0;
    try {
        payloadPtr = allocWebcilPayload(payloadSize);
        const imports: WebAssembly.Imports = { webcil: buildWebcilImports(memory, payloadPtr, tableEntries) };
        const instance = await WebAssembly.instantiate(module, imports);
        finishWebcilInstance(instance, payloadPtr, payloadSize, tableEntries, virtualPath, isBundle);
    } catch (err) {
        // Instantiation failed after the payload buffer was allocated; free it to avoid leaking
        // unmanaged memory. (A grown R2R table cannot be shrunk back, but a failed R2R instantiate is fatal.)
        if (payloadPtr !== 0) {
            _ems_._free(payloadPtr as any);
        }
        throw err;
    }
}

// On the runtime owner, before exposing the image to managed code or sending the descriptor to workers.
export async function installThreadedR2RModule(module: WebAssembly.Module, memory: WebAssembly.Memory, virtualPath: string, tableSize: number, payloadSize: number): Promise<ThreadedR2RImage> {
    if (Wasm64 || !Number.isInteger(payloadSize) || payloadSize < 32) {
        throw new Error(`Invalid payload size or address width for threaded ReadyToRun image '${virtualPath}'.`);
    }

    const tableBase = _ems_.wasmTable.length;
    const payloadPtr = allocWebcilPayload(payloadSize);
    try {
        const image: ThreadedR2RImage = { module, payloadPtr, tableBase, tableSize };
        const instance = await instantiateThreadedR2RModule(image, memory);
        const install = instance.exports.installWebcilPayload as (size: number) => void;
        install(payloadSize);
        registerWebcilAssembly(payloadPtr, payloadSize, virtualPath);
        return image;
    } catch (error) {
        _ems_._free(payloadPtr as any);
        throw error;
    }
}

// Each worker has its own function table and globals. It must not install or patch the shared payload.
export async function attachThreadedR2RModule(image: ThreadedR2RImage, memory: WebAssembly.Memory): Promise<void> {
    await instantiateThreadedR2RModule(image, memory);
}

async function instantiateThreadedR2RModule(image: ThreadedR2RImage, memory: WebAssembly.Memory): Promise<WebAssembly.Instance> {
    if (Wasm64 || !Number.isInteger(image.tableSize) || image.tableSize <= 0 ||
        _ems_.wasmTable.length !== image.tableBase) {
        throw new Error(`Cannot reserve threaded ReadyToRun table range at ${image.tableBase} (${image.tableSize} slots); local table length is ${_ems_.wasmTable.length}.`);
    }
    // Reject a version 2 module before instantiation: its active segment would overwrite shared bytes.
    if (!WebAssembly.Module.exports(image.module).some(entry => entry.name === "installWebcilPayload" && entry.kind === "function")) {
        throw new Error("Threaded ReadyToRun requires an owner-installed WebCIL payload.");
    }
    const imports: WebAssembly.Imports = { webcil: buildWebcilImports(memory, image.payloadPtr, image.tableSize) };
    const instance = await WebAssembly.instantiate(image.module, imports);
    const version = (instance.exports.webcilVersion as WebAssembly.Global).value;
    if (version !== ownerInstalledWebcilWrapperVersion) {
        throw new Error(`Unsupported threaded ReadyToRun WebCIL wrapper version ${version}.`);
    }
    return instance;
}

// Allocates a 128-byte-aligned buffer for grouped R2R runtime functions. The pointer is heap memory that
// outlives the stack frame, so it can be passed as the __memory_base import.
function allocWebcilPayload(payloadSize: number): number {
    const sp = _ems_.stackSave();
    try {
        const ptrPtr = _ems_.stackAlloc(sizeOfPtr);
        if (_ems_._posix_memalign(ptrPtr as any, 128, payloadSize)) {
            throw new Error("posix_memalign failed for Webcil payload");
        }
        return readPointer(ptrPtr as any);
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
    const addressType = Wasm64 ? "i64" : "i32";
    const webcilImports: Record<string, WebAssembly.ImportValue> = {
        memory,
        __memory_base: new WebAssembly.Global({ value: addressType, mutable: false }, Wasm64 ? BigInt(payloadPtr) : payloadPtr),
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
        // TypeScript's WebAssembly declarations do not yet describe table64.
        const tableStartIndex = Wasm64
            ? (_ems_.wasmTable.grow as unknown as (delta: bigint) => bigint)(BigInt(tableSize))
            : _ems_.wasmTable.length;
        if (!Wasm64) {
            _ems_.wasmTable.grow(tableSize);
        }
        webcilImports.__stack_pointer = stackPointer;
        webcilImports.__coreclr_wasm_rtlrestorecontext_tag = rtlRestoreContextTag as unknown as WebAssembly.ImportValue;
        webcilImports.__async_continuation = asyncContinuation as unknown as WebAssembly.ImportValue;
        webcilImports.__indirect_function_table = _ems_.wasmTable;
        webcilImports.__table_base = new WebAssembly.Global({ value: addressType, mutable: false }, tableStartIndex);
    }
    return webcilImports;
}

// Records the table base for R2R images and registers the loaded image for
// BrowserHost_ExternalAssemblyProbe. The engine has already installed the payload (and table slice)
// from the module's active segments during instantiation.
function finishWebcilInstance(instance: WebAssembly.Instance, payloadPtr: number, payloadSize: number, tableSize: number, virtualPath: string, isBundle?: boolean): void {
    const webcilVersion = (instance.exports.webcilVersion as WebAssembly.Global).value;
    if (webcilVersion !== webcilWrapperVersion) {
        throw new Error(`Webcil asset '${virtualPath}' has unsupported Webcil wrapper version ${webcilVersion}; expected ${webcilWrapperVersion}.`);
    }

    if (tableSize > 0) {
        // The header's tableBase field lives in linear memory, so no segment can supply it.
        const patchWebcilHeader = instance.exports.patchWebcilHeader as ((ptr: number | bigint, size: number) => void) | undefined;
        if (typeof patchWebcilHeader !== "function") {
            throw new Error(`Webcil R2R asset '${virtualPath}' does not export patchWebcilHeader.`);
        }
        // The payload size is i32 even for a memory64 wrapper.
        patchWebcilHeader(Wasm64 ? BigInt(payloadPtr) : payloadPtr, payloadSize);
    }

    if (isBundle) {
        registerWebcilBundle(payloadPtr, payloadSize, virtualPath);
        return;
    }

    registerWebcilAssembly(payloadPtr, payloadSize, virtualPath);
}

function registerWebcilAssembly(payloadPtr: number, payloadSize: number, virtualPath: string): void {
    const name = virtualPath.startsWith(browserVirtualAppBase)
        ? virtualPath.substring(browserVirtualAppBase.length)
        : virtualPath.substring(virtualPath.lastIndexOf("/") + 1);
    _ems_.dotnetLogger.debug(`Registered Webcil assembly '${virtualPath}' (name: '${name}') at ${payloadPtr.toString(16)} length ${payloadSize}`);
    loadedAssemblies.set(virtualPath, { ptr: payloadPtr, length: payloadSize });
    loadedAssemblies.set(name, { ptr: payloadPtr, length: payloadSize });
}

export function getBundledAssemblyPaths(): readonly string[] {
    return bundledAssemblyPaths;
}

function findLoadedAssembly(path: string): { ptr: number, length: number } | undefined {
    const lastSlash = path.lastIndexOf("/");
    return loadedAssemblies.get(path) ?? (lastSlash >= 0 ? loadedAssemblies.get(path.substring(lastSlash + 1)) : undefined);
}

export function getLoadedAssemblyBytes(path: string): Uint8Array | undefined {
    const assembly = findLoadedAssembly(path);
    return assembly === undefined ? undefined : _ems_.HEAPU8.slice(assembly.ptr, assembly.ptr + assembly.length);
}

function registerWebcilBundle(payloadPtr: number, payloadSize: number, virtualPath: string): void {
    const invalid = () => new Error(`Invalid Webcil bundle '${virtualPath}'.`);
    if (payloadSize < 20) throw invalid();

    const view = new DataView(_ems_.HEAPU8.buffer, payloadPtr, payloadSize);
    if (view.getUint32(0, true) !== 0x42496257 || view.getUint16(4, true) !== 1 || view.getUint16(6, true) !== 0) throw invalid();

    const count = view.getUint32(8, true);
    const stringTableOffset = view.getUint32(12, true);
    const stringTableSize = view.getUint32(16, true);
    if (count > Math.floor((payloadSize - 20) / 16) ||
        stringTableOffset < 20 + count * 16 ||
        stringTableOffset > payloadSize ||
        stringTableSize > payloadSize - stringTableOffset) throw invalid();

    const stringsEnd = stringTableOffset + stringTableSize;
    const names = new Set<string>();
    const entries: { name: string, path: string, offset: number, size: number }[] = [];
    for (let i = 0; i < count; i++) {
        const entryOffset = 20 + i * 16;
        const nameOffset = view.getUint32(entryOffset, true);
        const nameLength = view.getUint32(entryOffset + 4, true);
        const imageOffset = view.getUint32(entryOffset + 8, true);
        const imageSize = view.getUint32(entryOffset + 12, true);
        if (nameLength === 0 || nameOffset > stringTableSize || nameLength > stringTableSize - nameOffset ||
            imageOffset % 16 !== 0 || imageOffset < stringsEnd || imageOffset > payloadSize ||
            imageSize < 32 || imageSize > payloadSize - imageOffset ||
            view.getUint32(imageOffset, true) !== 0x4c496257 ||
            view.getUint16(imageOffset + 4, true) !== 1 || view.getUint16(imageOffset + 6, true) !== 0 ||
            view.getUint32(imageOffset + 28, true) !== 0) throw invalid();

        const nameStart = payloadPtr + stringTableOffset + nameOffset;
        const nameBytes = _ems_.HEAPU8.subarray(nameStart, nameStart + nameLength);
        const decodedName = _ems_.UTF8ArrayToString(nameBytes, 0, nameLength);
        if (/[\uD800-\uDFFF]/u.test(decodedName)) throw invalid();
        // The Emscripten decoder is not strict. Reject malformed UTF-8 and embedded NULs.
        const encodedName = new Uint8Array(nameLength + 1);
        const encodedLength = _ems_.stringToUTF8Array(decodedName, encodedName, 0, encodedName.length);
        // Emscripten's native decoder strips a leading BOM, but its shell fallback does not.
        const hasBom = nameBytes[0] === 0xef && nameBytes[1] === 0xbb && nameBytes[2] === 0xbf;
        const strippedBom = hasBom && encodedLength === nameLength - 3;
        const expectedNameBytes = strippedBom ? nameBytes.subarray(3) : nameBytes;
        if (encodedLength !== expectedNameBytes.length || expectedNameBytes.some((byte, index) => byte === 0 || byte !== encodedName[index])) throw invalid();
        const name = hasBom && !strippedBom ? decodedName.slice(1) : decodedName;
        if (!name.endsWith(".dll") || name.includes("\\") || name.split("").some(character => character.charCodeAt(0) < 0x20) ||
            name.split("/").some(part => part === "" || part === "." || part === "..")) throw invalid();

        const shortName = name.substring(name.lastIndexOf("/") + 1);
        if (names.has(shortName.toLowerCase())) throw invalid();
        names.add(shortName.toLowerCase());
        entries.push({ name, path: browserVirtualAppBase + name, offset: imageOffset, size: imageSize });
    }

    const byOffset = [...entries].sort((a, b) => a.offset - b.offset);
    for (let i = 1; i < byOffset.length; i++) {
        if (byOffset[i - 1].size > byOffset[i].offset - byOffset[i - 1].offset) throw invalid();
    }

    for (const entry of entries) {
        const assembly = { ptr: payloadPtr + entry.offset, length: entry.size };
        const shortName = entry.name.substring(entry.name.lastIndexOf("/") + 1);
        loadedAssemblies.set(entry.path, assembly);
        loadedAssemblies.set(entry.name, assembly);
        loadedAssemblies.set(shortName, assembly);
        bundledAssemblyPaths.push(entry.path);
    }
}

export function BrowserHost_ExternalAssemblyProbe(pathPtr: CharPtr, outDataStartPtr: VoidPtrPtr, outSize: VoidPtr): boolean {
    const path = _ems_.UTF8ArrayToString(_ems_.dotnetApi.localHeapViewU8(), pathPtr as any);
    const assembly = findLoadedAssembly(path);
    if (assembly) {
        writePointer(outDataStartPtr as any, assembly.ptr);
        if (Wasm64) {
            _ems_.HEAP64[Math.floor(Number(outSize) / 8)] = BigInt(assembly.length);
        } else {
            // int64_t target
            _ems_.HEAPU32[outSize as any >>> 2] = assembly.length;
            _ems_.HEAPU32[((outSize as any) + 4) >>> 2] = 0;
        }
        return true;
    }
    _ems_.dotnetLogger.debug(`Assembly not found: '${path}'`);
    writePointer(outDataStartPtr as any, 0);
    if (Wasm64) {
        _ems_.HEAP64[Math.floor(Number(outSize) / 8)] = 0n;
    } else {
        _ems_.HEAPU32[outSize as any >>> 2] = 0;
        _ems_.HEAPU32[((outSize as any) + 4) >>> 2] = 0;
    }
    return false;
}

export function loadIcuData(bytes: Uint8Array) {
    const sp = _ems_.stackSave();
    try {
        const ptrPtr = _ems_.stackAlloc(sizeOfPtr);
        if (_ems_._posix_memalign(ptrPtr as any, 16, bytes.length)) {
            throw new Error("posix_memalign failed for ICU data");
        }

        const ptr = readPointer(ptrPtr as any);
        _ems_.HEAPU8.set(bytes, ptr);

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
