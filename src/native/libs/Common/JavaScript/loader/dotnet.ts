// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/**
 * This is root of **JavaScript module** that would become of `dotnet.js`.
 * It implements host for the browser together with `src/native/corehost/browserhost`.
 * It exposes the public JS runtime APIs that is implemented in `dotnet.runtime.ts`.
 * It's good to keep this file small.
 */

import type { DotnetHostBuilder, LoaderConfig } from "./types";

import { HostBuilder } from "./host-builder";
import { initPolyfillsEarly } from "./polyfills";
import { exit as loaderExit } from "./exit";
import { dotnetApi } from "./cross-module";
import { isRuntimeOwner } from "./bootstrap";
import { listenForOwnerStartup } from "./owner-worker";
import { dotnetInitializeModule } from ".";

dotnetInitializeModule();
await initPolyfillsEarly();

const bootConfig: LoaderConfig = /*! dotnetBootConfig */{};
export const dotnet: DotnetHostBuilder = new HostBuilder();
if (isRuntimeOwner) {
    listenForOwnerStartup(bootConfig);
} else {
    dotnet.withConfig(bootConfig);
}

export function exit(code: number, reason?: unknown): void {
    (dotnetApi.exit ?? loaderExit)(code, reason);
}
