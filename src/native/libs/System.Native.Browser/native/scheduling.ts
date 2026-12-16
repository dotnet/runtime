// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { _ems_ } from "../../Common/JavaScript/ems-ambient";

export function SystemJS_ScheduleTimer(shortestDueTimeMs: number): void {
    if (_ems_.ABORT || _ems_.DOTNET.isAborting) {
        // runtime is shutting down
        return;
    }
    if (_ems_.DOTNET.lastScheduledTimerId) {
        globalThis.clearTimeout(_ems_.DOTNET.lastScheduledTimerId);
        _ems_.runtimeKeepalivePop();
        _ems_.DOTNET.lastScheduledTimerId = undefined;
    }
    _ems_.DOTNET.lastScheduledTimerId = _ems_.safeSetTimeout(SystemJS_ScheduleTimerTick, shortestDueTimeMs);

    function SystemJS_ScheduleTimerTick(): void {
        try {
            _ems_.DOTNET.lastScheduledTimerId = undefined;
            _ems_._SystemJS_ExecuteTimerCallback();
        } catch (error: any) {
            // do not propagate ExitStatus exception
            if (!error || typeof error.status !== "number") {
                _ems_.dotnetBrowserUtilsExports.abortPosix(1, error, true);
                throw error;
            }
        }
    }
}

export function SystemJS_ScheduleBackgroundJob(): void {
    if (_ems_.ABORT || _ems_.DOTNET.isAborting) {
        // runtime is shutting down
        return;
    }
    // Browsers clamp nested setTimeout(0) to 4ms. Every thread pool work item, for example the
    // Task continuation which completes each JS->.NET call, would wait for it. MessageChannel isn't clamped.
    // The environment is checked only once: null means MessageChannel isn't used.
    let channel = _ems_.DOTNET.backgroundJobChannel;
    if (channel === undefined) {
        channel = !_ems_.ENVIRONMENT_IS_NODE && !_ems_.ENVIRONMENT_IS_SHELL && typeof globalThis.MessageChannel === "function"
            ? new MessageChannel()
            : null;
        if (channel) {
            channel.port1.onmessage = SystemJS_ScheduleBackgroundJobMessage;
        }
        _ems_.DOTNET.backgroundJobChannel = channel;
    }
    if (channel) {
        if (_ems_.DOTNET.isBackgroundJobPending) {
            return;
        }
        _ems_.DOTNET.isBackgroundJobPending = true;
        _ems_.runtimeKeepalivePush();
        channel.port2.postMessage(undefined);
        return;
    }
    if (_ems_.DOTNET.lastScheduledThreadPoolId) {
        globalThis.clearTimeout(_ems_.DOTNET.lastScheduledThreadPoolId);
        _ems_.runtimeKeepalivePop();
        _ems_.DOTNET.lastScheduledThreadPoolId = undefined;
    }
    _ems_.DOTNET.lastScheduledThreadPoolId = _ems_.safeSetTimeout(SystemJS_ScheduleBackgroundJobTick, 0);

    function SystemJS_ScheduleBackgroundJobMessage(): void {
        if (!_ems_.DOTNET.isBackgroundJobPending) {
            // cancelled by abortBackgroundTimers()
            return;
        }
        _ems_.DOTNET.isBackgroundJobPending = false;
        _ems_.runtimeKeepalivePop();
        if (_ems_.ABORT || _ems_.DOTNET.isAborting) {
            return;
        }
        SystemJS_ScheduleBackgroundJobTick();
    }

    function SystemJS_ScheduleBackgroundJobTick(): void {
        try {
            _ems_.DOTNET.lastScheduledThreadPoolId = undefined;
            _ems_._SystemJS_ExecuteBackgroundJobCallback();
        } catch (error: any) {
            // do not propagate ExitStatus exception
            if (!error || typeof error.status !== "number") {
                _ems_.dotnetBrowserUtilsExports.abortPosix(1, error, true);
                throw error;
            }
        }
    }
}

export function SystemJS_ScheduleFinalization(): void {
    if (_ems_.ABORT || _ems_.DOTNET.isAborting) {
        // runtime is shutting down
        return;
    }
    if (_ems_.DOTNET.lastScheduledFinalizationId) {
        globalThis.clearTimeout(_ems_.DOTNET.lastScheduledFinalizationId);
        _ems_.runtimeKeepalivePop();
        _ems_.DOTNET.lastScheduledFinalizationId = undefined;
    }
    _ems_.DOTNET.lastScheduledFinalizationId = _ems_.safeSetTimeout(SystemJS_ScheduleFinalizationTick, 0);

    function SystemJS_ScheduleFinalizationTick(): void {
        try {
            _ems_.DOTNET.lastScheduledFinalizationId = undefined;
            _ems_._SystemJS_ExecuteFinalizationCallback();
        } catch (error: any) {
            // do not propagate ExitStatus exception
            if (!error || typeof error.status !== "number") {
                _ems_.dotnetBrowserUtilsExports.abortPosix(1, error, true);
                throw error;
            }
        }
    }
}

export function SystemJS_ScheduleDiagnosticServer(delayMs: number): void {
    if (_ems_.ABORT || _ems_.DOTNET.isAborting) {
        // runtime is shutting down
        return;
    }
    if (delayMs !== 0 && (_ems_.ENVIRONMENT_IS_SHELL || _ems_.DOTNET.lastScheduledDiagnosticServerId)) {
        return;
    }
    if (_ems_.DOTNET.lastScheduledDiagnosticServerId) {
        globalThis.clearTimeout(_ems_.DOTNET.lastScheduledDiagnosticServerId);
        _ems_.runtimeKeepalivePop();
        _ems_.DOTNET.lastScheduledDiagnosticServerId = undefined;
    }
    _ems_.DOTNET.lastScheduledDiagnosticServerId = _ems_.safeSetTimeout(SystemJS_ScheduleDiagnosticServerTick, delayMs);

    function SystemJS_ScheduleDiagnosticServerTick(): void {
        try {
            _ems_.DOTNET.lastScheduledDiagnosticServerId = undefined;
            _ems_._SystemJS_ExecuteDiagnosticServerCallback();
        } catch (error: any) {
            // do not propagate ExitStatus exception
            if (!error || typeof error.status !== "number") {
                _ems_.dotnetBrowserUtilsExports.abortPosix(1, error, true);
                throw error;
            }
        }
    }
}
