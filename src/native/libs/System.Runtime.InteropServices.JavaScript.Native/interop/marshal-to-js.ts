// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import BuildConfiguration from "consts:configuration";

import { dotnetBrowserUtilsExports, dotnetLoaderExports, dotnetApi, dotnetAssert, dotnetLogger, Module } from "./cross-module";

import type { BoundMarshalerToJs, JSHandle, JSFunctionSignature, JSMarshalerArgument, JSMarshalerArguments, JSMarshalerType, MarshalerToCs, MarshalerToJs, TypedArray } from "./types";
import { GCHandleNull, JavaScriptMarshalerArgSize, MarshalerKind } from "./types";
import {
    arrayElementSize, csToJsElementBinders, csToJsMarshalers, csToJsTaskBinders, jsinteropDoc, jsInteropState,
    getArg, getArgBool, getArgDate, getArgElementKind, getArgF32, getArgF64, getArgGcHandle, getArgI16, getArgI32, getArgI52, getArgI64Big, getArgIntptr,
    getArgJsHandle, getArgLength, getArgKind, getArgU16, getArgU8,
    bindConverterToJs, nullableToJs,
    setArgKind, setJsHandle,
    isReceiverShouldFree,
} from "./marshal";
import { marshalThrownToCs } from "./marshal-to-cs";
import { lookupJsOwnedObject, getJsHandleFromJSObject, getJSObjectFromJSHandle, registerWithJsvHandle, releaseCSOwnedObject, setupManagedProxy, teardownManagedProxy, proxyDebugSymbol, eagerTaskHandleSymbol } from "./gc-handles";
import { assertRuntimeRunning, fixupPointer, isRuntimeRunning } from "./utils";
import { ArraySegment, ManagedError, ManagedObject, MemoryViewType, Span } from "./marshaled-types";
import { callDelegate } from "./managed-exports";
import { enqueueManagedCall } from "./scheduling";

const _copyArraysToJs = new Map<MarshalerKind, MarshalerToJs>();
const _dynamicArraysToJs = new Map<MarshalerKind, MarshalerToJs>();

export const nullableStringToJs = nullableToJs(marshalStringToJs);
const _nullableCsObjectToJs = nullableToJs(_marshalCsObjectToJs);
const _dynamicTaskToJs = _bindTaskToJs(_nullableCsObjectToJs);

export function initializeMarshalersToJs(): void {
    if (csToJsMarshalers.size == 0) {
        csToJsElementBinders.set(MarshalerKind.Array, _bindArrayToJs);
        csToJsElementBinders.set(MarshalerKind.Span, _bindSpanToJs);
        csToJsElementBinders.set(MarshalerKind.ArraySegment, _bindArraySegmentToJs);
        csToJsTaskBinders.set(MarshalerKind.Task, _bindTaskToJs);
        csToJsTaskBinders.set(MarshalerKind.TaskPreCreated, bindPreCreatedTaskToJs);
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
        csToJsMarshalers.set(MarshalerKind.Action, _marshalDelegateToJs);
        csToJsMarshalers.set(MarshalerKind.Function, _marshalDelegateToJs);
        csToJsMarshalers.set(MarshalerKind.Void, marshalVoidToJs);
        csToJsMarshalers.set(MarshalerKind.Discard, _marshalNullToJs);
        csToJsMarshalers.set(MarshalerKind.DiscardNoWait, _marshalNullToJs);

        _copyArraysToJs.set(MarshalerKind.Byte, _copyArrayToJs(0, () => dotnetApi.localHeapViewU8()));
        _copyArraysToJs.set(MarshalerKind.Int32, _copyArrayToJs(2, () => dotnetApi.localHeapViewI32()));
        _copyArraysToJs.set(MarshalerKind.Double, _copyArrayToJs(3, () => dotnetApi.localHeapViewF64()));
        _copyArraysToJs.set(MarshalerKind.Single, _copyArrayToJs(2, () => dotnetApi.localHeapViewF32()));
        for (const elementKind of [MarshalerKind.String, MarshalerKind.Object, MarshalerKind.JSObject]) {
            _dynamicArraysToJs.set(elementKind, _slotArrayToJs(nullableToJs(csToJsMarshalers.get(elementKind)!)));
        }
        for (const elementKind of [MarshalerKind.Byte, MarshalerKind.Int32, MarshalerKind.Double, MarshalerKind.Single]) {
            _dynamicArraysToJs.set(elementKind, _copyArraysToJs.get(elementKind)!);
        }
    }
}

