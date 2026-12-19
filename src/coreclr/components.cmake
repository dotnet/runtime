# Define all the individually buildable components of the CoreCLR build and their respective targets
add_component(jit)
add_component(wasmjit)
add_component(alljits)
add_component(hosts)
add_component(runtime)
add_component(nativeaot)
add_component(spmi)
add_component(debug)
add_component(cdac)

# Define coreclr_all as the fallback component and make every component depend on this component.
set(CMAKE_INSTALL_DEFAULT_COMPONENT_NAME coreclr_misc)
add_component(coreclr_misc)
add_dependencies(runtime coreclr_misc)

# The runtime build requires the clrjit build
add_dependencies(runtime jit)

# The runtime build requires the debugger tools builds
add_dependencies(runtime debug)

add_dependencies(runtime hosts)
