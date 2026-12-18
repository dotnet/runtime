// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// ===========================================================================
// File: ReadyToRunInfo.h
//
// Runtime support for Ready to Run
// ===========================================================================

#ifndef _READYTORUNINFO_H_
#define _READYTORUNINFO_H_

#include "nativeformatreader.h"
#include "inlinetracking.h"
#include "wellknownattributes.h"
#include "nativeimage.h"
#include "interpretershared.h"

typedef DPTR(struct READYTORUN_SECTION) PTR_READYTORUN_SECTION;

class NativeImage;
class PrepareCodeConfig;
class ReadyToRunLoadedImage;

typedef DPTR(class ReadyToRunCoreInfo) PTR_ReadyToRunCoreInfo;
typedef DPTR(class ReadyToRunLoadedImage) PTR_ReadyToRunLoadedImage;
class ReadyToRunCoreInfo
{
private:
    PTR_ReadyToRunLoadedImage       m_pLayout;
    PTR_READYTORUN_CORE_HEADER      m_pCoreHeader;
#ifdef TARGET_WASMARCH
    TADDR                           m_minVirtualIP = 0;
#endif // TARGET_WASMARCH
    Volatile<bool>                  m_fForbidLoadILBodyFixups;
    friend struct ::cdac_data<ReadyToRunCoreInfo>;

public:
    ReadyToRunCoreInfo();
    ReadyToRunCoreInfo(ReadyToRunLoadedImage * pLayout, READYTORUN_CORE_HEADER * pCoreHeader);

    PTR_ReadyToRunLoadedImage GetLayout() const { return m_pLayout; }
    IMAGE_DATA_DIRECTORY * FindSection(ReadyToRunSectionType type) const;
    void ForbidProcessMoreILBodyFixups() { m_fForbidLoadILBodyFixups = true; }
    bool IsForbidProcessMoreILBodyFixups() { return m_fForbidLoadILBodyFixups; }
#ifdef TARGET_WASMARCH
    bool MinVirtualIPSet() const { return m_minVirtualIP != 0; }
    void SetMinVirtualIP(TADDR minVirtualIP) { m_minVirtualIP = minVirtualIP; }
    TADDR GetMinVirtualIP() const
    {
        _ASSERTE(MinVirtualIPSet());
        return m_minVirtualIP;
    }
#endif // TARGET_WASMARCH

    PTR_ReadyToRunLoadedImage GetImage() const
    {
        LIMITED_METHOD_CONTRACT;
        return m_pLayout;
    }
};

template<>
struct cdac_data<ReadyToRunCoreInfo>
{
    static constexpr size_t Header = offsetof(ReadyToRunCoreInfo, m_pCoreHeader);
};

typedef DPTR(class ReadyToRunInfo) PTR_ReadyToRunInfo;
typedef DPTR(class ReadyToRunCoreInfo) PTR_ReadyToRunCoreInfo;


class ReadyToRun_EnclosingTypeMap
{
private:
    uint16_t TypeCount = 0;
    ReadyToRun_EnclosingTypeMap() = default;
public:
    ReadyToRun_EnclosingTypeMap& operator=(const ReadyToRun_EnclosingTypeMap& other) = delete;
    ReadyToRun_EnclosingTypeMap(const ReadyToRun_EnclosingTypeMap& other) = delete;
    const static ReadyToRun_EnclosingTypeMap EmptyInstance;

    mdTypeDef GetEnclosingType(mdTypeDef input, IMDInternalImport* pImport) const;
    HRESULT GetEnclosingTypeNoThrow(mdTypeDef input, mdTypeDef *pEnclosingType, IMDInternalImport* pImport) const;
};

class ReadyToRun_TypeGenericInfoMap
{
private:
    uint32_t TypeCount = 0;
    ReadyToRunTypeGenericInfo GetTypeGenericInfo(mdTypeDef input, bool *foundResult) const;
    ReadyToRun_TypeGenericInfoMap() = default;
public:
    ReadyToRun_TypeGenericInfoMap& operator=(const ReadyToRun_TypeGenericInfoMap& other) = delete;
    ReadyToRun_TypeGenericInfoMap(const ReadyToRun_TypeGenericInfoMap& other) = delete;

    const static ReadyToRun_TypeGenericInfoMap EmptyInstance;

    HRESULT GetGenericArgumentCountNoThrow(mdTypeDef input, uint32_t *pCount, IMDInternalImport* pImport) const;
    bool IsGeneric(mdTypeDef input, IMDInternalImport* pImport) const;
    uint32_t GetGenericArgumentCount(mdTypeDef input, IMDInternalImport* pImport) const;
    bool HasVariance(mdTypeDef input, bool *foundResult) const;
    bool HasConstraints(mdTypeDef input, bool *foundResult) const;
};

