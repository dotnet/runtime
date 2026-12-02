project(corerun)

set(CMAKE_INCLUDE_CURRENT_DIR ON)

set(CORERUN_IN_BROWSER 0)

# Reserve the composite's function-table slots in the standalone WASI test host.
option(CORERUN_WASI_COMPOSITE_R2R "Reserve table slots for a spliced WASI R2R composite" ON)
set(CORERUN_WASI_R2R_TABLE_BASE "65537" CACHE STRING "First table slot for corerun functions")

if(CLR_CMAKE_HOST_WIN32)
    add_definitions(-DFX_VER_INTERNALNAME_STR=corerun.exe)
else()
    include(configure.cmake)
endif()

# Required to expose symbols for global symbol discovery.
set(CLR_CMAKE_KEEP_NATIVE_SYMBOLS TRUE)

if (CLR_CMAKE_HOST_APPLE)
    # Prevent exporting symbols except for GetCurrentClrDetails from corerun. This is necessary
    # to avoid a problem with local typeinfo for standard C++ EH types like std::bad_alloc,
    # std::out_of_range etc. being exposed for binding for external shared libraries and causing
    # mismatch in catch type matching.
    add_link_options(LINKER:-exported_symbol,_GetCurrentClrDetails)
endif()

set(CORERUN_SOURCES
  corerun.cpp
  dotenv.cpp
)

add_executable_clr(corerun
  ${CORERUN_SOURCES}
  native.rc
)

target_link_libraries(corerun PRIVATE minipal)

if(CLR_CMAKE_HOST_WIN32)
    target_link_libraries(corerun
        PRIVATE
        advapi32.lib
        oleaut32.lib
        uuid.lib
        user32.lib
        ${STATIC_MT_CRT_LIB}
        ${STATIC_MT_VCRT_LIB}
    )
    # Enable CET-compatibility
    if (CLR_CMAKE_HOST_ARCH_AMD64)
        target_link_options(corerun PRIVATE "/CETCOMPAT")
    endif()
