// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// ===========================================================================
// File: ReadyToRunInfo.cpp
//
// Runtime support for Ready to Run
// ===========================================================================

#include "common.h"
#include <minipal/thread.h>

#include "dbginterface.h"
#include "versionresilienthashcode.h"
#include "typehashingalgorithms.h"
#include "method.hpp"
#include "wellknownattributes.h"
#include "nativeimage.h"
#include "dn-stdio.h"
#include "ilstubcache.h"
#include "sigbuilder.h"

#include "perfmap.h"

#if defined(TARGET_BROWSER) && !defined(FEATURE_MULTITHREADING)
static bool s_deferredR2RPending = false;
static bool s_deferredR2RConfigured = false;
static Module* s_deferredR2ROwnerModule = nullptr;
static uint32_t s_deferredR2RReady = 0;
static uint32_t s_deferredR2RAttempts = 0;
static uint32_t s_deferredR2RPublished = 0;
static uint32_t s_deferredR2RInterpreterOnly = 0;
static uint32_t s_deferredR2RInterpreterSuspensions = 0;

struct DeferredR2RAlias
{
    MethodDesc* Alias;
    MethodDesc* Target;
};

// These dispatch records cache another method's bytecode and must follow its publication.
static SArray<DeferredR2RAlias> s_deferredR2RAliases;

void ReadyToRunInfo::SetDeferredR2R(bool pending)
{
    LIMITED_METHOD_CONTRACT;
    s_deferredR2RPending = pending;
    s_deferredR2RConfigured |= pending;
}

void ReadyToRunInfo::CompleteDeferredR2RAttachment()
{
    STANDARD_VM_CONTRACT;
    if (s_deferredR2ROwnerModule == nullptr || !s_deferredR2ROwnerModule->IsReadyToRun())
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
    VolatileStore(&s_deferredR2RReady, 1u);
}

bool ReadyToRunInfo::IsDeferredR2RConfigured()
{
    LIMITED_METHOD_CONTRACT;
    return s_deferredR2RConfigured;
}

void ReadyToRunInfo::RegisterDeferredR2RAlias(MethodDesc* alias, MethodDesc* target)
{
    STANDARD_VM_CONTRACT;
    if (s_deferredR2RConfigured && alias != target &&
        !alias->IsCollectible() && !target->IsCollectible() &&
        !alias->IsDynamicMethod() && !target->IsDynamicMethod())
        s_deferredR2RAliases.Append({alias, target});
}

void ReadyToRunInfo::RecordDeferredR2RActivation(MethodDesc* method, bool published)
{
    STANDARD_VM_CONTRACT;
    if (!s_deferredR2RConfigured)
        return;

    s_deferredR2RAttempts++;
    if (published)
        s_deferredR2RPublished++;
    else
        s_deferredR2RInterpreterOnly++;

    for (COUNT_T i = 0; i < s_deferredR2RAliases.GetCount();)
    {
        DeferredR2RAlias alias = s_deferredR2RAliases[i];
        if (alias.Target != method)
        {
            i++;
            continue;
        }
        if (published)
        {
            PCODE entryPoint = alias.Alias->GetPortableEntryPoint();
            PortableEntryPoint::SetActualCode(entryPoint, PortableEntryPoint::GetActualCode(method->GetPortableEntryPoint()));
            alias.Alias->PoisonInterpreterCode();
            PortableEntryPoint::ClearInterpreterData(entryPoint);
        }
        COUNT_T last = s_deferredR2RAliases.GetCount() - 1;
        s_deferredR2RAliases[i] = s_deferredR2RAliases[last];
        s_deferredR2RAliases.SetCount(last);
    }
}

void ReadyToRunInfo::RecordDeferredR2RInterpreterSuspension()
{
    LIMITED_METHOD_CONTRACT;
    if (s_deferredR2RConfigured && VolatileLoad(&s_deferredR2RReady) == 0)
        s_deferredR2RInterpreterSuspensions++;
}

void ReadyToRunInfo::GetDeferredR2RStats(uint32_t* result)
{
    LIMITED_METHOD_CONTRACT;
    result[0] = s_deferredR2RAttempts;
    result[1] = s_deferredR2RPublished;
    result[2] = s_deferredR2RInterpreterOnly;
    result[3] = s_deferredR2RInterpreterSuspensions;
}
#endif // TARGET_BROWSER && !FEATURE_MULTITHREADING

#ifndef DACCESS_COMPILE
extern "C" PCODE g_pMethodWithSlotAndModule;
extern "C" PCODE g_pClassWithSlotAndModule;

PCODE g_pMethodWithSlotAndModule = (PCODE)NULL;
PCODE g_pClassWithSlotAndModule = (PCODE)NULL;

PCODE DynamicHelpers::GetDictionaryLookupHelper(CorInfoHelpFunc jitHelper)
{
    _ASSERTE(jitHelper == CORINFO_HELP_RUNTIMEHANDLE_METHOD || jitHelper == CORINFO_HELP_RUNTIMEHANDLE_CLASS);
    if (jitHelper == CORINFO_HELP_RUNTIMEHANDLE_METHOD)
    {
        PCODE pFunc = VolatileLoadWithoutBarrier(&g_pMethodWithSlotAndModule);
        if (pFunc == (PCODE)NULL)
        {
            pFunc = CoreLibBinder::GetMethod(METHOD__GENERICSHELPERS__METHODWITHSLOTANDMODULE)->GetMultiCallableAddrOfCode();
            VolatileStore(&g_pMethodWithSlotAndModule, pFunc);
        }

        return pFunc;
    }
    else
    {
        PCODE pFunc = VolatileLoadWithoutBarrier(&g_pClassWithSlotAndModule);
        if (pFunc == (PCODE)NULL)
        {
            pFunc = CoreLibBinder::GetMethod(METHOD__GENERICSHELPERS__CLASSWITHSLOTANDMODULE)->GetMultiCallableAddrOfCode();
            VolatileStore(&g_pClassWithSlotAndModule, pFunc);
        }

        return pFunc;
    }
}
#endif // DACCESS_COMPILE

using namespace NativeFormat;

ReadyToRunCoreInfo::ReadyToRunCoreInfo()
    : m_fForbidLoadILBodyFixups(false)
{
}

ReadyToRunCoreInfo::ReadyToRunCoreInfo(ReadyToRunLoadedImage* pLayout, READYTORUN_CORE_HEADER *pCoreHeader)
    : m_pLayout(pLayout), m_pCoreHeader(pCoreHeader), m_fForbidLoadILBodyFixups(false)
{
}

IMAGE_DATA_DIRECTORY * ReadyToRunCoreInfo::FindSection(ReadyToRunSectionType type) const
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        NOTHROW;
        SUPPORTS_DAC;
    }
    CONTRACTL_END;

    PTR_READYTORUN_SECTION pSections = dac_cast<PTR_READYTORUN_SECTION>(dac_cast<TADDR>(m_pCoreHeader) + sizeof(READYTORUN_CORE_HEADER));
    for (DWORD i = 0; i < m_pCoreHeader->NumberOfSections; i++)
    {
        // Verify that section types are sorted
        _ASSERTE(i == 0 || (pSections[i-1].Type < pSections[i].Type));

        READYTORUN_SECTION * pSection = pSections + i;
        if (pSection->Type == type)
            return &pSection->Section;
    }
    return NULL;
}

PTR_MethodDesc ReadyToRunInfo::GetMethodDescForEntryPoint(PCODE entryPoint)
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        NOTHROW;
        SUPPORTS_DAC;
    }
    CONTRACTL_END;

    return m_pCompositeInfo->GetMethodDescForEntryPointInNativeImage(entryPoint);
}

BOOL ReadyToRunInfo::HasHashtableOfTypes()
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        NOTHROW;
        SUPPORTS_DAC;
    }
    CONTRACTL_END;

    return !m_availableTypesHashtable.IsNull();
}

BOOL ReadyToRunInfo::TryLookupTypeTokenFromName(const NameHandle *pName, mdToken * pFoundTypeToken)
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        NOTHROW;
        SUPPORTS_DAC;
        PRECONDITION(!m_availableTypesHashtable.IsNull());
    }
    CONTRACTL_END;

    if (m_availableTypesHashtable.IsNull())
        return FALSE;

    LPCUTF8 pszName = NULL;
    LPCUTF8 pszNameSpace = NULL;

    //
    // Compute the hashcode of the type (hashcode based on type name and namespace name)
    //
    int dwHashCode = 0;

    _ASSERTE(pName->GetName() != NULL);
    _ASSERTE(pName->GetNameSpace() != NULL);

    if (pName->GetTypeToken() == mdtBaseType || pName->GetTypeModule() == NULL)
    {
        // Name-based lookups (ex: Type.GetType()).

        pszName = pName->GetName();
        pszNameSpace = pName->GetNameSpace();

        _ASSERT(pszNameSpace != NULL);
        dwHashCode ^= ComputeNameHashCode(pszNameSpace, pszName);

        // Bucket is not 'null' for a nested type, and it will have information about the nested type's encloser
        if (!pName->GetBucket().IsNull())
        {
            // Must be a token based bucket that we found earlier in the R2R types hashtable
            _ASSERT(pName->GetBucket().GetEntryType() == HashedTypeEntry::IsHashedTokenEntry);

            const HashedTypeEntry::TokenTypeEntry& tokenBasedEncloser = pName->GetBucket().GetTokenBasedEntryValue();

            // Token must be a typedef token that we previously resolved (we shouldn't get here with an exported type token)
            _ASSERT(TypeFromToken(tokenBasedEncloser.m_TypeToken) == mdtTypeDef);

            int dwCurrentHashCode;
            mdToken mdCurrentTypeToken = tokenBasedEncloser.m_TypeToken;
            if (!GetVersionResilientTypeHashCode(tokenBasedEncloser.m_pModule->GetMDImport(), mdCurrentTypeToken, &dwCurrentHashCode))
                return FALSE;
            dwHashCode ^= dwCurrentHashCode;
        }
    }
    else
    {
        // Token based lookups (ex: tokens from IL code)

        if (!GetVersionResilientTypeHashCode(pName->GetTypeModule()->GetMDImport(), pName->GetTypeToken(), &dwHashCode))
            return FALSE;
    }


    //
    // Lookup the type in the native hashtable using the computed token
    //
    {
        NativeHashtable::Enumerator lookup = m_availableTypesHashtable.Lookup((int)dwHashCode);
        NativeParser entryParser;
        while (lookup.GetNext(entryParser))
        {
            DWORD ridAndFlag = entryParser.GetUnsigned();
            mdToken cl = ((ridAndFlag & 1) ? ((ridAndFlag >> 1) | mdtExportedType) : ((ridAndFlag >> 1) | mdtTypeDef));
            _ASSERT(RidFromToken(cl) != 0);

            if (pName->GetTypeToken() == mdtBaseType || pName->GetTypeModule() == NULL)
            {
                // Compare type name and namespace name
                LPCUTF8 pszFoundName;
                LPCUTF8 pszFoundNameSpace;
                if (!GetTypeNameFromToken(m_pModule->GetMDImport(), cl, &pszFoundName, &pszFoundNameSpace))
                    continue;
                if (strcmp(pszName, pszFoundName) != 0 || strcmp(pszNameSpace, pszFoundNameSpace) != 0)
                    continue;

                mdToken mdFoundTypeEncloser;
                BOOL inputTypeHasEncloser = !pName->GetBucket().IsNull();
                BOOL foundTypeHasEncloser = GetEnclosingToken(m_pModule->GetMDImport(), m_pModule, cl, &mdFoundTypeEncloser);
                if (inputTypeHasEncloser != foundTypeHasEncloser)
                    continue;

                // Compare the enclosing types chain for a match
                if (inputTypeHasEncloser)
                {
                    const HashedTypeEntry::TokenTypeEntry& tokenBasedEncloser = pName->GetBucket().GetTokenBasedEntryValue();

                    if (!CompareTypeNameOfTokens(tokenBasedEncloser.m_TypeToken, tokenBasedEncloser.m_pModule->GetMDImport(), tokenBasedEncloser.m_pModule, mdFoundTypeEncloser, m_pModule->GetMDImport(), m_pModule))
                        continue;
                }
            }
            else
            {
                // Compare type name, namespace name, and enclosing types chain for a match
                if (!CompareTypeNameOfTokens(pName->GetTypeToken(), pName->GetTypeModule()->GetMDImport(), pName->GetTypeModule(), cl, m_pModule->GetMDImport(), m_pModule))
                    continue;
            }

            // Found a match!
            *pFoundTypeToken = cl;
            return TRUE;
        }
    }

    return FALSE;   // No matching type found
}

BOOL ReadyToRunInfo::GetTypeNameFromToken(IMDInternalImport * pImport, mdToken mdType, LPCUTF8 * ppszName, LPCUTF8 * ppszNameSpace)
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        NOTHROW;
        SUPPORTS_DAC;
        PRECONDITION(TypeFromToken(mdType) == mdtTypeDef || TypeFromToken(mdType) == mdtTypeRef || TypeFromToken(mdType) == mdtExportedType);
    }
    CONTRACTL_END;

    switch (TypeFromToken(mdType))
    {
    case mdtTypeDef:
        return SUCCEEDED(pImport->GetNameOfTypeDef(mdType, ppszName, ppszNameSpace));
    case mdtTypeRef:
        return SUCCEEDED(pImport->GetNameOfTypeRef(mdType, ppszNameSpace, ppszName));
    case mdtExportedType:
        return SUCCEEDED(pImport->GetExportedTypeProps(mdType, ppszNameSpace, ppszName, NULL, NULL, NULL));
    }

    return FALSE;
}

BOOL ReadyToRunInfo::GetEnclosingToken(IMDInternalImport * pImport, ModuleBase* pModule, mdToken mdType, mdToken * pEnclosingToken)
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        NOTHROW;
        SUPPORTS_DAC;
        PRECONDITION(TypeFromToken(mdType) == mdtTypeDef || TypeFromToken(mdType) == mdtTypeRef || TypeFromToken(mdType) == mdtExportedType);
    }
    CONTRACTL_END;

    switch (TypeFromToken(mdType))
    {
    case mdtTypeDef:
        return SUCCEEDED(pModule->m_pEnclosingTypeMap->GetEnclosingTypeNoThrow(mdType, pEnclosingToken, pImport));

    case mdtTypeRef:
        if (SUCCEEDED(pImport->GetResolutionScopeOfTypeRef(mdType, pEnclosingToken)))
            return (TypeFromToken(*pEnclosingToken) == mdtTypeRef) && (*pEnclosingToken != mdTypeRefNil);
        break;

    case mdtExportedType:
        if (SUCCEEDED(pImport->GetExportedTypeProps(mdType, NULL, NULL, pEnclosingToken, NULL, NULL)))
            return (TypeFromToken(*pEnclosingToken) == mdtExportedType) && (*pEnclosingToken != mdExportedTypeNil);
        break;
    }

    return FALSE;
}

BOOL ReadyToRunInfo::CompareTypeNameOfTokens(mdToken mdToken1, IMDInternalImport * pImport1, ModuleBase *pModule1, mdToken mdToken2, IMDInternalImport * pImport2, ModuleBase *pModule2)
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        NOTHROW;
        SUPPORTS_DAC;
        PRECONDITION(TypeFromToken(mdToken1) == mdtTypeDef || TypeFromToken(mdToken1) == mdtTypeRef || TypeFromToken(mdToken1) == mdtExportedType);
        PRECONDITION(TypeFromToken(mdToken2) == mdtTypeDef || TypeFromToken(mdToken2) == mdtExportedType);
    }
    CONTRACTL_END;

    BOOL hasEncloser;
    do
    {
        LPCUTF8 pszName1;
        LPCUTF8 pszNameSpace1;
        if (!GetTypeNameFromToken(pImport1, mdToken1, &pszName1, &pszNameSpace1))
            return FALSE;

        LPCUTF8 pszName2;
        LPCUTF8 pszNameSpace2;
        if (!GetTypeNameFromToken(pImport2, mdToken2, &pszName2, &pszNameSpace2))
            return FALSE;

        if (strcmp(pszName1, pszName2) != 0 || strcmp(pszNameSpace1, pszNameSpace2) != 0)
            return FALSE;

        if ((hasEncloser = GetEnclosingToken(pImport1, pModule1, mdToken1, &mdToken1)) != GetEnclosingToken(pImport2, pModule2, mdToken2, &mdToken2))
            return FALSE;

    } while (hasEncloser);

    return TRUE;
}

PTR_BYTE ReadyToRunInfo::GetDebugInfo(PTR_RUNTIME_FUNCTION pRuntimeFunction)
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        THROWS;
        MODE_ANY;
        SUPPORTS_DAC;
    }
    CONTRACTL_END;

    if (m_pSectionDebugInfo == NULL)
        return NULL;

    SIZE_T methodIndex = pRuntimeFunction - m_pRuntimeFunctions;
    _ASSERTE(methodIndex < m_nRuntimeFunctions);

    NativeArray debugInfoIndex(dac_cast<PTR_NativeReader>(PTR_HOST_INT_TO_TADDR(&m_nativeReader)), m_pSectionDebugInfo->VirtualAddress);

    uint offset;
    if (!debugInfoIndex.TryGetAt((DWORD)methodIndex, &offset))
        return NULL;

    uint lookBack;
    uint debugInfoOffset = m_nativeReader.DecodeUnsigned(offset, &lookBack);

    if (lookBack != 0)
        debugInfoOffset = offset - lookBack;

    return dac_cast<PTR_BYTE>(m_pComposite->GetLayout()->GetBase()) + debugInfoOffset;
}

