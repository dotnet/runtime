# riscv64 and loongarch64 do not have a separate CID-only asm stub layer yet.
# Forcing FEATURE_DYNAMIC_CODE_COMPILED on keeps the feature matrix consistent with
# the top-level build and avoids unresolved CID/VSD stub symbols at link time.
if (NOT DEFINED FEATURE_DYNAMIC_CODE_COMPILED)
  if (CLR_CMAKE_TARGET_ARCH_RISCV64 OR CLR_CMAKE_TARGET_ARCH_LOONGARCH64)
    set(FEATURE_DYNAMIC_CODE_COMPILED 1)
  endif()
endif()

if (FEATURE_DYNAMIC_CODE_COMPILED)
  set(FEATURE_TIERED_COMPILATION 1)
  set(FEATURE_REJIT 1)
  set(FEATURE_PGO 1)
endif()

if (NOT DEFINED FEATURE_PGO AND CLR_CMAKE_TARGET_ARCH_WASMARCH)
  set(FEATURE_PGO 1)
endif()

if (NOT DEFINED FEATURE_R2R_PGO AND FEATURE_PGO AND CLR_CMAKE_TARGET_ARCH_WASM AND
    CLR_CMAKE_TARGET_BROWSER AND NOT FEATURE_MULTITHREADING)
  set(FEATURE_R2R_PGO 1)
endif()

# On desktop, if dynamic code compiled is false, we still enable static linking so we don't have to add platform manifest entries
# for interpreter library, which is required for the packs build
if (CLR_CMAKE_TARGET_ARCH_WASMARCH OR CLR_CMAKE_TARGET_APPLE_MOBILE OR NOT FEATURE_DYNAMIC_CODE_COMPILED)
  set(FEATURE_STATICALLY_LINKED 1)
endif()

if(FEATURE_MULTITHREADING)
  set(FEATURE_MULTICOREJIT 1)
else()
  set(FEATURE_MULTICOREJIT 0)
endif()

if(CLR_CMAKE_TARGET_TIZEN_LINUX)
  set(FEATURE_GDBJIT_LANGID_CS 1)
endif()

# FEATURE_EVENT_TRACE: Enables the full eventing infrastructure (generated FireEtw* functions,
# EventPipe write calls, ETW on Windows). Set on all platforms except cross-component WASM builds.
if(NOT DEFINED FEATURE_EVENT_TRACE)
  if (NOT (CLR_CROSS_COMPONENTS_BUILD AND CLR_CMAKE_TARGET_ARCH_WASMARCH))
    # Keep clr.featuredefines.props in sync unless the native build provides
    # compatible QCalls for shared CoreLib, as the Browser Production prelink does.
    set(FEATURE_EVENT_TRACE 1)
  endif()
endif(NOT DEFINED FEATURE_EVENT_TRACE)

# FEATURE_EVENTSOURCE_XPLAT: Enables the LTTng-based XplatEventLogger path (LTTNG_TRACE_CONTEXT,
# XplatEventLogger, XplatEventLoggerController, and the generated FireEtXplat* functions).
# Currently Linux-only (excluding Android and OpenHarmony).
if(NOT DEFINED FEATURE_EVENTSOURCE_XPLAT)
  if (CLR_CMAKE_TARGET_LINUX AND NOT CLR_CMAKE_TARGET_ANDROID AND NOT CLR_CMAKE_TARGET_OPENHARMONY AND NOT (CLR_CROSS_COMPONENTS_BUILD AND CLR_CMAKE_TARGET_ARCH_WASMARCH))
    # To actually disable FEATURE_EVENTSOURCE_XPLAT, also change clr.featuredefines.props
    set(FEATURE_EVENTSOURCE_XPLAT 1)
  endif()
endif(NOT DEFINED FEATURE_EVENTSOURCE_XPLAT)

# FEATURE_PERFTRACING: Enables the EventPipe diagnostics subsystem (event sessions, IPC protocol,
# diagnostic server). Set whenever FEATURE_EVENT_TRACE is set, or when threadless perftracing is
# explicitly requested via FEATURE_PERFTRACING_DISABLE_THREADS.
if(NOT DEFINED FEATURE_PERFTRACING)
  if(FEATURE_EVENT_TRACE OR FEATURE_PERFTRACING_DISABLE_THREADS)
    set(FEATURE_PERFTRACING 1)
  endif()
