// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

export type MainInteropRequest =
    | { kind: "bind"; assembly: string }
    | { kind: "invoke"; assembly: string; path: string[]; argument: number };
export type MainInteropReply =
    | { kind: "bound"; paths: string[][] }
    | { kind: "result"; value: number }
    | { kind: "error"; message: string };

const slotCount = 4;
const slotSize = 4096;
export const mainInteropMailboxSize = slotCount * slotSize;
const version = 7;
const headerWords = 3;
const stateIndex = 1;
const lengthIndex = 2;
const wordBytes = Int32Array.BYTES_PER_ELEMENT;
const headerBytes = headerWords * wordBytes;
const causalWords = 3;
const longBytes = BigInt64Array.BYTES_PER_ELEMENT;
const causalBytes = 2 * longBytes + (causalWords + 1) * wordBytes; // Includes padding to align the lease.
const payloadBytes = slotSize - headerBytes - causalBytes;

export const causalImportModule = "dotnet:main-interop";
export type CausalImport = (argument: number, callback: (argument: number) => Promise<number>) => number | Promise<number>;

export const enum CausalWord {
    State,
    Endpoint,
    Value,
}

export const enum CausalLease {
    Available,
    Active,
    Retiring,
    Retired,
}

export function causalLeaseToken(generation: number, lease: CausalLease): bigint {
    return (BigInt(generation) << 32n) | BigInt(lease);
}

export const enum CausalState {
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
        new Uint8Array(header.buffer, header.byteOffset + slotSize - causalBytes, causalBytes).fill(0);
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
    const causalAddress = offset + headerBytes + payloadBytes;
    const lease = new BigInt64Array(header.buffer, causalAddress, 1);
    const deadlineWord = new BigInt64Array(header.buffer, causalAddress + longBytes, 1);
    const causal = new Int32Array(header.buffer, causalAddress + 2 * longBytes, causalWords);
    const encoder = new TextEncoder();
    const decoder = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });
    const stringBuffer = new Uint8Array(payloadBytes);

    return { state, sendRequest, claimRequest, readRequest, markEntered, sendReply, receiveReply, wait, close, causalAddress, causal, lease, deadline, generation, retireCausalLease };

    function state(): MailboxState {
        return Atomics.load(header, stateIndex);
    }

    function sendRequest(request: MainInteropRequest, requestDeadline: number): boolean {
        if (!transition(MailboxState.Idle, MailboxState.WritingRequest)) return false;
        try {
            writeFrame(request);
            const previous = generation();
            if (previous === 0x7fffffff) throw new Error("The .NET JSExport mailbox exhausted its generations.");
            Atomics.store(lease, 0, causalLeaseToken(previous + 1, CausalLease.Available));
            Atomics.store(deadlineWord, 0, BigInt(requestDeadline));
            const causalState = Atomics.load(causal, CausalWord.State);
            if (causalState === CausalState.Closed || causalState === CausalState.TimedOut
                || Atomics.compareExchange(causal, CausalWord.State, causalState, CausalState.Idle) !== causalState) return false;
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

    async function retireCausalLease(generation: number): Promise<void> {
        const available = causalLeaseToken(generation, CausalLease.Available);
        const active = causalLeaseToken(generation, CausalLease.Active);
        const retiring = causalLeaseToken(generation, CausalLease.Retiring);
        const retired = causalLeaseToken(generation, CausalLease.Retired);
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
                writeString(message.assembly);
                writePath(message.path);
                break;
            case "bound":
                writeWord(FrameKind.Bound);
                writeWord(message.paths.length);
                for (const path of message.paths) writePath(path);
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
                message = { kind: "invoke", argument, assembly: readString(), path: readPath() };
                break;
            }
            case FrameKind.Bound: {
                const count = readLength(wordBytes * 2);
                if (count === 0) throw invalidFrame();
                const paths: string[][] = [];
                for (let i = 0; i < count; i++) paths.push(readPath());
                message = { kind: "bound", paths };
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
        Atomics.store(causal, CausalWord.State, expired ? CausalState.TimedOut : CausalState.Closed);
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
