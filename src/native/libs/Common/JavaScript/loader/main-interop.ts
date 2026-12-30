// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { CausalImport, MainInteropReply, MainInteropRequest } from "../main-interop-mailbox";
import { CausalLease, causalLeaseToken, CausalState, CausalWord, isInt32, MailboxState, mainInteropNow, openMainInteropMailbox } from "../main-interop-mailbox";
import { createPromiseCompletionSource } from "./promise-completion-source";

interface ExportNamespace {
    [name: string]: ExportNamespace | ((argument: number) => Promise<number>);
}

const requestTimeoutMs = 60_000;

export function attachMainInterop(memory: WebAssembly.Memory, offset: number, getImport: () => CausalImport | undefined, deferManagedCalls: boolean) {
    const mailbox = openMainInteropMailbox(memory, offset);
    let failure: Error | undefined;
    let pendingEntry = Promise.resolve();
    const queuedCalls = new Set<(reason: Error) => void>();

    return { getAssemblyExports, whenPendingManagedCallsStarted, close };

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
        if (!deferManagedCalls) return sendRequest(request);
        throwIfClosed();

        const previous = pendingEntry;
        const entered = createPromiseCompletionSource<void>();
        pendingEntry = entered.promise;
        try {
            // A promise continuation alone can run before trusted event dispatch finishes.
            await new Promise<void>((resolve, reject) => {
                const timer = setTimeout(() => {
                    void previous.then(() => {
                        queuedCalls.delete(abort);
                        resolve();
                    });
                }, 0);
                function abort(reason: Error) {
                    clearTimeout(timer);
                    reject(reason);
                }
                queuedCalls.add(abort);
            });
            return await sendRequest(request, () => entered.resolve());
        } finally {
            entered.resolve();
        }
    }

    async function whenPendingManagedCallsStarted(): Promise<void> {
        await pendingEntry;
        throwIfClosed();
    }

    function throwIfClosed(): void {
        if (failure) throw failure;
        if (mailbox.slots[0].state() === MailboxState.Closed) {
            throw new Error("The .NET JSExport mailbox closed.");
        }
    }

    async function sendRequest(request: MainInteropRequest, entered?: () => void): Promise<MainInteropReply> {
        throwIfClosed();
        const slot = mailbox.slots.find(slot => slot.state() === MailboxState.Idle);
        if (!slot) throw new Error("The .NET JSExport mailbox is full.");
        const deadline = mainInteropNow() + requestTimeoutMs;
        if (!slot.sendRequest(request, deadline)) throw new Error("The .NET JSExport mailbox closed.");

        const causalImport = request.kind === "invoke" ? getImport() : undefined;
        let nestedError: Error | undefined;
        let servicing = false;
        while (true) {
            const state = slot.state();
            if (state === MailboxState.Entered || state === MailboxState.ReplyReady) {
                entered?.();
                entered = undefined;
            }
            if (state === MailboxState.ReplyReady) break;
            if (state !== MailboxState.RequestReady && state !== MailboxState.Processing && state !== MailboxState.Entered) {
                throw failure ?? new Error("The .NET JSExport mailbox closed.");
            }
            const remaining = deadline - mainInteropNow();
            if (remaining <= 0) {
                close(new Error("The .NET JSExport request timed out."), slot);
                continue;
            }
            if (causalImport && !servicing && Atomics.load(slot.causal, CausalWord.State) === CausalState.ImportReady) {
                servicing = true;
                void serviceImport(slot, causalImport, deadline).catch(error => {
                    nestedError = error instanceof Error ? error : new Error(String(error));
                });
            }
            // The managed proof uses Interlocked, which does not notify JS waiters.
            await slot.wait(state, causalImport ? Math.min(remaining, 10) : remaining);
        }
        let reply: MainInteropReply;
        try {
            reply = slot.receiveReply();
        } catch (error) {
            close(error instanceof Error ? error : new Error(String(error)));
            throw error;
        }
        if (reply.kind === "error") throw nestedError ?? new Error(reply.message);
        return reply;
    }

    async function serviceImport(slot: (typeof mailbox.slots)[number], invoke: CausalImport, deadline: number): Promise<void> {
        const { causal } = slot;
        const activeLease = causalLeaseToken(slot.generation(), CausalLease.Active);
        const endpoint = Atomics.load(causal, CausalWord.Endpoint);
        let callback: Promise<number> | undefined;

        try {
            if (endpoint <= 0) throw new Error("Invalid .NET callback endpoint.");
            if (!isActive()) throw new Error("The .NET callback endpoint is no longer active.");
            const result = await invoke(Atomics.load(causal, CausalWord.Value), argument => {
                if (callback) throw new Error("Only one callback is supported per .NET call chain.");
                callback = callManaged(argument);
                // The import can fail independently of its callback. The callback is awaited below on success.
                void callback.catch(() => { });
                return callback;
            });
            if (!callback) throw new Error("The .NET call chain did not receive a callback.");
            await callback;
            publish(CausalState.CallbackDone, CausalState.Completed, result);
        } catch (error) {
            const state = Atomics.load(causal, CausalWord.State);
            if (state !== CausalState.Closed && isActive()) {
                Atomics.compareExchange(causal, CausalWord.State, state, CausalState.Failed);
            }
            throw error;
        }

        async function callManaged(argument: number): Promise<number> {
            publish(CausalState.ImportReady, CausalState.CallbackReady, argument);
            while (isActive()) {
                const state = Atomics.load(causal, CausalWord.State);
                if (state === CausalState.CallbackDone) return Atomics.load(causal, CausalWord.Value);
                const remaining = deadline - mainInteropNow();
                if (state !== CausalState.CallbackReady || remaining <= 0) break;
                await Atomics.waitAsync(causal, CausalWord.State, state, Math.min(remaining, 10)).value;
            }
            throw new Error("The .NET callback did not complete.");
        }

        function isActive(): boolean {
            const state = slot.state();
            return (state === MailboxState.Processing || state === MailboxState.Entered)
                && mainInteropNow() < deadline
                && Atomics.load(slot.lease, 0) === activeLease
                && Atomics.load(causal, CausalWord.Endpoint) === endpoint;
        }

        function publish(from: CausalState, to: CausalState, value: number): void {
            if (!isInt32(value)) throw new TypeError("Expected an int for the .NET call chain.");
            if (!isActive() || Atomics.load(causal, CausalWord.State) !== from) {
                throw new Error("The .NET callback endpoint is no longer active.");
            }
            Atomics.store(causal, CausalWord.Value, value);
            if (Atomics.compareExchange(causal, CausalWord.State, from, to) !== from) {
                throw new Error("The .NET callback endpoint is no longer active.");
            }
        }
    }

    function close(reason: Error, expired?: (typeof mailbox.slots)[number]): void {
        failure ??= reason;
        mailbox.close(expired);
        for (const abort of queuedCalls) abort(failure);
        queuedCalls.clear();
    }
}
