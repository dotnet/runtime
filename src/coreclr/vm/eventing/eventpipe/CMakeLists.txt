include(FindPython)

set(CMAKE_INCLUDE_CURRENT_DIR ON)

set(GENERATE_SCRIPT ${CLR_DIR}/scripts/genEventPipe.py)
set(GENERATE_SHARED_SCRIPT ${CLR_DIR}/scripts/genEventing.py)

function(add_eventpipe_writer_objects target output_dir)
  set(generate_command ${Python_EXECUTABLE} ${GENERATE_SCRIPT} --man ${EVENT_MANIFEST}
      --exc ${EVENT_EXCLUSIONS} --intermediate "${output_dir}" ${NONEXTERN_ARG} ${ARGN})
  execute_process(
    COMMAND ${generate_command} --dry-run
    RESULT_VARIABLE result
    OUTPUT_VARIABLE source_paths
    ERROR_VARIABLE errors
  )

  if (NOT result STREQUAL "0")
    message(FATAL_ERROR "Failed to generate ${target} (${result}): ${errors}")
  endif()

  string(REPLACE "\n" ";" source_paths "${source_paths}")
  set(sources "")
  foreach(source_path IN LISTS source_paths)
    if (NOT source_path STREQUAL "")
      file(TO_CMAKE_PATH "${source_path}" source)
      list(APPEND sources "${source}")
    endif()
  endforeach()

  add_custom_command(OUTPUT ${sources}
    COMMAND ${generate_command}
    DEPENDS ${GENERATE_SCRIPT} ${GENERATE_SHARED_SCRIPT} ${EVENT_MANIFEST} ${EVENT_EXCLUSIONS}
    VERBATIM)
  add_library_clr(${target} OBJECT ${sources})
  target_precompile_headers(${target} PRIVATE [["common.h"]])
  set_target_properties(${target} PROPERTIES LINKER_LANGUAGE CXX)
  add_dependencies(${target} eventing_headers)
  target_compile_definitions(${target} PRIVATE FEATURE_PERFTRACING)
endfunction()

add_eventpipe_writer_objects(eventpipe_gen_objs "${CMAKE_CURRENT_BINARY_DIR}")
if (CLR_CMAKE_TARGET_BROWSER)
  add_eventpipe_writer_objects(eventpipe_stub_gen_objs "${CMAKE_CURRENT_BINARY_DIR}/stub" --stub)
  list(APPEND CORECLR_EVENTPIPE_SHIM_SOURCES
    eventpipeadapter.cpp
  )
endif()

list(APPEND CORECLR_EVENTPIPE_SHIM_SOURCES
  eventpipeinterface.cpp
  ep-rt-coreclr.cpp
  ep-rt-coreclr-wasm-sampling.cpp
)

list(APPEND CORECLR_EVENTPIPE_SHIM_HEADERS
  ds-rt-coreclr.h
  ds-rt-types-coreclr.h
  ep-rt-coreclr.h
  ep-rt-config-coreclr.h
  ep-rt-types-coreclr.h
)

add_library_clr(eventpipe_objs OBJECT ${CORECLR_EVENTPIPE_SHIM_SOURCES} ${CORECLR_EVENTPIPE_SHIM_HEADERS})
set_target_properties(eventpipe_objs PROPERTIES
    LINKER_LANGUAGE CXX
    UNITY_BUILD ON
    UNITY_BUILD_BATCH_SIZE 0
)
add_dependencies(eventpipe_objs eventing_headers)
target_link_libraries(eventpipe_objs PRIVATE dn-diagnosticserver dn-eventpipe)
target_compile_definitions(eventpipe_objs PRIVATE FEATURE_PERFTRACING)
if (FEATURE_PERFTRACING_DISABLE_THREADS)
  target_compile_definitions(eventpipe_objs PRIVATE PERFTRACING_DISABLE_THREADS)
endif()

# The CoreCLR EventPipe runtime is C++, but the EventPipe and DiagnosticServer sources are C.
# Forcibly override them to build as C++.
get_property(diagnosticserver_sources TARGET dn-diagnosticserver PROPERTY INTERFACE_SOURCES)
get_property(eventpipe_sources TARGET dn-eventpipe PROPERTY INTERFACE_SOURCES)
set_source_files_properties(${diagnosticserver_sources} ${eventpipe_sources} PROPERTIES LANGUAGE CXX)

# Build EventPipe and DiagnosticServer as unity-builds.
set (SHARED_EVENTPIPE_SOURCE_PATH "${CLR_SRC_NATIVE_DIR}/eventpipe")

add_library(eventpipe INTERFACE)
if (CLR_CMAKE_TARGET_BROWSER)
  add_library_clr(coreclr-eventpipe-enabled STATIC
    ${VM_DIR}/eventpipeinternal.cpp
    $<TARGET_OBJECTS:eventpipe_gen_objs>
    $<TARGET_OBJECTS:eventpipe_objs>
    $<TARGET_OBJECTS:dn-containers>
  )
  set_target_properties(coreclr-eventpipe-enabled PROPERTIES OUTPUT_NAME eventpipe-enabled)
  target_precompile_headers(coreclr-eventpipe-enabled PRIVATE [["common.h"]])
  add_dependencies(coreclr-eventpipe-enabled eventing_headers)

  add_library_clr(coreclr-eventpipe-disabled STATIC
    ${SHARED_EVENTPIPE_SOURCE_PATH}/eventpipe-interface-disabled.cpp
    ep-rt-coreclr-wasm-sampling-stub.cpp
    eventpipeadapter-stub.cpp
    eventpipeinternal-stub.cpp
    $<TARGET_OBJECTS:eventpipe_stub_gen_objs>
  )
  set_target_properties(coreclr-eventpipe-disabled PROPERTIES OUTPUT_NAME eventpipe-disabled)
  target_precompile_headers(coreclr-eventpipe-disabled PRIVATE [["common.h"]])
  add_dependencies(coreclr-eventpipe-disabled eventing_headers)

  if (FEATURE_PERFTRACING_DISABLE_THREADS)
    target_compile_definitions(coreclr-eventpipe-enabled PRIVATE PERFTRACING_DISABLE_THREADS)
    target_compile_definitions(coreclr-eventpipe-disabled PRIVATE PERFTRACING_DISABLE_THREADS)
  endif()

  target_link_libraries(eventpipe INTERFACE coreclr-eventpipe-enabled)

  install_clr(
    TARGETS coreclr-eventpipe-enabled coreclr-eventpipe-disabled
    DESTINATIONS . sharedFramework
    COMPONENT runtime)
else()
  target_sources(eventpipe INTERFACE
    $<TARGET_OBJECTS:eventpipe_gen_objs>
    $<TARGET_OBJECTS:eventpipe_objs>
    $<TARGET_OBJECTS:dn-containers>)
endif()
