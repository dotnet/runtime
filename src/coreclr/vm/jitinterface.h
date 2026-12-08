// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#ifndef JITINTERFACE_H
#define JITINTERFACE_H

#include "corjit.h"

#if defined (TARGET_WASMARCH)
// TODO: Set this value to 0 for Wasm
#define MAX_UNCHECKED_OFFSET_FOR_NULL_OBJECT (1024 - 1)
#elif defined (TARGET_UNIX)
#define MAX_UNCHECKED_OFFSET_FOR_NULL_OBJECT ((minipal_getpagesize() / 2) - 1)
#else
#define MAX_UNCHECKED_OFFSET_FOR_NULL_OBJECT ((32*1024)-1)   // when generating JIT code
#endif

#include "pgo.h"

class ILCodeStream;

enum StompWriteBarrierCompletionAction
{
    SWB_PASS = 0x0,
    SWB_ICACHE_FLUSH = 0x1,
    SWB_EE_RESTART = 0x2
};

enum SignatureKind
{
    SK_NOT_CALLSITE,
    SK_CALLSITE,
    SK_VIRTUAL_CALLSITE,
    SK_STATIC_VIRTUAL_CODEPOINTER_CALLSITE,
};

class MethodDesc;
class NativeCodeVersion;
class FieldDesc;
enum RuntimeExceptionKind;
class PtrArray;
#if defined(FEATURE_GDBJIT)
class CalledMethod;
#endif

#include "genericdict.h"

void FlushVirtualFunctionPointerCaches();

inline FieldDesc* GetField(CORINFO_FIELD_HANDLE fieldHandle)
{
    LIMITED_METHOD_CONTRACT;
    return (FieldDesc*) fieldHandle;
}

inline
bool SigInfoFlagsAreValid (CORINFO_SIG_INFO *sig)
{
    LIMITED_METHOD_CONTRACT;
    return !(sig->flags & ~(  CORINFO_SIGFLAG_IS_LOCAL_SIG
                            | CORINFO_SIGFLAG_IL_STUB
                            ));
}


void InitJITAllocationHelpers();

void InitJITWriteBarrierHelpers();

PCODE UnsafeJitFunction(PrepareCodeConfig* config,
                        COR_ILMETHOD_DECODER* header,
                        _Out_ bool* isTier0,
                        _Out_ bool* isInterpreterCode,
                        _Out_ ULONG* pSizeOfCode);

void getMethodInfoILMethodHeaderHelper(
    COR_ILMETHOD_DECODER* header,
    CORINFO_METHOD_INFO* methInfo
    );


BOOL LoadDynamicInfoEntry(Module *currentModule,
                          RVA fixupRva,
                          SIZE_T *entry,
                          BOOL mayUsePrecompiledPInvokeMethods = TRUE);

// These must be implemented in assembly and generate a TransitionBlock then calling JIT_PatchpointWorkerWithPolicy in order to actually be used.
EXTERN_C FCDECL2(PCODE, JIT_Patchpoint, int* counter, int ilOffset);
EXTERN_C FCDECL1(PCODE, JIT_PatchpointForced, int ilOffset);

//
// JIT HELPER ALIASING FOR PORTABILITY.
//
// The portable helper is used if the platform does not provide optimized implementation.
//

EXTERN_C FCDECL0(void, RhpGcPoll);

#ifdef TARGET_WASMARCH
// WASM EventPipe CPU-sampling samplepoint helper (defined in vm/wasm/helpers.cpp).
EXTERN_C FCDECL0(void, JIT_WasmProfSamplepoint);
#endif // TARGET_WASMARCH

#ifdef FEATURE_IJW
EXTERN_C FCDECL1(void*, JIT_GetStaticFieldAddr_Tls, FieldDesc* pField);
#endif // FEATURE_IJW

#ifndef JIT_GetGCStaticBaseNoCtor
#define JIT_GetGCStaticBaseNoCtor JIT_GetGCStaticBaseNoCtor_Portable
#endif
EXTERN_C FCDECL1(void*, JIT_GetGCStaticBaseNoCtor, MethodTable *pMT);
EXTERN_C FCDECL1(void*, JIT_GetGCStaticBaseNoCtor_Portable, MethodTable *pMT);

#ifndef JIT_GetNonGCStaticBaseNoCtor
#define JIT_GetNonGCStaticBaseNoCtor JIT_GetNonGCStaticBaseNoCtor_Portable
#endif
EXTERN_C FCDECL1(void*, JIT_GetNonGCStaticBaseNoCtor, MethodTable *pMT);
EXTERN_C FCDECL1(void*, JIT_GetNonGCStaticBaseNoCtor_Portable, MethodTable *pMT);

#ifndef JIT_GetDynamicGCStaticBaseNoCtor
#define JIT_GetDynamicGCStaticBaseNoCtor JIT_GetDynamicGCStaticBaseNoCtor_Portable
#endif
EXTERN_C FCDECL1(void*, JIT_GetDynamicGCStaticBaseNoCtor, DynamicStaticsInfo* pStaticsInfo);
EXTERN_C FCDECL1(void*, JIT_GetDynamicGCStaticBaseNoCtor_Portable, DynamicStaticsInfo* pStaticsInfo);

#ifndef JIT_GetDynamicNonGCStaticBaseNoCtor
#define JIT_GetDynamicNonGCStaticBaseNoCtor JIT_GetDynamicNonGCStaticBaseNoCtor_Portable
#endif
EXTERN_C FCDECL1(void*, JIT_GetDynamicNonGCStaticBaseNoCtor, DynamicStaticsInfo* pStaticsInfo);
EXTERN_C FCDECL1(void*, JIT_GetDynamicNonGCStaticBaseNoCtor_Portable, DynamicStaticsInfo* pStaticsInfo);

EXTERN_C FCDECL1(Object*, RhpNewFast, MethodTable* pMT);
EXTERN_C FCDECL2(Object*, RhpNewArrayFast, MethodTable* pMT, INT_PTR size);
EXTERN_C FCDECL2(Object*, RhpNewPtrArrayFast, MethodTable* pMT, INT_PTR size);
EXTERN_C FCDECL2(Object*, RhNewString, MethodTable* pMT, INT_PTR stringLength);

#if defined(FEATURE_64BIT_ALIGNMENT)
EXTERN_C FCDECL1(Object*, RhpNewFastAlign8, MethodTable* pMT);
EXTERN_C FCDECL1(Object*, RhpNewFastMisalign, MethodTable* pMT);
EXTERN_C FCDECL2(Object*, RhpNewArrayFastAlign8, MethodTable* pMT, INT_PTR size);
#endif

