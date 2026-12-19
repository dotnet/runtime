// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type {
    AssertType, LoggerType,
    EmscriptenModuleInternal, InternalExchange, InternalExchangeSubscriber,
    RuntimeAPI, LoaderExports, BrowserUtilsExports, RuntimeExports,
    VoidPtr, JSMarshalerArguments, CSFnHandle, TypedArray,
    MemOffset, CharPtrPtr,
    CharPtr
} from "../types";

// we want to use the cross-module symbols defined in closure of dotnet.native.js
// which are installed there by libSystem.Native.Browser.Utils.footer.js
// see also `reserved` in `rollup.config.defines.js`

export type EmsAmbientSymbolsType = EmscriptenModuleInternal & {
    dotnetApi: RuntimeAPI;
    dotnetAssert: AssertType;
    dotnetLogger: LoggerType;
    dotnetLoaderExports: LoaderExports;
    dotnetRuntimeExports: RuntimeExports;
    dotnetBrowserUtilsExports: BrowserUtilsExports;

    dotnetUpdateInternals: (internals?: Partial<InternalExchange>, subscriber?: InternalExchangeSubscriber) => void;
    dotnetUpdateInternalsSubscriber: (internals: InternalExchange) => void;

    _GetDotNetRuntimeContractDescriptor: () => void;
    _SystemJS_ExecuteTimerCallback: () => void;
    _SystemJS_ExecuteBackgroundJobCallback: () => void;
    _SystemJS_ExecuteFinalizationCallback: () => void;
    _SystemJS_ExecuteDiagnosticServerCallback: () => void;
    _SystemJS_ScheduleDiagnosticServer: (delayMs: number) => void;
    _SystemJS_GetMethodName: (pMethodDesc: number) => CharPtr;
    _BrowserHost_CreateHostContract: () => VoidPtr;
    _BrowserHost_InitializeDotnet: (propertiesCount: number, propertyKeys: CharPtrPtr, propertyValues: CharPtrPtr) => number;
    _BrowserHost_ExecuteAssembly: (mainAssemblyNamePtr: number, argsLength: number, argsPtr: number) => number;
    _BrowserHost_ShutdownDotnet: (exitCode: number) => number;
    _BrowserHost_RegisterAssembly: (path: VoidPtr, shortName: VoidPtr, data: number, size: number) => void;
    _BrowserHost_StartMainThread: () => void;
    _SystemInteropJS_PostToMainThread: (op: number, arg0: number, arg1: number) => VoidPtr;
    _SystemInteropJS_DispatchToUI: (op: number, arg0: number, arg1: number) => number;
    _SystemInteropJS_PostToUI: (op: number, arg0: number, arg1: number) => void;
    _SystemInteropJS_InitializeMailboxes: (mailboxes: VoidPtr, threadBlockingMode: number, runtimeUrl: CharPtr) => void;
    _SystemInteropJS_ExitRealm: () => void;
    _emscripten_main_thread_process_queued_calls: () => void;
    PThread: {
        unusedWorkers: Worker[];
        allocateUnusedWorker: () => Worker;
        loadWasmModuleToWorker: (worker: Worker) => Promise<void>;
        getNewWorker: () => Worker | undefined;
    };
    _wasm_load_icu_data: (dataPtr: VoidPtr) => number;
    _SystemInteropJS_GetManagedStackTrace: (args: JSMarshalerArguments) => void;
    _SystemInteropJS_CallDelegate: (args: JSMarshalerArguments) => void;
    _SystemInteropJS_CompleteTask: (args: JSMarshalerArguments) => void;
    _SystemInteropJS_ReleaseJSOwnedObjectByGCHandle: (args: JSMarshalerArguments) => void;
    _SystemInteropJS_BindAssemblyExports: (args: JSMarshalerArguments) => void;
    _SystemInteropJS_CallJSExport: (methodHandle: CSFnHandle, args: JSMarshalerArguments) => void;

    FS: {
        createPath: (parent: string, path: string, canRead?: boolean, canWrite?: boolean) => string;
        createDataFile: (parent: string, name: string, data: TypedArray, canRead: boolean, canWrite: boolean, canOwn?: boolean) => string;
        chdir: (path: string) => void;
    }
    ENV: any;

    DOTNET: {
        lastScheduledTimerId?: number;
        lastScheduledThreadPoolId?: number;
        backgroundJobChannel?: MessageChannel | null;
        isBackgroundJobPending?: boolean;
        lastScheduledFinalizationId?: number;
        lastScheduledDiagnosticServerId?: number;
        cryptoWarnOnce?: boolean;
        isAborting?: boolean;
        isAsyncMain?: boolean;
        setCorerunMainResult?: (exitCode: number, useLatchedExitCode: number) => void;
        completeCorerunAsyncMain?: (exitCode: number) => void;
        wasmEnableThreads: boolean;
        gitHash?: string;
        dotnetInitializeModule: (internals: InternalExchange) => void;
    }
    DOTNET_INTEROP: {
        gitHash?: string;
        dotnetInitializeModule: (internals: InternalExchange) => void;
        realmInternals?: InternalExchange;
    };
    libBrowserUtilsFn: (exports: any) => void;
    BROWSER_HOST: {};
    BROWSER_UTILS: {};

    Module: EmscriptenModuleInternal;
    ENVIRONMENT_IS_NODE: boolean;
    ENVIRONMENT_IS_SHELL: boolean;
    ENVIRONMENT_IS_WEB: boolean;
    ENVIRONMENT_IS_WORKER: boolean;
    ENVIRONMENT_IS_PTHREAD: boolean;
    ENVIRONMENT_IS_SIDECAR: boolean;
    ABORT: boolean;
    EXITSTATUS: number;

    HEAP8: Int8Array,
    HEAP16: Int16Array;
    HEAP32: Int32Array;
    HEAP64: BigInt64Array;
    HEAPU64: BigUint64Array;
    HEAPU8: Uint8Array;
    HEAPU16: Uint16Array;
    HEAPU32: Uint32Array;
    HEAPF32: Float32Array;
    HEAPF64: Float64Array;

    ExitStatus: (exitCode: number) => number;
    _exit: (exitCode: number, implicit?: boolean) => void;
    abort: (reason: any) => void;
    ___trap: () => void;
    ___funcs_on_exit: () => void;
    safeSetTimeout: (func: Function, timeout: number) => number;
    exitJS: (status: number, implicit?: boolean | number) => void;
    runtimeKeepalivePop: () => void;
    runtimeKeepalivePush: () => void;

    writeI53ToI64(ptr: MemOffset, value: number): void;
    readI53FromI64(ptr: MemOffset): number;
    readI53FromU64(ptr: MemOffset): number;
    UTF16ToString(ptr: number, maxBytesToRead: number, ignoreNul: boolean): string;
    stringToUTF16(str: string, ptr: number, maxBytesToWrite: number): number;
    UTF8ArrayToString(u8Array: Uint8Array, idx?: number, maxBytesToRead?: number): string;
    UTF8Decoder: TextDecoder | null;

    wasmMemory: WebAssembly.Memory;
    wasmTable: WebAssembly.Table;
    wasmExports: {
        __stack_pointer: WebAssembly.Global;
        __coreclr_wasm_rtlrestorecontext_tag: object;
        [key: string]: unknown;
    };
}
