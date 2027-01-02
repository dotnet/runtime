// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "runtimeasynceltprofiler.h"

namespace
{
const WCHAR* const TargetNames[] = {WCHAR("Work"), WCHAR("WorkVoid"), WCHAR("WorkDouble"), WCHAR("WorkFloat"), WCHAR("WorkStruct")};
const char* const TargetDisplayNames[] = {"Work", "WorkVoid", "WorkDouble", "WorkFloat", "WorkStruct"};
const int ExpectedIterations[] = {4, 2, 2, 2, 2};
// Work is called 5 times; each call is entered once initially and once per resumption.
const int ExpectedCallbackCounts[] = {25, 3, 3, 3, 3};

void STDMETHODCALLTYPE EnterStub(FunctionIDOrClientID functionId, COR_PRF_ELT_INFO eltInfo)
{
    SHUTDOWNGUARD_RETVOID();
    RuntimeAsyncELTProfiler::Instance()->Enter(functionId.functionID, eltInfo);
}

void STDMETHODCALLTYPE LeaveStub(FunctionIDOrClientID functionId, COR_PRF_ELT_INFO eltInfo)
{
    SHUTDOWNGUARD_RETVOID();
    RuntimeAsyncELTProfiler::Instance()->Leave(functionId.functionID, eltInfo);
}

void STDMETHODCALLTYPE TailcallStub(FunctionIDOrClientID functionId, COR_PRF_ELT_INFO eltInfo)
{
    SHUTDOWNGUARD_RETVOID();
    RuntimeAsyncELTProfiler::Instance()->Tailcall(functionId.functionID, eltInfo);
}
}

RuntimeAsyncELTProfiler* RuntimeAsyncELTProfiler::s_instance = nullptr;

RuntimeAsyncELTProfiler::RuntimeAsyncELTProfiler()
    : Profiler(),
      _sequenceFailures(0),
      _infoFailures(0)
{
    static_assert(sizeof(TargetNames) / sizeof(TargetNames[0]) == TargetCount);
    static_assert(sizeof(TargetDisplayNames) / sizeof(TargetDisplayNames[0]) == TargetCount);
    static_assert(sizeof(ExpectedIterations) / sizeof(ExpectedIterations[0]) == TargetCount);
    static_assert(sizeof(ExpectedCallbackCounts) / sizeof(ExpectedCallbackCounts[0]) == TargetCount);

    for (int i = 0; i < TargetCount; i++)
    {
        _targets[i] = 0;
        _enters[i] = 0;
        _leaves[i] = 0;
        _depth[i] = 0;
    }
}

GUID RuntimeAsyncELTProfiler::GetClsid()
{
    // {D1C7A5B2-6E04-4D7F-9A31-2B84C6F0E915}
    GUID clsid = {0xd1c7a5b2, 0x6e04, 0x4d7f, {0x9a, 0x31, 0x2b, 0x84, 0xc6, 0xf0, 0xe9, 0x15}};
    return clsid;
}

HRESULT RuntimeAsyncELTProfiler::Initialize(IUnknown* pCorProfilerInfoUnk)
{
    HRESULT hr = Profiler::Initialize(pCorProfilerInfoUnk);
    if (FAILED(hr))
    {
        return hr;
    }

    s_instance = this;

    hr = pCorProfilerInfo->SetEventMask2(
        COR_PRF_MONITOR_ENTERLEAVE | COR_PRF_MONITOR_JIT_COMPILATION | COR_PRF_ENABLE_FRAME_INFO |
            COR_PRF_ENABLE_FUNCTION_ARGS | COR_PRF_ENABLE_FUNCTION_RETVAL,
        0);
    if (FAILED(hr))
    {
        return hr;
    }

    return pCorProfilerInfo->SetEnterLeaveFunctionHooks3WithInfo(EnterStub, LeaveStub, TailcallStub);
}

HRESULT RuntimeAsyncELTProfiler::JITCompilationFinished(
    FunctionID functionId, HRESULT hrStatus, BOOL fIsSafeToBlock)
{
    SHUTDOWNGUARD();

    if (FAILED(hrStatus))
    {
        return S_OK;
    }

    String functionName = GetFunctionIDName(functionId);
    int targetIndex = -1;
    for (int i = 0; i < TargetCount; i++)
    {
        if (functionName == TargetNames[i])
        {
            targetIndex = i;
            break;
        }
    }
    if (targetIndex < 0)
    {
        return S_OK;
    }

    std::wstring moduleName = GetModuleIDName(GetModuleId(functionId)).ToWString();
    if (moduleName.find(L"runtimeasyncelt") != std::wstring::npos)
    {
        FunctionID expected = 0;
        _targets[targetIndex].compare_exchange_strong(expected, functionId);
    }

    return S_OK;
}

void RuntimeAsyncELTProfiler::Fail(const char* what, int targetIndex, int callbackIndex, HRESULT hr)
{
    _infoFailures++;
    printf("RuntimeAsyncELTProfiler: FAIL %s %s #%d hr=0x%08x\n",
           what, TargetDisplayNames[targetIndex], callbackIndex, (unsigned)hr);
    fflush(stdout);
}

