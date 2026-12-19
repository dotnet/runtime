set(CMAKE_INCLUDE_CURRENT_DIR ON)

# Needed due to the munged files being in the binary folders, the set(CMAKE_INCLUDE_CURRENT_DIR ON) is not enough
include_directories(BEFORE ${CMAKE_CURRENT_SOURCE_DIR})
include_directories(${ARCH_SOURCES_DIR})
include_directories(${CMAKE_CURRENT_SOURCE_DIR}/../interop/inc)
if(FEATURE_INPROC_CRASHREPORT)
    include_directories(${CLR_DIR}/debug/crashreport)
endif(FEATURE_INPROC_CRASHREPORT)
include_directories(${CLR_SRC_NATIVE_DIR})
include_directories(${RUNTIME_DIR})

# needed when zLib compression is used
include_directories(${CLR_SRC_NATIVE_DIR}/libs/System.IO.Compression.Native)
include_directories(${CLR_SRC_NATIVE_DIR}/libs/Common)

add_definitions(-DUNICODE)
add_definitions(-D_UNICODE)

if(NOT CLR_CMAKE_TARGET_APPLE AND NOT CLR_CMAKE_TARGET_ARCH_WASMARCH AND NOT CLR_CMAKE_TARGET_OPENBSD)
    add_definitions(-DFEATURE_READONLY_GS_COOKIE)
endif()

if(CLR_CMAKE_TARGET_ANDROID OR CLR_CMAKE_TARGET_OPENBSD)
    # OpenBSD's ld.so cannot resolve native TLS relocations in shared objects and has no
    # __tls_get_addr, so the runtime must use emulated TLS (like Android).
    add_definitions(-DFEATURE_EMULATED_TLS)
endif()

foreach (Config DEBUG CHECKED)
    add_compile_definitions($<$<CONFIG:${Config}>:WRITE_BARRIER_CHECK>)
endforeach (Config)

if(FEATURE_GDBJIT)
    set(VM_SOURCES_GDBJIT
        gdbjit.cpp
    )
    set(VM_HEADERS_GDBJIT
        gdbjit.h
    )
endif(FEATURE_GDBJIT)

if(FEATURE_PERFTRACING)
    set(CORECLR_EVENTPIPE_SHIM_DIR ${CMAKE_CURRENT_SOURCE_DIR}/eventing/eventpipe)
    include_directories(${CORECLR_EVENTPIPE_SHIM_DIR})
endif(FEATURE_PERFTRACING)

add_compile_definitions($<${FEATURE_CORECLR_CACHED_INTERFACE_DISPATCH}:FEATURE_CACHED_INTERFACE_DISPATCH>)
add_compile_definitions($<${FEATURE_CORECLR_VIRTUAL_STUB_DISPATCH}:FEATURE_VIRTUAL_STUB_DISPATCH>)

set(VM_SOURCES_DAC_AND_WKS_COMMON
    appdomain.cpp
    array.cpp
    assembly.cpp
    assemblybinder.cpp
    asynccontinuations.cpp
    binder.cpp
    castcache.cpp
    callcounting.cpp
    cdacplatformmetadata.cpp
    ceeload.cpp
    class.cpp
    classhash.cpp
    classlayoutinfo.cpp
    clsload.cpp
    codeman.cpp
    codeversion.cpp
    conditionalweaktable.cpp
    contractimpl.cpp
    corhost.cpp
    crst.cpp
    debugdebugger.cpp
    debughelp.cpp
    debuginfostore.cpp
    decodemd.cpp
    disassembler.cpp
    dynamicmethod.cpp
    ebr.cpp
    ecall.cpp
    eedbginterfaceimpl.cpp
    eehash.cpp
    eetwain.cpp
    encee.cpp
    excep.cpp
    exinfo.cpp
    exstate.cpp
    externalmemoryhandle.cpp
    field.cpp
    formattype.cpp
    fptrstubs.cpp
    frames.cpp
    gctoclreventsink.cpp
    gcheaputilities.cpp
    gchandleutilities.cpp
    genericdict.cpp
    generics.cpp
    genmeth.cpp
    hash.cpp
    ilinstrumentation.cpp
    ilstubcache.cpp
    ilstubresolver.cpp
    inlinetracking.cpp
    instmethhash.cpp
    jithost.cpp
    jitinterface.cpp
    loaderallocator.cpp
    memberload.cpp
    method.cpp
    methoddescbackpatchinfo.cpp
    methodimpl.cpp
    methoditer.cpp
    methodtable.cpp
    nativeimage.cpp
    object.cpp
    onstackreplacement.cpp
    peassembly.cpp
    peimage.cpp
    perfjitdump.cpp
    perfmap.cpp
    pgo.cpp
    precode_portable.cpp
    precode.cpp
    prestub.cpp
    readytorunstandalonemethodmetadata.cpp
    rejit.cpp
    sigformat.cpp
    siginfo.cpp
    spinlock.cpp
    stackwalk.cpp
    stublink.cpp
    stubmgr.cpp
    syncblk.cpp
    threads.cpp
    tieredcompilation.cpp
    typectxt.cpp
    typedesc.cpp
    typeequivalencehash.cpp
    typehandle.cpp
    typehash.cpp
    typestring.cpp
    util.cpp
    vars.cpp
    versionresilienthashcode.cpp
    virtualcallstub.cpp
    zapsig.cpp
)