PTR_MethodDesc ReadyToRunInfo::GetMethodDescForEntryPointInNativeImage(PCODE entryPoint)
{
    CONTRACTL
    {
        GC_NOTRIGGER;
        NOTHROW;
        SUPPORTS_DAC;
        PRECONDITION(!m_isComponentAssembly);
    }
    CONTRACTL_END;

#if (defined(TARGET_AMD64) || defined(TARGET_X86)) && !defined(DACCESS_COMPILE)
    // A normal method entry point is always 8 byte aligned, but a funclet can start at an odd address.
    // The map only contains true method entry points, so a lookup for an odd (funclet) address is
    // always a miss. Skip the guaranteed-miss lookup as a performance optimization.
    //
    // This is intentionally limited to non-DAC builds. The DAC must perform the lookup so that the
    // hashmap bucket pages it touches are enumerated into triage minidumps; otherwise a consumer
    // (such as the cDAC) faults when it later probes those not-in-dump pages. See dotnet/diagnostics#5910.
    if ((entryPoint & 0x1) != 0)
        return NULL;
#endif

    TADDR val = (TADDR)m_entryPointToMethodDescMap.LookupValueByUniqueKey(PCODEToPINSTR(entryPoint));
    if (val == (TADDR)INVALIDENTRY)
        return NULL;

    return dac_cast<PTR_MethodDesc>(val);
}

#ifndef DACCESS_COMPILE

bool ReadyToRunInfo::SetMethodDescForEntryPointInNativeImage(PCODE entryPoint, MethodDesc *methodDesc)
{
    CONTRACTL
    {
        STANDARD_VM_CHECK;
        PRECONDITION(!m_isComponentAssembly);
    }
    CONTRACTL_END;

    CrstHolder ch(&m_Crst);
    if ((TADDR)m_entryPointToMethodDescMap.LookupValueByUniqueKey(PCODEToPINSTR(entryPoint)) == (TADDR)INVALIDENTRY)
    {
        m_entryPointToMethodDescMap.InsertValue(PCODEToPINSTR(entryPoint), methodDesc);
        return true;
    }
    return false;
}

// A log file to record success/failure of R2R loads. s_r2rLogFile can have the following values:
// -1: Logging not yet initialized.
// NULL: Logging disabled.
// Any other value: Handle of the log file.
static  FILE * volatile s_r2rLogFile = (FILE *)(-1);

static void LogR2r(const char *msg, PEAssembly *pPEAssembly)
{
    STANDARD_VM_CONTRACT;

    // Make a local copy of s_r2rLogFile, so we're not affected by other threads.
    FILE *r2rLogFile = s_r2rLogFile;
    if (r2rLogFile == (FILE *)(-1))
    {
        // Initialize Ready to Run logging. Any errors cause logging to be disabled.
        WStringHolder wszReadyToRunLogFile;
        if (SUCCEEDED(CLRConfig::GetConfigValue(CLRConfig::EXTERNAL_ReadyToRunLogFile, &wszReadyToRunLogFile)) && wszReadyToRunLogFile)
        {
            // Append process ID to the log file name, so multiple processes can log at the same time.
            StackSString fullname;
            fullname.Append(wszReadyToRunLogFile);

            WCHAR pidSuffix[ARRAY_SIZE(".") + MaxUnsigned32BitDecString] = W(".");
            DWORD pid = minipal_get_current_process_id();
            FormatInteger(pidSuffix + 1, ARRAY_SIZE(pidSuffix) - 1, "%u", pid);
            fullname.Append(pidSuffix);
            if (fopen_lp(&r2rLogFile, fullname.GetUnicode(), W("w")) != 0)
                r2rLogFile = NULL;
        }
        else
            r2rLogFile = NULL;

        if (r2rLogFile != NULL && !g_pConfig->ReadyToRun())
        {
            fputs("Ready to Run not enabled.\n", r2rLogFile);
            fclose(r2rLogFile);
            r2rLogFile = NULL;
        }

        if (InterlockedCompareExchangeT(&s_r2rLogFile, r2rLogFile, (FILE *)(-1)) != (FILE *)(-1))
        {
            if (r2rLogFile != NULL)
                fclose(r2rLogFile);
            r2rLogFile = s_r2rLogFile;
        }
    }

    if (r2rLogFile == NULL)
        return;

    SString assemblyPath{ pPEAssembly->GetPath() };
    // On some hosts (e.g. wasm) assemblies are loaded from memory and have no
    // file path, which would otherwise log as an empty string. Fall back to the
    // assembly simple name so the log identifies which module the entry is for.
    LPCUTF8 assemblyName = assemblyPath.IsEmpty() ? pPEAssembly->GetSimpleName() : assemblyPath.GetUTF8();
    fprintf(r2rLogFile, "%s: \"%s\".\n", msg, assemblyName);
    fflush(r2rLogFile);
}

#define DoLog(msg) if (s_r2rLogFile != NULL) LogR2r(msg, pFile)

// Try to acquire an R2R image for exclusive use by a particular module.
// Returns true if successful. Returns false if the image is already been used
// by another module. Each R2R image has a space to store a pointer to the
// module that owns it. We set this pointer unless it has already be
// initialized to point to another Module.
static bool AcquireImage(Module * pModule, PEImageLayout * pLayout, READYTORUN_HEADER * pHeader)
{
    STANDARD_VM_CONTRACT;

    // First find the import sections of the image.
    READYTORUN_IMPORT_SECTION * pImportSections = NULL;
    READYTORUN_IMPORT_SECTION * pImportSectionsEnd = NULL;
    READYTORUN_SECTION * pSections = (READYTORUN_SECTION*)(pHeader + 1);
    for (DWORD i = 0; i < pHeader->CoreHeader.NumberOfSections; i++)
    {
        if (pSections[i].Type == ReadyToRunSectionType::ImportSections)
        {
            pImportSections = (READYTORUN_IMPORT_SECTION*)((PBYTE)pLayout->GetBase() + pSections[i].Section.VirtualAddress);
            pImportSectionsEnd = (READYTORUN_IMPORT_SECTION*)((PBYTE)pImportSections + pSections[i].Section.Size);
            break;
        }
    }

    // Go through the import sections to find the import for the module pointer.
    for (READYTORUN_IMPORT_SECTION * pCurSection = pImportSections; pCurSection < pImportSectionsEnd; pCurSection++)
    {
        // The import for the module pointer is always in an eager fixup section, so skip delayed fixup sections.
        if ((pCurSection->Flags & ReadyToRunImportSectionFlags::Eager) != ReadyToRunImportSectionFlags::Eager)
            continue;

        // Found an eager fixup section. Check the signature of each fixup in this section.
        PVOID *pFixups = (PVOID *)((PBYTE)pLayout->GetBase() + pCurSection->Section.VirtualAddress);
        DWORD nFixups = pCurSection->Section.Size / pCurSection->EntrySize;
        DWORD *pSignatures = (DWORD *)((PBYTE)pLayout->GetBase() + pCurSection->Signatures);
        for (DWORD i = 0; i < nFixups; i++)
        {
            // See if we found the fixup for the Module pointer.
            PBYTE pSig = (PBYTE)pLayout->GetBase() + pSignatures[i];
            if (pSig[0] == READYTORUN_FIXUP_Helper && pSig[1] == READYTORUN_HELPER_Module)
            {
                Module * pPrevious = InterlockedCompareExchangeT((Module **)(pFixups + i), pModule, NULL);
                return pPrevious == NULL || pPrevious == pModule;
            }
        }
    }

    return false;
}

/// <summary>
/// Read the composite owner identity without loading its native image.
/// </summary>
static LPCUTF8 GetOwnerCompositeExecutableName(PEImageLayout* pLayout, READYTORUN_HEADER* pHeader)
{
    READYTORUN_SECTION * pSections = (READYTORUN_SECTION*)(pHeader + 1);
    DWORD virtualAddress = UINT32_MAX;
    for (DWORD i = 0; i < pHeader->CoreHeader.NumberOfSections; i++)
    {
        if (pSections[i].Type == ReadyToRunSectionType::OwnerCompositeExecutable)
        {
            virtualAddress = pSections[i].Section.VirtualAddress;
            break;
        }
    }

    if (virtualAddress == UINT32_MAX)
        return NULL;

    LPCUTF8 ownerCompositeExecutableName = NULL;
    if (pLayout->IsWebcilFormat())
    {
        // Webcil is wasm-only and flat-mapped by construction (PointerToRawData == VirtualAddress),
        // so this is equivalent to GetBase() + virtualAddress; use the decoder's GetRvaData as the
        // format-correct idiom for resolving an RVA.
        ownerCompositeExecutableName = (LPCUTF8)pLayout->GetRvaData(virtualAddress);
    }
    else if (pLayout->IsMapped())
    {
        ownerCompositeExecutableName = (LPCUTF8)pLayout->GetBase() + virtualAddress;
    }
    else
    {
        // Flat layout - find the data corresponding to the owner composite executable name
        int numSections = pLayout->GetNumberOfSections();
        IMAGE_SECTION_HEADER* sectionHeaders = pLayout->FindFirstSection();
        for (int i = 0; i < numSections; i++)
        {
            IMAGE_SECTION_HEADER& header = sectionHeaders[i];
            if (header.VirtualAddress > virtualAddress || header.VirtualAddress + header.SizeOfRawData < virtualAddress)
                continue;

            DWORD offset = virtualAddress - header.VirtualAddress;
            ownerCompositeExecutableName = (LPCUTF8)pLayout->GetBase() + header.PointerToRawData + offset;
            break;
        }
    }

    return ownerCompositeExecutableName;
}

#if defined(TARGET_BROWSER) && !defined(FEATURE_MULTITHREADING)
bool ReadyToRunInfo::ShareDeferredComposite(Module* module1, Module* module2)
{
    STANDARD_VM_CONTRACT;
    if (!s_deferredR2RConfigured)
        return false;

    PEAssembly* file1 = module1->GetPEAssembly();
    PEAssembly* file2 = module2->GetPEAssembly();
    if (file1->GetAssemblyBinder() != file2->GetAssemblyBinder() ||
        !file1->HasLoadedPEImage() || !file2->HasLoadedPEImage())
        return false;

    PEImageLayout* layout1 = file1->GetLoadedLayout();
    PEImageLayout* layout2 = file2->GetLoadedLayout();
    if (!layout1->IsComponentAssembly() || !layout2->IsComponentAssembly())
        return false;

    LPCUTF8 owner1 = GetOwnerCompositeExecutableName(layout1, layout1->GetReadyToRunHeader());
    LPCUTF8 owner2 = GetOwnerCompositeExecutableName(layout2, layout2->GetReadyToRunHeader());
    return owner1 != nullptr && owner2 != nullptr && strcmp(owner1, owner2) == 0;
}

uint32_t* ReadyToRunInfo::GetDeferredR2RActivationFlag(Module* module)
{
    STANDARD_VM_CONTRACT;
    if (s_deferredR2RConfigured && VolatileLoad(&s_deferredR2RReady) == 0 &&
        s_deferredR2ROwnerModule != nullptr && !module->IsCollectible() &&
        ShareDeferredComposite(module, s_deferredR2ROwnerModule))
        return &s_deferredR2RReady;
    return nullptr;
}
#endif // TARGET_BROWSER && !FEATURE_MULTITHREADING

static NativeImage *AcquireCompositeImage(Module * pModule, PEImageLayout * pLayout, READYTORUN_HEADER *pHeader)
{
    LPCUTF8 ownerCompositeExecutableName = GetOwnerCompositeExecutableName(pLayout, pHeader);
    if (ownerCompositeExecutableName != NULL)
    {
        AssemblyBinder *binder = pModule->GetPEAssembly()->GetAssemblyBinder();
        bool isPlatformNative = (pHeader->CoreHeader.Flags & READYTORUN_FLAG_PLATFORM_NATIVE_IMAGE) != 0;
        return binder->LoadNativeImage(pModule, ownerCompositeExecutableName, isPlatformNative);
    }

    return NULL;
}

PTR_ReadyToRunInfo ReadyToRunInfo::Initialize(Module * pModule, AllocMemTracker *pamTracker)
{
    STANDARD_VM_CONTRACT;

    PEAssembly * pFile = pModule->GetPEAssembly();

    if (!g_pConfig->ReadyToRun())
    {
        // Log message is ignored in this case.
        DoLog(NULL);
        return NULL;
    }

    if (pModule->IsCollectible())
    {
        DoLog("Ready to Run disabled - collectible module");
        return NULL;
    }

    if (!pFile->HasLoadedPEImage())
    {
        DoLog("Ready to Run disabled - no loaded PE image");
        return NULL;
    }

    PEImageLayout * pLayout = pFile->GetLoadedLayout();
    if (!pLayout->HasReadyToRunHeader())
    {
        DoLog("Ready to Run header not found");
        return NULL;
    }

#ifdef PROFILING_SUPPORTED
    if (CORProfilerDisableAllNGenImages() || CORProfilerUseProfileImages())
    {
        DoLog("Ready to Run disabled - profiler disabled native images");
        return NULL;
    }
#endif // PROFILING_SUPPORTED

    if (g_pConfig->ExcludeReadyToRun(pModule->GetSimpleName()))
    {
        DoLog("Ready to Run disabled - module on exclusion list");
        return NULL;
    }

    if (!pLayout->IsNativeMachineFormat())
    {
        // For CoreCLR, be strict about disallowing machine mismatches.
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
    }

    // The file must have been loaded using LoadLibrary
    bool isComponentAssembly = pLayout->IsComponentAssembly();
#if defined(TARGET_BROWSER) && !defined(FEATURE_MULTITHREADING)
    if (isComponentAssembly && s_deferredR2RPending)
    {
        if ((pLayout->GetReadyToRunHeader()->CoreHeader.Flags & READYTORUN_FLAG_STRIPPED_IL_BODIES) != 0)
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
        if (s_deferredR2ROwnerModule == nullptr)
            s_deferredR2ROwnerModule = pModule;
        if (!ShareDeferredComposite(pModule, s_deferredR2ROwnerModule))
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
        return nullptr;
    }
#endif // TARGET_BROWSER && !FEATURE_MULTITHREADING
    if (!isComponentAssembly && !pLayout->IsRelocated())
    {
        DoLog("Ready to Run disabled - module not loaded for execution");
        return NULL;
    }

    READYTORUN_HEADER * pHeader = pLayout->GetReadyToRunHeader();

#ifdef FEATURE_DYNAMIC_CODE_COMPILED
    if ((pHeader->CoreHeader.Flags & READYTORUN_FLAG_STRIPPED_IL_BODIES) != 0)
    {
        DoLog("Ready to Run load failed - stripped IL bodies are not supported with dynamic code compilation");
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
    }

    if ((pHeader->CoreHeader.Flags & (READYTORUN_FLAG_STRIPPED_INLINING_INFO | READYTORUN_FLAG_STRIPPED_DEBUG_INFO)) != 0)
    {
        DoLog("Ready to Run disabled - stripped R2R sections not supported with dynamic code compilation");
        return NULL;
    }
#endif // FEATURE_DYNAMIC_CODE_COMPILED

    // Single-threaded runtimes lay out [ThreadStatic] fields as regular statics, so the image's static field
    // layout is only valid if it was compiled for the same threading model.
#ifdef FEATURE_MULTITHREADING
    if ((pHeader->CoreHeader.Flags & READYTORUN_FLAG_SINGLE_THREADED) != 0)
    {
        DoLog("Ready to Run disabled - image was compiled for a single-threaded runtime");
        return NULL;
    }
#else
    if ((pHeader->CoreHeader.Flags & READYTORUN_FLAG_SINGLE_THREADED) == 0)
    {
        DoLog("Ready to Run disabled - image was not compiled for a single-threaded runtime");
        return NULL;
    }
#endif // FEATURE_MULTITHREADING

    // Ignore the content if the image major version is higher or lower than the major version currently supported by the runtime
    if (pHeader->MajorVersion < MINIMUM_READYTORUN_MAJOR_VERSION || pHeader->MajorVersion > READYTORUN_MAJOR_VERSION)
    {
        DoLog("Ready to Run disabled - unsupported header version");
        return NULL;
    }

#ifdef TARGET_WASMARCH
    if (pHeader->MajorVersion < 32)
    {
        DoLog("Ready to Run disabled - unsupported Wasm frame identity encoding");
        return NULL;
    }
#endif // TARGET_WASMARCH

    LoaderHeap *pHeap = pModule->GetLoaderAllocator()->GetHighFrequencyHeap();

    NativeImage *nativeImage = NULL;
    ReadyToRunLoadedImage* loadedImage = nullptr;
    if (isComponentAssembly)
    {
        nativeImage = AcquireCompositeImage(pModule, pLayout, pHeader);
        if (nativeImage == NULL)
        {
            DoLog("Ready to Run disabled - composite image not found");
            return NULL;
        }
    }
    else
    {
        _ASSERTE((pHeader->CoreHeader.Flags & READYTORUN_FLAG_PLATFORM_NATIVE_IMAGE) == 0 && "Non-component assembly should not be marked with READYTORUN_FLAG_PLATFORM_NATIVE_IMAGE");
        if (!AcquireImage(pModule, pLayout, pHeader))
        {
            DoLog("Ready to Run disabled - module already loaded in another assembly load context");
            return NULL;
        }
        void* pLoadedImageMemory = pamTracker->Track(pHeap->AllocMem((S_SIZE_T)sizeof(ReadyToRunLoadedImage)));
        loadedImage = new (pLoadedImageMemory) ReadyToRunLoadedImage((TADDR)pLayout->GetBase(), pLayout->GetVirtualSize());
    }

    void * pMemory = pamTracker->Track(pHeap->AllocMem((S_SIZE_T)sizeof(ReadyToRunInfo)));
    DoLog("Ready to Run initialized successfully");

    return new (pMemory) ReadyToRunInfo(pModule, pModule->GetLoaderAllocator(), pHeader, nativeImage, loadedImage, pamTracker);
}

bool ReadyToRunInfo::IsNativeImageSharedBy(PTR_Module pModule1, PTR_Module pModule2)
{
    return pModule1->GetReadyToRunInfo()->m_pComposite == pModule2->GetReadyToRunInfo()->m_pComposite;
}

