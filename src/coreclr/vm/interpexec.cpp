// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifdef FEATURE_INTERPRETER

#include <limits>
#include <functional>

#include "threads.h"
#include "gcenv.h"
#include "interpexec.h"
#include "frames.h"
#include "virtualcallstub.h"
#include "comdelegate.h"
#include "gchelpers.inl"
#include "arraynative.inl"

#ifdef TARGET_WASMARCH
extern "C" void SamplingProfiler_OnSamplepoint();
#endif

#if defined(TARGET_BROWSER) && defined(PERFTRACING_DISABLE_THREADS)
#include "wasm/browserprofiler.h"
#endif

// for numeric_limits
#include <limits>
#include <functional>
#include <atomic>

// Compiler reordering barrier. Prevents the compiler from moving memory accesses across this
// point. It emits no instructions and provides no CPU or cross-thread ordering; use it only to
// order accesses with respect to asynchronous interruption on the SAME thread, such as a stack
// overflow or other hardware-exception handler.
static inline void CompilerBarrier()
{
    std::atomic_signal_fence(std::memory_order_acq_rel);
}

struct InterpDispatchCacheEntry
{
    // MethodTable of the calling object
    MethodTable* pMT;
    size_t dispatchToken;
    // Resolved target MethodDesc
    MethodDesc* pTargetMD;
    // Used for linking dead entries for cleanup during GC
    InterpDispatchCacheEntry* pNextDead;

    InterpDispatchCacheEntry(MethodTable* pMT, size_t dispatchToken, MethodDesc* pTargetMD)
    {
        this->pMT = pMT;
        this->dispatchToken = dispatchToken;
        this->pTargetMD = pTargetMD;
        pNextDead = nullptr;
    }
};

#define DISPATCH_CACHE_BITS 12
#define DISPATCH_CACHE_SIZE (1 << DISPATCH_CACHE_BITS)
#define DISPATCH_CACHE_MASK (DISPATCH_CACHE_SIZE - 1)

// A simple hash table that caches virtual method dispatch results.
// Maps (DispatchToken, MethodTable*) to MethodDesc*.
struct InterpDispatchCache
{
    InterpDispatchCacheEntry* m_cache[DISPATCH_CACHE_SIZE];
    // List of dead entries to be freed at GC time
    InterpDispatchCacheEntry* m_pDeadList;

    MethodDesc* Lookup(size_t dispatchToken, void* pMT, uint16_t dispatchTokenHash)
    {
        LIMITED_METHOD_CONTRACT;

        size_t idx = Hash(dispatchToken, pMT, dispatchTokenHash);

        InterpDispatchCacheEntry* pEntry = VolatileLoadWithoutBarrier(&m_cache[idx]);
        // Data dependency ensures field reads are ordered after loading of `pEntry`
        // The entry struct is immutable once created, so these reads are safe
        if (pEntry != nullptr && pEntry->pMT == pMT && pEntry->dispatchToken == dispatchToken)
            return pEntry->pTargetMD;

        return NULL;
    }

    void Insert(size_t dispatchToken, MethodTable* pMT, MethodDesc* pTargetMD, uint16_t dispatchTokenHash)
    {
        LIMITED_METHOD_CONTRACT;

        size_t idx = Hash(dispatchToken, pMT, dispatchTokenHash);

        InterpDispatchCacheEntry* pNewEntry = new (nothrow) InterpDispatchCacheEntry(pMT, dispatchToken, pTargetMD);
        if (pNewEntry == nullptr)
            return;

        // CAS has release semantics, so the fields of the entry have correct
        // values once the entry is published. If CAS succeeds, we own the old
        // entry for freeing
        InterpDispatchCacheEntry* pOldEntry = InterlockedExchangeT(&m_cache[idx], pNewEntry);

        if (pOldEntry != nullptr)
            AddToDeadList(pOldEntry);
    }

    // Called during GC sync point to free dead entries
    // At this point, no other threads are running, so it is safe to free
    void ReclaimDeadEntries()
    {
        LIMITED_METHOD_CONTRACT;

        InterpDispatchCacheEntry* pDeadList = VolatileLoadWithoutBarrier(&m_pDeadList);

        while (pDeadList != nullptr)
        {
            InterpDispatchCacheEntry* pNext = pDeadList->pNextDead;
            delete pDeadList;
            pDeadList = pNext;
        }

        VolatileStoreWithoutBarrier(&m_pDeadList, (InterpDispatchCacheEntry*)nullptr);
    }

    // Add an entry to the dead list for later cleanup
    void AddToDeadList(InterpDispatchCacheEntry* pEntry)
    {
        LIMITED_METHOD_CONTRACT;

        InterpDispatchCacheEntry* pOldHead;
        do
        {
            pOldHead = VolatileLoadWithoutBarrier(&m_pDeadList);
            pEntry->pNextDead = pOldHead;
        }
        while (InterlockedCompareExchangeT(&m_pDeadList, pEntry, pOldHead) != pOldHead);
    }

    // Same as VSD DispatchCache's HashToken + HashMT
    static uint16_t Hash(size_t dispatchToken, void* pMT, uint16_t dispatchTokenHash)
    {
        LIMITED_METHOD_CONTRACT;

        size_t mtHash = (size_t)pMT;
        mtHash = (((mtHash >> DISPATCH_CACHE_BITS) + mtHash) >> LOG2_PTRSIZE) & DISPATCH_CACHE_MASK;

        uint16_t hash = (uint16_t)mtHash;
        hash ^= (dispatchTokenHash & DISPATCH_CACHE_MASK);

        return hash;
    }

    void ClearEntriesForLoaderAllocator(LoaderAllocator* pLoaderAllocator)
    {
        LIMITED_METHOD_CONTRACT;

        for (size_t i = 0; i < DISPATCH_CACHE_SIZE; i++)
        {
            InterpDispatchCacheEntry* pEntry = VolatileLoadWithoutBarrier(&m_cache[i]);
            if (pEntry == nullptr)
                continue;

            if (pEntry->pMT->GetLoaderAllocator() == pLoaderAllocator ||
                pEntry->pTargetMD->GetLoaderAllocator() == pLoaderAllocator)
            {
                VolatileStoreWithoutBarrier(&m_cache[i], (InterpDispatchCacheEntry*)nullptr);
                // Given the EE is suspended, we can free the entry without worrying about races
                delete pEntry;
            }
        }
    }
};

// Global interpreter dispatch cache instance
static InterpDispatchCache g_InterpDispatchCache;

// Called during GC, when we are guaranteed no entry is being used by any thread.
void InterpDispatchCache_ReclaimAll()
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_COOPERATIVE;
        // Should only be called during a GC suspension
        PRECONDITION(Debug_IsLockedViaThreadSuspension());
    }
    CONTRACTL_END;

    g_InterpDispatchCache.ReclaimDeadEntries();
}

// Clear entries that reference types/methods from the given LoaderAllocator.
// Called during collectible assembly unload when the EE is suspended.
void InterpDispatchCache_ClearForLoaderAllocator(LoaderAllocator* pLoaderAllocator)
{
    g_InterpDispatchCache.ClearEntriesForLoaderAllocator(pLoaderAllocator);
}

static size_t CreateDispatchTokenForMethod(MethodDesc* pMD)
{
    WRAPPER_NO_CONTRACT;

    uint32_t slotNumber = pMD->GetSlot();

    if (pMD->IsInterface())
    {
        // For interface methods, get the interface's TypeID
        MethodTable* pInterfaceMT = pMD->GetMethodTable();
        uint32_t typeID = pInterfaceMT->GetTypeID();
        return DispatchToken::CreateDispatchToken(typeID, slotNumber).To_SIZE_T();
    }
    else
    {
        // For non-interface virtual methods, use TYPE_ID_THIS_CLASS
        return DispatchToken::CreateDispatchToken(slotNumber).To_SIZE_T();
    }
}

// Call invoker helpers provided by platform.
void InvokeManagedMethod(MethodDesc *pMD, int8_t *pArgs, int8_t *pRet, PCODE target, Object** pContinuationRet);
void InvokeUnmanagedMethod(MethodDesc *targetMethod, int8_t *pArgs, int8_t *pRet, PCODE callTarget);
void InvokeCalliStub(PCODE ftn, InterpreterCalliCookie cookie, int8_t *pArgs, int8_t *pRet, Object** pContinuationRet);
void InvokeUnmanagedCalli(PCODE ftn, InterpreterCalliCookie cookie, int8_t *pArgs, int8_t *pRet);
void InvokeDelegateInvokeMethod(MethodDesc *pMDDelegateInvoke, int8_t *pArgs, int8_t *pRet, PCODE target, Object** pContinuationRet);
InterpreterCalliCookie GetCookieForCalliSig(MetaSig metaSig, MethodDesc *pContextMD);
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
InterpreterCalliCookie GetCookieForManagedMethod(MethodDesc *pMD);
#endif // FEATURE_PORTABLE_ENTRYPOINTS
extern "C" PCODE CID_VirtualOpenDelegateDispatch(TransitionBlock * pTransitionBlock);

// Filter to ignore SEH exceptions representing C++ exceptions.
LONG IgnoreCppExceptionFilter(PEXCEPTION_POINTERS pExceptionInfo, PVOID pv)
{
    return (pExceptionInfo->ExceptionRecord->ExceptionCode == EXCEPTION_MSVC)
        ? EXCEPTION_CONTINUE_SEARCH
        : EXCEPTION_EXECUTE_HANDLER;
}

template<typename Function>
std::invoke_result_t<Function> CallWithSEHWrapper(Function function)
{
    struct Local
    {
        Function function;
        std::invoke_result_t<Function> result;
    } local { function };

    PAL_TRY(Local *, pParam, &local)
    {
        pParam->result = pParam->function();
    }
    PAL_EXCEPT_FILTER(IgnoreCppExceptionFilter)
    {
        // There can be both C++ (thrown by the COMPlusThrow) and managed exceptions thrown
        // from the called method's call chain.
        // We need to process only managed ones here, the C++ ones are handled by the
        // INSTALL_/UNINSTALL_UNWIND_AND_CONTINUE_HANDLER in the InterpExecMethod.
        // The managed ones are represented by SEH exception, which cannot be handled there
        // because it is not possible to handle both SEH and C++ exceptions in the same frame.
        GCX_COOP_NO_DTOR();
        OBJECTREF ohThrowable = GetThread()->LastThrownObject();
        DispatchManagedException(ohThrowable);
    }
    PAL_ENDTRY

    return local.result;
}

// Use the NOINLINE to ensure that the InlinedCallFrame in this method is a lower stack address than any InterpMethodContextFrame values.
NOINLINE
void InvokeUnmanagedMethodWithTransition(MethodDesc *targetMethod, int8_t *stack, InterpMethodContextFrame *pFrame, int8_t *pArgs, int8_t *pRet, PCODE callTarget)
{
    InlinedCallFrame inlinedCallFrame;
    inlinedCallFrame.m_pCallerReturnAddress = (TADDR)pFrame->ip;
    inlinedCallFrame.m_pCallSiteSP = pFrame;
    inlinedCallFrame.m_pCalleeSavedFP = (TADDR)stack;
    inlinedCallFrame.m_pThread = GetThread();
    inlinedCallFrame.m_Datum = NULL;
    inlinedCallFrame.Push();

    struct Param
    {
        MethodDesc *targetMethod;
        int8_t *pArgs;
        int8_t *pRet;
        PCODE callTarget;
    }
    param = { targetMethod, pArgs, pRet, callTarget };

    PAL_TRY(Param *, pParam, &param)
    {
        GCX_PREEMP_NO_DTOR();
        // WASM-TODO: Handle unmanaged calling conventions
        InvokeManagedMethod(pParam->targetMethod, pParam->pArgs, pParam->pRet, pParam->callTarget, NULL);
        GCX_PREEMP_NO_DTOR_END();
    }
    PAL_EXCEPT_FILTER(IgnoreCppExceptionFilter)
    {
        // There can be both C++ (thrown by the COMPlusThrow) and managed exceptions thrown
        // from the native method (QCALL) call chain.
        // We need to process only managed ones here, the C++ ones are handled by the
        // INSTALL_/UNINSTALL_UNWIND_AND_CONTINUE_HANDLER in the InterpExecMethod.
        // The managed ones are represented by SEH exception, which cannot be handled there
        // because it is not possible to handle both SEH and C++ exceptions in the same frame.
        GCX_COOP_NO_DTOR();
        OBJECTREF ohThrowable = GetThread()->LastThrownObject();
        DispatchManagedException(ohThrowable);
    }
    PAL_ENDTRY

    inlinedCallFrame.Pop();
}

NOINLINE
void InvokeUnmanagedCalliWithTransition(PCODE ftn, InterpreterCalliCookie cookie, int8_t *stack, InterpMethodContextFrame *pFrame, int8_t *pArgs, int8_t *pRet)
{
    CONTRACTL
    {
        THROWS;
        MODE_COOPERATIVE;
        PRECONDITION(CheckPointer((void*)ftn));
        PRECONDITION(CheckPointer(cookie));
    }
    CONTRACTL_END

    InlinedCallFrame inlinedCallFrame;
    inlinedCallFrame.m_pCallerReturnAddress = (TADDR)pFrame->ip;
    inlinedCallFrame.m_pCallSiteSP = pFrame;
    inlinedCallFrame.m_pCalleeSavedFP = (TADDR)stack;
    inlinedCallFrame.m_pThread = GetThread();
    inlinedCallFrame.m_Datum = NULL;
    inlinedCallFrame.Push();
    {
        GCX_PREEMP_REGION_BEGIN();
#ifdef PROFILING_SUPPORTED
        if (CORProfilerTrackTransitions() && !pFrame->startIp->Method->methodHnd->IsILStub() && !pFrame->startIp->Method->methodHnd->IsPInvoke())
        {
            ProfilerManagedToUnmanagedTransitionMD(pFrame->startIp->Method->methodHnd, COR_PRF_TRANSITION_CALL);
        }
#endif
        InvokeUnmanagedCalli(ftn, cookie, pArgs, pRet);
#ifdef PROFILING_SUPPORTED
        if (CORProfilerTrackTransitions() && !pFrame->startIp->Method->methodHnd->IsILStub() && !pFrame->startIp->Method->methodHnd->IsPInvoke())
        {
            ProfilerUnmanagedToManagedTransitionMD(pFrame->startIp->Method->methodHnd, COR_PRF_TRANSITION_CALL);
        }
#endif
        GCX_PREEMP_REGION_END();
    }
    inlinedCallFrame.Pop();
}

#ifndef TARGET_WASMARCH
#include "callstubgenerator.h"

static CallStubHeader *UpdateCallStubForMethod(MethodDesc *pMD, PCODE target)
{
    CONTRACTL
    {
        THROWS;
        MODE_ANY;
        PRECONDITION(CheckPointer(pMD));
    }
    CONTRACTL_END

    CallStubHeader *header;

    GCX_PREEMP_REGION_BEGIN();

    CallStubGenerator callStubGenerator;

    AllocMemTracker amTracker;
    header = callStubGenerator.GenerateCallStub(pMD, &amTracker, true /* interpreterToNative */);

    if (target != (PCODE)NULL)
    {
        header->SetTarget(target);
    }

    if (pMD->SetCalliCookie(header))
    {
        amTracker.SuppressRelease();
    }
    else
    {
        // We have lost the race for generating the header, use the one that was generated by another thread
        // and let the amTracker release the memory of the one we generated.
        header = pMD->GetCalliCookie();
    }

    GCX_PREEMP_REGION_END();

    return header;
}

MethodDesc* GetTargetPInvokeMethodDesc(PCODE target)
{
    CONTRACTL
    {
        THROWS;
        MODE_ANY;
        PRECONDITION(CheckPointer((void*)target));
    }
    CONTRACTL_END

    MethodDesc *pResult = NULL;

    GCX_PREEMP_REGION_BEGIN();

    RangeSection * pRS = ExecutionManager::FindCodeRange(target, ExecutionManager::GetScanFlags());
    if (pRS != NULL && pRS->_flags & RangeSection::RANGE_SECTION_RANGELIST)
    {
        if (pRS->_pRangeList->GetCodeBlockKind() == STUB_CODE_BLOCK_STUBPRECODE)
        {
            if (((StubPrecode*)target)->GetType() == PRECODE_PINVOKE_IMPORT)
            {
                pResult = dac_cast<PTR_MethodDesc>(((PInvokeImportPrecode*)target)->GetMethodDesc());
            }
        }
    }

    GCX_PREEMP_REGION_END();

    return pResult;
}

static NOINLINE CallStubHeader *InvokeManagedMethodHelper(MethodDesc *pMD, PCODE target)
{
    CONTRACTL
    {
        THROWS;
        MODE_ANY;
        PRECONDITION(CheckPointer(pMD));
    }
    CONTRACTL_END

    CallStubHeader *pResult;
    GCX_PREEMP_REGION_BEGIN();
    pResult = UpdateCallStubForMethod(pMD, target == (PCODE)NULL ? pMD->GetMultiCallableAddrOfCode(CORINFO_ACCESS_ANY) : target);
    GCX_PREEMP_REGION_END();
    return pResult;
}

void InvokeManagedMethod(MethodDesc *pMD, int8_t *pArgs, int8_t *pRet, PCODE target, Object** pContinuationRet)
{
    CONTRACTL
    {
        THROWS;
        MODE_ANY;
        PRECONDITION(CheckPointer(pMD));
        PRECONDITION(CheckPointer(pArgs));
        PRECONDITION(CheckPointer(pRet));
    }
    CONTRACTL_END

    CallStubHeader *pHeader = pMD->GetCalliCookie();
    if (pHeader == NULL)
    {
        pHeader = InvokeManagedMethodHelper(pMD, target);
    }

    if (target != (PCODE)NULL)
    {
        PCODE headerTarget = pHeader->GetTarget();
        if (target != headerTarget)
        {
#ifdef DEBUG
            // For pinvokes we may have a PInvokeImportPrecode as a pointer, and need to use passed in target preferentially
            // Since on multiple threads we may be racing to use this method, it is possible that the current target could be
            // the PInvokeImportPrecode or the actual target method, so we should allow either of them to match.
            MethodDesc *pMDTarget = GetTargetPInvokeMethodDesc(target);
            MethodDesc *pMDHeaderTarget = GetTargetPInvokeMethodDesc(headerTarget);

            _ASSERTE(pMDTarget == NULL || pMDHeaderTarget == NULL);
            _ASSERTE(pMDTarget == NULL || pMDTarget == pMD);
            _ASSERTE(pMDHeaderTarget == NULL || pMDHeaderTarget == pMD);
#endif // DEBUG
            pHeader->SetTarget(target);
        }
    }

    Object* continuationUnused = NULL;
    if (!pHeader->HasContinuationRet)
    {
        pContinuationRet = &continuationUnused;
    }

    pHeader->Invoke(pHeader->Routines, pArgs, pRet, pHeader->TotalStackSize, pContinuationRet);
}

void InvokeUnmanagedMethod(MethodDesc *targetMethod, int8_t *pArgs, int8_t *pRet, PCODE callTarget)
{
    InvokeManagedMethod(targetMethod, pArgs, pRet, callTarget, NULL);
}

static NOINLINE CallStubHeader *InvokeDelegateInvokeMethodHelper(MethodDesc *pMDDelegateInvoke)
{
    CONTRACTL
    {
        THROWS;
        MODE_ANY;
        PRECONDITION(CheckPointer(pMDDelegateInvoke));
    }
    CONTRACTL_END

    CallStubHeader *pResult;
    GCX_PREEMP_REGION_BEGIN();
    pResult = UpdateCallStubForMethod(pMDDelegateInvoke, (PCODE)pMDDelegateInvoke->GetMultiCallableAddrOfCode(CORINFO_ACCESS_ANY));
    GCX_PREEMP_REGION_END();
    return pResult;
}

void InvokeDelegateInvokeMethod(MethodDesc *pMDDelegateInvoke, int8_t *pArgs, int8_t *pRet, PCODE target, Object** pContinuationRet)
{
    CONTRACTL
    {
        THROWS;
        MODE_COOPERATIVE;
        PRECONDITION(CheckPointer(pMDDelegateInvoke));
        PRECONDITION(CheckPointer(pArgs));
        PRECONDITION(CheckPointer(pRet));
    }
    CONTRACTL_END

    CallStubHeader *stubHeaderTemplate = pMDDelegateInvoke->GetCalliCookie();
    if (stubHeaderTemplate == NULL)
    {
        stubHeaderTemplate = InvokeDelegateInvokeMethodHelper(pMDDelegateInvoke);
    }

    // CallStubHeaders encode their destination addresses in the Routines array, so they need to be
    // copied to a local buffer before we can actually set their target address.
    size_t templateSize = stubHeaderTemplate->GetSize();
    uint8_t* actualCallStub = (uint8_t*)alloca(templateSize);
    memcpy(actualCallStub, stubHeaderTemplate, templateSize);
    CallStubHeader *pHeader = (CallStubHeader*)actualCallStub;
    pHeader->SetTarget(target); // The method to call

    Object* continuationUnused = NULL;
    if (!pHeader->HasContinuationRet)
    {
        pContinuationRet = &continuationUnused;
    }

    pHeader->Invoke(pHeader->Routines, pArgs, pRet, pHeader->TotalStackSize, pContinuationRet);
}

void InvokeUnmanagedCalli(PCODE ftn, InterpreterCalliCookie cookie, int8_t *pArgs, int8_t *pRet)
{
    CONTRACTL
    {
        THROWS;
        MODE_ANY;
        PRECONDITION(CheckPointer((void*)ftn));
        PRECONDITION(CheckPointer(cookie));
    }
    CONTRACTL_END

    // CallStubHeaders encode their destination addresses in the Routines array, so they need to be
    // copied to a local buffer before we can actually set their target address.
    CallStubHeader* stubHeaderTemplate = (CallStubHeader*)cookie;
    size_t templateSize = stubHeaderTemplate->GetSize();
    uint8_t* actualCallStub = (uint8_t*)alloca(templateSize);
    memcpy(actualCallStub, stubHeaderTemplate, templateSize);
    CallStubHeader *pHeader = (CallStubHeader*)actualCallStub;
    pHeader->SetTarget(ftn); // The method to call
    Object* continuationUnused = NULL;

    pHeader->Invoke(pHeader->Routines, pArgs, pRet, pHeader->TotalStackSize, &continuationUnused);
}

void InvokeCalliStub(PCODE ftn, InterpreterCalliCookie cookie, int8_t *pArgs, int8_t *pRet, Object** pContinuationRet)
{
    CONTRACTL
    {
        THROWS;
        MODE_ANY;
        PRECONDITION(CheckPointer((void*)ftn));
        PRECONDITION(CheckPointer(cookie));
    }
    CONTRACTL_END

    // CallStubHeaders encode their destination addresses in the Routines array, so they need to be
    // copied to a local buffer before we can actually set their target address.
    CallStubHeader* stubHeaderTemplate = (CallStubHeader*)cookie;
    size_t templateSize = stubHeaderTemplate->GetSize();
    uint8_t* actualCallStub = (uint8_t*)alloca(templateSize);
    memcpy(actualCallStub, stubHeaderTemplate, templateSize);
    CallStubHeader *pHeader = (CallStubHeader*)actualCallStub;
    pHeader->SetTarget(ftn); // The method to call

    Object* continuationUnused = NULL;
    if (!pHeader->HasContinuationRet)
    {
        pContinuationRet = &continuationUnused;
    }

    pHeader->Invoke(pHeader->Routines, pArgs, pRet, pHeader->TotalStackSize, pContinuationRet);
}

InterpreterCalliCookie GetCookieForCalliSig(MetaSig metaSig, MethodDesc *pContextMD)
{
    STANDARD_VM_CONTRACT;

    CallStubGenerator callStubGenerator;
    return callStubGenerator.GenerateCallStubForSig(metaSig, pContextMD);
}