endif(NOT DEFINED FEATURE_PERFTRACING)

if(NOT DEFINED FEATURE_GCGENANALYSIS)
  if(CLR_CMAKE_TARGET_ARCH_WASMARCH)
    set(FEATURE_GCGENANALYSIS 0)
  else()
    set(FEATURE_GCGENANALYSIS 1)
  endif()
endif(NOT DEFINED FEATURE_GCGENANALYSIS)

if(NOT DEFINED FEATURE_DBGIPC)
  if(CLR_CMAKE_HOST_UNIX)
    set(FEATURE_DBGIPC 1)
  endif()
endif(NOT DEFINED FEATURE_DBGIPC)

if(NOT DEFINED FEATURE_CORPROFILER)
  # ICorProfiler isn't supported on non-desktop targets or WASM scenarios
  if(NOT CLR_CMAKE_TARGET_ARCH_WASMARCH
    # AND NOT CLR_CMAKE_TARGET_ANDROID
    # AND NOT CLR_CMAKE_TARGET_APPLE_MOBILE
    )
    set(FEATURE_CORPROFILER 1)
  endif()
endif()

if(NOT DEFINED FEATURE_PROFAPI_ATTACH_DETACH)
  set(FEATURE_PROFAPI_ATTACH_DETACH ${FEATURE_CORPROFILER})
endif()

if(CLR_CMAKE_TARGET_ARCH_WASMARCH)
  # FEATURE_INTERPRETER is already enabled by default
  set(FEATURE_PORTABLE_ENTRYPOINTS 1)
  set(FEATURE_PORTABLE_HELPERS 1)
endif(CLR_CMAKE_TARGET_ARCH_WASMARCH)

# The interpreter stores the activation flag pointer in a 32-bit bytecode operand, so wasm64
# does not support auxiliary modules yet.
if(NOT DEFINED FEATURE_READYTORUN_AUXILIARY_MODULES AND
   CLR_CMAKE_TARGET_BROWSER AND CLR_CMAKE_TARGET_ARCH_WASM)
  set(FEATURE_READYTORUN_AUXILIARY_MODULES 1)
endif()

if(CLR_CMAKE_TARGET_BROWSER OR CLR_CMAKE_TARGET_WASI)
  set(FEATURE_WEBCIL 1)
endif()

if(NOT DEFINED FEATURE_INTERPRETER)
  set(FEATURE_INTERPRETER 0)

  if(NOT CLR_CMAKE_TARGET_ANDROID AND
     (CLR_CMAKE_TARGET_ARCH_AMD64 OR
      CLR_CMAKE_TARGET_ARCH_ARM64 OR
      CLR_CMAKE_TARGET_ARCH_ARM OR
      CLR_CMAKE_TARGET_ARCH_RISCV64 OR
      CLR_CMAKE_TARGET_ARCH_LOONGARCH64))
    set(FEATURE_INTERPRETER $<IF:$<CONFIG:Debug,Checked>,1,0>)
  endif()
endif()

# FEATURE_INTERPRETER_DIRECT_CALLS: In interpreter-only runtimes, the interpreter and GC info encoder
# call the VM's JIT-EE implementation directly instead of through the virtual ICorJitInfo interface.
# JITs and other tools that use ICorJitInfo opt out via the IGNORE_FEATURE_INTERPRETER_DIRECT_CALLS target property.
if(NOT DEFINED FEATURE_INTERPRETER_DIRECT_CALLS)
  set(FEATURE_INTERPRETER_DIRECT_CALLS 0)
  if(NOT FEATURE_DYNAMIC_CODE_COMPILED AND NOT CLR_CROSS_COMPONENTS_BUILD)
    set(FEATURE_INTERPRETER_DIRECT_CALLS ${FEATURE_INTERPRETER})
  endif()
endif()

