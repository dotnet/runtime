// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// RsStackWalk.cpp
//

//
// This file contains the implementation of the V3 managed stackwalking API.
//
// ======================================================================================

#include "stdafx.h"
#include "primitives.h"


//---------------------------------------------------------------------------------------
//
// Constructor for CordbStackWalk.
//
// Arguments:
//    pCordbThread - the thread on which this stackwalker is created
//

CordbStackWalk::CordbStackWalk(CordbThread * pCordbThread)
  : CordbBase(pCordbThread->GetProcess(), 0, enumCordbStackWalk),
    m_pCordbThread(pCordbThread),
    m_pSFIHandle(NULL),
    m_cachedSetContextFlag(SET_CONTEXT_FLAG_ACTIVE_FRAME)
{
}

void CordbStackWalk::Init()
{
    CordbProcess * pProcess = GetProcess();
    m_lastSyncFlushCounter = pProcess->m_flushCounter;

    IDacDbiInterface * pDAC = pProcess->GetDAC();
    ULONG32 contextSize = pProcess->GetTargetContextSize();
    m_pContextBuffer = std::make_unique<BYTE[]>(contextSize);

    IfFailThrow(pDAC->CreateStackWalk(m_pCordbThread->m_vmThreadToken,
                                      GetContextBuffer(),
                                      &m_pSFIHandle));

    // see the function header of code:CordbStackWalk::CheckForLegacyHijackCase
    CheckForLegacyHijackCase();

    // Add itself to the neuter list.
    m_pCordbThread->GetRefreshStackNeuterList()->Add(GetProcess(), this);
}

// ----------------------------------------------------------------------------
// CordbStackWalk::CheckForLegacyHijackCase
//
// Description:
// @dbgtodo  legacy interop debugging - In the case of an unhandled hardware exception, the
// thread will be hijacked to code:Debugger::GenericHijackFunc, which the stackwalker doesn't know how to
// unwind. We can teach the stackwalker to recognize that hijack stub, but since it's going to be deprecated
// anyway, it's not worth the effort. So we check for the hijack CONTEXT here and use it as the CONTEXT. This
// check should be removed when we are completely
// out-of-process.
//

void CordbStackWalk::CheckForLegacyHijackCase()
{
#if defined(FEATURE_INTEROP_DEBUGGING)
    CordbProcess * pProcess = GetProcess();

    // Only do this if we have a shim and we are interop-debugging.
    if ((pProcess->GetShim() != NULL) &&
        pProcess->IsInteropDebugging())
    {
        // And only if we have a CordbUnmanagedThread and we are hijacked to code:Debugger::GenericHijackFunc
        CordbUnmanagedThread * pUT = pProcess->GetUnmanagedThread(m_pCordbThread->GetVolatileOSThreadID());
        if (pUT != NULL)
        {
            if (pUT->IsFirstChanceHijacked() || pUT->IsGenericHijacked())
            {
                // The GetThreadContext function hides the effects of hijacking and returns the unhijacked context
                IDacDbiInterface * pDAC = GetProcess()->GetDAC();
                if (GetProcess()->GetTargetContextSize() < sizeof(T_CONTEXT))
                {
                    ThrowHR(E_FAIL);
                }
                T_CONTEXT * pContext = reinterpret_cast<T_CONTEXT *>(m_pContextBuffer.get());
                pContext->ContextFlags = CONTEXT_FULL;
                pUT->GetThreadContext(pContext);
                IfFailThrow(pDAC->SetStackWalkCurrentContext(m_pCordbThread->m_vmThreadToken,
                                                 m_pSFIHandle,
                                                 SET_CONTEXT_FLAG_ACTIVE_FRAME,
                                                 GetContextBuffer()));
            }
        }
    }
#endif // FEATURE_INTEROP_DEBUGGING
}

//---------------------------------------------------------------------------------------
//
// Destructor for CordbStackWalk.
//
// Notes:
//    We don't really need to do anything here since the CordbStackWalk should have been neutered already.
//

CordbStackWalk::~CordbStackWalk()
{
    _ASSERTE(IsNeutered());
}

//---------------------------------------------------------------------------------------
//
// This function resets all the state on a CordbStackWalk and releases all the memory.
// It is used for neutering and refreshing.
//

