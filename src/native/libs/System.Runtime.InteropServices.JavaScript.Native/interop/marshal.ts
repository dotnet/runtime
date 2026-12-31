// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { dotnetBrowserUtilsExports, dotnetApi, dotnetAssert, Module } from "./cross-module";

import type { ElementBinderToCs, ElementBinderToJs, GCHandle, JSFunctionSignature, JSHandle, JSMarshalerType, JSMarshalerArgument, JSMarshalerArguments, MarshalerToCs, MarshalerToJs, TaskBinderToCs, TaskBinderToJs, VoidPtr, PThreadPtr } from "./types";
import Wasm64 from "consts:wasm64";
import { JavaScriptMarshalerArgSize, JSBindingHeaderOffsets, JSMarshalerArgumentOffsets, JSMarshalerSignatureHeaderSize, JSTypeEntryOffsets, JSTypeEntrySize, MarshalerKind } from "./types";

// JS and GC handles, and the native thread id, are pointer-sized.
function getHandle(offset: any): number {
    return Wasm64 ? Number(dotnetApi.getHeapI64Big(offset)) : dotnetApi.getHeapI32(offset);
}

function setHandle(offset: any, handle: number): void {
    if (Wasm64) {
        dotnetApi.setHeapI64Big(offset, BigInt(handle));
    } else {
        dotnetApi.setHeapI32(offset, handle);
    }
}

export const jsInteropState = {
    isPendingSynchronousCall: false,
    proxyGCHandle: undefined as GCHandle | undefined,
    cspPolicy: false,
    isInitialized: false,
    isChromium: false,
    isFirefox: false,
    enablePerfMeasure: false,
    deferManagedInterop: false,
    managedThreadTID: 0 as any as PThreadPtr,
};

export const csToJsMarshalers = new Map<MarshalerKind, MarshalerToJs>();
export const jsToCsMarshalers = new Map<MarshalerKind, MarshalerToCs>();
// Array, Span and ArraySegment, which are bound by their element type
export const csToJsElementBinders = new Map<MarshalerKind, ElementBinderToJs>();
export const jsToCsElementBinders = new Map<MarshalerKind, ElementBinderToCs>();
// Task, and TaskPreCreated from C# to JS, which are bound by their result type
export const csToJsTaskBinders = new Map<MarshalerKind, TaskBinderToJs>();
export const jsToCsTaskBinders = new Map<MarshalerKind, TaskBinderToCs>();
export const jsinteropDoc = "For more information see https://aka.ms/dotnet-wasm-jsinterop";

const minDateUnixTime = -0x3883122CD800;
const maxDateUnixTime = 0xE677D21FDBFF;

export function getMarshalerToCsByKind(marshalerKind: MarshalerKind): MarshalerToCs {
    const converter = jsToCsMarshalers.get(marshalerKind);
    dotnetAssert.fastCheck(converter && typeof converter === "function", () => `ERR30: Unknown converter for type ${marshalerKind}`);
    return converter;
}

export function getMarshalerToJsByKind(marshalerKind: MarshalerKind): MarshalerToJs {
    const converter = csToJsMarshalers.get(marshalerKind);
    dotnetAssert.fastCheck(converter && typeof converter === "function", () => `ERR41: Unknown converter for type ${marshalerKind}. ${jsinteropDoc}`);
    return converter;
}

// The null node from C# to JS: None is null, and the converter behind it only sees values.
// It carries the converter's children and the slot's offset, so it is the only closure in front of the converter.
export function nullableToJs(converter: MarshalerToJs, offset = 0, resConverter?: MarshalerToJs, arg1Converter?: MarshalerToCs, arg2Converter?: MarshalerToCs, arg3Converter?: MarshalerToCs, isAsyncDelegate?: boolean): MarshalerToJs {
    return (arg: JSMarshalerArgument) => {
        const slot: JSMarshalerArgument = <any>arg + offset;
        return getArgKind(slot) === MarshalerKind.None
            ? null
            : converter(slot, resConverter, arg1Converter, arg2Converter, arg3Converter, isAsyncDelegate);
    };
}

