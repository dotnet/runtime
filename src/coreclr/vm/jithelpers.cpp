// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#include "common.h"
#include "jitinterface.h"
#include "codeman.h"
#include "method.hpp"
#include "class.h"
#include "object.h"
#include "field.h"
#include "stublink.h"
#include "virtualcallstub.h"
#include "corjit.h"
#include "eeconfig.h"
#include "excep.h"
#include "log.h"
#include "excep.h"
#include "float.h"      // for isnan
#include "dbginterface.h"
#include "dllimport.h"
#include "gcheaputilities.h"
#include "comdelegate.h"
#include "corprof.h"
#include "eeprofinterfaces.h"
#include "dynamicinterfacecastable.h"
#include "comsynchronizable.h"
#include "comutilnative.h"

#ifndef TARGET_UNIX
// Included for referencing __report_gsfailure
#include "process.h"
#endif // !TARGET_UNIX

#ifdef PROFILING_SUPPORTED
#include "proftoeeinterfaceimpl.h"
#endif
#include "ecall.h"
#include "generics.h"
#include "typestring.h"
#include "typedesc.h"
#include "genericdict.h"
#include "array.h"
#include "debuginfostore.h"
#include "safemath.h"
#ifdef FEATURE_MULTITHREADING
#include "threadstatics.h"
#endif // FEATURE_MULTITHREADING

#ifdef HAVE_GCCOVER
#include "gccover.h"
#endif // HAVE_GCCOVER

#include "runtimehandles.h"
#include "castcache.h"
#include "onstackreplacement.h"
#include "pgo.h"
#include "pgo_formatprocessing.h"
#include "patchpointinfo.h"

#include "exinfo.h"
#include "exkind.h"
#include "arraynative.inl"

using std::isfinite;
using std::isnan;

//========================================================================
//
// This file contains implementation of all JIT helpers. The helpers are
// divided into following categories:
//
//      STATIC FIELD HELPERS
//      CASTING HELPERS
//      ALLOCATION HELPERS
//      STRING HELPERS
//      ARRAY HELPERS
//      VALUETYPE/BYREF HELPERS
//      GENERICS HELPERS
//      EXCEPTION HELPERS
//      DEBUGGER/PROFILER HELPERS
//      GC HELPERS
//      INTEROP HELPERS
//
//========================================================================

//========================================================================
//
//      STATIC FIELD HELPERS
//
//========================================================================

// Helper for the managed InitClass implementations
extern "C" void QCALLTYPE InitClassHelper(MethodTable* pMT, QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;
    BEGIN_QCALL;

    _ASSERTE(pMT->IsFullyLoaded());
    pMT->EnsureInstanceActive();
    pMT->CheckRunClassInitThrowing();
    END_QCALL;
}

#include <optsmallperfcritical.h>

// No constructor version of JIT_GetSharedNonGCStaticBase.  Does not check if class has
// been initialized.
FCIMPL1(void*, JIT_GetNonGCStaticBaseNoCtor_Portable, MethodTable* pMT)
{
    FCALL_CONTRACT;

    return pMT->GetDynamicStaticsInfo()->GetNonGCStaticsPointerAssumeIsInited();
}
FCIMPLEND

// No constructor version of JIT_GetSharedNonGCStaticBase.  Does not check if class has
// been initialized.
FCIMPL1(void*, JIT_GetDynamicNonGCStaticBaseNoCtor_Portable, DynamicStaticsInfo* pDynamicStaticsInfo)
{
    FCALL_CONTRACT;

    return pDynamicStaticsInfo->GetNonGCStaticsPointerAssumeIsInited();
}
FCIMPLEND

// No constructor version of JIT_GetSharedGCStaticBase.  Does not check if class has been
// initialized.
FCIMPL1(void*, JIT_GetGCStaticBaseNoCtor_Portable, MethodTable* pMT)
{
    FCALL_CONTRACT;

    return pMT->GetDynamicStaticsInfo()->GetGCStaticsPointerAssumeIsInited();
}
FCIMPLEND

// No constructor version of JIT_GetSharedGCStaticBase.  Does not check if class has been
// initialized.
FCIMPL1(void*, JIT_GetDynamicGCStaticBaseNoCtor_Portable, DynamicStaticsInfo* pDynamicStaticsInfo)
{
    FCALL_CONTRACT;

    return pDynamicStaticsInfo->GetGCStaticsPointerAssumeIsInited();
}
FCIMPLEND

#include <optdefault.h>

//========================================================================
//
//      THREAD STATIC FIELD HELPERS
//
//========================================================================

#ifdef FEATURE_MULTITHREADING
// Using compiler specific thread local storage directives due to linkage issues.
#ifdef _MSC_VER
__declspec(selectany)
#endif // _MSC_VER
PLATFORM_THREAD_LOCAL ThreadLocalData t_ThreadStatics;

extern "C" void QCALLTYPE GetThreadStaticsByMethodTable(QCall::ByteRefOnStack refHandle, MethodTable* pMT, BOOL gcStatic, QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    BEGIN_QCALL;

    pMT->CheckRunClassInitThrowing();

    GCX_COOP();
    if (gcStatic)
    {
        refHandle.Set(pMT->GetGCThreadStaticsBasePointer());
    }
    else
    {
        refHandle.Set(pMT->GetNonGCThreadStaticsBasePointer());
    }

    END_QCALL;
}

extern "C" void QCALLTYPE GetThreadStaticsByIndex(QCall::ByteRefOnStack refHandle, uint32_t staticBlockIndex, BOOL gcStatic, QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    BEGIN_QCALL;

    TLSIndex tlsIndex(staticBlockIndex);
    // Check if the class constructor needs to be run
    MethodTable *pMT = LookupMethodTableForThreadStaticKnownToBeAllocated(tlsIndex);
    pMT->CheckRunClassInitThrowing();

    GCX_COOP();
    if (gcStatic)
    {
        refHandle.Set(pMT->GetGCThreadStaticsBasePointer());
    }
    else
    {
        refHandle.Set(pMT->GetNonGCThreadStaticsBasePointer());
    }

    END_QCALL;
}

// *** This helper corresponds CORINFO_HELP_GETSHARED_NONGCTHREADSTATIC_BASE_NOCTOR_OPTIMIZED2.
FCDECL1(void*, JIT_GetNonGCThreadStaticBaseOptimized2, UINT32 staticBlockIndex);
FCIMPL1(void*, JIT_GetNonGCThreadStaticBaseOptimized2, UINT32 staticBlockIndex)
{
    FCALL_CONTRACT;

    return ((BYTE*)&t_ThreadStatics) + staticBlockIndex;
}
FCIMPLEND

// *** This helper corresponds CORINFO_HELP_GETDIRECTONTHREADLOCALDATA_NONGCTHREADSTATIC_BASE.
// Returns the address of the pThread field within thread-local storage, which serves as the storage
// location for the DirectOnThreadLocalData.pNativeThread thread static field. Adjust the value by
// OFFSETOF__CORINFO_Array__data, since all thread static bases are returned as relative to the start of an
// array object.
FCDECL0(void*, JIT_GetDirectOnThreadLocalDataNonGCThreadStaticBase);
FCIMPL0(void*, JIT_GetDirectOnThreadLocalDataNonGCThreadStaticBase)
{
    FCALL_CONTRACT;

    return (void*)((uint8_t*)&(((ThreadLocalData*)&t_ThreadStatics)->pThread) - OFFSETOF__CORINFO_Array__data);
}
FCIMPLEND
#endif // FEATURE_MULTITHREADING

#include <optdefault.h>

#ifdef FEATURE_IJW
FCIMPL1(void*, JIT_GetStaticFieldAddr_Tls, FieldDesc* pField)
{
    FCALL_CONTRACT;

    _ASSERTE(pField->IsStatic() && pField->IsRVA());

    Module* pModule = pField->GetModule();
    DWORD fieldRva = pField->GetOffset();
    _ASSERTE(pModule->IsRvaFieldTls(fieldRva));

    uint8_t** pTlsArray = static_cast<uint8_t**>(NtCurrentTeb()->ThreadLocalStoragePointer);
    return pTlsArray[pModule->GetTlsIndex()] + pModule->GetFieldTlsOffset(fieldRva);
}
FCIMPLEND
#endif // FEATURE_IJW

//========================================================================
//
//      CASTING HELPERS
//
//========================================================================

static BOOL ObjIsInstanceOfCore(Object *pObject, TypeHandle toTypeHnd, BOOL throwCastException)
{
    CONTRACTL {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
        PRECONDITION(CheckPointer(pObject));
    } CONTRACTL_END;

    BOOL fCast = FALSE;
    MethodTable* pMT = pObject->GetMethodTable();

    OBJECTREF obj = ObjectToOBJECTREF(pObject);
    GCPROTECT_BEGIN(obj);

    // we check nullable case first because it is not cacheable.
    // object castability and type castability disagree on T --> Nullable<T>,
    // so we can't put this in the cache
    if (Nullable::IsNullableForType(toTypeHnd, pMT))
    {
        // allow an object of type T to be cast to Nullable<T> (they have the same representation)
        fCast = TRUE;
    }
    else if (toTypeHnd.IsTypeDesc())
    {
        CastCache::TryAddToCache(pMT, toTypeHnd, FALSE);
        fCast = FALSE;
    }
    else if (pMT->CanCastTo(toTypeHnd.AsMethodTable(), /* pVisited */ NULL))
    {
        fCast = TRUE;
    }
    else if (toTypeHnd.IsInterface())
    {
#ifdef FEATURE_COMINTEROP
        // If we are casting a COM object from interface then we need to do a check to see
        // if it implements the interface.
        if (pMT->IsComObjectType())
        {
            fCast = ComObject::SupportsInterface(obj, toTypeHnd.AsMethodTable());
        }
        else
#endif // FEATURE_COMINTEROP
        if (pMT->IsIDynamicInterfaceCastable())
        {
            fCast = DynamicInterfaceCastable::IsInstanceOf(&obj, toTypeHnd, throwCastException);
        }
    }

    if (!fCast && throwCastException)
    {
        COMPlusThrowInvalidCastException(&obj, toTypeHnd);
    }

    GCPROTECT_END(); // obj

    return(fCast);
}

BOOL ObjIsInstanceOf(Object* pObject, TypeHandle toTypeHnd, BOOL throwCastException)
{
    CONTRACTL{
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
        PRECONDITION(CheckPointer(pObject));
    } CONTRACTL_END;

    MethodTable* pMT = pObject->GetMethodTable();
    TypeHandle::CastResult result = CastCache::TryGetFromCache(pMT, toTypeHnd);

    if (result == TypeHandle::CanCast ||
        (result == TypeHandle::CannotCast && !throwCastException))
    {
        return (BOOL)result;
    }

    return ObjIsInstanceOfCore(pObject, toTypeHnd, throwCastException);
}

extern "C" BOOL QCALLTYPE IsInstanceOf_NoCacheLookup(EnregisteredTypeHandle type, BOOL throwCastException, QCall::ObjectHandleOnStack objOnStack, QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    BOOL result = FALSE;

    BEGIN_QCALL;

    GCX_COOP();

    result = ObjIsInstanceOfCore(OBJECTREFToObject(objOnStack.Get()), TypeHandle::FromPtr(type), throwCastException);

    END_QCALL;

    return result;
}

//========================================================================
//
//      VALUETYPE/BYREF HELPERS
//
//========================================================================
/*************************************************************/
FCDECL2(BOOL, JIT_IsInstanceOfException, EnregisteredTypeHandle type, Object* obj);
FCIMPL2(BOOL, JIT_IsInstanceOfException, EnregisteredTypeHandle type, Object* obj)
{
    FCALL_CONTRACT;
    return ExceptionIsOfRightType(TypeHandle::FromPtr(type), obj->GetTypeHandle());
}
FCIMPLEND

extern "C" void QCALLTYPE ThrowInvalidCastException(EnregisteredTypeHandle pSourceType, EnregisteredTypeHandle pTargetType, QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    BEGIN_QCALL;

    COMPlusThrowInvalidCastException(TypeHandle::FromPtr(pSourceType), TypeHandle::FromPtr(pTargetType));

    END_QCALL;
}

//========================================================================
//
//      GENERICS HELPERS
//
//========================================================================

