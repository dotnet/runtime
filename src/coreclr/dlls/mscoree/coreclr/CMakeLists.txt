
# we need to define this library before adding .def fiels to sources.
add_library_clr(coreclr_static
    STATIC
    ${CLR_SOURCES}
)

if (CLR_CMAKE_TARGET_WIN32)
    preprocess_file(${DEF_SOURCES} ${CMAKE_CURRENT_BINARY_DIR}/coreclr.def)

    list(APPEND CLR_SOURCES ${CMAKE_CURRENT_BINARY_DIR}/coreclr.def)
endif (CLR_CMAKE_TARGET_WIN32)

if (CLR_CMAKE_HOST_WIN32)
    set (DEF_FILE  ${CMAKE_CURRENT_BINARY_DIR}/coreclr.def)
    preprocess_file(${DEF_SOURCES} ${DEF_FILE})

    list(APPEND CLR_SOURCES ${CMAKE_CURRENT_BINARY_DIR}/coreclr.def)

    # Incremental linking results in the linker inserting extra padding and routing function calls via thunks that can break the
    # invariants (e.g. size of region between Jit_PatchedCodeLast-Jit_PatchCodeStart needs to fit in a page).
    add_linker_flag("/INCREMENTAL:NO")

    # No library groups for Win32
    set(START_LIBRARY_GROUP)
    set(END_LIBRARY_GROUP)

else(CLR_CMAKE_HOST_WIN32)
    set(EXPORTS_FILE ${CMAKE_CURRENT_BINARY_DIR}/coreclr.exports)
    generate_exports_file(${DEF_SOURCES} ${EXPORTS_FILE})

    if(CLR_CMAKE_TARGET_LINUX OR CLR_CMAKE_TARGET_FREEBSD OR CLR_CMAKE_TARGET_NETBSD OR CLR_CMAKE_TARGET_SUNOS OR CLR_CMAKE_HOST_HAIKU)
        # This option is necessary to ensure that the overloaded delete operator defined inside
        # of the utilcode will be used instead of the standard library delete operator.
        add_linker_flag("-Wl,-Bsymbolic")
    endif(CLR_CMAKE_TARGET_LINUX OR CLR_CMAKE_TARGET_FREEBSD OR CLR_CMAKE_TARGET_NETBSD OR CLR_CMAKE_TARGET_SUNOS OR CLR_CMAKE_HOST_HAIKU)

    set_exports_linker_option(${EXPORTS_FILE})

endif (CLR_CMAKE_HOST_WIN32)

add_definitions(-DFX_VER_INTERNALNAME_STR=CoreCLR.dll)

if (NOT CLR_CMAKE_HOST_ARCH_WASMARCH)
    add_library_clr(coreclr
        SHARED
        ${CLR_SOURCES}
    )

    add_custom_target(coreclr_exports DEPENDS ${EXPORTS_FILE})
    add_custom_target(coreclr_def DEPENDS ${DEF_FILE})

    add_dependencies(coreclr coreclr_def)
    add_dependencies(coreclr coreclr_exports)

    set_property(TARGET coreclr APPEND_STRING PROPERTY LINK_FLAGS ${EXPORTS_LINKER_OPTION})
    set_property(TARGET coreclr APPEND_STRING PROPERTY LINK_DEPENDS ${EXPORTS_FILE})
    set(LIB_CORDBEE cordbee_wks)
    set(LIB_INTEROP interop)
endif(NOT CLR_CMAKE_HOST_ARCH_WASMARCH)

if (CLR_CMAKE_HOST_UNIX AND NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)
    set(LIB_UNWINDER unwinder_wks)
endif (CLR_CMAKE_HOST_UNIX AND NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)

if (CLR_CMAKE_HOST_WIN32 AND CLR_CMAKE_TARGET_ARCH_ARM64)
    set(LIB_UNWINDER unwinder_wks)
endif (CLR_CMAKE_HOST_WIN32 AND CLR_CMAKE_TARGET_ARCH_ARM64)

if (NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)
    set(LIB_GLOBALIZATION System.Globalization.Native-Static)
endif()

