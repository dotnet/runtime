// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using CorElementType = Microsoft.Diagnostics.DataContractReader.Contracts.CorElementType;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

// This file contains managed declarations for the SOS-DAC interfaces.
// See src/coreclr/inc/sospriv.idl

#pragma warning disable CS0649 // Field is never assigned to, and will always have its default value
public enum CLRDataOtherNotifyFlag
{
    CLRDATA_NOTIFY_ON_MODULE_LOAD = 0x1,
    CLRDATA_NOTIFY_ON_MODULE_UNLOAD = 0x2,
    CLRDATA_NOTIFY_ON_EXCEPTION = 0x4,
    CLRDATA_NOTIFY_ON_EXCEPTION_CATCH_ENTER = 0x8
}

public struct DacpThreadStoreData
{
    public int threadCount;
    public int unstartedThreadCount;
    public int backgroundThreadCount;
    public int pendingThreadCount;
    public int deadThreadCount;
    public ClrDataAddress firstThread;
    public ClrDataAddress finalizerThread;
    public ClrDataAddress gcThread;
    public int fHostConfig; // Uses hosting flags defined above
};

public enum DacpAppDomainDataStage : uint
{
    STAGE_CREATING,
    STAGE_READYFORMANAGEDCODE,
    STAGE_ACTIVE,
    STAGE_OPEN,
    STAGE_UNLOAD_REQUESTED,
    STAGE_EXITING,
    STAGE_EXITED,
    STAGE_FINALIZING,
    STAGE_FINALIZED,
    STAGE_HANDLETABLE_NOACCESS,
    STAGE_CLEARED,
    STAGE_COLLECTED,
    STAGE_CLOSED
};

public struct DacpAppDomainData
{
    // The pointer to the AppDomain or SystemDomain.
    // It's useful to keep this around in the structure
    public ClrDataAddress AppDomainPtr;
    public ClrDataAddress AppSecDesc;
    public ClrDataAddress pLowFrequencyHeap;
    public ClrDataAddress pHighFrequencyHeap;
    public ClrDataAddress pStubHeap;
    public ClrDataAddress DomainLocalBlock;
    public ClrDataAddress pDomainLocalModules;
    // The creation sequence number of this app domain (starting from 1)
    public uint dwId;
    public int AssemblyCount;
    public int FailedAssemblyCount;
    public DacpAppDomainDataStage appDomainStage;
};

public struct DacpAppDomainStoreData
{
    public ClrDataAddress sharedDomain;
    public ClrDataAddress systemDomain;
    public int DomainCount;
};

public struct DacpAssemblyData
{
    public ClrDataAddress AssemblyPtr;
    public ClrDataAddress ClassLoader;
    public ClrDataAddress ParentDomain;
    public ClrDataAddress DomainPtr;
    public ClrDataAddress AssemblySecDesc;
    public int isDynamic;
    public uint ModuleCount;
    public uint LoadContext;
    public int isDomainNeutral; // Always false, preserved for backward compatibility
    public uint dwLocationFlags;
}

public struct DacpThreadData
{
    public int corThreadId;
    public int osThreadId;
    public int state;
    public uint preemptiveGCDisabled;
    public ClrDataAddress allocContextPtr;
    public ClrDataAddress allocContextLimit;
    public ClrDataAddress context;
    public ClrDataAddress domain;
    public ClrDataAddress pFrame;
    public int lockCount;
    public ClrDataAddress firstNestedException;  // Pass this pointer to DacpNestedExceptionInfo
    public ClrDataAddress teb;
    public ClrDataAddress fiberData;
    public ClrDataAddress lastThrownObjectHandle;
    public ClrDataAddress nextThread;
}

public struct DacpAllocData
{
    public ClrDataAddress allocBytes;
    public ClrDataAddress allocBytesLoh;
}

public struct DacpModuleData
{
    public enum TransientFlags : uint
    {
        IsEditAndContinue = 0x00000208, // Flags for .NET Framework (0x00000200) and .NET Core (0x00000008)
    };

    public ClrDataAddress Address;
    public ClrDataAddress PEAssembly; // Actually the module address in .NET 9+
    public ClrDataAddress ilBase;
    public ClrDataAddress metadataStart;
    public ulong metadataSize;
    public ClrDataAddress Assembly; // Assembly pointer
    public uint isReflection;
    public uint isPEFile;

    public ulong dwBaseClassIndex; // Always 0 - .NET no longer has this
    public ulong dwModuleID; // Always 0 - .NET no longer has this

    public uint dwTransientFlags;

    public ClrDataAddress TypeDefToMethodTableMap;
    public ClrDataAddress TypeRefToMethodTableMap;
    public ClrDataAddress MethodDefToDescMap;
    public ClrDataAddress FieldDefToDescMap;
    public ClrDataAddress MemberRefToDescMap;
    public ClrDataAddress FileReferencesMap;
    public ClrDataAddress ManifestModuleReferencesMap;

    public ClrDataAddress LoaderAllocator;
    public ClrDataAddress ThunkHeap;

    public ulong dwModuleIndex; // Always 0 - .NET no longer has this
}

public enum ModuleMapType
{
    TYPEDEFTOMETHODTABLE = 0x0,
    TYPEREFTOMETHODTABLE = 0x1
}

public struct DacpMethodTableData
{
    public int bIsFree; // everything else is NULL if this is true.
    public ClrDataAddress module;
    public ClrDataAddress klass;
    public ClrDataAddress parentMethodTable;
    public ushort wNumInterfaces;
    public ushort wNumMethods;
    public ushort wNumVtableSlots;
    public ushort wNumVirtuals;
    public uint baseSize;
    public uint componentSize;
    public uint /*mdTypeDef*/ cl; // Metadata token
    public uint dwAttrClass; // cached metadata
    public int bIsShared;  // Always false, preserved for backward compatibility
    public int bIsDynamic;
    public int bContainsGCPointers;
}

public enum DacpObjectType
{
    OBJ_STRING = 0,
    OBJ_FREE,
    OBJ_OBJECT,
    OBJ_ARRAY,
    OBJ_OTHER
};

public struct DacpObjectData
{
    public ClrDataAddress MethodTable;
    public DacpObjectType ObjectType;
    public ulong Size;
    public ClrDataAddress ElementTypeHandle;
    public uint ElementType;
    public uint dwRank;
    public ulong dwNumComponents;
    public ulong dwComponentSize;
    public ClrDataAddress ArrayDataPtr;
    public ClrDataAddress ArrayBoundsPtr;
    public ClrDataAddress ArrayLowerBoundsPtr;
    public ulong RCW;
    public ulong CCW;
}

