// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { InternalExchange, LoaderExportsTable } from "./types";
import { InternalExchangeIndex } from "../types";

import { check, debug, error, fastCheck, info, normalizeException, warn } from "../../Common/JavaScript/loader/logging";
import { createPromiseCompletionSource, getPromiseCompletionSource, isControllablePromise } from "../../Common/JavaScript/loader/promise-completion-source";
import { dotnetInitializeModule } from "./index";

// A JSWebWorker realm runs in an Emscripten pthread worker, which has no loader (dotnet.js).
// It loads dotnet.runtime.js on its own and gets the subset of the loader that the interop uses.
// See SystemInteropJS_StartRealm in native/index.ts.
export function dotnetInitializeRealm(internals: InternalExchange): void {
    const notSupported = (): never => {
        throw new Error("Not supported in a JSWebWorker.");
    };
    const loaderExportsTable: LoaderExportsTable = [
        debug,
        info,
        warn,
        error,
        check,
        fastCheck,
        notSupported,
        notSupported,
        notSupported,
        createPromiseCompletionSource,
        isControllablePromise,
        getPromiseCompletionSource,
        () => false,
        () => true,
        () => { },
        notSupported,
        notSupported,
        notSupported,
        normalizeException,
        notSupported,
        notSupported,
    ] as any;
    internals[InternalExchangeIndex.LoaderExportsTable] = loaderExportsTable;
    dotnetInitializeModule(internals);
}
