// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "rejitcollectible.h"

#include <iterator>
#include <thread>
#include <vector>

ReJITCollectibleProfiler* ReJITCollectibleProfiler::Instance = nullptr;

ReJITCollectibleProfiler::ReJITCollectibleProfiler() :
    Profiler(),
    _failures(0),
    _rejits(0)
{
}

GUID ReJITCollectibleProfiler::GetClsid()
{
    // {D2A3B0C5-6E0B-4C52-9B53-0F6E2E8B7A41}
    GUID clsid = { 0xD2A3B0C5, 0x6E0B, 0x4C52, { 0x9B, 0x53, 0x0F, 0x6E, 0x2E, 0x8B, 0x7A, 0x41 } };
    return clsid;
}

HRESULT ReJITCollectibleProfiler::Initialize(IUnknown* pICorProfilerInfoUnk)
{
    HRESULT hr = Profiler::Initialize(pICorProfilerInfoUnk);
    if (FAILED(hr))
    {
        printf("FAIL: Profiler::Initialize failed with hr=0x%x\n", hr);
        return hr;
    }

    Instance = this;

    hr = pCorProfilerInfo->SetEventMask2(COR_PRF_ENABLE_REJIT | COR_PRF_MONITOR_JIT_COMPILATION | COR_PRF_MONITOR_MODULE_LOADS, 0);
    if (FAILED(hr))
    {
        printf("FAIL: SetEventMask2 failed with hr=0x%x\n", hr);
        _failures++;
    }

    return hr;
}

HRESULT ReJITCollectibleProfiler::Shutdown()
{
    Profiler::Shutdown();

    if (_failures == 0 && _rejits != 0)
    {
        printf("PROFILER TEST PASSES\n");
    }
    else
    {
        printf("FAIL: failures=%d, calls to GetReJITParameters=%d\n", _failures.load(), _rejits.load());
    }
    fflush(stdout);

    return S_OK;
}

HRESULT ReJITCollectibleProfiler::ModuleUnloadStarted(ModuleID moduleId)
{
    SHUTDOWNGUARD();

    std::lock_guard<std::mutex> lock(_targetsLock);
    for (auto target = _targets.begin(); target != _targets.end();)
    {
        target = target->first == moduleId ? _targets.erase(target) : std::next(target);
    }
    return S_OK;
}

HRESULT ReJITCollectibleProfiler::JITCompilationFinished(FunctionID functionId, HRESULT hrStatus, BOOL fIsSafeToBlock)
{
    SHUTDOWNGUARD();

    String name = GetFunctionIDName(functionId);
    const String prefix = WCHAR("Target");
    if (name.Length() < prefix.Length())
    {
        return S_OK;
    }
    for (size_t i = 0; i < prefix.Length(); i++)
    {
        if (name[i] != prefix[i])
        {
            return S_OK;
        }
    }

    ModuleID moduleId;
    mdToken token;
    HRESULT hr = pCorProfilerInfo->GetFunctionInfo(functionId, NULL, &moduleId, &token);
    if (FAILED(hr))
    {
        printf("FAIL: GetFunctionInfo failed with hr=0x%x\n", hr);
        _failures++;
        return S_OK;
    }

    if (EndsWith(GetModuleIDName(moduleId), WCHAR("rejitcollectible.dll")))
    {
        std::lock_guard<std::mutex> lock(_targetsLock);
        _targets.insert({ moduleId, token });
    }
    return S_OK;
}

HRESULT ReJITCollectibleProfiler::GetReJITParameters(ModuleID moduleId, mdMethodDef methodId, ICorProfilerFunctionControl* pFunctionControl)
{
    SHUTDOWNGUARD();

    _rejits++;

    // The original methods return 1, return 2 instead
    const BYTE body[] = { (2 << 2) | 2 /* CorILMethod_TinyFormat with a code size of 2 */, 0x18 /* ldc.i4.2 */, 0x2A /* ret */ };
    HRESULT hr = pFunctionControl->SetILFunctionBody(sizeof(body), body);
    if (FAILED(hr))
    {
        printf("FAIL: SetILFunctionBody failed with hr=0x%x\n", hr);
        _failures++;
    }
    return hr;
}

HRESULT ReJITCollectibleProfiler::ReJITError(ModuleID moduleId, mdMethodDef methodId, FunctionID functionId, HRESULT hrStatus)
{
    SHUTDOWNGUARD();

    if (hrStatus != CORPROF_E_FUNCTION_IS_COLLECTIBLE)
    {
        printf("FAIL: unexpected ReJIT error 0x%x for method 0x%x\n", hrStatus, methodId);
        _failures++;
    }
    return S_OK;
}

HRESULT ReJITCollectibleProfiler::RequestReJITOfTargets()
{
    std::vector<ModuleID> modules;
    std::vector<mdMethodDef> methods;
    {
        std::lock_guard<std::mutex> lock(_targetsLock);
        for (const auto& target : _targets)
        {
            modules.push_back(target.first);
            methods.push_back(target.second);
        }
    }

    HRESULT hr = pCorProfilerInfo->RequestReJIT((ULONG)modules.size(), modules.data(), methods.data());
    if (FAILED(hr))
    {
        printf("FAIL: RequestReJIT failed with hr=0x%x\n", hr);
        _failures++;
    }
    return hr;
}

extern "C" EXPORT HRESULT STDMETHODCALLTYPE RequestReJITOfTargets()
{
    // RequestReJIT() can't be called on a managed thread outside a callback
    HRESULT hr = E_FAIL;
    std::thread thread([&hr]() { hr = ReJITCollectibleProfiler::Instance->RequestReJITOfTargets(); });
    thread.join();
    return hr;
}