export function bindArgMarshalToJs(signature: JSFunctionSignature, type: JSMarshalerType, marshalerKind: MarshalerKind, index: number): BoundMarshalerToJs | undefined {
    if (marshalerKind === MarshalerKind.Void || marshalerKind === MarshalerKind.Discard || marshalerKind === MarshalerKind.DiscardNoWait) {
        return undefined;
    }
    // marshalerKind may be a position-specific choice of the caller, such as TaskPreCreated;
    // the converter is called with the args buffer and reads its slot at the offset
    return <any>bindConverterToJs(signature, type, marshalerKind, index * JavaScriptMarshalerArgSize);
}

function _marshalBoolToJs(arg: JSMarshalerArgument): boolean {
    return getArgBool(arg);
}

function _marshalByteToJs(arg: JSMarshalerArgument): number {
    return getArgU8(arg);
}

function _marshalCharToJs(arg: JSMarshalerArgument): number {
    return getArgU16(arg);
}

function _marshalInt16ToJs(arg: JSMarshalerArgument): number {
    return getArgI16(arg);
}

export function marshalInt32ToJs(arg: JSMarshalerArgument): number {
    return getArgI32(arg);
}

function _marshalInt52ToJs(arg: JSMarshalerArgument): number {
    return getArgI52(arg);
}

function _marshalBigint64ToJs(arg: JSMarshalerArgument): bigint {
    return getArgI64Big(arg);
}

function _marshalFloatToJs(arg: JSMarshalerArgument): number {
    return getArgF32(arg);
}

function _marshalDoubleToJs(arg: JSMarshalerArgument): number {
    return getArgF64(arg);
}

function _marshalIntptrToJs(arg: JSMarshalerArgument): number {
    return getArgIntptr(arg);
}

function _marshalNullToJs(): null {
    return null;
}

export function marshalVoidToJs(): void {
    // the result of a plain Task: its promise resolves to undefined
}

function _marshalDatetimeToJs(arg: JSMarshalerArgument): Date {
    return getArgDate(arg);
}

function _marshalDelegateToJs(arg: JSMarshalerArgument, resConverter?: MarshalerToJs, arg1Converter?: MarshalerToCs, arg2Converter?: MarshalerToCs, arg3Converter?: MarshalerToCs, isAsyncDelegate?: boolean): Function {
    const callbackGcHandle = getArgGcHandle(arg);
    let result = lookupJsOwnedObject(callbackGcHandle);
    if (result === null || result === undefined) {
        // this will create new Function for the C# delegate
        const invoke = (arg1Js: any, arg2Js: any, arg3Js: any): any => {
            dotnetAssert.check(!result.isDisposed, "Delegate is disposed and should not be invoked anymore.");
            // arg numbers are shifted by one, the real first is a gc handle of the callback
            return callDelegate(callbackGcHandle, arg1Js, arg2Js, arg3Js, resConverter, arg1Converter, arg2Converter, arg3Converter);
        };
        result = !jsInteropState.deferManagedInterop
            ? invoke
            : isAsyncDelegate
                ? (arg1: unknown, arg2: unknown, arg3: unknown) => enqueueManagedCall(() => invoke(arg1, arg2, arg3))
                : () => {
                    throw new Error("The runtime does not support synchronous calls to managed delegates. Use a delegate that returns Task or Task<T> instead.");
                };
        result.dispose = () => {
            if (!result.isDisposed) {
                result.isDisposed = true;
                teardownManagedProxy(result, callbackGcHandle);
            }
        };
        result.isDisposed = false;
        if (BuildConfiguration === "Debug") {
            (result as any)[proxyDebugSymbol] = `C# Delegate with GCHandle ${callbackGcHandle}`;
        }
        setupManagedProxy(result, callbackGcHandle);
    }

    return result;
}

