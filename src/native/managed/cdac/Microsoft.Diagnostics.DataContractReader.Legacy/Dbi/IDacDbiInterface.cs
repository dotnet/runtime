// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using CorElementType = Microsoft.Diagnostics.DataContractReader.Contracts.CorElementType;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

[GeneratedComInterface]
[Guid("FE06DC28-49FB-4636-A4A3-E80DB4AE116C")]
public partial interface ICorDebugDataTarget
{
    [PreserveSig]
    int GetPlatform(DacNullableByRef<int> pTargetPlatform);

    [PreserveSig]
    int ReadVirtual(ulong address, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bytesRequested))] Span<byte> pBuffer, uint bytesRequested, DacNullableByRef<uint> pBytesRead);

    [PreserveSig]
    int GetThreadContext(uint threadId, uint contextFlags, uint contextSize, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(contextSize))] Span<byte> pContext);
}

[GeneratedComInterface]
[Guid("A1B8A756-3CB6-4CCB-979F-3DF999673A59")]
public partial interface ICorDebugMutableDataTarget : ICorDebugDataTarget
{
    [PreserveSig]
    int WriteVirtual(ulong address, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(bytesRequested))] ReadOnlySpan<byte> pBuffer, uint bytesRequested);

    [PreserveSig]
    int SetThreadContext(uint threadId, uint contextSize, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(contextSize))] ReadOnlySpan<byte> pContext);

    [PreserveSig]
    int ContinueStatusChanged(uint threadId, uint continueStatus);
}

[StructLayout(LayoutKind.Sequential)]
public struct COR_TYPEID
{
    public ulong token1;
    public ulong token2;
}

[StructLayout(LayoutKind.Sequential)]
public struct ContextBuffer
{
    public nint pContextBytes;
    public uint contextSize;
}

[StructLayout(LayoutKind.Sequential)]
public struct FieldData
{
    public uint m_fldMetadataToken;
    public Interop.BOOL m_fFldStorageAvailable;

    public byte m_fFldIsStatic;
    public byte m_fFldIsRVA;
    public byte m_fFldIsTLS;
    public byte m_fFldIsPrimitive;
    public byte m_fFldIsCollectibleStatic;

    public ulong m_fldInstanceOffset;
    public ulong m_pFldStaticAddress;
    public nuint m_fldSignatureCache;
    public uint m_fldSignatureCacheSize;

    public ulong m_vmFieldDesc;
}

public enum VarLocType
{
    VLT_REG,
    VLT_REG_BYREF,
    VLT_REG_FP,
    VLT_STK,
    VLT_STK_BYREF,
    VLT_REG_REG,
    VLT_REG_STK,
    VLT_STK_REG,
    VLT_STK2,
    VLT_FPSTK,
    VLT_FIXED_VA,
    VLT_COUNT,
    VLT_INVALID,
}

// Mirrors the native ICorDebugInfo::VarLoc tagged union: a VarLocType selector plus a union
// payload, modelled as three 4-byte slots with typed accessors per VarLocType below.
[StructLayout(LayoutKind.Sequential)]
public struct VarLoc
{
    public VarLocType vlType;

    private uint _field1;
    private int _field2;
    private int _field3;

    // vlReg / vlReg_BYREF
    public uint vlrReg { get => _field1; set => _field1 = value; }

    // vlStk / vlStk_BYREF / vlStk2
    public uint vlsBaseReg { get => _field1; set => _field1 = value; }
    public int vlsOffset { get => _field2; set => _field2 = value; }

    // vlRegReg
    public uint vlrrReg1 { get => _field1; set => _field1 = value; }
    public uint vlrrReg2 { get => (uint)_field2; set => _field2 = (int)value; }

    // vlRegStk
    public uint vlrsReg { get => _field1; set => _field1 = value; }
    public uint vlrssBaseReg { get => (uint)_field2; set => _field2 = (int)value; }
    public int vlrssOffset { get => _field3; set => _field3 = value; }

    // vlStkReg
    public uint vlsrsBaseReg { get => _field1; set => _field1 = value; }
    public int vlsrsOffset { get => _field2; set => _field2 = value; }
    public uint vlsrReg { get => (uint)_field3; set => _field3 = (int)value; }

    // vlFPstk
    public uint vlfReg { get => _field1; set => _field1 = value; }