class ReadyToRun_MethodIsGenericMap
{
    uint32_t MethodCount = 0;
    ReadyToRun_MethodIsGenericMap() = default;
public:
    ReadyToRun_MethodIsGenericMap& operator=(const ReadyToRun_MethodIsGenericMap& other) = delete;
    ReadyToRun_MethodIsGenericMap(const ReadyToRun_MethodIsGenericMap& other) = delete;

    const static ReadyToRun_MethodIsGenericMap EmptyInstance;
    bool IsGeneric(mdMethodDef input, bool *foundResult) const;
};

#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
// Activation flags are read with VolatileLoad for explicit ordering. Although the
// current browser-WASM runtime is single-threaded and does not need it for thread
// synchronization, these loads do not emit a hardware memory fence on WASM.
struct ReadyToRun_AuxiliaryModuleMetadataEntry
{
public:
    const uint32_t FileNameRVA;
    const uint32_t RelativeTableBase;
    const uint32_t MethodCount;
    uint32_t ActivationStatus;

    uint32_t* GetActivationFlag()
    {
        return &ActivationStatus;
    }
};

class ReadyToRun_AuxiliaryModuleMetadata
{
public:
    const uint32_t EntryPointsFilenameRVA;
    uint32_t EntryPointsModuleActivationStatus;
    const uint32_t PrimaryModuleMethodCount;
    const uint32_t AuxiliaryModuleCount;

    ReadyToRun_AuxiliaryModuleMetadataEntry* GetAuxiliaryModuleMetadataEntries()
    {
        return reinterpret_cast<ReadyToRun_AuxiliaryModuleMetadataEntry*>(this + 1);
    }

    uint32_t GetAuxiliaryModuleMetadataEntriesCount()
    {
        return AuxiliaryModuleCount;
    }

    // The auxiliary entry point tables are ordinary ReadyToRun sections whose bytes are
    // supplied by the first auxiliary module's ActivateModule; they are readable only after
    // that module publishes its activation status.
    uint32_t* GetAuxiliaryEntryPointsActivationFlag()
    {
        return &EntryPointsModuleActivationStatus;
    }
};
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES

struct StringWithLength
{
    LPCUTF8 str;
    uint32_t length;
};

class VersionResilientStringHash : public NoRemoveSHashTraits<DefaultSHashTraits<StringWithLength>>
{
public:
    using key_t = StringWithLength;
    static const key_t GetKey(_In_ const element_t& e) { return e; }
    static count_t Hash(_In_ key_t key)
    {
        return ComputeNameHashCode(key.str, key.length);
    }
    static bool Equals(_In_ key_t lhs, _In_ key_t rhs) { return strncmp(lhs.str, rhs.str, min(lhs.length, rhs.length)) == 0 && lhs.length == rhs.length; }
    static bool IsNull(_In_ const element_t& e) { return e.str == nullptr; }
    static const element_t Null() { return {}; }
};

using ExternalTypeNameHash = SHash<VersionResilientStringHash>;

#ifdef TARGET_WASMARCH
// The RuntimeFunctions rows of one module: the primary module or one auxiliary module.
struct ReadyToRunRuntimeFunctionRange
{
    DWORD FirstFunctionIndex;
    DWORD FunctionCount;
    uint32_t* ActivationFlag;

    bool IsActive() const
    {
        LIMITED_METHOD_CONTRACT;
        return ActivationFlag == nullptr || VolatileLoad(ActivationFlag) != 0;
    }
};
#endif // TARGET_WASMARCH

class ReadyToRunInfo
{
    friend class ReadyToRunJitManager;

    // HotColdMappingLookupTable::LookupMappingForMethod searches m_pHotColdMap, and thus needs access.
    friend class HotColdMappingLookupTable;

    PTR_Module                      m_pModule;
    PTR_ModuleBase                  m_pNativeManifestModule;
    PTR_READYTORUN_HEADER           m_pHeader;
    bool                            m_isComponentAssembly;
    PTR_NativeImage                 m_pNativeImage;
    PTR_ReadyToRunInfo              m_pCompositeInfo;

    ReadyToRunCoreInfo              m_component;
    PTR_ReadyToRunCoreInfo          m_pComposite;

    PTR_RUNTIME_FUNCTION            m_pRuntimeFunctions;
    DWORD                           m_nRuntimeFunctions;

#ifdef TARGET_WASMARCH
    TADDR                           m_gcInfoBase;
    DWORD                           m_minFunctionTableIndex;
    DWORD                           m_wasmTableBase;
    TADDR                           m_minVirtualIP = 0;

    DWORD GetRuntimeFunctionRangeCount() const
    {
        LIMITED_METHOD_CONTRACT;
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
        if (m_pAuxiliaryModuleMetadata != nullptr)
            return 1 + m_pAuxiliaryModuleMetadata->AuxiliaryModuleCount;
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
        return 1;
    }

