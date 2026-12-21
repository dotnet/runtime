// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

export type MainInteropRequest =
    | { kind: "bind"; assembly: string }
    | { kind: "invoke"; assembly: string; path: string[]; argument: number };
export type MainInteropReply =
    | { kind: "bound"; paths: string[][] }
    | { kind: "result"; value: number }
    | { kind: "error"; message: string };

export const mainInteropMailboxSize = 4096;
const version = 1;
const headerWords = 3;
const stateIndex = 1;
const lengthIndex = 2;
const headerBytes = headerWords * Int32Array.BYTES_PER_ELEMENT;
const payloadBytes = mainInteropMailboxSize - headerBytes;

export const enum MailboxState {
    Idle,
    Request,
    Reply,
    Closed,
}

export function isInt32(value: unknown): value is number {
    return typeof value === "number" && (value | 0) === value;
}

export function initializeMainInteropMailbox(memory: WebAssembly.Memory, offset: number): void {
    const header = new Int32Array(memory.buffer, offset, headerWords);
    header.fill(0);
    Atomics.store(header, 0, version);
}

export function openMainInteropMailbox(memory: WebAssembly.Memory, offset: number) {
    const header = new Int32Array(memory.buffer, offset, headerWords);
    if (!(header.buffer instanceof SharedArrayBuffer) || Atomics.load(header, 0) !== version) {
        throw new Error("Unsupported .NET JSExport mailbox.");
    }

    const encoder = new TextEncoder();
    const decoder = new TextDecoder("utf-8", { fatal: true });

    return { state, publish, read, wait, close, transition };

    function state(): MailboxState {
        return Atomics.load(header, stateIndex);
    }

    function publish(expected: MailboxState, next: MailboxState, message: MainInteropRequest | MainInteropReply): boolean {
        if (state() !== expected) return false;
        const bytes = encoder.encode(JSON.stringify(message));
        if (bytes.length > payloadBytes) throw new RangeError("The .NET JSExport mailbox message is too large.");
        new Uint8Array(memory.buffer, offset + headerBytes, bytes.length).set(bytes);
        Atomics.store(header, lengthIndex, bytes.length);
        return transition(expected, next);
    }

    function read<T extends MainInteropRequest | MainInteropReply>(): T {
        const length = Atomics.load(header, lengthIndex);
        if (length <= 0 || length > payloadBytes) throw new Error("Invalid .NET JSExport mailbox message length.");
        const bytes = new Uint8Array(memory.buffer, offset + headerBytes, length).slice();
        return JSON.parse(decoder.decode(bytes));
    }

    function wait(expected: MailboxState, timeout?: number) {
        return Atomics.waitAsync(header, stateIndex, expected, timeout).value;
    }

    function close(): void {
        Atomics.store(header, stateIndex, MailboxState.Closed);
        Atomics.notify(header, stateIndex);
    }

    function transition(expected: MailboxState, next: MailboxState): boolean {
        if (Atomics.compareExchange(header, stateIndex, expected, next) !== expected) return false;
        Atomics.notify(header, stateIndex);
        return true;
    }
}