set(VM_HEADERS_DAC_AND_WKS_COMMON
    externalmemoryhandle.h
    ../inc/corjit.h
    ../inc/corjitflags.h
    ../inc/corjithost.h
    appdomain.hpp
    appdomain.inl
    array.h
    assembly.hpp
    assemblybinder.h
    asynccontinuations.h
    binder.h
    castcache.h
    callcounting.h
    ceeload.h
    ceeload.inl
    class.h
    class.inl
    classhash.h
    clsload.hpp
    clsload.inl
    codeman.h
    codeman.inl
    codeversion.h
    conditionalweaktable.h
    contractimpl.h
    crst.h
    debugdebugger.h
    debuginfostore.h
    decodemd.h
    disassembler.h
    dynamicmethod.h
    ebr.h
    ecall.h
    eedbginterfaceimpl.h
    eedbginterfaceimpl.inl
    eehash.h
    eehash.inl
    encee.h
    excep.h
    exinfo.h
    exstate.h
    field.h
    fptrstubs.h
    frames.h
    gccover.h
    gctoclreventsink.h
    gcheaputilities.h
    generics.h
    hash.h
    ilinstrumentation.h
    ilstubcache.h
    ilstubresolver.h
    inlinetracking.h
    instmethhash.h
    jithost.h
    jitinterface.h
    loaderallocator.hpp
    loaderallocator.inl
    memberload.h
    method.hpp
    method.inl
    methoddescbackpatchinfo.h
    methodimpl.h
    methoditer.h
    methodtable.h
    methodtable.inl
    object.h
    object.inl
    onstackreplacement.h
    peassembly.h
    peassembly.inl
    peimage.h
    peimage.inl
    peimagelayout.h
    peimagelayout.inl
    perfjitdump.h
    perfmap.h
    pgo.h
    precode_portable.hpp
    precode.h
    rejit.h
    rejit.inl
    sigformat.h
    siginfo.hpp
    spinlock.h
    stackwalk.h
    stublink.h
    stublink.inl
    stubmgr.h
    syncblk.h
    threads.h
    threads.inl
    typectxt.h
    typedesc.h
    typedesc.inl
    typeequivalencehash.hpp
    typehandle.h
    typehandle.inl
    typehash.h
    typehashingalgorithms.h
    typestring.h
    util.hpp
    vars.hpp
    versionresilienthashcode.h
    virtualcallstub.h
    zapsig.h
)

set( GC_SOURCES_DAC_AND_WKS_COMMON
  ../gc/handletable.cpp
  ../gc/handletablecore.cpp
  ../gc/handletablescan.cpp
  ../gc/objecthandle.cpp)

set( GC_HEADERS_DAC_AND_WKS_COMMON
    ../gc/handletable.h
    ../gc/handletable.inl
    ../gc/handletablepriv.h
    ../gc/objecthandle.h)

if(FEATURE_READYTORUN)
    list(APPEND VM_SOURCES_DAC_AND_WKS_COMMON
        readytoruninfo.cpp
    )
    list(APPEND VM_HEADERS_DAC_AND_WKS_COMMON
        readytoruninfo.h
    )
endif(FEATURE_READYTORUN)

if(FEATURE_MULTITHREADING)
    list(APPEND VM_SOURCES_DAC_AND_WKS_COMMON
        threadstatics.cpp
    )
    list(APPEND VM_HEADERS_DAC_AND_WKS_COMMON
        threadstatics.h
    )
endif(FEATURE_MULTITHREADING)

list(APPEND VM_SOURCES_DAC_AND_WKS_COMMON
    pregeneratedstringthunks.cpp
)
list(APPEND VM_HEADERS_DAC_AND_WKS_COMMON
    pregeneratedstringthunks.h
    stringthunkhash.h
)

set(VM_SOURCES_DAC
    ${VM_SOURCES_DAC_AND_WKS_COMMON}
)

set(VM_HEADERS_DAC
    ${VM_HEADERS_DAC_AND_WKS_COMMON}
)

set(GC_SOURCES_DAC
    ${GC_SOURCES_DAC_AND_WKS_COMMON})

set(GC_HEADERS_DAC
    ${GC_HEADERS_DAC_AND_WKS_COMMON})

