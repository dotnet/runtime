// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
//

#ifdef FEATURE_PORTABLE_ENTRYPOINTS

#include "common.h"
#include "precode_portable.hpp"

#ifdef HOST_64BIT
#define CANARY_VALUE 0x1234567812345678
#else // HOST_64BIT
#define CANARY_VALUE 0x12345678
#endif // HOST_64BIT

bool PortableEntryPoint::HasNativeEntryPoint(PCODE addr)
{
    LIMITED_METHOD_CONTRACT;
    PortableEntryPoint* portableEntryPoint = ToPortableEntryPoint(addr);
    return portableEntryPoint->HasNativeCode() && !portableEntryPoint->PrefersInterpreterEntryPoint();
}

bool PortableEntryPoint::HasInterpreterData(PCODE addr)
{
    LIMITED_METHOD_CONTRACT;
    PortableEntryPoint* portableEntryPoint = ToPortableEntryPoint(addr);
    return portableEntryPoint->HasInterpreterCode();
}

void* PortableEntryPoint::GetActualCode(PCODE addr)
{
    LIMITED_METHOD_CONTRACT;

    PortableEntryPoint* portableEntryPoint = ToPortableEntryPoint(addr);
    _ASSERTE_ALL_BUILDS(portableEntryPoint->HasNativeCode());
    return portableEntryPoint->_pActualCode;
}

void PortableEntryPoint::SetActualCode(PCODE addr, void* actualCode)
{
    LIMITED_METHOD_CONTRACT;

    PortableEntryPoint* portableEntryPoint = ToPortableEntryPoint(addr);
    _ASSERTE_ALL_BUILDS(actualCode != NULL);

    // This is a lock free write. The existing value can either be NULL, already set to the same value,
    // or still be an interpreter-preferred temporary/native placeholder while PrefersInterpreterEntryPoint() is set.
    _ASSERTE(!portableEntryPoint->HasNativeCode() || portableEntryPoint->_pActualCode == actualCode || portableEntryPoint->PrefersInterpreterEntryPoint());

    portableEntryPoint->_pActualCode = actualCode;

    if (portableEntryPoint->PrefersInterpreterEntryPoint())
    {
        // We can "upgrade" a portable entrypoint from the interpreter entry point to the actual code. If we do so
        // we need to clear the PrefersInterpreterEntryPoint flag to allow future callers to use the actual code.
        portableEntryPoint->ClearPrefersInterpreterEntryPoint();
    }
}

MethodDesc* PortableEntryPoint::GetMethodDesc(PCODE addr)
{
    STANDARD_VM_CONTRACT;

    PortableEntryPoint* portableEntryPoint = ToPortableEntryPoint(addr);
    _ASSERTE(portableEntryPoint->_pMD != nullptr);
    return portableEntryPoint->_pMD;
}

void* PortableEntryPoint::GetInterpreterData(PCODE addr)
{
    STANDARD_VM_CONTRACT;

    PortableEntryPoint* portableEntryPoint = ToPortableEntryPoint(addr);
    _ASSERTE(portableEntryPoint->HasInterpreterCode());
    return portableEntryPoint->_pInterpreterData;
}

void* PortableEntryPoint::SetInterpreterDataInterlocked(PCODE addr, void* interpreterData)
{
    STANDARD_VM_CONTRACT;

    PortableEntryPoint* portableEntryPoint = ToPortableEntryPoint(addr);
    _ASSERTE(interpreterData != nullptr);
    void* publishedData = InterlockedCompareExchangeT(&portableEntryPoint->_pInterpreterData, interpreterData, nullptr);
    return publishedData != nullptr ? publishedData : interpreterData;
}

bool PortableEntryPoint::PrefersInterpreterEntryPoint(PCODE addr)
{
    LIMITED_METHOD_CONTRACT;
    PortableEntryPoint* portableEntryPoint = ToPortableEntryPoint(addr);
    return portableEntryPoint->PrefersInterpreterEntryPoint();
}

void PortableEntryPoint::ClearInterpreterData(PCODE addr)
{
    LIMITED_METHOD_CONTRACT;
    PortableEntryPoint* entryPoint = ToPortableEntryPoint(addr);
    _ASSERTE(HasNativeEntryPoint(addr));
    // Suspended interpreter frames own their bytecode independently of this dispatch pointer.
    entryPoint->_pInterpreterData = nullptr;
}

#ifdef _DEBUG
bool PortableEntryPoint::IsValid() const
{
    LIMITED_METHOD_CONTRACT;
    return _canary == CANARY_VALUE;
}
#endif // _DEBUG

PortableEntryPoint* PortableEntryPoint::ToPortableEntryPoint(PCODE addr)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(addr != NULL);

    PortableEntryPoint* portableEntryPoint = (PortableEntryPoint*)PCODEToPINSTR(addr);
    _ASSERTE(portableEntryPoint->IsValid());
    return portableEntryPoint;
}

