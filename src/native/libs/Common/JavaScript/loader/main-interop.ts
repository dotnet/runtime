// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { CallScopedImport, MainInteropReply, MainInteropRequest, SyncCallScopedImport } from "../main-interop-mailbox";
import type { WindowInteropReply, WindowInteropRequest } from "../main-interop-channel";
import { copyWindowInteropValue, openMainInteropChannel } from "../main-interop-channel";
import { CallScopedLease, callScopedLeaseToken, CallScopedState, CallScopedWord, isInt32, MailboxState, MainInteropWaitMode, mainInteropNow, openMainInteropMailbox } from "../main-interop-mailbox";
import { createPromiseCompletionSource, observeRejection } from "./promise-completion-source";

interface ExportNamespace {
    [name: string]: ExportNamespace | ((...args: unknown[]) => unknown);
}

const requestTimeoutMs = 60_000;
const syncRequestTimeoutMs = 250;
const pauseSpin = (Atomics as typeof Atomics & { pause?: () => void }).pause;

export function attachMainInterop(
    memory: WebAssembly.Memory, offset: number, port: MessagePort,
    getImport: () => CallScopedImport | undefined, getSyncImport: () => SyncCallScopedImport | undefined,
    deferManagedCalls: boolean, waitMode: MainInteropWaitMode,
) {
    const mailbox = openMainInteropMailbox(memory, offset);
    type Slot = (typeof mailbox.slots)[number];
    let failure: Error | undefined;
    let spinning = false;
    let pendingEntry = Promise.resolve();
    const queuedCalls = new Set<(reason: Error) => void>();
    const windowImports = new Map<string, object>();
    const channel = openMainInteropChannel(port, invokeWindowImport);
    let registrations: Promise<void> | undefined;

    return { getAssemblyExports, registerWindowModule, whenWindowModulesRegistered, whenPendingManagedCallsStarted, close };

    function registerWindowModule(module: string, imports: object): void {
        throwIfClosed();
        if (!windowImports.has(module)) {
            const registration = channel.send({ kind: "register", module });
            registrations = observeRejection(Promise.all([registrations, registration]).then(() => { }));
        }
        windowImports.set(module, imports);
    }

    function whenWindowModulesRegistered(): Promise<void> | undefined {
        return registrations;
    }

    async function invokeWindowImport(request: WindowInteropRequest): Promise<WindowInteropReply> {
        if (request.kind !== "import") throw new Error("Unexpected .NET Window interop request.");
        let scope: unknown = windowImports.get(request.module);
        const path = request.name.split(".");
        const name = path.pop()!;
        for (const part of path) scope = getMember(scope, part);
        const fn = getMember(scope, name);
        if (typeof fn !== "function") throw new Error(`Window import '${request.module}:${request.name}' was not registered.`);
        return { kind: "result", value: copyWindowInteropValue(await Reflect.apply(fn, scope, request.args)) };

        function getMember(scope: unknown, name: string): unknown {
            return typeof scope === "object" && scope !== null && Object.hasOwn(scope, name)
                ? (scope as Record<string, unknown>)[name] : undefined;
        }
    }

    async function getAssemblyExports(assembly: string): Promise<ExportNamespace> {
        const reply = await send(entered => channel.send({ kind: "bind", assembly }, entered));
        if (reply.kind !== "bound") throw new Error("Unexpected .NET JSExport binding reply.");
        const exports: ExportNamespace = Object.create(null);
        for (const { path, kind } of reply.bindings) {
            let scope = exports;
            for (const part of path.slice(0, -1)) {
                const next = scope[part] ??= Object.create(null);
                if (typeof next === "function") throw new Error("Conflicting .NET JSExport paths.");
                scope = next;
            }
            const name = path[path.length - 1];
            scope[name] = kind === "async" ? async (...args) => {
                // Snapshot bytes at submission, before the optional deferral to a later Window task.
                const values = args.map(copyWindowInteropValue);
                const reply = await send(entered => channel.send({ kind: "export", assembly, path, args: values }, entered));
                if (reply.kind !== "result") throw new Error("Unexpected .NET Window interop reply.");
                return reply.value;
            } : kind === "sync-scalar" ? argument => {
                if (!isInt32(argument)) throw new TypeError("Expected an int argument for the .NET JSExport.");
                if (waitMode === MainInteropWaitMode.Async) {
                    throw new Error("Synchronous calls to .NET from Window require an explicit blocking-wait mode.");
                }
                return sendSync({ kind: "invoke", assembly, path, argument, waitMode });
            } : async argument => {
                if (!isInt32(argument)) throw new TypeError("Expected an int argument for the .NET JSExport.");
                const registered = registrations;
                const reply = await send(async entered => {
                    if (registered) await registered;
                    return sendRequest({ kind: "invoke", assembly, path, argument, waitMode: MainInteropWaitMode.Async }, entered);
                });
                if (reply.kind !== "result") throw new Error("Unexpected .NET JSExport call reply.");
                return reply.value;
            };
        }
        return exports;
    }

    async function send<T>(dispatch: (entered?: () => void) => Promise<T>): Promise<T> {
        if (spinning) throw new Error("Only the active call-scoped callback may re-enter .NET while Window is waiting.");
        throwIfClosed();
        if (!deferManagedCalls) return dispatch();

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
            throwIfClosed();
            return await dispatch(() => entered.resolve());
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
        channel.throwIfClosed();
        if (mailbox.slots[0].state() === MailboxState.Closed) {
            throw new Error("The .NET JSExport mailbox closed.");
        }
    }

    function beginRequest(request: MainInteropRequest, deadline: number): Slot {
        throwIfClosed();
        const slot = mailbox.slots.find(slot => slot.state() === MailboxState.Idle);
        if (!slot) throw new Error("The .NET JSExport mailbox is full.");
        if (!slot.sendRequest(request, deadline)) throw new Error("The .NET JSExport mailbox closed.");
        return slot;
    }

    function sendSync(request: MainInteropRequest): number {
        if (spinning) throw new Error("Only the active call-scoped callback may re-enter .NET while Window is waiting.");
        const deadline = mainInteropNow() + syncRequestTimeoutMs;
        const slot = beginRequest(request, deadline);
        const invoke = getSyncImport();
        let nestedError: unknown;
        spinning = true;
        try {
            while (true) {
                const state = slot.state();
                if (state === MailboxState.ReplyReady) {
                    const reply = receiveReply(slot);
                    if (reply.kind === "error") throw nestedError ?? new Error(reply.message);
                    if (reply.kind !== "result") throw new Error("Unexpected .NET JSExport call reply.");
                    return reply.value;
                }
                checkPending(state, deadline, slot);
                if (Atomics.load(slot.callScoped, CallScopedWord.State) === CallScopedState.ImportReady) {
                    const scope = openImport(slot, deadline);
                    try {
                        if (!invoke) throw new Error("No synchronous call-scoped Window import is registered.");
                        serviceSyncImport(scope, invoke);
                    } catch (error) {
                        // If managed code retired the lease, its reply carries the callback exception.
                        if (scope.isActive()) {
                            nestedError = error;
                            scope.fail();
                        }
                    }
                }
                pauseSpin?.();
            }
        } finally {
            spinning = false;
        }
    }

    async function sendRequest(request: MainInteropRequest, entered?: () => void): Promise<MainInteropReply> {
        const deadline = mainInteropNow() + requestTimeoutMs;
        const slot = beginRequest(request, deadline);

        const callScopedImport = getImport();
        let nestedError: Error | undefined;
        let servicing = false;
        while (true) {
            const state = slot.state();
            if (state === MailboxState.Entered || state === MailboxState.ReplyReady) {
                entered?.();
                entered = undefined;
            }
            if (state === MailboxState.ReplyReady) break;
            const remaining = checkPending(state, deadline, slot);
            if (callScopedImport && !servicing && Atomics.load(slot.callScoped, CallScopedWord.State) === CallScopedState.ImportReady) {
                servicing = true;
                void serviceImport(slot, callScopedImport, deadline).catch(error => {
                    nestedError = error instanceof Error ? error : new Error(String(error));
                });
            }
            // The managed proof uses Interlocked, which does not notify JS waiters.
            await slot.wait(state, callScopedImport ? Math.min(remaining, 10) : remaining);
        }
        const reply = receiveReply(slot);
        if (reply.kind === "error") throw nestedError ?? new Error(reply.message);
        return reply;
    }

    function checkPending(state: MailboxState, deadline: number, slot: Slot): number {
        if (state !== MailboxState.RequestReady && state !== MailboxState.Processing && state !== MailboxState.Entered) {
            throw failure ?? new Error("The .NET JSExport mailbox closed.");
        }
        const remaining = deadline - mainInteropNow();
        if (remaining <= 0) {
            const error = new Error("The .NET JSExport request timed out.");
            close(error, slot);
            throw error;
        }
        return remaining;
    }

    function receiveReply(slot: Slot): MainInteropReply {
        try {
            return slot.receiveReply();
        } catch (error) {
            close(error instanceof Error ? error : new Error(String(error)));
            throw error;
        }
    }

    function serviceSyncImport(scope: ReturnType<typeof openImport>, invoke: SyncCallScopedImport): void {
        const { words, value, isActive, publish, deadline } = scope;
        let callbackStarted = false;
        let acceptingCallback = true;
        try {
            const result = invoke(value(), argument => {
                if (!acceptingCallback || callbackStarted) throw new Error("Only one callback is supported per .NET call chain.");
                callbackStarted = true;
                publish(CallScopedState.ImportReady, CallScopedState.CallbackReady, argument);
                while (isActive()) {
                    const state = Atomics.load(words, CallScopedWord.State);
                    if (state === CallScopedState.CallbackDone) return Atomics.load(words, CallScopedWord.Value);
                    if (state !== CallScopedState.CallbackReady || mainInteropNow() >= deadline) break;
                    pauseSpin?.();
                }
                throw new Error("The .NET callback did not complete.");
            });
            if (!callbackStarted) throw new Error("The .NET call chain did not receive a callback.");
            publish(CallScopedState.CallbackDone, CallScopedState.Completed, result);
        } finally {
            acceptingCallback = false;
        }
    }

    async function serviceImport(slot: Slot, invoke: CallScopedImport, deadline: number): Promise<void> {
        const { words, value, isActive, publish, fail } = openImport(slot, deadline);
        let callback: Promise<number> | undefined;

        try {
            const result = await invoke(value(), argument => {
                if (callback) throw new Error("Only one callback is supported per .NET call chain.");
                callback = callManaged(argument);
                // The import can fail independently of its callback. The callback is awaited below on success.
                void callback.catch(() => { });
                return callback;
            });
            if (!callback) throw new Error("The .NET call chain did not receive a callback.");
            await callback;
            publish(CallScopedState.CallbackDone, CallScopedState.Completed, result);
        } catch (error) {
            fail();
            throw error;
        }

        async function callManaged(argument: number): Promise<number> {
            publish(CallScopedState.ImportReady, CallScopedState.CallbackReady, argument);
            while (isActive()) {
                const state = Atomics.load(words, CallScopedWord.State);
                if (state === CallScopedState.CallbackDone) return Atomics.load(words, CallScopedWord.Value);
                const remaining = deadline - mainInteropNow();
                if (state !== CallScopedState.CallbackReady || remaining <= 0) break;
                await Atomics.waitAsync(words, CallScopedWord.State, state, Math.min(remaining, 10)).value;
            }
            throw new Error("The .NET callback did not complete.");
        }
    }

    function openImport(slot: Slot, deadline: number) {
        const { callScoped } = slot;
        const activeLease = callScopedLeaseToken(slot.generation(), CallScopedLease.Active);
        const endpoint = Atomics.load(callScoped, CallScopedWord.Endpoint);

        return { words: callScoped, deadline, isActive, publish, fail, value };

        function value(): number {
            if (endpoint <= 0) throw new Error("Invalid .NET callback endpoint.");
            if (!isActive()) throw new Error("The .NET callback endpoint is no longer active.");
            return Atomics.load(callScoped, CallScopedWord.Value);
        }

        function fail(): void {
            const state = Atomics.load(callScoped, CallScopedWord.State);
            if (state !== CallScopedState.Closed && isActive()) {
                Atomics.compareExchange(callScoped, CallScopedWord.State, state, CallScopedState.Failed);
            }
        }

        function isActive(): boolean {
            const state = slot.state();
            return (state === MailboxState.Processing || state === MailboxState.Entered)
                && mainInteropNow() < deadline
                && Atomics.load(slot.lease, 0) === activeLease
                && Atomics.load(callScoped, CallScopedWord.Endpoint) === endpoint;
        }

        function publish(from: CallScopedState, to: CallScopedState, value: number): void {
            if (!isInt32(value)) throw new TypeError("Expected an int for the .NET call chain.");
            if (!isActive() || Atomics.load(callScoped, CallScopedWord.State) !== from) {
                throw new Error("The .NET callback endpoint is no longer active.");
            }
            Atomics.store(callScoped, CallScopedWord.Value, value);
            if (Atomics.compareExchange(callScoped, CallScopedWord.State, from, to) !== from) {
                throw new Error("The .NET callback endpoint is no longer active.");
            }
        }
    }

    function close(reason: Error, expired?: (typeof mailbox.slots)[number]): void {
        failure ??= reason;
        channel.close(failure);
        mailbox.close(expired);
        for (const abort of queuedCalls) abort(failure);
        queuedCalls.clear();
    }
}
