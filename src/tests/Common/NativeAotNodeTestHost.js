// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/**
 * Hosts NativeAOT browser runtime tests under Node.js, without the dotnet.js loader.
 * See src/coreclr/hosts/corerun/wasm/libCorerun.js for the equivalent CoreCLR test host.
 */

/* eslint-disable no-undef */
addToLibrary({
    $NATIVEAOT_TEST_HOST__deps: [
        "$ENV",
        "$dotnetInternals",
        "$dotnetBrowserUtilsExports",
        "$DOTNET",
        "BrowserHost_ShutdownDotnet",
        "exit",
        "_emscripten_runtime_keepalive_clear",
    ],
    $NATIVEAOT_TEST_HOST__postset: "NATIVEAOT_TEST_HOST.selfInitialize()",
    $NATIVEAOT_TEST_HOST: {
        selfInitialize: () => {
            if (ENVIRONMENT_IS_NODE) {
                Object.assign(ENV, process.env);
            }

            // Like corerun, run in invariant mode because no ICU data is staged in the test layout.
            ENV["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "true";

            const originalExit = _exit;
            _exit = (status, implicit) => {
                // SystemJS_ResolveMainPromise can queue an exit after the runtime already exited.
                if (runtimeExited) {
                    throw new ExitStatus(EXITSTATUS);
                }
                // An explicit exit must shut down even when timers are keeping the runtime alive.
                if (!implicit) {
                    DOTNET.isAborting = true;
                    dotnetBrowserUtilsExports.abortBackgroundTimers?.();
                    __emscripten_runtime_keepalive_clear();
                }
                return originalExit(status, implicit);
            };
        },
    },

    // The shared browser PAL reads dotnetInternals during Emscripten initialization.
    $dotnetInternals__deps: ["$createNativeAotTestInternals"],
    $dotnetInternals: "=createNativeAotTestInternals()",
    $createNativeAotTestInternals: () => [{
        Module,
        INTERNAL: {},
        runtimeBuildInfo: {},
        exit: (exitCode, error) => {
            if (error && typeof error.status !== "number") {
                console.error(error);
            }
            if (ENVIRONMENT_IS_NODE) {
                process.exit(exitCode);
            }
        },
    }, []],

    BrowserHost_ShutdownDotnet: (exitCode) => exitCode,
});
extraLibraryFuncs.push("$NATIVEAOT_TEST_HOST");

if (LibraryManager.library.$NODERAWFS) {
    Object.assign(LibraryManager.library.$NODERAWFS, {
        cwd: () => {
            // drop windows drive letter for NODEFS cwd to pretend we are in unix
            const path = process.cwd();
            return NODEFS.isWindows
                ? path.replace(/^[a-zA-Z]:/, "").replace(/\\/g, "/")
                : path;
        }
    });
}
