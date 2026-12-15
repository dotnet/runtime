// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { EmscriptenModule, NativePointer, TypedArray } from "./emscripten";

// -----------------------------------------------------------
// this files has all public exports from the dotnet.js module
// -----------------------------------------------------------

export interface DotnetHostBuilder {
    /**
     * @param config default values for the runtime configuration. It will be merged with the default values.
     */
    withConfig(config: LoaderConfig): DotnetHostBuilder;
    /**
     * @deprecated This method is no longer supported and will be removed in a future version.
     */
    withConfigSrc(configSrc: string): DotnetHostBuilder;
    /**
     * "command line" arguments for the Main() method.
     * @param args
     */
    withApplicationArguments(...args: string[]): DotnetHostBuilder;
    /**
     * Sets the environment variable for the "process"
     */
    withEnvironmentVariable(name: string, value: string): DotnetHostBuilder;
    /**
     * Sets the environment variables for the "process"
     */
    withEnvironmentVariables(variables: {
        [i: string]: string;
    }): DotnetHostBuilder;
    /**
     * Sets the "current directory" for the "process" on the virtual file system.
     */
    withVirtualWorkingDirectory(vfsPath: string): DotnetHostBuilder;
    /**
     * @param enabled if "true", writes diagnostic messages during runtime startup and execution to the browser console.
     */
    withDiagnosticTracing(enabled: boolean): DotnetHostBuilder;
    /**
     * @param level
     * level > 0 enables debugging and sets the logging level to debug
     * level == 0 disables debugging and enables interpreter optimizations
     * level < 0 enables debugging and disables debug logging.
     */
    withDebugging(level: number): DotnetHostBuilder;
    /**
     * @param mainAssemblyName Sets the name of the assembly with the Main() method. Default is the same as the .csproj name.
     */
    withMainAssembly(mainAssemblyName: string): DotnetHostBuilder;
    /**
     * Supply "command line" arguments for the Main() method from browser query arguments named "arg". Eg. `index.html?arg=A&arg=B&arg=C`.
     * @param args
     */
    withApplicationArgumentsFromQuery(): DotnetHostBuilder;
    /**
     * Sets application environment, such as "Development", "Staging", "Production", etc.
     */
    withApplicationEnvironment(applicationEnvironment?: string): DotnetHostBuilder;
    /**
     * Sets application culture. This is a name specified in the BCP 47 format. See https://tools.ietf.org/html/bcp47
     */
    withApplicationCulture(applicationCulture?: string): DotnetHostBuilder;
    /**
     * Sets a callback that is invoked after each resource finishes downloading.
     */
    withDownloadResourceProgress(callback?: (resourcesLoaded: number, totalResources: number) => void): DotnetHostBuilder;
    /**
     * Adds a callback that is invoked after the runtime configuration is loaded.
     * Callbacks run in registration order, awaiting each callback before invoking the next.
     * If a callback throws or rejects, subsequent callbacks are not invoked and startup fails.
     * Callbacks registered during invocation are not included in the current invocation.
     * Passing undefined has no effect.
     */
    withConfigLoaded(callback?: (config: LoaderConfig) => void | Promise<void>): DotnetHostBuilder;
    /**
     * Overrides the built-in boot resource loading mechanism so that boot resources can be fetched
     * from a custom source, such as an external CDN.
     */
    withResourceLoader(loadBootResource?: LoadBootResourceCallback): DotnetHostBuilder;
    /**
     * Downloads all the assets but doesn't create the runtime instance.
     * @param httpCacheOnly If true, resources are only fetched into the browser HTTP cache
     *   and discarded. A subsequent create() call will re-fetch from cache and do full init.
     *   If false (default), resources are downloaded and loaded into WASM memory, so that
     *   a subsequent create() call only needs to initialize the managed runtime.
     * Worker hosting preloads memory in the same worker later used by create().
     */
    download(httpCacheOnly?: boolean): Promise<void>;
    /**
     * Starts the runtime and returns promise of the API object.
     */
    create(): Promise<RuntimeAPI>;
    /**
     * Runs the Main() method of the application and keeps the runtime alive.
     * You can provide "command line" arguments for the Main() method using
     * - dotnet.withApplicationArguments("A", "B", "C")
     * - dotnet.withApplicationArgumentsFromQuery()
     */
    runMain(): Promise<number>;
    /**
     * Runs the Main() method of the application and exits the runtime.
     * You can provide "command line" arguments for the Main() method using
     * - dotnet.withApplicationArguments("A", "B", "C")
     * - dotnet.withApplicationArgumentsFromQuery()
     * Note: after the runtime exits, it would reject all further calls to the API.
     * You can use run() if you want to keep the runtime alive.
     */
    runMainAndExit(): Promise<number>;
}
export type LoaderConfig = {
    /**
     * It will not fail the startup is .pdb files can't be downloaded
     */
    ignorePdbLoadErrors?: boolean;
    /**
     * We are throttling parallel downloads in order to avoid net::ERR_INSUFFICIENT_RESOURCES on chrome. The default value is 16.
     */
    maxParallelDownloads?: number;
    /**
     * We are making up to 2 more delayed attempts to download same asset. Default true.
     */
    enableDownloadRetry?: boolean;
    /**
     * Name of the assembly with main entrypoint
     */
    mainAssemblyName?: string;
    /**
     * Configures the runtime's globalization mode
     */
    globalizationMode?: GlobalizationMode;
    /**
     * debugLevel > 0 enables debugging and sets the debug log level to debugLevel
     * debugLevel == 0 disables debugging and enables interpreter optimizations
     * debugLevel < 0 enables debugging and disables debug logging.
     */
    debugLevel?: number;
    /**
     * Configures use of the `integrity` directive for fetching assets
     */
    disableIntegrityCheck?: boolean;
    /**
     * Configures use of the `no-cache` directive for fetching assets
     */
    disableNoCacheFetch?: boolean;
    /**
    * Enables diagnostic log messages during startup
    */
    diagnosticTracing?: boolean;
    /**
     * Dictionary-style Object containing environment variables
     */
    environmentVariables?: {
        [i: string]: string;
    };
    /**
     * Subset of runtimeconfig.json
     */
    runtimeConfig?: {
        runtimeOptions?: {
            configProperties?: {
                [i: string]: string | number | boolean;
            };
        };
    };
    /**
     * initial number of workers to add to the emscripten pthread pool
     */
    pthreadPoolInitialSize?: number;
    /**
     * number of unused workers kept in the emscripten pthread pool after startup
     */
    pthreadPoolUnusedSize?: number;
    /**
     * If true, a list of the methods optimized by the interpreter will be saved and used for faster startup
     *  on future runs of the application
     */
    interpreterPgo?: boolean;
    /**
     * Configures how long to wait before saving the interpreter PGO list. If your application takes
     *  a while to start you should adjust this value.
     */
    interpreterPgoSaveDelay?: number;
    /**
     * application environment
     */
    applicationEnvironment?: string;
    /**
     * Gets the application culture. This is a name specified in the BCP 47 format. See https://tools.ietf.org/html/bcp47
     */
    applicationCulture?: string;
    resources?: Assets;
    /**
     * appsettings files to load to VFS
     */
    appsettings?: string[];
    /**
     * config extensions declared in MSBuild items @(WasmBootConfigExtension)
     */
    extensions?: {
        [name: string]: any;
    };
    /**
     * This is initial working directory for the runtime on the virtual file system. Default is "/".
     */
    virtualWorkingDirectory?: string;
    /**
     * This is the arguments to the Main() method of the program when called with dotnet.run() Default is [].
     * Note: RuntimeAPI.runMain() and RuntimeAPI.runMainAndExit() will replace this value, if they provide it.
     */
    applicationArguments?: string[];
    /**
     * Configures the runtime to start on a dedicated web worker.
     * Emitted by WasmRunInWorker=true together with app-owned shared native/R2R assets.
     * Application interop and its handles remain on UI; native execution and HTTP/WebSocket
     * clients, including their interop handles and Promises, run in the worker.
     * JavaScript object references cannot be passed to another realm.
     * Requires COOP/COEP headers and SharedArrayBuffer support.
     */
    runInWorker?: boolean;
    /**
     * Optional worker startup settings. These do not enable worker hosting.
     */
    workerOptions?: WorkerOptions;
};
export type WorkerOptions = {
    /**
     * Timeout in milliseconds to receive the worker's preload or ready message after
     * spawning the worker or resuming a preload. Excludes UI work before spawning
     * or after the reply, and is separate from the synchronous interop deadline.
     * Default is 30000 (30 seconds); 0 disables the startup timeout.
     */
    timeoutMs?: number;
};
export type ResourceExtensions = {
    [extensionName: string]: ResourceList;
};
export interface Assets {
    hash?: string;
    coreAssembly: AssemblyAsset[];
    assembly: AssemblyAsset[];
    lazyAssembly?: AssemblyAsset[];
    corePdb?: PdbAsset[];
    pdb?: PdbAsset[];
    jsModuleDiagnostics?: JsAsset[];
    jsModuleNative: JsAsset[];
    jsModuleRuntime: JsAsset[];
    wasmSymbols?: SymbolsAsset[];
    wasmNative: WasmAsset[];
    icu?: IcuAsset[];
    satelliteResources?: {
        [cultureName: string]: AssemblyAsset[];
    };
    modulesAfterConfigLoaded?: JsAsset[];
    modulesAfterRuntimeReady?: JsAsset[];
    extensions?: ResourceExtensions;
    vfs?: VfsAsset[];
    appsettings?: AppSettings[];
}
export type Asset = {
    /**
     * this should be absolute url to the asset
     */
    resolvedUrl?: string;
    /**
     * If true, the runtime startup would not fail if the asset download was not successful.
     */
    isOptional?: boolean;
    /**
     * If provided, runtime doesn't have to fetch the data.
     * Runtime would set the buffer to null after instantiation to free the memory.
     */
    buffer?: ArrayBuffer | Promise<ArrayBuffer>;
    /**
     * It's metadata + fetch-like Promise<Response>
     * If provided, the runtime doesn't have to initiate the download. It would just await the response.
     */
    pendingDownload?: LoadingResource;
};
export type WasmAsset = Asset & {
    name: string;
    hash?: string | null | "";
};
export type AssemblyAsset = Asset & {
    virtualPath: string;
    name: string;
    hash?: string | null | "";
};
export type WebcilAsset = AssemblyAsset & {
    /**
     * The size in bytes of the Webcil payload to allocate. Present for every Webcil-in-wasm
     * assembly; the runtime uses it to instantiate the image without buffering its bytes or parsing
     * the wasm data section.
     */
    payloadSize?: number;
    /**
     * For ReadyToRun (R2R) webcil-in-wasm images only: the number of table entries the module needs.
     * The runtime grows the indirect-call table by this amount before instantiation. Absent for
     * plain (non-R2R) webcil.
     */
    tableSize?: number;
    /**
     * Set on the composite ReadyToRun owner image. It carries native code for its component assemblies
     * but is not itself a managed assembly: it keeps its .wasm virtual path and is not a trusted platform assembly.
     */
    isCompositeImage?: boolean;
};
export type PdbAsset = Asset & {
    virtualPath: string;
    name: string;
    hash?: string | null | "";
};
export type JsAsset = Asset & {
    /**
     * If provided, runtime doesn't have to import it's JavaScript modules.
     * This will not work for multi-threaded runtime.
     * Module namespaces are realm-local: worker runtime/native modules must also have
     * an importable URL; a namespace supplied on UI is not copied into the worker.
     */
    moduleExports?: any | Promise<any>;
    name?: string;
};
export type SymbolsAsset = Asset & {
    name: string;
    hash?: string | null | "";
};
export type VfsAsset = Asset & {
    virtualPath: string;
    name: string;
    hash?: string | null | "";
};
export type AppSettings = VfsAsset & {
    loadIntoVfs: boolean;
};
export type IcuAsset = Asset & {
    virtualPath: string;
    name: string;
    hash?: string | null | "";
};
/**
 * A "key" is name of the file, a "value" is optional hash for integrity check.
 */
