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

The production flavor links the disabled EventPipe component. Managed `EventSource` events can
still reach in-process `EventListener` instances when `EventSourceSupport` is enabled. The
production flavor is placed alongside the native libraries in the libraries `sharedFramework`
output. The diagnostics flavor links the enabled
EventPipe component and is placed under `sharedFramework/native-flavors/diagnostics`. The runtime
pack ships that alternative asset set under `data/native-flavors/diagnostics`, outside the runtime
asset group, so the SDK can select it without colliding with the production filenames.
Selecting diagnostics does not require a native relink. Set `WasmNativeFlavor` to `Development`
(diagnostics) or `Production`, independently of `Configuration` and the application environment.
An explicit `EnableDiagnostics` takes precedence. With neither property set, builds select
`Development` and publishes select `Production`, even in the same MSBuild invocation. When publishing a prelink,
the SDK stages it per project so multiple Blazor clients can share a runtime pack without
sharing static web asset identities.
`libs.pretest` copies the production layout into the testhost, and runtime-pack generation packages
both flavors together with the static component archives and relinking headers.
Link optimization and assertions follow `HostConfiguration`; memory defaults come from
`eng/native.wasm.targets`.

To experiment with removing native Hot Reload code, pass
`/p:BrowserHostMetadataUpdaterSupport=false` when building the Browser runtime from
source. The production prelink then uses stubs for the two metadata updater QCalls:
`MetadataUpdater.IsSupported` returns `false` and applying an update to a runtime
assembly throws `InvalidOperationException`. This preserves the full-framework call
helper table without keeping the original QCall implementations alive. The switch
is separate from ILLink's `MetadataUpdaterSupport` setting. It does not remove other
Edit and Continue code, change either flavor's default, or affect the diagnostics
prelink or application-level native relinking.
