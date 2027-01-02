add_definitions(-DNO_COR)

set(MDRUNTIME_SOURCES
  mdcolumndescriptors.cpp
  liteweightstgdb.cpp
  mdfileformat.cpp
  metamodel.cpp
  metamodelro.cpp
  noopmetadataimport.cpp
  recordpool.cpp
  mdinternaldisp.cpp
  mdinternalro.cpp
  strongnameinternal.cpp
  stgpool.cpp
  stgpooli.cpp
  stgpoolreadonly.cpp
)

set(MDRUNTIME_HEADERS
  ../../inc/caparser.h
  ../../inc/cor.h
  ../../inc/cordecoderhelpers.h
  ../../inc/corhlpr.h
  ../../inc/corpriv.h
  ../../inc/mdcommon.h
  ../../inc/mdfileformat.h
  ../../inc/pedecoder.h
  ../../inc/posterror.h
  ../compiler/regmeta.h
  ../inc/liteweightstgdb.h
  ../inc/mdcolumndescriptors.h
  ../inc/metamodel.h
  ../inc/metamodelro.h
  ../inc/recordpool.h
  ../inc/stgpool.h
  ../inc/stgpooli.h
  metamodelcolumndefs.h
  mdinternaldisp.h
  mdinternalro.h
)

convert_to_absolute_path(MDRUNTIME_HEADERS ${MDRUNTIME_HEADERS})
convert_to_absolute_path(MDRUNTIME_SOURCES ${MDRUNTIME_SOURCES})

if (CLR_CMAKE_TARGET_WIN32)
    list(APPEND MDRUNTIME_SOURCES ${MDRUNTIME_HEADERS})
endif (CLR_CMAKE_TARGET_WIN32)

add_library_clr(mdruntime_dac ${MDRUNTIME_SOURCES})
set_target_properties(mdruntime_dac PROPERTIES DAC_COMPONENT TRUE)
target_compile_definitions(mdruntime_dac PRIVATE FEATURE_METADATA_PUBLIC_INTERFACES)
target_precompile_headers(mdruntime_dac PRIVATE stdafx.h)

add_library_clr(mdruntime_wks OBJECT ${MDRUNTIME_SOURCES})
target_compile_definitions(mdruntime_wks PRIVATE FEATURE_METADATA_EMIT_ALL)
if (FEATURE_CORPROFILER)
    target_compile_definitions(mdruntime_wks PRIVATE FEATURE_METADATA_PUBLIC_INTERFACES)
elseif (FEATURE_METADATA_UPDATER)
    target_compile_definitions(mdruntime_wks PRIVATE "$<${CLR_NOT_BROWSER_PRODUCTION}:FEATURE_METADATA_PUBLIC_INTERFACES>")
endif()
target_precompile_headers(mdruntime_wks PRIVATE stdafx.h)
add_browser_production_objects(mdruntime_wks)

add_library_clr(mdruntime-dbi ${MDRUNTIME_SOURCES})
set_target_properties(mdruntime-dbi PROPERTIES DBI_COMPONENT TRUE)
target_compile_definitions(mdruntime-dbi PRIVATE FEATURE_METADATA_PUBLIC_INTERFACES)
target_precompile_headers(mdruntime-dbi PRIVATE stdafx.h)

add_library_clr(mdruntime_nohost ${MDRUNTIME_SOURCES})
target_compile_definitions(mdruntime_nohost PRIVATE FEATURE_METADATA_PERMISSION_SETS FEATURE_METADATA_PUBLIC_INTERFACES FEATURE_METADATA_INTERNAL_FIND_TYPEREF_BY_NAME SELF_NO_HOST)
target_precompile_headers(mdruntime_nohost PRIVATE stdafx.h)