export type ResourceList = {
    [name: string]: string | null | "";
};
/**
 * Overrides the built-in boot resource loading mechanism so that boot resources can be fetched
 * from a custom source, such as an external CDN.
 * @param type The type of the resource to be loaded.
 * @param name The name of the resource to be loaded.
 * @param defaultUri The URI from which the framework would fetch the resource by default. The URI may be relative or absolute.
 * @param integrity The integrity string representing the expected content in the response.
 * @param behavior The detailed behavior/type of the resource to be loaded.
 * @returns A URI string or a Response promise to override the loading process, or null/undefined to allow the default loading behavior.
 * When returned string is not qualified with `./` or absolute URL, it will be resolved against the application base URI.
 */
export type LoadBootResourceCallback = (type: WebAssemblyBootResourceType, name: string, defaultUri: string, integrity: string, behavior: AssetBehaviors) => string | Promise<Response> | Promise<BootModule> | null | undefined;
export type BootModule = {
    config: LoaderConfig;
};
export interface LoadingResource {
    name: string;
    url: string;
    response: Promise<Response>;
}
export interface AssetEntry {
    /**
     * the name of the asset, including extension.
     */
    name: string;
    /**
     * determines how the asset will be handled once loaded
     */
    behavior: AssetBehaviors;
    /**
     * this should be absolute url to the asset
     */
    resolvedUrl?: string;
    /**
     * the integrity hash of the asset (if any)
     */
    hash?: string | null | "";
    /**
     * If specified, overrides the path of the asset in the virtual filesystem and similar data structures once downloaded.
     */
    virtualPath?: string;
    /**
     * Culture code
     */
    culture?: string;
    /**
     * If true, the runtime startup would not fail if the asset download was not successful.
     */
    isOptional?: boolean;
    /**
     * If provided, runtime doesn't have to fetch the data.
     * Runtime would set the buffer to null after instantiation to free the memory.
     */
    buffer?: ArrayBuffer | Promise<ArrayBuffer>;
    /**
     * If provided, runtime doesn't have to import it's JavaScript modules.
     * This will not work for multi-threaded runtime.
     */
    moduleExports?: any | Promise<any>;
    /**
     * It's metadata + fetch-like Promise<Response>
     * If provided, the runtime doesn't have to initiate the download. It would just await the response.
     */
    pendingDownload?: LoadingResource;
}
export type SingleAssetBehaviors =
    /**
     * The binary of the .NET runtime.
     */
    "dotnetwasm"
    /**
     * The javascript module for loader.
     */
    | "js-module-dotnet"
    /**
     * The javascript module for diagnostic server and client.
     */
    | "js-module-diagnostics"
    /**
     * The javascript module for runtime.
     */
    | "js-module-runtime"
    /**
     * The javascript module for emscripten.
     */
    | "js-module-native"
    /**
     * Typically dotnet.boot.js
     */
    | "manifest"
    /**
     * The debugging symbols
     */
    | "symbols";