public struct DacpUsefulGlobalsData
{
    public ClrDataAddress ArrayMethodTable;
    public ClrDataAddress StringMethodTable;
    public ClrDataAddress ObjectMethodTable;
    public ClrDataAddress ExceptionMethodTable;
    public ClrDataAddress FreeMethodTable;
}
#pragma warning restore CS0649 // Field is never assigned to, and will always have its default value

public struct DacpMethodTableFieldData
{
    public ushort wNumInstanceFields;
    public ushort wNumStaticFields;
    public ushort wNumThreadStaticFields;
    public ClrDataAddress FirstField;
    public ushort wContextStaticOffset;
    public ushort wContextStaticsSize;
};

public enum MethodTableInitializationFlags
{
    MethodTableInitialized = 1,
    MethodTableInitializationFailed = 2
};

public struct DacpReJitData
{
    // FIXME[cdac]: the C++ definition enum doesn't have an explicit underlying type or constant values for the flags
    public enum Flags : uint
    {
        kUnknown = 0,
        kRequested = 1,
        kActive = 2,
        kReverted = 3,
    };

    public ClrDataAddress rejitID;
    public Flags flags; /* = Flags::kUnknown*/
    public ClrDataAddress NativeCodeAddr;
};

public struct DacpMethodDescData
{
    public int bHasNativeCode;
    public int bIsDynamic;
    public ushort wSlotNumber;
    public ClrDataAddress NativeCodeAddr;
    // Useful for breaking when a method is jitted.
    public ClrDataAddress AddressOfNativeCodeSlot;

    public ClrDataAddress MethodDescPtr;
    public ClrDataAddress MethodTablePtr;
    public ClrDataAddress ModulePtr;

    public uint /*mdToken*/ MDToken;
    public ClrDataAddress GCInfo;
    public ClrDataAddress GCStressCodeCopy;

    // This is only valid if bIsDynamic is true
    public ClrDataAddress managedDynamicMethodObject;

    public ClrDataAddress requestedIP;

    // Gives info for the single currently active version of a method
    public DacpReJitData rejitDataCurrent;

    // Gives info corresponding to requestedIP (for !ip2md)
    public DacpReJitData rejitDataRequested;

    // Total number of rejit versions that have been jitted
    public uint /*ULONG*/ cJittedRejitVersions;

}

public struct DacpMethodDescTransparencyData
{
    public int bHasCriticalTransparentInfo;
    public int bIsCritical;
    public int bIsTreatAsSafe;
}

public struct DacpMethodTableTransparencyData
{
    public int bHasCriticalTransparentInfo;
    public int bIsCritical;
    public int bIsTreatAsSafe;
}

public static class GCConstants
{
    public const int DAC_NUMBERGENERATIONS = 4;

    public const int DAC_NUM_GC_DATA_POINTS = 9;
    public const int DAC_MAX_COMPACT_REASONS_COUNT = 11;
    public const int DAC_MAX_EXPAND_MECHANISMS_COUNT = 6;
    public const int DAC_MAX_GC_MECHANISM_BITS_COUNT = 2;
    public const int DAC_MAX_GLOBAL_GC_MECHANISMS_COUNT = 6;
}

public struct DacpGcHeapData
{
    public int bServerMode;
    public int bGcStructuresValid;
    public uint HeapCount;
    public uint g_max_generation;
}

public struct DacpGenerationData
{
    public ClrDataAddress start_segment;
    public ClrDataAddress allocation_start;

    // These are examined only for generation 0, otherwise NULL
    public ClrDataAddress allocContextPtr;
    public ClrDataAddress allocContextLimit;
}

public struct DacpGcHeapDetails
{
    public ClrDataAddress heapAddr; // Only filled in server mode, otherwise NULL
    public ClrDataAddress alloc_allocated;

    public ClrDataAddress mark_array;
    public ClrDataAddress current_c_gc_state;
    public ClrDataAddress next_sweep_obj;
    public ClrDataAddress saved_sweep_ephemeral_seg;
    public ClrDataAddress saved_sweep_ephemeral_start;
    public ClrDataAddress background_saved_lowest_address;
    public ClrDataAddress background_saved_highest_address;

    [System.Runtime.CompilerServices.InlineArray(GCConstants.DAC_NUMBERGENERATIONS)]
    public struct GenerationDataArray
    {
        private DacpGenerationData _;
    }
    public GenerationDataArray generation_table;

    public ClrDataAddress ephemeral_heap_segment;

    [System.Runtime.CompilerServices.InlineArray(GCConstants.DAC_NUMBERGENERATIONS + 3)]
    public struct FinalizationDataArray
    {
        private ClrDataAddress _;
    }
    public FinalizationDataArray finalization_fill_pointers;

    public ClrDataAddress lowest_address;
    public ClrDataAddress highest_address;
    public ClrDataAddress card_table;
}

public struct DacpHeapSegmentData
{
    public ClrDataAddress segmentAddr;
    public ClrDataAddress allocated;
    public ClrDataAddress committed;
    public ClrDataAddress reserved;
    public ClrDataAddress used;
    public ClrDataAddress mem;
    public ClrDataAddress next; /* pass this to request if non-null to get the next segments */
    public ClrDataAddress gc_heap; /* only filled in server mode, otherwise NULL */
    public ClrDataAddress highAllocMark; /* if this is the ephemeral segment highMark includes the ephemeral generation */

    public nuint flags;
    public ClrDataAddress background_allocated;
}

public struct DacpOomData
{
    public int reason;
    public ulong alloc_size;
    public ulong available_pagefile_mb;
    public ulong gc_index;
    public int fgm;
    public ulong size;
    public int loh_p; // BOOL
}

public struct DacpGcHeapAnalyzeData
{
    public ClrDataAddress heapAddr;
    public ClrDataAddress internal_root_array;
    public ulong internal_root_array_index;
    public int heap_analyze_success; // BOOL
}

[GeneratedComInterface]
[Guid("286CA186-E763-4F61-9760-487D43AE4341")]
public partial interface ISOSEnum
{
    [PreserveSig]
    int Skip(uint count);

    [PreserveSig]
    int Reset();

    [PreserveSig]
    int GetCount(DacNullableByRef<uint> pCount);
}

public enum JitTypes
{
    TYPE_UNKNOWN = 0,
    TYPE_JIT,
    TYPE_PJIT,
    TYPE_INTERPRETER
}

public struct DacpCodeHeaderData
{
    public ClrDataAddress GCInfo;
    public JitTypes JITType;
    public ClrDataAddress MethodDescPtr;
    public ClrDataAddress MethodStart;
    public uint MethodSize;
    public ClrDataAddress ColdRegionStart;
    public uint ColdRegionSize;
    public uint HotRegionSize;
}

