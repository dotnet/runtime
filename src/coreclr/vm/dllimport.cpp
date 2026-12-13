// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// File: DllImport.cpp
//

//
// P/Invoke support.
//


#include "common.h"
#include <limits>

#include "vars.hpp"
#include "stublink.h"
#include "threads.h"
#include "excep.h"
#include "dllimport.h"
#include "method.hpp"
#include "siginfo.hpp"
#include "callconvbuilder.hpp"
#include "comdelegate.h"
#include "ceeload.h"
#include "mlinfo.h"
#include "eeconfig.h"
#include "comutilnative.h"
#include "corhost.h"
#include "asmconstants.h"
#include "customattribute.h"
#include "ilstubcache.h"
#include "typeparse.h"
#include "typestring.h"
#include "sigbuilder.h"
#include "sigformat.h"
#include "ecall.h"
#include "qcall.h"
#include "fieldmarshaler.h"
#include "pinvokeoverride.h"
#include "nativelibrary.h"
#include "interoplibinterface.h"

#include <formattype.h>
#include "../md/compiler/custattr.h"

#ifdef FEATURE_COMINTEROP
#include "runtimecallablewrapper.h"
#include "clrtocomcall.h"
#include "reflectioninvocation.h"
#endif // FEATURE_COMINTEROP

#include "eventtrace.h"
#ifdef FEATURE_INTERPRETER
#include "interpexec.h"
#endif // FEATURE_INTERPRETER

StubSigDesc::StubSigDesc(MethodDesc *pMD)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        SUPPORTS_DAC;
        PRECONDITION(pMD != NULL);
        PRECONDITION(!pMD->IsAsyncMethod());
    }
    CONTRACTL_END;

    m_pMD = pMD;
    m_pMT = nullptr;
    m_sig           = pMD->GetSignature();
    m_pModule       = pMD->GetModule();         // Used for token resolution.

    m_tkMethodDef = pMD->GetMemberDef();
    SigTypeContext::InitTypeContext(pMD, &m_typeContext);
    m_pMetadataModule = pMD->GetModule();
    m_pLoaderModule = pMD->GetLoaderModule();   // Used for ILStubCache selection and MethodTable creation.

    INDEBUG(InitDebugNames());
}

StubSigDesc::StubSigDesc(MethodDesc* pMD, const Signature& sig, Module* pModule, Module* pLoaderModule)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        SUPPORTS_DAC;
        PRECONDITION(pMD != NULL);
        PRECONDITION(!sig.IsEmpty());
        PRECONDITION(pModule != NULL);
    }
    CONTRACTL_END;

    m_pMD = pMD;
    m_pMT = nullptr;
    m_sig = sig;
    m_pModule = pModule;

    _ASSERTE(!pMD->IsAsyncMethod());
    m_tkMethodDef = pMD->GetMemberDef();
    SigTypeContext::InitTypeContext(pMD, &m_typeContext);
    m_pMetadataModule = pMD->GetModule();
    m_pLoaderModule = pLoaderModule == NULL ? pMD->GetLoaderModule() : pLoaderModule;   // Used for ILStubCache selection and MethodTable creation.

    INDEBUG(InitDebugNames());
}

StubSigDesc::StubSigDesc(const Signature& sig, Module* pModule, Module* pLoaderModule)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        SUPPORTS_DAC;
        PRECONDITION(!sig.IsEmpty());
        PRECONDITION(pModule != NULL);
    }
    CONTRACTL_END;

    m_pMD = nullptr;
    m_pMT = nullptr;
    m_sig = sig;
    m_pModule = pModule;
    m_tkMethodDef = mdMethodDefNil;
    m_pMetadataModule = m_pModule;
    m_pLoaderModule = pLoaderModule == NULL ? m_pModule : pLoaderModule;

    INDEBUG(InitDebugNames());
}

#ifndef DACCESS_COMPILE

static bool IsSharedStubScenario(DWORD dwStubFlags)
{
    WRAPPER_NO_CONTRACT;

    if (SF_IsTailCallStoreArgsStub(dwStubFlags) || SF_IsTailCallCallTargetStub(dwStubFlags))
    {
        return false;
    }

    if (SF_IsFieldGetterStub(dwStubFlags) || SF_IsFieldSetterStub(dwStubFlags))
    {
        return false;
    }

    if (SF_IsAsyncResumeStub(dwStubFlags))
    {
        return false;
    }

    if (SF_IsForwardPInvokeStub(dwStubFlags) && !SF_IsCALLIStub(dwStubFlags) && !SF_IsVarArgStub(dwStubFlags))
    {
        return false;
    }

#ifdef FEATURE_COMINTEROP
    if (SF_IsForwardCOMStub(dwStubFlags))
    {
        // Forward CLR->COM stubs are generated as transient IL on the CLR->COM method itself.
        return false;
    }
#endif // FEATURE_COMINTEROP

    return true;
}

static bool StubNeedsSecretArgument(DWORD dwStubFlags)
{
    WRAPPER_NO_CONTRACT;

    if (SF_IsFieldGetterStub(dwStubFlags) || SF_IsFieldSetterStub(dwStubFlags))
    {
        return false;
    }

    if (SF_IsForwardStub(dwStubFlags))
    {
        return false;
    }

    // All native-to-managed stubs currently need the secret argument.
    return true;
}

static void AppendSecretStubArgument(SigBuilder* pSigBuilder)
{
    STANDARD_VM_CONTRACT;

    TypeHandle secretStubArgument = CoreLibBinder::GetClass(CLASS__SECRET_STUB_ARGUMENT);
    pSigBuilder->AppendElementType(ELEMENT_TYPE_CMOD_INTERNAL);
    pSigBuilder->AppendByte(1);
    pSigBuilder->AppendPointer(secretStubArgument.AsPtr());
    pSigBuilder->AppendElementType(ELEMENT_TYPE_I);
}

static void AppendSecretStubArgumentToMethodDescSignature(MethodDesc* pStubMD)
{
    STANDARD_VM_CONTRACT;

    SigBuilder internalSigBuilder;
    SigPointer sigPtr = pStubMD->GetSigPointer();
    sigPtr.ConvertToInternalSignature(pStubMD->GetModule(), NULL, &internalSigBuilder, /* bSkipCustomModifier */ FALSE);

    DWORD cbInternalSig;
    PCCOR_SIGNATURE pInternalSig =
        static_cast<PCCOR_SIGNATURE>(internalSigBuilder.GetSignature(&cbInternalSig));
    SigParser sigParser(pInternalSig, cbInternalSig);

    uint32_t callConv;
    IfFailThrow(sigParser.GetCallingConvInfo(&callConv));

    SigBuilder stubSigBuilder;
    stubSigBuilder.AppendByte(static_cast<BYTE>(callConv));

    if ((callConv & IMAGE_CEE_CS_CALLCONV_GENERIC) != 0)
    {
        uint32_t genericArgCount;
        IfFailThrow(sigParser.GetData(&genericArgCount));
        stubSigBuilder.AppendData(genericArgCount);
    }

    uint32_t numArgs;
    IfFailThrow(sigParser.GetData(&numArgs));
    stubSigBuilder.AppendData(numArgs + 1);

    // Keep the secret argument before the vararg sentinel so it is a fixed parameter.
    PCCOR_SIGNATURE pReturnTypeAndFixedArgs = sigParser.GetPtr();
    IfFailThrow(sigParser.SkipExactlyOne());
    for (uint32_t i = 0; i < numArgs; i++)
    {
        BYTE elementType;
        IfFailThrow(sigParser.PeekByte(&elementType));
        if (elementType == ELEMENT_TYPE_SENTINEL)
        {
            break;
        }

        IfFailThrow(sigParser.SkipExactlyOne());
    }

    PCCOR_SIGNATURE pSentinelAndOptionalArgs = sigParser.GetPtr();
    stubSigBuilder.AppendBlob(
        (PVOID)pReturnTypeAndFixedArgs,
        static_cast<DWORD>(pSentinelAndOptionalArgs - pReturnTypeAndFixedArgs));
    AppendSecretStubArgument(&stubSigBuilder);
    stubSigBuilder.AppendBlob(
        (PVOID)pSentinelAndOptionalArgs,
        cbInternalSig - static_cast<DWORD>(pSentinelAndOptionalArgs - pInternalSig));

    DWORD cbStubSig;
    PCCOR_SIGNATURE pTemporaryStubSig =
        static_cast<PCCOR_SIGNATURE>(stubSigBuilder.GetSignature(&cbStubSig));
    PCCOR_SIGNATURE pStoredStubSig = (PCCOR_SIGNATURE)(void*)
        pStubMD->GetLoaderAllocator()->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(cbStubSig));
    memcpyNoGCRefs((void*)pStoredStubSig, pTemporaryStubSig, cbStubSig);
    pStubMD->AsDynamicMethodDesc()->SetStoredMethodSig(pStoredStubSig, cbStubSig);
}

#ifdef FEATURE_VARARGS
static void BuildVarArgUnpackSignature(PInvokeMethodDesc* pMD, SigBuilder* pSigBuilder, int* pNumFixedArgs, bool* pIsVoidReturn);
static LocalDesc GetLocalDescForVarArgLoad(TypeHandle th);
#endif // FEATURE_VARARGS

class ILStubState
{
public:
    virtual ~ILStubState() = default;
protected:
    ILStubState(
                Module* pStubModule,
                const Signature &signature,
                SigTypeContext* pTypeContext,
                DWORD dwStubFlags,
                int iLCIDParamIdx,
                MethodDesc* pTargetMD)
        : m_slIL(dwStubFlags, pStubModule, signature, pTypeContext, pTargetMD, iLCIDParamIdx)
        , m_dwStubFlags(UpdateStubFlags(dwStubFlags))
    {
        STANDARD_VM_CONTRACT;

        m_fSetLastError = 0;
    }

private:
    static DWORD UpdateStubFlags(DWORD dwStubFlags)
    {
        WRAPPER_NO_CONTRACT;

        if (IsSharedStubScenario(dwStubFlags))
            dwStubFlags |= PINVOKESTUB_FL_SHARED_STUB;

        return dwStubFlags;
    }

public:
    virtual void SetLastError(BOOL fSetLastError)
    {
        LIMITED_METHOD_CONTRACT;

        m_fSetLastError = fSetLastError;
    }

    // Records a failure that must be reported when the stub is called instead of while it is being
    // generated. Marshaling still runs, but FinishEmit discards its output and emits only the throw.
    void SetInteropExceptionInfo(RuntimeExceptionKind kind, UINT resID)
    {
        LIMITED_METHOD_CONTRACT;

        m_slIL.SetInteropExceptionInfo(kind, resID);
    }

    // We use three stub linkers to generate IL stubs.  The pre linker is the main one.  It does all the marshaling and
    // then calls the target method.  The post return linker is only used to unmarshal the return value after we return
    // from the target method.  The post linker handles all the unmarshaling for by ref arguments and clean-up.  It
    // also checks if we should throw an exception etc.
    //
    // Currently, we have two "emittable" ILCodeLabel's.  The first one is at the beginning of the pre linker.  This
    // label is used to emit code to declare and initialize clean-up flags.  Each argument which requires clean-up
    // emits one flag.  This flag is set only after the marshaling is done, and it is checked before we do any clean-up
    // in the finally.
    //
    // The second "emittable" ILCodeLabel is at the beginning of the post linker.  It is used to emit code which is
    // not safe to run in the case of an exception.  The rest of the post linker is wrapped in a finally, and it contains
    // with the necessary clean-up which should be executed in both normal and exception cases.
    virtual void BeginEmit(DWORD dwStubFlags)
    {
        WRAPPER_NO_CONTRACT;
        m_slIL.Begin(dwStubFlags);
        _ASSERTE(m_dwStubFlags == dwStubFlags);
    }

    void SetCalliTargetArgIndex(UINT uArgIdx)
    {
        WRAPPER_NO_CONTRACT;
        m_slIL.SetCalliTargetArgIndex(uArgIdx);
    }

#ifdef FEATURE_VARARGS
    void EmitUnpackVarArgs(MetaSig& fullSig, int numFixedArgs, int numVarArgs)
    {
        STANDARD_VM_CONTRACT;

        if (numVarArgs <= 0)
        {
            return;
        }

        m_slIL.InitVarArgManagedLocals(static_cast<UINT>(numFixedArgs), static_cast<UINT>(numVarArgs));

        ILCodeStream* pcsSetup = m_slIL.GetSetupCodeStream();
        DWORD dwArgsPtrLocal = pcsSetup->NewLocal(ELEMENT_TYPE_I);

        pcsSetup->EmitLDARGA(numFixedArgs);
        pcsSetup->EmitLDFLD(pcsSetup->GetToken(CoreLibBinder::GetField(FIELD__ARGUMENT_HANDLE__PTR)));
        pcsSetup->EmitLDFLD(pcsSetup->GetToken(CoreLibBinder::GetField(FIELD__VARARGS__PTR)));
        pcsSetup->EmitSTLOC(dwArgsPtrLocal);

        MetaSig optSig(fullSig);
        for (int i = 0; i < numFixedArgs; i++)
        {
            optSig.NextArg();
        }

        for (int j = 0; j < numVarArgs; j++)
        {
            optSig.NextArg();
            TypeHandle optTH = optSig.GetLastTypeHandleThrowing();
            LocalDesc optLocDesc = GetLocalDescForVarArgLoad(optTH);
            DWORD dwOptLocal = pcsSetup->NewLocal(optLocDesc);

            pcsSetup->EmitLDLOC(dwArgsPtrLocal);
            if (j > 0)
            {
                pcsSetup->EmitLDC_I4(static_cast<INT32>(j * sizeof(TypedByRef)));
                pcsSetup->EmitCONV_I();
                pcsSetup->EmitADD();
            }
            pcsSetup->EmitLDIND_I();
            pcsSetup->EmitLDIND_T(&optLocDesc);
            pcsSetup->EmitSTLOC(dwOptLocal);

            m_slIL.SetVarArgManagedLocal(static_cast<UINT>(numFixedArgs + j), dwOptLocal);
        }
    }
#endif // FEATURE_VARARGS

    virtual void MarshalReturn(MarshalInfo* pInfo, int argOffset)
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;

            PRECONDITION(CheckPointer(pInfo));
        }
        CONTRACTL_END;

        pInfo->GenerateReturnIL(&m_slIL, argOffset,
                                SF_IsForwardStub(m_dwStubFlags),
                                SF_IsFieldGetterStub(m_dwStubFlags),
                                SF_IsHRESULTSwapping(m_dwStubFlags));
    }

    virtual void MarshalArgument(MarshalInfo* pInfo, int argOffset)
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;
            PRECONDITION(CheckPointer(pInfo));
        }
        CONTRACTL_END;

        pInfo->GenerateArgumentIL(&m_slIL, argOffset, SF_IsForwardStub(m_dwStubFlags));
    }

#ifdef FEATURE_COMINTEROP
    static void EmitInterfaceClearNative(ILCodeStream* pcsEmit, DWORD dwLocalNum)
    {
        STANDARD_VM_CONTRACT;

        ILCodeLabel *pSkipClearNativeLabel = pcsEmit->NewCodeLabel();
        pcsEmit->EmitLDLOC(dwLocalNum);
        pcsEmit->EmitBRFALSE(pSkipClearNativeLabel);
        pcsEmit->EmitLDLOC(dwLocalNum);
        pcsEmit->EmitCALL(METHOD__INTERFACEMARSHALER__CLEAR_NATIVE, 1, 0);
        pcsEmit->EmitLabel(pSkipClearNativeLabel);
    }
#endif // FEATURE_COMINTEROP

    virtual void MarshalLCID(int argIdx)
    {
        STANDARD_VM_CONTRACT;

        ILCodeStream* pcs = m_slIL.GetDispatchCodeStream();

        if (SF_IsReverseStub(m_dwStubFlags))
        {
            if ((m_slIL.GetStubTargetCallingConv() & IMAGE_CEE_CS_CALLCONV_HASTHIS) == IMAGE_CEE_CS_CALLCONV_HASTHIS)
            {
                // the arg number will be incremented by LDARG if we are in an instance method
                _ASSERTE(argIdx > 0);
                argIdx--;
            }

            // call CultureInfo.get_CurrentCulture()
            pcs->EmitCALL(METHOD__CULTURE_INFO__GET_CURRENT_CULTURE, 0, 1);

            // save the current culture
            LocalDesc locDescCulture(CoreLibBinder::GetClass(CLASS__CULTURE_INFO));
            DWORD dwCultureLocalNum = pcs->NewLocal(locDescCulture);

            pcs->EmitSTLOC(dwCultureLocalNum);

            // set a new one based on the LCID passed from unmanaged
            pcs->EmitLDARG(argIdx);

            // call CultureInfo..ctor(lcid)
            // call CultureInfo.set_CurrentCulture(culture)
            pcs->EmitNEWOBJ(METHOD__CULTURE_INFO__INT_CTOR, 1);
            pcs->EmitCALL(METHOD__CULTURE_INFO__SET_CURRENT_CULTURE, 1, 0);

            // and restore the current one after the call
            m_slIL.SetCleanupNeeded();
            ILCodeStream *pcsCleanup = m_slIL.GetCleanupCodeStream();

            // call CultureInfo.set_CurrentCulture(original_culture)
            pcsCleanup->EmitLDLOC(dwCultureLocalNum);
            pcsCleanup->EmitCALL(METHOD__CULTURE_INFO__SET_CURRENT_CULTURE, 1, 0);
        }
        else
        {
            if (SF_IsCOMStub(m_dwStubFlags))
            {
                // We used to get LCID from current thread's culture here. The code
                // was replaced by the hardcoded LCID_ENGLISH_US as requested by VSTO.
                pcs->EmitLDC_I4(0x0409); // LCID_ENGLISH_US
            }
            else
            {
                // call CultureInfo.get_CurrentCulture()
                pcs->EmitCALL(METHOD__CULTURE_INFO__GET_CURRENT_CULTURE, 0, 1);

                //call CultureInfo.get_LCID(this)
                pcs->EmitCALL(METHOD__CULTURE_INFO__GET_ID, 1, 1);
            }
        }

        // add the extra arg to the unmanaged signature
        LocalDesc locDescNative(ELEMENT_TYPE_I4);
        pcs->SetStubTargetArgType(&locDescNative, false);
    }

    void SwapStubSignatures(MethodDesc* pStubMD)
    {
        STANDARD_VM_CONTRACT;

        //
        // Since the stub handles native-to-managed transitions, we have to swap the
        // stub-state-calculated stub target sig with the stub sig itself.  This is
        // because the stub target sig represents the native signature and the stub
        // sig represents the managed signature.
        //
        // The first step is to convert the managed signature to a module-independent
        // signature and then pass it off to SetStubTargetMethodSig.  Note that the
        // ILStubResolver will copy the sig, so we only need to make a temporary copy
        // of it.
        //
        SigBuilder sigBuilder;

        {
            // Convert to a module independent signature
            SigPointer sigPtr = pStubMD->GetSigPointer();
            sigPtr.ConvertToInternalSignature(pStubMD->GetModule(), NULL, &sigBuilder, /* bSkipCustomModifier */ FALSE);
        }

        //
        // The second step is to reset the sig on the stub MethodDesc to be the
        // stub-state-calculated stub target sig.
        //
        {
            //
            // make a domain-local copy of the sig so that this state can outlive the
            // compile time state.
            //
            DWORD           cbNewSig;
            PCCOR_SIGNATURE pNewSig;

            cbNewSig = GetStubTargetMethodSigLength();
            pNewSig  = (PCCOR_SIGNATURE)(void *)pStubMD->GetLoaderAllocator()->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(cbNewSig));

            memcpyNoGCRefs((void *)pNewSig, GetStubTargetMethodSig(), cbNewSig);

            pStubMD->AsDynamicMethodDesc()->SetStoredMethodSig(pNewSig, cbNewSig);

            SigPointer  sigPtr(pNewSig, cbNewSig);
            uint32_t    callConvInfo;
            IfFailThrow(sigPtr.GetCallingConvInfo(&callConvInfo));

            if (callConvInfo & CORINFO_CALLCONV_HASTHIS)
            {
                ((PTR_DynamicMethodDesc)pStubMD)->ClearFlags(DynamicMethodDesc::FlagStatic);
                pStubMD->ClearStatic();
            }
            else
            {
                ((PTR_DynamicMethodDesc)pStubMD)->SetFlags(DynamicMethodDesc::FlagStatic);
                pStubMD->SetStatic();
            }
        }

        DWORD   cbTempModuleIndependentSigLength;
        BYTE *  pTempModuleIndependentSig = (BYTE *)sigBuilder.GetSignature(&cbTempModuleIndependentSigLength);

        // Finish it
        SetStubTargetMethodSig(pTempModuleIndependentSig,
                               cbTempModuleIndependentSigLength);
    }

    void ConvertMethodDescSigToModuleIndependentSig(MethodDesc* pStubMD)
    {
        SigBuilder sigBuilder;
        _ASSERTE(pStubMD->IsNoMetadata());
        SigPointer sigPtr = pStubMD->GetSigPointer();
        sigPtr.ConvertToInternalSignature(pStubMD->GetModule(), NULL, &sigBuilder, /* bSkipCustomModifier */ FALSE);

        //
        // make a domain-local copy of the sig so that this state can outlive the
        // compile time state.
        //
        DWORD cbNewSig = sigBuilder.GetSignatureLength();
        PVOID pNewSigBuffer = sigBuilder.GetSignature(&cbNewSig);
        PCCOR_SIGNATURE pNewSig  = (PCCOR_SIGNATURE)(void *)pStubMD->GetLoaderAllocator()->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(cbNewSig));

        memcpyNoGCRefs((void *)pNewSig, pNewSigBuffer, cbNewSig);

        pStubMD->AsDynamicMethodDesc()->SetStoredMethodSig(pNewSig, cbNewSig);
    }

    void FinalizeStubSignatures(MethodDesc* pStubMD)
    {
        STANDARD_VM_CONTRACT;

        if (SF_IsReverseStub(m_dwStubFlags))
        {
            // If we're in a Reverse stub, the target signature we've built
            // is the signature of the stub, and the current signature of the stub
            // is the target signature. We need to swap them.
            SwapStubSignatures(pStubMD);
        }
        else if (pStubMD->IsDynamicMethod())
        {
            // Forward stub signatures must be module-independent when not backed by metadata.
#ifdef FEATURE_VARARGS
            if (SF_IsVarArgStub(m_dwStubFlags))
            {
                // Marshaling uses expanded optional arguments, but the managed entry point takes
                // (fixed args, RuntimeArgumentHandle, native target).
                SigBuilder sigBuilder;
                int numFixed = 0;
                bool isVoidRet = false;
                BuildVarArgUnpackSignature(static_cast<PInvokeMethodDesc*>(m_slIL.GetTargetMD()), &sigBuilder, &numFixed, &isVoidRet);

                DWORD cbNewSig = 0;
                PVOID pNewSigBuffer = sigBuilder.GetSignature(&cbNewSig);
                PCCOR_SIGNATURE pNewSig = (PCCOR_SIGNATURE)(void*)pStubMD->GetLoaderAllocator()->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(cbNewSig));
                memcpyNoGCRefs((void*)pNewSig, pNewSigBuffer, cbNewSig);
                pStubMD->AsDynamicMethodDesc()->SetStoredMethodSig(pNewSig, cbNewSig);
            }
            else
#endif // FEATURE_VARARGS
            if (StubNeedsSecretArgument(m_dwStubFlags))
            {
                AppendSecretStubArgumentToMethodDescSignature(pStubMD);
            }
            else
            {
                ConvertMethodDescSigToModuleIndependentSig(pStubMD);
            }
        }
        else
        {
            // Otherwise, our "stub" MD should be the real method desc with a metadata-based signature.
            _ASSERTE(!pStubMD->HasStoredSig());
        }
    }

    virtual void EmitInvokeTarget(MethodDesc* pTargetMD, MethodDesc* pStubMD)
    {
        STANDARD_VM_CONTRACT;

        m_slIL.DoPInvoke(m_slIL.GetDispatchCodeStream(), m_dwStubFlags, pTargetMD);
    }

    virtual void EmitExceptionHandler(LocalDesc* pNativeReturnType, LocalDesc* pManagedReturnType)
    {
#ifdef FEATURE_COMINTEROP
        STANDARD_VM_CONTRACT;

        ILCodeStream* pcsExceptionHandler = m_slIL.NewCodeStream(ILStubLinker::kExceptionHandler);
        ILCodeLabel* pReturnLabel = pcsExceptionHandler->NewCodeLabel();

        // End the outer try body with a leave to after the catch.
        pcsExceptionHandler->EmitLEAVE(pReturnLabel);

        // Close the outer try block and open the catch handler.
        pcsExceptionHandler->EndTryBlock();
        pcsExceptionHandler->BeginCatchBlock(pcsExceptionHandler->GetToken(g_pObjectClass));

        BYTE nativeReturnElemType = pNativeReturnType->ElementType[0];      // return type of the stub
        BYTE managedReturnElemType = pManagedReturnType->ElementType[0];    // return type of the mananged target

        bool returnTheHRESULT = SF_IsHRESULTSwapping(m_dwStubFlags) ||
                                    (managedReturnElemType == ELEMENT_TYPE_I4) ||
                                    (managedReturnElemType == ELEMENT_TYPE_U4);

        DWORD retvalLocalNum = m_slIL.GetReturnValueLocalNum();
        BinderMethodID getHRForException;
        getHRForException = METHOD__MARSHAL__GET_HR_FOR_EXCEPTION;

        pcsExceptionHandler->EmitCALL(getHRForException,
            0,  // WARNING: This method takes 1 input arg, the exception object.  But the ILStubLinker
                //          has no knowledge that the exception object is on the stack (because it is
                //          unaware that we've just entered a catch block), so we lie and claim that we
                //          don't take any input arguments.
            1);

        switch (nativeReturnElemType)
        {
        default:
            UNREACHABLE_MSG("Unexpected element type found on native return type.");
        case ELEMENT_TYPE_VOID:
            _ASSERTE(retvalLocalNum == (DWORD)-1);
            pcsExceptionHandler->EmitPOP();
            break;
        case ELEMENT_TYPE_I4:
        case ELEMENT_TYPE_U4:
            {
                if (!returnTheHRESULT)
                {
                    pcsExceptionHandler->EmitPOP();
                    pcsExceptionHandler->EmitLDC_I4(0);
                    pcsExceptionHandler->EmitCONV_T((CorElementType)nativeReturnElemType);
                }
                _ASSERTE(retvalLocalNum != (DWORD)-1);
                pcsExceptionHandler->EmitSTLOC(retvalLocalNum);
            }
            break;
        case ELEMENT_TYPE_R4:
            pcsExceptionHandler->EmitPOP();
            pcsExceptionHandler->EmitLDC_R4(-std::numeric_limits<float>::quiet_NaN());
            _ASSERTE(retvalLocalNum != (DWORD)-1);
            pcsExceptionHandler->EmitSTLOC(retvalLocalNum);
            break;
        case ELEMENT_TYPE_R8:
            pcsExceptionHandler->EmitPOP();
            pcsExceptionHandler->EmitLDC_R8(-std::numeric_limits<double>::quiet_NaN());
            _ASSERTE(retvalLocalNum != (DWORD)-1);
            pcsExceptionHandler->EmitSTLOC(retvalLocalNum);
            break;
        case ELEMENT_TYPE_INTERNAL:
            {
                TypeHandle returnTypeHnd = pNativeReturnType->InternalToken;
                CONSISTENCY_CHECK(returnTypeHnd.IsValueType());
                _ASSERTE(retvalLocalNum != (DWORD)-1);
                pcsExceptionHandler->EmitLDLOCA(retvalLocalNum);
                pcsExceptionHandler->EmitINITOBJ(m_slIL.GetDispatchCodeStream()->GetToken(returnTypeHnd));
            }
            break;
        case ELEMENT_TYPE_PTR:
            pcsExceptionHandler->EmitPOP();
            pcsExceptionHandler->EmitLDC_I(0);
            _ASSERTE(retvalLocalNum != (DWORD)-1);
            pcsExceptionHandler->EmitSTLOC(retvalLocalNum);
            break;
        case ELEMENT_TYPE_BOOLEAN:
        case ELEMENT_TYPE_CHAR:
        case ELEMENT_TYPE_I1:
        case ELEMENT_TYPE_U1:
        case ELEMENT_TYPE_I2:
        case ELEMENT_TYPE_U2:
        case ELEMENT_TYPE_I8:
        case ELEMENT_TYPE_U8:
        case ELEMENT_TYPE_I:
        case ELEMENT_TYPE_U:
            pcsExceptionHandler->EmitPOP();
            pcsExceptionHandler->EmitLDC_I4(0);
            pcsExceptionHandler->EmitCONV_T((CorElementType)nativeReturnElemType);
            _ASSERTE(retvalLocalNum != (DWORD)-1);
            pcsExceptionHandler->EmitSTLOC(retvalLocalNum);
            break;
        }

        pcsExceptionHandler->EmitLEAVE(pReturnLabel);
        pcsExceptionHandler->EndCatchBlock();
        pcsExceptionHandler->EmitLabel(pReturnLabel);
        if (nativeReturnElemType != ELEMENT_TYPE_VOID)
        {
            _ASSERTE(retvalLocalNum != (DWORD)-1);
            pcsExceptionHandler->EmitLDLOC(retvalLocalNum);
        }
        pcsExceptionHandler->EmitRET();
#endif // FEATURE_COMINTEROP
    }

