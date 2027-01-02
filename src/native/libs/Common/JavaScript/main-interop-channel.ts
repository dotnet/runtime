// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { PromiseCompletionSource } from "./loader/types";
import { createPromiseCompletionSource } from "./loader/promise-completion-source";
import { mainInteropNow } from "./main-interop-mailbox";

const requestTimeoutMs = 60_000;
export type WindowInteropValue = string | number | boolean | null | undefined | Uint8Array;
export interface MainInteropBinding { path: string[]; kind: "async" | "async-scalar" | "sync-scalar" }
export type WindowInteropRequest =
    | { kind: "register"; module: string }
    | { kind: "bind"; assembly: string }
    | { kind: "export"; assembly: string; path: string[]; args: WindowInteropValue[] }
    | { kind: "import"; module: string; name: string; args: WindowInteropValue[] };
export type WindowInteropReply =
    | { kind: "bound"; bindings: MainInteropBinding[] }
    | { kind: "result"; value: WindowInteropValue };

type ChannelMessage =
    | { type: "request"; id: number; deadline: number; request: WindowInteropRequest }
    | { type: "entered"; id: number }
    | { type: "reply"; id: number; reply: WindowInteropReply }
    | { type: "error"; id: number; message: string };

interface PendingRequest {
    completion: PromiseCompletionSource<WindowInteropReply>;
    timeout: ReturnType<typeof setTimeout>;
    entered?: () => void;
}

export interface MainInteropPortMessage { dotnetMainInteropPort: MessagePort }

export function copyWindowInteropValue(value: unknown): WindowInteropValue {
    if (value === null || value === undefined || typeof value === "string" || typeof value === "number" || typeof value === "boolean") {
        return value;
    }
    if (value instanceof Uint8Array && value.buffer instanceof ArrayBuffer) {
        return new Uint8Array(value);
    }
    throw new TypeError("Window interop requires a scalar value or an owned byte array.");
}

export function openMainInteropChannel(port: MessagePort,
    dispatch: (request: WindowInteropRequest, entered: () => void) => WindowInteropReply | Promise<WindowInteropReply>) {
    const pending = new Map<number, PendingRequest>();
    let id = 0;
    let failure: Error | undefined;

    port.onmessageerror = () => close(new Error("Could not receive a .NET Window interop message."));
    port.addEventListener("close", () => close(new Error("The .NET Window interop channel closed.")));
    port.onmessage = ({ data }: MessageEvent<ChannelMessage>) => {
        if (failure) return;
        if (data.type === "request") {
            void respond(data.id, data.deadline, data.request);
            return;
        }
        const request = pending.get(data.id);
        if (!request) return; // A timed-out request may still complete on the other side.
        if (data.type === "entered") {
            request.entered?.();
        } else if (data.type === "reply") {
            request.completion.resolve(data.reply);
        } else {
            request.completion.reject(new Error(data.message));
        }
    };

    return { send, close, throwIfClosed };

    async function send(request: WindowInteropRequest, entered?: () => void): Promise<WindowInteropReply> {
        throwIfClosed();
        const requestId = ++id;
        const completion = createPromiseCompletionSource<WindowInteropReply>();
        const deadline = mainInteropNow() + requestTimeoutMs;
        const timeout = setTimeout(() => close(requestTimeout()), requestTimeoutMs);
        pending.set(requestId, { completion, entered, timeout });
        try {
            port.postMessage({ type: "request", id: requestId, deadline, request } satisfies ChannelMessage);
            return await completion.promise;
        } finally {
            clearTimeout(timeout);
            pending.delete(requestId);
        }
    }

    async function respond(id: number, deadline: number, request: WindowInteropRequest): Promise<void> {
        try {
            if (mainInteropNow() >= deadline) throw requestTimeout();
            // Start the next request without waiting for this one's result.
            const reply = await dispatch(request, () => {
                if (!failure) port.postMessage({ type: "entered", id } satisfies ChannelMessage);
            });
            if (!failure) port.postMessage({ type: "reply", id, reply } satisfies ChannelMessage);
        } catch (error) {
            if (!failure) port.postMessage({
                type: "error", id, message: error instanceof Error ? error.message : String(error),
            } satisfies ChannelMessage);
        }
    }

    function throwIfClosed(): void {
        if (failure) throw failure;
    }

    function close(reason: Error): void {
        if (failure) return;
        failure = reason;
        for (const { completion, timeout } of pending.values()) {
            clearTimeout(timeout);
            completion.reject(reason);
        }
        pending.clear();
        port.close();
    }
}

function requestTimeout(): Error {
    return new Error("The .NET Window interop request timed out.");
}
