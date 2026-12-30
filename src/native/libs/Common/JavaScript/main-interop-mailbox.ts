// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

export type MainInteropRequest =
    | { kind: "bind"; assembly: string }
    | { kind: "invoke"; assembly: string; path: string[]; argument: number; waitMode: MainInteropWaitMode };
export interface MainInteropBinding { path: string[]; synchronous: boolean }
export type MainInteropReply =
    | { kind: "bound"; bindings: MainInteropBinding[] }
    | { kind: "result"; value: number }
    | { kind: "error"; message: string };

const slotCount = 4;
const slotSize = 4096;
export const mainInteropMailboxSize = slotCount * slotSize;
const version = 8;
const headerWords = 3;
const stateIndex = 1;
const lengthIndex = 2;
const wordBytes = Int32Array.BYTES_PER_ELEMENT;
const headerBytes = headerWords * wordBytes;
const callScopedWords = 3;
const longBytes = BigInt64Array.BYTES_PER_ELEMENT;
const callScopedBytes = 2 * longBytes + (callScopedWords + 1) * wordBytes; // Includes padding to align the lease.
const payloadBytes = slotSize - headerBytes - callScopedBytes;

export const callScopedImportModule = "dotnet:main-interop";
export type CallScopedImport = (argument: number, callback: (argument: number) => Promise<number>) => number | Promise<number>;
export type SyncCallScopedImport = (argument: number, callback: (argument: number) => number) => number;

// Keep in sync with JSHostImplementation.JSThreadBlockingMode. Zero denotes the async path.
export const enum MainInteropWaitMode {
    Async = 0,
    Throw = 1,
    Warn = 2,
    Dangerous = 100,
}

export const enum CallScopedWord {
    State,
    Endpoint,
    Value,
}

export const enum CallScopedLease {
    Available,
    Active,
    Retiring,
    Retired,
}

export function callScopedLeaseToken(generation: number, lease: CallScopedLease): bigint {
    return (BigInt(generation) << 32n) | BigInt(lease);
}

export const enum CallScopedState {
    Idle,
    ImportReady,
    CallbackReady,
    CallbackDone,
    Completed,
    Failed,
    Closed,
    TimedOut,
}

export const enum MailboxState {
    Idle,
    WritingRequest,
    RequestReady,
    Processing,
    Entered,
    ReplyReady,
    Closed,
}

const enum FrameKind {
    Bind = 1,
    Invoke,
    Bound,
    Result,
    Error,
}

export function isInt32(value: unknown): value is number {
    return typeof value === "number" && (value | 0) === value;
}

export function mainInteropNow(): number {
    // Threaded Emscripten uses this same time base for the monotonic clock behind TickCount64.
    return Math.floor(performance.timeOrigin + performance.now());
}

export function initializeMainInteropMailbox(memory: WebAssembly.Memory, offset: number): void {
    for (const header of mailboxHeaders(memory, offset)) {
        header.fill(0);
        new Uint8Array(header.buffer, header.byteOffset + slotSize - callScopedBytes, callScopedBytes).fill(0);
        Atomics.store(header, 0, version);
    }
}

function mailboxHeaders(memory: WebAssembly.Memory, offset: number): Int32Array[] {
    const buffer = memory.buffer;
    if (!Number.isInteger(offset) || offset < 0 || offset > 0xffffffff || offset % longBytes !== 0
        || offset > buffer.byteLength - mainInteropMailboxSize || !(buffer instanceof SharedArrayBuffer)) {
        throw new RangeError("Invalid .NET JSExport mailbox address.");
    }
    return Array.from({ length: slotCount }, (_, index) =>
        new Int32Array(buffer, offset + index * slotSize, headerWords));
}

export function openMainInteropMailbox(memory: WebAssembly.Memory, offset: number) {
    const slots = mailboxHeaders(memory, offset).map(header => openSlot(memory, header));
    return { slots, close };

    function close(expired?: (typeof slots)[number]): void {
        for (const slot of slots) slot.close(slot === expired);
    }
}