#ifndef DACCESS_COMPILE
    virtual COR_ILMETHOD_DECODER* FinishEmit(MethodDesc* pStubMD, ILStubResolver* pResolver)
    {
        STANDARD_VM_CONTRACT;

        ILCodeStream* pcsMarshal = m_slIL.GetMarshalCodeStream();
        ILCodeStream* pcsUnmarshal = m_slIL.GetUnmarshalCodeStream();
        ILCodeStream* pcsDispatch = m_slIL.GetDispatchCodeStream();

        if (SF_IsHRESULTSwapping(m_dwStubFlags) && m_slIL.StubHasVoidReturnType())
        {
            // if the return type is void, but we're doing HRESULT swapping, we
            // need to set the return type here.  Otherwise, the return value
            // marshaler will do this.
            pcsMarshal->SetStubTargetReturnType(ELEMENT_TYPE_I4);    // HRESULT

            if (SF_IsReverseStub(m_dwStubFlags))
            {
                // reverse interop needs to seed the return value if the
                // managed function returns void but we're doing hresult
                // swapping.
                pcsUnmarshal->EmitLDC_I4(S_OK);
            }
        }

        LocalDesc nativeReturnType;
        LocalDesc managedReturnType;
        bool hasTryCatchForHRESULT = SF_IsReverseCOMStub(m_dwStubFlags)
                                    && !SF_IsFieldGetterStub(m_dwStubFlags)
                                    && !SF_IsFieldSetterStub(m_dwStubFlags);

        bool hasTryCatchExceptionHandler = hasTryCatchForHRESULT;

#ifdef FEATURE_COMINTEROP
        if (hasTryCatchForHRESULT)
        {
            m_slIL.GetStubTargetReturnType(&nativeReturnType);
            m_slIL.GetStubReturnType(&managedReturnType);
        }
#endif // FEATURE_COMINTEROP

        if (SF_IsReverseStub(m_dwStubFlags) && StubNeedsSecretArgument(m_dwStubFlags))
        {
            m_slIL.AppendSecretStubArgumentToTargetSignature();
        }

        // Don't touch target signatures from this point on otherwise it messes up the
        // cache in ILStubState::GetStubTargetMethodSig.

#ifdef _DEBUG
        {
            // The native and local signatures should not have any tokens.
            // All token references should have been converted to
            // ELEMENT_TYPE_INTERNAL.
            //
            // Note that MetaSig::GetReturnType and NextArg will normalize
            // ELEMENT_TYPE_INTERNAL back to CLASS or VALUETYPE.
            //
            // <TODO> need to recursively check ELEMENT_TYPE_FNPTR signatures </TODO>

            SigTypeContext typeContext;  // this is an empty type context: COM calls are guaranteed to not be generics.
            MetaSig nsig(
                GetStubTargetMethodSig(),
                GetStubTargetMethodSigLength(),
                CoreLibBinder::GetModule(),
                &typeContext);

            CorElementType type;
            IfFailThrow(nsig.GetReturnProps().PeekElemType(&type));
            CONSISTENCY_CHECK(ELEMENT_TYPE_CLASS != type && ELEMENT_TYPE_VALUETYPE != type);

            while (ELEMENT_TYPE_END != (type = nsig.NextArg()))
            {
                IfFailThrow(nsig.GetArgProps().PeekElemType(&type));
                CONSISTENCY_CHECK(ELEMENT_TYPE_CLASS != type && ELEMENT_TYPE_VALUETYPE != type);
            }
        }
#endif // _DEBUG

        // <NOTE>
        // The profiler helpers below must be called immediately before and after the call to the target.
        // The debugger trace call helpers are invoked from StubRareDisableWorker
        // </NOTE>

#if defined(PROFILING_SUPPORTED)
        DWORD dwMethodDescLocalNum = (DWORD)-1;

        // Notify the profiler of call out of the runtime
        if (CORProfilerTrackTransitions()
            && !SF_SkipTransitionNotify(m_dwStubFlags)
            && SF_IsForwardStub(m_dwStubFlags))
        {
            dwMethodDescLocalNum = m_slIL.EmitProfilerBeginTransitionCallback(pcsDispatch, pStubMD, m_dwStubFlags);
            _ASSERTE(dwMethodDescLocalNum != (DWORD)-1);
        }
#endif // PROFILING_SUPPORTED

        // For CoreClr, clear the last error before calling the target that returns last error.
        // There isn't always a way to know the function have failed without checking last error,
        // in particular on Unix.
        if (m_fSetLastError && SF_IsForwardStub(m_dwStubFlags))
        {
            pcsDispatch->EmitCALL(METHOD__STUBHELPERS__CLEAR_LAST_ERROR, 0, 0);
        }

        // Invoke the target (calli, call method, call delegate, get/set field, etc.)
        EmitInvokeTarget(m_slIL.GetTargetMD(), pStubMD);

        // Saving last error must be the first thing we do after returning from the target
        if (m_fSetLastError && SF_IsForwardStub(m_dwStubFlags))
        {
            pcsDispatch->EmitCALL(METHOD__STUBHELPERS__SET_LAST_ERROR, 0, 0);
        }

#ifdef VERIFY_HEAP
        if (SF_IsForwardStub(m_dwStubFlags) && g_pConfig->InteropValidatePinnedObjects())
        {
            // call StubHelpers.ValidateObject/StubHelpers.ValidateByref on pinned locals
            m_slIL.EmitObjectValidation(pcsDispatch, pStubMD, m_dwStubFlags);
        }
#endif // VERIFY_HEAP

#if defined(PROFILING_SUPPORTED)
        // Notify the profiler of return back into the runtime
        if (dwMethodDescLocalNum != (DWORD)-1)
        {
            m_slIL.EmitProfilerEndTransitionCallback(pcsDispatch, m_dwStubFlags, dwMethodDescLocalNum);
        }
#endif // PROFILING_SUPPORTED

#ifdef FEATURE_COMINTEROP
        if (SF_IsForwardCOMStub(m_dwStubFlags))
        {
            // Make sure that the RCW stays alive for the duration of the call.
            m_slIL.EmitLoadRCWThis(pcsDispatch, m_dwStubFlags);
            pcsDispatch->EmitCALL(METHOD__GC__KEEP_ALIVE, 1, 0);
        }
#endif // FEATURE_COMINTEROP

        if (SF_IsHRESULTSwapping(m_dwStubFlags))
        {
            if (SF_IsForwardStub(m_dwStubFlags) && !SF_IsCOMLateBoundStub(m_dwStubFlags))
            {
                ILCodeLabel* pSkipThrowLabel = pcsDispatch->NewCodeLabel();

                pcsDispatch->EmitDUP();
                pcsDispatch->EmitLDC_I4(0); // Compare against S_OK (i.e. 0).
                pcsDispatch->EmitBGE(pSkipThrowLabel);

#ifdef FEATURE_COMINTEROP
                if (SF_IsCOMStub(m_dwStubFlags))
                {
                    // Forward CLR->COM stubs are generated as transient IL on the CLR->COM method
                    // itself, so the interface the call is dispatched on is known here and can be
                    // baked into the IL as a type token.
                    _ASSERTE(pStubMD != NULL && pStubMD->IsCLRToCOMCall());
                    MethodTable* pInterfaceMT = CLRToCOMCallInfo::FromMethodDesc(pStubMD)->m_pInterfaceMT;
                    _ASSERTE(pInterfaceMT != NULL);

                    pcsDispatch->EmitLDTOKEN(pcsDispatch->GetToken(pInterfaceMT));
                    pcsDispatch->EmitLDLOC(m_slIL.GetTargetInterfacePointerLocalNum());

                    pcsDispatch->EmitCALL(METHOD__STUBHELPERS__GET_COM_HR_EXCEPTION_OBJECT, 3, 1);
                }
                else
#endif // FEATURE_COMINTEROP
                {
                    pcsDispatch->EmitCALL(METHOD__STUBHELPERS__GET_HR_EXCEPTION_OBJECT, 1, 1);
                }

                pcsDispatch->EmitTHROW();
                pcsDispatch->EmitLDC_I4(0);   // keep the IL stack balanced across the branch and the fall-through
                pcsDispatch->EmitLabel(pSkipThrowLabel);
                pcsDispatch->EmitPOP();
            }
        }

        if (SF_IsCheckPendingException(m_dwStubFlags)
            && SF_IsForwardStub(m_dwStubFlags))
        {
            ILCodeLabel* pSkipThrowLabel = pcsDispatch->NewCodeLabel();

            pcsDispatch->EmitCALL(METHOD__STUBHELPERS__GET_PENDING_EXCEPTION_OBJECT, 0, 1);
            pcsDispatch->EmitDUP();
            pcsDispatch->EmitBRFALSE(pSkipThrowLabel);
            pcsDispatch->EmitTHROW();
            pcsDispatch->EmitLDC_I4(0);   // keep the IL stack balanced across the branch and the fall-through
            pcsDispatch->EmitLabel(pSkipThrowLabel);
            pcsDispatch->EmitPOP();
        }

        m_slIL.End(m_dwStubFlags);
        if (!hasTryCatchForHRESULT) // we will 'leave' the try scope and then 'ret' from outside
        {
            pcsUnmarshal->EmitRET();
        }

        if (m_slIL.HasInteropExceptionInfo())
        {
            m_slIL.ClearCode();
            m_slIL.GenerateInteropException(pcsMarshal);
        }
        else if (m_slIL.HasInteropParamExceptionInfo())
        {
            m_slIL.ClearCode();
            m_slIL.GenerateInteropParamException(pcsMarshal);
        }

        FinalizeStubSignatures(pStubMD);

        if (hasTryCatchExceptionHandler)
        {
            EmitExceptionHandler(&nativeReturnType, &managedReturnType);
        }

        CORJIT_FLAGS jitFlags(CORJIT_FLAGS::CORJIT_FLAG_IL_STUB);
        COR_ILMETHOD_DECODER* pILHeader = pResolver->FinalizeILStub(&m_slIL, jitFlags);

        pResolver->SetStubTargetMethodSig(
            GetStubTargetMethodSig(),
            GetStubTargetMethodSigLength());

        // Extract resolved EH clause info for logging and ETW
        ILStubEHClause cleanupTryFinally{};
        ILStubEHClause tryCatchClause{};
        for (size_t i = 0; i < pILHeader->EHCount(); i++)
        {
            ILStubEHClause clause = m_slIL.GetEHClause(i);
            if (clause.kind == ILStubEHClause::kFinally)
                cleanupTryFinally = clause;
            else if (clause.kind == ILStubEHClause::kTypedCatch)
                tryCatchClause = clause;
        }

#ifdef LOGGING
        LOG((LF_STUBS, LL_INFO1000, "---------------------------------------------------------------------\n"));
        LOG((LF_STUBS, LL_INFO1000, "PInvoke IL stub dump: %s::%s\n", pStubMD->m_pszDebugClassName, pStubMD->m_pszDebugMethodName));
        if (LoggingEnabled() && LoggingOn(LF_STUBS, LL_INFO1000))
        {
            CQuickBytes qbManaged;
            CQuickBytes qbLocal;

            PCCOR_SIGNATURE pManagedSig;
            ULONG           cManagedSig;

            IMDInternalImport* pIMDI = CoreLibBinder::GetModule()->GetMDImport();

            pStubMD->GetSig(&pManagedSig, &cManagedSig);

            PrettyPrintSig(pManagedSig, cManagedSig, "*",  &qbManaged, pStubMD->GetMDImport(), NULL);
            PrettyPrintSig(pILHeader->LocalVarSig, pILHeader->cbLocalVarSig, NULL, &qbLocal,   pIMDI, NULL);

            LOG((LF_STUBS, LL_INFO1000, "incoming managed sig: %p: %s\n", pManagedSig, (const char*)qbManaged.Ptr()));
            LOG((LF_STUBS, LL_INFO1000, "locals sig:           %p: %s\n", pILHeader->LocalVarSig, (const char*)qbLocal.Ptr()));

            if (cleanupTryFinally.cbHandlerLength != 0)
            {
                LOG((LF_STUBS, LL_INFO1000, "try_begin: 0x%04x try_end: 0x%04x finally_begin: 0x%04x finally_end: 0x%04x \n",
                    cleanupTryFinally.dwTryBeginOffset, cleanupTryFinally.dwTryBeginOffset + cleanupTryFinally.cbTryLength,
                    cleanupTryFinally.dwHandlerBeginOffset, cleanupTryFinally.dwHandlerBeginOffset + cleanupTryFinally.cbHandlerLength));
            }
            if (tryCatchClause.cbHandlerLength != 0)
            {
                LOG((LF_STUBS, LL_INFO1000, "try_begin: 0x%04x try_end: 0x%04x catch_begin: 0x%04x catch_end: 0x%04x type_token: 0x%08x\n",
                    tryCatchClause.dwTryBeginOffset, tryCatchClause.dwTryBeginOffset + tryCatchClause.cbTryLength,
                    tryCatchClause.dwHandlerBeginOffset, tryCatchClause.dwHandlerBeginOffset + tryCatchClause.cbHandlerLength,
                    tryCatchClause.dwTypeToken));
            }

            LogILStubFlags(LF_STUBS, LL_INFO1000, m_dwStubFlags);

            m_slIL.LogILStub(jitFlags);
        }
        LOG((LF_STUBS, LL_INFO1000, "^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^^\n"));
#endif // LOGGING

        //
        // Publish ETW events for IL stubs
        //

        // If the category and the event is enabled...
        if (ETW_EVENT_ENABLED(MICROSOFT_WINDOWS_DOTNETRUNTIME_PROVIDER_DOTNET_Context, ILStubGenerated))
        {
            EtwOnILStubGenerated(
                pStubMD,
                pILHeader->LocalVarSig,
                pILHeader->cbLocalVarSig,
                jitFlags,
                &tryCatchClause,
                &cleanupTryFinally,
                pILHeader->GetMaxStack(),
                (DWORD)pILHeader->GetCodeSize()
                );
        }

        return pILHeader;
    }

    //
    // Truncates a SString by first converting it to unicode and truncate it
    // if it is larger than size. "..." will be appended if it is truncated.
    //
    void TruncateUnicodeString(SString &string, COUNT_T bufSize)
    {
        string.Normalize();
        if ((string.GetCount() + 1) * sizeof(WCHAR) > bufSize)
        {
            _ASSERTE(bufSize / sizeof(WCHAR) > 4);
            string.Truncate(string.Begin() + bufSize / sizeof(WCHAR) - 4);
            string.Append(W("..."));
        }
    }

    //---------------------------------------------------------------------------------------
    //
    void
    EtwOnILStubGenerated(
        MethodDesc *    pStubMD,
        PCCOR_SIGNATURE pbLocalSig,
        DWORD           cbSig,
        CORJIT_FLAGS    jitFlags,
        ILStubEHClause * pConvertToHRTryCatchBounds,
        ILStubEHClause * pCleanupTryFinallyBounds,
        DWORD           maxStack,
        DWORD           cbCode)
    {
        STANDARD_VM_CONTRACT;

        //
        // Interop Method Information
        //
        MethodDesc *pTargetMD = m_slIL.GetTargetMD();
        SString strNamespaceOrClassName, strMethodName, strMethodSignature;
        UINT64 uModuleId = 0;

        if (pTargetMD)
        {
            pTargetMD->GetMethodInfoWithNewSig(strNamespaceOrClassName, strMethodName, strMethodSignature);
            uModuleId = (UINT64)(TADDR)pTargetMD->GetModule();
        }

        //
        // Stub Method Signature
        //
        SString stubNamespaceOrClassName, stubMethodName, stubMethodSignature;
        pStubMD->GetMethodInfoWithNewSig(stubNamespaceOrClassName, stubMethodName, stubMethodSignature);

        IMDInternalImport *pStubImport = pStubMD->GetModule()->GetMDImport();

        CQuickBytes qbLocal;
        PrettyPrintSig(pbLocalSig, (DWORD)cbSig, NULL, &qbLocal,  pStubImport, NULL);

        SString strLocalSig(SString::Utf8, (LPCUTF8)qbLocal.Ptr());

        //
        // Native Signature
        //
        SString strNativeSignature;
        if (m_dwStubFlags & PINVOKESTUB_FL_REVERSE_INTEROP)
        {
            // Reverse interop. Use StubSignature
            strNativeSignature = stubMethodSignature;
        }
        else
        {
            // Forward interop. Use StubTarget signature
            PCCOR_SIGNATURE pCallTargetSig = GetStubTargetMethodSig();
            DWORD           cCallTargetSig = GetStubTargetMethodSigLength();

            CQuickBytes qbCallTargetSig;

            PrettyPrintSig(pCallTargetSig, cCallTargetSig, "", &qbCallTargetSig,  pStubImport, NULL);

            strNativeSignature.SetUTF8((LPCUTF8)qbCallTargetSig.Ptr());
        }

        //
        // Dump IL stub code
        //
        SString strILStubCode;
        strILStubCode.Preallocate(4096);    // Preallocate 4K bytes to avoid unnecessary growth

        strILStubCode.AppendPrintf("// Code size\t%d (0x%04x)\n", cbCode, cbCode);
        strILStubCode.AppendPrintf(".maxstack %d \n", maxStack);
        strILStubCode.AppendPrintf(".locals %s\n", strLocalSig.GetUTF8());

        m_slIL.LogILStub(jitFlags, &strILStubCode);

        if (pConvertToHRTryCatchBounds->cbTryLength != 0 && pConvertToHRTryCatchBounds->cbHandlerLength != 0)
        {
            strILStubCode.AppendPrintf(
                ".try IL_%04x to IL_%04x catch handler IL_%04x to IL_%04x\n",
                pConvertToHRTryCatchBounds->dwTryBeginOffset,
                pConvertToHRTryCatchBounds->dwTryBeginOffset + pConvertToHRTryCatchBounds->cbTryLength,
                pConvertToHRTryCatchBounds->dwHandlerBeginOffset,
                pConvertToHRTryCatchBounds->dwHandlerBeginOffset + pConvertToHRTryCatchBounds->cbHandlerLength);
        }

        if (pCleanupTryFinallyBounds->cbTryLength != 0 && pCleanupTryFinallyBounds->cbHandlerLength != 0)
        {
            strILStubCode.AppendPrintf(
                ".try IL_%04x to IL_%04x finally handler IL_%04x to IL_%04x\n",
                pCleanupTryFinallyBounds->dwTryBeginOffset,
                pCleanupTryFinallyBounds->dwTryBeginOffset + pCleanupTryFinallyBounds->cbTryLength,
                pCleanupTryFinallyBounds->dwHandlerBeginOffset,
                pCleanupTryFinallyBounds->dwHandlerBeginOffset + pCleanupTryFinallyBounds->cbHandlerLength);
        }

        //
        // Fire the event
        //
        DWORD dwFlags = 0;
        if (m_dwStubFlags & PINVOKESTUB_FL_REVERSE_INTEROP)
            dwFlags |= ETW_IL_STUB_FLAGS_REVERSE_INTEROP;
#ifdef FEATURE_COMINTEROP
        if (m_dwStubFlags & PINVOKESTUB_FL_COM)
            dwFlags |= ETW_IL_STUB_FLAGS_COM_INTEROP;
#endif // FEATURE_COMINTEROP
        if (m_dwStubFlags & PINVOKESTUB_FL_DELEGATE)
            dwFlags |= ETW_IL_STUB_FLAGS_DELEGATE;
        if (m_dwStubFlags & PINVOKESTUB_FL_CONVSIGASVARARG)
            dwFlags |= ETW_IL_STUB_FLAGS_VARARG;
        if (m_dwStubFlags & PINVOKESTUB_FL_UNMANAGED_CALLI)
            dwFlags |= ETW_IL_STUB_FLAGS_UNMANAGED_CALLI;
        if (m_dwStubFlags & PINVOKESTUB_FL_STRUCT_MARSHAL)
            dwFlags |= ETW_IL_STUB_FLAGS_STRUCT_MARSHAL;

        DWORD dwToken = 0;
        if (pTargetMD)
        {
            _ASSERTE(!pTargetMD->IsAsyncVariantMethod());
            dwToken = pTargetMD->GetMemberDef();
        }


        //
        // Truncate string fields. Make sure the whole event is less than 64KB
        //
        TruncateUnicodeString(strNamespaceOrClassName, ETW_IL_STUB_EVENT_STRING_FIELD_MAXSIZE);
        TruncateUnicodeString(strMethodName,           ETW_IL_STUB_EVENT_STRING_FIELD_MAXSIZE);
        TruncateUnicodeString(strMethodSignature,      ETW_IL_STUB_EVENT_STRING_FIELD_MAXSIZE);
        TruncateUnicodeString(strNativeSignature,      ETW_IL_STUB_EVENT_STRING_FIELD_MAXSIZE);
        TruncateUnicodeString(stubMethodSignature,     ETW_IL_STUB_EVENT_STRING_FIELD_MAXSIZE);
        TruncateUnicodeString(strILStubCode,           ETW_IL_STUB_EVENT_CODE_STRING_FIELD_MAXSIZE);

        //
        // Fire ETW event
        //
        FireEtwILStubGenerated(
            GetClrInstanceId(),                         // ClrInstanceId
            uModuleId,                                  // ModuleIdentifier
            (UINT64)pStubMD,                            // StubMethodIdentifier
            dwFlags,                                    // StubFlags
            dwToken,                                    // ManagedInteropMethodToken
            strNamespaceOrClassName.GetUnicode(),       // ManagedInteropMethodNamespace
            strMethodName.GetUnicode(),                 // ManagedInteropMethodName
            strMethodSignature.GetUnicode(),            // ManagedInteropMethodSignature
            strNativeSignature.GetUnicode(),            // NativeSignature
            stubMethodSignature.GetUnicode(),           // StubMethodSigature
            strILStubCode.GetUnicode()                  // StubMethodILCode
            );
    } // EtwOnILStubGenerated
#endif // DACCESS_COMPILE

#ifdef LOGGING
    //---------------------------------------------------------------------------------------
    //
    static inline void LogOneFlag(DWORD flags, DWORD flag, LPCSTR str, DWORD facility, DWORD level)
    {
        LIMITED_METHOD_CONTRACT;
        if (flags & flag)
        {
            LOG((facility, level, "%s", str));
        }
    }

    static void LogILStubFlags(DWORD facility, DWORD level, DWORD dwStubFlags)
    {
        LIMITED_METHOD_CONTRACT;
        LOG((facility, level, "dwStubFlags: 0x%08x\n", dwStubFlags));
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_CONVSIGASVARARG,         "   PINVOKESTUB_FL_CONVSIGASVARARG\n", facility, level);
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_BESTFIT,                 "   PINVOKESTUB_FL_BESTFIT\n", facility, level);
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_THROWONUNMAPPABLECHAR,   "   PINVOKESTUB_FL_THROWONUNMAPPABLECHAR\n", facility, level);
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_SKIP_TRANSITION_NOTIFY,  "   PINVOKESTUB_FL_SKIP_TRANSITION_NOTIFY\n", facility, level);
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_DELEGATE,                "   PINVOKESTUB_FL_DELEGATE\n", facility, level);
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_DOHRESULTSWAPPING,       "   PINVOKESTUB_FL_DOHRESULTSWAPPING\n", facility, level);
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_REVERSE_INTEROP,         "   PINVOKESTUB_FL_REVERSE_INTEROP\n", facility, level);
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_STRUCT_MARSHAL,          "   PINVOKESTUB_FL_STRUCT_MARSHAL\n", facility, level);
#ifdef FEATURE_COMINTEROP
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_COM,                     "   PINVOKESTUB_FL_COM\n", facility, level);
#endif // FEATURE_COMINTEROP
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_GENERATEDEBUGGABLEIL,    "   PINVOKESTUB_FL_GENERATEDEBUGGABLEIL\n", facility, level);
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_UNMANAGED_CALLI,         "   PINVOKESTUB_FL_UNMANAGED_CALLI\n", facility, level);
#ifdef FEATURE_COMINTEROP
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_FIELDGETTER,             "   PINVOKESTUB_FL_FIELDGETTER\n", facility, level);
        LogOneFlag(dwStubFlags, PINVOKESTUB_FL_FIELDSETTER,             "   PINVOKESTUB_FL_FIELDSETTER\n", facility, level);
#endif // FEATURE_COMINTEROP

        //
        // no need to log the internal flags, let's just assert what we expect to see...
        //
        CONSISTENCY_CHECK(!SF_IsCOMLateBoundStub(dwStubFlags));
        CONSISTENCY_CHECK(!SF_IsCOMEventCallStub(dwStubFlags));

        DWORD dwKnownMask =
            PINVOKESTUB_FL_CONVSIGASVARARG          |
            PINVOKESTUB_FL_BESTFIT                  |
            PINVOKESTUB_FL_THROWONUNMAPPABLECHAR    |
            PINVOKESTUB_FL_SKIP_TRANSITION_NOTIFY   |
            PINVOKESTUB_FL_DELEGATE                 |
            PINVOKESTUB_FL_DOHRESULTSWAPPING        |
            PINVOKESTUB_FL_REVERSE_INTEROP          |
            PINVOKESTUB_FL_GENERATEDEBUGGABLEIL     |
            PINVOKESTUB_FL_UNMANAGED_CALLI          |
            PINVOKESTUB_FL_STRUCT_MARSHAL           |
#ifdef FEATURE_COMINTEROP
            PINVOKESTUB_FL_COM                      |
            PINVOKESTUB_FL_COMLATEBOUND             |   // internal
            PINVOKESTUB_FL_COMEVENTCALL             |   // internal
            PINVOKESTUB_FL_FIELDGETTER              |
            PINVOKESTUB_FL_FIELDSETTER              |
#endif // FEATURE_COMINTEROP
            0;

        DWORD dwUnknownFlags = dwStubFlags & ~dwKnownMask;
        if (0 != dwUnknownFlags)
        {
            LOG((facility, level, "UNKNOWN FLAGS: 0x%08x\n", dwUnknownFlags));
        }
    }
#endif // LOGGING

    PCCOR_SIGNATURE GetStubTargetMethodSig()
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;
        }
        CONTRACTL_END;

        BYTE *pb;

        if (!m_qbNativeFnSigBuffer.Size())
        {
            DWORD cb = m_slIL.GetStubTargetMethodSigSize();
            pb = (BYTE *)m_qbNativeFnSigBuffer.AllocThrows(cb);

            m_slIL.GetStubTargetMethodSig(pb, cb);
        }
        else
        {
            pb = (BYTE*)m_qbNativeFnSigBuffer.Ptr();
        }

        return pb;
    }

    DWORD
    GetStubTargetMethodSigLength()
    {
        WRAPPER_NO_CONTRACT;

        return m_slIL.GetStubTargetMethodSigSize();
    }

    void SetStubTargetMethodSig(PCCOR_SIGNATURE pSig, DWORD cSig)
    {
        WRAPPER_NO_CONTRACT;

        m_slIL.SetStubTargetMethodSig(pSig, cSig);
        m_qbNativeFnSigBuffer.Shrink(0);
    }

    DWORD GetFlags() const { return m_dwStubFlags; }

protected:
    CQuickBytes         m_qbNativeFnSigBuffer;
    PInvokeStubLinker   m_slIL;
    BOOL                m_fSetLastError;
    DWORD               m_dwStubFlags;
};

class PInvoke_ILStubState final : public ILStubState
{
public:

    PInvoke_ILStubState(Module* pStubModule, const Signature &signature, SigTypeContext *pTypeContext, DWORD dwStubFlags,
                        CorInfoCallConvExtension unmgdCallConv, int iLCIDParamIdx, MethodDesc* pTargetMD)
        : ILStubState(
                pStubModule,
                signature,
                pTypeContext,
                UpdateStubFlags(dwStubFlags, pTargetMD),
                iLCIDParamIdx,
                pTargetMD)
    {
        STANDARD_VM_CONTRACT;
        m_slIL.SetCallingConvention(unmgdCallConv, SF_IsVarArgStub(dwStubFlags));
    }

private:
    static DWORD UpdateStubFlags(DWORD dwStubFlags, MethodDesc* pTargetMD)
    {
        if (TargetHasThis(dwStubFlags))
        {
            dwStubFlags |= PINVOKESTUB_FL_TARGET_HAS_THIS;
        }
        if (StubHasThis(dwStubFlags))
        {
            dwStubFlags |= PINVOKESTUB_FL_STUB_HAS_THIS;
        }
        if ((dwStubFlags & PINVOKESTUB_FL_SUPPRESSGCTRANSITION) == 0
            && TargetSuppressGCTransition(dwStubFlags, pTargetMD))
        {
            dwStubFlags |= PINVOKESTUB_FL_SUPPRESSGCTRANSITION;
        }
        if (HasCheckForPendingException(pTargetMD))
        {
            dwStubFlags |= PINVOKESTUB_FL_CHECK_PENDING_EXCEPTION;
        }
        return dwStubFlags;
    }

    static BOOL TargetHasThis(DWORD dwStubFlags)
    {
        //
        // in reverse pinvoke on delegate, the managed target will
        // have a 'this' pointer, but the unmanaged signature does
        // not.
        //
        return SF_IsReverseDelegateStub(dwStubFlags);
    }

    static BOOL StubHasThis(DWORD dwStubFlags)
    {
        //
        // in forward pinvoke on a delegate, the stub will have a
        // 'this' pointer, but the unmanaged target will not.
        //
        return SF_IsForwardDelegateStub(dwStubFlags);
    }

    static BOOL TargetSuppressGCTransition(DWORD dwStubFlags, MethodDesc* pTargetMD)
    {
        return SF_IsForwardStub(dwStubFlags) && pTargetMD && pTargetMD->ShouldSuppressGCTransition();
    }

    static BOOL HasCheckForPendingException(MethodDesc* pTargetMD)
    {
        if (pTargetMD == NULL || !pTargetMD->IsPInvoke())
            return FALSE;

        auto pNMD = (PInvokeMethodDesc*)pTargetMD;
        if (!Interop::ShouldCheckForPendingException(pNMD))
            return FALSE;

        return TRUE;
    }
};

#ifdef TARGET_X86
// A stub state that doesn't actually generate IL but provides enough implementation
// that we can use CreatePInvokeStubWorker to compute the argument stack size for a PInvoke call.
class PInvoke_StackArgumentSize_ILStubState final : public ILStubState
{
public:
    PInvoke_StackArgumentSize_ILStubState(Module* pStubModule, const Signature &signature, SigTypeContext *pTypeContext, DWORD dwStubFlags,
                                            CorInfoCallConvExtension unmgdCallConv, int iLCIDParamIdx, MethodDesc* pTargetMD)
        : ILStubState(
                pStubModule,
                signature,
                pTypeContext,
                dwStubFlags,
                iLCIDParamIdx,
                pTargetMD)
    {
        STANDARD_VM_CONTRACT;
        m_slIL.SetCallingConvention(unmgdCallConv, SF_IsVarArgStub(dwStubFlags));
    }

    void BeginEmit(DWORD dwStubFlags)  // PInvoke with argument stack size computation IL
    {
        LIMITED_METHOD_CONTRACT;
    }

    void EmitInvokeTarget(MethodDesc* pTargetMD, MethodDesc* pStubMD)
    {
        LIMITED_METHOD_CONTRACT;
    }

    void MarshalReturn(MarshalInfo* pInfo, int argOffset)
    {
        LIMITED_METHOD_CONTRACT;
    }

    void MarshalArgument(MarshalInfo* pInfo, int argOffset)
    {
        STANDARD_VM_CONTRACT;
        pInfo->SetupArgumentSizes();
    }

    void MarshalLCID(int argIdx)
    {
        LIMITED_METHOD_CONTRACT;
    }

    COR_ILMETHOD_DECODER* FinishEmit(MethodDesc* pStubMD, ILStubResolver* pResolver)
    {
        LIMITED_METHOD_CONTRACT;

        return nullptr;
    }
};
#endif // TARGET_X86

#ifdef FEATURE_COMINTEROP
class CLRToCOM_ILStubState : public ILStubState
{
public:

    CLRToCOM_ILStubState(Module* pStubModule, const Signature &signature, SigTypeContext *pTypeContext, DWORD dwStubFlags,
                         int iLCIDParamIdx, MethodDesc* pTargetMD)
        : ILStubState(
                pStubModule,
                signature,
                pTypeContext,
                dwStubFlags | PINVOKESTUB_FL_STUB_HAS_THIS | PINVOKESTUB_FL_TARGET_HAS_THIS,
                iLCIDParamIdx,
                pTargetMD)
    {
        STANDARD_VM_CONTRACT;

        if (SF_IsForwardStub(dwStubFlags))
        {
            m_slIL.SetCallingConvention(CorInfoCallConvExtension::Stdcall, SF_IsVarArgStub(dwStubFlags));
        }
    }

    void BeginEmit(DWORD dwStubFlags)  // CLR to COM IL
    {
        STANDARD_VM_CONTRACT;

        ILStubState::BeginEmit(dwStubFlags);

        ILCodeStream *pcsDispatch = m_slIL.GetDispatchCodeStream();

        // add the 'this' COM IP parameter to the target CALLI
        m_slIL.GetMarshalCodeStream()->SetStubTargetArgType(ELEMENT_TYPE_I, false);

        // convert 'this' to COM IP and the target method entry point
        m_slIL.EmitLoadRCWThis(pcsDispatch, m_dwStubFlags);

        // Forward CLR->COM stubs are generated as transient IL on the CLR->COM method itself, so the
        // interface and the slot within it are known here and can be baked into the IL.
        MethodDesc* pTargetMD = m_slIL.GetTargetMD();
        _ASSERTE(pTargetMD != NULL && pTargetMD->IsCLRToCOMCall());
        CLRToCOMCallInfo* pComInfo = CLRToCOMCallInfo::FromMethodDesc(pTargetMD);
        _ASSERTE(pComInfo->m_pInterfaceMT != NULL);

        pcsDispatch->EmitLDC_I((DWORD_PTR)pComInfo->m_pInterfaceMT);
        pcsDispatch->EmitLDC_I4(pComInfo->m_cachedComSlot);

        pcsDispatch->EmitLDLOCA(m_slIL.GetTargetEntryPointLocalNum());

        DWORD dwIPRequiresCleanupLocalNum = pcsDispatch->NewLocal(ELEMENT_TYPE_BOOLEAN);
        pcsDispatch->EmitLDLOCA(dwIPRequiresCleanupLocalNum);

        // StubHelpers.GetCOMIPFromRCW(object objSrc, IntPtr pInterfaceMT, int comSlot, out IntPtr ppTarget, out bool pfNeedsRelease)
        pcsDispatch->EmitCALL(METHOD__STUBHELPERS__GET_COM_IP_FROM_RCW, 5, 1);

        // save it because we'll need it to compute the CALLI target and release it
        pcsDispatch->EmitDUP();
        pcsDispatch->EmitSTLOC(m_slIL.GetTargetInterfacePointerLocalNum());

        // make sure it's Release()'ed after the call
        m_slIL.SetCleanupNeeded();
        ILCodeStream *pcsCleanup = m_slIL.GetCleanupCodeStream();

        ILCodeLabel *pSkipThisCleanup = pcsCleanup->NewCodeLabel();

        // and if it requires cleanup (i.e. it's not taken from the RCW cache)
        pcsCleanup->EmitLDLOC(dwIPRequiresCleanupLocalNum);
        pcsCleanup->EmitBRFALSE(pSkipThisCleanup);

        pcsCleanup->EmitLDLOC(m_slIL.GetTargetInterfacePointerLocalNum());
        pcsCleanup->EmitCALL(METHOD__INTERFACEMARSHALER__CLEAR_NATIVE, 1, 0);
        pcsCleanup->EmitLabel(pSkipThisCleanup);
    }
};

class COMToCLR_ILStubState : public ILStubState
{
public:

    COMToCLR_ILStubState(Module* pStubModule, const Signature &signature, SigTypeContext *pTypeContext, DWORD dwStubFlags,
                         int iLCIDParamIdx, MethodDesc* pTargetMD)
        : ILStubState(
                pStubModule,
                signature,
                pTypeContext,
                dwStubFlags | PINVOKESTUB_FL_STUB_HAS_THIS,
                iLCIDParamIdx,
                pTargetMD)
    {
        STANDARD_VM_CONTRACT;
        m_slIL.SetHasThis(false);
        m_slIL.SetCallingConvention(CorInfoCallConvExtension::Stdcall, SF_IsVarArgStub(dwStubFlags));
    }

    void BeginEmit(DWORD dwStubFlags)  // COM to CLR IL
    {
        STANDARD_VM_CONTRACT;

        ILStubState::BeginEmit(dwStubFlags);

        ILCodeStream* pDispatch = m_slIL.GetDispatchCodeStream();

        // Add argument for the native 'this' pointer (the COM IP)
        DWORD dwNativeThisArg = pDispatch->SetStubTargetArgType(ELEMENT_TYPE_I, false);
        _ASSERTE(dwNativeThisArg == 0);
        pDispatch->EmitLDARG(dwNativeThisArg);
        pDispatch->EmitCALL(METHOD__INTERFACEMARSHALER__GET_OBJECT_FOR_COM_CALLABLE_WRAPPER_IUNKNOWN, 1, 1);

        if (SF_IsFieldGetterStub(dwStubFlags)
            || SF_IsFieldSetterStub(dwStubFlags)
            || m_slIL.GetTargetMD()->IsInterface())
        {
            // Make sure we're not trying to call on the class interface of a class with ComVisible(false) members
            //  in its hierarchy.
            // If we have a fieldcall or a null interface MD, we could be dealing with the IClassX interface.
            ILCodeStream* pSetup = m_slIL.GetSetupCodeStream();
            pSetup->EmitLDARG(0);
            pSetup->EmitCALL(METHOD__INTERFACEMARSHALER__VALIDATE_COM_VISIBILITY_FOR_IUNKNOWN, 1, 0);
        }
    }
};

class COMToCLRFieldAccess_ILStubState : public COMToCLR_ILStubState
{
public:

    COMToCLRFieldAccess_ILStubState(Module* pStubModule, const Signature &signature, SigTypeContext *pTypeContext,
                                    DWORD dwStubFlags, FieldDesc* pFD)
        : COMToCLR_ILStubState(
                pStubModule,
                signature,
                pTypeContext,
                dwStubFlags,
                -1,
                NULL)
    {
        STANDARD_VM_CONTRACT;

        _ASSERTE(pFD != NULL);
        m_pFD = pFD;
    }

    void EmitInvokeTarget(MethodDesc* pTargetMD, MethodDesc* pStubMD)
    {
        STANDARD_VM_CONTRACT;

        ILCodeStream* pcsDispatch = m_slIL.GetDispatchCodeStream();

        if (SF_IsFieldGetterStub(m_dwStubFlags))
        {
            pcsDispatch->EmitLDFLD(pcsDispatch->GetToken(m_pFD));
        }
        else
        {
            CONSISTENCY_CHECK(SF_IsFieldSetterStub(m_dwStubFlags));
            pcsDispatch->EmitSTFLD(pcsDispatch->GetToken(m_pFD));
        }
    }

protected:
    FieldDesc *m_pFD;
};

class LateBoundCLRToCOM_ILStubState final : public ILStubState
{
public:
    LateBoundCLRToCOM_ILStubState(Module* pStubModule, const Signature &signature, SigTypeContext *pTypeContext, DWORD dwStubFlags, MethodDesc* pTargetMD)
        : ILStubState(
                pStubModule,
                signature,
                pTypeContext,
                dwStubFlags | PINVOKESTUB_FL_STUB_HAS_THIS | PINVOKESTUB_FL_TARGET_HAS_THIS,
                -1 /* no explicit LCID argument support for late binding */,
                CoreLibBinder::GetMethod(METHOD__CLASS__FORWARD_CALL_TO_INVOKE)), /* Late binding stubs will always eventually invoke this method. Pass it as the target for easier diagnostic support. */
        m_signature(pTargetMD)
    {
        STANDARD_VM_CONTRACT;
        m_wrapperTypes.ReSizeThrows(m_signature.NumFixedArgs());

        MethodDesc* pInterfaceMD = pTargetMD;
        if (!pInterfaceMD->IsInterface())
        {
            pInterfaceMD = pTargetMD->GetInterfaceMD();
        }

        m_pManagedMD = pInterfaceMD;
    }

    void BeginEmit(DWORD dwStubFlags)  // CLR to COM IL
    {
        STANDARD_VM_CONTRACT;

        ILStubState::BeginEmit(dwStubFlags);


        ILCodeStream *pcsSetup = m_slIL.GetSetupCodeStream();

        m_argumentArrayLocalNum = MakeArrayLocalOfElementType(pcsSetup, CLASS__OBJECT);
        m_argumentTypeLocalNum = MakeArrayLocalOfElementType(pcsSetup, CLASS__TYPE);
        m_argumentIsByRefArrayLocalNum = MakeArrayLocalOfElementType(pcsSetup, CLASS__BOOLEAN);
    }
    void MarshalLCID(int argIdx)
    {
        LIMITED_METHOD_CONTRACT;
    }

