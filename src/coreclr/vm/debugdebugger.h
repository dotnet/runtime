// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*============================================================
**
** Header: DebugDebugger.h
**
** Purpose: Native methods on System.Debug.Debugger
**
===========================================================*/

#ifndef __DEBUG_DEBUGGER_h__
#define __DEBUG_DEBUGGER_h__
#include <object.h>
#include <sarray.h>

extern "C" void QCALLTYPE DebugDebugger_Break(QCallExceptionStatus* qcallError);
extern "C" BOOL QCALLTYPE DebugDebugger_Launch();
extern "C" void QCALLTYPE DebugDebugger_Log(INT32 Level, PCWSTR pwzModule, PCWSTR pwzMessage);
extern "C" void QCALLTYPE DebugDebugger_CustomNotification(QCall::ObjectHandleOnStack data, QCallExceptionStatus* qcallError);
extern "C" BOOL QCALLTYPE DebugDebugger_IsLoggingHelper();
extern "C" BOOL QCALLTYPE DebugDebugger_IsManagedDebuggerAttached();

#ifdef DEBUGGING_SUPPORTED
class DebuggerEval;
class ExternalMemoryHandle;
struct DebuggerFuncEvalArgument;

HRESULT ValidateObject(Object* objPtr);

// Values must match DebuggerIPCE_FuncEvalType (DB_IPCE_FET_*) and
// Debugger.FunctionEvaluation.EvaluationKind in CoreLib.
enum class DebuggerFuncEvalKind : UINT32
{
    Normal,
    NewObject,
    NewObjectNoConstructor,
    NewString,
    NewArray,
};

struct DebuggerFuncEvalCapturedArgument
{
#if BIGENDIAN
    SIZE_T high;
    SIZE_T low;
#else
    SIZE_T low;
    SIZE_T high;
#endif

    BYTE* GetAddress(UINT32 size)
    {
        LIMITED_METHOD_CONTRACT;
        _ASSERTE(size <= sizeof(*this));
        BYTE* address = reinterpret_cast<BYTE*>(this);
#if BIGENDIAN
        address += sizeof(*this) - size;
#endif
        return address;
    }
};

struct DebuggerFuncEvalContext
{
    DebuggerEval* pEval;
    DebuggerFuncEvalArgument* pArguments;
    void** pInteriors;
    void** pHomes;
    DebuggerFuncEvalCapturedArgument* pCapturedArguments;
    ExternalMemoryHandle* pTemporaryResult;
    void** pResultByRefs;
    void* pResultData;
    void* resultHandle;
    Assembly* pAssembly;
    BYTE* pTypeArguments;
    void* pEvaluationData;
    SIZE_T stringSize;
    SIZE_T arrayRank;
    UINT32 argumentCount;
    UINT32 parameterCount;
    UINT32 flags;
    mdToken memberToken;
    uint32_t genericArgsCount;
    uint32_t genericArgsNodeCount;
    DebuggerFuncEvalKind kind;
};

enum DebuggerFuncEvalFlags
{
    FuncEvalNewObject = 1,
    FuncEvalExternalResult = 2,
    FuncEvalValueTypeResult = 4,
};

struct DebuggerFuncEvalArgument
{
    BYTE* pLiteral;
    BYTE* pTypeData;
    UINT32 elementType;
    UINT32 flags;
    UINT32 typeNodeCount;
};

enum DebuggerFuncEvalArgumentFlags
{
    FuncEvalLiteral = 1,
    FuncEvalHandle = 2,
    FuncEvalMemory = 4,
    FuncEvalRegister = 8,
};

extern "C" void QCALLTYPE DebugDebugger_PrepareFuncEvalResult(
    DebuggerFuncEvalContext* pContext, QCall::TypeHandle resultType,
    QCallExceptionStatus* qcallError);
extern "C" BOOL QCALLTYPE DebugDebugger_ReadFuncEvalPrimitiveRegister(
    DebuggerFuncEvalContext* pContext, UINT32 index, UINT64* pValue);
extern "C" void QCALLTYPE DebugDebugger_WriteFuncEvalObjectRegister(
    DebuggerFuncEvalContext* pContext, UINT32 index, QCall::ObjectHandleOnStack value,
    QCallExceptionStatus* qcallError);
