// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { MainInteropReply, MainInteropRequest } from "../../Common/JavaScript/main-interop-mailbox";
import WasmEnableThreads from "consts:wasmEnableThreads";
import { isInt32, MailboxState, openMainInteropMailbox } from "../../Common/JavaScript/main-interop-mailbox";
import { dotnetLogger } from "./cross-module";
import { getAssemblyExports, mainInteropExports } from "./invoke-cs";

export function serveMainInteropMailbox(memory: WebAssembly.Memory, offset: number): void {
    if (!WasmEnableThreads) throw new Error("The runtime has no managed Main Worker.");
    const mailbox = openMainInteropMailbox(memory, offset);
    void serve().catch(error => {
        mailbox.close();
        dotnetLogger.error("The .NET JSExport mailbox stopped:", error);
    });

    async function serve() {
        while (true) {
            const state = mailbox.state();
            if (state === MailboxState.Closed) return;
            if (state !== MailboxState.Request) {
                await mailbox.wait(state);
                continue;
            }

            try {
                const request = mailbox.read<MainInteropRequest>();
                const reply = await dispatch(request);
                mailbox.publish(MailboxState.Request, MailboxState.Reply, reply);
            } catch (error) {
                const message = (error instanceof Error ? error.message : String(error)).slice(0, 512);
                mailbox.publish(MailboxState.Request, MailboxState.Reply, { kind: "error", message });
            }
        }
    }
}

async function dispatch(request: MainInteropRequest): Promise<MainInteropReply> {
    const exports: object = await getAssemblyExports(request.assembly);
    if (request.kind === "bind") {
        const paths: string[][] = [];
        collectExports(exports, [], paths);
        if (paths.length === 0) throw new Error("No Task<int> JSExports with one int argument were found.");
        return { kind: "bound", paths };
    }
    if (request.kind !== "invoke" || !isInt32(request.argument)) throw new Error("Invalid .NET JSExport request.");
    let entry: unknown = exports;
    for (const part of request.path) {
        if (typeof entry !== "object" || entry === null || !Object.hasOwn(entry, part)) {
            throw new Error("The .NET JSExport was not found.");
        }
        entry = (entry as Record<string, unknown>)[part];
    }
    if (typeof entry !== "function" || !mainInteropExports.has(entry)) throw new Error("Unsupported .NET JSExport signature.");
    const value: unknown = await entry(request.argument);
    if (!isInt32(value)) throw new Error("Expected an int result from the .NET JSExport.");
    return { kind: "result", value };
}

function collectExports(exports: object, prefix: string[], paths: string[][]): void {
    for (const [name, entry] of Object.entries(exports)) {
        const path = [...prefix, name];
        if (typeof entry === "function" && mainInteropExports.has(entry)) {
            paths.push(path);
        } else if (typeof entry === "object" && entry !== null) {
            collectExports(entry, path, paths);
        }
    }
}
