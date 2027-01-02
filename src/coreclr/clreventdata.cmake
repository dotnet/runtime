# Native eventing sources (FireEtw* entry points, EventPipe writers, LTTng and ETW providers) are
# generated from ClrEtwAll.man by tools/EventDataGenerator, run with the build's .NET host.

set(EVENT_DATA_GENERATOR_PROJECT ${CMAKE_CURRENT_LIST_DIR}/tools/EventDataGenerator/EventDataGenerator.csproj)
set(EVENT_MANIFEST ${CMAKE_CURRENT_LIST_DIR}/vm/ClrEtwAll.man)
set(EVENT_EXCLUSIONS ${CMAKE_CURRENT_LIST_DIR}/vm/ClrEtwAllMeta.lst)

if(NOT CLR_DOTNET_HOST_PATH)
  message(FATAL_ERROR "CLR_DOTNET_HOST_PATH is required to generate the eventing sources. Build with "
    "build.sh/build.cmd or build-runtime.sh/.cmd, which pass it.")
endif()

if(EVENT_DATA_GENERATOR_BINARY_PATH)
  # build.sh/build.cmd build the generator as part of the runtime build (src/coreclr/runtime.proj).
  set(EVENT_DATA_GENERATOR_DEPENDS ${EVENT_DATA_GENERATOR_BINARY_PATH})
