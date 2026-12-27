set(CMAKE_INCLUDE_CURRENT_DIR OFF)

# cDAC contract descriptor

if(CDAC_BUILD_TOOL_BINARY_PATH AND "${CLR_DOTNET_RID}" STREQUAL "")
  message(FATAL_ERROR "CLR_DOTNET_RID is not set. Please ensure it is being set to the portable RID of the target platform by runtime.proj.")
endif()
configure_file(configure.h.in ${CMAKE_CURRENT_BINARY_DIR}/configure.h)

function(add_vm_data_descriptor name contract suffix)
  set(target ${name}${suffix})
  set(descriptor_interface ${target}_interface)
  add_library(${descriptor_interface} INTERFACE)
  target_include_directories(${descriptor_interface} INTERFACE ${ARGN})
  add_dependencies(${descriptor_interface} cee_wks_core${suffix})
  if (name STREQUAL "cdac_contract_descriptor")
    target_compile_definitions(${descriptor_interface} INTERFACE FEATURE_METADATA_INTERNAL_APIS)
    set(export_option EXPORT_VISIBLE)
  elseif (name STREQUAL "gc_svr_descriptor")
    target_compile_definitions(${descriptor_interface} INTERFACE SERVER_GC)
  endif()
  if (suffix)
    configure_browser_production_target(${descriptor_interface} INTERFACE)
  endif()
  generate_data_descriptors(
      LIBRARY_NAME ${target}
      CONTRACT_NAME ${contract}
      INTERFACE_TARGET ${descriptor_interface}
      ${export_option})
  if (suffix)
    set_property(TARGET ${target} PROPERTY EXCLUDE_FROM_ALL TRUE)
    if (TARGET ${target}_temp)
      set_property(TARGET ${target}_temp PROPERTY EXCLUDE_FROM_ALL TRUE)
    endif()
  endif()
endfunction()

function(add_vm_data_descriptors suffix)
  add_vm_data_descriptor(cdac_contract_descriptor DotNetRuntimeContractDescriptor "${suffix}"
      ${CMAKE_CURRENT_SOURCE_DIR} ${CMAKE_CURRENT_BINARY_DIR})
  add_vm_data_descriptor(gc_wks_descriptor GCContractDescriptorWKS "${suffix}"
      ${CLR_DIR}/gc/datadescriptor ${CLR_DIR}/gc)
  if (FEATURE_SVR_GC)
    add_vm_data_descriptor(gc_svr_descriptor GCContractDescriptorSVR "${suffix}"
        ${CLR_DIR}/gc/datadescriptor ${CLR_DIR}/gc)
  endif()
endfunction()

add_vm_data_descriptors("")
if (CLR_CMAKE_TARGET_BROWSER)
  add_vm_data_descriptors(_browser_production)
endif()
