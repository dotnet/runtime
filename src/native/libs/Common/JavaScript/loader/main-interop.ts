// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { MainInteropReply, MainInteropRequest } from "../main-interop-mailbox";
import { isInt32, MailboxState, openMainInteropMailbox } from "../main-interop-mailbox";

interface ExportNamespace {
    [name: string]: ExportNamespace | ((argument: number) => Promise<number>);
}

export function attachMainInterop(memory: WebAssembly.Memory, offset: number) {
    const mailbox = openMainInteropMailbox(memory, offset);
    let active = false;
    let failure: Error | undefined;

    return { getAssemblyExports, close };

    async function getAssemblyExports(assembly: string): Promise<ExportNamespace> {
        const reply = await send({ kind: "bind", assembly });
        if (reply.kind !== "bound") throw new Error("Unexpected .NET JSExport binding reply.");
        const exports: ExportNamespace = Object.create(null);
        for (const path of reply.paths) {
            let scope = exports;
            for (const part of path.slice(0, -1)) {
                const next = scope[part] ??= Object.create(null);
                if (typeof next === "function") throw new Error("Conflicting .NET JSExport paths.");
                scope = next;
            }
            scope[path[path.length - 1]] = async argument => {
                if (!isInt32(argument)) throw new TypeError("Expected an int argument for the .NET JSExport.");
                const reply = await send({ kind: "invoke", assembly, path, argument });
                if (reply.kind !== "result") throw new Error("Unexpected .NET JSExport call reply.");
                return reply.value;
            };
        }
        return exports;
    }

    async function send(request: MainInteropRequest): Promise<MainInteropReply> {
        if (failure) throw failure;
        if (active) throw new Error("A .NET JSExport request is already pending.");
        active = true;
        try {
            if (!mailbox.publish(MailboxState.Idle, MailboxState.Request, request)) {
                throw new Error("The .NET JSExport mailbox is not available.");
            }
            while (mailbox.state() === MailboxState.Request) {
                if (await mailbox.wait(MailboxState.Request, 60_000) === "timed-out") {
                    close(new Error("The .NET JSExport request timed out."));
                }
            }
            if (mailbox.state() !== MailboxState.Reply) {
                throw failure ?? new Error("The .NET JSExport mailbox closed.");
            }
            const reply = mailbox.read<MainInteropReply>();
            mailbox.transition(MailboxState.Reply, MailboxState.Idle);
            if (reply.kind === "error") throw new Error(reply.message);
            return reply;
        } finally {
            active = false;
        }
    }

    function close(reason: Error): void {
        failure ??= reason;
        mailbox.close();
    }
}
