// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { _ems_ } from "../../Common/JavaScript/ems-ambient";


export function SystemJS_RandomBytes(bufferPtr: number, bufferLength: number): number {
    // batchedQuotaMax is the max number of bytes as specified by the api spec.
    // If the byteLength of array is greater than 65536, throw a QuotaExceededError and terminate the algorithm.
    // https://www.w3.org/TR/WebCryptoAPI/#Crypto-method-getRandomValues
    const batchedQuotaMax = 65536;

    if (!globalThis.crypto || !globalThis.crypto.getRandomValues) {
        if (!_ems_.DOTNET.cryptoWarnOnce) {
            const logger = _ems_.DOTNET.wasmEnableThreads ? console : _ems_.dotnetLogger;
            logger.debug("This engine doesn't support crypto.getRandomValues. Please use a modern version or provide polyfill for 'globalThis.crypto.getRandomValues'.");
            _ems_.DOTNET.cryptoWarnOnce = true;
        }
        return -1;
    }

    bufferPtr = bufferPtr >>> 0;
    const memoryView = _ems_.HEAPU8;
    const targetView = memoryView.subarray(bufferPtr, bufferPtr + bufferLength);

    // When threading is enabled, Chrome doesn't want SharedArrayBuffer to be passed to crypto APIs
    const needsCopy = _ems_.DOTNET.wasmEnableThreads || _ems_.dotnetBrowserUtilsExports.arrayBufferNeedsCopy(memoryView.buffer);
    const targetBuffer = needsCopy
        ? new Uint8Array(bufferLength)
        : targetView;

    // fill the targetBuffer in batches of batchedQuotaMax
    for (let i = 0; i < bufferLength; i += batchedQuotaMax) {
        const targetBatch = targetBuffer.subarray(i, i + Math.min(bufferLength - i, batchedQuotaMax));
        globalThis.crypto.getRandomValues(targetBatch);
    }

    if (needsCopy) {
        targetView.set(targetBuffer);
    }

    return 0;
}
