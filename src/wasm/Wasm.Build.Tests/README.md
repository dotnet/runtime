# Wasm.Build.Tests

Contains tests for wasm project builds, eg. for aot, relinking, globalization
etc. The intent is to check if the build inputs result in a correct app bundle
being generated.

- When running locally, it tests against a local workload install (based on `artifacts`)
  - but this can be turned off with `/p:TestUsingWorkloads=false`
  - in which case, it will run against a sdk that has updated workload
    manifests for `wasm-tools*`, but does not have the workload installed.
    Typically installed in `artifacts/bin/dotnet-none`.

- On CI, workload and no-workload cases run against CoreCLR on Linux and Windows.
  The manual `runtime-wasm` and `runtime-wasm-non-libtests` entry points also run
  these jobs.

  The current-band browser test workloads install WebAssembly build tooling,
  Emscripten, and templates. The .NET SDK resolves runtime and Crossgen2 packages
  separately from the local package feed.
  The CI producer stages the single-threaded feed first, then builds `clr+libs`
  with `/p:TargetRid=browser-threads-wasm` and adds only the threaded runtime package.

  Test classes are discovered from the built test assembly (see the
  `GenerateHelixJobsList` target in `Wasm.Build.Tests.csproj`). Test categories
  control which classes and methods are included in each run.

  `MainThreadExportTests` also exercises the experimental integer-only call-scoped
  Window import with a callback to the originating managed pthread. A generated
  `JSImport` stub uses the frame installed by the export dispatcher. The fixture
  supplies only the typed callback and checks that a detached managed continuation
  cannot reacquire the frame after its export returns, and that retirement
  releases a pthread with an outstanding Window import. The prebuilt lane also
  checks the same 60-second deadline on the Window and an import that starts
  later on a managed pthread, including rejection of a callback after expiry.
  It terminates the runtime owner Worker in a separate run and verifies that
  pending exports reject before their deadline and cannot be restarted.
  The prebuilt lane checks synchronous Window results and callbacks under
  the explicit Throw, Warn, and Dangerous blocking modes, and checks that
  a slow synchronous export releases Window at the spin deadline. The trimmed
  workload relink also exercises synchronous calls and callbacks in Throw mode.
  The managed entry point binds and calls a scalar import. The same binding
  works from an export on managed Main but rejects calls from a pthread without
  a loader API. A module imported on managed Main resolves the runtime in its
  own JavaScript realm and calls an export without routing through Window.
  Culture-name lookup still works on that pthread.
  The fixture keeps a JavaScript object alive while collecting its managed
  proxy, then checks that the finalizer cleared its handle on managed Main.
  This is not general `JSImport` or delegate-marshaling coverage.

- Running:

Linux/macOS: `./dotnet.sh build ./src/wasm/Wasm.Build.Tests/Wasm.Build.Tests.csproj -c Release -t:Test -p:TargetOS=browser -p:TargetArchitecture=wasm`
Windows: `.\dotnet.cmd build .\src\wasm\Wasm.Build.Tests\Wasm.Build.Tests.csproj -c Release -t:Test -p:TargetOS=browser -p:TargetArchitecture=wasm`

- Specific tests can be run via `XUnitClassName`, and `XUnitMethodName`
  - e.g. `XUnitClassName=Wasm.Build.Tests.BlazorWasmTests` for running class of tests
  - e.g. `XUnitMethodName=Wasm.Build.Tests.Blazor.MiscTests3.WithDllImportInMainAssembly` for running a specific test.

## Running on helix

The wasm.build.tests are built, and sent as a payload to helix, alongwith
either sdk+no-workload-installed, or sdk+workload. And on helix the individual unit
tests generate test projects, and build those.

## About the tests

Most of the tests are structured on the idea that for a given case (or
combination of options), we want to:

1. build once
2. run the same build with different hosts, eg. Chrome, Firefox etc.

For this, the builds get cached using `ProjectInfo` as the key.

## notes:

- when running locally, the default is to test with workloads. For this, sdk
  with `$(SdkVersionForWorkloadTesting)` is installed in
  `artifacts/bin/dotnet-latest`. And the workload packs are installed there
  using packages in `artifacts/packages/$(Configuration)/Shipping`.
    - If the packages get updated, then the workload will get installed again.

    - Bundle checks read original native and prebuilt ReadyToRun assets from the pack,
      decoding manifest-listed gzip entries when the raw files aren't present.
      For CoreCLR prelinks, they compare against the production or diagnostics flavor
      selected by the build or publish.

    - Keep in mind, that if you have any non-test changes, and don't regenerate
      the nuget packages, then you will still be running tests against the
      "old" sdk

- If you aren't explicitly testing workloads, then it can be useful to run the
  tests with `-p:TestUsingWorkloads=false`, and this will cause the tests to
  use the build bits from the usual locations in artifacts, without requiring
  regenerating the nugets, and workload re-install.

- Each test is saved in directory with randomly generated name and unique `ProjectInfo`. `ProjectInfo` can be used to find the binlogs, or cached builds.

## Useful environment variables

- `SHOW_BUILD_OUTPUT` - will show the build output to the console
- `SKIP_PROJECT_CLEANUP` - won't remove the temporary project directories generated for the tests

## Appsettings coverage

`AppSettingsTests` covers environment selection for build and publish, including
MSBuild and JavaScript overrides. It also exercises the internal appsettings APIs
on CoreCLR, including legacy manifest handling:

- `INTERNAL.getAppSettingsFiles()` returns the manifest-listed VFS filenames for
  the resolved application environment, with base settings before
  environment-specific settings and no duplicates.
- On CoreCLR, `INTERNAL.getAppSettingsBytes(fileName)` returns the downloaded
  `Uint8Array` retained in JavaScript memory, or `undefined` for an unloaded file.
  The returned array must be treated as read-only. Managed interop copies it into
  a managed byte array. Later VFS writes do not change the retained bytes.

For CoreCLR applications targeting .NET 12 or later, the manifest contains
`resources.appsettings` assets with a `loadIntoVfs` flag.
`_WasmFilesystemUsageDetected` defaults to `true`, preserving existing VFS
placement, including Blazor versions that read configuration through managed file
APIs. Explicitly setting it to `false` makes settings available only through the
internal APIs, unless `WasmFilesToIncludeInFileSystem` items exist: those force the
flag to `true`. The default can become `false` once IL trimming provides better
filesystem usage detection. This does not disable filesystem support for other uses.

Older target frameworks retain the top-level appsettings list.
CoreCLR also accepts legacy manifests and continues installing those settings
into VFS while retaining their downloaded bytes.

`AppSettingsWithoutFilesystem` runs in the CoreCLR no-workload lane. Its .NET 12
browser fixture consumes the generated asset schema and checks the
filesystem-detection value reported by the real build/publish targets.
It covers both placement modes, explicit overrides, custom resource loaders, and
download-before-create. The legacy case converts the generated asset list to
the old manifest representation before startup.

Manifest-generation theories invoke the task directly to verify .NET 12+ assets,
the .NET 11 compatibility boundary, and unchanged legacy-runtime output. CoreCLR browser
tests additionally cover .NET 12 project-to-browser manifest generation and
loading end to end.

The flag-only incremental publish case disables trimming to isolate filesystem
detection from incremental trimmed assembly staging; fresh-publish cases
retain trimming. `Blazor.AppsettingsTests` checks that default settings remain
available through managed VFS access on the template's target framework.
`Blazor.CurrentRuntimeAppsettingsTests` checks the internal APIs against the
locally built current runtime, not a released runtime from an older template.
Managed JSON parsing remains the consumer's responsibility.

## Worker-hosted CoreCLR threading