export type AssetBehaviors = SingleAssetBehaviors |
    /**
     * Load asset as a managed resource assembly.
     */
    "resource"
    /**
     * Load asset as a managed assembly.
     */
    | "assembly"
    /**
     * Load asset as a managed debugging information.
     */
    | "pdb"
    /**
     * Store asset into the native heap.
     */
    | "heap"
    /**
     * Load asset as an ICU data archive.
     */
    | "icu"
    /**
     * Load asset into the virtual filesystem (for fopen, File.Open, etc).
     */
    | "vfs"
    /**
     * Retain application settings in JavaScript memory and optionally install them into VFS.
     */
    | "appsettings"
    /**
     * The javascript module that came from nuget package .
     */
    | "js-module-library-initializer"
    /**
     * Managed assembly packaged as Webcil v 1.0
     */
    | "webcil"
    ;
export declare const enum GlobalizationMode {
    /**
     * Load sharded ICU data.
     */
    Sharded = "sharded",
    /**
     * Load all ICU data.
     */
    All = "all",
    /**
     * Operate in invariant globalization mode.
     */
    Invariant = "invariant",
    /**
     * Use user defined icu file.
     */
    Custom = "custom"
}

export type DotnetModuleConfig = {
    config?: LoaderConfig;
    imports?: any;
    exports?: string[];
} & Partial<EmscriptenModule>;