# IMPORTANT! Please do not rearrange the order of the libraries. The linker on Linux is
# order dependent and changing the order can result in undefined symbols in the shared
# library.
set(CORECLR_LIBRARIES
    mscorrc
    utilcode
    ${LIB_CORDBEE}
    debug-pal
    ${LIB_UNWINDER}
    v3binder
    mdcompiler_wks
    mdruntime_wks
    mdruntimerw_wks
    corguids
    utilcode
    v3binder
    ${LIB_GLOBALIZATION}
    ${LIB_INTEROP}
    coreclrminipal
    gc_pal
    cdac_contract_descriptor
    gc_wks_descriptor
)

if (FEATURE_SVR_GC)
    list(APPEND CORECLR_LIBRARIES
        gc_svr_descriptor
    )
endif(FEATURE_SVR_GC)

if(CLR_CMAKE_TARGET_ARCH_AMD64 OR CLR_CMAKE_TARGET_ARCH_ARM64)
    list(APPEND CORECLR_LIBRARIES
        gc_vxsort
    )
endif(CLR_CMAKE_TARGET_ARCH_AMD64 OR CLR_CMAKE_TARGET_ARCH_ARM64)

if(CLR_CMAKE_TARGET_WIN32)
    list(APPEND CORECLR_LIBRARIES
        ${STATIC_MT_CRT_LIB}
        ${STATIC_MT_VCRT_LIB}
        kernel32.lib
        ntdll.lib
        advapi32.lib
        ole32.lib
        oleaut32.lib
        uuid.lib
        user32.lib
        version.lib
        shlwapi.lib
        bcrypt.lib
    )
endif(CLR_CMAKE_TARGET_WIN32)

if(CLR_CMAKE_TARGET_SUNOS)
    list(APPEND CORECLR_LIBRARIES
        socket
    )
elseif(CLR_CMAKE_TARGET_HAIKU)
    list(APPEND CORECLR_LIBRARIES
        network
    )
endif(CLR_CMAKE_TARGET_SUNOS)

if(FEATURE_PERFTRACING)
    list(APPEND CORECLR_LIBRARIES
        eventpipe
    )
endif(FEATURE_PERFTRACING)

if(CLR_CMAKE_HOST_UNIX AND FEATURE_EVENTSOURCE_XPLAT)
    list(APPEND CORECLR_LIBRARIES
        eventprovider
        tracepointprovider
    )
endif()

if (FEATURE_STATICALLY_LINKED)
    if (FEATURE_DYNAMIC_CODE_COMPILED)
        set(CLRJIT_STATIC clrjit_static gcinfo)
    endif(FEATURE_DYNAMIC_CODE_COMPILED)
    if (FEATURE_INTERPRETER)
        set(CLRINTERPRETER_STATIC clrinterpreter_objects dn-containers gcinfo)
    endif(FEATURE_INTERPRETER)
endif(FEATURE_STATICALLY_LINKED)

if(FEATURE_DYNAMIC_CODE_COMPILED)
    set(CORECLR_STATIC_CLRJIT_STATIC clrjit_static)
elseif(FEATURE_INTERPRETER)
    set(CORECLR_STATIC_CLRINTERPRETER_STATIC clrinterpreter_objects dn-containers gcinfo)
endif()

if(CLR_CMAKE_HOST_ARCH_WASMARCH)
    set(CEE_WKS_STATIC cee_wks)
else()
    set(CEE_WKS_STATIC cee_wks_mergeable)
endif()

if (CLR_CMAKE_TARGET_OSX)
    find_library(FOUNDATION Foundation REQUIRED)
endif()

if(TARGET coreclr)
    target_link_libraries(coreclr PUBLIC
        ${CORECLR_LIBRARIES}
        $<TARGET_NAME_IF_EXISTS:coreclrpal>
        ${CLRJIT_STATIC}
        ${CLRINTERPRETER_STATIC}
        vm_gc_wks
        $<TARGET_NAME_IF_EXISTS:vm_gc_svr>
        cee_wks_core
        cee_wks
        ${FOUNDATION})
endif()

target_link_libraries(coreclr_static PUBLIC ${CORECLR_LIBRARIES} ${CORECLR_STATIC_CLRJIT_STATIC} ${CORECLR_STATIC_CLRINTERPRETER_STATIC} vm_gc_wks $<TARGET_NAME_IF_EXISTS:vm_gc_svr> cee_wks_core ${CEE_WKS_STATIC} ${FOUNDATION})
target_compile_definitions(coreclr_static PUBLIC CORECLR_EMBEDDED)