    // Module ranges are contiguous and in RuntimeFunctions order, so the caller supplies the
    // running sum of the preceding ranges' FunctionCounts as firstFunctionIndex.
    ReadyToRunRuntimeFunctionRange GetRuntimeFunctionRange(DWORD rangeIndex, DWORD firstFunctionIndex) const
    {
        LIMITED_METHOD_CONTRACT;
        ReadyToRunRuntimeFunctionRange range = { firstFunctionIndex, m_nRuntimeFunctions, nullptr };
#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
        if (m_pAuxiliaryModuleMetadata != nullptr)
        {
            if (rangeIndex == 0)
            {
                range.FunctionCount = m_pAuxiliaryModuleMetadata->PrimaryModuleMethodCount;
            }
            else
            {
                ReadyToRun_AuxiliaryModuleMetadataEntry& entry =
                    m_pAuxiliaryModuleMetadata->GetAuxiliaryModuleMetadataEntries()[rangeIndex - 1];
                range.FunctionCount = entry.MethodCount;
                range.ActivationFlag = entry.GetActivationFlag();
            }
        }
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES
        _ASSERTE(firstFunctionIndex <= m_nRuntimeFunctions &&
                 range.FunctionCount <= m_nRuntimeFunctions - firstFunctionIndex);
        return range;
    }
#endif // TARGET_WASMARCH

#ifdef FEATURE_COLD_R2R_CODE
    PTR_ULONG                       m_pHotColdMap;
    DWORD                           m_nHotColdMap;
#endif // FEATURE_COLD_R2R_CODE

#ifndef TARGET_WASMARCH
    PTR_IMAGE_DATA_DIRECTORY        m_pSectionDelayLoadMethodCallThunks;
#endif // !TARGET_WASMARCH
    PTR_IMAGE_DATA_DIRECTORY        m_pSectionDebugInfo;
    PTR_IMAGE_DATA_DIRECTORY        m_pSectionExceptionInfo;

    PTR_READYTORUN_IMPORT_SECTION   m_pImportSections;
    DWORD                           m_nImportSections;

    // Number of AssemblyRefs in the IL metadata when the image was loaded. Module indices in R2R signatures are
    // relative to this count, which must not change if a profiler adds AssemblyRefs via ApplyMetaData.
    DWORD                           m_ilAssemblyRefCount;

    bool                            m_readyToRunCodeDisabled;

    NativeFormat::NativeReader      m_nativeReader;
    NativeFormat::NativeArray       m_methodDefEntryPoints;
    NativeFormat::NativeHashtable   m_instMethodEntryPoints;
    NativeFormat::NativeHashtable   m_availableTypesHashtable;
    NativeFormat::NativeHashtable   m_pgoInstrumentationDataHashtable;

    NativeFormat::NativeHashtable   m_pMetaDataHashtable;
    NativeFormat::NativeCuckooFilter m_attributesPresence;

    Crst                            m_Crst;
    PtrHashMap                      m_entryPointToMethodDescMap;

#ifdef FEATURE_INLINE_TRACKING
    PTR_PersistentInlineTrackingMapR2R m_pPersistentInlineTrackingMap;
    PTR_PersistentInlineTrackingMapR2R m_pCrossModulePersistentInlineTrackingMap;
#endif // FEATURE_INLINE_TRACKING

    NativeFormat::NativeHashtable   m_externalTypeMaps;
    NativeFormat::NativeHashtable   m_proxyTypeMaps;
    NativeFormat::NativeHashtable   m_typeMapAssemblyTargets;

    PTR_ReadyToRunInfo              m_pNextR2RForUnrelatedCode;
    TADDR                           m_pLoadedImageBase;

#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
    ReadyToRun_AuxiliaryModuleMetadata* m_pAuxiliaryModuleMetadata = nullptr;
    NativeFormat::NativeReader      m_auxiliaryMethodDefReader;
    NativeFormat::NativeReader      m_auxiliaryInstanceReader;
    bool                            m_hasAuxiliaryMethodDefs = false;
    bool                            m_hasAuxiliaryInstances = false;

    void InitializeAuxiliaryEntryPoints();
    bool AuxiliaryEntryPointsActive();
    void ValidateAuxiliaryEntryPointFixups(NativeFormat::NativeReader* reader, uint offset);
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES

