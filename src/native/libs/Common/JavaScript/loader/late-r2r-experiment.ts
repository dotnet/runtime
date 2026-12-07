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
type Body = { contentLength?: number; bytes?: number; received: boolean };
type Prediction = { at: number; predictedEnd: number; fireAt: number; totalBytes: number; completedBytes: number; bytesPerMs: number; rttMs: number };

export const lateR2RExperiment: Experiment = (globalThis as any).__dotnetLateR2RExperiment ?? {};
const gate: LateR2RGate = lateR2RExperiment.gate ?? "drained";
const leadK = lateR2RExperiment.leadK ?? 0.5;
const tracking = ENVIRONMENT_IS_WEB && (gate === "received" || gate === "lead") && typeof PerformanceObserver === "function";

const bodies = new Map<string, Body>();
const fired = createPromiseCompletionSource<void>();
let sealed = false;
let observer: PerformanceObserver | undefined;
let timer: ReturnType<typeof setTimeout> | undefined;
let t0 = Infinity, lastEnd = 0, completedBytes = 0, rttMs = Infinity;
const diagnostics = {
    gate, leadK, mainCompile: lateR2RExperiment.mainCompile ?? "late", tracking,
    eagerCount: 0, fallbackReceived: 0, sealedAt: 0, firedAt: 0, firedBy: "", lastPrediction: undefined as Prediction | undefined, predictionCount: 0,
};
(globalThis as any).__dotnetLateR2RDiagnostics = diagnostics;

export function lateR2RGate(): LateR2RGate {
    return tracking || gate === "instantiated" ? gate : "drained";
}

function key(url: string): string {
    return new URL(url, globalThis.document.baseURI).href;
}

function startObserver(): void {
    if (observer) return;
    try {
        performance.setResourceTimingBufferSize(4000);
    } catch {
        // Best effort; the observer also receives entries the buffer drops.
    }
    observer = new PerformanceObserver(list => {
        for (const entry of list.getEntries() as PerformanceResourceTiming[]) markEagerBodyReceived(entry.name, entry);
    });
    observer.observe({ type: "resource", buffered: true });
}

// Called for each throttled download before it starts; only downloads started before the gate is sealed count.
export function trackEagerBody(url: string | undefined): void {
    if (!tracking || sealed || !url) return;
    startObserver();
    const k = key(url);
    if (!bodies.has(k)) bodies.set(k, { received: false });
    t0 = Math.min(t0, performance.now());
}

export function noteEagerHeaders(url: string | undefined, response: Response): void {
    if (!tracking || !url) return;
    const body = bodies.get(key(url));
    if (!body || body.received) return;
    const length = Number(response.headers?.get?.("Content-Length"));
    if (length > 0) body.contentLength = length;
    update();
}

// From Resource Timing (entry), or as a fallback when the download slot is released before the entry arrives.
export function markEagerBodyReceived(url: string | undefined, entry?: PerformanceResourceTiming): void {
    if (!tracking || !url) return;
    const body = bodies.get(key(url));
    if (!body || body.received) return;
    body.received = true;
    if (entry) {
        body.bytes = entry.encodedBodySize || body.contentLength || 0;
        lastEnd = Math.max(lastEnd, entry.responseEnd);
        if (entry.requestStart > 0) {
            t0 = Math.min(t0, entry.requestStart);
            if (entry.responseStart > entry.requestStart) rttMs = Math.min(rttMs, entry.responseStart - entry.requestStart);
        }
    } else {
        diagnostics.fallbackReceived++;
        body.bytes = body.contentLength ?? 0;
        lastEnd = Math.max(lastEnd, performance.now());
    }
    completedBytes += body.bytes;
    update();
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
    if (timer) clearTimeout(timer);
    observer?.disconnect();
    fired.resolve();
}

function update(): void {
    if (!sealed || fired.isDone) return;
    const all = [...bodies.values()];
    if (all.every(body => body.received)) {
        fire("received");
        return;
    }
    if (gate !== "lead" || !all.every(body => body.received || body.contentLength !== undefined) ||
        completedBytes < 256 * 1024 || !Number.isFinite(rttMs) || lastEnd <= t0) {
        return;
    }
    // Shared-link model: bytes arrive at the rate observed so far. In-flight partial bytes aren't counted, so the
    // rate and the predicted end err on the late side.
    const totalBytes = all.reduce((sum, body) => sum + (body.bytes ?? body.contentLength ?? 0), 0);
    const bytesPerMs = completedBytes / (lastEnd - t0);
    const predictedEnd = t0 + totalBytes / bytesPerMs;
    const fireAt = predictedEnd - leadK * rttMs;
    const now = performance.now();
    diagnostics.lastPrediction = { at: now, predictedEnd, fireAt, totalBytes, completedBytes, bytesPerMs, rttMs };
    diagnostics.predictionCount++;
    if (now >= fireAt) {
        fire("lead");
        return;
    }
    if (timer) clearTimeout(timer);
    timer = setTimeout(update, fireAt - now);
}