// The null node from JS to C#: null and undefined are None, which C# reads as null, or as the default of a value type
// that isn't nullable. The converter behind it only sees values.
export function nullableToCs(converter: MarshalerToCs, offset = 0, resConverter?: MarshalerToCs, arg1Converter?: MarshalerToJs, arg2Converter?: MarshalerToJs, arg3Converter?: MarshalerToJs): MarshalerToCs {
    return (arg: JSMarshalerArgument, value: any) => {
        const slot: JSMarshalerArgument = <any>arg + offset;
        if (value === null || value === undefined) {
            setArgKind(slot, MarshalerKind.None);
        } else {
            converter(slot, value, resConverter, arg1Converter, arg2Converter, arg3Converter);
        }
    };
}

// Besides Nullable<T>, C# writes None only for these: the reference types a signature can hold.
function isReferenceKind(kind: MarshalerKind): boolean {
    switch (kind) {
        case MarshalerKind.String:
        case MarshalerKind.Object:
        case MarshalerKind.JSObject:
        case MarshalerKind.Exception:
        case MarshalerKind.JSException:
        case MarshalerKind.Array:
        case MarshalerKind.Task:
        case MarshalerKind.Action:
        case MarshalerKind.Function:
            return true;
        default:
            return false;
    }
}

export function isWindowInteropSignature(signature: JSFunctionSignature): boolean {
    const result = getSig(signature, 1);
    if (getTypeKind(result) !== MarshalerKind.Task || !isWindowInteropType(getSignatureResType(signature, result))) return false;
    for (let i = 0, count = getSignatureArgumentCount(signature); i < count; i++) {
        if (!isWindowInteropType(getSig(signature, i + 2))) return false;
    }
    return true;

    function isWindowInteropType(type: JSMarshalerType): boolean {
        switch (getTypeKind(type)) {
            case MarshalerKind.None:
            case MarshalerKind.Void:
            case MarshalerKind.Boolean:
            case MarshalerKind.Byte:
            case MarshalerKind.Int16:
            case MarshalerKind.Int32:
            case MarshalerKind.Int52:
            case MarshalerKind.Double:
            case MarshalerKind.Single:
            case MarshalerKind.String:
                return true;
            case MarshalerKind.Nullable:
                return isWindowInteropType(getSignatureResType(signature, type));
            case MarshalerKind.Array:
                return getTypeKind(getSignatureArg1Type(signature, type)) === MarshalerKind.Byte;
            default:
                return false;
        }
    }
}

