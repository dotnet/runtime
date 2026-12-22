// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { NativePointer, JSMarshalerArguments, CSFnHandle } from "../types";
import Wasm64 from "consts:wasm64";

export interface JSFunctionSignature extends NativePointer {
    __brand: "JSFunctionSignatures"
}

// a type in a signature's type table, with its children: the serialized form of the C# JSMarshalerType
export interface JSMarshalerType extends NativePointer {
    __brand: "JSMarshalerType"
}

export interface JSMarshalerArgument extends NativePointer {
    __brand: "JSMarshalerArgument"
}

export type PThreadPtr = {
    __brand: "PThreadPtr" // like pthread_t in C
}
export type GCHandle = {
    __brand: "GCHandle"
}
export type JSHandle = {
    __brand: "JSHandle"
}
export type JSFnHandle = {
    __brand: "JSFnHandle"
}
export interface JSFunctionSignature extends NativePointer {
    __brand: "JSFunctionSignatures"
}
export type TimeStamp = {
    __brand: "TimeStamp"
}

export type WeakRefInternal<T extends object> = WeakRef<T> & {
    dispose?: () => void
}

export const JSHandleDisposed: JSHandle = <JSHandle><any>-1;
export const JSHandleNull: JSHandle = <JSHandle><any>0;
export const GCHandleNull: GCHandle = <GCHandle><any>0;
export const GCHandleInvalid: GCHandle = <GCHandle><any>-1;

export type MarshalerToJs = (arg: JSMarshalerArgument, resConverter?: MarshalerToJs, arg1Converter?: MarshalerToCs, arg2Converter?: MarshalerToCs, arg3Converter?: MarshalerToCs, isAsyncDelegate?: boolean) => any;
export type MarshalerToCs = (arg: JSMarshalerArgument, value: any, resConverter?: MarshalerToCs, arg1Converter?: MarshalerToJs, arg2Converter?: MarshalerToJs, arg3Converter?: MarshalerToJs) => void;
// Makes the converter of an array, span or segment for one element type, when a method is bound.
// The element converter goes the same way as the array; only arrays of slots (string, object, JSObject) call it.
export type ElementBinderToJs = (elementKind: MarshalerKind, elementConverter: MarshalerToJs) => MarshalerToJs;
export type ElementBinderToCs = (elementKind: MarshalerKind, elementConverter: MarshalerToCs) => MarshalerToCs;
// Makes the converter of a Task for its result type, when a method is bound. The result converter goes the same way as the Task.
export type TaskBinderToJs = (resConverter: MarshalerToJs) => MarshalerToJs;
export type TaskBinderToCs = (resConverter: MarshalerToCs) => MarshalerToCs;
export type BoundMarshalerToJs = (args: JSMarshalerArguments) => any;
export type BoundMarshalerToCs = (args: JSMarshalerArguments, value: any) => void;
// please keep in sync with src\libraries\System.Runtime.InteropServices.JavaScript\src\System\Runtime\InteropServices\JavaScript\MarshalerKind.cs
export const enum MarshalerKind {
    None = 0,
    Void = 1,
    Discard,
    Boolean,
    Byte,
    Char,
    Int16,
    Int32,
    Int52,
    BigInt64,
    Double,
    Single,
    IntPtr,
    JSObject,
    Object,
    String,
    Exception,
    DateTime,
    DateTimeOffset,

    Nullable,
    Task,
    Array,
    ArraySegment,
    Span,
    Action,
    Function,
    DiscardNoWait,

    // only on runtime
    JSException,
    TaskResolved,
    TaskRejected,
    TaskPreCreated,
}

export type WrappedJSFunction = (args: JSMarshalerArguments) => void;

export type BindingClosureJS = {
    fn: Function,
    fqn: string,
    isDisposed: boolean,
    argsCount: number,
    argMarshalers: (BoundMarshalerToJs)[],
    resConverter: BoundMarshalerToCs | undefined,
    hasCleanup: boolean,
    isDiscardNoWait: boolean,
    isAsync: boolean,
    argCleanup: (Function | undefined)[]
}

export type BindingClosureCS = {
    fullyQualifiedName: string,
    argsCount: number,
    methodHandle: CSFnHandle,
    argMarshalers: (BoundMarshalerToCs)[],
    resConverter: BoundMarshalerToJs | undefined,
    isAsync: boolean,
    isDiscardNoWait: boolean,
    isDisposed: boolean,
}

export const enum MeasuredBlock {
    bindJsFunction = "clr.bindJsFunction:",
    bindCsFunction = "clr.bindCsFunction:",
    callJsFunction = "clr.callJsFunction:",
    callCsFunction = "clr.callCsFunction:",
}

export const JavaScriptMarshalerArgSize = Wasm64 ? 56 : 32;
// keep in sync with JSMarshalerArgumentImpl offsets; values are at offset 0
export const JSMarshalerArgumentOffsets = Wasm64 ? {
    JSHandle: 8,
    GCHandle: 8,
    Length: 16,
    Kind: 20,
    ElementKind: 21,
    ContextHandle: 24,
    ReceiverShouldFree: 32,
    CallerNativeTID: 40,
    SyncDoneSemaphorePtr: 48,
} as const : {
    JSHandle: 4,
    GCHandle: 4,
    Length: 8,
    Kind: 12,
    ElementKind: 13,
    ContextHandle: 16,
    ReceiverShouldFree: 20,
    CallerNativeTID: 24,
    SyncDoneSemaphorePtr: 28,
} as const;
// The signature buffer, version 3:
//   | header (32 bytes) | type references: ushort[2 + ArgumentCount], padded to 4 | type table: TypeCount entries | names (UTF-16) |
// There is one type reference per argument slot: 0 is the exception, 1 the result, 2 and up the arguments.
// A reference is an index into the type table. Entry 0 is None and means "no child".
export const JSMarshalerSignatureHeaderSize = 4 * 8;
// keep in sync with JSFunctionBinding.JSBindingHeader
export const enum JSBindingHeaderOffsets {
    Version = 0,
    ArgumentCount = 4,
    ImportHandle = 8,
    TypeTableOffset = 12,
    TypeCount = 14,
    FunctionNameOffset = 16,
    FunctionNameLength = 20,
    ModuleNameOffset = 24,
    ModuleNameLength = 28,
}
// keep in sync with JSFunctionBinding.JSTypeEntry
export const JSTypeEntrySize = 10;
export const enum JSTypeEntryOffsets {
    Kind = 0,
    Result = 2,
    Arg1 = 4,
    Arg2 = 6,
    Arg3 = 8,
}

export * from "../types";