void CordbStackWalk::DeleteAll()
{
    _ASSERTE(GetProcess()->GetProcessLock()->HasLock());

    // delete allocated memory
    if (m_pSFIHandle)
    {
        HRESULT hr = S_OK;
        EX_TRY
        {
#if defined(FEATURE_DBGIPC_TRANSPORT_DI)
            // For Mac debugging, it's not safe to call into the DAC once
            // code:INativeEventPipeline::TerminateProcess is called.  This is because the transport will not
            // work anymore.  The sole purpose of calling DeleteStackWalk() is to release the resources and
            // memory allocated for the stackwalk.  In the remote debugging case, the memory is allocated in
            // the debuggee process.  If the process is already terminated, then it's ok to skip the call.
            if (!GetProcess()->m_exiting)
#endif // FEATURE_DBGIPC_TRANSPORT_DI
            {
                // This Delete call shouldn't actually throw. Worst case, the DDImpl leaked memory.
                IfFailThrow(GetProcess()->GetDAC()->DeleteStackWalk(m_pSFIHandle));
            }
        }
        EX_CATCH_HRESULT(hr);
        SIMPLIFYING_ASSUMPTION_SUCCEEDED(hr);
        m_pSFIHandle = NULL;
    }
}

//---------------------------------------------------------------------------------------
//
// Release all memory used by the stackwalker.
//
//
// Notes:
//    CordbStackWalk is neutered by CordbThread or CleanupStack().
//

void CordbStackWalk::Neuter()
{
    if (IsNeutered())
    {
        return;
    }

    DeleteAll();
    CordbBase::Neuter();
}

// standard QI function
HRESULT CordbStackWalk::QueryInterface(REFIID id, void **pInterface)
{
    if (id == IID_ICorDebugStackWalk)
    {
        *pInterface = static_cast<ICorDebugStackWalk*>(this);
    }
    else if (id == IID_IUnknown)
    {
        *pInterface = static_cast<IUnknown*>(static_cast<ICorDebugStackWalk*>(this));
    }
    else
    {
        *pInterface = NULL;
        return E_NOINTERFACE;
    }

    ExternalAddRef();
    return S_OK;
}

//---------------------------------------------------------------------------------------
//
// Refreshes all the state stored on the CordbStackWalk.  This is necessary because sending IPC events to
// the LS flushes the DAC cache, and m_pSFIHandle is allocated entirely in DAC memory.  So, we keep track
// of whether we have sent an IPC event and refresh the CordbStackWalk if necessary.
//
// Notes:
//    Throws on error.
//

void CordbStackWalk::RefreshIfNeeded()
{
    CordbProcess * pProcess = GetProcess();
    _ASSERTE(pProcess->GetProcessLock()->HasLock());

    // check if we need to refresh
    if (m_lastSyncFlushCounter != pProcess->m_flushCounter)
    {
        // Make a local copy of the CONTEXT here.  DeleteAll() will delete the CONTEXT on the cached frame,
        // and CreateStackWalk() actually uses the CONTEXT buffer we pass to it.
        std::unique_ptr<BYTE[]> ctx = std::make_unique<BYTE[]>(pProcess->GetTargetContextSize());
        memcpy(ctx.get(), m_pContextBuffer.get(), pProcess->GetTargetContextSize());

        // clear all the state
        DeleteAll();

        // create a new stackwalk handle
        IfFailThrow(pProcess->GetDAC()->CreateStackWalk(m_pCordbThread->m_vmThreadToken,
                                                        GetContextBuffer(),
                                                        &m_pSFIHandle));

        // advance the stackwalker to where we originally were
        SetContextWorker(m_cachedSetContextFlag, pProcess->GetTargetContextSize(), ctx.get());

        // update the sync counter
        m_lastSyncFlushCounter = pProcess->m_flushCounter;
    }
} // CordbStackWalk::RefreshIfNeeded()

//---------------------------------------------------------------------------------------
//
// Retrieves the CONTEXT of the current frame.
//
// Arguments:
//    contextFlags   - context flags used to determine the required size for the buffer
//    contextBufSize - size of the CONTEXT buffer
//    pContextSize   - out parameter; returns the size required for the CONTEXT buffer
//    pbContextBuf   - the CONTEXT buffer
//
// Return Value:
//    Return S_OK on success.
//    Return CORDBG_E_PAST_END_OF_STACK if we are already at the end of the stack.
//    Return HRESULT_FROM_WIN32(ERROR_INSUFFICIENT_BUFFER) if the buffer is too small.
//    Return E_FAIL on other failures.
//