// Binds the C# -> JS converter for a type, with its children already bound, so that nested types get their own converters,
// and is the one place in this direction that decides the null node.
// A Task result and a delegate result go the same way as their parent; delegate arguments go the other way.
// An array, span or segment is bound by its element type, which goes the same way as the array, and a Task by its result type.
// kind is the type's own, or the top level's choice for its position, such as TaskPreCreated, which gets no node.
// offset is the slot's offset in the arguments at the top level, and 0 for a child: it goes into the one closure
// in front of the converter, so the top level adds no call of its own.
export function bindConverterToJs(signature: JSFunctionSignature, type: JSMarshalerType, kind: MarshalerKind, offset: number): MarshalerToJs {
    if (kind === MarshalerKind.Nullable) {
        // Nullable<T>: the node in front of T, which as a value type has none of its own
        return nullableToJs(bindTypeToJs(signature, getSignatureResType(signature, type)), offset);
    }
    const elementBinder = csToJsElementBinders.get(kind);
    if (elementBinder) {
        // the element type is read once here, and picks the converter
        const elementType = getSignatureArg1Type(signature, type);
        const converter = elementBinder(getTypeKind(elementType), bindTypeToJs(signature, elementType));
        // an array is a reference type; a span or a segment is a value type with a default of its own
        return kind === MarshalerKind.Array ? nullableToJs(converter, offset) : _atOffsetToJs(converter, offset);
    }
    const taskBinder = csToJsTaskBinders.get(kind);
    if (taskBinder) {
        const converter = taskBinder(bindTypeToJs(signature, getSignatureResType(signature, type)));
        return isReferenceKind(kind) ? nullableToJs(converter, offset) : _atOffsetToJs(converter, offset);
    }
    const converter = getMarshalerToJsByKind(kind);
    if (kind === MarshalerKind.Action || kind === MarshalerKind.Function) {
        // an Action has no result, and a delegate takes up to three arguments
        const resType = getSignatureResType(signature, type);
        const resConverter = bindOptionalTypeToJs(signature, resType);
        const arg1Converter = bindOptionalTypeToCs(signature, getSignatureArg1Type(signature, type));
        const arg2Converter = bindOptionalTypeToCs(signature, getSignatureArg2Type(signature, type));
        const arg3Converter = bindOptionalTypeToCs(signature, getSignatureArg3Type(signature, type));
        return nullableToJs(converter, offset, resConverter, arg1Converter, arg2Converter, arg3Converter, getTypeKind(resType) === MarshalerKind.Task);
    }
    // a reference type is a nullable type: string is string?
    return isReferenceKind(kind) ? nullableToJs(converter, offset) : _atOffsetToJs(converter, offset);
}

function bindTypeToJs(signature: JSFunctionSignature, type: JSMarshalerType): MarshalerToJs {
    return bindConverterToJs(signature, type, getTypeKind(type), 0);
}

// An absent child is entry 0 of the type table, the only entry of kind None.
function bindOptionalTypeToJs(signature: JSFunctionSignature, type: JSMarshalerType): MarshalerToJs | undefined {
    return getTypeKind(type) === MarshalerKind.None ? undefined : bindTypeToJs(signature, type);
}

// The JS -> C# mirror of bindConverterToJs. JS has no non-nullable values, so null can reach every type,
// and every type gets the node except ArraySegment and Span, value types with a default of their own.
export function bindConverterToCs(signature: JSFunctionSignature, type: JSMarshalerType, kind: MarshalerKind, offset: number): MarshalerToCs {
    if (kind === MarshalerKind.Nullable) {
        // Nullable<T> is T, which has the node already
        const underlyingType = getSignatureResType(signature, type);
        return bindConverterToCs(signature, underlyingType, getTypeKind(underlyingType), offset);
    }
    const elementBinder = jsToCsElementBinders.get(kind);
    if (elementBinder) {
        // the element type is read once here, and picks the converter
        const elementType = getSignatureArg1Type(signature, type);
        const converter = elementBinder(getTypeKind(elementType), bindTypeToCs(signature, elementType));
        return kind === MarshalerKind.Array ? nullableToCs(converter, offset) : _atOffsetToCs(converter, offset);
    }
    const taskBinder = jsToCsTaskBinders.get(kind);
    if (taskBinder) {
        return nullableToCs(taskBinder(bindTypeToCs(signature, getSignatureResType(signature, type))), offset);
    }
    const converter = getMarshalerToCsByKind(kind);
    if (kind === MarshalerKind.Action || kind === MarshalerKind.Function) {
        const resConverter = bindOptionalTypeToCs(signature, getSignatureResType(signature, type));
        const arg1Converter = bindOptionalTypeToJs(signature, getSignatureArg1Type(signature, type));
        const arg2Converter = bindOptionalTypeToJs(signature, getSignatureArg2Type(signature, type));
        const arg3Converter = bindOptionalTypeToJs(signature, getSignatureArg3Type(signature, type));
        return nullableToCs(converter, offset, resConverter, arg1Converter, arg2Converter, arg3Converter);
    }
    return nullableToCs(converter, offset);
}

