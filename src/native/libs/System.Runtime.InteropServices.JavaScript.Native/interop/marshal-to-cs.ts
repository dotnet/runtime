// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import BuildConfiguration from "consts:configuration";

import { dotnetBrowserUtilsExports, dotnetApi, dotnetAssert, Module } from "./cross-module";

import type { BoundMarshalerToCs, JSFunctionSignature, JSMarshalerArgument, JSMarshalerArguments, JSMarshalerType, MarshalerToCs, MarshalerToJs, TypedArray } from "./types";
import { JavaScriptMarshalerArgSize, MarshalerKind } from "./types";
import {
    arrayElementSize, bindConverterToCs, getArg,
    getArgKind, getArgGcHandle,
    jsToCsElementBinders, jsToCsMarshalers, jsInteropState, nullableToCs,
    setArgBool, setArgDate, setArgElementKind, setArgF32, setArgF64, setArgI16, setArgI32, setArgI52, setArgI64Big, setArgIntptr, setArgLength, setArgProxyContext,
    setArgKind, setArgU16, setArgU8, setGcHandle, setJsHandle,
    jsinteropDoc,
} from "./marshal";
import { assertNotDisposed, csOwnedJsHandleSymbol, jsOwnedGcHandleSymbol, getJsHandleFromJSObject, allocGcvHandle, setupManagedProxy, boundJsFunctionSymbol, proxyDebugSymbol } from "./gc-handles";
import { fixupPointer } from "./utils";
import { ArraySegment, ManagedError, ManagedObject, MemoryViewType, PromiseHolder, Span } from "./marshaled-types";
import { isThenable } from "./cancelable-promise";

export function initializeMarshalersToCs(): void {
    if (jsToCsMarshalers.size == 0) {
        jsToCsElementBinders.set(MarshalerKind.Array, _bindArrayToCs);
        jsToCsElementBinders.set(MarshalerKind.Span, _bindSpanToCs);
        jsToCsElementBinders.set(MarshalerKind.ArraySegment, _bindArraySegmentToCs);
        jsToCsMarshalers.set(MarshalerKind.Boolean, marshalBoolToCs);
        jsToCsMarshalers.set(MarshalerKind.Byte, _marshalByteToCs);
        jsToCsMarshalers.set(MarshalerKind.Char, _marshalCharToCs);
        jsToCsMarshalers.set(MarshalerKind.Int16, _marshalInt16ToCs);
        jsToCsMarshalers.set(MarshalerKind.Int32, _marshalInt32ToCs);
        jsToCsMarshalers.set(MarshalerKind.Int52, _marshalInt52ToCs);
        jsToCsMarshalers.set(MarshalerKind.BigInt64, _marshalBigint64ToCs);
        jsToCsMarshalers.set(MarshalerKind.Double, _marshalDoubleToCs);
        jsToCsMarshalers.set(MarshalerKind.Single, _marshalFloatToCs);
        jsToCsMarshalers.set(MarshalerKind.IntPtr, marshalIntptrToCs);
        jsToCsMarshalers.set(MarshalerKind.DateTime, _marshalDateTimeToCs);
        jsToCsMarshalers.set(MarshalerKind.DateTimeOffset, _marshalDateTimeOffsetToCs);
        jsToCsMarshalers.set(MarshalerKind.String, marshalStringToCs);
        jsToCsMarshalers.set(MarshalerKind.Exception, marshalExceptionToCs);
        jsToCsMarshalers.set(MarshalerKind.JSException, marshalExceptionToCs);
        jsToCsMarshalers.set(MarshalerKind.JSObject, marshalJsObjectToCs);
        jsToCsMarshalers.set(MarshalerKind.Object, marshalCsObjectToCs);
        jsToCsMarshalers.set(MarshalerKind.Task, marshalTaskToCs);
        jsToCsMarshalers.set(MarshalerKind.TaskResolved, marshalTaskToCs);
        jsToCsMarshalers.set(MarshalerKind.TaskRejected, marshalTaskToCs);
        jsToCsMarshalers.set(MarshalerKind.Action, _marshalFunctionToCs);
        jsToCsMarshalers.set(MarshalerKind.Function, _marshalFunctionToCs);
        jsToCsMarshalers.set(MarshalerKind.None, _marshalNullToCs);// also void
        jsToCsMarshalers.set(MarshalerKind.Discard, _marshalNullToCs);// also void
        jsToCsMarshalers.set(MarshalerKind.Void, _marshalNullToCs);// also void
        jsToCsMarshalers.set(MarshalerKind.DiscardNoWait, _marshalNullToCs);// also void

        _copyArraysToCs.set(MarshalerKind.Byte, _copyArrayToCs(MarshalerKind.Byte, 0, Uint8Array, () => dotnetApi.localHeapViewU8()));
        _copyArraysToCs.set(MarshalerKind.Int32, _copyArrayToCs(MarshalerKind.Int32, 2, Int32Array, () => dotnetApi.localHeapViewI32()));
        _copyArraysToCs.set(MarshalerKind.Double, _copyArrayToCs(MarshalerKind.Double, 3, Float64Array, () => dotnetApi.localHeapViewF64()));
        _copyArraysToCs.set(MarshalerKind.Single, _copyArrayToCs(MarshalerKind.Single, 2, Float32Array, () => dotnetApi.localHeapViewF32()));
        _dynamicArraysToCs.set(MarshalerKind.Object, _slotArrayToCs(MarshalerKind.Object, nullableToCs(jsToCsMarshalers.get(MarshalerKind.Object)!)));
        for (const elementKind of [MarshalerKind.Byte, MarshalerKind.Int32, MarshalerKind.Double, MarshalerKind.Single]) {
            _dynamicArraysToCs.set(elementKind, _copyArraysToCs.get(elementKind)!);
        }
    }
}

