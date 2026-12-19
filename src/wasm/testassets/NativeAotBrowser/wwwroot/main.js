// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { dotnet } from './_framework/dotnet.js';

const { setModuleImports, getAssemblyExports, getConfig } = await dotnet
    .withConfig({ appendElementOnExit: true, logExitCode: true, exitOnUnhandledError: true })
    .create();

function testOutput(message) {
    console.log(`TestOutput -> ${message}`);
}

setModuleImports('main.js', { testOutput });

const { BrowserInterop } = await getAssemblyExports(getConfig().mainAssemblyName);
testOutput(BrowserInterop.GetGreeting());
await dotnet.runMainAndExit();
