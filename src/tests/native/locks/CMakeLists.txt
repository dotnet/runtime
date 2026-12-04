if(CLR_CMAKE_TARGET_ANDROID OR CLR_CMAKE_TARGET_IOS OR CLR_CMAKE_TARGET_TVOS OR CLR_CMAKE_TARGET_MACCATALYST OR CLR_CMAKE_TARGET_ARCH_WASM)
    return()
endif()

find_package(Threads REQUIRED)

add_executable(NativeLockTestsDriver lock-tests.cpp)
target_include_directories(NativeLockTestsDriver PRIVATE ${CLR_REPO_ROOT_DIR}/src/coreclr/inc)
target_link_libraries(NativeLockTestsDriver PRIVATE Threads::Threads)
install(TARGETS NativeLockTestsDriver DESTINATION bin)
