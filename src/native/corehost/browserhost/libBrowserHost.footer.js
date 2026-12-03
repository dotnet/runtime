//! Licensed to the .NET Foundation under one or more agreements.
//! The .NET Foundation licenses this file to you under the MIT license.

/**
 * This is root of **Emscripten library** that would become part of `dotnet.native.js`
 * It implements the corehost and JS related to runtime hosting.
 */

/* eslint-disable no-undef */
function libBrowserHostFactory() {
    // this executes the function at link time in order to capture exports
    // this is what Emscripten does for linking JS libraries
    // https://emscripten.org/docs/porting/connecting_cpp_and_javascript/Interacting-with-code.html#javascript-limits-in-library-files
    // it would execute the code at link time and call .toString() on functions to move it to the final output
    // this process would loose any closure references, unless they are passed to `__deps` and also explicitly given to the linker
    // JS name mangling and minification also applies, see src\native\rollup.config.defines.js and `reserved` there
    const exports = {};
    libBrowserHost(exports);

    // libBrowserHostFn is too complex for acorn-optimizer.mjs to find the dependencies
    // NOTE: wasm_load_icu_data is NOT listed here because it's only available when
    // InvariantGlobalization != true. The loadIcuData() JS code is only called when
    // ICU data is present, so the symbol doesn't need to be a hard link-time dependency.
    let explicitDeps = [
        "BrowserHost_CreateHostContract",
        "BrowserHost_InitializeDotnet",
        "BrowserHost_ExecuteAssembly",
        "BrowserHost_ShutdownDotnet",
    ];
    if (typeof PTHREADS !== "undefined" && PTHREADS) {
        explicitDeps.push("BrowserHost_PostExecuteAssembly", "BrowserHost_StartInitializeDotnet", "pthread_self");
    }
    let commonDeps = [
        "$DOTNET",
        "$ENV",
        "$FS",
        "$libBrowserHostFn",
        ...explicitDeps
    ];
    if (typeof PTHREADS !== "undefined" && PTHREADS) {
        commonDeps.push("$PThread");
    }
    const mergeBrowserHost = {
        $BROWSER_HOST: {
            attachedR2RModules: 0,
            attachR2RModules: () => {
                const modules = dotnetWorkerR2RModules.slice().sort((a, b) => a.tableBase - b.tableBase);
                for (let i = BROWSER_HOST.attachedR2RModules; i < modules.length; i++) {
                    const m = modules[i];
                    if (wasmTable.length < m.tableBase) {
                        wasmTable.grow(m.tableBase - wasmTable.length);
                    }
                    if (wasmTable.length !== m.tableBase) {
                        throw new Error(`Function table of this thread has ${wasmTable.length} entries; image '${m.virtualPath}' expects its slice at ${m.tableBase}`);
                    }
                    wasmTable.grow(m.tableSize);
                    const instance = new WebAssembly.Instance(m.module, {
                        webcil: {
                            memory: wasmMemory,
                            __stack_pointer: wasmExports.__stack_pointer,
                            __coreclr_wasm_rtlrestorecontext_tag: wasmExports.__coreclr_wasm_rtlrestorecontext_tag,
                            __indirect_function_table: wasmTable,
                            __table_base: new WebAssembly.Global({ value: "i32", mutable: false }, m.tableBase),
                            __memory_base: new WebAssembly.Global({ value: "i32", mutable: false }, m.payloadPtr),
                            __async_continuation: wasmExports.__async_continuation,
                        }
                    });
                    if (instance.exports.webcilVersion.value !== 3) {
                        throw new Error(`Image '${m.virtualPath}' has wrapper version ${instance.exports.webcilVersion.value}; a thread can only attach version 3 images`);
                    }
                    BROWSER_HOST.attachedR2RModules++;
                }
            },
            selfInitialize: () => {
                const isWorker = typeof ENVIRONMENT_IS_PTHREAD !== "undefined" && ENVIRONMENT_IS_PTHREAD;
                if (typeof PThread !== "undefined" && !isWorker) {
                    const loadWasmModuleToWorker = PThread.loadWasmModuleToWorker;
                    PThread.loadWasmModuleToWorker = function (worker) {
                        Module["dotnetR2RSealed"] = true;
                        const loaded = loadWasmModuleToWorker.call(PThread, worker);
                        const modules = Module["dotnetR2RModules"];
                        if (modules && modules.length > 0) {
                            worker.postMessage({ dotnetR2RModules: modules });
                        }
                        return loaded;
                    };
                    const allocateUnusedWorker = PThread.allocateUnusedWorker;
                    PThread.allocateUnusedWorker = function () {
                        const url = Module["dotnetNativeModuleUrl"];
                        if (!url) {
                            return allocateUnusedWorker.call(PThread);
                        }
                        const worker = new Worker(new URL(url, typeof location !== "undefined" ? location.href : undefined), {
                            "type": "module",
                            "workerData": "em-pthread",
                            "name": "em-pthread"
                        });
                        worker.workerID = PThread.nextWorkerID++;
                        PThread.unusedWorkers.push(worker);
                        return worker;
                    };
                    const getNewWorker = PThread.getNewWorker;
                    PThread.getNewWorker = function () {
                        const worker = getNewWorker.call(PThread);
                        while (PThread.unusedWorkers.length < (Module["dotnetPThreadPoolUnusedSize"] || 0)) {
                            PThread.allocateUnusedWorker();
                            PThread.loadWasmModuleToWorker(PThread.unusedWorkers[PThread.unusedWorkers.length - 1]);
                        }
                        return worker;
                    };
                }
                if (isWorker) {
                    const threadInitTLS = PThread.threadInitTLS;
                    PThread.threadInitTLS = function () {
                        threadInitTLS.call(PThread);
                        BROWSER_HOST.attachR2RModules();
                    };
                }
                if (!isWorker && typeof dotnetInternals !== "undefined" && dotnetInternals !== null) {
                    BROWSER_HOST.dotnetInternals = dotnetInternals;

                    const exports = {};
                    libBrowserHostFn(exports);
                    exports.dotnetInitializeModule(dotnetInternals);
                    BROWSER_HOST.assignExports(exports, BROWSER_HOST);
                    BROWSER_HOST.externalAssemblyProbe = exports.BrowserHost_ExternalAssemblyProbe;
                }
            },
        },
        $libBrowserHostFn: libBrowserHost,
        $BROWSER_HOST__postset: "BROWSER_HOST.selfInitialize()",
        $BROWSER_HOST__deps: commonDeps,
    };

    let assignExportsBuilder = "";
    let explicitImportsBuilder = "";
    for (const exportName of Reflect.ownKeys(exports)) {
        const name = String(exportName);
        if (name === "dotnetInitializeModule") continue;
        mergeBrowserHost[name] = () => "dummy";
        assignExportsBuilder += `_${String(name)} = exports.${String(name)};\n`;
    }
    for (const importName of explicitDeps) {
        explicitImportsBuilder += `_${importName}();\n`;
    }
    mergeBrowserHost.BrowserHost_ExternalAssemblyProbe = function (pathPtr, outDataStartPtr, outSize) {
        return BROWSER_HOST.externalAssemblyProbe(pathPtr, outDataStartPtr, outSize);
    };
    mergeBrowserHost.BrowserHost_ExternalAssemblyProbe__proxy = "sync";
    mergeBrowserHost.BrowserHost_InitializeDotnetCompleted = function (result, deputyThread, ioThread) {
        BROWSER_HOST.initializeDotnetCompleted(result, deputyThread, ioThread);
    };
    mergeBrowserHost.BrowserHost_InitializeDotnetCompleted__proxy = "async";
    mergeBrowserHost.BrowserHost_InitializeDotnetCompleted__deps = ["$BROWSER_HOST"];
    mergeBrowserHost.BrowserHost_ExecuteAssemblyFailed = function () {
        BROWSER_HOST.dotnetInternals[0].exit(-1, new Error("Failed to execute assembly"));
    };
    mergeBrowserHost.BrowserHost_ExecuteAssemblyFailed__proxy = "async";
    mergeBrowserHost.BrowserHost_ExecuteAssemblyFailed__deps = ["$BROWSER_HOST"];
    mergeBrowserHost.$BROWSER_HOST.assignExports = new Function("exports", assignExportsBuilder);
    mergeBrowserHost.$BROWSER_HOST.explicitImports = new Function(explicitImportsBuilder);

    autoAddDeps(mergeBrowserHost, "$BROWSER_HOST");
    addToLibrary(mergeBrowserHost);
}

libBrowserHostFactory();
