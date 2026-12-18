// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import BuildConfiguration from "consts:configuration";

import { dotnetBrowserUtilsExports, dotnetApi, dotnetAssert, Module } from "./cross-module";

import type { BoundMarshalerToCs, JSFunctionSignature, JSMarshalerArgument, JSMarshalerArguments, JSMarshalerType, MarshalerToCs, MarshalerToJs, TypedArray } from "./types";
import { JavaScriptMarshalerArgSize, MarshalerKind } from "./types";
import {
    arrayElementSize, bindTypeToCs, bindTypeToJs, getArg, getSignatureArg1Type, getSignatureArg2Type, getSignatureArg3Type, getTypeKind, getSignatureResType,
    getArgKind, getArgGcHandle,
    jsToCsMarshalers, jsInteropState,
    setArgBool, setArgDate, setArgElementKind, setArgF32, setArgF64, setArgI16, setArgI32, setArgI52, setArgI64Big, setArgIntptr, setArgLength, setArgProxyContext,
    setArgKind, setArgU16, setArgU8, setGcHandle, setJsHandle,
    getMarshalerToCsByKind,
    jsinteropDoc,
} from "./marshal";
import { assertNotDisposed, csOwnedJsHandleSymbol, jsOwnedGcHandleSymbol, getJsHandleFromJSObject, allocGcvHandle, setupManagedProxy, boundJsFunctionSymbol, proxyDebugSymbol } from "./gc-handles";
import { fixupPointer } from "./utils";
import { ArraySegment, ManagedError, ManagedObject, MemoryViewType, PromiseHolder, Span } from "./marshaled-types";
import { isThenable } from "./cancelable-promise";

export function initializeMarshalersToCs(): void {
    if (jsToCsMarshalers.size == 0) {
        jsToCsMarshalers.set(MarshalerKind.Array, marshalArrayToCs);
        jsToCsMarshalers.set(MarshalerKind.Span, _marshalSpanToCs);
        jsToCsMarshalers.set(MarshalerKind.ArraySegment, _marshalArraySegmentToCs);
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
    }
}

