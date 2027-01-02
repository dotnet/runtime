project(SwiftStructSizes)
include ("${CLR_INTEROP_TEST_ROOT}/Interop.cmake")

add_library(SwiftStructSizes SHARED SwiftStructSizes.cpp)

install(TARGETS SwiftStructSizes DESTINATION bin)