export class TaskHolder {
    constructor(public promise: Promise<any>, public resolveOrReject: (kind: MarshalerKind, jsHandle: JSHandle, argInner: JSMarshalerArgument) => void) {
    }
}

// A Task is bound by its result type: the converter is made once, with the result's converter, when a method is bound.
function _bindTaskToJs(resConverter: MarshalerToJs): MarshalerToJs {
    return (arg: JSMarshalerArgument): Promise<any> => {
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
    };
}

export function bindPreCreatedTaskToJs(resConverter: MarshalerToJs): MarshalerToJs {
    return (arg: JSMarshalerArgument): Promise<any> => {
        // this path is used when Task is returned from JSExport/call_entry_point
        const holder = createTaskHolder(resConverter);
        const taskHolderJsHandle = getJsHandleFromJSObject(holder);
        if (BuildConfiguration === "Debug") {
            (holder as any)[proxyDebugSymbol] = `TaskHolder with JSHandle ${taskHolderJsHandle}`;
        }
        setJsHandle(arg, taskHolderJsHandle);
        setArgKind(arg, MarshalerKind.TaskPreCreated);
        // the caller only gets the promise back, so it needs a way to find the handle again.
        // storing the number rather than the holder keeps the promise from retaining it.
        (holder.promise as any)[eagerTaskHandleSymbol] = taskHolderJsHandle;
        return holder.promise;
    };
}

// the eagerly created Promise was never handed to managed code, drop its proxy
export function releaseEagerTaskHolder(eagerPromise: Promise<any> | null | undefined): void {
    if (!eagerPromise) return;
    const jsHandle = (eagerPromise as any)[eagerTaskHandleSymbol];
    dotnetAssert.check(jsHandle, "Expected JSHandle on the eagerly created promise");
    (eagerPromise as any)[eagerTaskHandleSymbol] = undefined;
    releaseCSOwnedObject(jsHandle);
}

export function endMarshalTaskToJs(args: JSMarshalerArguments, eagerPromise: Promise<any> | null) {
    // this path is used when Task is returned from JSExport/call_entry_point
    const res = getArg(args, 1);
    const kind = getArgKind(res);

    // if there is no synchronous result, return eagerPromise we created earlier
    if (kind === MarshalerKind.TaskPreCreated) {
        // managed completion owns the handle now; the promise shouldn't keep its number
        (eagerPromise as any)[eagerTaskHandleSymbol] = undefined;
        return eagerPromise;
    }

    // a null Task
    if (kind === MarshalerKind.None) {
        releaseEagerTaskHolder(eagerPromise);
        return null;
    }

    // C# completed the Task during the call: the result or the exception is in this slot, and its own type was moved to ElementType.
    dotnetAssert.fastCheck(kind === MarshalerKind.TaskResolved || kind === MarshalerKind.TaskRejected, () => `Expected synchronous result, got: ${kind}`);
    dotnetAssert.check(eagerPromise, "Expected the eagerly created promise");
    // undo that shift, so that the slot looks like the separate result slot of a later completion
    setArgKind(res, getArgElementKind(res));

    // settle the eager promise through its holder, which captured the result converter from the signature,
    // the same way a later completion does. The holder releases its own handle.
    const jsHandle = (eagerPromise as any)[eagerTaskHandleSymbol];
    (eagerPromise as any)[eagerTaskHandleSymbol] = undefined;
    const holder = getJSObjectFromJSHandle(jsHandle) as TaskHolder;
    dotnetAssert.fastCheck(holder, () => `Cannot find Promise for JSHandle ${jsHandle}`);
    holder.resolveOrReject(kind, jsHandle, res);

    return eagerPromise;
}