// -------------------------------
// Infrastructure for handling R2R modules which have code in them which is not
// tightly associated with the module itself.
ReadyToRunInfo* s_pGlobalR2RModules = NULL;
PTR_ReadyToRunInfo ReadyToRunInfo::GetUnrelatedR2RModules() { return s_pGlobalR2RModules; }
void ReadyToRunInfo::RegisterUnrelatedR2RModule()
{
    LIMITED_METHOD_CONTRACT; // This function takes no locks, and can never fail

    if (m_pNativeImage == NULL)
    {
        // Produce a singly linked list of R2R modules with code in unrelated modules.
        // This code shouldn't be run until the module is given process lifetime tenure
        if (m_pHeader->CoreHeader.Flags & READYTORUN_FLAG_UNRELATED_R2R_CODE)
        {
            ReadyToRunInfo* oldGlobalValue;
            oldGlobalValue = s_pGlobalR2RModules;
            if (InterlockedCompareExchangeT(&m_pNextR2RForUnrelatedCode, dac_cast<PTR_ReadyToRunInfo>(dac_cast<TADDR>(oldGlobalValue) | 0x1), NULL) != NULL)
            {
                // Some other thread is registering or has registered this R2R image for unrelated generics
                // ReadyToRun code loading. we can simply return, as this process cannot fail.
                return;
            }

            while (InterlockedCompareExchangeT(&s_pGlobalR2RModules, this, oldGlobalValue) != oldGlobalValue)
            {
                oldGlobalValue = s_pGlobalR2RModules;
                m_pNextR2RForUnrelatedCode = dac_cast<PTR_ReadyToRunInfo>(dac_cast<TADDR>(oldGlobalValue) | 0x1);
            }
        }
    }
    else
    {
        m_pCompositeInfo->RegisterUnrelatedR2RModule();
    }
}

// Helper function for ComputeAlternateGenericLocationForR2RCode
static Module* ComputeAlternateGenericLocationForR2RCodeFromInstantiation(Module* pDefinitionModule, Instantiation inst)
{
    STANDARD_VM_CONTRACT;
    for (uint32_t i = 0; i < inst.GetNumArgs(); i++)
    {
        TypeHandle instArg = inst[i];

        // System.__Canon does not contribute to logical loader module
        if (instArg == TypeHandle(g_pCanonMethodTableClass))
            continue;

        CorElementType ety = instArg.GetSignatureCorElementType();
        if (CorTypeInfo::IsPrimitiveType_NoThrow(ety))
            continue;

        // Any type that is in the same module as the definition module is also ignored
        Module* instArgModule = instArg.GetLoaderModule();
        if (instArgModule == pDefinitionModule)
            continue;

        // Return the R2R module of thist instantiating argument. This may be NULL if that assembly isn't R2R
        return instArgModule;
    }

    return NULL;
}

PTR_ReadyToRunInfo ReadyToRunInfo::ComputeAlternateGenericLocationForR2RCode(MethodDesc *pMethod)
{
    STANDARD_VM_CONTRACT;
    // Alternate algorithm for generic method placement
    // This is designed to provide a second location to look for a generic instantiation that isn't the
    // defining module of the method. This algorithm is designed to be:
    // 1. Cheap to compute
    // 2. Able to find many generic instantiations assuming a fairly low level of generic complexity
    // 3. Particularly useful for cases where a second module instantiates a generic from a defining module
    //    over types entirely defined in a second module.
    // 4. Simple to implement in a compatible fashion in crossgen2, so that the runtime and compile can agree
    //    on code that should be useable. See ReadyToRunCompilationGroupBase.CrossModuleCompileableUncached
    //    for the managed implementation.

    // Collectible assemblies are complex to handle, and currently do not participate in R2R.
    if (pMethod->GetLoaderAllocator()->IsCollectible())
        return NULL;

    Module* pDefinitionModule = pMethod->GetModule();
    Module* resultModule = NULL;
    if (pMethod->HasMethodInstantiation())
    {
        resultModule = ComputeAlternateGenericLocationForR2RCodeFromInstantiation(pDefinitionModule, pMethod->GetMethodInstantiation());
    }
    if (resultModule == NULL && pMethod->HasClassInstantiation())
    {
        resultModule = ComputeAlternateGenericLocationForR2RCodeFromInstantiation(pDefinitionModule, pMethod->GetClassInstantiation());
    }

    if (resultModule != NULL)
    {
        // This may return NULL, if resultModule is not an R2R module. That is OK and intended.
        return resultModule->GetReadyToRunInfo();
    }
    else
    {
        return NULL;
    }
}

ReadyToRunInfo::ReadyToRunInfo(Module * pModule, LoaderAllocator* pLoaderAllocator, READYTORUN_HEADER * pHeader, NativeImage *pNativeImage, ReadyToRunLoadedImage * pLayout, AllocMemTracker *pamTracker)
    : m_pModule(pModule),
    m_pHeader(pHeader),
    m_pNativeImage(pModule != NULL ? pNativeImage: NULL), // m_pNativeImage is only set for composite image components, not the composite R2R info itself
    m_ilAssemblyRefCount((pModule != NULL && pNativeImage == NULL) ? pModule->GetMDImport()->GetCountWithTokenKind(mdtAssemblyRef) : 0),
    m_readyToRunCodeDisabled(FALSE),
    m_Crst(CrstReadyToRunEntryPointToMethodDescMap),
#ifdef FEATURE_INLINE_TRACKING
    m_pPersistentInlineTrackingMap(NULL),
#endif // FEATURE_INLINE_TRACKING
    m_pNextR2RForUnrelatedCode(NULL)
{
    STANDARD_VM_CONTRACT;

    if ((pNativeImage != NULL) && (pModule != NULL))
    {
        // We are intializing ReadyToRunInfo for a specific component assembly inside a composite R2R image.
        // In this case, we don't use the R2R info in the PE image directly, so we don't need the native layout.
        _ASSERT(pLayout == NULL);
        // In multi-assembly composite images, per assembly sections are stored next to their core headers.
        m_pCompositeInfo = pNativeImage->GetReadyToRunInfo();
        m_pComposite = m_pCompositeInfo->GetComponentInfo();
        m_component = ReadyToRunCoreInfo(m_pComposite->GetLayout(), pNativeImage->GetComponentAssemblyHeader(pModule->GetSimpleName()));
        m_isComponentAssembly = true;
        m_pNativeManifestModule = pNativeImage->GetReadyToRunInfo()->GetNativeManifestModule();
    }
    else
    {
        // We are in one of the two following cases:
        // 1. Initializing ReadyToRunInfo for a single-assembly R2R image.
        // 2. Initializing ReadyToRunInfo for the composite R2R image itself.
        // In this case, we'll pull the ready to run image layout from pLayout.
        _ASSERT(pLayout != NULL);
        m_pCompositeInfo = this;
        m_component = ReadyToRunCoreInfo(pLayout, &pHeader->CoreHeader);
        m_pComposite = &m_component;
        m_isComponentAssembly = false;
        IMDInternalImport *pNativeMDImport;
        IMAGE_DATA_DIRECTORY * pNativeMetadataSection = m_pComposite->FindSection(ReadyToRunSectionType::ManifestMetadata);
        if (pNativeMetadataSection != NULL)
        {
            pNativeMDImport = NULL;
            IfFailThrow(GetMDInternalInterface((void *) m_pComposite->GetLayout()->GetDirectoryData(pNativeMetadataSection),
                                               pNativeMetadataSection->Size,
                                               ofRead,
                                               IID_IMDInternalImport,
                                               (void **) &pNativeMDImport));

            HENUMInternal assemblyEnum;
            HRESULT hr = pNativeMDImport->EnumAllInit(mdtAssemblyRef, &assemblyEnum);
            mdAssemblyRef assemblyRef;
            int32_t manifestAssemblyCount = 0;
            GUID emptyGuid  = {0};

            AssemblyBinder* binder = pModule != NULL ? pModule->GetPEAssembly()->GetAssemblyBinder() : pNativeImage->GetAssemblyBinder();
            auto pComponentAssemblyMvids = FindSection(ReadyToRunSectionType::ManifestAssemblyMvids);
            if (pComponentAssemblyMvids != NULL)
            {
                const GUID *componentMvids = (const GUID *)m_pComposite->GetLayout()->GetDirectoryData(pComponentAssemblyMvids);
                // Take load lock so that DeclareDependencyOnMvid can be called

                AppDomain::LoadLockHolder lock = AppDomain::GetCurrentDomain()->TakeLoadLock(pNativeImage == NULL); // LoadLock is already held for composite images
                AppDomain::GetCurrentDomain()->AssertLoadLockHeld();

                while (pNativeMDImport->EnumNext(&assemblyEnum, &assemblyRef))
                {
                    const GUID *componentMvid = &componentMvids[manifestAssemblyCount];

                    if (IsEqualGUID(*componentMvid, emptyGuid))
                    {
                        // Empty guid does not need further handling.
                        continue;
                    }

                    LPCSTR assemblyName;
                    IfFailThrow(pNativeMDImport->GetAssemblyRefProps(assemblyRef, NULL, NULL, &assemblyName, NULL, NULL, NULL, NULL));

                    binder->DeclareDependencyOnMvid(assemblyName, *componentMvid, pNativeImage != NULL, pModule != NULL ? pModule->GetSimpleName() : pNativeImage->GetFileName());
                    manifestAssemblyCount++;
                }
            }
        }
        else
        {
            pNativeMDImport = NULL;
        }

        m_pNativeManifestModule = CreateNativeManifestModule(pLoaderAllocator, pNativeMDImport, pModule, pamTracker);
        m_pLoadedImageBase = m_pComposite->GetLayout()->GetBase();
    }

    IMAGE_DATA_DIRECTORY * pRuntimeFunctionsDir = m_pComposite->FindSection(ReadyToRunSectionType::RuntimeFunctions);
    if (pRuntimeFunctionsDir != NULL)
    {
        m_pRuntimeFunctions = (T_RUNTIME_FUNCTION *)m_pComposite->GetLayout()->GetDirectoryData(pRuntimeFunctionsDir);
        m_nRuntimeFunctions = pRuntimeFunctionsDir->Size / sizeof(T_RUNTIME_FUNCTION);
    }
    else
    {
        m_nRuntimeFunctions = 0;
    }

#ifdef TARGET_WASMARCH
    if (pRuntimeFunctionsDir != nullptr &&
        ((pRuntimeFunctionsDir->Size % 128) != 0 || (dac_cast<TADDR>(m_pRuntimeFunctions) & 127) != 0))
    {
        ThrowHR(COR_E_BADIMAGEFORMAT);
    }
    m_gcInfoBase = 0;
    if (m_nRuntimeFunctions > 0)
    {
        IMAGE_DATA_DIRECTORY* pGCInfoDir = m_pComposite->FindSection(ReadyToRunSectionType::WasmGCInfo);
        if (pGCInfoDir == nullptr)
        {
            ThrowHR(COR_E_BADIMAGEFORMAT);
        }
        m_gcInfoBase = dac_cast<TADDR>(m_pComposite->GetLayout()->GetDirectoryData(pGCInfoDir));
    }

    // For WASM, the min function table index is stored as a u32 immediately after the
    // sentinel entry (0xFFFFFFFF) at the end of the RUNTIME_FUNCTION table.
    if (m_nRuntimeFunctions > 0)
    {
        DWORD* pSentinel = (DWORD*)&m_pRuntimeFunctions[m_nRuntimeFunctions];
        _ASSERTE(*pSentinel == 0xFFFFFFFF);
        m_minFunctionTableIndex = *(pSentinel + 1);
    }
    else
    {
        m_minFunctionTableIndex = 0;
    }

    {
        WebcilDecoder decoder;
        decoder.Init(dac_cast<void*>(m_pComposite->GetLayout()->GetBase()), m_pComposite->GetLayout()->GetVirtualSize());
        m_wasmTableBase = (DWORD)decoder.GetTableBaseOffset();
    }
#endif // TARGET_WASMARCH

#ifdef FEATURE_COLD_R2R_CODE
    IMAGE_DATA_DIRECTORY * pHotColdMapDir = m_pComposite->FindSection(ReadyToRunSectionType::HotColdMap);
    if (pHotColdMapDir != NULL)
    {
        m_pHotColdMap = (PTR_ULONG)m_pComposite->GetLayout()->GetDirectoryData(pHotColdMapDir);
        m_nHotColdMap = pHotColdMapDir->Size / sizeof(ULONG);
    }
    else
    {
        m_nHotColdMap = 0;
    }
#endif // FEATURE_COLD_R2R_CODE

    IMAGE_DATA_DIRECTORY * pImportSectionsDir = m_pComposite->FindSection(ReadyToRunSectionType::ImportSections);
    if (pImportSectionsDir != NULL)
    {
        m_pImportSections = (READYTORUN_IMPORT_SECTION*)m_pComposite->GetLayout()->GetDirectoryData(pImportSectionsDir);
        m_nImportSections = pImportSectionsDir->Size / sizeof(READYTORUN_IMPORT_SECTION);
    }
    else
    {
        m_nImportSections = 0;
    }

    m_nativeReader = NativeReader((BYTE *)m_pComposite->GetLayout()->GetBase(), m_pComposite->GetLayout()->GetVirtualSize());

    IMAGE_DATA_DIRECTORY * pEntryPointsDir = m_component.FindSection(ReadyToRunSectionType::MethodDefEntryPoints);
    if (pEntryPointsDir != NULL)
    {
        m_methodDefEntryPoints = NativeArray(&m_nativeReader, pEntryPointsDir->VirtualAddress);
    }

#ifndef TARGET_WASMARCH
    m_pSectionDelayLoadMethodCallThunks = m_pComposite->FindSection(ReadyToRunSectionType::DelayLoadMethodCallThunks);
#endif

    m_pSectionDebugInfo = m_pComposite->FindSection(ReadyToRunSectionType::DebugInfo);
    m_pSectionExceptionInfo = m_pComposite->FindSection(ReadyToRunSectionType::ExceptionInfo);

    IMAGE_DATA_DIRECTORY * pinstMethodsDir = m_pComposite->FindSection(ReadyToRunSectionType::InstanceMethodEntryPoints);
    if (pinstMethodsDir != NULL)
    {
        NativeParser parser = NativeParser(&m_nativeReader, pinstMethodsDir->VirtualAddress);
        m_instMethodEntryPoints = NativeHashtable(parser);
    }

    IMAGE_DATA_DIRECTORY * pAvailableTypesDir = m_component.FindSection(ReadyToRunSectionType::AvailableTypes);
    if (pAvailableTypesDir != NULL)
    {
        NativeParser parser = NativeParser(&m_nativeReader, pAvailableTypesDir->VirtualAddress);
        m_availableTypesHashtable = NativeHashtable(parser);
    }

#ifdef FEATURE_PGO
    IMAGE_DATA_DIRECTORY * pPgoInstrumentationDataDir = m_pComposite->FindSection(ReadyToRunSectionType::PgoInstrumentationData);
    if (pPgoInstrumentationDataDir)
    {
        NativeParser parser = NativeParser(&m_nativeReader, pPgoInstrumentationDataDir->VirtualAddress);
        m_pgoInstrumentationDataHashtable = NativeHashtable(parser);
    }

    // Force the Pgo manager infrastructure to be initialized
    pLoaderAllocator->GetOrCreatePgoManager();
#endif

    IMAGE_DATA_DIRECTORY* pExternalTypeMapsDir = m_component.FindSection(ReadyToRunSectionType::ExternalTypeMaps);
    if (pExternalTypeMapsDir != NULL)
    {
        NativeParser parser = NativeParser(&m_nativeReader, pExternalTypeMapsDir->VirtualAddress);
        m_externalTypeMaps = NativeHashtable(parser);
    }

    IMAGE_DATA_DIRECTORY* pProxyTypeMapsDir = m_component.FindSection(ReadyToRunSectionType::ProxyTypeMaps);
    if (pProxyTypeMapsDir != NULL)
    {
        NativeParser parser = NativeParser(&m_nativeReader, pProxyTypeMapsDir->VirtualAddress);
        m_proxyTypeMaps = NativeHashtable(parser);
    }

    IMAGE_DATA_DIRECTORY* pTypeMapAssemblyTargetsDir = m_component.FindSection(ReadyToRunSectionType::TypeMapAssemblyTargets);
    if (pTypeMapAssemblyTargetsDir != NULL)
    {
        NativeParser parser = NativeParser(&m_nativeReader, pTypeMapAssemblyTargetsDir->VirtualAddress);
        m_typeMapAssemblyTargets = NativeHashtable(parser);
    }

    if (!m_isComponentAssembly)
    {
        // For component assemblies we don't initialize the reverse lookup map mapping entry points to MethodDescs;
        // we need to use the global map in the composite image ReadyToRunInfo instance to be able to reverse translate
        // all methods within the composite image.
        LockOwner lock = {&m_Crst, IsOwnerOfCrst};
        m_entryPointToMethodDescMap.Init(TRUE, &lock);
    }

#ifdef FEATURE_INLINE_TRACKING
    IMAGE_DATA_DIRECTORY* pCrossModuleInlineTrackingInfoDir = m_pComposite->FindSection(ReadyToRunSectionType::CrossModuleInlineInfo);
    if (pCrossModuleInlineTrackingInfoDir != NULL)
    {
        const BYTE* pCrossModuleInlineTrackingMapData = (const BYTE*)m_pComposite->GetImage()->GetDirectoryData(pCrossModuleInlineTrackingInfoDir);
        CrossModulePersistentInlineTrackingMapR2R::TryLoad(pModule, pLoaderAllocator, pCrossModuleInlineTrackingMapData, pCrossModuleInlineTrackingInfoDir->Size,
            pamTracker, (CrossModulePersistentInlineTrackingMapR2R**)&m_pCrossModulePersistentInlineTrackingMap);
    }

    IMAGE_DATA_DIRECTORY* pInlineTrackingInfoDir = m_component.FindSection(ReadyToRunSectionType::InliningInfo2);
    if (pInlineTrackingInfoDir != NULL)
    {
        const BYTE* pInlineTrackingMapData = (const BYTE*)m_pComposite->GetImage()->GetDirectoryData(pInlineTrackingInfoDir);
        PersistentInlineTrackingMapR2R2::TryLoad(pModule, pInlineTrackingMapData, pInlineTrackingInfoDir->Size,
            pamTracker, (PersistentInlineTrackingMapR2R2**)&m_pPersistentInlineTrackingMap);
    }
#endif // FEATURE_INLINE_TRACKING

    // For format version 3.1 and later, there is an optional attributes section
    IMAGE_DATA_DIRECTORY *attributesPresenceDataInfoDir = m_component.FindSection(ReadyToRunSectionType::AttributePresence);
    if (attributesPresenceDataInfoDir != NULL)
    {
        NativeCuckooFilter newFilter(
            (BYTE *)m_pComposite->GetLayout()->GetBase(),
            m_pComposite->GetLayout()->GetVirtualSize(),
            attributesPresenceDataInfoDir->VirtualAddress,
            attributesPresenceDataInfoDir->Size);

        m_attributesPresence = newFilter;
    }

    IMAGE_DATA_DIRECTORY *typeGenericInfoMap = m_component.FindSection(ReadyToRunSectionType::TypeGenericInfoMap);
    if (typeGenericInfoMap != NULL)
    {
        pModule->m_pTypeGenericInfoMap = (ReadyToRun_TypeGenericInfoMap*)m_pComposite->GetImage()->GetDirectoryData(typeGenericInfoMap);
    }

    IMAGE_DATA_DIRECTORY *enclosingTypeMap = m_component.FindSection(ReadyToRunSectionType::EnclosingTypeMap);
    if (enclosingTypeMap != NULL)
    {
        pModule->m_pEnclosingTypeMap = (ReadyToRun_EnclosingTypeMap*)m_pComposite->GetImage()->GetDirectoryData(enclosingTypeMap);
    }

    IMAGE_DATA_DIRECTORY *methodIsGenericMap = m_component.FindSection(ReadyToRunSectionType::MethodIsGenericMap);
    if (methodIsGenericMap != NULL)
    {
        pModule->m_pMethodIsGenericMap = (ReadyToRun_MethodIsGenericMap*)m_pComposite->GetImage()->GetDirectoryData(methodIsGenericMap);
    }

#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
    InitializeAuxiliaryEntryPoints();
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
}