export function bindArgMarshalToCs(signature: JSFunctionSignature, type: JSMarshalerType, marshalerKind: MarshalerKind, index: number): BoundMarshalerToCs | undefined {
    if (marshalerKind === MarshalerKind.None || marshalerKind === MarshalerKind.Void || marshalerKind === MarshalerKind.Discard || marshalerKind === MarshalerKind.DiscardNoWait) {
        return undefined;
    }
    // the converter is called with the args buffer and reads its slot at the offset
    return <any>bindConverterToCs(signature, type, marshalerKind, index * JavaScriptMarshalerArgSize);
}

export function marshalBoolToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.Boolean);
        setArgBool(arg, value);
    }
}

function _marshalByteToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.Byte);
        setArgU8(arg, value);
    }
}

function _marshalCharToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.Char);
        setArgU16(arg, value);
    }
}

function _marshalInt16ToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.Int16);
        setArgI16(arg, value);
    }
}

function _marshalInt32ToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.Int32);
        setArgI32(arg, value);
    }
}

function _marshalInt52ToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.Int52);
        setArgI52(arg, value);
    }
}

function _marshalBigint64ToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.BigInt64);
        setArgI64Big(arg, value);
    }
}

function _marshalDoubleToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.Double);
        setArgF64(arg, value);
    }
}

function _marshalFloatToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.Single);
        setArgF32(arg, value);
    }
}

export function marshalIntptrToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.IntPtr);
        setArgIntptr(arg, value);
    }
}

function _marshalDateTimeToCs(arg: JSMarshalerArgument, value: Date): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        dotnetAssert.check(value instanceof Date, "Value is not a Date");
        setArgKind(arg, MarshalerKind.DateTime);
        setArgDate(arg, value);
    }
}

function _marshalDateTimeOffsetToCs(arg: JSMarshalerArgument, value: Date): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        dotnetAssert.check(value instanceof Date, "Value is not a Date");
        setArgKind(arg, MarshalerKind.DateTimeOffset);
        setArgDate(arg, value);
    }
}

