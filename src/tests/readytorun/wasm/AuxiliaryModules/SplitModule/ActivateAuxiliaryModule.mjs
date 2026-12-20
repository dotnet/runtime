// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import assert from "node:assert/strict";
import fs from "node:fs";
import { spawnSync } from "node:child_process";
import { syncBuiltinESMExports } from "node:module";

const OriginalModule = WebAssembly.Module;
const OriginalInstance = WebAssembly.Instance;
const splitModules = new WeakSet();
const auxiliaryFileName = "split-module-cold.wasm";
let imports;
let auxiliary;
let stage = 0;
let nativeChecks = 0;
let interpretedChecks = 0;

WebAssembly.Module = new Proxy(OriginalModule, {
    construct(target, args) {
        const module = Reflect.construct(target, args);
        // Only the primary image names the auxiliary module in its AuxiliaryModuleMetadata.
        if (Buffer.from(args[0]).includes(Buffer.from(`${auxiliaryFileName}\0`)))
            splitModules.add(module);
        return module;
    }
});

WebAssembly.Instance = new Proxy(OriginalInstance, {
    construct(target, args) {
        const instance = Reflect.construct(target, args);
        if (splitModules.has(args[0])) {
            assert.equal(imports, undefined, "Expected one split composite image");
            imports = args[1];
            if (process.env.ENTRYPOINTS_TEST_CORRUPT)
                corruptMetadata(process.env.ENTRYPOINTS_TEST_CORRUPT);
        }
        return instance;
    }
});

const ComponentAssemblies = 115;
const AuxiliaryInstanceMethodEntryPoints = 131;
const AuxiliaryMethodDefEntryPoints = 132;

function findSectionEntry(memory, sections, count, type) {
    for (let i = 0; i < count; i++) {
        if (memory.readUInt32LE(sections + i * 12) === type)
            return sections + i * 12;
    }
    return -1;
}

function corruptMetadata(kind) {
    const memory = Buffer.from(imports.webcil.memory.buffer);
    const base = imports.webcil.__memory_base.value;
    const nameAddress = memory.indexOf(Buffer.from(`${auxiliaryFileName}\0`), base);
    assert.ok(nameAddress >= base);
    // AuxiliaryModuleMetadata has four header fields followed by one entry and then the file name.
    const metadata = nameAddress - 16 - 16;
    assert.equal(memory.readUInt32LE(metadata + 4), 0, "Expected inactive entry points");
    assert.equal(memory.readUInt32LE(metadata + 12), 1, "Expected one auxiliary module");
    assert.equal(memory.readUInt32LE(metadata + 16), nameAddress - base, "Expected the entry to name the auxiliary module");
    assert.equal(memory.readUInt32LE(metadata + 28), 0, "Expected an inactive auxiliary module");

    let header = -1;
    for (let address = base; address + 16 <= nameAddress; address += 4) {
        if (memory.readUInt32LE(address) === 0x00525452 && memory.readUInt32LE(address + 12) < 64 &&
            findSectionEntry(memory, address + 16, memory.readUInt32LE(address + 12), AuxiliaryInstanceMethodEntryPoints) >= 0) {
            assert.equal(header, -1, "Expected a unique ReadyToRun header");
            header = address;
        }
    }
    assert.ok(header >= base);
    const headerSections = header + 16;
    const headerSectionCount = memory.readUInt32LE(header + 12);
    const instances = findSectionEntry(memory, headerSections, headerSectionCount, AuxiliaryInstanceMethodEntryPoints);

    // Corrupt the component whose auxiliary MethodDef table holds entries; empty tables are tolerated at any size.
    const components = findSectionEntry(memory, headerSections, headerSectionCount, ComponentAssemblies);
    assert.ok(components >= 0);
    let methodDefs = -1;
    for (let entry = base + memory.readUInt32LE(components + 4), end = entry + memory.readUInt32LE(components + 8); entry < end; entry += 16) {
        const coreHeader = base + memory.readUInt32LE(entry + 8);
        const candidate = findSectionEntry(memory, coreHeader + 8, memory.readUInt32LE(coreHeader + 4), AuxiliaryMethodDefEntryPoints);
        if (candidate >= 0 && (methodDefs < 0 || memory.readUInt32LE(candidate + 8) > memory.readUInt32LE(methodDefs + 8)))
            methodDefs = candidate;
    }
    assert.ok(methodDefs >= 0);

    switch (kind) {
        case "instance-size":
            memory.writeUInt32LE(0, instances + 8);
            break;
        case "instance-table-size":
            memory.writeUInt32LE(1, instances + 8);
            break;
        case "methoddef-size":
            memory.writeUInt32LE(0, methodDefs + 8);
            break;
        case "methoddef-table-size":
            memory.writeUInt32LE(1, methodDefs + 8);
            break;
        default:
            assert.fail(`Unknown corruption ${kind}`);
    }
}

