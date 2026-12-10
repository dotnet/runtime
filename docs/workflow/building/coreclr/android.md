# CoreCLR on Android

This documentation outlines developer workflows for CoreCLR on Android platforms.

## Table of Contents

- [Prerequisite](#prerequisite)
- [Building CoreCLR for Android](#building-coreclr-for-android)
  - [MacOS and Linux](#macos-and-linux)
    - [Requirements](#requirements)
    - [Building the runtime, libraries and tools](#building-the-runtime-libraries-and-tools)
  - [Windows + WSL2](#windows--wsl2)
    - [Windows requirements](#windows-requirements)
    - [WSL requirements](#wsl-requirements)
    - [Building the runtime, libraries and tools](#building-the-runtime-libraries-and-tools-1)
- [Building and running a sample app](#building-and-running-a-sample-app)
  - [Building HelloAndroid sample](#building-helloandroid-sample)
  - [Running HelloAndroid sample on an emulator](#running-helloandroid-sample-on-an-emulator)
    - [WSL2](#wsl2)
- [Building and running tests on an emulator](#building-and-running-tests-on-an-emulator)
- [Debugging the runtime and the sample app](#debugging-the-runtime-and-the-sample-app)
- [Tracing with EventPipe](#tracing-with-eventpipe)
- [See also](#see-also)
- [Troubleshooting](#troubleshooting)
  - [Android samples or functional tests fail to build](#android-samples-or-functional-tests-fail-to-build)
    - [java.lang.NullPointerException: Cannot invoke String.length()](#javalangnullpointerexception-cannot-invoke-stringlength)

## Building CoreCLR for Android

Supported host systems for building CoreCLR for Android:
- [MacOS](./android.md#macos-and-linux) ✔
- [Linux](./android.md#macos-and-linux) ✔
- [Windows](./android.md#windows) ❌ (only through WSL)

Supported target architectures:
- x86 ❌
- x64 ✔
- arm ❌
- arm64 ✔

### MacOS and Linux

#### Prerequisites

- Download and install [OpenJDK 23](https://openjdk.org/projects/jdk/23/)
- Download and install [Android Studio](https://developer.android.com/studio/install) and the following:
  - Android SDK (minimum supported API level is 24)
  - Android NDK r27c

> [!NOTE]
> Prerequisites can also be downloaded and installed manually:
> - An automated script as described in [Testing Libraries on Android](../../testing/libraries/testing-android.md#using-a-terminal)
> - Downloading the archives:
>   - Android SDK - Download [command-line tools](https://developer.android.com/studio#command-line-tools-only) and use `sdkmanager` to download the SDK.
>   - Android NDK - Download [NDK](https://developer.android.com/ndk/downloads)

Set the following environment variables:
  - `export ANDROID_SDK_ROOT=<full-path-to-android-sdk>`
  - `export ANDROID_NDK_ROOT=<full-path-to-android-ndk>`

#### Building the runtime, libraries and tools

To build CoreCLR runtime, libraries and tools for local development, run the following command from `<repo-root>`:

```
./build.sh clr.runtime+clr.alljits+clr.corelib+clr.nativecorelib+clr.tools+clr.packages+libs -os android -arch <x64|arm64> -c <Debug|Release>
```

To build CoreCLR runtime NuGet packages, run the following command from `<repo-root>`:

```
./build.sh clr.runtime+clr.alljits+clr.corelib+clr.nativecorelib+clr.tools+clr.packages+libs+host+packs -os android -arch <x64|arm64> -c <Debug|Release>
```

> [!NOTE]
> The runtime packages will be located at: `<repo-root>/artifacts/packages/<configuration>/Shipping/`

> [!NOTE]
> The static CoreCLR runtime for static linking (`libcoreclr_static.a`) is available in inner build artifacts but is not yet shipped in NuGet packages.

### Windows + WSL2

Building on Windows is not directly supported yet. However it is possible to use WSL2 for this purpose.

#### Windows prerequisites

- Download and install [Android Studio](https://developer.android.com/studio/install)
- Enable [long paths](../../requirements/windows-requirements.md#enable-long-paths)

#### WSL prerequisites

1. Follow [linux-requirements.md](../../requirements/linux-requirements.md).
2. Install OpenJDK, Android SDK and Android NDK in as described in [Linux prerequisites](#prerequisites). There is a convenient automated script, but it can also be done manually by downloading the archives or using Android Studio.
- In case of Android Studio:
    - Make sure WSL is updated: from Windows host, `wsl --update`
    - [Enabled systemd](https://devblogs.microsoft.com/commandline/systemd-support-is-now-available-in-wsl/#set-the-systemd-flag-set-in-your-wsl-distro-settings)
    - `sudo snap install android-studio --classic`
- For Ubuntu, OpenJDK 21 is sufficient:

```
apt install openjdk-21-jdk
```

3. Set the following environment variables:
    - `export ANDROID_SDK_ROOT=<full-path-to-android-sdk>`
    - `export ANDROID_NDK_ROOT=<full-path-to-android-ndk>`

#### Building the runtime, libraries and tools

To build CoreCLR runtime, libraries and tools, run the following command from `<repo-root>`:

```
./build.sh clr.runtime+clr.alljits+clr.corelib+clr.nativecorelib+clr.tools+clr.packages+libs -os android -arch <x64|arm64> -c <Debug|Release>
```

## Building and running a sample app

To demonstrate building and running an Android application with CoreCLR, we will use the [HelloAndroid sample app](../../../../src/samples/Android/AndroidSampleApp.csproj).

A prerequisite for building and running samples locally is to have CoreCLR successfully built for desired Android platform.

### Building HelloAndroid sample

To build `HelloAndroid`, run the following command from `<repo_root>`:

```
make BUILD_CONFIG=<Debug|Release> TARGET_ARCH=<x64|arm64> DEPLOY_AND_RUN=false run -C src/samples/Android
```

On successful execution, the command will output the `HelloAndroid.apk` at:
```
<repo-root>artifacts/bin/AndroidSampleApp/<x64|arm64>/<Debug|Release>/android-<x64|arm64>/Bundle/bin/HelloAndroid.apk
```

### Running HelloAndroid sample on an emulator

To run the sample on an emulator, the emulator first needs to be up and running.

Creating an emulator (ADV - Android Virtual Device) can be achieved through [Android Studio - Device Manager](https://developer.android.com/studio/run/managing-avds).

After its creation, the emulator needs to be booted up and running, so that we can run the `HelloAndroid` sample on it via:
```
make BUILD_CONFIG=<Debug|Release> TARGET_ARCH=<x64|arm64> DEPLOY_AND_RUN=true run -C src/samples/Android
```


> [!NOTE]
> Emulators can be also started from the terminal via:
> ```
> $ANDROID_SDK_ROOT/emulator/emulator -avd <emulator-name>
> ```

#### WSL2

The app can be run on an emulator running on the Windows host.
1. Install Android Studio on the Windows host (same versions as in [prerequisites](#prerequisite))
2. In Windows, create and start an emulator
3. In WSL, swap the `adb` from the Android SDK in WSL2 with that from Windows
    - `mv $ANDROID_SDK_ROOT/platform-tools/adb $ANDROID_SDK_ROOT/platform-tools/adb-orig`
    - `ln -s /mnt/<path-to-sdk-on-host>/platform-tools/adb.exe $ANDROID_SDK_ROOT/platform-tools/adb`
    - On Windows host, you can find the SDK location in Android Studio's SDK Manager.
4. In WSL, Make xharness use the `adb` corresponding to the Windows host:
    - `export ADB_EXE_PATH=$ANDROID_SDK_ROOT/platform-tools/adb`
5. In WSL, run the `make` command as [above](#running-helloandroid-sample-on-an-emulator)

## Building and running tests on an emulator

To demonstrate building and running tests on CoreCLR Android, we will use the [Android.Device_Emulator.JIT.Test](../../../../src/tests/FunctionalTests/Android/Device_Emulator/JIT/Android.Device_Emulator.JIT.Test.csproj) test project.

To build and run the test on Android with CoreCLR, run the following command from `<repo_root>`:

```
./dotnet.sh build -c <Debug|Release> src/tests/FunctionalTests/Android/Device_Emulator/JIT/Android.Device_Emulator.JIT.Test.csproj /p:TargetOS=android /p:TargetArchitecture=<x64|arm64> /t:Test
```

> [!NOTE]
> Similarly to the `HelloAndroid` sample, the emulator needs to be up and running.

### Testing in a container

The `runtime-androidemulator` pipeline has an opt-in `runAndroidContainerTests`
parameter for API 29 parity validation. API-specific pipeline definitions use
the same lane for APIs 24, 29, 31 and 35. The lane builds CoreCLR, the full
CoreCLR inner-loop runtime test suite and the library test archives once, and
separately builds the NativeAOT runtime tests and NativeAOT library tests. Each
payload is submitted through its normal Helix path to both the matching legacy
queue and the KVM-enabled container queue. Library submission uses the normal
inner-loop test scope, including networking, IO and globalization rather than
only Numerics. On the container queue each work item starts its own container
and emulator; the legacy queue retains its host-managed emulator. The default
emulator and device jobs are unchanged.

Helix job names identify the destination queue; library runs also use the
`CoreCLR_Release_API<level>_Parity_Libraries` and
`NativeAOT_Release_API<level>_Parity_Libraries` prefixes/suffixes. Compare individual
test identities and outcomes, skipped tests, work-item failures and durations
across the two queues. A green run alone does not establish parity, and
test-result comparison is not automated by this pipeline.

On a pull request, an authorized collaborator can request API 29 using the
default container definition or request a specific API level:

```
/azp run runtime-androidemulator-container
/azp run runtime-androidemulator-container-24
/azp run runtime-androidemulator-container-29
/azp run runtime-androidemulator-container-31
/azp run runtime-androidemulator-container-35
```

Azure Pipelines comment triggers select a pipeline by name but do not accept
YAML parameters, so the API level is part of the transition pipeline name.
The default container definition selects API 29. Each API level uses its
published Ubuntu 26.04 image pinned to an immutable digest.

The container image supplies the Android SDK, system image and AVD.
`eng/testing/Android/start-emulator.sh` and `stop-emulator.sh` own the work-item
emulator lifecycle. Both libraries and CoreCLR Helix submissions import
`eng/testing/Android/helix.targets` to include these scripts for Android container
queues; legacy queues and Windows device queues do not receive the hooks.

The container host must provide `/dev/kvm` and read/write access for the container
user. The scripts verify access without changing the host or device permissions.
They do not enable root access or core-dump collection inside Android.

## Debugging the runtime and the sample app

See [Debugging CoreCLR on Android](../../debugging/android-debugging.md) for native debugging with
Android Studio and a locally built runtime.

## Tracing with EventPipe

CoreCLR on Android uses TCP/IP for the diagnostic server, because the app's sandbox prevents diagnostic tools from connecting through the local IPC channels they use on desktop. [`dotnet-dsrouter`](https://learn.microsoft.com/dotnet/core/diagnostics/dotnet-dsrouter) runs on the development machine and bridges the tools' local IPC channel to the runtime's TCP connection.

Install the tools:

```
dotnet tool install -g dotnet-dsrouter
dotnet tool install -g dotnet-trace
dotnet tool install -g dotnet-counters
```

The runtime reads `DOTNET_DiagnosticPorts` at startup. `AndroidAppBuilder` embeds its `DiagnosticPorts` property into the app as that environment variable; the `HelloAndroid` sample passes the Makefile's `DIAGNOSTIC_PORTS` variable through to it:

```
make BUILD_CONFIG=Debug TARGET_ARCH=<x64|arm64> DIAGNOSTIC_PORTS=10.0.2.2:9000,suspend run -C src/samples/Android
```

- `suspend` makes the runtime wait at startup until a tool connects, which is needed to trace startup. Use `nosuspend` to start normally.
- By default the runtime connects to the given address. Add `listen` to make the runtime listen on it instead, for example `127.0.0.1:9000,suspend,listen`.
- On an emulator, `10.0.2.2` reaches the development machine's loopback interface. On a device attached over USB, use `127.0.0.1` together with port forwarding (see below).
- Managed `EventSource` events require `EventSourceSupport=true` when the app is trimmed; native runtime providers don't.

Start `dotnet-dsrouter` with a profile before launching the app. The profile prints the matching `DOTNET_DiagnosticPorts` values:

```
dotnet-dsrouter android-emu -i   # emulator
dotnet-dsrouter android -i       # device attached over USB
```

Then connect a tool through the router's process ID:

```
dotnet-trace collect -p <dotnet-dsrouter pid>
dotnet-counters monitor -p <dotnet-dsrouter pid>
```

If the profiles don't fit, run the router in an explicit mode. `server-server` accepts the runtime's TCP connection and the tool's IPC connection; `server-client` connects to a runtime started with `listen`. `--forward-port Android` runs the needed `adb forward` or `adb reverse` command, so `127.0.0.1` also works on devices; `dotnet-dsrouter` finds `adb` through `PATH` or `ANDROID_SDK_ROOT`. Restart the router if `adb`, the emulator or the device restarts.

```
dotnet-dsrouter server-server -ipcs ~/myport -tcps 127.0.0.1:9000 --forward-port Android &
dotnet-trace collect --diagnostic-port ~/myport,connect
```

> [!WARNING]
> Diagnostic TCP connections are unauthenticated and unencrypted. Bind only to loopback interfaces, and don't ship apps with diagnostic ports configured.

The [.NET for Android tracing guide](https://github.com/dotnet/android/blob/main/Documentation/guides/tracing.md) covers the same workflow for apps built with the Android SDK.

## Troubleshooting

### Android samples or functional tests fail to build

#### java.lang.NullPointerException: Cannot invoke String.length()

If multiple JDKs are installed on your system, you may encounter the following error:

```
`eng/testing/Android/AndroidBuild.targets: error MSB4018: java.lang.NullPointerException: Cannot invoke String.length() because <parameter1> is null
```

when building the Android samples or functional tests.

To resolve this:
1. Remove older JDK versions
2. Install [OpenJDK 23](https://openjdk.org/projects/jdk/23/)
3. Make sure OpenJDK 23 binaries are added to the path.
  - On Unix system this can be verifed via:
  ```
  $> java -version
  openjdk version "23.0.1" 2024-10-15
  OpenJDK Runtime Environment Homebrew (build 23.0.1)
  OpenJDK 64-Bit Server VM Homebrew (build 23.0.1, mixed mode, sharing)
  ```