export type RunAPIType = {
    /**
     * Runs the Main() method of the application.
     * Note: this will keep the .NET runtime alive and the APIs will be available for further calls.
     * @param mainAssemblyName name of the assembly with the Main() method. Optional. Default is the same as the .csproj name.
     * @param args command line arguments for the Main() method. Optional.
     * @returns exit code of the Main() method.
     */
    runMain: (mainAssemblyName?: string, args?: string[]) => Promise<number>;
    /**
     * Runs the Main() method of the application and exits the runtime.
     * Note: after the runtime exits, it would reject all further calls to the API.
     * @param mainAssemblyName name of the assembly with the Main() method. Optional. Default is the same as the .csproj name.
     * @param args command line arguments for the Main() method. Optional.
     * @returns exit code of the Main() method.
     */
    runMainAndExit: (mainAssemblyName?: string, args?: string[]) => Promise<number>;
    /**
     * Exits the runtime.
     * Note: after the runtime exits, it would reject all further calls to the API.
     * @param code "process" exit code.
     * @param reason could be a string or an Error object.
     */
    exit: (code: number, reason?: any) => void;
    /**
     * Returns the [JSExport] methods of the assembly with the given name
     * @param assemblyName
     */
    getAssemblyExports(assemblyName: string): Promise<any>;
    /**
     * Provides functions which could be imported by the managed code using [JSImport]
     * @param moduleName maps to the second parameter of [JSImport]
     * @param moduleImports object with functions which could be imported by the managed code. The keys map to the first parameter of [JSImport]
     */
    setModuleImports(moduleName: string, moduleImports: any): void;
    /**
     * Returns the configuration object used to start the runtime.
     * In worker mode this is the UI configuration; changes after startup are not synchronized to the native host.
     */
    getConfig: () => LoaderConfig;
    /**
     * Executes scripts which were loaded during runtime bootstrap.
     * You can register the scripts using LoaderConfig.resources.modulesAfterConfigLoaded and LoaderConfig.resources.modulesAfterRuntimeReady.
     */
    invokeLibraryInitializers: (functionName: string, args: any[]) => Promise<void>;
};