set(VM_SOURCES_WKS
    ${VM_SOURCES_DAC_AND_WKS_COMMON}
    appdomainnative.cpp
    arraynative.cpp
    assemblynative.cpp
    assemblyprobeextension.cpp
    assemblyspec.cpp
    baseassemblyspec.cpp
    bundle.cpp
    ${RUNTIME_DIR}/CachedInterfaceDispatch.cpp
    CachedInterfaceDispatch_Coreclr.cpp
    ${RUNTIME_DIR}/MathHelpers.cpp
    ${RUNTIME_DIR}/MiscNativeHelpers.cpp
    ${RUNTIME_DIR}/ProcessEnvironment.cpp
    cachelinealloc.cpp
    callconvbuilder.cpp
    callhelpers.cpp
    callstubgenerator.cpp
    clrconfignative.cpp
    clrex.cpp
    comdelegate.cpp
    comdependenthandle.cpp
    comdynamic.cpp
    commodule.cpp
    comsynchronizable.cpp
    comutilnative.cpp
    coreassemblyspec.cpp
    corelib.cpp # <DisablePrecompiledHeaders>true</DisablePrecompiledHeaders>
    customattribute.cpp
    custommarshalerinfo.cpp
    dllimport.cpp
    dllimportcallback.cpp
    dynamicinterfacecastable.cpp
    eeconfig.cpp
    eecontract.cpp
    eepolicy.cpp
    eetoprofinterfaceimpl.cpp
    eventpipeactivityid.cpp
    eventpipeinternal.cpp
    fcall.cpp
    fieldmarshaler.cpp
    finalizerthread.cpp
    cdacstress.cpp
    frozenobjectheap.cpp
    gccover.cpp
    gcenv.ee.cpp
    gcenv.ee.common.cpp
    gchelpers.cpp
    genanalysis.cpp
    hosting.cpp
    hostinformation.cpp
    ilmarshalers.cpp
    instancecalli.cpp
    interopconverter.cpp
    interoputil.cpp
    interpexec.cpp
    interpframeallocator.cpp
    invokeutil.cpp
    jithelpers.cpp
    jitinterfacegen.cpp
    managedmdimport.cpp
    marshalnative.cpp
    methodtablebuilder.cpp
    mlinfo.cpp
    nativeeventsource.cpp
    nativelibrary.cpp
    nativelibrarynative.cpp
    pendingload.cpp
    pinvokeoverride.cpp
    profdetach.cpp
    profilingenumerators.cpp
    profilinghelper.cpp
    proftoeeinterfaceimpl.cpp
    qcall.cpp
    reflectclasswriter.cpp
    reflectioninvocation.cpp
    runtimehandles.cpp
    runtimehelpers.cpp
    simplerwlock.cpp
    stackingallocator.cpp
    stringliteralmap.cpp
    stubcache.cpp
    stubgen.cpp
    stubhelpers.cpp
    syncclean.cpp
    synch.cpp
    tailcallhelp.cpp
    threadsuspend.cpp
    typeparse.cpp
    unsafeaccessors.cpp
    asyncthunks.cpp
    weakreferencenative.cpp
    yieldprocessornormalized.cpp
    ${VM_SOURCES_GDBJIT}
)

if (CLR_CMAKE_TARGET_BROWSER)
    list(REMOVE_ITEM VM_SOURCES_WKS eventpipeinternal.cpp)
endif()

if (FEATURE_MULTICOREJIT)
    list(APPEND VM_SOURCES_WKS
        multicorejit.cpp
        multicorejitplayer.cpp
    )
endif()

if (FEATURE_VARARGS)
    list(APPEND VM_SOURCES_WKS
        clrvarargs.cpp
        varargsnative.cpp
    )
endif()

