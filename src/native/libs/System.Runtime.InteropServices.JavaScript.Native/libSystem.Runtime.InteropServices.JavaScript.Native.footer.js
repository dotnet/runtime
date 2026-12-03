//! Licensed to the .NET Foundation under one or more agreements.
//! The .NET Foundation licenses this file to you under the MIT license.

/**
 * This is root of **Emscripten library** that would become part of `dotnet.native.js`
 * It implements interop between JS and .NET
 */

/* eslint-disable no-undef */
function libDotnetInteropFactory() {
    // this executes the function at link time in order to capture exports
    // this is what Emscripten does for linking JS libraries
    // https://emscripten.org/docs/porting/connecting_cpp_and_javascript/Interacting-with-code.html#javascript-limits-in-library-files
    // it would execute the code at link time and call .toString() on functions to move it to the final output
    // this process would loose any closure references, unless they are passed to `__deps` and also explicitly given to the linker
    // JS name mangling and minification also applies, see src\native\rollup.config.defines.js and `reserved` there
    const exports = {};
    libInteropJavaScriptNative(exports);

    let commonDeps = [
        "$DOTNET",
        "SystemInteropJS_GetManagedStackTrace",
        "SystemInteropJS_CallDelegate",
        "SystemInteropJS_CompleteTask",
        "SystemInteropJS_ReleaseJSOwnedObjectByGCHandle",
        "SystemInteropJS_BindAssemblyExports",
        "SystemInteropJS_CallJSExport"
    ];
    const proxiedToMainThread = {
        SystemInteropJS_InvokeJSImportSyncSend: "sync",
        SystemInteropJS_InvokeJSFunctionSend: "sync",
        SystemInteropJS_InvokeJSImportAsyncPost: "async",
        SystemInteropJS_ResolveOrRejectPromisePost: "async",
        SystemInteropJS_CancelPromisePost: "async",
        SystemInteropJS_ReleaseCSOwnedObjectPost: "async",
    };
    const mergeDotnetInterop = {
        $DOTNET_INTEROP: {
            selfInitialize: () => {
                const isWorker = typeof ENVIRONMENT_IS_PTHREAD !== "undefined" && ENVIRONMENT_IS_PTHREAD;
                if (!isWorker && typeof dotnetInternals !== "undefined" && dotnetInternals !== null) {
                    DOTNET_INTEROP.dotnetInternals = dotnetInternals;
                    DOTNET_INTEROP.dotnetInitializeModule(dotnetInternals);
                }
            },
            dotnetInitializeModule: exports.dotnetInitializeModule,
            gitHash: exports.gitHash,
        },
        $DOTNET_INTEROP__postset: "DOTNET_INTEROP.selfInitialize()",
        $DOTNET_INTEROP__deps: commonDeps,
    };
    if (typeof PTHREADS !== "undefined" && PTHREADS) {
        commonDeps.push("SystemInteropJS_PostExportCall", "SystemInteropJS_SendExportCall");
        mergeDotnetInterop.$DOTNET_INTEROP.explicitImports = new Function("_SystemInteropJS_PostExportCall(); _SystemInteropJS_SendExportCall();");
    }

    for (const exportName of Reflect.ownKeys(exports)) {
        const name = String(exportName);
        if (name === "dotnetInitializeModule" || name === "gitHash") continue;
        mergeDotnetInterop[name] = exports[name];
        if (proxiedToMainThread[name]) {
            mergeDotnetInterop[name + "__proxy"] = proxiedToMainThread[name];
        }
    }

    autoAddDeps(mergeDotnetInterop, "$DOTNET_INTEROP");
    addToLibrary(mergeDotnetInterop);
}

libDotnetInteropFactory();
