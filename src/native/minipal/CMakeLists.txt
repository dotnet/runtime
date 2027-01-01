set(CMAKE_INCLUDE_CURRENT_DIR OFF)

include(configure.cmake)

set(SOURCES
    conditionvariable.c
    cpufeatures.c
    descriptorlimit.c
    entrypoints.c
    environ.c
    fileio.c
    getexepath.c
    memorybarrierprocesswide.c
    mutex.c
    ospagesize.c
    guid.c
    instructioncache.c
    intrinsics.c
    random.c
    rwlock.c
    debugger.c
    strings.c
    thread.c
    time.c
    unicodedata.c
    utf8.c
    xoshiro128pp.c
    log.c
)

if(CLR_CMAKE_HOST_UNIX)
    list(APPEND SOURCES
        cgroup.c
        cpucount.c
        cpuid.c
        transportname.c
    )
endif()

# Provide an object library for scenarios where we ship static libraries
include_directories(${CLR_SRC_NATIVE_DIR} ${CMAKE_CURRENT_BINARY_DIR})

add_library(minipal_objects OBJECT ${SOURCES})

if (WIN32)
    target_link_libraries(minipal_objects PUBLIC advapi32 bcrypt)
endif()

if (CLR_CMAKE_HOST_UNIX AND NOT CLR_CMAKE_TARGET_BROWSER AND NOT CLR_CMAKE_TARGET_WASI)
    # thread.c calls pthread functions that live in libpthread on glibc older than 2.34.
    find_package(Threads REQUIRED)
    target_link_libraries(minipal_objects PUBLIC Threads::Threads)
endif()

if (CLR_CMAKE_HOST_NETBSD)
    # transportname.c reads the process start time with kvm_getproc2.
    find_library(KVM kvm)
    target_link_libraries(minipal_objects PUBLIC ${KVM})
endif()

# Add a copy of the minipal object library with interprocedural optimization disabled
# for NativeAOT scenarios, where we ship static libraries that need to be able to be run with
# a variety of toolchain versions, not only the exact one we built with.
add_library(aotminipal STATIC ${SOURCES})
set_target_properties(aotminipal PROPERTIES INTERPROCEDURAL_OPTIMIZATION OFF)

if (WIN32)
    target_link_libraries(aotminipal PUBLIC advapi32 bcrypt)
endif()

if (CLR_CMAKE_HOST_NETBSD)
    target_link_libraries(aotminipal PUBLIC ${KVM})
endif()

# Provide a static library for our shared library and executable scenarios
# for easier usability.
add_library(minipal STATIC)
target_link_libraries(minipal PRIVATE minipal_objects)

if(CLR_CMAKE_HOST_ANDROID)
  target_link_libraries(minipal PRIVATE log)
endif(CLR_CMAKE_HOST_ANDROID)

set(SANITIZER_EXPORTS_FILE ${CMAKE_CURRENT_SOURCE_DIR}/sanitizer_exports.def)

add_library(minipal_sanitizer_support OBJECT
    sansupport.c)

set_source_files_properties(sansupport.c PROPERTIES OBJECT_DEPENDS ${SANITIZER_EXPORTS_FILE})

if (MSVC)
    target_link_options(minipal_sanitizer_support INTERFACE /DEF:${SANITIZER_EXPORTS_FILE})
endif()
# Exclude this target from the default build as we may not have sanitizer headers available
# in a non-sanitized build.
set_target_properties(minipal_sanitizer_support PROPERTIES EXCLUDE_FROM_ALL ON)

if(CLR_CMAKE_TARGET_ARCH_WASMARCH)
    install(TARGETS minipal DESTINATION sharedFramework COMPONENT runtime)
endif(CLR_CMAKE_TARGET_ARCH_WASMARCH)