// Create call stub for calling interpreted methods from JITted/AOTed code.
CallStubHeader *CreateNativeToInterpreterCallStub(InterpMethod* pInterpMethod)
{
    CallStubGenerator callStubGenerator;
    CallStubHeader *pHeader = VolatileLoadWithoutBarrier(&pInterpMethod->pCallStub);
    if (pHeader != NULL)
    {
        return pHeader;
    }
    GCX_PREEMP_REGION_BEGIN();

    AllocMemTracker amTracker;
    pHeader = callStubGenerator.GenerateCallStub(pInterpMethod->methodHnd, &amTracker, false /* interpreterToNative */);

    if (InterlockedCompareExchangeT(&pInterpMethod->pCallStub, pHeader, NULL) == NULL)
    {
        amTracker.SuppressRelease();
    }
    else
    {
        // We have lost the race for generating the header, use the one that was generated by another thread
        // and let the amTracker release the memory of the one we generated.
        pHeader = VolatileLoadWithoutBarrier(&pInterpMethod->pCallStub);
    }

    GCX_PREEMP_REGION_END();

    return pHeader;
}
#endif // !TARGET_WASMARCH

#ifdef _DEBUG
void DBG_PrintInterpreterStack()
{
    Thread* pThread = GetThread();
    if (pThread == NULL)
        return;

    int32_t frameCount = 0;

    // Get the "capital F" frame and start walking.
    for (Frame* pFrame = pThread->GetFrame(); pFrame != FRAME_TOP; pFrame = pFrame->PtrNextFrame())
    {
        fprintf(stderr, "Frame (%s): %p\n", Frame::GetFrameTypeName(pFrame->GetFrameIdentifier()), pFrame);
        if (pFrame->GetFrameIdentifier() != FrameIdentifier::InterpreterFrame)
        {
            fprintf(stderr, "    Skipping %p\n", pFrame);
            continue;
        }

        // Walk the current block of managed frames.
        InterpreterFrame* pInterpFrame = (InterpreterFrame*)pFrame;
        InterpMethodContextFrame* cxtFrame = pInterpFrame->GetTopInterpMethodContextFrame();
        while (cxtFrame != NULL)
        {
            MethodDesc* currentMD = cxtFrame->startIp->Method->methodHnd;

            size_t irOffset = ((size_t)cxtFrame->ip - (size_t)(&cxtFrame->startIp[1])) / sizeof(size_t);
            fprintf(stderr, "%4d) %s::%s, IR_%04zx\n",
                frameCount++,
                currentMD->GetMethodTable()->GetDebugClassName(),
                currentMD->GetName(),
                irOffset);
            cxtFrame = cxtFrame->pParent;
        }
    }
}
#endif // _DEBUG

#ifdef FEATURE_PORTABLE_ENTRYPOINTS
#ifdef TARGET_WASMARCH
typedef void* (*HELPER_FTN_P_P)(int*, void*, PCODE);
typedef void* (*HELPER_FTN_BOX_UNBOX)(int*, MethodTable*, void*, PCODE);
typedef Object* (*HELPER_FTN_NEWARR)(int*, MethodTable*, intptr_t, PCODE);
typedef void* (*HELPER_FTN_P_PP)(int*, void*, void*, PCODE);
typedef void (*HELPER_FTN_V_PPP)(int*, void*, void*, void*, PCODE);
typedef void* (*HELPER_FTN_P_PPIP)(int*, void*, void*, int32_t, void*, PCODE);
typedef void (*HELPER_FTN_V_PP)(int*, void*, void*, PCODE);

// These helpers are all noinline, so that when the R2R compiler overwrites values relative to framePointer lower
// down in the stack, no meaningful state from the C++ code here will be overwritten.
// This scheme won't work if we actually have a helper function which returns a structure.
// If we need to deal with that, it can be done with inline assembly, but for now we don't have any such helpers
// and inline assembly helpers will be more difficult to maintain and debug, so we can cross that bridge if/when we come to it.
__attribute__((noinline)) void* Call_HELPER_FTN_P_P(HELPER_FTN_P_P helper, void* arg1)
{
    alignas(16) int framePointer = TERMINATE_R2R_STACK_WALK;
    return helper(&framePointer, arg1, 0);
}

__attribute__((noinline)) void* Call_HELPER_FTN_BOX_UNBOX(HELPER_FTN_BOX_UNBOX helper, MethodTable* pMT, void* arg1)
{
    alignas(16) int framePointer = TERMINATE_R2R_STACK_WALK;
    return helper(&framePointer, pMT, arg1, 0);
}

__attribute__((noinline)) Object* Call_HELPER_FTN_NEWARR(HELPER_FTN_NEWARR helper, MethodTable* pMT, intptr_t arg1)
{
    alignas(16) int framePointer = TERMINATE_R2R_STACK_WALK;
    return helper(&framePointer, pMT, arg1, 0);
}

__attribute__((noinline)) void* Call_HELPER_FTN_P_PP(HELPER_FTN_P_PP helper, void* arg1, void* arg2)
{
    alignas(16) int framePointer = TERMINATE_R2R_STACK_WALK;
    return helper(&framePointer, arg1, arg2, 0);
}

__attribute__((noinline)) void Call_HELPER_FTN_V_PPP(HELPER_FTN_V_PPP helper, void* arg1, void* arg2, void* arg3)
{
    alignas(16) int framePointer = TERMINATE_R2R_STACK_WALK;
    helper(&framePointer, arg1, arg2, arg3, 0);
}

__attribute__((noinline)) void* Call_HELPER_FTN_P_PPIP(HELPER_FTN_P_PPIP helper, void* arg1, void* arg2, int32_t arg3, void* arg4)
{
    alignas(16) int framePointer = TERMINATE_R2R_STACK_WALK;
    return helper(&framePointer, arg1, arg2, arg3, arg4, 0);
}

__attribute__((noinline)) void Call_HELPER_FTN_V_PP(HELPER_FTN_V_PP helper, void* arg1, void* arg2)
{
    alignas(16) int framePointer = TERMINATE_R2R_STACK_WALK;
    helper(&framePointer, arg1, arg2, 0);
}

#else // TARGET_WASMARCH
typedef void* (*HELPER_FTN_P_P)(void*, int32_t);
typedef void* (*HELPER_FTN_BOX_UNBOX)(MethodTable*, void*, int32_t);
typedef Object* (*HELPER_FTN_NEWARR)(MethodTable*, intptr_t, int32_t);
typedef void* (*HELPER_FTN_P_PP)(void*, void*, int32_t);
typedef void (*HELPER_FTN_V_PPP)(void*, void*, void*, int32_t);
typedef void* (*HELPER_FTN_P_PPIP)(void*, void*, int32_t, void*, int32_t);
typedef void (*HELPER_FTN_V_PP)(void*, void*, int32_t);

#define Call_HELPER_FTN_P_P(helper, arg1) helper(arg1, 0)
#define Call_HELPER_FTN_BOX_UNBOX(helper, pMT, arg1) helper(pMT, arg1, 0)
#define Call_HELPER_FTN_NEWARR(helper, pMT, arg1) helper(pMT, arg1, 0)
#define Call_HELPER_FTN_P_PP(helper, arg1, arg2) helper(arg1, arg2, 0)
#define Call_HELPER_FTN_V_PPP(helper, arg1, arg2, arg3) helper(arg1, arg2, arg3, 0)
#define Call_HELPER_FTN_P_PPIP(helper, arg1, arg2, arg3, arg4) helper(arg1, arg2, arg3, arg4, 0)
#define Call_HELPER_FTN_V_PP(helper, arg1, arg2) helper(arg1, arg2, 0)

#endif // TARGET_WASMARCH
#else // FEATURE_PORTABLE_ENTRYPOINTS
typedef void* (*HELPER_FTN_P_P)(void*);
typedef void* (*HELPER_FTN_BOX_UNBOX)(MethodTable*, void*);
typedef Object* (*HELPER_FTN_NEWARR)(MethodTable*, intptr_t);
typedef void* (*HELPER_FTN_P_PP)(void*, void*);
typedef void (*HELPER_FTN_V_PPP)(void*, void*, void*);
typedef void* (*HELPER_FTN_P_PPIP)(void*, void*, int32_t, void*);
typedef void (*HELPER_FTN_V_PP)(void*, void*);

#define Call_HELPER_FTN_P_P(helper, arg1) helper(arg1)
#define Call_HELPER_FTN_BOX_UNBOX(helper, pMT, arg1) helper(pMT, arg1)
#define Call_HELPER_FTN_NEWARR(helper, pMT, arg1) helper(pMT, arg1)
#define Call_HELPER_FTN_P_PP(helper, arg1, arg2) helper(arg1, arg2)
#define Call_HELPER_FTN_V_PPP(helper, arg1, arg2, arg3) helper(arg1, arg2, arg3)
#define Call_HELPER_FTN_P_PPIP(helper, arg1, arg2, arg3, arg4) helper(arg1, arg2, arg3, arg4)
#define Call_HELPER_FTN_V_PP(helper, arg1, arg2) helper(arg1, arg2)

#endif // FEATURE_PORTABLE_ENTRYPOINTS

InterpThreadContext::InterpThreadContext()
{
    pStackStart = pStackPointer = (int8_t*)VMToOSInterface::AlignedAllocate(INTERP_STACK_SIZE, INTERP_STACK_SIZE);
    pStackEnd = pStackStart + INTERP_STACK_SIZE;
#ifdef DEBUGGING_SUPPORTED
    m_bypassAddress = NULL;
    m_bypassOpcode = 0;
#endif // DEBUGGING_SUPPORTED
}

InterpThreadContext::~InterpThreadContext()
{
    VMToOSInterface::AlignedFree(pStackStart);
}

DictionaryEntry GenericHandleWorkerCore(MethodDesc * pMD, MethodTable * pMT, LPVOID signature, DWORD dictionaryIndexAndSlot, Module* pModule);

void* GenericHandleCommon(MethodDesc * pMD, MethodTable * pMT, LPVOID signature)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    } CONTRACTL_END;
    void *pResult;
    GCX_PREEMP_REGION_BEGIN();
    pResult = GenericHandleWorkerCore(pMD, pMT, signature, 0xFFFFFFFF, NULL);
    GCX_PREEMP_REGION_END();
    return pResult;
}

#ifdef DEBUG
static void InterpHalt()
{
    // Native debugging aid: INTOP_HALT is injected as the first instruction in methods matching
    // DOTNET_InterpHalt. Set a native breakpoint here to break when the targeted method executes.
}
#endif // DEBUG

#ifdef DEBUGGING_SUPPORTED
static void InterpBreakpoint(const int32_t *ip, const InterpMethodContextFrame *pFrame, const int8_t *stack, InterpreterFrame *pInterpreterFrame)
{
    Thread *pThread = GetThread();
    if (pThread != NULL && g_pDebugInterface != NULL)
    {
        EXCEPTION_RECORD exceptionRecord;
        memset(&exceptionRecord, 0, sizeof(EXCEPTION_RECORD));
        exceptionRecord.ExceptionCode = STATUS_BREAKPOINT;
        exceptionRecord.ExceptionAddress = (PVOID)ip;

        CONTEXT ctx;
        memset(&ctx, 0, sizeof(CONTEXT));

        ctx.ContextFlags = CONTEXT_FULL;
        SetSP(&ctx, (DWORD64)pFrame);
        SetFP(&ctx, (DWORD64)stack);
        SetIP(&ctx, (DWORD64)ip);
        SetFirstArgReg(&ctx, dac_cast<TADDR>(pInterpreterFrame)); // Enable debugger to iterate over interpreter frames

        LOG((LF_CORDB, LL_INFO10000, "InterpBreakpoint: Thread %p, Ctx %p, IP %p, SP %p, FP %p\n",
            pThread,
            &ctx,
            (void*)GetIP(&ctx),
            (void*)GetSP(&ctx),
            (void*)GetFP(&ctx)));

        // Pass fIsVEH=FALSE: interpreter breakpoints are synthetic software callbacks,
        // not vectored exception handler callbacks.
        if (g_pDebugInterface->FirstChanceNativeException(
            &exceptionRecord,
            &ctx,
            STATUS_BREAKPOINT,
            pThread,
            FALSE /* fIsVEH */))
        {
            InterpThreadContext *pThreadContext = pThread->GetInterpThreadContext();

            const int32_t *savedBypassAddress = pThreadContext->m_bypassAddress;
            int32_t savedBypassOpcode = pThreadContext->m_bypassOpcode;

            // Clear the bypass before dispatching pending evals
            pThreadContext->m_bypassAddress = NULL;
            pThreadContext->m_bypassOpcode = 0;

            pThread->SetFilterContext(&ctx);
            EX_TRY
            {
                g_pDebugInterface->ProcessAnyPendingEvals(pThread);
            }
            EX_CATCH
            {
                pThread->SetFilterContext(NULL);
                pThreadContext->m_bypassAddress = savedBypassAddress;
                pThreadContext->m_bypassOpcode = savedBypassOpcode;
                EX_RETHROW;
            }
            EX_END_CATCH
            pThread->SetFilterContext(NULL);

            // The debugger may have moved execution via SetIP. If so, drop the bypass
            // (it was set up for the original IP) and resume at the new context via
            // ResumeAfterCatchException.
            if ((GetIP(&ctx) != (PCODE)ip) || (GetSP(&ctx) != (DWORD64)pFrame))
            {
                ThrowResumeAfterCatchException(GetSP(&ctx), GetIP(&ctx));
            }

            // No SetIP change — restore the bypass so the original opcode runs once.
            pThreadContext->m_bypassAddress = savedBypassAddress;
            pThreadContext->m_bypassOpcode = savedBypassOpcode;
        }
    }
}
#endif // DEBUGGING_SUPPORTED

#define LOCAL_VAR_ADDR(offset,type) ((type*)(stack + (offset)))
#define LOCAL_VAR(offset,type) (*LOCAL_VAR_ADDR(offset, type))

// Object references in interpreter stack slots are reported to the GC through the interpreter's GC
// info and are copied, overwritten and reused without the native OBJECTREF lifecycle. The checked
// OBJECTREF tracking of debug builds (Thread::dangerousObjRefs) is keyed by address and cannot follow
// those lifetimes, so a slot is never viewed through a checked OBJECTREF: the copy constructor and
// operator-> validate the address they read from. Slots are read and written as raw Object pointers
// and converted to and from native OBJECTREF locals, which keep the usual checking and protection.
#define LOCAL_VAR_OBJREF(offset) ObjectToOBJECTREF(LOCAL_VAR(offset, Object*))
#define SET_LOCAL_VAR_OBJREF(offset,objref) (LOCAL_VAR(offset, Object*) = OBJECTREFToObject(objref))

// Helper that saves the current IP into the frame before throwing.
// This ensures EH and GC can unwind the interpreter frame correctly.
NOINLINE static void InterpThrow(InterpMethodContextFrame* pFrame, const int32_t* ip, RuntimeExceptionKind exType)
{
    pFrame->ip = ip;
    COMPlusThrow(exType);
}

NOINLINE static void InterpHandleThreadTrap()
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    Thread* pThread = GetThread();
    if (pThread->IsAbortRequested())
    {
        CallWithSEHWrapper(
        [&pThread]() {
            pThread->HandleThreadAbort();
            return 0;
        });
    }

    GCX_PREEMP_REGION_BEGIN();
    GCX_PREEMP_REGION_END();
}

#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
NOINLINE static void InterpTryActivateDelayedR2RCode(InterpreterFrame* pInterpreterFrame,
                                                     InterpMethodContextFrame* pFrame,
                                                     InterpMethod* pMethod, const int32_t* ip)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    pInterpreterFrame->SetTopInterpMethodContextFrame(pFrame);
    // entry[0] is the INTOP_SAFEPOINT_TRY_ACTIVATE opcode; entry[1] is the readiness flag pointer.
    // A debugger breakpoint on this instruction replaces entry[0] and dispatches the saved opcode, and
    // a concurrent activation may already have rewritten entry[0] after this thread dispatched it.
    int32_t* entry = const_cast<int32_t*>(ip);
    _ASSERTE(entry[0] == INTOP_SAFEPOINT_TRY_ACTIVATE || entry[0] == INTOP_BREAKPOINT ||
             entry[0] == INTOP_SAFEPOINT_AND_SKIP);

    // Reentrant calls interpret while activation is in progress. If activation throws, leave
    // the flag cleared so later calls do not retry it.
    entry[1] = 0;
    uint32_t* nextActivationFlag;
    {
        GCX_PREEMP_REGION_BEGIN();
        nextActivationFlag = CallWithSEHWrapper([pMethod]() {
            return pMethod->methodHnd->TryActivateDelayedR2RCode(CallerGCMode::Coop);
        });
        GCX_PREEMP_REGION_END();
    }
    // Checked after activation because the debugger can patch entry[0] with INTOP_BREAKPOINT while this
    // thread is in preemptive mode. The breakpoint dispatches the saved opcode, so leave it in place.
    if (nextActivationFlag == nullptr && entry[0] == INTOP_SAFEPOINT_TRY_ACTIVATE)
        entry[0] = INTOP_SAFEPOINT_AND_SKIP;

    // A non-null flag means another module is still pending.
    entry[1] = static_cast<int32_t>(reinterpret_cast<uintptr_t>(nextActivationFlag));
}
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES

#define NULL_CHECK(o) do { if ((o) == NULL) { INTERP_THROW(kNullReferenceException); } } while (0)
#define INTERP_THROW(exType) InterpThrow(pFrame, ip, exType)

// When enabled, each opcode dispatches directly to the next one via an indirect goto,
// avoiding the overhead of the central switch dispatch.
#if !defined(TARGET_WINDOWS) && !defined(TARGET_WASMARCH) && !defined(DEBUG)
#define USE_COMPUTED_GOTO 1
#endif

#if USE_COMPUTED_GOTO
#define INTOP_CASE(x) LABEL_ ## x:
#define INTOP_DISPATCH(op) opcode = (uint32_t)(op); goto *s_dispatchTable[opcode]
#define INTOP_NEXT INTOP_DISPATCH(ip[0])
#else
#define INTOP_CASE(x) case x:
#define INTOP_DISPATCH(op) opcode = (uint32_t)(op); goto SWITCH_OPCODE
#define INTOP_NEXT INTOP_DISPATCH(ip[0])
#endif // USE_COMPUTED_GOTO
#define INTOP_EXIT_FRAME_NO_LOCALLOC goto EXIT_FRAME_IN_LOOP
#define INTOP_EXIT_FRAME do { pThreadContext->frameDataAllocator.PopInfo(pFrame); INTOP_EXIT_FRAME_NO_LOCALLOC; } while (0)


static OBJECTREF CreateMultiDimArray(MethodTable* arrayClass, int8_t* stack, int32_t dimsOffset, int numArgs)
{
    int32_t* dims = (int32_t*)alloca(numArgs * sizeof(int32_t));
    int8_t* dimsBase = LOCAL_VAR_ADDR(dimsOffset, int8_t);
    for (int i = 0; i < numArgs; i++)
    {
        dims[i] = *(int32_t*)(dimsBase + i * 8);
    }

    return AllocateArrayEx(arrayClass, dims, numArgs);
}

template <typename THelper> static THelper GetPossiblyIndirectHelper(const InterpMethod* pMethod, int32_t _data, MethodDesc** pILTargetMethod = NULL)
{
    InterpHelperData data{};
    memcpy(&data, &_data, sizeof(_data));

    void* addr = pMethod->pDataItems[data.addressDataItemIndex];
    switch (data.accessType)
    {
        case IAT_VALUE:
            break;
        case IAT_PVALUE:
            addr = *(void**)addr;
            break;
        case IAT_PPVALUE:
            addr = **(void***)addr;
            break;
        default:
            COMPlusThrowHR(COR_E_EXECUTIONENGINE);
            break;
    }

#ifdef FEATURE_PORTABLE_ENTRYPOINTS
    if (PortableEntryPoint::PrefersInterpreterEntryPoint((PCODE)addr) || !PortableEntryPoint::HasNativeEntryPoint((PCODE)addr))
    {
        _ASSERTE(pILTargetMethod != NULL);
        *pILTargetMethod = PortableEntryPoint::GetMethodDesc((PCODE)addr);
        return NULL; // Return null to interpret this entrypoint
    }
    addr = PortableEntryPoint::GetActualCode((PCODE)addr);
#endif // FEATURE_PORTABLE_ENTRYPOINTS

    return (THelper)addr;
}

// Floating-point to integer conversions saturate at the destination type's range. NaN maps to 0.
template <typename TResult, typename TIntermediate, typename TSource> static void ConvFpHelper(int8_t *stack, const int32_t *ip)
{
    static_assert(!std::numeric_limits<TSource>::is_integer, "ConvFpHelper is only for use on floats and doubles");
    static_assert(sizeof(TIntermediate) >= sizeof(TResult), "Intermediate type must not be smaller than result type");
    static_assert(std::numeric_limits<TResult>::is_integer, "ConvFpHelper is only for use on floats and doubles to be converted to integers");

    // First, promote the source value to double. The bounds are derived from TResult so that
    // out-of-range values saturate at the destination type's range.
    double src = LOCAL_VAR(ip[2], TSource),
        minValue = (double)std::numeric_limits<TResult>::lowest(),
        maxValue = (double)std::numeric_limits<TResult>::max();

    // (src != src) checks for NaN, then we check whether the min and max values (as represented by their closest double)
    //  properly bound the source value so that when it is truncated it will be in range
    // We assume that we are in round-towards-zero mode. For NaN we want to return 0, and for out of range values, saturate.
    TResult result;
    if (src != src)
        result = 0;
    else if (src >= maxValue)
        result = std::numeric_limits<TResult>::max();
    else if (!std::numeric_limits<TResult>::is_signed && (src <= -1))
        result = 0;
    else if (std::numeric_limits<TResult>::is_signed && (src < minValue))
        result = std::numeric_limits<TResult>::lowest();
    else
        result = (TResult)(TIntermediate)src;

    // According to spec, for result types smaller than int32, we store them on the stack as int32
    if (sizeof(TResult) >= 4)
        LOCAL_VAR(ip[1], TResult) = result;
    else
        LOCAL_VAR(ip[1], int32_t) = (int32_t)result;
}

template <typename TResult, typename TSource> static void ConvOvfFpHelper(int8_t *stack, const int32_t *ip, InterpMethodContextFrame *pFrame)
{
    static_assert(!std::numeric_limits<TSource>::is_integer, "ConvOvfFpHelper is only for use on floats and doubles");
    static_assert(std::numeric_limits<TResult>::is_integer, "ConvOvfFpHelper is only for use on floats and doubles to be converted to integers");
    static_assert(sizeof(TResult) <= 4, "ConvOvfFpHelper's generic version is only for use on results <= 4 bytes in size");

    // First, promote the source value to double
    double src = LOCAL_VAR(ip[2], TSource),
        minValue = (double)std::numeric_limits<TResult>::lowest() - 1,
        maxValue = (double)std::numeric_limits<TResult>::max() + 1;

    // We assume that we are in round-towards-zero mode
    bool inRange = (src > minValue) && (src < maxValue);

    if (!inRange)
        InterpThrow(pFrame, ip, kOverflowException);

    TResult truncated = (TResult)src;
    // According to spec, for result types smaller than int32, we store them on the stack as int32
    LOCAL_VAR(ip[1], int32_t) = (int32_t)truncated;
}

// I64 and U64 floating-point overflow conversion helpers.

template <typename TSource> static void ConvOvfFpHelperI64(int8_t *stack, const int32_t *ip, InterpMethodContextFrame *pFrame)
{
    static_assert(!std::numeric_limits<TSource>::is_integer, "ConvOvfFpHelper is only for use on floats and doubles");

    const double two63 = 2147483648.0 * 4294967296.0;
    // First, promote the source value to double
    double src = LOCAL_VAR(ip[2], TSource),
        // Define the boundary values we need to be between (see System.Math.ConvertToInt64Checked)
        minValue = (-two63 - 0x402),
        maxValue = two63;

    bool inRange = (src > minValue) && (src < maxValue);
    if (!inRange)
        InterpThrow(pFrame, ip, kOverflowException);

    int64_t truncated = (int64_t)src;
    LOCAL_VAR(ip[1], int64_t) = truncated;
}