public struct DacpFieldDescData
{
    public CorElementType Type;
    public CorElementType sigType;     // ELEMENT_TYPE_XXX from signature. We need this to display pretty name for String in minidump's case
    public ClrDataAddress MTOfType; // NULL if Type is not loaded
    public ClrDataAddress ModuleOfType;
    public uint TokenOfType;
    public uint mb;
    public ClrDataAddress MTOfEnclosingClass;
    public uint dwOffset;
    public int bIsThreadLocal;
    public int bIsContextLocal;
    public int bIsStatic;
    public ClrDataAddress NextField;
};

public struct DacpJitManagerInfo
{
    public ClrDataAddress managerAddr;
    public uint codeType;
    public ClrDataAddress ptrHeapList;
};

[StructLayout(LayoutKind.Explicit, Size = 0x18)]
public struct DacpJitCodeHeapInfo
{
    public enum CodeHeapType : uint
    {
        CODEHEAP_LOADER = 0,
        CODEHEAP_HOST,
        CODEHEAP_UNKNOWN,
    }
    [FieldOffset(0)]    public CodeHeapType codeHeapType;
    [FieldOffset(8)]    public ClrDataAddress LoaderHeap;    // valid when codeHeapType == CODEHEAP_LOADER
    [FieldOffset(8)]    public ClrDataAddress baseAddr;      // valid when codeHeapType == CODEHEAP_HOST
    [FieldOffset(0x10)] public ClrDataAddress currentAddr;  // valid when codeHeapType == CODEHEAP_HOST
};

public struct DacpSyncBlockData
{
    public enum COMFlagsEnum : uint
    {
        HasCCW = 0x1,
        HasRCW = 0x2,
        HasCCF = 0x4
    }
    public ClrDataAddress Object;
    public Interop.BOOL bFree;
    public ClrDataAddress SyncBlockPointer;
    public uint COMFlags;
    public uint MonitorHeld;
    public uint Recursion;
    public ClrDataAddress HoldingThread;
    public uint AdditionalThreadCount;
    public ClrDataAddress appDomainPtr;
    public uint SyncBlockCount;
};

public struct DacpSyncBlockCleanupData
{
    public ClrDataAddress SyncBlockPointer;
    public ClrDataAddress nextSyncBlock;
    public ClrDataAddress blockRCW;
    public ClrDataAddress blockClassFactory;
    public ClrDataAddress blockCCW;
};

public struct SOSHandleData
{
    public ClrDataAddress AppDomain;
    public ClrDataAddress Handle;
    public ClrDataAddress Secondary;
    public uint Type;
    public int StrongReference; // BOOL
    public uint RefCount;
    public uint JupiterRefCount;
    public int IsPegged; // BOOL
}

[GeneratedComInterface]
[Guid("3E269830-4A2B-4301-8EE2-D6805B29B2FA")]
public partial interface ISOSHandleEnum : ISOSEnum
{
    [PreserveSig]
    int Next(uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] SOSHandleData[] handles, DacNullableByRef<uint> pNeeded);
}

public struct DACEHInfo
{
    public enum EHClauseType : uint
    {
        EHFault,
        EHFinally,
        EHFilter,
        EHTyped,
        EHUnknown,
    }
    public EHClauseType clauseType;
    public ClrDataAddress tryStartOffset;
    public ClrDataAddress tryEndOffset;
    public ClrDataAddress handlerStartOffset;
    public ClrDataAddress handlerEndOffset;
    public Interop.BOOL isDuplicateClause;
    public ClrDataAddress filterOffset;
    public Interop.BOOL isCatchAllHandler;
    public ClrDataAddress moduleAddr;
    public ClrDataAddress mtCatch;
    public uint tokCatch;
}

public enum SOSStackSourceType : uint
{
    SOS_StackSourceIP = 0,
    SOS_StackSourceFrame = 1,
    SOS_StackSourceOther = 2,
}

public struct SOSStackRefData
{
    public int HasRegisterInformation; // BOOL
    public int Register;
    public int Offset;
    public ClrDataAddress Address;
    public ClrDataAddress Object;
    public uint Flags;
    public SOSStackSourceType SourceType;
    public ClrDataAddress Source;
    public ClrDataAddress StackPointer;
}

public struct SOSStackRefError
{
    public SOSStackSourceType SourceType;
    public ClrDataAddress Source;
    public ClrDataAddress StackPointer;
}

[GeneratedComInterface]
[Guid("774F4E1B-FB7B-491B-976D-A8130FE355E9")]
public partial interface ISOSStackRefErrorEnum : ISOSEnum
{
    [PreserveSig]
    int Next(uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] SOSStackRefError[] refs, DacNullableByRef<uint> pFetched);
}

[GeneratedComInterface]
[Guid("8FA642BD-9F10-4799-9AA3-512AE78C77EE")]
public partial interface ISOSStackRefEnum : ISOSEnum
{
    [PreserveSig]
    int Next(uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] SOSStackRefData[] refs, DacNullableByRef<uint> pFetched);

    [PreserveSig]
    int EnumerateErrors(DacComNullableByRef<ISOSStackRefErrorEnum> ppEnum);
}

public struct SOSMemoryRegion
{
    public ClrDataAddress Start;
    public ClrDataAddress Size;
    public ClrDataAddress ExtraData;
    public int Heap;
}

[GeneratedComInterface]
[Guid("E4B860EC-337A-40C0-A591-F09A9680690F")]
public partial interface ISOSMemoryEnum : ISOSEnum
{
    [PreserveSig]
    int Next(uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] SOSMemoryRegion[] memRegions, DacNullableByRef<uint> pNeeded);
}

public struct DacpCCWData
{
    public ClrDataAddress outerIUnknown;
    public ClrDataAddress managedObject;
    public ClrDataAddress handle;
    public ClrDataAddress ccwAddress;
    public int refCount;
    public int interfaceCount;
    public Interop.BOOL isNeutered;
    public int jupiterRefCount;
    public Interop.BOOL isPegged;
    public Interop.BOOL isGlobalPegged;
    public Interop.BOOL hasStrongRef;
    public Interop.BOOL isExtendsCOMObject;
    public Interop.BOOL isAggregated;
}

public struct DacpCOMInterfacePointerData
{
    public ClrDataAddress methodTable;
    public ClrDataAddress interfacePtr;
    public ClrDataAddress comContext;
}

public struct DacpRCWData
{
    public ClrDataAddress identityPointer;
    public ClrDataAddress unknownPointer;
    public ClrDataAddress managedObject;
    public ClrDataAddress jupiterObject;
    public ClrDataAddress vtablePtr;
    public ClrDataAddress creatorThread;
    public ClrDataAddress ctxCookie;
    public int refCount;
    public int interfaceCount;
    public Interop.BOOL isJupiterObject;
    public Interop.BOOL supportsIInspectable;
    public Interop.BOOL isAggregated;
    public Interop.BOOL isContained;
    public Interop.BOOL isFreeThreaded;
    public Interop.BOOL isDisconnected;
}