if(NOT DEFINED FEATURE_STANDALONE_GC)
  set(FEATURE_STANDALONE_GC 1)
endif(NOT DEFINED FEATURE_STANDALONE_GC)

if(NOT DEFINED FEATURE_SINGLE_FILE_DIAGNOSTICS)
  set(FEATURE_SINGLE_FILE_DIAGNOSTICS 1)
endif(NOT DEFINED FEATURE_SINGLE_FILE_DIAGNOSTICS)

if(NOT DEFINED FEATURE_INPROC_CRASHREPORT)
  if(CLR_CMAKE_TARGET_WIN32 OR CLR_CMAKE_TARGET_BROWSER OR CLR_CMAKE_TARGET_WASI)
    # Windows, which requires a different native crash-context implementation.
    # Browser and WASI, which do not provide the required native fatal-signal process model.
    set(FEATURE_INPROC_CRASHREPORT 0)
  else()
    set(FEATURE_INPROC_CRASHREPORT 1)
  endif()
endif(NOT DEFINED FEATURE_INPROC_CRASHREPORT)

if ((CLR_CMAKE_TARGET_WIN32 OR CLR_CMAKE_TARGET_UNIX) AND NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)
  set(FEATURE_COMWRAPPERS 1)
endif()

if (CLR_CMAKE_TARGET_APPLE)
  set(FEATURE_OBJCMARSHAL 1)
endif()

if(CLR_CMAKE_TARGET_ARCH_WASMARCH)
  set(FEATURE_JAVAMARSHAL 0)
elseif(NOT DEFINED FEATURE_JAVAMARSHAL)
  if(CLR_CMAKE_TARGET_ANDROID)
    set(FEATURE_JAVAMARSHAL 1)
  else()
    set(FEATURE_JAVAMARSHAL $<IF:$<CONFIG:Debug,Checked>,1,0>)
  endif()
endif()

if (CLR_CMAKE_TARGET_WIN32)
  set(FEATURE_TYPEEQUIVALENCE 1)
endif(CLR_CMAKE_TARGET_WIN32)

if (NOT CLR_CMAKE_TARGET_ARCH_WASMARCH AND NOT FEATURE_DYNAMIC_CODE_COMPILED)
  set(FEATURE_STUBPRECODE_DYNAMIC_HELPERS 1)
endif()

if (NOT FEATURE_DYNAMIC_CODE_COMPILED)
  set(FEATURE_CORECLR_CACHED_INTERFACE_DISPATCH 1)
  set(FEATURE_CORECLR_VIRTUAL_STUB_DISPATCH 0)
else()
  # Enable cached interface dispatch so that we can test/debug it more easily on non-embedded scenarios (set DOTNET_UseCachedInterfaceDispatch=1)
  # Only enable in chk/debug builds as this support isn't intended for retail use elsewhere
  if (CLR_CMAKE_TARGET_ARCH_AMD64 OR CLR_CMAKE_TARGET_ARCH_ARM64)
    set(FEATURE_CORECLR_CACHED_INTERFACE_DISPATCH $<IF:$<CONFIG:Debug,Checked>,1,0>)
  else()
    set(FEATURE_CORECLR_CACHED_INTERFACE_DISPATCH 0)
  endif()
  set(FEATURE_CORECLR_VIRTUAL_STUB_DISPATCH 1)
endif()

# We use a flush instruction cache to protect reads from the StubPrecodeData/CallCountingStub structures in the stubs.
# This is needed because the StubPrecodeData structure is initialized after the stub code is written, and we need to ensure that
# the reads in the stub happen after the writes to the StubPrecodeData structure. We could do this with a barrier instruction in the stub,
# but that would be more expensive.
set(FEATURE_CORECLR_FLUSH_INSTRUCTION_CACHE_TO_PROTECT_STUB_READS 1)

if (CLR_CMAKE_HOST_UNIX AND CLR_CMAKE_HOST_ARCH_AMD64)
  # Allow 16 byte compare-exchange (cmpxchg16b)
  add_compile_options($<${FEATURE_CORECLR_CACHED_INTERFACE_DISPATCH}:-mcx16>)
endif()