DictionaryEntry GenericHandleWorkerCore(MethodDesc * pMD, MethodTable * pMT, LPVOID signature, DWORD dictionaryIndexAndSlot, Module* pModule)
{
    STANDARD_VM_CONTRACT;

    DictionaryEntry result = NULL;

    _ASSERTE(pMT != NULL || pMD != NULL);
    _ASSERTE(pMT == NULL || pMD == NULL);

    uint32_t dictionaryIndex = 0;
    MethodTable * pDeclaringMT = NULL;

    if (pMT != NULL)
    {
        if (pModule != NULL)
        {
#ifdef _DEBUG
            // Only in R2R mode are the module, dictionary index and dictionary slot provided as an input
            _ASSERTE(dictionaryIndexAndSlot != (DWORD)-1);
#ifdef TARGET_WASMARCH
            // On wasm, R2R code lives in the function table and data in linear memory, so
            // FindReadyToRunModule (a code-range lookup) can't resolve the signature's data address.
            // Check that the signature lies within pModule's R2R image bounds instead.
            ReadyToRunInfo * pR2RInfo = pModule->GetReadyToRunInfo();
            TADDR sigAddr = dac_cast<TADDR>(signature);
            TADDR imageBase = dac_cast<TADDR>(pR2RInfo->GetImage()->GetBase());
            _ASSERT(sigAddr >= imageBase && sigAddr < imageBase + pR2RInfo->GetImage()->GetVirtualSize());
#else
            _ASSERT(ReadyToRunInfo::IsNativeImageSharedBy(pModule, ExecutionManager::FindReadyToRunModule(dac_cast<TADDR>(signature))));
#endif
#endif
            dictionaryIndex = (dictionaryIndexAndSlot >> 16);
        }
        else
        {
            SigPointer ptr((PCCOR_SIGNATURE)signature);

            uint32_t kind; // DictionaryEntryKind
            IfFailThrow(ptr.GetData(&kind));

            // We need to normalize the class passed in (if any) for reliability purposes. That's because preparation of a code region that
            // contains these handle lookups depends on being able to predict exactly which lookups are required (so we can pre-cache the
            // answers and remove any possibility of failure at runtime). This is hard to do if the lookup (in this case the lookup of the
            // dictionary overflow cache) is keyed off the somewhat arbitrary type of the instance on which the call is made (we'd need to
            // prepare for every possible derived type of the type containing the method). So instead we have to locate the exactly
            // instantiated (non-shared) super-type of the class passed in.

            _ASSERTE(dictionaryIndexAndSlot == (DWORD)-1);
            IfFailThrow(ptr.GetData(&dictionaryIndex));
        }

        pDeclaringMT = pMT;
        while (true)
        {
            MethodTable * pParentMT = pDeclaringMT->GetParentMethodTable();
            if (pParentMT->GetNumDicts() <= dictionaryIndex)
                break;
            pDeclaringMT = pParentMT;
        }
    }

    DictionaryEntry * pSlot;
    result = Dictionary::PopulateEntry(pMD, pDeclaringMT, signature, &pSlot, dictionaryIndexAndSlot, pModule);

    if (pMT != NULL && pDeclaringMT != pMT)
    {
        // If the dictionary on the base type got expanded, update the current type's base type dictionary
        // pointer to use the new one on the base type.

        Dictionary* pMTDictionary = pMT->GetPerInstInfo()[dictionaryIndex];
        Dictionary* pDeclaringMTDictionary = pDeclaringMT->GetPerInstInfo()[dictionaryIndex];
        if (pMTDictionary != pDeclaringMTDictionary)
        {
            TypeHandle** pPerInstInfo = (TypeHandle**)pMT->GetPerInstInfo();
            InterlockedExchangeT(pPerInstInfo + dictionaryIndex, (TypeHandle*)pDeclaringMTDictionary);
        }
    }

    return result;
}

extern "C" void* QCALLTYPE GenericHandleWorker(MethodDesc * pMD, MethodTable * pMT, LPVOID signature, DWORD dictionaryIndexAndSlot, Module* pModule, QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    void* result = NULL;

    BEGIN_QCALL;

    result = GenericHandleWorkerCore(pMD, pMT, signature, dictionaryIndexAndSlot, pModule);

    END_QCALL;

    return result;
} // GenericHandleWorker

FieldDesc* g_pVirtualFunctionPointerCache;

void FlushGenericCache(PTR_GenericCacheStruct genericCache)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    int32_t lastSize = genericCache->CacheElementCount();
    if (lastSize < genericCache->GetInitialCacheSize())
    {
        lastSize = genericCache->GetInitialCacheSize();
    }

    // store the last size to use when creating a new table
    // it is just a hint, not needed for correctness, so no synchronization
    // with the writing of the table
    genericCache->SetLastFlushSize(lastSize);
    // flushing is just replacing the table with a sentinel.
    genericCache->SetTable(genericCache->GetSentinelTable());
}

void FlushVirtualFunctionPointerCaches()
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    FieldDesc *virtualCache = VolatileLoad(&g_pVirtualFunctionPointerCache);

    if (virtualCache != NULL)
    {
        // We can't use GetCurrentStaticAddress, as that may throw, since it will attempt to
        // allocate memory for statics if that hasn't happened yet. But, since we force the
        // statics memory to be allocated before initializing g_pVirtualFunctionPointerCache
        // we can safely use the combo of GetBase and GetStaticAddress here.
        FlushGenericCache((PTR_GenericCacheStruct)virtualCache->GetStaticAddress(virtualCache->GetBase()));
    }
}

/*********************************************************************/
// Resolve a virtual method at run-time, either because of
// aggressive backpatching or because the call is to a generic
// method which is itself virtual.
//
// classHnd is the actual run-time type for the call is made. (May be NULL for cases where methodHnd describes an interface)
// methodHnd is the exact (instantiated) method descriptor corresponding to the
// static method signature (i.e. might be for a superclass of classHnd)

// slow helper to call from the fast one
extern "C" PCODE QCALLTYPE ResolveVirtualFunctionPointer(QCall::ObjectHandleOnStack obj,
                                                       EnregisteredTypeHandle classHnd,
                                                       MethodDesc* pStaticMD,
                                                       QCallExceptionStatus* qcallError)
{
    QCALL_CONTRACT;

    // The address of the method that's returned.
    PCODE addr = (PCODE)NULL;

    BEGIN_QCALL;

    if (VolatileLoadWithoutBarrier(&g_pVirtualFunctionPointerCache) == NULL)
    {
        CoreLibBinder::GetClass(CLASS__VIRTUALDISPATCHHELPERS)->CheckRunClassInitThrowing();

        VolatileStore(&g_pVirtualFunctionPointerCache, CoreLibBinder::GetField(FIELD__VIRTUALDISPATCHHELPERS__CACHE));
#ifdef DEBUG
        FieldDesc *virtualCache = VolatileLoad(&g_pVirtualFunctionPointerCache);
        GenericCacheStruct::ValidateLayout(virtualCache->GetApproxFieldTypeHandleThrowing().GetMethodTable());
#endif
    }

    GCX_COOP();
    OBJECTREF objRef = obj.Get();
    GCPROTECT_BEGIN(objRef);

    const UINT_PTR lookupKind = reinterpret_cast<UINT_PTR>(TypeHandle::FromPtr(classHnd).AsPtr());
    const bool calliLookup = lookupKind == CORINFO_SOA_REF_MANAGED_CALLI;
    const bool versionedDirect = lookupKind == CORINFO_SOA_REF_VERSIONED_DIRECT;
    const bool sharedLookup = lookupKind == CORINFO_SOA_REF_SHARED_METHOD || lookupKind == CORINFO_SOA_REF_VERSIONED_SHARED;
    if (objRef == NULL && !calliLookup && !versionedDirect && lookupKind != CORINFO_SOA_REF_SHARED_ORDINARY_METHOD &&
        !sharedLookup)
        COMPlusThrow(kNullReferenceException);

    // This is the static method descriptor describing the call.
    // It is not the destination of the call, which we must compute.
    MethodDesc* declaredBridge = pStaticMD;
    MethodDesc* soaStatic = calliLookup ? nullptr : GetSoaRefStubSource(declaredBridge);
    const bool delegatePairLookup = lookupKind == CORINFO_SOA_REF_UNCACHED_DELEGATE_PAIR;
    const bool individualDelegate = pStaticMD == nullptr &&
        (lookupKind == CORINFO_SOA_REF_UNCACHED_DELEGATE || delegatePairLookup) && objRef->GetMethodTable()->IsDelegate();
    if (individualDelegate)
        soaStatic = COMDelegate::FindDelegateInvokeMethod(objRef->GetMethodTable());
    if (soaStatic != nullptr)
        pStaticMD = soaStatic;

    // A delegate's binding is not a property of its MethodTable. The managed
    // helper bypasses the type-based cache for the delegate sentinel.
    if (versionedDirect)
    {
        if (soaStatic == nullptr)
            COMPlusThrow(kPlatformNotSupportedException);
        GCX_PREEMP();
        MethodDesc* target = GetSoaRefVersionedTarget(declaredBridge);
        target->PrepareForUseAsACallTargetOfANativeImage();
        addr = target->GetMultiCallableAddrOfCode();
    }
    else if (calliLookup)
    {
        if (pStaticMD == nullptr)
            COMPlusThrow(kNullReferenceException);
        MethodDesc* source = NonVirtualEntry2MethodDesc(reinterpret_cast<PCODE>(pStaticMD));
        if (source == nullptr || !source->IsStatic())
            COMPlusThrow(kPlatformNotSupportedException);
        GCX_PREEMP();
        MethodDesc* bridge = GetOrCreateSoaRefBridge(source, false, false, false, false, false, true);
        if (bridge == nullptr)
            COMPlusThrow(kPlatformNotSupportedException);
        bridge = GetSoaRefVersionedTarget(bridge);
        bridge->PrepareForUseAsACallTargetOfANativeImage();
        addr = bridge->GetMultiCallableAddrOfCode();
    }
    else if (lookupKind == CORINFO_SOA_REF_OPEN_VIRTUAL_DECLARATION ||
             lookupKind == CORINFO_SOA_REF_OPEN_LIST_DECLARATION)
    {
        if (!objRef->GetMethodTable()->IsDelegate())
            COMPlusThrow(kPlatformNotSupportedException);
        DELEGATEREF delegate = (DELEGATEREF)objRef;
        if (!COMDelegate::HasSingleTarget(delegate) || delegate->GetTarget() != objRef ||
            delegate->GetMethodPtrAux() == (PCODE)NULL || delegate->GetExtraData() == DELEGATE_MARKER_UNMANAGEDFPTR)
            COMPlusThrow(kPlatformNotSupportedException);
        const bool list = lookupKind == CORINFO_SOA_REF_OPEN_LIST_DECLARATION;
        MethodDesc* declaration = COMDelegate::GetMethodDesc(objRef);
        if (declaration == nullptr || declaration->IsStatic() || (!list && !declaration->IsVtableMethod()))
            COMPlusThrow(kPlatformNotSupportedException);
        GCX_PREEMP();
        MethodDesc* bridge = GetOrCreateSoaRefBridge(declaration, true, false, false, false, false, list);
        if (bridge == nullptr)
            COMPlusThrow(kPlatformNotSupportedException);
        // The managed caller must resolve the virtual target afresh under ReJIT.
        addr = reinterpret_cast<PCODE>(bridge) |
            (ReJitManager::IsReJITEnabled() ? CORINFO_SOA_REF_VERSIONED_VIRTUAL_TAG : 0);
    }
    else if (sharedLookup || lookupKind == CORINFO_SOA_REF_SHARED_ORDINARY_METHOD)
    {
        if (pStaticMD == nullptr)
            COMPlusThrow(kPlatformNotSupportedException);
        GCX_PREEMP();
        MethodDesc* target = pStaticMD;
        if (sharedLookup)
        {
            if (objRef == NULL)
                target = GetSoaRefSharedListTarget(pStaticMD);
            else
            {
                MetaSig sig(pStaticMD);
                const bool mixedResult = sig.NumFixedArgs() <= 2 && sig.GetRetTypeHandleThrowing().IsByRef();
                target = GetOrCreateSoaRefBridge(pStaticMD, false, mixedResult);
            }
        }
        if (target == nullptr)
            COMPlusThrow(kPlatformNotSupportedException);
        target = GetSoaRefVersionedTarget(target);
        target->PrepareForUseAsACallTargetOfANativeImage();
        addr = target->GetMultiCallableAddrOfCode();
    }
    else if (soaStatic != nullptr && soaStatic->GetMethodTable()->IsDelegate() && COMDelegate::IsDelegateInvokeMethod(soaStatic))
    {
        DELEGATEREF delegate = (DELEGATEREF)objRef;
        if ((lookupKind != CORINFO_SOA_REF_UNCACHED_DELEGATE && !delegatePairLookup) ||
            objRef->GetMethodTable() != soaStatic->GetMethodTable())
            COMPlusThrow(kPlatformNotSupportedException);

        const bool multicast = !COMDelegate::HasSingleTarget(delegate);
        const bool listDeclaration = IsSoaRefArgumentList(soaStatic);
        if (multicast && !individualDelegate && listDeclaration)
        {
            if (delegate->GetTarget() != objRef)
                COMPlusThrow(kPlatformNotSupportedException);
            GCX_PREEMP();
            MethodDesc* dispatcher = GetOrCreateSoaDelegateDispatcher(declaredBridge, false);
            if (dispatcher == nullptr)
                COMPlusThrow(kPlatformNotSupportedException);
            dispatcher->PrepareForUseAsACallTargetOfANativeImage();
            addr = dispatcher->GetMultiCallableAddrOfCode();
        }
        else if (multicast)
        {
            if (individualDelegate || delegate->GetTarget() != objRef)
                COMPlusThrow(kPlatformNotSupportedException);
            MetaSig signature(soaStatic);
            TypeHandle result = signature.GetRetTypeHandleThrowing();
            signature.NextArg();
            TypeHandle row = signature.GetLastTypeHandleThrowing();
            const unsigned rowCount = signature.NumFixedArgs();
            if (rowCount < 1 || rowCount > 2)
                COMPlusThrow(kPlatformNotSupportedException);
            TypeHandle second;
            if (rowCount == 2)
            {
                signature.NextArg();
                second = signature.GetLastTypeHandleThrowing();
                if (!row.IsByRef() && second.IsByRef())
                {
                    TypeHandle value = row;
                    row = second;
                    second = value;
                }
            }
            if (!row.IsByRef() || (result.IsByRef() && result != row))
                COMPlusThrow(kPlatformNotSupportedException);
            TypeHandle element = row.GetTypeParam();
            if (!element.IsValueType() || element.AsMethodTable()->GetSoaPrototypeElementShape() == 0)
                COMPlusThrow(kPlatformNotSupportedException);
            TypeHandle typeArgs[3] = {element};
            const bool pair = rowCount == 2 && second.IsByRef();
            if (rowCount == 2)
            {
                const unsigned slots = MetaSig(declaredBridge).NumFixedArgs();
                if (pair)
                {
                    TypeHandle secondElement = second.GetTypeParam();
                    if (slots != 6u + (result.IsByRef() ? 2u : 0u) || !secondElement.IsValueType() ||
                        secondElement.AsMethodTable()->GetSoaPrototypeElementShape() == 0)
                        COMPlusThrow(kPlatformNotSupportedException);
                    typeArgs[1] = secondElement;
                }
                else
                {
                    const CorElementType kind = second.GetSignatureCorElementType();
                    if (slots != 3u + result.IsByRef() || !(CorTypeInfo::IsObjRef(kind) ||
                        (kind >= ELEMENT_TYPE_BOOLEAN && kind <= ELEMENT_TYPE_R8) ||
                        kind == ELEMENT_TYPE_I || kind == ELEMENT_TYPE_U))
                        COMPlusThrow(kPlatformNotSupportedException);
                    typeArgs[1] = second;
                }
            }

            GCX_PREEMP();
            MethodTable* helpers = CoreLibBinder::GetClass(CLASS__VIRTUALDISPATCHHELPERS);
            const bool returnsVoid = signature.IsReturnTypeVoid();
            const bool returnsRef = result.IsByRef();
            LPCUTF8 name;
            if (rowCount == 1)
                name = returnsVoid ? "InvokeSoaRowMulticastVoid" :
                       returnsRef ? "InvokeSoaRowMulticast" : "InvokeSoaRowMulticastValue";
            else if (pair)
                name = returnsVoid ? "InvokeSoaRowPairMulticastVoid" :
                       returnsRef ? "InvokeSoaRowPairMulticast" : "InvokeSoaRowPairMulticastValue";
            else
                name = returnsVoid ? "InvokeSoaRowAndValueMulticastVoid" :
                       returnsRef ? "InvokeSoaRowAndValueMulticast" : "InvokeSoaRowAndValueMulticastValue";
            MethodDesc* dispatcher = MemberLoader::FindMethodByName(helpers, name);
            if (dispatcher == nullptr)
                COMPlusThrow(kPlatformNotSupportedException);
            if (!returnsVoid && !returnsRef)
                typeArgs[rowCount] = result;
            dispatcher = MethodDesc::FindOrCreateAssociatedMethodDesc(
                dispatcher, helpers, FALSE, Instantiation(typeArgs, rowCount + (!returnsVoid && !returnsRef)), FALSE);
            dispatcher->PrepareForUseAsACallTargetOfANativeImage();
            addr = dispatcher->GetMultiCallableAddrOfCode();
        }
        else
        {
            if (delegate->GetExtraData() == DELEGATE_MARKER_UNMANAGEDFPTR)
                COMPlusThrow(kPlatformNotSupportedException);
            const bool open = delegate->GetMethodPtrAux() != (PCODE)NULL;
            const bool hasTarget = delegate->GetTarget() != nullptr;
            if (open && delegate->GetTarget() != objRef)
                COMPlusThrow(kPlatformNotSupportedException);
            MethodDesc* target = COMDelegate::GetMethodDesc(objRef);
            const bool isStatic = target->IsStatic() != 0;
            const bool boundStatic = !open && isStatic;
            const bool openInstance = open && !isStatic;
            const bool openVirtual = openInstance && target->IsVtableMethod() && !target->IsFinal();
            if (delegate->GetHelperObject() != nullptr && !openVirtual)
                COMPlusThrow(kPlatformNotSupportedException);
            if ((!open && !isStatic && !hasTarget) ||
                (isStatic ? !target->GetMethodTable()->GetClass()->IsBeforeFieldInit() : target->GetMethodTable()->IsValueType()))
                COMPlusThrow(kPlatformNotSupportedException);

            MetaSig declaration(soaStatic);
            MetaSig actual(target);
            const bool openList = openInstance && listDeclaration;
            if (actual.NumFixedArgs() + openInstance != declaration.NumFixedArgs() + boundStatic ||
                actual.GetRetTypeHandleThrowing() != declaration.GetRetTypeHandleThrowing())
                COMPlusThrow(kPlatformNotSupportedException);
            if (openInstance)
            {
                declaration.NextArg();
                if (declaration.GetLastTypeHandleThrowing() != TypeHandle(target->GetMethodTable()) ||
                    (!openList && actual.NumFixedArgs() != 1))
                    COMPlusThrow(kPlatformNotSupportedException);
            }
            if (boundStatic)
            {
                actual.NextArg();
                if (actual.GetLastTypeHandleThrowing() != TypeHandle(g_pObjectClass) ||
                    (!listDeclaration && declaration.NumFixedArgs() != 1))
                    COMPlusThrow(kPlatformNotSupportedException);
            }
            while (actual.NextArg() != ELEMENT_TYPE_END)
            {
                declaration.NextArg();
                if (actual.GetLastTypeHandleThrowing() != declaration.GetLastTypeHandleThrowing())
                    COMPlusThrow(kPlatformNotSupportedException);
            }

            const bool delegatePair = !listDeclaration && declaration.NumFixedArgs() == 2 &&
                (individualDelegate ? delegatePairLookup : MetaSig(declaredBridge).NumFixedArgs() >= 6);
            const bool mixedResult = delegatePair && declaration.GetRetTypeHandleThrowing().IsByRef();
            GCX_PREEMP();
            if (openList)
            {
                MethodDesc* bridge = individualDelegate ? GetOrCreateSoaRefBridge(soaStatic, true) : declaredBridge;
                target = bridge == nullptr ? nullptr : GetOrCreateSoaDelegateDispatcher(bridge, true);
            }
            else if (openVirtual)
            {
                MetaSig openSig(target);
                openSig.NextArg();
                TypeHandle row = openSig.GetLastTypeHandleThrowing();
                TypeHandle result = openSig.GetRetTypeHandleThrowing();
                if (!row.IsByRef() || (result.IsByRef() && result != row))
                    COMPlusThrow(kPlatformNotSupportedException);
                TypeHandle element = row.GetTypeParam();
                if (!element.IsValueType() || element.AsMethodTable()->GetSoaPrototypeElementShape() == 0)
                    COMPlusThrow(kPlatformNotSupportedException);
                const bool returnsVoid = openSig.IsReturnTypeVoid();
                const bool returnsRef = result.IsByRef();
                LPCUTF8 name = returnsVoid ? "InvokeSoaOpenVirtualVoid" :
                               returnsRef ? "InvokeSoaOpenVirtual" : "InvokeSoaOpenVirtualValue";
                MethodTable* helpers = CoreLibBinder::GetClass(CLASS__VIRTUALDISPATCHHELPERS);
                MethodDesc* thunk = MemberLoader::FindMethodByName(helpers, name);
                if (thunk == nullptr)
                    COMPlusThrow(kPlatformNotSupportedException);
                TypeHandle args[] = {element, result};
                target = MethodDesc::FindOrCreateAssociatedMethodDesc(
                    thunk, helpers, FALSE, Instantiation(args, returnsVoid || returnsRef ? 1 : 2), FALSE);
            }
            else
            {
                // A general closed static target already has its bound object as the first
                // physical argument. A short target places it in the delegate receiver slot.
                const bool shortBoundStatic = boundStatic && !listDeclaration && declaration.NumFixedArgs() == 1;
                const bool extraReceiver = (isStatic && !boundStatic) || openInstance || shortBoundStatic;
                target = GetOrCreateSoaRefBridge(target, false, mixedResult, delegatePair, extraReceiver, shortBoundStatic);
            }
            if (target == nullptr)
                COMPlusThrow(kPlatformNotSupportedException);
            target = GetSoaRefVersionedTarget(target);
            target->PrepareForUseAsACallTargetOfANativeImage();
            addr = target->GetMultiCallableAddrOfCode();
        }
    }
    else
    {
        TypeHandle staticTH = soaStatic != nullptr ?
            TypeHandle::FromPtr(reinterpret_cast<void*>(lookupKind & ~UINT_PTR(CORINFO_SOA_REF_VERSIONED_VIRTUAL_TAG))) :
            TypeHandle::FromPtr(classHnd);

        if (staticTH.IsNull())
        {
            // This may be NULL on input for cases where the methodHnd is not an interface method, or if getting the method table from the
            // MethodDesc will return an exact type.
            if (pStaticMD->IsInterface())
            {
                staticTH = pStaticMD->GetMethodTable();
                _ASSERTE(!staticTH.IsCanonicalSubtype());
            }
        }

        pStaticMD->CheckRestore();

        // ReadyToRun: If the method was compiled using ldvirtftn to reference a non-virtual method
        // resolve without using the VirtualizedCode call path here.
        // This can happen if the method was converted from virtual to non-virtual after the R2R image was created.
        // While this is not a common scenario and is documented as a breaking change, we should still handle it
        // as we have no good scheme for reporting an actionable error here.
        MethodTable *pMTObjRef = objRef->GetMethodTable();
        {
            GCX_PREEMP();
            MethodDesc* pTargetMD = pStaticMD->IsVtableMethod()
                ? pStaticMD->GetMethodDescOfVirtualizedCode(&objRef, pMTObjRef, staticTH)
                : pStaticMD;
            if (soaStatic != nullptr)
            {
                pTargetMD = GetSoaRefVirtualTarget(pTargetMD, soaStatic, declaredBridge);
                if (pTargetMD == nullptr)
                    COMPlusThrow(kPlatformNotSupportedException);
                pTargetMD = GetSoaRefVersionedTarget(pTargetMD);
            }
            // A GC in the target's prestub may scan its signature.
            pTargetMD->PrepareForUseAsACallTargetOfANativeImage();
            addr = pTargetMD->GetMultiCallableAddrOfCode();
            _ASSERTE(addr);
        }
    }

    GCPROTECT_END();
    END_QCALL;

    return addr;
}