if (CLR_CMAKE_TARGET_UNIX AND NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)
    list(APPEND VM_SOURCES_WKS
        ${RUNTIME_DIR}/SignalSafeThreadMap.cpp
        unixnativeunwind.cpp
    )

    # The native unwinder uses libunwind: the OS one or the bundled one.
    set(LIBUNWIND_INCLUDE_DIRS)
    if(NOT CLR_CMAKE_USE_SYSTEM_LIBUNWIND)
        set(LIBUNWIND_INCLUDE_DIRS
            ${CLR_SRC_NATIVE_DIR}/external/libunwind/include
            ${CLR_SRC_NATIVE_DIR}/external/libunwind/include/tdep
            ${CLR_ARTIFACTS_OBJ_DIR}/external/libunwind/include
            ${CLR_ARTIFACTS_OBJ_DIR}/external/libunwind/include/tdep)
    elseif(NOT DEFINED ENV{ROOTFS_DIR})
        # The system libunwind comes from /usr/local, not from the OS's own libunwind.h.
        set(LIBUNWIND_INCLUDE_DIRS /usr/local/include)
    elseif(CLR_CMAKE_TARGET_FREEBSD OR CLR_CMAKE_TARGET_OPENBSD)
        set(LIBUNWIND_INCLUDE_DIRS $ENV{ROOTFS_DIR}/usr/local/include)
    endif()

    include(CheckCSourceCompiles)
    include(CheckCXXSourceCompiles)
    set(CMAKE_REQUIRED_INCLUDES ${LIBUNWIND_INCLUDE_DIRS})
    check_c_source_compiles("
    #include <libunwind.h>
    #include <ucontext.h>
    int main(int argc, char **argv)
    {
        unw_context_t libUnwindContext;
        ucontext_t uContext;
        libUnwindContext = uContext;
        return 0;
    }" UNWIND_CONTEXT_IS_UCONTEXT_T)
    check_cxx_source_compiles("
    #include <libunwind.h>
    int main(int argc, char **argv)
    {
        int flag = (int)UNW_AARCH64_X19;
        return 0;
    }" HAVE_UNW_AARCH64_X19)
    unset(CMAKE_REQUIRED_INCLUDES)

    # Register accessors in runtime/unix/NativeContextRegs.h, used when unw_context_t is ucontext_t.
    include(CheckStructHasMember)
    check_struct_has_member("ucontext_t" uc_mcontext.gregs[0] ucontext.h HAVE_GREGSET_T)
    check_struct_has_member("ucontext_t" uc_mcontext.__gregs[0] ucontext.h HAVE___GREGSET_T)

    set(NATIVEUNWIND_DEFINITIONS
        UNWIND_CONTEXT_IS_UCONTEXT_T=$<BOOL:${UNWIND_CONTEXT_IS_UCONTEXT_T}>
        HAVE_GREGSET_T=$<BOOL:${HAVE_GREGSET_T}>
        HAVE___GREGSET_T=$<BOOL:${HAVE___GREGSET_T}>)
    if(HAVE_UNW_AARCH64_X19)
        list(APPEND NATIVEUNWIND_DEFINITIONS HAVE_UNW_AARCH64_X19)
    endif()
    # Applied to the source in vm/wks/CMakeLists.txt, where the target is created.
endif()

# coreclr needs to compile codeman.cpp differently depending on flavor (i.e. dll vs. static lib))
list(REMOVE_ITEM VM_SOURCES_WKS codeman.cpp)

set(VM_HEADERS_WKS
    ${VM_HEADERS_DAC_AND_WKS_COMMON}
    ../inc/jithelpers.h
    appdomainnative.hpp
    arraynative.h
    arraynative.inl
    assemblynative.hpp
    ../inc/assemblyprobeextension.h
    assemblyspec.hpp
    assemblyspecbase.h
    baseassemblyspec.h
    baseassemblyspec.inl
    cachelinealloc.h
    callhelpers.h
    callconvbuilder.hpp
    ceemain.h
    clrconfignative.h
    clrex.h
    comdelegate.h
    comdependenthandle.h
    comdynamic.h
    commodule.h
    comsynchronizable.h
    comutilnative.h
    customattribute.h
    custommarshalerinfo.h
    dllimport.h
    dllimportcallback.h
    eeconfig.h
    eepolicy.h
    eeprofinterfaces.h
    eeprofinterfaces.inl
    eetoprofinterfaceimpl.h
    eetoprofinterfaceimpl.inl
    eventpipeadapter.h
    eventpipeadapter.inc
    eventpipeadaptertypes.h
    eventpipeinternal.h
    fcall.h
    fieldmarshaler.h
    finalizerthread.h
    frozenobjectheap.h
    gcenv.h
    gcenv.os.h
    gchelpers.h
    ilmarshalers.h
    interopconverter.h
    interoputil.h
    interoputil.inl
    interpexec.h
    interpframeallocator.h
    callstubgenerator.h
    invokeutil.h
    managedmdimport.hpp
    marshalnative.h
    methodtablebuilder.h
    mlinfo.h
    corelib.h
    multicorejit.h
    multicorejitimpl.h
    nativeeventsource.h
    pendingload.h
    profdetach.h
    profilingenumerators.h
    profilinghelper.h
    proftoeeinterfaceimpl.h
    proftoeeinterfaceimpl.inl
    qcall.h
    reflectclasswriter.h
    reflectioninvocation.h
    runtimehandles.h
    simplerwlock.hpp
    stackingallocator.h
    stringliteralmap.h
    stubcache.h
    stubgen.h
    stubhelpers.h
    syncclean.hpp
    synch.h
    tailcallhelp.h
    tieredcompilation.h
    threadsuspend.h
    typeparse.h
    weakreferencenative.h
    ${VM_HEADERS_GDBJIT}
)

if (FEATURE_VARARGS)
    list(APPEND VM_HEADERS_WKS
        clrvarargs.h
        varargsnative.h
    )
endif()

if (CLR_CMAKE_TARGET_UNIX AND NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)
    list(APPEND VM_HEADERS_WKS
        ${RUNTIME_DIR}/SignalSafeThreadMap.h
    )
endif()

set(GC_SOURCES_WKS
    ${GC_SOURCES_DAC_AND_WKS_COMMON}
    ../gc/gceventstatus.cpp
    ../gc/gcconfig.cpp
    ../gc/gccommon.cpp
    ../gc/gcscan.cpp
    ../gc/gchandletable.cpp
    ../gc/gcload.cpp
    ../gc/gcbridge.cpp
    ../gc/softwarewritewatch.cpp
    ../gc/handletablecache.cpp)

set(GC_HEADERS_WKS
    ${GC_HEADERS_DAC_AND_WKS_COMMON}
    ../gc/gceventstatus.h
    ../gc/gcconfig.h
    ../gc/gcscan.h
    ../gc/gcbridge.h
    ../gc/gchandletableimpl.h
    ../gc/softwarewritewatch.h)

if(FEATURE_EVENT_TRACE)
    list(APPEND VM_SOURCES_WKS
        eventtrace.cpp
        eventtrace_bulktype.cpp
        eventtrace_gcheap.cpp
        )
    list(APPEND VM_HEADERS_WKS
        eventtracepriv.h
        )
endif(FEATURE_EVENT_TRACE)

#
# Targeted interop scenarios
#
# Shared assets
list(APPEND VM_SOURCES_WKS
    interoplibinterface_shared.cpp
)
list(APPEND VM_HEADERS_WKS
    interoplibinterface.h
)

if(FEATURE_COMWRAPPERS)
    list(APPEND VM_SOURCES_WKS
        interoplibinterface_comwrappers.cpp
        rcwrefcache.cpp
    )
    list(APPEND VM_HEADERS_WKS
        rcwrefcache.h
    )
endif(FEATURE_COMWRAPPERS)

if(FEATURE_OBJCMARSHAL)
    list(APPEND VM_SOURCES_WKS
        interoplibinterface_objc.cpp
    )
endif(FEATURE_OBJCMARSHAL)

if(FEATURE_INPROC_CRASHREPORT AND NOT CLR_CROSS_COMPONENTS_BUILD)
    list(APPEND VM_SOURCES_WKS
        crashreportstackwalker.cpp
    )
endif(FEATURE_INPROC_CRASHREPORT AND NOT CLR_CROSS_COMPONENTS_BUILD)

list(APPEND VM_SOURCES_WKS
    interoplibinterface_java.cpp
)

if(CLR_CMAKE_TARGET_WIN32)

    set(VM_SOURCES_DAC_AND_WKS_WIN32
        amsi.cpp
    )

    set(VM_HEADERS_DAC_AND_WKS_WIN32
        amsi.h
    )

    list(APPEND VM_SOURCES_WKS
        ${VM_SOURCES_DAC_AND_WKS_WIN32}
        # These should not be included for Linux
        dwreport.cpp
        eventreporter.cpp
        rtlfunctions.cpp
    )

    list(APPEND VM_HEADERS_WKS
        ${VM_HEADERS_DAC_AND_WKS_WIN32}
        # These should not be included for Linux
        dwreport.h
        eventreporter.h
        rtlfunctions.h
    )

    # COM interop scenarios
    list(APPEND VM_SOURCES_WKS
        classcompat.cpp
        comcache.cpp
        comcallablewrapper.cpp
        comconnectionpoints.cpp
        cominterfacemarshaler.cpp
        commtmemberinfomap.cpp
        comtoclrcall.cpp
        clrtocomcall.cpp
        dispatchinfo.cpp
        dispparammarshaler.cpp
        olecontexthelpers.cpp
        olevariant.cpp
        runtimecallablewrapper.cpp
        stdinterfaces.cpp
        stdinterfaces_wrapper.cpp
        )
    list(APPEND VM_HEADERS_WKS
        classcompat.h
        comcache.h
        comcallablewrapper.h
        comconnectionpoints.h
        cominterfacemarshaler.h
        commtmemberinfomap.h
        comtoclrcall.h
        clrtocomcall.h
        dispatchinfo.h
        dispparammarshaler.h
        olecontexthelpers.h
        olevariant.h
        runtimecallablewrapper.h
        stdinterfaces.h
        stdinterfaces_internal.h
        )

    list(APPEND VM_SOURCES_DAC
        ${VM_SOURCES_DAC_AND_WKS_WIN32}
    )

    list(APPEND VM_HEADERS_DAC
        ${VM_HEADERS_DAC_AND_WKS_WIN32}
    )

endif(CLR_CMAKE_TARGET_WIN32)

if (FEATURE_PORTABLE_HELPERS)
    set(PORTABLE_SOURCES_DIR "${RUNTIME_DIR}/portable/")
    set(PORTABLE_VM_SOURCES_DIR "./portable/")

    list(APPEND VM_SOURCES_WKS
        ${PORTABLE_SOURCES_DIR}/AllocFast.cpp
        ${PORTABLE_VM_SOURCES_DIR}/AllocSlow.cpp
    )

    if(CLR_CMAKE_TARGET_ARCH_WASMARCH)
    else()
        list(APPEND VM_SOURCES_WKS
            ${PORTABLE_SOURCES_DIR}/WriteBarriers.cpp
        )
    endif()

elseif(CLR_CMAKE_TARGET_WIN32)
    if(CLR_CMAKE_TARGET_ARCH_AMD64)
        set(VM_SOURCES_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/AllocSlow.asm
            ${ARCH_SOURCES_DIR}/AsmHelpers.asm
            ${ARCH_SOURCES_DIR}/CachedInterfaceDispatchCoreCLR.asm
            ${ARCH_SOURCES_DIR}/ComCallPreStub.asm
            ${ARCH_SOURCES_DIR}/getstate.asm
            ${ARCH_SOURCES_DIR}/JitHelpers_Fast.asm
            ${ARCH_SOURCES_DIR}/JitHelpers_FastWriteBarriers.asm
            ${ARCH_SOURCES_DIR}/JitHelpers_Slow.asm
            ${ARCH_SOURCES_DIR}/patchedcode.asm
            ${ARCH_SOURCES_DIR}/PInvokeStubs.asm
            ${ARCH_SOURCES_DIR}/RedirectedHandledJITCase.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/StubDispatch.asm
            ${ARCH_SOURCES_DIR}/ThePreStubAMD64.asm
            ${ARCH_SOURCES_DIR}/thunktemplates.asm
            ${ARCH_SOURCES_DIR}/Context.asm
            ${ARCH_SOURCES_DIR}/ExternalMethodFixupThunk.asm
            ${ARCH_SOURCES_DIR}/UMThunkStub.asm
            ${ARCH_SOURCES_DIR}/VirtualCallStubAMD64.asm
            ${ARCH_SOURCES_DIR}/StubPrecodeDynamicHelpers.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/AllocFast.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/EHHelpers.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/MiscStubs.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/WriteBarriers.asm
        )

        set(VM_HEADERS_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/asmconstants.h
        )
    elseif(CLR_CMAKE_TARGET_ARCH_I386)
        set(VM_SOURCES_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/RedirectedHandledJITCase.asm
            ${ARCH_SOURCES_DIR}/AllocSlow.asm
            ${ARCH_SOURCES_DIR}/asmhelpers.asm
            ${ARCH_SOURCES_DIR}/jithelp.asm
            ${ARCH_SOURCES_DIR}/PInvokeStubs.asm
            ${ARCH_SOURCES_DIR}/thunktemplates.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/AllocFast.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/EHHelpers.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/MiscStubs.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/WriteBarriers.asm
            )

        set(VM_HEADERS_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/asmconstants.h
        )
    elseif(CLR_CMAKE_TARGET_ARCH_ARM64)
        set(VM_SOURCES_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/AllocSlow.asm
            ${ARCH_SOURCES_DIR}/AsmHelpers.asm
            ${ARCH_SOURCES_DIR}/patchedcode.asm
            ${ARCH_SOURCES_DIR}/PInvokeStubs.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/StubDispatch.asm
            ${ARCH_SOURCES_DIR}/thunktemplates.asm
            ${ARCH_SOURCES_DIR}/CachedInterfaceDispatchCoreCLR.asm
            ${ARCH_SOURCES_DIR}/StubPrecodeDynamicHelpers.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/AllocFast.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/EHHelpers.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/MiscStubs.asm
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/WriteBarriers.asm
            )

        set(VM_HEADERS_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/asmconstants.h
        )
    endif()

    set(ASM_SUFFIX asm)
else()

    if(CLR_CMAKE_TARGET_ARCH_AMD64)
        set(VM_SOURCES_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/AllocSlow.S
            ${ARCH_SOURCES_DIR}/asmhelpers.S
            ${ARCH_SOURCES_DIR}/CachedInterfaceDispatchCoreCLR.S
            ${ARCH_SOURCES_DIR}/externalmethodfixupthunk.S
            ${ARCH_SOURCES_DIR}/getstate.S
            ${ARCH_SOURCES_DIR}/jithelpers_fast.S
            ${ARCH_SOURCES_DIR}/jithelpers_fastwritebarriers.S
            ${ARCH_SOURCES_DIR}/jithelpers_slow.S
            ${ARCH_SOURCES_DIR}/patchedcode.S
            ${ARCH_SOURCES_DIR}/pinvokestubs.S
            ${ARCH_SOURCES_DIR}/redirectedhandledjitcase.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/StubDispatch.S
            ${ARCH_SOURCES_DIR}/theprestubamd64.S
            ${ARCH_SOURCES_DIR}/thunktemplates.S
            ${ARCH_SOURCES_DIR}/Context.S
            ${ARCH_SOURCES_DIR}/unixasmhelpers.S
            ${ARCH_SOURCES_DIR}/umthunkstub.S
            ${ARCH_SOURCES_DIR}/virtualcallstubamd64.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/AllocFast.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/EHHelpers.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/MiscStubs.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/WriteBarriers.S
            ${ARCH_SOURCES_DIR}/StubPrecodeDynamicHelpers.S
        )
    elseif(CLR_CMAKE_TARGET_ARCH_ARM)
        set(VM_SOURCES_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/AllocSlow.S
            ${ARCH_SOURCES_DIR}/asmhelpers.S
            ${ARCH_SOURCES_DIR}/ehhelpers.S
            ${ARCH_SOURCES_DIR}/patchedcode.S
            ${ARCH_SOURCES_DIR}/pinvokestubs.S
            ${ARCH_SOURCES_DIR}/thunktemplates.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/AllocFast.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/EHHelpers.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/MiscStubs.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/WriteBarriers.S
        )
    elseif(CLR_CMAKE_TARGET_ARCH_ARM64)
        set(VM_SOURCES_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/AllocSlow.S
            ${ARCH_SOURCES_DIR}/asmhelpers.S
            ${ARCH_SOURCES_DIR}/CachedInterfaceDispatchCoreCLR.S
            ${ARCH_SOURCES_DIR}/patchedcode.S
            ${ARCH_SOURCES_DIR}/pinvokestubs.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/StubDispatch.S
            ${ARCH_SOURCES_DIR}/thunktemplates.S
            ${ARCH_SOURCES_DIR}/StubPrecodeDynamicHelpers.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/AllocFast.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/EHHelpers.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/MiscStubs.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/WriteBarriers.S
        )
    elseif(CLR_CMAKE_TARGET_ARCH_LOONGARCH64)
        set(VM_SOURCES_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/AllocSlow.S
            ${ARCH_SOURCES_DIR}/asmhelpers.S
            ${ARCH_SOURCES_DIR}/pinvokestubs.S
            ${ARCH_SOURCES_DIR}/thunktemplates.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/AllocFast.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/EHHelpers.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/MiscStubs.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/WriteBarriers.S
        )
    elseif(CLR_CMAKE_TARGET_ARCH_RISCV64)
        set(VM_SOURCES_WKS_ARCH_ASM
            ${ARCH_SOURCES_DIR}/AllocSlow.S
            ${ARCH_SOURCES_DIR}/asmhelpers.S
            ${ARCH_SOURCES_DIR}/pinvokestubs.S
            ${ARCH_SOURCES_DIR}/thunktemplates.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/AllocFast.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/EHHelpers.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/MiscStubs.S
            ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/WriteBarriers.S
        )
    endif()

    set(ASM_SUFFIX S)
endif()

if(CLR_CMAKE_TARGET_ARCH_AMD64)
    set(VM_SOURCES_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/cgenamd64.cpp
        ${ARCH_SOURCES_DIR}/excepamd64.cpp
        ${ARCH_SOURCES_DIR}/stublinkeramd64.cpp
    )

    set(VM_HEADERS_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/asmconstants.h
        ${ARCH_SOURCES_DIR}/cgencpu.h
        ${ARCH_SOURCES_DIR}/excepcpu.h
        ${ARCH_SOURCES_DIR}/stublinkeramd64.h
    )

    set(VM_SOURCES_WKS_ARCH
        ${ARCH_SOURCES_DIR}/profiler.cpp
        exceptionhandling.cpp
        gcinfodecoder.cpp
        writebarriermanager.cpp
    )

    set(VM_HEADERS_WKS_ARCH
        exceptionhandling.h
    )
elseif(CLR_CMAKE_TARGET_ARCH_I386)
    set(VM_SOURCES_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/cgenx86.cpp
        ${ARCH_SOURCES_DIR}/excepx86.cpp
        ${ARCH_SOURCES_DIR}/stublinkerx86.cpp
    )

    set(VM_HEADERS_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/cgencpu.h
        ${ARCH_SOURCES_DIR}/excepcpu.h
        ${ARCH_SOURCES_DIR}/stublinkerx86.h
    )

    set(VM_SOURCES_WKS_ARCH
        ${ARCH_SOURCES_DIR}/jitinterfacex86.cpp
        ${ARCH_SOURCES_DIR}/profiler.cpp
        exceptionhandling.cpp
        gcinfodecoder.cpp
    )

    set(VM_HEADERS_WKS_ARCH
        exceptionhandling.h
    )
elseif(CLR_CMAKE_TARGET_ARCH_ARM)
    set(VM_SOURCES_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/exceparm.cpp
        ${ARCH_SOURCES_DIR}/stubs.cpp
    )

    set(VM_HEADERS_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/asmconstants.h
        ${ARCH_SOURCES_DIR}/excepcpu.h
        ${ARCH_SOURCES_DIR}/virtualcallstubcpu.hpp
    )

    set(VM_SOURCES_WKS_ARCH
        ${ARCH_SOURCES_DIR}/profiler.cpp
        ${ARCH_SOURCES_DIR}/singlestepper.cpp
        exceptionhandling.cpp
        gcinfodecoder.cpp
    )

    set(VM_HEADERS_WKS_ARCH
        exceptionhandling.h
    )
elseif(CLR_CMAKE_TARGET_ARCH_ARM64)
    set(VM_SOURCES_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/stubs.cpp
        exceptionhandling.cpp
    )

    set(VM_HEADERS_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/virtualcallstubcpu.hpp
        exceptionhandling.h
    )

    set(VM_SOURCES_WKS_ARCH
        ${ARCH_SOURCES_DIR}/profiler.cpp
        gcinfodecoder.cpp
        writebarriermanager.cpp
    )

    if(CLR_CMAKE_HOST_UNIX)
        list(APPEND VM_SOURCES_WKS_ARCH
            ${ARCH_SOURCES_DIR}/singlestepper.cpp
        )
    endif(CLR_CMAKE_HOST_UNIX)
elseif(CLR_CMAKE_TARGET_ARCH_LOONGARCH64)
    set(VM_SOURCES_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/stubs.cpp
        exceptionhandling.cpp
    )

    set(VM_HEADERS_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/virtualcallstubcpu.hpp
        exceptionhandling.h
    )

    set(VM_SOURCES_WKS_ARCH
        ${ARCH_SOURCES_DIR}/profiler.cpp
        ${ARCH_SOURCES_DIR}/singlestepper.cpp
        gcinfodecoder.cpp
    )
elseif(CLR_CMAKE_TARGET_ARCH_RISCV64)
    set(VM_SOURCES_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/stubs.cpp
        exceptionhandling.cpp
    )

    set(VM_HEADERS_DAC_AND_WKS_ARCH
        ${ARCH_SOURCES_DIR}/virtualcallstubcpu.hpp
        exceptionhandling.h
    )

    set(VM_SOURCES_WKS_ARCH
        ${ARCH_SOURCES_DIR}/profiler.cpp
        ${ARCH_SOURCES_DIR}/singlestepper.cpp
        gcinfodecoder.cpp
    )
elseif(CLR_CMAKE_TARGET_ARCH_WASMARCH)
    set(VM_HEADERS_WKS_ARCH_ASM
        ${ARCH_SOURCES_DIR}/entrypoints.h
        ${ARCH_SOURCES_DIR}/asmconstants.h
    )
    set(VM_SOURCES_WKS_ARCH_ASM
        ${ARCH_SOURCES_DIR}/dynamichelpers.S
    )
    set(VM_SOURCES_WKS_ARCH
        ${RUNTIME_DIR}/${ARCH_SOURCES_DIR}/writebarriers.cpp
        ${ARCH_SOURCES_DIR}/profiler.cpp
        ${ARCH_SOURCES_DIR}/helpers.cpp
        ${ARCH_SOURCES_DIR}/dynamichelpers.cpp
        exceptionhandling.cpp
        gcinfodecoder.cpp
    )
    if (CLR_CMAKE_TARGET_BROWSER)
        list(APPEND VM_SOURCES_WKS_ARCH
            ${ARCH_SOURCES_DIR}/browserprofiler.cpp
        )
    endif(CLR_CMAKE_TARGET_BROWSER)
    if (GEN_PINVOKE)
        add_compile_definitions(GEN_PINVOKE=1)
    endif(GEN_PINVOKE)
endif()

set(VM_SOURCES_DAC_ARCH
    exceptionhandling.cpp
)

set(VM_HEADERS_DAC_ARCH
    exceptionhandling.h
)

list(APPEND VM_SOURCES_WKS
    ${VM_SOURCES_WKS_ARCH}
    ${VM_SOURCES_DAC_AND_WKS_ARCH}
)

list(APPEND VM_HEADERS_WKS
    ${VM_HEADERS_WKS_ARCH}
    ${VM_HEADERS_DAC_AND_WKS_ARCH}
)

list(APPEND VM_SOURCES_DAC
    ${VM_SOURCES_DAC_ARCH}
    ${VM_SOURCES_DAC_AND_WKS_ARCH}
)

list(APPEND VM_HEADERS_DAC
    ${VM_HEADERS_DAC_ARCH}
    ${VM_HEADERS_DAC_AND_WKS_ARCH}
)

list(APPEND VM_SOURCES_WKS
     ${GC_SOURCES_WKS}
)

list(APPEND VM_HEADERS_WKS
     ${GC_HEADERS_WKS}
)

# The DAC does need GC sources in order to link correctly, even if
# it's not used.
list(APPEND VM_SOURCES_DAC
    ${GC_SOURCES_DAC}
)

list(APPEND VM_HEADERS_DAC
    ${GC_HEADERS_DAC}
)

if (CLR_CMAKE_TARGET_WIN32)
    list(APPEND VM_SOURCES_WKS ${VM_HEADERS_WKS})
    list(APPEND VM_SOURCES_WKS ${VM_HEADERS_WKS_ARCH_ASM})
    list(APPEND VM_SOURCES_DAC ${VM_HEADERS_DAC})
endif(CLR_CMAKE_TARGET_WIN32)

# these two files we need to compile differently for standalone and mergeable flavors of WKS
set (VM_SOURCES_WKS_SPECIAL
    codeman.cpp
    ceemain.cpp
    peimagelayout.cpp
)

list(APPEND VM_SOURCES_DAC
    peimagelayout.cpp
)

# gcdecode.cpp is included by both JIT and VM. to avoid duplicate definitions we need to
# treat it in a special way when statically linking with both VM and JIT
if(CLR_CMAKE_TARGET_ARCH_I386)
    list(APPEND VM_SOURCES_DAC
        gcdecode.cpp
    )
    list(APPEND VM_SOURCES_WKS_SPECIAL
        gcdecode.cpp
    )
endif()

convert_to_absolute_path(VM_SOURCES_WKS ${VM_SOURCES_WKS})
convert_to_absolute_path(VM_SOURCES_WKS_ARCH_ASM ${VM_SOURCES_WKS_ARCH_ASM})
convert_to_absolute_path(VM_SOURCES_DAC ${VM_SOURCES_DAC})
convert_to_absolute_path(VM_SOURCES_WKS_SPECIAL ${VM_SOURCES_WKS_SPECIAL})

set(GC_WKS_SVR_SOURCES
    ../gc/gcee.cpp
    ../gc/gc.cpp
    ../gc/init.cpp
    ../gc/no_gc.cpp
    ../gc/finalization.cpp
    ../gc/dynamic_tuning.cpp
    ../gc/region_free_list.cpp
    ../gc/region_allocator.cpp
    ../gc/memory.cpp
    ../gc/sweep.cpp
    ../gc/collect.cpp
    ../gc/diagnostics.cpp
    ../gc/dynamic_heap_count.cpp
    ../gc/card_table.cpp
    ../gc/relocate_compact.cpp
    ../gc/mark_phase.cpp
    ../gc/background.cpp
    ../gc/interface.cpp
    ../gc/allocation.cpp
    ../gc/plan_phase.cpp
    ../gc/regions_segments.cpp
    )

add_library_clr(vm_gc_wks OBJECT ${GC_WKS_SVR_SOURCES})
target_precompile_headers(vm_gc_wks PRIVATE [["common.h"]])
target_compile_definitions(vm_gc_wks PRIVATE GC_DESCRIPTOR)
add_dependencies(vm_gc_wks eventing_headers)
add_pgo(vm_gc_wks)

if(FEATURE_SVR_GC)
    add_library_clr(vm_gc_svr OBJECT ${GC_WKS_SVR_SOURCES})
    target_precompile_headers(vm_gc_svr PRIVATE [["common.h"]])
    target_compile_definitions(vm_gc_svr PRIVATE GC_DESCRIPTOR SERVER_GC)
    add_dependencies(vm_gc_svr eventing_headers)
    add_pgo(vm_gc_svr)
endif()

if (NOT CLR_CMAKE_TARGET_ARCH_WASMARCH)
    add_library_clr(cee_dac ${VM_SOURCES_DAC})
    add_dependencies(cee_dac eventing_headers)
    set_target_properties(cee_dac PROPERTIES DAC_COMPONENT TRUE)
    target_precompile_headers(cee_dac PRIVATE [["common.h"]])
endif()

add_subdirectory(wks)

if(FEATURE_PERFTRACING)
    add_subdirectory(eventing)
endif(FEATURE_PERFTRACING)

add_subdirectory(datadescriptor)
