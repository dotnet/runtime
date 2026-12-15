// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

// This file contains managed declarations for the IXCLRData interfaces.
// See src/coreclr/inc/xclrdata.idl

public struct CLRDataModuleExtent
{
    public ClrDataAddress baseAddress;
    public uint length;
    public uint /* CLRDataModuleExtentType */ type;
}

public struct DacpGetModuleAddress
{
    public ClrDataAddress ModulePtr;
}

public struct DacpGetModuleData
{
    public uint IsDynamic;
    public uint IsInMemory;
    public uint IsFileLayout;
    public ClrDataAddress PEAssembly; // Actually the module address in .NET 9+
    public ClrDataAddress LoadedPEAddress;
    public ulong LoadedPESize;
    public ClrDataAddress InMemoryPdbAddress;
    public ulong InMemoryPdbSize;
}

public enum CLRDataByNameFlag : uint
{
    CLRDATA_BYNAME_CASE_SENSITIVE = 0,
    CLRDATA_BYNAME_CASE_INSENSITIVE = 1
}

public enum CLRDataAddressType : uint
{
    CLRDATA_ADDRESS_UNRECOGNIZED = 0,
    CLRDATA_ADDRESS_MANAGED_METHOD = 1,
    CLRDATA_ADDRESS_RUNTIME_UNMANAGED_STUB = 6,
}

[Flags]
public enum CLRDataMethodCodeNotification : uint
{
    CLRDATA_METHNOTIFY_NONE      = 0x00000000,
    CLRDATA_METHNOTIFY_GENERATED = 0x00000001,
    CLRDATA_METHNOTIFY_DISCARDED = 0x00000002,
}

public struct EXCEPTION_RECORD64
{
    public const int ExceptionMaximumParameters = 15;

    [InlineArray(ExceptionMaximumParameters)]
    public struct ExceptionInformationBuffer
    {
        private ulong _element0;
    }