    uint DecodeEntryPoint(NativeFormat::NativeReader* reader, uint* offset, bool* hasFixups);
    bool IsRuntimeFunctionActive(uint id, MethodDesc* method = nullptr, PrepareCodeConfig* config = nullptr);

public:
    ReadyToRunInfo(Module * pModule, LoaderAllocator* pLoaderAllocator, READYTORUN_HEADER * pHeader, NativeImage * pNativeImage, ReadyToRunLoadedImage * pLayout, AllocMemTracker *pamTracker);

#if defined(TARGET_BROWSER) && !defined(FEATURE_MULTITHREADING)
    static void SetDeferredR2R(bool pending);
    static bool IsDeferredR2RConfigured();
    static bool ShareDeferredComposite(Module* module1, Module* module2);
    static uint32_t* GetDeferredR2RActivationFlag(Module* module);
    static void CompleteDeferredR2RAttachment();
    static void RegisterDeferredR2RAlias(MethodDesc* alias, MethodDesc* target);
    static void RecordDeferredR2RActivation(MethodDesc* method, bool published);
    static void RecordDeferredR2RInterpreterSuspension();
    static void GetDeferredR2RStats(uint32_t* result);
#endif // TARGET_BROWSER && !FEATURE_MULTITHREADING

    static PTR_ReadyToRunInfo ComputeAlternateGenericLocationForR2RCode(MethodDesc *pMethod);
    static PTR_ReadyToRunInfo GetUnrelatedR2RModules();
    PTR_ReadyToRunInfo GetNextUnrelatedR2RModule() { LIMITED_METHOD_CONTRACT; return dac_cast<PTR_ReadyToRunInfo>(dac_cast<TADDR>(m_pNextR2RForUnrelatedCode) & ~0x1); }
    void RegisterUnrelatedR2RModule();

    static PTR_ReadyToRunInfo Initialize(Module * pModule, AllocMemTracker *pamTracker);

    bool IsComponentAssembly() const { return m_isComponentAssembly; }

    static bool IsNativeImageSharedBy(PTR_Module pModule1, PTR_Module pModule2);

    PTR_ModuleBase GetNativeManifestModule() const { return m_pNativeManifestModule; }

    DWORD GetILAssemblyRefCount() const { return m_ilAssemblyRefCount; }

    PTR_READYTORUN_HEADER GetReadyToRunHeader() const { return m_pHeader; }

#ifndef TARGET_WASMARCH
    PTR_IMAGE_DATA_DIRECTORY GetDelayMethodCallThunksSection() const { return m_pSectionDelayLoadMethodCallThunks; }
#endif // !TARGET_WASMARCH

    PTR_IMAGE_DATA_DIRECTORY GetExceptionInfoSection() const { return m_pSectionExceptionInfo; }

    PTR_NativeImage GetNativeImage() const { return m_pNativeImage; }

    PTR_ReadyToRunLoadedImage GetImage() const { return m_pComposite->GetImage(); }
    IMAGE_DATA_DIRECTORY * FindSection(ReadyToRunSectionType type) const { return m_pComposite->FindSection(type); }

    PTR_RUNTIME_FUNCTION GetRuntimeFunctions() const { return m_pRuntimeFunctions; }
    DWORD GetRuntimeFunctionCount() const { return m_nRuntimeFunctions; }

#ifdef TARGET_WASMARCH
    TADDR GetGCInfoBase() const
    {
        LIMITED_METHOD_DAC_CONTRACT;
        _ASSERTE(m_gcInfoBase != 0);
        return m_gcInfoBase;
    }
    DWORD GetMinFunctionTableIndex() const { return m_minFunctionTableIndex; }
    bool IsRuntimeFunctionIndexActive(DWORD functionIndex) const
    {
        LIMITED_METHOD_CONTRACT;
        DWORD firstFunctionIndex = 0;
        DWORD rangeCount = GetRuntimeFunctionRangeCount();
        for (DWORD rangeIndex = 0; rangeIndex < rangeCount; rangeIndex++)
        {
            ReadyToRunRuntimeFunctionRange range = GetRuntimeFunctionRange(rangeIndex, firstFunctionIndex);
            if (functionIndex - firstFunctionIndex < range.FunctionCount)
                return range.IsActive();
            firstFunctionIndex += range.FunctionCount;
        }
        return false;
    }
    // Finds the module range containing relativeVirtualIP without checking whether it is active.
    bool FindRuntimeFunctionRange(DWORD relativeVirtualIP, ReadyToRunRuntimeFunctionRange* pRange) const
    {
        LIMITED_METHOD_CONTRACT;
        bool found = false;
        DWORD firstFunctionIndex = 0;
        DWORD rangeCount = GetRuntimeFunctionRangeCount();
        for (DWORD rangeIndex = 0; rangeIndex < rangeCount; rangeIndex++)
        {
            ReadyToRunRuntimeFunctionRange range = GetRuntimeFunctionRange(rangeIndex, firstFunctionIndex);
            if (range.FunctionCount != 0)
            {
                // Each module's first row stays in the primary image even while its interior rows are deferred.
                if (relativeVirtualIP < RUNTIME_FUNCTION__BeginAddress(m_pRuntimeFunctions + firstFunctionIndex))
                    break;
                *pRange = range;
                found = true;
            }
            firstFunctionIndex += range.FunctionCount;
        }
        return found;
    }
    TADDR GetMinVirtualIP() const
    {
        _ASSERTE(m_minVirtualIP != 0);
        return m_minVirtualIP;
    }
    PCODE R2RRelativeFunctionIndexToVirtualIP(DWORD r2rFunctionIndex) const
    {
        LIMITED_METHOD_CONTRACT;
        _ASSERTE(r2rFunctionIndex < m_nRuntimeFunctions);
        _ASSERTE(IsRuntimeFunctionIndexActive(r2rFunctionIndex));
        return (PCODE)(GetMinVirtualIP() + RUNTIME_FUNCTION__BeginAddress(&m_pRuntimeFunctions[r2rFunctionIndex]));
    }
    // Converts a function-table index relative to the image's WebCIL table base (WASM_TABLE_INDEX_REL_I32)
    // into an absolute index in the shared function table.
    DWORD GetAbsoluteTableIndex(DWORD relativeTableIndex) const
    {
        LIMITED_METHOD_CONTRACT;
        return m_wasmTableBase + relativeTableIndex;
    }
    // Converts a function-table index relative to the image's WebCIL table base (WASM_TABLE_INDEX_REL_I32)
    // into an index into RuntimeFunctions. Thunks may occupy table slots ahead of the first compiled method,
    // so the two index spaces differ by the slot of the first compiled method.
    DWORD WasmRelativeTableIndexToRuntimeFunctionIndex(DWORD relativeTableIndex) const
    {
        LIMITED_METHOD_CONTRACT;
        DWORD absoluteTableIndex = GetAbsoluteTableIndex(relativeTableIndex);
        _ASSERTE(absoluteTableIndex >= m_minFunctionTableIndex);
        DWORD r2rFunctionIndex = absoluteTableIndex - m_minFunctionTableIndex;
        _ASSERTE(r2rFunctionIndex < m_nRuntimeFunctions);
        return r2rFunctionIndex;
    }
    void RegisterVirtualIPRange(Module* pModule);
#endif // TARGET_WASMARCH