extern "C" void QCALLTYPE DebugDebugger_WriteFuncEvalRegister(
    DebuggerFuncEvalContext* pContext, UINT32 index, void* pValue, UINT32 size,
    QCallExceptionStatus* qcallError);
#endif // DEBUGGING_SUPPORTED

class StackFrameHelper : public Object
{
    // READ ME:
    // Modifying the order or fields of this object may require other changes to the
    // classlib definition of the StackFrameHelper class.
public:
    I4ARRAYREF rgiOffset;
    I4ARRAYREF rgiILOffset;
    PTRARRAYREF dynamicMethods;
    BASEARRAYREF rgMethodHandle;
    PTRARRAYREF rgAssemblyPath;
    PTRARRAYREF rgAssembly;
    BASEARRAYREF rgLoadedPeAddress;
    I4ARRAYREF rgiLoadedPeSize;
    BOOLARRAYREF rgiIsFileLayout;
    BASEARRAYREF rgInMemoryPdbAddress;
    I4ARRAYREF rgiInMemoryPdbSize;
    // if rgiMethodToken[i] == 0, then don't attempt to get the portable PDB source/info
    I4ARRAYREF rgiMethodToken;
    PTRARRAYREF rgFilename;
    I4ARRAYREF rgiLineNumber;
    I4ARRAYREF rgiColumnNumber;

    BOOLARRAYREF rgiLastFrameFromForeignExceptionStackTrace;

    int iFrameCount;

protected:
    StackFrameHelper() {}
    ~StackFrameHelper() {}

public:
    void SetFrameCount(int iCount)
    {
        iFrameCount = iCount;
    }

    int  GetFrameCount(void)
    {
        return iFrameCount;
    }

};

#ifdef USE_CHECKED_OBJECTREFS
typedef REF <StackFrameHelper> STACKFRAMEHELPERREF;
#else
typedef StackFrameHelper* STACKFRAMEHELPERREF;
#endif

// Validate that the IL offsets in the method returned by WalkILOffsets matches that as reported by the debugger.
void ValidateILOffsets(MethodDesc *pFunc, uint8_t* ipColdStart, size_t coldLen, uint8_t* ipHotStart, size_t hotLen);

class DebugStackTrace
{
public:
    struct Element {
        DWORD dwOffset;     // native offset
        DWORD dwILOffset;
        MethodDesc *pFunc;
        PCODE ip;
        INT flags;          // StackStackElementFlags

        // Initialization done under TSL.
        // This is used when first collecting the stack frame data.
        void InitPass1(
            DWORD dwNativeOffset,
            MethodDesc *pFunc,
            PCODE ip,
            INT flags       // StackStackElementFlags
        );

        // Initialization done outside the TSL.
        // This will init the dwILOffset field (and potentially anything else
        // that can't be done under the TSL).
        void InitPass2();
    };

public:

    struct ResumeData
    {
        MethodDesc *pResumeMd; // method desc of the resume method
        PCODE pResumeIp; // IP at which we will resume
    };
    struct GetStackFramesData
    {
        INT32   NumFramesRequested;
        INT32   cElementsAllocated;
        INT32   cElements;
        Element* pElements;
        THREADBASEREF   TargetThread;
        AppDomain *pDomain;
        BOOL fDoWeHaveAnyFramesFromForeignStackTrace;
        BOOL fAsyncFramesPresent; // True if async frames were present in the stack
        DWORD hideAsyncDispatchMode; // 0 = show all above dispatch boundary (with stitching), 1 = hide non-async, 2 = truncate trailing, 3 = physical only (no stitching)
        SArray<ResumeData> continuationResumeList; // Used to capture runtime async continuations

        GetStackFramesData()
            : NumFramesRequested (0)
            , cElementsAllocated(0)
            , cElements(0)
            , pElements(NULL)
            , TargetThread((THREADBASEREF)(TADDR)NULL)
            , fDoWeHaveAnyFramesFromForeignStackTrace(FALSE)
            , fAsyncFramesPresent(FALSE)
            , hideAsyncDispatchMode(0)
        {
            LIMITED_METHOD_CONTRACT;
        }

        ~GetStackFramesData()
        {
            delete [] pElements;
        }
    };

    static void GetStackFramesFromException(OBJECTREF * e, GetStackFramesData *pData, PTRARRAYREF * pDynamicMethodArray = NULL);
    static bool ExtractContinuationData(SArray<ResumeData>* pContinuationResumeList);
};

