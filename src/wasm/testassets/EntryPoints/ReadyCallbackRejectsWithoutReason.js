// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { dotnet } from "./_framework/dotnet.js";

const reason = new URLSearchParams(location.search).get("reason");
if (reason !== "null" && reason !== "undefined") {
    throw new Error(`Unknown ready callback rejection reason: ${reason}`);
}

const notifications = [];
dotnet.withConfig({ logExitCode: true })
    .withModuleConfig({ onExit: code => notifications.push(code) })
    .withDotnetReady(() => Promise.reject(reason === "null" ? null : undefined));

try {
    await dotnet.create();
    throw new Error("Expected dotnet.create() to reject");
} catch (error) {
    if (error?.status !== 1) {
        throw error;
    }
    globalThis.exitNotifications = notifications;
}
