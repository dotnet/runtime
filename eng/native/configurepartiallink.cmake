# Configures partial (relocatable) linking of static libraries. See partially_link_static_library in functions.cmake.
#
# Shipping LLVM bitcode in static libraries is not an option because the LLVM version used to link the final
# image might not be able to read it. Static libraries that are partially linked can still be compiled with LTO:
# the partial link performs link-time optimization and the resulting archive contains native code.
set(CLR_CMAKE_PARTIAL_LINK_STATIC_LIBRARIES OFF)
set(CLR_CMAKE_PARTIAL_LINK_LTO OFF)
set(CLR_PARTIAL_LINK_LTO_COMPILE_OPTIONS "")

if(CLR_CMAKE_TARGET_UNIX AND NOT CLR_CMAKE_TARGET_APPLE)
  set(CLR_CMAKE_PARTIAL_LINK_STATIC_LIBRARIES ON)

  if(CLR_CMAKE_TARGET_HAIKU AND CMAKE_C_COMPILER_ID MATCHES "Clang")
    # Clang's Haiku driver unconditionally passes -shared even with -r.
    set(CLR_PARTIAL_LINK_COMMAND "${CMAKE_LINKER}" -r)
    set(CLR_PARTIAL_LINK_WHOLE_ARCHIVE --whole-archive)
    set(CLR_PARTIAL_LINK_NO_WHOLE_ARCHIVE --no-whole-archive)
  else()
    set(partialLinkDriverOptions "")
    if(CMAKE_C_COMPILER_ID MATCHES "Clang")
      if(CLR_CMAKE_TARGET_BROWSER)
        list(APPEND partialLinkDriverOptions ${CLR_CMAKE_WASM_POINTER_WIDTH_OPTIONS})
      elseif(CMAKE_C_COMPILER_TARGET)
        list(APPEND partialLinkDriverOptions "--target=${CMAKE_C_COMPILER_TARGET}")
      endif()
      if(CLR_CMAKE_TARGET_OPENHARMONY)
        # Match configurecompiler.cmake so Clang does not enable emulated TLS during LTO.
        list(APPEND partialLinkDriverOptions -fno-emulated-tls)
      endif()

      if(NOT CLR_CMAKE_TARGET_BROWSER)
        # Select the same linker as the rest of the native build without passing final-link options
        # (e.g. sanitizer runtimes or --gc-sections) to the partial link.
        separate_arguments(configuredLinkerFlags UNIX_COMMAND "${CMAKE_SHARED_LINKER_FLAGS}")
        foreach(flag IN LISTS configuredLinkerFlags)
          if(flag MATCHES "^(-fuse-ld=|--ld-path=)")
            list(APPEND partialLinkDriverOptions "${flag}")
          endif()
        endforeach()
      endif()

      if(CLR_CMAKE_TARGET_WASI)
        # The linker probe can see the SDK's default wasip1 linker. Select wasm-ld
        # explicitly because the wasip2 default, wasm-component-ld, cannot link with -r.
        list(APPEND partialLinkDriverOptions -fuse-ld=lld)
        set(hasLlvmLinker ON)
      elseif(CLR_CMAKE_TARGET_BROWSER OR LD_LLVM)
        set(hasLlvmLinker ON)
      else()
        set(hasLlvmLinker OFF)
        if(CMAKE_C_COMPILER_EXTERNAL_TOOLCHAIN AND CMAKE_C_COMPILE_OPTIONS_EXTERNAL_TOOLCHAIN)
          list(APPEND partialLinkDriverOptions
            "${CMAKE_C_COMPILE_OPTIONS_EXTERNAL_TOOLCHAIN}${CMAKE_C_COMPILER_EXTERNAL_TOOLCHAIN}")
        endif()
      endif()

      # Disable LTO when sanitizers are enabled: merging multiple -fsanitize=address bitcode objects
      # with -r renames internal asan.module_ctor symbols without updating their section COMDAT group,
      # causing final links to fail with relocations to discarded .text.asan.module_ctor.* sections.
      if(hasLlvmLinker AND NOT CLR_CMAKE_ENABLE_SANITIZERS)
        set(CLR_CMAKE_PARTIAL_LINK_LTO ON)
      elseif(NOT hasLlvmLinker)
        message(STATUS "Skipping LTO for partially linked static libraries (LLVM linker not available)")
      endif()
    endif()

    set(CLR_PARTIAL_LINK_COMMAND "${CMAKE_C_COMPILER}" ${partialLinkDriverOptions} -nostdlib -r)
    set(CLR_PARTIAL_LINK_WHOLE_ARCHIVE -Wl,--whole-archive)
    set(CLR_PARTIAL_LINK_NO_WHOLE_ARCHIVE -Wl,--no-whole-archive)
    if(CLR_CMAKE_PARTIAL_LINK_LTO)
      set(ltoLevel $<IF:$<CONFIG:Release>,${CLR_CMAKE_RELEASE_OPTIMIZATION_LEVEL},2>)
      if(NOT CLR_CMAKE_TARGET_BROWSER)
        # Passing -flto with -r to emcc emits LLVM bitcode via llvm-link instead of native WebAssembly via wasm-ld.
        list(APPEND CLR_PARTIAL_LINK_COMMAND $<$<NOT:$<CONFIG:Debug,Checked>>:-flto>)
      endif()
      # Pass --lto-O directly to the linker; on Browser, passing -O to emcc runs whole-module optimizations.
      list(APPEND CLR_PARTIAL_LINK_COMMAND $<$<NOT:$<CONFIG:Debug,Checked>>:-Wl,--lto-O${ltoLevel}>)
      set(CLR_PARTIAL_LINK_LTO_COMPILE_OPTIONS $<$<AND:$<NOT:$<CONFIG:Debug,Checked>>,$<COMPILE_LANGUAGE:C,CXX>>:-flto>)
    endif()
  endif()
endif()

unset(partialLinkDriverOptions)
unset(configuredLinkerFlags)
unset(hasLlvmLinker)
unset(ltoLevel)