export type MemoryAPIType = {
    /**
     * Writes to the WASM linear memory
     */
    setHeapB32: (offset: NativePointer, value: number | boolean) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapB8: (offset: NativePointer, value: number | boolean) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapU8: (offset: NativePointer, value: number) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapU16: (offset: NativePointer, value: number) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapU32: (offset: NativePointer, value: NativePointer | number) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapI8: (offset: NativePointer, value: number) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapI16: (offset: NativePointer, value: number) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapI32: (offset: NativePointer, value: number) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapI52: (offset: NativePointer, value: number) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapU52: (offset: NativePointer, value: number) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapI64Big: (offset: NativePointer, value: bigint) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapF32: (offset: NativePointer, value: number) => void;
    /**
     * Writes to the WASM linear memory
     */
    setHeapF64: (offset: NativePointer, value: number) => void;
    /**
     * Reads from the WASM linear memory
     */
    getHeapB32: (offset: NativePointer) => boolean;
    /**
     * Reads from the WASM linear memory
     */
    getHeapB8: (offset: NativePointer) => boolean;
    /**
     * Reads from the WASM linear memory
     */
    getHeapU8: (offset: NativePointer) => number;
    /**
     * Reads from the WASM linear memory
     */
    getHeapU16: (offset: NativePointer) => number;
    /**
     * Reads from the WASM linear memory
     */
    getHeapU32: (offset: NativePointer) => number;
    /**
     * Reads from the WASM linear memory
     */
    getHeapI8: (offset: NativePointer) => number;
    /**
     * Reads from the WASM linear memory
     */
    getHeapI16: (offset: NativePointer) => number;
    /**
     * Reads from the WASM linear memory
     */
    getHeapI32: (offset: NativePointer) => number;
    /**
     * Reads from the WASM linear memory
     */
    getHeapI52: (offset: NativePointer) => number;
    /**
     * Reads from the WASM linear memory
     */
    getHeapU52: (offset: NativePointer) => number;
    /**
     * Reads from the WASM linear memory
     */
    getHeapI64Big: (offset: NativePointer) => bigint;
    /**
     * Reads from the WASM linear memory
     */
    getHeapF32: (offset: NativePointer) => number;
    /**
     * Reads from the WASM linear memory
     */
    getHeapF64: (offset: NativePointer) => number;
    /**
     * Returns a short term view of the WASM linear memory. Don't store the reference, don't use it after await.
     */
    localHeapViewI8: () => Int8Array;
    /**
     * Returns a short term view of the WASM linear memory. Don't store the reference, don't use it after await.
     */
    localHeapViewI16: () => Int16Array;
    /**
     * Returns a short term view of the WASM linear memory. Don't store the reference, don't use it after await.
     */
    localHeapViewI32: () => Int32Array;
    /**
     * Returns a short term view of the WASM linear memory. Don't store the reference, don't use it after await.
     */
    localHeapViewI64Big: () => BigInt64Array;
    /**
     * Returns a short term view of the WASM linear memory. Don't store the reference, don't use it after await.
     */
    localHeapViewU8: () => Uint8Array;
    /**
     * Returns a short term view of the WASM linear memory. Don't store the reference, don't use it after await.
     */
    localHeapViewU16: () => Uint16Array;
    /**
     * Returns a short term view of the WASM linear memory. Don't store the reference, don't use it after await.
     */
    localHeapViewU32: () => Uint32Array;
    /**
     * Returns a short term view of the WASM linear memory. Don't store the reference, don't use it after await.
     */
    localHeapViewF32: () => Float32Array;
    /**
     * Returns a short term view of the WASM linear memory. Don't store the reference, don't use it after await.
     */
    localHeapViewF64: () => Float64Array;
};

