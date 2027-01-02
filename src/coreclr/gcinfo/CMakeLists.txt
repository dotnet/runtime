set(CMAKE_INCLUDE_CURRENT_DIR ON)

set(GCINFO_ALLARCH_SOURCES
  arraylist.cpp
  gcinfoencoder.cpp
  simplerhash.cpp
)

set(GCINFO_I386_SOURCES
  ../gcdump/gcdump.cpp
  ../gcdump/i386/gcdumpx86.cpp
)

convert_to_absolute_path(GCINFO_ALLARCH_SOURCES ${GCINFO_ALLARCH_SOURCES})
convert_to_absolute_path(GCINFO_I386_SOURCES ${GCINFO_I386_SOURCES})

set( GCINFO_SOURCES
  ${GCINFO_ALLARCH_SOURCES}
  )
if(CLR_CMAKE_TARGET_ARCH_I386)
  list(APPEND GCINFO_SOURCES
    ${GCINFO_I386_SOURCES}
  )
endif(CLR_CMAKE_TARGET_ARCH_I386)


add_library_clr(gcinfo OBJECT ${GCINFO_SOURCES})

if (FEATURE_INTERPRETER_DIRECT_CALLS)
  target_include_directories(gcinfo PRIVATE
    ../vm
    ../vm/${ARCH_SOURCES_DIR}
    ../interop/inc
    ${CLR_SRC_NATIVE_DIR}
    ${RUNTIME_DIR}
  )
  add_dependencies(gcinfo eventing_headers)
endif()
add_browser_production_objects(gcinfo)

install (FILES gcinfoencoder.cpp
               DESTINATION gcinfo)

function(create_gcinfo_lib)

  set(oneValueArgs TARGET OS ARCH)
  cmake_parse_arguments(TARGETDETAILS "${options}" "${oneValueArgs}" "" ${ARGN})

  set( GCINFO_SOURCES
    ${GCINFO_ALLARCH_SOURCES}
  )

  if(TARGETDETAILS_ARCH STREQUAL "x86")
    list(APPEND GCINFO_SOURCES
      ${GCINFO_I386_SOURCES}
    )
  endif(TARGETDETAILS_ARCH STREQUAL "x86")

  add_library_clr("${TARGETDETAILS_TARGET}"
    STATIC
    ${GCINFO_SOURCES}
  )

  set_target_definitions_to_custom_os_and_arch(${ARGN})
endfunction()

if (CLR_CMAKE_TARGET_ARCH_WASMARCH)
  create_gcinfo_lib(TARGET gcinfo_unix_wasm OS browser ARCH wasm)
  install_clr(TARGETS gcinfo_unix_wasm DESTINATIONS sharedFramework COMPONENT runtime)
endif()

if (CLR_CMAKE_TARGET_UNIX)
set(TARGET_OS_NAME unix)
else()
set(TARGET_OS_NAME win)
endif()

# Build the GC-info library required by the native JIT.
if (CLR_CMAKE_TARGET_ARCH_ARM64 OR CLR_CMAKE_TARGET_ARCH_ARM)
  create_gcinfo_lib(TARGET gcinfo_${TARGET_OS_NAME}_${ARCH_TARGET_NAME} OS ${TARGET_OS_NAME} ARCH ${ARCH_TARGET_NAME})
elseif (CLR_CMAKE_TARGET_ARCH_AMD64)
  if (CLR_CMAKE_TARGET_UNIX)
    create_gcinfo_lib(TARGET gcinfo_unix_x64 OS unix ARCH x64)
  else()
    create_gcinfo_lib(TARGET gcinfo_win_x64 OS win ARCH x64)
  endif()
elseif (CLR_CMAKE_TARGET_ARCH_LOONGARCH64)
  create_gcinfo_lib(TARGET gcinfo_unix_loongarch64 OS unix ARCH loongarch64)
elseif (CLR_CMAKE_TARGET_ARCH_RISCV64)
  create_gcinfo_lib(TARGET gcinfo_unix_riscv64 OS unix ARCH riscv64)
endif()

# Hosts without the .NET SDK cannot build cross-target GC-info libraries.
if (CLR_CMAKE_HOST_WITH_DOTNET_SDK)

if (CLR_CMAKE_TARGET_ARCH_ARM64 OR CLR_CMAKE_TARGET_ARCH_AMD64)
  create_gcinfo_lib(TARGET gcinfo_universal_arm64 OS universal ARCH arm64)
  create_gcinfo_lib(TARGET gcinfo_universal_wasm OS universal ARCH wasm)
  if (CLR_CMAKE_BUILD_COMMUNITY_ALTJITS EQUAL 1)
    create_gcinfo_lib(TARGET gcinfo_unix_loongarch64 OS unix ARCH loongarch64)
    create_gcinfo_lib(TARGET gcinfo_unix_riscv64 OS unix ARCH riscv64)
  endif(CLR_CMAKE_BUILD_COMMUNITY_ALTJITS EQUAL 1)
  if (NOT CLR_CMAKE_TARGET_ARCH_AMD64 OR NOT CLR_CMAKE_TARGET_UNIX)
    create_gcinfo_lib(TARGET gcinfo_unix_x64 OS unix ARCH x64)
  endif()
  if (NOT CLR_CMAKE_TARGET_ARCH_AMD64 OR NOT CLR_CMAKE_TARGET_WIN32)
    create_gcinfo_lib(TARGET gcinfo_win_x64 OS win ARCH x64)
  endif()
endif (CLR_CMAKE_TARGET_ARCH_ARM64 OR CLR_CMAKE_TARGET_ARCH_AMD64)

if (NOT CLR_CMAKE_TARGET_ARCH_RISCV64)
  create_gcinfo_lib(TARGET gcinfo_universal_arm OS universal ARCH arm)
  create_gcinfo_lib(TARGET gcinfo_win_x86 OS win ARCH x86)
endif (NOT CLR_CMAKE_TARGET_ARCH_RISCV64)

if (CLR_CMAKE_TARGET_ARCH_WASMARCH)
  create_gcinfo_lib(TARGET gcinfo_universal_wasm OS universal ARCH wasm)
  if (CLR_CROSS_COMPONENTS_BUILD AND CLR_CMAKE_TARGET_ARCH_WASM64)
    create_gcinfo_lib(TARGET gcinfo_universal_wasm64 OS universal ARCH wasm64)
  endif()
endif (CLR_CMAKE_TARGET_ARCH_WASMARCH)

endif()