`MainThreadExportTests` requires the matching
`Microsoft.NETCore.App.Runtime.browser-threads-wasm` package in the local
feed. The Linux and Windows Browser CI producers add it to the existing WBT
feed alongside the single-threaded pack. Missing threaded packs fail these
tests on CI; local runs without the pack skip them.
`Prebuilt` uses the no-workload lane and publishes without trimming or
native relinking. CI supplies Release packs; for Debug startup coverage, build
both Browser RIDs in Debug and run `Prebuilt` and `Deferred` with a Debug WBT
build. `RelinkedAndTrimmed` uses the workload lane and publishes
with both enabled. It needs the matching host Crossgen2 pack to generate
native call helpers, even though threaded ReadyToRun is disabled.
The tests verify the app's restored package and deployed
native Wasm, then exercise concurrent async exports and closure in Chromium
with cross-origin isolation enabled. `Deferred` also checks trusted event
dispatch, FIFO entry, and the entry marker before and during managed Main.
It registers an asynchronous Window module, calls it during managed Main startup
and from concurrent exports, and checks delivery of owned bytes and rejection
of an outstanding call at shutdown.

## How to add tests

Blazor specific tests should be located in `Blazor` directory. New test classes are picked up automatically - the per-class Helix work item list is generated from the built test assembly, so there is no list to update. Tests run against CoreCLR, so no runtime category is needed for new tests. The remaining `[TestCategory("coreclr-excluded")]` tests are retained only for tracked CoreCLR coverage gaps or cases that still need individual disposition. If you are adding a new test to an existing class, make sure it does not prolong the execution time significantly. Tests run on parallel on CI and having one class running much longer than the average prolongs the total execution time.

Use native relinking or ReadyToRun for CoreCLR precompiled-mode coverage. Incremental rebuild assertions must track CoreCLR's portable call-helper sources and objects.

`NativeAotTests` publishes the `NativeAotBrowser` test asset with `PublishAot=true` in the
workload lane and runs it through `dotnet.js`. It checks that the ILCompiler
and NativeAOT runtime packs were restored from the local package feed, which
browser `packs` builds populate. NativeAOT publish output contains no managed
assemblies, so these tests only run in the WebCIL permutation.

`Blazor.AssetCachingTests` exercises the browser HTTP cache using the hosted
`BlazorWebWasm` test asset. Its recovery cases seed cacheable invalid boot
responses, verify the cache modes and bounded download attempts, and check that
a repaired entry is reused on the next boot. These tests run against either
runtime using the locally constructed workload SDK, and assert that the client
uses the expected runtime pack rather than an SDK-default downloaded pack.
The resolved-pack loader bytes are compared with the extracted SDK-installed
pack when independently available, or with the local package if that runtime
pack is absent or the application resolves the installed pack itself.
The constructed SDK must be refreshed after rebuilding
the runtime; comparison with an installed pack checks SDK agreement, not
package freshness.
The cache-seeding page is a static HTML file in the hosted test asset. Native Wasm
recovery also runs with one download slot to exercise bootstrap dependencies.
Cache-reuse assertions use the small client assembly; browser cache retention
of large runtime binaries is discretionary.
Assembly selection follows `UseWebcil`: run the cache tests with
`-p:WasmEnableWebcil=false` to cover DLL resources as well as Webcil, and run
the class with `-p:WasmFingerprintAssets=false` to cover conditional revalidation
and bounded failed-download retries without cache reloads in the existing lane.
The tests follow the lane's fingerprinting configuration rather than overriding
it per theory row. Hosted builds and published apps share the Blazor server's
ephemeral-loopback URL default, while explicit per-test URLs are preserved.
The shared client project remains unchanged. After a framework retargeting,
rebuild the runtime packages and recreate the constructed workload SDK before
validating: an older manifest can map the previous framework to the current
package and hide a runtime-selection failure that a fresh CI SDK exposes.

`ModuleConfigTests.NativeSymbolsDownloadDoesNotHang` covers emitted fingerprinted
CoreCLR native symbols with HTTP and network failures, optional symbol loading,
and successful startup. Native symbols retain their no-retry behavior because
startup awaits them before queuing the other downloads; waiting for the retry
barrier at that point would deadlock. Optional HTTP failures permit startup,
while rejected fetches retain their existing fatal-error behavior. Native Wasm
cache recovery remains covered by `Blazor.AssetCachingTests`.