function bindTypeToCs(signature: JSFunctionSignature, type: JSMarshalerType): MarshalerToCs {
    return bindConverterToCs(signature, type, getTypeKind(type), 0);
}

function bindOptionalTypeToCs(signature: JSFunctionSignature, type: JSMarshalerType): MarshalerToCs | undefined {
    return getTypeKind(type) === MarshalerKind.None ? undefined : bindTypeToCs(signature, type);
}

// For a converter without a null node or children, which has no closure to add its slot's offset in:
// a child is called with its own slot and gets the converter itself; a top-level argument is called
// with the start of the arguments and gets a closure that adds the offset.
function _atOffsetToJs(converter: MarshalerToJs, offset: number): MarshalerToJs {
    return offset === 0 ? converter : (arg: JSMarshalerArgument) => converter(<any>arg + offset);
}

function _atOffsetToCs(converter: MarshalerToCs, offset: number): MarshalerToCs {
    return offset === 0 ? converter : (arg: JSMarshalerArgument, value: any) => converter(<any>arg + offset, value);
}

export function allocStackFrame(size: number): JSMarshalerArguments {
    const bytes = JavaScriptMarshalerArgSize * size;
    const args = Module.stackAlloc(bytes) as any;
    dotnetBrowserUtilsExports.zeroRegion(args, bytes);
    setArgsContext(args);
    return args;
}

export function getArg(args: JSMarshalerArguments, index: number): JSMarshalerArgument {
    dotnetAssert.check(args, "Null args");
    return <any>args + (index * JavaScriptMarshalerArgSize);
}

export function isArgsException(args: JSMarshalerArguments): boolean {
    dotnetAssert.check(args, "Null args");
    const exceptionType = getArgKind(<any>args);
    return exceptionType !== MarshalerKind.None;
}

export function isReceiverShouldFree(args: JSMarshalerArguments): boolean {
    dotnetAssert.check(args, "Null args");
    return dotnetApi.getHeapB8(<any>args + JSMarshalerArgumentOffsets.ReceiverShouldFree);
}

export function getSyncDoneSemaphorePtr(args: JSMarshalerArguments): VoidPtr {
    dotnetAssert.check(args, "Null args");
    return getArgIntptr(<any>args + JSMarshalerArgumentOffsets.SyncDoneSemaphorePtr) as any;
}

export function getCallerNativeTid(args: JSMarshalerArguments): PThreadPtr {
    dotnetAssert.check(args, "Null args");
    return getHandle(<any>args + JSMarshalerArgumentOffsets.CallerNativeTID) as any;
}

// TODO-MT: unused until threads are enabled; the cross-thread post paths set this.
export function setReceiverShouldFree(args: JSMarshalerArguments): void {
    dotnetApi.setHeapB8(<any>args + JSMarshalerArgumentOffsets.ReceiverShouldFree, true);
}

export function setArgsContext(args: JSMarshalerArguments): void {
    dotnetAssert.check(args, "Null args");
    const exc = getArg(args, 0);
    const res = getArg(args, 1);
    setArgProxyContext(exc);
    setArgProxyContext(res);
}

// the type of an argument slot: 0 is the exception, 1 the result, 2 and up the arguments
export function getSig(signature: JSFunctionSignature, position: number): JSMarshalerType {
    dotnetAssert.check(signature, "Null signatures");
    const typeRef = dotnetApi.getHeapU16(<any>signature + JSMarshalerSignatureHeaderSize + position * 2);
    return getTypeByRef(signature, typeRef);
}

export function getTypeByRef(signature: JSFunctionSignature, typeRef: number): JSMarshalerType {
    dotnetAssert.fastCheck(typeRef < getSignatureTypeCount(signature), () => `Type reference ${typeRef} is outside the signature's type table`);
    return <any>signature + getSignatureTypeTableOffset(signature) + typeRef * JSTypeEntrySize;
}

