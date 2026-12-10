# CoreCLR on iOS/tvOS

This documentation outlines developer workflows for CoreCLR on iOS/tvOS platforms.

## Table of Contents

- [Building CoreCLR for iOS/tvOS](#building-coreclr-for-iostvos)
  - [macOS](#macos)
    - [Prerequisites](#prerequisites)
    - [Building the runtime, libraries and tools](#building-the-runtime-libraries-and-tools)
- [Building and running a sample app](#building-and-running-a-sample-app)
  - [Building HelloiOS sample](#building-helloios-sample)
  - [Running HelloiOS sample](#running-helloios-sample)
- [Building and running tests](#building-and-running-tests)
- [Debugging the runtime and the sample app](#debugging-the-runtime-and-the-sample-app)
  - [Steps](#steps)
- [Tracing with EventPipe](#tracing-with-eventpipe)
- [See also](#see-also)
- [Troubleshooting](#troubleshooting)

## Building CoreCLR for iOS/tvOS

Supported host systems for building CoreCLR for iOS/tvOS:
- [macOS](#macos) ✔

Supported target platforms:
- iOS Simulator ✔
- tvOS Simulator ✔
- Mac Catalyst ✔
- iOS Device ✔
- tvOS Device ✔

Supported target architectures:
- x64 ✔
- arm64 ✔

Supported execution modes:
- Interpreter ✔
- ReadyToRun (R2R) ✔

### macOS

#### Prerequisites

- macOS with Xcode installed
- iPhone SDK enabled in Xcode installation
- Build requirements are the same as for building native CoreCLR on macOS
- Xcode command line tools installed:
  ```bash
  xcode-select --install
  ```

> [!NOTE]
> Make sure you have accepted the Xcode license agreement:
> ```bash
> sudo xcodebuild -license accept
> ```

#### Building the runtime, libraries and tools

To build CoreCLR runtime, libraries and tools, run the following command from `<repo-root>`:

```bash
./build.sh clr+clr.runtime+libs+packs -os <ios|iossimulator|tvos|tvossimulator|maccatalyst> -arch arm64 -cross -c <Release|Debug>
```

> [!NOTE]
> The runtime packages will be located at: `<repo-root>/artifacts/packages/<configuration>/Shipping/`

## Building and running a sample app

To demonstrate building and running an iOS application with CoreCLR, we will use the [HelloiOS sample app](../../../../src/samples/AppleMobile/CoreCLR/Program.csproj).

A prerequisite for building and running samples locally is to have CoreCLR successfully built for the desired iOS platform.

### Building HelloiOS sample

To build `HelloiOS`, run the following command from `<repo-root>`:

```bash
./dotnet.sh build src/samples/AppleMobile/CoreCLR/Program.csproj -c <Release|Debug> /p:TargetOS=<ios|iossimulator|tvossimulator|maccatalyst> /p:TargetArchitecture=arm64
```

On successful execution, the command will output the iOS app bundle.

### Running HelloiOS sample

To run the sample, run the following command from `<repo-root>`:

```bash
./dotnet.sh publish src/samples/AppleMobile/CoreCLR/Program.csproj -c <Release|Debug> /p:TargetOS=<ios|iossimulator|tvossimulator|maccatalyst> /p:TargetArchitecture=arm64 /p:DeployAndRun=true
```

The command also produces an Xcode project that can be opened for debugging:

```bash
open ./src/samples/AppleMobile/CoreCLR/bin/<ios|iossimulator|tvossimulator|maccatalyst>-arm64/Bundle/HelloiOS/HelloiOS.xcodeproj
```

> [!NOTE]
> Make sure you have a simulator available. You can list available simulators with:
> ```bash
> xcrun simctl list devices
> ```

## Building and running tests

To build the runtime tests for iOS with CoreCLR, run the following command from `<repo-root>`:

```bash
./src/tests/build.sh -os <ios|iossimulator|tvossimulator|maccatalyst> -arch arm64 <Release|Debug>
```

## Debugging the runtime and the sample app

Native debugging is supported through Xcode. You can debug both the managed portion of the sample app and the native CoreCLR runtime.

### Steps

1. Build the runtime and `HelloiOS` sample app.
2. Open the generated Xcode project:
   ```bash
   open ./src/samples/AppleMobile/CoreCLR/bin/<target>/Bundle/HelloiOS/HelloiOS.xcodeproj
   ```
3. In Xcode, set breakpoints in the native CoreCLR code or managed code as needed.
4. Run the app in the iOS Simulator from Xcode to start debugging.
5. Use Xcode's debugging tools to inspect variables, call stacks, and step through code.

> [!NOTE]
> For debugging native CoreCLR code, you may need to build with debug symbols.

## Tracing with EventPipe

CoreCLR on iOS/tvOS uses TCP/IP for the diagnostic server, because the app's sandbox prevents diagnostic tools from connecting through the local IPC channels they use on desktop. [`dotnet-dsrouter`](https://learn.microsoft.com/dotnet/core/diagnostics/dotnet-dsrouter) runs on the development machine and bridges the tools' local IPC channel to the runtime's TCP connection. Mac Catalyst apps run locally and can use regular diagnostic ports without the router.

Install the tools:

```bash
dotnet tool install -g dotnet-dsrouter
dotnet tool install -g dotnet-trace
dotnet tool install -g dotnet-counters
```

The runtime reads `DOTNET_DiagnosticPorts` at startup. `AppleAppBuilder` embeds its `DiagnosticPorts` property into the app as that environment variable. The property is only supported with the CoreCLR runtime, not NativeAOT:

```bash
./dotnet.sh publish src/samples/AppleMobile/CoreCLR/Program.csproj -c Debug /p:TargetOS=iossimulator /p:TargetArchitecture=arm64 /p:DeployAndRun=true '/p:DiagnosticPorts="127.0.0.1:9000,suspend,listen"'
```

- `suspend` makes the runtime wait at startup until a tool connects, which is needed to trace startup. Use `nosuspend` to start normally.
- `listen` makes the runtime listen on the address. Without it, the runtime connects to the address instead.
- The simulator shares the development machine's loopback interface. On a device attached over USB, the runtime must listen on loopback and `dotnet-dsrouter` must forward the port over usbmux.
- Managed `EventSource` events require `EventSourceSupport=true` when the app is trimmed; native runtime providers don't.

Start `dotnet-dsrouter` with a profile. The profile prints the matching `DOTNET_DiagnosticPorts` values:

```bash
dotnet-dsrouter ios-sim -i   # simulator
dotnet-dsrouter ios -i       # device attached over USB
```

Then connect a tool through the router's process ID:

```bash
dotnet-trace collect -p <dotnet-dsrouter pid>
dotnet-counters monitor -p <dotnet-dsrouter pid>
```

If the profiles don't fit, run the router in an explicit mode. For a runtime started with `listen`, use `server-client`; add `--forward-port iOS` for a device:

```bash
dotnet-dsrouter server-client -ipcs ~/myport -tcpc 127.0.0.1:9000 --forward-port iOS &
dotnet-trace collect --diagnostic-port ~/myport,connect
```

> [!WARNING]
> Diagnostic TCP connections are unauthenticated and unencrypted. Bind only to loopback interfaces, and don't ship apps with diagnostic ports configured.

## See also

- [Building CoreCLR on macOS](README.md)
