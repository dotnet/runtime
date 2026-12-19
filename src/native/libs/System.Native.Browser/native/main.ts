// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { _ems_ } from "../../Common/JavaScript/ems-ambient";

export function SystemJS_MarkAsyncMain(): void {
    _ems_.DOTNET.isAsyncMain = true;
    if (_ems_.DOTNET.wasmEnableThreads && !_ems_.ENVIRONMENT_IS_PTHREAD && !_ems_.dotnetLoaderExports.resolveRunMainPromise && !_ems_.DOTNET.setCorerunMainResult) {
        _ems_.runtimeKeepalivePush();
        const channel = _ems_.ENVIRONMENT_IS_NODE ? new MessageChannel() : undefined;
        if (channel) {
            // Emscripten's pthread workers are unreferenced in Node.
            channel.port1.onmessage = () => { };
        }
        _ems_.DOTNET.completeCorerunAsyncMain = (exitCode) => {
            _ems_.DOTNET.completeCorerunAsyncMain = undefined;
            channel?.port1.close();
            channel?.port2.close();
            _ems_.runtimeKeepalivePop();
            try {
                _ems_.exitJS(exitCode, true);
            } catch (error) {
                if (!(error instanceof _ems_.ExitStatus)) {
                    throw error;
                }
            }
        };
    }
}

export function SystemJS_TakeAsyncMainFlag(): number {
    const isAsyncMain = _ems_.DOTNET.isAsyncMain;
    _ems_.DOTNET.isAsyncMain = false;
    return isAsyncMain ? 1 : 0;
}

export function SystemJS_ResolveMainPromise(exitCode: number, useLatchedExitCode: number): void {
    if (_ems_.dotnetLoaderExports.resolveRunMainPromise) {
        _ems_.dotnetLoaderExports.resolveRunMainPromise(exitCode);
    } else if (_ems_.DOTNET.setCorerunMainResult) {
        _ems_.DOTNET.setCorerunMainResult(exitCode, useLatchedExitCode);
    } else {
        // this is for corerun, which does not use the promise
        _ems_.EXITSTATUS = exitCode;
        _ems_.ABORT = true;
        _ems_.dotnetBrowserUtilsExports.abortBackgroundTimers();
        globalThis.setTimeout(() => {
            if (_ems_.DOTNET.completeCorerunAsyncMain) {
                _ems_.DOTNET.completeCorerunAsyncMain(exitCode);
            } else {
                _ems_.dotnetBrowserUtilsExports.abortPosix(exitCode, null, true);
            }
        }, 0);
    }
}

export function SystemJS_RejectMainPromise(messagePtr: number, messageLength: number, stackTracePtr: number, stackTraceLength: number): void {
    const message = _ems_.dotnetBrowserUtilsExports.utf16ToString(messagePtr, messagePtr + messageLength * 2);
    const stackTrace = _ems_.dotnetBrowserUtilsExports.utf16ToString(stackTracePtr, stackTracePtr + stackTraceLength * 2);
    const error = new Error(message);
    error.stack = stackTrace;
    if (_ems_.dotnetLoaderExports.rejectRunMainPromise) {
        _ems_.dotnetLoaderExports.rejectRunMainPromise(error);
    } else if (_ems_.DOTNET.setCorerunMainResult) {
        // eslint-disable-next-line no-console
        console.error(stackTrace ? `${message}\n${stackTrace}` : message);
        _ems_.DOTNET.setCorerunMainResult(-1, 0);
    } else {
        // this is for corerun, which does not use the promise
        _ems_.EXITSTATUS = -1;
        _ems_.ABORT = true;
        _ems_.dotnetBrowserUtilsExports.abortBackgroundTimers();
        globalThis.setTimeout(() => {
            if (_ems_.DOTNET.completeCorerunAsyncMain) {
                _ems_.DOTNET.completeCorerunAsyncMain(-1);
            } else {
                _ems_.dotnetBrowserUtilsExports.abortPosix(-1, null, true);
            }
        }, 0);
        if (!_ems_.DOTNET.wasmEnableThreads) {
            throw error;
        }
        // Do not throw through a synchronous Emscripten proxy call.
        // eslint-disable-next-line no-console
        console.error(stackTrace ? `${message}\n${stackTrace}` : message);
    }
}

export function SystemJS_ConsoleClear(): void {
    // eslint-disable-next-line no-console
    console.clear();
}