function openSlot(memory: WebAssembly.Memory, header: Int32Array) {
    if (Atomics.load(header, 0) !== version) {
        throw new Error("Unsupported .NET JSExport mailbox.");
    }

    const offset = header.byteOffset;
    const callScopedAddress = offset + headerBytes + payloadBytes;
    const lease = new BigInt64Array(header.buffer, callScopedAddress, 1);
    const deadlineWord = new BigInt64Array(header.buffer, callScopedAddress + longBytes, 1);
    const callScoped = new Int32Array(header.buffer, callScopedAddress + 2 * longBytes, callScopedWords);
    const encoder = new TextEncoder();
    const decoder = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });
    const stringBuffer = new Uint8Array(payloadBytes);

    return { state, sendRequest, claimRequest, readRequest, markEntered, sendReply, receiveReply, wait, close, callScopedAddress, callScoped, lease, deadline, generation, retireCallScopedLease };

    function state(): MailboxState {
        return Atomics.load(header, stateIndex);
    }

    function sendRequest(request: MainInteropRequest, requestDeadline: number): boolean {
        if (!transition(MailboxState.Idle, MailboxState.WritingRequest)) return false;
        try {
            writeFrame(request);
            const previous = generation();
            if (previous === 0x7fffffff) throw new Error("The .NET JSExport mailbox exhausted its generations.");
            Atomics.store(lease, 0, callScopedLeaseToken(previous + 1, CallScopedLease.Available));
            Atomics.store(deadlineWord, 0, BigInt(requestDeadline));
            const callScopedState = Atomics.load(callScoped, CallScopedWord.State);
            if (callScopedState === CallScopedState.Closed || callScopedState === CallScopedState.TimedOut
                || Atomics.compareExchange(callScoped, CallScopedWord.State, callScopedState, CallScopedState.Idle) !== callScopedState) return false;
        } catch (error) {
            transition(MailboxState.WritingRequest, MailboxState.Idle);
            throw error;
        }
        return transition(MailboxState.WritingRequest, MailboxState.RequestReady);
    }

    function claimRequest(): boolean {
        return transition(MailboxState.RequestReady, MailboxState.Processing);
    }

    function generation(): number {
        return Number(Atomics.load(lease, 0) >> 32n);
    }

    function deadline(): number {
        return Number(Atomics.load(deadlineWord, 0));
    }

    async function retireCallScopedLease(generation: number): Promise<void> {
        const available = callScopedLeaseToken(generation, CallScopedLease.Available);
        const active = callScopedLeaseToken(generation, CallScopedLease.Active);
        const retiring = callScopedLeaseToken(generation, CallScopedLease.Retiring);
        const retired = callScopedLeaseToken(generation, CallScopedLease.Retired);
        while (state() === MailboxState.Entered) {
            const current = Atomics.load(lease, 0);
            if (current === retired) return;
            if (current === available) {
                if (Atomics.compareExchange(lease, 0, available, retired) === available) return;
            } else if (current === active) {
                Atomics.compareExchange(lease, 0, active, retiring);
            } else if (current === retiring) {
                // Managed Interlocked does not notify JS waiters.
                await Atomics.waitAsync(lease, 0, retiring, 10).value;
            } else {
                throw new Error("Invalid .NET JSExport callback lease.");
            }
        }
    }

    function readRequest(): MainInteropRequest {
        const request = readFrame();
        if (request.kind !== "bind" && request.kind !== "invoke") throw invalidFrame();
        return request;
    }

    function markEntered(): void {
        transition(MailboxState.Processing, MailboxState.Entered);
    }

    function sendReply(reply: MainInteropReply): void {
        if (state() !== MailboxState.Entered) return;
        writeFrame(reply);
        if (mainInteropNow() < deadline()) transition(MailboxState.Entered, MailboxState.ReplyReady);
    }

    function receiveReply(): MainInteropReply {
        const reply = readFrame();
        if (reply.kind === "bind" || reply.kind === "invoke") throw invalidFrame();
        if (!transition(MailboxState.ReplyReady, MailboxState.Idle)) {
            throw new Error("The .NET JSExport mailbox closed.");
        }
        return reply;
    }

    // The page owns the frame until publication. Main owns it after claiming the request,
    // and hands it back by publishing the reply. Closed is terminal, even for an active writer.
    function writeFrame(message: MainInteropRequest | MainInteropReply): void {
        const bytes = new Uint8Array(memory.buffer, offset + headerBytes, payloadBytes);
        const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
        let cursor = 0;
        switch (message.kind) {
            case "bind":
                writeWord(FrameKind.Bind);
                writeString(message.assembly);
                break;
            case "invoke":
                writeWord(FrameKind.Invoke);
                writeWord(message.argument);
                writeWord(message.waitMode);
                writeString(message.assembly);
                writePath(message.path);
                break;
            case "bound":
                writeWord(FrameKind.Bound);
                writeWord(message.bindings.length);
                for (const binding of message.bindings) {
                    writeWord(binding.synchronous ? 1 : 0);
                    writePath(binding.path);
                }
                break;
            case "result":
                writeWord(FrameKind.Result);
                writeWord(message.value);
                break;
            case "error":
                writeWord(FrameKind.Error);
                writeString(message.message);
                break;
        }
        Atomics.store(header, lengthIndex, cursor);

        function writeWord(value: number): void {
            if (bytes.length - cursor < wordBytes) throw frameTooLarge();
            view.setInt32(cursor, value, true);
            cursor += wordBytes;
        }

        function writeString(value: string): void {
            const lengthOffset = cursor;
            writeWord(0);
            // TextEncoder.encodeInto cannot write directly to shared memory in Chromium.
            const { read, written } = encoder.encodeInto(value, stringBuffer.subarray(0, bytes.length - cursor));
            if (read !== value.length) throw frameTooLarge();
            bytes.set(stringBuffer.subarray(0, written), cursor);
            view.setInt32(lengthOffset, written, true);
            cursor += written;
        }

        function writePath(path: string[]): void {
            writeWord(path.length);
            for (const part of path) writeString(part);
        }
    }

    function readFrame(): MainInteropRequest | MainInteropReply {
        const length = Atomics.load(header, lengthIndex);
        if (length < wordBytes || length > payloadBytes) throw invalidFrame();
        const bytes = new Uint8Array(memory.buffer, offset + headerBytes, length);
        const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
        let cursor = 0;
        let message: MainInteropRequest | MainInteropReply;
        switch (readWord()) {
            case FrameKind.Bind:
                message = { kind: "bind", assembly: readString() };
                break;
            case FrameKind.Invoke: {
                const argument = readWord();
                const waitMode = readWord();
                if (waitMode !== MainInteropWaitMode.Async && waitMode !== MainInteropWaitMode.Throw
                    && waitMode !== MainInteropWaitMode.Warn && waitMode !== MainInteropWaitMode.Dangerous) throw invalidFrame();
                message = { kind: "invoke", argument, waitMode, assembly: readString(), path: readPath() };
                break;
            }
            case FrameKind.Bound: {
                const count = readLength(wordBytes * 3);
                if (count === 0) throw invalidFrame();
                const bindings: MainInteropBinding[] = [];
                for (let i = 0; i < count; i++) {
                    const synchronous = readWord();
                    if (synchronous !== 0 && synchronous !== 1) throw invalidFrame();
                    bindings.push({ path: readPath(), synchronous: synchronous === 1 });
                }
                message = { kind: "bound", bindings };
                break;
            }
            case FrameKind.Result:
                message = { kind: "result", value: readWord() };
                break;
            case FrameKind.Error:
                message = { kind: "error", message: readString() };
                break;
            default:
                throw invalidFrame();
        }
        if (cursor !== length) throw invalidFrame();
        return message;

        function readWord(): number {
            if (length - cursor < wordBytes) throw invalidFrame();
            const value = view.getInt32(cursor, true);
            cursor += wordBytes;
            return value;
        }

        function readLength(elementBytes: number): number {
            const count = readWord();
            if (count < 0 || count > Math.floor((length - cursor) / elementBytes)) throw invalidFrame();
            return count;
        }

        function readString(): string {
            const size = readLength(1);
            const value = decoder.decode(bytes.slice(cursor, cursor + size));
            cursor += size;
            return value;
        }

        function readPath(): string[] {
            const count = readLength(wordBytes);
            if (count === 0) throw invalidFrame();
            const path: string[] = [];
            for (let i = 0; i < count; i++) path.push(readString());
            return path;
        }
    }

    function wait(expected: MailboxState, timeout?: number) {
        return Atomics.waitAsync(header, stateIndex, expected, timeout).value;
    }

    function close(expired: boolean): void {
        if (Atomics.exchange(header, stateIndex, MailboxState.Closed) === MailboxState.Closed) return;
        Atomics.store(callScoped, CallScopedWord.State, expired ? CallScopedState.TimedOut : CallScopedState.Closed);
        Atomics.notify(header, stateIndex);
    }

    function transition(expected: MailboxState, next: MailboxState): boolean {
        if (Atomics.compareExchange(header, stateIndex, expected, next) !== expected) return false;
        Atomics.notify(header, stateIndex);
        return true;
    }
}

function frameTooLarge(): RangeError {
    return new RangeError("The .NET JSExport mailbox message is too large.");
}

function invalidFrame(): Error {
    return new Error("Invalid .NET JSExport mailbox frame.");
}