    void MarshalArgument(MarshalInfo* pInfo, int argOffset)
    {
        STANDARD_VM_CONTRACT;

        UINT paramIndex = pInfo->GetParamIndex();

        CorElementType elementType = m_signature.NextArg();

        _ASSERTE(pInfo->IsByRef() == (elementType == ELEMENT_TYPE_BYREF));

        TypeHandle argType;

        if (elementType == ELEMENT_TYPE_BYREF)
        {
            elementType = m_signature.GetByRefType(&argType);
            if (CorIsPrimitiveType(elementType))
            {
                argType = TypeHandle(CoreLibBinder::GetElementType(elementType));
            }
        }
        else
        {
            argType = m_signature.GetLastTypeHandleThrowing();
        }

        ILCodeStream *pcsMarshal = m_slIL.GetMarshalCodeStream();

        pcsMarshal->EmitLDLOC(m_argumentArrayLocalNum);
        pcsMarshal->EmitLDC_I4(paramIndex);
        LocalDesc argTypeDesc(argType);
        pcsMarshal->EmitLDARG(paramIndex);
        if (pInfo->IsByRef())
        {
            pcsMarshal->EmitLDIND_T(&argTypeDesc);
        }

        if (argType.IsValueType())
        {
            pcsMarshal->EmitBOX(pcsMarshal->GetToken(argType));
        }

        pcsMarshal->EmitSTELEM_REF();

        pcsMarshal->EmitLDLOC(m_argumentTypeLocalNum);
        pcsMarshal->EmitLDC_I4(paramIndex);

        pcsMarshal->EmitLDTOKEN(pcsMarshal->GetToken(argType));
        pcsMarshal->EmitCALL(METHOD__TYPE__GET_TYPE_FROM_HANDLE, 1, 1);
        pcsMarshal->EmitSTELEM_REF();

        if (pInfo->IsByRef())
        {
            // Mark this argument as by-ref in the argumentIsByRef array so the callee knows to copy back the value after the call.
            pcsMarshal->EmitLDLOC(m_argumentIsByRefArrayLocalNum);
            pcsMarshal->EmitLDC_I4(paramIndex);
            pcsMarshal->EmitLDC_I4(1);
            pcsMarshal->EmitSTELEM_I1();

            // We need to emit the code to copy back the results after the call.
            ILCodeStream* pcsUnmarshal = m_slIL.GetUnmarshalCodeStream();

            pcsUnmarshal->EmitLDARG(paramIndex);
            pcsUnmarshal->EmitLDLOC(m_argumentArrayLocalNum);
            pcsUnmarshal->EmitLDC_I4(paramIndex);
            pcsUnmarshal->EmitLDELEM_REF();
            pcsUnmarshal->EmitUNBOX_ANY(pcsUnmarshal->GetToken(argType));
            pcsUnmarshal->EmitSTIND_T(&argTypeDesc);
        }

        m_wrapperTypes[paramIndex] = pInfo->GetDispWrapperType();
        if (m_wrapperTypes[paramIndex] != 0)
        {
            m_wrapperTypesNeeded = TRUE;
        }
    }

    COR_ILMETHOD_DECODER* FinishEmit(MethodDesc* pStubMD, ILStubResolver* pResolver)
    {
        if (m_wrapperTypesNeeded)
        {
            ILCodeStream* pcsMarshal = m_slIL.GetMarshalCodeStream();

            LocalDesc wrapperArrayType(ELEMENT_TYPE_I4);
            wrapperArrayType.MakeArray();
            m_wrapperArrayLocalNum = pcsMarshal->NewLocal(wrapperArrayType);
            pcsMarshal->EmitLDC_I4((DWORD)m_signature.NumFixedArgs());
            pcsMarshal->EmitNEWARR(pcsMarshal->GetToken(CoreLibBinder::GetClass(CLASS__INT32)));
            pcsMarshal->EmitSTLOC(m_wrapperArrayLocalNum);

            for (UINT i = 0; i < m_signature.NumFixedArgs(); i++)
            {
                if (m_wrapperTypes[i] != 0)
                {
                    pcsMarshal->EmitLDLOC(m_wrapperArrayLocalNum);
                    pcsMarshal->EmitLDC_I4(i);
                    pcsMarshal->EmitLDC_I4(m_wrapperTypes[i]);
                    pcsMarshal->EmitSTELEM_I4();
                }
            }
        }

        return ILStubState::FinishEmit(pStubMD, pResolver);
    }

    void EmitInvokeTarget(MethodDesc* pTargetMD, MethodDesc* pStubMD)
    {
        STANDARD_VM_CONTRACT;

        // We don't invoke a target method here directly.
        // We invoke a helper that will go through late binding to invoke the target.
        ILCodeStream* pcsDispatch = m_slIL.GetDispatchCodeStream();

        pcsDispatch->EmitLDTOKEN(pcsDispatch->GetToken(m_pManagedMD->GetMethodTable()));
        pcsDispatch->EmitCALL(METHOD__TYPE__GET_TYPE_FROM_HANDLE, 1, 1);

        mdToken token;
        LPCUTF8 memberName;
        DWORD binderFlags = GetInfoFromMetadata(&token, &memberName);

        // Retrieve the name of the target member. If the member
        // has a DISPID then use that to optimize the invoke.
        DISPID dispId = DISPID_UNKNOWN;
        HRESULT hr = m_pManagedMD->GetMDImport()->GetDispIdOfMemberDef(token, (ULONG*)&dispId);
        if (hr == S_OK)
        {
            WCHAR strTmp[ARRAY_SIZE(DISPID_NAME_FORMAT_STRING) + MaxUnsigned32BitDecString];
            _snwprintf_s(strTmp, ARRAY_SIZE(strTmp), _TRUNCATE, DISPID_NAME_FORMAT_STRING, dispId);
            pcsDispatch->EmitLDSTR(SString(strTmp));
        }
        else
        {
            pcsDispatch->EmitLDSTR(SString(SString::Utf8, memberName));
        }

        pcsDispatch->EmitLDC_I4(binderFlags);
        pcsDispatch->EmitLoadThis();
        pcsDispatch->EmitLDLOC(m_argumentArrayLocalNum);
        pcsDispatch->EmitLDLOC(m_argumentIsByRefArrayLocalNum);
        if (m_wrapperTypesNeeded)
        {
            pcsDispatch->EmitLDLOC(m_wrapperArrayLocalNum);
        }
        else
        {
            pcsDispatch->EmitLDNULL();
        }
        pcsDispatch->EmitLDLOC(m_argumentTypeLocalNum);

        pcsDispatch->EmitLDTOKEN(pcsDispatch->GetToken(m_signature.GetRetTypeHandleThrowing()));
        pcsDispatch->EmitCALL(METHOD__TYPE__GET_TYPE_FROM_HANDLE, 1, 1);
        pcsDispatch->EmitCALL(METHOD__CLASS__FORWARD_CALL_TO_INVOKE, 9, 1);
    }

    void MarshalReturn(MarshalInfo* pInfo, int argOffset)
    {
        STANDARD_VM_CONTRACT;

        ILCodeStream* pcs = m_slIL.GetReturnUnmarshalCodeStream();

        if (m_pManagedMD->IsVoid())
        {
            pcs->EmitPOP();
        }
        else
        {
            LocalDesc rawRet(ELEMENT_TYPE_OBJECT);
            DWORD rawRetLocal = pcs->NewLocal(rawRet);
            pcs->EmitSTLOC(rawRetLocal);
            pcs->EmitLDLOC(rawRetLocal);

            ILCodeLabel* nullRetLabel = pcs->NewCodeLabel();
            ILCodeLabel* afterRetLabel = pcs->NewCodeLabel();
            pcs->EmitBRFALSE(nullRetLabel);

            // If the return value is non-null, then we can just unbox it.
            pcs->EmitLDLOC(rawRetLocal);
            pcs->EmitUNBOX_ANY(pcs->GetToken(m_signature.GetRetTypeHandleThrowing()));
            pcs->EmitBR(afterRetLabel);

            // If the return value is null, we need to return the default value for the return type.
            pcs->EmitLabel(nullRetLabel);
            LocalDesc retTypeDesc(m_signature.GetRetTypeHandleThrowing());
            DWORD defaultValueLocal = pcs->NewLocal(retTypeDesc);
            pcs->EmitLDLOCA(defaultValueLocal);
            pcs->EmitINITOBJ(pcs->GetToken(m_signature.GetRetTypeHandleThrowing()));
            pcs->EmitLDLOC(defaultValueLocal);

            pcs->EmitLabel(afterRetLabel);
        }
    }

private:
    DWORD MakeArrayLocalOfElementType(ILCodeStream* pcs, BinderClassID elementType)
    {
        MethodTable* pMT = CoreLibBinder::GetClass(elementType);
        LocalDesc arrayDesc(pMT);
        arrayDesc.MakeArray();
        DWORD localNum = pcs->NewLocal(arrayDesc);
        pcs->EmitLDC_I4(m_signature.NumFixedArgs());
        pcs->EmitNEWARR(pcs->GetToken(pMT));
        pcs->EmitSTLOC(localNum);
        return localNum;
    }

    DWORD GetInfoFromMetadata(mdToken* pToken, LPCUTF8* pstrMemberName)
    {
        DWORD binderFlags = BINDER_AllLookup;
        mdProperty propToken;
        LPCUTF8 strMemberName;
        ULONG uSemantic;

        // If the method has a void return type, then set the IgnoreReturn binding flag.
        if (m_pManagedMD->IsVoid())
            binderFlags |= BINDER_IgnoreReturn;

        // See if there is property information for this member.
        HRESULT hr = m_pManagedMD->GetMDImport()->GetPropertyInfoForMethodDef(m_pManagedMD->GetMemberDef(), &propToken, &strMemberName, &uSemantic);
        if (hr != S_OK)
        {
            // Non-property method
            *pstrMemberName = m_pManagedMD->GetName();
            *pToken = m_pManagedMD->GetMemberDef();
            return binderFlags | BINDER_InvokeMethod;
        }

        // Property accessor
        *pstrMemberName = strMemberName;
        *pToken = propToken;

        // Determine which type of accessor we are dealing with.
        switch (uSemantic)
        {
        case msGetter:
        {
            // INVOKE_PROPERTYGET
            binderFlags |= BINDER_GetProperty;
            break;
        }

        case msSetter:
        {
            // INVOKE_PROPERTYPUT or INVOKE_PROPERTYPUTREF
            ULONG cAssoc;
            ASSOCIATE_RECORD* pAssoc;

            IMDInternalImport *pMDImport = m_pManagedMD->GetMDImport();

            // Retrieve all the associates.
            HENUMInternalHolder henum{ pMDImport };
            henum.EnumAssociateInit(propToken);

            cAssoc = henum.EnumGetCount();
            _ASSERTE(cAssoc > 0);

            ULONG allocSize = cAssoc * sizeof(*pAssoc);
            if (allocSize < cAssoc)
                COMPlusThrowHR(COR_E_OVERFLOW);

            pAssoc = (ASSOCIATE_RECORD*)_alloca((size_t)allocSize);
            IfFailThrow(pMDImport->GetAllAssociates(&henum, pAssoc, cAssoc));

            // Check to see if there is both a set and an other. If this is the case
            // then the setter is a INVOKE_PROPERTYPUTREF otherwise we will make it a
            // INVOKE_PROPERTYPUT | INVOKE_PROPERTYPUTREF.
            bool propHasOther = false;
            for (ULONG i = 0; i < cAssoc; i++)
            {
                if (pAssoc[i].m_dwSemantics == msOther)
                {
                    propHasOther = true;
                    break;
                }
            }

            if (propHasOther)
            {
                // There is both a INVOKE_PROPERTYPUT and a INVOKE_PROPERTYPUTREF for this
                // property. Therefore be specific and make this invoke a INVOKE_PROPERTYPUTREF.
                binderFlags |= BINDER_PutRefDispProperty;
            }
            else
            {
                // Only a setter so make the invoke a set which maps to
                // INVOKE_PROPERTYPUT | INVOKE_PROPERTYPUTREF.
                binderFlags |= BINDER_SetProperty;
            }
            break;
        }

        case msOther:
        {
            // INVOKE_PROPERTYPUT
            binderFlags |= BINDER_PutDispProperty;
            break;
        }

        default:
        {
            _ASSERTE(!"Invalid method semantic!");
        }
        }

        return binderFlags;
    }

    MethodDesc* m_pManagedMD;
    MetaSig m_signature;

    DWORD m_argumentArrayLocalNum = (DWORD)(-1);
    DWORD m_argumentIsByRefArrayLocalNum = (DWORD)(-1);
    DWORD m_argumentTypeLocalNum = (DWORD)(-1);
    DWORD m_wrapperArrayLocalNum = (DWORD)(-1);
    CQuickArray<DWORD> m_wrapperTypes;
    BOOL m_wrapperTypesNeeded = FALSE;
};

#endif // FEATURE_COMINTEROP

ILStubLinkerFlags GetILStubLinkerFlagsForPInvokeStubFlags(PInvokeStubFlags flags)
{
    DWORD result = ILSTUB_LINKER_FLAG_NONE;
    if (!SF_IsCOMStub(flags))
    {
        result |= ILSTUB_LINKER_FLAG_NDIRECT;
    }
    if (SF_IsReverseStub(flags))
    {
        result |= ILSTUB_LINKER_FLAG_REVERSE;
    }
    if (flags & PINVOKESTUB_FL_SUPPRESSGCTRANSITION)
    {
        result |= ILSTUB_LINKER_FLAG_SUPPRESSGCTRANSITION;
    }
    if (flags & PINVOKESTUB_FL_STUB_HAS_THIS)
    {
        result |= ILSTUB_LINKER_FLAG_STUB_HAS_THIS;
    }
    if (flags & PINVOKESTUB_FL_TARGET_HAS_THIS)
    {
        result |= ILSTUB_LINKER_FLAG_TARGET_HAS_THIS;
    }
    return (ILStubLinkerFlags)result;
}

PInvokeStubLinker::PInvokeStubLinker(
            DWORD dwStubFlags,
            Module* pModule,
            const Signature &signature,
            SigTypeContext *pTypeContext,
            MethodDesc* pTargetMD,
            int  iLCIDParamIdx)
     : ILStubLinker(pModule, signature, pTypeContext, pTargetMD, GetILStubLinkerFlagsForPInvokeStubFlags((PInvokeStubFlags)dwStubFlags)),
    m_pSkipExceptionCleanupLabel(NULL),
    m_fHasCleanupCode(FALSE),
    m_fHasExceptionCleanupCode(FALSE),
    m_fCleanupWorkListIsSetup(FALSE),
    m_targetHasThis((dwStubFlags & PINVOKESTUB_FL_TARGET_HAS_THIS) != 0),
    m_dwCleanupWorkListLocalNum(-1),
#ifdef FEATURE_VARARGS
    m_uVarArgsStartArgIdx(UINT_MAX),
    m_uVarArgsCount(0),
#endif // FEATURE_VARARGS
    m_dwRetValLocalNum(-1),
    m_ErrorResID(-1),
    m_ErrorParamIdx(-1),
    m_ExceptionKind(kLastException),
    m_ExceptionResID(-1),
    m_iLCIDParamIdx(iLCIDParamIdx),
    m_uCalliTargetArgIdx(0),
    m_dwStubFlags(dwStubFlags)
{
    STANDARD_VM_CONTRACT;


    m_pcsSetup              = NewCodeStream(ILStubLinker::kSetup);              // do any one-time setup work
    m_pcsMarshal            = NewCodeStream(ILStubLinker::kMarshal);            // marshals arguments
    m_pcsDispatch           = NewCodeStream(ILStubLinker::kDispatch);           // sets up arguments and makes call
    m_pcsRetUnmarshal       = NewCodeStream(ILStubLinker::kReturnUnmarshal);    // unmarshals return value
    m_pcsUnmarshal          = NewCodeStream(ILStubLinker::kUnmarshal);          // unmarshals arguments
    m_pcsExceptionCleanup   = NewCodeStream(ILStubLinker::kExceptionCleanup);   // MAY NOT THROW: goes in a finally and does exception-only cleanup
    m_pcsCleanup            = NewCodeStream(ILStubLinker::kCleanup);            // MAY NOT THROW: goes in a finally and does unconditional cleanup

    if (StubNeedsSecretArgument(dwStubFlags) && SF_IsForwardStub(dwStubFlags))
    {
        MetaSig stubSig(signature, pModule, pTypeContext);
        SetSecretStubArgumentIndex(stubSig.NumFixedArgs());
    }

    //
    // Add locals
    m_dwArgMarshalIndexLocalNum = NewLocal(ELEMENT_TYPE_I4);
    m_pcsMarshal->EmitLDC_I4(0);
    m_pcsMarshal->EmitSTLOC(m_dwArgMarshalIndexLocalNum);

#ifdef FEATURE_COMINTEROP
    //
    // Forward COM interop needs a local to hold target interface pointer
    //
    if (SF_IsForwardCOMStub(m_dwStubFlags))
    {
        m_dwTargetEntryPointLocalNum = NewLocal(ELEMENT_TYPE_I);
        m_dwTargetInterfacePointerLocalNum = NewLocal(ELEMENT_TYPE_I);
        m_pcsSetup->EmitLDC_I(0);
        m_pcsSetup->EmitSTLOC(m_dwTargetInterfacePointerLocalNum);
    }
#endif // FEATURE_COMINTEROP
}

void PInvokeStubLinker::SetCallingConvention(CorInfoCallConvExtension unmngCallConv, BOOL fIsVarArg)
{
    LIMITED_METHOD_CONTRACT;

#if !defined(TARGET_X86)
    if (fIsVarArg)
    {
        // The JIT has to use a different calling convention for unmanaged vararg targets on 64-bit and ARM:
        // any float values must be duplicated in the corresponding general-purpose registers.
        SetStubTargetCallingConv(IMAGE_CEE_CS_CALLCONV_NATIVEVARARG);
    }
    else
#endif // !TARGET_X86
    {
        SetStubTargetCallingConv(unmngCallConv);
    }
}

void PInvokeStubLinker::SetCalliTargetArgIndex(UINT uArgIdx)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(SF_IsCALLIStub(m_dwStubFlags));
    m_uCalliTargetArgIdx = uArgIdx;
}

#ifdef FEATURE_VARARGS
void PInvokeStubLinker::InitVarArgManagedLocals(UINT startArgIdx, UINT count)
{
    STANDARD_VM_CONTRACT;
    m_uVarArgsStartArgIdx = startArgIdx;
    m_uVarArgsCount = count;
    m_pVarArgManagedLocals = new DWORD[count];
}

void PInvokeStubLinker::SetVarArgManagedLocal(UINT argIdx, DWORD dwLocalNum)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(argIdx >= m_uVarArgsStartArgIdx && (argIdx - m_uVarArgsStartArgIdx) < m_uVarArgsCount);
    m_pVarArgManagedLocals[argIdx - m_uVarArgsStartArgIdx] = dwLocalNum;
}

bool PInvokeStubLinker::TryGetVarArgManagedLocal(UINT argIdx, DWORD* pdwLocalNum) const
{
    LIMITED_METHOD_CONTRACT;
    if (m_uVarArgsCount > 0 && argIdx >= m_uVarArgsStartArgIdx && (argIdx - m_uVarArgsStartArgIdx) < m_uVarArgsCount)
    {
        *pdwLocalNum = m_pVarArgManagedLocals[argIdx - m_uVarArgsStartArgIdx];
        return true;
    }
    return false;
}
#endif // FEATURE_VARARGS

void PInvokeStubLinker::EmitLoadManagedArg(ILCodeStream* pcsEmit, UINT argIdx) const
{
    WRAPPER_NO_CONTRACT;
#ifdef FEATURE_VARARGS
    DWORD dwLocal;
    if (TryGetVarArgManagedLocal(argIdx, &dwLocal))
    {
        pcsEmit->EmitLDLOC(dwLocal);
        return;
    }
#endif // FEATURE_VARARGS
    pcsEmit->EmitLDARG(argIdx);
}

void PInvokeStubLinker::EmitLoadManagedArgAddr(ILCodeStream* pcsEmit, UINT argIdx) const
{
    WRAPPER_NO_CONTRACT;
#ifdef FEATURE_VARARGS
    DWORD dwLocal;
    if (TryGetVarArgManagedLocal(argIdx, &dwLocal))
    {
        pcsEmit->EmitLDLOCA(dwLocal);
        return;
    }
#endif // FEATURE_VARARGS
    pcsEmit->EmitLDARGA(argIdx);
}

void PInvokeStubLinker::EmitSetArgMarshalIndex(ILCodeStream* pcsEmit, UINT uArgIdx)
{
    WRAPPER_NO_CONTRACT;

    //
    // This sets our state local variable that tracks the progress of the stub execution.
    // In the finally block we test this variable to see what cleanup we need to do. The
    // variable starts with the value of 0 and is assigned the following values as the
    // stub executes:
    //
    // CLEANUP_INDEX_ARG0_MARSHAL + 1               - 1st argument marshaled
    // CLEANUP_INDEX_ARG0_MARSHAL + 2               - 2nd argument marshaled
    // ...
    // CLEANUP_INDEX_ARG0_MARSHAL + n               - nth argument marshaled
    // CLEANUP_INDEX_RETVAL_UNMARSHAL + 1           - return value unmarshaled
    // CLEANUP_INDEX_ARG0_UNMARSHAL + 1             - 1st argument unmarshaled
    // CLEANUP_INDEX_ARG0_UNMARSHAL + 2             - 2nd argument unmarshaled
    // ...
    // CLEANUP_INDEX_ARG0_UNMARSHAL + n             - nth argument unmarshaled
    // CLEANUP_INDEX_ALL_DONE + 1                   - ran to completion, no exception thrown
    //
    // Note: There may be gaps, i.e. if say 2nd argument does not need cleanup, the
    // state variable will never be assigned the corresponding value. However, the
    // value must always monotonically increase so we can use <=, >, etc.
    //

    pcsEmit->EmitLDC_I4(uArgIdx + 1);
    pcsEmit->EmitSTLOC(m_dwArgMarshalIndexLocalNum);
}

void PInvokeStubLinker::EmitCheckForArgCleanup(ILCodeStream* pcsEmit, UINT uArgIdx, ArgCleanupBranchKind branchKind, ILCodeLabel* pSkipCleanupLabel)
{
    STANDARD_VM_CONTRACT;

    SetCleanupNeeded();

    // See EmitSetArgMarshalIndex.
    pcsEmit->EmitLDLOC(m_dwArgMarshalIndexLocalNum);
    pcsEmit->EmitLDC_I4(uArgIdx);

    switch (branchKind)
    {
        case BranchIfMarshaled:
        {
            // we branch to the label if the argument has been marshaled
            pcsEmit->EmitBGT(pSkipCleanupLabel);
            break;
        }

        case BranchIfNotMarshaled:
        {
            // we branch to the label if the argument has not been marshaled
            pcsEmit->EmitBLE(pSkipCleanupLabel);
            break;
        }

        default:
            UNREACHABLE();
    }
}

int PInvokeStubLinker::GetLCIDParamIdx()
{
    LIMITED_METHOD_CONTRACT;
    return m_iLCIDParamIdx;
}

ILCodeStream* PInvokeStubLinker::GetSetupCodeStream()
{
    LIMITED_METHOD_CONTRACT;
    return m_pcsSetup;
}

ILCodeStream* PInvokeStubLinker::GetMarshalCodeStream()
{
    LIMITED_METHOD_CONTRACT;
    return m_pcsMarshal;
}

ILCodeStream* PInvokeStubLinker::GetUnmarshalCodeStream()
{
    LIMITED_METHOD_CONTRACT;
    return m_pcsUnmarshal;
}

ILCodeStream* PInvokeStubLinker::GetReturnUnmarshalCodeStream()
{
    LIMITED_METHOD_CONTRACT;
    return m_pcsRetUnmarshal;
}

ILCodeStream* PInvokeStubLinker::GetDispatchCodeStream()
{
    LIMITED_METHOD_CONTRACT;
    return m_pcsDispatch;
}

ILCodeStream* PInvokeStubLinker::GetCleanupCodeStream()
{
    LIMITED_METHOD_CONTRACT;
    return m_pcsCleanup;
}

ILCodeStream* PInvokeStubLinker::GetExceptionCleanupCodeStream()
{
    LIMITED_METHOD_CONTRACT;
    return m_pcsExceptionCleanup;
}

void PInvokeStubLinker::SetInteropParamExceptionInfo(UINT resID, UINT paramIdx)
{
    LIMITED_METHOD_CONTRACT;

    // only keep the first one
    if (HasInteropParamExceptionInfo())
    {
        return;
    }

    m_ErrorResID = resID;
    m_ErrorParamIdx = paramIdx;
}

bool PInvokeStubLinker::HasInteropParamExceptionInfo()
{
    LIMITED_METHOD_CONTRACT;

    return !(((DWORD)-1 == m_ErrorResID) && ((DWORD)-1 == m_ErrorParamIdx));
}

void PInvokeStubLinker::GenerateInteropParamException(ILCodeStream* pcsEmit)
{
    STANDARD_VM_CONTRACT;

    pcsEmit->EmitLDC_I4(m_ErrorResID);
    pcsEmit->EmitLDC_I4(m_ErrorParamIdx);
    pcsEmit->EmitCALL(METHOD__STUBHELPERS__THROW_INTEROP_PARAM_EXCEPTION, 2, 0);

    pcsEmit->EmitLDNULL();
    pcsEmit->EmitTHROW();
}

void PInvokeStubLinker::SetInteropExceptionInfo(RuntimeExceptionKind kind, UINT resID)
{
    LIMITED_METHOD_CONTRACT;

    // only keep the first one
    if (HasInteropExceptionInfo())
    {
        return;
    }

    m_ExceptionKind = kind;
    m_ExceptionResID = resID;
}

bool PInvokeStubLinker::HasInteropExceptionInfo()
{
    LIMITED_METHOD_CONTRACT;

    return m_ExceptionResID != (UINT)-1;
}

void PInvokeStubLinker::GenerateInteropException(ILCodeStream* pcsEmit)
{
    STANDARD_VM_CONTRACT;

    pcsEmit->EmitLDC_I4(static_cast<int>(m_ExceptionKind));
    pcsEmit->EmitLDC_I4(m_ExceptionResID);
    pcsEmit->EmitCALL(METHOD__STUBHELPERS__THROW_INTEROP_EXCEPTION, 2, 0);

    pcsEmit->EmitLDNULL();
    pcsEmit->EmitTHROW();
}

#ifdef FEATURE_COMINTEROP
DWORD PInvokeStubLinker::GetTargetInterfacePointerLocalNum()
{
    LIMITED_METHOD_CONTRACT;
    CONSISTENCY_CHECK(m_dwTargetInterfacePointerLocalNum != (DWORD)-1);
    return m_dwTargetInterfacePointerLocalNum;
}
DWORD PInvokeStubLinker::GetTargetEntryPointLocalNum()
{
    LIMITED_METHOD_CONTRACT;
    CONSISTENCY_CHECK(m_dwTargetEntryPointLocalNum != (DWORD)-1);
    return m_dwTargetEntryPointLocalNum;
}

void PInvokeStubLinker::EmitLoadRCWThis(ILCodeStream *pcsEmit, DWORD dwStubFlags)
{
    STANDARD_VM_CONTRACT;

    pcsEmit->EmitLoadThis();
}
#endif // FEATURE_COMINTEROP

DWORD PInvokeStubLinker::GetCleanupWorkListLocalNum()
{
    LIMITED_METHOD_CONTRACT;
    CONSISTENCY_CHECK(m_dwCleanupWorkListLocalNum != (DWORD)-1);
    return m_dwCleanupWorkListLocalNum;
}

DWORD PInvokeStubLinker::GetReturnValueLocalNum()
{
    LIMITED_METHOD_CONTRACT;
    return m_dwRetValLocalNum;
}

BOOL PInvokeStubLinker::IsCleanupNeeded()
{
    LIMITED_METHOD_CONTRACT;

    return m_fHasCleanupCode || IsCleanupWorkListSetup();
}

BOOL PInvokeStubLinker::IsExceptionCleanupNeeded()
{
    LIMITED_METHOD_CONTRACT;

    return m_fHasExceptionCleanupCode;
}

void PInvokeStubLinker::SetCleanupNeeded()
{
    WRAPPER_NO_CONTRACT;

    if (!m_fHasCleanupCode)
    {
        m_fHasCleanupCode = TRUE;
        m_pcsExceptionCleanup->BeginFinallyBlock();
    }
}

void PInvokeStubLinker::InitExceptionCleanupCode()
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(NULL == m_pSkipExceptionCleanupLabel);
    }
    CONTRACTL_END;

    SetCleanupNeeded();

    // we want to skip the entire exception cleanup if no exception has been thrown
    m_pSkipExceptionCleanupLabel = NewCodeLabel();
    EmitCheckForArgCleanup(m_pcsExceptionCleanup, CLEANUP_INDEX_ALL_DONE, BranchIfMarshaled, m_pSkipExceptionCleanupLabel);
}

void PInvokeStubLinker::SetExceptionCleanupNeeded()
{
    WRAPPER_NO_CONTRACT;

    if (!m_fHasExceptionCleanupCode)
    {
        m_fHasExceptionCleanupCode = TRUE;
        InitExceptionCleanupCode();
    }
}

void PInvokeStubLinker::NeedsCleanupList()
{
    STANDARD_VM_CONTRACT;

    if (!IsCleanupWorkListSetup())
    {
        m_fCleanupWorkListIsSetup = TRUE;
        SetCleanupNeeded();

        // we setup a new local that will hold the cleanup work list
        LocalDesc desc(CoreLibBinder::GetClass(CLASS__CLEANUP_WORK_LIST_ELEMENT));
        m_dwCleanupWorkListLocalNum = NewLocal(desc);
    }
}


BOOL PInvokeStubLinker::IsCleanupWorkListSetup ()
{
    LIMITED_METHOD_CONTRACT;

    return m_fCleanupWorkListIsSetup;
}


void PInvokeStubLinker::LoadCleanupWorkList(ILCodeStream* pcsEmit)
{
    STANDARD_VM_CONTRACT;

    if (SF_IsStructMarshalStub(m_dwStubFlags))
    {
        pcsEmit->EmitLDARG(StructMarshalStubs::CLEANUP_WORK_LIST_ARGIDX);
    }
    else
    {
        NeedsCleanupList();
        pcsEmit->EmitLDLOCA(GetCleanupWorkListLocalNum());
    }
}


void PInvokeStubLinker::Begin(DWORD dwStubFlags)
{
    STANDARD_VM_CONTRACT;

    if (!SF_IsForwardStub(dwStubFlags))
    {
        if (SF_IsDelegateStub(dwStubFlags))
        {
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
            _ASSERTE(!"Delegate reverse pinvoke stubs not supported with FEATURE_PORTABLE_ENTRYPOINTS");

#else // !FEATURE_PORTABLE_ENTRYPOINTS
            //
            // recover delegate object from UMEntryThunk

            m_pcsDispatch->EmitLoadSecretStubArgument(); // load UMEntryThunk*

            m_pcsDispatch->EmitLDC_I4(offsetof(UMEntryThunkData, m_pObjectHandle));
            m_pcsDispatch->EmitADD();
            m_pcsDispatch->EmitLDIND_I();      // get OBJECTHANDLE
            m_pcsDispatch->EmitLDIND_REF();    // get Delegate object
            m_pcsDispatch->EmitLDFLD(GetToken(CoreLibBinder::GetField(FIELD__DELEGATE__TARGET)));
#endif // FEATURE_PORTABLE_ENTRYPOINTS
        }
    }

    bool hasTryCatchForHRESULT = SF_IsReverseCOMStub(dwStubFlags)
                                    && !SF_IsFieldGetterStub(dwStubFlags)
                                    && !SF_IsFieldSetterStub(dwStubFlags);

    // If we have an outer try-catch for HRESULT conversion, begin the
    // outer try first. The catch handler will be emitted later in
    // EmitExceptionHandler.
    if (hasTryCatchForHRESULT)
    {
        m_pcsSetup->BeginTryBlock();
    }

    m_pcsMarshal->BeginTryBlock();
}

void PInvokeStubLinker::End(DWORD dwStubFlags)
{
    STANDARD_VM_CONTRACT;

    ILCodeStream* pcs = m_pcsUnmarshal;

    bool hasTryCatchForHRESULT = SF_IsReverseCOMStub(dwStubFlags)
                                    && !SF_IsFieldGetterStub(dwStubFlags)
                                    && !SF_IsFieldSetterStub(dwStubFlags);

    //
    // Create a local for the return value and store the return value in it.
    //
    if ((IsCleanupNeeded() || hasTryCatchForHRESULT))
    {
        // Save the return value if necessary, since the IL stack will be emptied when we leave a try block.
        LocalDesc locDescRetVal;
        if (SF_IsForwardStub(dwStubFlags))
        {
            GetStubReturnType(&locDescRetVal);
        }
        else
        {
            GetStubTargetReturnType(&locDescRetVal);
        }

        if (!( (locDescRetVal.cbType == 1) && (locDescRetVal.ElementType[0] == ELEMENT_TYPE_VOID) ))
        {
            m_dwRetValLocalNum = m_pcsRetUnmarshal->NewLocal(locDescRetVal);
            if (SF_IsReverseStub(dwStubFlags) && StubHasVoidReturnType())
            {
                // if the target returns void and we are doing HRESULT swapping, S_OK is loaded
                // in the unmarshal stream
                m_pcsUnmarshal->EmitSTLOC(m_dwRetValLocalNum);
            }
            else
            {
                // otherwise the return value is loaded in the return unmarshal stream
                m_pcsRetUnmarshal->EmitSTLOC(m_dwRetValLocalNum);
            }
        }
        else if (hasTryCatchForHRESULT && (locDescRetVal.ElementType[0] != ELEMENT_TYPE_VOID))
        {
            m_dwRetValLocalNum = m_pcsRetUnmarshal->NewLocal(locDescRetVal);
        }
    }

    //
    // Emit end-of-try and end-of-finally code for the try/finally
    //
    if (IsCleanupNeeded())
    {
        // Create a leave target label positioned outside the try block.
        ILCodeLabel* pLeaveTarget = NewCodeLabel();

        if (IsExceptionCleanupNeeded())
        {
            // if we made it here, no exception has been thrown
            EmitSetArgMarshalIndex(m_pcsUnmarshal, CLEANUP_INDEX_ALL_DONE);
        }

        // Emit a leave at the end of the try block.
        m_pcsUnmarshal->EmitLEAVE(pLeaveTarget);

        // End the try block.
        m_pcsUnmarshal->EndTryBlock();

        // Emit a call to destroy the clean-up list if needed.
        if (IsCleanupWorkListSetup())
        {
            LoadCleanupWorkList(m_pcsCleanup);
            m_pcsCleanup->EmitCALL(METHOD__STUBHELPERS__DESTROY_CLEANUP_LIST, 1, 0);
        }

        // Emit the endfinally and close the finally block.
        m_pcsCleanup->EmitENDFINALLY();
        m_pcsCleanup->EndFinallyBlock();

        // Position the leave target after the try-finally construct.
        // If we have an outer try/catch, we leave to after the finally handler
        // (where the exception handler code will follow).
        // Otherwise, we leave to right after the try block where we'll emit our RET.
        if (hasTryCatchForHRESULT)
        {
            m_pcsCleanup->EmitLabel(pLeaveTarget);
        }
        else
        {
            m_pcsUnmarshal->EmitLabel(pLeaveTarget);
        }
    }
    else
    {
        // No cleanup needed - cancel the inner try block started in Begin().
        _ASSERTE(m_pBuildingEHClauseStack != NULL);
        ILStubEHClauseBuilder* pCancel = m_pBuildingEHClauseStack;
        m_pBuildingEHClauseStack = pCancel->next;
        delete pCancel;
    }

    if (IsExceptionCleanupNeeded())
    {
        m_pcsExceptionCleanup->EmitLabel(m_pSkipExceptionCleanupLabel);
    }

    // Reload the return value
    if ((m_dwRetValLocalNum != (DWORD)-1) && !hasTryCatchForHRESULT)
    {
        pcs->EmitLDLOC(m_dwRetValLocalNum);
    }
}

