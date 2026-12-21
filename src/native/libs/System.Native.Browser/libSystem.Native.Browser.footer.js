//! Licensed to the .NET Foundation under one or more agreements.
//! The .NET Foundation licenses this file to you under the MIT license.

/**
 * This is root of **Emscripten library** that would become part of `dotnet.native.js`
 * It implements PAL for the VM/runtime.
 */

/* eslint-disable no-undef */
function libDotnetFactory() {
    // this executes the function at link time in order to capture exports
    // this is what Emscripten does for linking JS libraries
    // https://emscripten.org/docs/porting/connecting_cpp_and_javascript/Interacting-with-code.html#javascript-limits-in-library-files
    // it would execute the code at link time and call .toString() on functions to move it to the final output
    // this process would loose any closure references, unless they are passed to `__deps` and also explicitly given to the linker
    // JS name mangling and minification also applies, see src\native\rollup.config.defines.js and `reserved` there
    const exports = {};
    libNativeBrowser(exports);

    let commonDeps = [
        "$FS",
        "$BROWSER_UTILS",
        "$safeSetTimeout",
        "$runtimeKeepalivePop",
        "$wasmTable",
        "SystemJS_ExecuteDiagnosticServerCallback",
        "SystemJS_ScheduleDiagnosticServer",
        "SystemJS_GetMethodName",
        "__funcs_on_exit",
    ];
    if (!exports.wasmEnableThreads) {
        commonDeps.push("SystemJS_ExecuteTimerCallback", "SystemJS_ExecuteBackgroundJobCallback", "SystemJS_ExecuteFinalizationCallback");
    }
    const mergeDotnet = {
        $DOTNET: {
            selfInitialize: () => {
                if (typeof dotnetInternals !== "undefined") {
                    DOTNET.dotnetInternals = dotnetInternals;
                    DOTNET.dotnetInitializeModule(dotnetInternals);
                }
            },
            dotnetInitializeModule: exports.dotnetInitializeModule,
            gitHash: exports.gitHash,
            wasmEnableThreads: exports.wasmEnableThreads,
        },
        $DOTNET__deps: commonDeps,
        $DOTNET__postset: "DOTNET.selfInitialize()",
        // Emscripten converts memory64 BigInt pointers and intptr_t handles to/from JS numbers only
        // for imports with a 'p' in their __sig. Keep these in sync with entrypoints.c; 'p' is i32 on wasm32.
        SystemJS_GetLocaleInfo__sig: "ppipipip",
        SystemJS_RandomBytes__sig: "ipi",
        SystemJS_RejectMainPromise__sig: "vpipi",
        ds_rt_websocket_create__sig: "ip",
        ds_rt_websocket_send__sig: "iipi",
        ds_rt_websocket_recv__sig: "iipi",
        ds_rt_browser_performance_measure__sig: "vpd",
    };

    for (const exportName of Reflect.ownKeys(exports)) {
        const name = String(exportName);
        if (name === "dotnetInitializeModule" || name === "wasmEnableThreads") continue;
        mergeDotnet[name] = exports[name];
    }

    mergeDotnet.SystemJS_ResolveMainPromise__deps = ["SystemJS_ResolveAsyncMainPromise"];
    if (PTHREADS) {
        mergeDotnet.SystemJS_MarkAsyncMain__proxy = "sync";
        mergeDotnet.SystemJS_MarkAsyncMain__sig = "v";
        mergeDotnet.SystemJS_ResolveMainPromise__proxy = "sync";
        mergeDotnet.SystemJS_ResolveMainPromise__sig = "vi";
        mergeDotnet.SystemJS_ResolveAsyncMainPromise__proxy = "sync";
        mergeDotnet.SystemJS_ResolveAsyncMainPromise__sig = "vi";
        mergeDotnet.SystemJS_RejectMainPromise__proxy = "sync";
    }

    autoAddDeps(mergeDotnet, "$DOTNET");
    addToLibrary(mergeDotnet);
}

libDotnetFactory();