EXTERN_C FCDECL1(Object*, RhpNew, MethodTable* pMT);
EXTERN_C FCDECL2(Object*, RhpNewVariableSizeObject, MethodTable* pMT, INT_PTR size);
EXTERN_C FCDECL1(Object*, RhpNewMaybeFrozen, MethodTable* pMT);
EXTERN_C FCDECL2(Object*, RhpNewArrayMaybeFrozen, MethodTable* pMT, INT_PTR size);

EXTERN_C FCDECL1(void*, JIT_GetNonGCStaticBase_Helper, MethodTable *pMT);
EXTERN_C FCDECL1(void*, JIT_GetGCStaticBase_Helper, MethodTable *pMT);

EXTERN_C void DoJITFailFast();
EXTERN_C FCDECL0(void, JIT_FailFast);

EXTERN_C void ReversePInvokeBadTransition();

// Regular checked write barrier.
extern "C" FCDECL2_RAW(VOID, JIT_CheckedWriteBarrier, Object **dst, Object *ref);

#ifdef TARGET_ARM64
#define RhpCheckedAssignRef RhpCheckedAssignRefArm64
#define RhpAssignRef RhpAssignRefArm64
#elif defined (TARGET_LOONGARCH64)
#define RhpAssignRef RhpAssignRefLoongArch64
#elif defined (TARGET_RISCV64)
#define RhpAssignRef RhpAssignRefRiscV64
#endif // TARGET_*

extern "C" FCDECL2_RAW(VOID, RhpCheckedAssignRef, Object **dst, Object *ref);
extern "C" FCDECL2_RAW(VOID, RhpAssignRef, Object **dst, Object *ref);

extern "C" FCDECL2_RAW(VOID, JIT_WriteBarrier, Object **dst, Object *ref);

// Math helpers implemented in runtime/MathHelpers.cpp
EXTERN_C FCDECL1_D(uint64_t, RhpDbl2ULng, double val);
EXTERN_C FCDECL1_D(int64_t, RhpDbl2Lng, double val);
EXTERN_C FCDECL2_DD(double, Math_FMod, double x, double y);
EXTERN_C FCDECL2_FF(float, MathF_FMod, float x, float y);

EXTERN_C FCDECL1_D(double, Math_Acos, double x);
EXTERN_C FCDECL1_F(float, MathF_Acos, float x);
EXTERN_C FCDECL1_D(double, Math_Acosh, double x);
EXTERN_C FCDECL1_F(float, MathF_Acosh, float x);
EXTERN_C FCDECL1_D(double, Math_Asin, double x);
EXTERN_C FCDECL1_F(float, MathF_Asin, float x);
EXTERN_C FCDECL1_D(double, Math_Asinh, double x);
EXTERN_C FCDECL1_F(float, MathF_Asinh, float x);
EXTERN_C FCDECL1_D(double, Math_Atan, double x);
EXTERN_C FCDECL1_F(float, MathF_Atan, float x);
EXTERN_C FCDECL2_DD(double, Math_Atan2, double y, double x);
EXTERN_C FCDECL2_FF(float, MathF_Atan2, float y, float x);
EXTERN_C FCDECL1_D(double, Math_Atanh, double x);
EXTERN_C FCDECL1_F(float, MathF_Atanh, float x);
EXTERN_C FCDECL1_D(double, Math_Cbrt, double x);
EXTERN_C FCDECL1_F(float, MathF_Cbrt, float x);
EXTERN_C FCDECL1_D(double, Math_Ceiling, double x);
EXTERN_C FCDECL1_F(float, MathF_Ceiling, float x);
EXTERN_C FCDECL1_D(double, Math_Cos, double x);
EXTERN_C FCDECL1_F(float, MathF_Cos, float x);
EXTERN_C FCDECL1_D(double, Math_Cosh, double x);
EXTERN_C FCDECL1_F(float, MathF_Cosh, float x);
EXTERN_C FCDECL1_D(double, Math_Exp, double x);
EXTERN_C FCDECL1_F(float, MathF_Exp, float x);
EXTERN_C FCDECL1_D(double, Math_Floor, double x);
EXTERN_C FCDECL1_F(float, MathF_Floor, float x);
EXTERN_C FCDECL1_D(double, Math_Log, double x);
EXTERN_C FCDECL1_F(float, MathF_Log, float x);
EXTERN_C FCDECL1_D(double, Math_Log2, double x);
EXTERN_C FCDECL1_F(float, MathF_Log2, float x);
EXTERN_C FCDECL1_D(double, Math_Log10, double x);
EXTERN_C FCDECL1_F(float, MathF_Log10, float x);
EXTERN_C FCDECL2_DD(double, Math_Pow, double x, double y);
EXTERN_C FCDECL2_FF(float, MathF_Pow, float x, float y);
EXTERN_C FCDECL1_D(double, Math_Sin, double x);
EXTERN_C FCDECL1_F(float, MathF_Sin, float x);
EXTERN_C FCDECL1_D(double, Math_Sinh, double x);
EXTERN_C FCDECL1_F(float, MathF_Sinh, float x);
EXTERN_C FCDECL1_D(double, Math_Sqrt, double x);
EXTERN_C FCDECL1_F(float, MathF_Sqrt, float x);
EXTERN_C FCDECL1_D(double, Math_Tan, double x);
EXTERN_C FCDECL1_F(float, MathF_Tan, float x);
EXTERN_C FCDECL1_D(double, Math_Tanh, double x);
EXTERN_C FCDECL1_F(float, MathF_Tanh, float x);
EXTERN_C FCDECL3_DDD(double, Math_FusedMultiplyAdd, double x, double y, double z);
EXTERN_C FCDECL3_FFF(float, MathF_FusedMultiplyAdd, float x, float y, float z);
EXTERN_C FCDECL2_DI(double, Math_ModF, double x, double* intptr);
EXTERN_C FCDECL2_FI(float, MathF_ModF, float x, float* intptr);
EXTERN_C FCDECL3_DII(void, Math_SinCos, double x, double* pSin, double* pCos);
EXTERN_C FCDECL3_FII(void, MathF_SinCos, float x, float* pSin, float* pCos);

#ifdef TARGET_32BIT
EXTERN_C FCDECL2_LL(int64_t, Math_DivInt64Internal, int64_t i, int64_t j);
EXTERN_C FCDECL2_LL(uint64_t, Math_DivUInt64Internal, uint64_t i, uint64_t j);
EXTERN_C FCDECL2_LL(int64_t, Math_ModInt64Internal, int64_t i, int64_t j);
EXTERN_C FCDECL2_LL(uint64_t, Math_ModUInt64Internal, uint64_t i, uint64_t j);
EXTERN_C FCDECL2(int32_t, Math_DivInt32Internal, int32_t i, int32_t j);
EXTERN_C FCDECL2(uint32_t, Math_DivUInt32Internal, uint32_t i, uint32_t j);
EXTERN_C FCDECL2(int32_t, Math_ModInt32Internal, int32_t i, int32_t j);
EXTERN_C FCDECL2(uint32_t, Math_ModUInt32Internal, uint32_t i, uint32_t j);