#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
void ReadyToRunInfo::InitializeAuxiliaryEntryPoints()
{
    STANDARD_VM_CONTRACT;
    BYTE* image = reinterpret_cast<BYTE*>(m_pComposite->GetLayout()->GetBase());
    if (m_isComponentAssembly)
        m_pAuxiliaryModuleMetadata = m_pCompositeInfo->GetAuxiliaryModuleMetadata();

    IMAGE_DATA_DIRECTORY* section = m_component.FindSection(ReadyToRunSectionType::AuxiliaryModuleMetadata);
    if (m_pAuxiliaryModuleMetadata == nullptr && section != nullptr)
    {
        m_pAuxiliaryModuleMetadata = reinterpret_cast<ReadyToRun_AuxiliaryModuleMetadata*>(image + section->VirtualAddress);
    }

    if (m_pAuxiliaryModuleMetadata == nullptr || m_pAuxiliaryModuleMetadata->AuxiliaryModuleCount == 0)
        return;

    // The section bytes are zero-filled until activation, so record readers here and defer parsing
    // the tables until their activation flag is published.
    IMAGE_DATA_DIRECTORY* instances = m_pComposite->FindSection(ReadyToRunSectionType::AuxiliaryInstanceMethodEntryPoints);
    if (instances != nullptr)
    {
        m_auxiliaryInstanceReader = NativeReader(image + instances->VirtualAddress, instances->Size);
        m_hasAuxiliaryInstances = true;
    }

    IMAGE_DATA_DIRECTORY* methodDefs = m_component.FindSection(ReadyToRunSectionType::AuxiliaryMethodDefEntryPoints);
    if (methodDefs != nullptr)
    {
        m_auxiliaryMethodDefReader = NativeReader(image + methodDefs->VirtualAddress, methodDefs->Size);
        m_hasAuxiliaryMethodDefs = true;
    }

    if (!m_hasAuxiliaryInstances && !m_hasAuxiliaryMethodDefs)
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
}

bool ReadyToRunInfo::AuxiliaryEntryPointsActive()
{
    LIMITED_METHOD_CONTRACT;
    if (m_pAuxiliaryModuleMetadata == nullptr)
        return false;
    uint32_t* flag = m_pAuxiliaryModuleMetadata->GetAuxiliaryEntryPointsActivationFlag();
    return flag != nullptr && VolatileLoad(flag) != 0;
}

void ReadyToRunInfo::ValidateAuxiliaryEntryPointFixups(NativeReader* reader, uint offset)
{
    CONTRACTL
    {
        GC_TRIGGERS;
        THROWS;
        MODE_ANY;
    }
    CONTRACTL_END;

    uint8_t packed = 0;
    bool highNibble = false;
    auto readValue = [&]() -> uint32_t
    {
        uint32_t value = 0;
        uint8_t nibble;
        do
        {
            if (!highNibble)
                packed = reader->ReadUInt8(offset++);
            nibble = highNibble ? packed >> 4 : packed & 15;
            highNibble = !highNibble;
            if (value > UINT32_MAX >> 3)
                COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
            value = (value << 3) | (nibble & 7);
        }
        while ((nibble & 8) != 0);
        return value;
    };

    uint32_t table = readValue();
    while (true)
    {
        if (table >= m_nImportSections)
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
        uint32_t cell = readValue();
        while (true)
        {
            if (cell >= m_pImportSections[table].Section.Size / sizeof(TADDR))
                COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
            uint32_t delta = readValue();
            if (delta == 0)
                break;
            if (delta > UINT32_MAX - cell)
                COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
            cell += delta;
        }
        uint32_t delta = readValue();
        if (delta == 0)
            break;
        if (delta > UINT32_MAX - table)
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
        table += delta;
    }
}

static void RecordAuxiliaryActivationFlag(Module* module, MethodDesc* method, PrepareCodeConfig* config, uint32_t* flag)
{
    CONTRACTL
    {
        GC_TRIGGERS;
        THROWS;
        MODE_ANY;
    }
    CONTRACTL_END;
    if (module == nullptr || method == nullptr || config == nullptr || config->GetAuxiliaryActivationFlag() != nullptr)
        return;

    // The flag is embedded in interpreter bytecode. A foreign collectible image
    // must not unload while that bytecode can still read its activation status.
    LoaderAllocator* imageAllocator = module->GetLoaderAllocator();
    if (imageAllocator->IsCollectible() && imageAllocator != method->GetLoaderAllocator())
        return;

    // All candidate images share one pending slot. A later unsuccessful probe
    // must not replace the retry selected by an earlier candidate.
    config->SetAuxiliaryActivationFlag(flag);
}
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES

uint ReadyToRunInfo::DecodeEntryPoint(NativeReader* reader, uint* offset, bool* hasFixups)
{
    CONTRACTL
    {
        GC_TRIGGERS;
        THROWS;
        MODE_ANY;
    }
    CONTRACTL_END;
    uint id;
    *offset = reader->DecodeUnsigned(*offset, &id);
    *hasFixups = (id & 1) != 0;
    if (*hasFixups)
    {
        if (id & 2)
        {
            uint backwardOffset;
            reader->DecodeUnsigned(*offset, &backwardOffset);
            if (backwardOffset == 0 || backwardOffset > *offset)
                COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
            *offset -= backwardOffset;
        }
        // The fixup list must contain at least one byte.
        reader->ReadUInt8(*offset);
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
        if (reader == &m_auxiliaryMethodDefReader || reader == &m_auxiliaryInstanceReader)
            ValidateAuxiliaryEntryPointFixups(reader, *offset);
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
        id >>= 2;
    }
    else
    {
        id >>= 1;
    }
    if (id >= m_nRuntimeFunctions)
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
    return id;
}

bool ReadyToRunInfo::IsRuntimeFunctionActive(uint id, MethodDesc* method, PrepareCodeConfig* config)
{
    CONTRACTL
    {
        GC_TRIGGERS;
        THROWS;
        MODE_ANY;
    }
    CONTRACTL_END;
    if (id >= m_nRuntimeFunctions)
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
    if (m_pAuxiliaryModuleMetadata != nullptr && id >= m_pAuxiliaryModuleMetadata->PrimaryModuleMethodCount)
    {
        uint32_t relativeId = id - m_pAuxiliaryModuleMetadata->PrimaryModuleMethodCount;
        ReadyToRun_AuxiliaryModuleMetadataEntry* entries = m_pAuxiliaryModuleMetadata->GetAuxiliaryModuleMetadataEntries();
        for (uint32_t i = 0; i < m_pAuxiliaryModuleMetadata->AuxiliaryModuleCount; i++)
        {
            if (relativeId < entries[i].MethodCount)
            {
                if (VolatileLoad(&entries[i].ActivationStatus) != 0)
                    return true;
                RecordAuxiliaryActivationFlag(m_pModule, method, config, entries[i].GetActivationFlag());
                return false;
            }
            relativeId -= entries[i].MethodCount;
        }
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
    }
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
    return true;
}

static bool SigMatchesMethodDesc(MethodDesc* pMD, SigPointer &sig, ModuleBase * pModule)
{
    STANDARD_VM_CONTRACT;

    ModuleBase *pOrigModule = pModule;
    ZapSig::Context    zapSigContext(pModule, (void *)pModule, ZapSig::NormalTokens);
    ZapSig::Context *  pZapSigContext = &zapSigContext;

    uint32_t methodFlags;
    IfFailThrow(sig.GetData(&methodFlags));

    bool sigIsAsync = (methodFlags & ENCODE_METHOD_SIG_AsyncVariant) != 0;
    if (sigIsAsync != pMD->IsAsyncVariantMethod())
        return false;

    bool sigIsUnboxingStub = (methodFlags & ENCODE_METHOD_SIG_UnboxingStub) != 0;
    if (sigIsUnboxingStub != pMD->IsUnboxingStub())
        return false;

    _ASSERTE((methodFlags & ENCODE_METHOD_SIG_SlotInsteadOfToken) == 0);
    _ASSERTE(((methodFlags & (ENCODE_METHOD_SIG_MemberRefToken | ENCODE_METHOD_SIG_UpdateContext)) == 0) ||
             ((methodFlags & (ENCODE_METHOD_SIG_MemberRefToken | ENCODE_METHOD_SIG_UpdateContext)) == (ENCODE_METHOD_SIG_MemberRefToken | ENCODE_METHOD_SIG_UpdateContext)));

    if (methodFlags & ENCODE_METHOD_SIG_UpdateContext)
    {
        uint32_t updatedModuleIndex;
        IfFailThrow(sig.GetData(&updatedModuleIndex));
        pModule = pZapSigContext->GetZapSigModule()->GetModuleFromIndex(updatedModuleIndex);
    }

    if (methodFlags & ENCODE_METHOD_SIG_OwnerType)
    {
        PCCOR_SIGNATURE pSigType;
        uint32_t cbSigType;
        sig.GetSignature(&pSigType, &cbSigType);
        if (!ZapSig::CompareSignatureToTypeHandle(pSigType, pModule, TypeHandle(pMD->GetMethodTable()), pZapSigContext))
            return false;

        IfFailThrow(sig.SkipExactlyOne());
    }

    RID rid;
    IfFailThrow(sig.GetData(&rid));

    if ((methodFlags & ENCODE_METHOD_SIG_MemberRefToken) != 0)
    {
        // member referenced via Manifest data
        // But we've already verified that the owner type is defined, so we can assume the type from the passed in methoddesc
        IMDInternalImport * pInternalImport = pModule->GetMDImport();

        LPCUTF8     szMember;
        PCCOR_SIGNATURE pSig;
        DWORD       cSig;

        IfFailThrow(pInternalImport->GetNameAndSigOfMemberRef(TokenFromRid(rid, mdtMemberRef), &pSig, &cSig, &szMember));

        _ASSERTE(!isCallConv(MetaSig::GetCallingConvention(Signature(pSig, cSig)), IMAGE_CEE_CS_CALLCONV_FIELD));

        if (strcmp(szMember, pMD->GetName()) != 0)
        {
            // Name doesn't match
            return false;
        }

        PCCOR_SIGNATURE pTargetMethodSig;
        DWORD       cTargetMethodSig;

        pMD->GetSig(&pTargetMethodSig, &cTargetMethodSig);
        if (!MetaSig::CompareMethodSigs(pSig, cSig, pModule, NULL, pTargetMethodSig, cTargetMethodSig, pMD->GetModule(), NULL, FALSE))
        {
            // Sig doesn't match
            return false;
        }

        rid = RidFromToken(pMD->GetMemberDef());
    }

    if (RidFromToken(pMD->GetMemberDef()) != rid)
        return false;

    if (methodFlags & ENCODE_METHOD_SIG_MethodInstantiation)
    {
        uint32_t numGenericArgs;
        IfFailThrow(sig.GetData(&numGenericArgs));
        Instantiation inst = pMD->GetMethodInstantiation();
        if (numGenericArgs != inst.GetNumArgs())
            return false;

        for (uint32_t i = 0; i < numGenericArgs; i++)
        {
            PCCOR_SIGNATURE pSigArg;
            uint32_t cbSigArg;
            sig.GetSignature(&pSigArg, &cbSigArg);
            if (!ZapSig::CompareSignatureToTypeHandle(pSigArg, pOrigModule, inst[i], pZapSigContext))
                return false;

            IfFailThrow(sig.SkipExactlyOne());
        }
    }

    return true;
}

bool ReadyToRunInfo::GetPgoInstrumentationData(MethodDesc * pMD, BYTE** pAllocatedMemory, ICorJitInfo::PgoInstrumentationSchema**ppSchema, UINT *pcSchema, BYTE** pInstrumentationData)
{
    STANDARD_VM_CONTRACT;

    PCODE pEntryPoint = (PCODE)NULL;
#ifdef PROFILING_SUPPORTED
    BOOL fShouldSearchCache = TRUE;
#endif // PROFILING_SUPPORTED
    mdToken token = pMD->GetMemberDef();
    int rid = RidFromToken(token);
    if (rid == 0)
        return false;

    // If R2R code is disabled for this module, simply behave as if it is never found
    if (ReadyToRunCodeDisabled())
        return false;

    // TODO: (async) PGO support for async variants (https://github.com/dotnet/runtime/issues/121755)
    if (pMD->IsAsyncVariantMethod())
        return false;

    if (m_pgoInstrumentationDataHashtable.IsNull())
        return false;

    NativeHashtable::Enumerator lookup = m_pgoInstrumentationDataHashtable.Lookup(GetVersionResilientMethodHashCode(pMD));
    NativeParser entryParser;
    while (lookup.GetNext(entryParser))
    {
        PCCOR_SIGNATURE pBlob = (PCCOR_SIGNATURE)entryParser.GetBlob();
        SigPointer sig(pBlob);
        if (SigMatchesMethodDesc(pMD, sig, m_pModule))
        {
            // Get the updated SigPointer location, so we can calculate the size of the blob,
            // in order to skip the blob and find the entry point data.
            entryParser = NativeParser(entryParser.GetNativeReader(), entryParser.GetOffset() + (uint)(sig.GetPtr() - pBlob));
            uint32_t versionAndFlags = entryParser.GetUnsigned();
            const uint32_t flagsMask = 0x3;
            const uint32_t versionShift = 2;
            uint32_t flags = versionAndFlags & flagsMask;
            uint32_t version = versionAndFlags >> versionShift;

            // Only version 0 is supported
            if (version != 0)
                return false;

            uint offset = entryParser.GetOffset();

            if (flags == 1)
            {
                // Offset is correct already
            }
            else if (flags == 3)
            {
                // Adjust offset as relative pointer
                uint32_t val;
                m_nativeReader.DecodeUnsigned(offset, &val);
                offset -= val;
            }

            BYTE* instrumentationDataPtr = ((BYTE*)GetImage()->GetBase()) + offset;
            IMAGE_DATA_DIRECTORY * pPgoInstrumentationDataDir = m_pComposite->FindSection(ReadyToRunSectionType::PgoInstrumentationData);
            size_t maxSize = offset - pPgoInstrumentationDataDir->VirtualAddress + pPgoInstrumentationDataDir->Size;

            return SUCCEEDED(PgoManager::getPgoInstrumentationResultsFromR2RFormat(this, m_pModule, m_pModule->GetReadyToRunImage(), instrumentationDataPtr, maxSize, pAllocatedMemory, ppSchema, pcSchema, pInstrumentationData));
        }
    }

    return false;
}

void ReadyToRunInfo::RegisterResumptionStub(PCODE stubEntryPoint)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;
    ILStubCache* pStubCache = m_pModule->GetILStubCache();
    MethodTable* pStubMT = pStubCache->GetOrCreateStubMethodTable(m_pModule);
    LoaderAllocator* pLoaderAllocator = m_pModule->GetLoaderAllocator();

    // Resumption stub signature: object(object, ref byte)
    // This matches BuildResumptionStubSignature in jitinterface.cpp
    static const BYTE s_resumptionStubSig[] = {
        IMAGE_CEE_CS_CALLCONV_DEFAULT,   // regular calling convention - continuations are explicitly passed and returned
        2,                               // 2 arguments
        ELEMENT_TYPE_OBJECT,             // return type: object (continuation)
        ELEMENT_TYPE_OBJECT,             // arg0: object (continuation)
        ELEMENT_TYPE_BYREF,              // arg1: ref byte (result location)
        ELEMENT_TYPE_U1
    };

    // Use the entry point hashtable to check if another thread already registered a MethodDesc
    if (m_pCompositeInfo->GetMethodDescForEntryPointInNativeImage(stubEntryPoint) != NULL)
    {
#ifdef HAVE_GCCOVER
        MethodDesc::SetupGcCoverageForPrecompiledCode(stubEntryPoint);
#endif // HAVE_GCCOVER
        return;
    }

    MethodDesc* pStubMD = pStubCache->CreateR2RBackedILStub(
        pLoaderAllocator,
        pStubMT,
        stubEntryPoint,
        DynamicMethodDesc::StubAsyncResume,
        (PCCOR_SIGNATURE)s_resumptionStubSig,
        sizeof(s_resumptionStubSig),
        &amTracker);