HRESULT CordbStackWalk::GetContext(ULONG32   contextFlags,
                                   ULONG32   contextBufSize,
                                   ULONG32 * pContextSize,
                                   BYTE      pbContextBuf[])
{
    HRESULT hr = S_OK;
    PUBLIC_REENTRANT_API_BEGIN(this)
    {
        RefreshIfNeeded();

        IDacDbiInterface * pDAC = nullptr;
        ULONG32 requiredContextSize = 0;
        if ((pContextSize != NULL) || ((contextBufSize != 0) && (pbContextBuf != NULL)))
        {
            pDAC = GetProcess()->GetDAC();
            IfFailThrow(pDAC->GetTargetContextSize(contextFlags, &requiredContextSize));
        }

        // set the required size for the CONTEXT buffer
        if (pContextSize != NULL)
        {
            *pContextSize = requiredContextSize;
        }

        // If all the user wants to know is the CONTEXT size, then we are done.
        if ((contextBufSize != 0) && (pbContextBuf != NULL))
        {
            // check the size of the incoming buffer
            if (contextBufSize < requiredContextSize)
            {
                ThrowWin32(ERROR_INSUFFICIENT_BUFFER);
            }

            // We have to call the DDI.
            IDacDbiInterface::FrameType ft;
            IfFailThrow(pDAC->GetStackWalkCurrentFrameInfo(m_pSFIHandle, NULL, &ft));
            if (ft == IDacDbiInterface::kInvalid)
            {
                ThrowHR(E_FAIL);
            }
            else if (ft == IDacDbiInterface::kAtEndOfStack)
            {
                ThrowHR(CORDBG_E_PAST_END_OF_STACK);
            }
            else if (ft == IDacDbiInterface::kExplicitFrame)
            {
                ThrowHR(CORDBG_E_NO_CONTEXT_FOR_INTERNAL_FRAME);
            }
            else
            {
                // We always store the current CONTEXT, so just copy it into the buffer.
                // Stamp the requested contextFlags on the destination so the copy
                // pulls exactly those chunks from the source.
                ContextBuffer destinationContext = { pbContextBuf, contextBufSize };
                IfFailThrow(pDAC->CopyContext(
                    destinationContext,
                    GetContextBuffer(),
                    IDacDbiInterface::kCopyContextUseExplicitFlags,
                    contextFlags));
            }
        }
    }
    PUBLIC_REENTRANT_API_END(hr);
    return hr;
}

//---------------------------------------------------------------------------------------
//
// Set the stackwalker to the specified CONTEXT.
//
// Arguments:
//    flag        - context flags used to determine the size of the CONTEXT
//    contextSize - the size of the CONTEXT
//    context     - the CONTEXT as a byte array
//
// Return Value:
//    Return S_OK on success.
//    Return E_INVALIDARG if context is NULL
//    Return HRESULT_FROM_WIN32(ERROR_INSUFFICIENT_BUFFER) if the CONTEXT is too small.
//    Return E_FAIL on other failures.
//

HRESULT CordbStackWalk::SetContext(CorDebugSetContextFlag flag, ULONG32 contextSize, BYTE context[])
{
    HRESULT hr = S_OK;
    PUBLIC_REENTRANT_API_BEGIN(this)
    {
        RefreshIfNeeded();
        SetContextWorker(flag, contextSize, context);
    }
    PUBLIC_REENTRANT_API_END(hr);
    return hr;
}

//---------------------------------------------------------------------------------------
//
// Refer to the comment for code:CordbStackWalk::SetContext
//

void CordbStackWalk::SetContextWorker(CorDebugSetContextFlag flag, ULONG32 contextSize, BYTE context[])
{
    if (context == NULL)
    {
        ThrowHR(E_INVALIDARG);
    }

    IDacDbiInterface * pDAC = GetProcess()->GetDAC();

    ULONG32 cbCtx = GetProcess()->GetTargetContextSize();
    std::unique_ptr<BYTE[]> tmpCtx = std::make_unique<BYTE[]>(cbCtx);
    memcpy(tmpCtx.get(), m_pContextBuffer.get(), cbCtx);
    ContextBuffer temporaryContext = { tmpCtx.get(), cbCtx };
    ContextBuffer sourceContext = { context, contextSize };
    HRESULT hr = pDAC->CopyContext(
        temporaryContext,
        sourceContext,
        IDacDbiInterface::kCopyContextMergeSourceFlags,
        0);
    if (hr == E_INVALIDARG)
    {
        ThrowWin32(ERROR_INSUFFICIENT_BUFFER);
    }
    IfFailThrow(hr);
    IfFailThrow(pDAC->CheckContext(m_pCordbThread->m_vmThreadToken, temporaryContext));

    memcpy(m_pContextBuffer.get(), tmpCtx.get(), cbCtx);
    m_cachedSetContextFlag = flag;

    IfFailThrow(pDAC->SetStackWalkCurrentContext(m_pCordbThread->m_vmThreadToken,
                                     m_pSFIHandle,
                                     flag,
                                     GetContextBuffer()));
}

//---------------------------------------------------------------------------------------
//
// Helper to perform all the necessary operations when we unwind, including:
//     1) Unwind
//     2) Save the new unwound CONTEXT
//
// Return Value:
//    Return TRUE if we successfully unwind to the next frame.
//    Return FALSE if there is no more frame to walk.
//    Throw on error.
//

BOOL CordbStackWalk::UnwindStackFrame()
{
    CordbProcess * pProcess = GetProcess();
    _ASSERTE(pProcess->GetProcessLock()->HasLock());

    IDacDbiInterface * pDAC = pProcess->GetDAC();
    BOOL retVal;
    IfFailThrow(pDAC->UnwindStackWalkFrame(m_pSFIHandle, &retVal));

    // Now that we have unwound, make sure we update the CONTEXT buffer to reflect the current stack frame.
    if (retVal)
    {
        IfFailThrow(pDAC->GetStackWalkCurrentContext(m_pSFIHandle, GetContextBuffer()));
    }

    return retVal;
} // CordbStackWalk::UnwindStackWalkFrame