FCDECL3(void, Jit_NativeMemSet, void* pDest, int value, size_t length);
FCIMPL3(void, Jit_NativeMemSet, void* pDest, int value, size_t length)
{
    _ASSERTE(pDest != nullptr);
    FCALL_CONTRACT;
    memset(pDest, value, length);
}
FCIMPLEND

// Helper for synchronized static methods in shared generics code
#include <optsmallperfcritical.h>
FCDECL1(EnregisteredTypeHandle, JIT_GetClassFromMethodParam, MethodDesc* pMD);
FCIMPL1(EnregisteredTypeHandle, JIT_GetClassFromMethodParam, MethodDesc* pMD)
    CONTRACTL {
        FCALL_CHECK;
        PRECONDITION(pMD != NULL);
    } CONTRACTL_END;

    MethodTable * pMT = pMD->GetMethodTable();
    _ASSERTE(!pMT->IsSharedByGenericInstantiations());

    return pMT;
FCIMPLEND
#include <optdefault.h>

//========================================================================
//
//      EXCEPTION HELPERS
//
//========================================================================

// In general, we want to use COMPlusThrow to throw exceptions.  However,
// the IL_Throw helper is a special case.  Here, we're called from
// managed code.  We have a guarantee that the first FS:0 handler
// is our COMPlusFrameHandler.  We could call COMPlusThrow(), which pushes
// another handler, but there is a significant (10% on JGFExceptionBench)
// performance gain if we avoid this by calling RaiseTheException()
// directly.
//

/*************************************************************/

EXTERN_C FCDECL1(void, IL_Throw,  Object* obj);
#ifdef TARGET_WASMARCH
void IL_Throw_Impl(Object* obj, TransitionBlock* transitionBlock)
#else
EXTERN_C FCDECL2(void, IL_Throw_Impl,  Object* obj, TransitionBlock* transitionBlock);
FCIMPL2(void, IL_Throw_Impl,  Object* obj, TransitionBlock* transitionBlock)
#endif
{
    FCALL_CONTRACT;

    /* Make no assumptions about the current machine state */
    ResetCurrentContext();

    OBJECTREF oref = ObjectToOBJECTREF(obj);

    Thread *pThread = GetThread();

    SoftwareExceptionFrame exceptionFrame;
    exceptionFrame.UpdateContextFromTransitionBlock(transitionBlock);
    exceptionFrame.InitAndLink(pThread);

    FC_CAN_TRIGGER_GC();

    if (oref == 0)
        DispatchManagedException(kNullReferenceException);

    NormalizeThrownObject(&oref);
    INSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_CONTEXT(exceptionFrame.GetContext(), READ_SSP());
    DispatchManagedException(oref, exceptionFrame.GetContext());
    UNINSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_CONTEXT;

    FC_CAN_TRIGGER_GC_END();
    UNREACHABLE();
}
#ifndef TARGET_WASMARCH
FCIMPLEND
#endif

/*************************************************************/

EXTERN_C FCDECL0(void, IL_Rethrow);
#ifdef TARGET_WASMARCH
void IL_Rethrow_Impl(TransitionBlock* transitionBlock)
#else
EXTERN_C FCDECL1(void, IL_Rethrow_Impl, TransitionBlock* transitionBlock);
FCIMPL1(void, IL_Rethrow_Impl, TransitionBlock* transitionBlock)
#endif
{
    FCALL_CONTRACT;

    Thread *pThread = GetThread();

    SoftwareExceptionFrame exceptionFrame;
    exceptionFrame.UpdateContextFromTransitionBlock(transitionBlock);
    exceptionFrame.InitAndLink(pThread);

    FC_CAN_TRIGGER_GC();

    INSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_CONTEXT(exceptionFrame.GetContext(), READ_SSP());
    DispatchRethrownManagedException(exceptionFrame.GetContext());
    UNINSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_CONTEXT;

    FC_CAN_TRIGGER_GC_END();
    UNREACHABLE();
}
#ifndef TARGET_WASMARCH
FCIMPLEND
#endif


EXTERN_C FCDECL1(void, IL_ThrowExact,  Object* obj);
#ifdef TARGET_WASMARCH
void IL_ThrowExact_Impl(Object* obj, TransitionBlock* transitionBlock)
#else
EXTERN_C FCDECL2(void, IL_ThrowExact_Impl,  Object* obj, TransitionBlock* transitionBlock);
FCIMPL2(void, IL_ThrowExact_Impl,  Object* obj, TransitionBlock* transitionBlock)
#endif
{
    FCALL_CONTRACT;

    /* Make no assumptions about the current machine state */
    ResetCurrentContext();

    OBJECTREF oref = ObjectToOBJECTREF(obj);

    Thread *pThread = GetThread();

    SoftwareExceptionFrame exceptionFrame;
    exceptionFrame.UpdateContextFromTransitionBlock(transitionBlock);
    exceptionFrame.InitAndLink(pThread);

    FC_CAN_TRIGGER_GC();

    INSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_CONTEXT(exceptionFrame.GetContext(), READ_SSP());
    DispatchManagedException(oref, exceptionFrame.GetContext(), NULL, ExKind::RethrowFlag);
    UNINSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_CONTEXT;

    FC_CAN_TRIGGER_GC_END();
    UNREACHABLE();
}
#ifndef TARGET_WASMARCH
FCIMPLEND
#endif


