// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { MainInteropBinding, MainInteropReply, MainInteropRequest } from "../../Common/JavaScript/main-interop-mailbox";
import WasmEnableThreads from "consts:wasmEnableThreads";
import { isInt32, MailboxState, MainInteropWaitMode, mainInteropNow, openMainInteropMailbox } from "../../Common/JavaScript/main-interop-mailbox";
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
                reply = await dispatch(request, slot.callScopedAddress, generation, slot.deadline(), slot.markEntered);
            } catch (error) {
                const message = (error instanceof Error ? error.message : String(error)).slice(0, 512);
                reply = { kind: "error", message };
            }
            slot.markEntered();
            await slot.retireCallScopedLease(generation);
            slot.sendReply(reply);
        }
    }
}

async function dispatch(request: MainInteropRequest, callScopedAddress: number, generation: number, deadline: number, markEntered: () => void): Promise<MainInteropReply> {
    const exports: object = await getAssemblyExports(request.assembly);
    if (request.kind === "bind") {
        const bindings: MainInteropBinding[] = [];
        collectExports(exports, [], bindings);
        if (bindings.length === 0) throw new Error("No int or Task<int> JSExports with one int argument were found.");
        return { kind: "bound", bindings };
    }
    let entry: unknown = exports;
    for (const part of request.path) {
        if (typeof entry !== "object" || entry === null || !Object.hasOwn(entry, part)) {
            throw new Error("The .NET JSExport was not found.");
        }
        entry = (entry as Record<string, unknown>)[part];
    }
    const binding = typeof entry === "function" ? mainInteropExports.get(entry) : undefined;
    if (!binding || binding.synchronous !== (request.waitMode !== MainInteropWaitMode.Async)) {
        throw new Error("Unsupported .NET JSExport signature for this call.");
    }
    if (mainInteropNow() >= deadline) throw new Error("The .NET JSExport request timed out.");
    const result = binding.invoke(request.argument, { address: callScopedAddress, generation, waitMode: request.waitMode });
    markEntered();
    const value: unknown = await result;
    if (!isInt32(value)) throw new Error("Expected an int result from the .NET JSExport.");
    return { kind: "result", value };
}

function collectExports(exports: object, prefix: string[], bindings: MainInteropBinding[]): void {
    for (const [name, entry] of Object.entries(exports)) {
        const path = [...prefix, name];
        const binding = typeof entry === "function" ? mainInteropExports.get(entry) : undefined;
        if (binding) {
            bindings.push({ path, synchronous: binding.synchronous });
        } else if (typeof entry === "object" && entry !== null) {
            collectExports(entry, path, bindings);
        }
    }
}
