# WebAssembly Native Debugging

Chrome can debug native WebAssembly code through DWARF symbols.

## Configure native debug symbols

Install Chrome's **C/C++ DevTools Support (DWARF)** extension and build with native symbols:

```xml
<PropertyGroup>
  <WasmNativeDebugSymbols>true</WasmNativeDebugSymbols>
  <WasmNativeStrip>false</WasmNativeStrip>
</PropertyGroup>
```

Open the application in Chrome and use the **Sources** tab to set native breakpoints, step through
C/C++ code, and inspect WebAssembly linear memory.

## Troubleshooting

### Native sources do not appear

- Verify the DWARF extension is installed and enabled.
- Ensure the build includes native debug symbols.
- Confirm `WasmNativeStrip` is disabled.
- Refresh the DevTools window after the application loads.

### Native breakpoints are not hit

- Verify the breakpoint is in code that executes.
- Rebuild the native runtime or relinked application after source changes.
- Confirm the browser loaded the newly built WebAssembly assets.

## References

- [Testing libraries on WebAssembly](../testing/libraries/testing-wasm.md)
- [Chrome WebAssembly debugging](https://developer.chrome.com/blog/wasm-debugging-2020/)
- [WebAssembly documentation index](../wasm-documentation.md)
