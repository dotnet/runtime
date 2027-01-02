set(MDCOMPILER_SOURCES
  assemblymd.cpp
  assemblymd_emit.cpp
  custattr_import.cpp
  custattr_emit.cpp
  disp.cpp
  emit.cpp
  filtermanager.cpp
  helper.cpp
  import.cpp
  importhelper.cpp
  mdutil.cpp
  regmeta.cpp
  regmeta_compilersupport.cpp
  regmeta_emit.cpp
  regmeta_import.cpp
  regmeta_imetadatatables.cpp
  regmeta_vm.cpp
)

set(MDCOMPILER_HEADERS
  ../../inc/corhdr.h
  ../../inc/corpriv.h
  ../../inc/mdcommon.h
  ../../inc/metadata.h
  ../../inc/posterror.h
  ../../inc/sstring.h
  ../../inc/switches.h
  ../inc/cahlprinternal.h
  ../inc/mdlog.h
  ../inc/metamodelrw.h
  ../inc/rwutil.h
  ../inc/stgio.h
  custattr.h
  disp.h
  filtermanager.h
  importhelper.h
  mdutil.h
  regmeta.h
)

convert_to_absolute_path(MDCOMPILER_SOURCES ${MDCOMPILER_SOURCES})
convert_to_absolute_path(MDCOMPILER_HEADERS ${MDCOMPILER_HEADERS})

if (CLR_CMAKE_TARGET_WIN32)
    list(APPEND MDCOMPILER_SOURCES ${MDCOMPILER_HEADERS})
endif()

add_library_clr(mdcompiler_dac ${MDCOMPILER_SOURCES})
set_target_properties(mdcompiler_dac PROPERTIES DAC_COMPONENT TRUE)
target_compile_definitions(mdcompiler_dac PRIVATE FEATURE_METADATA_PUBLIC_INTERFACES)
target_precompile_headers(mdcompiler_dac PRIVATE stdafx.h)

add_library_clr(mdcompiler_wks OBJECT ${MDCOMPILER_SOURCES})
target_compile_definitions(mdcompiler_wks PRIVATE FEATURE_METADATA_EMIT_ALL)
if (FEATURE_CORPROFILER)
    target_compile_definitions(mdcompiler_wks PRIVATE FEATURE_METADATA_PUBLIC_INTERFACES)
elseif (FEATURE_METADATA_UPDATER)
    target_compile_definitions(mdcompiler_wks PRIVATE "$<${CLR_NOT_BROWSER_PRODUCTION}:FEATURE_METADATA_PUBLIC_INTERFACES>")
endif()
target_precompile_headers(mdcompiler_wks PRIVATE stdafx.h)
add_browser_production_objects(mdcompiler_wks)

add_library_clr(mdcompiler-dbi ${MDCOMPILER_SOURCES})
set_target_properties(mdcompiler-dbi PROPERTIES DBI_COMPONENT TRUE)
target_compile_definitions(mdcompiler-dbi PRIVATE FEATURE_METADATA_PUBLIC_INTERFACES)
target_precompile_headers(mdcompiler-dbi PRIVATE stdafx.h)

add_library_clr(mdcompiler_nohost ${MDCOMPILER_SOURCES})
target_compile_definitions(mdcompiler_nohost PRIVATE FEATURE_METADATA_PERMISSION_SETS FEATURE_METADATA_PUBLIC_INTERFACES SELF_NO_HOST)
target_precompile_headers(mdcompiler_nohost PRIVATE stdafx.h)