    // vlFixedVarArg
    public uint vlfvOffset { get => _field1; set => _field1 = value; }
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeVarInfo
{
    public uint startOffset;
    public uint endOffset;
    public uint callReturnValueILOffset;
    public uint varNumber;
    public VarLoc loc;
}

[Flags]
public enum DbiSourceTypes : uint
{
    SourceTypeInvalid = 0x00,
    SequencePoint = 0x01,
    StackEmpty = 0x02,
    CallSite = 0x04,
    NativeEndOffsetUnknown = 0x08,
    CallInstruction = 0x10,
    Async = 0x20,
}

[StructLayout(LayoutKind.Sequential)]
public struct DbiOffsetMapping
{
    public uint nativeOffset;
    public uint ilOffset;
    public DbiSourceTypes source;
}

#pragma warning disable CS0649 // Field is never assigned to, and will always have its default value

[StructLayout(LayoutKind.Sequential)]
public struct DacDbiTargetBuffer
{
    public ulong pAddress;
    public uint cbSize;
}

[StructLayout(LayoutKind.Sequential)]
public struct NativeCodeFunctionData
{
    public DacDbiTargetBuffer hotRegion;
    public DacDbiTargetBuffer coldRegion;
    public Interop.BOOL isInstantiatedGeneric;
    public ulong vmNativeCodeMethodDescToken;
    public ulong encVersion;
}

[StructLayout(LayoutKind.Sequential)]
public struct DacDbiAssemblyInfo
{
    public ulong vmAppDomain;
    public ulong vmAssembly;
}

[StructLayout(LayoutKind.Sequential)]
public struct DacDbiModuleInfo
{
    public ulong vmAssembly;
    public ulong pPEBaseAddress;
    public ulong vmPEAssembly;
    public uint nPESize;
    public Interop.BOOL fIsDynamic;
    public Interop.BOOL fInMemory;
}

[StructLayout(LayoutKind.Sequential)]
public struct DacDbiMonitorLockInfo
{
    public ulong lockOwner;
    public uint acquisitionCount;
}

[StructLayout(LayoutKind.Sequential)]
public struct DacDbiThreadAllocInfo
{
    public ulong allocBytesSOH;
    public ulong allocBytesUOH;
}

[StructLayout(LayoutKind.Sequential)]
public struct DacDbiTypeRefData
{
    public ulong vmAssembly;
    public uint typeToken;
}

[StructLayout(LayoutKind.Sequential)]
public struct DacDbiSharedReJitInfo
{
    public ulong pbIL;
    public uint cInstrumentedMapEntries;
    public ulong rgInstrumentedMapEntries;
}

[StructLayout(LayoutKind.Sequential)]
public struct DacDbiExceptionCallStackData
{
    public ulong vmAppDomain;
    public ulong vmAssembly;
    public ulong ip;
    public uint methodDef;
    public Interop.BOOL isLastForeignExceptionFrame;
}

[StructLayout(LayoutKind.Sequential)]
public struct AsyncLocalData
{
    public uint Offset;
    public uint IlVarNum;
}

[StructLayout(LayoutKind.Sequential)]
public struct COR_HEAPINFO
{
    public Interop.BOOL areGCStructuresValid;
    public uint pointerSize;
    public uint numHeaps;
    public Interop.BOOL concurrent;
    public int gcType;
}

[StructLayout(LayoutKind.Sequential)]
public struct COR_HEAPOBJECT
{
    public ulong address;
    public ulong size;
    public COR_TYPEID type;
}

[StructLayout(LayoutKind.Explicit)]
public struct DacGcReference
{
    [FieldOffset(0)] public ulong vmDomain;
    [FieldOffset(8)] public ulong pObject;
    [FieldOffset(8)] public ulong objHnd;
    [FieldOffset(16)] public CorGCReferenceType dwType;
    [FieldOffset(24)] public ulong i64ExtraData;
}

[StructLayout(LayoutKind.Sequential)]
public struct COR_SEGMENT
{
    public ulong start;
    public ulong end;
    public int type;
    public uint heap;
}

[StructLayout(LayoutKind.Sequential)]
public struct COR_TYPE_LAYOUT
{
    public COR_TYPEID parentID;
    public uint objectSize;
    public uint numFields;
    public uint boxOffset;
    public int type;
}

[StructLayout(LayoutKind.Sequential)]
public struct COR_ARRAY_LAYOUT
{
    public COR_TYPEID componentID;
    public CorElementType componentType;
    public uint firstElementOffset;
    public uint elementSize;
    public uint countOffset;
    public uint rankSize;
    public uint numRanks;
    public uint rankOffset;
}

[StructLayout(LayoutKind.Sequential)]
public struct COR_FIELD
{
    public uint token;
    public uint offset;
    public COR_TYPEID id;
    public int fieldType;
}

[StructLayout(LayoutKind.Sequential)]
public struct Debugger_FuncData
{
    public uint funcMetadataToken;       // mdMethodDef
    public ulong vmAssembly;
}

[StructLayout(LayoutKind.Sequential)]
public struct Debugger_JITFuncData
{
    public ulong nativeStartAddressPtr;
    public ulong nativeHotSize;
    public ulong nativeStartAddressColdPtr;
    public ulong nativeColdSize;
    public ulong nativeOffset;
    public ulong vmNativeCodeMethodDescToken;
    public Interop.BOOL fIsFilterFrame;
    public ulong parentNativeOffset;
    public ulong fpParentOrSelf;
    public Interop.BOOL isInstantiatedGeneric;
    public Interop.BOOL justAfterILThrow;
}

// Data for a method frame (the v variant of the Debugger_STRData union).
[StructLayout(LayoutKind.Sequential)]
public struct DebuggerIPCE_STRData_MethodFrame
{
    public Debugger_FuncData funcData;
    public Debugger_JITFuncData jitFuncData;
    public int mapping;                            // CorDebugMappingResult
    public byte fVarArgs;                          // bool
    public byte fNoMetadata;                       // bool
    public ulong taAmbientESP;                     // TADDR
    public ulong exactGenericArgsToken;            // GENERICS_TYPE_TOKEN
    public uint dwExactGenericArgsTokenIndex;
}

// Data for a stub frame (the stubFrame variant of the Debugger_STRData union).
[StructLayout(LayoutKind.Sequential)]
public struct DebuggerIPCE_STRData_StubFrame
{
    public uint funcMetadataToken;                 // mdMethodDef
    public ulong vmAssembly;                       // VMPTR_Assembly
    public ulong vmMethodDesc;                     // VMPTR_MethodDesc
    public int frameType;                          // CorDebugInternalFrameType
}

// Holds data for each stack frame or chain, passed from the RC to the DI during a
// stack walk. Mirrors the native Debugger_STRData in src/coreclr/debug/inc/dacdbistructures.h.
// ctx wraps a host-sized pointer to a DBI-owned buffer (plus its size) holding the
// target's opaque CONTEXT byte image; paths that produce no context leave it zeroed.
[StructLayout(LayoutKind.Explicit)]
public struct Debugger_STRData
{
    public enum EType
    {
        cMethodFrame = 0,
        cStubFrame = 1,
        cRuntimeNativeFrame = 2,
    }

