// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { dotnet } from "./_framework/dotnet.js";

await dotnet
    .withEnvironmentVariable("DOTNET_ReadyToRun", arguments.includes("--no-r2r") ? "0" : "1")
    .withApplicationArguments(...arguments.filter(arg => arg !== "--no-r2r"))
    .run();