//---------------------------------------------------------------------------------------
//
// Unwind the stackwalker to the next frame.
//
// Return Value:
//    Return S_OK on success.
//    Return CORDBG_E_FAIL_TO_UNWIND_FRAME if the unwind fails.
//    Return CORDBG_S_AT_END_OF_STACK if we have reached the end of the stack as a result of this unwind.
//    Return CORDBG_E_PAST_END_OF_STACK if we are already at the end of the stack to begin with.
//

HRESULT CordbStackWalk::Next()
{
    HRESULT hr = S_OK;
    PUBLIC_REENTRANT_API_BEGIN(this)
    {
        RefreshIfNeeded();

        IDacDbiInterface * pDAC = GetProcess()->GetDAC();
        IDacDbiInterface::FrameType ft = IDacDbiInterface::kInvalid;

        IfFailThrow(pDAC->GetStackWalkCurrentFrameInfo(this->m_pSFIHandle, NULL, &ft));
        if (ft == IDacDbiInterface::kAtEndOfStack)
        {
            ThrowHR(CORDBG_E_PAST_END_OF_STACK);
        }

        // update the cached flag to indicate that we have reached an unwind CONTEXT
        m_cachedSetContextFlag = SET_CONTEXT_FLAG_UNWIND_FRAME;

        if (UnwindStackFrame())
        {
            hr = S_OK;
        }
        else
        {
            hr = CORDBG_S_AT_END_OF_STACK;
        }
    }
    PUBLIC_REENTRANT_API_END(hr);
    return hr;
}

//---------------------------------------------------------------------------------------
//
// Retrieves an ICDFrame corresponding to the current frame:
// Stopped At           Out Parameter       Return Value
// ----------           -------------       ------------
// explicit frame       CordbInternalFrame  S_OK
// managed stack frame  CordbNativeFrame    S_OK
// native stack frame   NULL                S_FALSE
//
// Arguments:
//    ppFrame - out parameter; return the ICDFrame
//
// Return Value:
//    On success return the HRs above.
//    Return CORDBG_E_PAST_END_OF_STACK if we are already at the end of the stack.
//    Return E_INVALIDARG if ppFrame is NULL
//    Return E_FAIL on other errors.
//
// Notes:
//    This is just a wrapper with an EX_TRY/EX_CATCH_HRESULT for GetFrameWorker().
//

HRESULT CordbStackWalk::GetFrame(ICorDebugFrame ** ppFrame)
{
    HRESULT hr = S_OK;
    PUBLIC_REENTRANT_API_NO_LOCK_BEGIN(this)
    {
        ATT_REQUIRE_STOPPED_MAY_FAIL_OR_THROW(GetProcess(), ThrowHR);
        RSLockHolder lockHolder(GetProcess()->GetProcessLock());

        RefreshIfNeeded();
        hr = GetFrameWorker(ppFrame);
    }
    PUBLIC_REENTRANT_API_END(hr);

    return hr;
}

//---------------------------------------------------------------------------------------
//
// Refer to the comment for code:CordbStackWalk::GetFrame
//