    void RegisterResumptionStub(PCODE stubEntryPoint);

    PCODE GetEntryPoint(MethodDesc * pMD, PrepareCodeConfig* pConfig, BOOL fFixups);

    PTR_MethodDesc GetMethodDescForEntryPoint(PCODE entryPoint);
    bool GetPgoInstrumentationData(MethodDesc * pMD, BYTE** pAllocatedMemory, ICorJitInfo::PgoInstrumentationSchema**ppSchema, UINT *pcSchema, BYTE** pInstrumentationData);

    BOOL HasHashtableOfTypes();
    BOOL TryLookupTypeTokenFromName(const NameHandle *pName, mdToken * pFoundTypeToken);

    BOOL SkipTypeValidation()
    {
        LIMITED_METHOD_CONTRACT;
        return m_pHeader->CoreHeader.Flags & READYTORUN_FLAG_SKIP_TYPE_VALIDATION;
    }

    BOOL IsPartial()
    {
        LIMITED_METHOD_CONTRACT;
        return m_pHeader->CoreHeader.Flags & READYTORUN_FLAG_PARTIAL;
    }

    // True when this image was compiled with the GC mode transition verification scaffolding.
    //
    // Only WebAssembly emits the scaffolding: the helper call at catch resumption points is
    // inserted by the WebAssembly-only JIT path in fgwasm.cpp, and only the WebAssembly catch
    // resumption path consumes this. On any other target the flag is inert even if set, so do not
    // treat it as a general statement that the image's catch resumption points call
    // READYTORUN_HELPER_ResumeAfterCatch. See the comment on t_gcModeSwitchPermitted in
    // vm/threads.h.
    BOOL VerifiesGCModeTransitions()
    {
        LIMITED_METHOD_CONTRACT;
        return m_pHeader->CoreHeader.Flags & READYTORUN_FLAG_VERIFY_GC_MODE_TRANSITIONS;
    }

    BOOL HasStrippedILBodies()
    {
        LIMITED_METHOD_CONTRACT;
        return m_pHeader->CoreHeader.Flags & READYTORUN_FLAG_STRIPPED_IL_BODIES;
    }

    void DisableAllR2RCode()
    {
        LIMITED_METHOD_CONTRACT;
        m_readyToRunCodeDisabled = true;
    }

    bool ReadyToRunCodeDisabled()
    {
        LIMITED_METHOD_CONTRACT;
        return m_readyToRunCodeDisabled;
    }

    void ForbidProcessMoreILBodyFixups() { m_pComposite->ForbidProcessMoreILBodyFixups(); }
    bool IsForbidProcessMoreILBodyFixups() { return m_pComposite->IsForbidProcessMoreILBodyFixups(); }