void PInvokeStubLinker::DoPInvoke(ILCodeStream *pcsEmit, DWORD dwStubFlags, MethodDesc* pMD)
{
    STANDARD_VM_CONTRACT;

    if (SF_IsForwardStub(dwStubFlags)) // managed-to-native
    {
        if (SF_IsDelegateStub(dwStubFlags)) // delegate invocation
        {
            int tokDelegate_methodPtrAux = pcsEmit->GetToken(CoreLibBinder::GetField(FIELD__DELEGATE__METHOD_PTR_AUX));

            pcsEmit->EmitLoadThis();
            pcsEmit->EmitLDFLD(tokDelegate_methodPtrAux);
        }
#ifdef FEATURE_COMINTEROP
        else if (SF_IsCOMStub(dwStubFlags))
        {
            // this is a CLR -> COM call
            // the target has been computed by StubHelpers_GetCOMIPFromRCW
            pcsEmit->EmitLDLOC(m_dwTargetEntryPointLocalNum);
        }
#endif // FEATURE_COMINTEROP
        else if (SF_IsCALLIStub(dwStubFlags)) // unmanaged CALLI
        {
            // For managed-to-unmanaged CALLI that requires marshaling, the JIT passes the native
            // target as the last argument of the stub (see code:CEEInfo::convertPInvokeCalliToCall).
            pcsEmit->EmitLDARG(m_uCalliTargetArgIdx);
        }
        else  // forward P/Invoke
        {
            _ASSERTE(pMD->IsPInvoke());
            PInvokeMethodDesc* pTargetMD = (PInvokeMethodDesc*)pMD;

            // Resolve the P/Invoke target now if our P/Invoke is one that must be resolved eagerly
            // (ie SuppressGCTransition)
            void* pInvokeTarget = nullptr;
            if (PInvokeMethodDesc::TryGetResolvedPInvokeTarget(pTargetMD, &pInvokeTarget))
            {
                pcsEmit->EmitLDC_I((DWORD_PTR)pInvokeTarget);
            }
            else
            {
                pcsEmit->EmitLDC_I((DWORD_PTR)&pTargetMD->m_pPInvokeTarget);
                pcsEmit->EmitLDIND_I();
            }
        }
    }
    else // native-to-managed
    {
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
        _ASSERTE(!"Delegate reverse pinvoke stubs not supported with FEATURE_PORTABLE_ENTRYPOINTS");

#else // !FEATURE_PORTABLE_ENTRYPOINTS
        if (SF_IsDelegateStub(dwStubFlags)) // reverse P/Invoke via delegate
        {
            int tokDelegate_methodPtr = pcsEmit->GetToken(CoreLibBinder::GetField(FIELD__DELEGATE__METHOD_PTR));

            pcsEmit->EmitLoadSecretStubArgument();
            pcsEmit->EmitLDC_I4(offsetof(UMEntryThunkData, m_pObjectHandle));
            pcsEmit->EmitADD();
            pcsEmit->EmitLDIND_I();                    // Get OBJECTHANDLE
            pcsEmit->EmitLDIND_REF();                  // Get Delegate object
            pcsEmit->EmitLDFLD(tokDelegate_methodPtr); // get _methodPtr
        }
        else
        {
            // One of the following:
            // - COM -> CLR call
            // - direct reverse P/Invoke (CoreCLR hosting)
            pcsEmit->EmitLoadSecretStubArgument();
            CONSISTENCY_CHECK(0 == offsetof(UMEntryThunkData, m_pManagedTarget)); // if this changes, just add back the EmitLDC/EmitADD below
            // pcsEmit->EmitLDC_I4(offsetof(UMEntryThunkData, m_pManagedTarget));
            // pcsEmit->EmitADD();
            pcsEmit->EmitLDIND_I();  // Get UMEntryThunk::m_pManagedTarget
        }
#endif // FEATURE_PORTABLE_ENTRYPOINTS
    }

    // For managed-to-native calls, the rest of the work is done by the JIT. It will
    // erect InlinedCallFrame, flip GC mode, and use the specified calling convention
    // to call the target. For native-to-managed calls, this is an ordinary managed
    // CALLI and nothing special happens.
    pcsEmit->EmitCALLI(TOKEN_ILSTUB_TARGET_SIG, 0, m_iTargetStackDelta);
}

void PInvokeStubLinker::EmitLogNativeArgument(ILCodeStream* pslILEmit, DWORD dwPinnedLocal)
{
    STANDARD_VM_CONTRACT;

    if (SF_IsCALLIStub(m_dwStubFlags))
    {
        // The native target is passed as the last argument of the stub.
        pslILEmit->EmitLDARG(m_uCalliTargetArgIdx);
    }
    else
    {
        // no secret argument
        pslILEmit->EmitLDC_I(0);
    }

    pslILEmit->EmitLDLOC(dwPinnedLocal);

    pslILEmit->EmitCALL(METHOD__STUBHELPERS__LOG_PINNED_ARGUMENT, 2, 0);
}

#ifdef PROFILING_SUPPORTED
DWORD PInvokeStubLinker::EmitProfilerBeginTransitionCallback(ILCodeStream* pcsEmit, MethodDesc* pStubMD, DWORD dwStubFlags)
{
    STANDARD_VM_CONTRACT;

    if (SF_IsDelegateStub(dwStubFlags))
    {
        // In the unmanaged delegate case, we use the "this" object to retrieve the MD
        _ASSERTE(SF_IsForwardStub(dwStubFlags));
        pcsEmit->EmitLoadThis();
        pcsEmit->EmitCALL(METHOD__DELEGATE__GET_INVOKE_METHOD, 1, 1);
    }
#ifdef FEATURE_COMINTEROP
    else if (SF_IsCOMStub(dwStubFlags))
    {
        // Forward CLR->COM stubs are generated as transient IL on the CLR->COM method itself,
        // so the MethodDesc to report is known at IL generation time.
        _ASSERTE(SF_IsForwardStub(dwStubFlags));
        _ASSERTE(pStubMD != NULL && pStubMD->IsCLRToCOMCall());
        pcsEmit->EmitLDC_I((DWORD_PTR)pStubMD);
    }
#endif // FEATURE_COMINTEROP
    else if (SF_IsForwardPInvokeStub(dwStubFlags) && !SF_IsCALLIStub(dwStubFlags))
    {
        MethodDesc* pMD = GetTargetMD();
        _ASSERTE(pMD != NULL && pMD->IsPInvoke());
        pcsEmit->EmitLDC_I((DWORD_PTR)pMD);
    }
    else
    {
        // Some other stub without the MD as the secret parameter, so pass null.
        pcsEmit->EmitLDC_I(0);
    }

    pcsEmit->EmitCALL(METHOD__STUBHELPERS__PROFILER_BEGIN_TRANSITION_CALLBACK, 1, 1);

    // Store the MD for StubHelpers::ProfilerLeaveCallback().
    DWORD dwMethodDescLocalNum = pcsEmit->NewLocal(ELEMENT_TYPE_I);
    pcsEmit->EmitSTLOC(dwMethodDescLocalNum);
    return dwMethodDescLocalNum;
}

void PInvokeStubLinker::EmitProfilerEndTransitionCallback(ILCodeStream* pcsEmit, DWORD dwStubFlags, DWORD dwMethodDescLocalNum)
{
    STANDARD_VM_CONTRACT;

    pcsEmit->EmitLDLOC(dwMethodDescLocalNum);
    _ASSERTE(SF_IsForwardStub(dwStubFlags));
    pcsEmit->EmitCALL(METHOD__STUBHELPERS__PROFILER_END_TRANSITION_CALLBACK, 1, 0);
}
#endif // PROFILING_SUPPPORTED

#ifdef VERIFY_HEAP
void PInvokeStubLinker::EmitValidateLocal(ILCodeStream* pcsEmit, MethodDesc* pStubMD, DWORD dwLocalNum, bool fIsByref, DWORD dwStubFlags)
{
    STANDARD_VM_CONTRACT;

    pcsEmit->EmitLDLOC(dwLocalNum);

    if (SF_IsDelegateStub(dwStubFlags))
    {
        pcsEmit->EmitLoadThis();
        pcsEmit->EmitCALL(METHOD__DELEGATE__GET_INVOKE_METHOD, 1, 1);
    }
#ifdef FEATURE_COMINTEROP
    else if (SF_IsCOMStub(dwStubFlags))
    {
        // Forward CLR->COM stubs are generated as transient IL on the CLR->COM method itself,
        // so the MethodDesc to report is known at IL generation time.
        _ASSERTE(SF_IsForwardStub(dwStubFlags));
        _ASSERTE(pStubMD != NULL && pStubMD->IsCLRToCOMCall());
        pcsEmit->EmitLDC_I((DWORD_PTR)pStubMD);
    }
#endif // FEATURE_COMINTEROP
    else
    {
        pcsEmit->EmitLDC_I(0);
    }

    if (fIsByref)
    {
        // StubHelpers.ValidateByref(byref, pMD)
        pcsEmit->EmitCALL(METHOD__STUBHELPERS__VALIDATE_BYREF, 2, 0);
    }
    else
    {
        // StubHelpers.ValidateObject(obj, pMD)
        pcsEmit->EmitCALL(METHOD__STUBHELPERS__VALIDATE_OBJECT, 2, 0);
    }
}

void PInvokeStubLinker::EmitObjectValidation(ILCodeStream* pcsEmit, MethodDesc* pStubMD, DWORD dwStubFlags)
{
    STANDARD_VM_CONTRACT;

    // generate validation callouts for pinned locals
    CQuickBytes qbLocalSig;
    DWORD cbSig = GetLocalSigSize();

    qbLocalSig.AllocThrows(cbSig);
    PCOR_SIGNATURE pSig = (PCOR_SIGNATURE)qbLocalSig.Ptr();

    GetLocalSig(pSig, cbSig);
    SigPointer ptr(pSig, cbSig);

    IfFailThrow(ptr.GetData(NULL)); // IMAGE_CEE_CS_CALLCONV_LOCAL_SIG

    uint32_t numLocals;
    IfFailThrow(ptr.GetData(&numLocals));

    for (uint32_t i = 0; i < numLocals; i++)
    {
        BYTE modifier;
        IfFailThrow(ptr.PeekByte(&modifier));
        if (modifier == ELEMENT_TYPE_PINNED)
        {
            IfFailThrow(ptr.GetByte(NULL));
            IfFailThrow(ptr.PeekByte(&modifier));
            EmitValidateLocal(pcsEmit, pStubMD, i, (modifier == ELEMENT_TYPE_BYREF), dwStubFlags);
        }

        IfFailThrow(ptr.SkipExactlyOne());
    }
}
#endif // VERIFY_HEAP

void PInvokeStubLinker::AppendSecretStubArgumentToTargetSignature()
{
    STANDARD_VM_CONTRACT;

    CONSISTENCY_CHECK(SF_IsReverseStub(m_dwStubFlags));
    LocalDesc secretStubArgument(ELEMENT_TYPE_I);
    secretStubArgument.AddModifier(true, CoreLibBinder::GetClass(CLASS__SECRET_STUB_ARGUMENT));
    SetSecretStubArgumentIndex(SetStubTargetArgType(&secretStubArgument, false));
}

namespace
{
    // Use CorInfoCallConvExtension::Managed as a sentinel represent a user-provided WinApi calling convention.
    constexpr CorInfoCallConvExtension CallConvWinApiSentinel = CorInfoCallConvExtension::Managed;

    // Returns the unmanaged calling convention for callConv or CallConvWinApiSentinel
    // if the calling convention is not provided or WinApi.
    CorInfoCallConvExtension GetCallConvValueForPInvokeCallConv(CorPinvokeMap callConv)
    {
        LIMITED_METHOD_CONTRACT;

        switch (callConv)
        {
        case 0:
        case pmCallConvWinapi:
            return CallConvWinApiSentinel;
        case pmCallConvCdecl:
            return CorInfoCallConvExtension::C;
        case pmCallConvStdcall:
            return CorInfoCallConvExtension::Stdcall;
        case pmCallConvThiscall:
            return CorInfoCallConvExtension::Thiscall;
        case pmCallConvFastcall:
            return CorInfoCallConvExtension::Fastcall;
        default:
            _ASSERTE_MSG(false, "Invalid PInvoke callconv.");
            return CallConvWinApiSentinel;
        }
    }

    // Convert a CorNativeLinkType into an unambiguous usable value.
    HRESULT RemapLinkType(_In_ CorNativeLinkType value, _Out_ CorNativeLinkType* nlt)
    {
        LIMITED_METHOD_CONTRACT;
        _ASSERTE(nlt != NULL);

        // Handle case where the value is not in the defined enumeration.
        if ((int)value == 0)
            value = nltAnsi;

        switch (value)
        {
        case nltAnsi:
            *nlt = nltAnsi;
            break;
        case nltUnicode:
            *nlt = nltUnicode;
            break;
        case nltAuto:
#ifdef TARGET_WINDOWS
            *nlt = nltUnicode;
#else
            *nlt = nltAnsi; // We don't have a utf8 charset in metadata so ANSI == UTF-8 off-Windows
#endif
            break;
        default:
            return E_INVALIDARG;
        }

        // Validate we remapped to a usable value.
        _ASSERTE(*nlt == nltAnsi || *nlt == nltUnicode);
        return S_OK;
    }

    HRESULT ParseCallingConventionFromAttributeConstructor(_Inout_ CustomAttributeParser& ca, _Out_ CorInfoCallConvExtension* callConv)
    {
        LIMITED_METHOD_CONTRACT;
        _ASSERTE(callConv != NULL);

        CaArg callConvArg;
        callConvArg.InitEnum(SERIALIZATION_TYPE_I4, (ULONG)0);
        HRESULT hr = ParseKnownCaArgs(ca, &callConvArg, 1);
        if (FAILED(hr))
            return hr;

        *callConv = GetCallConvValueForPInvokeCallConv((CorPinvokeMap)(callConvArg.val.u4 << 8));
        return S_OK;
    }

}

void PInvokeStaticSigInfo::PreInit(Module* pModule, MethodTable * pMT)
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;

    // initialize data members
    m_wFlags = 0;
    m_pModule = pModule;
    m_callConv = CallConvWinApiSentinel;
    SetBestFitMapping (TRUE);
    SetThrowOnUnmappableChar (FALSE);
    SetLinkFlags (nlfNone);
    SetCharSet (nltAnsi);

    // assembly/type level m_bestFit & m_bThrowOnUnmappableChar
    BOOL bBestFit;
    BOOL bThrowOnUnmappableChar;

    if (pMT != NULL)
    {
        EEClass::GetBestFitMapping(pMT, &bBestFit, &bThrowOnUnmappableChar);
    }
    else
    {
        ReadBestFitCustomAttribute(m_pModule, mdTypeDefNil, &bBestFit, &bThrowOnUnmappableChar);
    }

    SetBestFitMapping (bBestFit);
    SetThrowOnUnmappableChar (bThrowOnUnmappableChar);
}

void PInvokeStaticSigInfo::PreInit(MethodDesc* pMD)
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;

    PreInit(pMD->GetModule(), pMD->GetMethodTable());
    m_sig = pMD->GetSignature();
    if (pMD->IsEEImpl())
    {
        CONSISTENCY_CHECK(pMD->GetMethodTable()->IsDelegate());
        SetIsDelegateInterop(TRUE);
    }
}

PInvokeStaticSigInfo::PInvokeStaticSigInfo(
    _In_ MethodDesc* pMD,
    _Outptr_opt_ LPCUTF8* pLibName,
    _Outptr_opt_ LPCUTF8* pEntryPointName)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(CheckPointer(pMD));
    }
    CONTRACTL_END;

    DllImportInit(pMD, pLibName, pEntryPointName);
}

PInvokeStaticSigInfo::PInvokeStaticSigInfo(_In_ MethodDesc* pMD)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(CheckPointer(pMD));
    }
    CONTRACTL_END;

    HRESULT hr = S_OK;

    MethodTable * pMT = pMD->GetMethodTable();

    if (!pMT->IsDelegate())
    {
        DllImportInit(pMD, NULL, NULL);
        return;
    }

    // initialize data members to defaults
    PreInit(pMD);

    // System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute
    BYTE* pData = NULL;
    LONG cData = 0;
    CorInfoCallConvExtension callConv = CallConvWinApiSentinel;

    hr = pMT->GetCustomAttribute(
        WellKnownAttribute::UnmanagedFunctionPointer, (const VOID **)(&pData), (ULONG *)&cData);
    IfFailGo(hr);
    if (cData != 0)
    {
        CustomAttributeParser ca(pData, cData);

        IfFailGo(ParseCallingConventionFromAttributeConstructor(ca, &callConv));

        enum UnmanagedFunctionPointerNamedArgs
        {
            MDA_CharSet,
            MDA_BestFitMapping,
            MDA_ThrowOnUnmappableChar,
            MDA_SetLastError,
            MDA_Last,
        };

        CaNamedArg namedArgs[MDA_Last];
        namedArgs[MDA_CharSet].InitI4FieldEnum("CharSet", "System.Runtime.InteropServices.CharSet", (ULONG)GetCharSet());
        namedArgs[MDA_BestFitMapping].InitBoolField("BestFitMapping", (ULONG)GetBestFitMapping());
        namedArgs[MDA_ThrowOnUnmappableChar].InitBoolField("ThrowOnUnmappableChar", (ULONG)GetThrowOnUnmappableChar());
        namedArgs[MDA_SetLastError].InitBoolField("SetLastError", 0);

        IfFailGo(ParseKnownCaNamedArgs(ca, namedArgs, ARRAY_SIZE(namedArgs)));

        CorNativeLinkType nlt;
        IfFailGo(RemapLinkType((CorNativeLinkType)namedArgs[MDA_CharSet].val.u4, &nlt));

        SetCharSet ( nlt );
        SetBestFitMapping (namedArgs[MDA_BestFitMapping].val.u1);
        SetThrowOnUnmappableChar (namedArgs[MDA_ThrowOnUnmappableChar].val.u1);
        if (namedArgs[MDA_SetLastError].val.u1)
            SetLinkFlags ((CorNativeLinkFlags)(nlfLastError | GetLinkFlags()));
    }

    InitCallConv(callConv, pMD->IsVarArg());

ErrExit:
    if (FAILED(hr))
        ThrowError(IDS_EE_NDIRECT_BADNATL);
}

PInvokeStaticSigInfo::PInvokeStaticSigInfo(
    _In_ const Signature& sig, _In_ Module* pModule)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(pModule));
    }
    CONTRACTL_END;

    PreInit(pModule, NULL);
    m_sig = sig;
    InitCallConv(CallConvWinApiSentinel, FALSE);
}

void PInvokeStaticSigInfo::DllImportInit(
    _In_ MethodDesc* pMD,
    _Outptr_opt_ LPCUTF8* ppLibName,
    _Outptr_opt_ LPCUTF8* ppEntryPointName)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(pMD));

        // P/Invoke methods should never be marked as async.
        // This should be blocked in the class loader.
        PRECONDITION(!pMD->IsAsyncMethod());

        // These preconditions to prevent multithreaded regression
        // where pMD->m_szLibName was passed in directly, cleared
        // by this API, then accessed on another thread before being reset here.
        PRECONDITION(CheckPointer(ppLibName, NULL_OK) && (!ppLibName || *ppLibName == NULL));
        PRECONDITION(CheckPointer(ppEntryPointName, NULL_OK) && (!ppEntryPointName || *ppEntryPointName == NULL));
    }
    CONTRACTL_END;

    // initialize data members to defaults
    PreInit(pMD);

    // System.Runtime.InteropServices.DllImportAttribute
    IMDInternalImport  *pInternalImport = pMD->GetMDImport();
    CorPinvokeMap mappingFlags = pmMaxValue;
    mdModuleRef modref = mdModuleRefNil;

    if (FAILED(pInternalImport->GetPinvokeMap(pMD->GetMemberDef(), (DWORD*)&mappingFlags, ppEntryPointName, &modref)))
    {
        InitCallConv(CallConvWinApiSentinel, pMD);
        return;
    }

    if (ppEntryPointName && *ppEntryPointName == NULL)
        *ppEntryPointName = pMD->GetName();

    // out parameter pLibName
    if (ppLibName != NULL)
    {
        if (FAILED(pInternalImport->GetModuleRefProps(modref, ppLibName)))
        {
            ThrowError(IDS_CLASSLOAD_BADFORMAT);
        }
    }

    // m_callConv
    InitCallConv(GetCallConvValueForPInvokeCallConv((CorPinvokeMap)(mappingFlags & pmCallConvMask)), pMD);

    // m_bestFit
    CorPinvokeMap bestFitMask = (CorPinvokeMap)(mappingFlags & pmBestFitMask);
    if (bestFitMask == pmBestFitEnabled)
        SetBestFitMapping (TRUE);
    else if (bestFitMask == pmBestFitDisabled)
        SetBestFitMapping (FALSE);

    // m_bThrowOnUnmappableChar
    CorPinvokeMap unmappableMask = (CorPinvokeMap)(mappingFlags & pmThrowOnUnmappableCharMask);
    if (unmappableMask == pmThrowOnUnmappableCharEnabled)
        SetThrowOnUnmappableChar (TRUE);
    else if (unmappableMask == pmThrowOnUnmappableCharDisabled)
        SetThrowOnUnmappableChar (FALSE);

    // linkFlags : CorPinvoke -> CorNativeLinkFlags
    if (mappingFlags & pmSupportsLastError)
        SetLinkFlags ((CorNativeLinkFlags)(GetLinkFlags() | nlfLastError));
    if (mappingFlags & pmNoMangle)
        SetLinkFlags ((CorNativeLinkFlags)(GetLinkFlags() | nlfNoMangle));

    // charset : CorPinvoke -> CorNativeLinkType
    CorPinvokeMap charSetMask = (CorPinvokeMap)(mappingFlags & (pmCharSetNotSpec | pmCharSetAnsi | pmCharSetUnicode | pmCharSetAuto));
    CorNativeLinkType nlt = nltMaxValue; // Initialize to invalid value
    switch (charSetMask)
    {
        case pmCharSetNotSpec:
        case pmCharSetAnsi:
            nlt = nltAnsi;
            break;
        case pmCharSetUnicode:
            nlt = nltUnicode;
            break;
        case pmCharSetAuto:
            nlt = nltAuto;
            break;
        default:
            _ASSERTE("Unknown CharSet mask value");
            break;
    }

    if (FAILED(RemapLinkType(nlt, &nlt)))
        ThrowError(IDS_EE_NDIRECT_BADNATL);

    SetCharSet(nlt);
}


// This function would work, but be unused on Unix. Ifdefing out to avoid build errors due to the unused function.
#if !defined (TARGET_UNIX)
static LPBYTE FollowIndirect(LPBYTE pTarget)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;

    LPBYTE pRet = NULL;

    EX_TRY
    {
        AVInRuntimeImplOkayHolder AVOkay;

#ifdef TARGET_X86
        if (pTarget != NULL && !(pTarget[0] != 0xff || pTarget[1] != 0x25))
        {
            pRet = **(LPBYTE**)(pTarget + 2);
        }
#elif defined(TARGET_AMD64)
        if (pTarget != NULL && !(pTarget[0] != 0xff || pTarget[1] != 0x25))
        {
            INT64 rva = *(INT32*)(pTarget + 2);
            pRet = *(LPBYTE*)(pTarget + 6 + rva);
        }
#endif
    }
    EX_CATCH
    {
        // Catch AVs here.
    }
    EX_END_CATCH

    return pRet;
}
#endif // !TARGET_UNIX

#ifdef FEATURE_IJW
BOOL HeuristicDoesThisLookLikeAGetLastErrorCall(LPBYTE pTarget)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;
    }
    CONTRACTL_END;

    static LPBYTE pGetLastError = NULL;
    if (!pGetLastError)
    {
        // No need to use a holder here, since no cleanup is necessary.
        HMODULE hMod = GetModuleHandle(WINDOWS_KERNEL32_DLLNAME_W);
        if (hMod)
        {
            pGetLastError = (LPBYTE)GetProcAddress(hMod, "GetLastError");
            if (!pGetLastError)
            {
                // This should never happen but better to be cautious.
                pGetLastError = (LPBYTE)-1;
            }
        }
        else
        {
            // We failed to get the module handle for kernel32.dll. This is almost impossible
            // however better to err on the side of caution.
            pGetLastError = (LPBYTE)-1;
        }
    }

    if (pTarget == pGetLastError)
        return TRUE;

    if (pTarget == NULL)
        return FALSE;

    LPBYTE pTarget2 = FollowIndirect(pTarget);
    if (pTarget2)
    {
        // jmp [xxxx] - could be an import thunk
        return pTarget2 == pGetLastError;
    }

    return FALSE;
}
#endif // FEATURE_IJW

CorInfoCallConvExtension GetDefaultCallConv(BOOL bIsVarArg)
{
    return bIsVarArg ? CorInfoCallConvExtension::C : CallConv::GetDefaultUnmanagedCallingConvention();
}

void PInvokeStaticSigInfo::InitCallConv(_In_ CorInfoCallConvExtension callConv, _In_ MethodDesc *pMD)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(pMD != NULL);
    }
    CONTRACTL_END;

    // If the calling convention has not been determined yet, check the UnmanagedCallConv attribute
    if (callConv == CallConvWinApiSentinel)
    {
        CallConvBuilder builder;
        UINT errorResID = 0;

        // System.Runtime.InteropServices.UnmanagedCallConvAttribute
        HRESULT hr = CallConv::TryGetCallingConventionFromUnmanagedCallConv(pMD, &builder, &errorResID);
        if (FAILED(hr))
        {
            // Use a generic error message for P/Invokes or UnmanagedFunction if no specific one was provided
            ThrowError(errorResID == 0 ? IDS_EE_NDIRECT_BADNATL : errorResID);
        }

        if (hr == S_OK)
        {
            callConv = builder.GetCurrentCallConv();
            if (builder.IsCurrentCallConvModSet(CallConvBuilder::CALL_CONV_MOD_SUPPRESSGCTRANSITION))
            {
                SetShouldSuppressGCTransition(TRUE);
            }
        }
    }

    InitCallConv(callConv, pMD->IsVarArg());
}

void PInvokeStaticSigInfo::InitCallConv(CorInfoCallConvExtension callConv, BOOL bIsVarArg)
{
    STANDARD_VM_CONTRACT;

    CallConvBuilder builder;
    UINT errorResID;
    HRESULT hr = CallConv::TryGetUnmanagedCallingConventionFromModOpt(GetScopeHandle(m_pModule), m_sig.GetRawSig(), m_sig.GetRawSigLen(), &builder, &errorResID);
    if (FAILED(hr))
    {
        // Use an error message specific to P/Invokes or UnmanagedFunction for bad format.
        ThrowError(hr == COR_E_BADIMAGEFORMAT ? IDS_EE_NDIRECT_BADNATL : errorResID);
    }

    CorInfoCallConvExtension sigCallConv = builder.GetCurrentCallConv();

    // Validate that either no specific calling convention is provided or that the signature calling convention
    // matches the DllImport calling convention.
    // If no calling convention is provided, then use the default calling convention for the platform.

    if (callConv != CallConvWinApiSentinel && sigCallConv != CallConvWinApiSentinel && callConv != sigCallConv)
        ThrowError(IDS_EE_NDIRECT_BADNATL_CALLCONV);

    if (callConv == CallConvWinApiSentinel && sigCallConv == CallConvWinApiSentinel)
        m_callConv = GetDefaultCallConv(bIsVarArg);
    else if (callConv != CallConvWinApiSentinel)
        m_callConv = callConv;
    else
        m_callConv = sigCallConv;

    if (bIsVarArg && m_callConv != CorInfoCallConvExtension::C)
        ThrowError(IDS_EE_NDIRECT_BADNATL_VARARGS_CALLCONV);

    _ASSERTE(m_callConv != CallConvWinApiSentinel);
}

void PInvokeStaticSigInfo::ThrowError(UINT errorResourceID)
{
    CONTRACTL
    {
        THROWS;
        GC_NOTRIGGER;
        MODE_ANY;
        PRECONDITION(errorResourceID != 0);
    }
    CONTRACTL_END;

    COMPlusThrow(kTypeLoadException, errorResourceID);
}

namespace
{
    bool HasSuppressGCTransitionAttribute(_In_ MethodDesc* pMD)
    {
        LIMITED_METHOD_CONTRACT;

        HRESULT hr = pMD->GetCustomAttribute(
            WellKnownAttribute::SuppressGCTransition,
            nullptr,
            nullptr);
        return hr == S_OK;
    }

    bool TryGetCallingConventionFromPInvokeMetadata(_In_ MethodDesc* pMD, _Out_ CorInfoCallConvExtension* callConv)
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;
            PRECONDITION(pMD != NULL);
            PRECONDITION(pMD->IsPInvoke());
            PRECONDITION(!pMD->IsAsyncMethod());
            PRECONDITION(callConv != NULL);
        }
        CONTRACTL_END;

        CorInfoCallConvExtension callConvLocal;
        IMDInternalImport* pInternalImport = pMD->GetMDImport();
        CorPinvokeMap mappingFlags = pmMaxValue;


        HRESULT hr = pInternalImport->GetPinvokeMap(pMD->GetMemberDef(), (DWORD*)&mappingFlags, NULL /*pszImportName*/, NULL /*pmrImportDLL*/);
        if (FAILED(hr))
            return false;

        callConvLocal = GetCallConvValueForPInvokeCallConv((CorPinvokeMap)(mappingFlags & pmCallConvMask));
        if (callConvLocal != CallConvWinApiSentinel)
        {
            *callConv = callConvLocal;
            return true;
        }

        return false;
    }

    bool TryGetCallingConventionFromUnmanagedFunctionPointer(_In_ MethodTable* pMT, _Out_ CorInfoCallConvExtension* callConv)
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;
            PRECONDITION(pMT != NULL);
            PRECONDITION(pMT->IsDelegate());
            PRECONDITION(callConv != NULL);
        }
        CONTRACTL_END;

        BYTE* pData = NULL;
        LONG cData = 0;
        HRESULT hr = pMT->GetCustomAttribute(WellKnownAttribute::UnmanagedFunctionPointer, (const VOID **)(&pData), (ULONG *)&cData);
        if (hr != S_OK)
            return false;

        _ASSERTE(cData > 0);
        CustomAttributeParser ca(pData, cData);
        CorInfoCallConvExtension callConvLocal;
        hr = ParseCallingConventionFromAttributeConstructor(ca, &callConvLocal);
        if (SUCCEEDED(hr) && callConvLocal != CallConvWinApiSentinel)
        {
            *callConv = callConvLocal;
            return true;
        }

        return false;
    }
}

void PInvoke::GetCallingConvention_IgnoreErrors(_In_ MethodDesc* pMD, _Out_opt_ CorInfoCallConvExtension* callConv, _Out_opt_ bool* suppressGCTransition)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(pMD != NULL);
        PRECONDITION(pMD->IsPInvoke());
        PRECONDITION(callConv != NULL || suppressGCTransition != NULL);
    }
    CONTRACTL_END;

    if (suppressGCTransition != NULL)
    {
        *suppressGCTransition = HasSuppressGCTransitionAttribute(pMD);

        // Caller only cares about SuppressGCTransition and we have already determined it is true.
        if (callConv == NULL && *suppressGCTransition)
            return;
    }

    // This method intentionally does not check that any calling convention specified through
    // attributes match that in the signature. We just return once a non-sentinel calling
    // convention is found.
    CorInfoCallConvExtension callConvLocal;
    MethodTable* pMT = pMD->GetMethodTable();
    if (pMT->IsDelegate())
    {
        if (callConv == NULL)
            return;

        // System.Runtime.InteropServices.UnmanagedFunctionPointerAttribute
        if (TryGetCallingConventionFromUnmanagedFunctionPointer(pMT, &callConvLocal))
        {
            *callConv = callConvLocal;
            return;
        }
    }
    else
    {
        // P/Invoke metadata
        if (TryGetCallingConventionFromPInvokeMetadata(pMD, &callConvLocal))
        {
            if (callConv != NULL)
                *callConv = callConvLocal;

            return;
        }

        // System.Runtime.InteropServices.UnmanagedCallConvAttribute
        CallConvBuilder unmanagedCallConvBuilder;
        if (CallConv::TryGetCallingConventionFromUnmanagedCallConv(pMD, &unmanagedCallConvBuilder, NULL /*errorResID*/) == S_OK)
        {
            if (suppressGCTransition != NULL)
            {
                (*suppressGCTransition) |= unmanagedCallConvBuilder.IsCurrentCallConvModSet(CallConvBuilder::CALL_CONV_MOD_SUPPRESSGCTRANSITION);
            }

            callConvLocal = unmanagedCallConvBuilder.GetCurrentCallConv();
            if (callConvLocal != CallConvWinApiSentinel)
            {
                if (callConv != NULL)
                    *callConv = callConvLocal;

                return;
            }
        }

        // Caller only cares about SuppressGCTransition - we have checked SuppressGCTransition and UnmanagedCallConv
        if (callConv == NULL)
            return;
    }

    _ASSERTE(callConv != NULL);

    const Signature& sig = pMD->GetSignature();
    Module* module = pMD->GetModule();

    CallConvBuilder builder;
    UINT errorResID;

    // modopts
    (void)CallConv::TryGetUnmanagedCallingConventionFromModOpt(GetScopeHandle(module), sig.GetRawSig(), sig.GetRawSigLen(), &builder, &errorResID);
    callConvLocal = builder.GetCurrentCallConv();
    if (callConvLocal != CallConvWinApiSentinel)
    {
        *callConv = callConvLocal;
        return;
    }

    *callConv = GetDefaultCallConv(pMD->IsVarArg());
}

