// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import BuildConfiguration from "consts:configuration";

import { dotnetBrowserUtilsExports, dotnetLoaderExports, dotnetApi, dotnetAssert, dotnetLogger, dotnetInternals, Module } from "./cross-module";
import { InternalExchangeIndex } from "../types";

import type { BoundMarshalerToJs, JSHandle, JSMarshalerArgument, JSMarshalerArguments, JSMarshalerType, MarshalerToCs, MarshalerToJs, TypedArray } from "./types";
import { GCHandleNull, JavaScriptMarshalerArgSize, MarshalerKind } from "./types";
import {
    arrayElementSize, csToJsMarshalers, jsinteropDoc, getMarshalerToCsByKind,
    getArg, getArgBool, getArgDate, getArgElementKind, getArgF32, getArgF64, getArgGcHandle, getArgI16, getArgI32, getArgI52, getArgI64Big, getArgIntptr,
    getArgJsHandle, getArgLength, getArgKind, getArgU16, getArgU8,
    getMarshalerToJsByKind, getSignatureArg1Kind, getSignatureArg2Kind, getSignatureArg3Kind, getSignatureResKind,
    setArgKind, setJsHandle,
    isReceiverShouldFree,
} from "./marshal";
import { marshalExceptionToCs } from "./marshal-to-cs";
import { lookupJsOwnedObject, getJsHandleFromJSObject, getJSObjectFromJSHandle, registerWithJsvHandle, releaseCSOwnedObject, setupManagedProxy, teardownManagedProxy, proxyDebugSymbol, eagerTaskHandleSymbol } from "./gc-handles";
import { assertRuntimeRunning, fixupPointer, isRuntimeRunning } from "./utils";
import { ArraySegment, ManagedError, ManagedObject, MemoryViewType, Span } from "./marshaled-types";
import { callDelegate } from "./managed-exports";

export function initializeMarshalersToJs(): void {
    if (csToJsMarshalers.size == 0) {
        csToJsMarshalers.set(MarshalerKind.Array, _marshalArrayToJs);
        csToJsMarshalers.set(MarshalerKind.Span, _marshalSpanToJs);
        csToJsMarshalers.set(MarshalerKind.ArraySegment, _marshalArraySegmentToJs);
        csToJsMarshalers.set(MarshalerKind.Boolean, _marshalBoolToJs);
        csToJsMarshalers.set(MarshalerKind.Byte, _marshalByteToJs);
        csToJsMarshalers.set(MarshalerKind.Char, _marshalCharToJs);
        csToJsMarshalers.set(MarshalerKind.Int16, _marshalInt16ToJs);
        csToJsMarshalers.set(MarshalerKind.Int32, marshalInt32ToJs);
        csToJsMarshalers.set(MarshalerKind.Int52, _marshalInt52ToJs);
        csToJsMarshalers.set(MarshalerKind.BigInt64, _marshalBigint64ToJs);
        csToJsMarshalers.set(MarshalerKind.Single, _marshalFloatToJs);
        csToJsMarshalers.set(MarshalerKind.IntPtr, _marshalIntptrToJs);
        csToJsMarshalers.set(MarshalerKind.Double, _marshalDoubleToJs);
        csToJsMarshalers.set(MarshalerKind.String, marshalStringToJs);
        csToJsMarshalers.set(MarshalerKind.Exception, marshalExceptionToJs);
        csToJsMarshalers.set(MarshalerKind.JSException, marshalExceptionToJs);
        csToJsMarshalers.set(MarshalerKind.JSObject, _marshalJsObjectToJs);
        csToJsMarshalers.set(MarshalerKind.Object, _marshalCsObjectToJs);
        csToJsMarshalers.set(MarshalerKind.DateTime, _marshalDatetimeToJs);
        csToJsMarshalers.set(MarshalerKind.DateTimeOffset, _marshalDatetimeToJs);
        csToJsMarshalers.set(MarshalerKind.Task, marshalTaskToJs);
        csToJsMarshalers.set(MarshalerKind.TaskRejected, marshalTaskToJs);
        csToJsMarshalers.set(MarshalerKind.TaskResolved, marshalTaskToJs);
        csToJsMarshalers.set(MarshalerKind.TaskPreCreated, beginMarshalTaskToJs);
        csToJsMarshalers.set(MarshalerKind.Action, _marshalDelegateToJs);
        csToJsMarshalers.set(MarshalerKind.Function, _marshalDelegateToJs);
        csToJsMarshalers.set(MarshalerKind.None, _marshalNullToJs);
        csToJsMarshalers.set(MarshalerKind.Void, _marshalNullToJs);
        csToJsMarshalers.set(MarshalerKind.Discard, _marshalNullToJs);
        csToJsMarshalers.set(MarshalerKind.DiscardNoWait, _marshalNullToJs);
    }
}

