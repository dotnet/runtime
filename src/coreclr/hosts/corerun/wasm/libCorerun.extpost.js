// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/* eslint-disable no-undef */
/* eslint-disable @typescript-eslint/no-unused-vars */
var dotnetNativeModuleLoaded = false; var dotnetInternals;
var _isNode = typeof process !== 'undefined' && typeof process.versions?.node !== 'undefined';
export function selfRun(moduleConfig) {
    const Module = moduleConfig || {};
    const runtimeApi = {
        Module,
        INTERNAL: {},
        runtimeId: 0,
        runtimeBuildInfo: {
            productVersion: "corerun",
            gitHash: null,
            buildConfiguration: "corerun",
            wasmEnableThreads: false,
            wasmEnableSIMD: true,
            wasmEnableExceptionHandling: true,
        },
        exit: (exitCode, error) => {
            // do not propagate ExitStatus exception
            if (error && typeof error.status !== "number") {
                console.error(error);
            }
            if (_isNode) {
                process.exit(exitCode);
            }
        },
    };
    dotnetInternals = [
        runtimeApi,
        [],
    ];

    // this will create the emscripten emulator and run corerun.cpp main()
    // but the nodejs process will be kept alive by any pending async work
    createDotnetRuntime(runtimeApi.Module);
}

// Emscripten initializes pthread workers itself. In the browser, corerun.html calls selfRun.
if (_isNode && (await import("node:worker_threads")).isMainThread) {
    selfRun();
}
