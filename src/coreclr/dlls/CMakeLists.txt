include_directories(${RUNTIME_DIR})

if(CLR_CMAKE_TARGET_WIN32 AND FEATURE_EVENT_TRACE)
    add_subdirectory(clretwrc)
endif(CLR_CMAKE_TARGET_WIN32 AND FEATURE_EVENT_TRACE)
if (NOT (CLR_CMAKE_TARGET_WIN32 AND FEATURE_CROSSBITNESS))
    if (NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)
        add_subdirectory(mscordbi_universal)

        # Only build the legacy DAC and DBI when not using the cDAC memory enumerator.
        if (NOT CLR_DUMP_ENUMERATOR_PATH)
            add_subdirectory(mscordbi)
            add_subdirectory(mscordac)
        endif()
    endif()
    add_subdirectory(mscoree)
endif()
add_subdirectory(mscorrc)