void PortableEntryPoint::Init(MethodDesc* pMD)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(pMD != NULL);
    _pActualCode = NULL;
    _pMD = pMD;
    _pInterpreterData = NULL;
    _flags = kPrefersInterpreterEntryPoint;
    INDEBUG(_canary = CANARY_VALUE);
}

void PortableEntryPoint::Init(void* nativeEntryPoint)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(nativeEntryPoint != NULL);
    _pActualCode = nativeEntryPoint;
    _pMD = NULL;
    _pInterpreterData = NULL;
    _flags = kNone;
    INDEBUG(_canary = CANARY_VALUE);
}

void PortableEntryPoint::Init_WithInterpreterThunk(void* nativeEntryPoint, MethodDesc* pMD)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(pMD != NULL);
    _pActualCode = nativeEntryPoint;
    _pMD = pMD;
    _pInterpreterData = NULL;
    _flags = kPrefersInterpreterEntryPoint;
    INDEBUG(_canary = CANARY_VALUE);
}

void PortableEntryPoint::Init_WithNativeCode(void* nativeEntryPoint, MethodDesc* pMD)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(pMD != NULL);
    _pActualCode = nativeEntryPoint;
    _pMD = pMD;
    _pInterpreterData = NULL;
    _flags = kNone;
    INDEBUG(_canary = CANARY_VALUE);
}

namespace
{
    bool HasFlags(Volatile<int32_t>& flags, int32_t flagMask)
    {
        LIMITED_METHOD_CONTRACT;
        return (flags.Load() & flagMask) == flagMask;
    }

    void SetFlags(Volatile<int32_t>& flags, int32_t flagMask)
    {
        LIMITED_METHOD_CONTRACT;
        ::InterlockedOr(flags.GetPointer(), flagMask);
    }
}

// Forward declaration
void* GetUnmanagedCallersOnlyThunk(MethodDesc* pMD);

bool PortableEntryPoint::EnsureCodeForUnmanagedCallersOnly()
{
    STANDARD_VM_CONTRACT;

    _ASSERTE(IsValid());

    if (HasFlags(_flags, kUnmanagedCallersOnly_Checked | kUnmanagedCallersOnly_Has))
        return true;

    if (HasFlags(_flags, kUnmanagedCallersOnly_Checked))
        return false;

    // First time check, do the full check
    if (_pMD == nullptr || !_pMD->HasUnmanagedCallersOnlyAttribute())
    {
        SetFlags(_flags, kUnmanagedCallersOnly_Checked);
        return false;
    }

    _pActualCode = GetUnmanagedCallersOnlyThunk(_pMD);
    SetFlags(_flags, kUnmanagedCallersOnly_Checked | kUnmanagedCallersOnly_Has);

    return true;
}

InterleavedLoaderHeapConfig s_stubPrecodeHeapConfig;

Precode* Precode::Allocate(PrecodeType t, MethodDesc* pMD,
    LoaderAllocator *pLoaderAllocator, AllocMemTracker *pamTracker)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(!"Precode::Allocate is not supported with Portable EntryPoints");
    return NULL;
}

PrecodeType Precode::GetType()
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(!"Precode::GetType is not supported with Portable EntryPoints");
    return (PrecodeType)0;
}

MethodDesc* Precode::GetMethodDesc(BOOL fSpeculative)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(!"Precode::GetMethodDesc is not supported with Portable EntryPoints");
    return NULL;
}

PCODE Precode::GetEntryPoint()
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(!"Precode::GetEntryPoint is not supported with Portable EntryPoints");
    return (PCODE)NULL;
}

void Precode::ResetTargetInterlocked()
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(!"Precode::ResetTargetInterlocked is not supported with Portable EntryPoints");
}

BOOL Precode::SetTargetInterlocked(PCODE target, BOOL fOnlyRedirectFromPrestub)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(!"Precode::SetTargetInterlocked is not supported with Portable EntryPoints");
    return FALSE;
}

void FlushCacheForDynamicMappedStub(void* code, SIZE_T size)
{
    LIMITED_METHOD_CONTRACT;
    _ASSERTE(!"FlushCacheForDynamicMappedStub is not supported with Portable EntryPoints");
}

BOOL DoesSlotCallPrestub(PCODE pCode)
{
    LIMITED_METHOD_CONTRACT;
#ifdef TARGET_WASMARCH
    /* On WASM slots never directly call the prestub. Instead we have the R2R to interpreter thunks
       which serve as the PreStub, but the characteristics are slightly different, and it appears this
       isn't necessary. */
    return FALSE;
#else
    _ASSERTE(!"DoesSlotCallPrestub is not yet implemented for non-WASM portable entrypoints");
    return FALSE;
#endif
}

#endif // FEATURE_PORTABLE_ENTRYPOINTS
