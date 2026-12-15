// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "classfactory.h"
#include "eltprofiler/slowpatheltprofiler.h"
#include "elttransitions/elttransitions.h"
#include "enumthreadsprofiler/enumthreadsprofiler.h"
#include "eventpipeprofiler/eventpipereadingprofiler.h"
#include "eventpipeprofiler/eventpipewritingprofiler.h"
#include "exceptionprofiler/exceptionprofiler.h"
#include "getappdomainstaticaddress/getappdomainstaticaddress.h"
#include "gcallocateprofiler/gcallocateprofiler.h"
#include "nongcheap/nongcheap.h"
#include "gcbasicprofiler/gcbasicprofiler.h"
#include "gcheapenumerationprofiler/gcheapenumerationprofiler.h"
#include "gcprofiler/gcprofiler.h"
#include "handlesprofiler/handlesprofiler.h"
#include "ijw/ijwprofiler.h"
#include "instrumentedilmap/instrumentedilmap.h"
#include "metadatagetdispenser/metadatagetdispenser.h"
#include "nullprofiler/nullprofiler.h"
#include "rejitprofiler/rejitprofiler.h"
#include "releaseondetach/releaseondetach.h"
#include "runtimeasyncapis/runtimeasyncapisprofiler.h"
#include "runtimeasyncelt/runtimeasynceltprofiler.h"
#include "runtimeasynctypes/runtimeasynctypesprofiler.h"
#include "transitions/transitions.h"
#include "multiple/multiple.h"
#include "inlining/inlining.h"
#include "moduleload/moduleload.h"
#include "assemblyprofiler/assemblyprofiler.h"
#include "classload/classload.h"
#include "dynamicjitoptimization/dynamicjitoptimization.h"
#include "gcskipobjectsallocatedbyclasscallbackprofiler/gcskipobjectsallocatedbyclasscallbackprofiler.h"

ClassFactory::ClassFactory(REFCLSID clsid) : refCount(0), clsid(clsid)
{
}

ClassFactory::~ClassFactory()
{
}

HRESULT STDMETHODCALLTYPE ClassFactory::QueryInterface(REFIID riid, void **ppvObject)
{
    if (riid == IID_IUnknown || riid == IID_IClassFactory)
    {
        *ppvObject = this;
        this->AddRef();
        return S_OK;
    }

    *ppvObject = nullptr;
    return E_NOINTERFACE;
}

ULONG STDMETHODCALLTYPE ClassFactory::AddRef()
{
    return std::atomic_fetch_add(&this->refCount, 1) + 1;
}

ULONG STDMETHODCALLTYPE ClassFactory::Release()
{
    int count = std::atomic_fetch_sub(&this->refCount, 1) - 1;
    if (count <= 0)
    {
        delete this;
    }

    return count;
}

HRESULT STDMETHODCALLTYPE ClassFactory::CreateInstance(IUnknown *pUnkOuter, REFIID riid, void **ppvObject)
{
    if (pUnkOuter != nullptr)
    {
        *ppvObject = nullptr;
        return CLASS_E_NOAGGREGATION;
    }

	Profiler* profiler = nullptr;
    if (clsid == GCAllocateProfiler::GetClsid())
    {
        profiler = new GCAllocateProfiler();
    }
    else if (clsid == NonGcHeapProfiler::GetClsid())
    {
        profiler = new NonGcHeapProfiler();
    }
    else if (clsid == GCBasicProfiler::GetClsid())
    {
        profiler = new GCBasicProfiler();
    }
    else if (clsid == ReJITProfiler::GetClsid())
    {
        profiler = new ReJITProfiler();
    }
    else if (clsid == EventPipeReadingProfiler::GetClsid())
    {
        profiler = new EventPipeReadingProfiler();
    }
    else if (clsid == EventPipeWritingProfiler::GetClsid())
    {
        profiler = new EventPipeWritingProfiler();
    }
    else if (clsid == ExceptionProfiler::GetClsid())
    {
        profiler = new ExceptionProfiler();
    }
    else if (clsid == MetaDataGetDispenser::GetClsid())
    {
        profiler = new MetaDataGetDispenser();
    }
    else if (clsid == GetAppDomainStaticAddress::GetClsid())
    {
        profiler = new GetAppDomainStaticAddress();
    }
    else if (clsid == SlowPathELTProfiler::GetClsid())
    {
        profiler = new SlowPathELTProfiler();
    }
    else if (clsid == EltTransitions::GetClsid())
    {
        profiler = new EltTransitions();
    }
    else if (clsid == GCProfiler::GetClsid())
    {
        profiler = new GCProfiler();
    }
    else if (clsid == ReleaseOnDetach::GetClsid())
    {
        profiler = new ReleaseOnDetach();
    }
    else if (clsid == InstrumentedILMapProfiler::GetClsid())
    {
        profiler = new InstrumentedILMapProfiler();
    }
    else if (clsid == RuntimeAsyncApisProfiler::GetClsid())
    {
        profiler = new RuntimeAsyncApisProfiler();
    }
    else if (clsid == RuntimeAsyncELTProfiler::GetClsid())
    {
        profiler = new RuntimeAsyncELTProfiler();
    }
    else if (clsid == RuntimeAsyncTypesProfiler::GetClsid())
    {
        profiler = new RuntimeAsyncTypesProfiler();
    }
    else if (clsid == Transitions::GetClsid())
    {
        profiler = new Transitions();
    }
    else if (clsid == NullProfiler::GetClsid())
    {
        profiler = new NullProfiler();
    }
    else if (clsid == MultiplyLoaded::GetClsid())
    {
        profiler = new MultiplyLoaded();
    }
    else if (clsid == InliningProfiler::GetClsid())
    {
        profiler = new InliningProfiler();
    }
    else if (clsid == HandlesProfiler::GetClsid())
    {
        profiler = new HandlesProfiler();
    }
    else if (clsid == ModuleLoad::GetClsid())
    {
        profiler = new ModuleLoad();
    }
    else if (clsid == AssemblyProfiler::GetClsid())
    {
        profiler = new AssemblyProfiler();
    }
    else if (clsid == GCHeapEnumerationProfiler::GetClsid())
    {
        profiler = new GCHeapEnumerationProfiler();
    }
    else if (clsid == EnumThreadsProfiler::GetClsid())
    {
        profiler = new EnumThreadsProfiler();
    }
    else if (clsid == ClassLoad::GetClsid())
    {
        profiler = new ClassLoad();
    }
    else if (clsid == DynamicJitOptimizations::GetClsid())
    {
        profiler = new DynamicJitOptimizations();
    }
    else if (clsid == GCSkipObjectsAllocatedByClassCallbackProfiler::GetClsid())
    {
        profiler = new GCSkipObjectsAllocatedByClassCallbackProfiler();
    }
    else if (clsid == IjwProfiler::GetClsid())
    {
        profiler = new IjwProfiler();
    }
    else
    {
        printf("No profiler found in ClassFactory::CreateInstance. Did you add your profiler to the list?\n");
        return E_FAIL;
    }

    return profiler->QueryInterface(riid, ppvObject);
}

HRESULT STDMETHODCALLTYPE ClassFactory::LockServer(BOOL fLock)
{
    return S_OK;
}