HRESULT CordbStackWalk::GetFrameWorker(ICorDebugFrame ** ppFrame)
{
    _ASSERTE(GetProcess()->GetProcessLock()->HasLock());

    if (ppFrame == NULL)
    {
        ThrowHR(E_INVALIDARG);
    }
    *ppFrame = NULL;

    RSInitHolder<CordbFrame> pResultFrame(NULL);

    IDacDbiInterface * pDAC = GetProcess()->GetDAC();
    Debugger_STRData frameData;
    ZeroMemory(&frameData, sizeof(frameData));

    // Allocate the CONTEXT buffer (sized to the target's CONTEXT) on the dbi heap
    // and hand its address to the DAC via Debugger_STRData. The DAC writes the
    // populated context through this pointer. The buffer is opaque target bytes;
    // see the comment on Debugger_STRData in dbgipcevents.h for the protocol.
    std::unique_ptr<BYTE[]> frameCtx = std::make_unique<BYTE[]>(GetProcess()->GetTargetContextSize());
    ZeroMemory(frameCtx.get(), GetProcess()->GetTargetContextSize());
    frameData.ctx = { frameCtx.get(), GetProcess()->GetTargetContextSize() };

    IDacDbiInterface::FrameType ft = IDacDbiInterface::kInvalid;

    IfFailThrow(pDAC->GetStackWalkCurrentFrameInfo(m_pSFIHandle, &frameData, &ft));

    if (ft == IDacDbiInterface::kInvalid)
    {
        STRESS_LOG1(LF_CORDB, LL_INFO1000, "CSW::GFW - invalid stackwalker (%p)", this);
        ThrowHR(E_FAIL);
    }
    else if (ft == IDacDbiInterface::kAtEndOfStack)
    {
        STRESS_LOG1(LF_CORDB, LL_INFO1000, "CSW::GFW - past end of stack (%p)", this);
        ThrowHR(CORDBG_E_PAST_END_OF_STACK);
    }
    else if (ft == IDacDbiInterface::kNativeStackFrame)
    {
        STRESS_LOG1(LF_CORDB, LL_INFO1000, "CSW::GFW - native stack frame (%p)", this);
        return S_FALSE;
    }
    else if (ft == IDacDbiInterface::kExplicitFrame)
    {
        STRESS_LOG1(LF_CORDB, LL_INFO1000, "CSW::GFW - explicit frame (%p)", this);

        // We no longer expect to get internal frames by unwinding.
        GetProcess()->TargetConsistencyCheck(false);
    }
    else if (ft == IDacDbiInterface::kManagedStackFrame)
    {
        _ASSERTE(frameData.eType == Debugger_STRData::cMethodFrame);

        HRESULT hr = S_OK;

        // currentFuncData contains general information about the method.
        // It has no information about any particular jitted instance of the method.
        Debugger_FuncData * pFuncData = &(frameData.v.funcData);

        // currentJITFuncData contains information about the current jitted instance of the method
        // on the stack.
        Debugger_JITFuncData * pJITFuncData = &(frameData.v.jitFuncData);

        if (frameData.v.fNoMetadata)
        {
            IDacDbiInterface::DynamicMethodType methodType;
            IfFailThrow(pDAC->IsDiagnosticsHiddenOrLCGMethod(
                pJITFuncData->vmNativeCodeMethodDescToken, &methodType));
            if (methodType == IDacDbiInterface::kDiagnosticHiddenLCGMethod)
            {
                // Preserve interop stitching frames; suppress only explicitly hidden LCG methods.
                return S_FALSE;
            }
        }

        // Lookup the appdomain that the thread was in when it was executing code for this frame. We pass this
        // to the frame when we create it so we can properly resolve locals in that frame later.
        CordbAppDomain * pCurrentAppDomain = GetProcess()->GetAppDomain();
        _ASSERTE(pCurrentAppDomain != NULL);

        // Lookup the module
        CordbModule* pModule = pCurrentAppDomain->LookupOrCreateModule(pFuncData->vmAssembly);
        _ASSERTE(pModule != NULL);

        // Create or look up a CordbNativeCode.  There is one for each jitted instance of a method,
        // and we may have multiple instances because of generics.
        CordbNativeCode * pNativeCode = pModule->LookupOrCreateNativeCode(pFuncData->funcMetadataToken,
                                                                          pJITFuncData->vmNativeCodeMethodDescToken,
                                                                          pJITFuncData->nativeStartAddressPtr);
        IfFailThrow(hr);

        // The native code object will create the function object if needed
        CordbFunction * pFunction = pNativeCode->GetFunction();

        // A CordbFunction is theoretically the uninstantiated method, yet for back-compat we allow
        // debuggers to assume that it corresponds to exactly 1 native code blob. In order for
        // an open generic function to know what native code to give back, we attach an arbitrary
        // native code that we located through code inspection.
        // Note that not all CordbFunction objects get created via stack traces because you can also
        // create them by name. In that case you still won't get code for Open generic functions
        // because we will never have attached one and the lookup by token is insufficient. This
        // behavior mimics our 2.0 debugging behavior though so its not a regression.
        pFunction->NotifyCodeCreated(pNativeCode);

        IfFailThrow(hr);

        _ASSERTE((pFunction != NULL) && (pNativeCode != NULL));

        // initialize the auxiliary info required for funclets
        CordbMiscFrame miscFrame(pJITFuncData);
        ContextBuffer contextBuffer = { frameCtx.get(), GetProcess()->GetTargetContextSize() };

        // Create the native frame.
        CordbNativeFrame* pNativeFrame = new CordbNativeFrame(m_pCordbThread,
                                                              FramePointer::MakeFramePointer(CORDB_ADDRESS_TO_PTR(frameData.fp)),
                                                              pNativeCode,
                                                              (SIZE_T)pJITFuncData->nativeOffset,
                                                              (TADDR)frameData.v.taAmbientESP,
                                                              pCurrentAppDomain,
                                                              &miscFrame,
                                                              contextBuffer);

        pResultFrame.Assign(static_cast<CordbFrame *>(pNativeFrame));

        // @dbgtodo  dynamic language debugging
        // If we are dealing with a dynamic method (e.g. an IL stub, a LCG method, etc.),
        // then we don't have the metadata or the debug info (sequence points, etc.).
        // This means that we can't do anything meaningful with a CordbJITILFrame anyway,
        // so let's not create the CordbJITILFrame at all.  Note that methods created with
        // RefEmit are okay, i.e. they have metadata.

        //     The check for IsNativeImpl() != CordbFunction::kNativeOnly catches an odd profiler
        // case. A profiler can rewrite assemblies at load time so that a P/invoke becomes a
        // regular managed method. mscordbi isn't yet designed to handle runtime metadata
        // changes, so it still thinks the method is a p/invoke. If we only relied on
        // frameData.v.fNoMetadata which is populated by the DAC, that will report
        // FALSE (the method does have metadata/IL now). However pNativeCode->LoadNativeInfo
        // is going to check DBI's metadata and calculate this is a p/invoke, which will
        // throw an exception that the method isn't IL.
        //     Ideally we probably want to expose the profiler's change to the method,
        // however that will take significant work. Part of that is correctly detecting and
        // updating metadata in DBI, part is determinging if/how the debugger is notified,
        // and part is auditing mscordbi to ensure that anything we cached based on the
        // old metadata is correctly invalidated.
        //     Since this is a late fix going into a controlled servicing release I have
        // opted for a much narrower fix. Doing the check for IsNativeImpl() != CordbFunction::kNativeOnly
        // will continue to treat our new method as though it was a p/invoke, and the
        // debugger will not provide IL for it. The debugger can't inspect within the profiler
        // modified method, but at least the error won't leak out to interfere with inspection
        // of the callstack as a whole.
        if (!frameData.v.fNoMetadata &&
            pNativeCode->GetFunction()->IsNativeImpl() != CordbFunction::kNativeOnly)
        {
            pNativeCode->LoadNativeInfo();

            // By design, when a managed exception occurs we return the sequence point containing the faulting
            // instruction in the leaf frame. In the past we didn't always achieve this,
            // but we are being more deliberate about this behavior now.

            // If justAfterILThrow is true, it means nativeOffset points to the return address of IL_Throw
            // (or another JIT exception helper) after an exception has been thrown.
            // In such cases we want to adjust nativeOffset, so it will point an actual exception callsite.
            // By subtracting the result of GetStackwalkControlPCAdjustOffset() from nativeOffset you can get
            // an address somewhere inside CALL instruction.
            // This ensures more consistent placement of exception line highlighting in Visual Studio
            ULONG32 offset = 0;
            IfFailThrow(GetProcess()->GetStackwalkControlPCAdjustOffset(&offset));
            DWORD nativeOffsetToMap = pJITFuncData->justAfterILThrow ?
                               (DWORD)pJITFuncData->nativeOffset - offset :
                               (DWORD)pJITFuncData->nativeOffset;
            CorDebugMappingResult mappingType;
            ULONG uILOffset = pNativeCode->GetSequencePoints()->MapNativeOffsetToIL(
                    nativeOffsetToMap,
                    &mappingType);

            // Find or create the IL Code, and the pJITILFrame.
            RSExtSmartPtr<CordbILCode> pCode;

            // The code for populating CordbFunction ILCode looks really bizzare... it appears to only grab the
            // correct version of the IL if that is still the current EnC version yet it is populated deliberately
            // late bound at which point the latest version may be different. In fact even here the latest version
            // could already be different, but this is no worse than what the code used to do
            hr = pFunction->GetILCode(&pCode);
            IfFailThrow(hr);
            _ASSERTE(pCode != NULL);

            // We populate the code for ReJit eagerly to make sure we still have it if the profiler removes the
            // instrumentation later. Of course the only way it will still be accessible to our caller is if they
            // save a pointer to the ILCode.
            // I'm not sure if ignoring rejit for mini-dumps is the right call long term, but we aren't doing
            // anything special to collect the memory at dump time so we better be prepared to not fetch it here.
            // We'll attempt to treat it as not being instrumented, though I suspect the abstraction is leaky.
#ifdef FEATURE_CODE_VERSIONING
            RSSmartPtr<CordbReJitILCode> pReJitCode;
            EX_TRY_ALLOW_DATATARGET_MISSING_MEMORY
            {
                VMPTR_NativeCodeVersionNode vmNativeCodeVersionNode = VMPTR_NativeCodeVersionNode::NullPtr();
                IfFailThrow(GetProcess()->GetDAC()->GetNativeCodeVersionNode(pJITFuncData->vmNativeCodeMethodDescToken, pJITFuncData->nativeStartAddressPtr, &vmNativeCodeVersionNode));
                if (!vmNativeCodeVersionNode.IsNull())
                {
                    VMPTR_ILCodeVersionNode vmILCodeVersionNode = VMPTR_ILCodeVersionNode::NullPtr();
                    IfFailThrow(GetProcess()->GetDAC()->GetILCodeVersionNode(vmNativeCodeVersionNode, &vmILCodeVersionNode));
                    if (!vmILCodeVersionNode.IsNull())
                    {
                        IfFailThrow(pFunction->LookupOrCreateReJitILCode(vmILCodeVersionNode, &pReJitCode));
                    }
                }
            }
            EX_END_CATCH_ALLOW_DATATARGET_MISSING_MEMORY
#else
            void* pReJitCode = NULL;
#endif // FEATURE_CODE_VERSIONING



            RSInitHolder<CordbJITILFrame> pJITILFrame(new CordbJITILFrame(pNativeFrame,
                                                                pCode,
                                                                uILOffset,
                                                                mappingType,
                                                                frameData.v.exactGenericArgsToken,
                                                                frameData.v.dwExactGenericArgsTokenIndex,
                                                                !!frameData.v.fVarArgs,
                                                                pReJitCode,
                                                                pJITFuncData->justAfterILThrow));

            // Initialize the frame.  This is a nop if the method is not a vararg method.
            hr = pJITILFrame->Init();
            IfFailThrow(hr);

            pNativeFrame->m_JITILFrame.Assign(pJITILFrame);
            pJITILFrame.ClearAndMarkDontNeuter();
        }

        STRESS_LOG3(LF_CORDB, LL_INFO1000, "CSW::GFW - managed stack frame (%p): CNF - 0x%p, CJILF - 0x%p",
                    this, pNativeFrame, pNativeFrame->m_JITILFrame.GetValue());
    } // kManagedStackFrame
    else if (ft == IDacDbiInterface::kNativeRuntimeUnwindableStackFrame)
    {
        _ASSERTE(frameData.eType == Debugger_STRData::cRuntimeNativeFrame);

        // Lookup the appdomain that the thread was in when it was executing code for this frame. We pass this
        // to the frame when we create it so we can properly resolve locals in that frame later.
        CordbAppDomain * pCurrentAppDomain = GetProcess()->GetAppDomain();
        _ASSERTE(pCurrentAppDomain != NULL);
        ContextBuffer contextBuffer = { frameCtx.get(), GetProcess()->GetTargetContextSize() };

        CordbRuntimeUnwindableFrame * pRuntimeFrame = new CordbRuntimeUnwindableFrame(m_pCordbThread,
                                                                                      FramePointer::MakeFramePointer(CORDB_ADDRESS_TO_PTR(frameData.fp)),
                                                                                      pCurrentAppDomain,
                                                                                      contextBuffer);

        pResultFrame.Assign(static_cast<CordbFrame *>(pRuntimeFrame));

        STRESS_LOG2(LF_CORDB, LL_INFO1000, "CSW::GFW - runtime unwindable stack frame (%p): 0x%p",
                    this, pRuntimeFrame);
    }

    pResultFrame.TransferOwnershipExternal(ppFrame);

    return S_OK;
}