EXTERN_C FCDECL1_L(double, RhpLng2Dbl, int64_t val);
EXTERN_C FCDECL1_L(double, RhpULng2Dbl, uint64_t val);
EXTERN_C FCDECL1_L(float, RhpLng2Flt, int64_t val);
EXTERN_C FCDECL1_L(float, RhpULng2Flt, uint64_t val);

EXTERN_C FCDECL2_LL(int64_t, RhpLMul, int64_t val1, int64_t val2);

#ifdef TARGET_X86
EXTERN_C void STDCALL RhpLLsh();
EXTERN_C void STDCALL RhpLRsh();
EXTERN_C void STDCALL RhpLRsz();
#ifdef TARGET_WINDOWS
EXTERN_C FCDECL2_VV(INT64, JIT_LDiv, INT64 dividend, INT64 divisor);
EXTERN_C FCDECL2_VV(INT64, JIT_LMod, INT64 dividend, INT64 divisor);
EXTERN_C FCDECL2_VV(UINT64, JIT_ULDiv, UINT64 dividend, UINT64 divisor);
EXTERN_C FCDECL2_VV(UINT64, JIT_ULMod, UINT64 dividend, UINT64 divisor);
#endif // TARGET_WINDOWS
#else // TARGET_X86
EXTERN_C FCDECL2(uint64_t, RhpLLsh, uint64_t num, int32_t shift);
EXTERN_C FCDECL2(int64_t, RhpLRsh, int64_t num, int32_t shift);
EXTERN_C FCDECL2(uint64_t, RhpLRsz, uint64_t num, int32_t shift);
#endif // !TARGET_X86
#endif // TARGET_32BIT

#ifdef TARGET_X86

#define ENUM_X86_WRITE_BARRIER_REGISTERS() \
    X86_WRITE_BARRIER_REGISTER(EAX) \
    X86_WRITE_BARRIER_REGISTER(ECX) \
    X86_WRITE_BARRIER_REGISTER(EBX) \
    X86_WRITE_BARRIER_REGISTER(ESI) \
    X86_WRITE_BARRIER_REGISTER(EDI) \
    X86_WRITE_BARRIER_REGISTER(EBP)

extern "C"
{

// JIThelp.asm/JIThelp.s
#define X86_WRITE_BARRIER_REGISTER(reg) \
    void STDCALL JIT_DebugWriteBarrier##reg(); \
    void STDCALL JIT_WriteBarrier##reg(); \
    void FASTCALL RhpAssignRef##reg(Object**, Object*); \
    void FASTCALL RhpCheckedAssignRef##reg(Object**, Object*);

    ENUM_X86_WRITE_BARRIER_REGISTERS()
#undef X86_WRITE_BARRIER_REGISTER

    void STDCALL JIT_WriteBarrierGroup();
    void STDCALL JIT_WriteBarrierGroup_End();

    void STDCALL JIT_PatchedWriteBarrierGroup();
    void STDCALL JIT_PatchedWriteBarrierGroup_End();
}

void ValidateWriteBarrierHelpers();

#endif //TARGET_X86

extern "C"
{
#ifdef TARGET_X86
    void STDCALL JIT_TailCall();                    // JIThelp.asm
#endif // TARGET_X86

#ifdef PROFILING_SUPPORTED
    void STDMETHODCALLTYPE JIT_ProfilerEnterLeaveTailcallStub(UINT_PTR ProfilerHandle);
#endif // PROFILING_SUPPORTED
#if !defined(TARGET_ARM64) && !defined(TARGET_LOONGARCH64) && !defined(TARGET_RISCV64)
    // TODO: implement stack probing for other architectures https://github.com/dotnet/runtime/issues/13519
    void STDCALL RhpStackProbe();
#endif // !defined(TARGET_ARM64) && !defined(TARGET_LOONGARCH64) && !defined(TARGET_RISCV64)
};

/*********************************************************************/
/*********************************************************************/

// Transient data for a MethodDesc involved
// in the current JIT compilation.
struct TransientMethodDetails final
{
    MethodDesc* Method;
    COR_ILMETHOD_DECODER* Header;
    CORINFO_MODULE_HANDLE Scope;

    TransientMethodDetails() = default;
    TransientMethodDetails(MethodDesc* pMD, _In_opt_ COR_ILMETHOD_DECODER* header, CORINFO_MODULE_HANDLE scope);
    TransientMethodDetails(const TransientMethodDetails&) = delete;
    TransientMethodDetails(TransientMethodDetails&&);
    ~TransientMethodDetails();

    TransientMethodDetails& operator=(const TransientMethodDetails&) = delete;
    TransientMethodDetails& operator=(TransientMethodDetails&&);
};

class CEEInfo : public ICorJitInfo
{
    friend class CEEDynamicCodeInfo;

    void GetTypeContext(const CORINFO_SIG_INST* info, SigTypeContext* pTypeContext);
    MethodDesc* GetMethodFromContext(CORINFO_CONTEXT_HANDLE context);
    TypeHandle GetTypeFromContext(CORINFO_CONTEXT_HANDLE context);
    void GetTypeContext(CORINFO_CONTEXT_HANDLE context, SigTypeContext* pTypeContext);

    void SetCallForwardingInfo(CORINFO_CALLINFO_FLAGS  flags,
                               CORINFO_RESOLVED_TOKEN* pResolvedToken,
                               CORINFO_RESOLVED_TOKEN* pConstrainedResolvedToken,
                               CORINFO_METHOD_HANDLE   callerHandle,
                               MethodDesc*             pDeclaredMethod,
                               MethodDesc*             pTargetMethod,
                               CORINFO_CALL_INFO*      pResult);
    bool RootCanRetain(LoaderAllocator* pAllocator);
    bool RootCanRetainMethodSlot(CORINFO_RESOLVED_TOKEN* pResolvedToken, MethodDesc* pDeclaredMethod);
    bool CallSiteBindsInILCaller(CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                 MethodDesc*             pILCaller,
                                 MethodDesc*             pDeclaredMethod,
                                 bool                    fromReceiver);
#ifdef _DEBUG
    bool IsRootExpressionToken(CORINFO_RESOLVED_TOKEN* pResolvedToken, CORINFO_METHOD_HANDLE callerHandle);
#endif

    void HandleException(struct _EXCEPTION_POINTERS* pExceptionPointers);

public:
#include "icorjitinfoimpl_generated.h"
    uint32_t getClassAttribsInternal (CORINFO_CLASS_HANDLE cls);
    bool isObjectImmutableInteral(OBJECTREF obj);