export function marshalStringToCs(arg: JSMarshalerArgument, value: string) {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        setArgKind(arg, MarshalerKind.String);
        dotnetAssert.check(typeof value === "string", "Value is not a String");
        _marshalStringToCsImpl(arg, value);
    }
}

function _marshalStringToCsImpl(arg: JSMarshalerArgument, value: string) {
    const bufferLen = value.length * 2;
    const buffer = Module._malloc(bufferLen);// together with Marshal.FreeHGlobal
    dotnetBrowserUtilsExports.stringToUTF16(buffer as any, buffer as any + bufferLen, value);
    setArgIntptr(arg, buffer);
    setArgLength(arg, value.length);
}

function _marshalNullToCs(arg: JSMarshalerArgument) {
    setArgKind(arg, MarshalerKind.None);
}

function _marshalFunctionToCs(arg: JSMarshalerArgument, value: Function, resConverter?: MarshalerToCs, arg1Converter?: MarshalerToJs, arg2Converter?: MarshalerToJs, arg3Converter?: MarshalerToJs): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
        return;
    }
    dotnetAssert.check(value && value instanceof Function, "Value is not a Function");

    // TODO: we could try to cache value -> existing JSHandle
    const wrapper: any = function delegateWrapper(args: JSMarshalerArguments) {
        const exc = getArg(args, 0);
        const res = getArg(args, 1);
        const arg1 = getArg(args, 2);
        const arg2 = getArg(args, 3);
        const arg3 = getArg(args, 4);

        const previousPendingSynchronousCall = jsInteropState.isPendingSynchronousCall;
        try {
            dotnetAssert.check(!wrapper.isDisposed, "Function is disposed and should not be invoked anymore.");

            let arg1Js: any = undefined;
            let arg2Js: any = undefined;
            let arg3Js: any = undefined;
            if (arg1Converter) {
                arg1Js = arg1Converter(arg1);
            }
            if (arg2Converter) {
                arg2Js = arg2Converter(arg2);
            }
            if (arg3Converter) {
                arg3Js = arg3Converter(arg3);
            }
            jsInteropState.isPendingSynchronousCall = true; // this is always synchronous call for now
            const resJs = value(arg1Js, arg2Js, arg3Js);
            if (resConverter) {
                resConverter(res, resJs);
            }

        } catch (ex) {
            marshalThrownToCs(exc, ex);
        } finally {
            jsInteropState.isPendingSynchronousCall = previousPendingSynchronousCall;
        }
    };

    wrapper[boundJsFunctionSymbol] = true;
    wrapper.isDisposed = false;
    wrapper.dispose = () => {
        wrapper.isDisposed = true;
    };
    const boundFunctionHandle = getJsHandleFromJSObject(wrapper)!;
    if (BuildConfiguration === "Debug") {
        const anyValue = value as any;
        if (anyValue[proxyDebugSymbol] === undefined) {
            wrapper[proxyDebugSymbol] = `Proxy of JS Function with JSHandle ${boundFunctionHandle}`;
        } else {
            wrapper[proxyDebugSymbol] = anyValue[proxyDebugSymbol];
        }
    }
    setJsHandle(arg, boundFunctionHandle);
    setArgKind(arg, MarshalerKind.Function);//TODO or action ?
}

export function marshalTaskToCs(arg: JSMarshalerArgument, value: Promise<any>, resConverter?: MarshalerToCs) {
    const handleIsPreallocated = getArgKind(arg) == MarshalerKind.TaskPreCreated;
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
        return;
    }
    dotnetAssert.check(isThenable(value), "Value is not a Promise");

    const gcHandle = handleIsPreallocated ? getArgGcHandle(arg) : allocGcvHandle();
    if (!handleIsPreallocated) {
        setGcHandle(arg, gcHandle);
        setArgKind(arg, MarshalerKind.Task);
    }

    dotnetAssert.check(resConverter, "Expected the converter of the Task's result");
    const holder = new PromiseHolder(value, gcHandle, resConverter!);
    setupManagedProxy(holder, gcHandle);

    if (BuildConfiguration === "Debug") {
        (holder as any)[proxyDebugSymbol] = `PromiseHolder with GCHandle ${gcHandle}`;
    }

    value.then(data => holder.resolve(data), reason => holder.reject(reason));
}