    [FieldOffset(0)] public ulong fp;                           // CORDB_ADDRESS
    [FieldOffset(8)] public ContextBuffer ctx;                  // ContextBuffer (host-sized pointer + size)
    [FieldOffset(24)] public ulong vmCurrentAppDomainToken;     // VMPTR_AppDomain
    [FieldOffset(32)] public EType eType;
    // v (method frame) and stubFrame overlap, mirroring the native anonymous union.
    [FieldOffset(40)] public DebuggerIPCE_STRData_MethodFrame v;
    [FieldOffset(40)] public DebuggerIPCE_STRData_StubFrame stubFrame;
}

public enum FrameType
{
    Invalid = 0,
    ManagedStackFrame = 1,
    ExplicitFrame = 2,
    NativeStackFrame = 3,
    NativeRuntimeUnwindableStackFrame = 4,
    AtEndOfStack = 5,
}

#pragma warning restore CS0649

public enum CorDebugInternalFrameType
{
    STUBFRAME_NONE = 0x00000000,
    STUBFRAME_M2U = 0x00000001,
    STUBFRAME_U2M = 0x00000002,
    STUBFRAME_FUNC_EVAL = 0x00000005,
    STUBFRAME_INTERNALCALL = 0x00000006,
    STUBFRAME_CLASS_INIT = 0x00000007,
    STUBFRAME_EXCEPTION = 0x00000008,
    STUBFRAME_JIT_COMPILATION = 0x0000000a,
}

public enum AreValueTypesBoxed : int
{
    NoValueTypeBoxing = 0,
    OnlyPrimitivesUnboxed = 1,
    AllBoxed = 2
}
// Matches native DebuggerIPCE_BasicTypeData layout (24 bytes).
// All fields are stored in little-endian format (Portable<T> in native).
[StructLayout(LayoutKind.Explicit, Size = 24)]
public struct DebuggerIPCE_BasicTypeData
{
    [FieldOffset(0)] public int elementType;       // Portable<CorElementType>
    [FieldOffset(4)] public uint metadataToken;    // Portable<mdTypeDef>
    [FieldOffset(8)] public ulong vmAssembly;      // VMPTR_Assembly (Portable<CORDB_ADDRESS>)
    [FieldOffset(16)] public ulong vmTypeHandle;   // VMPTR_TypeHandle (Portable<CORDB_ADDRESS>)
}

[StructLayout(LayoutKind.Sequential)]
public struct EnCHangingFieldInfo
{
    public DebuggerIPCE_BasicTypeData objectTypeData;
    public ulong vmObject;
    public uint offsetToVars;
    public uint fldToken;
}

// Matches native DebuggerIPCE_ExpandedTypeData layout (40 bytes).
// Contains a union at offset 8 (4 bytes of padding after elementType to align the
// 8-byte VMPTR fields inside the union). All fields are stored in little-endian format.
[StructLayout(LayoutKind.Explicit, Size = 40)]
public struct DebuggerIPCE_ExpandedTypeData
{
    [FieldOffset(0)] public int elementType;       // Portable<CorElementType>

    // ClassTypeData (used for E_T_CLASS, E_T_VALUETYPE)
    [FieldOffset(8)] public uint ClassTypeData_metadataToken;    // Portable<mdTypeDef>
    [FieldOffset(16)] public ulong ClassTypeData_vmAssembly;     // VMPTR_Assembly
    [FieldOffset(24)] public ulong ClassTypeData_typeHandle;     // VMPTR_TypeHandle

    // UnaryTypeData (used for E_T_PTR, E_T_BYREF) — overlaps union at offset 8
    [FieldOffset(8)] public DebuggerIPCE_BasicTypeData UnaryTypeData_unaryTypeArg;

    // ArrayTypeData (used for E_T_ARRAY, E_T_SZARRAY) — overlaps union at offset 8
    [FieldOffset(8)] public DebuggerIPCE_BasicTypeData ArrayTypeData_arrayTypeArg;
    [FieldOffset(32)] public uint ArrayTypeData_arrayRank;       // Portable<DWORD>

    // NaryTypeData (used for E_T_FNPTR) — overlaps union at offset 8
    [FieldOffset(8)] public ulong NaryTypeData_typeHandle;       // VMPTR_TypeHandle
}

[StructLayout(LayoutKind.Sequential)]
public struct ArgInfoList
{
    public nint m_pList;
    public int m_nEntries;
}

[StructLayout(LayoutKind.Sequential, Size = 48)]
public struct DebuggerIPCE_TypeArgData
{
    public DebuggerIPCE_ExpandedTypeData data;
    public uint numTypeArgs; // Portable<UINT>
}

[StructLayout(LayoutKind.Sequential)]
public struct TypeInfoList
{
    public nint m_pList;
    public int m_nEntries;
}

[StructLayout(LayoutKind.Sequential)]
public struct DacDbiArrayInfo
{
    public uint rank;
    public uint componentCount;
    public uint offsetToArrayBase;
    public uint offsetToUpperBounds;   // 0 for SZArray
    public uint offsetToLowerBounds;   // 0 for SZArray
    public uint elementSize;
}

public enum DynamicMethodType
{
    kNone = 0,
    kDiagnosticHidden = 1,
    kLCGMethod = 2,
    kDiagnosticHiddenLCGMethod = 3,
}

public enum CorDebugThreadState
{
    ThreadRun = 0,
    ThreadSuspend = 1,
}

[Flags]
public enum CorDebugUserState
{
    USER_BACKGROUND = 0x04,
    USER_UNSTARTED = 0x08,
    USER_STOPPED = 0x10,
    USER_WAIT_SLEEP_JOIN = 0x20,
    USER_UNSAFE_POINT = 0x80,
    USER_THREADPOOL = 0x100,
}

public enum SymbolFormat
{
    None = 0,
    Pdb = 1,
}

public enum CorDebugGenerationTypes
{
    CorDebug_Gen0 = 0,
    CorDebug_Gen1 = 1,
    CorDebug_Gen2 = 2,
    CorDebug_LOH = 3,
    CorDebug_POH = 4,
    CorDebug_NonGC = 0x7FFFFFFF,
}

public enum IlNum : int
{
    TYPECTXT_ILNUM = -3,
    MAX_ILNUM = -6,
}

public enum CorDebugMappingResult : int
{
    MAPPING_NO_INFO = 0x4,
}

[Flags]
public enum CorGCReferenceType : uint
{
    CorHandleStrong = 1 << 0,
    CorHandleStrongPinning = 1 << 1,
    CorHandleWeakShort = 1 << 2,
    CorHandleWeakLong = 1 << 3,
    CorHandleWeakRefCount = 1 << 4,
    CorHandleStrongRefCount = 1 << 5,
    CorHandleStrongDependent = 1 << 6,
    CorReferenceStack = 0x80000001,
}

public enum CorDebugSetContextFlags
{
    SET_CONTEXT_FLAG_ACTIVE_FRAME = 0x1,
    SET_CONTEXT_FLAG_UNWIND_FRAME = 0x2,
}

public enum CorDebugRegister : int
{
    REGISTER_INSTRUCTION_POINTER = 0,
    REGISTER_STACK_POINTER = 1,
    REGISTER_FRAME_POINTER = 2,

