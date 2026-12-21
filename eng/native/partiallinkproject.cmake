# Use as CMAKE_PROJECT_INCLUDE around add_subdirectory/FetchContent_MakeAvailable of external projects to partially link
# the static libraries they create. partially_link_static_library has to be called from the directory that creates the
# target, so the call is deferred to the end of each directory that calls project().
cmake_language(DEFER CALL partially_link_directory_static_libraries)