#ifdef TARGET_WASMARCH
// WASM doesn't have assembly stubs, but the FCALL calling convention passes the callersStackPointer in as a hidden argument.
// WASM-TODO At the moment actual handling of the R2R stack walk isn't implemented, so if there isn't an actual R2R stack
// just pass NULL for the transition block, but the check is left in place for future implementation of R2R stack walking on WASM.
FCIMPL1(void, IL_Throw, Object* obj)
{
    FCALL_CONTRACT;

    TransitionBlock block;
    block.m_ReturnAddress = 0;
    block.m_StackPointer = callersStackPointer;

    IL_Throw_Impl(obj, (callersStackPointer == 0 || *(int*)callersStackPointer == TERMINATE_R2R_STACK_WALK) ? NULL : &block);
}
FCIMPLEND

FCIMPL0(void, IL_Rethrow)
{
    FCALL_CONTRACT;

    TransitionBlock block;
    block.m_ReturnAddress = 0;
    block.m_StackPointer = callersStackPointer;

    IL_Rethrow_Impl((callersStackPointer == 0 || *(int*)callersStackPointer == TERMINATE_R2R_STACK_WALK) ? NULL : &block);
}
FCIMPLEND

FCIMPL1(void, IL_ThrowExact, Object* obj)
{
    FCALL_CONTRACT;
    TransitionBlock block;
    block.m_ReturnAddress = 0;
    block.m_StackPointer = callersStackPointer;

    IL_ThrowExact_Impl(obj, (callersStackPointer == 0 || *(int*)callersStackPointer == TERMINATE_R2R_STACK_WALK) ? NULL : &block);
}
FCIMPLEND
#endif // TARGET_WASMARCH

#ifndef STATUS_STACK_BUFFER_OVERRUN  // Not defined yet in CESDK includes
# define STATUS_STACK_BUFFER_OVERRUN      ((NTSTATUS)0xC0000409L)
#endif

/*********************************************************************
 * Kill process without using any potentially corrupted data:
 *      o Do not throw an exception
 *      o Do not call any indirect/virtual functions
 *      o Do not depend on any global data
 *
 * This function is used by the security checks for unsafe buffers (VC's -GS checks)
 */

void DoJITFailFast ()
{
    CONTRACTL {
        MODE_ANY;
        WRAPPER(GC_TRIGGERS);
        WRAPPER(THROWS);
    } CONTRACTL_END;

    LOG((LF_ALWAYS, LL_FATALERROR, "Unsafe buffer security check failure: Buffer overrun detected"));

#ifdef _DEBUG
    if (g_pConfig->fAssertOnFailFast())
        _ASSERTE(!"About to FailFast. set DOTNET_AssertOnFailFast=0 if this is expected");
#endif

#ifndef TARGET_UNIX
    // Use the function provided by the C runtime.
    //
    // Ideally, this function is called directly from managed code so
    // that the address of the managed function will be included in the
    // error log. However, this function is also used by the stackwalker.
    // To keep things simple, we just call it from here.
#if defined(TARGET_X86)
    __report_gsfailure();
#else // !defined(TARGET_X86)
    // On AMD64/IA64/ARM, we need to pass a stack cookie, which will be saved in the context record
    // that is used to raise the buffer-overrun exception by __report_gsfailure.
    __report_gsfailure((ULONG_PTR)0);
#endif // defined(TARGET_X86)
#else // TARGET_UNIX
    if(ETW_EVENT_ENABLED(MICROSOFT_WINDOWS_DOTNETRUNTIME_PRIVATE_PROVIDER_DOTNET_Context, FailFast))
    {
        // Fire an ETW FailFast event
        FireEtwFailFast(W("Unsafe buffer security check failure: Buffer overrun detected"),
                       (const PVOID)GetThread()->GetFrame()->GetIP(),
                       STATUS_STACK_BUFFER_OVERRUN,
                       COR_E_EXECUTIONENGINE,
                       GetClrInstanceId());
    }

    CrashDumpAndTerminateProcess(STATUS_STACK_BUFFER_OVERRUN);
#endif // !TARGET_UNIX
}

FCIMPL0(void, JIT_FailFast)
{
    FCALL_CONTRACT;
    DoJITFailFast ();
}
FCIMPLEND

// FailFast if a method marked UnmanagedCallersOnlyAttribute is
// invoked directly from managed code. UMThunkStub.asm check the
// mode and call this function to failfast.
void ReversePInvokeBadTransition()
{
    STATIC_CONTRACT_THROWS;
    STATIC_CONTRACT_GC_TRIGGERS;
    // Fail
    EEPOLICY_HANDLE_FATAL_ERROR_WITH_MESSAGE(
                                             COR_E_EXECUTIONENGINE,
                                             W("Invalid Program: attempted to call a UnmanagedCallersOnly method from managed code.")
                                            );
}

//========================================================================
//
//      DEBUGGER/PROFILER HELPERS
//
//========================================================================

#if defined(_MSC_VER)
// VC++ Compiler intrinsic.
extern "C" void * _ReturnAddress(void);
#endif

/*********************************************************************/
// Callback for Just-My-Code probe
// Probe looks like:
//  if (*pFlag != 0) call JIT_DbgIsJustMyCode
// So this is only called if the flag (obtained by GetJMCFlagAddr) is
// non-zero.
FCDECL0(void, JIT_DbgIsJustMyCode);
FCIMPL0(void, JIT_DbgIsJustMyCode)
{
    FCALL_CONTRACT;

    // We need to get both the ip of the managed function this probe is in
    // (which will be our return address) and the frame pointer for that
    // function (since we can't get it later because we're pushing unmanaged
    // frames on the stack).
    void * ip = NULL;

    // <NOTE>
    // In order for the return address to be correct, we must NOT call any
    // function before calling _ReturnAddress().
    // </NOTE>
    ip = _ReturnAddress();

    _ASSERTE(ip != NULL);

    // Call into debugger proper
    g_pDebugInterface->OnMethodEnter(ip);

    return;
}
FCIMPLEND

#ifdef PROFILING_SUPPORTED

//---------------------------------------------------------------------------------------
//
// Sets the profiler's enter/leave/tailcall hooks into the JIT's dynamic helper
// function table.
//
// Arguments:
//      pFuncEnter - Enter hook
//      pFuncLeave - Leave hook
//      pFuncTailcall - Tailcall hook
//
//      For each hook parameter, if NULL is passed in, that will cause the JIT
//      to insert calls to its default stub replacement for that hook, which
//      just does a ret.
//
// Return Value:
//      HRESULT indicating success or failure
//
// Notes:
//      On IA64, this will allocate space for stubs to update GP, and that
//      allocation may take locks and may throw on failure.  Callers be warned.
//

HRESULT EEToProfInterfaceImpl::SetEnterLeaveFunctionHooksForJit(FunctionEnter3 * pFuncEnter,
                                                                FunctionLeave3 * pFuncLeave,
                                                                FunctionTailcall3 * pFuncTailcall)
{
    CONTRACTL {
        THROWS;
        GC_NOTRIGGER;
    } CONTRACTL_END;

    SetJitHelperFunction(
        CORINFO_HELP_PROF_FCN_ENTER,
        (pFuncEnter == NULL) ?
            reinterpret_cast<void *>(JIT_ProfilerEnterLeaveTailcallStub) :
            reinterpret_cast<void *>(pFuncEnter));

    SetJitHelperFunction(
        CORINFO_HELP_PROF_FCN_LEAVE,
        (pFuncLeave == NULL) ?
            reinterpret_cast<void *>(JIT_ProfilerEnterLeaveTailcallStub) :
            reinterpret_cast<void *>(pFuncLeave));

    SetJitHelperFunction(
        CORINFO_HELP_PROF_FCN_TAILCALL,
        (pFuncTailcall == NULL) ?
            reinterpret_cast<void *>(JIT_ProfilerEnterLeaveTailcallStub) :
            reinterpret_cast<void *>(pFuncTailcall));

    return (S_OK);
}
#endif // PROFILING_SUPPORTED




//========================================================================
//
//      GC HELPERS
//
//========================================================================

/*************************************************************/
// This helper is similar to JIT_RareDisableHelper, but has more operations
// tailored to the post-pinvoke operations.
extern "C" VOID JIT_PInvokeEndRarePath();

NOINLINE void JIT_PInvokeEndRarePath()
{
    PreserveLastErrorHolder preserveLastError;

    Thread *thread = GetThread();

    // We execute RareDisablePreemptiveGC manually before checking any abort conditions
    // as that operation may run the allocator, etc, and we need to have handled any suspensions requested
    // by the GC before we reach that point.
    thread->RareDisablePreemptiveGC();

    if (thread->IsAbortRequested())
    {
        // This function is called after a pinvoke finishes, in the rare case that either a GC
        // or ThreadAbort is requested. This means that the pinvoke frame is still on the stack and
        // enabled, but the thread has been marked as returning to cooperative mode. Thus we can
        // use that frame to provide GC suspension safety, but we need to manually call EnablePreemptiveGC
        // and DisablePreemptiveGC around the exception dispatch handlers.
        thread->EnablePreemptiveGC();
        INSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME(GetThread()->GetFrame())
        INSTALL_MANAGED_EXCEPTION_DISPATCHER
        INSTALL_UNWIND_AND_CONTINUE_HANDLER
        thread->HandleThreadAbort();
        UNINSTALL_UNWIND_AND_CONTINUE_HANDLER
        UNINSTALL_MANAGED_EXCEPTION_DISPATCHER
        UNINSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME
        thread->DisablePreemptiveGC();
    }

    thread->m_pFrame->Pop(thread);
}

/*************************************************************/
// For an inlined PInvoke call (and possibly for other places that need this service)
// we have noticed that the returning thread should trap for one reason or another.
// ECall sets up the frame.

extern "C" VOID JIT_RareDisableHelper();

#if defined(TARGET_ARM) || defined(TARGET_AMD64)
// The JIT expects this helper to preserve the return value on AMD64 and ARM. We should eventually
// switch other platforms to the same convention since it produces smaller code.
extern "C" VOID JIT_RareDisableHelperWorker();

void JIT_RareDisableHelperWorker()
#else
void JIT_RareDisableHelper()
#endif
{
    // We do this before installing the exception handlers because of the following scenario.
    // We are in the process of doing an inlined pinvoke.  Since we are in preemtive
    // mode, the thread is allowed to continue.  The thread continues and gets a context
    // switch just after it has cleared the preemptive mode bit but before it gets
    // to this helper.    When we do our stack crawl now, we think this thread is
    // in cooperative mode (and believed that it was suspended in the SuspendEE), so
    // we do a getthreadcontext (on the unsuspended thread!) and get an EIP in jitted code.
    // and proceed.   Assume the crawl of jitted frames is proceeding on the other thread
    // when this thread wakes up and sets up a frame.   Eventually the other thread
    // runs out of jitted frames and sees the frame we just established.  This causes
    // an assert in the stack crawling code.  If this assert is ignored, however, we
    // will end up scanning the jitted frames twice, which will lead to GC holes
    //
    // <TODO>TODO:  It would be MUCH more robust if we should remember which threads
    // we suspended in the SuspendEE, and only even consider using EIP if it was suspended
    // in the first phase.
    //      </TODO>

    PreserveLastErrorHolder preserveLastError;

    Thread *thread = GetThread();
    // We execute RareDisablePreemptiveGC manually before checking any abort conditions
    // as that operation may run the allocator, etc, and we need to be have have handled any suspensions requested
    // by the GC before we reach that point.
    thread->RareDisablePreemptiveGC();

    if (thread->IsAbortRequested())
    {
        // This function is called after a pinvoke finishes, in the rare case that either a GC
        // or ThreadAbort is requested. This means that the pinvoke frame is still on the stack and
        // enabled, but the thread has been marked as returning to cooperative mode. Thus we can
        // use that frame to provide GC suspension safety, but we need to manually call EnablePreemptiveGC
        // and DisablePreemptiveGC around the exception dispatch handlers.
        thread->EnablePreemptiveGC();
        INSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME(GetThread()->GetFrame())
        INSTALL_MANAGED_EXCEPTION_DISPATCHER
        INSTALL_UNWIND_AND_CONTINUE_HANDLER
        thread->HandleThreadAbort();
        UNINSTALL_UNWIND_AND_CONTINUE_HANDLER
        UNINSTALL_MANAGED_EXCEPTION_DISPATCHER
        UNINSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME
        thread->DisablePreemptiveGC();
    }
}

/*********************************************************************/
/* we use FCIMPL1_RAW because we don't want the prolog overhead even in debug mode */

FCIMPL1_RAW(Object*, JIT_CheckObj, Object* obj)
{
    FCALL_CONTRACT;

    if (obj != 0) {
        MethodTable* pMT = obj->GetMethodTable();
        if (!pMT->ValidateWithPossibleAV()) {
            _ASSERTE_ALL_BUILDS(!"Bad Method Table");
        }
    }
    return obj;
}
FCIMPLEND

static int loopChoice = 0;

// This function supports a JIT mode in which we're debugging the mechanism for loop cloning.
// We want to clone loops, then make a semi-random choice, on each execution of the loop,
// whether to run the original loop or the cloned copy.  We do this by incrementing the contents
// of a memory location, and testing whether the result is odd or even.  The "loopChoice" variable
// above provides that memory location, and this JIT helper merely informs the JIT of the address of
// "loopChoice".
FCDECL0(void*, JIT_LoopCloneChoiceAddr);
FCIMPL0(void*, JIT_LoopCloneChoiceAddr)
{
     CONTRACTL {
        FCALL_CHECK;
     } CONTRACTL_END;

     return &loopChoice;
}
FCIMPLEND

// Prints a message that loop cloning optimization has occurred.
FCDECL0(void, JIT_DebugLogLoopCloning);
FCIMPL0(void, JIT_DebugLogLoopCloning)
{
     CONTRACTL {
        FCALL_CHECK;
     } CONTRACTL_END;

#ifdef _DEBUG
     minipal_log_print_info(">> Logging loop cloning optimization\n");
#endif
}
FCIMPLEND

