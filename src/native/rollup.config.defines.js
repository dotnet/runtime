//! Licensed to the .NET Foundation under one or more agreements.
//! The .NET Foundation licenses this file to you under the MIT license.

/* eslint-disable no-console */

import { execFileSync } from "node:child_process";

if (process.env.ContinuousIntegrationBuild === undefined) {
    throw new Error("ContinuousIntegrationBuild environment variable is not defined");
}
if (process.env.Configuration === undefined) {
    throw new Error("Configuration environment variable is not defined");
}
if (process.env.ProductVersion === undefined) {
    throw new Error("ProductVersion environment variable is not defined");
}

export const isDebug = process.env.Configuration.toLowerCase() !== "release";
export const configuration = isDebug ? "Debug" : "Release";
export const wasm64 = process.env.TargetArchitecture === "wasm64";
export const productVersion = process.env.ProductVersion;
export const isContinuousIntegrationBuild = process.env.ContinuousIntegrationBuild === "true" ? true : false;
export const staticLibDestination = process.env.StaticLibDestination || `../../artifacts/obj/native/net${productVersion}-browser-${configuration}-wasm`;

console.log(`Rollup configuration: Configuration=${configuration}, Wasm64=${wasm64}, ProductVersion=${productVersion}, ContinuousIntegrationBuild=${isContinuousIntegrationBuild}`);

export const banner = "//! Licensed to the .NET Foundation under one or more agreements.\n//! The .NET Foundation licenses this file to you under the MIT license.\n//! This is generated file, see src/native/rollup.config.js\n\n";
export const banner_dts = banner + "//! This is not considered public API with backward compatibility guarantees. \n";
export const keep_classnames = /(ManagedObject|ManagedError|Span|ArraySegment)/;
export const keep_fnames = /(dotnetUpdateInternals|dotnetUpdateInternalsSubscriber)/;
export const reserved = [
    "_ems_", "Module",
    "dotnetInternals", "dotnetUpdateInternals", "dotnetUpdateInternalsSubscriber", "dotnetInitializeModule",
    "dotnetLogger", "dotnetAssert", "dotnetApi",
    "dotnetLoaderExports", "dotnetRuntimeExports", "dotnetBrowserHostExports", "dotnetInteropJSExports",
    "dotnetNativeBrowserExports", "dotnetBrowserUtilsExports", "dotnetDiagnosticsExports",
];

export const externalDependencies = ["module", "process", "perf_hooks", "node:crypto"];
export const artifactsObjDir = "../../artifacts/obj";

export let gitHash;
try {
    gitHash = execFileSync("git", ["rev-parse", "HEAD"], {
        encoding: "utf8",
        stdio: ["ignore", "pipe", "ignore"],
    }).trim();
} catch {
    // Builds outside a Git checkout leave the hash undefined, matching git-commit-info.
}

export const envConstants = {
    productVersion,
    configuration,
    wasm64,
    gitHash,
    isContinuousIntegrationBuild,
    wasmEnableThreads: process.env.WasmEnableThreads === "true",
};

/* eslint-disable quotes */
export const inlinefastCheck = [
    {
        pattern: 'dotnetAssert\\.fastCheck\\(([^,]*), \\(\\) => *`([^`]*)`\\);',
        replacement: (match) => `if (!(${match[1]})) throw new Error(\`Assert failed: ${match[2]}\`); // inlined fastCheck`
    },
    {
        pattern: 'dotnetAssert\\.fastCheck\\(([^,]*), \\(\\) => *"([^"]*)"\\);',
        replacement: (match) => `if (!(${match[1]})) throw new Error(\`Assert failed: ${match[2]}\`); // inlined fastCheck`
    },
];
