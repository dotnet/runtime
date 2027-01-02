# Generating CoreCLR WebAssembly call helpers

CoreCLR WebAssembly hosts generate their call helpers during native relinking.
No generated call-helper sources are checked in, and no separate regeneration step is needed
when managed interop declarations or the generator change.

The in-tree [`corerun.proj`](../../hosts/corerun/wasm/corerun.proj) and
[`browserhost.proj`](../../../native/corehost/browserhost/browserhost.proj) projects run
crossgen2 in `--generate-portable-callhelpers` mode over the managed framework assemblies,
including System.Private.CoreLib, from the matching runtime and libraries build.
They use the same generator and compilation targets as application relinks:
[`BrowserWasmApp.CoreCLR.targets`](../../../wasm/browser/build/BrowserWasmApp.CoreCLR.targets)
and [`WasiApp.CoreCLR.targets`](../../../wasm/wasi/build/WasiApp.CoreCLR.targets).
Runtime tests that link a private corerun supply helpers generated over the framework and
test assemblies instead. The shipping WASI host is always relinked per application.

CoreLib's library-build ILLink pass runs before the host scans it. The Browser Production host reuses the
original CoreLib compilation and runs ILLink with the Production feature switches
(`EventSource.IsSupported` and `MetadataUpdater.IsSupported` disabled) before
generating call helpers. Guarding references to `NativeRuntimeEventSource` with
`EventSource.IsSupported` lets ILLink remove the provider along with its QCalls.
The same switch stubs private `EventSource` methods that otherwise keep
EventPipe metadata, manifest generation, and TraceLogging serialization alive
through reflection. The Production-only substitutions also disable the managed
assembly-load activity callbacks' implementation because that prelink omits
native binder tracing. Other builds can still track assembly loads when managed
EventSource is disabled.
The runtime pack carries the trimmed CoreLib as a separate Production publish input
under `data/native-flavors/production`; it does not replace the shared CoreLib.

The generator lives in
[`ILCompiler.ReadyToRun/PortableCallHelpers`](../../tools/aot/ILCompiler.ReadyToRun/PortableCallHelpers)
so it can use crossgen2's type system to compute the wasm ABI layout of structs crossing
the managed/native boundary. Each invocation emits a single relocatable WebAssembly object,
`callhelpers.o`, that the relinks link directly. It contains the P/Invoke and QCall resolvers,
the native-to-interpreter callback wrappers, the interpreter-to-native thunks, and the
WasmImportLinkage import table.

The object and `callhelpers-generator.rsp` are written under the host's
intermediate output directory in `artifacts/obj/corerun/` or `artifacts/obj/browserhost/`.
The response file records the exact generator invocation for diagnosing unexpected entries.

## The WasmImportLinkage import table

`callhelpers.o` holds the P/Invoke entries for methods marked `WasmImportLinkage`.
Its imports use the `DllImport` module and entrypoint names and the compiler's native WASM ABI
lowering. The object defines `g_WasmPInvokeImports`, an array of three-pointer records
`(module name, entrypoint name, imported function)` terminated by a record with a null module.
String pointers use memory-address relocations and function pointers use table-index relocations.
Duplicate module/entrypoint pairs share a record; incompatible signatures are diagnosed and omitted.

CoreCLR consults this table only for attributed P/Invokes. The reference is weak, so a runtime
linked without the table skips the lookup and retains its existing P/Invoke resolution.
The host must supply each imported module/name when instantiating the runtime's WASM module;
the table does not load other modules or register JavaScript imports.

The object is a fixed generator output, so deleting it causes an incremental relink to
regenerate it. When no supported imports exist, the object defines no import table.

## The shared QCall/FCall table

`callhelpers.o` contains an entrypoint table for the scanned P/Invokes, as well as
all [QCalls and fixed-address FCalls in System.Private.CoreLib](../../../../docs/design/coreclr/botr/corelib.md#Calling-from-managed-to-native-code).
A few specialized FCalls have separate internal runtime implementations that are not
included in this table. QCalls and FCalls are discovered by scanning the members of
System.Private.CoreLib.

## The P/Invoke module list

The framework native libraries linked statically are declared in
[`eng/wasm/WasmPInvokeModules.props`](../../../../eng/wasm/WasmPInvokeModules.props).
The host relinks, runtime tests, and application SDK targets all consume this canonical list.
Adding a module requires updating the props file; the next host relink regenerates the tables.
A module missing from the list surfaces as a `DllNotFoundException` at run time.

## Building the hosts

Build the runtime, libraries, and host subsets for the desired target and configuration.
The `libs.pretest` subset links corerun and, on browser, browserhost after their inputs
are available. For example, from the repository root:

**Windows:**
```cmd
.\build.cmd clr+libs+host -os browser -c Release
.\build.cmd clr+libs+host -os wasi -c Release
```

**Linux/macOS:**
```bash
./build.sh clr+libs+host -os browser -c Release
./build.sh clr+libs+host -os wasi -c Release
```

The browser and WASI CoreCLR CI build legs also run when the framework interop inputs
change, exercising generation and compilation as part of the host link.
