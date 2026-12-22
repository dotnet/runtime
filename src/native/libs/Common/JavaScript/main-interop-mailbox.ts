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
const version = 4;
const headerWords = 3;
const stateIndex = 1;
const lengthIndex = 2;
const wordBytes = Int32Array.BYTES_PER_ELEMENT;
const headerBytes = headerWords * wordBytes;
const causalWords = 4;
const payloadBytes = slotSize - headerBytes - causalWords * wordBytes;

export const causalImportModule = "dotnet:main-interop";
export type CausalImport = (argument: number, callback: (argument: number) => Promise<number>) => number | Promise<number>;

export const enum CausalWord {
    Generation,
    State,
    Endpoint,
    Value,
}

export const enum CausalState {
    Idle,
    ImportReady,
    CallbackReady,
    CallbackDone,
    Completed,
    Failed,
    Closed,
}

export const enum MailboxState {
    Idle,
    WritingRequest,
    RequestReady,
    Processing,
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

export function initializeMainInteropMailbox(memory: WebAssembly.Memory, offset: number): void {
    for (const header of mailboxHeaders(memory, offset)) {
        header.fill(0);
        Atomics.store(header, 0, version);
    }
}

function mailboxHeaders(memory: WebAssembly.Memory, offset: number): Int32Array[] {
    const buffer = memory.buffer;
    if (!Number.isInteger(offset) || offset < 0 || offset > 0xffffffff || offset % wordBytes !== 0
        || offset > buffer.byteLength - mainInteropMailboxSize || !(buffer instanceof SharedArrayBuffer)) {
        throw new RangeError("Invalid .NET JSExport mailbox address.");
    }
    return Array.from({ length: slotCount }, (_, index) =>
        new Int32Array(buffer, offset + index * slotSize, headerWords));
}

export function openMainInteropMailbox(memory: WebAssembly.Memory, offset: number) {
    const slots = mailboxHeaders(memory, offset).map(header => openSlot(memory, header));
    return { slots, close };

    function close(): void {
        for (const slot of slots) slot.close();
    }
}

function openSlot(memory: WebAssembly.Memory, header: Int32Array) {
    if (Atomics.load(header, 0) !== version) {
        throw new Error("Unsupported .NET JSExport mailbox.");
    }

    const offset = header.byteOffset;
    const causalAddress = offset + headerBytes + payloadBytes;
    const causal = new Int32Array(header.buffer, causalAddress, causalWords);
    const encoder = new TextEncoder();
    const decoder = new TextDecoder("utf-8", { fatal: true, ignoreBOM: true });
    const stringBuffer = new Uint8Array(payloadBytes);

    return { state, sendRequest, claimRequest, readRequest, sendReply, receiveReply, wait, close, causalAddress, causal };

    function state(): MailboxState {
        return Atomics.load(header, stateIndex);
    }

    function sendRequest(request: MainInteropRequest): boolean {
        if (!transition(MailboxState.Idle, MailboxState.WritingRequest)) return false;
        try {
            writeFrame(request);
            const generation = Atomics.load(causal, CausalWord.Generation);
            if (generation === 0x7fffffff) throw new Error("The .NET JSExport mailbox exhausted its generations.");
            Atomics.store(causal, CausalWord.Generation, generation + 1);
            const causalState = Atomics.load(causal, CausalWord.State);
            if (causalState === CausalState.Closed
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

    function readRequest(): MainInteropRequest {
        const request = readFrame();
        if (request.kind !== "bind" && request.kind !== "invoke") throw invalidFrame();
        return request;
    }

    function sendReply(reply: MainInteropReply): void {
        if (state() !== MailboxState.Processing) return;
        writeFrame(reply);
        transition(MailboxState.Processing, MailboxState.ReplyReady);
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

    function close(): void {
        Atomics.store(header, stateIndex, MailboxState.Closed);
        Atomics.store(causal, CausalWord.State, CausalState.Closed);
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