    public uint ExceptionCode;
    public uint ExceptionFlags;
    public ulong ExceptionRecord;
    public ulong ExceptionAddress;
    public uint NumberParameters;
    public uint _unusedAlignment;
    public ExceptionInformationBuffer ExceptionInformation;
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("88E32849-0A0A-4cb0-9022-7CD2E9E139E2")]
public partial interface IXCLRDataModule
{
    [PreserveSig]
    int StartEnumAssemblies(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumAssembly(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataAssembly> assembly);
    [PreserveSig]
    int EndEnumAssemblies(ulong handle);

    [PreserveSig]
    int StartEnumTypeDefinitions(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumTypeDefinition(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataTypeDefinition> typeDefinition);
    [PreserveSig]
    int EndEnumTypeDefinitions(ulong handle);

    [PreserveSig]
    int StartEnumTypeInstances(IXCLRDataAppDomain? appDomain, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumTypeInstance(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataTypeInstance> typeInstance);
    [PreserveSig]
    int EndEnumTypeInstances(ulong handle);

    [PreserveSig]
    int StartEnumTypeDefinitionsByName(string? name, uint flags, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumTypeDefinitionByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataTypeDefinition> type);
    [PreserveSig]
    int EndEnumTypeDefinitionsByName(ulong handle);

    [PreserveSig]
    int StartEnumTypeInstancesByName(string? name, uint flags, IXCLRDataAppDomain? appDomain, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumTypeInstanceByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataTypeInstance> type);
    [PreserveSig]
    int EndEnumTypeInstancesByName(ulong handle);

    [PreserveSig]
    int GetTypeDefinitionByToken(/*mdTypeDef*/ uint token, DacComNullableByRef<IXCLRDataTypeDefinition> typeDefinition);

    [PreserveSig]
    int StartEnumMethodDefinitionsByName(string? name, uint flags, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumMethodDefinitionByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodDefinition> method);
    [PreserveSig]
    int EndEnumMethodDefinitionsByName(ulong handle);

    [PreserveSig]
    int StartEnumMethodInstancesByName(string? name, uint flags, IXCLRDataAppDomain? appDomain, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumMethodInstanceByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodInstance> method);
    [PreserveSig]
    int EndEnumMethodInstancesByName(ulong handle);

    [PreserveSig]
    int GetMethodDefinitionByToken(/*mdMethodDef*/ uint token, DacComNullableByRef<IXCLRDataMethodDefinition> methodDefinition);

    [PreserveSig]
    int StartEnumDataByName(string? name, uint flags, IXCLRDataAppDomain? appDomain, IXCLRDataTask? tlsTask, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumDataByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> value);
    [PreserveSig]
    int EndEnumDataByName(ulong handle);

    [PreserveSig]
    int GetName(uint bufLen, DacNullableByRef<uint> nameLen, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> name);
    [PreserveSig]
    int GetFileName(uint bufLen, DacNullableByRef<uint> nameLen, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> name);

    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);

    [PreserveSig]
    int IsSameObject(IXCLRDataModule? mod);

    [PreserveSig]
    int StartEnumExtents(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumExtent(DacNullableByRef<ulong> handle, DacNullableByRef<CLRDataModuleExtent> extent);
    [PreserveSig]
    int EndEnumExtents(ulong handle);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int StartEnumAppDomains(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumAppDomain(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataAppDomain> appDomain);
    [PreserveSig]
    int EndEnumAppDomains(ulong handle);

    [PreserveSig]
    int GetVersionId(DacNullableByRef<Guid> vid);
}

[GeneratedComInterface]
[Guid("34625881-7EB3-4524-817B-8DB9D064C760")]
public partial interface IXCLRDataModule2
{
    [PreserveSig]
    int SetJITCompilerFlags(uint flags);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("5c552ab6-fc09-4cb3-8e36-22fa03c798b7")]
public partial interface IXCLRDataProcess
{
    [PreserveSig]
    int Flush();

    [PreserveSig]
    int StartEnumTasks(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumTask(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataTask> task);
    [PreserveSig]
    int EndEnumTasks(ulong handle);

    [PreserveSig]
    int GetTaskByOSThreadID(uint osThreadID, DacComNullableByRef<IXCLRDataTask> task);
    [PreserveSig]
    int GetTaskByUniqueID(ulong taskID, DacComNullableByRef<IXCLRDataTask> task);

    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);

    [PreserveSig]
    int IsSameObject(IXCLRDataProcess? process);

    [PreserveSig]
    int GetManagedObject(DacComNullableByRef<IXCLRDataValue> value);

    [PreserveSig]
    int GetDesiredExecutionState(DacNullableByRef<uint> state);
    [PreserveSig]
    int SetDesiredExecutionState(uint state);

    [PreserveSig]
    int GetAddressType(ClrDataAddress address, DacNullableByRef<CLRDataAddressType> type);

    [PreserveSig]
    int GetRuntimeNameByAddress(
        ClrDataAddress address,
        uint flags,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf,
        DacNullableByRef<ClrDataAddress> displacement);

    [PreserveSig]
    int StartEnumAppDomains(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumAppDomain(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataAppDomain> appDomain);
    [PreserveSig]
    int EndEnumAppDomains(ulong handle);
    [PreserveSig]
    int GetAppDomainByUniqueID(ulong id, DacComNullableByRef<IXCLRDataAppDomain> appDomain);

    [PreserveSig]
    int StartEnumAssemblies(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumAssembly(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataAssembly> assembly);
    [PreserveSig]
    int EndEnumAssemblies(ulong handle);

    [PreserveSig]
    int StartEnumModules(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumModule(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataModule> mod);
    [PreserveSig]
    int EndEnumModules(ulong handle);
    [PreserveSig]
    int GetModuleByAddress(ClrDataAddress address, DacComNullableByRef<IXCLRDataModule> mod);

    [PreserveSig]
    int StartEnumMethodInstancesByAddress(ClrDataAddress address, IXCLRDataAppDomain? appDomain, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumMethodInstanceByAddress(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodInstance> method);
    [PreserveSig]
    int EndEnumMethodInstancesByAddress(ulong handle);

    [PreserveSig]
    int GetDataByAddress(
        ClrDataAddress address,
        uint flags,
        IXCLRDataAppDomain? appDomain,
        IXCLRDataTask? tlsTask,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf,
        DacComNullableByRef<IXCLRDataValue> value,
        DacNullableByRef<ClrDataAddress> displacement);

    [PreserveSig]
    int GetExceptionStateByExceptionRecord(DacNullableByRef<EXCEPTION_RECORD64> record, DacComNullableByRef<IXCLRDataExceptionState> exState);
    [PreserveSig]
    int TranslateExceptionRecordToNotification(DacNullableByRef<EXCEPTION_RECORD64> record, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IXCLRDataExceptionNotification>))] IXCLRDataExceptionNotification notify);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(inBufferSize))] Span<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int CreateMemoryValue(
        IXCLRDataAppDomain? appDomain,
        IXCLRDataTask? tlsTask,
        IXCLRDataTypeInstance? type,
        ClrDataAddress addr,
        DacComNullableByRef<IXCLRDataValue> value);

    [PreserveSig]
    int SetAllTypeNotifications(IXCLRDataModule? mod, uint flags);
    [PreserveSig]
    int SetAllCodeNotifications(IXCLRDataModule? mod, uint flags);
    [PreserveSig]
    int GetTypeNotifications(
        uint numTokens,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] /*IXCLRDataModule*/ ReadOnlySpan<nint> mods,
        IXCLRDataModule? singleMod,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] /*mdTypeDef*/ ReadOnlySpan<uint> tokens,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(numTokens))] Span<uint> flags);
    [PreserveSig]
    int SetTypeNotifications(
        uint numTokens,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] /*IXCLRDataModule*/ ReadOnlySpan<nint> mods,
        IXCLRDataModule? singleMod,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] /*mdTypeDef*/ ReadOnlySpan<uint> tokens,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] ReadOnlySpan<uint> flags,
        uint singleFlags);
    [PreserveSig]
    int GetCodeNotifications(
        uint numTokens,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] /*IXCLRDataModule*/ ReadOnlySpan<nint> mods,
        IXCLRDataModule? singleMod,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] /*mdMethodDef*/ ReadOnlySpan<uint> tokens,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(numTokens))] Span<uint> flags);
    [PreserveSig]
    int SetCodeNotifications(
        uint numTokens,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] /*IXCLRDataModule*/ ReadOnlySpan<nint> mods,
        IXCLRDataModule? singleMod,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] /*mdMethodDef */ ReadOnlySpan<uint> tokens,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numTokens))] ReadOnlySpan<uint> flags,
        uint singleFlags);
    [PreserveSig]
    int GetOtherNotificationFlags(DacNullableByRef<uint> flags);
    [PreserveSig]
    int SetOtherNotificationFlags(uint flags);

    [PreserveSig]
    int StartEnumMethodDefinitionsByAddress(ClrDataAddress address, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumMethodDefinitionByAddress(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodDefinition> method);
    [PreserveSig]
    int EndEnumMethodDefinitionsByAddress(ulong handle);

    [PreserveSig]
    int FollowStub(
        uint inFlags,
        ClrDataAddress inAddr,
        /*struct CLRDATA_FOLLOW_STUB_BUFFER*/ nint inBuffer,
        DacNullableByRef<ClrDataAddress> outAddr,
        /*struct CLRDATA_FOLLOW_STUB_BUFFER*/ nint outBuffer,
        DacNullableByRef<uint> outFlags);
    [PreserveSig]
    int FollowStub2(
        IXCLRDataTask? task,
        uint inFlags,
        ClrDataAddress inAddr,
        /*struct CLRDATA_FOLLOW_STUB_BUFFER*/ nint inBuffer,
        DacNullableByRef<ClrDataAddress> outAddr,
        /*struct CLRDATA_FOLLOW_STUB_BUFFER*/ nint outBuffer,
        DacNullableByRef<uint> outFlags);

    [PreserveSig]
    int DumpNativeImage(
        ClrDataAddress loadedBase,
        string? name,
        /*IXCLRDataDisplay*/ nint display,
        /*IXCLRLibrarySupport*/ nint libSupport,
        /*IXCLRDisassemblySupport*/ nint dis);
}

