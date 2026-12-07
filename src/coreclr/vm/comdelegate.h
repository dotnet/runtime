// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//
// File: COMDelegate.h
//
// This module contains the native methods for the Delegate class.
//


#ifndef _COMDELEGATE_H_
#define _COMDELEGATE_H_

class ShuffleThunkCache;

#include "cgensys.h"
#include "dllimportcallback.h"
#include "stubcache.h"

VOID GenerateShuffleArray(MethodDesc* pInvoke, MethodDesc *pTargetMeth, struct ShuffleEntry * pShuffleEntryArray, size_t nEntries);

enum class ShuffleComputationType
{
    InstantiatingStub,
    DelegateShuffleThunk
};
BOOL GenerateShuffleArrayPortable(MethodDesc* pMethodSrc, MethodDesc *pMethodDst, SArray<ShuffleEntry> * pShuffleEntryArray, ShuffleComputationType shuffleType);

struct BindToMethodDetails
{
    BOOL selfReferentialTarget; // Whether the delegate's target object is the same as the first argument of the method to bind to. Only meaningful for open instance delegates.
    PCODE methodPtr;
    PCODE methodPtrAux;
    INT_PTR extraData;
    OBJECTHANDLE loaderAllocatorGCHandle; // The loader allocator needed if the delegate needs to keep it alive
};

// Data with which the Ctor*Indirect delegate constructors bind a delegate to its exact target. In shared
// generic code, a pointer to a cell for the exact target is obtained from a generic dictionary lookup
// (DelegateCtorSlot). Must match System.DelegateConstructionCell.
struct DelegateConstructionCell
{
    // Exact type to allocate; the JIT also uses this as the allocation handle.
    MethodTable* delegateType;
    // Entry point of the target method, as ldftn would produce it. The JIT may load the target method
    // pointer argument from here, so that it only needs one dictionary lookup.
    PCODE methodPtr;
    // Handle to the LoaderAllocator object that the delegate must keep alive, or NULL.
    OBJECTHANDLE loaderAllocatorHandle;
    // Exact metadata used by ldvirtftn. These fields are NULL for direct targets.
    MethodDesc* targetMethod;
    MethodTable* targetOwner;
};

// This class represents the native methods for the Delegate class
class COMDelegate
{
public:
    // One time init.
    static void Init();

    // Marshals a delegate to a unmanaged callback.
    static LPVOID ConvertToCallback(OBJECTREF pDelegate);

    // Marshals an unmanaged callback to Delegate
    static OBJECTREF ConvertToDelegate(LPVOID pCallback, MethodTable* pMT);

    static PCODE GetStubForILStub(EEImplMethodDesc* pDelegateMD, MethodDesc** ppStubMD, DWORD dwStubFlags);
    static MethodDesc* GetILStubMethodDesc(EEImplMethodDesc* pDelegateMD, DWORD dwStubFlags);

    static void ValidateDelegatePInvoke(MethodDesc* pMD);

    // Decides if pcls derives from Delegate.
    static BOOL IsDelegate(MethodTable *pMT);

    // Get the cpu stub for a delegate invoke.
    static PCODE GetInvokeMethodStub(EEImplMethodDesc* pMD);

    static MethodDesc* GetMethodDesc(OBJECTREF obj);
    static MethodDesc* GetMethodDescForOpenVirtualDelegate(DELEGATEREF delegate);

    static BOOL HasSingleTarget(DELEGATEREF delegate);

    // Throw if the method violates any usage restrictions
    // for UnmanagedCallersOnlyAttribute.
    static void ThrowIfInvalidUnmanagedCallersOnlyUsage(MethodDesc* pMD);

    static MethodDesc* FindDelegateInvokeMethod(MethodTable *pMT);
    static BOOL IsDelegateInvokeMethod(MethodDesc *pMD);

