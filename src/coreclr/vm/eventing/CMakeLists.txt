add_event_data_target(eventing_headers
  FLAVOR coreclr
  OUTPUT_DIR ${GENERATED_INCLUDE_DIR}
  OUTPUTS CORECLR_EVENT_DATA_OUTPUTS)

if(CLR_CMAKE_TARGET_BROWSER)
  add_event_data_target(eventpipe_stub_sources
    FLAVOR coreclr
    OUTPUT_DIR ${GENERATED_INCLUDE_DIR}/stub
    STUB_EVENTPIPE
    OUTPUTS CORECLR_EVENTPIPE_STUB_OUTPUTS)
endif()

add_subdirectory(eventpipe)

if(CLR_CMAKE_HOST_UNIX AND FEATURE_EVENTSOURCE_XPLAT)
  add_subdirectory(lttng)
endif()
