//
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/* eslint-disable no-undef */
/* eslint-disable @typescript-eslint/no-unused-vars */
var fetch = fetch || undefined; var dotnetNativeModuleLoaded = false; var dotnetInternals = null;
var dotnetWorkerR2RModules = [];
if (typeof isPthread !== "undefined" && isPthread) {
    const onR2RModules = (data) => {
        if (data && data.dotnetR2RModules) {
            dotnetWorkerR2RModules.push(...data.dotnetR2RModules);
        }
    };
    if (isNode) {
        (await import('node:worker_threads')).parentPort.on('message', onR2RModules);
    } else {
        self.addEventListener('message', (e) => onR2RModules(e.data));
    }
}
export function dotnetInitializeModule(internals) {
    if (dotnetNativeModuleLoaded) throw new Error("Native module already loaded");
    dotnetNativeModuleLoaded = true;
    if (!Array.isArray(internals)) throw new Error("Expected internals to be an array");
    dotnetInternals = internals;
    const runtimeApi = internals[0/*InternalExchangeIndex.RuntimeAPI*/];
    if (typeof runtimeApi !== "object") throw new Error("Expected internals to have RuntimeAPI");
    if (typeof runtimeApi.Module !== "object") throw new Error("Expected internals to have Module");
    return createDotnetRuntime(runtimeApi.Module);
}
