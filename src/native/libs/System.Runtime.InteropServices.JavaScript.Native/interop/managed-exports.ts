// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { JSMarshalerArguments, GCHandle, MarshalerToCs, MarshalerToJs, CSFnHandle } from "./types";

import { dotnetApi, dotnetAssert, dotnetBrowserUtilsExports, dotnetInteropJSExports, Module } from "./cross-module";
import { allocStackFrame, getArg, isArgsException, jsInteropState, setArgKind, setGcHandle } from "./marshal";
import { marshalExceptionToCs, marshalStringToCs } from "./marshal-to-cs";
import { beginMarshalTaskToJs, endMarshalTaskToJs, marshalExceptionToJs, marshalInt32ToJs, marshalStringToJs, releaseEagerTaskHolder } from "./marshal-to-js";
import { assertJsInterop, assertRuntimeRunning, isRuntimeRunning } from "./utils";
import { JavaScriptMarshalerArgSize, MarshalerKind } from "./types";

const enum ManagedExport {
    GetManagedStackTrace = 0,
    CallDelegate = 1,
    CompleteTask = 2,
    ReleaseJSOwnedObjectByGCHandle = 3,
    BindAssemblyExports = 4,
    CallJSExport = 5,
}

function deputyThread(): number | undefined {
    return (Module as any).dotnetDeputyThread;
}

function ioThread(): number | undefined {
    return (Module as any).dotnetIoThread;
}

function synchronousCallError(): string | undefined {
    if ((dotnetApi.getConfig() as any).jsThreadBlockingMode === "PreventSynchronousJSExport") {
        return "Cannot call synchronous C# methods.";
    }
    if (jsInteropState.isPendingSynchronousCall) {
        return "Cannot call synchronous C# method from inside a synchronous call to a JS method.";
    }
    return undefined;
}

export function assertSynchronousCallAllowed(): void {
    const error = deputyThread() ? synchronousCallError() : undefined;
    if (error) {
        throw new Error(error);
    }
}

function postExportCall(targetThread: number, managedExport: ManagedExport, methodHandle: number, args: JSMarshalerArguments, size: number): void {
    const bytes = size * JavaScriptMarshalerArgSize;
    const copy = Module._malloc(bytes) as any;
    dotnetApi.localHeapViewU8().copyWithin(copy >>> 0, <any>args >>> 0, (<any>args >>> 0) + bytes);
    dotnetInteropJSExports.SystemInteropJS_PostExportCall(targetThread, managedExport, methodHandle, copy);
}

export function getManagedStackTrace(exceptionGCHandle: GCHandle): string {
    assertRuntimeRunning();
    const deputy = deputyThread();
    if (deputy && synchronousCallError()) {
        return "";
    }
    const sp = Module.stackSave();
    try {
        const size = 3;
        const args = allocStackFrame(size);

        const arg1 = getArg(args, 2);
        setArgKind(arg1, MarshalerKind.Exception);
        setGcHandle(arg1, exceptionGCHandle);

        if (deputy) {
            dotnetInteropJSExports.SystemInteropJS_SendExportCall(deputy, ManagedExport.GetManagedStackTrace, 0, args);
        } else {
            dotnetInteropJSExports.SystemInteropJS_GetManagedStackTrace(args);
        }

        const res = getArg(args, 1);
        return marshalStringToJs(res)!;
    } catch (error: any) {
        // unexpected exception here would be invalid runtime
        if (!error || typeof error.status !== "number") {
            dotnetBrowserUtilsExports.abortPosix(1, error, true);
        }
        throw error;
    } finally {
        if (isRuntimeRunning()) Module.stackRestore(sp);
    }
}

export function releaseJsOwnedObjectByGcHandle(gcHandle: GCHandle, isVirtualHandle: boolean) {
    dotnetAssert.check(gcHandle, "Must be valid gcHandle");
    assertRuntimeRunning();
    const sp = Module.stackSave();
    try {
        const size = 3;
        const args = allocStackFrame(size);
        const arg1 = getArg(args, 2);
        setArgKind(arg1, MarshalerKind.Object);
        setGcHandle(arg1, gcHandle);
        // this must stay synchronous for freeGcvHandle sake, to not use-after-free
        // also on JSWebWorker, because the message could arrive after the worker is terminated and the GCHandle of JSProxyContext is already freed
        const io = ioThread();
        if (io && !isVirtualHandle) {
            postExportCall(io, ManagedExport.ReleaseJSOwnedObjectByGCHandle, 0, args, size);
        } else {
            dotnetInteropJSExports.SystemInteropJS_ReleaseJSOwnedObjectByGCHandle(args);
        }
    } catch (error: any) {
        // unexpected exception here would be invalid runtime
        if (!error || typeof error.status !== "number") {
            dotnetBrowserUtilsExports.abortPosix(1, error, true);
        }
        throw error;
    } finally {
        if (isRuntimeRunning()) Module.stackRestore(sp);
    }
}