#ifdef TARGET_WASMARCH
    // SetMethodDescForEntryPointInNativeImage needs to have the virtual IP
    uint32_t id = stubEntryPoint - m_pCompositeInfo->GetMinFunctionTableIndex();
    stubEntryPoint = R2RRelativeFunctionIndexToVirtualIP(id);
#endif
    // Register the stub's entry point so GC can find it during stack walks.
    // SetMethodDescForEntryPointInNativeImage handles the race - if another thread
    // already registered a MethodDesc for this entry point, ours is simply discarded
    // and the AllocMemTracker will back out the allocation on destruction.
    if (m_pCompositeInfo->SetMethodDescForEntryPointInNativeImage(stubEntryPoint, pStubMD))
    {
        amTracker.SuppressRelease();
    }
#ifdef HAVE_GCCOVER
    MethodDesc::SetupGcCoverageForPrecompiledCode(stubEntryPoint);
#endif // HAVE_GCCOVER
}

PCODE ReadyToRunInfo::GetEntryPoint(MethodDesc * pMD, PrepareCodeConfig* pConfig, BOOL fFixups)
{
    STANDARD_VM_CONTRACT;
#ifdef LOG_R2R_ENTRYPOINT
    SString tNamespace, tMethodName, tMethodSignature;
    SString tFullname;
    StackScratchBuffer scratch;
    const char* szFullName = "";
    bool printedStart = false;
#endif

    PCODE pEntryPoint = (PCODE)NULL;
#ifdef PROFILING_SUPPORTED
    BOOL fShouldSearchCache = TRUE;
#endif // PROFILING_SUPPORTED
    mdToken token = pMD->GetMemberDef();
    int rid = RidFromToken(token);
    if (rid == 0)
        goto done;
    // If R2R code is disabled for this module, simply behave as if it is never found
    if (ReadyToRunCodeDisabled())
        goto done;

    // Return-dropping and covariant forwarding async thunks are VM-synthesized. They share the
    // same metadata token and signature shape as a regular async variant, so the R2R lookup below
    // would incorrectly bind the thunk to the non-thunk's compiled code and bypass
    // the virtual dispatch the thunk performs. Crossgen2 does not emit R2R code for
    // these thunks; fall back to transient IL generation in the prestub.
    if (pMD->IsReturnDroppingThunk() || pMD->IsCovariantForwardingThunk())
        goto done;

    ETW::MethodLog::GetR2RGetEntryPointStart(pMD);

    uint offset;
    NativeReader* entryReader;
    entryReader = &m_nativeReader;
    // Async variants and unboxing stubs are stored in the instance methods table.
    if (pMD->HasClassOrMethodInstantiation()
        || pMD->IsAsyncVariantMethod()
        || pMD->IsUnboxingStub())
    {
        offset = (uint)-1;
        NativeHashtable instanceTables[2];
        instanceTables[0] = m_instMethodEntryPoints;
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
        if (m_hasAuxiliaryInstances && AuxiliaryEntryPointsActive())
        {
            NativeParser parser(&m_auxiliaryInstanceReader, 0);
            instanceTables[1] = NativeHashtable(parser);
        }
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
        for (uint tableIndex = 0; tableIndex < 2 && offset == (uint)-1; tableIndex++)
        {
            if (instanceTables[tableIndex].IsNull())
                continue;
            NativeHashtable::Enumerator lookup = instanceTables[tableIndex].Lookup(GetVersionResilientMethodHashCode(pMD));
            NativeParser entryParser;
            while (lookup.GetNext(entryParser))
            {
                PCCOR_SIGNATURE pBlob = (PCCOR_SIGNATURE)entryParser.GetBlob();
                SigPointer sig(pBlob);
                if (SigMatchesMethodDesc(pMD, sig, m_pModule))
                {
                    // Get the updated SigPointer location, so we can calculate the size of the blob,
                    // in order to skip the blob and find the entry point data.
                    offset = entryParser.GetOffset() + (uint)(sig.GetPtr() - pBlob);
                    entryReader = entryParser.GetNativeReader();
                    entryReader->ReadUInt8(offset);
                    break;
                }
            }
        }
    }
    else
    {
        if (!m_methodDefEntryPoints.TryGetAt(rid - 1, &offset))
            offset = (uint)-1;
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
        if (offset == (uint)-1 && m_hasAuxiliaryMethodDefs && AuxiliaryEntryPointsActive())
        {
            NativeArray auxiliaryMethods(&m_auxiliaryMethodDefReader, 0);
            if (auxiliaryMethods.TryGetAt(rid - 1, &offset))
                entryReader = &m_auxiliaryMethodDefReader;
        }
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
    }

#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
    if (offset == (uint)-1 && m_pAuxiliaryModuleMetadata != nullptr &&
        m_pAuxiliaryModuleMetadata->AuxiliaryModuleCount != 0 && !AuxiliaryEntryPointsActive())
    {
        if (pMD->GetModule() == m_pModule ||
            (m_hasAuxiliaryInstances && (pMD->HasClassOrMethodInstantiation() ||
                pMD->IsAsyncVariantMethod() || pMD->IsUnboxingStub())))
        {
            RecordAuxiliaryActivationFlag(m_pModule, pMD, pConfig,
                m_pAuxiliaryModuleMetadata->GetAuxiliaryEntryPointsActivationFlag());
        }
        goto done;
    }
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES

    if (offset == (uint)-1)
        goto done;

#ifdef PROFILING_SUPPORTED
        {
            BEGIN_PROFILER_CALLBACK(CORProfilerTrackCacheSearches());
            (&g_profControlBlock)->
                JITCachedFunctionSearchStarted((FunctionID)pMD, &fShouldSearchCache);
            END_PROFILER_CALLBACK();
        }
        if (!fShouldSearchCache)
        {
            if (pConfig != nullptr)
                pConfig->SetProfilerRejectedPrecompiledCode();
            goto done;
        }
        if (CORProfilerTrackTransitions() && pMD->HasUnmanagedCallersOnlyAttribute())
        {
            if (pConfig != nullptr)
                pConfig->SetProfilerRejectedPrecompiledCode();
            goto done;
        }
#endif // PROFILING_SUPPORTED

    uint id;
    bool hasFixups;
    id = DecodeEntryPoint(entryReader, &offset, &hasFixups);
    if (!IsRuntimeFunctionActive(id, pMD, pConfig))
        goto done;

    if (hasFixups && fFixups)
    {
        BOOL mayUsePrecompiledPInvokeMethods = TRUE;
        mayUsePrecompiledPInvokeMethods = pConfig == nullptr || !pConfig->IsForMulticoreJit();

        if (!m_pModule->FixupDelayList(dac_cast<TADDR>(entryReader->GetBlob(offset)), mayUsePrecompiledPInvokeMethods))
        {
            if (pConfig != nullptr)
                pConfig->SetReadyToRunRejectedPrecompiledCode();
            goto done;
        }
    }

#ifndef FEATURE_PORTABLE_ENTRYPOINTS
    pEntryPoint = dac_cast<TADDR>(GetImage()->GetBase()) + RUNTIME_FUNCTION__BeginAddress(&m_pRuntimeFunctions[id]);
#ifdef TARGET_ARM
    pEntryPoint |= THUMB_CODE;
#endif // TARGET_ARM
    m_pCompositeInfo->SetMethodDescForEntryPointInNativeImage(pEntryPoint, pMD);
#else
    // When we have portable entrypoints enabled, the R2R image contains actual entrypoints.
#ifdef FEATURE_TIERED_COMPILATION
#error "Portable entry points are not currently supported with tiered compilation, as the interaction between the two is not yet fully worked out."
#endif
#ifdef TARGET_WASMARCH
    void* actualEntryPoint;
    actualEntryPoint = reinterpret_cast<void *>(static_cast<uintptr_t>(GetMinFunctionTableIndex()) + id);
    PCODE virtualEntrypointIP;
    virtualEntrypointIP = R2RRelativeFunctionIndexToVirtualIP(id);
    pEntryPoint = pMD->GetTemporaryEntryPoint();
    PortableEntryPoint::SetActualCode(pEntryPoint, actualEntryPoint);
    m_pCompositeInfo->SetMethodDescForEntryPointInNativeImage(virtualEntrypointIP, pMD);
#else
#error "ReadyToRun and PortableEntryPoints are not currently compatible on non-WASM targets, as the R2R image layout would need to be changed to support this scenario."
#endif
#endif

#ifdef HAVE_GCCOVER
    // Instrument before any caller can publish or execute the entry point.
    MethodDesc::SetupGcCoverageForPrecompiledCode(pEntryPoint);
#endif // HAVE_GCCOVER

#ifdef PROFILING_SUPPORTED
        {
            BEGIN_PROFILER_CALLBACK(CORProfilerTrackCacheSearches());
            (&g_profControlBlock)->
                JITCachedFunctionSearchFinished((FunctionID)pMD, COR_PRF_CACHED_FUNCTION_FOUND);
            END_PROFILER_CALLBACK();
        }
#endif // PROFILING_SUPPORTED

    if (g_pDebugInterface != NULL && pConfig != nullptr)
    {
        g_pDebugInterface->JITComplete(pConfig->GetCodeVersion(), pEntryPoint);
    }

done:
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
    if (pEntryPoint != (PCODE)NULL && pConfig != nullptr)
        pConfig->SetAuxiliaryActivationFlag(nullptr);
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
    if (ETW_EVENT_ENABLED(MICROSOFT_WINDOWS_DOTNETRUNTIME_PROVIDER_DOTNET_Context, R2RGetEntryPoint))
    {
        ETW::MethodLog::GetR2RGetEntryPoint(pMD, pEntryPoint);
    }

    return pEntryPoint;
}

void ReadyToRunInfo::MethodIterator::ParseGenericMethodSignatureAndRid(uint *pOffset, RID *pRid)
{
    _ASSERTE(!m_genericParser.IsNull());

    HRESULT hr = S_OK;
    *pOffset = -1;
    *pRid = -1;

    PCCOR_SIGNATURE pBlob = (PCCOR_SIGNATURE)m_genericParser.GetBlob();
    SigPointer sig(pBlob);

    uint32_t methodFlags = 0;
    // Skip the signature so we can get to the offset
    hr = sig.GetData(&methodFlags);
    if (FAILED(hr))
    {
        return;
    }

    _ASSERTE((methodFlags & ENCODE_METHOD_SIG_SlotInsteadOfToken) == 0);
    _ASSERTE(((methodFlags & (ENCODE_METHOD_SIG_MemberRefToken | ENCODE_METHOD_SIG_UpdateContext)) == 0) ||
             ((methodFlags & (ENCODE_METHOD_SIG_MemberRefToken | ENCODE_METHOD_SIG_UpdateContext)) == (ENCODE_METHOD_SIG_MemberRefToken | ENCODE_METHOD_SIG_UpdateContext)));

    if ( methodFlags & ENCODE_METHOD_SIG_UpdateContext)
    {
        uint32_t updatedModuleIndex;
        IfFailThrow(sig.GetData(&updatedModuleIndex));
    }

    if (methodFlags & ENCODE_METHOD_SIG_OwnerType)
    {
        hr = sig.SkipExactlyOne();
        if (FAILED(hr))
        {
            return;
        }
    }

    hr = sig.GetData(pRid);
    if (FAILED(hr))
    {
        return;
    }

    if (methodFlags & ENCODE_METHOD_SIG_MethodInstantiation)
    {
        uint32_t numGenericArgs;
        hr = sig.GetData(&numGenericArgs);
        if (FAILED(hr))
        {
            return;
        }

        for (DWORD i = 0; i < numGenericArgs; i++)
        {
            hr = sig.SkipExactlyOne();
            if (FAILED(hr))
            {
                return;
            }
        }
    }

    // Now that we have the size of the signature we can grab the offset and decode it
    PCCOR_SIGNATURE pSigNew;
    uint32_t cbSigNew;
    sig.GetSignature(&pSigNew, &cbSigNew);

    m_genericCurrentSig = pBlob;
    *pOffset = m_genericParser.GetOffset() + (uint)(pSigNew - pBlob);
}

BOOL ReadyToRunInfo::MethodIterator::Next()
{
    CONTRACTL
    {
        GC_TRIGGERS;
        THROWS;
        MODE_ANY;
    }
    CONTRACTL_END;

    if (m_pInfo->ReadyToRunCodeDisabled())
        return FALSE;

    // Each partition is enumerated once. Unloaded partitions are skipped without
    // reading their reserved (and still zero-filled) bytes.
    while (m_tableIndex < 4)
    {
        if (!m_tableInitialized)
        {
            m_currentReader = &m_pInfo->m_nativeReader;
            m_methodDefIndex = -1;
            if (m_tableIndex == 0)
                m_currentMethodDefs = m_pInfo->m_methodDefEntryPoints;
            else if (m_tableIndex == 2)
                m_currentInstances = m_pInfo->m_instMethodEntryPoints;
            else
            {
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
                if (!m_pInfo->AuxiliaryEntryPointsActive())
                {
                    m_tableIndex++;
                    continue;
                }
                if (m_tableIndex == 1 && m_pInfo->m_hasAuxiliaryMethodDefs)
                {
                    m_currentReader = &m_pInfo->m_auxiliaryMethodDefReader;
                    m_currentMethodDefs = NativeArray(m_currentReader, 0);
                }
                else if (m_tableIndex == 3 && m_pInfo->m_hasAuxiliaryInstances)
                {
                    m_currentReader = &m_pInfo->m_auxiliaryInstanceReader;
                    NativeParser parser(m_currentReader, 0);
                    m_currentInstances = NativeHashtable(parser);
                }
                else
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
                {
                    m_tableIndex++;
                    continue;
                }
            }
            if (m_tableIndex >= 2)
            {
                m_genericEnum = NativeHashtable::AllEntriesEnumerator(m_currentInstances.IsNull() ?
                    nullptr : &m_currentInstances);
            }
            m_tableInitialized = true;
        }

        bool found = false;
        if (m_tableIndex < 2)
        {
            while (++m_methodDefIndex < static_cast<int>(m_currentMethodDefs.GetCount()))
            {
                if (m_currentMethodDefs.TryGetAt(m_methodDefIndex, &m_currentOffset))
                {
                    if (m_tableIndex == 1)
                    {
                        uint primaryOffset;
                        if (m_pInfo->m_methodDefEntryPoints.TryGetAt(m_methodDefIndex, &primaryOffset))
                            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
                    }
                    found = true;
                    break;
                }
            }
        }
        else
        {
            m_genericParser = m_genericEnum.GetNext();
            if (!m_genericParser.IsNull())
            {
                ParseGenericMethodSignatureAndRid(&m_genericCurrentOffset, &m_genericCurrentRid);
                if (m_genericCurrentOffset == static_cast<uint>(-1))
                    COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
                m_currentOffset = m_genericCurrentOffset;
                found = true;
            }
        }
        if (found)
        {
            uint offset = m_currentOffset;
            bool hasFixups;
            uint id = m_pInfo->DecodeEntryPoint(m_currentReader, &offset, &hasFixups);
            if (m_pInfo->IsRuntimeFunctionActive(id))
                return TRUE;
        }
        else
        {
            m_tableIndex++;
            m_tableInitialized = false;
        }
    }

    return FALSE;
}

MethodDesc * ReadyToRunInfo::MethodIterator::GetMethodDesc()
{
    STANDARD_VM_CONTRACT;

    mdMethodDef methodToken = mdTokenNil;
    if (m_tableIndex < 2)
    {
        methodToken = mdtMethodDef | (m_methodDefIndex + 1);
        return MemberLoader::GetMethodDescFromMethodDef(m_pInfo->m_pModule, methodToken, FALSE);
    }
    else
    {
        _ASSERTE(m_genericCurrentOffset > 0 && m_genericCurrentSig != NULL);
        return ZapSig::DecodeMethod(m_pInfo->m_pModule, m_pInfo->m_pModule, m_genericCurrentSig);
    }

}

MethodDesc * ReadyToRunInfo::MethodIterator::GetMethodDesc_NoRestore()
{
    CONTRACTL
    {
        GC_TRIGGERS;
        THROWS;
        MODE_ANY;
    }
    CONTRACTL_END;

    uint offset = m_currentOffset;
    bool hasFixups;
    uint id = m_pInfo->DecodeEntryPoint(m_currentReader, &offset, &hasFixups);
    if (!m_pInfo->IsRuntimeFunctionActive(id))
        return nullptr;
#ifdef TARGET_WASMARCH
    PCODE pEntryPoint = m_pInfo->R2RRelativeFunctionIndexToVirtualIP(id);
#else
    PCODE pEntryPoint = dac_cast<TADDR>(m_pInfo->GetImage()->GetBase()) + RUNTIME_FUNCTION__BeginAddress(&m_pInfo->m_pRuntimeFunctions[id]);
#endif

    return m_pInfo->GetMethodDescForEntryPoint(pEntryPoint);
}

PCODE ReadyToRunInfo::MethodIterator::GetMethodStartAddress()
{
    STANDARD_VM_CONTRACT;

    PCODE ret = m_pInfo->GetEntryPoint(GetMethodDesc(), NULL, FALSE);
    return ret;
}

DWORD ReadyToRunInfo::GetFieldBaseOffset(MethodTable * pMT)
{
    STANDARD_VM_CONTRACT;

    DWORD dwAlignment = DATA_ALIGNMENT;
    DWORD dwOffsetBias = 0;
#ifdef FEATURE_64BIT_ALIGNMENT
    dwOffsetBias = 4;
    if (pMT->RequiresAlign8())
        dwAlignment = 8;
#endif

    MethodTable * pParentMT = pMT->GetParentMethodTable();
    DWORD dwCumulativeInstanceFieldPos = (pParentMT != NULL) ? pParentMT->GetNumInstanceFieldBytes() : 0;

    dwCumulativeInstanceFieldPos += dwOffsetBias;

    dwCumulativeInstanceFieldPos = (DWORD)ALIGN_UP(dwCumulativeInstanceFieldPos, dwAlignment);

    return OBJECT_SIZE + dwCumulativeInstanceFieldPos - dwOffsetBias;
}

