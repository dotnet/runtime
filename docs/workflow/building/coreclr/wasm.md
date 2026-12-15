# Building CoreCLR for WebAssembly

This guide provides instructions for building, running, and debugging CoreCLR on WebAssembly (WASM). This is experimental support and is currently under active development.

## Table of Contents

- [Prerequisites](#prerequisites)
- [Building CoreCLR for WebAssembly](#building-coreclr-for-webassembly)
  - [Building the threaded Browser interpreter](#building-the-threaded-browser-interpreter)
- [Testing the Runtime](#testing-the-runtime)
- [Debugging](#debugging)
  - [Chrome DevTools with DWARF Support](#chrome-devtools-with-dwarf-support)
  - [VS Code WebAssembly Debugging](#vs-code-webassembly-debugging)

## Prerequisites

Make sure you've prepared your environment and installed all the requirements for your platform. If not, follow this [link](/docs/workflow/README.md#introduction) for the corresponding instructions.

## Building CoreCLR for WebAssembly

To build the CoreCLR runtime for WebAssembly, use the following command from the repository root:

**Linux/macOS:**
```bash
./build.sh -os browser -c Debug -subset clr+libs
```

**Windows:**
```cmd
.\build.cmd -os browser -c Debug -subset clr+libs
```

This command will:
- Install the Emscripten SDK (emsdk) automatically, into a shared cache under the main checkout
- Build the CoreCLR runtime for WebAssembly
- Build the required libraries

**Note:** The first build may take longer as it downloads and sets up the Emscripten toolchain.

### Building the threaded Browser interpreter

The default Browser runtime remains single-threaded. To build the experimental
threaded interpreter, use a separate worktree so the two builds do not overwrite
native and managed intermediates:

```cmd
.\build.cmd -os browser -subset clr+libs+host -c Release -rc Checked /p:RuntimeFlavor=CoreCLR /p:WasmEnableThreads=true
```

The threaded pack is `Microsoft.NETCore.App.Runtime.multithread.browser-wasm`.
It uses the same `browser-wasm` RID as the default pack. Use a local SDK with the
matching workload manifest and a NuGet source containing both the runtime pack
and its matching `Microsoft.NET.Sdk.WebAssembly.Pack`. The SDK pack converts
assemblies to WebCIL wrappers that can import shared memory. Set
`WasmEnableThreads` to `true` in the app project before restoring. This selects
the threaded pack for both the prebuilt host and native relinking.

Serve the app with `Cross-Origin-Opener-Policy: same-origin` and
`Cross-Origin-Embedder-Policy: require-corp` so `crossOriginIsolated` is true.
The loader prestarts Emscripten pthread workers before initializing the runtime.
Use `dotnet.withConfig({ pthreadPoolInitialSize: 8 })` to size the pool for the
app's peak concurrent threads, including runtime threads. A thread can start
only while the browser main thread returns to its event loop, so a pool that is
exhausted while the main thread waits for a synchronous `[JSExport]` hangs.

Managed code never runs on the browser main thread. The runtime initializes and
runs `Main` on a dedicated main managed thread, and `runMain()` resolves when it
completes. JavaScript objects live on the browser main thread: `[JSImport]`
calls and JavaScript function proxies from any managed thread are dispatched to
it and wait for the result. Synchronous `[JSExport]` methods and C# delegates
called from JavaScript run on the main managed thread while the browser main
thread spins, so a blocking wait on the main managed thread freezes the page.
Promise completions run on a dedicated completion thread.

The threaded pack runs IL through the interpreter. ReadyToRun and `JSWebWorker`
are not supported in this configuration. Browser diagnostic ports
(`DOTNET_DiagnosticPorts`) are also not supported. Apps with
`EventSourceSupport=true` can still receive runtime events through an
in-process `EventListener`. The runtime uses
blocking workstation GC and does not support cancellation via
`ControlledExecution.Run`. Calls with a noncancellable token are still
supported. The shared Browser reference pack still describes the default,
single-threaded configuration; use
`RuntimeFeature.IsMultithreadingSupported` to guard optional managed threading.

For threaded runtime tests, the Node.js `corerun` host runs managed startup on
a pthread so Node can reclaim retired workers during synchronous tests.

## Testing the Runtime

### Browser Testing (Recommended)

To enable the browser workflow, pass `/p:CoreRunInBrowser=true` when building the `libs.pretest` subset.

To create the virtual file system, first build `clr+libs` as described above, then copy the libraries (see Console Testing details below) and `HelloWorld.dll` into `./artifacts/bin/coreclr/browser.wasm.Debug/IL`. Link the browser `corerun` with `-subset libs.pretest /p:CoreRunInBrowser=true`. Re-run `libs.pretest` with that property whenever you add or update files under `IL`.

The browser populates the virtual file system from `corerun.data`, which contains the entire `IL` directory, including files the app does not use. To shrink `corerun.data`, remove unneeded files such as XML documentation from `IL` before relinking.

Runtime tests that link their own native code check the effective linker settings on every build. Changing only those settings relinks the test's host without regenerating its managed-to-native call helpers.

If you don't have `dotnet-serve` installed, you can install it as a global .NET tool with:

```bash
dotnet tool install --global dotnet-serve
```

**Linux/macOS:**
```bash
dotnet-serve --directory "artifacts/bin/coreclr/browser.wasm.Debug"
```

**Windows:**
```cmd
dotnet-serve --directory "artifacts\bin\coreclr\browser.wasm.Debug"
```

This will start a local HTTP server and you can open the provided URL in your browser. The entry point is the corerun.html file. If you don't see corerun.html, you didn't pass `/p:CoreRunInBrowser=true` when building.

### Console Testing

You can also run the runtime directly in Node.js:
In script below please replace `/path/to/runtime/` by a **absolute unix path** to the actual runtime repo (even on Windows).

```bash
cp ./artifacts/bin/microsoft.netcore.app.runtime.browser-wasm/Debug/runtimes/browser-wasm/lib/net12.0/*.dll ./artifacts/bin/coreclr/browser.wasm.Debug/IL
cp helloworld.dll ./artifacts/bin/coreclr/browser.wasm.Debug/IL
cd ./artifacts/bin/coreclr/browser.wasm.Debug/
node --experimental-wasm-exnref ./corerun.js -c /path/to/runtime/artifacts/bin/coreclr/browser.wasm.Debug/IL /path/to/runtime/artifacts/bin/coreclr/browser.wasm.Debug/IL/helloworld.dll
```

### Console Testing with corehost

You can also run the corehost directly in Node.js:

```bash
cp ./artifacts/bin/microsoft.netcore.app.runtime.browser-wasm/Debug/runtimes/browser-wasm/lib/net12.0/*.dll ./artifacts/bin/coreclr/browser.wasm.Debug/corehost
cp helloworld.dll ./artifacts/bin/coreclr/browser.wasm.Debug/corehost
cd ./artifacts/bin/coreclr/browser.wasm.Debug/corehost
node --experimental-wasm-exnref ./main.mjs
```

## Debugging

### Chrome DevTools with DWARF Support

For debugging CoreCLR WebAssembly code, the recommended approach is using Chrome browser with the **C/C++ DevTools Support (DWARF)** extension:

1. **Install the Chrome extension:**
   - [C/C++ DevTools Support (DWARF)](https://goo.gle/wasm-debugging-extension)

2. **Open Chrome DevTools** (F12) while running your WebAssembly application

3. **Set breakpoints** in the Sources tab:
   - Navigate to the WebAssembly modules
   - You can step through C code, set breakpoints, and inspect WebAssembly linear memory
   - The extension provides source-level debugging with DWARF debug information

**Note:** The debugging experience is not perfect but works most of the time. You can step through C code, set breakpoints, and inspect the WebAssembly linear memory.

### VS Code WebAssembly Debugging

VS Code, through Node.js, provides a good debugging option for WebAssembly CoreCLR:

1. **Install the VS Code extension (Optional):**
   - [WebAssembly Dwarf Debugging](https://marketplace.visualstudio.com/items?itemName=ms-vscode.wasm-dwarf-debugging)

2. **Create a launch.json configuration:**

In config below please replace `/path/to/runtime/` by a **absolute unix path** to the actual runtime repo (even on Windows).

   ```json
    {
        "version": "0.2.0",
        "configurations": [
            {
                "type": "node",
                "request": "launch",
                "name": "corerun",
                "skipFiles": [
                    "<node_internals>/**"
                ],
                "outputCapture": "std",
                "program": "corerun.js",
                "env": {
                    "CORE_ROOT":"/path/to/runtime/artifacts/bin/coreclr/browser.wasm.Debug/IL/"
                },
                "runtimeArgs": [
                    "--stack-trace-limit=1000"
                ],
                "args": [
                    "/path/to/runtime/artifacts/bin/coreclr/browser.wasm.Debug/IL/helloworld.dll"
                ],
                "cwd": "${workspaceFolder}/artifacts/bin/coreclr/browser.wasm.Debug/"
            },
            {
                "name": "browserhost",
                "type": "node",
                "request": "launch",
                "skipFiles": [
                    "<node_internals>/**"
                ],
                "runtimeArgs": [
                    "--stack-trace-limit=10000"
                ],
                "args": [
                    "HelloWorld.dll"
                ],
                "outputCapture": "std",
                "cwd": "${workspaceFolder}/artifacts/bin/coreclr/browser.wasm.Debug/corehost",
                "program": "main.mjs",
            }
        ]
    }
   ```

Note that for `corerun` path in the `args` and `CORE_ROOT` need to be **absolute path** on your host file system in **unix format** (even on Windows).

3. **Copy managed DLLs** `System.Runtime.dll` and `helloworld.dll` into `artifacts/bin/coreclr/browser.wasm.Debug/IL/`.

4. **Set breakpoints** in `corerun.js` in one of the `put_char` functions (the `stdout`/`stderr` implementation)

5. **Start debugging** and step through the WebAssembly code using the call stack

This approach allows you to debug the JavaScript host and step into WebAssembly code or into the C/C++ code if the Dwarf Debugging extension was installed.

6. to display `WCHAR *` strings in debugger watch window, cast it to `char16_t*` like `(char16_t*)pLoaderModule->m_fileName`
