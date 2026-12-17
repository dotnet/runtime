# System.Native.Browser

This library implements PAL for the VM/runtime.

It is a TypeScript project that is compiled via `src\native\rollup.config.js` into **Emscripten library**.
And a native library compiled by CMake into `libSystem.Native.Browser.a` as part of `/src/native/libs/CMakeLists.txt`

## Emscripten library
- `native/index` compiled -> `libSystem.Native.Browser.js` linked ->`dotnet.native.js`
- `libSystem.Native.Browser.footer.js` compiled -> `libSystem.Native.Browser.js` linked ->`dotnet.native.js`
- `libSystem.Native.Browser.Utils.footer.js` compiled -> `libSystem.Native.Browser.Utils.js` linked ->`dotnet.native.js`
- `libSystem.Native.Browser.extpost.js` linked ->`dotnet.native.js`
- `entrypoints.c` compiled -> `libSystem.Native.Browser.a` linked -> `dotnet.native.wasm`

## Build
TypeScript is compiled by `src/native/rollup.config.js`
JavaScript tools like `npm`, `tsc`, `rollup` are installed in `src/native/package.json`.
JS tools depend on `nodeJS` installation of Emscripten.
Emscripten compilations is part of `/src/native/libs/CMakeLists.txt`
Final static linking happens in `/src/native/corehost/browserhost/CMakeLists.txt`

NativeAOT links `libSystem.Native.Browser.js` and `libSystem.Native.Browser.Utils.js` directly, see `/src/coreclr/nativeaot/BuildIntegration/Microsoft.NETCore.Native.Wasm.targets`.
Applications built with the WebAssembly SDK are loaded by `dotnet.js` and also link `libSystem.Runtime.InteropServices.JavaScript.Native.js`,
`libBrowserHost.js` and `libSystem.Native.Browser.extpost.js`, like CoreCLR's `dotnet.native.js`.
Runtime tests run without the WebAssembly SDK using `src/tests/Common/NativeAotNodeTestHost.js`, the NativeAOT counterpart to `corerun`.
`Microsoft.NETCore.Native.Browser.js` defines the CoreCLR-only symbols the PAL depends on.
The JS libraries must therefore declare all their dependencies via `__deps` and not rely on host-specific `EXPORTED_RUNTIME_METHODS`.