    static unsigned getClassAlignmentRequirementStatic(TypeHandle clsHnd);

    static unsigned getClassGClayoutStatic(TypeHandle th, BYTE* gcPtrs);
    static CorInfoHelpFunc getNewHelperStatic(MethodTable * pMT, bool * pHasSideEffects);
    static CorInfoHelpFunc getNewArrHelperStatic(TypeHandle clsHnd);
    static CorInfoHelpFunc getCastingHelperStatic(TypeHandle clsHnd, bool fThrowing);

    // Returns that compilation flags that are shared between JIT and NGen
    static CORJIT_FLAGS GetBaseCompileFlags(MethodDesc * ftn);

    static CorInfoHelpFunc getSharedStaticsHelper(FieldDesc * pField, MethodTable * pFieldMT);

    static size_t findNameOfToken (Module* module, mdToken metaTOK,
                            _Out_writes_ (FQNameCapacity) char * szFQName, size_t FQNameCapacity);

    DWORD getMethodAttribsInternal (CORINFO_METHOD_HANDLE ftnHnd);

    void embedGenericHandleInternal(CORINFO_RESOLVED_TOKEN* pResolvedToken,
                                    bool fEmbedParent,
                                    CORINFO_METHOD_HANDLE callerHandle,
                                    CORINFO_GENERICHANDLE_RESULT* pResult);

    bool resolveVirtualMethodHelper(CORINFO_DEVIRTUALIZATION_INFO * info);

    CORINFO_CLASS_HANDLE getDefaultComparerClassHelper(
        CORINFO_CLASS_HANDLE elemType
        );

    CORINFO_CLASS_HANDLE getDefaultEqualityComparerClassHelper(
        CORINFO_CLASS_HANDLE elemType
        );

    CORINFO_CLASS_HANDLE getSZArrayHelperEnumeratorClassHelper(
        CORINFO_CLASS_HANDLE elemType
        );


    CorInfoType getFieldTypeInternal (CORINFO_FIELD_HANDLE field, CORINFO_CLASS_HANDLE* structType = NULL,CORINFO_CLASS_HANDLE owner = NULL);

protected:
    void freeArrayInternal(void* array);

public:

    bool getTailCallHelpersInternal(
        CORINFO_RESOLVED_TOKEN* callToken,
        CORINFO_SIG_INFO* sig,
        CORINFO_GET_TAILCALL_HELPERS_FLAGS flags,
        CORINFO_TAILCALL_HELPERS* pResult);

    bool getStaticObjRefContent(OBJECTREF obj, uint8_t* buffer, bool ignoreMovableObjects);

    // This normalizes EE type information into the form expected by the JIT.
    //
    // If typeHnd contains exact type information, then *clsRet will contain
    // the normalized CORINFO_CLASS_HANDLE information on return.
    static CorInfoType asCorInfoType (CorElementType cet,
                                      TypeHandle typeHnd = TypeHandle() /* optional in */,
                                      CORINFO_CLASS_HANDLE *clsRet = NULL /* optional out */ );

    CEEInfo(MethodDesc * fd, PrepareCodeConfig *config)
        : m_pJitHandles(nullptr)
        , m_pMethodBeingCompiled(fd)
        , m_transientDetails(NULL)
        , m_pThread(GetThreadNULLOk())
        , m_pPrepareCodeConfig(config)
        , m_hMethodForSecurity_Key(NULL)
        , m_pMethodForSecurity_Value(NULL)
#if defined(FEATURE_GDBJIT)
        , m_pCalledMethods(NULL)
#endif
    {
        LIMITED_METHOD_CONTRACT;
    }

    CORINFO_VIRTUAL ~CEEInfo()
    {
        CONTRACTL
        {
            NOTHROW;
            GC_TRIGGERS;
            MODE_ANY;
        }
        CONTRACTL_END;

#if !defined(DACCESS_COMPILE)
        // Free all handles used by JIT
        if (m_pJitHandles != nullptr)
        {
            // In preemptive mode, a GC relocating the handles' objects can write into a freed handle
            GCX_COOP();
            OBJECTHANDLE* elements = m_pJitHandles->GetElements();
            unsigned count = m_pJitHandles->GetCount();
            for (unsigned i = 0; i < count; i++)
            {
                DestroyHandle(elements[i]);
            }
            delete m_pJitHandles;
        }

        delete m_transientDetails;
#endif
    }

    // Performs any work JIT-related work that should be performed at process shutdown.
    void JitProcessShutdownWork();

public:
    MethodDesc * GetMethodForSecurity(CORINFO_METHOD_HANDLE callerHandle);

    // Prepare the information about how to do a runtime lookup of the handle with shared
    // generic variables.
    void ComputeRuntimeLookupForSharedGenericToken(DictionaryEntryKind entryKind,
                                                   CORINFO_RESOLVED_TOKEN * pResolvedToken,
                                                   CORINFO_RESOLVED_TOKEN * pConstrainedResolvedToken /* for ConstrainedMethodEntrySlot */,
                                                   MethodDesc * pTemplateMD /* for method-based slots */,
                                                   MethodDesc * pCallerMD,
                                                   CORINFO_LOOKUP *pResultLookup);
    void FinishComputeRuntimeLookup(
        SigBuilder& sig,
        MethodDesc* pCallerMD,
        CORINFO_LOOKUP* pResultLookup);

    void ComputeRuntimeLookupForAwaitCall(MethodDesc* pCallerMD, MethodDesc* pTypicalAwaitMD, CORINFO_LOOKUP* lookup);

#if defined(FEATURE_GDBJIT)
    CalledMethod * GetCalledMethods() { return m_pCalledMethods; }
#endif

    // Add/Remove/Find transient method details.
    void AddTransientMethodDetails(TransientMethodDetails details);
    bool FindTransientMethodDetails(MethodDesc* pMD, TransientMethodDetails** details);

protected:
    COR_ILMETHOD_DECODER* getMethodInfoWorker(
        MethodDesc* ftn,
        MethodDesc* ilFtn,
        COR_ILMETHOD_DECODER* header,
        CORINFO_METHOD_INFO* methInfo,
        CORINFO_CONTEXT_HANDLE exactContext = NULL);

protected:
    SArray<OBJECTHANDLE>*   m_pJitHandles;          // GC handles used by JIT
    MethodDesc*             m_pMethodBeingCompiled; // Top-level method being compiled
    SArray<TransientMethodDetails, FALSE>* m_transientDetails;   // Transient details for dynamic codegen scenarios.
    Thread *                m_pThread;              // Cached current thread for faster JIT-EE transitions
    PrepareCodeConfig*      m_pPrepareCodeConfig;
    CORJIT_FLAGS            m_jitFlags;

    CORINFO_METHOD_HANDLE getMethodBeingCompiled()
    {
        LIMITED_METHOD_CONTRACT;
        return (CORINFO_METHOD_HANDLE)m_pMethodBeingCompiled;
    }