public struct GcEvtArgs
{
    public enum GcEvt_t
    {
        GC_MARK_END = 1,
        GC_EVENT_TYPE_MAX = GC_MARK_END + 1
    };
    public GcEvt_t type;
    public int condemnedGeneration;
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("5c552ab6-fc09-4cb3-8e36-22fa03c798b8")]
public partial interface IXCLRDataProcess2 : IXCLRDataProcess
{
    [PreserveSig]
    int GetGcNotification(DacNullableByRef<GcEvtArgs> gcEvtArgs);
    [PreserveSig]
    int SetGcNotification(GcEvtArgs gcEvtArgs);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("5c552ab6-fc09-4cb3-8e36-22fa03c798b9")]
public partial interface IXCLRDataProcess3 : IXCLRDataProcess2
{
    [PreserveSig]
    int GetFunctionTable(
        ClrDataAddress tableAddress,
        uint bufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufferSize))] Span<byte> buffer,
        DacNullableByRef<uint> bytesNeeded,
        DacNullableByRef<uint> entries);
}

[GeneratedComInterface]
[Guid("E59D8D22-ADA7-49a2-89B5-A415AFCFC95F")]
public partial interface IXCLRDataStackWalk
{
    [PreserveSig]
    int GetContext(
        uint contextFlags,
        uint contextBufSize,
        DacNullableByRef<uint> contextSize,
        [Out, MarshalUsing(CountElementName = nameof(contextBufSize))] byte[] contextBuf);

    [PreserveSig]
    int SetContext(uint contextSize, [In, MarshalUsing(CountElementName = nameof(contextSize))] byte[] context);

    [PreserveSig]
    int Next();

    [PreserveSig]
    int GetStackSizeSkipped(DacNullableByRef<ulong> stackSizeSkipped);

    [PreserveSig]
    int GetFrameType(DacNullableByRef<CLRDataSimpleFrameType> simpleType, DacNullableByRef<CLRDataDetailedFrameType> detailedType);

    [PreserveSig]
    int GetFrame(DacComNullableByRef<IXCLRDataFrame> frame);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int SetContext2(uint flags, uint contextSize, [In, MarshalUsing(CountElementName = nameof(contextSize))] byte[] context);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("271498C2-4085-4766-BC3A-7F8ED188A173")]
public partial interface IXCLRDataFrame
{
    [PreserveSig]
    int GetFrameType(DacNullableByRef<uint> simpleType, DacNullableByRef<uint> detailedType);

    [PreserveSig]
    int GetContext(
        uint contextFlags,
        uint contextBufSize,
        DacNullableByRef<uint> contextSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(contextBufSize))] Span<byte> contextBuf);

    [PreserveSig]
    int GetAppDomain(DacComNullableByRef<IXCLRDataAppDomain> appDomain);

    [PreserveSig]
    int GetNumArguments(DacNullableByRef<uint> numArgs);

    [PreserveSig]
    int GetArgumentByIndex(
        uint index,
        DacComNullableByRef<IXCLRDataValue> arg,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> name);

    [PreserveSig]
    int GetNumLocalVariables(DacNullableByRef<uint> numLocals);

    [PreserveSig]
    int GetLocalVariableByIndex(
        uint index,
        DacComNullableByRef<IXCLRDataValue> localVariable,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> name);

    [PreserveSig]
    int GetCodeName(
        uint flags,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf);

    [PreserveSig]
    int GetMethodInstance(DacComNullableByRef<IXCLRDataMethodInstance> method);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int GetNumTypeArguments(DacNullableByRef<uint> numTypeArgs);

    [PreserveSig]
    int GetTypeArgumentByIndex(uint index, DacComNullableByRef<IXCLRDataTypeInstance> typeArg);
}

[GeneratedComInterface]
[Guid("1C4D9A4B-702D-4CF6-B290-1DB6F43050D0")]
public partial interface IXCLRDataFrame2
{
    [PreserveSig]
    int GetExactGenericArgsToken(DacComNullableByRef<IXCLRDataValue> genericToken);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("A5B0BEEA-EC62-4618-8012-A24FFC23934C")]
