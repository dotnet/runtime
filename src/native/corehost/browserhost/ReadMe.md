# browserhost

**Emscripten application** and **JavaScript wrapper and a loader** for it.

## Loader dotnet.js

It loads application manifest and based on the manifest, it downloads other JS modules, managed assemblies and other assets.
It plays role of a host and a public API for JavaScript user code.
It's good to keep this file small, so that it could start the download cascade as soon as possible.
It's **JavaScript ES6 module**

- `loader/dotnet.ts` compiled -> `dotnet.js`

## Native host

Implements native part of the CoreCLR host and exposes it as an internal JavaScript interface to the loader.
It is **Emscripten application** statically linked from libraries.

- `libSystem.Native.Browser.js` linked -> `dotnet.native.js`
- `libSystem.Native.Browser.Utils.js` linked -> `dotnet.native.js`
- `libSystem.Runtime.InteropServices.JavaScript.Native.js` linked -> `dotnet.native.js`
- `libSystem.Native.Browser.a` linked -> `dotnet.native.wasm`
- `libSystem.Runtime.InteropServices.JavaScript.Native.a` linked -> `dotnet.native.wasm`
- `host/index.ts` -> compiled -> `libBrowserHost.js` linked -> `dotnet.native.js`
- `host/libBrowserHost.footer.js` -> compiled -> `libBrowserHost.js` linked -> `dotnet.native.js`
- `host/browserhost.cpp` compiled -> `libBrowserHost.a` linked -> `dotnet.native.wasm`

With managed threading enabled, the loader registers assembly and symbol buffers in the native
host. The binder can then probe the shared registry on any pthread without proxying to the browser
main thread. `coreclr_initialize` and `Main` run on a dedicated main managed thread
(`BrowserHost_StartMainThread`), driven through the interop mailbox in
`System.Runtime.InteropServices.JavaScript.Native/interop_mailbox.c`.

## Build
TypeScript is compiled by `src/native/rollup.config.js`
JavaScript tools like `npm`, `tsc`, `rollup` are installed in `src/native/package.json`.
JS tools depend on `nodeJS` installation of Emscripten.

The `host.native` build compiles `libBrowserHost.a` and installs the headers needed for application relinking.
It does not consume runtime or libraries build outputs.

The prebuilt `dotnet.native.js`, `dotnet.native.wasm`, and `dotnet.native.js.symbols` are linked by
`browserhost.proj`, before `libs.pretest` sets up the testhost and before the CoreCLR runtime pack
collects its native assets. The project assembles the static runtime and libraries assets in an
intermediate native layout and uses `BrowserWasmApp.CoreCLR.targets`, the same relinking tooling
used by applications. Interop helpers are generated for the managed framework during this link;
application relinks generate interop helpers for their own managed assembly closure.

The linked files are placed alongside the native libraries in the libraries `sharedFramework` output.
`libs.pretest` copies that layout into the testhost and the local runtime pack, and runtime-pack
generation packages it together with the static archives and relinking headers.
Link optimization and assertions follow `HostConfiguration`; memory defaults come from
`eng/native.wasm.targets`.