const _nullableCsObjectToCs = nullableToCs(marshalCsObjectToCs);

export function marshalExceptionToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else if (value instanceof ManagedError) {
        setArgKind(arg, MarshalerKind.Exception);
        // this is managed exception round-trip
        const gcHandle = assertNotDisposed(value);
        setGcHandle(arg, gcHandle);
    } else {
        dotnetAssert.fastCheck(typeof value === "object" || typeof value === "string", () => `Value is not an Error ${typeof value}`);
        setArgKind(arg, MarshalerKind.JSException);
        const message = value.toString();
        _marshalStringToCsImpl(arg, message);
        const knownJsHandle = value[csOwnedJsHandleSymbol];
        if (knownJsHandle) {
            setJsHandle(arg, knownJsHandle);
        } else {
            const jsHandle = getJsHandleFromJSObject(value)!;
            if (BuildConfiguration === "Debug" && Object.isExtensible(value)) {
                value[proxyDebugSymbol] = `JS Error with JSHandle ${jsHandle}`;
            }
            setJsHandle(arg, jsHandle);
        }
    }
}

function safeToString(value: any): string {
    try {
        return String(value);
    } catch {
        try {
            return Object.prototype.toString.call(value);
        } catch {
            return `${typeof value} failed to convert to string`;
        }
    }
}

function isError(value: unknown): boolean {
    try {
        if (typeof Error.isError === "function") {
            return Error.isError(value);
        }

        // Older engines expose the Error brand through Object.prototype.toString, unless a tag overrides it.
        return value instanceof Error
            || (typeof DOMException === "function" && value instanceof DOMException)
            || (typeof value === "object" && value !== null && !(Symbol.toStringTag in value)
                && Object.prototype.toString.call(value) === "[object Error]");
    } catch {
        return false;
    }
}

// Marshals any value thrown (or rejected) by JS to the exception slot, wrapping a value that is not an Error in one.
export function marshalThrownToCs(arg: JSMarshalerArgument, thrown: any): void {
    // the JSException keeps a proxy of the value: an Error works as one (it has a stack and comes back to JS as an Error), null, undefined, 0, false and "" do not
    marshalExceptionToCs(arg, isError(thrown) ? thrown : new Error(safeToString(thrown), { cause: thrown }));
}

export function marshalJsObjectToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === undefined || value === null) {
        setArgKind(arg, MarshalerKind.None);
        setArgProxyContext(arg);
    } else {
        // if value was ManagedObject, it would be double proxied, but the C# signature requires that
        dotnetAssert.fastCheck(value[jsOwnedGcHandleSymbol] === undefined, () => `JSObject proxy of ManagedObject proxy is not supported. ${jsinteropDoc}`);
        dotnetAssert.fastCheck(typeof value === "function" || typeof value === "object", () => `JSObject proxy of ${typeof value} is not supported`);

        setArgKind(arg, MarshalerKind.JSObject);
        const jsHandle = getJsHandleFromJSObject(value)!;
        if (BuildConfiguration === "Debug" && Object.isExtensible(value)) {
            value[proxyDebugSymbol] = `JS Object with JSHandle ${jsHandle}`;
        }
        setJsHandle(arg, jsHandle);
    }
}