CordbAsyncStackWalk::CordbAsyncStackWalk(CordbProcess* pProcess, CORDB_ADDRESS continuationAddress)
: CordbBase(pProcess, 0, enumCordbAsyncStackWalk),
  m_continuationAddress(continuationAddress)
{
    GetProcess()->GetContinueNeuterList()->Add(GetProcess(), this);
}

CordbAsyncStackWalk::~CordbAsyncStackWalk()
{
    _ASSERTE(IsNeutered());
    _ASSERTE(m_pCurrentFrame == NULL);
}

void CordbAsyncStackWalk::Neuter()
{
    if (m_pCurrentFrame != NULL)
        m_pCurrentFrame.Clear();

    CordbBase::Neuter();
}

HRESULT CordbAsyncStackWalk::QueryInterface(REFIID id, void **pInterface)
{
    if (id == IID_ICorDebugStackWalk)
    {
        *pInterface = static_cast<ICorDebugStackWalk *>(this);
    }
    else if (id == IID_IUnknown)
    {
        *pInterface = static_cast<IUnknown *>(static_cast<ICorDebugStackWalk *>(this));
    }
    else
    {
        *pInterface = NULL;
        return E_NOINTERFACE;
    }
    AddRef();
    return S_OK;
}

HRESULT CordbAsyncStackWalk::PopulateFrame()
{
    // If we already found the current frame, no work is required
    if (m_pCurrentFrame != NULL)
        return S_OK;

    HRESULT hr;
    IDacDbiInterface* pDac = m_pProcess->GetDAC();

    while (true)
    {
        CORDB_ADDRESS diagnosticIP = 0;
        CORDB_ADDRESS nextContinuation;
        UINT32 state;

        // If we have reached the end of the stack, we can't populate any frame
        if (m_continuationAddress == 0)
            return CORDBG_E_PAST_END_OF_STACK;

        IfFailRet(pDac->ParseContinuation(
            m_continuationAddress,
            &diagnosticIP,
            &nextContinuation,
            &state));

        // Skip continuations with null DiagnosticIP. These are infrastructure
        // continuations (e.g. RuntimeAsyncTaskContinuation) that have no user code
        // associated with them and cannot be represented as a debug frame.
        if (diagnosticIP == 0)
        {
            m_continuationAddress = nextContinuation;
            continue;
        }

        NativeCodeFunctionData codeData;
        VMPTR_Module pModule;
        mdMethodDef methodDef;
        IfFailThrow(pDac->GetNativeCodeInfoForAddr(
            diagnosticIP,
            &codeData,
            &pModule,
            &methodDef));

        IDacDbiInterface::DynamicMethodType dynMethodType;
        IfFailThrow(pDac->IsDiagnosticsHiddenOrLCGMethod(codeData.vmNativeCodeMethodDescToken, &dynMethodType));
        if (dynMethodType == IDacDbiInterface::kDiagnosticHidden ||
            dynMethodType == IDacDbiInterface::kDiagnosticHiddenLCGMethod)
        {
            // Skipping async frame creation for async thunks. These can not be converted to a CordbAsyncFrame as they lack DebugInfo
            // Async Thunks appear on the continuation chain when runtime async calls library async code through a thunk.
            // This is acceptable to skip as these frames will be represented in the stack by the library async method frames.
            m_continuationAddress = nextContinuation;
            continue;
        }

        CordbAsyncFrame * frame = new CordbAsyncFrame(
            GetProcess(),
            pModule,
            methodDef,
            codeData.vmNativeCodeMethodDescToken,
            codeData.m_rgCodeRegions[kHot].pAddress,
            diagnosticIP,
            m_continuationAddress,
            state);

        IfFailRet(frame->Init());
        m_pCurrentFrame.Assign(frame);

        break;
    }

    return S_OK;
}
HRESULT CordbAsyncStackWalk::GetContext(ULONG32   contextFlags,
                                        ULONG32   contextBufSize,
                                        ULONG32 * pContextSize,
                                        BYTE      pbContextBuf[])
{
    // Async frames from continuations do not have a context.
    return E_NOTIMPL;
}