template <typename TSource> static void ConvOvfFpHelperU64(int8_t *stack, const int32_t *ip, InterpMethodContextFrame *pFrame)
{
    static_assert(!std::numeric_limits<TSource>::is_integer, "ConvOvfFpHelper is only for use on floats and doubles");

    // First, promote the source value to double
    double src = LOCAL_VAR(ip[2], TSource),
        // Define the boundary values we need to be between (see System.Math.ConvertToUInt64Checked)
        minValue = -1.0,
        maxValue = 4294967296.0 * 4294967296.0;

    bool inRange = (src > minValue) && (src < maxValue);
    if (!inRange)
        InterpThrow(pFrame, ip, kOverflowException);

    uint64_t truncated = (uint64_t)src;
    LOCAL_VAR(ip[1], uint64_t) = truncated;
}

template <typename TResult, typename TSource> void ConvOvfHelper(int8_t *stack, const int32_t *ip, InterpMethodContextFrame *pFrame)
{
    static_assert(std::numeric_limits<TSource>::is_integer, "ConvOvfHelper is only for use on integers");
    constexpr bool shrinking = sizeof(TResult) < sizeof(TSource);

    TSource src = LOCAL_VAR(ip[2], TSource);
    bool inRange;
    if (shrinking)
    {
        if (std::numeric_limits<TSource>::is_signed)
            inRange = (src >= (TSource)std::numeric_limits<TResult>::lowest()) && (src <= (TSource)std::numeric_limits<TResult>::max());
        else
            inRange = (src <= (TSource)std::numeric_limits<TResult>::max());
    }
    else
    {
        // Growing conversions with the same signedness shouldn't use an ovf opcode.
        static_assert(
            shrinking || (std::numeric_limits<TResult>::is_signed != std::numeric_limits<TSource>::is_signed),
            "ConvOvfHelper only does growing conversions with sign changes"
        );

        if (std::numeric_limits<TResult>::is_signed)
        {
            if (sizeof(TSource) == sizeof(TResult))
            {
                // unsigned -> signed conv with same size. check to make sure the source value isn't too big.
                inRange = src <= (TSource)std::numeric_limits<TResult>::max();
            }
            else
            {
                // growing unsigned -> signed conversion. this can never fail.
                inRange = true;
            }
        }
        else
        {
            // signed -> unsigned conv. check to make sure the source value isn't negative.
            inRange = src >= 0;
        }
    }

    if (inRange)
    {
        // conv_ovf with floating point inputs is handled in ConvOvfFpHelper, so all possible conv_ovfs in this function are
        // from int64 into int32-or-smaller, or int32-or-smaller into int16-or-smaller.
        // The spec says that conversion results are stored on the evaluation stack as signed, so we always want to convert
        //  the final truncated result into int32_t before storing it on the stack, even if the truncated result is unsigned.
        TResult result = (TResult)src;
        if (sizeof (TResult) < 4)
            LOCAL_VAR(ip[1], int32_t) = (int32_t)result;
        else
            LOCAL_VAR(ip[1], TResult) = result;
    }
    else
    {
        InterpThrow(pFrame, ip, kOverflowException);
    }
}

static float CkfiniteHelper(float value, InterpMethodContextFrame *pFrame, const int32_t *ip)
{
    if (!std::isfinite(value))
        InterpThrow(pFrame, ip, kOverflowException);
    return value;
}

static double CkfiniteHelper(double value, InterpMethodContextFrame *pFrame, const int32_t *ip)
{
    if (!std::isfinite(value))
        InterpThrow(pFrame, ip, kOverflowException);
    return value;
}

void* DoGenericLookup(void* genericVarAsPtr, InterpGenericLookup* pLookup)
{
    // TODO! If this becomes a performance bottleneck, we could expand out the various permutations of this
    // so that we have 24 versions of lookup (or 48 is we allow for avoiding the null check), do the only
    // if check to figure out which one to use, and then have the rest of the logic be straight-line code.
    MethodTable *pMT = NULL;
    MethodDesc* pMD = NULL;
    uint8_t* lookup;
    if (pLookup->lookupType == InterpGenericLookupType::This)
    {
        OBJECTREF thisPtr = ObjectToOBJECTREF((Object*)genericVarAsPtr);
        if (thisPtr == NULL)
            COMPlusThrow(kNullReferenceException);
        pMT = thisPtr->GetMethodTable();
        lookup = (uint8_t*)pMT;
    }
    else if (pLookup->lookupType == InterpGenericLookupType::Class)
    {
        pMT = (MethodTable*)genericVarAsPtr;
        lookup = (uint8_t*)pMT;
    }
    else
    {
        _ASSERTE(pLookup->lookupType == InterpGenericLookupType::Method);
        pMD = (MethodDesc*)genericVarAsPtr;
        lookup = (uint8_t*)pMD;
    }
    void* result = 0;

    uint16_t indirections = pLookup->indirections;
    if (indirections == 0)
    {
        return lookup;
    }
    else if (indirections != InterpGenericLookup_UseHelper)
    {
        lookup = VolatileLoadWithoutBarrier((uint8_t**)(lookup + pLookup->offsets[0]));
        if (indirections >= 3)
            lookup = VolatileLoadWithoutBarrier((uint8_t**)(lookup + pLookup->offsets[1]));
        if (indirections >= 4)
            lookup = VolatileLoadWithoutBarrier((uint8_t**)(lookup + pLookup->offsets[2]));
        do {
            size_t lastOffset = pLookup->offsets[indirections - 1];
            if (pLookup->sizeOffset != CORINFO_NO_SIZE_CHECK)
            {
                /* Last indirection to check is the size*/
                size_t size = VolatileLoadWithoutBarrier((size_t*)(lookup + pLookup->sizeOffset));
                if (size <= lastOffset)
                {
                    result = GenericHandleCommon(pMD, pMT, pLookup->signature);
                    break;
                }
            }
            lookup = VolatileLoadWithoutBarrier((uint8_t**)(lookup + lastOffset));

            if (lookup == NULL)
            {
                result = GenericHandleCommon(pMD, pMT, pLookup->signature);
                break;
            }
            result = lookup;
        } while (0);
    }
    else
    {
        return GenericHandleCommon(pMD, pMT, pLookup->signature);
    }
    return result;
}

static void DECLSPEC_NORETURN HandleInterpreterStackOverflow(InterpreterFrame* pInterpreterFrame);

extern "C" ContinuationObject* AsyncHelpers_ResumeInterpreterContinuationWorker(ContinuationObject* cont, uint8_t* resultStorage, TransitionBlock* pTransitionBlock)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END

    Thread *pThread = GetThread();
    InterpThreadContext *threadContext = pThread->GetOrCreateInterpThreadContext();
    int8_t *sp = threadContext->pStackPointer;

    // This construct ensures that the InterpreterFrame is always stored at a higher address than the
    // InterpMethodContextFrame. This is important for the stack walking code.
    struct Frames
    {
        InterpMethodContextFrame interpMethodContextFrame = {0};
        InterpreterFrame interpreterFrame;

        Frames(TransitionBlock* pTransitionBlock)
        : interpreterFrame(pTransitionBlock, &interpMethodContextFrame)
        {
        }
    }
    frames(pTransitionBlock);

    CONTINUATIONREF contRef = (CONTINUATIONREF)ObjectToOBJECTREF(cont);
    if (contRef == NULL)
        COMPlusThrow(kNullReferenceException);

    // We are working with an interpreter async continuation, move things around to get the InterpAsyncSuspendData
    size_t resumeDataOffset = offsetof(InterpAsyncSuspendData, resumeInfo);
    InterpAsyncSuspendData* pSuspendData = (InterpAsyncSuspendData*)(void*)(((uint8_t*)contRef->GetResumeInfo()) - resumeDataOffset);
    _ASSERTE(&pSuspendData->resumeInfo.Resume == contRef->GetResumeInfo());

    // All the incoming args and locals should be zeroed out, except for the continuation argument
    InterpMethod *pMethod = pSuspendData->methodStartIP->Method;

    frames.interpMethodContextFrame.startIp = pSuspendData->methodStartIP;
    frames.interpMethodContextFrame.pStack = sp;

    // Check the limit before writing to the frame, InterpExecMethod checks it too late for that
    if (sp + pMethod->allocaSize > threadContext->pStackEnd)
    {
        frames.interpMethodContextFrame.ip = pSuspendData->methodStartIP->GetByteCodes();
        HandleInterpreterStackOverflow(&frames.interpreterFrame);
        UNREACHABLE();
    }

    memset(sp, 0, pMethod->allocaSize);
    *(Object**)(sp + pSuspendData->continuationArgOffset) = OBJECTREFToObject(contRef);

    // Figure out the exact sizes to work with, since we may be copying into a Task<T>
    // and not only into another interpreter continuation
    int32_t returnValueSize = pSuspendData->asyncMethodReturnTypePrimitiveSize;
    if (pSuspendData->asyncMethodReturnType != NULL)
    {
        if (pSuspendData->asyncMethodReturnType->IsValueType())
            returnValueSize = pSuspendData->asyncMethodReturnType->GetNumInstanceFieldBytes();
        else
            returnValueSize = sizeof(OBJECTREF);
    }

    void* returnValueLocation = alloca(returnValueSize < (int32_t)sizeof(StackVal) ? (int32_t)sizeof(StackVal) : returnValueSize);
    memset(returnValueLocation, 0, returnValueSize);

    frames.interpMethodContextFrame.pRetVal = (int8_t*)returnValueLocation;

    // resultStorage is an interior pointer into a managed continuation object, passed from DispatchContinuations
    // in AsyncHelpers. We must report it to the GC so it gets updated if the object moves.
    GCPROTECT_BEGININTERIOR(resultStorage);

    InterpExecMethod(&frames.interpreterFrame, &frames.interpMethodContextFrame, threadContext);

    if (frames.interpreterFrame.GetContinuation() == NULL)
    {
        // We had a normal return, so copy out the return value
        if (returnValueSize > 0)
        {
            if (pSuspendData->asyncMethodReturnType != NULL && !pSuspendData->asyncMethodReturnType->IsValueType())
            {
                // asyncMethodReturnType is set only for CORINFO_TYPE_VALUECLASS/STRING/CLASS
                // so we can make the assumption that the return is an object reference if not valuetype
                SetObjectReference((OBJECTREF*)resultStorage, ObjectToOBJECTREF(*(Object**)returnValueLocation));
            }
            else if (pSuspendData->asyncMethodReturnType != NULL && pSuspendData->asyncMethodReturnType->ContainsGCPointers())
            {
                // ValueType containing gc refs, needs to be written with write barriers
                memmoveGCRefs(resultStorage, returnValueLocation, returnValueSize);
            }
            else
            {
                memcpyNoGCRefs(resultStorage, returnValueLocation, returnValueSize);
            }
        }
    }

    GCPROTECT_END();

    contRef = (CONTINUATIONREF)frames.interpreterFrame.GetContinuation();
    frames.interpreterFrame.Pop();

    return (ContinuationObject*)OBJECTREFToObject(contRef);
}

#ifdef TARGET_WASMARCH
FCIMPL2(ContinuationObject*, AsyncHelpers_ResumeInterpreterContinuation, ContinuationObject* cont, uint8_t* resultStorage)
{
    STATIC_CONTRACT_WRAPPER;

    TransitionBlock transitionBlock{};
    transitionBlock.m_StackPointer = callersStackPointer;
    // Keep the return address consistent with the managed R2R frame represented by the caller's stack pointer.
    transitionBlock.m_ReturnAddress = GetWasmVirtualIPFromStackPointer(callersStackPointer);

    return AsyncHelpers_ResumeInterpreterContinuationWorker(cont, resultStorage, &transitionBlock);
}
FCIMPLEND
#endif // TARGET_WASMARCH

static void DECLSPEC_NORETURN HandleInterpreterStackOverflow(InterpreterFrame* pInterpreterFrame)
{
    CONTRACTL
    {
        NOTHROW;
        GC_NOTRIGGER;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END

    CONTEXT ctx;
    memset(&ctx, 0, sizeof(CONTEXT));
    pInterpreterFrame->SetIsFaulting(true);
    pInterpreterFrame->SetContextToInterpMethodContextFrame(&ctx);

    EXCEPTION_RECORD exceptionRecord;
    memset(&exceptionRecord, 0, sizeof(EXCEPTION_RECORD));
    exceptionRecord.ExceptionCode = STATUS_STACK_OVERFLOW;
    exceptionRecord.ExceptionAddress = (PVOID)GetIP(&ctx);

    EXCEPTION_POINTERS exceptionInfo = { &exceptionRecord, &ctx };
    EEPolicy::HandleFatalStackOverflow(&exceptionInfo);
}

// Shifts delegate call arguments down by one slot to remove the delegate object pointer,
// preserving 16-byte alignment for V128 arguments.
static void ShiftDelegateCallArgs(int8_t* stack, int32_t callArgsOffset, int32_t sizeOfArgsUpto16ByteAlignment, int32_t totalArgsSize)
{
    int8_t* argsBase = stack + callArgsOffset;
    if (sizeOfArgsUpto16ByteAlignment != 0)
    {
        memmove(argsBase, argsBase + INTERP_STACK_SLOT_SIZE, sizeOfArgsUpto16ByteAlignment);
    }

    if (sizeOfArgsUpto16ByteAlignment != totalArgsSize)
    {
        size_t firstAlignedDstOffset = ALIGN_UP(sizeOfArgsUpto16ByteAlignment, INTERP_STACK_ALIGNMENT);
        size_t firstAlignedSrcOffset = ALIGN_UP(INTERP_STACK_SLOT_SIZE + sizeOfArgsUpto16ByteAlignment, INTERP_STACK_ALIGNMENT);
        memmove(argsBase + firstAlignedDstOffset, argsBase + firstAlignedSrcOffset, totalArgsSize - firstAlignedDstOffset);
    }
}

// Resolves the virtual method that a call through pMD dispatches to for the given 'this' object, read
// from an interpreter stack slot. The resolution takes the receiver by OBJECTREF* and can trigger a GC,
// so it is given a GC-protected native local rather than the slot's address (see LOCAL_VAR_OBJREF).
static MethodDesc* ResolveVirtualCallTarget(MethodDesc* pMD, Object* pThisObj, MethodTable* pObjMT)
{
    CONTRACTL
    {
        THROWS;
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    MethodDesc* pTarget;
    OBJECTREF thisObj = ObjectToOBJECTREF(pThisObj);
    GCPROTECT_BEGIN(thisObj);
    pTarget = CallWithSEHWrapper(
        [pMD, &thisObj, pObjMT]() {
            MethodDesc* pTarget;
            GCX_PREEMP_REGION_BEGIN();
            pTarget = pMD->GetMethodDescOfVirtualizedCode(&thisObj, pObjMT, pMD->GetMethodTable());
            GCX_PREEMP_REGION_END();
            return pTarget;
        });
    GCPROTECT_END();
    return pTarget;
}

// Resolves the target of an open virtual delegate for the given 'this' object, read from an interpreter
// stack slot (see ResolveVirtualCallTarget for the protection of the receiver).
static MethodDesc* ResolveOpenVirtualDelegateTarget(DELEGATEREF delegateObj, Object* pThisObj)
{
    MethodDesc* pDeclMD = COMDelegate::GetMethodDescForOpenVirtualDelegate(delegateObj);
    return ResolveVirtualCallTarget(pDeclMD, pThisObj, pThisObj->GetMethodTable());
}

static void UpdateFrameForTailCall(InterpMethodContextFrame *pFrame, PTR_InterpByteCodeStart targetIp, int8_t *callArgsAddress)
{
    InterpMethod *pTargetMethod = targetIp->Method;
    // Move args from callArgsOffset to start of stack frame.
    _ASSERTE(pTargetMethod->CheckIntegrity());
    // It is safe to use memcpy because the source and destination are both on the interp stack, not in the GC heap.
    // We need to use the target method's argsSize, not our argsSize, because tail calls (unlike CEE_JMP) can have a
    //  different signature from the caller.
    memcpy(pFrame->pStack, callArgsAddress, pTargetMethod->argsSize);
    // Reuse current stack frame. We discard the call insn's returnOffset because it's not important and tail calls are
    //  required to be followed by a ret, so we know nothing is going to read from stack[returnOffset] after the call.
    pFrame->ReInit(pFrame->pParent, targetIp, pFrame->pRetVal, pFrame->pStack);
}

// Prepares interpreter code, calling DoPrestub if necessary.
// Returns the interpreter code pointer, or NULL if the method cannot be interpreted.
static InterpByteCodeStart* PrepareInterpreterCode(MethodDesc* targetMethod, InterpMethodContextFrame* pFrame, InterpreterFrame* pInterpreterFrame, const int32_t* ip)
{
    // Preserve last error, same way as normal JIT entry does in PreStubWorker
    PreserveLastErrorHolder preserveLastError;

    _ASSERTE(targetMethod != NULL);

    // Exceptions thrown while preparing the callee mark this frame faulting, so the stack walk doesn't
    // adjust its ip. Point the ip inside of the call instruction, like the adjustment would for an
    // exception thrown by the callee. Otherwise the exception would be attributed to the next instruction.
    pFrame->ip = ip - 1;
    // This is an optimization to ensure that the stack walk will not have to search
    // for the topmost frame in the current InterpExecMethod. It is not required
    // for correctness, as the stack walk will find the topmost frame anyway. But it
    // would need to seek through the frames to find it.
    // An alternative approach would be to update the topmost frame during stack walk
    // to make the probability that the next stack walk will need to search only a
    // small subset of frames high.
    pInterpreterFrame->SetTopInterpMethodContextFrame(pFrame);

#ifdef FEATURE_PORTABLE_ENTRYPOINTS
    // Resolve .override before compilation: if a MethodImpl has remapped
    // targetMethod's vtable slot, switch to the overriding method so we
    // compile the correct body. Cache the result on the original MethodDesc
    // so callers that check IsInterpreterCodeInitialized don't re-resolve.
    MethodDesc* pOriginalMethod = targetMethod;
    if (targetMethod->IsVtableSlot())
    {
        targetMethod = MethodTable::MapMethodDeclToMethodImpl(targetMethod);
    }
#endif // FEATURE_PORTABLE_ENTRYPOINTS

    {
        GCX_PREEMP_REGION_BEGIN();
        if (targetMethod->ShouldCallPrestub())
        {
            CallWithSEHWrapper(
                [&targetMethod]() {
                    return targetMethod->DoPrestub(nullptr, CallerGCMode::Coop);
                });
        }
        GCX_PREEMP_REGION_END();
    }
    InterpByteCodeStart* targetIp = targetMethod->GetInterpreterCode();

    if (targetIp == NULL)
    {
        // The prestub wasn't able to setup an interpreter code, so it will never be able to.
        targetMethod->PoisonInterpreterCode();
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
        if (pOriginalMethod != targetMethod)
            pOriginalMethod->PoisonInterpreterCode();
#endif
    }
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
    else if (pOriginalMethod != targetMethod)
    {
        pOriginalMethod->SetInterpreterCode(targetIp);
    }
#endif

    // The ip of the next instruction is where the call returns to
    pFrame->ip = ip;

    return targetIp;
}

void InterpExecMethod(InterpreterFrame *pInterpreterFrame, InterpMethodContextFrame *pFrame, InterpThreadContext *pThreadContext, ExceptionClauseArgs *pExceptionClauseArgs)
{
    CONTRACTL
    {
        GC_TRIGGERS;
        MODE_COOPERATIVE;
    }
    CONTRACTL_END;

    TADDR resumeSP = 0;
    TADDR resumeIP = 0;

#if defined(HOST_AMD64) && defined(HOST_WINDOWS)
    pInterpreterFrame->SetInterpExecMethodSSP((TADDR)_rdsspq());
#endif // HOST_AMD64 && HOST_WINDOWS

    const int32_t *ip;
    int8_t *stack;

    InterpMethod *pMethod = pFrame->startIp->Method;
    _ASSERTE(pMethod->CheckIntegrity());

    if (pExceptionClauseArgs == NULL)
    {
        // Start executing at the beginning of the method
        ip = pFrame->startIp->GetByteCodes();
    }
    else
    {
        // Start executing at the beginning of the exception clause
        ip = pExceptionClauseArgs->ip;
    }

    if (pFrame->pStack + pMethod->allocaSize > pThreadContext->pStackEnd)
    {
        pFrame->ip = ip;
        HandleInterpreterStackOverflow(pInterpreterFrame);
        UNREACHABLE();
    }

    pThreadContext->pStackPointer = pFrame->pStack + pMethod->allocaSize;
    stack = pFrame->pStack;

    if ((pExceptionClauseArgs != NULL) && pExceptionClauseArgs->isFilter)
    {
        // * Filter funclets are executed in the current frame, because they are executed
        //   in the first pass of EH when the frames between the current frame and the
        //   parent frame are still alive. All accesses to the locals and arguments
        //   in this case use the pExceptionClauseArgs->pFrame->pStack as a frame pointer.
        // * Catch and finally funclets are running in the parent frame directly

        // Since filters run in their own frame, we need to clear the global variables
        // so that GC doesn't pick garbage in variables that were not yet written to.
        memset(pFrame->pStack, 0, pMethod->allocaSize);
    }

    int32_t returnOffset, callArgsOffset, methodSlot;
    bool frameNeedsTailcallUpdate = false;
    MethodDesc* targetMethod;
    uint32_t opcode;

#if USE_COMPUTED_GOTO
    static const void* const s_dispatchTable[] = {
        #define OPDEF(a,b,c,d,e,f) &&LABEL_ ## a,
        #include "intops.def"
        #undef OPDEF
    };
    static_assert(sizeof(s_dispatchTable) / sizeof(s_dispatchTable[0]) == INTOP_LAST, "Dispatch table size mismatch");
#endif // USE_COMPUTED_GOTO

MAIN_LOOP:
    try
    {
        INSTALL_MANAGED_EXCEPTION_DISPATCHER;
        INSTALL_UNWIND_AND_CONTINUE_HANDLER;
        // Opcode dispatch. Control never reaches the end of this block: every handler ends with
        // INTOP_NEXT/INTOP_DISPATCH, which jump straight to the next handler, or leaves via goto, return or throw.
        {
#if USE_COMPUTED_GOTO
            INTOP_NEXT;
#else
            opcode = ip[0];
SWITCH_OPCODE:
            switch (opcode)
            {
#endif // !USE_COMPUTED_GOTO
#ifdef DEBUG
                INTOP_CASE(INTOP_HALT)
                    InterpHalt();
                    ip++;
                    INTOP_NEXT;
#endif // DEBUG
#ifdef DEBUGGING_SUPPORTED
                INTOP_CASE(INTOP_BREAKPOINT)
                {
                    pFrame->ip = ip;
                    LOG((LF_CORDB, LL_INFO10000, "InterpExecMethod: Hit breakpoint at IP %p\n", ip));
                    InterpBreakpoint(ip, pFrame, stack, pInterpreterFrame);

                    int32_t bypassOpcode = 0;

                    // After debugger callback, check if bypass was set on the thread context
                    if (pThreadContext->HasBypass(ip, &bypassOpcode))
                    {
                        LOG((LF_CORDB, LL_INFO10000, "InterpExecMethod: Post-callback bypass at IP %p with opcode 0x%x\n", ip, bypassOpcode));
                        pThreadContext->ClearBypass();
                        INTOP_DISPATCH(bypassOpcode);
                    }

                    // No bypass
                    LOG((LF_CORDB, LL_INFO10000, "InterpExecMethod: No bypass after callback at IP %p - staying on breakpoint\n", ip));
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_DEBUG_METHOD_ENTER)
                {
                    pFrame->ip = ip;
                    if (CORDebuggerAttached() && g_pDebugInterface != NULL && g_pDebugInterface->IsMethodEnterEnabled())
                    {
                        // ip[1] holds the native offset of the first INTOP_DEBUG_SEQ_POINT,
                        // or -1 if none. This is patched by the compiler during code emission.
                        const int32_t *callbackIp = ip;
                        int32_t seqPointOffset = ip[1];
                        if (seqPointOffset >= 0)
                        {
                            callbackIp = pFrame->startIp->GetByteCodes() + seqPointOffset;
                            _ASSERTE(*callbackIp == INTOP_DEBUG_SEQ_POINT || *callbackIp == INTOP_BREAKPOINT);
                        }
                        g_pDebugInterface->OnMethodEnter((void*)callbackIp);
                    }
                    ip += 2;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_DEBUG_SEQ_POINT)
                    ip++;
                    INTOP_NEXT;
#endif // DEBUGGING_SUPPORTED
                INTOP_CASE(INTOP_INITLOCALS)
                    memset(LOCAL_VAR_ADDR(ip[1], void), 0, ip[2]);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_MEMBAR)
                    minipal_memory_barrier();
                    ip++;
                    INTOP_NEXT;
#ifndef FEATURE_PORTABLE_ENTRYPOINTS
                INTOP_CASE(INTOP_STORESTUBCONTEXT)
                {
                    UMEntryThunkData* thunkData = GetMostRecentUMEntryThunkData();
                    _ASSERTE(thunkData);
                    LOCAL_VAR(ip[1], void*) = thunkData;
                    ip += 2;
                    INTOP_NEXT;
                }
#endif // !FEATURE_PORTABLE_ENTRYPOINTS
                INTOP_CASE(INTOP_LDC_I4)
                    LOCAL_VAR(ip[1], int32_t) = ip[2];
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDC_I4_0)
                    LOCAL_VAR(ip[1], int32_t) = 0;
                    ip += 2;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDC_I8_0)
                    LOCAL_VAR(ip[1], int64_t) = 0;
                    ip += 2;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDC_I8)
                    LOCAL_VAR(ip[1], int64_t) = (int64_t)(uint32_t)ip[2] + ((int64_t)ip[3] << 32);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDC_R4)
                    LOCAL_VAR(ip[1], int32_t) = ip[2];
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDC_R8)
                    LOCAL_VAR(ip[1], int64_t) = (int64_t)(uint32_t)ip[2] + ((int64_t)ip[3] << 32);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDPTR)
                    LOCAL_VAR(ip[1], void*) = pMethod->pDataItems[ip[2]];
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDPTR_DEREF)
                    LOCAL_VAR(ip[1], void*) = *(void**)pMethod->pDataItems[ip[2]];
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_NULLCHECK)
                    NULL_CHECK(LOCAL_VAR(ip[1], void*));
                    ip += 2;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_RET)
                    // Return stack slot sized value
                    *(int64_t*)pFrame->pRetVal = LOCAL_VAR(ip[1], int64_t);
                    INTOP_EXIT_FRAME_NO_LOCALLOC;
                INTOP_CASE(INTOP_RET_I1)
                    // Return int8 value
                    *(int64_t*)pFrame->pRetVal = (int8_t)LOCAL_VAR(ip[1], int32_t);
                    INTOP_EXIT_FRAME;
                INTOP_CASE(INTOP_RET_U1)
                    // Return uint8 value
                    *(int64_t*)pFrame->pRetVal = (uint8_t)LOCAL_VAR(ip[1], int32_t);
                    INTOP_EXIT_FRAME;
                INTOP_CASE(INTOP_RET_I2)
                    // Return int16 value
                    *(int64_t*)pFrame->pRetVal = (int16_t)LOCAL_VAR(ip[1], int32_t);
                    INTOP_EXIT_FRAME;
                INTOP_CASE(INTOP_RET_U2)
                    // Return uint16 value
                    *(int64_t*)pFrame->pRetVal = (uint16_t)LOCAL_VAR(ip[1], int32_t);
                    INTOP_EXIT_FRAME;
                INTOP_CASE(INTOP_RET_VT)
                    memmove(pFrame->pRetVal, LOCAL_VAR_ADDR(ip[1], void), ip[2]);
                    INTOP_EXIT_FRAME_NO_LOCALLOC;
                INTOP_CASE(INTOP_RET_VOID)
                    INTOP_EXIT_FRAME_NO_LOCALLOC;
                INTOP_CASE(INTOP_RET_LOCALLOC)
                    *(int64_t*)pFrame->pRetVal = LOCAL_VAR(ip[1], int64_t);
                    INTOP_EXIT_FRAME;
                INTOP_CASE(INTOP_RET_VOID_LOCALLOC)
                    INTOP_EXIT_FRAME;
                INTOP_CASE(INTOP_RET_VT_LOCALLOC)
                    memmove(pFrame->pRetVal, LOCAL_VAR_ADDR(ip[1], void), ip[2]);
                    INTOP_EXIT_FRAME;

                INTOP_CASE(INTOP_LDLOCA)
                    LOCAL_VAR(ip[1], void*) = LOCAL_VAR_ADDR(ip[2], void);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LOAD_FRAMEVAR)
                    _ASSERTE((pExceptionClauseArgs != NULL) && (pExceptionClauseArgs->isFilter));
                    LOCAL_VAR(ip[1], void*) = pExceptionClauseArgs->pFrame->pStack;
                    ip += 2;
                    INTOP_NEXT;