export function marshalCsObjectToCs(arg: JSMarshalerArgument, value: any): void {
    if (value === undefined || value === null) {
        setArgKind(arg, MarshalerKind.None);
        setArgProxyContext(arg);
    } else {
        const gcHandle = value[jsOwnedGcHandleSymbol];
        const jsType = typeof (value);
        if (gcHandle === undefined) {
            if (jsType === "string" || jsType === "symbol") {
                setArgKind(arg, MarshalerKind.String);
                _marshalStringToCsImpl(arg, value);
            } else if (jsType === "number") {
                setArgKind(arg, MarshalerKind.Double);
                setArgF64(arg, value);
            } else if (jsType === "bigint") {
                // we do it because not all bigint values could fit into Int64
                throw new Error("NotImplementedException: bigint");
            } else if (jsType === "boolean") {
                setArgKind(arg, MarshalerKind.Boolean);
                setArgBool(arg, value);
            } else if (value instanceof Date) {
                setArgKind(arg, MarshalerKind.DateTime);
                setArgDate(arg, value);
            } else if (value instanceof Error) {
                marshalExceptionToCs(arg, value);
            } else if (value instanceof Uint8Array) {
                _dynamicArraysToCs.get(MarshalerKind.Byte)!(arg, value);
            } else if (value instanceof Float64Array) {
                _dynamicArraysToCs.get(MarshalerKind.Double)!(arg, value);
            } else if (value instanceof Float32Array) {
                _dynamicArraysToCs.get(MarshalerKind.Single)!(arg, value);
            } else if (value instanceof Int32Array) {
                _dynamicArraysToCs.get(MarshalerKind.Int32)!(arg, value);
            } else if (Array.isArray(value)) {
                _dynamicArraysToCs.get(MarshalerKind.Object)!(arg, value);
            } else if (value instanceof Int16Array
                || value instanceof Int8Array
                || value instanceof Uint8ClampedArray
                || value instanceof Uint16Array
                || value instanceof Uint32Array
            ) {
                throw new Error("NotImplementedException: TypedArray");
            } else if (isThenable(value)) {
                // a Task<object>: its result is dynamic too
                marshalTaskToCs(arg, value, _nullableCsObjectToCs);
            } else if (value instanceof Span) {
                throw new Error("NotImplementedException: Span");
            } else if (jsType == "object") {
                const jsHandle = getJsHandleFromJSObject(value);
                setArgKind(arg, MarshalerKind.JSObject);
                if (BuildConfiguration === "Debug" && Object.isExtensible(value)) {
                    value[proxyDebugSymbol] = `JS Object with JSHandle ${jsHandle}`;
                }
                setJsHandle(arg, jsHandle);
            } else {
                throw new Error(`JSObject proxy is not supported for ${jsType} ${value}`);
            }
        } else {
            assertNotDisposed(value);
            if (value instanceof ArraySegment) {
                throw new Error("NotImplementedException: ArraySegment. " + jsinteropDoc);
            } else if (value instanceof ManagedError) {
                setArgKind(arg, MarshalerKind.Exception);
                setGcHandle(arg, gcHandle);
            } else if (value instanceof ManagedObject) {
                setArgKind(arg, MarshalerKind.Object);
                setGcHandle(arg, gcHandle);
            } else {
                throw new Error("NotImplementedException " + jsType + ". " + jsinteropDoc);
            }
        }
    }
}

// An array, span or segment is bound by its element type, so these pick the converter once, when a method is bound.
function _bindArrayToCs(elementKind: MarshalerKind, elementConverter: MarshalerToCs | undefined): MarshalerToCs {
    if (arrayElementSize(elementKind) === JavaScriptMarshalerArgSize) {
        // string, object and JSObject elements each get a slot of their own, which their own converter writes
        dotnetAssert.check(elementConverter, "Expected an element converter");
        return _slotArrayToCs(elementKind, elementConverter!);
    }
    const copyArray = _copyArraysToCs.get(elementKind);
    dotnetAssert.fastCheck(copyArray, () => `Element type ${elementKind} not supported. ${jsinteropDoc}`);
    return copyArray;
}

// numeric elements are copied in one go, by element type
const _copyArraysToCs = new Map<MarshalerKind, MarshalerToCs>();