export function bindArgMarshalToJs(sig: JSMarshalerType, marshalerKind: MarshalerKind, index: number): BoundMarshalerToJs | undefined {
    if (marshalerKind === MarshalerKind.None || marshalerKind === MarshalerKind.Void || marshalerKind === MarshalerKind.Discard || marshalerKind === MarshalerKind.DiscardNoWait) {
        return undefined;
    }

    let resMarshaler: MarshalerToJs | undefined = undefined;
    let arg1Marshaler: MarshalerToCs | undefined = undefined;
    let arg2Marshaler: MarshalerToCs | undefined = undefined;
    let arg3Marshaler: MarshalerToCs | undefined = undefined;

    arg1Marshaler = getMarshalerToCsByKind(getSignatureArg1Kind(sig));
    arg2Marshaler = getMarshalerToCsByKind(getSignatureArg2Kind(sig));
    arg3Marshaler = getMarshalerToCsByKind(getSignatureArg3Kind(sig));
    const marshalerKindRes = getSignatureResKind(sig);
    resMarshaler = getMarshalerToJsByKind(marshalerKindRes);
    if (marshalerKind === MarshalerKind.Nullable) {
        // nullable has nested type information, it's stored in res slot of the signature. The marshaler is the same as for non-nullable primitive type.
        marshalerKind = marshalerKindRes;
    }
    const converter = getMarshalerToJsByKind(marshalerKind)!;
    const elementKind = getSignatureArg1Kind(sig);

    const argOffset = index * JavaScriptMarshalerArgSize;
    return (args: JSMarshalerArguments) => {
        return converter(<any>args + argOffset, elementKind, resMarshaler, arg1Marshaler, arg2Marshaler, arg3Marshaler);
    };
}

function _marshalBoolToJs(arg: JSMarshalerArgument): boolean | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgBool(arg);
}

function _marshalByteToJs(arg: JSMarshalerArgument): number | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgU8(arg);
}

function _marshalCharToJs(arg: JSMarshalerArgument): number | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgU16(arg);
}

function _marshalInt16ToJs(arg: JSMarshalerArgument): number | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgI16(arg);
}

export function marshalInt32ToJs(arg: JSMarshalerArgument): number | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgI32(arg);
}

function _marshalInt52ToJs(arg: JSMarshalerArgument): number | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgI52(arg);
}

function _marshalBigint64ToJs(arg: JSMarshalerArgument): bigint | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgI64Big(arg);
}

function _marshalFloatToJs(arg: JSMarshalerArgument): number | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgF32(arg);
}

function _marshalDoubleToJs(arg: JSMarshalerArgument): number | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgF64(arg);
}

function _marshalIntptrToJs(arg: JSMarshalerArgument): number | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    return getArgIntptr(arg);
}

function _marshalNullToJs(): null {
    return null;
}

function _marshalDatetimeToJs(arg: JSMarshalerArgument): Date | null {
    const kind = getArgKind(arg);
    if (kind === MarshalerKind.None) {
        return null;
    }
    return getArgDate(arg);
}

// NOTE: at the moment, this can't dispatch async calls (with Task/Promise return type). Therefore we don't have to worry about pre-created Task.
function _marshalDelegateToJs(arg: JSMarshalerArgument, _?: MarshalerKind, resConverter?: MarshalerToJs, arg1Converter?: MarshalerToCs, arg2Converter?: MarshalerToCs, arg3Converter?: MarshalerToCs): Function | null {
    const kind = getArgKind(arg);
    if (kind === MarshalerKind.None) {
        return null;
    }

    const gcHandle = getArgGcHandle(arg);
    let result = lookupJsOwnedObject(gcHandle);
    if (result === null || result === undefined) {
        // this will create new Function for the C# delegate
        result = (arg1Js: any, arg2Js: any, arg3Js: any): any => {
            dotnetAssert.check(!result.isDisposed, "Delegate is disposed and should not be invoked anymore.");
            // arg numbers are shifted by one, the real first is a gc handle of the callback
            return callDelegate(gcHandle, arg1Js, arg2Js, arg3Js, resConverter, arg1Converter, arg2Converter, arg3Converter);
        };
        result.dispose = () => {
            if (!result.isDisposed) {
                result.isDisposed = true;
                teardownManagedProxy(result, gcHandle);
            }
        };
        result.isDisposed = false;
        if (BuildConfiguration === "Debug") {
            (result as any)[proxyDebugSymbol] = `C# Delegate with GCHandle ${gcHandle}`;
        }
        setupManagedProxy(result, gcHandle);
    }

    return result;
}

