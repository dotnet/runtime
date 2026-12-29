// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/**
 * Emscripten JS library that defines, for NativeAOT, the CoreCLR-only native symbols the browser PAL
 * shared with CoreCLR (libSystem.Native.Browser.js and libSystem.Native.Browser.Utils.js) depends on.
 */

/* eslint-disable no-undef */
function libNativeAotBrowserFactory() {
    const lib = {
        // Features NativeAOT doesn't support.
        SystemJS_GetMethodName: (pMethodDesc) => 0,
        __coreclr_wasm_rtlrestorecontext_tag: null,
    };

    addToLibrary(lib);
}

libNativeAotBrowserFactory();