function _copyArrayToCs(elementKind: MarshalerKind, shift: number, typedArray: Function, heapView: () => Uint8Array | Int32Array | Float32Array | Float64Array): MarshalerToCs {
    const elementSize = arrayElementSize(elementKind);
    const notAnArray = "Value is not an Array or " + typedArray.name;
    return (arg: JSMarshalerArgument, value: Array<any> | TypedArray | undefined | null): void => {
        if (value === null || value === undefined) {
            setArgKind(arg, MarshalerKind.None);
            return;
        }
        dotnetAssert.check(Array.isArray(value) || value instanceof typedArray, notAnArray);
        const length = value.length;
        const bufferPtr = Module._malloc(elementSize * length) as any;
        const bufferOffset = fixupPointer(bufferPtr, shift);
        heapView().subarray(bufferOffset, bufferOffset + length).set(value);
        _setArgArray(arg, bufferPtr, elementKind, length);
    };
}

function _slotArrayToCs(elementKind: MarshalerKind, elementConverter: MarshalerToCs): MarshalerToCs {
    return (arg: JSMarshalerArgument, value: Array<any> | undefined | null): void => {
        if (value === null || value === undefined) {
            setArgKind(arg, MarshalerKind.None);
            return;
        }
        dotnetAssert.check(Array.isArray(value), "Value is not an Array");
        const length = value.length;
        const bufferLength = JavaScriptMarshalerArgSize * length;
        const bufferPtr = Module._malloc(bufferLength) as any;
        dotnetBrowserUtilsExports.zeroRegion(bufferPtr, bufferLength);
        for (let index = 0; index < length; index++) {
            elementConverter(getArg(bufferPtr, index), value[index]);
        }
        _setArgArray(arg, bufferPtr, elementKind, length);
    };
}

function _setArgArray(arg: JSMarshalerArgument, bufferPtr: any, elementKind: MarshalerKind, length: number): void {
    setArgIntptr(arg, bufferPtr);
    setArgKind(arg, MarshalerKind.Array);
    setArgElementKind(arg, elementKind);
    setArgLength(arg, length);
}

// The dynamic object path picks an array's element type from the JS value, and looks the converter up here.
const _dynamicArraysToCs = new Map<MarshalerKind, MarshalerToCs>();

function _bindSpanToCs(elementKind: MarshalerKind): MarshalerToCs {
    return (arg: JSMarshalerArgument, value: Span): void => {
        dotnetAssert.check(!value.isDisposed, "ObjectDisposedException");
        checkViewType(elementKind, value._viewType);

        setArgKind(arg, MarshalerKind.Span);
        setArgIntptr(arg, value._pointer);
        setArgLength(arg, value.length);
    };
}

// this only supports round-trip
function _bindArraySegmentToCs(elementKind: MarshalerKind): MarshalerToCs {
    return (arg: JSMarshalerArgument, value: ArraySegment): void => {
        const gcHandle = assertNotDisposed(value);
        if (gcHandle === undefined) {
            checkViewType(elementKind, value._viewType);
            setArgKind(arg, MarshalerKind.None);
            return;
        }
        dotnetAssert.check(gcHandle, "Only roundtrip of ArraySegment instance created by C#");
        checkViewType(elementKind, value._viewType);
        setArgKind(arg, MarshalerKind.ArraySegment);
        setArgIntptr(arg, value._pointer);
        setArgLength(arg, value.length);
        setGcHandle(arg, gcHandle);
    };
}

function checkViewType(elementKind: MarshalerKind, viewType: MemoryViewType) {
    if (elementKind == MarshalerKind.Byte) {
        dotnetAssert.check(MemoryViewType.Byte == viewType, "Expected MemoryViewType.Byte");
    } else if (elementKind == MarshalerKind.Int32) {
        dotnetAssert.check(MemoryViewType.Int32 == viewType, "Expected MemoryViewType.Int32");
    } else if (elementKind == MarshalerKind.Double) {
        dotnetAssert.check(MemoryViewType.Double == viewType, "Expected MemoryViewType.Double");
    } else if (elementKind == MarshalerKind.Single) {
        dotnetAssert.check(MemoryViewType.Single == viewType, "Expected MemoryViewType.Single");
    } else {
        throw new Error(`NotImplementedException ${elementKind} `);
    }
}