export class TaskHolder {
    constructor(public promise: Promise<any>, public resolveOrReject: (kind: MarshalerKind, jsHandle: JSHandle, argInner: JSMarshalerArgument) => void) {
    }

    dispose(): void {
        const promise = this.promise;
        dotnetAssert.check(dotnetLoaderExports.isControllablePromise(promise), "Expected a controllable Task promise");
        const reason = dotnetInternals[InternalExchangeIndex.WorkerRuntimeContext]?.exitError ?? new Error("Process is being terminated.");
        dotnetLoaderExports.getPromiseCompletionSource(promise).reject(reason);
    }
}

export function marshalTaskToJs(arg: JSMarshalerArgument, _?: MarshalerKind, resConverter?: MarshalerToJs): Promise<any> | null {
    const kind = getArgKind(arg);
    // this path is used only when Task is passed as argument to JSImport and virtual JSHandle would be used
    dotnetAssert.check(kind != MarshalerKind.TaskPreCreated, "Unexpected Task type: TaskPreCreated");

    // if there is synchronous result, return it
    const promise = tryMarshalSyncTaskToJs(arg, kind, resConverter);
    if (promise !== false) {
        return promise;
    }

    const jsvHandle = getArgJsHandle(arg);
    const holder = createTaskHolder(resConverter);
    registerWithJsvHandle(holder, jsvHandle);
    if (BuildConfiguration === "Debug") {
        (holder as any)[proxyDebugSymbol] = `TaskHolder with JSVHandle ${jsvHandle}`;
    }

    return holder.promise;
}

export function beginMarshalTaskToJs(arg: JSMarshalerArgument, _?: MarshalerKind, resConverter?: MarshalerToJs): Promise<any> | null {
    // this path is used when Task is returned from JSExport/call_entry_point
    const holder = createTaskHolder(resConverter);
    const jsHandle = getJsHandleFromJSObject(holder);
    if (BuildConfiguration === "Debug") {
        (holder as any)[proxyDebugSymbol] = `TaskHolder with JSHandle ${jsHandle}`;
    }
    setJsHandle(arg, jsHandle);
    setArgKind(arg, MarshalerKind.TaskPreCreated);
    // the caller only gets the promise back, so it needs a way to find the handle again.
    // storing the number rather than the holder keeps the promise from retaining it.
    (holder.promise as any)[eagerTaskHandleSymbol] = jsHandle;
    return holder.promise;
}

// the eagerly created Promise was never handed to managed code, drop its proxy
export function releaseEagerTaskHolder(eagerPromise: Promise<any> | null | undefined): void {
    if (!eagerPromise) return;
    const jsHandle = (eagerPromise as any)[eagerTaskHandleSymbol];
    dotnetAssert.check(jsHandle, "Expected JSHandle on the eagerly created promise");
    (eagerPromise as any)[eagerTaskHandleSymbol] = undefined;
    releaseCSOwnedObject(jsHandle);
}

export function endMarshalTaskToJs(args: JSMarshalerArguments, resConverter: MarshalerToJs | undefined, eagerPromise: Promise<any> | null) {
    // this path is used when Task is returned from JSExport/call_entry_point
    const res = getArg(args, 1);
    const kind = getArgKind(res);

    // if there is no synchronous result, return eagerPromise we created earlier
    if (kind === MarshalerKind.TaskPreCreated) {
        return eagerPromise;
    }

    // otherwise drop the eagerPromise's handle
    releaseEagerTaskHolder(eagerPromise);

    // get the synchronous result
    const promise = tryMarshalSyncTaskToJs(res, kind, resConverter);

    // make sure we got the result
    dotnetAssert.fastCheck(promise !== false, () => `Expected synchronous result, got: ${kind}`);

    return promise;
}