If you want to test templating mechanism, use `CreateWasmTemplateProject`. Otherwise, use `CopyTestAsset` with either `WasmBasicTestApp` or `BlazorBasicTestApp`, adding your custom `TestScenario` or using a generic `DotnetRun` scenario in case of WASM app and adding a page with test in case of Blazor app.

Keep application source and project fixtures in `src/wasm/testassets`;
copy the appropriate fixture with `ReplaceFile` or `File.Move`. Do not embed
source snippets or use inline text replacements to customize fixtures, even
for small changes. Prefer scenarios, separate asset variants and existing
project-configuration helpers over `UpdateFile` or string replacement.
If changing file contents between builds is itself the behavior under test,
prefer replacing the file with an asset variant; justify any unavoidable
inline replacement in the test.

## Reviewing test changes

Apply the [Wasm build review guidance](../../../docs/workflow/wasm-review.md) as well as the asset and
category conventions above.

- Prefer a standard [WasmBasicTestApp scenario](../testassets/WasmBasicTestApp/README.md)
  and its `TestOutput`/JavaScript `testOutput` helpers over embedding app source
  or reproducing the output protocol in a test. Dedicated assets are appropriate
  for substantially different applications. Reuse runtime/pack setup helpers
  before adding properties to a shared client asset.
- Flag inline source and text-based fixture rewrites, including small
  `UpdateFile` replacements. Ask for asset files, scenarios or configuration
  helpers instead; an inline replacement needs a test-specific justification
  when the file-change behavior cannot be exercised with asset variants.
- Use `TestCategory` for runtime/workload selection already expressed by that
  category instead of duplicating it in a condition. Check the actual lane
  filters first; keep guards for independent unsupported feature combinations.
- Match build assertions to the contract using the existing StructuredLogger
  dependency: evaluated properties for defaults, actual task parameters for
  compiler/linker arguments, and restore `PackageDownload` items for package
  requests. Scope observations to the intended app, target framework and phase;
  exclude restore/referenced-project evaluations when asserting build defaults.
  Require the expected nodes to exist and assert multiplicity when it matters.
  `ReadyToRunTests.GetCrossgen2ExtraCommandLineArgs` is an example of reading
  compiler task parameters and rejecting an empty observation.
- Prefer those observations over diagnostic-text scraping or an injected target
  that deliberately fails after asserting properties. Invoke an appropriate
  early target successfully when compilation is not needed. Keep injected
  targets that arrange required ordering or input state; a binlog can observe
  that state but cannot create it. Prefer external observations for assertions.
  Preserve binlog artifacts for diagnosis. Property/argument checks do not
  replace browser execution or bundle checks for changed runtime behavior.
- Review changed integration assertions as well as missing tests. For each
  generated-file existence, content or property assertion, name the regression
  it catches that the app's output or bundle check would not. If it only pins an
  intermediate filename or implementation detail, ask whether the behavioral
  check is sufficient; this is a non-blocking simplification question, not an
  instruction to remove the assertion.
  Keep independently useful build/artifact assertions: an unchanged object
  timestamp proves no-op reuse, independent pack bytes prove provenance, and a
  required bundle file proves deployment completeness. Runtime output alone
  cannot establish those contracts.
- Keep detailed generated-source shape assertions in generator unit tests.
  Integration tests should exercise trimming, loading, binding and invocation,
  with only the output-shape checks needed to establish compatibility, such as
  proving that a legacy fixture used the intended older generator.
- For runtime-pack byte comparisons, retain an independent expected source;
  reading both sides from the same resolved directory can compare a file with
  itself. Check constructed-SDK freshness as described above.
- Reuse existing CI dimensions before adding expensive theory rows or duplicate
  publish/browser runs. Verify selected tests and actual results rather than
  inferring coverage from a lane name: disabling WebCIL does not disable
  fingerprinting. Keep the relevant option-execution assertion in the shared
  scenario when a dedicated permutation supplies that option.
- For CI partition changes, distinguish individual test duration, nested MSBuild
  invocations and the Helix work-item timeout. Choose category groups using
  measured durations and timeout headroom, including setup overhead; do not
  fan out every class solely because one group became slow.