function tryMarshalSyncTaskToJs(arg: JSMarshalerArgument, kind: MarshalerKind, resConverter: MarshalerToJs): Promise<any> | false {
    if (kind === MarshalerKind.TaskRejected) {
        // the completed-Task shortcut moved the exception kind into ElementKind
        setArgKind(arg, getArgElementKind(arg));
        return Promise.reject(marshalExceptionToJs(arg));
    }
    if (kind === MarshalerKind.TaskResolved) {
        // this will change the type to the actual type of the result
        setArgKind(arg, getArgElementKind(arg));
        // a throwing converter rejects the promise, as it does for a Task that completes later
        try {
            return Promise.resolve(resConverter(arg));
        } catch (error) {
            return Promise.reject(error);
        }
    }
    return false;
}

function createTaskHolder(resConverter: MarshalerToJs) {
    const pcs = dotnetLoaderExports.createPromiseCompletionSource<any>();
    const holder = new TaskHolder(pcs.promise, (kind, jsHandle, argInner) => {
        // a conversion that throws rejects the promise, and the handle is released either way
        try {
            if (kind === MarshalerKind.TaskRejected) {
                const reason = marshalExceptionToJs(argInner);
                pcs.reject(reason);
            } else if (kind === MarshalerKind.TaskResolved) {
                pcs.resolve(resConverter(argInner));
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

export function marshalStringToJs(arg: JSMarshalerArgument): string {
    const buffer = getArgIntptr(arg);
    const len = getArgLength(arg) * 2;
    const value = dotnetBrowserUtilsExports.utf16ToString(<any>buffer, <any>buffer + len);
    Module._free(buffer as any);
    return value;
}

export function marshalExceptionToJs(arg: JSMarshalerArgument): Error {
    const kind = getArgKind(arg);
    if (kind == MarshalerKind.JSException) {
        // this is JSException roundtrip
        const jsHandle = getArgJsHandle(arg);
        const jsObj = getJSObjectFromJSHandle(jsHandle);
        return jsObj;
    }

    const gcHandle = getArgGcHandle(arg);
    let result = lookupJsOwnedObject(gcHandle);
    if (result === null || result === undefined) {
        // this will create new ManagedError
        const message = marshalStringToJs(arg);
        result = new ManagedError(message);

        if (BuildConfiguration === "Debug") {
            (result as any)[proxyDebugSymbol] = `C# Exception with GCHandle ${gcHandle}`;
        }
        setupManagedProxy(result, gcHandle);
    }

    return result;
}

function _marshalJsObjectToJs(arg: JSMarshalerArgument): any {
    const jsHandle = getArgJsHandle(arg);
    const jsObj = getJSObjectFromJSHandle(jsHandle);
    dotnetAssert.fastCheck(jsObj !== undefined, () => `JS object JSHandle ${jsHandle} was not found`);
    return jsObj;
}

function _marshalCsObjectToJs(arg: JSMarshalerArgument): any {
    const marshalerKind = getArgKind(arg);
    if (marshalerKind == MarshalerKind.JSObject) {
        const jsHandle = getArgJsHandle(arg);
        const jsObj = getJSObjectFromJSHandle(jsHandle);
        return jsObj;
    }

    if (marshalerKind == MarshalerKind.Array) {
        return _marshalDynamicArrayToJs(arg);
    }

    if (marshalerKind == MarshalerKind.Task || marshalerKind == MarshalerKind.TaskResolved || marshalerKind == MarshalerKind.TaskRejected) {
        // a Task<object>: its result is dynamic too
        return _dynamicTaskToJs(arg);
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

// An array, span or segment is bound by its element type, so these pick the converter once, when a method is bound.
function _bindArrayToJs(elementKind: MarshalerKind, elementConverter: MarshalerToJs): MarshalerToJs {
    if (arrayElementSize(elementKind) === JavaScriptMarshalerArgSize) {
        // string, object and JSObject elements each have a slot of their own, which their own converter reads
        return _slotArrayToJs(elementConverter);
    }
    const copyArray = _copyArraysToJs.get(elementKind);
    dotnetAssert.fastCheck(copyArray, () => `Element type ${elementKind} not supported. ${jsinteropDoc}`);
    return copyArray;
}

function _copyArrayToJs(shift: number, heapView: () => Uint8Array | Int32Array | Float32Array | Float64Array): MarshalerToJs {
    return (arg: JSMarshalerArgument): TypedArray => {
        const bufferPtr = getArgIntptr(arg);
        const length = getArgLength(arg);
        const bufferOffset = fixupPointer(bufferPtr, shift);
        const result = heapView().subarray(bufferOffset, bufferOffset + length).slice();//copy
        Module._free(<any>bufferPtr);
        return result;
    };
}

function _slotArrayToJs(elementConverter: MarshalerToJs): MarshalerToJs {
    return (arg: JSMarshalerArgument): Array<any> => {
        const bufferPtr = getArgIntptr(arg);
        const length = getArgLength(arg);
        const result = new Array(length);
        for (let index = 0; index < length; index++) {
            result[index] = elementConverter(getArg(<any>bufferPtr, index));
        }
        Module._free(<any>bufferPtr);
        return result;
    };
}

function _marshalDynamicArrayToJs(arg: JSMarshalerArgument): Array<any> | TypedArray {
    const elementKind = getArgElementKind(arg);
    const converter = _dynamicArraysToJs.get(elementKind);
    dotnetAssert.fastCheck(converter, () => `Element type ${elementKind} not supported. ${jsinteropDoc}`);
    return converter(arg);
}

function _memoryViewTypeOf(elementKind: MarshalerKind): MemoryViewType | undefined {
    switch (elementKind) {
        case MarshalerKind.Byte: return MemoryViewType.Byte;
        case MarshalerKind.Int32: return MemoryViewType.Int32;
        case MarshalerKind.Double: return MemoryViewType.Double;
        case MarshalerKind.Single: return MemoryViewType.Single;
        default: return undefined;
    }
}

function _bindSpanToJs(elementKind: MarshalerKind): MarshalerToJs {
    const viewType = _memoryViewTypeOf(elementKind);
    dotnetAssert.fastCheck(viewType !== undefined, () => `Element type ${elementKind} not supported. ${jsinteropDoc}`);
    return (arg: JSMarshalerArgument): Span => {
        const bufferPtr = getArgIntptr(arg);
        const length = getArgLength(arg);
        return new Span(<any>bufferPtr, length, viewType);
    };
}

function _bindArraySegmentToJs(elementKind: MarshalerKind): MarshalerToJs {
    const viewType = _memoryViewTypeOf(elementKind);
    dotnetAssert.fastCheck(viewType !== undefined, () => `Element type ${elementKind} not supported. ${jsinteropDoc}`);
    return (arg: JSMarshalerArgument): ArraySegment => {
        const isDefault = getArgKind(arg) == MarshalerKind.None;
        const segmentStartPtr = isDefault ? 0 : getArgIntptr(arg);
        const length = isDefault ? 0 : getArgLength(arg);
        const segmentView = new ArraySegment(<any>segmentStartPtr, length, viewType);
        if (isDefault) {
            return segmentView;
        }
        const pinnedArrayHandle = getArgGcHandle(arg);
        if (BuildConfiguration === "Debug") {
            (segmentView as any)[proxyDebugSymbol] = `C# ArraySegment with GCHandle ${pinnedArrayHandle}`;
        }
        setupManagedProxy(segmentView, pinnedArrayHandle);

        return segmentView;
    };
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
        marshalThrownToCs(exc, ex);
    }
}
