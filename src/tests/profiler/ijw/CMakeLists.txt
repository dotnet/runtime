# The native test build discovers this directory independently of ijw.csproj.
# Match Interop/CMakeLists.txt, which only builds the IJW host for non-ARM64 Windows tests.
if (CLR_CMAKE_TARGET_WIN32 AND NOT CLR_CMAKE_HOST_ARCH_ARM64)
    project (IjwProfileeDll)
    include(${CLR_ENG_NATIVE_DIR}/ijw/IJW.cmake)

    include_directories( ${INC_PLATFORM_DIR} )
    set(SOURCES IjwProfileeDll.cpp)

    # add the shared library
    add_library (IjwProfileeDll SHARED ${SOURCES})
    target_link_libraries(IjwProfileeDll PRIVATE ${LINK_LIBRARIES_ADDITIONAL})
    add_ijw_msbuild_project_properties(IjwProfileeDll ijwhost)

    # add the install targets
    install (TARGETS IjwProfileeDll DESTINATION bin)
endif()