#ifdef FEATURE_ON_STACK_REPLACEMENT

// Helper method to jit the OSR version of a method.
//
// Returns the address of the jitted code.
// Returns NULL if osr method can't be created.
static PCODE JitPatchpointWorker(MethodDesc* pMD, const EECodeInfo& codeInfo, int ilOffset)
{
    STANDARD_VM_CONTRACT;
    PCODE osrVariant = (PCODE)NULL;

    // Fetch the patchpoint info for the current method
    EEJitManager* jitMgr = ExecutionManager::GetEEJitManager();
    CodeHeader* codeHdr = jitMgr->GetCodeHeaderFromStartAddress(codeInfo.GetStartAddress());
    PTR_BYTE debugInfo = codeHdr->GetDebugInfo();
    PatchpointInfo* patchpointInfo = CompressDebugInfo::RestorePatchpointInfo(debugInfo);

    if (patchpointInfo == NULL)
    {
        // Unexpected, but not fatal
        STRESS_LOG1(LF_TIEREDCOMPILATION, LL_WARNING, "JitPatchpointWorker: failed to restore patchpoint info for Method=0x%pM\n", pMD);
        return (PCODE)NULL;
    }

    // Set up a new native code version for the OSR variant of this method.
    NativeCodeVersion osrNativeCodeVersion;
    {
        CodeVersionManager::LockHolder codeVersioningLockHolder;

        NativeCodeVersion currentNativeCodeVersion = codeInfo.GetNativeCodeVersion();
        ILCodeVersion ilCodeVersion = currentNativeCodeVersion.GetILCodeVersion();
        HRESULT hr = ilCodeVersion.AddNativeCodeVersion(pMD, NativeCodeVersion::OptimizationTier1OSR, &osrNativeCodeVersion, patchpointInfo, ilOffset);
        if (FAILED(hr))
        {
            // Unexpected, but not fatal
            STRESS_LOG1(LF_TIEREDCOMPILATION, LL_WARNING, "JitPatchpointWorker: failed to add native code version for Method=0x%pM\n", pMD);
            return (PCODE)NULL;
        }
    }

    // Invoke the jit to compile the OSR version
    LOG((LF_TIEREDCOMPILATION, LL_INFO10, "JitPatchpointWorker: creating OSR version of Method=0x%pM (%s::%s) at offset %d\n",
        pMD, pMD->m_pszDebugClassName, pMD->m_pszDebugMethodName, ilOffset));

    PrepareCodeConfigBuffer configBuffer(osrNativeCodeVersion);
    PrepareCodeConfig *config = configBuffer.GetConfig();
    osrVariant = pMD->PrepareCode(config);

    return osrVariant;
}

static PCODE PatchpointOptimizationPolicy(TransitionBlock* pTransitionBlock, int* counter, int ilOffset, PerPatchpointInfo * ppInfo, const EECodeInfo& codeInfo, bool *pIsNewMethod)
{
    STATIC_CONTRACT_NOTHROW;
    STATIC_CONTRACT_GC_TRIGGERS;
    STATIC_CONTRACT_MODE_COOPERATIVE;

    // See if we have an OSR method for this patchpoint.
    PCODE osrMethodCode = ppInfo->m_osrMethodCode;
    *pIsNewMethod = false;
    TADDR ip = codeInfo.GetCodeAddress();

    MethodDesc* pMD = codeInfo.GetMethodDesc();

    // In the current implementation, counter is shared by all patchpoints
    // in a method, so no matter what happens below, we don't want to
    // impair those other patchpoints.
    //
    // One might be tempted, for instance, to set the counter for
    // invalid or ignored patchpoints to some high value to reduce
    // the amount of back and forth with the runtime, but this would
    // lock out other patchpoints in the method.
    //
    // So we always reset the counter to the bump value.
    //
    // In the implementation, counter is a location in a stack frame,
    // so we can update it without worrying about other threads.
    const int counterBump = g_pConfig->OSR_CounterBump();
    *counter = counterBump;

#ifdef _DEBUG
    const int ppId = ppInfo->m_patchpointId;
#endif

    if ((ppInfo->m_flags & PerPatchpointInfo::patchpoint_invalid) == PerPatchpointInfo::patchpoint_invalid)
    {
        LOG((LF_TIEREDCOMPILATION, LL_INFO1000, "PatchpointOptimizationPolicy: invalid patchpoint [%d] (0x%p) in Method=0x%pM (%s::%s) at offset %d\n",
                ppId, (void*)ip, pMD, pMD->m_pszDebugClassName, pMD->m_pszDebugMethodName, ilOffset));

        goto DONE;
    }

    if (osrMethodCode == (PCODE)NULL)
    {
        // No OSR method yet, let's see if we should create one.
        //
        // First, optionally ignore some patchpoints to increase
        // coverage (stress mode).
        //
        // Because there are multiple patchpoints in a method, and
        // each OSR method covers the remainder of the method from
        // that point until the method returns, if we trigger on an
        // early patchpoint in a method, we may never see triggers on
        // a later one.

#ifdef _DEBUG
        const int lowId = g_pConfig->OSR_LowId();
        const int highId = g_pConfig->OSR_HighId();

        if ((ppId < lowId) || (ppId > highId))
        {
            LOG((LF_TIEREDCOMPILATION, LL_INFO10, "PatchpointOptimizationPolicy: ignoring patchpoint [%d] (0x%p) in Method=0x%pM (%s::%s) at offset %d\n",
                    ppId, (void*)ip, pMD, pMD->m_pszDebugClassName, pMD->m_pszDebugMethodName, ilOffset));
            goto DONE;
        }
#endif

        // Second, only request the OSR method if this patchpoint has
        // been hit often enough.
        //
        // Note the initial invocation of the helper depends on the
        // initial counter value baked into jitted code (call this J);
        // subsequent invocations depend on the counter bump (call
        // this B).
        //
        // J and B may differ, so the total number of loop iterations
        // before an OSR method is created is:
        //
        // J, if hitLimit <= 1;
        // J + (hitLimit-1)* B, if hitLimit > 1;
        //
        // Current thinking is:
        //
        // J should be in the range of tens to hundreds, so that newly
        // called Tier0 methods that already have OSR methods
        // available can transition to OSR methods quickly, but
        // methods called only a few times do not invoke this
        // helper and so create PerPatchpoint runtime state.
        //
        // B should be in the range of hundreds to thousands, so that
        // we're not too eager to create OSR methods (since there is
        // some jit cost), but are eager enough to transition before
        // we run too much Tier0 code.
        //
        const int hitLimit = g_pConfig->OSR_HitLimit();
        const int hitCount = InterlockedIncrement(&ppInfo->m_patchpointCount);
        const int hitLogLevel = (hitCount == 1) ? LL_INFO10 : LL_INFO1000;

        LOG((LF_TIEREDCOMPILATION, hitLogLevel, "PatchpointOptimizationPolicy: patchpoint [%d] (0x%p) hit %d in Method=0x%pM (%s::%s) [il offset %d] (limit %d)\n",
            ppId, (void*)ip, hitCount, pMD, pMD->m_pszDebugClassName, pMD->m_pszDebugMethodName, ilOffset, hitLimit));

        // Defer, if we haven't yet reached the limit
        if (hitCount < hitLimit)
        {
            goto DONE;
        }

        // Third, make sure no other thread is trying to create the OSR method.
        LONG oldFlags = ppInfo->m_flags;
        if ((oldFlags & PerPatchpointInfo::patchpoint_triggered) == PerPatchpointInfo::patchpoint_triggered)
        {
            LOG((LF_TIEREDCOMPILATION, LL_INFO1000, "PatchpointOptimizationPolicy: AWAITING OSR method for patchpoint [%d] (0x%p)\n", ppId, (void*)ip));
            goto DONE;
        }

        LONG newFlags = oldFlags | PerPatchpointInfo::patchpoint_triggered;
        BOOL triggerTransition = InterlockedCompareExchange(&ppInfo->m_flags, newFlags, oldFlags) == oldFlags;

        if (!triggerTransition)
        {
            LOG((LF_TIEREDCOMPILATION, LL_INFO1000, "PatchpointOptimizationPolicy: (lost race) AWAITING OSR method for patchpoint [%d] (0x%p)\n", ppId, (void*)ip));
            goto DONE;
        }

        MAKE_CURRENT_THREAD_AVAILABLE();

    #ifdef _DEBUG
        Thread::ObjectRefFlush(CURRENT_THREAD);
    #endif

        DynamicHelperFrame frame(pTransitionBlock, 0);
        DynamicHelperFrame * pFrame = &frame;

        pFrame->Push(CURRENT_THREAD);

        INSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME(pFrame);
        INSTALL_MANAGED_EXCEPTION_DISPATCHER;
        INSTALL_UNWIND_AND_CONTINUE_HANDLER;

        GCX_PREEMP();

        osrMethodCode = ppInfo->m_osrMethodCode;
        if (osrMethodCode == (PCODE)NULL)
        {
            // Time to create the OSR method.
            //
            // We currently do this synchronously. We could instead queue
            // up a request on some worker thread, like we do for
            // rejitting, and return control to the Tier0 method. It may
            // eventually return here, if the patchpoint is hit often
            // enough.
            //
            // There is a chance the async version will create methods
            // that are never used (just like there is a chance that Tier1
            // methods are ever called).
            //
            // We want to expose bugs in the jitted code
            // for OSR methods, so we stick with synchronous creation.
            LOG((LF_TIEREDCOMPILATION, LL_INFO10, "PatchpointOptimizationPolicy: patchpoint [%d] (0x%p) TRIGGER at count %d\n", ppId, (void*)ip, hitCount));

            // Invoke the helper to build the OSR method
            osrMethodCode = JitPatchpointWorker(pMD, codeInfo, ilOffset);

            // If that failed, mark the patchpoint as invalid.
            if (osrMethodCode == (PCODE)NULL)
            {
                // Unexpected, but not fatal
                STRESS_LOG3(LF_TIEREDCOMPILATION, LL_WARNING, "PatchpointOptimizationPolicy: patchpoint (0x%p) OSR method creation failed,"
                    " marking patchpoint invalid for Method=0x%pM il offset %d\n", (void*)ip, pMD, ilOffset);

                InterlockedOr(&ppInfo->m_flags, (LONG)PerPatchpointInfo::patchpoint_invalid);
            }
            else
            {
                *pIsNewMethod = true;
                ppInfo->m_osrMethodCode = osrMethodCode;
            }
        }

        UNINSTALL_UNWIND_AND_CONTINUE_HANDLER;
        UNINSTALL_MANAGED_EXCEPTION_DISPATCHER;
        UNINSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME;

        pFrame->Pop(CURRENT_THREAD);
    }
    return osrMethodCode;

DONE:
    return (PCODE)NULL;
}

static PCODE PatchpointRequiredPolicy(TransitionBlock* pTransitionBlock, int* counter, int ilOffset, PerPatchpointInfo * ppInfo, const EECodeInfo& codeInfo, bool *pIsNewMethod)
{
    STATIC_CONTRACT_NOTHROW;
    STATIC_CONTRACT_GC_TRIGGERS;
    STATIC_CONTRACT_MODE_COOPERATIVE;

    *pIsNewMethod = false;
    MethodDesc* pMD = codeInfo.GetMethodDesc();
    TADDR ip = codeInfo.GetCodeAddress();

#ifdef _DEBUG
    const int ppId = ppInfo->m_patchpointId;
#endif

    if ((ppInfo->m_flags & PerPatchpointInfo::patchpoint_invalid) == PerPatchpointInfo::patchpoint_invalid)
    {
        LOG((LF_TIEREDCOMPILATION, LL_FATALERROR, "PatchpointRequiredPolicy: invalid patchpoint [%d] (0x%p) in Method=0x%pM (%s::%s) at offset %d\n",
                ppId, (void*)ip, pMD, pMD->m_pszDebugClassName, pMD->m_pszDebugMethodName, ilOffset));
        EEPOLICY_HANDLE_FATAL_ERROR(COR_E_EXECUTIONENGINE);
    }

    MAKE_CURRENT_THREAD_AVAILABLE();

#ifdef _DEBUG
    Thread::ObjectRefFlush(CURRENT_THREAD);
#endif

    DynamicHelperFrame frame(pTransitionBlock, 0);
    DynamicHelperFrame * pFrame = &frame;

    pFrame->Push(CURRENT_THREAD);

    INSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME(pFrame);
    INSTALL_MANAGED_EXCEPTION_DISPATCHER;
    INSTALL_UNWIND_AND_CONTINUE_HANDLER;

    {
        GCX_PREEMP();

        DWORD backoffs = 0;
        while (ppInfo->m_osrMethodCode == (PCODE)NULL)
        {
            // Invalid patchpoints are fatal, for partial compilation patchpoints
            //
            if ((ppInfo->m_flags & PerPatchpointInfo::patchpoint_invalid) == PerPatchpointInfo::patchpoint_invalid)
            {
                LOG((LF_TIEREDCOMPILATION, LL_FATALERROR, "PatchpointRequiredPolicy: invalid patchpoint [%d] (0x%p) in Method=0x%pM (%s::%s) at offset %d\n",
                    ppId, (void*)ip, pMD, pMD->m_pszDebugClassName, pMD->m_pszDebugMethodName, ilOffset));
                EEPOLICY_HANDLE_FATAL_ERROR(COR_E_EXECUTIONENGINE);
            }

            // Make sure no other thread is trying to create the OSR method.
            //
            LONG oldFlags = ppInfo->m_flags;
            if ((oldFlags & PerPatchpointInfo::patchpoint_triggered) == PerPatchpointInfo::patchpoint_triggered)
            {
                LOG((LF_TIEREDCOMPILATION, LL_INFO1000, "PatchpointRequiredPolicy: AWAITING OSR method for patchpoint [%d] (0x%p)\n", ppId, (void*)ip));
                minipal_switch_to_thread(backoffs++);
                continue;
            }

            // Make sure we win the race to create the OSR method
            //
            LONG newFlags = ppInfo->m_flags | PerPatchpointInfo::patchpoint_triggered;
            BOOL triggerTransition = InterlockedCompareExchange(&ppInfo->m_flags, newFlags, oldFlags) == oldFlags;

            if (!triggerTransition)
            {
                LOG((LF_TIEREDCOMPILATION, LL_INFO1000, "PatchpointRequiredPolicy: (lost race) AWAITING OSR method for patchpoint [%d] (0x%p)\n", ppId, (void*)ip));
                minipal_switch_to_thread(backoffs++);
                continue;
            }

            // Invoke the helper to build the OSR method
            //
            // TODO: may not want to optimize this part of the method, if it's truly partial compilation
            // and can't possibly rejoin into the main flow.
            //
            // (but consider: throw path in method with try/catch, OSR method will contain more than just the throw?)
            //
            LOG((LF_TIEREDCOMPILATION, LL_INFO10, "PatchpointRequiredPolicy: patchpoint [%d] (0x%p) TRIGGER\n", ppId, (void*)ip));
            PCODE newMethodCode = JitPatchpointWorker(pMD, codeInfo, ilOffset);

            // If that failed, mark the patchpoint as invalid.
            // This is fatal, for partial compilation patchpoints
            //
            if (newMethodCode == (PCODE)NULL)
            {
                STRESS_LOG3(LF_TIEREDCOMPILATION, LL_WARNING, "PatchpointRequiredPolicy: patchpoint (0x%p) OSR method creation failed,"
                    " marking patchpoint invalid for Method=0x%pM il offset %d\n", (void*)ip, pMD, ilOffset);
                InterlockedOr(&ppInfo->m_flags, (LONG)PerPatchpointInfo::patchpoint_invalid);
                EEPOLICY_HANDLE_FATAL_ERROR(COR_E_EXECUTIONENGINE);
                break;
            }

            // We've successfully created the osr method; make it available.
            _ASSERTE(ppInfo->m_osrMethodCode == (PCODE)NULL);
            ppInfo->m_osrMethodCode = newMethodCode;
            *pIsNewMethod = true;
        }
    }

    UNINSTALL_UNWIND_AND_CONTINUE_HANDLER;
    UNINSTALL_MANAGED_EXCEPTION_DISPATCHER;
    UNINSTALL_RESUME_AFTER_CATCH_HANDLER_WITH_FRAME;

    pFrame->Pop(CURRENT_THREAD);

    // If we get here, we have code to transition to...
    PCODE osrMethodCode = ppInfo->m_osrMethodCode;
    _ASSERTE(osrMethodCode != (PCODE)NULL);

    return osrMethodCode;
}

