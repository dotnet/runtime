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
        "$dotnetEnsureWorkerInternals",
        "SystemJS_ExecuteTimerCallback",
        "SystemJS_ExecuteBackgroundJobCallback",
        "SystemJS_ExecuteFinalizationCallback",
        "SystemJS_ExecuteDiagnosticServerCallback",
        "SystemJS_ScheduleDiagnosticServer",
        "SystemJS_GetMethodName",
        "__funcs_on_exit",
    ];
    const mergeDotnet = {
        $DOTNET: {
            selfInitialize: () => {
                if (typeof ENVIRONMENT_IS_PTHREAD !== "undefined" && ENVIRONMENT_IS_PTHREAD) {
                    dotnetEnsureWorkerInternals();
                }
                if (typeof dotnetInternals !== "undefined" && dotnetInternals !== null) {
                    DOTNET.dotnetInternals = dotnetInternals;
                    DOTNET.dotnetInitializeModule(dotnetInternals);
                }
            },
            dotnetInitializeModule: exports.dotnetInitializeModule,
            gitHash: exports.gitHash,
        },
        $DOTNET__deps: commonDeps,
        $DOTNET__postset: "DOTNET.selfInitialize()",
    };

    const hasLoaderOnMainThread = LibraryManager.libraries.some(lib => lib.endsWith("libBrowserHost.js"));
    const proxiedToMainThread = hasLoaderOnMainThread
        ? ["SystemJS_ResolveMainPromise", "SystemJS_RejectMainPromise", "SystemJS_MarkAsyncMain", "SystemJS_ConsoleClear"]
        : [];

    for (const exportName of Reflect.ownKeys(exports)) {
        const name = String(exportName);
        if (name === "dotnetInitializeModule") continue;
        mergeDotnet[name] = exports[name];
        if (proxiedToMainThread.includes(name)) {
            mergeDotnet[name + "__proxy"] = "async";
        }
    }

    autoAddDeps(mergeDotnet, "$DOTNET");
    addToLibrary(mergeDotnet);
}

libDotnetFactory();