export function getSignatureTypeTableOffset(signature: JSFunctionSignature): number {
    dotnetAssert.check(signature, "Null signatures");
    return dotnetApi.getHeapU16(<any>signature + JSBindingHeaderOffsets.TypeTableOffset);
}

export function getSignatureTypeCount(signature: JSFunctionSignature): number {
    dotnetAssert.check(signature, "Null signatures");
    return dotnetApi.getHeapU16(<any>signature + JSBindingHeaderOffsets.TypeCount);
}

export function getTypeKind(type: JSMarshalerType): MarshalerKind {
    dotnetAssert.check(type, "Null type");
    return <any>dotnetApi.getHeapU8(<any>type + JSTypeEntryOffsets.Kind);
}

// The child readers return the child type, a pointer into the signature's type table.
// A missing child is the type at reference 0, whose kind is None; never null.
export function getSignatureResType(signature: JSFunctionSignature, type: JSMarshalerType): JSMarshalerType {
    dotnetAssert.check(type, "Null type");
    return getTypeByRef(signature, dotnetApi.getHeapU16(<any>type + JSTypeEntryOffsets.Result));
}

export function getSignatureArg1Type(signature: JSFunctionSignature, type: JSMarshalerType): JSMarshalerType {
    dotnetAssert.check(type, "Null type");
    return getTypeByRef(signature, dotnetApi.getHeapU16(<any>type + JSTypeEntryOffsets.Arg1));
}

export function getSignatureArg2Type(signature: JSFunctionSignature, type: JSMarshalerType): JSMarshalerType {
    dotnetAssert.check(type, "Null type");
    return getTypeByRef(signature, dotnetApi.getHeapU16(<any>type + JSTypeEntryOffsets.Arg2));
}

export function getSignatureArg3Type(signature: JSFunctionSignature, type: JSMarshalerType): JSMarshalerType {
    dotnetAssert.check(type, "Null type");
    return getTypeByRef(signature, dotnetApi.getHeapU16(<any>type + JSTypeEntryOffsets.Arg3));
}

export function getSignatureArgumentCount(signature: JSFunctionSignature): number {
    dotnetAssert.check(signature, "Null signatures");
    return <any>dotnetApi.getHeapI32(<any>signature + JSBindingHeaderOffsets.ArgumentCount);
}

export function getSignatureVersion(signature: JSFunctionSignature): number {
    dotnetAssert.check(signature, "Null signatures");
    return <any>dotnetApi.getHeapI32(<any>signature + JSBindingHeaderOffsets.Version);
}

export function getSignatureHandle(signature: JSFunctionSignature): number {
    dotnetAssert.check(signature, "Null signatures");
    return <any>dotnetApi.getHeapI32(<any>signature + JSBindingHeaderOffsets.ImportHandle);
}

export function getSignatureFunctionName(signature: JSFunctionSignature): string | null {
    dotnetAssert.check(signature, "Null signatures");
    const functionNameOffset = <any>dotnetApi.getHeapI32(<any>signature + JSBindingHeaderOffsets.FunctionNameOffset);
    if (functionNameOffset === 0) return null;
    const functionNameLength = <any>dotnetApi.getHeapI32(<any>signature + JSBindingHeaderOffsets.FunctionNameLength);
    dotnetAssert.check(functionNameOffset, "Null name");
    return dotnetBrowserUtilsExports.utf16ToString(<any>signature + functionNameOffset, <any>signature + functionNameOffset + functionNameLength);
}

export function getSignatureModuleName(signature: JSFunctionSignature): string | null {
    dotnetAssert.check(signature, "Null signatures");
    const moduleNameOffset = <any>dotnetApi.getHeapI32(<any>signature + JSBindingHeaderOffsets.ModuleNameOffset);
    if (moduleNameOffset === 0) return null;
    const moduleNameLength = <any>dotnetApi.getHeapI32(<any>signature + JSBindingHeaderOffsets.ModuleNameLength);
    return dotnetBrowserUtilsExports.utf16ToString(<any>signature + moduleNameOffset, <any>signature + moduleNameOffset + moduleNameLength);
}