//---------------------------------------------------------
// Does a class or method have a NAT_L CustomAttribute?
//
// S_OK    = yes
// S_FALSE = no
// FAILED  = unknown because something failed.
//---------------------------------------------------------
/*static*/
HRESULT PInvoke::HasNAT_LAttribute(IMDInternalImport *pInternalImport, mdToken token, DWORD dwMemberAttrs)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_ANY;

        PRECONDITION(CheckPointer(pInternalImport));
        PRECONDITION(TypeFromToken(token) == mdtMethodDef);
    }
    CONTRACTL_END;

    // Check method flags first before trying to find the custom value
    if (!IsReallyMdPinvokeImpl(dwMemberAttrs))
        return S_FALSE;

    DWORD   mappingFlags;
    LPCSTR  pszImportName;
    mdModuleRef modref;

    if (SUCCEEDED(pInternalImport->GetPinvokeMap(token, &mappingFlags, &pszImportName, &modref)))
        return S_OK;

    return S_FALSE;
}

// Either MD or signature & module must be given.
/*static*/
BOOL PInvoke::MarshalingRequired(
    _In_opt_ MethodDesc* pMD,
    _In_opt_ SigPointer sigPointer,
    _In_opt_ Module* pModule,
    _In_opt_ SigTypeContext* pTypeContext,
    _In_ bool unmanagedCallersOnlyRequiresMarshalling)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(pMD != NULL || (!sigPointer.IsNull() && pModule != NULL));

        // We should never see an async method here.
        // Delegate Invoke methods should never be async.
        // Async P/Invokes are not supported.
        // Async UnmanagedCallersOnly methods are not supported.
        PRECONDITION(pMD == NULL || !pMD->IsAsyncMethod());
    }
    CONTRACTL_END;

    // As a by-product, when returning FALSE we will also set the native stack size to the MD if it's
    // an PInvokeMethodDesc. This number is needed to link the P/Invoke (it determines the @n entry
    // point name suffix and affects alignment thunk generation on the Mac). If this method returns
    // TRUE, the stack size will be set when building the marshaling IL stub.
    DWORD dwStackSize = 0;
    CorInfoCallConvExtension callConv = CallConv::GetDefaultUnmanagedCallingConvention();

    if (pMD != NULL)
    {
        // HRESULT swapping is handled by stub
        if (pMD->IsPInvoke() || pMD->IsCLRToCOMCall())
        {
            if (!IsMiPreserveSig(pMD->GetImplAttrs()))
                return TRUE;
        }

        PInvokeStaticSigInfo sigInfo;
        if (!pMD->IsPInvoke())
        {
            new (&sigInfo) PInvokeStaticSigInfo(pMD);
        }
        else
        {
            // A P/Invoke marked with UnmanagedCallersOnlyAttribute
            // doesn't technically require marshalling. However, we
            // don't support a DllImport with this attribute and we
            // error out during IL Stub generation so we indicate that
            // when checking if an IL Stub is needed.
            //
            // Callers can indicate the check doesn't need to be performed.
            if (unmanagedCallersOnlyRequiresMarshalling && pMD->HasUnmanagedCallersOnlyAttribute())
                return TRUE;

            PInvokeMethodDesc* pNMD = (PInvokeMethodDesc*)pMD;
            InitializeSigInfoAndPopulatePInvokeMethodDesc(pNMD, &sigInfo);

            // Pending exceptions are handled by stub
            if (Interop::ShouldCheckForPendingException(pNMD))
                return TRUE;
        }

        // SetLastError is handled by stub
        if (sigInfo.GetLinkFlags() & nlfLastError)
            return TRUE;

        // LCID argument is handled by stub
        if (GetLCIDParameterIndex(pMD) != -1)
            return TRUE;

        callConv = sigInfo.GetCallConv();
    }

    if (sigPointer.IsNull())
    {
        _ASSERTE(pMD != NULL);

        sigPointer = pMD->GetSigPointer();
        pModule = pMD->GetModule();
    }

    // Check to make certain that the signature only contains types that marshal trivially
    uint32_t numArgs;
    IfFailThrow(sigPointer.SkipMethodHeaderSignature(&numArgs, false /* skipReturnType */));
    numArgs++;   // +1 for return type

    // We'll need to parse parameter native types
    mdParamDef *pParamTokenArray = (mdParamDef *)_alloca(numArgs * sizeof(mdParamDef));
    IMDInternalImport *pMDImport = pModule->GetMDImport();

    mdMethodDef methodToken = mdMethodDefNil;
    if (pMD != NULL)
    {
        methodToken = pMD->GetMemberDef();
    }
    CollateParamTokens(pMDImport, methodToken, numArgs - 1, pParamTokenArray);

    // We enable the runtime marshalling system whenever it is enabled on the module as a whole
    // or when the call is a COM interop call. COM interop calls are already using a significant portion of the runtime
    // marshalling system just to function at all, so we aren't going to disable the parameter marshalling;
    // we'd rather have developers use the feature flag to disable the whole COM interop subsystem at once.
    bool runtimeMarshallingEnabled = pModule->IsRuntimeMarshallingEnabled();
#ifdef FEATURE_COMINTEROP
    runtimeMarshallingEnabled |= pMD && pMD->IsCLRToCOMCall();
#endif

    for (ULONG i = 0; i < numArgs; i++)
    {
        SigPointer arg = sigPointer;
        CorElementType type;
        IfFailThrow(arg.PeekElemType(&type));

        switch (type)
        {
            case ELEMENT_TYPE_PTR:
            {
                IfFailThrow(arg.GetElemType(NULL)); // skip ELEMENT_TYPE_PTR
                IfFailThrow(arg.PeekElemType(&type));

                if (runtimeMarshallingEnabled && type == ELEMENT_TYPE_VALUETYPE)
                {
                    if ((arg.HasCustomModifier(pModule,
                                              "Microsoft.VisualC.NeedsCopyConstructorModifier",
                                              ELEMENT_TYPE_CMOD_REQD)) ||
                        (arg.HasCustomModifier(pModule,
                                              "System.Runtime.CompilerServices.IsCopyConstructed",
                                              ELEMENT_TYPE_CMOD_REQD)))
                    {
                        return TRUE;
                    }
                }
                if (i > 0) dwStackSize += TARGET_POINTER_SIZE;
                break;
            }

            case ELEMENT_TYPE_INTERNAL:

                // this check is not functional in DAC and provides no security against a malicious dump
                // the DAC is prepared to receive an invalid type handle
#ifndef DACCESS_COMPILE
                if (pModule->IsSigInIL(arg.GetPtr()))
                    THROW_BAD_FORMAT(BFA_BAD_SIGNATURE, (Module*)pModule);
#endif

                FALLTHROUGH;

            case ELEMENT_TYPE_VALUETYPE:
            case ELEMENT_TYPE_GENERICINST:
            {
                TypeHandle hndArgType = arg.GetTypeHandleThrowing(pModule, pTypeContext);
                bool isValidGeneric = IsValidForGenericMarshalling(hndArgType.GetMethodTable(), false, runtimeMarshallingEnabled);
                if(!hndArgType.IsValueType() ||  !isValidGeneric)
                    return true;

                if (hndArgType.GetMethodTable()->IsInt128OrHasInt128Fields())
                {
                    // Int128 cannot be marshalled by value at this time
                    return TRUE;
                }

                if (hndArgType.GetMethodTable()->IsDecimalFloatingPointOrHasDecimalFloatingPointFields())
                {
                    // Decimal32/Decimal64/Decimal128 cannot be marshalled by value at this time
                    return TRUE;
                }

                // When the runtime runtime marshalling system is disabled, we don't support
                // any types that contain gc pointers, but all "unmanaged" types are treated as blittable
                // as long as they aren't auto-layout and don't have any auto-layout fields.
                if (!runtimeMarshallingEnabled &&
                    !hndArgType.IsEnum() &&
                    (hndArgType.GetMethodTable()->ContainsGCPointers()
                        || hndArgType.GetMethodTable()->IsAutoLayoutOrHasAutoLayoutField()))
                {
                    return TRUE;
                }
                else if (runtimeMarshallingEnabled && !hndArgType.IsBlittable() && !hndArgType.IsEnum())
                {
                    // When the runtime runtime marshalling system is enabled, we do special handling
                    // for any types that aren't blittable or enums.
                    return TRUE;
                }

                if (i > 0)
                {
                    const bool isValueType = true;
                    dwStackSize += StackElemSize(hndArgType.GetSize(), isValueType, hndArgType.IsFloatHfa());
                }
                break;
            }

            case ELEMENT_TYPE_BOOLEAN:
            case ELEMENT_TYPE_CHAR:
            {
                // When runtime marshalling is enabled:
                // Bool requires marshaling
                // Char may require marshaling (MARSHAL_TYPE_ANSICHAR)
                if (runtimeMarshallingEnabled)
                {
                    return TRUE;
                }
            }
            FALLTHROUGH;

            default:
            {
                if (CorTypeInfo::IsPrimitiveType(type) || type == ELEMENT_TYPE_PTR || type == ELEMENT_TYPE_FNPTR)
                {

                    if (i > 0)
                    {
                        const bool isValueType = false;
                        const bool isFloatHfa = false;
                        dwStackSize += StackElemSize(CorTypeInfo::Size(type), isValueType, isFloatHfa);
                    }
                }
                else
                {
                    // other non-primitive type - requires marshaling
                    return TRUE;
                }
            }
        }

        // check for explicit MarshalAs
        NativeTypeParamInfo paramInfo;

        // We only check the MarshalAs info when the runtime marshalling system is enabled.
        // We ignore MarshalAs when the system is disabled, so no reason to disqualify from inlining
        // when it is present.
        if (runtimeMarshallingEnabled && pParamTokenArray[i] != mdParamDefNil)
        {
            if (!ParseNativeTypeInfo(pParamTokenArray[i], pMDImport, &paramInfo) ||
                paramInfo.m_NativeType != NATIVE_TYPE_DEFAULT)
            {
                // Presence of MarshalAs does not necessitate marshaling (it could as well be the default
                // for the type), but it's a good enough heuristic. We definitely don't want to duplicate
                // the logic from code:MarshalInfo.MarshalInfo here.
                return TRUE;
            }
        }

        IfFailThrow(sigPointer.SkipExactlyOne());
    }

    if (!FitsInU2(dwStackSize))
        return TRUE;

#ifdef TARGET_X86
    // do not set the stack size for varargs - the number is call site specific
    if (pMD != NULL && !pMD->IsVarArg())
    {
        if (pMD->IsPInvoke())
        {
            ((PInvokeMethodDesc *)pMD)->SetStackArgumentSize(static_cast<WORD>(dwStackSize), callConv);
        }
#ifdef FEATURE_COMINTEROP
        else if (pMD->IsCLRToCOMCall())
        {
            // calling convention is always stdcall
            ((CLRToCOMCallMethodDesc *)pMD)->SetStackArgumentSize(static_cast<WORD>(dwStackSize));
        }
#endif // FEATURE_COMINTEROP
    }
#endif // TARGET_X86

    return FALSE;
}

// factorization of CreatePInvokeStubWorker
static MarshalInfo::MarshalType DoMarshalReturnValue(MetaSig&           msig,
                                                     mdParamDef*        params,
                                                     CorNativeLinkType  nlType,
                                                     CorNativeLinkFlags nlFlags,
                                                     UINT               argidx,  // this is used for reverse pinvoke hresult swapping
                                                     int                numArgs, // number of marshaled arguments
                                                     ILStubState*         pss,
                                                     int                argOffset,
                                                     DWORD              dwStubFlags,
                                                     MethodDesc         *pMD,
                                                     bool&              fStubNeedsCOM,
                                                     int                nativeArgIndex
                                                     DEBUG_ARG(LPCUTF8  pDebugName)
                                                     DEBUG_ARG(LPCUTF8  pDebugClassName)
                                                     )
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(params));
        PRECONDITION(CheckPointer(pss));
        PRECONDITION(CheckPointer(pMD, NULL_OK));
    }
    CONTRACTL_END;

    MarshalInfo::MarshalType marshalType = (MarshalInfo::MarshalType) 0xcccccccc;

    MarshalInfo::MarshalScenario ms;
#ifdef FEATURE_COMINTEROP
    if (SF_IsCOMStub(dwStubFlags))
    {
        ms = MarshalInfo::MARSHAL_SCENARIO_COMINTEROP;
    }
    else
#endif // FEATURE_COMINTEROP
    {
        ms = MarshalInfo::MARSHAL_SCENARIO_NDIRECT;
    }

    if (msig.GetReturnType() != ELEMENT_TYPE_VOID)
    {
        MarshalInfo returnInfo(msig.GetModule(),
                                msig.GetReturnProps(),
                                msig.GetSigTypeContext(),
                                params[0],
                                ms,
                                nlType,
                                nlFlags,
                                FALSE,
                                argidx,
                                numArgs,
                                SF_IsBestFit(dwStubFlags),
                                SF_IsThrowOnUnmappableChar(dwStubFlags),
                                TRUE,
                                pMD,
                                TRUE
                                DEBUG_ARG(pDebugName)
                                DEBUG_ARG(pDebugClassName)
                                DEBUG_ARG(0)
                                );

        marshalType = returnInfo.GetMarshalType();

        fStubNeedsCOM |= returnInfo.MarshalerRequiresCOM();

#ifdef FEATURE_COMINTEROP
        if (SF_IsCOMStub(dwStubFlags))
        {
            // We don't support native methods that return VARIANTs, non-blittable structs, GUIDs, or DECIMALs directly.
            if (marshalType == MarshalInfo::MARSHAL_TYPE_OBJECT ||
                marshalType == MarshalInfo::MARSHAL_TYPE_VALUECLASS ||
                marshalType == MarshalInfo::MARSHAL_TYPE_GUID ||
                marshalType == MarshalInfo::MARSHAL_TYPE_DECIMAL)
            {
                if (!SF_IsHRESULTSwapping(dwStubFlags) && !SF_IsCOMLateBoundStub(dwStubFlags))
                {
                    COMPlusThrow(kMarshalDirectiveException, IDS_EE_COM_UNSUPPORTED_SIG);
                }
            }

            pss->MarshalReturn(&returnInfo, argOffset);
        }
        else
#endif // FEATURE_COMINTEROP
        {
            if (marshalType == MarshalInfo::MARSHAL_TYPE_BLITTABLEVALUECLASS
                    || marshalType == MarshalInfo::MARSHAL_TYPE_VALUECLASS
                    || marshalType == MarshalInfo::MARSHAL_TYPE_GUID
                    || marshalType == MarshalInfo::MARSHAL_TYPE_DECIMAL
                )
            {
                if (SF_IsHRESULTSwapping(dwStubFlags))
                {
                    // V1 restriction: we could implement this but it's late in the game to do so.
                    COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_UNSUPPORTED_SIG);
                }
            }
            else if (marshalType == MarshalInfo::MARSHAL_TYPE_CURRENCY
                    || marshalType == MarshalInfo::MARSHAL_TYPE_ARRAYWITHOFFSET
#ifdef FEATURE_VARARGS
                    || marshalType == MarshalInfo::MARSHAL_TYPE_ARGITERATOR
#endif // FEATURE_VARARGS
#ifdef FEATURE_COMINTEROP
                    || marshalType == MarshalInfo::MARSHAL_TYPE_OLECOLOR
#endif // FEATURE_COMINTEROP
            )
            {
                // Each of these types are non-blittable and according to its managed size should be returned in a return buffer on x86 in stdcall.
                // However, its native size is small enough to be returned by-value.
                // We don't know the native type representation early enough to get this correct, so we throw an exception here.
                COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_UNSUPPORTED_SIG);
            }
            else if (IsUnsupportedTypedrefReturn(msig))
            {
                COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_UNSUPPORTED_SIG);
            }

#ifdef FEATURE_COMINTEROP
            if (marshalType == MarshalInfo::MARSHAL_TYPE_OBJECT && !SF_IsHRESULTSwapping(dwStubFlags))
            {
                // No support for returning variants. This is a V1 restriction, due to the late date,
                // don't want to add the special-case code to support this in light of low demand.
                COMPlusThrow(kMarshalDirectiveException, IDS_EE_NOVARIANTRETURN);
            }
#endif // FEATURE_COMINTEROP

            pss->MarshalReturn(&returnInfo, argOffset);
        }
    }
    else if (SF_IsCOMLateBoundStub(dwStubFlags))
    {
        // Late-bound COM always targets a method that returns an object.
        // Call MarshalReturn with a "NULL" marshal info to enable it to handle this appropriately.
        pss->MarshalReturn(NULL, argOffset);
    }

    return marshalType;
}

//---------------------------------------------------------
// Creates a new stub for a PInvoke call. Return refcount is 1.
// Note that this function may now throw if it fails to create
// a stub.
//---------------------------------------------------------
static COR_ILMETHOD_DECODER* CreatePInvokeStubWorker(
    ILStubState*             pss,
    ILStubResolver*          pResolver,
    StubSigDesc*             pSigDesc,
    CorNativeLinkType        nlType,
    CorNativeLinkFlags       nlFlags,
    CorInfoCallConvExtension unmgdCallConv,
    DWORD                    dwStubFlags,
    MethodDesc*              pMD,
    mdParamDef*              pParamTokenArray,
    int                      iLCIDArg
    )
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(pss));
        PRECONDITION(CheckPointer(pSigDesc));
        PRECONDITION(CheckPointer(pMD, NULL_OK));
        PRECONDITION(!pMD || pMD->IsILStub() || (0 != pMD->GetMethodTable()->IsDelegate()) == SF_IsDelegateStub(dwStubFlags));
    }
    CONTRACTL_END;

    SF_ConsistencyCheck(dwStubFlags);

#ifdef _DEBUG
    if (g_pConfig->ShouldBreakOnInteropStubSetup(pSigDesc->m_pDebugName))
        CONSISTENCY_CHECK_MSGF(false, ("BreakOnInteropStubSetup: '%s' ", pSigDesc->m_pDebugName));
#endif // _DEBUG

    bool runtimeMarshallingEnabled = SF_IsCOMStub(dwStubFlags) || pSigDesc->m_pMetadataModule->IsRuntimeMarshallingEnabled();
    if (SF_IsCOMStub(dwStubFlags))
    {
        _ASSERTE(0 == nlType);
        _ASSERTE(0 == nlFlags);
        _ASSERTE(CallConv::GetDefaultUnmanagedCallingConvention() == unmgdCallConv);
    }
    else
    {
        _ASSERTE(nlType == nltAnsi || nlType == nltUnicode);
    }
    Module *pModule = pSigDesc->m_pModule;

    //
    // Set up signature walking objects.
    //

    MetaSig msig(pSigDesc->m_sig,
                 pModule,
                 &pSigDesc->m_typeContext);

    if (SF_IsVarArgStub(dwStubFlags))
    {
        if (!runtimeMarshallingEnabled)
        {
            COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_DISABLEDMARSHAL_VARARGS);
        }
    }

    bool fThisCall = (unmgdCallConv == CorInfoCallConvExtension::Thiscall);

    if (nlFlags & nlfLastError)
    {
        if (!runtimeMarshallingEnabled)
        {
            COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_DISABLEDMARSHAL_SETLASTERROR);
        }
        pss->SetLastError(TRUE);
    }

    // This has been in the product since forward P/Invoke via delegates was
    // introduced. It's wrong, but please keep it for backward compatibility.
    if (runtimeMarshallingEnabled && SF_IsDelegateStub(dwStubFlags))
        pss->SetLastError(TRUE);

    pss->BeginEmit(dwStubFlags);

    if (-1 != iLCIDArg)
    {
        if (!runtimeMarshallingEnabled)
        {
            COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_DISABLEDMARSHAL_LCID);
        }
        // The code to handle the LCID will call MarshalLCID before calling MarshalArgument
        // on the argument the LCID should go after. So we just bump up the index here.
        iLCIDArg++;
    }

    if (!runtimeMarshallingEnabled && SF_IsHRESULTSwapping(dwStubFlags))
    {
        COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_DISABLEDMARSHAL_PRESERVESIG);
    }

    int numArgs = msig.NumFixedArgs();

    if (SF_IsCALLIStub(dwStubFlags))
    {
        // The last argument of an unmanaged CALLI stub is the native target, which the JIT
        // supplies from the top of the evaluation stack at the original calli site. It is not
        // part of the native signature, so exclude it from marshaling.
        _ASSERTE(numArgs > 0);
        numArgs--;
#ifdef FEATURE_VARARGS
        if (SF_IsVarArgStub(dwStubFlags))
        {
            _ASSERTE(pSigDesc->m_pMD != nullptr);
            MetaSig fixedSig(pSigDesc->m_pMD);
            int numFixedArgs = fixedSig.NumFixedArgs();
            pss->SetCalliTargetArgIndex(static_cast<UINT>(numFixedArgs + 1));
            pss->EmitUnpackVarArgs(msig, numFixedArgs, numArgs - numFixedArgs);
        }
        else
#endif // FEATURE_VARARGS
        {
            pss->SetCalliTargetArgIndex((UINT)numArgs);
        }
    }

    // thiscall must have at least one parameter (the "this")
    if (fThisCall && numArgs == 0)
        COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_BADNATL_THISCALL);

    //
    // Now, emit the IL.
    //

    int argOffset = 0;

    MarshalInfo::MarshalType marshalType = (MarshalInfo::MarshalType) 0xcccccccc;

    //
    // Marshal the return value.
    //
    UINT nativeStackSize = (SF_IsCOMStub(dwStubFlags) ? TARGET_POINTER_SIZE : 0);
    bool fStubNeedsCOM = SF_IsCOMStub(dwStubFlags);

    //
    // Marshal the arguments
    //
    MarshalInfo::MarshalScenario ms;
#ifdef FEATURE_COMINTEROP
    if (SF_IsCOMStub(dwStubFlags))
    {
        ms = MarshalInfo::MARSHAL_SCENARIO_COMINTEROP;

        if (SF_IsReverseStub(dwStubFlags))
        {
            // Reverse COM interop stubs have an implicit "this" parameter that is the first parameter on the native side,
            // but doesn't exist on the managed side. Account for this in the argument offset.
            argOffset++;
        }
    }
    else
#endif // FEATURE_COMINTEROP
    {
        ms = MarshalInfo::MARSHAL_SCENARIO_NDIRECT;
    }

    // Build up marshaling information for each of the method's parameters
    SIZE_T cbParamMarshalInfo;
    if (!ClrSafeInt<SIZE_T>::multiply(sizeof(MarshalInfo), numArgs, cbParamMarshalInfo))
    {
        COMPlusThrowHR(COR_E_OVERFLOW);
    }

    NewArrayHolder<BYTE> pbParamMarshalInfo{ new BYTE[cbParamMarshalInfo] };
    MarshalInfo *pParamMarshalInfo = reinterpret_cast<MarshalInfo *>(static_cast<BYTE*>(pbParamMarshalInfo));

    MetaSig paramInfoMSig(msig);
    for (int i = 0; i < numArgs; ++i)
    {
        paramInfoMSig.NextArg();
        new(&(pParamMarshalInfo[i])) MarshalInfo(paramInfoMSig.GetModule(),
                                                 paramInfoMSig.GetArgProps(),
                                                 paramInfoMSig.GetSigTypeContext(),
                                                 pParamTokenArray[i + 1],
                                                 ms,
                                                 nlType,
                                                 nlFlags,
                                                 TRUE,
                                                 i + 1,
                                                 numArgs,
                                                 SF_IsBestFit(dwStubFlags),
                                                 SF_IsThrowOnUnmappableChar(dwStubFlags),
                                                 TRUE,
                                                 pMD,
                                                 TRUE
                                                 DEBUG_ARG(pSigDesc->m_pDebugName)
                                                 DEBUG_ARG(pSigDesc->m_pDebugClassName)
                                                 DEBUG_ARG(i + 1));
    }

    // Marshal the parameters
    int argidx = 1;
    int nativeArgIndex = 0;

    while (argidx <= numArgs)
    {
        //
        // Check to see if this is the parameter after which we need to insert the LCID.
        //
        if (argidx == iLCIDArg)
        {
            pss->MarshalLCID(argidx);
            nativeStackSize += TARGET_POINTER_SIZE;

            if (SF_IsReverseStub(dwStubFlags))
                argOffset++;
        }

        msig.NextArg();

        MarshalInfo &info = pParamMarshalInfo[argidx - 1];

        pss->MarshalArgument(&info, argOffset);
        nativeStackSize += info.GetNativeArgSize();

        fStubNeedsCOM |= info.MarshalerRequiresCOM();

        if (fThisCall && argidx == 1)
        {
            // make sure that the first parameter is enregisterable
            if (info.GetNativeArgSize() > TARGET_POINTER_SIZE)
                COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_BADNATL_THISCALL);
        }

        argidx++;

        ++nativeArgIndex;
    }

    // Check to see if this is the parameter after which we need to insert the LCID.
    if (argidx == iLCIDArg)
    {
        pss->MarshalLCID(argidx);
        nativeStackSize += TARGET_POINTER_SIZE;

        if (SF_IsReverseStub(dwStubFlags))
            argOffset++;
    }

    marshalType = DoMarshalReturnValue(msig,
                            pParamTokenArray,
                            nlType,
                            nlFlags,
                            argidx,
                            numArgs,
                            pss,
                            argOffset,
                            dwStubFlags,
                            pMD,
                            fStubNeedsCOM,
                            nativeArgIndex
                            DEBUG_ARG(pSigDesc->m_pDebugName)
                            DEBUG_ARG(pSigDesc->m_pDebugClassName)
                            );

    if (SF_IsHRESULTSwapping(dwStubFlags))
    {
        if (msig.GetReturnType() != ELEMENT_TYPE_VOID)
            nativeStackSize += TARGET_POINTER_SIZE;
    }

#ifdef TARGET_X86
    if (pMD->IsDynamicMethod())
    {
        // Set the native stack size to the IL stub MD. It is needed for
        // stdcall name decoration and correct stack management in error cases for COM->CLR calls.
        if (fThisCall)
        {
            _ASSERTE(nativeStackSize >= TARGET_POINTER_SIZE);
            nativeStackSize -= TARGET_POINTER_SIZE;
        }

        nativeStackSize = ALIGN_UP(nativeStackSize, TARGET_POINTER_SIZE);

        if (!FitsInU2(nativeStackSize))
            COMPlusThrow(kMarshalDirectiveException, IDS_EE_SIGTOOCOMPLEX);

        DynamicMethodDesc *pDMD = pMD->AsDynamicMethodDesc();
        pDMD->SetNativeStackArgSize(static_cast<WORD>(nativeStackSize));
    }
    else if (pMD->IsPInvoke())
    {
        PInvokeMethodDesc *pNMD = (PInvokeMethodDesc *)pMD;
        pNMD->SetStackArgumentSize(static_cast<WORD>(nativeStackSize), unmgdCallConv);
    }
#ifdef FEATURE_COMINTEROP
    else if (pMD->IsCLRToCOMCall())
    {
        CLRToCOMCallMethodDesc *pCMD = (CLRToCOMCallMethodDesc *)pMD;
        pCMD->SetStackArgumentSize(static_cast<WORD>(nativeStackSize));
    }
#endif // FEATURE_COMINTEROP
#endif // TARGET_X86

    if (fStubNeedsCOM && pMD->IsDynamicMethod())
    {
        DynamicMethodDesc *pDMD = pMD->AsDynamicMethodDesc();
        pDMD->SetFlags(DynamicMethodDesc::FlagRequiresCOM);
    }

    return pss->FinishEmit(pMD, pResolver);
}

static void CreateStructMarshalIL(MethodTable* pMT, PInvokeStubLinker* stubLinker, DWORD dwMarshalOperationFlags)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(CheckPointer(pMT));
        PRECONDITION(CheckPointer(stubLinker));
    }
    CONTRACTL_END;

    // Marshal the fields
    MarshalInfo::MarshalScenario ms = MarshalInfo::MARSHAL_SCENARIO_FIELD;

    EEClassNativeLayoutInfo const* pNativeLayoutInfo = pMT->GetNativeLayoutInfo();

    int numFields = pNativeLayoutInfo->GetNumFields();

    CorNativeLinkType nlType = pMT->GetCharSet();

    NativeFieldDescriptor const* pFieldDescriptors = pNativeLayoutInfo->GetNativeFieldDescriptors();

    const bool isInlineArray = pMT->GetClass()->IsInlineArray();
    if (isInlineArray)
    {
        _ASSERTE(pNativeLayoutInfo->GetSize() % pFieldDescriptors[0].NativeSize() == 0);
        numFields = pNativeLayoutInfo->GetSize() / pFieldDescriptors[0].NativeSize();
    }

    DWORD dwStubFlags = PINVOKESTUB_FL_STRUCT_MARSHAL;

    BOOL bestFit, throwOnUnmappableChar;

    ReadBestFitCustomAttribute(pMT->GetModule(), pMT->GetCl(), &bestFit, &throwOnUnmappableChar);

    if (bestFit == TRUE)
    {
        dwStubFlags |= PINVOKESTUB_FL_BESTFIT;
    }
    if (throwOnUnmappableChar == TRUE)
    {
        dwStubFlags |= PINVOKESTUB_FL_THROWONUNMAPPABLECHAR;
    }

    for (int i = 0; i < numFields; ++i)
    {
        // For inline arrays, we only have one field descriptor that we need to reuse for each field.
        NativeFieldDescriptor const& nativeFieldDescriptor = isInlineArray ? pFieldDescriptors[0] : pFieldDescriptors[i];
        PTR_FieldDesc pFD = nativeFieldDescriptor.GetFieldDesc();
        SigPointer fieldSig = pFD->GetSigPointer();
        // The first byte in a field signature is always 0x6 per ECMA 335. Skip over this byte to get to the rest of the signature for the MarshalInfo constructor.
        (void)fieldSig.GetByte(nullptr);
        SigTypeContext context(pFD, TypeHandle(pMT));

        MarshalInfo mlInfo(pFD->GetModule(),
            fieldSig,
            &context,
            pFD->GetMemberDef(),
            ms,
            nlType,
            nlfNone,
            TRUE,
            i + 1,
            numFields,
            SF_IsBestFit(dwStubFlags),
            SF_IsThrowOnUnmappableChar(dwStubFlags),
            TRUE,
            NULL,
            TRUE
            DEBUG_ARG(NULL)
            DEBUG_ARG(NULL)
            DEBUG_ARG(-1 /* field */));

        // When we have an inline array, we need to calculate the offset based on how many elements we've already seen.
        // Otherwise, we have a specific field descriptor for the given field that contains the correct offset info.
        UINT32 managedOffset = isInlineArray ? (i * pFD->GetSize()) : pFD->GetOffset();
        UINT32 externalOffset = isInlineArray ? (i * nativeFieldDescriptor.NativeSize()) : nativeFieldDescriptor.GetExternalOffset();

        mlInfo.GenerateFieldIL(stubLinker, managedOffset, externalOffset, pFD, MARSHAL_FLAG_CLR_TO_NATIVE | dwMarshalOperationFlags);
    }

    if (dwMarshalOperationFlags & MARSHAL_FLAG_CLEANUP_ONLY)
    {
        stubLinker->GetCleanupCodeStream()->EmitRET();
    }
    else if (dwMarshalOperationFlags & MARSHAL_FLAG_IN)
    {
        stubLinker->GetMarshalCodeStream()->EmitRET();
    }
    else if (dwMarshalOperationFlags & MARSHAL_FLAG_OUT)
    {
        stubLinker->GetUnmarshalCodeStream()->EmitRET();
    }
}

bool StructMarshalStubs::TryGenerateStructMarshallingMethod(MethodDesc* pMD, DynamicResolver** resolver, COR_ILMETHOD_DECODER** methodILDecoder)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(CheckPointer(resolver));
        PRECONDITION(CheckPointer(methodILDecoder));
        PRECONDITION(pMD->IsIntrinsic());
        PRECONDITION(CoreLibBinder::IsClass(pMD->GetMethodTable()->GetTypicalMethodTable(), CLASS__STRUCTURE_MARSHALER));
    }
    CONTRACTL_END;

    MethodDesc* pTypicalDefinition = pMD->LoadTypicalMethodDefinition();

    _ASSERTE(pTypicalDefinition->GetClassInstantiation().GetNumArgs() == 1);

    MethodTable* pStructMT = pMD->GetClassInstantiation()[0].GetMethodTable();

    if (!pStructMT->IsValueType())
    {
        // StructureMarshaler<T> is only valid for value types. If T is a reference type,
        // gracefully fall back to the managed IL implementation rather than asserting.
        // This can happen when tools call PrepareMethod on generic instantiations with a
        // reference type as the type argument.
        return false;
    }

    if (pStructMT->IsBlittable() || pStructMT->IsEnum())
    {
        // No need to generate stubs for blittable types or enums since they can be marshaled
        // by value without any transformation. The default IL implementation is correct.
        return false;
    }

    SigTypeContext genericContext;
    SigTypeContext::InitTypeContext(pMD, &genericContext);

    DWORD marshalFlags = 0;

    if (pTypicalDefinition == CoreLibBinder::GetMethod(METHOD__STRUCTURE_MARSHALER__CONVERT_TO_UNMANAGED_CORE))
    {
        marshalFlags = MARSHAL_FLAG_IN | MARSHAL_FLAG_NO_CLEANUP;
    }
    else if (pTypicalDefinition == CoreLibBinder::GetMethod(METHOD__STRUCTURE_MARSHALER__CONVERT_TO_MANAGED))
    {
        marshalFlags = MARSHAL_FLAG_OUT | MARSHAL_FLAG_NO_CLEANUP;
    }
    else if (pTypicalDefinition == CoreLibBinder::GetMethod(METHOD__STRUCTURE_MARSHALER__FREE_CORE))
    {
        marshalFlags = MARSHAL_FLAG_IN | MARSHAL_FLAG_OUT | MARSHAL_FLAG_CLEANUP_ONLY;
    }
    else
    {
        _ASSERTE_MSG(false, "Unknown struct marshal method");
        return false;
    }

    PInvokeStubLinker slIL{PINVOKESTUB_FL_STRUCT_MARSHAL, pMD->GetModule(), pMD->GetSignature(), &genericContext, nullptr, -1};
    slIL.SetStubMethodDesc(pMD);

    CreateStructMarshalIL(pStructMT, &slIL, marshalFlags);

    NewHolder<ILStubResolver> ilResolver{ new ILStubResolver() };
    ilResolver->SetStubMethodDesc(pMD);

    *methodILDecoder = ilResolver->FinalizeILStub(&slIL);
    *resolver = ilResolver.Detach();
    return true;
}