#define MOV(argtype1,argtype2) \
    LOCAL_VAR(ip [1], argtype1) = LOCAL_VAR(ip [2], argtype2); \
    ip += 3;
                // When loading from a local, we might need to sign / zero extend to 4 bytes
                // which is our minimum "register" size in interp. They are only needed when
                // the address of the local is taken and we should try to optimize them out
                // because the local can't be propagated.
                INTOP_CASE(INTOP_MOV_I4_I1) MOV(int32_t, int8_t); INTOP_NEXT;
                INTOP_CASE(INTOP_MOV_I4_U1) MOV(int32_t, uint8_t); INTOP_NEXT;
                INTOP_CASE(INTOP_MOV_I4_I2) MOV(int32_t, int16_t); INTOP_NEXT;
                INTOP_CASE(INTOP_MOV_I4_U2) MOV(int32_t, uint16_t); INTOP_NEXT;
                // Normal moves between vars
                INTOP_CASE(INTOP_MOV_4) MOV(int32_t, int32_t); INTOP_NEXT;
                INTOP_CASE(INTOP_MOV_8) MOV(int64_t, int64_t); INTOP_NEXT;
#undef MOV

                INTOP_CASE(INTOP_MOV_VT)
                    memmove(LOCAL_VAR_ADDR(ip[1], void), LOCAL_VAR_ADDR(ip[2], void), ip[3]);
                    ip += 4;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CKFINITE_R4)
                    LOCAL_VAR(ip[1], float) = CkfiniteHelper(LOCAL_VAR(ip[2], float), pFrame, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CKFINITE_R8)
                    LOCAL_VAR(ip[1], double) = CkfiniteHelper(LOCAL_VAR(ip[2], double), pFrame, ip);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_R8_UN_I4)
                    LOCAL_VAR(ip[1], double) = (double)LOCAL_VAR(ip[2], uint32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_R8_UN_I8)
                    LOCAL_VAR(ip[1], double) = (double)LOCAL_VAR(ip[2], uint64_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_R4_UN_I4)
                    LOCAL_VAR(ip[1], float) = (float)LOCAL_VAR(ip[2], uint32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_R4_UN_I8)
                    LOCAL_VAR(ip[1], float) = (float)LOCAL_VAR(ip[2], uint64_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I1_I4)
                    LOCAL_VAR(ip[1], int32_t) = (int8_t)LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I1_I8)
                    LOCAL_VAR(ip[1], int32_t) = (int8_t)LOCAL_VAR(ip[2], int64_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I1_R4)
                    ConvFpHelper<int8_t, int32_t, float>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I1_R8)
                    ConvFpHelper<int8_t, int32_t, double>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U1_I4)
                    LOCAL_VAR(ip[1], int32_t) = (uint8_t)LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U1_I8)
                    LOCAL_VAR(ip[1], int32_t) = (uint8_t)LOCAL_VAR(ip[2], int64_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U1_R4)
                    ConvFpHelper<uint8_t, int32_t, float>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U1_R8)
                    ConvFpHelper<uint8_t, int32_t, double>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I2_I4)
                    LOCAL_VAR(ip[1], int32_t) = (int16_t)LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I2_I8)
                    LOCAL_VAR(ip[1], int32_t) = (int16_t)LOCAL_VAR(ip[2], int64_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I2_R4)
                    ConvFpHelper<int16_t, int32_t, float>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I2_R8)
                    ConvFpHelper<int16_t, int32_t, double>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U2_I4)
                    LOCAL_VAR(ip[1], int32_t) = (uint16_t)LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U2_I8)
                    LOCAL_VAR(ip[1], int32_t) = (uint16_t)LOCAL_VAR(ip[2], int64_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U2_R4)
                    ConvFpHelper<uint16_t, int32_t, float>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U2_R8)
                    ConvFpHelper<uint16_t, int32_t, double>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I4_R4)
                    ConvFpHelper<int32_t, int32_t, float>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I4_R8)
                    ConvFpHelper<int32_t, int32_t, double>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U4_R4)
                    ConvFpHelper<uint32_t, uint32_t, float>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U4_R8)
                    ConvFpHelper<uint32_t, uint32_t, double>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I8_I4)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I8_U4)
                    LOCAL_VAR(ip[1], int64_t) = (uint32_t)LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I8_R4)
                    ConvFpHelper<int64_t, int64_t, float>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_I8_R8)
                    ConvFpHelper<int64_t, int64_t, double>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_R4_I4)
                    LOCAL_VAR(ip[1], float) = (float)LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_R4_I8)
                    LOCAL_VAR(ip[1], float) = (float)LOCAL_VAR(ip[2], int64_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_R4_R8)
                    LOCAL_VAR(ip[1], float) = (float)LOCAL_VAR(ip[2], double);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_R8_I4)
                    LOCAL_VAR(ip[1], double) = (double)LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_R8_I8)
                    LOCAL_VAR(ip[1], double) = (double)LOCAL_VAR(ip[2], int64_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_R8_R4)
                    LOCAL_VAR(ip[1], double) = (double)LOCAL_VAR(ip[2], float);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U8_U4)
                    LOCAL_VAR(ip[1], uint64_t) = LOCAL_VAR(ip[2], uint32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U8_R4)
                    ConvFpHelper<uint64_t, uint64_t, float>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U8_R8)
                    ConvFpHelper<uint64_t, uint64_t, double>(stack, ip);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_I1_I4)
                    ConvOvfHelper<int8_t, int32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I1_I8)
                    ConvOvfHelper<int8_t, int64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I1_R4)
                    ConvOvfFpHelper<int8_t, float>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I1_R8)
                    ConvOvfFpHelper<int8_t, double>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_U1_I4)
                    ConvOvfHelper<uint8_t, int32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U1_I8)
                    ConvOvfHelper<uint8_t, int64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U1_R4)
                    ConvOvfFpHelper<uint8_t, float>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U1_R8)
                    ConvOvfFpHelper<uint8_t, double>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_I2_I4)
                    ConvOvfHelper<int16_t, int32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I2_I8)
                    ConvOvfHelper<int16_t, int64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I2_R4)
                    ConvOvfFpHelper<int16_t, float>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I2_R8)
                    ConvOvfFpHelper<int16_t, double>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_U2_I4)
                    ConvOvfHelper<uint16_t, int32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U2_I8)
                    ConvOvfHelper<uint16_t, int64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U2_R4)
                    ConvOvfFpHelper<uint16_t, float>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U2_R8)
                    ConvOvfFpHelper<uint16_t, double>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_I4_U4)
                    ConvOvfHelper<int32_t, uint32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I4_I8)
                    ConvOvfHelper<int32_t, int64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I4_R4)
                    ConvOvfFpHelper<int32_t, float>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I4_R8)
                    ConvOvfFpHelper<int32_t, double>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_U4_I4)
                    ConvOvfHelper<uint32_t, int32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U4_I8)
                    ConvOvfHelper<uint32_t, int64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U4_R4)
                    ConvOvfFpHelper<uint32_t, float>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U4_R8)
                    ConvOvfFpHelper<uint32_t, double>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_I8_U8)
                    ConvOvfHelper<int64_t, uint64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I8_R4)
                    ConvOvfFpHelperI64<float>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I8_R8)
                    ConvOvfFpHelperI64<double>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_U8_I4)
                    ConvOvfHelper<uint64_t, int32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U8_I8)
                    ConvOvfHelper<uint64_t, int64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U8_R4)
                    ConvOvfFpHelperU64<float>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U8_R8)
                    ConvOvfFpHelperU64<double>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_I1_U4)
                    ConvOvfHelper<int8_t, uint32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I1_U8)
                    ConvOvfHelper<int8_t, uint64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_U1_U4)
                    ConvOvfHelper<uint8_t, uint32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U1_U8)
                    ConvOvfHelper<uint8_t, uint64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_I2_U4)
                    ConvOvfHelper<int16_t, uint32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_I2_U8)
                    ConvOvfHelper<int16_t, uint64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_U2_U4)
                    ConvOvfHelper<uint16_t, uint32_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_OVF_U2_U8)
                    ConvOvfHelper<uint16_t, uint64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_I4_U8)
                    ConvOvfHelper<int32_t, uint64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CONV_OVF_U4_U8)
                    ConvOvfHelper<uint32_t, uint64_t>(stack, ip, pFrame);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CONV_U4_U8_SAT)
                {
                    uint64_t val = LOCAL_VAR(ip[2], uint64_t);
                    if (val > UINT32_MAX)
                        LOCAL_VAR(ip[1], uint32_t) = UINT32_MAX;
                    else
                        LOCAL_VAR(ip[1], uint32_t) = (uint32_t)val;
                    ip += 3;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_SWITCH)
                {
                    uint32_t val = LOCAL_VAR(ip[1], uint32_t);
                    uint32_t n = ip[2];
                    ip += 3;
                    if (val < n)
                    {
                        ip += val;
                        ip += *ip;
                    }
                    else
                    {
                        ip += n;
                    }
                    INTOP_NEXT;
                }

#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
                INTOP_CASE(INTOP_SAFEPOINT_TRY_ACTIVATE)
                {
                    pFrame->ip = ip;
                    if (g_TrapReturningThreads)
                        InterpHandleThreadTrap();

                    uint32_t* flag = reinterpret_cast<uint32_t*>(static_cast<uintptr_t>(static_cast<uint32_t>(ip[1])));
                    if (flag != nullptr && VolatileLoad(flag) != 0)
                        InterpTryActivateDelayedR2RCode(pInterpreterFrame, pFrame, pMethod, ip);
                    ip += 2;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_SAFEPOINT_AND_SKIP)
                    pFrame->ip = ip;
                    if (g_TrapReturningThreads)
                        InterpHandleThreadTrap();
                    ip += 2;
                    INTOP_NEXT;
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES

                INTOP_CASE(INTOP_SAFEPOINT)
                    pFrame->ip = ip;
                    if (g_TrapReturningThreads)
                        InterpHandleThreadTrap();
                    ip++;
                    INTOP_NEXT;

#ifdef PERFTRACING_DISABLE_THREADS
                INTOP_CASE(INTOP_PROF_SAMPLEPOINT)
                    pFrame->ip = ip;
                    SamplingProfiler_OnSamplepoint();
                    ip++;
                    INTOP_NEXT;
#endif // PERFTRACING_DISABLE_THREADS

#if defined(TARGET_BROWSER) && defined(PERFTRACING_DISABLE_THREADS)
                INTOP_CASE(INTOP_PROF_ENTER)
                    BrowserProfiler_OnMethodEnter(pMethod->pDataItems[ip[1]]);
                    ip += 2;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_PROF_LEAVE)
                    BrowserProfiler_OnMethodLeave(pMethod->methodHnd);
                    ip++;
                    INTOP_NEXT;
#endif // TARGET_BROWSER && PERFTRACING_DISABLE_THREADS

                INTOP_CASE(INTOP_PGO_COUNT)
                    // Interlocked so concurrent executions of an instrumented method don't lose counts.
                    InterlockedIncrement((LONG*)pMethod->pDataItems[ip[1]]);
                    ip += 2;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_BR)
                    ip += ip[1];
                    INTOP_NEXT;

#define BR_UNOP(datatype, op)           \
    if (LOCAL_VAR(ip[1], datatype) op)  \
        ip += ip[2];                    \
    else \
        ip += 3;

                INTOP_CASE(INTOP_BRFALSE_I4)
                    BR_UNOP(int32_t, == 0);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BRFALSE_I8)
                    BR_UNOP(int64_t, == 0);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BRTRUE_I4)
                    BR_UNOP(int32_t, != 0);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BRTRUE_I8)
                    BR_UNOP(int64_t, != 0);
                    INTOP_NEXT;
#undef BR_UNOP

#define BR_BINOP_COND(cond) \
    if (cond)               \
        ip += ip[3];        \
    else                    \
        ip += 4;

#define BR_BINOP(datatype, op) \
    BR_BINOP_COND(LOCAL_VAR(ip[1], datatype) op LOCAL_VAR(ip[2], datatype))

                INTOP_CASE(INTOP_BEQ_I4)
                    BR_BINOP(int32_t, ==);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BEQ_I8)
                    BR_BINOP(int64_t, ==);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BEQ_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(!isunordered(f1, f2) && f1 == f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BEQ_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(!isunordered(d1, d2) && d1 == d2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BGE_I4)
                    BR_BINOP(int32_t, >=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BGE_I8)
                    BR_BINOP(int64_t, >=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BGE_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(!isunordered(f1, f2) && f1 >= f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BGE_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(!isunordered(d1, d2) && d1 >= d2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BGT_I4)
                    BR_BINOP(int32_t, >);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BGT_I8)
                    BR_BINOP(int64_t, >);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BGT_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(!isunordered(f1, f2) && f1 > f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BGT_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(!isunordered(d1, d2) && d1 > d2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BLT_I4)
                    BR_BINOP(int32_t, <);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BLT_I8)
                    BR_BINOP(int64_t, <);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BLT_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(!isunordered(f1, f2) && f1 < f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BLT_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(!isunordered(d1, d2) && d1 < d2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BLE_I4)
                    BR_BINOP(int32_t, <=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BLE_I8)
                    BR_BINOP(int64_t, <=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BLE_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(!isunordered(f1, f2) && f1 <= f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BLE_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(!isunordered(d1, d2) && d1 <= d2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BNE_UN_I4)
                    BR_BINOP(uint32_t, !=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BNE_UN_I8)
                    BR_BINOP(uint64_t, !=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BNE_UN_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(isunordered(f1, f2) || f1 != f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BNE_UN_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(isunordered(d1, d2) || d1 != d2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BGE_UN_I4)
                    BR_BINOP(uint32_t, >=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BGE_UN_I8)
                    BR_BINOP(uint64_t, >=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BGE_UN_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(isunordered(f1, f2) || f1 >= f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BGE_UN_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(isunordered(d1, d2) || d1 >= d2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BGT_UN_I4)
                    BR_BINOP(uint32_t, >);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BGT_UN_I8)
                    BR_BINOP(uint64_t, >);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BGT_UN_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(isunordered(f1, f2) || f1 > f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BGT_UN_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(isunordered(d1, d2) || d1 > d2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BLE_UN_I4)
                    BR_BINOP(uint32_t, <=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BLE_UN_I8)
                    BR_BINOP(uint64_t, <=);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BLE_UN_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(isunordered(f1, f2) || f1 <= f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BLE_UN_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(isunordered(d1, d2) || d1 <= d2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BLT_UN_I4)
                    BR_BINOP(uint32_t, <);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BLT_UN_I8)
                    BR_BINOP(uint64_t, <);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_BLT_UN_R4)
                {
                    float f1 = LOCAL_VAR(ip[1], float);
                    float f2 = LOCAL_VAR(ip[2], float);
                    BR_BINOP_COND(isunordered(f1, f2) || f1 < f2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_BLT_UN_R8)
                {
                    double d1 = LOCAL_VAR(ip[1], double);
                    double d2 = LOCAL_VAR(ip[2], double);
                    BR_BINOP_COND(isunordered(d1, d2) || d1 < d2);
                    INTOP_NEXT;
                }
#undef BR_BINOP_COND
#undef BR_BINOP

                INTOP_CASE(INTOP_ADD_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) + LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_ADD_I8)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int64_t) + LOCAL_VAR(ip[3], int64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_ADD_R4)
                    LOCAL_VAR(ip[1], float) = LOCAL_VAR(ip[2], float) + LOCAL_VAR(ip[3], float);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_ADD_R8)
                    LOCAL_VAR(ip[1], double) = LOCAL_VAR(ip[2], double) + LOCAL_VAR(ip[3], double);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_ADD_I4_IMM)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) + ip[3];
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_ADD_I8_IMM)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int64_t) + ip[3];
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_ADD_OVF_I4)
                {
                    int32_t i1 = LOCAL_VAR(ip[2], int32_t);
                    int32_t i2 = LOCAL_VAR(ip[3], int32_t);
                    int32_t i3;
                    if (!ClrSafeInt<int32_t>::addition(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int32_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_ADD_OVF_I8)
                {
                    int64_t i1 = LOCAL_VAR(ip[2], int64_t);
                    int64_t i2 = LOCAL_VAR(ip[3], int64_t);
                    int64_t i3;
                    if (!ClrSafeInt<int64_t>::addition(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int64_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_ADD_OVF_UN_I4)
                {
                    uint32_t i1 = LOCAL_VAR(ip[2], uint32_t);
                    uint32_t i2 = LOCAL_VAR(ip[3], uint32_t);
                    uint32_t i3;
                    if (!ClrSafeInt<uint32_t>::addition(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], uint32_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_ADD_OVF_UN_I8)
                {
                    uint64_t i1 = LOCAL_VAR(ip[2], uint64_t);
                    uint64_t i2 = LOCAL_VAR(ip[3], uint64_t);
                    uint64_t i3;
                    if (!ClrSafeInt<uint64_t>::addition(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], uint64_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_SUB_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) - LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_SUB_I8)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int64_t) - LOCAL_VAR(ip[3], int64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_SUB_R4)
                    LOCAL_VAR(ip[1], float) = LOCAL_VAR(ip[2], float) - LOCAL_VAR(ip[3], float);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_SUB_R8)
                    LOCAL_VAR(ip[1], double) = LOCAL_VAR(ip[2], double) - LOCAL_VAR(ip[3], double);
                    ip += 4;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_SUB_OVF_I4)
                {
                    int32_t i1 = LOCAL_VAR(ip[2], int32_t);
                    int32_t i2 = LOCAL_VAR(ip[3], int32_t);
                    int32_t i3;
                    if (!ClrSafeInt<int32_t>::subtraction(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int32_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_SUB_OVF_I8)
                {
                    int64_t i1 = LOCAL_VAR(ip[2], int64_t);
                    int64_t i2 = LOCAL_VAR(ip[3], int64_t);
                    int64_t i3;
                    if (!ClrSafeInt<int64_t>::subtraction(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int64_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_SUB_OVF_UN_I4)
                {
                    uint32_t i1 = LOCAL_VAR(ip[2], uint32_t);
                    uint32_t i2 = LOCAL_VAR(ip[3], uint32_t);
                    uint32_t i3;
                    if (!ClrSafeInt<uint32_t>::subtraction(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], uint32_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_SUB_OVF_UN_I8)
                {
                    uint64_t i1 = LOCAL_VAR(ip[2], uint64_t);
                    uint64_t i2 = LOCAL_VAR(ip[3], uint64_t);
                    uint64_t i3;
                    if (!ClrSafeInt<uint64_t>::subtraction(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], uint64_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_MUL_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) * LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_MUL_I8)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int64_t) * LOCAL_VAR(ip[3], int64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_MUL_R4)
                    LOCAL_VAR(ip[1], float) = LOCAL_VAR(ip[2], float) * LOCAL_VAR(ip[3], float);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_MUL_R8)
                    LOCAL_VAR(ip[1], double) = LOCAL_VAR(ip[2], double) * LOCAL_VAR(ip[3], double);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_MUL_OVF_I4)
                {
                    int32_t i1 = LOCAL_VAR(ip[2], int32_t);
                    int32_t i2 = LOCAL_VAR(ip[3], int32_t);
                    int32_t i3;
                    if (!ClrSafeInt<int32_t>::multiply(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int32_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_MUL_OVF_I8)
                {
                    int64_t i1 = LOCAL_VAR(ip[2], int64_t);
                    int64_t i2 = LOCAL_VAR(ip[3], int64_t);
                    int64_t i3;
                    if (!ClrSafeInt<int64_t>::multiply(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int64_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_MUL_OVF_UN_I4)
                {
                    uint32_t i1 = LOCAL_VAR(ip[2], uint32_t);
                    uint32_t i2 = LOCAL_VAR(ip[3], uint32_t);
                    uint32_t i3;
                    if (!ClrSafeInt<uint32_t>::multiply(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], uint32_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_MUL_OVF_UN_I8)
                {
                    uint64_t i1 = LOCAL_VAR(ip[2], uint64_t);
                    uint64_t i2 = LOCAL_VAR(ip[3], uint64_t);
                    uint64_t i3;
                    if (!ClrSafeInt<uint64_t>::multiply(i1, i2, i3))
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], uint64_t) = i3;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_DIV_I4)
                {
                    int32_t i1 = LOCAL_VAR(ip[2], int32_t);
                    int32_t i2 = LOCAL_VAR(ip[3], int32_t);
                    if (i2 == 0)
                        INTERP_THROW(kDivideByZeroException);
                    if (i2 == -1 && i1 == INT32_MIN)
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int32_t) = i1 / i2;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_DIV_I8)
                {
                    int64_t l1 = LOCAL_VAR(ip[2], int64_t);
                    int64_t l2 = LOCAL_VAR(ip[3], int64_t);
                    if (l2 == 0)
                        INTERP_THROW(kDivideByZeroException);
                    if (l2 == -1 && l1 == INT64_MIN)
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int64_t) = l1 / l2;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_DIV_R4)
                    LOCAL_VAR(ip[1], float) = LOCAL_VAR(ip[2], float) / LOCAL_VAR(ip[3], float);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_DIV_R8)
                    LOCAL_VAR(ip[1], double) = LOCAL_VAR(ip[2], double) / LOCAL_VAR(ip[3], double);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_DIV_UN_I4)
                {
                    uint32_t i2 = LOCAL_VAR(ip[3], uint32_t);
                    if (i2 == 0)
                        INTERP_THROW(kDivideByZeroException);
                    LOCAL_VAR(ip[1], uint32_t) = LOCAL_VAR(ip[2], uint32_t) / i2;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_DIV_UN_I8)
                {
                    uint64_t l2 = LOCAL_VAR(ip[3], uint64_t);
                    if (l2 == 0)
                        INTERP_THROW(kDivideByZeroException);
                    LOCAL_VAR(ip[1], uint64_t) = LOCAL_VAR(ip[2], uint64_t) / l2;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_REM_I4)
                {
                    int32_t i1 = LOCAL_VAR(ip[2], int32_t);
                    int32_t i2 = LOCAL_VAR(ip[3], int32_t);
                    if (i2 == 0)
                        INTERP_THROW(kDivideByZeroException);
                    if (i2 == -1 && i1 == INT32_MIN)
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int32_t) = i1 % i2;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_REM_I8)
                {
                    int64_t l1 = LOCAL_VAR(ip[2], int64_t);
                    int64_t l2 = LOCAL_VAR(ip[3], int64_t);
                    if (l2 == 0)
                        INTERP_THROW(kDivideByZeroException);
                    if (l2 == -1 && l1 == INT64_MIN)
                        INTERP_THROW(kOverflowException);
                    LOCAL_VAR(ip[1], int64_t) = l1 % l2;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_REM_R4)
                    LOCAL_VAR(ip[1], float) = fmodf(LOCAL_VAR(ip[2], float), LOCAL_VAR(ip[3], float));
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_REM_R8)
                    LOCAL_VAR(ip[1], double) = fmod(LOCAL_VAR(ip[2], double), LOCAL_VAR(ip[3], double));
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_REM_UN_I4)
                {
                    uint32_t i2 = LOCAL_VAR(ip[3], uint32_t);
                    if (i2 == 0)
                        INTERP_THROW(kDivideByZeroException);
                    LOCAL_VAR(ip[1], uint32_t) = LOCAL_VAR(ip[2], uint32_t) % i2;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_REM_UN_I8)
                {
                    uint64_t l2 = LOCAL_VAR(ip[3], uint64_t);
                    if (l2 == 0)
                        INTERP_THROW(kDivideByZeroException);
                    LOCAL_VAR(ip[1], uint64_t) = LOCAL_VAR(ip[2], uint64_t) % l2;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_SHL_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) << LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_SHL_I8)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int64_t) << LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_SHR_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) >> LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_SHR_I8)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int64_t) >> LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_SHR_UN_I4)
                    LOCAL_VAR(ip[1], uint32_t) = LOCAL_VAR(ip[2], uint32_t) >> LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_SHR_UN_I8)
                    LOCAL_VAR(ip[1], uint64_t) = LOCAL_VAR(ip[2], uint64_t) >> LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_NEG_I4)
                    LOCAL_VAR(ip[1], int32_t) = - LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_NEG_I8)
                    LOCAL_VAR(ip[1], int64_t) = - LOCAL_VAR(ip[2], int64_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_NEG_R4)
                    LOCAL_VAR(ip[1], float) = - LOCAL_VAR(ip[2], float);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_NEG_R8)
                    LOCAL_VAR(ip[1], double) = - LOCAL_VAR(ip[2], double);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_NOT_I4)
                    LOCAL_VAR(ip[1], int32_t) = ~ LOCAL_VAR(ip[2], int32_t);
                    ip += 3;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_NOT_I8)
                    LOCAL_VAR(ip[1], int64_t) = ~ LOCAL_VAR(ip[2], int64_t);
                    ip += 3;
                    INTOP_NEXT;

                INTOP_CASE(INTOP_AND_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) & LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_AND_I8)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int64_t) & LOCAL_VAR(ip[3], int64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_OR_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) | LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_OR_I8)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int64_t) | LOCAL_VAR(ip[3], int64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_XOR_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) ^ LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_XOR_I8)
                    LOCAL_VAR(ip[1], int64_t) = LOCAL_VAR(ip[2], int64_t) ^ LOCAL_VAR(ip[3], int64_t);
                    ip += 4;
                    INTOP_NEXT;

