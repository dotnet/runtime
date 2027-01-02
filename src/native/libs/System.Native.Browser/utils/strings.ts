// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import type { CharPtr, VoidPtr } from "../types";
import { getU16Local, arrayBufferNeedsCopy, heapIndex, localHeapViewU8, localHeapViewU16, unsignedHeapOffset, viewOrCopy } from "./memory";
import { _ems_ } from "../../Common/JavaScript/ems-ambient";

let textDecoderUtf16: TextDecoder | undefined = undefined;
let textEncoderUtf8: TextEncoder | undefined = undefined;
let textDecoderUtf8Relaxed: TextDecoder | undefined = undefined;
let stringsInitialized = false;

export function stringsInit(): void {
    if (!stringsInitialized) {
        // V8 does not provide TextDecoder
        if (typeof globalThis.TextDecoder !== "undefined") {
            textDecoderUtf8Relaxed = new globalThis.TextDecoder("utf-8", { fatal: false });
            if (!_ems_.UTF8Decoder) {
                _ems_.UTF8Decoder = new globalThis.TextDecoder("utf-8", { fatal: false });
            }
            const originalUTF8DecoderDecode = _ems_.UTF8Decoder.decode;
            _ems_.UTF8Decoder.decode = function (input: Uint8Array): string {
                const needsCopy = arrayBufferNeedsCopy(input.buffer);
                const view = needsCopy ? input.slice() : input;
                return originalUTF8DecoderDecode.call(this, view);
            };
        }
        if (typeof globalThis.TextEncoder !== "undefined") {
            textEncoderUtf8 = new globalThis.TextEncoder();
        }
        stringsInitialized = true;
    }
}

export function stringToUTF16(dstPtr: number, endPtr: number, text: string) {
    dstPtr = unsignedHeapOffset(dstPtr);
    endPtr = unsignedHeapOffset(endPtr);
    const heapU16 = localHeapViewU16();
    const len = text.length;
    for (let i = 0; i < len; i++) {
        heapU16[heapIndex(dstPtr, 1)] = text.charCodeAt(i);
        dstPtr += 2;
        if (dstPtr >= endPtr) break;
    }
}

export function stringToUTF16Ptr(str: string): VoidPtr {
    const bytes = (str.length + 1) * 2;
    const ptr = _ems_._malloc(bytes) as any;
    stringToUTF16(ptr, ptr + bytes, str);
    localHeapViewU16()[heapIndex(ptr + bytes - 2, 1)] = 0;
    return ptr;
}

export function stringToUTF8Ptr(str: string): CharPtr {
    const size = _ems_.lengthBytesUTF8(str) + 1;
    const ptr = _ems_._malloc(size) as any;
    _ems_.stringToUTF8Array(str, _ems_.HEAPU8, ptr, size);
    return ptr;
}

export function stringToUTF8(str: string): Uint8Array {
    if (textEncoderUtf8 === undefined) {
        const len = _ems_.lengthBytesUTF8(str);
        const buffer = new Uint8Array(len);
        _ems_.stringToUTF8Array(str, buffer, 0, len);
        return buffer;
    }
    return textEncoderUtf8.encode(str);
}

export function utf16ToString(startPtr: number, endPtr: number): string {
    startPtr = unsignedHeapOffset(startPtr);
    endPtr = unsignedHeapOffset(endPtr);
    if (!textDecoderUtf16 && typeof globalThis.TextDecoder !== "undefined") {
        textDecoderUtf16 = new globalThis.TextDecoder("utf-16le");
    }
    if (textDecoderUtf16) {
        const subArray = viewOrCopy(localHeapViewU8(), startPtr as any, endPtr as any);
        // SharedArrayBuffer or resizable, we must make a copy of the array first.
        // See https://github.com/whatwg/encoding/issues/172
        return textDecoderUtf16.decode(subArray);
    } else {
        return utf16ToStringLoop(startPtr, endPtr);
    }
}

// V8 does not provide TextDecoder
export function utf16ToStringLoop(startPtr: number, endPtr: number): string {
    startPtr = unsignedHeapOffset(startPtr);
    endPtr = unsignedHeapOffset(endPtr);
    let str = "";
    const heapU16 = localHeapViewU16();
    for (let i = startPtr; i < endPtr; i += 2) {
        const char = getU16Local(heapU16, i);
        str += String.fromCharCode(char);
    }
    return str;
}

export function utf8ToStringRelaxed(buffer: Uint8Array): string {
    // SharedArrayBuffer, we must make a copy of the array first.
    // See https://github.com/whatwg/encoding/issues/172
    const subArray = viewOrCopy(buffer, 0 as any, buffer.byteLength as any);

    if (!textDecoderUtf8Relaxed) {
        return _ems_.UTF8ArrayToString(subArray, 0, subArray.byteLength);
    }

    return textDecoderUtf8Relaxed.decode(subArray);
}
