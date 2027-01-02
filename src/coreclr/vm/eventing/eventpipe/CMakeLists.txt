set(CMAKE_INCLUDE_CURRENT_DIR ON)

function(add_eventpipe_writer_objects target)
  set(sources ${ARGN})
  list(FILTER sources INCLUDE REGEX "/eventpipe/[^/]+\\.cpp$")
  add_library_clr(${target} OBJECT ${sources})
  target_precompile_headers(${target} PRIVATE [["common.h"]])
  set_target_properties(${target} PROPERTIES LINKER_LANGUAGE CXX)
  add_dependencies(${target} eventing_headers)
  target_compile_definitions(${target} PRIVATE FEATURE_PERFTRACING)
endfunction()

add_eventpipe_writer_objects(eventpipe_gen_objs ${CORECLR_EVENT_DATA_OUTPUTS})
if (CLR_CMAKE_TARGET_BROWSER)
  add_eventpipe_writer_objects(eventpipe_stub_gen_objs ${CORECLR_EVENTPIPE_STUB_OUTPUTS})
  add_dependencies(eventpipe_stub_gen_objs eventpipe_stub_sources)
  add_browser_production_objects(eventpipe_stub_gen_objs)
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

  set(CORECLR_EVENTPIPE_DISABLED_SOURCES
    ${SHARED_EVENTPIPE_SOURCE_PATH}/eventpipe-interface-disabled.cpp
    ep-rt-coreclr-wasm-sampling-stub.cpp
    eventpipeadapter-stub.cpp
    eventpipeinternal-stub.cpp
  )
  add_library_clr(coreclr-eventpipe-disabled STATIC
    ${CORECLR_EVENTPIPE_DISABLED_SOURCES}
    $<TARGET_OBJECTS:eventpipe_stub_gen_objs>
  )
  set_target_properties(coreclr-eventpipe-disabled PROPERTIES OUTPUT_NAME eventpipe-disabled)
  target_precompile_headers(coreclr-eventpipe-disabled PRIVATE [["common.h"]])
  add_dependencies(coreclr-eventpipe-disabled eventing_headers)

  if (FEATURE_PERFTRACING_DISABLE_THREADS)
    target_compile_definitions(coreclr-eventpipe-enabled PRIVATE PERFTRACING_DISABLE_THREADS)
    target_compile_definitions(coreclr-eventpipe-disabled PRIVATE PERFTRACING_DISABLE_THREADS)
  endif()

  add_library_clr(coreclr-eventpipe-disabled_browser_production STATIC EXCLUDE_FROM_ALL
    ${CORECLR_EVENTPIPE_DISABLED_SOURCES}
    $<TARGET_OBJECTS:eventpipe_stub_gen_objs_browser_production>
  )
  set_target_properties(coreclr-eventpipe-disabled_browser_production PROPERTIES
    OUTPUT_NAME eventpipe-disabled
    ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_CURRENT_BINARY_DIR}/browser-production")
  target_precompile_headers(coreclr-eventpipe-disabled_browser_production PRIVATE [["common.h"]])
  add_dependencies(coreclr-eventpipe-disabled_browser_production eventing_headers)
  configure_browser_production_target(coreclr-eventpipe-disabled_browser_production PRIVATE)
  if (FEATURE_PERFTRACING_DISABLE_THREADS)
    target_compile_definitions(coreclr-eventpipe-disabled_browser_production PRIVATE PERFTRACING_DISABLE_THREADS)
  endif()
  add_dependencies(browser-production coreclr-eventpipe-disabled_browser_production)
  install(TARGETS coreclr-eventpipe-disabled_browser_production
    DESTINATION browser-production/sharedFramework COMPONENT browser-production EXCLUDE_FROM_ALL)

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
