// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { Module, dotnetBrowserUtilsExports } from "./cross-module";
import { jsInteropState } from "./marshal";
import { ENVIRONMENT_IS_WEB } from "./per-module";
import { assertRuntimeRunning, isRuntimeRunning } from "./utils";

let spreadTimersMaximum = 0;
const pendingJsTimers: Set<number> = new Set();
let managedCallChannel: MessageChannel | undefined;
let pendingManagedCalls: { start: () => void, reject: (reason: Error) => void }[] = [];

export function enqueueManagedCall<T>(invoke: () => T | PromiseLike<T>): Promise<T> {
    return new Promise<T>((resolve, reject) => {
        assertRuntimeRunning();
        if (!managedCallChannel) {
            managedCallChannel = new MessageChannel();
            managedCallChannel.port1.onmessage = () => {
                const calls = pendingManagedCalls;
                pendingManagedCalls = [];
                // Start calls in order without waiting for their results. Work queued by
                // one of these calls runs in a later browser task.
                for (const call of calls) {
                    call.start();
                }
            };
        }
        if (pendingManagedCalls.length === 0) {
            managedCallChannel.port2.postMessage(null);
        }
        pendingManagedCalls.push({
            start: () => {
                try {
                    assertRuntimeRunning();
                    resolve(invoke());
                } catch (error) {
                    reject(error);
                }
            },
            reject,
        });
    });
}

export function whenPendingManagedCallsStarted(): Promise<void> {
    return enqueueManagedCall(() => undefined);
}

export function initializeScheduling(): void {
    if (ENVIRONMENT_IS_WEB && globalThis.navigator) {
        const navigator: any = globalThis.navigator;
        const brands = navigator.userAgentData && navigator.userAgentData.brands;
        if (brands && brands.length > 0) {
            jsInteropState.isChromium = brands.some((b: any) => b.brand === "Google Chrome" || b.brand === "Microsoft Edge" || b.brand === "Chromium");
        } else if (navigator.userAgent) {
            jsInteropState.isChromium = navigator.userAgent.includes("Chrome");
            jsInteropState.isFirefox = navigator.userAgent.includes("Firefox");
        }
    }
}

export function abortInteropTimers(): void {
    if (managedCallChannel) {
        managedCallChannel.port1.close();
        managedCallChannel.port2.close();
        managedCallChannel = undefined;
        const calls = pendingManagedCalls;
        pendingManagedCalls = [];
        const error = new Error("The runtime stopped before the managed call could start.");
        for (const call of calls) {
            call.reject(error);
        }
    }

    for (const id of pendingJsTimers) {
        globalThis.clearTimeout(id);
        Module.runtimeKeepalivePop();
    }
    pendingJsTimers.clear();
    spreadTimersMaximum = 0;
}

export function preventTimerThrottling(): void {
    if (!jsInteropState.isChromium) {
        return;
    }

    // this will schedule timers every second for next 6 minutes, it should be called from WebSocket event, to make it work
    // on next call, it would only extend the timers to cover yet uncovered future
    const now = new Date().valueOf();
    const desiredReachTime = now + (1000 * 60 * 6);
    const nextReachTime = Math.max(now + 1000, spreadTimersMaximum);
    const lightThrottlingFrequency = 1000;
    for (let schedule = nextReachTime; schedule < desiredReachTime; schedule += lightThrottlingFrequency) {
        const delay = schedule - now;
        const id = {
            value: -1,
        };
        id.value = Module.safeSetTimeout(() => preventTimerThrottlingTick(id), delay);
        pendingJsTimers.add(id.value);
    }
    spreadTimersMaximum = desiredReachTime;

    function preventTimerThrottlingTick(id: { value: number }) {
        pendingJsTimers.delete(id.value);
        if (!isRuntimeRunning()) {
            return;
        }
        dotnetBrowserUtilsExports.runBackgroundTimers();
    }
}