else()
  # build-runtime.sh/.cmd run directly: build the generator here, once per build directory.
  # The Visual Studio environment sets Platform to the target architecture, which MSBuild would build the tool for.
  set(EVENT_DATA_GENERATOR_OUTPUT_DIR ${CMAKE_CURRENT_BINARY_DIR}/event_data_generator)
  set(EVENT_DATA_GENERATOR_BINARY_PATH ${EVENT_DATA_GENERATOR_OUTPUT_DIR}/EventDataGenerator.dll)
  set(EVENT_DATA_GENERATOR_DEPENDS ${CMAKE_CURRENT_BINARY_DIR}/${CMAKE_CFG_INTDIR}/event_data_generator.timestamp)
  file(GLOB EVENT_DATA_GENERATOR_SOURCES ${CMAKE_CURRENT_LIST_DIR}/tools/EventDataGenerator/*.cs)
  add_custom_command(
    OUTPUT ${EVENT_DATA_GENERATOR_DEPENDS}
    BYPRODUCTS ${EVENT_DATA_GENERATOR_BINARY_PATH}
    COMMAND "${CMAKE_COMMAND}" -E env --unset=Platform "${CLR_DOTNET_HOST_PATH}" build "${EVENT_DATA_GENERATOR_PROJECT}"
      -c Release -o "${EVENT_DATA_GENERATOR_OUTPUT_DIR}"
    COMMAND ${CMAKE_COMMAND} -E touch ${EVENT_DATA_GENERATOR_DEPENDS}
    DEPENDS ${EVENT_DATA_GENERATOR_PROJECT} ${EVENT_DATA_GENERATOR_SOURCES}
    COMMENT "Building the eventing source generator"
    VERBATIM)
endif()
add_custom_target(event_data_generator DEPENDS ${EVENT_DATA_GENERATOR_DEPENDS})

# add_event_data_target(<target> FLAVOR <coreclr|nativeaot> OUTPUT_DIR <dir> [INCLUSION_LIST <file>] [STUB_EVENTPIPE] OUTPUTS <var>)
# Adds <target>, which generates the eventing sources for FLAVOR into OUTPUT_DIR, and sets <var> to the generated files.
function(add_event_data_target TARGET)
  cmake_parse_arguments(ARG "STUB_EVENTPIPE" "FLAVOR;OUTPUT_DIR;INCLUSION_LIST;OUTPUTS" "" ${ARGN})

  # eventtracebase.h picks the ETW implementation by host, which includes the Windows-hosted cross-OS DAC.
  if(CLR_CMAKE_HOST_WIN32)
    set(provider etw)
  elseif(FEATURE_EVENTSOURCE_XPLAT AND ARG_FLAVOR STREQUAL "coreclr")
    set(provider lttng)
  else()
    set(provider none)
  endif()

  # The generated files are listed here rather than queried from the generator at configure time, which would cost a
  # generator run per flavor; keep them in sync with EventDataGenerator.cs (its --dry-run option prints what it writes).
  # There is one file set per provider in ClrEtwAll.man; NativeAOT's inclusion list leaves out DotNETRuntimeStress.
  set(providers dotnetruntime dotnetruntimerundown dotnetruntimeprivate)
  if(ARG_FLAVOR STREQUAL "coreclr")
    list(APPEND providers dotnetruntimestress)
  endif()

  set(files eventpipe/eventpipehelpers.cpp)
  foreach(name IN LISTS providers)
    list(APPEND files eventpipe/${name}.cpp)
  endforeach()
  if(NOT ARG_STUB_EVENTPIPE)
    list(APPEND files etmdummy.h clretwallmain.h clreventpipewriteevents.h)
    if(ARG_FLAVOR STREQUAL "nativeaot")
      list(APPEND files clretwallmain.cpp disabledclretwallmain.cpp)
    elseif(NOT provider STREQUAL "etw")
      list(APPEND files clrproviders.h)
    endif()
    if(ARG_FLAVOR STREQUAL "coreclr" OR provider STREQUAL "etw")
      list(APPEND files clrxplatevents.h)
    endif()
    if(provider STREQUAL "etw")
      list(APPEND files etw/ClrEtwAll.h etw/ClrEtwAll.rc etw/ClrEtwAll_MSG00001.bin etw/ClrEtwAllTEMP.bin etw/etwmacros.h)
    elseif(provider STREQUAL "lttng")
      foreach(name IN LISTS providers)
        list(APPEND files lttng/tp${name}.h lttng/eventprov${name}.cpp lttng/traceptprov${name}.cpp)
      endforeach()
    endif()
  endif()
  list(TRANSFORM files PREPEND "${ARG_OUTPUT_DIR}/" OUTPUT_VARIABLE outputs)

  set(command "${CLR_DOTNET_HOST_PATH}" "${EVENT_DATA_GENERATOR_BINARY_PATH}"
    --flavor ${ARG_FLAVOR} --provider ${provider}
    --manifest "${EVENT_MANIFEST}" --exclusion-list "${EVENT_EXCLUSIONS}" --output "${ARG_OUTPUT_DIR}")
  if(ARG_INCLUSION_LIST)
    list(APPEND command --inclusion-list "${ARG_INCLUSION_LIST}")
  endif()
  if(ARG_STUB_EVENTPIPE)
    list(APPEND command --stub-eventpipe)
  endif()

  # Unchanged files are not rewritten, so track the run with a timestamp to avoid rerunning it on every build.
  set(timestamp ${CMAKE_CURRENT_BINARY_DIR}/${CMAKE_CFG_INTDIR}/${TARGET}.timestamp)
  add_custom_command(
    OUTPUT ${timestamp}
    BYPRODUCTS ${outputs}
    COMMAND ${command}
    COMMAND ${CMAKE_COMMAND} -E touch ${timestamp}
    DEPENDS ${EVENT_DATA_GENERATOR_DEPENDS} ${EVENT_MANIFEST} ${EVENT_EXCLUSIONS} ${ARG_INCLUSION_LIST}
    COMMENT "Generating ${ARG_FLAVOR} eventing sources"
    VERBATIM)

  add_custom_target(${TARGET} DEPENDS ${timestamp})
  add_dependencies(${TARGET} event_data_generator)
  set_source_files_properties(${outputs} PROPERTIES GENERATED TRUE)
  set(${ARG_OUTPUTS} ${outputs} PARENT_SCOPE)
endfunction()
