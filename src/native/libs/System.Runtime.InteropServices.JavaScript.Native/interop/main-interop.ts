// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { MainInteropReply, MainInteropRequest } from "../../Common/JavaScript/main-interop-mailbox";
import WasmEnableThreads from "consts:wasmEnableThreads";
import { isInt32, MailboxState, mainInteropNow, openMainInteropMailbox } from "../../Common/JavaScript/main-interop-mailbox";
import { dotnetLogger } from "./cross-module";
import { getAssemblyExports, mainInteropExports } from "./invoke-cs";

export function serveMainInteropMailbox(memory: WebAssembly.Memory, offset: number): void {
    if (!WasmEnableThreads) throw new Error("The runtime has no managed Main Worker.");
    const mailbox = openMainInteropMailbox(memory, offset);
    for (const slot of mailbox.slots) {
        void serve(slot).catch(error => {
            mailbox.close();
            dotnetLogger.error("The .NET JSExport mailbox stopped:", error);
        });
    }

    // A pending managed Task owns its slot, but does not stop Main serving other slots.
    async function serve(slot: (typeof mailbox.slots)[number]) {
        while (true) {
            const state = slot.state();
            if (state === MailboxState.Closed) return;
            if (state !== MailboxState.RequestReady) {
                await slot.wait(state);
                continue;
            }
            if (!slot.claimRequest()) continue;

            const generation = slot.generation();
            let reply: MainInteropReply;
            try {
                const request = slot.readRequest();
                reply = await dispatch(request, slot.causalAddress, generation, slot.deadline(), slot.markEntered);
            } catch (error) {
                const message = (error instanceof Error ? error.message : String(error)).slice(0, 512);
                reply = { kind: "error", message };
            }
            slot.markEntered();
            await slot.retireCausalLease(generation);
            slot.sendReply(reply);
        }
    }
}

async function dispatch(request: MainInteropRequest, causalAddress: number, generation: number, deadline: number, markEntered: () => void): Promise<MainInteropReply> {
    const exports: object = await getAssemblyExports(request.assembly);
    if (request.kind === "bind") {
        const paths: string[][] = [];
        collectExports(exports, [], paths);
        if (paths.length === 0) throw new Error("No Task<int> JSExports with one int argument were found.");
        return { kind: "bound", paths };
    }
    let entry: unknown = exports;
    for (const part of request.path) {
        if (typeof entry !== "object" || entry === null || !Object.hasOwn(entry, part)) {
            throw new Error("The .NET JSExport was not found.");
        }
        entry = (entry as Record<string, unknown>)[part];
    }
    const invoke = typeof entry === "function" ? mainInteropExports.get(entry) : undefined;
    if (!invoke) throw new Error("Unsupported .NET JSExport signature.");
    if (mainInteropNow() >= deadline) throw new Error("The .NET JSExport request timed out.");
    const result = invoke(request.argument, { address: causalAddress, generation });
    markEntered();
    const value: unknown = await result;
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