public partial interface IXCLRDataTask
{
    [PreserveSig]
    int GetProcess(DacComNullableByRef<IXCLRDataProcess> process);

    [PreserveSig]
    int GetCurrentAppDomain(DacComNullableByRef<IXCLRDataAppDomain> appDomain);

    [PreserveSig]
    int GetUniqueID(DacNullableByRef<ulong> id);

    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);

    [PreserveSig]
    int IsSameObject(IXCLRDataTask? task);

    [PreserveSig]
    int GetManagedObject(DacComNullableByRef<IXCLRDataValue> value);

    [PreserveSig]
    int GetDesiredExecutionState(DacNullableByRef<uint> state);

    [PreserveSig]
    int SetDesiredExecutionState(uint state);

    [PreserveSig]
    int CreateStackWalk(CLRDataStackWalkFlag flags, DacComNullableByRef<IXCLRDataStackWalk> stackWalk);

    [PreserveSig]
    int GetOSThreadID(DacNullableByRef<uint> id);

    [PreserveSig]
    int GetContext(
        uint contextFlags,
        uint contextBufSize,
        DacNullableByRef<uint> contextSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(contextBufSize))] Span<byte> contextBuffer);

    [PreserveSig]
    int SetContext(
        uint contextSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(contextSize))] ReadOnlySpan<byte> context);

    [PreserveSig]
    int GetCurrentExceptionState(DacComNullableByRef<IXCLRDataExceptionState> exception);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int GetName(
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuffer);

    [PreserveSig]
    int GetLastExceptionState(DacComNullableByRef<IXCLRDataExceptionState> exception);
}

public enum ClrDataSourceType : uint
{
    CLRDATA_SOURCE_TYPE_INVALID = 0,
}

public enum CLRDataILOffsetMarker : uint
{
    CLRDATA_IL_OFFSET_NO_MAPPING = unchecked((uint)-1),
    CLRDATA_IL_OFFSET_PROLOG = unchecked((uint)-2),
    CLRDATA_IL_OFFSET_EPILOG = unchecked((uint)-3),
}

// CLRDATA_IL_ADDRESS_MAP
public struct ClrDataILAddressMap
{
    public uint ilOffset;
    public ClrDataAddress startAddress;
    public ClrDataAddress endAddress;
    public ClrDataSourceType type;
}

public struct ClrDataAddressRange
{
    public ClrDataAddress startAddress;
    public ClrDataAddress endAddress;
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("ECD73800-22CA-4b0d-AB55-E9BA7E6318A5")]
public partial interface IXCLRDataMethodInstance
{
    [PreserveSig]
    int GetTypeInstance(DacComNullableByRef<IXCLRDataTypeInstance> typeInstance);

    [PreserveSig]
    int GetDefinition(DacComNullableByRef<IXCLRDataMethodDefinition> methodDefinition);

    [PreserveSig]
    int GetTokenAndScope(DacNullableByRef<uint> token, DacComNullableByRef<IXCLRDataModule> mod);

    [PreserveSig]
    int GetName(
        uint flags,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf);

    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);

    [PreserveSig]
    int IsSameObject(IXCLRDataMethodInstance? method);

    [PreserveSig]
    int GetEnCVersion(DacNullableByRef<uint> version);

    [PreserveSig]
    int GetNumTypeArguments(DacNullableByRef<uint> numTypeArgs);

    [PreserveSig]
    int GetTypeArgumentByIndex(uint index, DacComNullableByRef<IXCLRDataTypeInstance> typeArg);

    [PreserveSig]
    int GetILOffsetsByAddress(
        ClrDataAddress address,
        uint offsetsLen,
        DacNullableByRef<uint> offsetsNeeded,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(offsetsLen))] Span<uint> ilOffsets);

    [PreserveSig]
    int GetAddressRangesByILOffset(
        uint ilOffset,
        uint rangesLen,
        DacNullableByRef<uint> rangesNeeded,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(rangesLen))] Span<ClrDataAddressRange> addressRanges);

    [PreserveSig]
    int GetILAddressMap(
        uint mapLen,
        DacNullableByRef<uint> mapNeeded,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(mapLen))] Span<ClrDataILAddressMap> maps);

    [PreserveSig]
    int StartEnumExtents(DacNullableByRef<ulong> handle);

    [PreserveSig]
    int EnumExtent(DacNullableByRef<ulong> handle, DacNullableByRef<ClrDataAddressRange> extent);

    [PreserveSig]
    int EndEnumExtents(ulong handle);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int GetRepresentativeEntryAddress(DacNullableByRef<ClrDataAddress> addr);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("7CA04601-C702-4670-A63C-FA44F7DA7BD5")]
public partial interface IXCLRDataAppDomain
{
    [PreserveSig]
    int GetProcess(DacComNullableByRef<IXCLRDataProcess> process);
    [PreserveSig]
    int GetName(
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> name);
    [PreserveSig]
    int GetUniqueID(DacNullableByRef<ulong> id);
    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);
    [PreserveSig]
    int IsSameObject(IXCLRDataAppDomain? appDomain);
    [PreserveSig]
    int GetManagedObject(DacComNullableByRef<IXCLRDataValue> value);
    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("2FA17588-43C2-46ab-9B51-C8F01E39C9AC")]
