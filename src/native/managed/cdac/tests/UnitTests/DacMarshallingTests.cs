// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Microsoft.Diagnostics.DataContractReader.Legacy;
using Xunit;

namespace Microsoft.Diagnostics.DataContractReader.Tests;

public partial class DacMarshallingTests
{
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("c3e7d9b1-4a8e-4f2c-9d1a-6b5e8f3c2a10")]
    internal partial interface ITestMarshalling
    {
        [PreserveSig]
        int IncrementNullable(DacNullableByRef<uint> value);

        [PreserveSig]
        int WriteBuffer(
            uint bufferSize,
            DacNullableByRef<uint> written,
            [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(bufferSize))] Span<byte> buffer);

        [PreserveSig]
        int SumReadOnly(
            uint count,
            [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(count))] ReadOnlySpan<byte> input,
            DacNullableByRef<uint> sum);

        [PreserveSig]
        int BuiltInReadOnlyAddresses(
            uint count,
            [MarshalUsing(typeof(DacReadOnlySpanMarshaller<,>), CountElementName = nameof(count))] ReadOnlySpan<ClrDataAddress> addresses,
            DacNullableByRef<ulong> sum);

        [PreserveSig]
        int BuiltInWriteAddresses(
            uint count,
            [In, Out, MarshalUsing(CountElementName = nameof(count))] ClrDataAddress[]? addresses);

        [PreserveSig]
        int WriteString(
            uint count,
            [MarshalUsing(typeof(DacSpanMarshaller<,>), CountElementName = nameof(count))] Span<char> name,
            DacNullableByRef<uint> needed);
    }

    [GeneratedComClass]
    private sealed partial class TestMarshallingImpl : ITestMarshalling
    {
        public bool LastWasNull { get; private set; }
        public int LastSpanLength { get; private set; }

        public int IncrementNullable(DacNullableByRef<uint> value)
        {
            LastWasNull = value.IsNullRef;
            if (!value.IsNullRef)
                value.Value++;

            return 0;
        }

        public int WriteBuffer(uint bufferSize, DacNullableByRef<uint> written, Span<byte> buffer)
        {
            LastSpanLength = buffer.Length;
            for (int i = 0; i < buffer.Length; i++)
                buffer[i] = (byte)(i + 1);

            written.TrySet((uint)buffer.Length);
            return 0;
        }

        public int SumReadOnly(uint count, ReadOnlySpan<byte> input, DacNullableByRef<uint> sum)
        {
            LastSpanLength = input.Length;
            uint total = 0;
            foreach (byte b in input)
                total += b;

            sum.TrySet(total);
            return 0;
        }

        public int BuiltInReadOnlyAddresses(uint count, ReadOnlySpan<ClrDataAddress> addresses, DacNullableByRef<ulong> sum)
        {
            LastSpanLength = addresses.Length;
            ulong total = 0;
            foreach (ClrDataAddress addr in addresses)
                total += addr.Value;

            sum.TrySet(total);
            return 0;
        }

        public int BuiltInWriteAddresses(uint count, ClrDataAddress[]? addresses)
        {
            LastSpanLength = addresses?.Length ?? 0;
            if (addresses is not null)
            {
                for (int i = 0; i < addresses.Length; i++)
                    addresses[i] = new ClrDataAddress(0x1000UL + (ulong)i);
            }

            return 0;
        }

        public int WriteString(uint count, Span<char> name, DacNullableByRef<uint> needed)
        {
            OutputBufferHelpers.CopyStringToBuffer(name, needed, "hello");
            return 0;
        }
    }

    private static (ITestMarshalling Proxy, TestMarshallingImpl Impl, nint ComPtr) CreateComRoundTrip()
    {
        StrategyBasedComWrappers wrappers = new();
        TestMarshallingImpl impl = new();
        nint comPtr = wrappers.GetOrCreateComInterfaceForObject(impl, CreateComInterfaceFlags.None);
        ITestMarshalling proxy = (ITestMarshalling)wrappers.GetOrCreateObjectForComInstance(comPtr, CreateObjectFlags.None);
        return (proxy, impl, comPtr);
    }

    [Fact]
    public void DacNullableByRef_NonNullAndNull_RoundTripAcrossCom()
    {
        var (proxy, impl, comPtr) = CreateComRoundTrip();
        try
        {
            uint val = 41;
            Assert.Equal(0, proxy.IncrementNullable(new(ref val)));
            Assert.False(impl.LastWasNull);
            Assert.Equal(42u, val);

            Assert.Equal(0, proxy.IncrementNullable(DacNullableByRef<uint>.Null));
            Assert.True(impl.LastWasNull);
        }
        finally
        {
            Marshal.Release(comPtr);
        }
    }

    [Fact]
    public void DacSpanMarshaller_WritesInPlaceAndHandlesEmpty_AcrossCom()
    {
        var (proxy, impl, comPtr) = CreateComRoundTrip();
        try
        {
            byte[] buffer = new byte[4];
            uint written = 0;
            Assert.Equal(0, proxy.WriteBuffer((uint)buffer.Length, new(ref written), buffer));
            Assert.Equal(4, impl.LastSpanLength);
            Assert.Equal(4u, written);
            Assert.Equal(new byte[] { 1, 2, 3, 4 }, buffer);

            Assert.Equal(0, proxy.WriteBuffer(0, DacNullableByRef<uint>.Null, Span<byte>.Empty));
            Assert.Equal(0, impl.LastSpanLength);
        }
        finally
        {
            Marshal.Release(comPtr);
        }
    }

    [Fact]
    public void DacReadOnlySpanMarshaller_ReadsAndHandlesEmpty_AcrossCom()
    {
        var (proxy, impl, comPtr) = CreateComRoundTrip();
        try
        {
            ReadOnlySpan<byte> input = [10, 20, 30];
            uint sum = 0;
            Assert.Equal(0, proxy.SumReadOnly((uint)input.Length, input, new(ref sum)));
            Assert.Equal(3, impl.LastSpanLength);
            Assert.Equal(60u, sum);

            uint emptySum = 99;
            Assert.Equal(0, proxy.SumReadOnly(0, ReadOnlySpan<byte>.Empty, new(ref emptySum)));
            Assert.Equal(0, impl.LastSpanLength);
            Assert.Equal(0u, emptySum);
        }
        finally
        {
            Marshal.Release(comPtr);
        }
    }

    [Fact]
    public void BuiltInMarshallers_RoundTripCustomElementTypes_AcrossCom()
    {
        var (proxy, impl, comPtr) = CreateComRoundTrip();
        try
        {
            ReadOnlySpan<ClrDataAddress> input = [new ClrDataAddress(0x100), new ClrDataAddress(0x200)];
            ulong sum = 0;
            Assert.Equal(0, proxy.BuiltInReadOnlyAddresses((uint)input.Length, input, new(ref sum)));
            Assert.Equal(2, impl.LastSpanLength);
            Assert.Equal(0x300UL, sum);

            ClrDataAddress[] addrs = new ClrDataAddress[2];
            Assert.Equal(0, proxy.BuiltInWriteAddresses((uint)addrs.Length, addrs));
            Assert.Equal(2, impl.LastSpanLength);
            Assert.Equal(new ClrDataAddress(0x1000UL), addrs[0]);
            Assert.Equal(new ClrDataAddress(0x1001UL), addrs[1]);

            char[] strBuf = new char[6];
            uint needed = 0;
            Assert.Equal(0, proxy.WriteString((uint)strBuf.Length, strBuf, new(ref needed)));
            Assert.Equal(6u, needed);
            Assert.Equal("hello\0", new string(strBuf));
        }
        finally
        {
            Marshal.Release(comPtr);
        }
    }
}