else()
    if (NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)
        target_link_libraries(corerun PRIVATE ${CMAKE_DL_LIBS})
        # Required to expose symbols for global symbol discovery
        target_link_libraries(corerun PRIVATE -rdynamic)
    endif()

    # Android implements pthread natively.
    # WASM, linking against pthreads indicates Node.js workers are
    # enabled and not suitable for the browser.
    if(NOT CLR_CMAKE_TARGET_ANDROID AND NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)
        target_link_libraries(corerun PRIVATE pthread)
    endif()
    # Static linking
    if (CLR_CMAKE_TARGET_ARCH_WASMARCH)
        # target_sources() is what compiles the file into corerun. The list(APPEND)
        # cannot do that -- the target was already created from CORERUN_SOURCES above --
        # it only updates the variable that corerun_kit_export() passes to SOURCES below,
        # so a per-test relink rebuilds the host from the same set of sources.
        list(APPEND CORERUN_SOURCES ./wasm/pinvoke_override.cpp)
        target_sources(corerun PRIVATE ./wasm/pinvoke_override.cpp)
        target_include_directories(corerun PRIVATE ./wasm/)
        target_link_libraries(corerun PRIVATE
            coreclr_static
            System.IO.Compression.Native-Static
            System.Native-Static
            System.Native.TimeZoneData.Invariant)
        if (TARGET coreclr_gen_static)
            target_link_libraries(corerun PRIVATE coreclr_gen_static)
        endif()

        # additional requirements for System.IO.Compression.Native
        include(${CLR_SRC_NATIVE_DIR}/libs/System.IO.Compression.Native/extra_libs.cmake)
        append_extra_compression_libs(NATIVE_LIBS)

        # linker options for NodeJs, link in JavaScript helper, access to local filesystem
        if (CLR_CMAKE_TARGET_BROWSER OR CLR_CMAKE_TARGET_WASI)
            include(./wasm/testkit.cmake)
        endif()
        if (CLR_CMAKE_TARGET_BROWSER)
            target_link_libraries(corerun PRIVATE
                System.Native.Browser-Static)
            set(JS_SYSTEM_NATIVE_BROWSER
                "${STATIC_LIB_DESTINATION}/libSystem.Native.Browser.js")
            set(JS_SYSTEM_BROWSER_UTILS
                "${STATIC_LIB_DESTINATION}/libSystem.Native.Browser.Utils.js")
            set(JS_CORE_RUN_EXTPOST
                "${CMAKE_CURRENT_SOURCE_DIR}/wasm/libCorerun.extpost.js")
            set(JS_CORE_RUN
                "${CMAKE_CURRENT_SOURCE_DIR}/wasm/libCorerun.js")
            set_target_properties(corerun PROPERTIES
                LINK_DEPENDS "${JS_CORE_RUN};${JS_CORE_RUN_EXTPOST};${JS_SYSTEM_NATIVE_BROWSER};${JS_SYSTEM_BROWSER_UTILS};"
                LINK_FLAGS "--js-library ${JS_SYSTEM_NATIVE_BROWSER} --js-library ${JS_SYSTEM_BROWSER_UTILS} --js-library ${JS_CORE_RUN} --extern-post-js ${JS_CORE_RUN_EXTPOST}"
                RUNTIME_OUTPUT_DIRECTORY "${CMAKE_CURRENT_BINARY_DIR}")
            if (CORERUN_IN_BROWSER)
                list(APPEND CORERUN_BROWSER_LINK_OPTIONS -sWASM_BIGINT=1)
                # Include the virtual file system data for the browser scenario.
                set(WASM_PRELOAD_DIR "${CMAKE_INSTALL_PREFIX}/IL")
                if (EXISTS "${WASM_PRELOAD_DIR}")
                    list(APPEND CORERUN_BROWSER_LINK_OPTIONS --preload-file ${WASM_PRELOAD_DIR}@/)
                endif()
            else()
                # Node.js doesn't have good support for WASM_BIGINT, so disable it for the Node/shell.
                list(APPEND CORERUN_BROWSER_LINK_OPTIONS -sWASM_BIGINT=0)

                # remove HEAP64 and HEAPU64 from CMAKE_EMCC_EXPORTED_RUNTIME_METHODS
                string(REPLACE "HEAP64," "" CMAKE_EMCC_EXPORTED_RUNTIME_METHODS "${CMAKE_EMCC_EXPORTED_RUNTIME_METHODS}")
                string(REPLACE "HEAPU64," "" CMAKE_EMCC_EXPORTED_RUNTIME_METHODS "${CMAKE_EMCC_EXPORTED_RUNTIME_METHODS}")

                # Add Node.js host file system support.
                list(APPEND CORERUN_BROWSER_LINK_OPTIONS -sNODERAWFS=1 -lnodefs.js)
            endif()
            # R2R images import QCall targets by native symbol, so the module has to export them.
            # The list is too long for a command line, so emscripten reads it from a file.
            set(CORERUN_DIRECT_PINVOKE_EXPORTS_FILE "${CLR_DIR}/vm/wasm/browser/callhelpers-exports.txt")
            set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${CORERUN_DIRECT_PINVOKE_EXPORTS_FILE}")
            file(STRINGS "${CORERUN_DIRECT_PINVOKE_EXPORTS_FILE}" CORERUN_DIRECT_PINVOKE_EXPORTS)
            list(TRANSFORM CORERUN_DIRECT_PINVOKE_EXPORTS PREPEND "_")
            string(REPLACE "," ";" CORERUN_EXPORTED_FUNCTIONS "_main,${CMAKE_EMCC_EXPORTED_FUNCTIONS}")
            list(APPEND CORERUN_EXPORTED_FUNCTIONS ${CORERUN_DIRECT_PINVOKE_EXPORTS})
            list(REMOVE_ITEM CORERUN_EXPORTED_FUNCTIONS "")
            list(JOIN CORERUN_EXPORTED_FUNCTIONS "\n" CORERUN_EXPORTED_FUNCTIONS)
            set(CORERUN_EXPORTED_FUNCTIONS_NAME "corerun-exported-functions.txt")
            set(CORERUN_EXPORTED_FUNCTIONS_FILE "${CMAKE_CURRENT_BINARY_DIR}/${CORERUN_EXPORTED_FUNCTIONS_NAME}")
            file(CONFIGURE OUTPUT "${CORERUN_EXPORTED_FUNCTIONS_FILE}" CONTENT "${CORERUN_EXPORTED_FUNCTIONS}\n" @ONLY)
            list(APPEND CORERUN_BROWSER_LINK_OPTIONS
                -sINITIAL_MEMORY=134217728
                -sMAXIMUM_MEMORY=4294967296
                -sALLOW_MEMORY_GROWTH=1
                -sGROWABLE_ARRAYBUFFERS=0
                -sALLOW_TABLE_GROWTH=1
                -sSTACK_SIZE=5MB
                -sMODULARIZE=1
                -sEXPORT_ES6=1
                -sEXIT_RUNTIME=1
                -sEXPORTED_RUNTIME_METHODS=CORERUN,ENV,${CMAKE_EMCC_EXPORTED_RUNTIME_METHODS}
                -sEXPORT_NAME=createDotnetRuntime
                -sENVIRONMENT=node,shell,web
                -lexports.js
                -Wl,--error-limit=0)
            target_link_options(corerun PRIVATE
                ${CORERUN_BROWSER_LINK_OPTIONS}
                "-sEXPORTED_FUNCTIONS=@${CORERUN_EXPORTED_FUNCTIONS_FILE}")
            set_property(TARGET corerun APPEND PROPERTY LINK_DEPENDS "${CORERUN_EXPORTED_FUNCTIONS_FILE}")

            # Export everything a runtime test needs to re-link corerun with its
            # own native library and generated call tables.
            corerun_kit_export(
                COMPONENT hosts
                SOURCES ${CORERUN_SOURCES}
                LINK_OPTIONS ${CORERUN_BROWSER_LINK_OPTIONS} "-sEXPORTED_FUNCTIONS=@${CORERUN_EXPORTED_FUNCTIONS_NAME}"
                COMPILE_OPTIONS -fwasm-exceptions -sWASM_LEGACY_EXCEPTIONS=0 -msimd128
                JS_LIBRARIES "${JS_SYSTEM_NATIVE_BROWSER}" "${JS_SYSTEM_BROWSER_UTILS}" "${JS_CORE_RUN}"
                EXTERN_POST_JS "${JS_CORE_RUN_EXTPOST}"
                EXTRA_FILES "${CORERUN_EXPORTED_FUNCTIONS_FILE}")
        elseif (CLR_CMAKE_TARGET_WASI)
            # wasm-component-ld wraps wasi:io@0.2.x imports into the WASI
            # component-model; the default lld produces a plain core module
            # the component-host can't instantiate. Absolute path is
            # required because clang only recognizes well-known linker
            # names (lld/bfd/gold/etc.) by short name.
            get_filename_component(_wasi_sdk_bin "${CMAKE_C_COMPILER}" DIRECTORY)
            set(_wasi_http_world_wit
                "${CLR_DIR}/../libraries/System.Net.Http/src/System/Net/Http/WasiHttpHandler/WasiHttpWorld_component_type.wit")
            set(CORERUN_WASI_LINK_OPTIONS
                -Wl,-z,stack-size=8388608
                -Wl,--initial-memory=134217728
                -Wl,--max-memory=4294967296
                -Wl,--export=GetDotNetRuntimeContractDescriptor
                -Wl,--export=__async_continuation)

            # R2R images import QCall targets by native symbol, so the module has to export them.
            # The list is too long for a command line, so the linker reads it from a response file.
            set(CORERUN_DIRECT_PINVOKE_EXPORTS_FILE "${CLR_DIR}/vm/wasm/wasi/callhelpers-exports.txt")
            set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${CORERUN_DIRECT_PINVOKE_EXPORTS_FILE}")
            file(STRINGS "${CORERUN_DIRECT_PINVOKE_EXPORTS_FILE}" CORERUN_DIRECT_PINVOKE_EXPORTS)
            list(TRANSFORM CORERUN_DIRECT_PINVOKE_EXPORTS PREPEND "-Wl,--export-if-defined=")
            list(JOIN CORERUN_DIRECT_PINVOKE_EXPORTS "\n" CORERUN_DIRECT_PINVOKE_EXPORTS)
            set(CORERUN_EXPORTS_RSP_NAME "corerun-exports.rsp")
            set(CORERUN_EXPORTS_RSP "${CMAKE_CURRENT_BINARY_DIR}/${CORERUN_EXPORTS_RSP_NAME}")
            file(CONFIGURE OUTPUT "${CORERUN_EXPORTS_RSP}" CONTENT "${CORERUN_DIRECT_PINVOKE_EXPORTS}\n" @ONLY)
            set_property(TARGET corerun APPEND PROPERTY LINK_DEPENDS "${CORERUN_EXPORTS_RSP}")

            if (CORERUN_WASI_COMPOSITE_R2R)
                list(APPEND CORERUN_WASI_LINK_OPTIONS
                    -Wl,--table-base=${CORERUN_WASI_R2R_TABLE_BASE}
                    -Wl,--export-table
                    -Wl,--export=__stack_pointer
                    -Wl,--export=__coreclr_wasm_rtlrestorecontext_tag)
            else()
                target_compile_definitions(corerun PRIVATE WASI_R2R_IMAGE_CAP=64u)
            endif()

            target_link_options(corerun PRIVATE
                "-fuse-ld=${_wasi_sdk_bin}/wasm-component-ld"
                "-Wl,--component-type,${_wasi_http_world_wit}"
                ${CORERUN_WASI_LINK_OPTIONS}
                "@${CORERUN_EXPORTS_RSP}")

            # Export everything a runtime test needs to re-link corerun with its
            # own native library and generated call tables. The kit carries the
            # wasi:http world and names it relatively. The consumer supplies the
            # wasi-sdk target, sysroot and component linker, which are host paths.
            get_filename_component(_wasi_http_world_wit_name "${_wasi_http_world_wit}" NAME)
            corerun_kit_export(
                COMPONENT hosts
                WHOLE_ARCHIVE_HOST
                SOURCES ${CORERUN_SOURCES}
                LINK_OPTIONS ${CORERUN_WASI_LINK_OPTIONS} "-Wl,--component-type,${_wasi_http_world_wit_name}" "@${CORERUN_EXPORTS_RSP_NAME}"
                COMPILE_OPTIONS -fwasm-exceptions -mllvm -wasm-use-legacy-eh=false
                EXTRA_FILES "${_wasi_http_world_wit}" "${CORERUN_EXPORTS_RSP}")
        endif()

        if (CORERUN_IN_BROWSER)
            # Install the HTML file for running in the browser.
            install(FILES "./wasm/corerun.html" DESTINATION . COMPONENT hosts)
        endif()
    endif()
endif(CLR_CMAKE_HOST_WIN32)

if (CLR_CMAKE_HOST_APPLE)
    adhoc_sign_with_entitlements(corerun "${CLR_ENG_NATIVE_DIR}/entitlements.plist")
endif()

install_clr(TARGETS corerun DESTINATIONS . COMPONENT hosts)

# If there's a dynamic ASAN runtime, then install it in the directory where we put our executable.
if (NOT "${ASAN_RUNTIME}" STREQUAL "")
    install(FILES ${ASAN_RUNTIME} DESTINATION .)
endif()