    static bool IsMethodDescCompatible(TypeHandle   thFirstArg,
                                       TypeHandle   thExactMethodType,
                                       MethodDesc  *pTargetMethod,
                                       TypeHandle   thDelegate,
                                       MethodDesc  *pInvokeMethod,
                                       int          flags,
                                       bool        *pfIsOpenDelegate);
    // Returns the constructor to use for a delegate of delegateType bound to pTargetMethod, or NULL to
    // use the slow path. If canUseLookup is true, the caller can pass a DelegateConstructionCell*
    // obtained from a DelegateCtorSlot runtime lookup as the last constructor argument; in that case
    // *pUseLookup is set when the returned constructor expects that cell.
    // targetDependsOnInstantiation indicates that pTargetMethod stands for a target that is only known
    // for the exact instantiation of shared generic code, even if pTargetMethod itself isn't shared
    // (e.g. a static virtual method resolved through a shared constraint type).
    static MethodDesc* GetDelegateCtor(TypeHandle delegateType, MethodDesc *pTargetMethod, DelegateCtorArgs *pCtorData,
                                       bool canUseLookup = false, bool* pUseLookup = NULL,
                                       bool targetDependsOnInstantiation = false);

    // Allocates a DelegateConstructionCell for the exact target pTargetMethod with entry point methodPtr.
    // pTargetMethod is NULL if the target couldn't be resolved exactly; pFallbackLoaderAllocator then
    // stands for the loader allocator that the delegate must keep alive.
    static DelegateConstructionCell* GetDelegateConstructionCell(MethodTable* pDelegateType, PCODE methodPtr, MethodDesc* pTargetMethod,
                                                                 MethodTable* pTargetOwner,
                                                                 LoaderAllocator* pFallbackLoaderAllocator,
                                                                 LoaderAllocator* pCellLoaderAllocator);

    static void BindToMethod(MethodTable* pDelegateMT,
                             MethodTable   *pTargetMT,
                             MethodDesc    *pTargetMethod,
                             MethodTable   *pExactMethodType,
                             BOOL           fIsOpenDelegate,
                             QCall::ObjectHandleOnStack targetParameter,
                             BindToMethodDetails *pBindToMethodDetails);
};

extern "C"
{
    // Get the invoke method for the delegate. Used to transition delegates to multicast delegates.
    FCDECL1(PCODE, Delegate_GetMulticastInvoke, MethodTable* pDelegateMT);
    FCDECL1(MethodDesc*, Delegate_GetInvokeMethod, MethodTable* pDelegateMT);
}

extern "C" void QCALLTYPE Delegate_Construct(MethodTable* pDelegateMT, MethodTable* pTargetMT, PCODE method, BindToMethodDetails *pBindToMethodDetails, QCallExceptionStatus* qcallError);

extern "C" PCODE QCALLTYPE Delegate_GetMulticastInvokeSlow(MethodTable* pDelegateMT, QCallExceptionStatus* qcallError);

extern "C" PCODE QCALLTYPE Delegate_AdjustTarget(MethodTable* pMTTarg, PCODE method, QCallExceptionStatus* qcallError);

extern "C" void QCALLTYPE Delegate_InitializeVirtualCallStub(QCall::ObjectHandleOnStack d, PCODE method, QCallExceptionStatus* qcallError);

// These flags effect the way BindToMethodInfo and BindToMethodName are allowed to bind a delegate to a target method. Their
// values must be kept in sync with the definition in bcl\system\delegate.cs.
enum DelegateBindingFlags
{
    DBF_StaticMethodOnly    =   0x00000001, // Can only bind to static target methods
    DBF_InstanceMethodOnly  =   0x00000002, // Can only bind to instance (including virtual) methods
    DBF_OpenDelegateOnly    =   0x00000004, // Only allow the creation of delegates open over the 1st argument
    DBF_ClosedDelegateOnly  =   0x00000008, // Only allow the creation of delegates closed over the 1st argument
    DBF_NeverCloseOverNull  =   0x00000010, // A null target will never been considered as a possible null 1st argument
    DBF_CaselessMatching    =   0x00000020, // Use case insensitive lookup for methods matched by name
    DBF_RelaxedSignature    =   0x00000040, // Allow relaxed signature matching (co/contra variance)
};