function tryMarshalSyncTaskToJs(arg: JSMarshalerArgument, kind: MarshalerKind, resConverter?: MarshalerToJs): Promise<any> | null | false {
    if (kind === MarshalerKind.None) {
        return null;
    }
    try {
        if (kind === MarshalerKind.TaskRejected) {
            // the completed-Task shortcut moved the exception kind into ElementKind
            setArgKind(arg, getArgElementKind(arg));
            return Promise.reject(marshalExceptionToJs(arg));
        }
        if (kind === MarshalerKind.TaskResolved) {
            const elementKind = getArgElementKind(arg);
            if (elementKind === MarshalerKind.Void) {
                return Promise.resolve();
            }
            // this will change the type to the actual type of the result
            setArgKind(arg, elementKind);
            if (!resConverter) {
                // when we arrived here from _marshalCsObjectToJs
                resConverter = csToJsMarshalers.get(elementKind);
            }
            dotnetAssert.fastCheck(resConverter, () => `Unknown subConverter for type ${elementKind}. ${jsinteropDoc}`);

            const val = resConverter(arg);
            return Promise.resolve(val);
        }
    } catch (error) {
        return Promise.reject(error);
    }
    return false;
}

function createTaskHolder(resConverter?: MarshalerToJs) {
    const pcs = dotnetLoaderExports.createPromiseCompletionSource<any>();
    const holder = new TaskHolder(pcs.promise, (kind, jsHandle, argInner) => {
        try {
            if (kind === MarshalerKind.TaskRejected) {
                const reason = marshalExceptionToJs(argInner);
                pcs.reject(reason);
            } else if (kind === MarshalerKind.TaskResolved) {
                const elementKind = getArgKind(argInner);
                if (elementKind === MarshalerKind.Void) {
                    pcs.resolve(undefined);
                } else {
                    if (!resConverter) {
                        // when we arrived here from _marshalCsObjectToJs
                        resConverter = csToJsMarshalers.get(elementKind);
                    }
                    dotnetAssert.fastCheck(resConverter, () => `Unknown subConverter for type ${elementKind}. ${jsinteropDoc}`);

                    const jsValue = resConverter!(argInner);
                    pcs.resolve(jsValue);
                }
            } else {
                dotnetAssert.fastCheck(false, () => `Unexpected type ${kind}`);
            }
        } catch (error) {
            pcs.reject(error);
        } finally {
            releaseCSOwnedObject(jsHandle);
        }
    });
    return holder;
}

export function marshalStringToJs(arg: JSMarshalerArgument): string | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    const buffer = getArgIntptr(arg);
    const len = getArgLength(arg) * 2;
    const value = dotnetBrowserUtilsExports.utf16ToString(<any>buffer, <any>buffer + len);
    Module._free(buffer as any);
    return value;
}

export function marshalExceptionToJs(arg: JSMarshalerArgument): Error | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    if (kind == MarshalerKind.JSException) {
        // this is JSException roundtrip
        const jsHandle = getArgJsHandle(arg);
        const jsObj = getJSObjectFromJSHandle(jsHandle);
        if (jsObj !== undefined) return jsObj;
        const context = dotnetInternals[InternalExchangeIndex.WorkerRuntimeContext];
        if (context?.getRemoteError) return context.getRemoteError(Number(jsHandle));
        throw new Error(`JS exception handle ${jsHandle} was not found`);
    }

    const gcHandle = getArgGcHandle(arg);
    let result = lookupJsOwnedObject(gcHandle);
    if (result === null || result === undefined) {
        // this will create new ManagedError
        const message = marshalStringToJs(arg);
        result = new ManagedError(message!);

        if (BuildConfiguration === "Debug") {
            (result as any)[proxyDebugSymbol] = `C# Exception with GCHandle ${gcHandle}`;
        }
        setupManagedProxy(result, gcHandle);
    }

    return result;
}

function getJSObjectForMarshaling(jsHandle: JSHandle): any {
    const jsObj = getJSObjectFromJSHandle(jsHandle);
    if (jsObj === undefined && dotnetInternals[InternalExchangeIndex.WorkerRuntimeContext]) {
        throw new Error(`JS object JSHandle ${jsHandle} is not available in this realm; cross-realm JSObject marshaling is not supported.`);
    }
    return jsObj;
}