static void CreateLayoutClassStub(MethodTable* pMT,
    PInvokeStubLinker* linker,
    MarshalOperation op)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(CheckPointer(linker));
    }
    CONTRACTL_END;

    DWORD marshalFlags = 0;

    switch (op)
    {
        case MarshalOperation::ConvertToUnmanaged:
            marshalFlags = MARSHAL_FLAG_IN | MARSHAL_FLAG_NO_CLEANUP;
            break;
        case MarshalOperation::ConvertToManaged:
            marshalFlags = MARSHAL_FLAG_OUT | MARSHAL_FLAG_NO_CLEANUP;
            break;
        case MarshalOperation::Free:
            marshalFlags = MARSHAL_FLAG_IN | MARSHAL_FLAG_OUT | MARSHAL_FLAG_CLEANUP_ONLY;
            break;
        default:
            _ASSERTE(!"Unexpected marshal operation");
            break;
    }

    CreateStructMarshalIL(pMT, linker, marshalFlags);
}

namespace
{
    class PInvokeStubParameters
    {
    public:

        PInvokeStubParameters(Signature                sig,
                            SigTypeContext*          pTypeContext,
                            Module*                  pModule,
                            Module*                  pLoaderModule,
                            CorNativeLinkType        nlType,
                            CorNativeLinkFlags       nlFlags,
                            CorInfoCallConvExtension unmgdCallConv,
                            DWORD                    dwStubFlags,  // PInvokeStubFlags
                            int                      nParamTokens,
                            mdParamDef*              pParamTokenArray,
                            int                      iLCIDArg,
                            MethodTable*             pMT
                            ) :
            m_sig(sig),
            m_pTypeContext(pTypeContext),
            m_pModule(pModule),
            m_pLoaderModule(pLoaderModule),
            m_pParamTokenArray(pParamTokenArray),
            m_unmgdCallConv(unmgdCallConv),
            m_nlType(nlType),
            m_nlFlags(nlFlags),
            m_dwStubFlags(dwStubFlags),
            m_iLCIDArg(iLCIDArg),
            m_nParamTokens(nParamTokens),
            m_pMT(pMT)
        {
            LIMITED_METHOD_CONTRACT;
        }

        Signature                m_sig;
        SigTypeContext*          m_pTypeContext;
        Module*                  m_pModule;
        Module*                  m_pLoaderModule;
        mdParamDef*              m_pParamTokenArray;
        CorInfoCallConvExtension m_unmgdCallConv;
        CorNativeLinkType        m_nlType;
        CorNativeLinkFlags       m_nlFlags;
        DWORD                    m_dwStubFlags;
        int                      m_iLCIDArg;
        int                      m_nParamTokens;
        MethodTable*             m_pMT;
    };

    class PInvokeStubHashBlob : public ILStubHashBlobBase
    {
    public:
        Module*     m_pModule;
        MethodTable* m_pMT;

        WORD        m_unmgdCallConv;
        BYTE        m_nlType;                   // C_ASSERTS are in PInvoke::CreateHashBlob
        BYTE        m_nlFlags;

        DWORD       m_StubFlags;

        INT32       m_iLCIDArg;
        INT32       m_nParams;

        // Fields added to the end of the blob (see CreateHashBlob):
        //
        // (dwParamAttr, cbNativeType)          // length: number of parameters
        // NativeTypeBlob                       // length: number of parameters
        // BYTE     m_rgbSigData[];             // length: determined by sig walk
        BYTE        m_rgbSigAndParamData[1];
    };

    // For better performance and less memory fragmentation,
    // I'm using structure here to avoid allocating 3 different arrays.
    struct ParamInfo
    {
        DWORD dwParamAttr;
        ULONG cbNativeType;
        PCCOR_SIGNATURE pvNativeType;
    };

    ILStubHashBlob* CreateHashBlob(PInvokeStubParameters* pParams, MethodDesc* pTargetMD)
    {
        STANDARD_VM_CONTRACT;

        // Some stubs each target a specific method.
        // The hash blob for an unshared stub is just the target MethodDesc pointer and the stub flags.
        constexpr size_t unsharedStubHashBlobSize = sizeof(ILStubHashBlobBase) + sizeof(DWORD) + sizeof(MethodDesc*);

        DWORD dwStubFlags = pParams->m_dwStubFlags;

        bool isNonSharedStub = false;

        if (SF_IsCOMLateBoundStub(dwStubFlags))
        {
            isNonSharedStub = true;
        }

        if (isNonSharedStub)
        {
            _ASSERTE(pTargetMD != NULL);
            const size_t blobSize = unsharedStubHashBlobSize;
            NewArrayHolder<BYTE> pBytes{ new BYTE[blobSize] };
            ZeroMemory(pBytes, blobSize);
            ILStubHashBlob* pBlob = (ILStubHashBlob*)(BYTE*)pBytes;
            pBlob->m_cbSizeOfBlob = blobSize;
            memcpy(pBlob->m_rgbBlobData, &dwStubFlags, sizeof(dwStubFlags));
            memcpy(pBlob->m_rgbBlobData + sizeof(dwStubFlags), &pTargetMD, sizeof(pTargetMD));
            pBytes.Detach();
            return pBlob;
        }

        PInvokeStubHashBlob*    pBlob;

        IMDInternalImport* pInternalImport = pParams->m_pModule->GetMDImport();

        CQuickBytes paramInfoBytes;
        paramInfoBytes.AllocThrows(sizeof(ParamInfo)*pParams->m_nParamTokens);
        ParamInfo *paramInfos = (ParamInfo *)paramInfoBytes.Ptr();
        ::ZeroMemory(paramInfos, sizeof(ParamInfo) * pParams->m_nParamTokens);

        size_t cbNativeTypeTotal = 0;

        //
        // Collect information for function parameters
        //
        for (int idx = 0; idx < pParams->m_nParamTokens; idx++)
        {
            mdParamDef token = pParams->m_pParamTokenArray[idx];
            if (TypeFromToken(token) == mdtParamDef && mdParamDefNil != token)
            {
                USHORT usSequence_Ignore;       // We don't need usSequence in the hash as the param array is already sorted
                LPCSTR szParamName_Ignore;
                IfFailThrow(pInternalImport->GetParamDefProps(token, &usSequence_Ignore, &paramInfos[idx].dwParamAttr, &szParamName_Ignore));

                if (paramInfos[idx].dwParamAttr & pdHasFieldMarshal)
                {
                    IfFailThrow(pInternalImport->GetFieldMarshal(token, &paramInfos[idx].pvNativeType, &paramInfos[idx].cbNativeType));
                    cbNativeTypeTotal += paramInfos[idx].cbNativeType;
                }
            }
        }

        SigPointer sigPtr = pParams->m_sig.CreateSigPointer();

        // note that ConvertToInternalSignature also resolves generics so different instantiations will get different
        // hash blobs for methods that have generic parameters in their signature
        // The signature may have custom modifiers that influence behavior, so don't skip them
        SigBuilder sigBuilder;
        sigPtr.ConvertToInternalSignature(pParams->m_pModule, pParams->m_pTypeContext, &sigBuilder, /* bSkipCustomModifier */ FALSE);

        DWORD cbSig;
        PVOID pSig = sigBuilder.GetSignature(&cbSig);

        //
        // Build hash blob for IL stub sharing
        //
        S_SIZE_T cbSizeOfBlob = S_SIZE_T(offsetof(PInvokeStubHashBlob, m_rgbSigAndParamData)) +
                                S_SIZE_T(sizeof(ULONG)) * S_SIZE_T(pParams->m_nParamTokens) +   // Parameter attributes
                                S_SIZE_T(sizeof(DWORD)) * S_SIZE_T(pParams->m_nParamTokens) +   // Native type blob size
                                S_SIZE_T(cbNativeTypeTotal) +                                   // Native type blob data
                                S_SIZE_T(cbSig);                                                // Signature

        if (cbSizeOfBlob.IsOverflow())
            COMPlusThrowHR(COR_E_OVERFLOW);

        _ASSERTE(cbSizeOfBlob.Value() != unsharedStubHashBlobSize);

        static_assert(nltMaxValue   <= 0xFF);
        static_assert(nlfMaxValue   <= 0xFF);
        static_assert(pmMaxValue    <= 0xFFFF);

        NewArrayHolder<BYTE> pBytes{ new BYTE[cbSizeOfBlob.Value()] };
        // zero out the hash bytes to ensure all bit fields are deterministically set
        ZeroMemory(pBytes, cbSizeOfBlob.Value());
        pBlob = (PInvokeStubHashBlob*)(BYTE*)pBytes;

        pBlob->m_pModule                = NULL;

        pBlob->m_pMT = pParams->m_pMT;
        pBlob->m_cbSizeOfBlob           = cbSizeOfBlob.Value();
        pBlob->m_unmgdCallConv          = static_cast<WORD>(pParams->m_unmgdCallConv);
        pBlob->m_nlType                 = static_cast<BYTE>(pParams->m_nlType);
        pBlob->m_nlFlags                = static_cast<BYTE>(pParams->m_nlFlags & ~nlfNoMangle); // this flag does not affect the stub
        pBlob->m_iLCIDArg               = pParams->m_iLCIDArg;

        pBlob->m_StubFlags              = pParams->m_dwStubFlags;
        pBlob->m_nParams                = pParams->m_nParamTokens;

        BYTE* pBlobParams               = &pBlob->m_rgbSigAndParamData[0];

        //
        // Write (dwParamAttr, cbNativeType) for parameters
        //
        // Note that these need to be aligned and it is why they are written before the byte blobs
        // I'm putting asserts here so that it will assert even in non-IA64 platforms to catch bugs
        //
        _ASSERTE((DWORD_PTR)pBlobParams % sizeof(DWORD) == 0);
        _ASSERTE(sizeof(DWORD) == sizeof(ULONG));

        for (int i = 0; i < pParams->m_nParamTokens; ++i)
        {
            // We only care about In/Out/HasFieldMarshal
            // Other attr are about optional/default values which are not used in marshalling,
            // but only used in compilers
            *((DWORD *)pBlobParams) = paramInfos[i].dwParamAttr & (pdIn | pdOut | pdHasFieldMarshal);
            pBlobParams += sizeof(DWORD);

            *((ULONG *)pBlobParams) = paramInfos[i].cbNativeType;
            pBlobParams += sizeof(ULONG);
        }

        //
        // Write native type blob for parameters
        //
        for (int i = 0; i < pParams->m_nParamTokens; ++i)
        {
            if (paramInfos[i].cbNativeType > 0)
                memcpy(pBlobParams, paramInfos[i].pvNativeType, paramInfos[i].cbNativeType);
            pBlobParams += paramInfos[i].cbNativeType;
        }

        //
        // Copy signature
        //
        memcpy(pBlobParams, pSig, cbSig);

        // Verify that we indeed have reached the end
        _ASSERTE(pBlobParams + cbSig == (BYTE *)pBlob + cbSizeOfBlob.Value());

        pBytes.Detach();
        return (ILStubHashBlob*)pBlob;
    }

    ILStubCache* GetILStubCache(PInvokeStubParameters* pParams)
    {
        CONTRACTL
        {
            THROWS;
            GC_NOTRIGGER;
            MODE_ANY;
        }
        CONTRACTL_END;

        // Use the m_pLoaderModule instead of m_pModule
        // They could be different for methods on generic types.
        return pParams->m_pLoaderModule->GetILStubCache();
    }

    MethodDesc* GetStubMethodDesc(
        MethodDesc *pTargetMD,
        PInvokeStubParameters* pParams,
        ILStubHashBlob* pHashParams,
        AllocMemTracker* pamTracker,
        bool& bILStubCreator,
        MethodDesc* pLastMD)
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;

            PRECONDITION(CheckPointer(pParams));
            PRECONDITION(!pParams->m_sig.IsEmpty());
            PRECONDITION(CheckPointer(pParams->m_pModule));
            PRECONDITION(CheckPointer(pTargetMD, NULL_OK));
        }
        CONTRACTL_END;

        MethodDesc*     pMD;

        ILStubCache* pCache = GetILStubCache(pParams);

        pMD = pCache->GetStubMethodDesc(pTargetMD,
                                        pHashParams,
                                        pParams->m_dwStubFlags,
                                        pParams->m_pModule,
                                        pParams->m_pLoaderModule,
                                        pParams->m_sig.GetRawSig(),
                                        pParams->m_sig.GetRawSigLen(),
                                        pParams->m_pTypeContext,
                                        pamTracker,
                                        bILStubCreator,
                                        pLastMD);

        return pMD;
    }

    void RemoveILStubCacheEntry(PInvokeStubParameters* pParams, ILStubHashBlob* pHashParams)
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;

            PRECONDITION(CheckPointer(pParams));
            PRECONDITION(CheckPointer(pHashParams));
            PRECONDITION(!pParams->m_sig.IsEmpty());
            PRECONDITION(CheckPointer(pParams->m_pModule));
        }
        CONTRACTL_END;

        LOG((LF_STUBS, LL_INFO1000, "Exception happened when generating IL of stub clr!CreateInteropILStub StubMD: %p, HashBlob: %p \n", pParams, pHashParams));

        ILStubCache* pCache = GetILStubCache(pParams);

        pCache->DeleteEntry(pHashParams);
    }

    void AddMethodDescChunkWithLockTaken(PInvokeStubParameters* pParams, MethodDesc *pMD)
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;

            PRECONDITION(CheckPointer(pParams));
            PRECONDITION(!pParams->m_sig.IsEmpty());
            PRECONDITION(CheckPointer(pParams->m_pModule));
        }
        CONTRACTL_END;

        ILStubCache* pCache = GetILStubCache(pParams);

        pCache->AddMethodDescChunkWithLockTaken(pMD);
    }
}

//
// Additional factorization of CreatePInvokeStub.  This hoists all the metadata accesses
// into one location so that we can leave CreatePInvokeStubWorker to just generate the
// IL.  This allows us to cache a stub based on the inputs to CreatePInvokeStubWorker
// instead of having to generate the IL first before doing the caching.
//
static void CreatePInvokeStubAccessMetadata(
                StubSigDesc*             pSigDesc,       // IN
                CorInfoCallConvExtension unmgdCallConv,  // IN
                DWORD*                   pdwStubFlags,   // IN/OUT
                int*                     piLCIDArg,      // OUT
                int*                     pNumArgs        // OUT
                )
{
    STANDARD_VM_CONTRACT;

    if (SF_IsCOMStub(*pdwStubFlags))
    {
        _ASSERTE(CallConv::GetDefaultUnmanagedCallingConvention() == unmgdCallConv);
    }
    else
    {
        if (unmgdCallConv == CorInfoCallConvExtension::Managed ||
            unmgdCallConv == CorInfoCallConvExtension::Fastcall ||
            unmgdCallConv == CorInfoCallConvExtension::FastcallMemberFunction)
        {
            // For an unmanaged CALLI stub the caller has already recorded this so that it is
            // reported when the stub is called - see code:TryGetCalliStubCallConv.
            if (!SF_IsCALLIStub(*pdwStubFlags))
            {
                COMPlusThrow(kTypeLoadException, IDS_INVALID_PINVOKE_CALLCONV);
            }
        }
    }

    MetaSig msig(pSigDesc->m_sig,
                 pSigDesc->m_pModule,
                 &pSigDesc->m_typeContext);

    (*pNumArgs) = msig.NumFixedArgs();

    IMDInternalImport* pInternalImport = pSigDesc->m_pMetadataModule->GetMDImport();

    _ASSERTE(!SF_IsHRESULTSwapping(*pdwStubFlags));

    mdMethodDef md = pSigDesc->m_tkMethodDef;
    if (md != mdMethodDefNil)
    {
        DWORD           dwDescrOffset;
        DWORD           dwImplFlags;
        IfFailThrow(pInternalImport->GetMethodImplProps(
            md,
            &dwDescrOffset,
            &dwImplFlags));

        if (SF_IsReverseStub(*pdwStubFlags))
        {
            // only COM-to-CLR call supports hresult swapping in the reverse direction
            if (SF_IsCOMStub(*pdwStubFlags) && !IsMiPreserveSig(dwImplFlags))
            {
                (*pdwStubFlags) |= PINVOKESTUB_FL_DOHRESULTSWAPPING;
            }
        }
        else
        {
            // fwd pinvoke, fwd com interop support hresult swapping.
            // delegate to an unmanaged method does not.
            if (!IsMiPreserveSig(dwImplFlags) && !SF_IsDelegateStub(*pdwStubFlags))
            {
                (*pdwStubFlags) |= PINVOKESTUB_FL_DOHRESULTSWAPPING;
            }
        }
    }

    int lcidArg = -1;

    // Check if we have a MethodDesc to query for additional data.
    if (pSigDesc->m_pMD != NULL)
    {
        MethodDesc* pMD = pSigDesc->m_pMD;

        // P/Invoke marked with UnmanagedCallersOnlyAttribute is not
        // presently supported.
        if (pMD->HasUnmanagedCallersOnlyAttribute())
        {
            SString namespaceOrClassName;
            SString methodName;
            pMD->GetMethodInfoNoSig(namespaceOrClassName, methodName);
            COMPlusThrow(kNotSupportedException, IDS_EE_NDIRECT_UNSUPPORTED_UNMANAGEDCALLERSONLY,
                namespaceOrClassName.GetUnicode(), methodName.GetUnicode());
        }

        // Check to see if we need to do LCID conversion.
        lcidArg = GetLCIDParameterIndex(pMD);
        if (lcidArg != -1 && lcidArg > (*pNumArgs))
            COMPlusThrow(kIndexOutOfRangeException, IDS_EE_INVALIDLCIDPARAM);

        // Do not notify the profiler about QCalls
        // See ProfilerManagedToUnmanagedTransitionMD()
        if (pMD->IsQCall())
            *pdwStubFlags |= PINVOKESTUB_FL_SKIP_TRANSITION_NOTIFY;
    }

    (*piLCIDArg) = lcidArg;

    if (SF_IsCOMStub(*pdwStubFlags))
    {
        CONSISTENCY_CHECK(msig.HasThis());
    }
    else
    {
        if (msig.HasThis() && !SF_IsDelegateStub(*pdwStubFlags))
        {
            COMPlusThrow(kInvalidProgramException, VLDTR_E_FMD_PINVOKENOTSTATIC);
        }
    }
}

namespace
{
    void PopulatePInvokeMethodDescImpl(
        _Inout_ PInvokeMethodDesc* pNMD,
        _In_ const PInvokeStaticSigInfo& sigInfo,
        _In_opt_z_ LPCUTF8 libName,
        _In_opt_z_ LPCUTF8 entryPointName)
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;
            PRECONDITION(pNMD != NULL);
        }
        CONTRACTL_END;

        WORD ndirectflags = 0;

        if (sigInfo.GetCharSet() == nltAnsi)
            ndirectflags |= PInvokeMethodDesc::kNativeAnsi;

        CorNativeLinkFlags linkflags = sigInfo.GetLinkFlags();
        if (linkflags & nlfLastError)
            ndirectflags |= PInvokeMethodDesc::kLastError;
        if (linkflags & nlfNoMangle)
            ndirectflags |= PInvokeMethodDesc::kNativeNoMangle;

        CorInfoCallConvExtension callConv = sigInfo.GetCallConv();
        if (callConv == CorInfoCallConvExtension::Stdcall)
            ndirectflags |= PInvokeMethodDesc::kStdCall;
        if (callConv == CorInfoCallConvExtension::Thiscall)
            ndirectflags |= PInvokeMethodDesc::kThisCall;

        if (pNMD->GetLoaderModule()->IsSystem() && (strcmp(libName, "QCall") == 0))
        {
            ndirectflags |= PInvokeMethodDesc::kIsQCall;
        }
        else
        {
            pNMD->m_pszLibName = libName;
        }

        pNMD->m_pszEntrypointName = entryPointName;

        // Do not publish incomplete prestub flags or you will introduce a race condition.
        pNMD->InterlockedSetPInvokeFlags(ndirectflags | PInvokeMethodDesc::kPInvokePopulated);
    }
}

void PInvoke::PopulatePInvokeMethodDesc(_Inout_ PInvokeMethodDesc* pNMD)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(CheckPointer(pNMD));
    }
    CONTRACTL_END;

    if (pNMD->IsSynchronized())
        COMPlusThrow(kTypeLoadException, IDS_EE_NOSYNCHRONIZED);

    if (pNMD->IsPopulated())
        return;

    LPCUTF8 szLibName = NULL, szEntryPointName = NULL;
    PInvokeStaticSigInfo sigInfo(pNMD, &szLibName, &szEntryPointName);
    PopulatePInvokeMethodDescImpl(pNMD, sigInfo, szLibName, szEntryPointName);
}

void PInvoke::InitializeSigInfoAndPopulatePInvokeMethodDesc(_Inout_ PInvokeMethodDesc* pNMD, _Inout_ PInvokeStaticSigInfo* pSigInfo)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(CheckPointer(pNMD));
        PRECONDITION(CheckPointer(pSigInfo));
    }
    CONTRACTL_END;

    if (pNMD->IsSynchronized())
        COMPlusThrow(kTypeLoadException, IDS_EE_NOSYNCHRONIZED);

    LPCUTF8 szLibName = NULL, szEntryPointName = NULL;
    new (pSigInfo) PInvokeStaticSigInfo(pNMD, &szLibName, &szEntryPointName);

    if (pNMD->IsPopulated())
        return;

    PopulatePInvokeMethodDescImpl(pNMD, *pSigInfo, szLibName, szEntryPointName);
}


#ifdef FEATURE_VARARGS
static void AppendTypeHandleToSignature(SigBuilder* pSigBuilder, TypeHandle th)
{
    STANDARD_VM_CONTRACT;

    if (!th.IsTypeDesc())
    {
        MethodTable* pMT = th.AsMethodTable();
        CorElementType elemType = pMT->GetInternalCorElementType();
        if (CorTypeInfo::IsPrimitiveType(elemType) && !pMT->IsEnum())
        {
            pSigBuilder->AppendElementType(elemType);
            return;
        }
        if (pMT == g_pStringClass)
        {
            pSigBuilder->AppendElementType(ELEMENT_TYPE_STRING);
            return;
        }
        if (pMT == g_pObjectClass)
        {
            pSigBuilder->AppendElementType(ELEMENT_TYPE_OBJECT);
            return;
        }
    }

    pSigBuilder->AppendElementType(ELEMENT_TYPE_INTERNAL);
    pSigBuilder->AppendPointer(th.AsPtr());
}

static void BuildVarArgUnpackSignature(PInvokeMethodDesc* pMD, SigBuilder* pSigBuilder, int* pNumFixedArgs, bool* pIsVoidReturn)
{
    STANDARD_VM_CONTRACT;

    SigTypeContext typeContext;
    SigBuilder internalSigBuilder;
    SigPointer origSigPtr = pMD->GetSigPointer();
    origSigPtr.ConvertToInternalSignature(pMD->GetModule(), &typeContext, &internalSigBuilder, /* bSkipCustomModifier */ FALSE);

    DWORD cbInternalSig;
    PCCOR_SIGNATURE pInternalSig = static_cast<PCCOR_SIGNATURE>(internalSigBuilder.GetSignature(&cbInternalSig));
    SigParser sigParser(pInternalSig, cbInternalSig);

    uint32_t callConv;
    IfFailThrow(sigParser.GetCallingConvInfo(&callConv));

    uint32_t numFixedArgs;
    IfFailThrow(sigParser.GetData(&numFixedArgs));

    PCCOR_SIGNATURE pReturnStart = sigParser.GetPtr();
    CorElementType retElemType;
    IfFailThrow(sigParser.PeekElemType(&retElemType));
    *pIsVoidReturn = (retElemType == ELEMENT_TYPE_VOID);

    IfFailThrow(sigParser.SkipExactlyOne());
    for (uint32_t i = 0; i < numFixedArgs; i++)
    {
        IfFailThrow(sigParser.SkipExactlyOne());
    }
    PCCOR_SIGNATURE pFixedArgsEnd = sigParser.GetPtr();

    pSigBuilder->AppendByte(IMAGE_CEE_CS_CALLCONV_DEFAULT);
    pSigBuilder->AppendData(numFixedArgs + 2);
    pSigBuilder->AppendBlob((PVOID)pReturnStart, static_cast<DWORD>(pFixedArgsEnd - pReturnStart));

    TypeHandle thArgHandle(CoreLibBinder::GetClass(CLASS__ARGUMENT_HANDLE));
    pSigBuilder->AppendElementType(ELEMENT_TYPE_INTERNAL);
    pSigBuilder->AppendPointer(thArgHandle.AsPtr());
    pSigBuilder->AppendElementType(ELEMENT_TYPE_I);

    *pNumFixedArgs = static_cast<int>(numFixedArgs);
}

static COR_ILMETHOD_DECODER* CreateVarArgPInvokeDispatchIL(PInvokeMethodDesc* pMD, DynamicResolver** ppResolver)
{
    STANDARD_VM_CONTRACT;

    PInvokeStaticSigInfo sigInfo;
    PInvoke::InitializeSigInfoAndPopulatePInvokeMethodDesc(pMD, &sigInfo);

    if (!pMD->GetModule()->IsRuntimeMarshallingEnabled())
    {
        COMPlusThrow(kMarshalDirectiveException, IDS_EE_NDIRECT_DISABLEDMARSHAL_VARARGS);
    }

    if (pMD->HasUnmanagedCallersOnlyAttribute())
    {
        SString namespaceOrClassName;
        SString methodName;
        pMD->GetMethodInfoNoSig(namespaceOrClassName, methodName);
        COMPlusThrow(kNotSupportedException, IDS_EE_NDIRECT_UNSUPPORTED_UNMANAGEDCALLERSONLY,
            namespaceOrClassName.GetUnicode(), methodName.GetUnicode());
    }

    PInvoke::ResolvePInvokeTarget(pMD);

    SigBuilder calliSigBuilder;
    int numFixedArgs = 0;
    bool isVoidReturn = false;
    BuildVarArgUnpackSignature(pMD, &calliSigBuilder, &numFixedArgs, &isVoidReturn);

    DWORD cbCalliSig = 0;
    PCCOR_SIGNATURE pCalliSig = static_cast<PCCOR_SIGNATURE>(calliSigBuilder.GetSignature(&cbCalliSig));

    SigTypeContext typeContext;
    ILStubLinker sl(pMD->GetModule(), pMD->GetSignature(), &typeContext, pMD, ILSTUB_LINKER_FLAG_NONE);
    ILCodeStream* pcs = sl.NewCodeStream(ILStubLinker::kDispatch);

    for (int i = 0; i < numFixedArgs; i++)
    {
        pcs->EmitLDARG(i);
    }

    pcs->EmitARGLIST();

    void* pInvokeTarget = nullptr;
    if (PInvokeMethodDesc::TryGetResolvedPInvokeTarget(pMD, &pInvokeTarget))
    {
        pcs->EmitLDC_I((DWORD_PTR)pInvokeTarget);
    }
    else
    {
        pcs->EmitLDC_I((DWORD_PTR)&pMD->m_pPInvokeTarget);
        pcs->EmitLDIND_I();
    }

    pcs->EmitLDC_I((DWORD_PTR)pMD);
    pcs->EmitARGLIST();
    pcs->EmitCALL(METHOD__STUBHELPERS__GET_VARARG_PINVOKE_STUB, 2, 1);
    pcs->EmitCALLI(pcs->GetSigToken(pCalliSig, cbCalliSig), numFixedArgs + 2, isVoidReturn ? 0 : 1);
    pcs->EmitRET();

    NewHolder<ILStubResolver> pResolver{ new ILStubResolver() };
    pResolver->SetStubMethodDesc(pMD);

    CORJIT_FLAGS jitFlags(CORJIT_FLAGS::CORJIT_FLAG_IL_STUB);
    COR_ILMETHOD_DECODER* pIL = pResolver->FinalizeILStub(&sl, jitFlags);

    *ppResolver = pResolver.Detach();
    return pIL;
}
#endif // FEATURE_VARARGS

COR_ILMETHOD_DECODER* PInvoke::CreatePInvokeMethodIL(PInvokeMethodDesc* pMD, DynamicResolver** ppResolver)
{
    STANDARD_VM_CONTRACT;

    _ASSERTE(pMD != nullptr);

    if (pMD->IsVarArg())
    {
#ifndef FEATURE_VARARGS
        COMPlusThrow(kInvalidProgramException, IDS_EE_VARARG_NOT_SUPPORTED);
#else // FEATURE_VARARGS
        return CreateVarArgPInvokeDispatchIL(pMD, ppResolver);
#endif // FEATURE_VARARGS
    }

    PInvokeStaticSigInfo sigInfo;
    PInvoke::InitializeSigInfoAndPopulatePInvokeMethodDesc(pMD, &sigInfo);

    StubSigDesc sigDesc(pMD, sigInfo.GetSignature(), sigInfo.GetModule());

    DWORD       dwStubFlags = sigInfo.GetStubFlags();
    int         iLCIDArg = 0;
    int         numArgs = 0;
    int         numParamTokens = 0;
    mdParamDef* pParamTokenArray = NULL;

    CreatePInvokeStubAccessMetadata(&sigDesc,
                                    sigInfo.GetCallConv(),
                                    &dwStubFlags,
                                    &iLCIDArg,
                                    &numArgs);

    Module *pModule = sigDesc.m_pModule;
    numParamTokens = numArgs + 1;
    pParamTokenArray = (mdParamDef*)_alloca(numParamTokens * sizeof(mdParamDef));
    CollateParamTokens(pModule->GetMDImport(), sigDesc.m_tkMethodDef, numArgs, pParamTokenArray);

    PInvoke_ILStubState stubState(pModule, sigDesc.m_sig, &sigDesc.m_typeContext, dwStubFlags, sigInfo.GetCallConv(), iLCIDArg, pMD);
    NewHolder<ILStubResolver> pResolver{ new ILStubResolver() };
    pResolver->SetStubMethodDesc(pMD);

    COR_ILMETHOD_DECODER* pIL = CreatePInvokeStubWorker(&stubState, pResolver, &sigDesc, sigInfo.GetCharSet(), sigInfo.GetLinkFlags(), sigInfo.GetCallConv(), stubState.GetFlags(), pMD, pParamTokenArray, iLCIDArg);

    *ppResolver = pResolver.Detach();
    return pIL;
}

#ifdef FEATURE_COMINTEROP
COR_ILMETHOD_DECODER* PInvoke::CreateCLRToCOMMarshallingIL(MethodDesc* pMD, DWORD dwStubFlags, ILStubResolver* pResolver)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(pMD));
        PRECONDITION(CheckPointer(pResolver));
        PRECONDITION(SF_IsForwardCOMStub(dwStubFlags));
    }
    CONTRACTL_END;

    StubSigDesc sigDesc(pMD);

    int         iLCIDArg = 0;
    int         numArgs = 0;
    int         numParamTokens = 0;
    mdParamDef* pParamTokenArray = NULL;

    CorInfoCallConvExtension unmgdCallConv = CallConv::GetDefaultUnmanagedCallingConvention();

    CreatePInvokeStubAccessMetadata(&sigDesc,
                                    unmgdCallConv,
                                    &dwStubFlags,
                                    &iLCIDArg,
                                    &numArgs);

    Module *pModule = sigDesc.m_pModule;
    numParamTokens = numArgs + 1;
    pParamTokenArray = (mdParamDef*)_alloca(numParamTokens * sizeof(mdParamDef));
    CollateParamTokens(pModule->GetMDImport(), sigDesc.m_tkMethodDef, numArgs, pParamTokenArray);

    NewHolder<ILStubState> pStubState;
    if (SF_IsCOMLateBoundStub(dwStubFlags))
    {
        pStubState = new LateBoundCLRToCOM_ILStubState(pModule, sigDesc.m_sig, &sigDesc.m_typeContext, dwStubFlags, pMD);
    }
    else
    {
        pStubState = new CLRToCOM_ILStubState(pModule, sigDesc.m_sig, &sigDesc.m_typeContext, dwStubFlags, iLCIDArg, pMD);
    }

    return CreatePInvokeStubWorker(pStubState,
                                   pResolver,
                                   &sigDesc,
                                   (CorNativeLinkType)0,
                                   (CorNativeLinkFlags)0,
                                   unmgdCallConv,
                                   pStubState->GetFlags(),
                                   pMD,
                                   pParamTokenArray,
                                   iLCIDArg);
}
#endif // FEATURE_COMINTEROP

#ifdef TARGET_X86
void PInvoke::CalculateStackArgumentSize(PInvokeMethodDesc* pMD)
{
    STANDARD_VM_CONTRACT;

    _ASSERTE(pMD != nullptr);

    PInvokeStaticSigInfo sigInfo;
    PInvoke::InitializeSigInfoAndPopulatePInvokeMethodDesc(pMD, &sigInfo);

    _ASSERTE(sigInfo.GetCallConv() == CorInfoCallConvExtension::Stdcall);

    StubSigDesc sigDesc(pMD, sigInfo.GetSignature(), sigInfo.GetModule());

    DWORD       dwStubFlags = sigInfo.GetStubFlags();
    int         iLCIDArg = 0;
    int         numArgs = 0;
    int         numParamTokens = 0;
    mdParamDef* pParamTokenArray = NULL;

    CreatePInvokeStubAccessMetadata(&sigDesc,
                                    sigInfo.GetCallConv(),
                                    &dwStubFlags,
                                    &iLCIDArg,
                                    &numArgs);

    Module *pModule = sigDesc.m_pModule;
    numParamTokens = numArgs + 1;
    pParamTokenArray = (mdParamDef*)_alloca(numParamTokens * sizeof(mdParamDef));
    CollateParamTokens(pModule->GetMDImport(), sigDesc.m_tkMethodDef, numArgs, pParamTokenArray);

    PInvoke_StackArgumentSize_ILStubState stubState(pModule, sigDesc.m_sig, &sigDesc.m_typeContext, dwStubFlags, sigInfo.GetCallConv(), iLCIDArg, pMD);
    ILStubResolver resolver{};
    resolver.SetStubMethodDesc(pMD);

    CreatePInvokeStubWorker(&stubState, &resolver, &sigDesc, sigInfo.GetCharSet(), sigInfo.GetLinkFlags(), sigInfo.GetCallConv(), dwStubFlags, pMD, pParamTokenArray, iLCIDArg);
}
#endif // TARGET_X86