public enum VCSHeapType : int
{
    IndcellHeap = 0,
    LookupHeap = 1,
    ResolveHeap = 2,
    DispatchHeap = 3,
    CacheEntryHeap = 4,
    VtableHeap = 5
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("436f00f2-b42a-4b9f-870c-e73db66ae930")]
public partial interface ISOSDacInterface
{
    // All functions are explicitly PreserveSig so that we can just return E_NOTIMPL instead of throwing
    // as the cDAC slowly replaces parts of the DAC.

    // ThreadStore
    [PreserveSig]
    int GetThreadStoreData(DacNullableByRef<DacpThreadStoreData> data);

    // AppDomains
    [PreserveSig]
    int GetAppDomainStoreData(DacNullableByRef<DacpAppDomainStoreData> data);
    [PreserveSig]
    int GetAppDomainList(uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] ClrDataAddress[] values, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetAppDomainData(ClrDataAddress addr, DacNullableByRef<DacpAppDomainData> data);
    [PreserveSig]
    int GetAppDomainName(ClrDataAddress addr, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> name, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetDomainFromContext(ClrDataAddress context, DacNullableByRef<ClrDataAddress> domain);

    // Assemblies
    [PreserveSig]
    int GetAssemblyList(ClrDataAddress appDomain, int count, [In, Out, MarshalUsing(CountElementName = nameof(count))] ClrDataAddress[]? values, DacNullableByRef<int> pNeeded);
    [PreserveSig]
    int GetAssemblyData(ClrDataAddress domain, ClrDataAddress assembly, DacNullableByRef<DacpAssemblyData> data);
    [PreserveSig]
    int GetAssemblyName(ClrDataAddress assembly, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> name, DacNullableByRef<uint> pNeeded);

    // Modules
    [PreserveSig]
    int GetModule(ClrDataAddress addr, DacComNullableByRef<IXCLRDataModule> mod);
    [PreserveSig]
    int GetModuleData(ClrDataAddress moduleAddr, DacNullableByRef<DacpModuleData> data);
    [PreserveSig]
    int TraverseModuleMap(ModuleMapType mmt, ClrDataAddress moduleAddr, nint pCallback, nint token);
    [PreserveSig]
    int GetAssemblyModuleList(ClrDataAddress assembly, uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] ClrDataAddress[] modules, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetILForModule(ClrDataAddress moduleAddr, int rva, DacNullableByRef<ClrDataAddress> il);

    // Threads
    [PreserveSig]
    int GetThreadData(ClrDataAddress thread, DacNullableByRef<DacpThreadData> data);
    [PreserveSig]
    int GetThreadFromThinlockID(uint thinLockId, DacNullableByRef<ClrDataAddress> pThread);
    [PreserveSig]
    int GetStackLimits(ClrDataAddress threadPtr, DacNullableByRef<ClrDataAddress> lower, DacNullableByRef<ClrDataAddress> upper, DacNullableByRef<ClrDataAddress> fp);

    // MethodDescs
    [PreserveSig]
    int GetMethodDescData(ClrDataAddress methodDesc, ClrDataAddress ip, DacNullableByRef<DacpMethodDescData> data, uint cRevertedRejitVersions, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cRevertedRejitVersions))] Span<DacpReJitData> rgRevertedRejitData, DacNullableByRef<uint> pcNeededRevertedRejitData);
    [PreserveSig]
    int GetMethodDescPtrFromIP(ClrDataAddress ip, DacNullableByRef<ClrDataAddress> ppMD);
    [PreserveSig]
    int GetMethodDescName(ClrDataAddress methodDesc, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> name, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetMethodDescPtrFromFrame(ClrDataAddress frameAddr, DacNullableByRef<ClrDataAddress> ppMD);
    [PreserveSig]
    int GetMethodDescFromToken(ClrDataAddress moduleAddr, /*mdToken*/ uint token, DacNullableByRef<ClrDataAddress> methodDesc);
    [PreserveSig]
    int GetMethodDescTransparencyData(ClrDataAddress methodDesc, DacNullableByRef<DacpMethodDescTransparencyData> data);

    // JIT Data
    [PreserveSig]
    int GetCodeHeaderData(ClrDataAddress ip, DacNullableByRef<DacpCodeHeaderData> data);
    [PreserveSig]
    int GetJitManagerList(uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<DacpJitManagerInfo> managers, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetJitHelperFunctionName(ClrDataAddress ip, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<byte> name, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetJumpThunkTarget(/*T_CONTEXT*/ nint ctx, DacNullableByRef<ClrDataAddress> targetIP, DacNullableByRef<ClrDataAddress> targetMD);

    // ThreadPool
    [PreserveSig]
    int GetThreadpoolData(/*struct DacpThreadpoolData*/ nint data);
    [PreserveSig]
    int GetWorkRequestData(ClrDataAddress addrWorkRequest, /*struct DacpWorkRequestData*/ nint data);
    [PreserveSig]
    int GetHillClimbingLogEntry(ClrDataAddress addr, /*struct DacpHillClimbingLogEntry*/ nint data);

    // Objects
    [PreserveSig]
    int GetObjectData(ClrDataAddress objAddr, DacNullableByRef<DacpObjectData> data);
    [PreserveSig]
    int GetObjectStringData(ClrDataAddress obj, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> stringData, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetObjectClassName(ClrDataAddress obj, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> className, DacNullableByRef<uint> pNeeded);

    // MethodTable
    [PreserveSig]
    int GetMethodTableName(ClrDataAddress mt, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> mtName, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetMethodTableData(ClrDataAddress mt, DacNullableByRef<DacpMethodTableData> data);
    [PreserveSig]
    int GetMethodTableSlot(ClrDataAddress mt, uint slot, DacNullableByRef<ClrDataAddress> value);
    [PreserveSig]
    int GetMethodTableFieldData(ClrDataAddress mt, DacNullableByRef<DacpMethodTableFieldData> data);
    [PreserveSig]
    int GetMethodTableTransparencyData(ClrDataAddress mt, DacNullableByRef<DacpMethodTableTransparencyData> data);

    // EEClass
    [PreserveSig]
    int GetMethodTableForEEClass(ClrDataAddress eeClass, DacNullableByRef<ClrDataAddress> value);

    // FieldDesc
    [PreserveSig]
    int GetFieldDescData(ClrDataAddress fieldDesc, DacNullableByRef<DacpFieldDescData> data);

    // Frames
    [PreserveSig]
    int GetFrameName(ClrDataAddress vtableAddress, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> frameName, DacNullableByRef<uint> pNeeded);

    // PEFiles
    [PreserveSig]
    int GetPEFileBase(ClrDataAddress addr, DacNullableByRef<ClrDataAddress> peBase);
    [PreserveSig]
    int GetPEFileName(ClrDataAddress addr, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> fileName, DacNullableByRef<uint> pNeeded);

    // GC
    [PreserveSig]
    int GetGCHeapData(DacNullableByRef<DacpGcHeapData> data);
    [PreserveSig]
    int GetGCHeapList(uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] ClrDataAddress[] heaps, DacNullableByRef<uint> pNeeded); // svr only
    [PreserveSig]
    int GetGCHeapDetails(ClrDataAddress heap, DacNullableByRef<DacpGcHeapDetails> details);
    [PreserveSig]
    int GetGCHeapStaticData(DacNullableByRef<DacpGcHeapDetails> details);
    [PreserveSig]
    int GetHeapSegmentData(ClrDataAddress seg, DacNullableByRef<DacpHeapSegmentData> data);
    [PreserveSig]
    int GetOOMData(ClrDataAddress oomAddr, DacNullableByRef<DacpOomData> data);
    [PreserveSig]
    int GetOOMStaticData(DacNullableByRef<DacpOomData> data);
    [PreserveSig]
    int GetHeapAnalyzeData(ClrDataAddress addr, DacNullableByRef<DacpGcHeapAnalyzeData> data);
    [PreserveSig]
    int GetHeapAnalyzeStaticData(DacNullableByRef<DacpGcHeapAnalyzeData> data);

    // DomainLocal
    [PreserveSig]
    int GetDomainLocalModuleData(ClrDataAddress addr, /*struct DacpDomainLocalModuleData */ nint data);
    [PreserveSig]
    int GetDomainLocalModuleDataFromAppDomain(ClrDataAddress appDomainAddr, int moduleID, /*struct DacpDomainLocalModuleData */ nint data);
    [PreserveSig]
    int GetDomainLocalModuleDataFromModule(ClrDataAddress moduleAddr, /*struct DacpDomainLocalModuleData */ nint data);

    // ThreadLocal
    [PreserveSig]
    int GetThreadLocalModuleData(ClrDataAddress thread, uint index, /*struct DacpThreadLocalModuleData */ nint data);

    // SyncBlock
    [PreserveSig]
    int GetSyncBlockData(uint number, DacNullableByRef<DacpSyncBlockData> data);
    [PreserveSig]
    int GetSyncBlockCleanupData(ClrDataAddress addr, DacNullableByRef<DacpSyncBlockCleanupData> data);

    // Handles
    [PreserveSig]
    int GetHandleEnum(DacComNullableByRef<ISOSHandleEnum> ppHandleEnum);
    [PreserveSig]
    int GetHandleEnumForTypes([In, MarshalUsing(CountElementName = nameof(count))] uint[] types, uint count, DacComNullableByRef<ISOSHandleEnum> ppHandleEnum);
    [PreserveSig]
    int GetHandleEnumForGC(uint gen, DacComNullableByRef<ISOSHandleEnum> ppHandleEnum);

    // EH
    [PreserveSig]
    int TraverseEHInfo(ClrDataAddress ip, /*DUMPEHINFO*/ nint pCallback, nint token);
    [PreserveSig]
    int GetNestedExceptionData(ClrDataAddress exception, DacNullableByRef<ClrDataAddress> exceptionObject, DacNullableByRef<ClrDataAddress> nextNestedException);

    // StressLog
    [PreserveSig]
    int GetStressLogAddress(DacNullableByRef<ClrDataAddress> stressLog);

    // Heaps
    [PreserveSig]
    int TraverseLoaderHeap(ClrDataAddress loaderHeapAddr, /*VISITHEAP*/ nint pCallback);
    [PreserveSig]
    int GetCodeHeapList(ClrDataAddress jitManager, uint count, [In, MarshalUsing(CountElementName = nameof(count)), Out] DacpJitCodeHeapInfo[]? codeHeaps, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int TraverseVirtCallStubHeap(ClrDataAddress pAppDomain, VCSHeapType heaptype, /*VISITHEAP*/ nint pCallback);

    // Other
    [PreserveSig]
    int GetUsefulGlobals(DacNullableByRef<DacpUsefulGlobalsData> data);
    [PreserveSig]
    int GetClrWatsonBuckets(ClrDataAddress thread, nint pGenericModeBlock);
    [PreserveSig]
    int GetTLSIndex(DacNullableByRef<uint> pIndex);
    [PreserveSig]
    int GetDacModuleHandle(/*HMODULE*/ nint phModule);

    // COM
    [PreserveSig]
    int GetRCWData(ClrDataAddress addr, DacNullableByRef<DacpRCWData> data);
    [PreserveSig]
    int GetRCWInterfaces(ClrDataAddress rcw, uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] DacpCOMInterfacePointerData[]? interfaces, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetCCWData(ClrDataAddress ccw, DacNullableByRef<DacpCCWData> data);
    [PreserveSig]
    int GetCCWInterfaces(ClrDataAddress ccw, uint count, [In, MarshalUsing(CountElementName = nameof(count)), Out] DacpCOMInterfacePointerData[]? interfaces, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int TraverseRCWCleanupList(ClrDataAddress cleanupListPtr, /*VISITRCWFORCLEANUP*/ nint pCallback, nint token);

    // GC Reference Functions

    /*      GetStackReferences
     * Enumerates all references on a given callstack.
     */
    [PreserveSig]
    int GetStackReferences(int osThreadID, DacComNullableByRef<ISOSStackRefEnum> ppEnum);
    [PreserveSig]
    int GetRegisterName(int regName, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> buffer, DacNullableByRef<uint> pNeeded);

    [PreserveSig]
    int GetThreadAllocData(ClrDataAddress thread, DacNullableByRef<DacpAllocData> data);
    [PreserveSig]
    int GetHeapAllocData(uint count, /*struct DacpGenerationAllocData */ nint data, DacNullableByRef<uint> pNeeded);

    // For BindingDisplay plugin
    [PreserveSig]
    int GetFailedAssemblyList(ClrDataAddress appDomain, int count, [In, Out, MarshalUsing(CountElementName = nameof(count))] ClrDataAddress[] values, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetPrivateBinPaths(ClrDataAddress appDomain, int count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> paths, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetAssemblyLocation(ClrDataAddress assembly, int count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> location, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetAppDomainConfigFile(ClrDataAddress appDomain, int count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> configFile, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetApplicationBase(ClrDataAddress appDomain, int count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> appBase, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetFailedAssemblyData(ClrDataAddress assembly, DacNullableByRef<uint> pContext, DacNullableByRef<int> pResult);
    [PreserveSig]
    int GetFailedAssemblyLocation(ClrDataAddress assesmbly, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> location, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetFailedAssemblyDisplayName(ClrDataAddress assembly, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> name, DacNullableByRef<uint> pNeeded);
};

#pragma warning disable CS0649 // Field is never assigned to, and will always have its default value
public struct DacpExceptionObjectData
{
    public ClrDataAddress Message;
    public ClrDataAddress InnerException;
    public ClrDataAddress StackTrace;
    public ClrDataAddress WatsonBuckets;
    public ClrDataAddress StackTraceString;
    public ClrDataAddress RemoteStackTraceString;
    public int HResult;
    public int XCode;
}
#pragma warning restore CS0649 // Field is never assigned to, and will always have its default value

[GeneratedComInterface]
[Guid("A16026EC-96F4-40BA-87FB-5575986FB7AF")]
public partial interface ISOSDacInterface2
{
    [PreserveSig]
    int GetObjectExceptionData(ClrDataAddress objectAddress, DacNullableByRef<DacpExceptionObjectData> data);
    [PreserveSig]
    int IsRCWDCOMProxy(ClrDataAddress rcwAddress, DacNullableByRef<int> inDCOMProxy);
}

public struct DacpGCInterestingInfoData
{
    [System.Runtime.CompilerServices.InlineArray(GCConstants.DAC_NUM_GC_DATA_POINTS)]
    public struct InterestingDataPointsArray
    {
        private nuint _;
    }
    public InterestingDataPointsArray interestingDataPoints;


    [System.Runtime.CompilerServices.InlineArray(GCConstants.DAC_MAX_COMPACT_REASONS_COUNT)]
    public struct CompactReasonsArray
    {
        private nuint _;
    }
    public CompactReasonsArray compactReasons;

    [System.Runtime.CompilerServices.InlineArray(GCConstants.DAC_MAX_EXPAND_MECHANISMS_COUNT)]
    public struct ExpandMechanismsArray
    {
        private nuint _;
    }
    public ExpandMechanismsArray expandMechanisms;

    [System.Runtime.CompilerServices.InlineArray(GCConstants.DAC_MAX_GC_MECHANISM_BITS_COUNT)]
    public struct BitMechanismsArray
    {
        private nuint _;
    }
    public BitMechanismsArray bitMechanisms;

    [System.Runtime.CompilerServices.InlineArray(GCConstants.DAC_MAX_GLOBAL_GC_MECHANISMS_COUNT)]
    public struct GlobalMechanismsArray
    {
        private nuint _;
    }
    public GlobalMechanismsArray globalMechanisms;
}

[GeneratedComInterface]
[Guid("B08C5CDC-FD8A-49C5-AB38-5FEEF35235B4")]
public partial interface ISOSDacInterface3
{
    [PreserveSig]
    int GetGCInterestingInfoData(ClrDataAddress interestingInfoAddr, DacNullableByRef<DacpGCInterestingInfoData> data);
    [PreserveSig]
    int GetGCInterestingInfoStaticData(DacNullableByRef<DacpGCInterestingInfoData> data);
    [PreserveSig]
    int GetGCGlobalMechanisms(DacNullableByRef<DacpGCInterestingInfoData.GlobalMechanismsArray> globalMechanisms);
};

[GeneratedComInterface]
[Guid("74B9D34C-A612-4B07-93DD-5462178FCE11")]
public partial interface ISOSDacInterface4
{
    [PreserveSig]
    int GetClrNotification([In, Out, MarshalUsing(CountElementName = nameof(count))] ClrDataAddress[] arguments, int count, DacNullableByRef<int> pNeeded);
};

public struct DacpTieredVersionData
{
    public enum OptimizationTier
    {
        Unknown = 0,
        MinOptJitted = 1,
        Optimized = 2,
        QuickJitted = 3,
        OptimizedTier1 = 4,
        ReadyToRun = 5,
        OptimizedTier1OSR = 6,
        QuickJittedInstrumented = 7,
        OptimizedTier1Instrumented = 8,
    }

    public ClrDataAddress nativeCodeAddr;
    public OptimizationTier optimizationTier;
    public ClrDataAddress nativeCodeVersionNodePtr;
}

[GeneratedComInterface]
[Guid("127d6abe-6c86-4e48-8e7b-220781c58101")]
public partial interface ISOSDacInterface5
{
    [PreserveSig]
    int GetTieredVersions(
        ClrDataAddress methodDesc,
        int rejitId,
        [In, Out, MarshalUsing(CountElementName = nameof(cNativeCodeAddrs))] DacpTieredVersionData[]? nativeCodeAddrs,
        int cNativeCodeAddrs,
        DacNullableByRef<int> pcNativeCodeAddrs);
};

public struct DacpMethodTableCollectibleData
{
    public ClrDataAddress LoaderAllocatorObjectHandle;
    public int bCollectible;
}

[GeneratedComInterface]
[Guid("11206399-4B66-4EDB-98EA-85654E59AD45")]
public partial interface ISOSDacInterface6
{
    [PreserveSig]
    int GetMethodTableCollectibleData(ClrDataAddress mt, DacNullableByRef<DacpMethodTableCollectibleData> data);
};

public struct DacpReJitData2
{
    public enum Flags : uint
    {
        kUnknown = 0,
        kRequested = 1,
        kActive = 2,
        kReverted = 3,
    };

    public uint rejitID;
    public Flags flags; /* = Flags::kUnknown*/
    public ClrDataAddress il;
    public ClrDataAddress ilCodeVersionNodePtr;
}

public struct DacpProfilerILData
{
    public enum ModificationType
    {
        Unmodified,
        ILModified,
        ReJITModified,
    };

    public ModificationType type;
    public ClrDataAddress il;
    public uint rejitID;
};

[GeneratedComInterface]
[Guid("c1020dde-fe98-4536-a53b-f35a74c327eb")]
public partial interface ISOSDacInterface7
{
    [PreserveSig]
    int GetPendingReJITID(ClrDataAddress methodDesc, DacNullableByRef<int> pRejitId);
    [PreserveSig]
    int GetReJITInformation(ClrDataAddress methodDesc, int rejitId, DacNullableByRef<DacpReJitData2> pRejitData);
    [PreserveSig]
    int GetProfilerModifiedILInformation(ClrDataAddress methodDesc, DacNullableByRef<DacpProfilerILData> pILData);
    [PreserveSig]
    int GetMethodsWithProfilerModifiedIL(ClrDataAddress mod, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cMethodDescs))] Span<ClrDataAddress> methodDescs, int cMethodDescs, DacNullableByRef<int> pcMethodDescs);
};

[GeneratedComInterface]
[Guid("c12f35a9-e55c-4520-a894-b3dc5165dfce")]
public partial interface ISOSDacInterface8
{
    [PreserveSig]
    int GetNumberGenerations(DacNullableByRef<uint> pGenerations);

    // WKS
    [PreserveSig]
    int GetGenerationTable(uint cGenerations, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cGenerations))] Span<DacpGenerationData> pGenerationData, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetFinalizationFillPointers(uint cFillPointers, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cFillPointers))] Span<ClrDataAddress> pFinalizationFillPointers, DacNullableByRef<uint> pNeeded);

    // SVR
    [PreserveSig]
    int GetGenerationTableSvr(ClrDataAddress heapAddr, uint cGenerations, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cGenerations))] Span<DacpGenerationData> pGenerationData, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int GetFinalizationFillPointersSvr(ClrDataAddress heapAddr, uint cFillPointers, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cFillPointers))] Span<ClrDataAddress> pFinalizationFillPointers, DacNullableByRef<uint> pNeeded);

    [PreserveSig]
    int GetAssemblyLoadContext(ClrDataAddress methodTable, DacNullableByRef<ClrDataAddress> assemblyLoadContext);
}