    REGISTER_X86_EIP = 0,
    REGISTER_X86_ESP = 1,
    REGISTER_X86_EBP = 2,
    REGISTER_X86_EAX = 3,
    REGISTER_X86_ECX = 4,
    REGISTER_X86_EDX = 5,
    REGISTER_X86_EBX = 6,
    REGISTER_X86_ESI = 7,
    REGISTER_X86_EDI = 8,
    REGISTER_X86_FPSTACK_0 = 9,
    REGISTER_X86_FPSTACK_1 = 10,
    REGISTER_X86_FPSTACK_2 = 11,
    REGISTER_X86_FPSTACK_3 = 12,
    REGISTER_X86_FPSTACK_4 = 13,
    REGISTER_X86_FPSTACK_5 = 14,
    REGISTER_X86_FPSTACK_6 = 15,
    REGISTER_X86_FPSTACK_7 = 16,

    REGISTER_AMD64_RIP = 0,
    REGISTER_AMD64_RSP = 1,
    REGISTER_AMD64_RBP = 2,
    REGISTER_AMD64_RAX = 3,
    REGISTER_AMD64_RCX = 4,
    REGISTER_AMD64_RDX = 5,
    REGISTER_AMD64_RBX = 6,
    REGISTER_AMD64_RSI = 7,
    REGISTER_AMD64_RDI = 8,
    REGISTER_AMD64_R8 = 9,
    REGISTER_AMD64_R9 = 10,
    REGISTER_AMD64_R10 = 11,
    REGISTER_AMD64_R11 = 12,
    REGISTER_AMD64_R12 = 13,
    REGISTER_AMD64_R13 = 14,
    REGISTER_AMD64_R14 = 15,
    REGISTER_AMD64_R15 = 16,
    REGISTER_AMD64_XMM0 = 17,
    REGISTER_AMD64_XMM1 = 18,
    REGISTER_AMD64_XMM2 = 19,
    REGISTER_AMD64_XMM3 = 20,
    REGISTER_AMD64_XMM4 = 21,
    REGISTER_AMD64_XMM5 = 22,
    REGISTER_AMD64_XMM6 = 23,
    REGISTER_AMD64_XMM7 = 24,
    REGISTER_AMD64_XMM8 = 25,
    REGISTER_AMD64_XMM9 = 26,
    REGISTER_AMD64_XMM10 = 27,
    REGISTER_AMD64_XMM11 = 28,
    REGISTER_AMD64_XMM12 = 29,
    REGISTER_AMD64_XMM13 = 30,
    REGISTER_AMD64_XMM14 = 31,
    REGISTER_AMD64_XMM15 = 32,

    REGISTER_ARM_PC = 0,
    REGISTER_ARM_SP = 1,
    REGISTER_ARM_R0 = 2,
    REGISTER_ARM_R1 = 3,
    REGISTER_ARM_R2 = 4,
    REGISTER_ARM_R3 = 5,
    REGISTER_ARM_R4 = 6,
    REGISTER_ARM_R5 = 7,
    REGISTER_ARM_R6 = 8,
    REGISTER_ARM_R7 = 9,
    REGISTER_ARM_R8 = 10,
    REGISTER_ARM_R9 = 11,
    REGISTER_ARM_R10 = 12,
    REGISTER_ARM_R11 = 13,
    REGISTER_ARM_R12 = 14,
    REGISTER_ARM_LR = 15,
    REGISTER_ARM_D0 = 16,
    REGISTER_ARM_D31 = 47,

