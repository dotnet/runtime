project(browserhost)

set(SOURCES
    browserhost.cpp
)

add_library(browserhost OBJECT ${SOURCES})

install_bootstrapper_object(browserhost aotsdk)
