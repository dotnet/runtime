# Build libraries for WebAssembly

## Prerequisites

If you haven't already done so, please read [this document](../../README.md#Build_Requirements) to understand the build requirements for your operating system.

## Wasm tool provisioning

The external tools that the WebAssembly build and test workflows need — the Emscripten SDK, the
WASI SDK, wasmtime, Chrome, chromedriver, Firefox, geckodriver, and V8 — are downloaded on demand
into a shared cache under the repository's main checkout:

```
<main checkout>/.dotnet/wasm-tools/<tool>/<version>-<host rid>/            # the tool
<main checkout>/.dotnet/wasm-tools/<tool>/<version>-<host rid>.complete    # written once usable
```

Because the version is part of the path:

- Bumping a version provisions a new entry instead of silently reusing a stale one.
- Switching between branches that pin different versions reuses both, with no re-download.

The cache is anchored at the **main checkout** (not the individual working directory), so all git
worktrees of the same clone share a single copy — no per-worktree re-download — while the cache is
still deleted when you delete the repo. It also lives outside `artifacts/`, so it survives `clean`.
Set `DOTNET_WASM_TOOL_CACHE_DIR` to relocate it (for example to a user-global `~/.dotnet/wasm-tools`
shared across unrelated clones, or a CI agent cache). Setting `EMSDK_PATH` or `WASI_SDK_PATH`
continues to take precedence over the cache for the corresponding SDK. (`WASMTIME_PATH` is *not*
honored: pointing the build at a local wasmtime is currently disabled, see
[#101528](https://github.com/dotnet/runtime/issues/101528).)

Tool versions are pinned in platform-specific version files and `eng/testing/BrowserVersions.props`.

To provision emscripten without building anything else:

```bash
./build.sh -s provision.emsdk -os browser
```

To remove cache entries that the current checkout no longer references:

```bash
./build.sh -s clean.wasmtools
```

Add `/p:PruneAllWasmTools=true` to remove the cache entirely.

## Building

At this time no other build dependencies are necessary to start building for WebAssembly. Emscripten will be downloaded and installed automatically in the build process.

This document explains how to work on the runtime or libraries. If you haven't already done so, please read [this document](../../README.md#build-configurations) to understand configurations.

Build CoreCLR, the libraries, and the browser host with:

```bash
./build.sh clr+libs+host -os browser -c Debug|Release
```

## Updating in-tree runtime pack

If you don't run the full `Libs` subset then you can use the `Libs.PreTest` subset to copy updated runtime/corelib binaries to the runtime pack which is used for running tests:

```bash
./build.sh libs.pretest -os browser -c Debug|Release
```

## Building libraries native components only

The libraries build contains some native code. This includes shims over libc, openssl, gssapi, and zlib. The build system uses CMake to generate Makefiles using clang. The build also uses git for generating some version information.

```bash
./build.sh libs.native -os browser -c Debug|Release
```

For multithreaded Browser builds, pass `/p:TargetRid=browser-threads-wasm` to both runtime and
library builds. This enables `-pthread` for native library compilation and linking,
including minipal. Do not mix these binaries with a single-threaded build.

## Building individual libraries

Individual projects and libraries can be build by specifying the build configuration.

**Examples**

- Build all projects for a given library (e.g.: System.Net.Http) including the tests

```bash
./build.sh -os browser -c Release --projects <full-repository-path>/src/libraries/System.Net.Http/System.Net.Http.slnx
```

- Build only the source project of a given library (e.g.: System.Net.Http)

```bash
 ./build.sh -os browser -c Release --projects <full-repository-path>/src/libraries/System.Net.Http/src/System.Net.Http.csproj
```

More information and examples can be found in the [libraries](./README.md#building-individual-libraries) document.

## Updating Emscripten version in Docker image

First update the Emscripten version in the current WebAssembly image definition in
[dotnet-buildtools-prereqs-docker](https://github.com/dotnet/dotnet-buildtools-prereqs-docker/tree/main/src/azurelinux).
The active WebAssembly images are tracked in the
[Azure Linux manifest](https://github.com/dotnet/dotnet-buildtools-prereqs-docker/blob/main/src/azurelinux/manifest.json).

Submit a PR with the Dockerfile change and wait for the image publishing flow to complete.
Once the image is published, find the new tag in the corresponding
[image-info file](https://github.com/dotnet/versions/blob/main/build-info/docker/image-info.dotnet-dotnet-buildtools-prereqs-docker-main.json)
in `dotnet/versions`.

Then update the WebAssembly image references in this repo:

- [eng/pipelines/helix-platforms.yml](https://github.com/dotnet/runtime/blob/main/eng/pipelines/helix-platforms.yml)
- [eng/pipelines/libraries/helix-queues-setup.yml](https://github.com/dotnet/runtime/blob/main/eng/pipelines/libraries/helix-queues-setup.yml)

Open a PR with the updated image references.

# Test libraries

See [Testing libraries on WebAssembly](../../testing/libraries/testing-wasm.md).