if (CLR_CMAKE_TARGET_BROWSER)
    add_library_clr(coreclr_static_browser_production STATIC EXCLUDE_FROM_ALL ${CLR_SOURCES})
    set_target_properties(coreclr_static_browser_production PROPERTIES
        OUTPUT_NAME coreclr_static
        ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_CURRENT_BINARY_DIR}/browser-production")
    target_compile_definitions(coreclr_static_browser_production PUBLIC CORECLR_EMBEDDED)
    configure_browser_production_target(coreclr_static_browser_production PRIVATE)
    foreach(library IN LISTS CORECLR_LIBRARIES CORECLR_STATIC_CLRINTERPRETER_STATIC)
        if (library STREQUAL "eventpipe")
            target_link_libraries(coreclr_static_browser_production PRIVATE coreclr-eventpipe-disabled_browser_production)
        elseif (TARGET ${library}_browser_production)
            target_link_libraries(coreclr_static_browser_production PRIVATE ${library}_browser_production)
        else()
            target_link_libraries(coreclr_static_browser_production PRIVATE ${library})
        endif()
    endforeach()
    target_link_libraries(coreclr_static_browser_production PRIVATE vm_gc_wks_browser_production
        $<TARGET_NAME_IF_EXISTS:vm_gc_svr_browser_production> cee_wks_core_browser_production cee_wks_browser_production)
    add_dependencies(browser-production coreclr_static_browser_production)
    install(TARGETS coreclr_static_browser_production
        DESTINATION browser-production/sharedFramework COMPONENT browser-production EXCLUDE_FROM_ALL)
endif()

if(FEATURE_INPROC_CRASHREPORT AND NOT CLR_CROSS_COMPONENTS_BUILD)
    target_sources(coreclr_static PRIVATE $<TARGET_OBJECTS:inproccrashreport>)
endif()

if (CLR_CMAKE_HOST_ANDROID)
    target_link_libraries(coreclr PUBLIC log)
endif()

if (CLR_CMAKE_HOST_ANDROID OR CLR_CMAKE_HOST_IOS OR CLR_CMAKE_HOST_TVOS OR CLR_CMAKE_HOST_MACCATALYST)
    target_link_libraries(coreclr_static
        PRIVATE
        coreclrminipal_objects
        coreclrpal_objects
        gcinfo
        libunwind
        log
        minipal_objects
        nativeresourcestring_objects
    )
elseif (TARGET coreclrpal)
    # If we aren't linking in the PAL directly into coreclr_static, we need to propagate it up to targets
    # that link to coreclr_static
    target_link_libraries(coreclr_static
        PUBLIC
        coreclrpal
    )
endif()