public partial interface IXCLRDataAssembly
{
    [PreserveSig]
    int StartEnumModules(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumModule(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataModule> mod);
    [PreserveSig]
    int EndEnumModules(ulong handle);

    [PreserveSig]
    int GetName(
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> name);
    [PreserveSig]
    int GetFileName(
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> name);
    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);
    [PreserveSig]
    int IsSameObject(IXCLRDataAssembly? assembly);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int StartEnumAppDomains(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumAppDomain(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataAppDomain> appDomain);
    [PreserveSig]
    int EndEnumAppDomains(ulong handle);

    [PreserveSig]
    int GetDisplayName(
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> name);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("4675666C-C275-45b8-9F6C-AB165D5C1E09")]
public partial interface IXCLRDataTypeDefinition
{
    [PreserveSig]
    int GetModule(DacComNullableByRef<IXCLRDataModule> mod);

    [PreserveSig]
    int StartEnumMethodDefinitions(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumMethodDefinition(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodDefinition> methodDefinition);
    [PreserveSig]
    int EndEnumMethodDefinitions(ulong handle);

    [PreserveSig]
    int StartEnumMethodDefinitionsByName(string? name, uint flags, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumMethodDefinitionByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodDefinition> method);
    [PreserveSig]
    int EndEnumMethodDefinitionsByName(ulong handle);

    [PreserveSig]
    int GetMethodDefinitionByToken(/*mdMethodDef*/ uint token, DacComNullableByRef<IXCLRDataMethodDefinition> methodDefinition);

    [PreserveSig]
    int StartEnumInstances(IXCLRDataAppDomain? appDomain, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumInstance(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataTypeInstance> instance);
    [PreserveSig]
    int EndEnumInstances(ulong handle);

    [PreserveSig]
    int GetName(
        uint flags,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf);
    [PreserveSig]
    int GetTokenAndScope(/*mdTypeDef*/ DacNullableByRef<uint> token, DacComNullableByRef<IXCLRDataModule> mod);
    [PreserveSig]
    int GetCorElementType(/*CorElementType*/ DacNullableByRef<uint> type);
    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);
    [PreserveSig]
    int IsSameObject(IXCLRDataTypeDefinition? type);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int GetArrayRank(DacNullableByRef<uint> rank);
    [PreserveSig]
    int GetBase(DacComNullableByRef<IXCLRDataTypeDefinition> @base);
    [PreserveSig]
    int GetNumFields(uint flags, DacNullableByRef<uint> numFields);

    [PreserveSig]
    int StartEnumFields(uint flags, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumField(
        DacNullableByRef<ulong> handle,
        uint nameBufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(nameBufLen))] Span<char> nameBuf,
        DacComNullableByRef<IXCLRDataTypeDefinition> type,
        DacNullableByRef<uint> flags,
        /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int EndEnumFields(ulong handle);

    [PreserveSig]
    int StartEnumFieldsByName(string? name, uint nameFlags, uint fieldFlags, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumFieldByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataTypeDefinition> type, DacNullableByRef<uint> flags, /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int EndEnumFieldsByName(ulong handle);

    [PreserveSig]
    int GetFieldByToken(
        /*mdFieldDef*/ uint token,
        uint nameBufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(nameBufLen))] Span<char> nameBuf,
        DacComNullableByRef<IXCLRDataTypeDefinition> type,
        DacNullableByRef<uint> flags);

    [PreserveSig]
    int GetTypeNotification(DacNullableByRef<uint> flags);
    [PreserveSig]
    int SetTypeNotification(uint flags);

    [PreserveSig]
    int EnumField2(
        DacNullableByRef<ulong> handle,
        uint nameBufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(nameBufLen))] Span<char> nameBuf,
        DacComNullableByRef<IXCLRDataTypeDefinition> type,
        DacNullableByRef<uint> flags,
        DacComNullableByRef<IXCLRDataModule> tokenScope,
        /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int EnumFieldByName2(
        DacNullableByRef<ulong> handle,
        DacComNullableByRef<IXCLRDataTypeDefinition> type,
        DacNullableByRef<uint> flags,
        DacComNullableByRef<IXCLRDataModule> tokenScope,
        /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int GetFieldByToken2(
        IXCLRDataModule? tokenScope,
        /*mdFieldDef*/ uint token,
        uint nameBufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(nameBufLen))] Span<char> nameBuf,
        DacComNullableByRef<IXCLRDataTypeDefinition> type,
        DacNullableByRef<uint> flags);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("4D078D91-9CB3-4b0d-97AC-28C8A5A82597")]
public partial interface IXCLRDataTypeInstance
{
    [PreserveSig]
    int StartEnumMethodInstances(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumMethodInstance(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodInstance> methodInstance);
    [PreserveSig]
    int EndEnumMethodInstances(ulong handle);

    [PreserveSig]
    int StartEnumMethodInstancesByName(string? name, uint flags, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumMethodInstanceByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodInstance> method);
    [PreserveSig]
    int EndEnumMethodInstancesByName(ulong handle);

    [PreserveSig]
    int GetNumStaticFields(DacNullableByRef<uint> numFields);
    [PreserveSig]
    int GetStaticFieldByIndex(
        uint index,
        IXCLRDataTask? tlsTask,
        DacComNullableByRef<IXCLRDataValue> field,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf,
        /*mdFieldDef*/ DacNullableByRef<uint> token);

    [PreserveSig]
    int StartEnumStaticFieldsByName(string? name, uint flags, IXCLRDataTask? tlsTask, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumStaticFieldByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> value);
    [PreserveSig]
    int EndEnumStaticFieldsByName(ulong handle);

    [PreserveSig]
    int GetNumTypeArguments(DacNullableByRef<uint> numTypeArgs);
    [PreserveSig]
    int GetTypeArgumentByIndex(uint index, DacComNullableByRef<IXCLRDataTypeInstance> typeArg);

    [PreserveSig]
    int GetName(
        uint flags,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf);
    [PreserveSig]
    int GetModule(DacComNullableByRef<IXCLRDataModule> mod);
    [PreserveSig]
    int GetDefinition(DacComNullableByRef<IXCLRDataTypeDefinition> typeDefinition);
    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);
    [PreserveSig]
    int IsSameObject(IXCLRDataTypeInstance? type);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int GetNumStaticFields2(uint flags, DacNullableByRef<uint> numFields);

