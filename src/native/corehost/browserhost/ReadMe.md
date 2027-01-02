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

NativeAOT applications built with the WebAssembly SDK link the same JavaScript libraries into their own `dotnet.native.js`.
The native part of the host is `src/coreclr/nativeaot/Bootstrap/browserhost/browserhost.cpp` (`libbrowserhost.o`),
which implements the `BrowserHost_*` functions for a NativeAOT application instead of CoreCLR.

## Build
TypeScript is compiled by `src/native/rollup.config.js`
JavaScript tools like `npm`, `tsc`, `rollup` are installed in `src/native/package.json`.
JS tools depend on `nodeJS` installation of Emscripten.

The `host.native` build compiles `libBrowserHost.a` and installs the headers needed for application relinking.
It does not consume runtime or libraries build outputs.

The prebuilt `dotnet.native.js`, `dotnet.native.wasm`, and `dotnet.native.js.symbols` are linked by
`browserhost.proj` (production) and `browserhost.diagnostics.proj` (diagnostics), before `libs.pretest`
sets up the testhost and before the CoreCLR runtime pack collects its native assets. Both projects
import `browserhost.targets`, which assembles static runtime and libraries assets in separate
intermediate native directories and uses `BrowserWasmApp.CoreCLR.targets`, the same relinking tooling
used by applications. Interop helpers are generated for the managed framework during each link;
application relinks generate interop helpers for their own managed assembly closure.

The Production host requests the `browser-production` component from the regular CoreCLR build
target. It reuses the configured Browser native build tree and is not built by `clr.runtime` alone.

The Production prelink omits:

- Native VM event tracing, EventPipe, and the diagnostic server.
- `MetadataUpdater`.

The Production assets are placed alongside the native libraries in `sharedFramework`. Development
assets go under `sharedFramework/native-flavors/diagnostics` and ship in the pack under
`data/native-flavors/diagnostics`, outside the runtime asset group.
Production generates call helpers from the trimmed CoreLib, which ships under
`data/native-flavors/production`. The SDK selects that CoreLib before trimming the
app for Production. Untrimmed apps still use the shared CoreLib and Development prelink.

Selecting tracing with `EventSourceSupport` does not require a native relink. The SDK selects
Development if a requested feature is unavailable in Production. `WasmNativeFlavor` can pin
a compatible prelink without changing the feature switches. When publishing a prelink, the
SDK stages it per project so multiple Blazor clients can share a runtime pack without sharing
static web asset identities.
`libs.pretest` copies the production layout into the testhost, and runtime-pack generation packages
both flavors together with the static component archives and relinking headers.
Link optimization and assertions follow `HostConfiguration`; memory defaults come from
`eng/native.wasm.targets`.