void RuntimeAsyncELTProfiler::Enter(FunctionID functionId, COR_PRF_ELT_INFO eltInfo)
{
    int targetIndex = GetTargetIndex(functionId);
    if (targetIndex < 0)
    {
        return;
    }

    int enterIndex = _enters[targetIndex]++;
    if (_depth[targetIndex].fetch_add(1) != 0)
    {
        _sequenceFailures++;
    }

    COR_PRF_FRAME_INFO frameInfo = 0;
    alignas(8) BYTE argumentBuffer[256];
    ULONG cbArgumentInfo = sizeof(argumentBuffer);
    COR_PRF_FUNCTION_ARGUMENT_INFO* argumentInfo = reinterpret_cast<COR_PRF_FUNCTION_ARGUMENT_INFO*>(argumentBuffer);
    HRESULT hr = pCorProfilerInfo->GetFunctionEnter3Info(functionId, eltInfo, &frameInfo, &cbArgumentInfo, argumentInfo);

    int callbacksPerCall = ExpectedIterations[targetIndex] + 1;
    if ((enterIndex % callbacksPerCall) != 0)
    {
        // Arguments are not passed again when a suspended method resumes.
        if (hr != S_OK && hr != CORPROF_E_DATAINCOMPLETE)
        {
            Fail("resumption GetFunctionEnter3Info", targetIndex, enterIndex, hr);
        }
        return;
    }

    if (hr != S_OK || frameInfo == 0 || argumentInfo->numRanges != 1 ||
        argumentInfo->ranges[0].length != sizeof(int) || argumentInfo->ranges[0].startAddress == 0 ||
        *reinterpret_cast<int*>(argumentInfo->ranges[0].startAddress) != ExpectedIterations[targetIndex])
    {
        Fail("initial GetFunctionEnter3Info", targetIndex, enterIndex, hr);
    }
}

void RuntimeAsyncELTProfiler::Leave(FunctionID functionId, COR_PRF_ELT_INFO eltInfo)
{
    int targetIndex = GetTargetIndex(functionId);
    if (targetIndex < 0)
    {
        return;
    }

    int leaveIndex = _leaves[targetIndex]++;
    if (_depth[targetIndex].fetch_sub(1) != 1)
    {
        _sequenceFailures++;
    }

    // No return value is reported for methods using the async calling convention, whether they are
    // suspending or completing. The query must not disturb the continuation or the result.
    COR_PRF_FRAME_INFO frameInfo = 0;
    COR_PRF_FUNCTION_ARGUMENT_RANGE retvalRange = {1, 1};
    HRESULT hr = pCorProfilerInfo->GetFunctionLeave3Info(functionId, eltInfo, &frameInfo, &retvalRange);
    if (hr != CORPROF_E_DATAINCOMPLETE || frameInfo == 0 || retvalRange.startAddress != 0 || retvalRange.length != 0)
    {
        Fail("GetFunctionLeave3Info", targetIndex, leaveIndex, hr);
    }
}

void RuntimeAsyncELTProfiler::Tailcall(FunctionID functionId, COR_PRF_ELT_INFO eltInfo)
{
    COR_PRF_FRAME_INFO frameInfo = 0;
    HRESULT hr = pCorProfilerInfo->GetFunctionTailcall3Info(functionId, eltInfo, &frameInfo);

    int targetIndex = GetTargetIndex(functionId);
    if (targetIndex >= 0)
    {
        Fail("unexpected tail call from", targetIndex, 0, hr);
        return;
    }

    if (hr != S_OK || frameInfo == 0)
    {
        _infoFailures++;
        printf("RuntimeAsyncELTProfiler: FAIL GetFunctionTailcall3Info hr=0x%08x\n", (unsigned)hr);
        fflush(stdout);
    }
}

HRESULT RuntimeAsyncELTProfiler::Shutdown()
{
    HRESULT hr = Profiler::Shutdown();
    s_instance = nullptr;

    bool passed = SUCCEEDED(hr) && _sequenceFailures == 0 && _infoFailures == 0;
    for (int i = 0; i < TargetCount; i++)
    {
        printf("RuntimeAsyncELTProfiler: %s enters=%d leaves=%d depth=%d\n",
               TargetDisplayNames[i], _enters[i].load(), _leaves[i].load(), _depth[i].load());
        passed &= _targets[i].load() != 0 &&
                  _enters[i].load() == ExpectedCallbackCounts[i] &&
                  _leaves[i].load() == ExpectedCallbackCounts[i] &&
                  _depth[i].load() == 0;
    }
    printf("RuntimeAsyncELTProfiler: sequenceFailures=%d infoFailures=%d\n",
           _sequenceFailures.load(), _infoFailures.load());
    printf(passed ? "PROFILER TEST PASSES\n" : "PROFILER TEST FAILED\n");

    fflush(stdout);
    return hr;
}

int RuntimeAsyncELTProfiler::GetTargetIndex(FunctionID functionId)
{
    for (int i = 0; i < TargetCount; i++)
    {
        if (_targets[i].load() == functionId)
        {
            return i;
        }
    }
    return -1;
}

ModuleID RuntimeAsyncELTProfiler::GetModuleId(FunctionID functionId)
{
    ClassID classId = 0;
    ModuleID moduleId = 0;
    mdToken token = 0;
    ULONG32 typeArgumentCount = 0;
    ClassID typeArguments[SHORT_LENGTH];
    COR_PRF_FRAME_INFO frameInfo = 0;

    HRESULT hr = pCorProfilerInfo->GetFunctionInfo2(
        functionId, frameInfo, &classId, &moduleId, &token,
        SHORT_LENGTH, &typeArgumentCount, typeArguments);
    return SUCCEEDED(hr) ? moduleId : 0;
}