    REGISTER_ARM64_PC = 0,
    REGISTER_ARM64_SP = 1,
    REGISTER_ARM64_FP = 2,
    REGISTER_ARM64_X0 = 3,
    REGISTER_ARM64_X1 = 4,
    REGISTER_ARM64_X2 = 5,
    REGISTER_ARM64_X3 = 6,
    REGISTER_ARM64_X4 = 7,
    REGISTER_ARM64_X5 = 8,
    REGISTER_ARM64_X6 = 9,
    REGISTER_ARM64_X7 = 10,
    REGISTER_ARM64_X8 = 11,
    REGISTER_ARM64_X9 = 12,
    REGISTER_ARM64_X10 = 13,
    REGISTER_ARM64_X11 = 14,
    REGISTER_ARM64_X12 = 15,
    REGISTER_ARM64_X13 = 16,
    REGISTER_ARM64_X14 = 17,
    REGISTER_ARM64_X15 = 18,
    REGISTER_ARM64_X16 = 19,
    REGISTER_ARM64_X17 = 20,
    REGISTER_ARM64_X18 = 21,
    REGISTER_ARM64_X19 = 22,
    REGISTER_ARM64_X20 = 23,
    REGISTER_ARM64_X21 = 24,
    REGISTER_ARM64_X22 = 25,
    REGISTER_ARM64_X23 = 26,
    REGISTER_ARM64_X24 = 27,
    REGISTER_ARM64_X25 = 28,
    REGISTER_ARM64_X26 = 29,
    REGISTER_ARM64_X27 = 30,
    REGISTER_ARM64_X28 = 31,
    REGISTER_ARM64_LR = 32,
    REGISTER_ARM64_V0 = 33,
    REGISTER_ARM64_V31 = 64,

    REGISTER_LOONGARCH64_PC = 0,
    REGISTER_LOONGARCH64_SP = 1,
    REGISTER_LOONGARCH64_FP = 2,
    REGISTER_LOONGARCH64_RA = 3,
    REGISTER_LOONGARCH64_TP = 4,
    REGISTER_LOONGARCH64_A0 = 5,
    REGISTER_LOONGARCH64_A7 = 12,
    REGISTER_LOONGARCH64_T0 = 13,
    REGISTER_LOONGARCH64_T8 = 21,
    REGISTER_LOONGARCH64_X0 = 22,
    REGISTER_LOONGARCH64_S0 = 23,
    REGISTER_LOONGARCH64_S8 = 31,
    REGISTER_LOONGARCH64_F0 = 32,
    REGISTER_LOONGARCH64_F31 = 63,

    REGISTER_RISCV64_PC = 0,
    REGISTER_RISCV64_SP = 1,
    REGISTER_RISCV64_FP = 2,
    REGISTER_RISCV64_RA = 3,
    REGISTER_RISCV64_GP = 4,
    REGISTER_RISCV64_TP = 5,
    REGISTER_RISCV64_T0 = 6,
    REGISTER_RISCV64_T1 = 7,
    REGISTER_RISCV64_T2 = 8,
    REGISTER_RISCV64_S1 = 9,
    REGISTER_RISCV64_A0 = 10,
    REGISTER_RISCV64_A7 = 17,
    REGISTER_RISCV64_S2 = 18,
    REGISTER_RISCV64_S11 = 27,
    REGISTER_RISCV64_T3 = 28,
    REGISTER_RISCV64_T6 = 31,
    REGISTER_RISCV64_F0 = 32,
    REGISTER_RISCV64_F31 = 63,
}

public enum ContextCopyMode
{
    PreserveDestinationFlags = 0,
    MergeSourceFlags,
    UseExplicitFlags,
}

// Name-surface projection of IDacDbiInterface in native method order for COM binding validation.
// Parameter shapes are intentionally coarse placeholders and will be refined with method implementation work.
[GeneratedComInterface]
[Guid("DB505C1B-A327-4A46-8C32-AF55A56F8E09")]
public partial interface IDacDbiInterface
{
    [PreserveSig]
    int FlushCache();

    [PreserveSig]
    int Destroy();

    [PreserveSig]
    int DacSetTargetConsistencyChecks(Interop.BOOL fEnableAsserts);