function _marshalJsObjectToJs(arg: JSMarshalerArgument): any {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    const jsHandle = getArgJsHandle(arg);
    const jsObj = getJSObjectForMarshaling(jsHandle);
    dotnetAssert.fastCheck(jsObj !== undefined, () => `JS object JSHandle ${jsHandle} was not found`);
    return jsObj;
}

function _marshalCsObjectToJs(arg: JSMarshalerArgument): any {
    const marshalerKind = getArgKind(arg);
    if (marshalerKind == MarshalerKind.None) {
        return null;
    }
    if (marshalerKind == MarshalerKind.JSObject) {
        const jsHandle = getArgJsHandle(arg);
        return getJSObjectForMarshaling(jsHandle);
    }

    if (marshalerKind == MarshalerKind.Array) {
        const elementKind = getArgElementKind(arg);
        return _marshalArrayToJs_impl(arg, elementKind);
    }

    if (marshalerKind == MarshalerKind.Object) {
        const gcHandle = getArgGcHandle(arg);
        if (gcHandle === GCHandleNull) {
            return null;
        }

        // see if we have js owned instance for this gcHandle already
        let result = lookupJsOwnedObject(gcHandle);

        // If the JS object for this gcHandle was already collected (or was never created)
        if (!result) {
            result = new ManagedObject();
            if (BuildConfiguration === "Debug") {
                (result as any)[proxyDebugSymbol] = `C# Object with GCHandle ${gcHandle}`;
            }
            setupManagedProxy(result, gcHandle);
        }

        return result;
    }

    // other types
    const converter = csToJsMarshalers.get(marshalerKind);
    dotnetAssert.fastCheck(converter, () => `Unknown converter for type ${marshalerKind}. ${jsinteropDoc}`);
    return converter(arg);
}

function _marshalArrayToJs(arg: JSMarshalerArgument, elementKind?: MarshalerKind): Array<any> | TypedArray | null {
    dotnetAssert.check(!!elementKind, "Expected valid elementKind parameter");
    return _marshalArrayToJs_impl(arg, elementKind);
}

function _marshalArrayToJs_impl(arg: JSMarshalerArgument, elementKind: MarshalerKind): Array<any> | TypedArray | null {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.None) {
        return null;
    }
    const elementSize = arrayElementSize(elementKind);
    dotnetAssert.fastCheck(elementSize != -1, () => `Element type ${elementKind} not supported`);
    const bufferPtr = getArgIntptr(arg);
    const length = getArgLength(arg);
    let result: Array<any> | TypedArray | null = null;
    if (elementKind == MarshalerKind.String) {
        result = new Array(length);
        for (let index = 0; index < length; index++) {
            const elementArg = getArg(<any>bufferPtr, index);
            result[index] = marshalStringToJs(elementArg);
        }
    } else if (elementKind == MarshalerKind.Object) {
        result = new Array(length);
        for (let index = 0; index < length; index++) {
            const elementArg = getArg(<any>bufferPtr, index);
            result[index] = _marshalCsObjectToJs(elementArg);
        }
    } else if (elementKind == MarshalerKind.JSObject) {
        result = new Array(length);
        for (let index = 0; index < length; index++) {
            const elementArg = getArg(<any>bufferPtr, index);
            result[index] = _marshalJsObjectToJs(elementArg);
        }
    } else if (elementKind == MarshalerKind.Byte) {
        const bufferOffset = fixupPointer(bufferPtr, 0);
        const sourceView = dotnetApi.localHeapViewU8().subarray(bufferOffset, bufferOffset + length);
        result = sourceView.slice();//copy
    } else if (elementKind == MarshalerKind.Int32) {
        const bufferOffset = fixupPointer(bufferPtr, 2);
        const sourceView = dotnetApi.localHeapViewI32().subarray(bufferOffset, bufferOffset + length);
        result = sourceView.slice();//copy
    } else if (elementKind == MarshalerKind.Double) {
        const bufferOffset = fixupPointer(bufferPtr, 3);
        const sourceView = dotnetApi.localHeapViewF64().subarray(bufferOffset, bufferOffset + length);
        result = sourceView.slice();//copy
    } else if (elementKind == MarshalerKind.Single) {
        const bufferOffset = fixupPointer(bufferPtr, 2);
        const sourceView = dotnetApi.localHeapViewF32().subarray(bufferOffset, bufferOffset + length);
        result = sourceView.slice();//copy
    } else {
        throw new Error(`NotImplementedException ${elementKind}. ${jsinteropDoc}`);
    }
    Module._free(<any>bufferPtr);
    return result;
}