    CORINFO_OBJECT_HANDLE getJitHandleForObject(OBJECTREF objref, bool knownFrozen = false);
    OBJECTREF getObjectFromJitHandle(CORINFO_OBJECT_HANDLE handle);

    // Cache of last GetMethodForSecurity() lookup
    CORINFO_METHOD_HANDLE   m_hMethodForSecurity_Key;
    MethodDesc *            m_pMethodForSecurity_Value;

#if defined(FEATURE_GDBJIT)
    CalledMethod *          m_pCalledMethods;
#endif

    void EnsureActive(TypeHandle th, MethodDesc * pMD = NULL);
};


/*********************************************************************/

class  EEJitManager;
class  InterpreterJitManager;
class  EECodeGenManager;
struct  HeapList;
struct CodeHeader;

class CEECodeGenInfo : public CEEInfo
{
public:
    // ICorJitInfo stuff
    CEECodeGenInfo(PrepareCodeConfig* config, MethodDesc* fd, COR_ILMETHOD_DECODER* header, EECodeGenManager* jm);

    ~CEECodeGenInfo()
    {
        CONTRACTL
        {
            NOTHROW;
            GC_NOTRIGGER;
            MODE_ANY;
        } CONTRACTL_END;

        CEECodeGenInfo::ResetForJitRetry();

#ifdef FEATURE_PGO
        if (m_foundPgoData != NULL)
        {
            ComputedPgoData* current = m_foundPgoData;
            while (current != NULL)
            {
                ComputedPgoData* next = current->m_next;
                delete current;
                current = next;
            }
        }
#endif
    }

    CORINFO_VIRTUAL void ResetForJitRetry()
    {
        CONTRACTL {
            NOTHROW;
            GC_NOTRIGGER;
        } CONTRACTL_END;

        if (m_CodeHeaderRW != m_CodeHeader)
            freeArrayInternal(m_CodeHeaderRW);

        m_CodeHeader = NULL;
        m_CodeHeaderRW = NULL;

        m_codeWriteBufferSize = 0;
        m_pRealCodeHeader = NULL;
        m_pCodeHeap = NULL;

        if (m_pOffsetMapping != NULL)
            freeArrayInternal(m_pOffsetMapping);

        if (m_pNativeVarInfo != NULL)
            freeArrayInternal(m_pNativeVarInfo);

        m_iOffsetMapping = 0;
        m_pOffsetMapping = NULL;
        m_iNativeVarInfo = 0;
        m_pNativeVarInfo = NULL;

        if (m_inlineTreeNodes != NULL)
            freeArrayInternal(m_inlineTreeNodes);
        if (m_richOffsetMappings != NULL)
            freeArrayInternal(m_richOffsetMappings);
        if (m_dbgAsyncSuspensionPoints != NULL)
            freeArrayInternal(m_dbgAsyncSuspensionPoints);
        if (m_dbgAsyncContinuationVars != NULL)
            freeArrayInternal(m_dbgAsyncContinuationVars);

        m_inlineTreeNodes = NULL;
        m_numInlineTreeNodes = 0;
        m_richOffsetMappings = NULL;
        m_numRichOffsetMappings = 0;
        m_dbgAsyncSuspensionPoints = NULL;
        m_dbgAsyncContinuationVars = NULL;
        m_numAsyncContinuationVars = 0;
    }

    // ICorDebugInfo stuff.
    void getVars(CORINFO_METHOD_HANDLE ftn, ULONG32 *cVars, ICorDebugInfo::ILVarInfo **vars,
                 bool *extendOthers) CORINFO_OVERRIDE_FINAL;
    void setBoundaries(CORINFO_METHOD_HANDLE ftn,
                       ULONG32 cMap, ICorDebugInfo::OffsetMapping *pMap) CORINFO_OVERRIDE_FINAL;
    void setVars(CORINFO_METHOD_HANDLE ftn, ULONG32 cVars,
                 ICorDebugInfo::NativeVarInfo *vars) CORINFO_OVERRIDE_FINAL;
    void CompressDebugInfo(PCODE nativeEntry, NativeCodeVersion nativeCodeVersion);
    CORINFO_VIRTUAL void SetDebugInfo(PTR_BYTE pDebugInfo) CORINFO_PURE;

    CORINFO_VIRTUAL PatchpointInfo* GetPatchpointInfo()
    {
        return NULL;
    }

    CORINFO_VIRTUAL BOOL JitAgain()
    {
        return FALSE;
    }

    void reportRichMappings(
        ICorDebugInfo::InlineTreeNode*    inlineTreeNodes,
        uint32_t                          numInlineTreeNodes,
        ICorDebugInfo::RichOffsetMapping* mappings,
        uint32_t                          numMappings) CORINFO_OVERRIDE_FINAL;

    void reportAsyncDebugInfo(
        ICorDebugInfo::AsyncInfo*             asyncInfo,
        ICorDebugInfo::AsyncSuspensionPoint*  suspensionPoints,
        ICorDebugInfo::AsyncContinuationVarInfo* vars,
        uint32_t                              numVars) CORINFO_OVERRIDE_FINAL;

    void reportMetadata(const char* key, const void* value, size_t length) CORINFO_OVERRIDE_FINAL;

    CORINFO_VIRTUAL void WriteCode(EECodeGenManager * jitMgr) CORINFO_PURE;

    void getHelperFtn(CorInfoHelpFunc         tnNum,                     /* IN  */
                      CORINFO_CONST_LOOKUP *  pNativeEntrypoint,         /* OUT */
                      CORINFO_METHOD_HANDLE * pMethodHandle) CORINFO_OVERRIDE;   /* OUT */
    static PCODE getHelperFtnStatic(CorInfoHelpFunc ftnNum);

    InfoAccessType constructStringLiteral(CORINFO_MODULE_HANDLE scopeHnd, mdToken metaTok, void **ppValue) CORINFO_OVERRIDE;
    InfoAccessType emptyStringLiteral(void ** ppValue) CORINFO_OVERRIDE;
    CORINFO_CLASS_HANDLE getStaticFieldCurrentClass(CORINFO_FIELD_HANDLE field, bool* pIsSpeculative) CORINFO_OVERRIDE;

    CORINFO_METHOD_INFO* getMethodInfoInternal();
    CORJIT_FLAGS* getJitFlagsInternal();

    HRESULT allocPgoInstrumentationBySchema(
            CORINFO_METHOD_HANDLE ftnHnd, /* IN */
            PgoInstrumentationSchema* pSchema, /* IN/OUT */
            uint32_t countSchemaItems, /* IN */
            uint8_t** pInstrumentationData /* OUT */
            ) CORINFO_OVERRIDE;