[GeneratedComInterface]
[Guid("4eca42d8-7e7b-4c8a-a116-7bfbf6929267")]
public partial interface ISOSDacInterface9
{
    int GetBreakingChangeVersion();
}

[GeneratedComInterface]
[Guid("90B8FCC3-7251-4B0A-AE3D-5C13A67EC9AA")]
public partial interface ISOSDacInterface10
{
    [PreserveSig]
    int GetObjectComWrappersData(ClrDataAddress objAddr, DacNullableByRef<ClrDataAddress> rcw, uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] ClrDataAddress[]? mowList, DacNullableByRef<uint> pNeeded);
    [PreserveSig]
    int IsComWrappersCCW(ClrDataAddress ccw, DacNullableByRef<Interop.BOOL> isComWrappersCCW);
    [PreserveSig]
    int GetComWrappersCCWData(ClrDataAddress ccw, DacNullableByRef<ClrDataAddress> managedObject, DacNullableByRef<int> refCount);
    [PreserveSig]
    int IsComWrappersRCW(ClrDataAddress rcw, DacNullableByRef<Interop.BOOL> isComWrappersRCW);
    [PreserveSig]
    int GetComWrappersRCWData(ClrDataAddress rcw, DacNullableByRef<ClrDataAddress> identity);
}

