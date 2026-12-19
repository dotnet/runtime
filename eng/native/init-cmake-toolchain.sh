#!/bin/sh
#
# Initializes the CMake compiler and toolchain environment.
#

if [ -z "$reporoot" ] || [ -z "$build_arch" ] || [ -z "$target_os" ]; then
    echo "Usage: reporoot=<REPO_ROOT> build_arch=<ARCH> target_os=<OS> . init-cmake-toolchain.sh"
    exit 1
fi

CMAKE_CONFIGURE_COMMAND_WRAPPER=
CMAKE_INITIAL_CACHE=
# An exported empty toolchain prevents emcmake from selecting Emscripten.
unset CMAKE_TOOLCHAIN_FILE
CLR_CMAKE_TARGET_OS=
CLR_CMAKE_TARGET_ARCH=

if [ "$build_arch" = "wasm" ] || [ "$build_arch" = "wasm64" ]; then
    . "$reporoot/eng/wasm/wasm-tool-cache.sh"

    if [ "$target_os" = "browser" ]; then
        if [ -z "$EMSDK_PATH" ]; then
            if ! EMSDK_PATH="$(wasm_tool_cache_dir emscripten "$reporoot/src/wasm/browser/emscripten-version.txt" "$reporoot")"; then
                echo "Error: You need to set the EMSDK_PATH environment variable pointing to the emscripten SDK root."
                exit 1
            fi
        fi

        EMSDK_QUIET=1
        export EMSDK_PATH EMSDK_QUIET
        if [ -n "${BASH_VERSION:-}" ]; then
            . "$EMSDK_PATH/emsdk_env.sh"
        else
            emcmake()
            {
                EMSDK_PATH="$EMSDK_PATH" EMSDK_QUIET=1 bash -c '. "$EMSDK_PATH/emsdk_env.sh" && exec emcmake "$@"' _ "$@"
            }

            cmake()
            {
                EMSDK_PATH="$EMSDK_PATH" EMSDK_QUIET=1 bash -c '. "$EMSDK_PATH/emsdk_env.sh" && exec cmake "$@"' _ "$@"
            }
        fi

        CMAKE_CONFIGURE_COMMAND_WRAPPER=emcmake
        CMAKE_INITIAL_CACHE="$reporoot/eng/native/tryrun.browser.cmake"
        if [ "$build_arch" = "wasm64" ]; then
            CLR_CMAKE_TARGET_ARCH=wasm64
            # The Emscripten SDK package only prebuilds the wasm32 system libraries in its frozen cache, so
            # build the wasm64 ones on demand in a separate cache (see build-commons.sh).
            EM_FROZEN_CACHE=
            EM_CACHE="$reporoot/artifacts/obj/emscripten-cache-wasm64"
            export EM_FROZEN_CACHE EM_CACHE
        fi
    elif [ "$target_os" = "wasi" ] && [ "$build_arch" = "wasm" ]; then
        # Match the SDK version selected by eng/AcquireWasiSdk.targets.
        if [ -n "$WASI_SDK_PATH" ]; then
            wasi_sdk_expected_version="$(tr -d '[:space:]' < "$reporoot/eng/wasm/wasi-sdk-version.txt")"
            wasi_sdk_actual_version=
            if [ -f "$WASI_SDK_PATH/VERSION" ]; then
                read -r wasi_sdk_actual_version _ < "$WASI_SDK_PATH/VERSION"
            fi
            if [ "$wasi_sdk_actual_version" != "$wasi_sdk_expected_version" ] && \
                wasi_sdk_cache_path="$(wasm_tool_cache_dir wasi-sdk "$reporoot/eng/wasm/wasi-sdk-version.txt" "$reporoot")"; then
                echo "WASI_SDK_PATH is version '$wasi_sdk_actual_version', not '$wasi_sdk_expected_version'; using $wasi_sdk_cache_path"
                export WASI_SDK_PATH="$wasi_sdk_cache_path"
            fi
        fi
        if [ -z "$WASI_SDK_PATH" ]; then
            if ! WASI_SDK_PATH="$(wasm_tool_cache_dir wasi-sdk "$reporoot/eng/wasm/wasi-sdk-version.txt" "$reporoot")"; then
                echo "Error: You need to set the WASI_SDK_PATH environment variable pointing to the WASI SDK root."
                exit 1
            fi
        fi

        CMAKE_TOOLCHAIN_FILE="$WASI_SDK_PATH/share/cmake/wasi-sdk-p2.cmake"
        CLR_CMAKE_TARGET_OS=wasi
    else
        echo "Error: target_os must be browser, or wasi for wasm, when build_arch is $build_arch."
        exit 1
    fi
fi

if [ "${USE_SCCACHE:-}" = "true" ]; then
    CMAKE_C_COMPILER_LAUNCHER=sccache
    if [ "$target_os" = "osx" ] || [ "$target_os" = "maccatalyst" ]; then
        CMAKE_C_COMPILER_LAUNCHER="$reporoot/eng/native/sccache-xarch-wrapper.sh"
    fi
    CMAKE_CXX_COMPILER_LAUNCHER="$CMAKE_C_COMPILER_LAUNCHER"
fi

export CMAKE_CONFIGURE_COMMAND_WRAPPER CMAKE_INITIAL_CACHE CLR_CMAKE_TARGET_OS CLR_CMAKE_TARGET_ARCH
export CMAKE_TOOLCHAIN_FILE CMAKE_C_COMPILER_LAUNCHER CMAKE_CXX_COMPILER_LAUNCHER