    HRESULT getPgoInstrumentationResults(
            CORINFO_METHOD_HANDLE ftnHnd, /* IN */
            PgoInstrumentationSchema** pSchema, /* OUT */
            uint32_t* pCountSchemaItems, /* OUT */
            uint8_t**pInstrumentationData, /* OUT */
            PgoSource *pPgoSource, /* OUT */
            bool* pDynamicPgo /* OUT */
            ) CORINFO_OVERRIDE;

protected:

    template <typename TCodeHeader>
    void setEHcountWorker(unsigned cEH);

    template<class TCodeHeader>
    void SetRealCodeHeader();

    template<class TCodeHeader>
    void NibbleMapSet();

public:
    void getEHinfo(
                    CORINFO_METHOD_HANDLE ftn,              /* IN  */
                    unsigned      EHnumber,                 /* IN */
                    CORINFO_EH_CLAUSE* clause               /* OUT */
                  ) CORINFO_OVERRIDE_FINAL;

protected:
    void setEHinfoWorker(
                          EE_ILEXCEPTION* pEHInfo,
                          unsigned      EHnumber,
                          const CORINFO_EH_CLAUSE* clause
                        );

    EECodeGenManager*       m_jitManager;   // responsible for allocating memory
    void*                   m_CodeHeader;   // descriptor for JITTED code - read/execute address
    void*                   m_CodeHeaderRW; // descriptor for JITTED code - code write scratch buffer address
    size_t                  m_codeWriteBufferSize;
    BYTE*                   m_pRealCodeHeader;
    HeapList*               m_pCodeHeap;
    COR_ILMETHOD_DECODER*   m_ILHeader;     // the code header to use. This may have been generated due to dynamic IL generation.
    CORINFO_METHOD_INFO     m_MethodInfo;

#ifdef FEATURE_PGO
    // PGO data
    struct ComputedPgoData
    {
        ComputedPgoData(MethodDesc* pMD) : m_pMD(pMD) {}

        ComputedPgoData* m_next = nullptr;
        MethodDesc *m_pMD;
        NewArrayHolder<BYTE> m_allocatedData;
        PgoInstrumentationSchema* m_schema = nullptr;
        UINT32 m_cSchemaElems;
        BYTE *m_pInstrumentationData = nullptr;
        HRESULT m_hr = E_NOTIMPL;
        PgoSource m_pgoSource = PgoSource::Unknown;
    };
    ComputedPgoData*        m_foundPgoData = nullptr;
#endif

#if defined(_DEBUG)
    ULONG                   m_codeSize;     // Code size requested via allocMem
#endif

    ULONG32                 m_iOffsetMapping;
    ICorDebugInfo::OffsetMapping * m_pOffsetMapping;

    ULONG32                 m_iNativeVarInfo;
    ICorDebugInfo::NativeVarInfo * m_pNativeVarInfo;

    ICorDebugInfo::InlineTreeNode    *m_inlineTreeNodes;
    ULONG32                           m_numInlineTreeNodes;
    ICorDebugInfo::RichOffsetMapping *m_richOffsetMappings;
    ULONG32                           m_numRichOffsetMappings;

    ICorDebugInfo::AsyncInfo                 m_dbgAsyncInfo;
    ICorDebugInfo::AsyncSuspensionPoint     *m_dbgAsyncSuspensionPoints;
    ICorDebugInfo::AsyncContinuationVarInfo *m_dbgAsyncContinuationVars;
    ULONG32                                  m_numAsyncContinuationVars;

    // The first time a call is made to CEEJitInfo::GetProfilingHandle() from this thread
    // for this method, these values are filled in.   Thereafter, these values are used
    // in lieu of calling into the base CEEInfo::GetProfilingHandle() again.  This protects the
    // profiler from duplicate calls to its FunctionIDMapper() callback.
    struct GetProfilingHandleCache
    {
        GetProfilingHandleCache() :
            m_bGphIsCacheValid(false),
            m_bGphHookFunction(false),
            m_pvGphProfilerHandle(NULL)
        {
            LIMITED_METHOD_CONTRACT;
        }

        bool                    m_bGphIsCacheValid : 1;        // Tells us whether below values are valid
        bool                    m_bGphHookFunction : 1;
        void*                   m_pvGphProfilerHandle;
    } m_gphCache;
};

// CEEJitInfo is the concrete implementation of callbacks that the EE must provide for the JIT to do its
// work.   See code:ICorJitInfo#JitToEEInterface for more on this interface.
class CEEJitInfo final : public CEECodeGenInfo
{
public:
    // ICorJitInfo stuff

    void allocMem (AllocMemArgs *pArgs) CORINFO_OVERRIDE;
    void * allocGCInfo(size_t  size) CORINFO_OVERRIDE;
    void setEHcount (unsigned cEH) CORINFO_OVERRIDE;
    void setEHinfo (
        unsigned      EHnumber,
        const CORINFO_EH_CLAUSE* clause
       ) CORINFO_OVERRIDE;

    void WriteCodeBytes();
    void WriteCode(EECodeGenManager * jitMgr) CORINFO_OVERRIDE;

    void reserveUnwindInfo(bool isFunclet, bool isColdCode, uint32_t unwindSize) CORINFO_OVERRIDE;

    void allocUnwindInfo (
            uint8_t * pHotCode,              /* IN */
            uint8_t * pColdCode,             /* IN */
            uint32_t  startOffset,           /* IN */
            uint32_t  endOffset,             /* IN */
            uint32_t  unwindSize,            /* IN */
            uint8_t * pUnwindBlock,          /* IN */
            CorJitFuncKind funcKind       /* IN */
            ) CORINFO_OVERRIDE;

    void recordCallSite(
            uint32_t                     instrOffset,  /* IN */
            CORINFO_SIG_INFO *        callSig,      /* IN */
            CORINFO_METHOD_HANDLE     methodHandle  /* IN */
            ) CORINFO_OVERRIDE;

    void recordRelocation(
            void                    *location,
            void                    *locationRW,
            void                    *target,
            CorInfoReloc             fRelocType,
            int32_t                  addlDelta) CORINFO_OVERRIDE;

    CorInfoReloc getRelocTypeHint(void * target) CORINFO_OVERRIDE;

    void SetDebugInfo(PTR_BYTE pDebugInfo) CORINFO_OVERRIDE;

