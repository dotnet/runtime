# Testing Libraries on WebAssembly

## Prerequisites

### Using JavaScript engines

In order to be able to run tests, the following JavaScript engines should be installed:
- V8
- JavaScriptCore
- SpiderMonkey

They can be installed as a part of [jsvu](https://github.com/GoogleChromeLabs/jsvu).

Please make sure that a JavaScript engine binary is available via command line,
e.g. for V8:
```bash
$ v8
V8 version 8.5.62
```

If you use `jsvu`, first add its location to PATH variable
e.g. for V8

```bash
PATH=/Users/<your_user>/.jsvu/:$PATH V8
```

### Using Browser Instance
It's possible to run tests in a browser instance:

#### Chrome
- An installation of [ChromeDriver - WebDriver for Chrome](https://chromedriver.chromium.org) is required.  Make sure to read [Downloads/Version Selection](https://chromedriver.chromium.org/downloads/version-selection) to setup a working installation of ChromeDriver.
- Include the [ChromeDriver - WebDriver for Chrome](https://chromedriver.chromium.org) location in your PATH environment.  Default is `/Users/<your_user>/.chromedriver`

```bash
PATH=/Users/<your_user>/.chromedriver:$PATH
```

#### Gecko / Firefox

- Requires gecko driver [Github repository of Mozilla](https://github.com/mozilla/geckodriver/releases)
- Include the [Github repository of Mozilla](https://github.com/mozilla/geckodriver/releases) location in your PATH environment.  Default is `/Users/<your_user>/.geckodriver`

```bash
PATH=/Users/<your_user>/.geckodriver:$PATH
```

## Building Libs and Tests for WebAssembly

Now we're ready to build everything for WebAssembly (for more details, please read [this document](../../building/libraries/webassembly-instructions.md#building-everything)):
```bash
./build.sh -os browser -c Release
```
and even run tests one by one for each library:
```
./build.sh libs.tests -test -os browser -c Release
```

### Running individual test suites using JavaScript engine
The following shows how to run tests for a specific library
```
./dotnet.sh build /t:Test src/libraries/System.AppContext/tests /p:TargetOS=browser /p:TargetArchitecture=wasm /p:Configuration=Release
```

### Running outer loop tests using JavaScript engine

To run all tests, including "outer loop" tests (which are typically slower and in some test suites less reliable, but which are more comprehensive):
```
./dotnet.sh build /t:Test src/libraries/System.AppContext/tests /p:TargetOS=browser /p:TargetArchitecture=wasm /p:Configuration=Release /p:Outerloop=true
```

### Running tests using different JavaScript engines
It's possible to set a JavaScript engine explicitly by adding `/p:JSEngine` property:

```
./dotnet.sh build /t:Test src/libraries/System.AppContext/tests /p:TargetOS=browser /p:TargetArchitecture=wasm /p:Configuration=Release /p:JSEngine=SpiderMonkey
```

At the moment supported values are:
- `V8`
- `JavaScriptCore`
- `SpiderMonkey`

By default, `V8` engine is used.

### Running individual test suites using Browser instance

The following shows how to run tests for a specific library

- CLI
    ```
    XHARNESS_COMMAND=test-browser ./dotnet.sh build /t:Test src/libraries/System.AppContext/tests /p:TargetOS=browser /p:TargetArchitecture=wasm /p:Configuration=Release
    ```
- Makefile target `run-browser-tests-<test>`
    ```
    make -C src/wasm/ run-browser-tests-System.AppContext
    ```

### Passing arguments to xharness

- `$(WasmXHarnessArgsCli)` - xharness command arguments

    Example: `WasmXHarnessArgsCli="--set-web-server-http-env=DOTNET_TEST_WEBSOCKETHOST"` -> becomes `dotnet xharness wasm test --set-web-server-http-env=DOTNET_TEST_WEBSOCKETHOST`

- `$(WasmXHarnessRuntimeArgs)` - arguments and environment variables passed to the runtime and test application

    Example: `WasmXHarnessRuntimeArgs="--setenv=DOTNET_MODIFIABLE_ASSEMBLIES=debug"`

- `$(WasmTestAppArgs)` - arguments for the test app itself

### Running outer loop tests using Browser instance

To run all tests, including "outer loop" tests (which are typically slower and in some test suites less reliable, but which are more comprehensive):

- CLI
    ```
    XHARNESS_COMMAND=test-browser ./dotnet.sh build /t:Test src/libraries/System.AppContext/tests /p:TargetOS=browser /p:TargetArchitecture=wasm /p:Configuration=Release /p:Outerloop=true
    ```

- Makefile target `run-browser-tests-<test>`

    ```
    MSBUILD_ARGS=/p:OuterLoop=true make -C src/wasm/ run-browser-tests-System.AppContext
    ```

### Running tests using different Browsers
It's possible to set a Browser explicitly by adding `--browser=` command line argument to `XHARNESS_COMMAND`:

- CLI
    ```
    XHARNESS_COMMAND="test-browser --browser=safari" ./dotnet.sh build /t:Test src/libraries/System.AppContext/tests /p:TargetOS=browser /p:TargetArchitecture=wasm /p:Configuration=Release
    ```

- Makefile target `run-browser-tests-<test>`

    ```
    XHARNESS_BROWSER=firefox make -C src/wasm/ run-browser-tests-System.AppContext
    ```

At the moment supported values are:
- `chrome`
- `safari`
- `firefox`

By default, `chrome` browser is used.

### Running tests on Safari

On macOS, `/p:Scenario=WasmTestOnSafari` runs the tests in the system Safari through the system `safaridriver`. Nothing is downloaded, and XHarness can't use a custom browser path, browser arguments or headless mode with Safari. A logged-in graphical user session is required, and Safari windows will open during the run.

Enable Safari remote automation once per machine:

```bash
sudo safaridriver --enable
```

Then run a test suite:

```bash
./dotnet.sh build /t:Test src/libraries/System.Runtime/tests/System.IO.UnmanagedMemoryStream.Tests /p:TargetOS=browser /p:TargetArchitecture=wasm /p:Scenario=WasmTestOnSafari /p:EnableHotReloadInRuntimeConfigDevFile=false
```

The Hot Reload property disables SDK browser-tool initializers that aren't deployed by the standalone library-test runner in Debug builds.

Safari allows only one WebDriver session at a time, so the test runner serializes Safari runs on the machine with the `/tmp/wasmtestonsafari.lock` directory. If a killed run leaves the lock behind, delete it. Tests can check `PlatformDetection.IsSafari`.

The main `runtime` pipeline runs trimmed ReadyToRun smoke tests on Safari and Firefox on the same triggers: relevant PR changes and scheduled builds. Safari runs on macOS Arm64 Helix workers and is also available through the manual `runtime-wasm` and `runtime-wasm-libtests` pipelines. Add `/p:TestWasmReadyToRun=true /p:EnableAggressiveTrimming=true` to the local command above to use the same test mode; see [CoreCLR ReadyToRun library tests](#coreclr-readytorun-library-tests) for build prerequisites.

#### Helix worker setup

The public queue is `OSX.26.Arm64.Open`; internal builds use `OSX.26.Arm64`. The worker image must include system Safari and `/usr/bin/safaridriver`. During worker provisioning, run the following command once as an administrator to enable Safari remote automation:

```bash
sudo /usr/bin/safaridriver --enable
```

The worker user must have a graphical login session. The smoke batches require the binaries and login session and log the macOS, Safari and driver versions. They do not enable remote automation.

The Safari ReadyToRun smoke lane passes `/p:CollectSafariHelixDiagnostics=true` when submitting to Helix. Failed work items can upload `safari-diagnostics.txt` under **Files**. The report contains recognized error categories and status codes from certificate setup or recent SafariDriver entries in the macOS unified log, not raw system logs or keychain contents. SafariDriver's startup output remains in the work-item console. The report can be empty of useful signals if macOS doesn't expose the relevant log entries to the worker user.

The same lane submits one `WebDriverProbe` work item. Its `safari-probe.txt` report records GUI domain and console ownership, the probe's own launchd session type, and whether `dotnet dev-certs https --check` finds a valid certificate. These checks do not require a working SafariDriver, and the certificate check does not create or trust a certificate. Under the shared Safari test lock, the probe tries to open a WebDriver session, navigate to a static loopback page, verify its title, and close the session. The report includes sanitized unified-log signals from the launch window. The probe does not run XHarness, upload raw logs, or change remote automation settings.

## CoreCLR ReadyToRun library tests

Build the browser CoreCLR runtime, libraries, packs, and host crossgen2 first:

```bash
./build.sh clr+libs+host+packs -os browser -c Release /p:AotHostArchitecture=arm64 /p:AotHostOS=osx
```

Use the architecture and OS of the build machine for `AotHostArchitecture` and `AotHostOS`
(for example, `x64` and `linux` on an x64 Linux host).
On macOS, ensure a supported Python installation is ahead of Xcode's Python on `PATH`.

Run a library suite with trimmed ReadyToRun images:

```bash
XHARNESS_COMMAND=test-browser ./dotnet.sh build /t:Test \
  src/libraries/System.Runtime/tests/System.IO.UnmanagedMemoryStream.Tests/System.IO.UnmanagedMemoryStream.Tests.csproj \
  /p:TargetOS=browser /p:TargetArchitecture=wasm /p:Configuration=Release \
  /p:TestWasmReadyToRun=true /p:EnableAggressiveTrimming=true \
  /p:Scenario=WasmTestOnChrome /p:InstallChromeForTests=true
```

`TestWasmReadyToRun` enables `PublishReadyToRun` only in browser or WASI CoreCLR library test projects.
Do not pass `PublishReadyToRun=true` globally to `build.sh`: that also attempts to publish
host-side build tools with ReadyToRun.
`EnableAggressiveTrimming` selects the shared mobile test trimming configuration, including
the xUnit and test-utility descriptors and trimming-aware test exclusions.
Library-specific descriptors retain their existing platform conditions; Apple-only roots
are not enabled for browser tests. The property must also be passed when building the test utilities.
R2R browser test apps also set `TEST_READY_TO_RUN_MODE=1`, so existing
`PlatformDetection.IsReadyToRunCompiled` conditions apply. Quarantines for shared WebAssembly
R2R issues use `PlatformDetection.IsWasmReadyToRun`, covering browser and WASI R2R while
leaving interpreter coverage enabled on both hosts.

For the existing CoreCLR library smoke set, use:

```bash
XHARNESS_COMMAND=test-browser ./build.sh libs.tests -test -os browser -c Release \
  /p:TestWasmReadyToRun=true /p:EnableAggressiveTrimming=true \
  /p:RunSmokeTestsOnly=true /p:Scenario=WasmTestOnChrome /p:InstallChromeForTests=true
```

Omit `RunSmokeTestsOnly` to build and run all supported library suites. To isolate trimming
from R2R, keep `EnableAggressiveTrimming=true` and pass `PublishReadyToRun=false`
and `TestTrimming=true`, so trimming remains enabled without ReadyToRun.
Use clean project-specific `bin` and `obj` browser-wasm outputs when switching modes;
stale staged assets can otherwise cause assembly-loading failures before tests start.

The `LibraryTestsCoreCLR_R2R` CI jobs use the same configuration and archive the published
tests for execution on Helix. The existing interpreter jobs remain separate.

CoreCLR browser ReadyToRun tests publish a single composite image
(`<test assembly>.r2r.wasm`) by default. It is staged into `wwwroot/_framework` beside
the component WebCIL stubs and listed in the boot config.

To run a library suite with per-assembly ReadyToRun images instead, add
`PublishReadyToRunComposite=false`:

```bash
XHARNESS_COMMAND=test-browser ./build.sh libs.tests -test -os browser -c Release \
  --projects $PWD/src/libraries/System.Memory/tests/System.Memory.Tests.csproj \
  /p:TestWasmReadyToRun=true /p:PublishReadyToRunComposite=false \
  /p:EnableAggressiveTrimming=true /p:Scenario=WasmTestOnChrome /p:InstallChromeForTests=true
```

As with other mode switches, clean the project-specific `bin` and `obj` outputs when
switching between composite and per-assembly images.

CoreCLR browser applications targeting .NET 12 or later publish composite ReadyToRun by default.
Set `PublishReadyToRun=false` for IL-only output or `PublishReadyToRunComposite=false`
for per-assembly ReadyToRun. Normal builds do not run per-app crossgen2;
Debug builds still stage prebuilt framework R2R from the runtime pack.
Library CI keeps separate interpreter and R2R jobs, passing `TestWasmReadyToRun=false`
or `true` to both build and Helix submission.
Publishing requires a wasm-capable crossgen2. Composite publishing additionally requires
ReadyToRun SDK tasks that support wasm composite output naming and WebCIL enabled;
the composite is loaded before the runtime starts.
With a wasm-R2R-capable SDK that lacks the default compiler request, pass
`PublishReadyToRun=true` explicitly during restore/publish or update the SDK.
`ReadyToRunTests.PublishRunAllPagesComposite` exercises the default mode with trimmed, untrimmed, and
native-relinked publishes in a browser, including asset fingerprinting when
`USE_FINGERPRINTING_FOR_TESTS=true`.

For WASI, build the CoreCLR runtime, libraries, packs, and host crossgen2 first:

```bash
./build.sh clr+libs+host+packs -os wasi -arch wasm -c Release \
  -rc Release -lc Release -hc Release /p:TestAssemblies=false
```

Then run the focused WASI smoke suite with trimmed composite ReadyToRun images:

```bash
XHARNESS_COMMAND=test ./build.sh libs.tests -test -os wasi -c Release \
  /p:TestWasmReadyToRun=true /p:EnableAggressiveTrimming=true \
  /p:RunSmokeTestsOnly=true /p:Scenario=WasmTestOnWasmtime
```

The `LibraryTestsCoreCLR_WASI_R2R` CI job uses this configuration to run
`System.Collections.Tests`; the existing interpreter smoke job continues to run the broader
`System.Runtime.Tests` suite separately.

## Debugging

### Getting more information

- Line numbers: add `/p:DebuggerSupport=true` to the command line, for `Release` builds. It's enabled by default for `Debug` builds.

### Test App Design
TBD

### Obtaining the logs
TBD

### Existing Limitations
TBD