extern "C" BOOL QCALLTYPE Delegate_BindToMethodName(MethodTable* pDelegateMT, MethodTable *pTargetMT,
    QCall::TypeHandle pMethodType, LPCUTF8 pszMethodName, DelegateBindingFlags flags, QCall::ObjectHandleOnStack targetParameter, BindToMethodDetails *pBindToMethodDetails,
    QCallExceptionStatus* qcallError);

extern "C" BOOL QCALLTYPE Delegate_BindToMethodInfo(MethodTable* pDelegateMT, MethodTable *pTargetMT,
    MethodDesc * method, QCall::TypeHandle pMethodType, DelegateBindingFlags flags, QCall::ObjectHandleOnStack targetParameter, BindToMethodDetails *pBindToMethodDetails,
    QCallExceptionStatus* qcallError);

extern "C" void QCALLTYPE Delegate_CreateMethodInfo(MethodDesc* methodDesc, QCall::ObjectHandleOnStack retMethodInfo, QCallExceptionStatus* qcallError);

extern "C" MethodDesc* QCALLTYPE Delegate_GetMethodDesc(QCall::ObjectHandleOnStack instance, QCallExceptionStatus* qcallError);

void DistributeEvent(OBJECTREF *pDelegate,
                     OBJECTREF *pDomain);

// Want no unused bits in ShuffleEntry since unused bits can make
// equivalent ShuffleEntry arrays look unequivalent and deoptimize our
// hashing.
#include <pshpack1.h>

// To handle a call to a static delegate, we create an array of ShuffleEntry
// structures. Each entry instructs the shuffler to move a chunk of bytes.
// The size of the chunk is StackElemSize (typically a DWORD): long arguments
// have to be expressed as multiple ShuffleEntry's.
//
// The ShuffleEntry array serves two purposes:
//
//  1. A platform-independent blueprint for creating the platform-specific
//     shuffle thunk.
//  2. A hash key for finding the shared shuffle thunk for a particular
//     signature.
struct ShuffleEntry
{
    // Offset masks and special value
    enum {
        REGMASK      = 0x8000, // Register offset bit
        FPREGMASK    = 0x4000, // Floating point register bit
        FPSINGLEMASK = 0x2000, // Single precising floating point register
        OFSMASK      = 0x7fff, // Mask to get stack offset
        OFSREGMASK   = 0x1fff, // Mask to get register index
        SENTINEL     = 0xffff, // Indicates end of shuffle array
        HELPERREG    = 0xcfff, // Use a helper register as source or destination (used to handle cycles in the shuffling)
    };

    UINT16    srcofs;

    union {
        UINT16    dstofs;           //if srcofs != SENTINEL
        UINT16    stacksizedelta;   //if srcofs == SENTINEL, difference in stack size between virtual and static sigs
    };
};


#include <poppack.h>

#ifndef FEATURE_PORTABLE_ENTRYPOINTS
class ShuffleThunkCache : public StubCacheBase
{
public:
    ShuffleThunkCache(LoaderAllocator* pLoaderAllocator) : StubCacheBase(pLoaderAllocator)
    {
    }
private:
    virtual StubCodeBlockKind CompileStub(const BYTE *pRawStub,
                                          StubLinker *pstublinker)
    {
        STANDARD_VM_CONTRACT;

        ((CPUSTUBLINKER*)pstublinker)->EmitShuffleThunk((ShuffleEntry*)pRawStub);
        return STUB_CODE_BLOCK_SHUFFLE_THUNK;
    }

    //---------------------------------------------------------
    // Tells the StubCacheBase the length of a ShuffleEntryArray.
    //---------------------------------------------------------
    virtual UINT Length(const BYTE *pRawStub)
    {
        LIMITED_METHOD_CONTRACT;
        ShuffleEntry *pse = (ShuffleEntry*)pRawStub;
        while (pse->srcofs != ShuffleEntry::SENTINEL)
        {
            pse++;
        }
        return sizeof(ShuffleEntry) * (UINT)(1 + (pse - (ShuffleEntry*)pRawStub));
    }
};
#endif // !FEATURE_PORTABLE_ENTRYPOINTS

#endif  // _COMDELEGATE_H_