    void ResetForJitRetry() CORINFO_OVERRIDE
    {
        CONTRACTL {
            NOTHROW;
            GC_NOTRIGGER;
        } CONTRACTL_END;

        CEECodeGenInfo::ResetForJitRetry();

#ifdef FEATURE_ON_STACK_REPLACEMENT
        if (m_pPatchpointInfoFromJit != NULL)
            freeArrayInternal(m_pPatchpointInfoFromJit);

        m_pPatchpointInfoFromJit = NULL;
#endif

        m_moduleBase = (TADDR)0;
        m_totalUnwindSize = 0;
        m_usedUnwindSize = 0;
        m_theUnwindBlock = NULL;
        m_totalUnwindInfos = 0;
        m_usedUnwindInfos = 0;
    }

#if defined(TARGET_AMD64) || defined(TARGET_RISCV64)
    void SetAllowRel32(BOOL fAllowRel32)
    {
        LIMITED_METHOD_CONTRACT;
        m_fAllowRel32 = fAllowRel32;
    }
#endif

#if defined(TARGET_AMD64) || defined(TARGET_ARM64) || defined(TARGET_RISCV64)
    void SetJumpStubOverflow(BOOL fJumpStubOverflow)
    {
        LIMITED_METHOD_CONTRACT;
        m_fJumpStubOverflow = fJumpStubOverflow;
    }

    BOOL IsJumpStubOverflow()
    {
        LIMITED_METHOD_CONTRACT;
        return m_fJumpStubOverflow;
    }

    BOOL JitAgain() CORINFO_OVERRIDE
    {
        LIMITED_METHOD_CONTRACT;
        return m_fJumpStubOverflow;
    }

    size_t GetReserveForJumpStubs()
    {
        LIMITED_METHOD_CONTRACT;
        return m_reserveForJumpStubs;
    }

    void SetReserveForJumpStubs(size_t value)
    {
        LIMITED_METHOD_CONTRACT;
        m_reserveForJumpStubs = value;
    }

    PatchpointInfo* GetPatchpointInfo() CORINFO_OVERRIDE
    {
#ifdef FEATURE_ON_STACK_REPLACEMENT
        return m_pPatchpointInfoFromJit;
#else
        return NULL;
#endif
    }

#else
    BOOL JitAgain() CORINFO_OVERRIDE
    {
        LIMITED_METHOD_CONTRACT;
        return FALSE;
    }

    size_t GetReserveForJumpStubs()
    {
        LIMITED_METHOD_CONTRACT;
        return 0;
    }
#endif // defined(TARGET_AMD64) || defined(TARGET_ARM64) || defined(TARGET_RISCV64)

#ifdef FEATURE_ON_STACK_REPLACEMENT
    // Called by the runtime to supply patchpoint information to the jit.
    void SetOSRInfo(PatchpointInfo* patchpointInfo, unsigned ilOffset)
    {
        _ASSERTE(m_pPatchpointInfoFromRuntime == NULL);
        _ASSERTE(patchpointInfo != NULL);
        m_pPatchpointInfoFromRuntime = patchpointInfo;
        m_ilOffset = ilOffset;
    }
#endif

    void PublishFinalCodeAddress(PCODE addr);

    CEEJitInfo(PrepareCodeConfig* config, MethodDesc* fd, COR_ILMETHOD_DECODER* header,
               EECodeGenManager* jm)
        : CEECodeGenInfo(config, fd, header, jm)
        , m_moduleBase(0),
          m_totalUnwindSize(0),
          m_usedUnwindSize(0),
          m_theUnwindBlock(NULL),
          m_totalUnwindInfos(0),
          m_usedUnwindInfos(0)
#if defined(TARGET_AMD64) || defined(TARGET_RISCV64)
        , m_fAllowRel32(FALSE)
#endif
#if defined(TARGET_AMD64) || defined(TARGET_ARM64) || defined(TARGET_RISCV64)
        , m_fJumpStubOverflow(FALSE),
          m_reserveForJumpStubs(0)
#endif
#ifdef FEATURE_ON_STACK_REPLACEMENT
        , m_pPatchpointInfoFromJit(NULL),
          m_pPatchpointInfoFromRuntime(NULL),
          m_ilOffset(0)
#endif
        , m_finalCodeAddressSlot(NULL)
    {
        CONTRACTL
        {
            NOTHROW;
            GC_NOTRIGGER;
            MODE_ANY;
        } CONTRACTL_END;
    }

    ~CEEJitInfo()
    {
        CONTRACTL
        {
            NOTHROW;
            GC_NOTRIGGER;
            MODE_ANY;
        } CONTRACTL_END;

#ifdef FEATURE_ON_STACK_REPLACEMENT
        if (m_pPatchpointInfoFromJit != NULL)
            freeArrayInternal(m_pPatchpointInfoFromJit);
#endif
    }

    // Override of CEEInfo::GetProfilingHandle.  The first time this is called for a
    // method desc, it calls through to CEEInfo::GetProfilingHandle and caches the
    // result in CEEJitInfo::GetProfilingHandleCache.  Thereafter, this wrapper regurgitates the cached values
    // rather than calling into CEEInfo::GetProfilingHandle each time.  This avoids
    // making duplicate calls into the profiler's FunctionIDMapper callback.
    void GetProfilingHandle(
                    bool                      *pbHookFunction,
                    void                     **pProfilerHandle,
                    bool                      *pbIndirectedHandles
                    ) CORINFO_OVERRIDE;

    void setPatchpointInfo(PatchpointInfo* patchpointInfo) CORINFO_OVERRIDE;
    PatchpointInfo* getOSRInfo(unsigned* ilOffset) CORINFO_OVERRIDE;

    CORINFO_VIRTUAL CORINFO_METHOD_HANDLE getAsyncResumptionStub(void** entryPoint) CORINFO_OVERRIDE_FINAL;

protected :

    TADDR                   m_moduleBase;       // Base for unwind Infos
    ULONG                   m_totalUnwindSize;  // Total reserved unwind space
    uint32_t                m_usedUnwindSize;   // used space in m_theUnwindBlock
    BYTE *                  m_theUnwindBlock;   // start of the unwind memory block
    ULONG                   m_totalUnwindInfos; // Number of RUNTIME_FUNCTION needed
    ULONG                   m_usedUnwindInfos;

#if defined(TARGET_AMD64) || defined(TARGET_RISCV64)
    BOOL                    m_fAllowRel32;      // Use 32-bit PC relative address modes
#endif
#if defined(TARGET_AMD64) || defined(TARGET_ARM64) || defined(TARGET_RISCV64)
    BOOL                    m_fJumpStubOverflow;   // Overflow while trying to alocate jump stub slot within PC relative branch region
                                                   // The code will need to be regenerated (with m_fRel32Allowed == FALSE for AMD64).
    size_t                  m_reserveForJumpStubs; // Space to reserve for jump stubs when allocating code
#endif

#ifdef FEATURE_ON_STACK_REPLACEMENT
    PatchpointInfo        * m_pPatchpointInfoFromJit;
    PatchpointInfo        * m_pPatchpointInfoFromRuntime;
    unsigned                m_ilOffset;
#endif
    PCODE* m_finalCodeAddressSlot;

};