BOOL ReadyToRunInfo::IsImageVersionAtLeast(int majorVersion, int minorVersion)
{
    LIMITED_METHOD_CONTRACT;
    return (m_pHeader->MajorVersion == majorVersion && m_pHeader->MinorVersion >= minorVersion) ||
        (m_pHeader->MajorVersion > majorVersion);

}

static DWORD s_wellKnownAttributeHashes[(DWORD)WellKnownAttribute::CountOfWellKnownAttributes];

bool ReadyToRunInfo::MayHaveCustomAttribute(WellKnownAttribute attribute, mdToken token)
{
    UINT32 hash = 0;
    UINT16 fingerprint = 0;
    if (!m_attributesPresence.HashComputationImmaterial())
    {
        DWORD wellKnownHash = s_wellKnownAttributeHashes[(DWORD)attribute];
        if (wellKnownHash == 0)
        {
            // TODO, investigate using constexpr to compute string hashes at compile time initially
            s_wellKnownAttributeHashes[(DWORD)attribute] = wellKnownHash = ComputeNameHashCode(GetWellKnownAttributeName(attribute));
        }

        hash = CombineTwoValuesIntoHash<xxHashVersionResilientTraits>(wellKnownHash, token);
        fingerprint = hash >> 16;
    }

    return m_attributesPresence.MayExist(hash, fingerprint);
}

void ReadyToRunInfo::DisableCustomAttributeFilter()
{
    m_attributesPresence.DisableFilter();
}

namespace
{
    enum class TypeMapState : uint32_t
    {
        RuntimeAttributeFallback = 0,
        PrecomputedFixups = 1,
        PrecomputedFixupsAndTypeNames = 2,
    };

    TypeHandle GetTypeHandleForNativeFormatFixupReference(PTR_ReadyToRunInfo pR2RInfo, PTR_Module pModule, uint32_t importSection, uint32_t fixupIndex)
    {
        STANDARD_VM_CONTRACT;

        COUNT_T countImportSections;
        PTR_READYTORUN_IMPORT_SECTION pImportSections = pR2RInfo->GetImportSections(&countImportSections);

        if (importSection >= countImportSections)
        {
            _ASSERTE(!"Malformed PGO type or method handle data");
            return TypeHandle();
        }

        PTR_READYTORUN_IMPORT_SECTION pImportSection = &pImportSections[importSection];
        COUNT_T cbData;
        TADDR pData = pR2RInfo->GetImage()->GetDirectoryData(&pImportSection->Section, &cbData);
        if (fixupIndex >= cbData / sizeof(TADDR))
        {
            _ASSERTE(!"Malformed type map fixup index out of bounds");
            return TypeHandle();
        }
        PTR_SIZE_T fixupAddress = dac_cast<PTR_SIZE_T>(pData + fixupIndex * sizeof(TADDR));
        if (!pModule->FixupNativeEntry(pImportSections + importSection, fixupIndex, fixupAddress))
        {
            return TypeHandle();
        }

        return *(TypeHandle*)fixupAddress;
    }

    bool TryGetPrecachedTypeMap(
        PTR_ReadyToRunInfo pR2RInfo,
        PTR_Module pModule,
        NativeHashtable& typeMaps,
        MethodTable* pGroupType,
        NativeHashtable* pTypeMap,
        NativeParser* pNamedEntries)
    {
        STANDARD_VM_CONTRACT;

        _ASSERTE(pGroupType != nullptr);
        _ASSERTE(pTypeMap != nullptr);
        _ASSERTE(pNamedEntries != nullptr);

        if (typeMaps.IsNull())
        {
            return false;
        }

        UINT32 hash = GetVersionResilientTypeHashCode(pGroupType);
        NativeHashtable::Enumerator lookup = typeMaps.Lookup(hash);
        NativeParser entryParser;
        while (lookup.GetNext(entryParser))
        {
            uint32_t importSection = entryParser.GetUnsigned();
            uint32_t fixupIndex = entryParser.GetUnsigned();
            TypeHandle typeHandle = GetTypeHandleForNativeFormatFixupReference(pR2RInfo, pModule, importSection, fixupIndex);
            if (typeHandle != TypeHandle(pGroupType))
            {
                continue;
            }

            TypeMapState state = static_cast<TypeMapState>(entryParser.GetUnsigned());
            if (state == TypeMapState::RuntimeAttributeFallback)
            {
                return false;
            }

            if (state != TypeMapState::PrecomputedFixups &&
                state != TypeMapState::PrecomputedFixupsAndTypeNames)
            {
                COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
            }

            *pTypeMap = NativeHashtable(entryParser);
            *pNamedEntries = state == TypeMapState::PrecomputedFixupsAndTypeNames
                ? pTypeMap->GetParserAfterTable()
                : NativeParser();
            return true;
        }

        return false;
    }

    Module* GetModuleForNativeFormatFixupReference(PTR_ReadyToRunInfo pR2RInfo, PTR_Module pModule, uint32_t importSection, uint32_t fixupIndex)
    {
        STANDARD_VM_CONTRACT;

        COUNT_T countImportSections;
        PTR_READYTORUN_IMPORT_SECTION pImportSections = pR2RInfo->GetImportSections(&countImportSections);

        if (importSection >= countImportSections)
        {
            _ASSERTE(!"Malformed PGO type or method handle data");
            return nullptr;
        }

        PTR_READYTORUN_IMPORT_SECTION pImportSection = &pImportSections[importSection];
        COUNT_T cbData;
        TADDR pData = pR2RInfo->GetImage()->GetDirectoryData(&pImportSection->Section, &cbData);
        if (fixupIndex >= cbData / sizeof(TADDR))
        {
            _ASSERTE(!"Malformed type map fixup index out of bounds");
            return nullptr;
        }
        PTR_SIZE_T fixupAddress = dac_cast<PTR_SIZE_T>(pData + fixupIndex * sizeof(TADDR));
        if (!pModule->FixupNativeEntry(pImportSections + importSection, fixupIndex, fixupAddress))
        {
            return nullptr;
        }

        return *(Module**)fixupAddress;
    }
}

bool ReadyToRunInfo::TryGetPrecachedExternalTypeMap(MethodTable* pGroupType, NativeHashtable* pTypeMap, NativeParser* pNamedEntries)
{
    STANDARD_VM_CONTRACT;
    return TryGetPrecachedTypeMap(this, m_pModule, m_externalTypeMaps, pGroupType, pTypeMap, pNamedEntries);
}

bool ReadyToRunInfo::HasPrecachedExternalTypeMap(MethodTable* pGroupTypeMT)
{
    STANDARD_VM_CONTRACT;

    NativeHashtable typeMap;
    NativeParser namedEntries;
    return TryGetPrecachedExternalTypeMap(pGroupTypeMT, &typeMap, &namedEntries);
}

TypeHandle ReadyToRunInfo::FindPrecachedExternalTypeMapEntry(MethodTable* pGroupType, LPCUTF8 pKey)
{
    STANDARD_VM_CONTRACT;

    _ASSERTE(pGroupType != nullptr);
    NativeHashtable typeMapTable;
    NativeParser namedEntries;
    if (!TryGetPrecachedExternalTypeMap(pGroupType, &typeMapTable, &namedEntries))
    {
        return TypeHandle();
    }

    uint32_t keyLen = (uint32_t)strlen(pKey);
    UINT32 typeArgHash = ComputeNameHashCode(pKey, keyLen);
    NativeHashtable::Enumerator typeMapLookup = typeMapTable.Lookup(typeArgHash);
    NativeParser typeMapEntryParser;
    while (typeMapLookup.GetNext(typeMapEntryParser))
    {
        if (typeMapEntryParser.StringEquals(pKey, keyLen))
        {
            typeMapEntryParser.SkipString();
            uint32_t importSection = typeMapEntryParser.GetUnsigned();
            uint32_t fixupIndex = typeMapEntryParser.GetUnsigned();
            return GetTypeHandleForNativeFormatFixupReference(this, m_pModule, importSection, fixupIndex);
        }
    }

    return TypeHandle();
}

bool ReadyToRunInfo::CheckForUniqueExternalTypeMapKeys(MethodTable* pGroupType, ExternalTypeNameHash* pHash)
{
    STANDARD_VM_CONTRACT;

    NativeHashtable typeMapTable;
    NativeParser namedEntries;
    if (!TryGetPrecachedExternalTypeMap(pGroupType, &typeMapTable, &namedEntries))
    {
        return true;
    }

    NativeHashtable::AllEntriesEnumerator allEntries(&typeMapTable);
    for (NativeParser typeMapEntryParser = allEntries.GetNext(); !typeMapEntryParser.IsNull(); typeMapEntryParser = allEntries.GetNext())
    {
        LPCUTF8 string;
        uint32_t stringLength;
        typeMapEntryParser.GetString((PTR_CBYTE*)&string, &stringLength);

        StringWithLength key = {string, stringLength};
        if (pHash->LookupPtr(key) != nullptr)
        {
            return false;
        }
        pHash->Add(key);
    }

    if (!namedEntries.IsNull())
    {
        uint32_t count = namedEntries.GetUnsigned();
        for (uint32_t i = 0; i < count; i++)
        {
            LPCUTF8 string;
            uint32_t stringLength;
            namedEntries.GetString((PTR_CBYTE*)&string, &stringLength);
            namedEntries.SkipString();

            StringWithLength key = {string, stringLength};
            if (pHash->LookupPtr(key) != nullptr)
            {
                return false;
            }
            pHash->Add(key);
        }
    }

    return true;
}

bool ReadyToRunInfo::TryGetPrecachedProxyTypeMap(MethodTable* pGroupType, NativeHashtable* pTypeMap, NativeParser* pNamedEntries)
{
    STANDARD_VM_CONTRACT;
    return TryGetPrecachedTypeMap(this, m_pModule, m_proxyTypeMaps, pGroupType, pTypeMap, pNamedEntries);
}

bool ReadyToRunInfo::HasPrecachedProxyTypeMap(MethodTable* pGroupType)
{
    STANDARD_VM_CONTRACT;

    NativeHashtable typeMap;
    NativeParser namedEntries;
    return TryGetPrecachedProxyTypeMap(pGroupType, &typeMap, &namedEntries);
}

TypeHandle ReadyToRunInfo::FindPrecachedProxyTypeMapEntry(MethodTable* pGroupType, TypeHandle key)
{
    STANDARD_VM_CONTRACT;

    _ASSERTE(pGroupType != nullptr);
    NativeHashtable typeMapTable;
    NativeParser namedEntries;
    if (!TryGetPrecachedProxyTypeMap(pGroupType, &typeMapTable, &namedEntries))
    {
        return TypeHandle();
    }

    UINT32 typeArgHash = GetVersionResilientTypeHashCode(key);
    NativeHashtable::Enumerator typeMapLookup = typeMapTable.Lookup(typeArgHash);
    NativeParser typeMapEntryParser;
    while (typeMapLookup.GetNext(typeMapEntryParser))
    {
        uint32_t keyImportSection = typeMapEntryParser.GetUnsigned();
        uint32_t keyFixupIndex = typeMapEntryParser.GetUnsigned();
        TypeHandle keyTypeHandle = GetTypeHandleForNativeFormatFixupReference(this, m_pModule, keyImportSection, keyFixupIndex);
        if (keyTypeHandle != key)
        {
            continue;
        }

        uint32_t resultImportSection = typeMapEntryParser.GetUnsigned();
        uint32_t resultFixupIndex = typeMapEntryParser.GetUnsigned();
        return GetTypeHandleForNativeFormatFixupReference(this, m_pModule, resultImportSection, resultFixupIndex);
    }

    return TypeHandle();
}

bool ReadyToRunInfo::HasTypeMapAssemblyTargets(MethodTable* pGroupType, COUNT_T* pCount)
{
    STANDARD_VM_CONTRACT;
    _ASSERTE(pGroupType != nullptr);
    if (m_typeMapAssemblyTargets.IsNull())
    {
        return false;
    }
    UINT32 hash = GetVersionResilientTypeHashCode(pGroupType);
    NativeHashtable::Enumerator lookup = m_typeMapAssemblyTargets.Lookup(hash);
    NativeParser entryParser;
    while (lookup.GetNext(entryParser))
    {
        uint32_t importSection = entryParser.GetUnsigned();
        uint32_t fixupIndex = entryParser.GetUnsigned();
        TypeHandle typeHandle = GetTypeHandleForNativeFormatFixupReference(this, m_pModule, importSection, fixupIndex);
        if (typeHandle == TypeHandle(pGroupType))
        {
            *pCount = entryParser.GetUnsigned();
            return true;
        }
    }

    return false;
}

COUNT_T ReadyToRunInfo::GetTypeMapAssemblyTargets(MethodTable* pGroupType, Module** pTargetModules, COUNT_T count)
{
    STANDARD_VM_CONTRACT;
    _ASSERTE(pGroupType != nullptr);
    if (m_typeMapAssemblyTargets.IsNull())
    {
        return 0;
    }

    UINT32 hash = GetVersionResilientTypeHashCode(pGroupType);
    NativeHashtable::Enumerator lookup = m_typeMapAssemblyTargets.Lookup(hash);
    NativeParser entryParser;
    while (lookup.GetNext(entryParser))
    {
        uint32_t importSection = entryParser.GetUnsigned();
        uint32_t fixupIndex = entryParser.GetUnsigned();
        TypeHandle typeHandle = GetTypeHandleForNativeFormatFixupReference(this, m_pModule, importSection, fixupIndex);
        if (typeHandle != TypeHandle(pGroupType))
        {
            continue;
        }

        COUNT_T numTargets = entryParser.GetUnsigned();
        COUNT_T resultCount = min(numTargets, count);
        for (COUNT_T i = 0; i < resultCount; i++)
        {
            uint32_t moduleImportSection = entryParser.GetUnsigned();
            uint32_t moduleFixupIndex = entryParser.GetUnsigned();
            pTargetModules[i] = GetModuleForNativeFormatFixupReference(this, m_pModule, moduleImportSection, moduleFixupIndex);
        }

        return resultCount;
    }

    return 0;
}

class NativeManifestModule : public ModuleBase
{
    IMDInternalImport* m_pMDImport;
    ReadyToRunInfo *m_pReadyToRunInfo;
    Module* m_pILModule;

    // Mapping of ModuleRef token to Module *
    LookupMap<PTR_Module>           m_ModuleReferencesMap;
public:

    NativeManifestModule(LoaderAllocator* pLoaderAllocator, IMDInternalImport *pManifestMetadata, Module* pModule, AllocMemTracker *pamTracker)
    {
        // NOTE: Composite images will not set m_pILModule to anything other than NULL. This implies that cross module
        // type loading outside of System.Private.CoreLib is not supported
        m_pILModule = pModule;
        m_loaderAllocator = pLoaderAllocator;
        m_pMDImport = pManifestMetadata;
        m_LookupTableCrst.Init(CrstModuleLookupTable, CrstFlags(CRST_UNSAFE_ANYMODE | CRST_DEBUGGER_THREAD));
        {
            // Get the number of AssemblyReferences in the map
            m_ManifestModuleReferencesMap.dwCount = pManifestMetadata->GetCountWithTokenKind(mdtAssemblyRef)+1;

            // Get # ModuleRefs
            m_ModuleReferencesMap.dwCount = pManifestMetadata->GetCountWithTokenKind(mdtModuleRef)+1;

            // Get # TypeRefs
            m_TypeRefToMethodTableMap.dwCount = pManifestMetadata->GetCountWithTokenKind(mdtTypeRef)+1;

            // Get # of MemberRefs
            m_MemberRefMap.dwCount = pManifestMetadata->GetCountWithTokenKind(mdtMemberRef)+1;

            S_SIZE_T nTotal;
            nTotal += m_ManifestModuleReferencesMap.dwCount;
            nTotal += m_ModuleReferencesMap.dwCount;
            nTotal += m_TypeRefToMethodTableMap.dwCount;
            nTotal += m_MemberRefMap.dwCount;
            PTR_TADDR pTable = (PTR_TADDR)pamTracker->Track(pLoaderAllocator->GetLowFrequencyHeap()->AllocMem(nTotal * S_SIZE_T(sizeof(TADDR))));

            // Note: Memory allocated on loader heap is zero filled
            // memset(pTable, 0, nTotal * sizeof(void*));

            m_ManifestModuleReferencesMap.pNext  = NULL;
            m_ManifestModuleReferencesMap.supportedFlags = MANIFEST_MODULE_MAP_ALL_FLAGS;
            m_ManifestModuleReferencesMap.pTable = pTable;

            m_ModuleReferencesMap.pNext  = NULL;
            m_ModuleReferencesMap.supportedFlags = NO_MAP_FLAGS;
            m_ModuleReferencesMap.pTable = &m_ManifestModuleReferencesMap.pTable[m_ManifestModuleReferencesMap.dwCount];

            m_TypeRefToMethodTableMap.pNext  = NULL;
            m_TypeRefToMethodTableMap.supportedFlags = TYPE_REF_MAP_ALL_FLAGS;
            m_TypeRefToMethodTableMap.pTable = &m_ModuleReferencesMap.pTable[m_ModuleReferencesMap.dwCount];

            m_MemberRefMap.pNext = NULL;
            m_MemberRefMap.supportedFlags = MEMBER_REF_MAP_ALL_FLAGS;
            m_MemberRefMap.pTable = &m_TypeRefToMethodTableMap.pTable[m_TypeRefToMethodTableMap.dwCount];
        }
    }

    IMDInternalImport *GetMDImport() const final
    {
        return m_pMDImport;
    }

    PTR_Module LookupModule(mdToken kFile) final
    {
        return GetModuleIfLoaded(kFile);
    }

    Assembly * LoadAssemblyImpl(mdAssemblyRef kAssemblyRef) final
    {
        STANDARD_VM_CONTRACT;
        // Since we can only load via ModuleRef, this should never fail unless the module is improperly formatted
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
    }

