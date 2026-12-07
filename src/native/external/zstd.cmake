# IMPORTANT: do not use add_compile_options(), add_definitions() or similar functions here since it will leak to the including projects

set(ZSTD_BUILD_PROGRAMS OFF)
set(ZSTD_BUILD_TESTS OFF)
set(ZSTD_BUILD_CONTRIB OFF)
set(ZSTD_BUILD_STATIC ON)
set(ZSTD_BUILD_SHARED OFF)

set(ZSTD_MULTITHREAD_SUPPORT OFF)
set(ZSTD_LEGACY_SUPPORT OFF)

# Pre-cache zstd CMake checks to speed up configure for browser
if (CLR_CMAKE_TARGET_BROWSER)
  set(C_FLAG_WALL 1 CACHE INTERNAL "")
  set(CXX_FLAG_WALL 1 CACHE INTERNAL "")
  set(C_FLAG_WEXTRA 1 CACHE INTERNAL "")
  set(CXX_FLAG_WEXTRA 1 CACHE INTERNAL "")
  set(C_FLAG_WUNDEF 1 CACHE INTERNAL "")
  set(CXX_FLAG_WUNDEF 1 CACHE INTERNAL "")
  set(C_FLAG_WSHADOW 1 CACHE INTERNAL "")
  set(CXX_FLAG_WSHADOW 1 CACHE INTERNAL "")
  set(C_FLAG_WCAST_ALIGN 1 CACHE INTERNAL "")
  set(CXX_FLAG_WCAST_ALIGN 1 CACHE INTERNAL "")
  set(C_FLAG_WCAST_QUAL 1 CACHE INTERNAL "")
  set(CXX_FLAG_WCAST_QUAL 1 CACHE INTERNAL "")
  set(C_FLAG_WSTRICT_PROTOTYPES 1 CACHE INTERNAL "")
  set(LD_FLAG_WL_Z_NOEXECSTACK 1 CACHE INTERNAL "")
  set(C_FLAG_QUNUSED_ARGUMENTS 1 CACHE INTERNAL "")
  set(CXX_FLAG_QUNUSED_ARGUMENTS 1 CACHE INTERNAL "")
  set(C_FLAG_WA_NOEXECSTACK 1 CACHE INTERNAL "")
  set(CXX_FLAG_WA_NOEXECSTACK 1 CACHE INTERNAL "")
endif()

set(__CURRENT_BUILD_SHARED_LIBS ${BUILD_SHARED_LIBS})
set(BUILD_SHARED_LIBS OFF)

# Use EXCLUDE_FROM_ALL to prevent zstd's own install() rules from being
# included in the build's install step. Without this, building clr.runtime
# from a clean build fails because the install step tries to install
# zstd_static.lib which was not built as part of the runtime target.
# This can be replaced by using EXCLUDE_FROM_ALL in FetchContent_Declare on CMAKE 3.28+
block()
    # zstd resets its policies to 3.10; keep option() honoring the settings above.
    set(CMAKE_POLICY_DEFAULT_CMP0077 NEW)
    add_subdirectory("${CMAKE_CURRENT_LIST_DIR}/zstd/build/cmake" "${CMAKE_BINARY_DIR}/_deps/zstd-build" EXCLUDE_FROM_ALL)
endblock()

set(BUILD_SHARED_LIBS ${__CURRENT_BUILD_SHARED_LIBS})

if (ANDROID OR CLR_CMAKE_TARGET_OPENHARMONY)
    # qsort_r is not available on these targets. Force the C90 qsort implementation.
    set_property(TARGET libzstd_static APPEND PROPERTY COMPILE_DEFINITIONS "ZDICT_QSORT=0")
endif()

# disable warnings that occur in the zstd library
target_compile_options(libzstd_static PRIVATE $<$<COMPILE_LANG_AND_ID:C,Clang,AppleClang,GNU>:-Wno-implicit-fallthrough>)

# Avoid errors caused by non-ASCII characters
target_compile_options(libzstd_static PRIVATE $<$<COMPILE_LANG_AND_ID:C,MSVC>:/source-charset:utf-8>)