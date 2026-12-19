// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Microsoft.Diagnostics.DataContractReader.Legacy;

// This file contains managed declarations for the IXCLRData interfaces.
// See src/coreclr/inc/clrdata.idl

public enum CLRDataEnumMemoryFlags
{
    CLRDATA_ENUM_MEM_DEFAULT = 0x0,
    CLRDATA_ENUM_MEM_MINI = CLRDATA_ENUM_MEM_DEFAULT,
    CLRDATA_ENUM_MEM_HEAP = 0x1,
    CLRDATA_ENUM_MEM_TRIAGE = 0x2,
    CLRDATA_ENUM_MEM_HEAP2 = 0x3,
}

[GeneratedComInterface]
[Guid("471c35b4-7c2f-4ef0-a945-00f8c38056f1")]
public partial interface ICLRDataEnumMemoryRegions
{
    [PreserveSig]
    int EnumMemoryRegions(/*ICLRDataEnumMemoryRegionsCallback*/ nint callback, uint miniDumpFlags, CLRDataEnumMemoryFlags clrFlags);
}

[GeneratedComInterface]
[Guid("3e11ccee-d08b-43e5-af01-32717a64da03")]
public partial interface ICLRDataTarget
{
    [PreserveSig]
    int GetMachineType(NullableByRef<uint> machineType);

    [PreserveSig]
    int GetPointerSize(NullableByRef<uint> pointerSize);

    [PreserveSig]
    int GetImageBase([MarshalAs(UnmanagedType.LPWStr)] string imagePath, NullableByRef<ulong> baseAddress);

    [PreserveSig]
    int ReadVirtual(ulong address, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(bytesRequested))] Span<byte> buffer, uint bytesRequested, NullableByRef<uint> bytesRead);

    [PreserveSig]
    int WriteVirtual(ulong address, [MarshalUsing(typeof(NullableReadOnlySpanMarshaller<,>), CountElementName = nameof(bytesRequested))] ReadOnlySpan<byte> buffer, uint bytesRequested, NullableByRef<uint> bytesWritten);

    [PreserveSig]
    int GetTLSValue(uint threadID, uint index, NullableByRef<ulong> value);

    [PreserveSig]
    int SetTLSValue(uint threadID, uint index, ulong value);

    [PreserveSig]
    int GetCurrentThreadID(NullableByRef<uint> threadID);

    [PreserveSig]
    int GetThreadContext(uint threadID, uint contextFlags, uint contextSize, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(contextSize))] Span<byte> context);

    [PreserveSig]
    int SetThreadContext(uint threadID, uint contextSize, [MarshalUsing(typeof(NullableReadOnlySpanMarshaller<,>), CountElementName = nameof(contextSize))] ReadOnlySpan<byte> context);

    [PreserveSig]
    int Request(uint reqCode, uint inBufferSize, [MarshalUsing(typeof(NullableReadOnlySpanMarshaller<,>), CountElementName = nameof(inBufferSize))] ReadOnlySpan<byte> inBuffer, uint outBufferSize, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(outBufferSize))] Span<byte> outBuffer);
}

internal static unsafe class CLRDataTargetExtensions
{
    internal static int GetThreadContext(this ICLRDataTarget target, uint threadId, uint contextFlags, Span<byte> buffer)
    {
        const nuint ContextAlignment = 16;
        fixed (byte* context = buffer)
        {
            if (((nuint)context & (ContextAlignment - 1)) == 0)
                return target.GetThreadContext(threadId, contextFlags, (uint)buffer.Length, buffer);

            byte* alignedContext = (byte*)NativeMemory.AlignedAlloc((nuint)buffer.Length, ContextAlignment);
            NativeMemory.Clear(alignedContext, (nuint)buffer.Length);
            try
            {
                Span<byte> alignedSpan = new Span<byte>(alignedContext, buffer.Length);
                int hr = target.GetThreadContext(threadId, contextFlags, (uint)buffer.Length, alignedSpan);
                if (hr == HResults.S_OK)
                    alignedSpan.CopyTo(buffer);

                return hr;
            }
            finally
            {
                NativeMemory.AlignedFree(alignedContext);
            }
        }
    }
}

[GeneratedComInterface]
[Guid("6d05fae3-189c-4630-a6dc-1c251e1c01ab")]
public partial interface ICLRDataTarget2 : ICLRDataTarget
{
    [PreserveSig]
    int AllocVirtual(ClrDataAddress addr, uint size, uint typeFlags, uint protectFlags, NullableByRef<ClrDataAddress> virt);
    [PreserveSig]
    int FreeVirtual(ClrDataAddress addr, uint size, uint typeFlags);
}

// Note: ICLRDataTarget3 from clrdata.idl (guid a5664f95...) extends ICLRDataTarget2.
// IXCLRDataTarget3 from xclrdata.idl (guid 59d9b5e1...) also extends ICLRDataTarget2 but is a different interface.
// ICLRDataTarget3 is defined here; IXCLRDataTarget3 is in IXCLRData.cs.
[GeneratedComInterface]
[Guid("a5664f95-0af4-4a1b-960e-2f3346b4214c")]
public partial interface ICLRDataTarget3 : ICLRDataTarget2
{
    [PreserveSig]
    int GetExceptionRecord(uint bufferSize, NullableByRef<uint> bufferUsed, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(bufferSize))] Span<byte> buffer);
    [PreserveSig]
    int GetExceptionContextRecord(uint bufferSize, NullableByRef<uint> bufferUsed, [MarshalUsing(typeof(NullableSpanMarshaller<,>), CountElementName = nameof(bufferSize))] Span<byte> buffer);
    [PreserveSig]
    int GetExceptionThreadID(NullableByRef<uint> threadID);
}

[GeneratedComInterface]
[Guid("b760bf44-9377-4597-8be7-58083bdc5146")]
public partial interface ICLRRuntimeLocator
{
    [PreserveSig]
    int GetRuntimeBase(NullableByRef<ulong> baseAddress);
}

[GeneratedComInterface]
[Guid("17d5b8c6-34a9-407f-af4f-a930201d4e02")]
public partial interface ICLRContractLocator
{
    [PreserveSig]
    int GetContractDescriptor(NullableByRef<ulong> contractAddress);
}