    // Decompose a null terminated moduleName into a pointer to an internal assemblyName, the length of that, and the associate module index
    // and return true if it can be decomposed.
    bool DecomposeModuleRef(LPCSTR moduleName, LPCSTR* pAssemblyName, size_t *pAssemblyNameLen, uint32_t *pIndex)
    {
        if (moduleName[0] != '#')
            return false;

        LPCSTR colonAddress = strchr(moduleName, ':');
        if (colonAddress == NULL)
            return false;

        uint32_t index = 0;
        LPCSTR numberCur = colonAddress + 1;

        // Some number must be specified
        if (*numberCur == '\0')
            return false;

        while (*numberCur != '\0')
        {
            if (index > 100000)
                return false; // Check to make sure we stay in a reasonable range for a module index.

            index = index * 10;
            char numberChar = *numberCur;
            if (numberChar < '0' || numberChar > '9')
                return false;

            index += numberChar - '0';
            numberCur++;
        }

        *pIndex = index;
        *pAssemblyNameLen = colonAddress - moduleName - 1;
        *pAssemblyName = moduleName + 1;
        return true;
    }

    // Find the assemblyRef with a given simple name in a module, or return mdTokenNil
    HRESULT GetAssemblyRefTokenOfIndirectDependency(Module* module, LPCSTR assemblyName, size_t assemblyNameLen, mdToken *pAssemblyRef)
    {
        auto pMDImport = module->GetMDImport();
        //Get the assembly refs.
        HENUMInternalHolder hEnumTypeRefs(pMDImport);
        mdToken assemblyRef = mdTokenNil;
        HRESULT hr;

        hEnumTypeRefs.EnumAllInit(mdtAssemblyRef);
        while (hEnumTypeRefs.EnumNext(&assemblyRef))
        {
            LPCSTR name;
            IfFailRet(pMDImport->GetAssemblyRefProps(assemblyRef, NULL, NULL, &name, NULL, NULL, NULL, NULL));
            size_t strIndex = 0;
            bool nameCompareFailed = false;
            for (; strIndex < assemblyNameLen; strIndex++)
            {
                if (name[strIndex] != assemblyName[strIndex])
                {
                    nameCompareFailed = true;
                    break;
                }
            }

            // The loop above checks everything up to the null terminator
            if (name[strIndex] != '\0')
                nameCompareFailed = true;

            if (nameCompareFailed)
            {
                continue;
            }

            *pAssemblyRef = assemblyRef;
            return S_OK;
        }

        *pAssemblyRef = mdTokenNil;
        return S_FALSE;
    }
    Module *GetModuleIfLoaded(mdFile kFile) final
    {
        CONTRACTL
        {
            INSTANCE_CHECK;
            NOTHROW;
            GC_NOTRIGGER;
            MODE_ANY;
            PRECONDITION(TypeFromToken(kFile) == mdtFile
                        || TypeFromToken(kFile) == mdtModuleRef);
            SUPPORTS_DAC;
        }
        CONTRACTL_END;

        // Native manifest module functionality isn't actually multi-module assemblies, and File tokens are not useable
        if (TypeFromToken(kFile) == mdtFile)
            return NULL;

        _ASSERTE(TypeFromToken(kFile) == mdtModuleRef);
        Module* module = m_ModuleReferencesMap.GetElement(RidFromToken(kFile));
        if (module != NULL)
            {
                return module;
            }

        LPCSTR moduleName;
        if (FAILED(GetMDImport()->GetModuleRefProps(kFile, &moduleName)))
        {
            return NULL;
        }

        LPCSTR assemblyNameInModuleRef;
        size_t assemblyNameLen;
        uint32_t index;

        if (strcmp(moduleName, "System.Private.CoreLib") == 0)
        {
            // Special handling for CoreLib
            module = SystemDomain::SystemModule();
        }
        else if (DecomposeModuleRef(moduleName, &assemblyNameInModuleRef, &assemblyNameLen, &index))
        {
            // This disable cross module inlining beyond System.Private.CoreLib for composite images
            if (m_pILModule == NULL)
                return NULL;

            auto moduleBase = m_pILModule->GetModuleFromIndexIfLoaded(index);
            _ASSERTE(moduleBase == NULL || moduleBase->IsFullModule());
            module = static_cast<Module*>(moduleBase);

            if (module != NULL)
            {
                if (assemblyNameLen != 0) // #:<num> is a direct reference to a module index, #<assemblyName>:<num> is indirect
                {
                    mdToken assemblyRef;
                    if (FAILED(GetAssemblyRefTokenOfIndirectDependency(module, assemblyNameInModuleRef, assemblyNameLen, &assemblyRef)))
                    {
                        return NULL;
                    }

                    if (assemblyRef == mdTokenNil)
                    {
                        module = NULL;
                    }
                    else
                    {
                        auto assemblyOfFinalModule = module->GetAssemblyIfLoaded(assemblyRef);
                        if (assemblyOfFinalModule != NULL)
                            module = assemblyOfFinalModule->GetModule();
                    }
                }
            }
        }

#ifndef DACCESS_COMPILE
        if (module != NULL)
            m_ModuleReferencesMap.TrySetElement(RidFromToken(kFile), module);
#endif
        return module;
    }

    Module *LoadModule(mdFile kFile) final
    {
        // Native manifest module functionality isn't actually multi-module assemblies, and File tokens are not useable
        if (TypeFromToken(kFile) == mdtFile)
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);

        _ASSERTE(TypeFromToken(kFile) == mdtModuleRef);
        Module* module = m_ModuleReferencesMap.GetElement(RidFromToken(kFile));
        if (module != NULL)
            return module;

        LPCSTR moduleName;
        if (FAILED(GetMDImport()->GetModuleRefProps(kFile, &moduleName)))
        {
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
        }

        LPCSTR assemblyNameInModuleRef;
        size_t assemblyNameLen;
        uint32_t index;
        if (strcmp(moduleName, "System.Private.CoreLib") == 0)
        {
            // Special handling for CoreLib
            module = SystemDomain::SystemModule();
        }
        else if (DecomposeModuleRef(moduleName, &assemblyNameInModuleRef, &assemblyNameLen, &index))
        {
            // This disable cross module inlining beyond System.Private.CoreLib for composite images
            if (m_pILModule == NULL)
                COMPlusThrowHR(COR_E_FILENOTFOUND);

            auto moduleBase = m_pILModule->GetModuleFromIndex(index);
            _ASSERTE(moduleBase == NULL || moduleBase->IsFullModule());
            module = static_cast<Module*>(moduleBase);

            if (assemblyNameLen != 0) // #:<num> is a direct reference to a module index, #<assemblyName>:<num> is indirect
            {
                mdToken assemblyRef;

                IfFailThrow(GetAssemblyRefTokenOfIndirectDependency(module, assemblyNameInModuleRef, assemblyNameLen, &assemblyRef));
                if (assemblyRef == mdTokenNil)
                {
                    COMPlusThrowHR(COR_E_FILENOTFOUND);
                }
                auto domainAssemblyOfFinalModule = module->LoadAssembly(assemblyRef);
                module = domainAssemblyOfFinalModule->GetModule();
            }
        }
        else
        {
            // Unexpected ModuleRef string format
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
        }

#ifndef DACCESS_COMPILE
        m_ModuleReferencesMap.TrySetElement(RidFromToken(kFile), module);
#endif

       return module;
   }

    virtual void DECLSPEC_NORETURN ThrowTypeLoadExceptionImpl(IMDInternalImport *pInternalImport,
                                                  mdToken token,
                                                  UINT resIDWhy)
    {
        STANDARD_VM_CONTRACT;
        // This should never fail
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
    }
};

ModuleBase* CreateNativeManifestModule(LoaderAllocator* pLoaderAllocator, IMDInternalImport *pManifestMetadata, Module* pModule, AllocMemTracker *pamTracker)
{
    void *mem = pamTracker->Track(pLoaderAllocator->GetLowFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(NativeManifestModule))));
    return new (mem) NativeManifestModule(pLoaderAllocator, pManifestMetadata, pModule, pamTracker);
}
#endif // DACCESS_COMPILE

const ReadyToRun_EnclosingTypeMap ReadyToRun_EnclosingTypeMap::EmptyInstance;
const ReadyToRun_TypeGenericInfoMap ReadyToRun_TypeGenericInfoMap::EmptyInstance;
const ReadyToRun_MethodIsGenericMap ReadyToRun_MethodIsGenericMap::EmptyInstance;

mdTypeDef ReadyToRun_EnclosingTypeMap::GetEnclosingType(mdTypeDef input, IMDInternalImport* pImport) const
{
#ifndef DACCESS_COMPILE
    uint32_t rid = RidFromToken(input);
    _ASSERTE(TypeCount <= (uint32_t)ReadyToRunEnclosingTypeMap::MaxTypeCount);
    if ((rid > TypeCount) || (rid == 0))
#endif
    {
        mdTypeDef enclosingType;
        HRESULT hr = pImport->GetNestedClassProps(input, &enclosingType);

        if (FAILED(hr))
        {
            if (hr == CLDB_E_RECORD_NOTFOUND)
                return mdTypeDefNil;
            ThrowHR(hr);
        }

        return enclosingType;
    }
#ifndef DACCESS_COMPILE
    return TokenFromRid((&TypeCount)[rid], mdtTypeDef);
#endif
}

HRESULT ReadyToRun_EnclosingTypeMap::GetEnclosingTypeNoThrow(mdTypeDef input, mdTypeDef *pEnclosingType, IMDInternalImport* pImport) const
{
#ifndef DACCESS_COMPILE
    uint32_t rid = RidFromToken(input);
    _ASSERTE(TypeCount <= (uint32_t)ReadyToRunEnclosingTypeMap::MaxTypeCount);
    if ((rid > TypeCount) || (rid == 0))
#endif
    {
        return pImport->GetNestedClassProps(input, pEnclosingType);
    }
#ifndef DACCESS_COMPILE
    *pEnclosingType = TokenFromRid((&TypeCount)[rid], mdtTypeDef);

    if (*pEnclosingType == mdTypeDefNil)
    {
        return CLDB_E_RECORD_NOTFOUND;
    }
    return  S_OK;
#endif
}

ReadyToRunTypeGenericInfo ReadyToRun_TypeGenericInfoMap::GetTypeGenericInfo(mdTypeDef input, bool *foundResult) const
{
#ifdef DACCESS_COMPILE
    *foundResult = false;
    return (ReadyToRunTypeGenericInfo)0;
#else
    uint32_t rid = RidFromToken(input);
    if ((rid > TypeCount) || (rid == 0))
    {
        *foundResult = false;
        return (ReadyToRunTypeGenericInfo)0;
    }
    uint32_t index = rid - 1;
    uint8_t *pTypeGenericInfo = ((uint8_t*)&TypeCount) + sizeof(uint32_t);
    uint8_t entry = pTypeGenericInfo[index / 2];
    if (!(index & 1))
    {
        entry >>= 4;
    }
    *foundResult = true;
    return static_cast<ReadyToRunTypeGenericInfo>(entry);
#endif
}

bool ReadyToRun_TypeGenericInfoMap::IsGeneric(mdTypeDef input, IMDInternalImport* pImport) const
{
    bool foundResult;
    ReadyToRunTypeGenericInfo typeGenericInfo = GetTypeGenericInfo(input, &foundResult);
    if (!foundResult)
    {
        HENUMInternalHolder hEnumTyPars(pImport);
        hEnumTyPars.EnumInit(mdtGenericParam, input);
        return pImport->EnumGetCount(&hEnumTyPars) != 0;
    }
    return !!((uint8_t)typeGenericInfo & (uint8_t)ReadyToRunTypeGenericInfo::GenericCountMask);
}

uint32_t ReadyToRun_TypeGenericInfoMap::GetGenericArgumentCount(mdTypeDef input, IMDInternalImport* pImport) const
{
    bool foundResult;
    ReadyToRunTypeGenericInfo typeGenericInfo = GetTypeGenericInfo(input, &foundResult);
    uint32_t count = ((uint8_t)typeGenericInfo & (uint8_t)ReadyToRunTypeGenericInfo::GenericCountMask);
    if (count > 2)
        foundResult = false;

    if (!foundResult)
    {
        HENUMInternalHolder hEnumTyPars(pImport);
        hEnumTyPars.EnumInit(mdtGenericParam, input);
        return pImport->EnumGetCount(&hEnumTyPars);
    }
    return count;
}

HRESULT ReadyToRun_TypeGenericInfoMap::GetGenericArgumentCountNoThrow(mdTypeDef input, uint32_t *pCount, IMDInternalImport* pImport) const
{
    HRESULT hr;
    bool foundResult;
    ReadyToRunTypeGenericInfo typeGenericInfo = GetTypeGenericInfo(input, &foundResult);
    uint32_t count = ((uint8_t)typeGenericInfo & (uint8_t)ReadyToRunTypeGenericInfo::GenericCountMask);
    if (count > 2)
        foundResult = false;

    if (!foundResult)
    {
        HENUMInternalHolder hEnumTyPars(pImport);
        IfFailRet(hEnumTyPars.EnumInitNoThrow(mdtGenericParam, input));
        count = pImport->EnumGetCount(&hEnumTyPars);
    }

    hr = S_OK;
    *pCount = count;
    return hr;
}

bool ReadyToRun_TypeGenericInfoMap::HasVariance(mdTypeDef input, bool *foundResult) const
{
    ReadyToRunTypeGenericInfo typeGenericInfo = GetTypeGenericInfo(input, foundResult);
    return !!((uint8_t)typeGenericInfo & (uint8_t)ReadyToRunTypeGenericInfo::HasVariance);
}

bool ReadyToRun_TypeGenericInfoMap::HasConstraints(mdTypeDef input, bool *foundResult) const
{
    ReadyToRunTypeGenericInfo typeGenericInfo = GetTypeGenericInfo(input, foundResult);
    return !!((uint8_t)typeGenericInfo & (uint8_t)ReadyToRunTypeGenericInfo::HasConstraints);
}

bool ReadyToRun_MethodIsGenericMap::IsGeneric(mdMethodDef input, bool *foundResult) const
{
#ifndef DACCESS_COMPILE
    uint32_t rid = RidFromToken(input);
    if ((rid <= MethodCount) && (rid != 0))
    {
        uint8_t chunk = ((uint8_t*)&MethodCount)[((rid - 1) / 8) + sizeof(uint32_t)];
        chunk >>= 7 - ((rid - 1) % 8);
        *foundResult = true;
        return !!(chunk & 1);
    }
#endif // !DACCESS_COMPILE
    *foundResult = false;
    return false;
}


#ifndef DACCESS_COMPILE
#ifdef FEATURE_STUBPRECODE_DYNAMIC_HELPERS

PCODE CreateDynamicHelperPrecode(LoaderAllocator *pAllocator, AllocMemTracker *pamTracker, PCODE DynamicHelper, TADDR DynamicHelperArg)
{
    STANDARD_VM_CONTRACT;

    size_t size = sizeof(StubPrecode);
    StubPrecode *pPrecode = (StubPrecode *)pamTracker->Track(pAllocator->GetDynamicHelpersStubHeap()->AllocStub());
    pPrecode->Init(pPrecode, DynamicHelperArg, pAllocator, PRECODE_DYNAMIC_HELPERS, DynamicHelper);

    FlushCacheForDynamicMappedStub(pPrecode, sizeof(StubPrecode));

    PerfMap::LogStubs(__FUNCTION__, "DynamicHelper", (PCODE)pPrecode, size, PerfMapStubType::IndividualWithinBlock);

    return ((Precode*)pPrecode)->GetEntryPoint();
}

extern "C" void DynamicHelper_CallHelper_1Arg();
extern "C" void DynamicHelper_CallHelper_AddSecondArg();
extern "C" void DynamicHelper_CallHelper_2Arg();
extern "C" void DynamicHelper_CallHelper_ArgMove();
extern "C" void DynamicHelper_Return();
extern "C" void DynamicHelper_ReturnConst();
extern "C" void DynamicHelper_ReturnIndirConst();
extern "C" void DynamicHelper_ReturnIndirConstWithOffset();
extern "C" void DynamicHelper_CallHelper_AddThirdArg();
extern "C" void DynamicHelper_CallHelper_AddThirdAndFourthArg();

extern "C" void DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull();
extern "C" void DynamicHelper_GenericDictionaryLookup_Class_TestForNull();
extern "C" void DynamicHelper_GenericDictionaryLookup_Class();
extern "C" void DynamicHelper_GenericDictionaryLookup_Class_0_0();
extern "C" void DynamicHelper_GenericDictionaryLookup_Class_0_1();
extern "C" void DynamicHelper_GenericDictionaryLookup_Class_0_2();
extern "C" void DynamicHelper_GenericDictionaryLookup_Class_0_3();

extern "C" void DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull();
extern "C" void DynamicHelper_GenericDictionaryLookup_Method_TestForNull();
extern "C" void DynamicHelper_GenericDictionaryLookup_Method();
extern "C" void DynamicHelper_GenericDictionaryLookup_Method_0();
extern "C" void DynamicHelper_GenericDictionaryLookup_Method_1();
extern "C" void DynamicHelper_GenericDictionaryLookup_Method_2();
extern "C" void DynamicHelper_GenericDictionaryLookup_Method_3();

PCODE DynamicHelpers::CreateHelper(LoaderAllocator * pAllocator, TADDR arg, PCODE target)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;
    DynamicHelperStubArgs * pArgs = (DynamicHelperStubArgs *)amTracker.Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(DynamicHelperStubArgs))));

    pArgs->Constant1 = arg;
    pArgs->Helper = (TADDR)target;
    PCODE result =  CreateDynamicHelperPrecode(pAllocator, &amTracker, (PCODE)DynamicHelper_CallHelper_1Arg, (TADDR)pArgs);
    amTracker.SuppressRelease();
    return result;
}

PCODE EmitDynamicHelperWithArg(LoaderAllocator * pAllocator, AllocMemTracker *pamTracker, TADDR arg, PCODE target)
{
    STANDARD_VM_CONTRACT;
    DynamicHelperStubArgs * pArgs = (DynamicHelperStubArgs *)pamTracker->Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(DynamicHelperStubArgs))));

    pArgs->Constant1 = arg;
    pArgs->Helper = (TADDR)target;
    PCODE result =  CreateDynamicHelperPrecode(pAllocator, pamTracker, (PCODE)DynamicHelper_CallHelper_AddSecondArg, (TADDR)pArgs);
    return result;
}