if(CLR_CMAKE_TARGET_WIN32)
    set(CLRDEBUGINFO_RESOURCE_PATH ${CMAKE_CURRENT_BINARY_DIR}/clr_debug_resource.bin)

    if(CLR_CMAKE_TARGET_ARCH_AMD64)
        set(CLRDEBUGINFO_RESOURCE_NAME CLRDEBUGINFOWINDOWSAMD64)
    elseif(CLR_CMAKE_TARGET_ARCH_I386)
        set(CLRDEBUGINFO_RESOURCE_NAME CLRDEBUGINFOWINDOWSX86)
    elseif(CLR_CMAKE_TARGET_ARCH_ARM64)
        set(CLRDEBUGINFO_RESOURCE_NAME CLRDEBUGINFOWINDOWSARM64)
    endif(CLR_CMAKE_TARGET_ARCH_AMD64)

    if(NOT CLR_DUMP_ENUMERATOR_PATH)
        set(CLRDEBUGINFO_DEPENDENCIES mscordaccore mscordbi)
        set(CLRDEBUGINFO_ARGUMENTS -dac $<TARGET_FILE:mscordaccore> -dbi $<TARGET_FILE:mscordbi>)

        set(MINIDUMP_AUXILIARY_PROVIDER_PATH $<TARGET_FILE:mscordaccore>)
        set(MINIDUMP_AUXILIARY_PROVIDER_NAME "mscordaccore.dll")
    else()
        set(CLRDEBUGINFO_ARGUMENTS -noNativeDacDbi)
        file(TO_CMAKE_PATH "${CLR_DUMP_ENUMERATOR_PATH}" MINIDUMP_AUXILIARY_PROVIDER_PATH)
        get_filename_component(MINIDUMP_AUXILIARY_PROVIDER_NAME "${CLR_DUMP_ENUMERATOR_PATH}" NAME)
    endif()

    add_custom_target(
        clr_debug_resources
        DEPENDS ${CLRDEBUGINFO_DEPENDENCIES}
        BYPRODUCTS ${CLRDEBUGINFO_RESOURCE_PATH}
        COMMAND powershell -NoProfile -ExecutionPolicy ByPass -File "${CMAKE_CURRENT_SOURCE_DIR}/GenClrDebugResource.ps1" ${CLRDEBUGINFO_ARGUMENTS} -out ${CLRDEBUGINFO_RESOURCE_PATH}
    )
    add_dependencies(coreclr clr_debug_resources)
    add_dependencies(coreclr_static clr_debug_resources)

    configure_file(dump_helper_resource.rc.in ${CMAKE_CURRENT_BINARY_DIR}/dump_helper_resource.rc)

    set(EMBEDDED_MINIDUMP_AUXILIARY_PROVIDER "${MINIDUMP_AUXILIARY_PROVIDER_PATH}")
    configure_file(dump_helper_resource.rc.in ${CMAKE_CURRENT_BINARY_DIR}/dump_helper_resource_embedded_minidump_provider.rc.gen)
    file(GENERATE OUTPUT ${CMAKE_CURRENT_BINARY_DIR}/$<CONFIG>/dump_helper_resource_embedded_minidump_provider.rc INPUT ${CMAKE_CURRENT_BINARY_DIR}/dump_helper_resource_embedded_minidump_provider.rc.gen)

    set(CLRDEBUGINFO_RESOURCE_SOURCES ${CMAKE_CURRENT_BINARY_DIR}/dump_helper_resource.rc)
    foreach(CONFIGURATION IN LISTS CMAKE_CONFIGURATION_TYPES CMAKE_BUILD_TYPE)
        list(APPEND CLRDEBUGINFO_RESOURCE_SOURCES ${CMAKE_CURRENT_BINARY_DIR}/${CONFIGURATION}/dump_helper_resource_embedded_minidump_provider.rc)
    endforeach()
    set_source_files_properties(${CLRDEBUGINFO_RESOURCE_SOURCES} PROPERTIES OBJECT_DEPENDS ${CLRDEBUGINFO_RESOURCE_PATH})

    target_sources(coreclr PUBLIC ${CMAKE_CURRENT_BINARY_DIR}/dump_helper_resource.rc)
    target_sources(coreclr_static PUBLIC ${CMAKE_CURRENT_BINARY_DIR}/$<CONFIG>/dump_helper_resource_embedded_minidump_provider.rc)
endif(CLR_CMAKE_TARGET_WIN32)

# add the install targets
if(NOT CLR_CMAKE_HOST_ARCH_WASMARCH)
    install_clr(TARGETS coreclr DESTINATIONS . sharedFramework COMPONENT runtime)
else()
    install_clr(TARGETS coreclr_static DESTINATIONS . sharedFramework COMPONENT runtime)
endif(NOT CLR_CMAKE_HOST_ARCH_WASMARCH)

if(CLR_CMAKE_HOST_MACCATALYST OR CLR_CMAKE_HOST_IOS OR CLR_CMAKE_HOST_TVOS OR CLR_CMAKE_HOST_ANDROID OR CLR_CMAKE_HOST_ARCH_WASMARCH)
    install_clr(TARGETS coreclr_static DESTINATIONS . COMPONENT runtime)
endif(CLR_CMAKE_HOST_MACCATALYST OR CLR_CMAKE_HOST_IOS OR CLR_CMAKE_HOST_TVOS OR CLR_CMAKE_HOST_ANDROID OR CLR_CMAKE_HOST_ARCH_WASMARCH)

# Enable profile guided optimization
add_pgo(coreclr)