export function bindArgMarshalToCs(signature: JSFunctionSignature, type: JSMarshalerType, marshalerKind: MarshalerKind, index: number): BoundMarshalerToCs | undefined {
    if (marshalerKind === MarshalerKind.None || marshalerKind === MarshalerKind.Void || marshalerKind === MarshalerKind.Discard || marshalerKind === MarshalerKind.DiscardNoWait) {
        return undefined;
    }
    // the children are bound recursively
    const isDelegate = marshalerKind === MarshalerKind.Action || marshalerKind === MarshalerKind.Function;
    let resMarshaler = bindTypeToCs(signature, getSignatureResType(signature, type));
    if (marshalerKind === MarshalerKind.Task && !resMarshaler) {
        resMarshaler = _marshalNullToCs;
    }
    const arg1Marshaler = isDelegate ? bindTypeToJs(signature, getSignatureArg1Type(signature, type)) : undefined;
    const arg2Marshaler = isDelegate ? bindTypeToJs(signature, getSignatureArg2Type(signature, type)) : undefined;
    const arg3Marshaler = isDelegate ? bindTypeToJs(signature, getSignatureArg3Type(signature, type)) : undefined;
    // a nullable uses the converter of its underlying primitive type, which is the Result child bound above
    const converter = marshalerKind === MarshalerKind.Nullable ? resMarshaler! : getMarshalerToCsByKind(marshalerKind)!;
    const elementKind = getTypeKind(getSignatureArg1Type(signature, type));

    const argOffset = index * JavaScriptMarshalerArgSize;
    return (args: JSMarshalerArguments, value: any) => {
        converter(<any>args + argOffset, value, elementKind, resMarshaler, arg1Marshaler, arg2Marshaler, arg3Marshaler);
    };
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

function _marshalFunctionToCs(arg: JSMarshalerArgument, value: Function, _?: MarshalerKind, resConverter?: MarshalerToCs, arg1Converter?: MarshalerToJs, arg2Converter?: MarshalerToJs, arg3Converter?: MarshalerToJs): void {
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

export function marshalTaskToCs(arg: JSMarshalerArgument, value: Promise<any>, _?: MarshalerKind, resConverter?: MarshalerToCs) {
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

    const holder = new PromiseHolder(value, gcHandle, resConverter || marshalCsObjectToCs);
    setupManagedProxy(holder, gcHandle);

    if (BuildConfiguration === "Debug") {
        (holder as any)[proxyDebugSymbol] = `PromiseHolder with GCHandle ${gcHandle}`;
    }

    value.then(data => holder.resolve(data), reason => holder.reject(reason));
}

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
                marshalArrayToCsImpl(arg, value, MarshalerKind.Byte);
            } else if (value instanceof Float64Array) {
                marshalArrayToCsImpl(arg, value, MarshalerKind.Double);
            } else if (value instanceof Float32Array) {
                marshalArrayToCsImpl(arg, value, MarshalerKind.Single);
            } else if (value instanceof Int32Array) {
                marshalArrayToCsImpl(arg, value, MarshalerKind.Int32);
            } else if (Array.isArray(value)) {
                marshalArrayToCsImpl(arg, value, MarshalerKind.Object);
            } else if (value instanceof Int16Array
                || value instanceof Int8Array
                || value instanceof Uint8ClampedArray
                || value instanceof Uint16Array
                || value instanceof Uint32Array
            ) {
                throw new Error("NotImplementedException: TypedArray");
            } else if (isThenable(value)) {
                marshalTaskToCs(arg, value);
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

export function marshalArrayToCs(arg: JSMarshalerArgument, value: Array<any> | TypedArray | undefined | null, elementKind?: MarshalerKind): void {
    dotnetAssert.check(!!elementKind, "Expected valid elementKind parameter");
    marshalArrayToCsImpl(arg, value, elementKind);
}

export function marshalArrayToCsImpl(arg: JSMarshalerArgument, value: Array<any> | TypedArray | undefined | null, elementKind: MarshalerKind): void {
    if (value === null || value === undefined) {
        setArgKind(arg, MarshalerKind.None);
    } else {
        const elementSize = arrayElementSize(elementKind);
        dotnetAssert.fastCheck(elementSize != -1, () => `Element type ${elementKind} not supported`);
        // Check the value before allocating, so a wrong type neither leaks the buffer nor reaches malloc with a NaN size.
        if (elementKind == MarshalerKind.String || elementKind == MarshalerKind.Object || elementKind == MarshalerKind.JSObject) {
            dotnetAssert.check(Array.isArray(value), "Value is not an Array");
        } else if (elementKind == MarshalerKind.Byte) {
            dotnetAssert.check(Array.isArray(value) || value instanceof Uint8Array, "Value is not an Array or Uint8Array");
        } else if (elementKind == MarshalerKind.Int32) {
            dotnetAssert.check(Array.isArray(value) || value instanceof Int32Array, "Value is not an Array or Int32Array");
        } else if (elementKind == MarshalerKind.Double) {
            dotnetAssert.check(Array.isArray(value) || value instanceof Float64Array, "Value is not an Array or Float64Array");
        } else if (elementKind == MarshalerKind.Single) {
            dotnetAssert.check(Array.isArray(value) || value instanceof Float32Array, "Value is not an Array or Float32Array");
        }
        const length = value.length;
        const bufferLength = elementSize * length;
        const bufferPtr = Module._malloc(bufferLength) as any;
        if (elementKind == MarshalerKind.String) {
            dotnetBrowserUtilsExports.zeroRegion(bufferPtr, bufferLength);
            for (let index = 0; index < length; index++) {
                const elementArg = getArg(<any>bufferPtr, index);
                marshalStringToCs(elementArg, value[index]);
            }
        } else if (elementKind == MarshalerKind.Object) {
            dotnetBrowserUtilsExports.zeroRegion(bufferPtr, bufferLength);
            for (let index = 0; index < length; index++) {
                const elementArg = getArg(<any>bufferPtr, index);
                marshalCsObjectToCs(elementArg, value[index]);
            }
        } else if (elementKind == MarshalerKind.JSObject) {
            dotnetBrowserUtilsExports.zeroRegion(bufferPtr, bufferLength);
            for (let index = 0; index < length; index++) {
                const elementArg = getArg(bufferPtr, index);
                marshalJsObjectToCs(elementArg, value[index]);
            }
        } else if (elementKind == MarshalerKind.Byte) {
            const bufferOffset = fixupPointer(bufferPtr, 0);
            const targetView = dotnetApi.localHeapViewU8().subarray(bufferOffset, bufferOffset + length);
            targetView.set(value);
        } else if (elementKind == MarshalerKind.Int32) {
            const bufferOffset = fixupPointer(bufferPtr, 2);
            const targetView = dotnetApi.localHeapViewI32().subarray(bufferOffset, bufferOffset + length);
            targetView.set(value);
        } else if (elementKind == MarshalerKind.Double) {
            const bufferOffset = fixupPointer(bufferPtr, 3);
            const targetView = dotnetApi.localHeapViewF64().subarray(bufferOffset, bufferOffset + length);
            targetView.set(value);
        } else if (elementKind == MarshalerKind.Single) {
            const bufferOffset = fixupPointer(bufferPtr, 2);
            const targetView = dotnetApi.localHeapViewF32().subarray(bufferOffset, bufferOffset + length);
            targetView.set(value);
        } else {
            throw new Error("not implemented");
        }
        setArgIntptr(arg, bufferPtr);
        setArgKind(arg, MarshalerKind.Array);
        setArgElementKind(arg, elementKind);
        setArgLength(arg, value.length);
    }
}

function _marshalSpanToCs(arg: JSMarshalerArgument, value: Span, elementKind?: MarshalerKind): void {
    dotnetAssert.check(!!elementKind, "Expected valid elementKind parameter");
    dotnetAssert.check(!value.isDisposed, "ObjectDisposedException");
    checkViewType(elementKind, value._viewType);

    setArgKind(arg, MarshalerKind.Span);
    setArgIntptr(arg, value._pointer);
    setArgLength(arg, value.length);
}

// this only supports round-trip
function _marshalArraySegmentToCs(arg: JSMarshalerArgument, value: ArraySegment, elementKind?: MarshalerKind): void {
    dotnetAssert.check(!!elementKind, "Expected valid elementKind parameter");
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

