// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.DataContractReader.Contracts;
using Microsoft.Diagnostics.DataContractReader.Legacy;
using Xunit;

namespace Microsoft.Diagnostics.DataContractReader.Tests;

public class ClrDataRequestTests
{
    public enum RequestType
    {
        Task,
        MethodDefinition,
        MethodInstance,
        Value,
    }

    [Theory]
    [InlineData(RequestType.Task, 3u)]
    [InlineData(RequestType.MethodDefinition, 1u)]
    [InlineData(RequestType.MethodInstance, 1u)]
    [InlineData(RequestType.Value, 3u)]
    public void Request_ReturnsRevision(RequestType type, uint expectedRevision)
    {
        object instance = CreateInstance(type);
        uint revision = 0;

        int hr = Request(
            instance,
            (uint)CLRDataGeneralRequest.CLRDATA_REQUEST_REVISION,
            0,
            default,
            sizeof(uint),
            MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref revision, 1)));

        Assert.Equal(HResults.S_OK, hr);
        Assert.Equal(expectedRevision, revision);
    }

    [Theory]
    [InlineData(RequestType.Task)]
    [InlineData(RequestType.MethodDefinition)]
    [InlineData(RequestType.MethodInstance)]
    [InlineData(RequestType.Value)]
    public void Request_InvalidArguments_ReturnsInvalidArgument(RequestType type)
    {
        object instance = CreateInstance(type);
        byte input = 0;
        uint revision = 0;
        Span<byte> output = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref revision, 1));
        uint revisionRequest = (uint)CLRDataGeneralRequest.CLRDATA_REQUEST_REVISION;

        Assert.Equal(HResults.E_INVALIDARG, Request(instance, revisionRequest, 1, default, sizeof(uint), output));
        Assert.Equal(HResults.E_INVALIDARG, Request(instance, revisionRequest, 0, MemoryMarshal.CreateReadOnlySpan(ref input, 0), sizeof(uint), output));
        Assert.Equal(HResults.E_INVALIDARG, Request(instance, uint.MaxValue, 0, default, sizeof(uint), output));
        Assert.Equal(HResults.E_INVALIDARG, Request(instance, revisionRequest, 0, default, 0, output));
    }

    [Theory]
    [InlineData(RequestType.Task)]
    [InlineData(RequestType.MethodDefinition)]
    [InlineData(RequestType.MethodInstance)]
    [InlineData(RequestType.Value)]
    public void Request_NullOutputBuffer_ReturnsPointerError(RequestType type)
    {
        object instance = CreateInstance(type);

        int hr = Request(
            instance,
            (uint)CLRDataGeneralRequest.CLRDATA_REQUEST_REVISION,
            0,
            default,
            sizeof(uint),
            default);

        Assert.Equal(HResults.E_POINTER, hr);
    }

    private static object CreateInstance(RequestType type)
        => type switch
        {
            RequestType.Task => new ClrDataTask(default, null!, null, new()),
            RequestType.MethodDefinition => new ClrDataMethodDefinition(null!, default, 0, null, new()),
            RequestType.MethodInstance => new ClrDataMethodInstance(null!, default, default, null, new()),
            RequestType.Value => new ClrDataValue(null!, TargetPointer.Null, 0, null, TargetPointer.Null, [], null, new()),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

    private static int Request(
        object instance,
        uint reqCode,
        uint inBufferSize,
        ReadOnlySpan<byte> inBuffer,
        uint outBufferSize,
        Span<byte> outBuffer)
        => instance switch
        {
            IXCLRDataTask task => task.Request(reqCode, inBufferSize, inBuffer, outBufferSize, outBuffer),
            IXCLRDataMethodDefinition methodDefinition => methodDefinition.Request(reqCode, inBufferSize, inBuffer, outBufferSize, outBuffer),
            IXCLRDataMethodInstance methodInstance => methodInstance.Request(reqCode, inBufferSize, inBuffer, outBufferSize, outBuffer),
            IXCLRDataValue value => value.Request(reqCode, inBufferSize, inBuffer, outBufferSize, outBuffer),
            _ => throw new ArgumentException("Unsupported CLR data instance.", nameof(instance)),
        };
}