extern "C" void QCALLTYPE StackTrace_GetStackFrames(
    QCall::ObjectHandleOnStack stackFrameHelper,
    BOOL fNeedFileInfo,
    QCall::ObjectHandleOnStack exception,
    QCallExceptionStatus* qcallError);

extern "C" void QCALLTYPE AsyncHelpers_AddContinuationToEx(
    void* diagnosticIP,
    QCall::ObjectHandleOnStack exception,
    QCallExceptionStatus* qcallError);

extern "C" MethodDesc* QCALLTYPE StackFrame_GetMethodDescFromNativeIP(LPVOID ip, QCallExceptionStatus* qcallError);


class ILToNativeMapArrays
{
private:
    // This is the limit on how big the il-to-native map can get, as measured by number
    // of entries in each parallel array (IL offset array and native offset array).
    // The logic is used to by tracing to ensure that the size of the event does not exceed the Windows event size limit.
    uint32_t m_cMapEntriesMax;
    bool m_fHasLastMapping = false;
    bool m_fNextReplacesLast = false;
    int callInstrSequence = 0;
    InlineSArray<uint32_t, 128> m_rguiNativeOffset;
    InlineSArray<uint32_t, 128> m_rguiILOffset;

    static int32_t CompareILOffsets(uint32_t ilOffsetA, uint32_t ilOffsetB);
    static bool CompareLessOffsets(uint32_t ilOffsetA, uint32_t nativeOffsetA, uint32_t ilOffsetB, uint32_t nativeOffsetB);
    static bool CompareGreaterOffsets(uint32_t ilOffsetA, uint32_t nativeOffsetA, uint32_t ilOffsetB, uint32_t nativeOffsetB);
    static void Swap(uint32_t* rguiNativeOffset, uint32_t *rguiILOffset, int32_t i, int32_t j);
    static void Copy(uint32_t* rguiNativeOffset, uint32_t *rguiILOffset, int32_t i, int32_t j);
    static int32_t Partition(uint32_t* rguiNativeOffset, uint32_t *rguiILOffset, int32_t low, int32_t high);
    static void QuickSort(uint32_t* rguiNativeOffset, uint32_t *rguiILOffset, int32_t low, int32_t high, int32_t stackDepth = 0);

    void Sort()
    {
        LIMITED_METHOD_CONTRACT;

        if (m_rguiNativeOffset.GetCount() > 1)
        {
            // Sort the arrays in place.
            QuickSort(m_rguiNativeOffset.GetElements(), m_rguiILOffset.GetElements(), 0, m_rguiNativeOffset.GetCount() - 1);
        }
    }

public:

    ILToNativeMapArrays(uint32_t cMapEntriesMax)
        : m_cMapEntriesMax(cMapEntriesMax)
    {
        LIMITED_METHOD_CONTRACT;
    }

    void GetArrays(uint32_t *pcMap, uint32_t **prguiNativeOffset, uint32_t **prguiILOffset)
    {
        LIMITED_METHOD_CONTRACT;
        Sort();
        if (m_rguiNativeOffset.GetCount() > 0)
        {
            static_assert(sizeof(uint32_t) == sizeof(COUNT_T));
            if (m_rguiNativeOffset.GetCount() > m_cMapEntriesMax)
            {
                // If the number of entries exceeds the maximum, we cap it to the maximum.
                // This is to ensure that we do not exceed the Windows event size limit.
                // Note that this is a rare case, as the JIT should not produce more than
                // m_cMapEntriesMax entries in a method in common scenarios, unless code is
                // extremely large
                *pcMap = m_cMapEntriesMax;
            }
            else
            {
                *pcMap = m_rguiNativeOffset.GetCount();
            }
            *prguiNativeOffset = m_rguiNativeOffset.GetElements();
            *prguiILOffset = m_rguiILOffset.GetElements();
        }
        else
        {
            *pcMap = 0;
            *prguiNativeOffset = NULL;
            *prguiILOffset = NULL;
        }
    }

    void AddEntry(ICorDebugInfo::OffsetMapping *pOffsetMapping);
};


size_t ComputeILOffsetArrays(ICorDebugInfo::OffsetMapping *pOffsetMapping, void *pContext);

#endif  // __DEBUG_DEBUGGER_h__