#ifdef FEATURE_INTERPRETER
class CInterpreterJitInfo final : public CEECodeGenInfo
{
public:
    // ICorJitInfo stuff

    CInterpreterJitInfo(PrepareCodeConfig* config, MethodDesc* fd, COR_ILMETHOD_DECODER* header,
                        EECodeGenManager* jm)
        : CEECodeGenInfo(config, fd, header, jm)
    {
        CONTRACTL
        {
            NOTHROW;
            GC_NOTRIGGER;
            MODE_ANY;
        } CONTRACTL_END;
    }

    void allocMem(AllocMemArgs *pArgs) CORINFO_OVERRIDE;
    void * allocGCInfo(size_t  size) CORINFO_OVERRIDE;
    void setEHcount (unsigned cEH) CORINFO_OVERRIDE;
    void setEHinfo (
        unsigned      EHnumber,
        const CORINFO_EH_CLAUSE* clause
       ) CORINFO_OVERRIDE;

    void WriteCodeBytes();
    void WriteCode(EECodeGenManager * jitMgr) CORINFO_OVERRIDE;

    void SetDebugInfo(PTR_BYTE pDebugInfo) CORINFO_OVERRIDE;

    LPVOID GetCookieForInterpreterCalliSig(CORINFO_SIG_INFO* szMetaSig) CORINFO_OVERRIDE;

    CORINFO_VIRTUAL CORINFO_METHOD_HANDLE getAsyncResumptionStub(void** entryPoint) CORINFO_OVERRIDE_FINAL;
};
#endif // FEATURE_INTERPRETER

/*********************************************************************/
/*********************************************************************/

// enum for dynamically assigned helper calls
enum DynamicCorInfoHelpFunc {
#define JITHELPER(code, pfnHelper, binderId)
#define DYNAMICJITHELPER(code, pfnHelper, binderId) DYNAMIC_##code,
#include "jithelpers.h"
    DYNAMIC_CORINFO_HELP_COUNT
};

struct VMHELPDEF
{
    PCODE pfnHelper;

#ifdef _DEBUG
    const char* name;
#endif // _DEBUG

#if defined(_DEBUG) || defined(TARGET_WASMARCH)
    bool _isDynamicHelper;
#endif // _DEBUG || TARGET_WASMARCH

    bool IsDynamicHelper(DynamicCorInfoHelpFunc* dynamicFtnNum) const;
};

struct VMAUXILIARYSYMBOLDEF
{
    PCODE pfnAuxiliarySymbol;
    PTR_CSTR name;
};

#define MAX_AUXILIARY_SYMBOLS 17

#if defined(DACCESS_COMPILE)

GARY_DECL(VMHELPDEF, hlpFuncTable, CORINFO_HELP_COUNT);
GARY_DECL(VMAUXILIARYSYMBOLDEF, hlpAuxiliarySymbolTable, MAX_AUXILIARY_SYMBOLS);
GVAL_DECL(DWORD, g_auxiliarySymbolCount);

#else

extern "C" const VMHELPDEF hlpFuncTable[CORINFO_HELP_COUNT];
extern "C" VMAUXILIARYSYMBOLDEF hlpAuxiliarySymbolTable[MAX_AUXILIARY_SYMBOLS];
extern "C" DWORD g_auxiliarySymbolCount;

#ifdef FEATURE_PORTABLE_ENTRYPOINTS
extern "C" PCODE hlpFuncEntryPoints[CORINFO_HELP_COUNT];
#endif // FEATURE_PORTABLE_ENTRYPOINTS

#endif

#ifdef _MSC_VER
// GCC complains about duplicate "extern". And it is not needed for the GCC build
extern "C"
#endif
GARY_DECL(VMHELPDEF, hlpDynamicFuncTable, DYNAMIC_CORINFO_HELP_COUNT);

#define SetJitHelperFunction(ftnNum, pFunc) _SetJitHelperFunction(DYNAMIC_##ftnNum, (void*)(pFunc))
void    _SetJitHelperFunction(DynamicCorInfoHelpFunc ftnNum, void * pFunc);
void SetAuxiliarySymbol(void* pFunc, const char* name);

PCODE LoadDynamicJitHelper(DynamicCorInfoHelpFunc ftnNum);
bool HasILBasedDynamicJitHelper(DynamicCorInfoHelpFunc ftnNum);
MethodDesc* GetMethodDescForILBasedDynamicJitHelper(DynamicCorInfoHelpFunc ftnNum);
bool IndirectionAllowedForJitHelper(CorInfoHelpFunc ftnNum);

void *GenFastGetSharedStaticBase(bool bCheckCCtor);

#ifdef HAVE_GCCOVER
void SetupGcCoverage(NativeCodeVersion nativeCodeVersion, BYTE* nativeCode);
void SetupGcCoverageForNativeImage(Module* module);
BOOL OnGcCoverageInterrupt(PT_CONTEXT regs);
void DoGcStress (PT_CONTEXT regs, NativeCodeVersion nativeCodeVersion);
#endif //HAVE_GCCOVER

BOOL ObjIsInstanceOf(Object *pObject, TypeHandle toTypeHnd, BOOL throwCastException = FALSE);

class InlinedCallFrame;
EXTERN_C Thread * JIT_InitPInvokeFrame(InlinedCallFrame *pFrame);

#ifdef _DEBUG
extern LONG g_JitCount;
#endif

struct VirtualFunctionPointerArgs
{
    CORINFO_CLASS_HANDLE classHnd;
    CORINFO_METHOD_HANDLE methodHnd;
};

struct StaticFieldAddressArgs
{
    PCODE staticBaseHelper;
    TADDR arg0;
    SIZE_T offset;
};

struct GenericHandleArgs
{
    LPVOID signature;
    CORINFO_MODULE_HANDLE module;
    DWORD dictionaryIndexAndSlot;
};

CORJIT_FLAGS GetDebuggerCompileFlags(Module* pModule, CORJIT_FLAGS flags);

bool __stdcall TrackAllocationsEnabled();


extern Volatile<int64_t> g_cbILJitted;
extern Volatile<int64_t> g_cMethodsJitted;
extern Volatile<int64_t> g_c100nsTicksInJit;
extern thread_local int64_t t_cbILJittedForThread;
extern thread_local int64_t t_cMethodsJittedForThread;
extern thread_local int64_t t_c100nsTicksInJitForThread;

extern "C"
{
    FCDECL1(INT64, JitInfo_GetCompiledILBytes, FC_BOOL_ARG currentThread);
    FCDECL1(INT64, JitInfo_GetCompiledMethodCount, FC_BOOL_ARG currentThread);
    FCDECL1(INT64, JitInfo_GetCompilationTimeInTicks, FC_BOOL_ARG currentThread);
}

#endif // JITINTERFACE_H
