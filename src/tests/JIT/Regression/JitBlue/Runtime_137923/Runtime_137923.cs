// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public unsafe class Runtime_137923
{
    private const nuint Address = 0x7654_3210;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long StoreToLocal(nuint address)
    {
        long value = (long)(nint)Unsafe.AsPointer(ref Unsafe.AsRef<byte>((void*)address));
        // Taking the address keeps 'value' in a real IL local, so the conversion result is stored via stloc.
        Consume(ref value);
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReturnDirectly(nuint address) => (long)(nint)Unsafe.AsPointer(ref Unsafe.AsRef<byte>((void*)address));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CompareDirectly(nuint address) => (long)(nint)Unsafe.AsPointer(ref Unsafe.AsRef<byte>((void*)address)) == (long)address;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Consume(ref long value)
    {
    }

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal((long)Address, ReturnDirectly(Address));
        Assert.True(CompareDirectly(Address));
        Assert.Equal((long)Address, StoreToLocal(Address));
    }
}
