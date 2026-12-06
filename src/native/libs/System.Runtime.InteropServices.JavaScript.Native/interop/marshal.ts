// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { dotnetBrowserUtilsExports, dotnetApi, dotnetAssert, Module } from "./cross-module";

import type { GCHandle, JSFunctionSignature, JSHandle, JSMarshalerType, JSMarshalerArgument, JSMarshalerArguments, MarshalerToCs, MarshalerToJs, VoidPtr, PThreadPtr } from "./types";
import { JavaScriptMarshalerArgSize, JSBindingHeaderOffsets, JSMarshalerArgumentOffsets, JSMarshalerSignatureHeaderSize, JSTypeEntryOffsets, JSTypeEntrySize, MarshalerType } from "./types";

export const jsInteropState = {
    isPendingSynchronousCall: false,
    proxyGCHandle: undefined as GCHandle | undefined,
    cspPolicy: false,
    isInitialized: false,
    isChromium: false,
    isFirefox: false,
    enablePerfMeasure: false,
    managedThreadTID: 0 as any as PThreadPtr,
};

export const csToJsMarshalers = new Map<MarshalerType, MarshalerToJs>();
export const jsToCsMarshalers = new Map<MarshalerType, MarshalerToCs>();
export const jsinteropDoc = "For more information see https://aka.ms/dotnet-wasm-jsinterop";

export function getMarshalerToCsByType(marshalerType: MarshalerType): MarshalerToCs | undefined {
    if (marshalerType === MarshalerType.None || marshalerType === MarshalerType.Void) {
        return undefined;
    }
    const converter = jsToCsMarshalers.get(marshalerType);
    dotnetAssert.fastCheck(converter && typeof converter === "function", () => `ERR30: Unknown converter for type ${marshalerType}`);
    return converter;
}

export function getMarshalerToJsByType(marshalerType: MarshalerType): MarshalerToJs | undefined {
    if (marshalerType === MarshalerType.None || marshalerType === MarshalerType.Void) {
        return undefined;
    }
    const converter = csToJsMarshalers.get(marshalerType);
    dotnetAssert.fastCheck(converter && typeof converter === "function", () => `ERR41: Unknown converter for type ${marshalerType}. ${jsinteropDoc}`);
    return converter;
}

// Binds the C#->JS converter for a type entry, with its children already bound, so that nested types get their own element types and converters.
// A Task result and a delegate result go the same way as their parent; delegate arguments go the other way.
// Other Arg children are element types, which the array converters take as elementType only.
// A leaf is today's by-type converter, without an extra closure.
export function bindTypeToJs(signature: JSFunctionSignature, sig: JSMarshalerType): MarshalerToJs | undefined {
    const type = getSignatureType(sig);
    if (type === MarshalerType.Nullable) {
        // the marshaler is the same as for the underlying primitive type
        return bindTypeToJs(signature, getSignatureRes(signature, sig));
    }
    const converter = getMarshalerToJsByType(type);
    if (!converter) {
        return undefined;
    }
    const elementType = getSignatureArg1Type(signature, sig);
    const resConverter = bindTypeToJs(signature, getSignatureRes(signature, sig));
    const isDelegate = type === MarshalerType.Action || type === MarshalerType.Function;
    const arg1Converter = isDelegate ? bindTypeToCs(signature, getSignatureArg1(signature, sig)) : undefined;
    const arg2Converter = isDelegate ? bindTypeToCs(signature, getSignatureArg2(signature, sig)) : undefined;
    const arg3Converter = isDelegate ? bindTypeToCs(signature, getSignatureArg3(signature, sig)) : undefined;
    if (elementType === MarshalerType.None && !resConverter && !arg1Converter && !arg2Converter && !arg3Converter) {
        return converter;
    }
    return (arg: JSMarshalerArgument) => converter(arg, elementType, resConverter, arg1Converter, arg2Converter, arg3Converter);
}