    BOOL HasNonShareablePInvokeStubs()
    {
        LIMITED_METHOD_CONTRACT;
        return m_pHeader->CoreHeader.Flags & READYTORUN_FLAG_NONSHARED_PINVOKE_STUBS;
    }

    bool MultiModuleVersionBubble()
    {
        LIMITED_METHOD_CONTRACT;
        return m_pHeader->CoreHeader.Flags & READYTORUN_FLAG_MULTIMODULE_VERSION_BUBBLE;
    }

    PTR_READYTORUN_IMPORT_SECTION GetImportSections(COUNT_T * pCount)
    {
        LIMITED_METHOD_CONTRACT;
        *pCount = m_nImportSections;
        return m_pImportSections;
    }

    PTR_READYTORUN_IMPORT_SECTION GetImportSectionFromIndex(COUNT_T index)
    {
        LIMITED_METHOD_CONTRACT;
        _ASSERTE(index < m_nImportSections);
        return m_pImportSections + index;
    }

    PTR_READYTORUN_IMPORT_SECTION GetImportSectionForRVA(RVA rva)
    {
        LIMITED_METHOD_CONTRACT;

        PTR_READYTORUN_IMPORT_SECTION pEnd = m_pImportSections + m_nImportSections;
        for (PTR_READYTORUN_IMPORT_SECTION pSection = m_pImportSections; pSection < pEnd; pSection++)
        {
            if (rva >= VAL32(pSection->Section.VirtualAddress) && rva < VAL32(pSection->Section.VirtualAddress) + VAL32(pSection->Section.Size))
                return pSection;
        }

        return NULL;
    }

    PTR_BYTE GetDebugInfo(PTR_RUNTIME_FUNCTION pRuntimeFunction);

#ifdef FEATURE_READYTORUN_AUXILIARY_MODULES
    // Returns the AuxiliaryModuleMetadata section if available.
    ReadyToRun_AuxiliaryModuleMetadata* GetAuxiliaryModuleMetadata() const
    {
        return m_pAuxiliaryModuleMetadata;
    }
#endif // FEATURE_READYTORUN_AUXILIARY_MODULES

    class MethodIterator
    {
        ReadyToRunInfo * m_pInfo;
        int m_methodDefIndex;

        NativeFormat::NativeHashtable::AllEntriesEnumerator m_genericEnum;
        NativeFormat::NativeParser m_genericParser;
        uint m_genericCurrentOffset;
        RID m_genericCurrentRid;
        PCCOR_SIGNATURE m_genericCurrentSig;
        NativeFormat::NativeReader* m_currentReader;
        uint m_currentOffset;
        uint m_tableIndex;
        NativeFormat::NativeArray m_currentMethodDefs;
        NativeFormat::NativeHashtable m_currentInstances;
        bool m_tableInitialized;

        void ParseGenericMethodSignatureAndRid(uint *offset, RID *rid);

    public:
        MethodIterator(ReadyToRunInfo * pInfo) :
            m_pInfo(pInfo),
            m_methodDefIndex(-1),
            m_genericEnum(),
            m_genericParser(),
            m_genericCurrentOffset(-1),
            m_genericCurrentRid(-1),
            m_genericCurrentSig(NULL),
            m_currentReader(&pInfo->m_nativeReader),
            m_currentOffset(0),
            m_tableIndex(0),
            m_tableInitialized(false)
        {
        }

        BOOL Next();

        MethodDesc * GetMethodDesc();
        MethodDesc * GetMethodDesc_NoRestore();
        PCODE GetMethodStartAddress();
    };

    static DWORD GetFieldBaseOffset(MethodTable * pMT);

#ifdef FEATURE_INLINE_TRACKING
    PTR_PersistentInlineTrackingMapR2R GetInlineTrackingMap()
    {
        return m_pPersistentInlineTrackingMap;
    }

    bool HasReadyToRunInlineTrackingMap()
    {
        return (m_pPersistentInlineTrackingMap != NULL || m_pCrossModulePersistentInlineTrackingMap != NULL);
    }

    COUNT_T GetInliners(PTR_Module inlineeOwnerMod, mdMethodDef inlineeTkn, COUNT_T inlinersSize, MethodInModule *inliners, BOOL *incompleteData)
    {
        COUNT_T inlinersCount = 0;
        if (m_pPersistentInlineTrackingMap != NULL)
        {
            COUNT_T newInliners = m_pPersistentInlineTrackingMap->GetInliners(inlineeOwnerMod, inlineeTkn, inlinersSize, inliners, incompleteData);
            if (newInliners < inlinersSize)
            {
                inlinersSize -= newInliners;
                inliners += newInliners;
            }
            inlinersCount += newInliners;
        }

        if (m_pCrossModulePersistentInlineTrackingMap != NULL)
        {
            COUNT_T newInliners = m_pCrossModulePersistentInlineTrackingMap->GetInliners(inlineeOwnerMod, inlineeTkn, inlinersSize, inliners, incompleteData);
            if (newInliners < inlinersSize)
            {
                inlinersSize -= newInliners;
                inliners += newInliners;
            }
            inlinersCount += newInliners;
        }

        return inlinersCount;
    }
#endif // FEATURE_INLINE_TRACKING

