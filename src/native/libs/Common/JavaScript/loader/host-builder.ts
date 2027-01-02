// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { DotnetHostBuilder, LoaderConfig, RuntimeAPI, LoadBootResourceCallback, DotnetModuleConfig } from "./types";

import { Module, dotnetApi } from "./cross-module";
import { extractLegacyModuleCallbacks, loaderCallbacks } from "./callbacks";
import { loaderConfig, mergeLoaderConfig, validateLoaderConfig } from "./config";
import { createRuntime } from "./run";
import { abort } from "./exit";
import { setLoadBootResourceCallback } from "./assets";
import { needsRuntimeOwner } from "./bootstrap";
import { createWorkerRuntime } from "./owner-worker";

let applicationArguments: string[] | undefined = [];

/* eslint-disable @typescript-eslint/no-unused-vars */
export class HostBuilder implements DotnetHostBuilder {
    private dotnetApi: RuntimeAPI | undefined;
    withConfig(config: LoaderConfig): DotnetHostBuilder {
        mergeLoaderConfig(config);
        return this;
    }
    /**
     * @deprecated This method is no longer supported and will be removed in a future version.
     */
    withConfigSrc(_configSrc: string): DotnetHostBuilder {
        return this;
    }
    withApplicationArguments(...args: string[]): DotnetHostBuilder {
        applicationArguments = args;
        return this;
    }
    withEnvironmentVariable(name: string, value: string): DotnetHostBuilder {
        mergeLoaderConfig({
            environmentVariables: {
                [name]: value
            }
        });
        return this;
    }
    withEnvironmentVariables(variables: { [i: string]: string; }): DotnetHostBuilder {
        mergeLoaderConfig({
            environmentVariables: variables
        });
        return this;
    }
    withVirtualWorkingDirectory(vfsPath: string): DotnetHostBuilder {
        mergeLoaderConfig({
            virtualWorkingDirectory: vfsPath
        });
        return this;
    }
    withDiagnosticTracing(enabled: boolean): DotnetHostBuilder {
        mergeLoaderConfig({
            diagnosticTracing: enabled
        });
        return this;
    }
    withDebugging(level: number): DotnetHostBuilder {
        mergeLoaderConfig({
            debugLevel: level
        });
        return this;
    }
    withMainAssembly(mainAssemblyName: string): DotnetHostBuilder {
        mergeLoaderConfig({
            mainAssemblyName: mainAssemblyName
        });
        return this;
    }
    withApplicationArgumentsFromQuery(): DotnetHostBuilder {
        if (!globalThis.window) {
            throw new Error("Missing window to the query parameters from");
        }

        if (typeof globalThis.URLSearchParams === "undefined") {
            throw new Error("URLSearchParams is supported");
        }

        const params = new URLSearchParams(globalThis.window.location.search);
        const values = params.getAll("arg");
        return this.withApplicationArguments(...values);
    }
    withApplicationEnvironment(applicationEnvironment?: string): DotnetHostBuilder {
        mergeLoaderConfig({
            applicationEnvironment: applicationEnvironment
        });
        return this;
    }
    withApplicationCulture(applicationCulture?: string): DotnetHostBuilder {
        mergeLoaderConfig({
            applicationCulture: applicationCulture
        });
        return this;
    }
    withDownloadResourceProgress(callback?: (resourcesLoaded: number, totalResources: number) => void): DotnetHostBuilder {
        loaderCallbacks.downloadResourceProgress = callback;
        return this;
    }
    withConfigLoaded(callback?: (config: LoaderConfig) => void | Promise<void>): DotnetHostBuilder {
        if (callback) {
            loaderCallbacks.configLoaded.push(callback);
        }
        return this;
    }
    withDotnetReady(callback?: () => void | Promise<void>): DotnetHostBuilder {
        loaderCallbacks.dotnetReady = callback;
        return this;
    }
    withResourceLoader(loadBootResource?: LoadBootResourceCallback): DotnetHostBuilder {
        setLoadBootResourceCallback(loadBootResource);
        return this;
    }

    // internal
    withModuleConfig(moduleConfig: DotnetModuleConfig): DotnetHostBuilder {
        const nativeConfig = extractLegacyModuleCallbacks(moduleConfig);
        if (needsRuntimeOwner) {
            const unsupported = Object.keys(nativeConfig).filter(key => !["out", "err", "print", "printErr"].includes(key));
            if (unsupported.length) throw new Error(`Native Module options are not supported across the .NET runtime Worker boundary: ${unsupported.join(", ")}`);
        }
        Object.assign(Module, nativeConfig);
        return this;
    }

    async download(httpCacheOnly?: boolean): Promise<void> {
        try {
            validateLoaderConfig();
            return needsRuntimeOwner && !httpCacheOnly ? createWorkerRuntime(true) : createRuntime(true, httpCacheOnly ?? false);
        } catch (err) {
            abort(1, err);
            throw err;
        }
    }

    async create(): Promise<RuntimeAPI> {
        try {
            validateLoaderConfig();
            if (needsRuntimeOwner) {
                await createWorkerRuntime(false);
            } else {
                await createRuntime(false);
            }
            this.dotnetApi = dotnetApi;
            return this.dotnetApi;
        } catch (err) {
            abort(1, err);
            throw err;
        }
    }

    /**
     * @deprecated use runMain() or runMainAndExit() instead.
     */
    run(): Promise<number> {
        return this.runMain();
    }

    async runMain(): Promise<number> {
        try {
            if (!this.dotnetApi) {
                await this.create();
            } else {
                validateLoaderConfig();
            }
            return this.dotnetApi!.runMain(loaderConfig.mainAssemblyName, applicationArguments);
        } catch (err) {
            abort(1, err);
            throw err;
        }
    }

    async runMainAndExit(): Promise<number> {
        try {
            if (!this.dotnetApi) {
                await this.create();
            } else {
                validateLoaderConfig();
            }
            return this.dotnetApi!.runMainAndExit(loaderConfig.mainAssemblyName, applicationArguments);
        } catch (err) {
            abort(1, err);
            throw err;
        }
    }
}