// The JS->C# mirror of bindTypeToJs.
export function bindTypeToCs(signature: JSFunctionSignature, sig: JSMarshalerType): MarshalerToCs | undefined {
    const type = getSignatureType(sig);
    if (type === MarshalerType.Nullable) {
        // the marshaler is the same as for the underlying primitive type
        return bindTypeToCs(signature, getSignatureRes(signature, sig));
    }
    const converter = getMarshalerToCsByType(type);
    if (!converter) {
        return undefined;
    }
    const elementType = getSignatureArg1Type(signature, sig);
    const resConverter = bindTypeToCs(signature, getSignatureRes(signature, sig));
    const isDelegate = type === MarshalerType.Action || type === MarshalerType.Function;
    const arg1Converter = isDelegate ? bindTypeToJs(signature, getSignatureArg1(signature, sig)) : undefined;
    const arg2Converter = isDelegate ? bindTypeToJs(signature, getSignatureArg2(signature, sig)) : undefined;
    const arg3Converter = isDelegate ? bindTypeToJs(signature, getSignatureArg3(signature, sig)) : undefined;
    if (elementType === MarshalerType.None && !resConverter && !arg1Converter && !arg2Converter && !arg3Converter) {
        return converter;
    }
    return (arg: JSMarshalerArgument, value: any) => converter(arg, value, elementType, resConverter, arg1Converter, arg2Converter, arg3Converter);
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
    const exceptionType = getArgType(<any>args);
    return exceptionType !== MarshalerType.None;
}

export function isReceiverShouldFree(args: JSMarshalerArguments): boolean {
    dotnetAssert.check(args, "Null args");
    return dotnetApi.getHeapB8(<any>args + JSMarshalerArgumentOffsets.ReceiverShouldFree);
}

export function getSyncDoneSemaphorePtr(args: JSMarshalerArguments): VoidPtr {
    dotnetAssert.check(args, "Null args");
    return dotnetApi.getHeapU32(<any>args + JSMarshalerArgumentOffsets.SyncDoneSemaphorePtr) as any;
}

export function getCallerNativeTid(args: JSMarshalerArguments): PThreadPtr {
    dotnetAssert.check(args, "Null args");
    return dotnetApi.getHeapI32(<any>args + JSMarshalerArgumentOffsets.CallerNativeTID) as any;
}

// TODO-MT: unused until threads are enabled, the cross-thread post paths set this in the Mono tree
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

// the type entry for an argument slot: 0 is the exception, 1 the result, 2 and up the arguments
export function getSig(signature: JSFunctionSignature, position: number): JSMarshalerType {
    dotnetAssert.check(signature, "Null signatures");
    const typeRef = dotnetApi.getHeapU16(<any>signature + JSMarshalerSignatureHeaderSize + position * 2);
    return getTypeEntry(signature, typeRef);
}