// Jit helper invoked at a patchpoint.
//
// Checks to see if this is a known patchpoint, if not,
// an entry is added to the patchpoint table.
//
// When the patchpoint has been hit often enough to trigger
// a transition, create an OSR method. OR if the first argument
// is NULL, always create an OSR method and transition to it.
//
// Currently, counter(the first argument) is a pointer into the Tier0 method stack
// frame if it exists so we have exclusive access.

extern "C" PCODE JIT_PatchpointWorkerWorkerWithPolicy(TransitionBlock * pTransitionBlock)
{
    DWORD dwLastError = ::GetLastError();

    // This method may not return normally
    STATIC_CONTRACT_NOTHROW;
    STATIC_CONTRACT_GC_TRIGGERS;
    STATIC_CONTRACT_MODE_COOPERATIVE;

    PTR_PCODE pReturnAddress = (PTR_PCODE)(((BYTE*)pTransitionBlock) + TransitionBlock::GetOffsetOfReturnAddress());
    PCODE ip = *pReturnAddress;
    int* counter = *(int**)GetFirstArgumentRegisterValuePtr(pTransitionBlock);
    int ilOffset = *(int*)GetSecondArgumentRegisterValuePtr(pTransitionBlock);

    // Patchpoint identity is the helper return address

    // Fetch or setup patchpoint info for this patchpoint.
    EECodeInfo codeInfo(ip);
    MethodDesc* pMD = codeInfo.GetMethodDesc();
    LoaderAllocator* allocator = pMD->GetLoaderAllocator();
    OnStackReplacementManager* manager = allocator->GetOnStackReplacementManager();
    PerPatchpointInfo * ppInfo = manager->GetPerPatchpointInfo(codeInfo.GetStartAddress(), ilOffset);

#ifdef _DEBUG
    const int ppId = ppInfo->m_patchpointId;
#endif

    bool isNewMethod = false;
    PCODE osrMethodCode = (PCODE)NULL;


    bool patchpointMustFindOptimizedCode = counter == NULL;

    if (patchpointMustFindOptimizedCode)
    {
        osrMethodCode = PatchpointRequiredPolicy(pTransitionBlock, counter, ilOffset, ppInfo, codeInfo, &isNewMethod);
    }
    else
    {
        osrMethodCode = PatchpointOptimizationPolicy(pTransitionBlock, counter, ilOffset, ppInfo, codeInfo, &isNewMethod);
    }

    if (osrMethodCode == (PCODE)NULL)
    {
        _ASSERTE(!patchpointMustFindOptimizedCode);

        // No transition. Return the address past the jump instruction
        // at the call site so the JIT's unconditional jump skips over itself
        // and resumes Tier0 execution.
#if defined(TARGET_AMD64)
        // jmp rax = 2 bytes to skip
        osrMethodCode = ip + 2;
#elif defined(TARGET_ARM64)
        // br xN = 4 bytes
        osrMethodCode = ip + 4;
#elif defined(TARGET_LOONGARCH64)
        // jirl r0, rN, 0 = 4 bytes
        osrMethodCode = ip + 4;
#elif defined(TARGET_RISCV64)
        // jalr x0, xN, 0 = 4 bytes
        osrMethodCode = ip + 4;
#else
#error "Unsupported platform for patchpoint skip address"
#endif
        goto DONE;
    }

    // If we get here, we will transition to OSR code. This can happen
    // either when this hit triggers OSR creation or when an existing OSR
    // method is already available for this patchpoint. The JIT-generated
    // code at the patchpoint handles the actual SP/FP setup and jump.
    {
        const int transitionLogLevel = isNewMethod ? LL_INFO10 : LL_INFO1000;
        LOG((LF_TIEREDCOMPILATION, transitionLogLevel, "Jit_Patchpoint: patchpoint [%d] (0x%p) TRANSITION to ip 0x%p\n", ppId, (void*)ip, (void*)osrMethodCode));
    }

 DONE:
    ::SetLastError(dwLastError);
    return osrMethodCode;
}

#else

FCIMPL2(PCODE, JIT_Patchpoint, int* counter, int ilOffset)
{
    // Stub version if OSR feature is disabled
    //
    // Should not be called.

    UNREACHABLE();
}
FCIMPLEND

FCIMPL1(PCODE, JIT_PatchpointForced, int ilOffset)
{
    // Stub version if OSR feature is disabled
    //
    // Should not be called.

    UNREACHABLE();
}
FCIMPLEND

#endif // FEATURE_ON_STACK_REPLACEMENT

#ifdef FEATURE_PGO

static unsigned HandleHistogramProfileRand()
{
    // Generate a random number (xorshift32)
    //
    // Intentionally simple for faster random. It's stored in TLS to avoid
    // multithread contention.
    //
    static thread_local unsigned s_rng = 100;

    unsigned x = s_rng;
    x ^= x << 13;
    x ^= x >> 17;
    x ^= x << 5;
    s_rng = x;
    return x;
}

template<typename T>
FORCEINLINE static bool CheckSample(T* pIndex, size_t* sampleIndex)
{
    const unsigned S = ICorJitInfo::HandleHistogram32::SIZE;
    const unsigned N = ICorJitInfo::HandleHistogram32::SAMPLE_INTERVAL;
    static_assert(N >= S);
    static_assert((std::is_same<T, uint32_t>::value || std::is_same<T, uint64_t>::value));

    // If table is not yet full, just add entries in
    // and increment the table index.
    //
    T const index = *pIndex;

    if (index < S)
    {
        *sampleIndex = static_cast<size_t>(index);
        *pIndex = index + 1;
        return true;
    }

    unsigned const x = HandleHistogramProfileRand();

    // N is the sampling window size,
    // it should be larger than the table size.
    //
    // If we let N == count then we are building an entire
    // run sample -- probability of update decreases over time.
    // Would be a good strategy for an AOT profiler.
    //
    // But for TieredPGO we would prefer something that is more
    // weighted to recent observations.
    //
    // For S=4, N=128, we'll sample (on average) every 32nd call.
    //
    if ((x % N) >= S)
    {
        return false;
    }

    *sampleIndex = static_cast<size_t>(x % S);
    return true;
}