#define CMP_BINOP_FP(datatype, op, noOrderVal)      \
    do {                                            \
        datatype f1 = LOCAL_VAR(ip[2], datatype);   \
        datatype f2 = LOCAL_VAR(ip[3], datatype);   \
        if (isunordered(f1, f2))                    \
            LOCAL_VAR(ip[1], int32_t) = noOrderVal; \
        else                                        \
            LOCAL_VAR(ip[1], int32_t) = f1 op f2;   \
        ip += 4;                                    \
    } while (0)

                INTOP_CASE(INTOP_CZERO_I)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], intptr_t) != 0;
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CEQ_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) == LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CEQ_I8)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int64_t) == LOCAL_VAR(ip[3], int64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CEQ_R4)
                    CMP_BINOP_FP(float, ==, 0);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CEQ_R8)
                    CMP_BINOP_FP(double, ==, 0);
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CGT_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) > LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CGT_I8)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int64_t) > LOCAL_VAR(ip[3], int64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CGT_R4)
                    CMP_BINOP_FP(float, >, 0);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CGT_R8)
                    CMP_BINOP_FP(double, >, 0);
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CGT_UN_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], uint32_t) > LOCAL_VAR(ip[3], uint32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CGT_UN_I8)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], uint64_t) > LOCAL_VAR(ip[3], uint64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CGT_UN_R4)
                    CMP_BINOP_FP(float, >, 1);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CGT_UN_R8)
                    CMP_BINOP_FP(double, >, 1);
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CLT_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int32_t) < LOCAL_VAR(ip[3], int32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CLT_I8)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], int64_t) < LOCAL_VAR(ip[3], int64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CLT_R4)
                    CMP_BINOP_FP(float, <, 0);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CLT_R8)
                    CMP_BINOP_FP(double, <, 0);
                    INTOP_NEXT;

                INTOP_CASE(INTOP_CLT_UN_I4)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], uint32_t) < LOCAL_VAR(ip[3], uint32_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CLT_UN_I8)
                    LOCAL_VAR(ip[1], int32_t) = LOCAL_VAR(ip[2], uint64_t) < LOCAL_VAR(ip[3], uint64_t);
                    ip += 4;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CLT_UN_R4)
                    CMP_BINOP_FP(float, <, 1);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_CLT_UN_R8)
                    CMP_BINOP_FP(double, <, 1);
                    INTOP_NEXT;
#undef CMP_BINOP_FP

#define LDIND(dtype, ftype)                                 \
    do {                                                    \
        char *src = LOCAL_VAR(ip[2], char*);                \
        NULL_CHECK(src);                                    \
        LOCAL_VAR(ip[1], dtype) = *(ftype*)(src + ip[3]);   \
        ip += 4;                                            \
    } while (0)

                INTOP_CASE(INTOP_LDIND_I1)
                    LDIND(int32_t, int8_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDIND_U1)
                    LDIND(int32_t, uint8_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDIND_I2)
                    LDIND(int32_t, int16_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDIND_U2)
                    LDIND(int32_t, uint16_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDIND_I4)
                    LDIND(int32_t, int32_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDIND_I8)
                    LDIND(int64_t, int64_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDIND_R4)
                    LDIND(float, float);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_LDIND_R8)
                    LDIND(double, double);
                    INTOP_NEXT;
#undef LDIND
                INTOP_CASE(INTOP_LDIND_VT)
                {
                    char *src = LOCAL_VAR(ip[2], char*);
                    NULL_CHECK(src);
                    memcpy(LOCAL_VAR_ADDR(ip[1], void), (char*)src + ip[3], ip[4]);
                    ip += 5;
                    INTOP_NEXT;
                }

#define STIND(dtype, ftype)                                         \
    do                                                              \
    {                                                               \
        char *dst = LOCAL_VAR(ip[1], char*);                        \
        NULL_CHECK(dst);                                            \
        *(ftype*)(dst + ip[3]) = (ftype)(LOCAL_VAR(ip[2], dtype));  \
        ip += 4;                                                    \
    } while (0)

                INTOP_CASE(INTOP_STIND_I1)
                    STIND(int32_t, int8_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_STIND_U1)
                    STIND(int32_t, uint8_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_STIND_I2)
                    STIND(int32_t, int16_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_STIND_U2)
                    STIND(int32_t, uint16_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_STIND_I4)
                    STIND(int32_t, int32_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_STIND_I8)
                    STIND(int64_t, int64_t);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_STIND_R4)
                    STIND(float, float);
                    INTOP_NEXT;
                INTOP_CASE(INTOP_STIND_R8)
                    STIND(double, double);
                    INTOP_NEXT;