    bool MayHaveCustomAttribute(WellKnownAttribute attribute, mdToken token);
    void DisableCustomAttributeFilter();

    bool TryGetPrecachedExternalTypeMap(MethodTable* pGroupType, NativeFormat::NativeHashtable* pTypeMap, NativeFormat::NativeParser* pNamedEntries);
    bool HasPrecachedExternalTypeMap(MethodTable* pGroupType);
    TypeHandle FindPrecachedExternalTypeMapEntry(MethodTable* pGroupType, LPCUTF8 pKey);

    bool CheckForUniqueExternalTypeMapKeys(MethodTable* pGroupType, ExternalTypeNameHash *pHash);

    bool TryGetPrecachedProxyTypeMap(MethodTable* pGroupType, NativeFormat::NativeHashtable* pTypeMap, NativeFormat::NativeParser* pNamedEntries);
    bool HasPrecachedProxyTypeMap(MethodTable* pGroupType);
    TypeHandle FindPrecachedProxyTypeMapEntry(MethodTable* pGroupType, TypeHandle key);

    bool HasTypeMapAssemblyTargets(MethodTable* pGroupType, COUNT_T* pCount);

    COUNT_T GetTypeMapAssemblyTargets(MethodTable* pGroupType, Module** pTargetModules, COUNT_T count);

    BOOL IsImageVersionAtLeast(int majorVersion, int minorVersion);
private:
    BOOL GetTypeNameFromToken(IMDInternalImport * pImport, mdToken mdType, LPCUTF8 * ppszName, LPCUTF8 * ppszNameSpace);
    BOOL GetEnclosingToken(IMDInternalImport * pImport, ModuleBase *pModule1, mdToken mdType, mdToken * pEnclosingToken);
    BOOL CompareTypeNameOfTokens(mdToken mdToken1, IMDInternalImport * pImport1, ModuleBase *pModule1, mdToken mdToken2, IMDInternalImport * pImport2, ModuleBase *pModule2);

    PTR_MethodDesc GetMethodDescForEntryPointInNativeImage(PCODE entryPoint);
    bool SetMethodDescForEntryPointInNativeImage(PCODE entryPoint, PTR_MethodDesc methodDesc);

    PTR_ReadyToRunCoreInfo GetComponentInfo() { return dac_cast<PTR_ReadyToRunCoreInfo>(&m_component); }

    friend struct ::cdac_data<ReadyToRunInfo>;
};

template<>
struct cdac_data<ReadyToRunInfo>
{
    static constexpr size_t ReadyToRunHeader = offsetof(ReadyToRunInfo, m_pHeader);
    static constexpr size_t CompositeInfo = offsetof(ReadyToRunInfo, m_pCompositeInfo);
    static constexpr size_t NumRuntimeFunctions = offsetof(ReadyToRunInfo, m_nRuntimeFunctions);
    static constexpr size_t RuntimeFunctions = offsetof(ReadyToRunInfo, m_pRuntimeFunctions);
#ifdef FEATURE_COLD_R2R_CODE
    static constexpr size_t NumHotColdMap = offsetof(ReadyToRunInfo, m_nHotColdMap);
    static constexpr size_t HotColdMap = offsetof(ReadyToRunInfo, m_pHotColdMap);
#endif // FEATURE_COLD_R2R_CODE
#ifndef TARGET_WASMARCH
    static constexpr size_t DelayLoadMethodCallThunks = offsetof(ReadyToRunInfo, m_pSectionDelayLoadMethodCallThunks);
#endif // !TARGET_WASMARCH
    static constexpr size_t DebugInfoSection = offsetof(ReadyToRunInfo, m_pSectionDebugInfo);
    static constexpr size_t ExceptionInfoSection = offsetof(ReadyToRunInfo, m_pSectionExceptionInfo);
    static constexpr size_t ImportSections = offsetof(ReadyToRunInfo, m_pImportSections);
    static constexpr size_t NumImportSections = offsetof(ReadyToRunInfo, m_nImportSections);
    static constexpr size_t EntryPointToMethodDescMap = offsetof(ReadyToRunInfo, m_entryPointToMethodDescMap);
    static constexpr size_t LoadedImageBase = offsetof(ReadyToRunInfo, m_pLoadedImageBase);
    static constexpr size_t Composite = offsetof(ReadyToRunInfo, m_pComposite);
#ifdef TARGET_WASMARCH
    static constexpr size_t MinVirtualIP = offsetof(ReadyToRunInfo, m_minVirtualIP);
    static constexpr size_t GCInfoBase = offsetof(ReadyToRunInfo, m_gcInfoBase);
#endif // TARGET_WASMARCH
};

