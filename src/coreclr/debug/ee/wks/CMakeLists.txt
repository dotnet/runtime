if (CLR_CMAKE_TARGET_WIN32)
  list(APPEND CORDBEE_SOURCES_WKS ${CORDBEE_HEADERS_WKS})

  get_include_directories(ASM_INCLUDE_DIRECTORIES)
  get_compile_definitions(ASM_DEFINITIONS)

  set(ASM_FILE ${CORDBEE_DIR}/${ARCH_SOURCES_DIR}/dbghelpers.asm)

  if(CLR_CMAKE_HOST_ARCH_ARM OR CLR_CMAKE_HOST_ARCH_ARM64 OR CLR_CMAKE_HOST_ARCH_LOONGARCH64)
    preprocess_files(ASM_FILE ${ASM_FILE})

    add_library_clr(cordbee_wks OBJECT ${CORDBEE_SOURCES_WKS} ${ASM_FILE} ${ASM_OBJECTS})

  else()
    set(ASM_OPTIONS /c /W3 /errorReport:prompt)

    if (CLR_CMAKE_HOST_ARCH_I386)
      list (APPEND ASM_OPTIONS /safeseh)
    endif (CLR_CMAKE_HOST_ARCH_I386)

    set_source_files_properties(${ASM_FILE} PROPERTIES COMPILE_OPTIONS "${ASM_OPTIONS}")
    add_library_clr(cordbee_wks OBJECT ${CORDBEE_SOURCES_WKS} ${ASM_FILE})

  endif()

elseif(FEATURE_COOPERATIVE_BROWSER_DEBUGGER)
  add_library_clr(cordbee_wks OBJECT ${CORDBEE_SOURCES_WKS} wasm/wasmdebugger.cpp)
  if (FEATURE_PERFTRACING AND FEATURE_PERFTRACING_DISABLE_THREADS)
    target_compile_definitions(cordbee_wks PRIVATE PERFTRACING_DISABLE_THREADS)
  endif()
else()
  add_library_clr(cordbee_wks
      OBJECT
      ${CORDBEE_SOURCES_WKS}
      ../${ARCH_SOURCES_DIR}/dbghelpers.S
  )

endif()

target_precompile_headers(cordbee_wks PRIVATE [["stdafx.h"]])
add_dependencies(cordbee_wks eventing_headers)