function activate() {
    assert.ok(imports, "The split composite must have been instantiated");
    auxiliary ??= new OriginalInstance(new OriginalModule(fs.readFileSync(auxiliaryFileName)), imports);
    auxiliary.exports.ActivateModule();
}

const write = process.stdout.write.bind(process.stdout);
const writeSync = fs.writeSync;
let writingStream = false;
let pendingOutput = "";
process.stdout.write = function (chunk, ...args) {
    writingStream = true;
    let result;
    try {
        result = write(chunk, ...args);
    } finally {
        writingStream = false;
    }
    inspectOutput(chunk.toString());
    return result;
};
fs.writeSync = function (fd, buffer, ...args) {
    const result = writeSync(fd, buffer, ...args);
    if (fd === 1 && !writingStream) {
        const text = typeof buffer === "string" ? buffer :
            Buffer.from(buffer.buffer, buffer.byteOffset + (args[0] ?? 0), result).toString();
        inspectOutput(text);
    }
    return result;
};
syncBuiltinESMExports();

function inspectOutput(text) {
    pendingOutput += text;
    let end;
    while ((end = pendingOutput.indexOf("\n")) >= 0) {
        const line = pendingOutput.slice(0, end);
        pendingOutput = pendingOutput.slice(end + 1);
        try {
            inspectLine(line);
        } catch (e) {
            // Exceptions thrown from a write hook are converted to errno by Emscripten; report them directly.
            writeSync(2, `ActivateAuxiliaryModule failure on '${line}': ${e.stack ?? e}\n`);
            process.exit(1);
        }
    }
}

function inspectLine(text) {
    if (text.includes("ENTRYPOINTS_TEST:activate-repeat")) {
        assert.equal(stage++, 1);
        activate();
        activate();
    } else if (text.includes("ENTRYPOINTS_TEST:activate")) {
        assert.equal(stage++, 0);
        activate();
    }
    const check = /ENTRYPOINTS_TEST:check-(native|interpreted):(\d+)/.exec(text);
    if (check) {
        const address = Number(check[2]);
        const memory = new DataView(imports.webcil.memory.buffer);
        // PortableEntryPoint's first field is actualCode; its flags follow three wasm32 pointers.
        const actualCode = memory.getUint32(address, true);
        const prefersInterpreter = (memory.getUint32(address + 12, true) & 4) !== 0;
        if (check[1] === "native") {
            assert.equal(prefersInterpreter, false, "Activated entrypoint still prefers the interpreter");
            assert.ok(actualCode >= imports.webcil.__table_base.value, "Expected a compiled function-table slot");
            nativeChecks++;
        } else {
            assert.equal(prefersInterpreter, true, "Code must remain interpreted until the auxiliary module is active");
            interpretedChecks++;
        }
    }
}

process.on("exit", code => {
    if (code === 100 || code === 0) {
        process.exitCode = 1;
        assert.equal(stage, 2, "All activation stages must execute");
        assert.equal(nativeChecks, 12);
        assert.equal(interpretedChecks, 6);
        process.exitCode = code;
    }
});

if (!process.env.ENTRYPOINTS_TEST_CORRUPT) {
    for (const kind of ["instance-size", "instance-table-size", "methoddef-size", "methoddef-table-size"]) {
        const child = spawnSync(process.execPath, [...process.execArgv, ...process.argv.slice(1)], {
            env: { ...process.env, ENTRYPOINTS_TEST_CORRUPT: kind },
            encoding: "utf8",
            timeout: 120000,
            maxBuffer: 4 * 1024 * 1024
        });
        assert.ifError(child.error);
        assert.notEqual(child.status, 100, `Malformed ${kind} unexpectedly passed`);
        assert.notEqual(child.status, 0, `Malformed ${kind} unexpectedly succeeded`);
        assert.match(child.stdout + child.stderr, /8007000b|BadImageFormat/i,
            `Malformed ${kind} must report a bad image:\n${child.stdout}\n${child.stderr}`);
    }
}