export function callDelegate(callbackGcHandle: GCHandle, arg1Js: any, arg2Js: any, arg3Js: any, resConverter?: MarshalerToJs, arg1Converter?: MarshalerToCs, arg2Converter?: MarshalerToCs, arg3Converter?: MarshalerToCs) {
    assertRuntimeRunning();
    assertSynchronousCallAllowed();

    const sp = Module.stackSave();
    try {
        const size = 6;
        const args = allocStackFrame(size);

        const arg1 = getArg(args, 2);
        setArgKind(arg1, MarshalerKind.Object);
        setGcHandle(arg1, callbackGcHandle);
        // payload arg numbers are shifted by one, the real first is a gcHandle of the callback

        if (arg1Converter) {
            const arg2 = getArg(args, 3);
            arg1Converter(arg2, arg1Js);
        }
        if (arg2Converter) {
            const arg3 = getArg(args, 4);
            arg2Converter(arg3, arg2Js);
        }
        if (arg3Converter) {
            const arg4 = getArg(args, 5);
            arg3Converter(arg4, arg3Js);
        }

        try {
            const deputy = deputyThread();
            if (deputy) {
                dotnetInteropJSExports.SystemInteropJS_SendExportCall(deputy, ManagedExport.CallDelegate, 0, args);
            } else {
                dotnetInteropJSExports.SystemInteropJS_CallDelegate(args);
            }
        } catch (error: any) {
            // unexpected exception here would be invalid runtime
            if (!error || typeof error.status !== "number") {
                dotnetBrowserUtilsExports.abortPosix(1, error, true);
            }
            throw error;
        }
        if (isArgsException(args)) {
            const exc = getArg(args, 0);
            throw marshalExceptionToJs(exc);
        }

        if (resConverter) {
            const res = getArg(args, 1);
            return resConverter(res);
        }
    } finally {
        if (isRuntimeRunning()) Module.stackRestore(sp);

    }
}

export function completeTask(holderGcHandle: GCHandle, error?: any, data?: any, resConverter?: MarshalerToCs) {
    assertRuntimeRunning();
    const sp = Module.stackSave();
    try {
        const size = 5;
        const args = allocStackFrame(size);
        const arg1 = getArg(args, 2);
        setArgKind(arg1, MarshalerKind.Object);
        setGcHandle(arg1, holderGcHandle);
        const arg2 = getArg(args, 3);
        if (!error) {
            try {
                setArgKind(arg2, MarshalerKind.None);
                const arg3 = getArg(args, 4);
                dotnetAssert.check(resConverter, "resConverter missing");
                resConverter(arg3, data);
            } catch (e) {
                error = e;
            }
        }
        if (error) {
            marshalExceptionToCs(arg2, error);
        }
        try {
            const io = ioThread();
            if (io) {
                postExportCall(io, ManagedExport.CompleteTask, 0, args, size);
            } else {
                dotnetInteropJSExports.SystemInteropJS_CompleteTask(args);
            }
        } catch (error: any) {
            // unexpected exception here would be invalid runtime
            if (!error || typeof error.status !== "number") {
                dotnetBrowserUtilsExports.abortPosix(1, error, true);
            }
            throw error;
        }
    } finally {
        if (isRuntimeRunning()) Module.stackRestore(sp);
    }
}

export function bindAssemblyExports(assemblyName: string): Promise<void> {
    assertRuntimeRunning();
    const sp = Module.stackSave();
    try {
        const size = 3;
        const args = allocStackFrame(size);
        const res = getArg(args, 1);
        const arg1 = getArg(args, 2);
        marshalStringToCs(arg1, assemblyName);

        // because this is async, we could pre-allocate the promise
        let promise = beginMarshalTaskToJs(res, MarshalerKind.TaskPreCreated);

        try {
            const deputy = deputyThread();
            if (deputy) {
                postExportCall(deputy, ManagedExport.BindAssemblyExports, 0, args, size);
            } else {
                dotnetInteropJSExports.SystemInteropJS_BindAssemblyExports(args);
            }
        } catch (error: any) {
            // unexpected exception here would be invalid runtime
            if (!error || typeof error.status !== "number") {
                dotnetBrowserUtilsExports.abortPosix(1, error, true);
            }
            releaseEagerTaskHolder(promise);
            throw error;
        }
        if (isArgsException(args)) {
            releaseEagerTaskHolder(promise);
            const exc = getArg(args, 0);
            throw marshalExceptionToJs(exc);
        }

        // in case the C# side returned synchronously
        promise = endMarshalTaskToJs(args, marshalInt32ToJs, promise);

        if (promise === null || promise === undefined) {
            promise = Promise.resolve();
        }
        return promise;
    } finally {
        // synchronously
        if (isRuntimeRunning()) Module.stackRestore(sp);
    }
}

export function invokeJSExport(methodHandle: CSFnHandle, args: JSMarshalerArguments, asyncSize?: number): void {
    assertJsInterop();
    const deputy = deputyThread();
    try {
        if (!deputy) {
            dotnetInteropJSExports.SystemInteropJS_CallJSExport(methodHandle, args);
        } else if (asyncSize === undefined) {
            dotnetInteropJSExports.SystemInteropJS_SendExportCall(deputy, ManagedExport.CallJSExport, <any>methodHandle, args);
        } else {
            postExportCall(deputy, ManagedExport.CallJSExport, <any>methodHandle, args, asyncSize);
            return;
        }
    } catch (error: any) {
        // unexpected exception here would be invalid runtime
        if (!error || typeof error.status !== "number") {
            dotnetBrowserUtilsExports.abortPosix(1, error, true);
        }
        throw error;
    }
    if (isArgsException(args)) {
        const exc = getArg(args, 0);
        throw marshalExceptionToJs(exc);
    }
}