[GeneratedComInterface]
[Guid("96BA1DB9-14CD-4492-8065-1CAAECF6E5CF")]
public partial interface ISOSDacInterface11
{
    [PreserveSig]
    int IsTrackedType(ClrDataAddress objAddr, DacNullableByRef<Interop.BOOL> isTrackedType, DacNullableByRef<Interop.BOOL> hasTaggedMemory);
    [PreserveSig]
    int GetTaggedMemory(ClrDataAddress objAddr, DacNullableByRef<ClrDataAddress> taggedMemory, DacNullableByRef<nuint> taggedMemorySizeInBytes);
}

[GeneratedComInterface]
[Guid("1b93bacc-8ca4-432d-943a-3e6e7ec0b0a3")]
public partial interface ISOSDacInterface12
{
    [PreserveSig]
    int GetGlobalAllocationContext(DacNullableByRef<ClrDataAddress> allocPtr, DacNullableByRef<ClrDataAddress> allocLimit);
}

[GeneratedComInterface]
[Guid("3176a8ed-597b-4f54-a71f-83695c6a8c5e")]
public partial interface ISOSDacInterface13
{
    [PreserveSig]
    int TraverseLoaderHeap(ClrDataAddress loaderHeapAddr, /*LoaderHeapKind*/ int kind, /*VISITHEAP*/ nint pCallback);
    [PreserveSig]
    int GetDomainLoaderAllocator(ClrDataAddress domainAddress, DacNullableByRef<ClrDataAddress> pLoaderAllocator);
    [PreserveSig]
    int GetLoaderAllocatorHeapNames(int count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<nint> ppNames, DacNullableByRef<int> pNeeded);
    [PreserveSig]
    int GetLoaderAllocatorHeaps(ClrDataAddress loaderAllocator, int count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<ClrDataAddress> pLoaderHeaps, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<int> pKinds, DacNullableByRef<int> pNeeded);
    [PreserveSig]
    int GetHandleTableMemoryRegions(DacComNullableByRef<ISOSMemoryEnum> ppEnum);
    [PreserveSig]
    int GetGCBookkeepingMemoryRegions(DacComNullableByRef<ISOSMemoryEnum> ppEnum);
    [PreserveSig]
    int GetGCFreeRegions(DacComNullableByRef<ISOSMemoryEnum> ppEnum);
    [PreserveSig]
    int LockedFlush();
}