class DynamicHelpers
{
private:
    static void EmitHelperWithArg(BYTE*& pCode, size_t rxOffset, LoaderAllocator * pAllocator, TADDR arg, PCODE target);

    static PCODE GetDictionaryLookupHelper(CorInfoHelpFunc jitHelper);
public:
    static PCODE CreateHelper(LoaderAllocator * pAllocator, TADDR arg, PCODE target);
    static PCODE CreateHelperWithArg(LoaderAllocator * pAllocator, TADDR arg, PCODE target);
    static PCODE CreateHelper(LoaderAllocator * pAllocator, TADDR arg, TADDR arg2, PCODE target);
    static PCODE CreateHelperArgMove(LoaderAllocator * pAllocator, TADDR arg, PCODE target);
    static PCODE CreateReturn(LoaderAllocator * pAllocator);
    static PCODE CreateReturnConst(LoaderAllocator * pAllocator, TADDR arg);
    static PCODE CreateReturnIndirConst(LoaderAllocator * pAllocator, TADDR arg, INT8 offset);
    static PCODE CreateHelperWithTwoArgs(LoaderAllocator * pAllocator, TADDR arg, PCODE target);
    static PCODE CreateHelperWithTwoArgs(LoaderAllocator * pAllocator, TADDR arg, TADDR arg2, PCODE target);
    static PCODE CreateDictionaryLookupHelper(LoaderAllocator * pAllocator, CORINFO_RUNTIME_LOOKUP * pLookup, DWORD dictionaryIndexAndSlot, Module * pModule);
};

struct DynamicHelperStubArgs
{
    TADDR Constant1;
    TADDR Constant2;
    TADDR Helper;
};

struct GenericDictionaryDynamicHelperStubData
{
    UINT32 SecondIndir;
    UINT32 LastIndir;
    UINT32 SizeOffset;
    UINT32 SlotOffset;
    GenericHandleArgs *HandleArgs;
};

#ifdef FEATURE_PORTABLE_ENTRYPOINTS
struct GenericDictionaryDynamicHelperStubData_PortableEntryPoint
{
    PCODE HelperFunctionTableIndex;
    GenericDictionaryDynamicHelperStubData stubData;
};
#endif

class ReadyToRunLoadedImage
{
    TADDR m_pImageBase;
    uint32_t m_imageSize;

    void* m_pImageCleanupData;

    void(*m_pfnCleanup)(void*);

#ifdef FEATURE_R2R_PGO
    Volatile<bool> m_pgoSchemaOffsetsValidated = false;
#endif

public:
    ReadyToRunLoadedImage(TADDR m_pImageBase, uint32_t imageSize)
        : m_pImageBase(m_pImageBase), m_imageSize(imageSize), m_pImageCleanupData(nullptr), m_pfnCleanup(nullptr)
    {
    }

    ReadyToRunLoadedImage(TADDR m_pImageBase, uint32_t imageSize, void* pImageCleanupData, void(*pfnCleanup)(void*))
        : m_pImageBase(m_pImageBase), m_imageSize(imageSize), m_pImageCleanupData(pImageCleanupData), m_pfnCleanup(pfnCleanup)
    {
    }

    ReadyToRunLoadedImage(const ReadyToRunLoadedImage&) = delete;
    ReadyToRunLoadedImage& operator=(const ReadyToRunLoadedImage&) = delete;
    ReadyToRunLoadedImage(ReadyToRunLoadedImage&&) = delete;
    ReadyToRunLoadedImage& operator=(ReadyToRunLoadedImage&&) = delete;

    ~ReadyToRunLoadedImage()
    {
        if (m_pfnCleanup)
            m_pfnCleanup(m_pImageCleanupData);
    }

    TADDR GetBase() const
    {
        return m_pImageBase;
    }

    uint32_t GetVirtualSize() const
    {
        return m_imageSize;
    }

#ifdef FEATURE_R2R_PGO
    void EnsurePgoSchemaOffsetsValidated(const BYTE* section, UINT32 sectionSize, UINT32 schemaCount);
#endif

    TADDR GetDirectoryData(IMAGE_DATA_DIRECTORY* pDir, uint32_t* pSize = nullptr) const
    {
        if (pSize != nullptr)
            *pSize = pDir->Size;
        return m_pImageBase + pDir->VirtualAddress;
    }

    TADDR GetRvaData(RVA rva) const
    {
        return m_pImageBase + rva;
    }

    RVA GetDataRva(TADDR data) const
    {
        _ASSERTE_MSG(data >= m_pImageBase && data < m_pImageBase + m_imageSize, "Data pointer is outside of loaded image.");
        return (RVA)(data - m_pImageBase);
    }
};

#endif // _READYTORUNINFO_H_