export function getArgKind(arg: JSMarshalerArgument): MarshalerKind {
    dotnetAssert.check(arg, "Null arg");
    const kind = dotnetApi.getHeapU8(<any>arg + JSMarshalerArgumentOffsets.Kind);
    return <any>kind;
}

export function getArgElementKind(arg: JSMarshalerArgument): MarshalerKind {
    dotnetAssert.check(arg, "Null arg");
    const kind = dotnetApi.getHeapU8(<any>arg + JSMarshalerArgumentOffsets.ElementKind);
    return <any>kind;
}

export function setArgKind(arg: JSMarshalerArgument, kind: MarshalerKind): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapU8(<any>arg + JSMarshalerArgumentOffsets.Kind, kind);
}

export function setArgElementKind(arg: JSMarshalerArgument, kind: MarshalerKind): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapU8(<any>arg + JSMarshalerArgumentOffsets.ElementKind, kind);
}

export function getArgBool(arg: JSMarshalerArgument): boolean {
    dotnetAssert.check(arg, "Null arg");
    return dotnetApi.getHeapB8(<any>arg);
}

export function getArgU8(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    return dotnetApi.getHeapU8(<any>arg);
}

export function getArgU16(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    return dotnetApi.getHeapU16(<any>arg);
}

export function getArgI16(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    return dotnetApi.getHeapI16(<any>arg);
}

export function getArgI32(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    return dotnetApi.getHeapI32(<any>arg);
}

export function getArgIntptr(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    if (Wasm64) {
        // An IntPtr is not necessarily an address; it crosses as a number, which is exact up to 2^53.
        const value = dotnetApi.getHeapI64Big(<any>arg);
        if (value > BigInt(Number.MAX_SAFE_INTEGER) || value < BigInt(Number.MIN_SAFE_INTEGER)) {
            throw new RangeError(`IntPtr value ${value} cannot be represented exactly as a JavaScript number`);
        }
        return Number(value);
    }
    return dotnetApi.getHeapU32(<any>arg);
}

export function getArgI52(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    // we know that the range check and conversion from Int64 was be done on C# side
    return dotnetApi.getHeapF64(<any>arg);
}

export function getArgI64Big(arg: JSMarshalerArgument): bigint {
    dotnetAssert.check(arg, "Null arg");
    return dotnetApi.getHeapI64Big(<any>arg);
}

export function getArgDate(arg: JSMarshalerArgument): Date {
    dotnetAssert.check(arg, "Null arg");
    const unixTime = dotnetApi.getHeapF64(<any>arg);
    const date = new Date(unixTime);
    return date;
}

export function getArgF32(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    return dotnetApi.getHeapF32(<any>arg);
}

export function getArgF64(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    return dotnetApi.getHeapF64(<any>arg);
}

export function setArgBool(arg: JSMarshalerArgument, value: boolean): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetAssert.fastCheck(typeof value === "boolean", () => `Value is not a Boolean: ${value} (${typeof (value)})`);
    dotnetApi.setHeapB8(<any>arg, value);
}

export function setArgU8(arg: JSMarshalerArgument, value: number): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapU8(<any>arg, value);
}

export function setArgU16(arg: JSMarshalerArgument, value: number): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapU16(<any>arg, value);
}

export function setArgI16(arg: JSMarshalerArgument, value: number): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapI16(<any>arg, value);
}

export function setArgI32(arg: JSMarshalerArgument, value: number): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapI32(<any>arg, value);
}