function _marshalSpanToJs(arg: JSMarshalerArgument, elementKind?: MarshalerKind): Span {
    dotnetAssert.check(!!elementKind, "Expected valid elementKind parameter");

    const bufferPtr = getArgIntptr(arg);
    const length = getArgLength(arg);
    let result: Span | null = null;
    if (elementKind == MarshalerKind.Byte) {
        result = new Span(<any>bufferPtr, length, MemoryViewType.Byte);
    } else if (elementKind == MarshalerKind.Int32) {
        result = new Span(<any>bufferPtr, length, MemoryViewType.Int32);
    } else if (elementKind == MarshalerKind.Double) {
        result = new Span(<any>bufferPtr, length, MemoryViewType.Double);
    } else if (elementKind == MarshalerKind.Single) {
        result = new Span(<any>bufferPtr, length, MemoryViewType.Single);
    } else {
        throw new Error(`NotImplementedException ${elementKind}. ${jsinteropDoc}`);
    }
    return result;
}

function _marshalArraySegmentToJs(arg: JSMarshalerArgument, elementKind?: MarshalerKind): ArraySegment {
    dotnetAssert.check(!!elementKind, "Expected valid elementKind parameter");

    const isDefault = getArgKind(arg) == MarshalerKind.None;
    const bufferPtr = isDefault ? 0 : getArgIntptr(arg);
    const length = isDefault ? 0 : getArgLength(arg);
    let result: ArraySegment | null = null;
    if (elementKind == MarshalerKind.Byte) {
        result = new ArraySegment(<any>bufferPtr, length, MemoryViewType.Byte);
    } else if (elementKind == MarshalerKind.Int32) {
        result = new ArraySegment(<any>bufferPtr, length, MemoryViewType.Int32);
    } else if (elementKind == MarshalerKind.Double) {
        result = new ArraySegment(<any>bufferPtr, length, MemoryViewType.Double);
    } else if (elementKind == MarshalerKind.Single) {
        result = new ArraySegment(<any>bufferPtr, length, MemoryViewType.Single);
    } else {
        throw new Error(`NotImplementedException ${elementKind}. ${jsinteropDoc}`);
    }
    if (isDefault) {
        return result;
    }
    const gcHandle = getArgGcHandle(arg);
    if (BuildConfiguration === "Debug") {
        (result as any)[proxyDebugSymbol] = `C# ArraySegment with GCHandle ${gcHandle}`;
    }
    setupManagedProxy(result, gcHandle);

    return result;
}

export function resolveOrRejectPromise(args: JSMarshalerArguments): void {
    if (!isRuntimeRunning()) {
        dotnetLogger.debug("This promise resolution/rejection can't be propagated to managed code, .NET runtime already exited.");
        return;
    }
    args = fixupPointer(args, 0);
    const exc = getArg(args, 0);
    // TODO-MT: always false until threads are enabled, only the cross-thread post paths set it.
    const receiverShouldFree = isReceiverShouldFree(args);
    try {
        assertRuntimeRunning();

        const res = getArg(args, 1);
        const argHandle = getArg(args, 2);
        const argValue = getArg(args, 3);

        const kind = getArgKind(argHandle);
        const jsHandle = getArgJsHandle(argHandle);

        const holder = getJSObjectFromJSHandle(jsHandle) as TaskHolder;
        dotnetAssert.fastCheck(holder, () => `Cannot find Promise for JSHandle ${jsHandle}`);

        holder.resolveOrReject(kind, jsHandle, argValue);
        if (receiverShouldFree) {
            // this works together with AllocHGlobal in JSFunctionBinding.ResolveOrRejectPromise
            Module._free(args as any);
        } else {
            setArgKind(res, MarshalerKind.Void);
            setArgKind(exc, MarshalerKind.None);
        }

    } catch (ex: any) {
        if (receiverShouldFree) {
            Module._free(args as any);
            dotnetAssert.fastCheck(false, () => `Failed to resolve or reject promise. ${ex}`);
        }
        marshalExceptionToCs(exc, ex);
    }
}
