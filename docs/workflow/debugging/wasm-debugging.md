# WebAssembly Debugging

This document provides debugging instructions for browser WebAssembly applications and tests.

## Debug with VS Code

Add an attach configuration to `.vscode/launch.json`:

```json
{
    "name": "WASM Attach",
    "request": "attach",
    "type": "chrome",
    "address": "localhost",
    "port": <PROXY_PORT>
}
```

Replace `<PROXY_PORT>` with the debug proxy port printed by the application.

1. Place an initial breakpoint in `WasmTestRunner.cs` or the application's entry point.
2. Start the application with debugger support enabled.
3. Launch the VS Code attach configuration.
4. Set additional breakpoints and continue execution.

## Debug with Chrome DevTools

Open `chrome://inspect/#devices`, select **Configure**, and add the debug proxy address printed by
the application. When the target appears, select **Inspect**.

In the **Sources** tab, use the `file://` tree to browse managed source files. Source files can take
time to load, so an effective workflow is:

1. Run once to discover and set an early breakpoint.
2. Restart the application.
3. Set the remaining breakpoints while execution is stopped.
4. Resume execution.

## Starting Chrome with remote debugging

Close other Chrome instances and start Chrome with a remote debugging port:

```bash
chrome --remote-debugging-port=9222 <APP_URL>
```

Replace `<APP_URL>` with the application URL printed by the test or development server.

## Debug library tests

Run the selected browser library test with debugger support. For example:

```bash
dotnet run -r browser-wasm -c Debug \
  --project src/libraries/System.Collections/tests/System.Collections.Tests.csproj \
  --debug --host browser -p:DebuggerSupport=true
```

The output includes the debug proxy and application URLs:

```text
Debug proxy for chrome now listening on http://127.0.0.1:58346/. And expecting chrome at http://localhost:9222/
App url: http://127.0.0.1:9000/index.html?arg=--debug&arg=--run&arg=WasmTestRunner.dll&arg=System.Collections.Concurrent.Tests.dll
```

Start Chrome with the application URL, then attach VS Code or Chrome DevTools using the proxy port.
Tests wait only until a debugger attaches. Set an early breakpoint before attaching if more setup time
is needed.

## Debug native code

Install Chrome's **C/C++ DevTools Support (DWARF)** extension and build with native symbols:

```xml
<PropertyGroup>
  <WasmNativeDebugSymbols>true</WasmNativeDebugSymbols>
  <WasmNativeStrip>false</WasmNativeStrip>
</PropertyGroup>
```

The extension enables stepping through C/C++ code, setting native breakpoints, and inspecting
WebAssembly linear memory.

## Troubleshooting

### Files don't appear in DevTools

- Wait for source files to finish loading.
- Refresh the DevTools window.
- Ensure the build includes debug symbols.

### Breakpoints aren't hit

- Verify the proxy port matches the attach configuration.
- Check that Chrome was started with remote debugging enabled.
- Verify the breakpoint is in code that executes.

### Connection failures

- Check that a firewall isn't blocking the proxy port.
- Verify the debug proxy is still running.
- Restart the application, browser, and debug proxy.

## References

- [Testing libraries on WebAssembly](../testing/libraries/testing-wasm.md)
- [Debugging libraries with Visual Studio Code](libraries/debugging-vscode.md)
- [WebAssembly documentation index](../wasm-documentation.md)