[GeneratedComInterface]
[Guid("9aa22aca-6dc6-4a0c-b4e0-70d2416b9837")]
public partial interface ISOSDacInterface14
{
    [PreserveSig]
    int GetStaticBaseAddress(ClrDataAddress methodTable, DacNullableByRef<ClrDataAddress> nonGCStaticsAddress, DacNullableByRef<ClrDataAddress> GCStaticsAddress);
    [PreserveSig]
    int GetThreadStaticBaseAddress(ClrDataAddress methodTable, ClrDataAddress thread, DacNullableByRef<ClrDataAddress> nonGCStaticsAddress, DacNullableByRef<ClrDataAddress> GCStaticsAddress);
    [PreserveSig]
    int GetMethodTableInitializationFlags(ClrDataAddress methodTable, DacNullableByRef<MethodTableInitializationFlags> initializationStatus);
}

public struct SOSMethodData
{
    public ClrDataAddress MethodDesc;
    public ClrDataAddress Entrypoint;
    public ClrDataAddress DefiningMethodTable;
    public ClrDataAddress DefiningModule;
    public uint Token;
    public uint Slot;
}

[GeneratedComInterface]
[Guid("3c0fe725-c324-4a4f-8100-d399588a662e")]
public partial interface ISOSMethodEnum : ISOSEnum
{
    [PreserveSig]
    int Next(uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] SOSMethodData[] values, DacNullableByRef<uint> pNeeded);
}

[GeneratedComInterface]
[Guid("7ed81261-52a9-4a23-a358-c3313dea30a8")]
public partial interface ISOSDacInterface15
{
    [PreserveSig]
    int GetMethodTableSlotEnumerator(ClrDataAddress mt, DacComNullableByRef<ISOSMethodEnum> enumerator);
}

[GeneratedComInterface]
[Guid("4ba12ff8-daac-4e43-ac56-98cf8d5c595d")]
public partial interface ISOSDacInterface16
{
    [PreserveSig]
    int GetGCDynamicAdaptationMode(DacNullableByRef<int> pDynamicAdaptationMode);
}

// StressLog data structures for ISOSDacInterface17

public struct SOSStressLogData
{
    public uint LoggedFacilities;
    public uint Level;
    public uint MaxSizePerThread;
    public uint MaxSizeTotal;
    public int TotalChunks;
    public ulong TickFrequency;
    public ulong StartTimestamp;
    public ulong StartTime;
}