#undef STIND
                INTOP_CASE(INTOP_STIND_O)
                {
                    char *dst = LOCAL_VAR(ip[1], char*);
                    OBJECTREF storeObj = LOCAL_VAR_OBJREF(ip[2]);
                    NULL_CHECK(dst);
                    SetObjectReferenceUnchecked((OBJECTREF*)(dst + ip[3]), storeObj);
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STIND_VT_NOREF)
                {
                    char *dest = LOCAL_VAR(ip[1], char*);
                    NULL_CHECK(dest);
                    memcpyNoGCRefs(dest + ip[3], LOCAL_VAR_ADDR(ip[2], void), ip[4]);
                    ip += 5;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STIND_VT)
                {
                    MethodTable *pMT = (MethodTable*)pMethod->pDataItems[ip[4]];
                    char *dest = LOCAL_VAR(ip[1], char*);
                    NULL_CHECK(dest);
                    CopyValueClassUnchecked(dest + ip[3], LOCAL_VAR_ADDR(ip[2], void), pMT);
                    ip += 5;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDFLDA)
                {
                    char *src = LOCAL_VAR(ip[2], char*);
                    NULL_CHECK(src);
                    LOCAL_VAR(ip[1], char*) = src + ip[3];
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_CALL_HELPER_P_P)
                {
                    void* helperArg = pMethod->pDataItems[ip[3]];

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_P_P helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_P_P>(pMethod, ip[2], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass argument to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg;

                        targetMethod = pILTargetMethod;
                        ip += 4;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);

                    int32_t resultVar = ip[1];
                    // Same as INTOP_CALL: the stack walk treats the ip as a return address and moves it back by
                    // STACKWALK_CONTROLPC_ADJUST_OFFSET, so record the ip of the next instruction.
                    ip += 4;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, void*) = Call_HELPER_FTN_P_P(helperFtn, helperArg);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_P_S)
                {
                    void* helperArg = LOCAL_VAR(ip[2], void*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_P_P helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_P_P>(pMethod, ip[3], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass argument to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg;
                        targetMethod = pILTargetMethod;
                        ip += 4;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);

                    int32_t resultVar = ip[1];
                    ip += 4;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, void*) = Call_HELPER_FTN_P_P(helperFtn, helperArg);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_GET_RUNTIME_TYPE_FROM_HANDLE)
                {
                    void* typeHandle = LOCAL_VAR(ip[2], void*);

                    if (typeHandle == nullptr)
                    {
                        LOCAL_VAR(ip[1], Object*) = nullptr;
                    }
                    else
                    {
                        TypeHandle handle = TypeHandle::FromPtr(typeHandle);
                        OBJECTREF runtimeType = handle.GetManagedClassObjectIfExists();
                        if (runtimeType == nullptr)
                        {
                            pFrame->ip = ip;
                            runtimeType = handle.GetManagedClassObject();
                        }
                        SET_LOCAL_VAR_OBJREF(ip[1], runtimeType);
                    }

                    ip += 3;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_P_PS)
                {
                    void* helperArg1 = pMethod->pDataItems[ip[4]];
                    void* helperArg2 = LOCAL_VAR(ip[2], void*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_P_PP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_P_PP>(pMethod, ip[3], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;

                        targetMethod = pILTargetMethod;
                        ip += 5;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    int32_t resultVar = ip[1];
                    ip += 5;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, void*) = Call_HELPER_FTN_P_PP(helperFtn, helperArg1, helperArg2);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_P_SP)
                {
                    void* helperArg1 = LOCAL_VAR(ip[2], void*);
                    void* helperArg2 = pMethod->pDataItems[ip[4]];

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_P_PP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_P_PP>(pMethod, ip[3], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;

                        targetMethod = pILTargetMethod;
                        ip += 5;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    int32_t resultVar = ip[1];
                    ip += 5;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, void*) = Call_HELPER_FTN_P_PP(helperFtn, helperArg1, helperArg2);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_P_G)
                {
                    // DoGenericLookup can throw and trigger a GC. Its exceptions mark this frame faulting, so for them
                    // the ip is not adjusted and has to be the start of this instruction.
                    pFrame->ip = ip;
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[4]];
                    void* helperArg = DoGenericLookup(LOCAL_VAR(ip[2], void*), pLookup);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_P_P helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_P_P>(pMethod, ip[3], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass argument to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg;

                        targetMethod = pILTargetMethod;
                        ip += 5;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    int32_t resultVar = ip[1];
                    ip += 5;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, void*) = Call_HELPER_FTN_P_P(helperFtn, helperArg);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_P_GS)
                {
                    pFrame->ip = ip;
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[5]];
                    void* helperArg1 = DoGenericLookup(LOCAL_VAR(ip[2], void*), pLookup);
                    void* helperArg2 = LOCAL_VAR(ip[3], void*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_P_PP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_P_PP>(pMethod, ip[4], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;

                        targetMethod = pILTargetMethod;
                        ip += 6;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    int32_t resultVar = ip[1];
                    ip += 6;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, void*) = Call_HELPER_FTN_P_PP(helperFtn, helperArg1, helperArg2);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_P_GA)
                {
                    pFrame->ip = ip;
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[5]];
                    void* helperArg1 = DoGenericLookup(LOCAL_VAR(ip[2], void*), pLookup);
                    void* helperArg2 = LOCAL_VAR_ADDR(ip[3], void*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_P_PP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_P_PP>(pMethod, ip[4], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;

                        targetMethod = pILTargetMethod;
                        ip += 6;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    int32_t resultVar = ip[1];
                    ip += 6;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, void*) = Call_HELPER_FTN_P_PP(helperFtn, helperArg1, helperArg2);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_P_PA)
                {
                    void* helperArg1 = pMethod->pDataItems[ip[4]];
                    void* helperArg2 = LOCAL_VAR_ADDR(ip[2], void*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_P_PP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_P_PP>(pMethod, ip[3], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;

                        targetMethod = pILTargetMethod;
                        ip += 5;
                        goto CALL_INTERP_METHOD;
                    }

                    int32_t resultVar = ip[1];
                    ip += 5;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, void*) = Call_HELPER_FTN_P_PP(helperFtn, helperArg1, helperArg2);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_V_AGS)
                {
                    pFrame->ip = ip;
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[5]];
                    void* helperArg1 = LOCAL_VAR_ADDR(ip[1], void*);
                    void* helperArg2 = DoGenericLookup(LOCAL_VAR(ip[2], void*), pLookup);
                    void* helperArg3 = LOCAL_VAR(ip[3], void*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_V_PPP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_V_PPP>(pMethod, ip[4], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;
                        LOCAL_VAR(callArgsOffset + 2 * INTERP_STACK_SLOT_SIZE, void*) = helperArg3;

                        targetMethod = pILTargetMethod;
                        ip += 6;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    ip += 6;
                    pFrame->ip = ip;
                    Call_HELPER_FTN_V_PPP(helperFtn, helperArg1, helperArg2, helperArg3);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_V_APS)
                {
                    void* helperArg1 = LOCAL_VAR_ADDR(ip[1], void*);
                    void* helperArg2 = pMethod->pDataItems[ip[4]];
                    void* helperArg3 = LOCAL_VAR(ip[2], void*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_V_PPP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_V_PPP>(pMethod, ip[3], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;
                        LOCAL_VAR(callArgsOffset + 2 * INTERP_STACK_SLOT_SIZE, void*) = helperArg3;

                        targetMethod = pILTargetMethod;
                        ip += 5;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    ip += 5;
                    pFrame->ip = ip;
                    Call_HELPER_FTN_V_PPP(helperFtn, helperArg1, helperArg2, helperArg3);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_V_SA)
                {
                    void* helperArg1 = LOCAL_VAR(ip[1], void*);
                    void* helperArg2 = LOCAL_VAR_ADDR(ip[2], void*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_V_PP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_V_PP>(pMethod, ip[3], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;

                        targetMethod = pILTargetMethod;
                        ip += 4;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    ip += 4;
                    pFrame->ip = ip;
                    Call_HELPER_FTN_V_PP(helperFtn, helperArg1, helperArg2);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_CALL_HELPER_V_SS)
                {
                    void* helperArg1 = LOCAL_VAR(ip[1], void*);
                    void* helperArg2 = LOCAL_VAR(ip[2], void*);
                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_V_PP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_V_PP>(pMethod, ip[3], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = pMethod->allocaSize;
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;

                        targetMethod = pILTargetMethod;
                        ip += 4;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    ip += 4;
                    pFrame->ip = ip;
                    Call_HELPER_FTN_V_PP(helperFtn, helperArg1, helperArg2);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_HELPER_V_SSS)
                {
                    void* helperArg1 = LOCAL_VAR(ip[1], void*);
                    void* helperArg2 = LOCAL_VAR(ip[2], void*);
                    void* helperArg3 = LOCAL_VAR(ip[3], void*);
                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_V_PPP helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_V_PPP>(pMethod, ip[4], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = pMethod->allocaSize;
                        callArgsOffset = pMethod->allocaSize;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = helperArg1;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = helperArg2;
                        LOCAL_VAR(callArgsOffset + 2 * INTERP_STACK_SLOT_SIZE, void*) = helperArg3;

                        targetMethod = pILTargetMethod;
                        ip += 5;
                        goto CALL_INTERP_METHOD;
                    }

                    _ASSERTE(helperFtn != NULL);
                    ip += 5;
                    pFrame->ip = ip;
                    Call_HELPER_FTN_V_PPP(helperFtn, helperArg1, helperArg2, helperArg3);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALLVIRT_TAIL)
                INTOP_CASE(INTOP_CALLVIRT)
                {
                    pFrame->ip = ip;
                    frameNeedsTailcallUpdate = (opcode == INTOP_CALLVIRT_TAIL);
                    returnOffset = ip[1];
                    callArgsOffset = ip[2];
                    methodSlot = ip[3];

                    MethodDesc *pMD = (MethodDesc*)pMethod->pDataItems[methodSlot];

                    Object *pThisObj = LOCAL_VAR(callArgsOffset, Object*);
                    NULL_CHECK(pThisObj);

                    MethodTable *pObjMT = pThisObj->GetMethodTable();

                    // Interpreter-FIXME: It would be nice to have these caches initialized at compile time instead
                    // Obtain the cached dispatch token or initialize it
                    size_t dispatchToken = (size_t)VolatileLoadWithoutBarrier(&pMethod->pDataItems[ip[4]]);
                    if (dispatchToken == 0)
                    {
                        dispatchToken = CreateDispatchTokenForMethod(pMD);
                        VolatileStoreWithoutBarrier(&pMethod->pDataItems[ip[4]], (void*)dispatchToken);
                    }
                    // The token hash is cached in the data item immediately following the dispatchToken
                    size_t dispatchTokenHash = (size_t)VolatileLoadWithoutBarrier(&pMethod->pDataItems[ip[4] + 1]);
                    if (dispatchTokenHash == 0)
                    {
                        dispatchTokenHash = DispatchToken::From_SIZE_T(dispatchToken).GetHash();
                        VolatileStoreWithoutBarrier(&pMethod->pDataItems[ip[4] + 1], (void*)dispatchTokenHash);
                    }

                    // Try cache lookup first
                    targetMethod = g_InterpDispatchCache.Lookup(dispatchToken, pObjMT, (uint16_t)dispatchTokenHash);

                    if (targetMethod == NULL)
                    {
                        // miss, resolve the virtual method and cache it. The receiver is re-read from its slot:
                        // CreateDispatchTokenForMethod above can trigger a GC.
                        targetMethod = ResolveVirtualCallTarget(pMD, LOCAL_VAR(callArgsOffset, Object*), pObjMT);
                        g_InterpDispatchCache.Insert(dispatchToken, pObjMT, targetMethod, (uint16_t)dispatchTokenHash);
                    }

                    ip += 5;
                    goto CALL_INTERP_METHOD;
                }

                INTOP_CASE(INTOP_CALLI_TAIL)
                INTOP_CASE(INTOP_CALLI)
                {
                    frameNeedsTailcallUpdate = (opcode == INTOP_CALLI_TAIL);
                    returnOffset = ip[1];
                    int8_t* returnValueAddress = LOCAL_VAR_ADDR(returnOffset, int8_t);
                    callArgsOffset = ip[2];
                    int8_t* callArgsAddress = LOCAL_VAR_ADDR(callArgsOffset, int8_t);
                    int32_t calliFunctionPointerVar = ip[3];
                    int32_t calliCookie = ip[4];
                    int32_t flags = ip[5];

                    InterpreterCalliCookie cookie = (InterpreterCalliCookie)pMethod->pDataItems[calliCookie];
                    ip += 6;

                    // Save current execution state for when we return from called method
                    pFrame->ip = ip;

                    PCODE calliFunctionPointer = LOCAL_VAR(calliFunctionPointerVar, PCODE);
                    _ASSERTE(calliFunctionPointer);

                    if (flags & (int32_t)CalliFlags::PInvoke)
                    {
                        frameNeedsTailcallUpdate = false;
                        if (flags & (int32_t)CalliFlags::SuppressGCTransition)
                        {
                            InvokeUnmanagedCalli(calliFunctionPointer, cookie, callArgsAddress, returnValueAddress);
                        }
                        else
                        {
                            InvokeUnmanagedCalliWithTransition(calliFunctionPointer, cookie, stack, pFrame, callArgsAddress, returnValueAddress);
                        }
                    }
#ifdef FEATURE_CACHED_INTERFACE_DISPATCH
                    else if (calliFunctionPointer == (PCODE)CID_VirtualOpenDelegateDispatch)
                    {
                        // For an open virtual delegate, _methodPtrAux is CID_VirtualOpenDelegateDispatch,
                        // which expects the address of _methodPtrAux in a hidden argument that calli cannot
                        // express; resolve the target as INTOP_CALLDELEGATE does.
                        // Workaround for https://github.com/dotnet/runtime/issues/134733.

                        // The shuffle thunk's 'this' is the delegate.
                        DELEGATEREF delegateObj = (DELEGATEREF)LOCAL_VAR_OBJREF(0);
                        _ASSERTE(((MethodDesc*)pMethod->methodHnd)->IsILStub() && ((MethodDesc*)pMethod->methodHnd)->AsDynamicMethodDesc()->IsDelegateShuffleThunk());
                        _ASSERTE(delegateObj != NULL && delegateObj->GetMethodPtrAux() == calliFunctionPointer);
                        Object *pThisObj = *(Object**)callArgsAddress;
                        NULL_CHECK(pThisObj);
                        targetMethod = ResolveOpenVirtualDelegateTarget(delegateObj, pThisObj);
                        goto CALL_INTERP_METHOD;
                    }
#endif // FEATURE_CACHED_INTERFACE_DISPATCH
#ifndef FEATURE_PORTABLE_ENTRYPOINTS
// If we're not using portable entrypoints, we can use NonVirtualEntry2MethodDesc to figure out where tailcalls go. Since this is
// somewhat expensive, we only do it for tailcalls which are relatively rare.
// TODO-Interpreter: It is plausible that we might want to do the NonVirtualEntry2MethodDesc check for non-tailcall calli as well
//                   or possibly a slight variant where we build a path for NonVitualEntry2MethodDesc which is lock-free but might fail
                    else if (frameNeedsTailcallUpdate && (targetMethod = NonVirtualEntry2MethodDesc(calliFunctionPointer)) != NULL)
                    {
                        goto CALL_INTERP_METHOD;
                    }
#endif // !FEATURE_PORTABLE_ENTRYPOINTS
                    else
                    {
                        Object** pCalliContinuationRet = pInterpreterFrame->GetContinuationPtr();
#ifdef FEATURE_PORTABLE_ENTRYPOINTS
                        // On portable entry point platforms, managed calli targets are portable
                        // entry points and always have a MethodDesc.
                        targetMethod = PortableEntryPoint::GetMethodDesc(calliFunctionPointer);
                        // If the method has native code, call it via InvokeCalliStub without going
                        // through CALL_INTERP_METHOD. It is a small optimization and also necessary
                        // for correctness for Newobj allocator helpers where the MethodDesc does not
                        // represent the actual entrypoint.
                        if (PortableEntryPoint::PrefersInterpreterEntryPoint(calliFunctionPointer) || !PortableEntryPoint::HasNativeEntryPoint(calliFunctionPointer))
                            goto CALL_INTERP_METHOD;

                        cookie = targetMethod->GetCalliCookie();
                        if (cookie == NULL)
                        {
                            cookie = GetCookieForManagedMethod(targetMethod);
                            _ASSERTE(cookie != NULL);
                            targetMethod->SetCalliCookie(cookie);
                            cookie = targetMethod->GetCalliCookie();
                        }

                        // Only async callees take the continuation arg.
                        //
                        if (!targetMethod->IsAsyncMethod())
                            pCalliContinuationRet = nullptr;
#endif // FEATURE_PORTABLE_ENTRYPOINTS
                        frameNeedsTailcallUpdate = false;
                        InvokeCalliStub(calliFunctionPointer, cookie, callArgsAddress, returnValueAddress, pCalliContinuationRet);
                    }

                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_PINVOKE)
                {
                    // This opcode handles p/invokes that don't use a managed wrapper for marshaling. These
                    //  calls are special in that they need an InlinedCallFrame in order for proper EH to happen

                    frameNeedsTailcallUpdate = false;
                    returnOffset = ip[1];
                    callArgsOffset = ip[2];
                    int8_t* callArgsAddress = LOCAL_VAR_ADDR(callArgsOffset, int8_t);
                    int8_t* returnValueAddress = LOCAL_VAR_ADDR(returnOffset, int8_t);
                    methodSlot = ip[3];
                    int32_t targetAddrSlot = ip[4];
                    int32_t flags = ip[5];

                    ip += 6;
                    targetMethod = (MethodDesc*)pMethod->pDataItems[methodSlot];
                    PCODE callTarget = (flags & (int32_t)PInvokeCallFlags::Indirect)
                        ? *(PCODE *)pMethod->pDataItems[targetAddrSlot]
                        : (PCODE)pMethod->pDataItems[targetAddrSlot];

                    // Save current execution state for when we return from called method
                    pFrame->ip = ip;

                    if (flags & (int32_t)PInvokeCallFlags::SuppressGCTransition)
                    {
                        InvokeUnmanagedMethod(targetMethod, callArgsAddress, returnValueAddress, callTarget);
                    }
                    else
                    {
                        InvokeUnmanagedMethodWithTransition(targetMethod, stack, pFrame, callArgsAddress, returnValueAddress, callTarget);
                    }

                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALLDELEGATE_TAIL)
                INTOP_CASE(INTOP_CALLDELEGATE)
                {
                    pFrame->ip = ip;
                    frameNeedsTailcallUpdate = (opcode == INTOP_CALLDELEGATE_TAIL);
                    returnOffset = ip[1];
                    callArgsOffset = ip[2];
                    methodSlot = ip[3];

                    int8_t* returnValueAddress = LOCAL_VAR_ADDR(returnOffset, int8_t);

                    // Argument sizes used for open virtual delegate dispatch to remove the delegate object
                    // from the argument list while preserving 16-byte alignment for V128 arguments.
                    int32_t sizeOfArgsUpto16ByteAlignment = ip[4];
                    int32_t targetArgsSize = ip[5];
                    ip += 6;

                    // The null checks below run after ip is advanced, so they throw with the ip of this instruction
                    DELEGATEREF delegateObj = (DELEGATEREF)LOCAL_VAR_OBJREF(callArgsOffset);
                    if (delegateObj == NULL)
                        InterpThrow(pFrame, ip - 6, kNullReferenceException);
                    PCODE targetAddress = delegateObj->GetMethodPtr();
                    DelegateEEClass *pDelClass = (DelegateEEClass*)delegateObj->GetMethodTable()->GetClass();
                    if (pDelClass->m_pInstRetBuffCallStub == targetAddress ||
                        pDelClass->m_pStaticCallStub == targetAddress)
                    {
                        // This implies that we're using a delegate shuffle thunk to strip off the first parameter to the method
                        // and call the actual underlying method. We allow for tail-calls to work and for greater efficiency in the
                        // interpreter by skipping the shuffle thunk and calling the actual target method directly.
                        PCODE actualTarget = delegateObj->GetMethodPtrAux();

                        // Detect open virtual dispatch scenario
                        bool isOpenVirtual = false;
                        INTERFACE_DISPATCH_CACHED_OR_VSD(
                            if (actualTarget == (PCODE)CID_VirtualOpenDelegateDispatch)
                            {
                                isOpenVirtual = true;
                            },
                            if (VirtualCallStubManager::isStubStatic(actualTarget))
                            {
                                isOpenVirtual = true;
                            }
                        );

                        if (isOpenVirtual)
                        {
                            Object *pThisObj = LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, Object*);
                            if (pThisObj == NULL)
                                InterpThrow(pFrame, ip - 6, kNullReferenceException);
                            targetMethod = ResolveOpenVirtualDelegateTarget(delegateObj, pThisObj);
                        }
                        else
                        {
                            targetMethod = NonVirtualEntry2MethodDesc(actualTarget);
                        }

                        PTR_InterpByteCodeStart targetIp;
                        if (!targetMethod->IsInterpreterCodeInitialized(targetIp))
                        {
                            targetIp = PrepareInterpreterCode(targetMethod, pFrame, pInterpreterFrame, ip);
                        }
                        if (targetIp != NULL)
                        {
                            pFrame->ip = ip;
                            InterpMethod* pTargetMethod = targetIp->Method;
                            if (frameNeedsTailcallUpdate)
                            {
                                ShiftDelegateCallArgs(stack, callArgsOffset, sizeOfArgsUpto16ByteAlignment, pTargetMethod->argsSize);
                                UpdateFrameForTailCall(pFrame, targetIp, LOCAL_VAR_ADDR(callArgsOffset, int8_t));
                                frameNeedsTailcallUpdate = false;
                            }
                            else
                            {
                                ShiftDelegateCallArgs(stack, callArgsOffset, sizeOfArgsUpto16ByteAlignment, pTargetMethod->argsSize);

                                // Allocate child frame.
                                InterpMethodContextFrame *pChildFrame = pFrame->pNext;
                                if (!pChildFrame)
                                {
                                    pChildFrame = (InterpMethodContextFrame*)alloca(sizeof(InterpMethodContextFrame));
                                    // We make sure that a new frame can't be seen with invalid ip/next when a stack
                                    // overflow is triggered at a location outside of our control.
                                    pChildFrame->ip = NULL;
                                    pChildFrame->pNext = NULL;
                                    CompilerBarrier();
                                    pFrame->pNext = pChildFrame;
                                }
                                pChildFrame->ReInit(pFrame, targetIp, returnValueAddress, LOCAL_VAR_ADDR(callArgsOffset, int8_t));
                                pFrame = pChildFrame;
                            }
                            // Set execution state for the new frame
                            pMethod = pFrame->startIp->Method;
                            _ASSERTE(pMethod->CheckIntegrity());
                            stack = pFrame->pStack;
                            ip = pFrame->startIp->GetByteCodes();

                            if (UNLIKELY(stack + pMethod->allocaSize > pThreadContext->pStackEnd))
                            {
                                pFrame->ip = ip;
                                HandleInterpreterStackOverflow(pInterpreterFrame);
                                UNREACHABLE();
                            }
                            pThreadContext->pStackPointer = stack + pMethod->allocaSize;
                            INTOP_NEXT;
                        }
                        else if (isOpenVirtual)
                        {
                            ShiftDelegateCallArgs(stack, callArgsOffset, sizeOfArgsUpto16ByteAlignment, targetArgsSize);

                            goto CALL_INTERP_METHOD;
                        }
                    }

                    // Re-read the delegate from its slot: PrepareInterpreterCode above can trigger a GC.
                    OBJECTREF targetMethodObj = ((DELEGATEREF)LOCAL_VAR_OBJREF(callArgsOffset))->GetTarget();
                    SET_LOCAL_VAR_OBJREF(callArgsOffset, targetMethodObj);

                    if ((targetMethod = NonVirtualEntry2MethodDesc(targetAddress)) != NULL)
                    {
                        // In this case targetMethod holds a pointer to the MethodDesc that will be called by using targetMethodObj as
                        // the this pointer. This may be the final method (in the case of instance method delegates), or it may be a
                        // shuffle thunk, or multicast invoke method.
                        goto CALL_INTERP_METHOD;
                    }

                    // targetMethod holds a pointer to the Invoke method of the delegate, not the final actual target.
                    targetMethod = (MethodDesc*)pMethod->pDataItems[methodSlot];
                    int8_t* callArgsAddress = LOCAL_VAR_ADDR(callArgsOffset, int8_t);

                    // Save current execution state for when we return from called method
                    pFrame->ip = ip;

                    frameNeedsTailcallUpdate = false;
                    InvokeDelegateInvokeMethod(targetMethod, callArgsAddress, returnValueAddress, targetAddress, pInterpreterFrame->GetContinuationPtr());
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL)
                {
                    // Fast path for the common calls whose target code is already prepared: an interpreted target
                    // with a cached child frame and room on the stack, or a compiled target. It uses only
                    // block-local state; everything else takes the shared path below.
                    MethodDesc* pCallTarget = (MethodDesc*)pMethod->pDataItems[ip[3]];
                    InterpByteCodeStart* pCallTargetIp;
                    if (LIKELY(pCallTarget->IsInterpreterCodeInitialized(pCallTargetIp)))
                    {
                        int8_t* pCallArgs = LOCAL_VAR_ADDR(ip[2], int8_t);
                        if (pCallTargetIp == NULL)
                        {
                            int8_t* pCallRet = LOCAL_VAR_ADDR(ip[1], int8_t);
                            ip += 4;
                            pFrame->ip = ip;
                            InvokeManagedMethod(pCallTarget, pCallArgs, pCallRet, (PCODE)NULL, pInterpreterFrame->GetContinuationPtr());
                            INTOP_NEXT;
                        }
                        InterpMethodContextFrame* pChildFrame = pFrame->pNext;
                        InterpMethod* pCallTargetMethod = pCallTargetIp->Method;
                        if (LIKELY(pChildFrame != NULL && pCallArgs + pCallTargetMethod->allocaSize <= pThreadContext->pStackEnd))
                        {
                            pFrame->ip = ip + 4;
                            pChildFrame->ReInit(pFrame, pCallTargetIp, LOCAL_VAR_ADDR(ip[1], int8_t), pCallArgs);
                            pFrame = pChildFrame;
                            assert(((size_t)pFrame->pStack % INTERP_STACK_ALIGNMENT) == 0);
                            pMethod = pCallTargetMethod;
                            _ASSERTE(pMethod->CheckIntegrity());
                            stack = pCallArgs;
                            ip = pCallTargetIp->GetByteCodes();
                            pThreadContext->pStackPointer = stack + pMethod->allocaSize;
                            INTOP_NEXT;
                        }
                    }
                    returnOffset = ip[1];
                    callArgsOffset = ip[2];
                    methodSlot = ip[3];
                    ip += 4;
                    goto CALL_INTERP_SLOT;
                }
                INTOP_CASE(INTOP_CALL_NULLCHECK)
                    // Check the target this pointer in the call for null
                    NULL_CHECK(LOCAL_VAR(ip[2], void*));
#if !USE_COMPUTED_GOTO
                    FALLTHROUGH;
#endif
                INTOP_CASE(INTOP_CALL_TAIL)
                {
                    frameNeedsTailcallUpdate = (opcode == INTOP_CALL_TAIL);
                    returnOffset = ip[1];
                    callArgsOffset = ip[2];
                    methodSlot = ip[3];

                    ip += 4;
CALL_INTERP_SLOT:
                    targetMethod = (MethodDesc*)pMethod->pDataItems[methodSlot];
CALL_INTERP_METHOD:

                    int8_t* callArgsAddress = LOCAL_VAR_ADDR(callArgsOffset, int8_t);
                    int8_t* returnValueAddress = LOCAL_VAR_ADDR(returnOffset, int8_t);
                    // Save current execution state for when we return from called method
                    pFrame->ip = ip;

                    InterpByteCodeStart* targetIp;
                    if (UNLIKELY(!targetMethod->IsInterpreterCodeInitialized(targetIp)))
                    {
                        targetIp = PrepareInterpreterCode(targetMethod, pFrame, pInterpreterFrame, ip);
                    }
                    if (UNLIKELY(targetIp == NULL))
                    {
                        // If we didn't get the interpreter code pointer setup, then this is a method we need to invoke as a compiled method.
                        // Interpreter-FIXME: Implement tailcall via helpers, see https://github.com/dotnet/runtime/blob/main/docs/design/features/tailcalls-with-helpers.md
                        frameNeedsTailcallUpdate = false;
                        InvokeManagedMethod(targetMethod, callArgsAddress, returnValueAddress, (PCODE)NULL, pInterpreterFrame->GetContinuationPtr());
                        INTOP_NEXT;
                    }

                    if (UNLIKELY(frameNeedsTailcallUpdate))
                    {
#if defined(TARGET_BROWSER) && defined(PERFTRACING_DISABLE_THREADS)
                        BrowserProfiler_OnMethodLeave(pMethod->methodHnd);
#endif
                        InterpMethod* pTargetMethod = targetIp->Method;
                        UpdateFrameForTailCall(pFrame, targetIp, callArgsAddress);
                        frameNeedsTailcallUpdate = false;
                    }
                    else
                    {
                        // Allocate child frame.
                        {
                            InterpMethodContextFrame *pChildFrame = pFrame->pNext;
                            if (UNLIKELY(!pChildFrame))
                            {
                                pChildFrame = (InterpMethodContextFrame*)alloca(sizeof(InterpMethodContextFrame));
                                // We make sure that a new frame can't be seen with invalid ip/next when a stack
                                // overflow is triggered at a location outside of our control.
                                pChildFrame->ip = NULL;
                                pChildFrame->pNext = NULL;
                                CompilerBarrier();
                                pFrame->pNext = pChildFrame;
                            }
                            pChildFrame->ReInit(pFrame, targetIp, returnValueAddress, callArgsAddress);
                            pFrame = pChildFrame;
                        }
                        assert (((size_t)pFrame->pStack % INTERP_STACK_ALIGNMENT) == 0);
                    }

                    // Set execution state for the new frame
                    pMethod = pFrame->startIp->Method;
                    _ASSERTE(pMethod->CheckIntegrity());
                    stack = pFrame->pStack;
                    ip = pFrame->startIp->GetByteCodes();

                    if (UNLIKELY(stack + pMethod->allocaSize > pThreadContext->pStackEnd))
                    {
                        pFrame->ip = ip;
                        HandleInterpreterStackOverflow(pInterpreterFrame);
                        UNREACHABLE();
                    }
                    pThreadContext->pStackPointer = stack + pMethod->allocaSize;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_NEWOBJ_GENERIC)
                {
                    pFrame->ip = ip;
                    returnOffset = ip[1];
                    callArgsOffset = ip[2];
                    methodSlot = ip[4];
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[5]];
                    MethodTable *pMTNewObj = (MethodTable*)DoGenericLookup(LOCAL_VAR(ip[3], void*), pLookup);

                    OBJECTREF objRef = AllocateObject(pMTNewObj);

                    // This is return value
                    SET_LOCAL_VAR_OBJREF(returnOffset, objRef);
                    // Set `this` arg for ctor call
                    SET_LOCAL_VAR_OBJREF(callArgsOffset, objRef);
                    ip += 6;

                    goto CALL_INTERP_SLOT;
                }
                INTOP_CASE(INTOP_NEWOBJ)
                {
                    pFrame->ip = ip;
                    returnOffset = ip[1];
                    callArgsOffset = ip[2];
                    methodSlot = ip[3];

                    OBJECTREF objRef = AllocateObject((MethodTable*)pMethod->pDataItems[ip[4]]);

                    // This is return value
                    SET_LOCAL_VAR_OBJREF(returnOffset, objRef);
                    // Set `this` arg for ctor call
                    SET_LOCAL_VAR_OBJREF(callArgsOffset, objRef);
                    ip += 5;

                    goto CALL_INTERP_SLOT;
                }
                INTOP_CASE(INTOP_NEWMDARR)
                {
                    pFrame->ip = ip;
                    SET_LOCAL_VAR_OBJREF(ip[1], CreateMultiDimArray((MethodTable*)pMethod->pDataItems[ip[3]], stack, ip[2], ip[4]));
                    ip += 5;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_NEWMDARR_GENERIC)
                {
                    pFrame->ip = ip;
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[4]];
                    MethodTable *pMTArray = (MethodTable*)DoGenericLookup(LOCAL_VAR(ip[3], void*), pLookup);

                    SET_LOCAL_VAR_OBJREF(ip[1], CreateMultiDimArray(pMTArray, stack, ip[2], ip[5]));
                    ip += 6;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_NEWOBJ_VT)
                {
                    returnOffset = ip[1];
                    callArgsOffset = ip[2];
                    methodSlot = ip[3];

                    int32_t vtSize = ip[4];
                    void *vtThis = LOCAL_VAR_ADDR(returnOffset, void);

                    memset(vtThis, 0, vtSize);

                    // pass the address of the valuetype
                    LOCAL_VAR(callArgsOffset, void*) = vtThis;

                    ip += 5;
                    goto CALL_INTERP_SLOT;
                }
                INTOP_CASE(INTOP_ZEROBLK_IMM)
                {
                    void* dst = LOCAL_VAR(ip[1], void*);
                    NULL_CHECK(dst);
                    memset(dst, 0, ip[2]);
                    ip += 3;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_CPBLK)
                {
                    void* dst = LOCAL_VAR(ip[1], void*);
                    void* src = LOCAL_VAR(ip[2], void*);
                    uint32_t size = LOCAL_VAR(ip[3], uint32_t);
                    if (size && (!dst || !src))
                        INTERP_THROW(kNullReferenceException);
                    else
                        memcpyNoGCRefs(dst, src, size);
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_INITBLK)
                {
                    void* dst = LOCAL_VAR(ip[1], void*);
                    uint8_t value = LOCAL_VAR(ip[2], uint8_t);
                    uint32_t size = LOCAL_VAR(ip[3], uint32_t);
                    if (size && !dst)
                        INTERP_THROW(kNullReferenceException);
                    else
                        memset(dst, value, size);
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LOCALLOC)
                {
                    size_t len = LOCAL_VAR(ip[2], size_t);
                    void* pMemory = NULL;

                    if (len > 0)
                    {
                        pMemory = pThreadContext->frameDataAllocator.Alloc(pFrame, len);
                        if (pMemory == NULL)
                        {
                            INTERP_THROW(kOutOfMemoryException);
                        }
                        if (pMethod->initLocals)
                        {
                            memset(pMemory, 0, len);
                        }
                    }

                    LOCAL_VAR(ip[1], void*) = pMemory;
                    ip += 3;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_THROW)
                {
                    pFrame->ip = ip;
                    OBJECTREF throwable = LOCAL_VAR_OBJREF(ip[1]);
                    if (!throwable)
                    {
                        EEException ex(kNullReferenceException);
                        throwable = ex.CreateThrowable();
                    }
                    else
                    {
                        NormalizeThrownObject(&throwable);
                    }

                    pInterpreterFrame->SetIsFaulting(true);
                    DispatchManagedException(throwable);
                    UNREACHABLE();
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_RETHROW)
                {
                    pFrame->ip = ip;
                    pInterpreterFrame->SetIsFaulting(true);
                    DispatchRethrownManagedException();
                    UNREACHABLE();
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LOAD_EXCEPTION)
                    // This opcode loads the exception object coming from a catch / filter funclet caller to a variable.
                    _ASSERTE(pExceptionClauseArgs != NULL);
                    SET_LOCAL_VAR_OBJREF(ip[1], pExceptionClauseArgs->throwable);
                    ip += 2;
                    INTOP_NEXT;
                INTOP_CASE(INTOP_UNBOX_ANY)
                {
                    int dreg = ip[1];
                    int sreg = ip[2];
                    MethodTable *pMT = (MethodTable*)pMethod->pDataItems[ip[4]];
                    Object *src = LOCAL_VAR(sreg, Object*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_BOX_UNBOX helper = GetPossiblyIndirectHelper<HELPER_FTN_BOX_UNBOX>(pMethod, ip[3], &pILTargetMethod);
                    if (pILTargetMethod != NULL)
                    {
                        callArgsOffset = pMethod->allocaSize;
                        returnOffset = dreg;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = pMT;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = src;

                        targetMethod = pILTargetMethod;
                        ip += 5;

                        goto CALL_INTERP_METHOD;
                    }

                    // private static ref byte Unbox(MethodTable* toTypeHnd, object obj)
                    ip += 5;
                    pFrame->ip = ip;
                    LOCAL_VAR(dreg, void*) = Call_HELPER_FTN_BOX_UNBOX(helper, pMT, src);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_UNBOX_END)
                {
                    MethodTable *pMT = (MethodTable*)pMethod->pDataItems[ip[3]];
                    void *dest = LOCAL_VAR_ADDR(ip[1], void);
                    void *src = LOCAL_VAR(ip[2], void*);
                    NULL_CHECK(dest);
                    CopyValueClassUnchecked(dest, src, pMT);

                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_UNBOX_ANY_GENERIC)
                {
                    pFrame->ip = ip;
                    int dreg = ip[1];
                    int sreg = ip[3];
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[5]];
                    MethodTable *pMTBoxedObj = (MethodTable*)DoGenericLookup(LOCAL_VAR(ip[2], void*), pLookup);
                    Object *src = LOCAL_VAR(sreg, Object*);

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_BOX_UNBOX helper = GetPossiblyIndirectHelper<HELPER_FTN_BOX_UNBOX>(pMethod, ip[4], &pILTargetMethod);

                    if (pILTargetMethod != NULL)
                    {
                        callArgsOffset = pMethod->allocaSize;
                        returnOffset = dreg;

                        // Pass arguments to the target method
                        LOCAL_VAR(callArgsOffset, void*) = pMTBoxedObj;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, void*) = src;

                        targetMethod = pILTargetMethod;
                        ip += 6;

                        goto CALL_INTERP_METHOD;
                    }

                    // private static ref byte Unbox(MethodTable* toTypeHnd, object obj)
                    ip += 6;
                    pFrame->ip = ip;
                    LOCAL_VAR(dreg, void*) = Call_HELPER_FTN_BOX_UNBOX(helper, pMTBoxedObj, src);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_UNBOX_END_GENERIC)
                {
                    pFrame->ip = ip;
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[4]];
                    MethodTable *pMT = (MethodTable*)DoGenericLookup(LOCAL_VAR(ip[2], void*), pLookup);
                    void *dest = LOCAL_VAR_ADDR(ip[1], void);
                    void *src = LOCAL_VAR(ip[3], void*);
                    NULL_CHECK(dest);
                    CopyValueClassUnchecked(dest, src, pMT->IsNullable() ? pMT->GetInstantiation()[0].AsMethodTable() : pMT);

                    ip += 5;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_NEWARR)
                {
                    int32_t length = LOCAL_VAR(ip[2], int32_t);

                    MethodTable* arrayClsHnd = (MethodTable*)pMethod->pDataItems[ip[3]];
                    HELPER_FTN_NEWARR helper = GetPossiblyIndirectHelper<HELPER_FTN_NEWARR>(pMethod, ip[4]);

                    int32_t resultVar = ip[1];
                    // Same as INTOP_CALL_HELPER_P_P: the stack walk treats the ip as a return address and moves it back by
                    // STACKWALK_CONTROLPC_ADJUST_OFFSET, so record the ip of the next instruction.
                    ip += 5;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, Object*) = Call_HELPER_FTN_NEWARR(helper, arrayClsHnd, (intptr_t)length);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_NEWARR_GENERIC)
                {
                    // DoGenericLookup can throw and trigger a GC. Its exceptions mark this frame faulting, so for them
                    // the ip is not adjusted and has to point inside this instruction.
                    pFrame->ip = ip;
                    int32_t length = LOCAL_VAR(ip[3], int32_t);

                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[5]];
                    MethodTable *arrayClsHnd = (MethodTable*)DoGenericLookup(LOCAL_VAR(ip[2], void*), pLookup);

                    HELPER_FTN_NEWARR helper = GetPossiblyIndirectHelper<HELPER_FTN_NEWARR>(pMethod, ip[4]);

                    int32_t resultVar = ip[1];
                    ip += 6;
                    pFrame->ip = ip;
                    LOCAL_VAR(resultVar, Object*) = Call_HELPER_FTN_NEWARR(helper, arrayClsHnd, (intptr_t)length);
                    INTOP_NEXT;
                }
