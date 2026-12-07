// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// HACK (benchmark experiment): selects when the late ReadyToRun download starts and when the main Wasm module is
// compiled. The benchmark sets globalThis.__dotnetLateR2RExperiment before the loader runs; diagnostics are
// published on globalThis.__dotnetLateR2RDiagnostics.
//   gate "instantiated": after the eager assets are instantiated (the original gate)
//   gate "drained":      after the download throttle has drained (default)
//   gate "received":     after Resource Timing reports the last byte of every eager response
//   gate "lead":         like "received", but fires leadK round trips before the predicted last eager byte
//   mainCompile "early": compile dotnet.native.wasm as soon as its response arrives, instantiate it later

import { createPromiseCompletionSource } from "./promise-completion-source";
import { ENVIRONMENT_IS_WEB } from "./per-module";

export type LateR2RGate = "instantiated" | "drained" | "received" | "lead";
type Experiment = { gate?: LateR2RGate; leadK?: number; mainCompile?: "early" | "late" };
type Body = { contentLength?: number; bytes?: number; progress: number; startedAt: number; received: boolean };
type Prediction = { at: number; remainingBytes: number; bytesPerMs: number; remainingMs: number; rttMs: number; ratio: number };

export const lateR2RExperiment: Experiment = (globalThis as any).__dotnetLateR2RExperiment ?? {};
const gate: LateR2RGate = lateR2RExperiment.gate ?? "drained";
const leadK = lateR2RExperiment.leadK ?? 0.5;
const tracking = ENVIRONMENT_IS_WEB && (gate === "received" || gate === "lead") && typeof ReadableStream === "function";

const bodies = new Map<string, Body>();
const fired = createPromiseCompletionSource<void>();
let sealed = false;
let rttMs = Infinity;
// Cumulative received (decoded) bytes over time, for the recent transfer rate. Content-Length counts encoded bytes,
// so completed streamed bodies give the decoded/encoded ratio used to size the pending ones.
let completedEncoded = 0, completedDecoded = 0;
const samples: { at: number; bytes: number }[] = [];
let receivedBytes = 0;
const diagnostics = {
    gate, leadK, mainCompile: lateR2RExperiment.mainCompile ?? "late", tracking,
    eagerCount: 0, fallbackReceived: 0, streamedReceived: 0, sealedAt: 0, firedAt: 0, firedBy: "",
    lastPrediction: undefined as Prediction | undefined, predictionCount: 0,
};
(globalThis as any).__dotnetLateR2RDiagnostics = diagnostics;

export function lateR2RGate(): LateR2RGate {
    return tracking || gate === "instantiated" ? gate : "drained";
}

function key(url: string): string {
    return new URL(url, globalThis.document.baseURI).href;
}

// Called for each throttled download before it starts; only downloads started before the gate is sealed count.
export function trackEagerBody(url: string | undefined): void {
    if (!tracking || sealed || !url) return;
    const k = key(url);
    if (!bodies.has(k)) bodies.set(k, { progress: 0, startedAt: 0, received: false });
}

export function noteEagerRequestStart(url: string | undefined): void {
    const body = tracking && url ? bodies.get(key(url)) : undefined;
    if (body) body.startedAt = performance.now();
}

// Records the size and request latency. For a streamed body (compiled from the response), reads a clone to count
// the bytes as they arrive; the original response keeps its URL for the compiled-code cache.
export function noteEagerHeaders(url: string | undefined, response: Response, streamed: boolean): void {
    if (!tracking || !url) return;
    const body = bodies.get(key(url));
    if (!body || body.received) return;
    const length = Number(response.headers?.get?.("Content-Length"));
    if (length > 0) body.contentLength = length;
    if (body.startedAt > 0) rttMs = Math.min(rttMs, performance.now() - body.startedAt);
    if (streamed && response.ok && response.body) {
        const reader = response.clone().body!.getReader();
        (async () => {
            for (;;) {
                const { done, value } = await reader.read();
                if (done) break;
                body.progress += value.byteLength;
                addReceived(value.byteLength);
            }
            diagnostics.streamedReceived++;
            if (body.contentLength) {
                completedEncoded += body.contentLength;
                completedDecoded += body.progress;
            }
            markEagerBodyReceived(url);
        })().catch(() => { /* the original response reports the failure */ });
    }
    update();
}

function addReceived(bytes: number): void {
    receivedBytes += bytes;
    samples.push({ at: performance.now(), bytes: receivedBytes });
    if (samples.length > 512) samples.splice(0, 256);
    update();
}

// When the body is complete: the streamed clone ended, or the download slot was released (buffered bodies).
export function markEagerBodyReceived(url: string | undefined): void {
    if (!tracking || !url) return;
    const body = bodies.get(key(url));
    if (!body || body.received) return;
    body.received = true;
    if (body.progress === 0) {
        diagnostics.fallbackReceived++;
        addReceived((body.contentLength ?? 0) * decodedRatio());
    } else {
        update();
    }
}

// Closes the set of eager downloads and returns the gate, or undefined when this gate isn't tracked here.
export function sealEagerBodies(): Promise<void> | undefined {
    if (!tracking) return undefined;
    sealed = true;
    diagnostics.sealedAt = performance.now();
    diagnostics.eagerCount = bodies.size;
    update();
    return fired.promise;
}

function fire(by: string): void {
    if (fired.isDone) return;
    diagnostics.firedBy = by;
    diagnostics.firedAt = performance.now();
    fired.resolve();
}

function decodedRatio(): number {
    return completedEncoded >= 256 * 1024 ? completedDecoded / completedEncoded : 1;
}

// Transfer rate over the last ~500 ms of received bytes.
function recentBytesPerMs(now: number): number {
    const from = samples.find(sample => sample.at >= now - 500) ?? samples[0];
    const span = now - (from?.at ?? now);
    return span >= 200 ? (receivedBytes - from.bytes) / span : NaN;
}

function update(): void {
    if (!sealed || fired.isDone) return;
    const pending = [...bodies.values()].filter(body => !body.received);
    if (pending.length === 0) {
        fire("received");
        return;
    }
    if (gate !== "lead" || !Number.isFinite(rttMs) || pending.some(body => body.contentLength === undefined)) return;
    if (completedEncoded < 256 * 1024) return;
    // Decoded units. Buffered bodies report no progress until they finish, so the remaining bytes err on the high side.
    const ratio = decodedRatio();
    const remainingBytes = pending.reduce((sum, body) => sum + Math.max(0, body.contentLength! * ratio - body.progress), 0);
    const now = performance.now();
    const bytesPerMs = recentBytesPerMs(now);
    if (!(bytesPerMs > 0)) return;
    const remainingMs = remainingBytes / bytesPerMs;
    diagnostics.lastPrediction = { at: now, remainingBytes, bytesPerMs, remainingMs, rttMs, ratio };
    diagnostics.predictionCount++;
    if (remainingMs <= leadK * rttMs) fire("lead");
}