export function getTypeEntry(signature: JSFunctionSignature, typeRef: number): JSMarshalerType {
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

// the size of the part that binding reads: the header, the type references and the type table, without the names
export function getSignatureBindingSize(signature: JSFunctionSignature): number {
    return getSignatureTypeTableOffset(signature) + getSignatureTypeCount(signature) * JSTypeEntrySize;
}

export function getSignatureType(sig: JSMarshalerType): MarshalerType {
    dotnetAssert.check(sig, "Null sig");
    return <any>dotnetApi.getHeapU8(<any>sig + JSTypeEntryOffsets.Type);
}

export function getSignatureRes(signature: JSFunctionSignature, sig: JSMarshalerType): JSMarshalerType {
    dotnetAssert.check(sig, "Null sig");
    return getTypeEntry(signature, dotnetApi.getHeapU16(<any>sig + JSTypeEntryOffsets.Result));
}

export function getSignatureArg1(signature: JSFunctionSignature, sig: JSMarshalerType): JSMarshalerType {
    dotnetAssert.check(sig, "Null sig");
    return getTypeEntry(signature, dotnetApi.getHeapU16(<any>sig + JSTypeEntryOffsets.Arg1));
}

export function getSignatureArg2(signature: JSFunctionSignature, sig: JSMarshalerType): JSMarshalerType {
    dotnetAssert.check(sig, "Null sig");
    return getTypeEntry(signature, dotnetApi.getHeapU16(<any>sig + JSTypeEntryOffsets.Arg2));
}

export function getSignatureArg3(signature: JSFunctionSignature, sig: JSMarshalerType): JSMarshalerType {
    dotnetAssert.check(sig, "Null sig");
    return getTypeEntry(signature, dotnetApi.getHeapU16(<any>sig + JSTypeEntryOffsets.Arg3));
}

export function getSignatureResType(signature: JSFunctionSignature, sig: JSMarshalerType): MarshalerType {
    return getSignatureType(getSignatureRes(signature, sig));
}

export function getSignatureArg1Type(signature: JSFunctionSignature, sig: JSMarshalerType): MarshalerType {
    return getSignatureType(getSignatureArg1(signature, sig));
}

export function getSignatureArg2Type(signature: JSFunctionSignature, sig: JSMarshalerType): MarshalerType {
    return getSignatureType(getSignatureArg2(signature, sig));
}

export function getSignatureArg3Type(signature: JSFunctionSignature, sig: JSMarshalerType): MarshalerType {
    return getSignatureType(getSignatureArg3(signature, sig));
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

export function getSigType(sig: JSMarshalerType): MarshalerType {
    dotnetAssert.check(sig, "Null signatures");
    return <any>dotnetApi.getHeapU8(<any>sig);
}

export function getArgType(arg: JSMarshalerArgument): MarshalerType {
    dotnetAssert.check(arg, "Null arg");
    const type = dotnetApi.getHeapU8(<any>arg + JSMarshalerArgumentOffsets.Type);
    return <any>type;
}

export function getArgElementType(arg: JSMarshalerArgument): MarshalerType {
    dotnetAssert.check(arg, "Null arg");
    const type = dotnetApi.getHeapU8(<any>arg + JSMarshalerArgumentOffsets.ElementType);
    return <any>type;
}

export function setArgType(arg: JSMarshalerArgument, type: MarshalerType): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapU8(<any>arg + JSMarshalerArgumentOffsets.Type, type);
}

export function setArgElementType(arg: JSMarshalerArgument, type: MarshalerType): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapU8(<any>arg + JSMarshalerArgumentOffsets.ElementType, type);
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
    dotnetApi.setHeapU32(<any>arg, <any>value);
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

const minDateUnixTime = -0x3883122CD800;
const maxDateUnixTime = 0xE677D21FDBFF;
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
    return <any>dotnetApi.getHeapI32(<any>arg + JSMarshalerArgumentOffsets.JSHandle);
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
    dotnetApi.setHeapI32(<any>arg + JSMarshalerArgumentOffsets.JSHandle, <any>jsHandle);
    setArgProxyContext(arg);
}

export function getArgGcHandle(arg: JSMarshalerArgument): GCHandle {
    dotnetAssert.check(arg, "Null arg");
    return <any>dotnetApi.getHeapI32(<any>arg + JSMarshalerArgumentOffsets.GCHandle);
}

export function setGcHandle(arg: JSMarshalerArgument, gcHandle: GCHandle): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapI32(<any>arg + JSMarshalerArgumentOffsets.GCHandle, <any>gcHandle);
    setArgProxyContext(arg);
}

export function getArgLength(arg: JSMarshalerArgument): number {
    dotnetAssert.check(arg, "Null arg");
    return <any>dotnetApi.getHeapI32(<any>arg + JSMarshalerArgumentOffsets.Length);
}

export function setArgLength(arg: JSMarshalerArgument, size: number): void {
    dotnetAssert.check(arg, "Null arg");
    dotnetApi.setHeapI32(<any>arg + JSMarshalerArgumentOffsets.Length, size);
}

export function getSignatureMarshaler(signature: JSFunctionSignature, index: number): JSHandle {
    dotnetAssert.check(signature, "Null signatures");
    const sig = getSig(signature, index);
    return <any>dotnetApi.getHeapU32(<any>sig + JSBindingHeaderOffsets.ImportHandle);
}

export function arrayElementSize(elementType: MarshalerType): number {
    if (elementType == MarshalerType.Byte) return 1;
    if (elementType == MarshalerType.Int32) return 4;
    if (elementType == MarshalerType.Int52) return 8;
    if (elementType == MarshalerType.Single) return 4;
    if (elementType == MarshalerType.Double) return 8;
    if (elementType == MarshalerType.String) return JavaScriptMarshalerArgSize;
    if (elementType == MarshalerType.Object) return JavaScriptMarshalerArgSize;
    if (elementType == MarshalerType.JSObject) return JavaScriptMarshalerArgSize;
    return -1;
}

