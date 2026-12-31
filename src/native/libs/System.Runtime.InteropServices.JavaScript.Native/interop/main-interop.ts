// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { MainInteropReply, MainInteropRequest } from "../../Common/JavaScript/main-interop-mailbox";
import type { MainInteropBinding, MainInteropPortMessage, WindowInteropReply, WindowInteropRequest } from "../../Common/JavaScript/main-interop-channel";
import { copyWindowInteropValue, openMainInteropChannel } from "../../Common/JavaScript/main-interop-channel";
import WasmEnableThreads from "consts:wasmEnableThreads";
import { isInt32, MailboxState, MainInteropWaitMode, mainInteropNow, openMainInteropMailbox } from "../../Common/JavaScript/main-interop-mailbox";
import { dotnetLogger } from "./cross-module";
import { getAssemblyExports, mainInteropExports } from "./invoke-cs";
import { windowImportModules } from "./invoke-js";

export function serveMainInteropMailbox(memory: WebAssembly.Memory, offset: number): void {
    if (!WasmEnableThreads) throw new Error("The runtime has no managed Main Worker.");
    const mailbox = openMainInteropMailbox(memory, offset);
    globalThis.addEventListener("message", function attachWindowChannel(event: MessageEvent<Partial<MainInteropPortMessage>>) {
        if (!event.data?.dotnetMainInteropPort) return;
        globalThis.removeEventListener("message", attachWindowChannel);
        serveWindowInteropChannel(event.data.dotnetMainInteropPort);
    });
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

function serveWindowInteropChannel(port: MessagePort): void {
    const assemblies = new Map<string, object>();
    const channel = openMainInteropChannel(port, dispatchWindowRequest);

    async function dispatchWindowRequest(request: WindowInteropRequest, entered: () => void): Promise<WindowInteropReply> {
        switch (request.kind) {
            case "register":
                windowImportModules.set(request.module, async (name, args) => {
                    const reply = await channel.send({ kind: "import", module: request.module, name, args: args.map(copyWindowInteropValue) });
                    if (reply.kind !== "result") throw new Error("Unexpected .NET Window interop reply.");
                    return reply.value;
                });
                return { kind: "result", value: undefined };
            case "bind": {
                const exports: object = await getAssemblyExports(request.assembly);
                const bindings: MainInteropBinding[] = [];
                collectExports(exports, [], bindings);
                if (!bindings.length) throw new Error("No supported Window JSExports were found.");
                assemblies.set(request.assembly, exports);
                return { kind: "bound", bindings };
            }
            case "export": {
                const binding = findExport(assemblies.get(request.assembly), request.path);
                if (binding?.kind !== "async") throw new Error("Unsupported .NET JSExport signature for this call.");
                if (request.args.length !== binding.argsCount) throw new TypeError("Incorrect number of arguments for the .NET JSExport.");
                const result = binding.invoke(...request.args);
                entered();
                return { kind: "result", value: copyWindowInteropValue(await result) };
            }
            default:
                throw new Error("Unexpected request from the .NET Window interop channel.");
        }
    }
}

async function dispatch(request: MainInteropRequest, callScopedAddress: number, generation: number, deadline: number, markEntered: () => void): Promise<MainInteropReply> {
    const binding = findExport(await getAssemblyExports(request.assembly), request.path);
    const kind = request.waitMode === MainInteropWaitMode.Async ? "async-scalar" : "sync-scalar";
    if (binding?.kind !== kind) throw new Error("Unsupported .NET JSExport signature for this call.");
    if (mainInteropNow() >= deadline) throw new Error("The .NET JSExport request timed out.");
    const result = binding.invoke(request.argument, { address: callScopedAddress, generation, waitMode: request.waitMode });
    markEntered();
    const value: unknown = await result;
    if (!isInt32(value)) throw new Error("Expected an int result from the .NET JSExport.");
    return { kind: "result", value };
}

function findExport(exports: unknown, path: string[]) {
    let entry = exports;
    for (const part of path) {
        if (typeof entry !== "object" || entry === null || !Object.hasOwn(entry, part)) {
            throw new Error("The .NET JSExport was not found.");
        }
        entry = (entry as Record<string, unknown>)[part];
    }
    return typeof entry === "function" ? mainInteropExports.get(entry) : undefined;
}

function collectExports(exports: object, prefix: string[], bindings: MainInteropBinding[]): void {
    for (const [name, entry] of Object.entries(exports)) {
        const path = [...prefix, name];
        const binding = typeof entry === "function" ? mainInteropExports.get(entry) : undefined;
        if (binding) {
            bindings.push({ path, kind: binding.kind });
        } else if (typeof entry === "object" && entry !== null) {
            collectExports(entry, path, bindings);
        }
    }
}
