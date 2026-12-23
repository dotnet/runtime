// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#pragma once

#include "../profiler.h"

#include <atomic>
#include <mutex>
#include <set>
#include <utility>

// Requests ReJIT of the methods whose name starts with "Target" when the profilee asks for it
class ReJITCollectibleProfiler : public Profiler
{
public:
    static ReJITCollectibleProfiler* Instance;

    ReJITCollectibleProfiler();

    static GUID GetClsid();
    HRESULT STDMETHODCALLTYPE Initialize(IUnknown* pICorProfilerInfoUnk) override;
    HRESULT STDMETHODCALLTYPE Shutdown() override;
    HRESULT STDMETHODCALLTYPE ModuleUnloadStarted(ModuleID moduleId) override;
    HRESULT STDMETHODCALLTYPE JITCompilationFinished(FunctionID functionId, HRESULT hrStatus, BOOL fIsSafeToBlock) override;
    HRESULT STDMETHODCALLTYPE GetReJITParameters(ModuleID moduleId, mdMethodDef methodId, ICorProfilerFunctionControl* pFunctionControl) override;
    HRESULT STDMETHODCALLTYPE ReJITError(ModuleID moduleId, mdMethodDef methodId, FunctionID functionId, HRESULT hrStatus) override;

    HRESULT RequestReJITOfTargets();

private:
    std::mutex _targetsLock;
    std::set<std::pair<ModuleID, mdMethodDef>> _targets;
    std::atomic<int> _failures;
    std::atomic<int> _rejits;
};