PCODE DynamicHelpers::CreateHelperWithArg(LoaderAllocator * pAllocator, TADDR arg, PCODE target)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;
    PCODE result = EmitDynamicHelperWithArg(pAllocator, &amTracker, arg, target);
    amTracker.SuppressRelease();
    return result;
}

PCODE DynamicHelpers::CreateHelper(LoaderAllocator * pAllocator, TADDR arg, TADDR arg2, PCODE target)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;
    DynamicHelperStubArgs * pArgs = (DynamicHelperStubArgs *)amTracker.Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(DynamicHelperStubArgs))));

    pArgs->Constant1 = arg;
    pArgs->Constant2 = arg2;
    pArgs->Helper = (TADDR)target;
    PCODE result =  CreateDynamicHelperPrecode(pAllocator, &amTracker, (PCODE)DynamicHelper_CallHelper_2Arg, (TADDR)pArgs);
    amTracker.SuppressRelease();
    return result;
}

PCODE DynamicHelpers::CreateHelperArgMove(LoaderAllocator * pAllocator, TADDR arg, PCODE target)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;
    DynamicHelperStubArgs * pArgs = (DynamicHelperStubArgs *)amTracker.Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(DynamicHelperStubArgs))));

    pArgs->Constant1 = arg;
    pArgs->Helper = (TADDR)target;
    PCODE result =  CreateDynamicHelperPrecode(pAllocator, &amTracker, (PCODE)DynamicHelper_CallHelper_ArgMove, (TADDR)pArgs);
    amTracker.SuppressRelease();
    return result;
}

PCODE DynamicHelpers::CreateReturn(LoaderAllocator * pAllocator)
{
    LIMITED_METHOD_CONTRACT;
    return (PCODE)DynamicHelper_Return;
}

PCODE DynamicHelpers::CreateReturnConst(LoaderAllocator * pAllocator, TADDR arg)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;
    PCODE result =  CreateDynamicHelperPrecode(pAllocator, &amTracker, (PCODE)DynamicHelper_ReturnConst, arg);
    amTracker.SuppressRelease();
    return result;
}

PCODE DynamicHelpers::CreateReturnIndirConst(LoaderAllocator * pAllocator, TADDR arg, INT8 offset)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;
    PCODE result;
    if (offset == 0)
    {
        result = CreateDynamicHelperPrecode(pAllocator, &amTracker, (PCODE)DynamicHelper_ReturnIndirConst, arg);
    }
    else
    {
        DynamicHelperStubArgs * pArgs = (DynamicHelperStubArgs *)amTracker.Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(DynamicHelperStubArgs))));

        pArgs->Constant1 = arg;
        pArgs->Constant2 = (TADDR)offset;
        result =  CreateDynamicHelperPrecode(pAllocator, &amTracker, (PCODE)DynamicHelper_ReturnIndirConstWithOffset, (TADDR)pArgs);
    }
    amTracker.SuppressRelease();
    return result;
}

PCODE DynamicHelpers::CreateHelperWithTwoArgs(LoaderAllocator * pAllocator, TADDR arg, PCODE target)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;
    DynamicHelperStubArgs * pArgs = (DynamicHelperStubArgs *)amTracker.Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(DynamicHelperStubArgs))));

    pArgs->Constant1 = arg;
    pArgs->Helper = (TADDR)target;
    PCODE result =  CreateDynamicHelperPrecode(pAllocator, &amTracker, (PCODE)DynamicHelper_CallHelper_AddThirdArg, (TADDR)pArgs);
    amTracker.SuppressRelease();
    return result;
}

PCODE DynamicHelpers::CreateHelperWithTwoArgs(LoaderAllocator * pAllocator, TADDR arg, TADDR arg2, PCODE target)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;
    DynamicHelperStubArgs * pArgs = (DynamicHelperStubArgs *)amTracker.Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(DynamicHelperStubArgs))));

    pArgs->Constant1 = arg;
    pArgs->Constant2 = arg2;
    pArgs->Helper = (TADDR)target;
    PCODE result =  CreateDynamicHelperPrecode(pAllocator, &amTracker, (PCODE)DynamicHelper_CallHelper_AddThirdAndFourthArg, (TADDR)pArgs);
    amTracker.SuppressRelease();
    return result;
}

PCODE DynamicHelpers::CreateDictionaryLookupHelper(LoaderAllocator * pAllocator, CORINFO_RUNTIME_LOOKUP * pLookup, DWORD dictionaryIndexAndSlot, Module * pModule)
{
    STANDARD_VM_CONTRACT;

    AllocMemTracker amTracker;

    PCODE helperAddress = GetDictionaryLookupHelper(pLookup->helper);

    WORD slotOffset = (WORD)(dictionaryIndexAndSlot & 0xFFFF) * sizeof(Dictionary*);

    // It's available only via the run-time helper function
    PCODE helper = (PCODE)NULL;
    if (pLookup->indirections == CORINFO_USEHELPER)
    {
        GenericHandleArgs * pArgs = (GenericHandleArgs *)amTracker.Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(GenericHandleArgs))));
        pArgs->dictionaryIndexAndSlot = dictionaryIndexAndSlot;
        pArgs->signature = pLookup->signature;
        pArgs->module = (CORINFO_MODULE_HANDLE)pModule;
        PCODE result = EmitDynamicHelperWithArg(pAllocator, &amTracker, (TADDR)pArgs, helperAddress);
        amTracker.SuppressRelease();
        return result;
    }
    else
    {
        PCODE result;
        GenericDictionaryDynamicHelperStubData dictLookupData = {0};
        dictLookupData.SizeOffset = (UINT32)pLookup->sizeOffset;
        dictLookupData.SlotOffset = slotOffset;
        bool needsDictLookupData = false;

        if (pLookup->indirections == 3)
        {
            // Class!
            _ASSERTE(helperAddress == g_pClassWithSlotAndModule);
            _ASSERTE(pLookup->offsets[0] == offsetof(MethodTable, m_pPerInstInfo));
            dictLookupData.SecondIndir = (UINT32)pLookup->offsets[1];
            dictLookupData.LastIndir = (UINT32)pLookup->offsets[2];
            if (pLookup->testForNull && pLookup->sizeOffset != CORINFO_NO_SIZE_CHECK)
            {
                helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Class_SizeCheck_TestForNull;
                needsDictLookupData = true;
            }
            else if (pLookup->testForNull)
            {
                helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Class_TestForNull;
                needsDictLookupData = true;
            }
            else
            {
                _ASSERTE(pLookup->sizeOffset == CORINFO_NO_SIZE_CHECK);
                // SecondIndir is in bytes, but actual indirections into the table are always pointer aligned.
                // A value of 0 indicates that the second indirection is into the first generic dictionary of
                // the type, which is the most common access pattern for generics. For Dictionary<TKey,TValue>,
                // a SecondIndir of 0, and a LastIndir of 0 would indicate the MethodTable pointer of TKey,
                // and if LastIndir was sizeof(TADDR) it would access the MethodTable pointer of TValue and so on.
                if ((dictLookupData.SecondIndir == 0) && (dictLookupData.LastIndir <= sizeof(TADDR) * 3))
                {
                    needsDictLookupData = false;
                    // Since LastIndir is in bytes, but actual indirections into the table are always pointer
                    // aligned, we can divide by sizeof(TADDR) to compute the possible cases here.
                    switch (dictLookupData.LastIndir / sizeof(TADDR))
                    {
                        case 0:
                            helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Class_0_0;
                            break;
                        case 1:
                            helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Class_0_1;
                            break;
                        case 2:
                            helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Class_0_2;
                            break;
                        case 3:
                            helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Class_0_3;
                            break;
                    }
                }
                else
                {
                    helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Class;
                    needsDictLookupData = true;
                }
            }
        }
        else if (pLookup->indirections == 2)
        {
            // Method!
            _ASSERTE(helperAddress == g_pMethodWithSlotAndModule);
            _ASSERTE(pLookup->offsets[0] == offsetof(InstantiatedMethodDesc, m_pPerInstInfo));
            dictLookupData.LastIndir = (UINT32)pLookup->offsets[1];
            _ASSERTE(dictLookupData.SecondIndir == 0); // There are only 2 indirections, so there is no "SecondIndir" value to set, and it should be 0.
            if (pLookup->testForNull && pLookup->sizeOffset != CORINFO_NO_SIZE_CHECK)
            {
                helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Method_SizeCheck_TestForNull;
                needsDictLookupData = true;
            }
            else if (pLookup->testForNull)
            {
                helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Method_TestForNull;
                needsDictLookupData = true;
            }
            else
            {
                _ASSERTE(pLookup->sizeOffset == CORINFO_NO_SIZE_CHECK);
                if (dictLookupData.LastIndir <= sizeof(TADDR) * 3)
                {
                    needsDictLookupData = false;
                    // Since LastIndir is in bytes, but actual indirections into the table are always pointer aligned, we can divide by sizeof(TADDR) to compute the possible cases here.
                    switch (dictLookupData.LastIndir / sizeof(TADDR))
                    {
                        case 0:
                            helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Method_0;
                            break;
                        case 1:
                            helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Method_1;
                            break;
                        case 2:
                            helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Method_2;
                            break;
                        case 3:
                            helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Method_3;
                            break;
                    }
                }
                else
                {
                    helper = (PCODE)DynamicHelper_GenericDictionaryLookup_Method;
                    needsDictLookupData = true;
                }
            }
        }

        if (needsDictLookupData)
        {
            GenericHandleArgs * pArgs = (GenericHandleArgs *)amTracker.Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(GenericHandleArgs))));
            pArgs->dictionaryIndexAndSlot = dictionaryIndexAndSlot;
            pArgs->signature = pLookup->signature;
            pArgs->module = (CORINFO_MODULE_HANDLE)pModule;

            dictLookupData.HandleArgs = pArgs;

            GenericDictionaryDynamicHelperStubData *pDictLookupData = (GenericDictionaryDynamicHelperStubData *)amTracker.Track(pAllocator->GetHighFrequencyHeap()->AllocMem(S_SIZE_T(sizeof(GenericDictionaryDynamicHelperStubData))));
            *pDictLookupData = dictLookupData;

            _ASSERTE(helper != (PCODE)NULL);
            result =  CreateDynamicHelperPrecode(pAllocator, &amTracker, helper, (TADDR)pDictLookupData);
        }
        else
        {
            result = helper;
        }

        amTracker.SuppressRelease();
        return result;
    }
}
#endif // FEATURE_STUBPRECODE_DYNAMIC_HELPERS

#ifdef TARGET_WASMARCH
// Decode a ULEB128-encoded value that must fit in a UINT32.
// Advances *ppData past the encoded bytes. Asserts if the value overflows 32 bits.
UINT32 DecodeULEB128AsU32(PTR_BYTE* ppData)
{
    UINT32 result = 0;
    int shift = 0;
    BYTE b;
    do
    {
        b = *(*ppData)++;
        _ASSERTE(shift < 35); // A valid u32 ULEB128 is at most 5 bytes
        result |= (UINT32)(b & 0x7F) << shift;
        shift += 7;
    } while (b & 0x80);
    return result;
}

static bool TryDecodeULEB128AsU32(PTR_BYTE* ppData, PTR_BYTE pEnd, UINT32* pValue)
{
    UINT32 result = 0;

    for (int shift = 0; shift < 32; shift += 7)
    {
        if (*ppData >= pEnd)
            return false;

        BYTE b = *(*ppData)++;
        if ((shift == 28) && ((b & 0xF0) != 0))
            return false;

        result |= (UINT32)(b & 0x7F) << shift;
        if ((b & 0x80) == 0)
        {
            *pValue = result;
            return true;
        }
    }

    return false;
}

static void ProcessWasmAsyncResumeInfoFixups(
    TADDR imageBase,
    SIZE_T imageSize,
    IMAGE_DATA_DIRECTORY* pFixupSection,
    TADDR virtualIPBase,
    bool applyFixups)
{
    SIZE_T sectionRva = pFixupSection->VirtualAddress;
    SIZE_T sectionSize = pFixupSection->Size;
    if ((sectionRva > imageSize) || (sectionSize > imageSize - sectionRva))
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);

    PTR_BYTE pFixupData = dac_cast<PTR_BYTE>(imageBase + sectionRva);
    PTR_BYTE pFixupEnd = pFixupData + sectionSize;
    UINT32 chunkCount;
    if (!TryDecodeULEB128AsU32(&pFixupData, pFixupEnd, &chunkCount))
        COMPlusThrowHR(COR_E_BADIMAGEFORMAT);

    SIZE_T currentFixupRva = 0;
    for (UINT32 chunkIndex = 0; chunkIndex < chunkCount; chunkIndex++)
    {
        UINT32 delta;
        UINT32 fixupCount;
        UINT32 fixupStride;
        if (!TryDecodeULEB128AsU32(&pFixupData, pFixupEnd, &delta) ||
            !TryDecodeULEB128AsU32(&pFixupData, pFixupEnd, &fixupCount) ||
            !TryDecodeULEB128AsU32(&pFixupData, pFixupEnd, &fixupStride))
        {
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
        }

        if ((delta > imageSize - currentFixupRva) ||
            (fixupCount == 0) ||
            (fixupStride != sizeof(CORINFO_AsyncResumeInfo)))
        {
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
        }

        currentFixupRva += delta;
        if ((currentFixupRva > imageSize) ||
            (sizeof(TADDR) > imageSize - currentFixupRva))
        {
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
        }

        SIZE_T maximumFixupCount =
            1 + (imageSize - currentFixupRva - sizeof(TADDR)) / fixupStride;
        if (fixupCount > maximumFixupCount)
            COMPlusThrowHR(COR_E_BADIMAGEFORMAT);

        for (UINT32 fixupIndex = 0; fixupIndex < fixupCount; fixupIndex++)
        {
            SIZE_T diagnosticIPRva = currentFixupRva + (SIZE_T)fixupIndex * fixupStride;
            // The image stores a 32-bit method-relative virtual IP in the low half of the
            // pointer-sized DiagnosticIP; the upper half, present on Wasm64, is zero.
            PTR_TADDR pDiagnosticIP = dac_cast<PTR_TADDR>(imageBase + diagnosticIPRva);
            TADDR relativeVirtualIP = *dac_cast<PTR_DWORD>(pDiagnosticIP);
            if ((*pDiagnosticIP != relativeVirtualIP) ||
                (relativeVirtualIP > static_cast<TADDR>(-1) - virtualIPBase))
            {
                COMPlusThrowHR(COR_E_BADIMAGEFORMAT);
            }

            if (applyFixups)
                *pDiagnosticIP = virtualIPBase + relativeVirtualIP;
        }

        // Chunk deltas are measured from the end of the 32-bit relative value, as crossgen2 encodes them.
        currentFixupRva += (SIZE_T)(fixupCount - 1) * fixupStride + sizeof(DWORD);
    }
}

void ReadyToRunInfo::RegisterVirtualIPRange(Module* pModule)
{
    CONTRACTL {
        THROWS;
        GC_NOTRIGGER;
        PRECONDITION(CheckPointer(pModule));
    } CONTRACTL_END;

    if (m_nRuntimeFunctions == 0)
        return;

    if (!m_pComposite->MinVirtualIPSet())
    {
        TADDR imageBase = dac_cast<TADDR>(m_pComposite->GetLayout()->GetBase());

        // The last RUNTIME_FUNCTION entry's BeginAddress is the virtual IP index of that entry.
        // Total virtual IPs = lastEntry.BeginAddress + virtualIPCount(lastEntry)
        T_RUNTIME_FUNCTION* pLastEntry = &m_pRuntimeFunctions[m_nRuntimeFunctions - 1];
        while (RUNTIME_FUNCTION__Skip(pLastEntry))
        {
            pLastEntry--;
        }
        UINT32 lastEntryVirtualIPIndex = RUNTIME_FUNCTION__BeginAddress(pLastEntry);

        // Decode the virtual IP count from the last entry's unwind data.
        // Unwind format: ULEB128(frameSize) ULEB128(virtualIPCount)
        PTR_BYTE pUnwindData = dac_cast<PTR_BYTE>(GetGCInfoBase() + RUNTIME_FUNCTION__GetUnwindDataOffset(pLastEntry));
        DecodeULEB128AsU32(&pUnwindData); // skip frame size
        UINT32 lastEntryVIPCount = DecodeULEB128AsU32(&pUnwindData) * 2; // Multiply by 2 to force all virtual IPs to be an even number.

        UINT32 totalVirtualIPs = lastEntryVirtualIPIndex + lastEntryVIPCount;

        m_pComposite->SetMinVirtualIP(ExecutionManager::AddVirtualIPRange(
            totalVirtualIPs,
            ExecutionManager::GetReadyToRunJitManager(),
            pModule));

        IMAGE_DATA_DIRECTORY* pAsyncResumeInfoFixups =
            m_pComposite->FindSection(ReadyToRunSectionType::WasmAsyncResumeInfo);
        if (pAsyncResumeInfoFixups != nullptr)
        {
            TADDR virtualIPBase = m_pComposite->GetMinVirtualIP();
            SIZE_T imageSize = m_pComposite->GetLayout()->GetVirtualSize();
            ProcessWasmAsyncResumeInfoFixups(
                imageBase, imageSize, pAsyncResumeInfoFixups, virtualIPBase, false);
            ProcessWasmAsyncResumeInfoFixups(
                imageBase, imageSize, pAsyncResumeInfoFixups, virtualIPBase, true);
        }

        ExecutionManager::AddFunctionTableIndexRange(
            m_minFunctionTableIndex,
            m_nRuntimeFunctions,
            pModule);
    }

    m_minVirtualIP = m_pComposite->GetMinVirtualIP();
}
#endif // TARGET_WASMARCH

#endif // DACCESS_COMPILE