    [PreserveSig]
    int IsLeftSideInitialized(DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int GetAppDomainId(ulong vmAppDomain, DacNullableByRef<uint> pRetVal);

    [PreserveSig]
    int GetAppDomainFullName(ulong vmAppDomain, nint pStrName);

    [PreserveSig]
    int GetModuleSimpleName(ulong vmModule, nint pStrFilename);

    [PreserveSig]
    int GetAssemblyPath(ulong vmAssembly, nint pStrFilename, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int ResolveTypeReference(DacNullableByRef<DacDbiTypeRefData> pTypeRefInfo, DacNullableByRef<DacDbiTypeRefData> pTargetRefInfo);

    [PreserveSig]
    int GetModulePath(ulong vmModule, nint pStrFilename, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int GetMetadata(ulong vmModule, DacNullableByRef<DacDbiTargetBuffer> pTargetBuffer);

    [PreserveSig]
    int GetSymbolsBuffer(ulong vmModule, DacNullableByRef<DacDbiTargetBuffer> pTargetBuffer, DacNullableByRef<SymbolFormat> pSymbolFormat);

    [PreserveSig]
    int GetModuleData(ulong vmModule, DacNullableByRef<DacDbiModuleInfo> pData);

    [PreserveSig]
    int GetModuleForAssembly(ulong vmAssembly, DacNullableByRef<ulong> pModule, DacNullableByRef<Interop.BOOL> pIsModuleLoaded);

    [PreserveSig]
    int IsManagedCode(ulong address, DacNullableByRef<Interop.BOOL> pIsManaged);

    [PreserveSig]
    int GetCompilerFlags(ulong vmAssembly, DacNullableByRef<Interop.BOOL> pfAllowJITOpts, DacNullableByRef<Interop.BOOL> pfEnableEnC);

    [PreserveSig]
    int SetCompilerFlags(ulong vmAssembly, Interop.BOOL fAllowJitOpts, Interop.BOOL fEnableEnC);

    [PreserveSig]
    int EnumerateAssembliesInAppDomain(ulong vmAppDomain, nint fpCallback, nint pUserData);

    [PreserveSig]
    int RequestSyncAtEvent();

    [PreserveSig]
    int SetSendExceptionsOutsideOfJMC(Interop.BOOL sendExceptionsOutsideOfJMC);

    [PreserveSig]
    int MarkDebuggerAttachPending();

    [PreserveSig]
    int MarkDebuggerAttached(Interop.BOOL fAttached);

    [PreserveSig]
    int Hijack(ulong vmThread, uint dwThreadId, nint pRecord, nint pOriginalContext, uint cbSizeContext, int reason, nint pUserData, DacNullableByRef<ulong> pRemoteContextAddr);

    [PreserveSig]
    int EnumerateThreads(nint fpCallback, nint pUserData);

    [PreserveSig]
    int IsThreadMarkedDead(ulong vmThread, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int GetThreadHandle(ulong vmThread, DacNullableByRef<nint> pRetVal);

    [PreserveSig]
    int GetThreadObject(ulong vmThread, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetThreadAllocInfo(ulong vmThread, DacNullableByRef<DacDbiThreadAllocInfo> pThreadAllocInfo);

    [PreserveSig]
    int SetDebugState(ulong vmThread, int debugState);

    [PreserveSig]
    int HasUnhandledException(ulong vmThread, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int GetUserState(ulong vmThread, DacNullableByRef<int> pRetVal);

    [PreserveSig]
    int GetPartialUserState(ulong vmThread, DacNullableByRef<CorDebugUserState> pRetVal);

    [PreserveSig]
    int GetConnectionID(ulong vmThread, DacNullableByRef<uint> pRetVal);

    [PreserveSig]
    int GetTaskID(ulong vmThread, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int TryGetVolatileOSThreadID(ulong vmThread, DacNullableByRef<uint> pRetVal);

    [PreserveSig]
    int GetUniqueThreadID(ulong vmThread, DacNullableByRef<uint> pRetVal);

    [PreserveSig]
    int GetCurrentException(ulong vmThread, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetObjectForCCW(ulong ccwPtr, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetCurrentCustomDebuggerNotification(ulong vmThread, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetCurrentAppDomain(DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int ResolveAssembly(ulong vmScope, uint tkAssemblyRef, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetNativeCodeSequencePointsAndVarInfo(ulong vmMethodDesc, ulong startAddress, Interop.BOOL fCodeAvailable, DacNullableByRef<uint> pFixedArgCount, nint fpVarInfoCallback, nint fpSeqPointCallback, nint pUserData);

    [PreserveSig]
    int GetManagedStoppedContext(ulong vmThread, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int CreateStackWalk(ulong vmThread, ContextBuffer contextBuffer, DacNullableByRef<nuint> ppSFIHandle);

    [PreserveSig]
    int DeleteStackWalk(nuint ppSFIHandle);

    [PreserveSig]
    int GetStackWalkCurrentContext(nuint pSFIHandle, ContextBuffer contextBuffer);

    [PreserveSig]
    int SetStackWalkCurrentContext(ulong vmThread, nuint pSFIHandle, int flag, ContextBuffer contextBuffer);

    [PreserveSig]
    int UnwindStackWalkFrame(nuint pSFIHandle, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int CheckContext(ulong vmThread, ContextBuffer contextBuffer);

    [PreserveSig]
    int GetStackWalkCurrentFrameInfo(nuint pSFIHandle, nint pFrameData, DacNullableByRef<FrameType> pRetVal);

    [PreserveSig]
    int GetCountOfInternalFrames(ulong vmThread, DacNullableByRef<uint> pRetVal);

    [PreserveSig]
    int EnumerateInternalFrames(ulong vmThread, nint fpCallback, nint pUserData);

    [PreserveSig]
    int GetStackParameterSize(ulong controlPC, DacNullableByRef<uint> pRetVal);

    [PreserveSig]
    int IsLeafFrame(ulong vmThread, ContextBuffer contextBuffer, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int GetContext(ulong vmThread, ContextBuffer contextBuffer);

    [PreserveSig]
    int IsDiagnosticsHiddenOrLCGMethod(ulong vmMethodDesc, DacNullableByRef<int> pRetVal);

    [PreserveSig]
    int GetVarArgSig(ulong VASigCookieAddr, DacNullableByRef<ulong> pArgBase, DacNullableByRef<DacDbiTargetBuffer> pRetVal);

    [PreserveSig]
    int RequiresAlign8(ulong thExact, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int ResolveExactGenericArgsToken(uint dwExactGenericArgsTokenIndex, ulong rawToken, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetILCodeAndSig(ulong vmAssembly, uint functionToken, DacNullableByRef<DacDbiTargetBuffer> pTargetBuffer, DacNullableByRef<uint> pLocalSigToken);

    [PreserveSig]
    int GetNativeCodeInfo(ulong vmAssembly, uint functionToken, DacNullableByRef<NativeCodeFunctionData> pCodeInfo);

    [PreserveSig]
    int GetNativeCodeInfoForAddr(ulong codeAddress, DacNullableByRef<NativeCodeFunctionData> pCodeInfo, DacNullableByRef<ulong> pVmModule, DacNullableByRef<uint> pFunctionToken);

    [PreserveSig]
    int IsValueType(ulong vmTypeHandle, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int HasTypeParams(ulong vmTypeHandle, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int EnumerateClassFields(ulong thExact, DacNullableByRef<nuint> pObjectSize, nint fpCallback, nint pUserData);

    [PreserveSig]
    int EnumerateInstantiationFields(ulong vmAssembly, ulong vmThExact, ulong vmThApprox, DacNullableByRef<nuint> pObjectSize, nint fpCallback, nint pUserData);

    [PreserveSig]
    int TypeHandleToExpandedTypeInfo(AreValueTypesBoxed boxed, ulong vmTypeHandle, DacNullableByRef<DebuggerIPCE_ExpandedTypeData> pData);

    [PreserveSig]
    int GetObjectExpandedTypeInfo(AreValueTypesBoxed boxed, ulong addr, DacNullableByRef<DebuggerIPCE_ExpandedTypeData> pTypeInfo);

    [PreserveSig]
    int GetTypeHandle(ulong vmModule, uint metadataToken, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetApproxTypeHandle(DacNullableByRef<TypeInfoList> pTypeData, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetExactTypeHandle(DacNullableByRef<DebuggerIPCE_ExpandedTypeData> pTypeData, DacNullableByRef<ArgInfoList> pArgInfo, DacNullableByRef<ulong> pVmTypeHandle);

    [PreserveSig]
    int EnumerateMethodDescParams(ulong vmMethodDesc, ulong genericsToken, DacNullableByRef<uint> pcGenericClassTypeParams, nint fpCallback, nint pUserData);

    [PreserveSig]
    int GetThreadStaticAddress(ulong vmField, ulong vmRuntimeThread, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetCollectibleTypeStaticAddress(ulong vmField, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetEnCHangingFieldInfo(DacNullableByRef<EnCHangingFieldInfo> pEnCFieldInfo, DacNullableByRef<FieldData> pFieldData);

    [PreserveSig]
    int EnumerateTypeHandleParams(ulong vmTypeHandle, nint fpCallback, nint pUserData);

    [PreserveSig]
    int GetSimpleType(int simpleType, DacNullableByRef<uint> pMetadataToken, DacNullableByRef<ulong> pVmModule);

    [PreserveSig]
    int IsExceptionObject(ulong vmObject, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int EnumerateStackFramesFromException(ulong vmObject, /*FP_EXCEPTION_STACK_FRAME_CALLBACK*/ nint fpCallback, nint pUserData);

    [PreserveSig]
    int IsRcw(ulong vmObject, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int EnumerateRcwCachedInterfacePointers(ulong vmObject, /*FP_RCW_INTERFACE_CALLBACK*/ nint fpCallback, nint pUserData);

    [PreserveSig]
    int GetTypedByRefInfo(ulong pTypedByRef, DacNullableByRef<ulong> pObjRef, DacNullableByRef<DebuggerIPCE_BasicTypeData> pTypedByRefType);

    [PreserveSig]
    int GetStringData(ulong objectAddress, DacNullableByRef<uint> pLength, DacNullableByRef<uint> pOffsetToStringBase);

    [PreserveSig]
    int GetArrayData(ulong objectAddress, DacNullableByRef<Interop.BOOL> pIsValidArray, DacNullableByRef<DacDbiArrayInfo> pArrayInfo);

    [PreserveSig]
    int GetBasicObjectInfo(ulong objectAddress, DacNullableByRef<Interop.BOOL> pIsValidRef, DacNullableByRef<uint> pObjSize, DacNullableByRef<uint> pObjOffsetToVars, DacNullableByRef<DebuggerIPCE_ExpandedTypeData> pObjTypeData);

    [PreserveSig]
    int GetDebuggerControlBlockAddress(DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetObjectFromRefPtr(ulong ptr, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetObject(ulong ptr, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetVmObjectHandle(ulong handleAddress, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int IsVmObjectHandleValid(ulong vmHandle, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int GetHandleAddressFromVmHandle(ulong vmHandle, DacNullableByRef<ulong> pRetVal);

    [PreserveSig]
    int GetThreadOwningMonitorLock(ulong vmObject, DacNullableByRef<DacDbiMonitorLockInfo> pRetVal);

    [PreserveSig]
    int EnumerateMonitorEventWaitList(ulong vmObject, nint fpCallback, nint pUserData);

    [PreserveSig]
    int GetAttachStateFlags(DacNullableByRef<int> pRetVal);

    [PreserveSig]
    int GetModuleMetaDataFileInfo(ulong vmModule, DacNullableByRef<uint> dwTimeStamp, DacNullableByRef<uint> dwImageSize, nint pStrFilename, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int IsThreadSuspendedOrHijacked(ulong vmThread, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int CreateHeapWalk(DacNullableByRef<nuint> pHandle);

    [PreserveSig]
    int DeleteHeapWalk(nuint handle);

    [PreserveSig]
    int WalkHeap(nuint handle, uint count, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<COR_HEAPOBJECT> objects, DacNullableByRef<uint> fetched);

    [PreserveSig]
    int EnumerateHeapSegments(/*FP_HEAPSEGMENT_CALLBACK*/ nint fpCallback, nint pUserData);

    [PreserveSig]
    int IsValidObject(ulong obj, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int CreateRefWalk(DacNullableByRef<nuint> pHandle, Interop.BOOL walkStacks, CorGCReferenceType handleWalkMask);

    [PreserveSig]
    int DeleteRefWalk(nuint handle);

    [PreserveSig]
    int WalkRefs(nuint handle, uint count, [In, Out, MarshalUsing(CountElementName = nameof(count))] DacGcReference[] refs, DacNullableByRef<uint> pFetched);

    [PreserveSig]
    int GetTypeID(ulong obj, DacNullableByRef<COR_TYPEID> pType);

    [PreserveSig]
    int GetTypeIDForType(ulong vmTypeHandle, DacNullableByRef<COR_TYPEID> pId);

    [PreserveSig]
    int GetObjectFields(ulong id, uint celt, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(celt))] Span<COR_FIELD> layout, DacNullableByRef<uint> pceltFetched);

    [PreserveSig]
    int GetTypeLayout(ulong id, DacNullableByRef<COR_TYPE_LAYOUT> pLayout);

    [PreserveSig]
    int GetArrayLayout(ulong id, DacNullableByRef<COR_ARRAY_LAYOUT> pLayout);

    [PreserveSig]
    int GetGCHeapInformation(DacNullableByRef<COR_HEAPINFO> pHeapInfo);

    [PreserveSig]
    int HasReadWriteMetadata(ulong vmPEAssembly, DacNullableByRef<Interop.BOOL> pHasReadWriteMetadata);

    [PreserveSig]
    int AreOptimizationsDisabled(ulong vmModule, uint methodTk, DacNullableByRef<Interop.BOOL> pOptimizationsDisabled);

    [PreserveSig]
    int GetActiveRejitILCodeVersionNode(ulong vmModule, uint methodTk, DacNullableByRef<ulong> pVmILCodeVersionNode);

    [PreserveSig]
    int GetEnCILCodeAndSig(ulong vmModule, uint methodTk, nuint enCVersion, DacNullableByRef<DacDbiTargetBuffer> pCodeInfo, DacNullableByRef<uint> pLocalSigToken);

    [PreserveSig]
    int GetNativeCodeVersionNode(ulong vmMethod, ulong codeStartAddress, DacNullableByRef<ulong> pVmNativeCodeVersionNode);

    [PreserveSig]
    int GetILCodeVersionNode(ulong vmNativeCodeVersionNode, DacNullableByRef<ulong> pVmILCodeVersionNode);

    [PreserveSig]
    int GetILCodeVersionNodeData(ulong ilCodeVersionNode, DacNullableByRef<DacDbiSharedReJitInfo> pData);

    [PreserveSig]
    int EnableGCNotificationEvents(Interop.BOOL fEnable);

    [PreserveSig]
    int IsDelegate(ulong vmObject, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int GetDelegateFunctionData(ulong delegateObject, DacNullableByRef<ulong> ppFunctionAssembly, DacNullableByRef<uint> pMethodDef);

    [PreserveSig]
    int GetDelegateTargetObject(ulong delegateObject, DacNullableByRef<ulong> ppTargetObj);

    [PreserveSig]
    int IsModuleMapped(ulong pModule, DacNullableByRef<Interop.BOOL> isModuleMapped);

    [PreserveSig]
    int MetadataUpdatesApplied(DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int GetAssemblyFromModule(ulong vmModule, DacNullableByRef<ulong> pVmAssembly);

    [PreserveSig]
    int ParseContinuation(ulong continuationAddress, DacNullableByRef<ulong> pDiagnosticIP, DacNullableByRef<ulong> pNextContinuation, DacNullableByRef<uint> pState);

    [PreserveSig]
    int EnumerateAsyncLocals(ulong vmMethod, ulong codeAddr, uint state, nint fpCallback, nint pUserData);

    [PreserveSig]
    int GetGenericArgTokenIndex(ulong vmMethod, DacNullableByRef<uint> pIndex);

    [PreserveSig]
    int GetReadWriteMetadataSize(ulong vmModule, DacNullableByRef<uint> pSize);

    [PreserveSig]
    int FillReadWriteMetadata(ulong vmModule, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(cbBuffer))] Span<byte> pBuffer, uint cbBuffer);

    [PreserveSig]
    int GetTargetContextSize(uint contextFlags, DacNullableByRef<uint> pSize);

    [PreserveSig]
    int WriteRegistersToContext(ContextBuffer contextBuffer, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(nRegs))] ReadOnlySpan<CorDebugRegister> regs, uint nRegs, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(nRegs))] ReadOnlySpan<nuint> values);

    [PreserveSig]
    int ReadRegistersFromContext(ContextBuffer contextBuffer, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(nRegs))] ReadOnlySpan<CorDebugRegister> regs, uint nRegs, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(nRegs))] Span<ulong> pValues);

    [PreserveSig]
    int GetAvailableRegistersMask(Interop.BOOL fActive, Interop.BOOL fQuickUnwind, uint regCount, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(regCount))] Span<byte> pAvailable);

    [PreserveSig]
    int ConvertJitRegNumToCorDebugRegister(uint jitRegNum, DacNullableByRef<CorDebugRegister> pReg, DacNullableByRef<Interop.BOOL> pIsAmbientSP);

    [PreserveSig]
    int WriteFloatRegisterToContext(ContextBuffer contextBuffer, CorDebugRegister reg, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(valueSize))] ReadOnlySpan<byte> pValue, uint valueSize);

    [PreserveSig]
    int ContextHasExtendedRegisters(ContextBuffer contextBuffer, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int CompareControlRegisters(ContextBuffer contextBuffer1, ContextBuffer contextBuffer2, DacNullableByRef<Interop.BOOL> pResult);

    [PreserveSig]
    int CopyContext(ContextBuffer destinationContext, ContextBuffer sourceContext, ContextCopyMode copyMode, uint flags);
    [PreserveSig]
    int GetTargetInfo(DacNullableByRef<TargetInfo> pTargetInfo);

    [PreserveSig]
    int GetRuntimeVersion(DacNullableByRef<COR_VERSION> pVersion);

    [PreserveSig]
    int GetFullContextFlags(DacNullableByRef<uint> pFlags);
}

public enum TargetArchitecture
{
    Unknown = 0,
    X86,
    AMD64,
    Arm,
    Arm64,
    LoongArch64,
    RiscV64,
    Wasm,
}

public enum TargetOperatingSystem
{
    Unknown = 0,
    Windows,
    Unix,
    Browser,
    Apple,
}

[StructLayout(LayoutKind.Sequential)]
public struct TargetInfo
{
    public TargetArchitecture Arch;
    public TargetOperatingSystem OS;
    public uint PointerSize;
}

[StructLayout(LayoutKind.Sequential)]
public struct COR_VERSION
{
    public uint dwMajor;
    public uint dwMinor;
    public uint dwBuild;
    public uint dwSubBuild;
}