    [PreserveSig]
    int StartEnumStaticFields(uint flags, IXCLRDataTask? tlsTask, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumStaticField(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> value);
    [PreserveSig]
    int EndEnumStaticFields(ulong handle);

    [PreserveSig]
    int StartEnumStaticFieldsByName2(string? name, uint nameFlags, uint fieldFlags, IXCLRDataTask? tlsTask, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumStaticFieldByName2(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> value);
    [PreserveSig]
    int EndEnumStaticFieldsByName2(ulong handle);

    [PreserveSig]
    int GetStaticFieldByToken(
        /*mdFieldDef*/ uint token,
        IXCLRDataTask? tlsTask,
        DacComNullableByRef<IXCLRDataValue> field,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf);

    [PreserveSig]
    int GetBase(DacComNullableByRef<IXCLRDataTypeInstance> @base);

    [PreserveSig]
    int EnumStaticField2(
        DacNullableByRef<ulong> handle,
        DacComNullableByRef<IXCLRDataValue> value,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf,
        DacComNullableByRef<IXCLRDataModule> tokenScope,
        /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int EnumStaticFieldByName3(
        DacNullableByRef<ulong> handle,
        DacComNullableByRef<IXCLRDataValue> value,
        DacComNullableByRef<IXCLRDataModule> tokenScope,
        /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int GetStaticFieldByToken2(
        IXCLRDataModule? tokenScope,
        /*mdFieldDef*/ uint token,
        IXCLRDataTask? tlsTask,
        DacComNullableByRef<IXCLRDataValue> field,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf);
}

public enum CLRDataMethodDefinitionExtentType : uint
{
    CLRDATA_METHDEF_IL,
}

public struct ClrDataMethodDefinitionExtent
{
    public ClrDataAddress startAddress;
    public ClrDataAddress endAddress;
    public uint enCVersion;
    public CLRDataMethodDefinitionExtentType type;
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("AAF60008-FB2C-420b-8FB1-42D244A54A97")]
public partial interface IXCLRDataMethodDefinition
{
    [PreserveSig]
    int GetTypeDefinition(DacComNullableByRef<IXCLRDataTypeDefinition> typeDefinition);

    [PreserveSig]
    int StartEnumInstances(IXCLRDataAppDomain? appDomain, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumInstance(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataMethodInstance> instance);
    [PreserveSig]
    int EndEnumInstances(ulong handle);

    [PreserveSig]
    int GetName(
        uint flags,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> name);
    [PreserveSig]
    int GetTokenAndScope(/*mdMethodDef*/ DacNullableByRef<uint> token, DacComNullableByRef<IXCLRDataModule> mod);
    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);
    [PreserveSig]
    int IsSameObject(IXCLRDataMethodDefinition? method);
    [PreserveSig]
    int GetLatestEnCVersion(DacNullableByRef<uint> version);

    [PreserveSig]
    int StartEnumExtents(DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumExtent(DacNullableByRef<ulong> handle, DacNullableByRef<ClrDataMethodDefinitionExtent> extent);
    [PreserveSig]
    int EndEnumExtents(ulong handle);

    [PreserveSig]
    int GetCodeNotification(DacNullableByRef<uint> flags);
    [PreserveSig]
    int SetCodeNotification(uint flags);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int GetRepresentativeEntryAddress(DacNullableByRef<ClrDataAddress> addr);
    [PreserveSig]
    int HasClassOrMethodInstantiation(DacNullableByRef<int> bGeneric);
}

public enum CLRDataGeneralRequest : uint
{
    CLRDATA_REQUEST_REVISION = 0xe0000000,
}

public enum CLRDataStackWalkRequest : uint
{
    CLRDATA_STACK_WALK_REQUEST_SET_FIRST_FRAME = 0xe1000000,
}

[Flags]
public enum CLRDataStackWalkFlag : uint
{
    CLRDATA_SIMPFRAME_RUNTIME_UNMANAGED_CODE = 0x8,
}

[Flags]
public enum CLRDataStackSetContextFlag : uint
{
    CLRDATA_STACK_SET_UNWIND_CONTEXT = 0x00000000,
    CLRDATA_STACK_SET_CURRENT_CONTEXT = 0x00000001,
}

public enum CLRDataSimpleFrameType : uint
{
    CLRDATA_SIMPFRAME_UNRECOGNIZED = 0x1,
    CLRDATA_SIMPFRAME_MANAGED_METHOD = 0x2,
    CLRDATA_SIMPFRAME_RUNTIME_UNMANAGED_CODE = 0x8,
}

public enum CLRDataDetailedFrameType : uint
{
    CLRDATA_DETFRAME_UNRECOGNIZED = 0,
    CLRDATA_DETFRAME_EXCEPTION_FILTER = 3,
}

[Flags]
public enum CLRDataExceptionStateFlag : uint
{
    CLRDATA_EXCEPTION_DEFAULT = 0,
    CLRDATA_EXCEPTION_NESTED = 0x1,
    CLRDATA_EXCEPTION_PARTIAL = 0x2,
}

[Flags]
public enum CLRDataExceptionSameFlag : uint
{
    CLRDATA_EXSAME_SECOND_CHANCE = 0,
    CLRDATA_EXSAME_FIRST_CHANCE = 0x1,
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("75DA9E4C-BD33-43C8-8F5C-96E8A5241F57")]
public partial interface IXCLRDataExceptionState
{
    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);
    [PreserveSig]
    int GetPrevious(DacComNullableByRef<IXCLRDataExceptionState> exState);
    [PreserveSig]
    int GetManagedObject(DacComNullableByRef<IXCLRDataValue> value);
    [PreserveSig]
    int GetBaseType(/*CLRDataBaseExceptionType*/ DacNullableByRef<uint> type);
    [PreserveSig]
    int GetCode(DacNullableByRef<uint> code);
    [PreserveSig]
    int GetString(
        uint bufLen,
        DacNullableByRef<uint> strLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> str);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int IsSameState(
        DacNullableByRef<EXCEPTION_RECORD64> exRecord,
        uint contextSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(contextSize))] ReadOnlySpan<byte> cxRecord);
    [PreserveSig]
    int IsSameState2(
        uint flags,
        DacNullableByRef<EXCEPTION_RECORD64> exRecord,
        uint contextSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(contextSize))] ReadOnlySpan<byte> cxRecord);
    [PreserveSig]
    int GetTask(DacComNullableByRef<IXCLRDataTask> task);
}