#define LDELEM(dtype,etype)                                                    \
do {                                                                           \
    ArrayBase* arr = LOCAL_VAR(ip[2], ArrayBase*);                             \
    if (arr == NULL)                                                           \
        INTERP_THROW(kNullReferenceException);                                 \
                                                                               \
    VALIDATEOBJECT(arr);                                                       \
    uint32_t len = arr->GetNumComponents();                                    \
    uint32_t idx = (uint32_t)LOCAL_VAR(ip[3], int32_t);                        \
    if (idx >= len)                                                            \
        INTERP_THROW(kIndexOutOfRangeException);                               \
                                                                               \
    uint8_t* pData = arr->GetDataPtr();                                        \
    etype* pElem = reinterpret_cast<etype*>(pData + idx * sizeof(etype));      \
                                                                               \
    LOCAL_VAR(ip[1], dtype) = *pElem;                                          \
    ip += 4;                                                                   \
} while (0)
                INTOP_CASE(INTOP_LDELEM_I1)
                {
                    LDELEM(int32_t, int8_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEM_U1)
                {
                    LDELEM(int32_t, uint8_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEM_I2)
                {
                    LDELEM(int32_t, int16_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEM_U2)
                {
                    LDELEM(int32_t, uint16_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEM_I4)
                {
                    LDELEM(int32_t, int32_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEM_I8)
                {
                    LDELEM(int64_t, int64_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEM_R4)
                {
                    LDELEM(float, float);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEM_R8)
                {
                    LDELEM(double, double);
                    INTOP_NEXT;
                }
#undef LDELEM
                INTOP_CASE(INTOP_LDELEM_REF)
                {
                    ArrayBase* arr = LOCAL_VAR(ip[2], ArrayBase*);
                    if (arr == NULL)
                        INTERP_THROW(kNullReferenceException);

                    VALIDATEOBJECT(arr);
                    uint32_t len = arr->GetNumComponents();
                    uint32_t idx = (uint32_t)LOCAL_VAR(ip[3], int32_t);
                    if (idx >= len)
                        INTERP_THROW(kIndexOutOfRangeException);

                    uint8_t* pData = arr->GetDataPtr();
                    Object* elem = *(Object**)(pData + idx * sizeof(OBJECTREF));
                    VALIDATEOBJECT(elem);
                    LOCAL_VAR(ip[1], Object*) = elem;
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEM_VT)
                {
                    ArrayBase* arr = LOCAL_VAR(ip[2], ArrayBase*);
                    if (arr == NULL)
                        INTERP_THROW(kNullReferenceException);

                    VALIDATEOBJECT(arr);
                    uint32_t len = arr->GetNumComponents();
                    uint32_t idx = (uint32_t)LOCAL_VAR(ip[3], int32_t);
                    if (idx >= len)
                        INTERP_THROW(kIndexOutOfRangeException);

                    uint8_t* pData = arr->GetDataPtr();
                    size_t componentSize = arr->GetMethodTable()->GetComponentSize();
                    void* elemAddr = pData + idx * componentSize;
                    MethodTable* pElemMT = arr->GetArrayElementTypeHandle().AsMethodTable();
                    CopyValueClassUnchecked(LOCAL_VAR_ADDR(ip[1], void), elemAddr, pElemMT);
                    ip += 5;
                    INTOP_NEXT;
                }
#define STELEM(dtype,etype)                                                    \
do {                                                                           \
    ArrayBase* arr = LOCAL_VAR(ip[1], ArrayBase*);                             \
    if (arr == NULL)                                                           \
        INTERP_THROW(kNullReferenceException);                                 \
                                                                               \
    VALIDATEOBJECT(arr);                                                       \
    uint32_t len = arr->GetNumComponents();                                    \
    uint32_t idx = (uint32_t)LOCAL_VAR(ip[2], int32_t);                        \
    if (idx >= len)                                                            \
        INTERP_THROW(kIndexOutOfRangeException);                               \
                                                                               \
    uint8_t* pData = arr->GetDataPtr();                                        \
    etype* pElem = reinterpret_cast<etype*>(pData + idx * sizeof(etype));      \
                                                                               \
    *pElem = (etype)LOCAL_VAR(ip[3], dtype);                                   \
    ip += 4;                                                                   \
} while (0)
                INTOP_CASE(INTOP_STELEM_I1)
                {
                    STELEM(int32_t, int8_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STELEM_I2)
                {
                    STELEM(int32_t, int16_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STELEM_I4)
                {
                    STELEM(int32_t, int32_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STELEM_I8)
                {
                    STELEM(int64_t, int64_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STELEM_U1)
                {
                    STELEM(int32_t, uint8_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STELEM_U2)
                {
                    STELEM(int32_t, uint16_t);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STELEM_R4)
                {
                    STELEM(float, float);
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STELEM_R8)
                {
                    STELEM(double, double);
                    INTOP_NEXT;
                }
#undef STELEM
                INTOP_CASE(INTOP_STELEM_REF)
                {
                    pFrame->ip = ip;
                    ArrayBase* arr = LOCAL_VAR(ip[1], ArrayBase*);
                    if (arr == NULL)
                        INTERP_THROW(kNullReferenceException);

                    VALIDATEOBJECT(arr);
                    uint32_t len = arr->GetNumComponents();
                    uint32_t idx = (uint32_t)LOCAL_VAR(ip[2], int32_t);
                    if (idx >= len)
                        INTERP_THROW(kIndexOutOfRangeException);

                    OBJECTREF elemRef = LOCAL_VAR_OBJREF(ip[3]);

                    if (elemRef != NULL)
                    {
                        TypeHandle arrayElemType = arr->GetArrayElementTypeHandle();
                        if (!ObjIsInstanceOf(OBJECTREFToObject(elemRef), arrayElemType.AsMethodTable()))
                            INTERP_THROW(kArrayTypeMismatchException);

                        // ObjIsInstanceOf can trigger GC, so the object references have to be re-fetched
                        arr = LOCAL_VAR(ip[1], ArrayBase*);
                        VALIDATEOBJECT(arr);
                        elemRef = LOCAL_VAR_OBJREF(ip[3]);
                    }

                    uint8_t* pData = arr->GetDataPtr();
                    SetObjectReferenceUnchecked((OBJECTREF*)(pData + idx * sizeof(OBJECTREF)), elemRef);
                    ip += 4;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STELEM_VT)
                {
                    ArrayBase* arr = LOCAL_VAR(ip[1], ArrayBase*);
                    if (arr == NULL)
                        INTERP_THROW(kNullReferenceException);

                    VALIDATEOBJECT(arr);
                    uint32_t len = arr->GetNumComponents();
                    uint32_t idx = (uint32_t)LOCAL_VAR(ip[2], int32_t);
                    if (idx >= len)
                        INTERP_THROW(kIndexOutOfRangeException);

                    uint8_t* pData = arr->GetDataPtr();
                    size_t elemSize = ip[4];
                    void* elemAddr = pData + idx * elemSize;
                    MethodTable* pMT = (MethodTable*)pMethod->pDataItems[ip[5]];

                    CopyValueClassUnchecked(elemAddr, LOCAL_VAR_ADDR(ip[3], void), pMT);
                    ip += 6;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_STELEM_VT_NOREF)
                {
                    ArrayBase* arr = LOCAL_VAR(ip[1], ArrayBase*);
                    if (arr == NULL)
                        INTERP_THROW(kNullReferenceException);

                    VALIDATEOBJECT(arr);
                    uint32_t len = arr->GetNumComponents();
                    uint32_t idx = (uint32_t)LOCAL_VAR(ip[2], int32_t);
                    if (idx >= len)
                        INTERP_THROW(kIndexOutOfRangeException);

                    uint8_t* pData = arr->GetDataPtr();
                    size_t elemSize = ip[4];
                    void* elemAddr = pData + idx * elemSize;

                    memcpyNoGCRefs(elemAddr, LOCAL_VAR_ADDR(ip[3], void), elemSize);
                    ip += 5;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEMA)
                {
                    ArrayBase* arr = LOCAL_VAR(ip[2], ArrayBase*);
                    if (arr == NULL)
                        INTERP_THROW(kNullReferenceException);

                    VALIDATEOBJECT(arr);
                    uint32_t len = arr->GetNumComponents();
                    uint32_t idx = (uint32_t)LOCAL_VAR(ip[3], int32_t);
                    if (idx >= len)
                        INTERP_THROW(kIndexOutOfRangeException);

                    uint8_t* pData = arr->GetDataPtr();
                    size_t elemSize = ip[4];
                    void* elemAddr = pData + idx * elemSize;
                    LOCAL_VAR(ip[1], void*) = elemAddr;
                    ip += 5;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LDELEMA_REF)
                {
                    ArrayBase* arr = LOCAL_VAR(ip[2], ArrayBase*);
                    if (arr == NULL)
                        INTERP_THROW(kNullReferenceException);

                    uint32_t len = arr->GetNumComponents();
                    uint32_t idx = (uint32_t)LOCAL_VAR(ip[3], int32_t);
                    if (idx >= len)
                        INTERP_THROW(kIndexOutOfRangeException);

                    uint8_t* pData = arr->GetDataPtr();
                    void* elemAddr = pData + idx * sizeof(void*);

                    MethodTable* arrayElemMT = arr->GetArrayElementTypeHandle().AsMethodTable();
                    MethodTable* expectedMT = (MethodTable*)pMethod->pDataItems[ip[4]];
                    if (arrayElemMT != expectedMT)
                    {
                        INTERP_THROW(kArrayTypeMismatchException);
                    }

                    LOCAL_VAR(ip[1], void*) = elemAddr;
                    ip += 5;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_LDELEMA_REF_GENERIC)
                {
                    pFrame->ip = ip;
                    ArrayBase* arr = LOCAL_VAR(ip[2], ArrayBase*);
                    if (arr == NULL)
                        INTERP_THROW(kNullReferenceException);

                    uint32_t len = arr->GetNumComponents();
                    uint32_t idx = (uint32_t)LOCAL_VAR(ip[3], int32_t);
                    if (idx >= len)
                        INTERP_THROW(kIndexOutOfRangeException);

                    uint8_t* pData = arr->GetDataPtr();
                    void* elemAddr = pData + idx * sizeof(void*);

                    MethodTable* arrayElemMT = arr->GetArrayElementTypeHandle().AsMethodTable();
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[5]];
                    MethodTable* expectedMT = (MethodTable*)DoGenericLookup(LOCAL_VAR(ip[4], void*), pLookup);
                    if (arrayElemMT != expectedMT)
                    {
                        INTERP_THROW(kArrayTypeMismatchException);
                    }

                    LOCAL_VAR(ip[1], void*) = elemAddr;
                    ip += 6;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CONV_NI)
                {
                    NULL_CHECK(LOCAL_VAR(ip[2], void*));
                    int64_t index = LOCAL_VAR(ip[3], int64_t);
                    if ((index < 0) || (index > UINT_MAX))
                    {
                        INTERP_THROW(kIndexOutOfRangeException);
                    }
                    LOCAL_VAR(ip[1], int64_t) = index;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_GENERICLOOKUP)
                {
                    pFrame->ip = ip;
                    int dreg = ip[1];
                    InterpGenericLookup *pLookup = (InterpGenericLookup*)&pMethod->pDataItems[ip[3]];
                    void* result = DoGenericLookup(LOCAL_VAR(ip[2], void*), pLookup);
                    LOCAL_VAR(dreg, void*) = result;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_COMPARE_EXCHANGE_U1)
                {
                    uint8_t* dst = LOCAL_VAR(ip[2], uint8_t*);
                    NULL_CHECK(dst);
                    uint8_t newValue = LOCAL_VAR(ip[3], uint8_t);
                    uint8_t comparand = LOCAL_VAR(ip[4], uint8_t);
                    // Since our Interlocked API doesn't support 8-bit exchange, we implement this via a loop and CompareExchange
                    // This is not optimal, but 8-bit exchange is not a common operation.
                    ULONG* dstUINT32Aligned = (ULONG*)(uint8_t*)((size_t)dst & ~3);
                    int32_t shift = ((size_t)dst & 3) * 8;
                    ULONG mask = ~(((ULONG)0xFF) << shift);
                    do
                    {
                        ULONG oldULONG = *dstUINT32Aligned;
                        ULONG newValueUINT32 = ((uint32_t)newValue << shift) | (oldULONG & mask);
                        ULONG comparandUINT32 = ((uint32_t)comparand << shift) | (oldULONG & mask);
                        ULONG compareExchangeResult = InterlockedCompareExchangeT(dstUINT32Aligned, newValueUINT32, comparandUINT32);
                        if (((compareExchangeResult & ~mask) == (comparandUINT32 & ~mask)) && (compareExchangeResult != comparandUINT32))
                        {
                            // Compare exchange failed, but doesn't look like it, since some other bytes changed
                            // rerun the CompareExchange
                            continue;
                        }
                        // CompareExchange succeeded
                        LOCAL_VAR(ip[1], uint32_t) = (uint32_t)(uint8_t)(compareExchangeResult >> shift);
                        break;
                    } while (true);
                    ip += 5;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_COMPARE_EXCHANGE_U2)
                {
                    uint16_t* dst = LOCAL_VAR(ip[2], uint16_t*);
                    NULL_CHECK(dst);
                    uint16_t newValue = LOCAL_VAR(ip[3], uint16_t);
                    uint16_t comparand = LOCAL_VAR(ip[4], uint16_t);
                    // Since our Interlocked API doesn't support 16-bit exchange, we implement this via a loop and CompareExchange
                    // This is not optimal, but 16-bit exchange is not a common operation.
                    ULONG* dstUINT32Aligned = (ULONG*)(uint16_t*)((size_t)dst & ~3);
                    int32_t shift = ((size_t)dst & 3) * 8;
                    if (shift & 8)
                    {
                        // Attempt to do 16-bit exchange on 2-byte unaligned address
                        INTERP_THROW(kAccessViolationException);
                    }
                    ULONG mask = ~(((ULONG)0xFFFF) << shift);
                    do
                    {
                        ULONG oldULONG = *dstUINT32Aligned;
                        ULONG newValueUINT32 = ((uint32_t)newValue << shift) | (oldULONG & mask);
                        ULONG comparandUINT32 = ((uint32_t)comparand << shift) | (oldULONG & mask);
                        ULONG compareExchangeResult = InterlockedCompareExchangeT(dstUINT32Aligned, newValueUINT32, comparandUINT32);
                        if (((compareExchangeResult & ~mask) == (comparandUINT32 & ~mask)) && (compareExchangeResult != comparandUINT32))
                        {
                            // Compare exchange failed, but doesn't look like it, since some other bytes changed
                            // rerun the CompareExchange
                            continue;
                        }
                        // CompareExchange succeeded
                        LOCAL_VAR(ip[1], uint32_t) = (uint32_t)(uint16_t)(compareExchangeResult >> shift);
                        break;
                    } while (true);
                    ip += 5;
                    INTOP_NEXT;
                }


#define COMPARE_EXCHANGE(type)                                          \
do                                                                      \
{                                                                       \
    type* dst = (type*)LOCAL_VAR(ip[2], void*);                         \
    NULL_CHECK(dst);                                                    \
    type newValue = LOCAL_VAR(ip[3], type);                             \
    type comparand = LOCAL_VAR(ip[4], type);                            \
    type old = InterlockedCompareExchangeT(dst, newValue, comparand);   \
    LOCAL_VAR(ip[1], type) = old;                                       \
    ip += 5;                                                            \
} while (0)
                INTOP_CASE(INTOP_COMPARE_EXCHANGE_I4)
                {
                    COMPARE_EXCHANGE(int32_t);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_COMPARE_EXCHANGE_I8)
                {
                    COMPARE_EXCHANGE(int64_t);
                    INTOP_NEXT;
                }
#undef COMPARE_EXCHANGE

#define EXCHANGE(type)                                                  \
do                                                                      \
{                                                                       \
    type* dst = LOCAL_VAR(ip[2], type*);                                \
    NULL_CHECK(dst);                                                    \
    type newValue = LOCAL_VAR(ip[3], type);                             \
    type old = InterlockedExchangeT(dst, newValue);                     \
    LOCAL_VAR(ip[1], type) = old;                                       \
    ip += 4;                                                            \
} while (0)

                INTOP_CASE(INTOP_EXCHANGE_U1)
                {
                    uint8_t* dst = LOCAL_VAR(ip[2], uint8_t*);
                    NULL_CHECK(dst);
                    uint8_t newValue = LOCAL_VAR(ip[3], uint8_t);
                    // Since our Interlocked API doesn't support 8-bit exchange, we implement this via a loop and CompareExchange
                    // This is not optimal, but 8-bit exchange is not a common operation.
                    ULONG* dstUINT32Aligned = (ULONG*)(uint8_t*)((size_t)dst & ~3);
                    int32_t shift = ((size_t)dst & 3) * 8;
                    ULONG mask = ~(((ULONG)0xFF) << shift);
                    do
                    {
                        ULONG oldULONG = *dstUINT32Aligned;
                        ULONG newValueUINT32 = ((uint32_t)newValue << shift) | (oldULONG & mask);
                        if (InterlockedCompareExchangeT(dstUINT32Aligned, newValueUINT32, oldULONG) == oldULONG)
                        {
                            LOCAL_VAR(ip[1], uint32_t) = (uint32_t)(uint8_t)(oldULONG >> shift);
                            break;
                        }
                    } while (true);
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_EXCHANGE_U2)
                {
                    uint16_t* dst = LOCAL_VAR(ip[2], uint16_t*);
                    NULL_CHECK(dst);
                    uint16_t newValue = LOCAL_VAR(ip[3], uint16_t);
                    // Since our Interlocked API doesn't support 16-bit exchange, we implement this via a loop and CompareExchange
                    // This is not optimal, but 16-bit exchange is not a common operation.
                    ULONG* dstUINT32Aligned = (ULONG*)(uint16_t*)((size_t)dst & ~3);
                    int32_t shift = ((size_t)dst & 3) * 8;
                    if (shift & 1)
                    {
                        // Attempt to do 16-bit exchange on 2-byte unaligned address
                        INTERP_THROW(kAccessViolationException);
                    }
                    ULONG mask = ~(((ULONG)0xFFFF) << shift);
                    do
                    {
                        ULONG oldULONG = *dstUINT32Aligned;
                        ULONG newValueUINT32 = ((uint32_t)newValue << shift) | (oldULONG & mask);
                        if (InterlockedCompareExchangeT(dstUINT32Aligned, newValueUINT32, oldULONG) == oldULONG)
                        {
                            LOCAL_VAR(ip[1], uint32_t) = (uint32_t)(uint16_t)(oldULONG >> shift);
                            break;
                        }
                    } while (true);
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_EXCHANGE_I4)
                {
                    EXCHANGE(int32_t);
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_EXCHANGE_I8)
                {
                    EXCHANGE(int64_t);
                    INTOP_NEXT;
                }
#undef EXCHANGE

                INTOP_CASE(INTOP_EXCHANGEADD_I4)
                {
                    LONG* dst = LOCAL_VAR(ip[2], LONG*);
                    NULL_CHECK(dst);
                    LONG newValue = LOCAL_VAR(ip[3], LONG);
                    LONG old = InterlockedExchangeAdd(dst, newValue);
                    LOCAL_VAR(ip[1], LONG) = old;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_EXCHANGEADD_I8)
                {
                    LONG64* dst = LOCAL_VAR(ip[2], LONG64*);
                    NULL_CHECK(dst);
                    LONG64 newValue = LOCAL_VAR(ip[3], LONG64);
                    LONG64 old = InterlockedExchangeAdd64(dst, newValue);
                    LOCAL_VAR(ip[1], LONG64) = old;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_SQRT_R4)
                {
                    float value = LOCAL_VAR(ip[2], float);
                    LOCAL_VAR(ip[1], float) = sqrtf(value);
                    ip += 3;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_SQRT_R8)
                {
                    double value = LOCAL_VAR(ip[2], double);
                    LOCAL_VAR(ip[1], double) = sqrt(value);
                    ip += 3;
                    INTOP_NEXT;
                }

                // Native min/max permits hardware-dependent NaN and signed-zero results, so these
                // operations make no effort to match the JIT's target-specific result.
                INTOP_CASE(INTOP_MAX_NATIVE_R4)
                {
                    float left = LOCAL_VAR(ip[2], float);
                    float right = LOCAL_VAR(ip[3], float);
                    LOCAL_VAR(ip[1], float) = left > right ? left : right;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_MAX_NATIVE_R8)
                {
                    double left = LOCAL_VAR(ip[2], double);
                    double right = LOCAL_VAR(ip[3], double);
                    LOCAL_VAR(ip[1], double) = left > right ? left : right;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_MIN_NATIVE_R4)
                {
                    float left = LOCAL_VAR(ip[2], float);
                    float right = LOCAL_VAR(ip[3], float);
                    LOCAL_VAR(ip[1], float) = left < right ? left : right;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_MIN_NATIVE_R8)
                {
                    double left = LOCAL_VAR(ip[2], double);
                    double right = LOCAL_VAR(ip[3], double);
                    LOCAL_VAR(ip[1], double) = left < right ? left : right;
                    ip += 4;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CALL_FINALLY)
                {
                    const int32_t* targetIp = ip + ip[1];
                    // Save current execution state for when we return from called method
                    pFrame->ip = ip + 2;

                    // Allocate child frame.
                    {
                        InterpMethodContextFrame *pChildFrame = pFrame->pNext;
                        if (!pChildFrame)
                        {
                            pChildFrame = (InterpMethodContextFrame*)alloca(sizeof(InterpMethodContextFrame));
                            // We make sure that a new frame can't be seen with invalid ip/next when a stack
                            // overflow is triggered at a location outside of our control.
                            pChildFrame->ip = NULL;
                            pChildFrame->pNext = NULL;
                            CompilerBarrier();
                            pFrame->pNext = pChildFrame;
                        }
                        // Set the frame to the same values as the caller frame.
                        pChildFrame->ReInit(pFrame, pFrame->startIp, pFrame->pRetVal, pFrame->pStack);
                        pFrame = pChildFrame;
                    }
                    assert (((size_t)pFrame->pStack % INTERP_STACK_ALIGNMENT) == 0);

                    // Set execution state for the new frame
                    ip = targetIp;
                    INTOP_NEXT;
                }
                INTOP_CASE(INTOP_LEAVE_FILTER)
                    *(int64_t*)pFrame->pRetVal = LOCAL_VAR(ip[1], int32_t);
                    INTOP_EXIT_FRAME_NO_LOCALLOC;
                INTOP_CASE(INTOP_LEAVE_CATCH)
                    *(const int32_t**)pFrame->pRetVal = ip + ip[1];
                    INTOP_EXIT_FRAME_NO_LOCALLOC;
                INTOP_CASE(INTOP_THROW_PNSE)
                    INTERP_THROW(kPlatformNotSupportedException);
                    INTOP_NEXT;

                INTOP_CASE(INTOP_HANDLE_CONTINUATION_GENERIC)
                INTOP_CASE(INTOP_HANDLE_CONTINUATION)
                {
                    pFrame->ip = ip;
                    int32_t helperOffset = opcode == INTOP_HANDLE_CONTINUATION_GENERIC ? 4 : 3;
                    int32_t ipAdjust = opcode == INTOP_HANDLE_CONTINUATION_GENERIC ? 5 : 4;
                    int32_t suspendDataOffset = opcode == INTOP_HANDLE_CONTINUATION_GENERIC ? 3 : 2;
                    InterpAsyncSuspendData *pAsyncSuspendData = (InterpAsyncSuspendData*)pMethod->pDataItems[ip[suspendDataOffset]];

                    // Zero out locals that need zeroing
                    InterpIntervalMapEntry *pZeroLocalsEntry = pAsyncSuspendData->zeroedLocalsIntervals;
                    while (pZeroLocalsEntry->countBytes != 0)
                    {
                        memset(LOCAL_VAR_ADDR(pZeroLocalsEntry->startOffset, uint8_t), 0, pZeroLocalsEntry->countBytes);
                        pZeroLocalsEntry++;
                    }

                    if (pInterpreterFrame->GetContinuation() == NULL)
                    {
                        // No continuation to handle.
                        LOCAL_VAR(ip[1], void*) = NULL; // We don't allocate a continuation here
                        ip += ipAdjust; // (4 or 5 for this opcode)
                        INTOP_NEXT;
                    }
                    MethodTable *pContinuationType = pAsyncSuspendData->continuationTypeHnd;

                    MethodDesc *pILTargetMethod = NULL;
                    HELPER_FTN_P_PP helperFtn = NULL;
                    HELPER_FTN_P_PPIP helperFtnGeneric = NULL;
                    if (opcode == INTOP_HANDLE_CONTINUATION_GENERIC)
                    {
                        helperFtnGeneric = GetPossiblyIndirectHelper<HELPER_FTN_P_PPIP>(pMethod, ip[helperOffset], &pILTargetMethod);
                    }
                    else
                    {
                        helperFtn = GetPossiblyIndirectHelper<HELPER_FTN_P_PP>(pMethod, ip[helperOffset], &pILTargetMethod);
                    }
                    if (pILTargetMethod != NULL)
                    {
                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass argument to the target method
                        SET_LOCAL_VAR_OBJREF(callArgsOffset, pInterpreterFrame->GetContinuation());
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, MethodTable*) = pContinuationType;
                        if (opcode == INTOP_HANDLE_CONTINUATION_GENERIC)
                        {
                            LOCAL_VAR(callArgsOffset + 2 * INTERP_STACK_SLOT_SIZE, int32_t) = pAsyncSuspendData->keepAliveOffset;
                            LOCAL_VAR(callArgsOffset + 3 * INTERP_STACK_SLOT_SIZE, uintptr_t) = LOCAL_VAR(ip[2], uintptr_t);
                        }

                        pInterpreterFrame->SetContinuation(NULL);
                        targetMethod = pILTargetMethod;
                        ip += ipAdjust;
                        goto CALL_INTERP_METHOD;
                    }

                    OBJECTREF chainedContinuation = pInterpreterFrame->GetContinuation();
                    pInterpreterFrame->SetContinuation(NULL);
                    Object** pDest = LOCAL_VAR_ADDR(ip[1], Object*);
                    if (opcode == INTOP_HANDLE_CONTINUATION_GENERIC)
                    {
                        uintptr_t context = LOCAL_VAR(ip[2], uintptr_t);
                        ip += ipAdjust;
                        Object* chainedContinuationObj = OBJECTREFToObject(chainedContinuation);
                        *pDest = (Object*)Call_HELPER_FTN_P_PPIP(helperFtnGeneric, chainedContinuationObj, pContinuationType, pAsyncSuspendData->keepAliveOffset, (void*)context);
                    }
                    else
                    {
                        ip += ipAdjust;
                        Object* chainedContinuationObj = OBJECTREFToObject(chainedContinuation);
                        *pDest = (Object*)Call_HELPER_FTN_P_PP(helperFtn, chainedContinuationObj, pContinuationType);
                    }
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CAPTURE_CONTEXT_ON_SUSPEND)
                {
                    pFrame->ip = ip;
                    CONTINUATIONREF continuation = (CONTINUATIONREF)LOCAL_VAR_OBJREF(ip[2]);

                    if (continuation == NULL)
                    {
                        SET_LOCAL_VAR_OBJREF(ip[1], continuation);
                        // No continuation to handle.
                        ip += 4;
                        INTOP_NEXT;
                    }

                    InterpAsyncSuspendData *pAsyncSuspendData = (InterpAsyncSuspendData*)pMethod->pDataItems[ip[3]];

                    OBJECTREF executionContext;
                    {
                        THREADBASEREF threadBase = (THREADBASEREF)GetThread()->GetExposedObject();
                        executionContext = threadBase->GetExecutionContext();
                    }

                    if (executionContext != NULL && ((EXECUTIONCONTEXTREF)executionContext)->IsFlowSuppressed())
                    {
                        executionContext = CallWithSEHWrapper(
                            [] ()
                            {
                                FieldDesc *pFd = CoreLibBinder::GetField(FIELD__EXECUTIONCONTEXT__DEFAULT_FLOW_SUPPRESSED);
                                pFd->CheckRunClassInitThrowing();
                                return pFd->GetStaticOBJECTREF();
                            }
                        );
                    }
                    continuation = (CONTINUATIONREF)LOCAL_VAR_OBJREF(ip[2]);
                    continuation->SetFlags(pAsyncSuspendData->flags);

                    PTR_OBJECTREF pExecutionContext = continuation->GetExecutionContextObjectStorageOrNull();
                    _ASSERTE(pExecutionContext != NULL);
                    SetObjectReference(pExecutionContext, executionContext);

                    PTR_OBJECTREF pContinuationContext = continuation->GetContinuationContextObjectStorageOrNull();
                    if (pContinuationContext != NULL)
                    {
                        MethodDesc *captureSyncContextMethod = pAsyncSuspendData->captureSyncContextMethod;
                        int32_t *flagsAddress = continuation->GetFlagsAddress();

                        returnOffset = ip[1];
                        callArgsOffset = pMethod->allocaSize;

                        // Pass argument to the target method
                        LOCAL_VAR(callArgsOffset, void*) = pContinuationContext;
                        LOCAL_VAR(callArgsOffset + INTERP_STACK_SLOT_SIZE, int32_t*) = flagsAddress;
                        targetMethod = captureSyncContextMethod;
                        ip += 4;
                        goto CALL_INTERP_METHOD;
                    }
                    else
                    {
                        ip += 4;
                        INTOP_NEXT;
                    }
                }

                INTOP_CASE(INTOP_RESTORE_CONTEXTS_ON_SUSPEND)
                {
                    CONTINUATIONREF newContinuation = (CONTINUATIONREF)LOCAL_VAR_OBJREF(ip[2]);
                    CONTINUATIONREF continuationArg = (CONTINUATIONREF)LOCAL_VAR_OBJREF(ip[3]);

                    int32_t resumed = continuationArg != NULL;
                    if ((newContinuation == NULL) || resumed)
                    {
                        SET_LOCAL_VAR_OBJREF(ip[1], newContinuation);
                        // No continuation to handle.
                        ip += 6;
                        INTOP_NEXT;
                    }

                    OBJECTREF executionContext = LOCAL_VAR_OBJREF(ip[4]);
                    OBJECTREF syncContext = LOCAL_VAR_OBJREF(ip[4] + INTERP_STACK_SLOT_SIZE);

                    InterpAsyncSuspendData *pAsyncSuspendData = (InterpAsyncSuspendData*)pMethod->pDataItems[ip[5]];
                    MethodDesc *restoreContextsMethod = pAsyncSuspendData->restoreContextsOnSuspensionMethod;

                    returnOffset = ip[1];
                    callArgsOffset = pMethod->allocaSize;
                    // Pass argument to the target method
                    LOCAL_VAR(callArgsOffset, int32_t) = resumed;
                    SET_LOCAL_VAR_OBJREF(callArgsOffset + INTERP_STACK_SLOT_SIZE, executionContext);
                    SET_LOCAL_VAR_OBJREF(callArgsOffset + INTERP_STACK_SLOT_SIZE * 2, syncContext);
                    targetMethod = restoreContextsMethod;
                    ip += 6;
                    goto CALL_INTERP_METHOD;
                }

                INTOP_CASE(INTOP_GET_CONTINUATION)
                {
                    SET_LOCAL_VAR_OBJREF(ip[1], pInterpreterFrame->GetContinuation());
                    pInterpreterFrame->SetContinuation(NULL);
                    ip += 2;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_SET_CONTINUATION)
                {
                    pInterpreterFrame->SetContinuation(LOCAL_VAR_OBJREF(ip[1]));
                    ip += 2;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_SET_CONTINUATION_NULL)
                {
                    pInterpreterFrame->SetContinuation(NULL);
                    ip += 1;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_HANDLE_CONTINUATION_SUSPEND)
                {
                    pFrame->ip = ip;
                    InterpAsyncSuspendData *pAsyncSuspendData = (InterpAsyncSuspendData*)pMethod->pDataItems[ip[2]];
                    CONTINUATIONREF continuation = (CONTINUATIONREF)LOCAL_VAR_OBJREF(ip[1]);

                    if (continuation == NULL)
                    {
                        // No continuation to handle.
                        ip += 3 + 2; // (3 for this opcode + 2 for the continuation resume which follows)
                        INTOP_NEXT;
                    }
                    ip += 3;

                    // Copy locals that need to move to the continuation object
                    // The copied continuation data begins immediately after the
                    // continuation's result storage.
                    size_t continuationOffset = OFFSETOF__CORINFO_Continuation__data;
                    uint8_t *pContinuationDataStart = continuation->GetResultStorage() + pAsyncSuspendData->returnValueContinuationDataSize;
                    uint8_t *pContinuationData = pContinuationDataStart;
                    size_t bytesTotal = 0;
                    InterpIntervalMapEntry *pCopyEntry = pAsyncSuspendData->liveLocalsIntervals;
                    if (pCopyEntry->countBytes > 0)
                    {
                        GCHeapMemoryBarrier();
                        while (pCopyEntry->countBytes != 0)
                        {
                            InlinedForwardGCSafeCopyHelper(pContinuationData, LOCAL_VAR_ADDR(pCopyEntry->startOffset, uint8_t), pCopyEntry->countBytes);
                            bytesTotal += pCopyEntry->countBytes;
                            pContinuationData += pCopyEntry->countBytes;
                            pCopyEntry++;
                        }
                        InlinedSetCardsAfterBulkCopyHelper((Object**)pContinuationDataStart, bytesTotal);
                    }

                    int32_t returnValueSize = pAsyncSuspendData->asyncMethodReturnTypePrimitiveSize;
                    if (pAsyncSuspendData->asyncMethodReturnType != NULL)
                    {
                        if (pAsyncSuspendData->asyncMethodReturnType->IsValueType())
                            returnValueSize = pAsyncSuspendData->asyncMethodReturnType->GetNumInstanceFieldBytes();
                        else
                            returnValueSize = sizeof(OBJECTREF);
                    }

                    if (returnValueSize > 0)
                    {
                        if (returnValueSize > (int32_t)INTERP_STACK_SLOT_SIZE)
                        {
                            memset(pFrame->pRetVal, 0, returnValueSize);
                        }
                        else
                        {
                            *(int64_t*)pFrame->pRetVal = 0;
                        }
                    }

                    continuation->SetState(pAsyncSuspendData->suspensionPointIndex);
                    _ASSERTE(pAsyncSuspendData->methodStartIP != 0);
                    continuation->SetResumeInfo(&pAsyncSuspendData->resumeInfo);
                    pInterpreterFrame->SetContinuation(continuation);
                    INTOP_EXIT_FRAME;
                }

                INTOP_CASE(INTOP_RET_EXISTING_CONTINUATION)
                {
                    if (pInterpreterFrame->GetContinuation() == NULL)
                    {
                        // No continuation returned
                        ip++;
                        INTOP_NEXT;
                    }

                    // Otherwise exit without modifying current continuation
                    INTOP_EXIT_FRAME;
                }

                INTOP_CASE(INTOP_HANDLE_CONTINUATION_RESUME)
                {
                    pFrame->ip = ip;
                    InterpAsyncSuspendData *pAsyncSuspendData = (InterpAsyncSuspendData*)pMethod->pDataItems[ip[1]];
                    CONTINUATIONREF continuation = (CONTINUATIONREF)ObjectToOBJECTREF(*(Object**)(stack + pAsyncSuspendData->continuationArgOffset));
                    _ASSERTE(pInterpreterFrame->GetContinuation() == NULL);

                    // copy locals that need to move from the continuation object
                    uint8_t *pContinuationData = continuation->GetResultStorage() + pAsyncSuspendData->returnValueContinuationDataSize;
                    InterpIntervalMapEntry *pCopyEntry = pAsyncSuspendData->liveLocalsIntervals;
                    while (pCopyEntry->countBytes != 0)
                    {
                        memcpy(LOCAL_VAR_ADDR(pCopyEntry->startOffset, uint8_t), pContinuationData, pCopyEntry->countBytes);
                        pContinuationData += pCopyEntry->countBytes;
                        pCopyEntry++;
                    }

                    // Explicitly copy the return value from the continuation's result storage
                    // to the interpreter stack.
                    if (pAsyncSuspendData->returnValueVarStackOffset != -1)
                    {
                        memcpy(LOCAL_VAR_ADDR(pAsyncSuspendData->returnValueVarStackOffset, uint8_t),
                               continuation->GetResultStorage(),
                               pAsyncSuspendData->returnValueContinuationDataSize);
                    }

                    PTR_OBJECTREF pException = continuation->GetExceptionObjectStorageOrNull();
                    if (pException != NULL)
                    {
                        // Throw exception if needed
                        OBJECTREF exception = *pException;

                        if (exception != NULL)
                        {
                            pInterpreterFrame->SetIsFaulting(true);
                            DispatchManagedException(exception, ExKind::RethrowFlag);
                            UNREACHABLE();
                        }
                    }

                    ip += 2;
                    INTOP_NEXT;
                }

                INTOP_CASE(INTOP_CHECK_FOR_CONTINUATION)
                {
                    CONTINUATIONREF continuation = (CONTINUATIONREF)LOCAL_VAR_OBJREF(ip[1]);
                    _ASSERTE(pInterpreterFrame->GetContinuation() == NULL);
                    if (continuation != NULL)
                    {
                        // State is the suspension-point index; map it to the resume IP.
                        int32_t state = continuation->GetState();
                        _ASSERTE(state >= 0 && state < pMethod->numSuspensionPoints);
                        _ASSERTE(pMethod->suspensionPointIPOffsets != NULL);
                        ip = (int32_t*)((uint8_t*)pFrame->startIp + pMethod->suspensionPointIPOffsets[state]);

                        // Now we have an IP to where we should resume execution. This should be an INTOP_HANDLE_CONTINUATION_RESUME opcode
                        // And before it should be an INTOP_HANDLE_CONTINUATION_SUSPEND opcode
                        _ASSERTE(*ip == INTOP_HANDLE_CONTINUATION_RESUME);
                        _ASSERTE(*(ip-3) == INTOP_HANDLE_CONTINUATION_SUSPEND);
                        INTOP_NEXT;
                    }
                    ip += 3;
                    INTOP_NEXT;
                }
                // Exit the current frame, MAKE CERTAIN not to trigger any GC between here and the return, since the interpreter
                // async resumption logic depends on not triggering a GC here for correctness.
                // A return to a parent interpreter frame stays in the dispatch loop, like a call does, instead of leaving
                // the try and re-installing the exception handlers via MAIN_LOOP.
EXIT_FRAME_IN_LOOP:
                if (LIKELY(pFrame->pParent && pFrame->pParent->ip))
                {
                    pFrame->ip = NULL;
                    pFrame = pFrame->pParent;
                    ip = pFrame->ip;
                    stack = pFrame->pStack;
                    pMethod = pFrame->startIp->Method;
                    _ASSERTE(pMethod->CheckIntegrity());
                    pFrame->ip = NULL;

                    pThreadContext->pStackPointer = pFrame->pStack + pMethod->allocaSize;
                    INTOP_NEXT;
                }
                goto EXIT_FRAME;
#if USE_COMPUTED_GOTO
                // Labels for IR-only opcodes that are never emitted.
                // The dispatch table needs valid labels for all enum values.
                INTOP_CASE(INTOP_INVALID)
                INTOP_CASE(INTOP_NOP)
                INTOP_CASE(INTOP_DEF)
                INTOP_CASE(INTOP_MOV_SRC_OFF)
                INTOP_CASE(INTOP_LDIND_THIS_OFFSET)
                    EEPOLICY_HANDLE_FATAL_ERROR_WITH_MESSAGE(COR_E_EXECUTIONENGINE, W("Unimplemented or invalid interpreter opcode\n"));
                    INTOP_NEXT;
#else
                default:
                    EEPOLICY_HANDLE_FATAL_ERROR_WITH_MESSAGE(COR_E_EXECUTIONENGINE, W("Unimplemented or invalid interpreter opcode\n"));
                    INTOP_NEXT;
            }
#endif // !USE_COMPUTED_GOTO
        }
        UNREACHABLE();
        UNINSTALL_UNWIND_AND_CONTINUE_HANDLER;
        UNINSTALL_MANAGED_EXCEPTION_DISPATCHER;
    }
    catch (const ResumeAfterCatchException& ex)
    {
        ex.GetResumeContext(&resumeSP, &resumeIP);
    }

RESUME_AFTER_CATCH:
    {
        GCX_COOP_NO_DTOR();
        _ASSERTE(resumeSP != 0 && resumeIP != 0);

        InterpMethodContextFrame* pResumeFrame = (InterpMethodContextFrame*)resumeSP;
        // Unwind the interpreter stack upto the resume frame
        while (pFrame != pResumeFrame)
        {
            if (pFrame == NULL)
            {
                // In scenarios when the interpreted code ends up calling other interpreted code through the precode, there are two separate
                // sequences of interpreted frames without any AOTed/JITted frames in between. In such case, the topmost native frame
                // the ResumeAfterCatchException is thrown from may not be the one that corresponds to the target interpreted frame.
                // Thus, we need to rethrow it to let it propagate further.
                // We don't rethrow the exception here to work around a Windows bug in shadow stack pointer updating,
                // tracked by (internal) OS issue: https://microsoft.visualstudio.com/OS/_workitems/edit/62622295
                goto RETHROW_RESUME_AFTER_CATCH;
            }
#if defined(TARGET_BROWSER) && defined(PERFTRACING_DISABLE_THREADS)
            BrowserProfiler_OnMethodLeave(pFrame->startIp->Method->methodHnd);
#endif
            pThreadContext->frameDataAllocator.PopInfo(pFrame);
            pFrame->ip = 0;
            pFrame = pFrame->pParent;
        }

        // Set the current interpreter context to the resume one and continue execution from there
        ip = (int32_t*)resumeIP;

        stack = pFrame->pStack;
        pMethod = pFrame->startIp->Method;
        _ASSERTE(pMethod->CheckIntegrity());

        pThreadContext->pStackPointer = pFrame->pStack + pMethod->allocaSize;

        pInterpreterFrame->SetIsFaulting(false);

        // A tail call that threw before it was dispatched (e.g. on a null 'this') leaves the flag set, and the
        // handlers that jump to the shared call path rely on it being clear.
        frameNeedsTailcallUpdate = false;

        // If the thread is being aborted, the abort has to be raised again now that the catch handler is done, like
        // EECodeManager::ResumeAfterCatch does for compiled code.

        // Record the resume IP in the pFrame so that the exception handling unwinds from there
        pFrame->ip = ip;

        // COMPlusCheckForAbort expects Thread::m_OSContext to describe the place where the execution resumes. It
        // uses that context to find out whether the thread can be aborted there.
        pInterpreterFrame->SetContextToInterpMethodContextFrame(GetThread()->m_OSContext);

        if (COMPlusCheckForAbort(resumeIP) == NULL)
        {
            goto MAIN_LOOP;
        }
    }

    // Raise the abort again at the resume IP. It has a try block of its own: when a frame of this InterpExecMethod
    // catches the abort, the ResumeAfterCatchException that resumes that frame is caught here.
    try
    {
        INSTALL_MANAGED_EXCEPTION_DISPATCHER;
        INSTALL_UNWIND_AND_CONTINUE_HANDLER;
        // Look up the handlers at the resume IP itself, as INTOP_THROW does, rather than at the instruction before
        // it, as for a return address. After a catch, the resume IP is the catch leave island, which is covered by the
        // try regions that enclose the catch's try region and not by the catch's own try region.
        pInterpreterFrame->SetIsFaulting(true);
        DispatchManagedException(kThreadAbortException);
        UNINSTALL_UNWIND_AND_CONTINUE_HANDLER;
        UNINSTALL_MANAGED_EXCEPTION_DISPATCHER;
    }
    catch (const ResumeAfterCatchException& ex)
    {
        ex.GetResumeContext(&resumeSP, &resumeIP);
        goto RESUME_AFTER_CATCH;
    }

    UNREACHABLE();

EXIT_FRAME:
    // Exit the outermost frame of this InterpExecMethod; returns to parent interpreter frames are handled
    // in the dispatch loop (EXIT_FRAME_IN_LOOP). MAKE CERTAIN not to trigger any GC between here and the return.
    pThreadContext->pStackPointer = pFrame->pStack;
    return;

RETHROW_RESUME_AFTER_CATCH:
    // Rethrow the exception to let it propagate to the correct resume frame
    ThrowResumeAfterCatchException(resumeSP, resumeIP);
}

#endif // FEATURE_INTERPRETER