FCDECL2(void, JIT_ValueProfile32, intptr_t val, ICorJitInfo::ValueHistogram32* valueProfile);
FCIMPL2(void, JIT_ValueProfile32, intptr_t val, ICorJitInfo::ValueHistogram32* valueProfile)
{
    FCALL_CONTRACT;

    size_t sampleIndex;
    if (!CheckSample(&valueProfile->Count, &sampleIndex))
    {
        return;
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(valueProfile);
    PgoManager::VerifyAddress(valueProfile + 1);
#endif

    valueProfile->ValueTable[sampleIndex] = (int32_t)val;
}
FCIMPLEND

FCDECL2(void, JIT_ValueProfile64, intptr_t val, ICorJitInfo::ValueHistogram64* valueProfile);
FCIMPL2(void, JIT_ValueProfile64, intptr_t val, ICorJitInfo::ValueHistogram64* valueProfile)
{
    FCALL_CONTRACT;

    size_t sampleIndex;
    if (!CheckSample(&valueProfile->Count, &sampleIndex))
    {
        return;
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(valueProfile);
    PgoManager::VerifyAddress(valueProfile + 1);
#endif

    valueProfile->ValueTable[sampleIndex] = (int32_t)val;
}
FCIMPLEND

FCDECL2(void, JIT_ClassProfile32, Object *obj, ICorJitInfo::HandleHistogram32* classProfile);
FCIMPL2(void, JIT_ClassProfile32, Object *obj, ICorJitInfo::HandleHistogram32* classProfile)
{
    FCALL_CONTRACT;

    OBJECTREF objRef = ObjectToOBJECTREF(obj);
    VALIDATEOBJECTREF(objRef);

    size_t sampleIndex;
    if (!CheckSample(&classProfile->Count, &sampleIndex) || objRef == NULL)
    {
        return;
    }

    MethodTable* pMT = objRef->GetMethodTable();

    // If the object class is collectible, record an unknown typehandle.
    // We do this instead of recording NULL so that we won't over-estimate
    // the likelihood of known type handles.
    //
    if (pMT->Collectible())
    {
        pMT = (MethodTable*)DEFAULT_UNKNOWN_HANDLE;
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(classProfile);
    PgoManager::VerifyAddress(classProfile + 1);
#endif

    classProfile->HandleTable[sampleIndex] = (CORINFO_CLASS_HANDLE)pMT;
}
FCIMPLEND

// Version of helper above used when the count is 64-bit
FCDECL2(void, JIT_ClassProfile64, Object *obj, ICorJitInfo::HandleHistogram64* classProfile);
FCIMPL2(void, JIT_ClassProfile64, Object *obj, ICorJitInfo::HandleHistogram64* classProfile)
{
    FCALL_CONTRACT;

    OBJECTREF objRef = ObjectToOBJECTREF(obj);
    VALIDATEOBJECTREF(objRef);

    size_t sampleIndex;
    if (!CheckSample(&classProfile->Count, &sampleIndex) || objRef == NULL)
    {
        return;
    }

    MethodTable* pMT = objRef->GetMethodTable();

    if (pMT->Collectible())
    {
        pMT = (MethodTable*)DEFAULT_UNKNOWN_HANDLE;
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(classProfile);
    PgoManager::VerifyAddress(classProfile + 1);
#endif

    classProfile->HandleTable[sampleIndex] = (CORINFO_CLASS_HANDLE)pMT;
}
FCIMPLEND

FCDECL2(void, JIT_DelegateProfile32, Object *obj, ICorJitInfo::HandleHistogram32* methodProfile);
FCIMPL2(void, JIT_DelegateProfile32, Object *obj, ICorJitInfo::HandleHistogram32* methodProfile)
{
    FCALL_CONTRACT;

    OBJECTREF objRef = ObjectToOBJECTREF(obj);
    VALIDATEOBJECTREF(objRef);

    size_t methodSampleIndex;
    if (!CheckSample(&methodProfile->Count, &methodSampleIndex) || objRef == NULL)
    {
        return;
    }

    MethodTable* pMT = objRef->GetMethodTable();

    _ASSERTE(pMT->IsDelegate());

    // Resolve method. We handle only the common "direct" delegate as that is
    // in any case the only one we can reasonably do GDV for.
    // We filter out multicast and unmanaged here.

    DELEGATEREF del = (DELEGATEREF)objRef;
    INT_PTR extraData = del->GetExtraData();

    MethodDesc* pRecordedMD = (MethodDesc*)DEFAULT_UNKNOWN_HANDLE;
    if (COMDelegate::HasSingleTarget(del) && (extraData != DELEGATE_MARKER_UNMANAGEDFPTR))
    {
        MethodDesc* pMD = NULL;
        if (del->GetMethodPtrAux() == (PCODE)NULL)
        {
            pMD = NonVirtualEntry2MethodDesc(del->GetMethodPtr());
        }

        if ((pMD != NULL) && !pMD->GetLoaderAllocator()->IsCollectible() && !pMD->IsDynamicMethod())
        {
            pRecordedMD = pMD;
        }
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(methodProfile);
    PgoManager::VerifyAddress(methodProfile + 1);
#endif

    // If table is not yet full, just add entries in.
    //
    methodProfile->HandleTable[methodSampleIndex] = (CORINFO_METHOD_HANDLE)pRecordedMD;
}
FCIMPLEND

// Version of helper above used when the count is 64-bit
FCDECL2(void, JIT_DelegateProfile64, Object *obj, ICorJitInfo::HandleHistogram64* methodProfile);
FCIMPL2(void, JIT_DelegateProfile64, Object *obj, ICorJitInfo::HandleHistogram64* methodProfile)
{
    FCALL_CONTRACT;

    OBJECTREF objRef = ObjectToOBJECTREF(obj);
    VALIDATEOBJECTREF(objRef);

    size_t methodSampleIndex;
    if (!CheckSample(&methodProfile->Count, &methodSampleIndex) || objRef == NULL)
    {
        return;
    }

    MethodTable* pMT = objRef->GetMethodTable();

    _ASSERTE(pMT->IsDelegate());

    // Resolve method. We handle only the common "direct" delegate as that is
    // in any case the only one we can reasonably do GDV for.
    // We filter out multicast and unmanaged here.

    DELEGATEREF del = (DELEGATEREF)objRef;
    INT_PTR extraData = del->GetExtraData();

    MethodDesc* pRecordedMD = (MethodDesc*)DEFAULT_UNKNOWN_HANDLE;
    if (COMDelegate::HasSingleTarget(del) && (extraData != DELEGATE_MARKER_UNMANAGEDFPTR))
    {
        MethodDesc* pMD = NULL;
        if (del->GetMethodPtrAux() == (PCODE)NULL)
        {
            pMD = NonVirtualEntry2MethodDesc(del->GetMethodPtr());
        }

        if ((pMD != NULL) && !pMD->GetLoaderAllocator()->IsCollectible() && !pMD->IsDynamicMethod())
        {
            pRecordedMD = pMD;
        }
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(methodProfile);
    PgoManager::VerifyAddress(methodProfile + 1);
#endif

    // If table is not yet full, just add entries in.
    //
    methodProfile->HandleTable[methodSampleIndex] = (CORINFO_METHOD_HANDLE)pRecordedMD;
}
FCIMPLEND

FCDECL3(void, JIT_VTableProfile32, Object* obj, MethodDesc* pBaseMD, ICorJitInfo::HandleHistogram32* methodProfile);
FCIMPL3(void, JIT_VTableProfile32, Object* obj, MethodDesc* pBaseMD, ICorJitInfo::HandleHistogram32* methodProfile)
{
    FCALL_CONTRACT;

    OBJECTREF objRef = ObjectToOBJECTREF(obj);
    VALIDATEOBJECTREF(objRef);

    size_t methodSampleIndex;
    if (!CheckSample(&methodProfile->Count, &methodSampleIndex) || objRef == NULL)
    {
        return;
    }

    // Method better be virtual
    _ASSERTE(pBaseMD->IsVirtual());

    // We do not expect to see interface methods here as we cannot efficiently
    // use method handle information for these anyway.
    _ASSERTE(!pBaseMD->IsInterface());

    // Shouldn't be doing this for instantiated methods as they live elsewhere
    _ASSERTE(!pBaseMD->HasMethodInstantiation());

    MethodTable* pMT = objRef->GetMethodTable();

    // Resolve method
    WORD slot = pBaseMD->GetSlot();
    _ASSERTE(slot < pBaseMD->GetMethodTable()->GetNumVirtuals());

    MethodDesc* pMD = pMT->GetMethodDescForSlot_NoThrow(slot);

    MethodDesc* pRecordedMD = (MethodDesc*)DEFAULT_UNKNOWN_HANDLE;
    if (!pMD->GetLoaderAllocator()->IsCollectible() && !pMD->IsDynamicMethod())
    {
        pRecordedMD = pMD;
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(methodProfile);
    PgoManager::VerifyAddress(methodProfile + 1);
#endif

    methodProfile->HandleTable[methodSampleIndex] = (CORINFO_METHOD_HANDLE)pRecordedMD;
}
FCIMPLEND

FCDECL3(void, JIT_VTableProfile64, Object* obj, MethodDesc* pBaseMD, ICorJitInfo::HandleHistogram64* methodProfile);
FCIMPL3(void, JIT_VTableProfile64, Object* obj, MethodDesc* pBaseMD, ICorJitInfo::HandleHistogram64* methodProfile)
{
    FCALL_CONTRACT;

    OBJECTREF objRef = ObjectToOBJECTREF(obj);
    VALIDATEOBJECTREF(objRef);

    size_t methodSampleIndex;
    if (!CheckSample(&methodProfile->Count, &methodSampleIndex) || objRef == NULL)
    {
        return;
    }

    // Method better be virtual
    _ASSERTE(pBaseMD->IsVirtual());

    // We do not expect to see interface methods here as we cannot efficiently
    // use method handle information for these anyway.
    _ASSERTE(!pBaseMD->IsInterface());

    // Shouldn't be doing this for instantiated methods as they live elsewhere
    _ASSERTE(!pBaseMD->HasMethodInstantiation());

    MethodTable* pMT = objRef->GetMethodTable();

    // Resolve method
    WORD slot = pBaseMD->GetSlot();
    _ASSERTE(slot < pBaseMD->GetMethodTable()->GetNumVirtuals());

    MethodDesc* pMD = pMT->GetMethodDescForSlot_NoThrow(slot);

    MethodDesc* pRecordedMD = (MethodDesc*)DEFAULT_UNKNOWN_HANDLE;
    if (!pMD->GetLoaderAllocator()->IsCollectible() && !pMD->IsDynamicMethod())
    {
        pRecordedMD = pMD;
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(methodProfile);
    PgoManager::VerifyAddress(methodProfile + 1);
#endif

    methodProfile->HandleTable[methodSampleIndex] = (CORINFO_METHOD_HANDLE)pRecordedMD;
}
FCIMPLEND

FCDECL2(void, JIT_MethodProfile32, MethodDesc* pExactMD, ICorJitInfo::HandleHistogram32* methodProfile);
FCIMPL2(void, JIT_MethodProfile32, MethodDesc* pExactMD, ICorJitInfo::HandleHistogram32* methodProfile)
{
    FCALL_CONTRACT;

    size_t methodSampleIndex;
    if (!CheckSample(&methodProfile->Count, &methodSampleIndex))
    {
        return;
    }

    _ASSERTE(pExactMD->HasMethodInstantiation());

    MethodDesc* pRecordedMD = (MethodDesc*)DEFAULT_UNKNOWN_HANDLE;
    if (!pExactMD->GetLoaderAllocator()->IsCollectible() && !pExactMD->IsDynamicMethod())
    {
        pRecordedMD = pExactMD;
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(methodProfile);
    PgoManager::VerifyAddress(methodProfile + 1);
#endif

    methodProfile->HandleTable[methodSampleIndex] = (CORINFO_METHOD_HANDLE)pRecordedMD;
}
FCIMPLEND

FCDECL2(void, JIT_MethodProfile64, MethodDesc* pExactMD, ICorJitInfo::HandleHistogram64* methodProfile);
FCIMPL2(void, JIT_MethodProfile64, MethodDesc* pExactMD, ICorJitInfo::HandleHistogram64* methodProfile)
{
    FCALL_CONTRACT;

    size_t methodSampleIndex;
    if (!CheckSample(&methodProfile->Count, &methodSampleIndex))
    {
        return;
    }

    _ASSERTE(pExactMD->HasMethodInstantiation());

    MethodDesc* pRecordedMD = (MethodDesc*)DEFAULT_UNKNOWN_HANDLE;
    if (!pExactMD->GetLoaderAllocator()->IsCollectible() && !pExactMD->IsDynamicMethod())
    {
        pRecordedMD = pExactMD;
    }

#ifdef _DEBUG
    PgoManager::VerifyAddress(methodProfile);
    PgoManager::VerifyAddress(methodProfile + 1);
#endif

    methodProfile->HandleTable[methodSampleIndex] = (CORINFO_METHOD_HANDLE)pRecordedMD;
}
FCIMPLEND

// Helpers for scalable approximate counters
//
// Here threshold = 13 means we count accurately up to 2^13 = 8192 and
// then start counting probabilistically.
//
// See docs/design/features/ScalableApproximateCounting.md
//
FCDECL1(void, JIT_CountProfile32, volatile LONG* pCounter);
FCIMPL1(void, JIT_CountProfile32, volatile LONG* pCounter)
{
    FCALL_CONTRACT;

    LONG count = *pCounter;
    LONG delta = 1;
    DWORD threshold = g_pConfig->TieredPGO_ScalableCountThreshold();

    if (count >= (LONG)(1 << threshold))
    {
        uint32_t logCount;
        minipal_bit_scan_reverse(&logCount, count);

        delta = 1 << (logCount - (threshold - 1));
        const unsigned rand = HandleHistogramProfileRand();
        const bool update = (rand & (delta - 1)) == 0;
        if (!update)
        {
            return;
        }
    }

    InterlockedAdd(pCounter, delta);
}
FCIMPLEND

FCDECL1(void, JIT_CountProfile64, volatile LONG64* pCounter);
FCIMPL1(void, JIT_CountProfile64, volatile LONG64* pCounter)
{
    FCALL_CONTRACT;

    LONG64 count = *pCounter;
    LONG64 delta = 1;
    DWORD threshold = g_pConfig->TieredPGO_ScalableCountThreshold();

    if (count >= (LONG64)(1LL << threshold))
    {
        uint32_t logCount;
        minipal_bit_scan_reverse64(&logCount, count);

        delta = 1LL << (logCount - (threshold - 1));
        const unsigned rand = HandleHistogramProfileRand();
        const bool update = (rand & (delta - 1)) == 0;
        if (!update)
        {
            return;
        }
    }

    InterlockedAdd64(pCounter, delta);
}
FCIMPLEND

#endif // FEATURE_PGO

//========================================================================
//
//      INTEROP HELPERS
//
//========================================================================

#ifdef HOST_64BIT

/**********************************************************************/
/* Fills out portions of an InlinedCallFrame for JIT64    */
/* The idea here is to allocate and initialize the frame to only once, */
/* regardless of how many PInvokes there are in the method            */
Thread * JIT_InitPInvokeFrame(InlinedCallFrame *pFrame)
{
    CONTRACTL
    {
        NOTHROW;
        GC_TRIGGERS;
    } CONTRACTL_END;

    Thread *pThread = GetThread();

    // The JIT messed up and is initializing a frame that is already live on the stack?!?!?!?!
    _ASSERTE(pFrame != pThread->GetFrame());

    pFrame->Init();
    pFrame->m_Next = pThread->GetFrame();

    return pThread;
}

#endif // HOST_64BIT

EXTERN_C void JIT_PInvokeBegin(InlinedCallFrame* pFrame);

#ifdef TARGET_WASMARCH
EXTERN_C void JIT_PInvokeEnd(InlinedCallFrame* pFrame);
#else
FCIMPL1_RAW(void, JIT_PInvokeEnd, InlinedCallFrame* pFrame)
{
    _ASSERTE(pFrame != NULL);
#ifdef TARGET_UNIX
    Thread* pThread = static_cast<Thread*>(pFrame->m_pThread);
    _ASSERTE(pThread == GetThread());
#else
    Thread* pThread = GetThread();
#endif
    _ASSERTE(pThread->GetFrame() == pFrame);

    ASSERT_GC_MODE_SWITCH_PERMITTED();
    pThread->m_fPreemptiveGCDisabled.StoreWithoutBarrier(1);
    if (g_TrapReturningThreads)
    {
        JIT_PInvokeEndRarePath();
    }
    else
    {
        pThread->m_pFrame = pFrame->PtrNextFrame();
    }
}
FCIMPLEND
#endif // TARGET_WASMARCH

// Called at a catch resumption point, once the restore-context unwind has completed and managed
// code is about to run again. This does not touch the thread's GC mode; it only lifts the
// restriction installed before ResumeAfterCatch -- see the comment on t_gcModeSwitchPermitted.
// Only WebAssembly emits a call to this helper, but the definition is unconditional so the helper
// table links everywhere.
EXTERN_C FCDECL0(void, JIT_ResumeAfterCatch);
FCIMPL0(void, JIT_ResumeAfterCatch)
{
    FCALL_CONTRACT;

#ifdef _DEBUG
    t_gcModeSwitchPermitted = true;
#endif // _DEBUG
}
FCIMPLEND

#ifdef DEBUGGING_SUPPORTED
void DebuggerTraceCall(void* returnAddr, void* thunkDataMaybe)
{
    _ASSERTE(CORDebuggerTraceCall());
    _ASSERTE(returnAddr != NULL);

    const BYTE* addr;
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
    addr = (const BYTE*)returnAddr;
    _ASSERTE(thunkDataMaybe == NULL); // Should not be used with portable entrypoints
#else // !FEATURE_PORTABLE_ENTRYPOINTS
    addr = (thunkDataMaybe != NULL) ? (const BYTE*)((UMEntryThunkData*)thunkDataMaybe)->GetManagedTarget() : (const BYTE*)returnAddr;
#endif // FEATURE_PORTABLE_ENTRYPOINTS

    // Some stubs don't call back into user code.
    // In that case, we don't have an address to trace here.
    if (addr != NULL)
    {
        // If the debugger is attached, we use this opportunity to see if
        // we're disabling preemptive GC on the way into the runtime from
        // unmanaged code. We end up here because
        // Increment/DecrementTraceCallCount() will bump
        // g_TrapReturningThreads for us.
        g_pDebugInterface->TraceCall(addr);
    }
}
#endif // DEBUGGING_SUPPORTED

// This is a slower version of the reverse PInvoke enter function.
NOINLINE static void JIT_ReversePInvokeEnterRare(ReversePInvokeFrame* frame, void* returnAddr, void* thunkDataMaybe = NULL)
{
    _ASSERTE(frame != NULL);

    Thread* thread = GetThreadNULLOk();
    if (thread == NULL)
        CREATETHREAD_IF_NULL_FAILFAST(thread, W("Failed to setup new thread during reverse P/Invoke"));

    // Verify the current thread isn't in COOP mode.
    if (thread->PreemptiveGCDisabled())
        ReversePInvokeBadTransition();

    frame->currentThread = thread;

#ifdef PROFILING_SUPPORTED
        if (CORProfilerTrackTransitions())
        {
            ProfilerUnmanagedToManagedTransitionMD(frame->pMD, COR_PRF_TRANSITION_CALL);
        }
#endif

    thread->DisablePreemptiveGC();
#ifdef DEBUGGING_SUPPORTED
    if (CORDebuggerTraceCall())
        DebuggerTraceCall(returnAddr, thunkDataMaybe);
#endif // DEBUGGING_SUPPORTED
}

NOINLINE static void JIT_ReversePInvokeEnterRare2(ReversePInvokeFrame* frame, void* returnAddr, void* thunkDataMaybe = NULL)
{
    frame->currentThread->RareDisablePreemptiveGC();
#ifdef DEBUGGING_SUPPORTED
    if (CORDebuggerTraceCall())
        DebuggerTraceCall(returnAddr, thunkDataMaybe);
#endif // DEBUGGING_SUPPORTED
}

// The following JIT_ReversePInvoke helpers are special.
// They handle setting up Reverse P/Invoke calls and transitioning back to unmanaged code.
// We may not have a managed thread set up in JIT_ReversePInvokeEnter, and the GC mode may be incorrect.
// On x86, SEH handlers are set up and torn down explicitly, so we avoid using dynamic contracts.
// This method uses the correct calling convention and argument layout manually, without relying on standard macros or contracts.
FCIMPL3_RAW(void, JIT_ReversePInvokeEnterTrackTransitions, ReversePInvokeFrame* frame, MethodDesc* pMD, void* thunkDataMaybe)
{
    _ASSERTE(frame != NULL && pMD != NULL);
    _ASSERTE(!pMD->IsILStub() || thunkDataMaybe != NULL);

#ifndef FEATURE_PORTABLE_ENTRYPOINTS
    pMD = (thunkDataMaybe != NULL) ? ((UMEntryThunkData*)thunkDataMaybe)->GetMethod() : pMD;
#endif // !FEATURE_PORTABLE_ENTRYPOINTS
    frame->pMD = pMD;

    Thread* thread = GetThreadNULLOk();

    // If a thread instance exists and is in the
    // correct GC mode attempt a quick transition.
    if (thread != NULL
        && !thread->PreemptiveGCDisabled())
    {
        frame->currentThread = thread;

#ifdef PROFILING_SUPPORTED
        if (CORProfilerTrackTransitions())
        {
            ProfilerUnmanagedToManagedTransitionMD(frame->pMD, COR_PRF_TRANSITION_CALL);
        }
#endif

        // Manually inline the fast path in Thread::DisablePreemptiveGC().
        ASSERT_GC_MODE_SWITCH_PERMITTED();
        thread->m_fPreemptiveGCDisabled.StoreWithoutBarrier(1);
        if (g_TrapReturningThreads != 0)
        {
            // If we're in an IL stub, we want to trace the address of the target method,
            // not the next instruction in the stub.
            JIT_ReversePInvokeEnterRare2(frame, _ReturnAddress(), thunkDataMaybe);
        }
    }
    else
    {
        // If we're in an IL stub, we want to trace the address of the target method,
        // not the next instruction in the stub.
        JIT_ReversePInvokeEnterRare(frame, _ReturnAddress(), thunkDataMaybe);
    }

#if defined(TARGET_X86) && defined(TARGET_WINDOWS)
    frame->m_ExReg.Handler = (PEXCEPTION_ROUTINE)ProcessCLRException;
    INSTALL_SEH_RECORD(&frame->m_ExReg);
#endif
}
FCIMPLEND

FCIMPL1_RAW(void, JIT_ReversePInvokeEnter, ReversePInvokeFrame* frame)
{
    _ASSERTE(frame != NULL);

    Thread* thread = GetThreadNULLOk();

    // If a thread instance exists and is in the
    // correct GC mode attempt a quick transition.
    if (thread != NULL
        && !thread->PreemptiveGCDisabled())
    {
        frame->currentThread = thread;

        // Manually inline the fast path in Thread::DisablePreemptiveGC().
        ASSERT_GC_MODE_SWITCH_PERMITTED();
        thread->m_fPreemptiveGCDisabled.StoreWithoutBarrier(1);
        if (g_TrapReturningThreads != 0)
        {
            JIT_ReversePInvokeEnterRare2(frame, _ReturnAddress());
        }
    }
    else
    {
        JIT_ReversePInvokeEnterRare(frame, _ReturnAddress());
    }

#if defined(TARGET_X86) && defined(TARGET_WINDOWS)
    frame->m_ExReg.Handler = (PEXCEPTION_ROUTINE)ProcessCLRException;
    INSTALL_SEH_RECORD(&frame->m_ExReg);
#endif
}
FCIMPLEND

FCIMPL1_RAW(void, JIT_ReversePInvokeExitTrackTransitions, ReversePInvokeFrame* frame)
{
    _ASSERTE(frame != NULL);
    _ASSERTE(frame->currentThread == GetThread());

    // Manually inline the fast path in Thread::EnablePreemptiveGC().
    // This is a trade off with GC suspend performance. We are opting
    // to make this exit faster.
    ASSERT_GC_MODE_SWITCH_PERMITTED();
    frame->currentThread->m_fPreemptiveGCDisabled.StoreWithoutBarrier(0);

#if defined(TARGET_X86) && defined(TARGET_WINDOWS)
    UNINSTALL_SEH_RECORD(&frame->m_ExReg);
#endif

#ifdef PROFILING_SUPPORTED
    if (CORProfilerTrackTransitions())
    {
        ProfilerManagedToUnmanagedTransitionMD(frame->pMD, COR_PRF_TRANSITION_RETURN);
    }
#endif
}
FCIMPLEND

FCIMPL1_RAW(void, JIT_ReversePInvokeExit, ReversePInvokeFrame* frame)
{
    _ASSERTE(frame != NULL);
    _ASSERTE(frame->currentThread == GetThread());

    // Manually inline the fast path in Thread::EnablePreemptiveGC().
    // This is a trade off with GC suspend performance. We are opting
    // to make this exit faster.
    ASSERT_GC_MODE_SWITCH_PERMITTED();
    frame->currentThread->m_fPreemptiveGCDisabled.StoreWithoutBarrier(0);

#if defined(TARGET_X86) && defined(TARGET_WINDOWS)
    UNINSTALL_SEH_RECORD(&frame->m_ExReg);
#endif
}
FCIMPLEND

// These do take args but have a custom calling convention.
EXTERN_C void JIT_ValidateIndirectCall();
EXTERN_C void JIT_DispatchIndirectCall();

EXTERN_C void JIT_InterfaceLookupForSlot();
EXTERN_C void JIT_InterfaceDispatchForSlot();

//========================================================================
//
//      JIT HELPERS INITIALIZATION
//
//========================================================================

// verify consistency of jithelpers.h and corinfo.h
enum __CorInfoHelpFunc {
#define JITHELPER(code, pfnHelper, sig) __##code,
#include "jithelpers.h"
};
#define JITHELPER(code, pfnHelper, sig) static_assert((int)__##code == (int)code);
#include "jithelpers.h"

#ifdef _DEBUG
#define HELPERDEF(code, lpv, isDynamicHelper) { (PCODE)(lpv), #code, isDynamicHelper },
#elif defined(TARGET_WASMARCH)
#define HELPERDEF(code, lpv, isDynamicHelper) { (PCODE)(lpv), isDynamicHelper },
#else // !_DEBUG
#define HELPERDEF(code, lpv, isDynamicHelper) { (PCODE)(lpv) },
#endif // !_DEBUG

// static helpers - constant array
const VMHELPDEF hlpFuncTable[CORINFO_HELP_COUNT] =
{
#define JITHELPER(code, pfnHelper, binderId) HELPERDEF(code, pfnHelper, false)
#define DYNAMICJITHELPER(code, pfnHelper, binderId) HELPERDEF(code, 1 + DYNAMIC_##code, true)
#include "jithelpers.h"
};

#ifdef FEATURE_PORTABLE_ENTRYPOINTS
// Collection of entry points for JIT helpers
PCODE hlpFuncEntryPoints[CORINFO_HELP_COUNT] = {};
#endif // FEATURE_PORTABLE_ENTRYPOINTS

// dynamic helpers - filled in at runtime - See definition of DynamicCorInfoHelpFunc.
VMHELPDEF hlpDynamicFuncTable[DYNAMIC_CORINFO_HELP_COUNT] =
{
#define JITHELPER(code, pfnHelper, binderId)
#define DYNAMICJITHELPER(code, pfnHelper, binderId) HELPERDEF(DYNAMIC_##code, pfnHelper, true)
#include "jithelpers.h"
};

// dynamic helpers to Binder ID mapping - See definition of DynamicCorInfoHelpFunc.
static const BinderMethodID hlpDynamicToBinderMap[DYNAMIC_CORINFO_HELP_COUNT] =
{
#define JITHELPER(code, pfnHelper, binderId)
#define DYNAMICJITHELPER(code, pfnHelper, binderId) (pfnHelper != NULL) ? (BinderMethodID)METHOD__NIL : (BinderMethodID)binderId, // If pre-compiled code is provided for a jit helper, prefer that over the IL implementation
#include "jithelpers.h"
};

bool VMHELPDEF::IsDynamicHelper(DynamicCorInfoHelpFunc* dynamicFtnNum) const
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(dynamicFtnNum != nullptr);

    size_t dynamicFtnNumMaybe = (size_t)pfnHelper - 1;

    bool isDynamic;
#ifdef TARGET_WASMARCH
    // Functions on Wasm are ordinal values, not memory addresses.
    // On Wasm, we need some metadata to indicate whether the helper is a dynamic helper.
    isDynamic = _isDynamicHelper;
#else // !TARGET_WASMARCH
    // If pfnHelper is an index into the dynamic helper table, it should be less
    // than DYNAMIC_CORINFO_HELP_COUNT.
    isDynamic = (dynamicFtnNumMaybe < DYNAMIC_CORINFO_HELP_COUNT);
#endif // TARGET_WASMARCH

#if defined(_DEBUG) || defined(TARGET_WASMARCH)
    _ASSERTE(isDynamic == _isDynamicHelper);
#endif // _DEBUG || TARGET_WASMARCH

    if (isDynamic)
        *dynamicFtnNum = (DynamicCorInfoHelpFunc)dynamicFtnNumMaybe;

    return isDynamic;
}

// Set the JIT helper function in the helper table
// Handles the case where the function does not reside in mscorwks.dll

void _SetJitHelperFunction(DynamicCorInfoHelpFunc ftnNum, void * pFunc)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    _ASSERTE(ftnNum < DYNAMIC_CORINFO_HELP_COUNT);

    LOG((LF_JIT, LL_INFO1000000, "Setting JIT dynamic helper %3d (%s) to %p\n",
        ftnNum, hlpDynamicFuncTable[ftnNum].name, pFunc));

    hlpDynamicFuncTable[ftnNum].pfnHelper = (PCODE)pFunc;
}

VMAUXILIARYSYMBOLDEF hlpAuxiliarySymbolTable[MAX_AUXILIARY_SYMBOLS];
DWORD g_auxiliarySymbolCount = 0;

void SetAuxiliarySymbol(void* pFunc, const char* name)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
    }
    CONTRACTL_END;

    _ASSERTE(g_auxiliarySymbolCount < MAX_AUXILIARY_SYMBOLS);
    hlpAuxiliarySymbolTable[g_auxiliarySymbolCount].pfnAuxiliarySymbol = (PCODE)pFunc;
    hlpAuxiliarySymbolTable[g_auxiliarySymbolCount].name = name;
    g_auxiliarySymbolCount++;
}

PCODE LoadDynamicJitHelper(DynamicCorInfoHelpFunc ftnNum)
{
    STANDARD_VM_CONTRACT;

    _ASSERTE(ftnNum < DYNAMIC_CORINFO_HELP_COUNT);

    MethodDesc* pMD = NULL;
    PCODE helper = VolatileLoad(&hlpDynamicFuncTable[ftnNum].pfnHelper);
    if (helper == (PCODE)NULL)
    {
        BinderMethodID binderId = hlpDynamicToBinderMap[ftnNum];

        LOG((LF_JIT, LL_INFO1000000, "Loading JIT dynamic helper %3d (%s) to binderID %u\n",
            ftnNum, hlpDynamicFuncTable[ftnNum].name, binderId));

        if (binderId == METHOD__NIL)
            return {};

        pMD = CoreLibBinder::GetMethod(binderId);
        PCODE pFunc = pMD->GetMultiCallableAddrOfCode();
        InterlockedCompareExchangeT<PCODE>(&hlpDynamicFuncTable[ftnNum].pfnHelper, (PCODE)pFunc, (PCODE)NULL);
    }

    return hlpDynamicFuncTable[ftnNum].pfnHelper;
}

bool HasILBasedDynamicJitHelper(DynamicCorInfoHelpFunc ftnNum)
{
    LIMITED_METHOD_CONTRACT;

    _ASSERTE(ftnNum < DYNAMIC_CORINFO_HELP_COUNT);

    return (METHOD__NIL != hlpDynamicToBinderMap[ftnNum]);
}

MethodDesc* GetMethodDescForILBasedDynamicJitHelper(DynamicCorInfoHelpFunc ftnNum)
{
    WRAPPER_NO_CONTRACT;
    _ASSERTE(HasILBasedDynamicJitHelper(ftnNum));
    return CoreLibBinder::GetMethod(hlpDynamicToBinderMap[ftnNum]);
}

bool IndirectionAllowedForJitHelper(CorInfoHelpFunc ftnNum)
{
    STANDARD_VM_CONTRACT;

    _ASSERTE(ftnNum < CORINFO_HELP_COUNT);

    if (
#define DYNAMICJITHELPER(code,fn,binderId)
#define JITHELPER(code,fn,binderId)
#define DYNAMICJITHELPER_NOINDIRECT(code,fn,binderId) (code == ftnNum) ||
#include "jithelpers.h"
        false)
    {
        return false;
    }

    return true;
}