#ifdef FEATURE_COMINTEROP
// Find the MethodDesc of the predefined IL stub method by either
// 1) looking at redirected adapter interfaces, OR
// 2) looking at special attributes for the specific interop scenario (specified by dwStubFlags).
// Currently only ManagedToNativeComInteropStubAttribute is supported.
// It returns NULL if no such attribute(s) can be found.
// But if the attribute is found and is invalid, or something went wrong in the looking up
// process, an exception will be thrown. If everything goes well, you'll get the MethodDesc
// of the stub method
HRESULT FindPredefinedILStubMethod(MethodDesc *pTargetMD, DWORD dwStubFlags, MethodDesc **ppRetStubMD)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_ANY;
        PRECONDITION(CheckPointer(pTargetMD));
        PRECONDITION(CheckPointer(ppRetStubMD));
        PRECONDITION(*ppRetStubMD == NULL);
    }
    CONTRACTL_END;

    HRESULT hr;

    MethodTable *pTargetMT = pTargetMD->GetMethodTable();

    //
    // Find out if we have the attribute
    //
    const void *pBytes;
    ULONG cbBytes;

    // Support v-table forward classic COM interop calls only
    if (SF_IsCOMStub(dwStubFlags) && SF_IsForwardStub(dwStubFlags))
    {
        if (pTargetMT->HasInstantiation())
        {
            // ManagedToNativeComInteropStubAttribute is not supported with generics
            return E_FAIL;
        }

        if (pTargetMD->IsFCall())
        {
            // ManagedToNativeComInteropStubAttribute is not supported on FCalls (i.e. methods on legacy
            // interfaces forwarded to CustomMarshalers.dll such as IEnumerable::GetEnumerator)
            return E_FAIL;
        }
        _ASSERTE(pTargetMD->IsCLRToCOMCall());

        if (pTargetMD->IsInterface())
        {
            hr = pTargetMD->GetCustomAttribute(
                WellKnownAttribute::ManagedToNativeComInteropStub,
                &pBytes,
                &cbBytes);

            if (FAILED(hr))
                return hr;
            // GetCustomAttribute returns S_FALSE when it cannot find the attribute but nothing fails...
            // Translate that to E_FAIL
            else if (hr == S_FALSE)
                return E_FAIL;
        }
        else
        {
            // We are dealing with the class, use the interface MD instead
            // After second thought I believe we don't need to check the class MD.
            // We can think stubs as part of public interface, and if the interface is public,
            // the stubs should also be accessible
            MethodDesc *pInterfaceMD = pTargetMD->GetInterfaceMD();
            if (pInterfaceMD)
            {
                hr = FindPredefinedILStubMethod(pInterfaceMD, dwStubFlags, ppRetStubMD);
                return hr;
            }
            else
                return E_FAIL;
        }
    }
    else
        return E_FAIL;

    //
    // Parse the attribute
    //
    CustomAttributeParser parser(pBytes, cbBytes);
    IfFailRet(parser.SkipProlog());

    LPCUTF8 pTypeName;
    ULONG cbTypeName;
    IfFailRet(parser.GetNonEmptyString(&pTypeName, &cbTypeName));

    LPCUTF8 pMethodName;
    ULONG cbMethodName;
    IfFailRet(parser.GetNonEmptyString(&pMethodName, &cbMethodName));

    StackSString typeName(SString::Utf8, pTypeName, cbTypeName);
    StackSString methodName(SString::Utf8, pMethodName, cbMethodName);

    //
    // Retrieve the type
    //
    TypeHandle stubClassType;
    stubClassType = TypeName::GetTypeReferencedByCustomAttribute(typeName.GetUnicode(), pTargetMT->GetAssembly());

    MethodTable *pStubClassMT = stubClassType.AsMethodTable();

    StackSString stubClassName;
    pStubClassMT->_GetFullyQualifiedNameForClassNestedAware(stubClassName);

    StackSString targetInterfaceName;
    pTargetMT->_GetFullyQualifiedNameForClassNestedAware(targetInterfaceName);

    // Restrict to same assembly only to reduce test cost
    if (stubClassType.GetAssembly() != pTargetMT->GetAssembly())
    {
        COMPlusThrow(
            kArgumentException,
            IDS_EE_INTEROP_STUB_CA_MUST_BE_WITHIN_SAME_ASSEMBLY,
            stubClassName.GetUnicode(),
            targetInterfaceName.GetUnicode()
            );
    }

    if (stubClassType.HasInstantiation())
    {
        COMPlusThrow(
            kArgumentException,
            IDS_EE_INTEROP_STUB_CA_STUB_CLASS_MUST_NOT_BE_GENERIC,
            stubClassName.GetUnicode()
            );
    }

    if (stubClassType.IsInterface())
    {
        COMPlusThrow(
            kArgumentException,
            IDS_EE_INTEROP_STUB_CA_STUB_CLASS_MUST_NOT_BE_INTERFACE,
            stubClassName.GetUnicode()
            );
    }

    //
    // Locate the MethodDesc for the stub method
    //
    MethodDesc *pStubMD = NULL;

    {
        PCCOR_SIGNATURE pTargetSig = NULL;
        DWORD pcTargetSig = 0;

        SigTypeContext typeContext; // NO generics supported

        pTargetMD->GetSig(&pTargetSig, &pcTargetSig);

        MetaSig msig(pTargetSig,
                     pcTargetSig,
                     pTargetMD->GetModule(),
                     &typeContext);
        _ASSERTE(msig.HasThis());

        SigBuilder stubSigBuilder;

        //
        // Append calling Convention, NumOfArgs + 1,
        //
        stubSigBuilder.AppendByte(msig.GetCallingConvention() & ~IMAGE_CEE_CS_CALLCONV_HASTHIS);
        stubSigBuilder.AppendData(msig.NumFixedArgs() + 1);

        //
        // Append return type
        //
        SigPointer pReturn = msig.GetReturnProps();
        LPBYTE pReturnTypeBegin = (LPBYTE)pReturn.GetPtr();
        IfFailThrow(pReturn.SkipExactlyOne());
        LPBYTE pReturnTypeEnd = (LPBYTE)pReturn.GetPtr();

        stubSigBuilder.AppendBlob(pReturnTypeBegin, pReturnTypeEnd - pReturnTypeBegin);

        //
        // Append 'this'
        //
        stubSigBuilder.AppendElementType(ELEMENT_TYPE_CLASS);
        stubSigBuilder.AppendToken(pTargetMT->GetCl());

        //
        // Copy rest of the arguments
        //
        if (msig.NextArg() != ELEMENT_TYPE_END)
        {
            SigPointer pFirstArg = msig.GetArgProps();
            LPBYTE pArgBegin = (LPBYTE) pFirstArg.GetPtr();
            LPBYTE pArgEnd = (LPBYTE) pTargetSig + pcTargetSig;

            stubSigBuilder.AppendBlob(pArgBegin, pArgEnd - pArgBegin);
        }

        //
        // Allocate new memory and copy over
        //
        DWORD pcStubSig = 0;
        PCCOR_SIGNATURE pStubSig = (PCCOR_SIGNATURE) stubSigBuilder.GetSignature(&pcStubSig);

        //
        // Find method using name + signature
        //
        StackSString buffer;
        buffer.SetAndConvertToUTF8(methodName);
        LPCUTF8 szMethodNameUTF8 = buffer.GetUTF8();
        pStubMD = MemberLoader::FindMethod(stubClassType.GetMethodTable(),
            szMethodNameUTF8,
            pStubSig,
            pcStubSig,
            pTargetMT->GetModule());

        if (pStubMD == NULL)
        {
            CQuickBytes qbSig;

            PrettyPrintSig(
                pStubSig,
                pcStubSig,
                szMethodNameUTF8,
                &qbSig,
                pTargetMD->GetMDImport(),
                NULL);

            // Unfortunately the PrettyPrintSig doesn't print 'static' when the function is static
            // so we need to append 'static' here. No need to localize
            SString signature(SString::Utf8, (LPCUTF8)"static ");
            signature.AppendUTF8((LPCUTF8) qbSig.Ptr());

            COMPlusThrow(
                kMissingMethodException,
                IDS_EE_INTEROP_STUB_CA_STUB_METHOD_MISSING,
                signature.GetUnicode(),
                stubClassName.GetUnicode()
                );

        }
    }

    //
    // Check the Stub MD
    //

    // Verify that the target interop method can call the stub method

    _ASSERTE(pTargetMD != NULL);

    AccessCheckContext accessContext(pTargetMD, pTargetMT);

    if (!ClassLoader::CanAccess(
            &accessContext,
            pStubClassMT,
            stubClassType.GetAssembly(),
            pStubMD->GetAttrs(),
            pStubMD))
    {
        StackSString interopMethodName(SString::Utf8, pTargetMD->GetName());

        COMPlusThrow(
            kMethodAccessException,
            IDS_EE_INTEROP_STUB_CA_NO_ACCESS_TO_STUB_METHOD,
            interopMethodName.GetUnicode(),
            methodName.GetUnicode()
            );
    }

    // The FindMethod call will make sure that it is static by matching signature.
    // So there is no need to check and throw
    _ASSERTE(pStubMD->IsStatic());

    *ppRetStubMD = pStubMD;

    return S_OK;
}
#endif // FEATURE_COMINTEROP

namespace
{
    //=======================================================================
    // ILStubCreatorHelper
    // The class is used as a helper class in CreateInteropILStub. It mainly
    // puts two methods PInvoke::GetStubMethodDesc and PInvoke::RemoveILStubCacheEntry
    // into a holder. See CreateInteropILStub for more information
    //=======================================================================
    class ILStubCreatorHelper
    {
    public:
        ILStubCreatorHelper(MethodDesc *pTargetMD,
                            PInvokeStubParameters* pParams
                            ) :
            m_pTargetMD(pTargetMD),
            m_pParams(pParams),
            m_pStubMD(NULL),
            m_bILStubCreator(false)
        {
            STANDARD_VM_CONTRACT;
            m_pHashParams = CreateHashBlob(m_pParams, pTargetMD);
        }

        ~ILStubCreatorHelper()
        {
            CONTRACTL
            {
                THROWS;
                GC_TRIGGERS;
                MODE_ANY;
            }
            CONTRACTL_END;

            RemoveILStubCacheEntry();
        }

        inline void GetStubMethodDesc()
        {
            WRAPPER_NO_CONTRACT;

            // The creator flag represents ownership of the associated stub MD and indicates that the
            // stub MD has not been removed from the cache, so the lookup below is guaranteed to return
            // this owned published stub MD.
#ifdef _DEBUG
            MethodDesc* pPreexistingStubMD = m_pStubMD;
            bool createdThePreexistingMD = m_bILStubCreator;
#endif // _DEBUG

            m_pStubMD = ::GetStubMethodDesc(m_pTargetMD, m_pParams, m_pHashParams, &m_amTracker, m_bILStubCreator, m_pStubMD);
            _ASSERTE(!createdThePreexistingMD || (m_bILStubCreator && (m_pStubMD == pPreexistingStubMD)));
        }

        inline void RemoveILStubCacheEntry()
        {
            WRAPPER_NO_CONTRACT;

            if (m_bILStubCreator)
            {
                ::RemoveILStubCacheEntry(m_pParams, m_pHashParams);
                m_bILStubCreator = false;
            }
        }

        inline MethodDesc* GetStubMD()
        {
            LIMITED_METHOD_CONTRACT;
            return m_pStubMD;
        }

        inline void SuppressRelease()
        {
            WRAPPER_NO_CONTRACT;
            m_bILStubCreator = false;
            m_amTracker.SuppressRelease();
        }

    private:
        MethodDesc*                      m_pTargetMD;
        PInvokeStubParameters*           m_pParams;
        NewArrayHolder<ILStubHashBlob> m_pHashParams;
        MethodDesc*                      m_pStubMD;
        AllocMemTracker                  m_amTracker;
        bool                             m_bILStubCreator;     // Only the creator can remove the ILStub from the Cache
    };  //ILStubCreatorHelper

    // The signature in pSigDesc can have stack-local lifetime.
    // We will always copy the signature to a heap-allocated buffer with the required lifetime.
    // See ILStubState::FinalizeStubSignatures.
    // The stub MethodDescs created here are always DynamicMethodDescs.
    MethodDesc* CreateInteropILStub(
                            ILStubState*             pss,
                            StubSigDesc*             pSigDesc,
                            CorNativeLinkType        nlType,
                            CorNativeLinkFlags       nlFlags,
                            CorInfoCallConvExtension unmgdCallConv,
                            int                      nParamTokens,
                            mdParamDef*              pParamTokenArray,
                            int                      iLCIDArg
                            )
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;

            PRECONDITION(CheckPointer(pSigDesc));
        }
        CONTRACTL_END;


        ///////////////////////////////
        //
        // MethodDesc creation
        //
        ///////////////////////////////

        MethodDesc*     pStubMD = NULL;

        Module*         pModule = pSigDesc->m_pModule;
        Module*         pLoaderModule = pSigDesc->m_pLoaderModule;
        MethodDesc*     pTargetMD = pSigDesc->m_pMD;
        MethodTable*    pTargetMT = pSigDesc->m_pMT;
        //
        // pTargetMD may be null in the case of calli pinvoke
        // and vararg pinvoke.
        //

        DWORD dwStubFlags = pss->GetFlags();

        // Struct Marshal Stubs should not go through the interop IL stub path.
        // They are handled separately.
        _ASSERTE(!SF_IsStructMarshalStub(dwStubFlags));

#ifdef FEATURE_COMINTEROP
        //
        // Try to locate predefined IL stub either defined in user code or hardcoded in CLR
        // If there is one, use the pointed method as the stub.
        // Skip pTargetMD == NULL case for reverse interop calls
        //
        if (pTargetMD && SUCCEEDED(FindPredefinedILStubMethod(pTargetMD, dwStubFlags, &pStubMD)))
        {
            // We are about to execute method in pStubMD which could be in another module.
            // Call EnsureActive before make the call
            // This cannot be done during NGEN/PEVerify (in PASSIVE_DOMAIN) so I've moved it here
            pStubMD->EnsureActive();

            return pStubMD;
        }
#endif // FEATURE_COMINTEROP

        // Otherwise, fall back to generating IL stub on-the-fly
        PInvokeStubParameters    params(pSigDesc->m_sig,
                                &pSigDesc->m_typeContext,
                                pModule,
                                pLoaderModule,
                                nlType,
                                nlFlags,
                                unmgdCallConv,
                                dwStubFlags,
                                nParamTokens,
                                pParamTokenArray,
                                iLCIDArg,
                                pSigDesc->m_pMT
                                );

        // The following ILStubCreatorHelper is to recover the status when an
        // exception happens during the generation of the IL stubs. We need to free the
        // memory allocated and restore the ILStubCache.
        //
        // The following block is logically divided into two phases. The first phase is
        // CreateOrGet IL Stub phase which we take a domain level lock. The second phase
        // is IL generation phase which we take a MethodDesc level lock. Taking two locks
        // is mainly designed for performance.
        //
        // ilStubCreatorHelper contains an instance of AllocMemTracker which tracks the
        // allocated memory during the creation of MethodDesc so that we are able to remove
        // them when destructing ILStubCreatorHelper

        // When removing IL Stub from Cache, we have a constraint that only the thread which
        // creates the stub can remove it. Otherwise, any thread hits cache and gets the stub will
        // remove it from cache if OOM occurs

        {
            ILStubCreatorHelper ilStubCreatorHelper(pTargetMD, &params);

            // take the domain level lock
            ListLock* pILStubGenLock = AppDomain::GetCurrentDomain()->GetILStubGenLock();
            ListLockHolder pILStubLock = pILStubGenLock->TakeLock();

            {
                ilStubCreatorHelper.GetStubMethodDesc();
                pStubMD = ilStubCreatorHelper.GetStubMD();

                ///////////////////////////////
                //
                // IL generation
                //
                ///////////////////////////////

                {
                    // take the MethodDesc level locker
                    ListLockEntryHolder pEntry(ListLockEntry::Find(pILStubLock, pStubMD, "il stub gen lock"));

                    // We have the entry lock we need to use, so we can release the global lock.
                    pILStubLock.Free();

                    ListLockEntryLockHolder pEntryLock;
                    {
                        ilStubCreatorHelper.GetStubMethodDesc();

                        if (!pEntryLock.DeadlockAwareAcquire(pEntry))
                        {
                            UNREACHABLE_MSG("unexpected deadlock in IL stub generation!");
                        }

                        if (SF_IsSharedStub(dwStubFlags))
                        {
                            // We need to re-acquire the lock in case we need to get a new pStubMD
                            // in the case that the owner of the shared stub was destroyed.
                            pILStubLock = pILStubGenLock->TakeLock();

                            // Assure that pStubMD we have now has not been destroyed by other threads
                            ilStubCreatorHelper.GetStubMethodDesc();

                            while (pStubMD != ilStubCreatorHelper.GetStubMD())
                            {
                                pStubMD = ilStubCreatorHelper.GetStubMD();

                                pEntry = ListLockEntry::Find(pILStubLock, pStubMD, "il stub gen lock");
                                pEntryLock.Free();

                                // We have the entry lock we need to use, so we can release the global lock.
                                pILStubLock.Free();

                                if (!pEntryLock.DeadlockAwareAcquire(pEntry))
                                {
                                    UNREACHABLE_MSG("unexpected deadlock in IL stub generation!");
                                }

                                pILStubLock = pILStubGenLock->TakeLock();

                                ilStubCreatorHelper.GetStubMethodDesc();
                            }
                        }

                        for (;;)
                        {
                            // We have the entry lock now, we can release the global lock
                            pILStubLock.Free();

                            _ASSERTE(pEntry->HasLock());

                            if (pEntry->m_hrResultCode != S_FALSE)
                            {
                                // We came in to generate the IL but someone
                                // beat us so there's nothing to do
                                break;
                            }

                            ILStubResolver* pResolver = pStubMD->AsDynamicMethodDesc()->GetILStubResolver();

                            CONSISTENCY_CHECK((NULL == pResolver->GetStubMethodDesc()) || (pStubMD == pResolver->GetStubMethodDesc()));

                            if (pResolver->IsILGenerated())
                            {
                                // this stub already has its IL generated
                                break;
                            }

                            //
                            // Check that the stub signature and MethodDesc are compatible.  The JIT
                            // interface functions depend on this.
                            //

                            {
                                SigPointer ptr = pSigDesc->m_sig.CreateSigPointer();

                                uint32_t callConvInfo;
                                IfFailThrow(ptr.GetCallingConvInfo(&callConvInfo));

                                BOOL fSigIsStatic = !(callConvInfo & IMAGE_CEE_CS_CALLCONV_HASTHIS);

                                // CreatePInvokeStubWorker will throw an exception for these cases.
                                BOOL fCanHaveThis = SF_IsDelegateStub(dwStubFlags) || SF_IsCOMStub(dwStubFlags);

                                if (fSigIsStatic || fCanHaveThis)
                                {
                                    CONSISTENCY_CHECK(pStubMD->IsStatic() == (DWORD)fSigIsStatic);
                                }
                            }

                            {
                                ILStubGenHolder sgh(pResolver);

                                pResolver->SetStubMethodDesc(pStubMD);
                                pResolver->SetStubTargetMethodDesc(pTargetMD);

                                if (!pSigDesc->m_typeContext.IsEmpty())
                                {
                                    // For generic calli, we only support blittable types
                                    if (SF_IsCALLIStub(dwStubFlags)
                                        && PInvoke::MarshalingRequired(NULL, pStubMD->GetSigPointer(), pSigDesc->m_pModule, &pSigDesc->m_typeContext))
                                    {
                                        // The stub is created while the calli's caller is jitted, so report
                                        // this when the stub is called instead of failing that compilation.
                                        pss->SetInteropExceptionInfo(kMarshalDirectiveException, IDS_EE_BADMARSHAL_GENERICS_RESTRICTION);
                                    }
                                    // We don't want to support generic varargs, so block it
                                    else if (SF_IsVarArgStub(dwStubFlags))
                                    {
                                        COMPlusThrow(kNotSupportedException, BFA_GENCODE_NOT_BE_VARARG);
                                    }
                                }

                                CreatePInvokeStubWorker(pss,
                                                        pResolver,
                                                        pSigDesc,
                                                        nlType,
                                                        nlFlags,
                                                        unmgdCallConv,
                                                        dwStubFlags,
                                                        pStubMD,
                                                        pParamTokenArray,
                                                        iLCIDArg);

                                // we successfully generated the IL stub
                                sgh.Detach();
                            }

                            pEntry->m_hrResultCode = S_OK;
                            break;
                        }

                        // Link the MethodDesc onto the method table with the lock taken
                        AddMethodDescChunkWithLockTaken(&params, pStubMD);
                    }
                }
            }

            ilStubCreatorHelper.SuppressRelease();
        }

#if defined(TARGET_X86)
        if (SF_IsForwardStub(dwStubFlags) && pTargetMD != NULL && !pTargetMD->IsVarArg())
        {
            // copy the stack arg byte count from the stub MD to the target MD - this number is computed
            // during stub generation and is copied to all target MDs that share the stub
            // (we don't set it for varargs - the number is call site specific)

            WORD cbStackArgSize = pStubMD->AsDynamicMethodDesc()->GetNativeStackArgSize();
            if (pTargetMD->IsPInvoke())
            {
                PInvokeMethodDesc *pTargetNMD = (PInvokeMethodDesc *)pTargetMD;

                pTargetNMD->SetStackArgumentSize(cbStackArgSize, CallConv::GetDefaultUnmanagedCallingConvention());
            }
        }
#endif // defined(TARGET_X86)

        return pStubMD;
    }

}

MethodDesc* PInvoke::CreateCLRToNativeILStub(
                StubSigDesc*             pSigDesc,
                CorNativeLinkType        nlType,
                CorNativeLinkFlags       nlFlags,
                CorInfoCallConvExtension unmgdCallConv,
                DWORD                    dwStubFlags) // PInvokeStubFlags
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(pSigDesc));
    }
    CONTRACTL_END;

    int         iLCIDArg = 0;
    int         numArgs = 0;
    int         numParamTokens = 0;
    mdParamDef* pParamTokenArray = NULL;

    CreatePInvokeStubAccessMetadata(pSigDesc,
                                    unmgdCallConv,
                                    &dwStubFlags,
                                    &iLCIDArg,
                                    &numArgs);

    Module *pModule = pSigDesc->m_pModule;
    numParamTokens = numArgs + 1;
    pParamTokenArray = (mdParamDef*)_alloca(numParamTokens * sizeof(mdParamDef));
    CollateParamTokens(pModule->GetMDImport(), pSigDesc->m_tkMethodDef, numArgs, pParamTokenArray);

    MethodDesc *pMD = pSigDesc->m_pMD;

    NewHolder<ILStubState> pStubState;

#ifdef FEATURE_COMINTEROP
    if (SF_IsCOMStub(dwStubFlags))
    {
        // Forward CLR->COM calls are implemented with transient IL on the CLR->COM method itself
        // (see CLRToCOMCall::CreateCLRToCOMCallMethodIL), so they never create a separate IL stub.
        _ASSERTE(SF_IsReverseStub(dwStubFlags));
        pStubState = new COMToCLR_ILStubState(pModule, pSigDesc->m_sig, &pSigDesc->m_typeContext, dwStubFlags, iLCIDArg, pMD);
    }
    else
#endif
    {
        pStubState = new PInvoke_ILStubState(pModule, pSigDesc->m_sig, &pSigDesc->m_typeContext, dwStubFlags, unmgdCallConv, iLCIDArg, pMD);
    }

    MethodDesc* pStubMD;
    pStubMD = CreateInteropILStub(
                pStubState,
                pSigDesc,
                nlType,
                nlFlags,
                unmgdCallConv,
                numParamTokens,
                pParamTokenArray,
                iLCIDArg);

    return pStubMD;
}

#ifdef FEATURE_COMINTEROP
MethodDesc* PInvoke::CreateFieldAccessILStub(
                PCCOR_SIGNATURE    szMetaSig,
                DWORD              cbMetaSigSize,
                Module*            pModule,
                mdFieldDef         fd,
                DWORD              dwStubFlags, // PInvokeStubFlags
                FieldDesc*         pFD)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(szMetaSig));
        PRECONDITION(CheckPointer(pModule));
        PRECONDITION(CheckPointer(pFD, NULL_OK));
        PRECONDITION(SF_IsFieldGetterStub(dwStubFlags) || SF_IsFieldSetterStub(dwStubFlags));
    }
    CONTRACTL_END;

    int numArgs = (SF_IsFieldSetterStub(dwStubFlags) ? 1 : 0);
    int numParamTokens = numArgs + 1;

    // make sure we capture marshaling metadata
    mdParamDef* pParamTokenArray = (mdParamDef *)_alloca(numParamTokens * sizeof(mdParamDef));
    pParamTokenArray[0] = mdParamDefNil;
    pParamTokenArray[numArgs] = (mdParamDef)fd;

    // fields are never preserve-sig
    dwStubFlags |= PINVOKESTUB_FL_DOHRESULTSWAPPING;

    // convert field signature to getter/setter signature
    SigBuilder sigBuilder;

    sigBuilder.AppendData(IMAGE_CEE_CS_CALLCONV_DEFAULT | IMAGE_CEE_CS_CALLCONV_HASTHIS);
    sigBuilder.AppendData(numArgs);

    if (SF_IsFieldSetterStub(dwStubFlags))
    {
        // managed setter returns void
        sigBuilder.AppendElementType(ELEMENT_TYPE_VOID);
    }

    CONSISTENCY_CHECK(*szMetaSig == IMAGE_CEE_CS_CALLCONV_FIELD);

    sigBuilder.AppendBlob((const PVOID)(szMetaSig + 1), cbMetaSigSize - 1);
    szMetaSig = (PCCOR_SIGNATURE)sigBuilder.GetSignature(&cbMetaSigSize);

    StubSigDesc sigDesc(Signature(szMetaSig, cbMetaSigSize), pModule);

#ifdef _DEBUG
    sigDesc.m_pDebugName = pFD->GetDebugName();
    sigDesc.m_pDebugClassName = pFD->GetEnclosingMethodTable()->GetDebugClassName();
#endif // _DEBUG

    Signature signature(szMetaSig, cbMetaSigSize);
    NewHolder<ILStubState> pStubState{ new COMToCLRFieldAccess_ILStubState(pModule, signature, &sigDesc.m_typeContext, dwStubFlags, pFD) };

    MethodDesc* pStubMD;
    pStubMD = CreateInteropILStub(
                pStubState,
                &sigDesc,
                (CorNativeLinkType)0,
                (CorNativeLinkFlags)0,
                CallConv::GetDefaultUnmanagedCallingConvention(),
                numParamTokens,
                pParamTokenArray,
                -1);

    return pStubMD;
}
#endif // FEATURE_COMINTEROP

#ifndef DACCESS_COMPILE

MethodDesc* PInvoke::CreateLayoutClassMarshalILStub(MethodTable* pMT, MarshalOperation operation)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(pMT));
        PRECONDITION(!pMT->IsValueType());
    }
    CONTRACTL_END;

    // void (ref byte managedData, byte* nativeData, ref CleanupWorkListElement cwl)
    FunctionSigBuilder sigBuilder;

    sigBuilder.SetCallingConv(IMAGE_CEE_CS_CALLCONV_DEFAULT);
    LocalDesc returnType(ELEMENT_TYPE_VOID);
    sigBuilder.SetReturnType(&returnType);

    LocalDesc byteRef(ELEMENT_TYPE_I1);
    byteRef.MakeByRef();
    sigBuilder.NewArg(&byteRef);
    LocalDesc bytePtr(ELEMENT_TYPE_I1);
    bytePtr.MakePointer();
    sigBuilder.NewArg(&bytePtr);

    LocalDesc cleanupWorkList(CoreLibBinder::GetClass(CLASS__CLEANUP_WORK_LIST_ELEMENT));
    cleanupWorkList.MakeByRef();
    sigBuilder.NewArg(&cleanupWorkList);

    DWORD cbMetaSigSize = sigBuilder.GetSigSize();
    AllocMemHolder<BYTE> szMetaSig(pMT->GetLoaderAllocator()->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(cbMetaSigSize)));
    sigBuilder.GetSig(szMetaSig, cbMetaSigSize);

    Signature signature(szMetaSig, cbMetaSigSize);
    SigTypeContext typeContext;

    bool generatedNewStub = false;

    PInvokeStubLinker pLinker{PINVOKESTUB_FL_STRUCT_MARSHAL, pMT->GetModule(), Signature(szMetaSig, cbMetaSigSize), &typeContext, NULL, -1};

    CreateLayoutClassStub(pMT, &pLinker, operation);

    MethodDesc* pStubMD = ILStubCache::CreateAndLinkNewILStubMethodDesc(
        pMT->GetLoaderAllocator(),
        pMT,
        PINVOKESTUB_FL_STRUCT_MARSHAL,
        pMT->GetModule(),
        szMetaSig,
        cbMetaSigSize,
        &typeContext,
        &pLinker
    );

    szMetaSig.SuppressRelease();

    return pStubMD;
}

#endif // DACCESS_COMPILE

MethodDesc* PInvoke::CreateCLRToNativeILStub(PInvokeStaticSigInfo* pSigInfo,
                         DWORD dwStubFlags,
                         MethodDesc* pMD)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(pSigInfo != NULL);
    }
    CONTRACTL_END;

    StubSigDesc sigDesc(pMD, pSigInfo->GetSignature(), pSigInfo->GetModule());

    return CreateCLRToNativeILStub(&sigDesc,
                                    pSigInfo->GetCharSet(),
                                    pSigInfo->GetLinkFlags(),
                                    pSigInfo->GetCallConv(),
                                    pSigInfo->GetStubFlags() | dwStubFlags);
}

namespace
{
    LPVOID PInvokeGetEntryPoint(PInvokeMethodDesc *pMD, NATIVE_LIBRARY_HANDLE hMod)
    {
        // GetProcAddress cannot be called while preemptive GC is disabled.
        // It requires the OS to take the loader lock.
        CONTRACTL
        {
            STANDARD_VM_CHECK;
            PRECONDITION(CheckPointer(pMD));
        }
        CONTRACTL_END;

        return pMD->FindEntryPoint(hMod);
    }

    //---------------------------------------------------------
    // Loads the DLL and finds the procaddress for an PInvoke call.
    //---------------------------------------------------------
    VOID PInvokeLink(PInvokeMethodDesc *pMD)
    {
        CONTRACTL
        {
            STANDARD_VM_CHECK;
            PRECONDITION(CheckPointer(pMD));
        }
        CONTRACTL_END;

        if (pMD->IsClassConstructorTriggeredAtLinkTime())
        {
            pMD->GetMethodTable()->CheckRunClassInitThrowing();
        }

        if (pMD->IsQCall())
        {
            void* pvTarget = (void*)ResolveRuntimeHelperEntrypoint(pMD->GetEntrypointName());
#ifdef _DEBUG
            CONSISTENCY_CHECK_MSGF(pvTarget != nullptr,
                ("%s::%s is not registered in the QCall entrypoint table",
                pMD->m_pszDebugClassName, pMD->m_pszDebugMethodName));
#endif
            pMD->SetPInvokeTarget(pvTarget);
            return;
        }

#ifdef TARGET_WASMARCH
        // CoreLib eager fixups run before CoreLib is active. Resolving a statically
        // linked target does not load a library or execute its initialization code.
        if (!g_fEEStarted && pMD->GetModule()->IsSystem())
        {
            void* pvTarget = const_cast<void*>(PInvokeOverride::GetMethodImpl(pMD->GetLibNameRaw(), pMD->GetEntrypointName()));
            if (pvTarget != nullptr)
            {
                pMD->SetPInvokeTarget(pvTarget);
                return;
            }
        }
#endif // TARGET_WASMARCH

        // Loading unmanaged dlls can trigger dllmains which certainly count as code execution!
        pMD->EnsureActive();

        {
            LPVOID pvTarget = (LPVOID)PInvokeOverride::GetMethodImpl(pMD->GetLibNameRaw(), pMD->GetEntrypointName());
            if (pvTarget != NULL)
            {
                pMD->SetPInvokeTarget(pvTarget);
                return;
            }
        }

        NATIVE_LIBRARY_HANDLE hmod = NativeLibrary::LoadLibraryFromMethodDesc(pMD);
        _ASSERTE(hmod != NULL);

        BOOL fSuccess = FALSE;
        LPVOID pvTarget = PInvokeGetEntryPoint(pMD, hmod);
        if (pvTarget)
        {
            pMD->SetPInvokeTarget(pvTarget);
            fSuccess = TRUE;
        }

        if (!fSuccess)
        {
            StackSString ssLibName(SString::Utf8, pMD->GetLibName());

            WCHAR wszEPName[50];
            LPCSTR szEPName = (LPCSTR)pMD->GetEntrypointName();
            if (minipal_convert_utf8_to_utf16(szEPName, strlen(szEPName) + 1, (CHAR16_T*)wszEPName, ARRAY_SIZE(wszEPName), 0) == 0)
            {
                wszEPName[0] = W('?');
                wszEPName[1] = W('\0');
            }
#ifdef TARGET_UNIX
            COMPlusThrow(kEntryPointNotFoundException, IDS_EE_NDIRECT_GETPROCADDRESS_UNIX, ssLibName.GetUnicode(), wszEPName);
#else
            COMPlusThrow(kEntryPointNotFoundException, IDS_EE_NDIRECT_GETPROCADDRESS_WIN, ssLibName.GetUnicode(), wszEPName);
#endif
        }
    }
}

PCODE PInvoke::GetStubForILStub(MethodDesc* pManagedMD, MethodDesc** ppStubMD, DWORD dwStubFlags)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(pManagedMD));
    }
    CONTRACTL_END;

    CONSISTENCY_CHECK(*ppStubMD == NULL);

    PInvokeStaticSigInfo sigInfo(pManagedMD);
    *ppStubMD = PInvoke::CreateCLRToNativeILStub(&sigInfo, dwStubFlags, pManagedMD);

    return JitILStub(*ppStubMD);
}

void PInvoke::ResolvePInvokeTarget(PInvokeMethodDesc* pNMD)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(pNMD));
    }
    CONTRACTL_END;

    PopulatePInvokeMethodDesc(pNMD);

    if (pNMD->IsEarlyBound())
    {
        pNMD->InitEarlyBoundPInvokeTarget();
    }
    else
    {
        PInvokeLink(pNMD);
    }
}

PCODE JitILStub(MethodDesc* pStubMD)
{
    STANDARD_VM_CONTRACT;

    PCODE pCode = pStubMD->GetNativeCode();

    if (pCode == (PCODE)NULL)
    {
        ///////////////////////////////
        //
        // Code generation
        //
        ///////////////////////////////


        if (pStubMD->IsDynamicMethod())
        {
            //
            // A dynamically generated IL stub
            //

            pCode = pStubMD->PrepareInitialCode();
#if defined(FEATURE_INTERPRETER) && defined(FEATURE_DYNAMIC_CODE_COMPILED)
            // Interpreter-TODO: Figure out how to create the call stub for the IL stub only when it is
            // needed, like we do for the regular methods.
            InterpByteCodeStart *pInterpreterCode = pStubMD->GetInterpreterCode();
            if (pInterpreterCode != NULL)
            {
                CreateNativeToInterpreterCallStub(pInterpreterCode->Method);
            }
#endif // FEATURE_INTERPRETER && FEATURE_DYNAMIC_CODE_COMPILED

            _ASSERTE(pCode == pStubMD->GetNativeCode());
        }
        else
        {
            //
            // A static IL stub that is pointing to a static method in user assembly
            // Compile it and return the native code
            //

            // This returns the stable entry point
            pCode = pStubMD->DoPrestub(NULL);

            _ASSERTE(pCode == pStubMD->GetStableEntryPoint());
        }
    }

    if (!pStubMD->IsDynamicMethod())
    {
        // We need an entry point that can be called multiple times
        pCode = pStubMD->GetMultiCallableAddrOfCode();
    }
    else
    {
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
        MethodDesc::EnsurePortableEntryPointIsCallableFromR2R(pStubMD->GetPortableEntryPoint());
#endif // FEATURE_PORTABLE_ENTRYPOINTS
    }

    return pCode;
}

