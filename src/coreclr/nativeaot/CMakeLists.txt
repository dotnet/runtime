if(WIN32)
  add_definitions(-DUNICODE=1)
  add_compile_definitions(NOMINMAX)
endif (WIN32)

if(MSVC)
  set_property(DIRECTORY PROPERTY CLR_EH_OPTION /EHa-s-)   # Native AOT runtime does not use C++ exception handling

  # Sets the options that create the fastest code in the majority of cases
  add_compile_options($<$<AND:$<COMPILE_LANGUAGE:C,CXX>,$<CONFIG:Release>>:/O2>)
endif (MSVC)

# The Native AOT static libraries have to work with the toolchain of the user.
set(CMAKE_INTERPROCEDURAL_OPTIMIZATION OFF)

if(CLR_CMAKE_HOST_UNIX)
  add_compile_options(-fno-exceptions)    # Native AOT runtime doesn't use C++ exception handling
  add_compile_options(-fno-asynchronous-unwind-tables)
  add_compile_options(-nostdlib)

  if(CLR_CMAKE_TARGET_APPLE)
    add_definitions(-DFEATURE_OBJCMARSHAL)
  endif(CLR_CMAKE_TARGET_APPLE)
endif (CLR_CMAKE_HOST_UNIX)

if(CLR_CMAKE_TARGET_ANDROID)
    add_definitions(-DFEATURE_EMULATED_TLS)
    set(FEATURE_JAVAMARSHAL 1)
endif()

if(CLR_CMAKE_TARGET_OPENBSD)
    # OpenBSD's ld.so cannot resolve native TLS relocations in shared objects and has no
    # __tls_get_addr, so the runtime must use emulated TLS (like Android).
    add_definitions(-DFEATURE_EMULATED_TLS)
endif()

if(NOT DEFINED FEATURE_JAVAMARSHAL)
  set(FEATURE_JAVAMARSHAL $<IF:$<CONFIG:Debug,Checked>,1,0>)
endif()

add_compile_definitions($<${FEATURE_JAVAMARSHAL}:FEATURE_JAVAMARSHAL>)

add_subdirectory(Bootstrap)
add_subdirectory(Runtime)

if (NOT "${ASAN_RUNTIME}" STREQUAL "")
    install(FILES ${ASAN_RUNTIME} DESTINATION . COMPONENT nativeaot)
endif()
