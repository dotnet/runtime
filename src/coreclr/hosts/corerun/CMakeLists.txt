project(corerun)

set(CMAKE_INCLUDE_CURRENT_DIR ON)

# Reserve the composite's function-table slots in the standalone WASI test host.
option(CORERUN_WASI_COMPOSITE_R2R "Reserve table slots for a spliced WASI R2R composite" ON)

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

if (CLR_CMAKE_TARGET_ARCH_WASMARCH)
    # On WebAssembly corerun is a static library. corerun.proj links it with the runtime and
    # libraries static archives into the corerun executable once the libraries are built.
    add_library(corerun STATIC
        ${CORERUN_SOURCES}
        ./wasm/pinvoke_override.cpp
    )
    target_include_directories(corerun PRIVATE ./wasm/)
    target_link_libraries(corerun PRIVATE minipal coreclr_static)

    # Ensure the libraries native archives that corerun.proj links with are built
    # alongside the host, as they were when corerun was linked here.
    foreach(_corerun_lib IN ITEMS
            coreclr_gen_static
            System.IO.Compression.Native-Static
            System.Native-Static
            System.Native.TimeZoneData.Invariant
            System.Native.Browser-Static
            zlib
            libzstd_static
            ${BROTLI_LIBRARIES})
        if (TARGET ${_corerun_lib})
            add_dependencies(corerun ${_corerun_lib})
        endif()
    endforeach()

    if (CLR_CMAKE_TARGET_WASI AND NOT CORERUN_WASI_COMPOSITE_R2R)
        target_compile_definitions(corerun PRIVATE WASI_R2R_IMAGE_CAP=64u)
    endif()

    # Not installed as 'corerun/': the relinked WASI host is the file 'corerun' in the same directory.
    install_static_library(corerun corerun-static hosts)
    if (CLR_CMAKE_TARGET_BROWSER)
        install(FILES ./wasm/libCorerun.js ./wasm/libCorerun.extpost.js DESTINATION corerun-static COMPONENT hosts)
    endif()
    return()
endif()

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
    target_link_libraries(corerun PRIVATE ${CMAKE_DL_LIBS})
    # Required to expose symbols for global symbol discovery
    target_link_libraries(corerun PRIVATE -rdynamic)

    # Android implements pthread natively.
    if(NOT CLR_CMAKE_TARGET_ANDROID)
        target_link_libraries(corerun PRIVATE pthread)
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