export function setArgIntptr(arg: JSMarshalerArgument, value: VoidPtr): void {
    dotnetAssert.check(arg, "Null arg");
    if (Wasm64) {
        const number = Number(value);
        if (!Number.isSafeInteger(number)) {
            throw new RangeError(`Value ${value} cannot be marshaled as an IntPtr: it is not a safe integer`);
        }
        dotnetApi.setHeapI64Big(<any>arg, BigInt(number));
    } else {
        dotnetApi.setHeapU32(<any>arg, <any>value);
    }
}

export function setArgI52(arg: JSMarshalerArgument, value: number): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetAssert.fastCheck(Number.isSafeInteger(value), () => `Value is not an integer: ${value} (${typeof (value)})`);
    // we know that conversion to Int64 would be done on C# side
    dotnetApi.setHeapF64(<any>arg, value);
}

export function setArgI64Big(arg: JSMarshalerArgument, value: bigint): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapI64Big(<any>arg, value);
}

export function setArgDate(arg: JSMarshalerArgument, value: Date): void {
    dotnetAssert.check(arg, "Null arg");
    // getTime() is always UTC
    const unixTime = value.getTime();
    dotnetAssert.check(unixTime >= minDateUnixTime && unixTime <= maxDateUnixTime, `Overflow: value ${value.toISOString()} is out of ${new Date(minDateUnixTime).toISOString()} ${new Date(maxDateUnixTime).toISOString()} range`);
    dotnetApi.setHeapF64(<any>arg, unixTime);
}

export function setArgF64(arg: JSMarshalerArgument, value: number): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapF64(<any>arg, value);
}

export function setArgF32(arg: JSMarshalerArgument, value: number): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapF32(<any>arg, value);
}

export function getArgJsHandle(arg: JSMarshalerArgument): JSHandle {
    dotnetAssert.check(arg, "Null arg");
    return <any>getHandle(<any>arg + JSMarshalerArgumentOffsets.JSHandle);
}

// eslint-disable-next-line @typescript-eslint/no-unused-vars
export function setArgProxyContext(arg: JSMarshalerArgument): void {
    /*TODO-WASM threads only
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapI32(<any>arg + JSMarshalerArgumentOffsets.ContextHandle, <any>jsInteropState.proxyGCHandle);
    */
}

export function setJsHandle(arg: JSMarshalerArgument, jsHandle: JSHandle): void {
    dotnetAssert.check(arg, "Null arg");
    setHandle(<any>arg + JSMarshalerArgumentOffsets.JSHandle, <any>jsHandle);
    setArgProxyContext(arg);
}

export function getArgGcHandle(arg: JSMarshalerArgument): GCHandle {
    dotnetAssert.check(arg, "Null arg");
    return <any>getHandle(<any>arg + JSMarshalerArgumentOffsets.GCHandle);
}

export function setGcHandle(arg: JSMarshalerArgument, gcHandle: GCHandle): void {
    dotnetAssert.check(arg, "Null arg");
    setHandle(<any>arg + JSMarshalerArgumentOffsets.GCHandle, <any>gcHandle);
    setArgProxyContext(arg);
}

export function getArgLength(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    return dotnetApi.getHeapI32(<any>arg + JSMarshalerArgumentOffsets.Length);
}

export function setArgLength(arg: JSMarshalerArgument, size: number): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapI32(<any>arg + JSMarshalerArgumentOffsets.Length, size);
}

export function arrayElementSize(elementKind: MarshalerKind): number {
    if (elementKind == MarshalerKind.Byte) return 1;
    if (elementKind == MarshalerKind.Int32) return 4;
    if (elementKind == MarshalerKind.Int52) return 8;
    if (elementKind == MarshalerKind.Single) return 4;
    if (elementKind == MarshalerKind.Double) return 8;
    if (elementKind == MarshalerKind.String) return JavaScriptMarshalerArgSize;
    if (elementKind == MarshalerKind.Object) return JavaScriptMarshalerArgSize;
    if (elementKind == MarshalerKind.JSObject) return JavaScriptMarshalerArgSize;
    return -1;
}