HRESULT CordbAsyncStackWalk::SetContext(CorDebugSetContextFlag flag, ULONG32 contextSize, BYTE context[])
{
    // Async frames from continuations do not have a context.
    return E_NOTIMPL;
}

//---------------------------------------------------------------------------------------
//
// Iterate the async continuation to the next frame.
//
// Return Value:
//    Return S_OK on success.
//    Return failure code if the unwind fails.
//    Return CORDBG_S_AT_END_OF_STACK if we have reached the end of the stack as a result of this unwind.
//    Return CORDBG_E_PAST_END_OF_STACK if we are already at the end of the stack to begin with.
//
HRESULT CordbAsyncStackWalk::Next()
{
    HRESULT hr = S_OK;
    PUBLIC_REENTRANT_API_BEGIN(this)
    {
        // Discard the cached current frame.
        m_pCurrentFrame.Clear();

        if (m_continuationAddress == 0)
            ThrowHR(CORDBG_E_PAST_END_OF_STACK);

        CORDB_ADDRESS diagnosticIP = 0;
        CORDB_ADDRESS nextContinuation;
        UINT32 state;
        IfFailThrow(m_pProcess->GetDAC()->ParseContinuation(
            m_continuationAddress,
            &diagnosticIP,
            &nextContinuation,
            &state));

        m_continuationAddress = nextContinuation;

        if (m_continuationAddress == 0)
            hr = CORDBG_S_AT_END_OF_STACK;
    }
    PUBLIC_REENTRANT_API_END(hr);
    return hr;
}

//---------------------------------------------------------------------------------------
//
// Retrieves an ICDFrame corresponding to the current frame.
//
// Arguments:
//    ppFrame - out parameter; return the ICDFrame
//
// Return Value:
//    On success return the HRs above.
//    Return CORDBG_E_PAST_END_OF_STACK if we are already at the end of the stack.
//    Return E_INVALIDARG if ppFrame is NULL
//    Return E_FAIL on other errors.
//
HRESULT CordbAsyncStackWalk::GetFrame(ICorDebugFrame ** ppFrame)
{
    HRESULT hr = S_OK;
    PUBLIC_REENTRANT_API_NO_LOCK_BEGIN(this)
    {
        ATT_REQUIRE_STOPPED_MAY_FAIL_OR_THROW(GetProcess(), ThrowHR);
        RSLockHolder lockHolder(GetProcess()->GetProcessLock());

        if (ppFrame == NULL)
            ThrowHR(E_INVALIDARG);

        IfFailThrow(PopulateFrame());

        RSInitHolder<CordbAsyncFrame> pResultFrame(m_pCurrentFrame);
        pResultFrame.TransferOwnershipExternal(ppFrame);
    }
    PUBLIC_REENTRANT_API_END(hr);
    return hr;
}