[Flags]
public enum ClrDataValueFlag : uint
{
    DEFAULT = 0x00000000,
    IS_PRIMITIVE = 0x00000001,
    IS_VALUE_TYPE = 0x00000002,
    IS_STRING = 0x00000004,
    IS_ARRAY = 0x00000008,
    IS_REFERENCE = 0x00000010,
    IS_POINTER = 0x00000020,
    IS_ENUM = 0x00000040,
    ALL_KINDS = 0x0000007f,
    IS_INHERITED = 0x00000080,
    IS_LITERAL = 0x00000100,
    FROM_INSTANCE = 0x00000200,
    FROM_TASK_LOCAL = 0x00000400,
    FROM_STATIC = 0x00000800,
    ALL_LOCATIONS = 0x00000e00,
    ALL_FIELDS = 0x00000eff,
}

public static class ClrDataVLocFlag
{
    public const uint CLRDATA_VLOC_MEMORY = 0x00;
    public const uint CLRDATA_VLOC_REGISTER = 0x01;
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("96EC93C7-1000-4e93-8991-98D8766E6666")]
public partial interface IXCLRDataValue
{
    [PreserveSig]
    int GetFlags(DacNullableByRef<uint> flags);
    [PreserveSig]
    int GetAddress(DacNullableByRef<ClrDataAddress> address);
    [PreserveSig]
    int GetSize(DacNullableByRef<ulong> size);

    [PreserveSig]
    int GetBytes(uint bufLen, DacNullableByRef<uint> dataSize, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<byte> buffer);
    [PreserveSig]
    int SetBytes(uint bufLen, DacNullableByRef<uint> dataSize, [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(bufLen))] ReadOnlySpan<byte> buffer);

    [PreserveSig]
    int GetType(DacComNullableByRef<IXCLRDataTypeInstance> typeInstance);

    [PreserveSig]
    int GetNumFields(DacNullableByRef<uint> numFields);
    [PreserveSig]
    int GetFieldByIndex(
        uint index,
        DacComNullableByRef<IXCLRDataValue> field,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf,
        /*mdFieldDef*/ DacNullableByRef<uint> token);

    [PreserveSig]
    int Request(
        uint reqCode,
        uint inBufferSize,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);

    [PreserveSig]
    int GetNumFields2(uint flags, IXCLRDataTypeInstance? fromType, DacNullableByRef<uint> numFields);

    [PreserveSig]
    int StartEnumFields(uint flags, IXCLRDataTypeInstance? fromType, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumField(
        DacNullableByRef<ulong> handle,
        DacComNullableByRef<IXCLRDataValue> field,
        uint nameBufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(nameBufLen))] Span<char> nameBuf,
        /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int EndEnumFields(ulong handle);

    [PreserveSig]
    int StartEnumFieldsByName(string? name, uint nameFlags, uint fieldFlags, IXCLRDataTypeInstance? fromType, DacNullableByRef<ulong> handle);
    [PreserveSig]
    int EnumFieldByName(DacNullableByRef<ulong> handle, DacComNullableByRef<IXCLRDataValue> field, /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int EndEnumFieldsByName(ulong handle);

    [PreserveSig]
    int GetFieldByToken(
        /*mdFieldDef*/ uint token,
        DacComNullableByRef<IXCLRDataValue> field,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf);

    [PreserveSig]
    int GetAssociatedValue(DacComNullableByRef<IXCLRDataValue> assocValue);
    [PreserveSig]
    int GetAssociatedType(DacComNullableByRef<IXCLRDataTypeInstance> assocType);

    [PreserveSig]
    int GetString(uint bufLen, DacNullableByRef<uint> strLen, [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> str);

    [PreserveSig]
    int GetArrayProperties(
        DacNullableByRef<uint> rank,
        DacNullableByRef<uint> totalElements,
        uint numDim,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(numDim))] Span<uint> dims,
        uint numBases,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(numBases))] Span<int> bases);
    [PreserveSig]
    int GetArrayElement(
        uint numInd,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(numInd))] ReadOnlySpan<int> indices,
        DacComNullableByRef<IXCLRDataValue> value);

    [PreserveSig]
    int EnumField2(
        DacNullableByRef<ulong> handle,
        DacComNullableByRef<IXCLRDataValue> field,
        uint nameBufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(nameBufLen))] Span<char> nameBuf,
        DacComNullableByRef<IXCLRDataModule> tokenScope,
        /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int EnumFieldByName2(
        DacNullableByRef<ulong> handle,
        DacComNullableByRef<IXCLRDataValue> field,
        DacComNullableByRef<IXCLRDataModule> tokenScope,
        /*mdFieldDef*/ DacNullableByRef<uint> token);
    [PreserveSig]
    int GetFieldByToken2(
        IXCLRDataModule? tokenScope,
        /*mdFieldDef*/ uint token,
        DacComNullableByRef<IXCLRDataValue> field,
        uint bufLen,
        DacNullableByRef<uint> nameLen,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufLen))] Span<char> nameBuf);

    [PreserveSig]
    int GetNumLocations(DacNullableByRef<uint> numLocs);
    [PreserveSig]
    int GetLocationByIndex(uint loc, DacNullableByRef<uint> flags, DacNullableByRef<ClrDataAddress> arg);
}