PCODE GetStubForInteropMethod(MethodDesc* pMD, DWORD dwStubFlags)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;

        PRECONDITION(CheckPointer(pMD));
        PRECONDITION(pMD->IsPInvoke() || pMD->IsEEImpl() || pMD->IsIL());
    }
    CONTRACTL_END;

    PCODE                   pStub = (PCODE)NULL;
    MethodDesc*             pStubMD = NULL;

    if (pMD->IsEEImpl())
    {
        CONSISTENCY_CHECK(pMD->GetMethodTable()->IsDelegate());
        EEImplMethodDesc* pDelegateMD = (EEImplMethodDesc*)pMD;
        pStub = COMDelegate::GetStubForILStub(pDelegateMD, &pStubMD, dwStubFlags);
    }
    else
    if (pMD->IsIL())
    {
        CONSISTENCY_CHECK(SF_IsReverseStub(dwStubFlags));
        pStub = PInvoke::GetStubForILStub(pMD, &pStubMD, dwStubFlags);
    }
    else
    {
        UNREACHABLE_MSG("unexpected MethodDesc type");
    }

    if (pStubMD != NULL
        && pStubMD->IsILStub()
        && pStubMD->AsDynamicMethodDesc()->HasFlags(DynamicMethodDesc::FlagRequiresCOM))
    {
        // the stub uses COM so make sure that it is started
        EnsureComStarted();
    }

    return pStub;
}

VOID PInvokeMethodDesc::SetPInvokeTarget(LPVOID pTarget)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_ANY;

        PRECONDITION(IsPInvoke());
        PRECONDITION(pTarget != NULL);
    }
    CONTRACTL_END;

    m_pPInvokeTarget = pTarget;
}

//==========================================================================
// This function is reached only via PInvokeImportThunk. It's purpose
// is to ensure that the target DLL is fully loaded and ready to run.
//
// This function is called in the following cases:
// - Inlined non-SuppressGCTransition P/Invokes in jitted code at invoke time
//   after we have already transitioned to unmanaged code.
//   As far as the jitted code is concerned, we are in the unmanaged call right now.
//==========================================================================
EXTERN_C void* PInvokeImportWorker(PInvokeMethodDesc* pMD)
{
    PreserveLastErrorHolder preserveLastError;

    STANDARD_VM_CONTRACT;

    INSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME(GetThread()->GetFrame());
    INSTALL_MANAGED_EXCEPTION_DISPATCHER;
    // this function is called by CLR to native assembly stubs which are called by
    // managed code as a result, we need an unwind and continue handler to translate
    // any of our internal exceptions into managed exceptions.
    INSTALL_UNWIND_AND_CONTINUE_HANDLER;

    PInvoke::ResolvePInvokeTarget(pMD);

    UNINSTALL_UNWIND_AND_CONTINUE_HANDLER;
    UNINSTALL_MANAGED_EXCEPTION_DISPATCHER;
    UNINSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME;

    return pMD->GetPInvokeTarget();
}

#ifdef FEATURE_VARARGS
static LocalDesc GetLocalDescForVarArgLoad(TypeHandle th)
{
    STANDARD_VM_CONTRACT;

    if (th.IsTypeDesc())
    {
        return LocalDesc(ELEMENT_TYPE_I);
    }

    MethodTable* pMT = th.AsMethodTable();
    CorElementType elemType = pMT->GetInternalCorElementType();
    if (CorTypeInfo::IsPrimitiveType(elemType) && !pMT->IsEnum())
    {
        return LocalDesc(elemType);
    }

    return LocalDesc(th);
}

extern "C" PCODE QCALLTYPE StubHelpers_CreateVarArgPInvokeStub(
    MethodDesc* pMD,
    TypedByRef* pArgs,
    INT32 numArgs,
    INT32* pCanCache,
    QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    PCODE result = (PCODE)NULL;

    BEGIN_QCALL;

    _ASSERTE(pMD != nullptr && pMD->IsPInvoke() && pMD->IsVarArg());
    _ASSERTE(!pMD->IsAsyncMethod());

    PInvokeMethodDesc* pNMD = static_cast<PInvokeMethodDesc*>(pMD);

    // The managed cache holds raw code and type handles, so it must not retain
    // entries that depend on collectible methods or argument types.
    Module* pLoaderModule = pMD->GetLoaderModule();
    bool isCollectible = pLoaderModule->GetLoaderAllocator()->IsCollectible();
    for (INT32 i = 0; i < numArgs; i++)
    {
        Module* pArgLoaderModule = pArgs[i].type.GetLoaderModule();
        if (pArgLoaderModule->GetLoaderAllocator()->IsCollectible())
        {
            isCollectible = true;
            pLoaderModule = pArgLoaderModule;
        }
    }

    if (isCollectible)
    {
        LoaderAllocator* pStubLoaderAllocator = pLoaderModule->GetLoaderAllocator();
        pStubLoaderAllocator->EnsureReference(pMD->GetLoaderModule()->GetLoaderAllocator());
        for (INT32 i = 0; i < numArgs; i++)
        {
            pStubLoaderAllocator->EnsureReference(pArgs[i].type.GetLoaderModule()->GetLoaderAllocator());
        }
    }

    *pCanCache = isCollectible ? 0 : 1;

    // Expand optional arguments so the marshaler can classify each argument by its actual type.
    SigTypeContext typeContext;
    SigBuilder internalFixedSigBuilder;
    SigPointer origSigPtr = pMD->GetSigPointer();
    origSigPtr.ConvertToInternalSignature(pMD->GetModule(), &typeContext, &internalFixedSigBuilder, /* bSkipCustomModifier */ FALSE);

    DWORD cbInternalFixedSig;
    PCCOR_SIGNATURE pInternalFixedSig = static_cast<PCCOR_SIGNATURE>(internalFixedSigBuilder.GetSignature(&cbInternalFixedSig));
    SigParser sigParser(pInternalFixedSig, cbInternalFixedSig);

    uint32_t callConv;
    IfFailThrow(sigParser.GetCallingConvInfo(&callConv));

    uint32_t numFixedArgs;
    IfFailThrow(sigParser.GetData(&numFixedArgs));

    PCCOR_SIGNATURE pReturnStart = sigParser.GetPtr();
    IfFailThrow(sigParser.SkipExactlyOne());
    for (uint32_t i = 0; i < numFixedArgs; i++)
    {
        IfFailThrow(sigParser.SkipExactlyOne());
    }
    PCCOR_SIGNATURE pFixedArgsEnd = sigParser.GetPtr();

    SigBuilder marshalSigBuilder;
    marshalSigBuilder.AppendByte(IMAGE_CEE_CS_CALLCONV_DEFAULT);
    marshalSigBuilder.AppendData(numFixedArgs + static_cast<uint32_t>(numArgs) + 1);
    marshalSigBuilder.AppendBlob((PVOID)pReturnStart, static_cast<DWORD>(pFixedArgsEnd - pReturnStart));
    for (INT32 i = 0; i < numArgs; i++)
    {
        AppendTypeHandleToSignature(&marshalSigBuilder, pArgs[i].type);
    }
    marshalSigBuilder.AppendElementType(ELEMENT_TYPE_I);

    DWORD cbMarshalSig = 0;
    PCCOR_SIGNATURE pMarshalSig = static_cast<PCCOR_SIGNATURE>(marshalSigBuilder.GetSignature(&cbMarshalSig));

    PInvokeStaticSigInfo sigInfo(pNMD);
    DWORD dwStubFlags = PINVOKESTUB_FL_BESTFIT | PINVOKESTUB_FL_UNMANAGED_CALLI | PINVOKESTUB_FL_CONVSIGASVARARG;
    CorInfoCallConvExtension unmgdCallConv = CorInfoCallConvExtension::C;

    StubSigDesc sigDesc(pNMD, Signature(pMarshalSig, cbMarshalSig), pMD->GetModule(), pLoaderModule);
    MethodDesc* pMarshalStubMD = PInvoke::CreateCLRToNativeILStub(
        &sigDesc,
        sigInfo.GetCharSet(),
        sigInfo.GetLinkFlags(),
        unmgdCallConv,
        dwStubFlags);

    result = JitILStub(pMarshalStubMD);

    END_QCALL;

    return result;
}
#endif // FEATURE_VARARGS

// Build the managed signature of the IL stub that implements an unmanaged CALLI call site.
//
// The stub signature is the call site signature with a managed (default) calling convention
// and an extra trailing native int parameter that carries the unmanaged target. A required
// SecretStubArgument modifier on that parameter tells the JIT to pass it in the secret stub
// register.
//
// The calling convention of the call site is not part of this signature. It does not need to be:
// the IL stub cache keys on it separately through PInvokeStubHashBlob::m_unmgdCallConv and
// PInvokeStubHashBlob::m_StubFlags, so call sites that differ only in calling convention or in
// SuppressGCTransition still get distinct stubs.
//
// A call site with an instance 'this' cannot be described by any unmanaged calling convention and
// is rejected, but the rejection is reported when the stub is called. That requires a stub the JIT
// can call, so the 'this' becomes an explicit leading native int parameter and the stub pops the
// call site correctly.
static void BuildCalliILStubSignature(
    const Signature& calliSignature,
    SigBuilder* pSigBuilder)
{
    STANDARD_VM_CONTRACT;

    SigParser sigParser = calliSignature.CreateSigParser();

    uint32_t callConv;
    IfFailThrow(sigParser.GetCallingConvInfo(&callConv));

    // Only signatures that describe a standalone method signature get here.
    _ASSERTE((callConv & IMAGE_CEE_CS_CALLCONV_GENERIC) == 0);

    bool hasImplicitThis = (callConv & IMAGE_CEE_CS_CALLCONV_HASTHIS) != 0 &&
                           (callConv & IMAGE_CEE_CS_CALLCONV_EXPLICITTHIS) == 0;

    uint32_t numArgs;
    IfFailThrow(sigParser.GetData(&numArgs));

    pSigBuilder->AppendByte(IMAGE_CEE_CS_CALLCONV_DEFAULT);
    pSigBuilder->AppendData(numArgs + (hasImplicitThis ? 2 : 1));

    // The return type, copied verbatim.
    PCCOR_SIGNATURE pRetTypeStart = sigParser.GetPtr();
    IfFailThrow(sigParser.SkipExactlyOne());
    PCCOR_SIGNATURE pRetTypeEnd = sigParser.GetPtr();
    pSigBuilder->AppendBlob((PVOID)pRetTypeStart, (DWORD)(pRetTypeEnd - pRetTypeStart));

    // The instance pointer, if the call site has an implicit 'this', ahead of the declared parameters.
    // For EXPLICITTHIS signatures the this parameter is already part of numArgs, so no extra parameter
    // is added.
    if (hasImplicitThis)
    {
        pSigBuilder->AppendElementType(ELEMENT_TYPE_I);
    }

    // The declared parameters, copied verbatim.
    PCCOR_SIGNATURE pArgsStart = sigParser.GetPtr();
    for (uint32_t i = 0; i < numArgs; i++)
    {
        IfFailThrow(sigParser.SkipExactlyOne());
    }
    PCCOR_SIGNATURE pArgsEnd = sigParser.GetPtr();
    pSigBuilder->AppendBlob((PVOID)pArgsStart, (DWORD)(pArgsEnd - pArgsStart));

    // The unmanaged target is marked so the JIT passes it in the secret stub register.
    AppendSecretStubArgument(pSigBuilder);
}

// A failure detected while classifying an unmanaged CALLI call site. It is reported when the stub
// is called rather than while the caller is being jitted, so it is carried alongside a usable
// calling convention that lets stub creation run to completion.
struct CalliStubDeferredError
{
    RuntimeExceptionKind Kind = kLastException;
    UINT                 ResID = 0;

    bool IsSet() const { LIMITED_METHOD_CONTRACT; return Kind != kLastException; }

    void Set(RuntimeExceptionKind kind, UINT resID)
    {
        LIMITED_METHOD_CONTRACT;
        // Only keep the first one.
        if (!IsSet())
        {
            Kind = kind;
            ResID = resID;
        }
    }
};

// Determines the unmanaged calling convention of an unmanaged CALLI call site and the
// corresponding stub flags. Returns false if the signature does not describe a P/Invoke.
//
// A signature that describes a P/Invoke the runtime cannot express records the failure in
// *pError and still returns a usable calling convention, so that a stub can be created to report
// it when it is called. Only a signature that is not a standalone method signature at all - one
// the stub signature cannot even be built from - throws.
static bool TryGetCalliStubCallConv(
    Module* pModule,
    const Signature& calliSignature,
    CorInfoCallConvExtension* pUnmgdCallConv,
    DWORD* pdwStubFlags,
    CalliStubDeferredError* pError)
{
    STANDARD_VM_CONTRACT;

    SigParser sigParser = calliSignature.CreateSigParser();
    uint32_t rawCallConv;
    IfFailThrow(sigParser.GetCallingConvInfo(&rawCallConv));

    switch (rawCallConv & IMAGE_CEE_CS_CALLCONV_MASK)
    {
        case IMAGE_CEE_CS_CALLCONV_C:
        case IMAGE_CEE_CS_CALLCONV_STDCALL:
        case IMAGE_CEE_CS_CALLCONV_THISCALL:
        case IMAGE_CEE_CS_CALLCONV_FASTCALL:
            *pUnmgdCallConv = (CorInfoCallConvExtension)(rawCallConv & IMAGE_CEE_CS_CALLCONV_MASK);
            break;

        case IMAGE_CEE_CS_CALLCONV_UNMANAGED:
        {
            // The unmanaged calling convention is encoded in modopts.
            CallConvBuilder builder;
            UINT errorResID;
            HRESULT hr = CallConv::TryGetUnmanagedCallingConventionFromModOpt(GetScopeHandle(pModule), calliSignature.GetRawSig(), calliSignature.GetRawSigLen(), &builder, &errorResID);

            CorInfoCallConvExtension unmgdCallConv;
            if (FAILED(hr))
            {
                // Report the failure the same way COMPlusThrowHR(hr, errorResID) would have:
                // the exception kind comes from the HRESULT, not from the parser's failure mode.
                pError->Set(EEException::GetKindFromHR(hr), errorResID);
                unmgdCallConv = CallConv::GetDefaultUnmanagedCallingConvention();
            }
            else
            {
                unmgdCallConv = builder.GetCurrentCallConv();
                if (unmgdCallConv == CallConvBuilder::UnsetValue)
                {
                    unmgdCallConv = CallConv::GetDefaultUnmanagedCallingConvention();
                }

                if (builder.IsCurrentCallConvModSet(CallConvBuilder::CALL_CONV_MOD_SUPPRESSGCTRANSITION))
                {
                    *pdwStubFlags |= PINVOKESTUB_FL_SUPPRESSGCTRANSITION;
                }
            }

            *pUnmgdCallConv = unmgdCallConv;
            break;
        }

        case IMAGE_CEE_CS_CALLCONV_DEFAULT:
        case IMAGE_CEE_CS_CALLCONV_VARARG:
        case IMAGE_CEE_CS_CALLCONV_NATIVEVARARG:
        case IMAGE_CEE_CS_CALLCONV_ASYNC:
            // Managed call sites - including the runtime-internal native-vararg and async
            // conventions used by IL stubs - are not P/Invokes.
            return false;

        default:
            // Not a method signature at all, so no stub signature can be built from it.
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
    }

    if ((rawCallConv & IMAGE_CEE_CS_CALLCONV_GENERIC) != 0)
    {
        // An unmanaged standalone signature is never generic, and its argument count is not where
        // the stub signature builder expects it, so no stub can be built from it either.
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
    }

    // An unmanaged call site carrying an instance 'this' is not expressible as a stub, and the JIT
    // cannot emit it inline either. Reject it the same way a P/Invoke declared on an instance method
    // is rejected - see code:CreatePInvokeStubAccessMetadata. Note that a native member function is
    // expressed as a static signature whose first parameter is the 'this' pointer, so this only
    // rejects signatures that no calling convention can describe.
    if ((rawCallConv & (IMAGE_CEE_CS_CALLCONV_HASTHIS | IMAGE_CEE_CS_CALLCONV_EXPLICITTHIS)) != 0)
    {
        pError->Set(kInvalidProgramException, VLDTR_E_FMD_PINVOKENOTSTATIC);
    }

    // The JIT refuses to emit these inline, and stub creation cannot express them either.
    if (*pUnmgdCallConv == CorInfoCallConvExtension::Managed ||
        *pUnmgdCallConv == CorInfoCallConvExtension::Fastcall ||
        *pUnmgdCallConv == CorInfoCallConvExtension::FastcallMemberFunction)
    {
        pError->Set(kTypeLoadException, IDS_INVALID_PINVOKE_CALLCONV);
    }

    return true;
}

MethodDesc* PInvoke::CreateCalliILStub(
    Module* pModule,
    const Signature& calliSignature,
    const SigTypeContext* pTypeContext,
    bool fMustCreate)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(CheckPointer(pModule));
        PRECONDITION(CheckPointer(pTypeContext));
    }
    CONTRACTL_END;

    DWORD dwStubFlags = PINVOKESTUB_FL_BESTFIT | PINVOKESTUB_FL_UNMANAGED_CALLI;
    CorInfoCallConvExtension unmgdCallConv;
    CalliStubDeferredError deferredError;
    if (!TryGetCalliStubCallConv(pModule, calliSignature, &unmgdCallConv, &dwStubFlags, &deferredError))
        return NULL;

    // The generic context is stripped if the signature does not actually use it. That is
    // required for correctness: built-in runtime marshalling is disallowed for generic
    // signatures, and it also lets the stub be shared across instantiations.
    SigTypeContext typeContext = *pTypeContext;
    Module* pLoaderModule = pModule->GetLoaderModuleForSignature(calliSignature, &typeContext);

    // If no marshaling is needed and nothing is wrong with the call site, let the caller emit the
    // unmanaged call inline unless it explicitly asked for a stub.
    if (!fMustCreate
        && !deferredError.IsSet()
        && !PInvoke::MarshalingRequired(NULL, calliSignature.CreateSigPointer(), pModule, &typeContext))
    {
        return NULL;
    }

    SigBuilder sigBuilder;
    BuildCalliILStubSignature(calliSignature, &sigBuilder);

    DWORD cbStubSig;
    PCCOR_SIGNATURE pStubSig = (PCCOR_SIGNATURE)sigBuilder.GetSignature(&cbStubSig);

    StubSigDesc sigDesc(Signature((PCCOR_SIGNATURE)(BYTE*)pStubSig, cbStubSig), pModule, pLoaderModule);
    sigDesc.InitTypeContext(typeContext.m_classInst, typeContext.m_methodInst);

    int iLCIDArg = 0;
    int numArgs = 0;
    CreatePInvokeStubAccessMetadata(&sigDesc, unmgdCallConv, &dwStubFlags, &iLCIDArg, &numArgs);

    int numParamTokens = numArgs + 1;
    mdParamDef* pParamTokenArray = (mdParamDef*)_alloca(numParamTokens * sizeof(mdParamDef));
    CollateParamTokens(pModule->GetMDImport(), sigDesc.m_tkMethodDef, numArgs, pParamTokenArray);

    PInvoke_ILStubState stubState(pModule, sigDesc.m_sig, &sigDesc.m_typeContext, dwStubFlags, unmgdCallConv, iLCIDArg, NULL);

    if (deferredError.IsSet())
    {
        // The call site cannot be marshaled. Generate a stub whose body throws so that the failure
        // is reported when the call site executes rather than while its caller is jitted.
        stubState.SetInteropExceptionInfo(deferredError.Kind, deferredError.ResID);
    }

    MethodDesc* pStubMD = CreateInteropILStub(
        &stubState,
        &sigDesc,
        nltAnsi,
        nlfNone,
        unmgdCallConv,
        numParamTokens,
        pParamTokenArray,
        iLCIDArg);

    return pStubMD;
}

EXTERN_C void LookupUnmanagedCallersOnlyMethodByName(const char* fullQualifiedTypeName, const char* methodName, MethodDesc** ppMD)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        ENTRY_POINT;
    }
    CONTRACTL_END;

    _ASSERTE(fullQualifiedTypeName != nullptr);
    _ASSERTE(methodName != nullptr);
    _ASSERTE(ppMD != nullptr);

    SString fullQualifiedTypeNameUtf8(SString::Utf8, fullQualifiedTypeName);
    TypeHandle type = TypeName::GetTypeFromAsmQualifiedName(fullQualifiedTypeNameUtf8.GetUnicode(), /*bThrowIfNotFound*/ TRUE);
    _ASSERTE(!type.IsTypeDesc());

    // Iterate the type looking for a method with the given name that has the
    // UnmanagedCallersOnly attribute.
    MethodTable* pMT = type.GetMethodTable();
    MethodTable::MethodIterator it(pMT);
    it.MoveToEnd();
    for (; it.IsValid(); it.Prev())
    {
        MethodDesc* pMD = it.GetMethodDesc();
        if (strcmp(pMD->GetNameOnNonArrayClass(), methodName) == 0
            && pMD->HasUnmanagedCallersOnlyAttribute())
        {
            *ppMD = pMD;
            return;
        }
    }

    // Fallback if no UCO match found.
    *ppMD = MemberLoader::FindMethodByName(pMT, methodName);
}

namespace
{
    //-------------------------------------------------------------------------------------
    // Return the copy ctor for a VC class (if any exists)
    //-------------------------------------------------------------------------------------
    void FindCopyConstructor(Module *pModule, MethodTable *pMT, MethodDesc **pMDOut)
    {
        STANDARD_VM_CONTRACT;

        *pMDOut = NULL;

        HRESULT     hr;
        mdMethodDef tk;
        mdTypeDef cl = pMT->GetCl();
        TypeHandle th = TypeHandle(pMT);
        SigTypeContext typeContext(th);

        IMDInternalImport *pInternalImport = pModule->GetMDImport();
        MDEnumHolder      hEnumMethod(pInternalImport);

        //
        // First try for the new syntax: <MarshalCopy>
        //
        IfFailThrow(pInternalImport->EnumInit(mdtMethodDef, cl, &hEnumMethod));

        while (pInternalImport->EnumNext(&hEnumMethod, &tk))
        {
            _ASSERTE(TypeFromToken(tk) == mdtMethodDef);
            DWORD dwMemberAttrs;
            IfFailThrow(pInternalImport->GetMethodDefProps(tk, &dwMemberAttrs));

            if (IsMdSpecialName(dwMemberAttrs))
            {
                ULONG cSig;
                PCCOR_SIGNATURE pSig;
                LPCSTR pName;
                IfFailThrow(pInternalImport->GetNameAndSigOfMethodDef(tk, &pSig, &cSig, &pName));

                const char *pBaseName = "<MarshalCopy>";
                int ncBaseName = (int)strlen(pBaseName);
                int nc = (int)strlen(pName);
                if (nc >= ncBaseName && 0 == strcmp(pName + nc - ncBaseName, pBaseName))
                {
                    MetaSig msig(pSig, cSig, pModule, &typeContext);

                    // Looking for the prototype   void <MarshalCopy>(Ptr VC, Ptr VC);
                    if (msig.NumFixedArgs() == 2)
                    {
                        if (msig.GetReturnType() == ELEMENT_TYPE_VOID)
                        {
                            if (msig.NextArg() == ELEMENT_TYPE_PTR)
                            {
                                SigPointer sp1 = msig.GetArgProps();
                                IfFailThrow(sp1.GetElemType(NULL));
                                CorElementType eType;
                                IfFailThrow(sp1.GetElemType(&eType));
                                if (eType == ELEMENT_TYPE_VALUETYPE)
                                {
                                    mdToken tk1;
                                    IfFailThrow(sp1.GetToken(&tk1));
                                    hr = CompareTypeTokensNT(tk1, cl, pModule, pModule);
                                    if (FAILED(hr))
                                    {
                                        pInternalImport->EnumClose(&hEnumMethod);
                                        ThrowHR(hr);
                                    }

                                    if (hr == S_OK)
                                    {
                                        if (msig.NextArg() == ELEMENT_TYPE_PTR)
                                        {
                                            SigPointer sp2 = msig.GetArgProps();
                                            IfFailThrow(sp2.GetElemType(NULL));
                                            IfFailThrow(sp2.GetElemType(&eType));
                                            if (eType == ELEMENT_TYPE_VALUETYPE)
                                            {
                                                mdToken tk2;
                                                IfFailThrow(sp2.GetToken(&tk2));

                                                hr = (tk2 == tk1) ? S_OK : CompareTypeTokensNT(tk2, cl, pModule, pModule);
                                                if (hr == S_OK)
                                                {
                                                    *pMDOut = pModule->LookupMethodDef(tk);
                                                    return;
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        //
        // Next try the old syntax: global .__ctor
        //
        IfFailThrow(pInternalImport->EnumGlobalFunctionsInit(&hEnumMethod));

        while (pInternalImport->EnumNext(&hEnumMethod, &tk))
        {
            _ASSERTE(TypeFromToken(tk) == mdtMethodDef);
            DWORD dwMemberAttrs;
            IfFailThrow(pInternalImport->GetMethodDefProps(tk, &dwMemberAttrs));

            if (IsMdSpecialName(dwMemberAttrs))
            {
                ULONG cSig;
                PCCOR_SIGNATURE pSig;
                LPCSTR pName;
                IfFailThrow(pInternalImport->GetNameAndSigOfMethodDef(tk, &pSig, &cSig, &pName));

                const char *pBaseName = ".__ctor";
                int ncBaseName = (int)strlen(pBaseName);
                int nc = (int)strlen(pName);
                if (nc >= ncBaseName && 0 == strcmp(pName + nc - ncBaseName, pBaseName))
                {

                    MetaSig msig(pSig, cSig, pModule, &typeContext);

                    // Looking for the prototype   Ptr VC __ctor(Ptr VC, ByRef VC);
                    if (msig.NumFixedArgs() == 2)
                    {
                        if (msig.GetReturnType() == ELEMENT_TYPE_PTR)
                        {
                            SigPointer spret = msig.GetReturnProps();
                            IfFailThrow(spret.GetElemType(NULL));
                            CorElementType eType;
                            IfFailThrow(spret.GetElemType(&eType));
                            if (eType == ELEMENT_TYPE_VALUETYPE)
                            {
                                mdToken tk0;
                                IfFailThrow(spret.GetToken(&tk0));
                                hr = CompareTypeTokensNT(tk0, cl, pModule, pModule);
                                if (FAILED(hr))
                                {
                                    pInternalImport->EnumClose(&hEnumMethod);
                                    ThrowHR(hr);
                                }

                                if (hr == S_OK)
                                {
                                    if (msig.NextArg() == ELEMENT_TYPE_PTR)
                                    {
                                        SigPointer sp1 = msig.GetArgProps();
                                        IfFailThrow(sp1.GetElemType(NULL));
                                        IfFailThrow(sp1.GetElemType(&eType));
                                        if (eType == ELEMENT_TYPE_VALUETYPE)
                                        {
                                            mdToken tk1;
                                            IfFailThrow(sp1.GetToken(&tk1));
                                            hr = (tk1 == tk0) ? S_OK : CompareTypeTokensNT(tk1, cl, pModule, pModule);
                                            if (FAILED(hr))
                                            {
                                                pInternalImport->EnumClose(&hEnumMethod);
                                                ThrowHR(hr);
                                            }

                                            if (hr == S_OK)
                                            {
                                                if (msig.NextArg() == ELEMENT_TYPE_PTR &&
                                                    msig.GetArgProps().HasCustomModifier(pModule, "Microsoft.VisualC.IsCXXReferenceModifier", ELEMENT_TYPE_CMOD_OPT))
                                                {
                                                    SigPointer sp2 = msig.GetArgProps();
                                                    IfFailThrow(sp2.GetElemType(NULL));
                                                    IfFailThrow(sp2.GetElemType(&eType));
                                                    if (eType == ELEMENT_TYPE_VALUETYPE)
                                                    {
                                                        mdToken tk2;
                                                        IfFailThrow(sp2.GetToken(&tk2));

                                                        hr = (tk2 == tk0) ? S_OK : CompareTypeTokensNT(tk2, cl, pModule, pModule);
                                                        if (hr == S_OK)
                                                        {
                                                            *pMDOut = pModule->LookupMethodDef(tk);
                                                            return;
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    //-------------------------------------------------------------------------------------
    // Return the destructor for a VC class (if any exists)
    //-------------------------------------------------------------------------------------
    void FindDestructor(Module *pModule, MethodTable *pMT, MethodDesc **pMDOut)
    {
        STANDARD_VM_CONTRACT;

        *pMDOut = NULL;

        HRESULT     hr;
        mdMethodDef tk;
        mdTypeDef cl = pMT->GetCl();
        TypeHandle th = TypeHandle(pMT);
        SigTypeContext typeContext(th);

        IMDInternalImport *pInternalImport = pModule->GetMDImport();
        MDEnumHolder       hEnumMethod(pInternalImport);

        //
        // First try for the new syntax: <MarshalDestroy>
        //
        IfFailThrow(pInternalImport->EnumInit(mdtMethodDef, cl, &hEnumMethod));

        while (pInternalImport->EnumNext(&hEnumMethod, &tk))
        {
            _ASSERTE(TypeFromToken(tk) == mdtMethodDef);
            DWORD dwMemberAttrs;
            IfFailThrow(pInternalImport->GetMethodDefProps(tk, &dwMemberAttrs));

            if (IsMdSpecialName(dwMemberAttrs))
            {
                ULONG cSig;
                PCCOR_SIGNATURE pSig;
                LPCSTR pName;
                IfFailThrow(pInternalImport->GetNameAndSigOfMethodDef(tk, &pSig, &cSig, &pName));

                const char *pBaseName = "<MarshalDestroy>";
                int ncBaseName = (int)strlen(pBaseName);
                int nc = (int)strlen(pName);
                if (nc >= ncBaseName && 0 == strcmp(pName + nc - ncBaseName, pBaseName))
                {
                    MetaSig msig(pSig, cSig, pModule, &typeContext);

                    // Looking for the prototype   void <MarshalDestroy>(Ptr VC);
                    if (msig.NumFixedArgs() == 1)
                    {
                        if (msig.GetReturnType() == ELEMENT_TYPE_VOID)
                        {
                            if (msig.NextArg() == ELEMENT_TYPE_PTR)
                            {
                                SigPointer sp1 = msig.GetArgProps();
                                IfFailThrow(sp1.GetElemType(NULL));
                                CorElementType eType;
                                IfFailThrow(sp1.GetElemType(&eType));
                                if (eType == ELEMENT_TYPE_VALUETYPE)
                                {
                                    mdToken tk1;
                                    IfFailThrow(sp1.GetToken(&tk1));

                                    hr = CompareTypeTokensNT(tk1, cl, pModule, pModule);
                                    IfFailThrow(hr);

                                    if (hr == S_OK)
                                    {
                                        *pMDOut = pModule->LookupMethodDef(tk);
                                        return;
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }


        //
        // Next try the old syntax: global .__dtor
        //
        IfFailThrow(pInternalImport->EnumGlobalFunctionsInit(&hEnumMethod));

        while (pInternalImport->EnumNext(&hEnumMethod, &tk))
        {
            _ASSERTE(TypeFromToken(tk) == mdtMethodDef);
            ULONG cSig;
            PCCOR_SIGNATURE pSig;
            LPCSTR pName;
            IfFailThrow(pInternalImport->GetNameAndSigOfMethodDef(tk, &pSig, &cSig, &pName));

            const char *pBaseName = ".__dtor";
            int ncBaseName = (int)strlen(pBaseName);
            int nc = (int)strlen(pName);
            if (nc >= ncBaseName && 0 == strcmp(pName + nc - ncBaseName, pBaseName))
            {
                MetaSig msig(pSig, cSig, pModule, &typeContext);

                // Looking for the prototype   void __dtor(Ptr VC);
                if (msig.NumFixedArgs() == 1)
                {
                    if (msig.GetReturnType() == ELEMENT_TYPE_VOID)
                    {
                        if (msig.NextArg() == ELEMENT_TYPE_PTR)
                        {
                            SigPointer sp1 = msig.GetArgProps();
                            IfFailThrow(sp1.GetElemType(NULL));
                            CorElementType eType;
                            IfFailThrow(sp1.GetElemType(&eType));
                            if (eType == ELEMENT_TYPE_VALUETYPE)
                            {
                                mdToken tk1;
                                IfFailThrow(sp1.GetToken(&tk1));
                                hr = CompareTypeTokensNT(tk1, cl, pModule, pModule);
                                if (FAILED(hr))
                                {
                                    pInternalImport->EnumClose(&hEnumMethod);
                                    ThrowHR(hr);
                                }

                                if (hr == S_OK)
                                {
                                    *pMDOut = pModule->LookupMethodDef(tk);
                                    return;
                                }
                            }
                        }
                    }
                }
            }
        }
    }
}

bool GenerateCopyConstructorHelper(MethodDesc* ftn, DynamicResolver** ppResolver, COR_ILMETHOD_DECODER** ppHeader)
{
    STANDARD_VM_CONTRACT;
    _ASSERTE(ftn != NULL);
    _ASSERTE(ppResolver != NULL);
    _ASSERTE(ppHeader != NULL);

    _ASSERTE(ftn->HasMethodInstantiation());
    Instantiation inst = ftn->GetMethodInstantiation();

    _ASSERTE(inst.GetNumArgs() == 1);
    TypeHandle type = inst[0];

    if (!type.IsValueType())
        return false;

    MethodTable * pMT = type.AsMethodTable();

    MethodDesc* pCopyCtor = nullptr;
    FindCopyConstructor(pMT->GetModule(), pMT, &pCopyCtor);

    MethodDesc* pDestructor = nullptr;
    FindDestructor(pMT->GetModule(), pMT, &pDestructor);

    NewHolder<ILStubResolver> ilResolver{ new ILStubResolver() };
    ilResolver->SetStubMethodDesc(ftn);

    SigTypeContext genericContext;
    SigTypeContext::InitTypeContext(ftn, &genericContext);

    ILStubLinker sl(
        ftn->GetModule(),
        ftn->GetSignature(),
        &genericContext,
        ftn,
        ILSTUB_LINKER_FLAG_NONE);

    ILCodeStream* pCode = sl.NewCodeStream(ILStubLinker::kDispatch);

    pCode->EmitLDARG(0);
    pCode->EmitLDARG(1);
    if (pCopyCtor != nullptr)
    {
        pCode->EmitCALL(pCode->GetToken(pCopyCtor), 2, 0);
    }
    else
    {
        pCode->EmitLDC_I4(type.GetSize());
        pCode->EmitCPBLK();
    }

    if (pDestructor != nullptr)
    {
        pCode->EmitLDARG(1);
        pCode->EmitCALL(pCode->GetToken(pDestructor), 1, 0);
    }

    pCode->EmitRET();

    // Generate all IL associated data for JIT
    *ppHeader = ilResolver->FinalizeILStub(&sl);
    *ppResolver = ilResolver.Detach();
    return true;
}

#endif // #ifndef DACCESS_COMPILE