public struct SOSThreadStressLogData
{
    public ClrDataAddress ThreadLogAddress;
    public ulong ThreadId;
}

public struct SOSStressMsgData
{
    public uint Facility;
    public ClrDataAddress FormatString;
    public ulong Timestamp;
    public uint ArgumentCount;
}

[GeneratedComInterface]
[Guid("94a2bd3d-ab3d-43bf-81d8-3ae96b8e33cd")]
public partial interface ISOSStressLogThreadEnum : ISOSEnum
{
    [PreserveSig]
    int Next(uint count,
             [In, Out, MarshalUsing(CountElementName = nameof(count))]
             SOSThreadStressLogData[] values,
             DacNullableByRef<uint> pFetched);
}

[GeneratedComInterface]
[Guid("437cb033-afe7-4c0f-a4a7-82c891bc049e")]
public partial interface ISOSStressLogMsgEnum : ISOSEnum
{
    [PreserveSig]
    int Next(uint count,
             [In, Out, MarshalUsing(CountElementName = nameof(count))]
             SOSStressMsgData[] values,
             DacNullableByRef<uint> pFetched);

    [PreserveSig]
    int GetArguments(uint messageIndex,
                     uint argCount,
                     [In, Out, MarshalUsing(CountElementName = nameof(argCount))]
                     ClrDataAddress[] args,
                     DacNullableByRef<uint> pFetched);
}

[GeneratedComInterface]
[Guid("2f4bb585-ed50-479e-bbe0-10a95a5da3bb")]
public partial interface ISOSDacInterface17
{
    [PreserveSig]
    int GetStressLogData(DacNullableByRef<SOSStressLogData> data);

    [PreserveSig]
    int GetStressLogThreadEnumerator(
        DacComNullableByRef<ISOSStressLogThreadEnum> ppEnum);

    [PreserveSig]
    int GetStressLogMessageEnumerator(
        ClrDataAddress threadStressLogAddress,
        DacComNullableByRef<ISOSStressLogMsgEnum> ppEnum);

    [PreserveSig]
    int GetStressLogMemoryRanges(
        DacComNullableByRef<ISOSMemoryEnum> ppEnum);

}

// GCInfo data structures for ISOSDacInterface18

[StructLayout(LayoutKind.Sequential)]
public struct SOSCodeRange
{
    public uint BeginOffset;
    public uint EndOffset;
}

[StructLayout(LayoutKind.Sequential)]
public struct SOSGCInfoHeader
{
    public uint SizeOf;
    public uint GcInfoVersion;
    public uint CodeSize;
    public uint PrologSize;
    public uint StackBaseRegister;
    public uint SizeOfStackParameterArea;
    public int IsVarArg;
    public int WantsReportOnlyLeaf;
    public int HasTailCalls;
    public int GSCookieIsPresent;
    public int GSCookieStackSlot;
    public uint GSCookieValidRangeStart;
    public uint GSCookieValidRangeEnd;
    public int PSPSymIsPresent;
    public int PSPSymStackSlot;
    public int GenericsInstContextIsPresent;
    public int GenericsInstContextStackSlot;
    public uint GenericsInstContextKind;
}

[StructLayout(LayoutKind.Sequential)]
public struct SOSGCSlotLifetime
{
    public uint BeginOffset;
    public uint EndOffset;
    public int IsRegister;
    public uint RegisterNumber;
    public int SpOffset;
    // 0 = SP-relative; 1 = relative to SOSGCInfoHeader.StackBaseRegister; 2 = caller-SP-relative.
    // Ignored for register slots.
    public uint BaseRegister;
    public uint GcFlags;
}

[GeneratedComInterface]
[Guid("3dccf95b-bca2-40ee-8b83-d8d7574a1df0")]
public partial interface ISOSDacInterface18
{
    [PreserveSig]
    int GetGCInfoHeader(ClrDataAddress ip, DacNullableByRef<SOSGCInfoHeader> header);

    [PreserveSig]
    int GetGCInfoInterruptibleRanges(
        ClrDataAddress ip,
        uint count,
        [In, Out, MarshalUsing(CountElementName = nameof(count))] SOSCodeRange[]? ranges,
        DacNullableByRef<uint> pNeeded);

    [PreserveSig]
    int GetGCInfoSafePoints(
        ClrDataAddress ip,
        uint count,
        [In, Out, MarshalUsing(CountElementName = nameof(count))] uint[]? offsets,
        DacNullableByRef<uint> pNeeded);

    [PreserveSig]
    int GetGCInfoSlotLifetimes(
        ClrDataAddress ip,
        uint count,
        [In, Out, MarshalUsing(CountElementName = nameof(count))] SOSGCSlotLifetime[]? lifetimes,
        DacNullableByRef<uint> pNeeded);
}

[StructLayout(LayoutKind.Sequential)]
public struct SOSGCInfoX86Header
{
    public uint SizeOf;
    public uint EpilogSize;
    public uint EpilogCount;
    public uint SavedRegisters;
    public uint Flags;
    public uint ArgumentSize;
    public uint FrameSize;
    public uint UntrackedCount;
    public uint VarPtrTableSize;
    public uint SyncStartOffset;
    public uint SyncEndOffset;
    public uint NoGCRegionCount;
    public uint ArgumentTableOffset;
    public uint ReturnKind;
    public uint ReversePInvokeOffset;
    // 0 = absent; 1 = caller SP; 2 = initial SP after double alignment.
    public uint GSCookieBase;
    public int GSCookieOffset;
    public uint GSCookieValidRangeStart;
    public uint GSCookieValidRangeEnd;
}

[StructLayout(LayoutKind.Sequential)]
public struct SOSGCInfoX86Transition
{
    public uint CodeOffset;
    public uint Kind;
    public int StackDepthChange;
    public uint RegisterNumber;
    public uint ArgumentOffset;
    public uint Count;
    public uint Flags;
}

[GeneratedComInterface]
[Guid("b53e2d4c-1b12-4d57-9959-ef05a873678a")]
public partial interface ISOSDacInterface19
{
    [PreserveSig]
    int GetGCInfoX86Header(ClrDataAddress ip, DacNullableByRef<SOSGCInfoX86Header> header);

    [PreserveSig]
    int GetGCInfoX86Epilogs(ClrDataAddress ip, uint count,
        [In, Out, MarshalUsing(CountElementName = nameof(count))] uint[]? offsets, DacNullableByRef<uint> pNeeded);

    [PreserveSig]
    int GetGCInfoX86Transitions(ClrDataAddress ip, uint count,
        [In, Out, MarshalUsing(CountElementName = nameof(count))] SOSGCInfoX86Transition[]? transitions, DacNullableByRef<uint> pNeeded);
}