export type DiagnosticsAPIType = {
    /**
     * Creates diagnostic trace file. Default is 60 seconds.
     * It could be opened in PerfView or Visual Studio as is.
     */
    collectCpuSamples: (options?: DiagnosticCommandOptions) => Promise<Uint8Array[]>;
    /**
     * Creates diagnostic trace file. Default is 60 seconds.
     * It could be opened in PerfView or Visual Studio as is.
     * It could be summarized by `dotnet-trace report xxx.nettrace topN -n 10`
     */
    collectMetrics: (options?: DiagnosticCommandOptions) => Promise<Uint8Array[]>;
    /**
     * Creates diagnostic trace file.
     * It could be opened in PerfView as is.
     * It could be converted for Visual Studio using `dotnet-gcdump convert`.
     */
    collectGcDump: (options?: DiagnosticCommandOptions) => Promise<Uint8Array[]>;
    /**
     * Creates a startup PGO trace file (method list, and block counts when the interpreter is instrumented).
     * The trace stops and downloads automatically after `durationSeconds` (default 10s).
     * Convert it with `dotnet-pgo create-mibc --trace xxx.nettrace ...` to drive a profile-guided crossgen2 build.
     */
    collectPgoTrace: (options?: DiagnosticCommandOptions) => Promise<Uint8Array[]>;
    /**
     * changes DOTNET_DiagnosticPorts and makes a new connection to WebSocket on that URL.
     */
    connectDSRouter(url: string): void;
};

export type DiagnosticCommandProviderV2 = {
    keywords: [number, number];
    logLevel: number;
    providerName: string;
    arguments: string | null;
};

export type DiagnosticCommandOptions = {
    durationSeconds?: number;
    intervalSeconds?: number;
    skipDownload?: boolean;
    circularBufferMB?: number;
    extraProviders?: DiagnosticCommandProviderV2[];
};
export type APIType = RunAPIType & MemoryAPIType & DiagnosticsAPIType;
export type RuntimeAPI = {
    INTERNAL: any;
    Module: EmscriptenModule;
    runtimeId: number;
    runtimeBuildInfo: {
        productVersion: string;
        gitHash: string;
        buildConfiguration: string;
        wasmEnableThreads: boolean;
        wasmEnableSIMD: boolean;
        wasmEnableExceptionHandling: boolean;
    };
} & APIType;
export type ModuleAPI = {
    /**
     * The builder for the .NET runtime.
     */
    dotnet: DotnetHostBuilder;
    /**
     * Terminates the runtime "process" and reject all further calls to the API.
     */
    exit: (code: number, reason?: any) => void;
};
export type CreateDotnetRuntimeType = (moduleFactory: DotnetModuleConfig | ((api: RuntimeAPI) => DotnetModuleConfig)) => Promise<RuntimeAPI>;
export type WebAssemblyBootResourceType = "assembly" | "pdb" | "dotnetjs" | "dotnetwasm" | "globalization" | "manifest" | "configuration";

export interface IDisposable {
    dispose(): void;
    get isDisposed(): boolean;
}
export interface IMemoryView extends IDisposable {
    /**
     * copies elements from provided source to the wasm memory.
     * target has to have the elements of the same type as the underlying C# array.
     * same as TypedArray.set()
     */
    set(source: TypedArray, targetOffset?: number): void;
    /**
     * copies elements from wasm memory to provided target.
     * target has to have the elements of the same type as the underlying C# array.
     */
    copyTo(target: TypedArray, sourceOffset?: number): void;
    /**
     * same as TypedArray.slice()
     */
    slice(start?: number, end?: number): TypedArray;
    get length(): number;
    get byteLength(): number;
}

export declare function exit(exitCode: number, reason?: any): void;

export declare const dotnet: DotnetHostBuilder;

export declare const createDotnetRuntime: CreateDotnetRuntimeType;