[GeneratedComInterface]
[Guid("2D95A079-42A1-4837-818F-0B97D7048E0E")]
public partial interface IXCLRDataExceptionNotification
{
    [PreserveSig]
    int OnCodeGenerated(IXCLRDataMethodInstance? method);
    [PreserveSig]
    int OnCodeDiscarded(IXCLRDataMethodInstance? method);
    [PreserveSig]
    int OnProcessExecution(uint state);
    [PreserveSig]
    int OnTaskExecution(IXCLRDataTask? task, uint state);
    [PreserveSig]
    int OnModuleLoaded(IXCLRDataModule? mod);
    [PreserveSig]
    int OnModuleUnloaded(IXCLRDataModule? mod);
    [PreserveSig]
    int OnTypeLoaded(IXCLRDataTypeInstance? typeInst);
    [PreserveSig]
    int OnTypeUnloaded(IXCLRDataTypeInstance? typeInst);
}

[GeneratedComInterface]
[Guid("31201a94-4337-49b7-aef7-0c755054091f")]
public partial interface IXCLRDataExceptionNotification2 : IXCLRDataExceptionNotification
{
    [PreserveSig]
    int OnAppDomainLoaded(IXCLRDataAppDomain? domain);
    [PreserveSig]
    int OnAppDomainUnloaded(IXCLRDataAppDomain? domain);
    [PreserveSig]
    int OnException(IXCLRDataExceptionState? exception);
}

[GeneratedComInterface]
[Guid("31201a94-4337-49b7-aef7-0c7550540920")]
public partial interface IXCLRDataExceptionNotification3 : IXCLRDataExceptionNotification2
{
    [PreserveSig]
    int OnGcEvent(GcEvtArgs gcEvtArgs);
}

[GeneratedComInterface]
[Guid("C25E926E-5F09-4AA2-BBAD-B7FC7F10CFD7")]
public partial interface IXCLRDataExceptionNotification4 : IXCLRDataExceptionNotification3
{
    [PreserveSig]
    int ExceptionCatcherEnter(IXCLRDataMethodInstance? catchingMethod, uint catcherNativeOffset);
}

[GeneratedComInterface]
[Guid("e77a39ea-3548-44d9-b171-8569ed1a9423")]
public partial interface IXCLRDataExceptionNotification5 : IXCLRDataExceptionNotification4
{
    [PreserveSig]
    int OnCodeGenerated2(IXCLRDataMethodInstance? method, ClrDataAddress nativeCodeLocation);
}

// IXCLRDataTarget3 extends ICLRDataTarget2 which extends ICLRDataTarget (defined in ICLRData.cs).
// See src/coreclr/inc/xclrdata.idl
[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("59d9b5e1-4a6f-4531-84c3-51d12da22fd4")]
public partial interface IXCLRDataTarget3 : ICLRDataTarget2
{
    [PreserveSig]
    int GetMetaData(
        string? imagePath,
        uint imageTimestamp,
        uint imageSize,
        DacNullableByRef<Guid> mvid,
        uint mdRva,
        uint flags,
        uint bufferSize,
        [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufferSize))] Span<byte> buffer,
        DacNullableByRef<uint> dataSize);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("E5F3039D-2C0C-4230-A69E-12AF1C3E563C")]
public partial interface IXCLRLibrarySupport
{
    [PreserveSig]
    int LoadHardboundDependency(string? name, DacNullableByRef<Guid> mvid, DacNullableByRef<nuint> loadedBase);
    [PreserveSig]
    int LoadSoftboundDependency(
        string? name,
        nint assemblymetadataBinding,
        [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(hashLength))] ReadOnlySpan<byte> hash,
        uint hashLength,
        DacNullableByRef<nuint> loadedBase);
}

// IXCLRDisassemblySupport and IXCLRDataDisplay are omitted because they use
// varargs (...) and non-HRESULT return types (SIZE_T, BOOL, void*) that are
// not expressible with [GeneratedComInterface]. These are NativeImageDumper
// tooling interfaces and are not needed by the cDAC diagnostic path.
