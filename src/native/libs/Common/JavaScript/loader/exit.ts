// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { OnExitListener } from "../types";
import { dotnetLogger, Module, dotnetBrowserUtilsExports, dotnetRuntimeExports, dotnetLoaderExports } from "./cross-module";
import { ENVIRONMENT_IS_NODE, ENVIRONMENT_IS_SHELL, ENVIRONMENT_IS_WEB, globalThisAny } from "./per-module";

export const runtimeState = {
    creatingRuntime: false,
    nativeReady: false,
    dotnetReady: false,
    exitCode: undefined as number | undefined,
    exitReason: undefined as any,
    originalOnAbort: undefined as ((reason: any, extraJson?: string) => void) | undefined,
    originalOnExit: undefined as ((code: number) => void) | undefined,
    onExitListeners: [] as OnExitListener[],
};

export function isExited() {
    return runtimeState.exitCode !== undefined;
}

export function isRuntimeRunning() {
    return runtimeState.dotnetReady && !isExited();
}

export function addOnExitListener(cb: OnExitListener) {
    runtimeState.onExitListeners.push(cb);
}

export function registerExit() {
    runtimeState.originalOnAbort = Module.onAbort;
    runtimeState.originalOnExit = Module.onExit;
    Module.onAbort = onEmAbort;
    Module.onExit = onEmExit;
}

function unregisterExit() {
    if (Module.onAbort === onEmAbort) {
        Module.onAbort = runtimeState.originalOnAbort;
    }
    if (Module.onExit === onEmExit) {
        Module.onExit = runtimeState.originalOnExit;
    }
}

function onEmExit(code: number) {
    if (runtimeState.originalOnExit) {
        runtimeState.originalOnExit(code);
    }
    exitCore(code, runtimeState.exitReason, false);
}

function onEmAbort(reason: any) {
    if (runtimeState.originalOnAbort) {
        runtimeState.originalOnAbort(reason || runtimeState.exitReason);
    }
    abort(1, reason || runtimeState.exitReason);
}

function createExitStatus(exitCode: number, message: string): any {
    const ExitStatus = dotnetBrowserUtilsExports?.getExitStatus?.();
    const ex = typeof ExitStatus === "function"
        ? new ExitStatus(exitCode)
        : new Error("Exit with code " + exitCode + " " + message);
    ex.message = message;
    ex.toString = () => message;
    return ex;
}

export function exit(exitCode: number, reason: any): void {
    const orderly = ENVIRONMENT_IS_WEB && typeof exitCode === "number" && (reason === undefined || reason === null);
    exitCore(exitCode, reason, orderly);
}

export function abort(exitCode: number, reason: unknown): void {
    exitCore(exitCode, reason, false);
}

// WASM-TODO: raise ExceptionHandling.RaiseAppDomainUnhandledExceptionEvent() - also for JS unhandled exceptions ?
function exitCore(exitCode: number, reason: any, orderly: boolean): void {
    // unify shape of the reason object
    const is_object = reason && typeof reason === "object";
    exitCode = (is_object && typeof reason.status === "number")
        ? reason.status
        : exitCode === undefined
            ? -1
            : exitCode;
    const message = (is_object && typeof reason.message === "string")
        ? reason.message
        : "" + reason;
    reason = is_object
        ? reason
        : createExitStatus(exitCode, message);
    reason.status = exitCode;
    if (!reason.message) {
        reason.message = message;
    }

    // don't report this error twice
    const alreadySilent = !!reason.silent;
    const alreadyExisted = isExited();

    // force stack property to be generated before we shut down managed code, or create current stack if it doesn't exist
    let stack;
    if (typeof reason["getManageStack"] === "function" && isRuntimeRunning()) {
        stack = reason.getManageStack();
    } else {
        stack = reason.stack || new Error().stack || "";
    }

    reason.silent = true;
    let shouldQuitNow = true;

    if (!alreadyExisted && !runtimeState.exitReason) {
        runtimeState.exitReason = reason;

        try {
            if (dotnetRuntimeExports && dotnetRuntimeExports.abortInteropTimers) {
                dotnetRuntimeExports.abortInteropTimers();
            }
            if (dotnetBrowserUtilsExports && dotnetBrowserUtilsExports.abortBackgroundTimers) {
                dotnetBrowserUtilsExports.abortBackgroundTimers();
            }
            unregisterExit();
            if (runtimeState.creatingRuntime) {
                dotnetLogger.info(`Aborting startup, reason: ${reason}`);
            }
            if (!alreadySilent) {
                if (runtimeState.onExitListeners.length === 0 && !runtimeState.dotnetReady) {
                    dotnetLogger.error("Exiting during runtime startup: ", message);
                    dotnetLogger.debug(() => stack);
                }
                for (const listener of runtimeState.onExitListeners) {
                    try {
                        if (!listener(exitCode, reason, alreadySilent)) {
                            shouldQuitNow = false;
                        }
                    } catch {
                        // ignore errors from listeners
                    }
                }
            }
            if (runtimeState.creatingRuntime) {
                dotnetLoaderExports.abortStartup(reason);
            }
        } catch (err) {
            dotnetLogger.warn("dotnet.js exit() failed: ", err);
            // don't propagate any failures
        }

        runtimeState.exitCode = exitCode; // this also marks the runtime as not running

        if (shouldQuitNow) {
            quitNow(exitCode, reason, orderly);
        }
    } else if (!alreadySilent) {
        dotnetLogger.debug(`dotnet.js exit() called after previous exit: ${message} ${stack}`);
    }
    throw reason;
}

export function quitNow(exitCode: number, reason?: any, orderly = false): void {
    if (runtimeState.nativeReady && runtimeState.dotnetReady) {
        Module.runtimeKeepalivePop();
        if (dotnetBrowserUtilsExports && dotnetBrowserUtilsExports.abortPosix) {
            dotnetBrowserUtilsExports.abortPosix(exitCode, reason, runtimeState.dotnetReady, orderly);
        }
    }
    if (exitCode !== 0 || !ENVIRONMENT_IS_WEB) {
        if (ENVIRONMENT_IS_SHELL && typeof globalThisAny.quit === "function") {
            globalThisAny.quit(exitCode);
        }
        if (ENVIRONMENT_IS_NODE && globalThis.process && typeof globalThis.process.exit === "function") {
            globalThis.process.exitCode = exitCode;
            globalThis.process.exit(exitCode);
        }
    }
    throw reason;
}
