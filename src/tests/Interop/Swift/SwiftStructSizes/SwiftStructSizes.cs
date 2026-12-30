// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Swift;
using Xunit;

// A call of a Swift function must not change any memory next to its arguments and its result.
[PlatformSpecific(TestPlatforms.AnyApple)]
public unsafe class SwiftStructSizes
{
    struct FloatUShort { public float F0; public ushort F1; }
    struct ByteFloat { public byte F0; public float F1; }
    struct LongFloatUShort { public long F0; public float F1; public ushort F2; }
    struct LongFloatFloat { public long F0; public float F1, F2; }
    struct FourFloats { public float F0, F1, F2, F3; }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvSwift) })]
    static FloatUShort GetFloatUShort(long x) => new FloatUShort { F0 = x, F1 = (ushort)x };

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvSwift) })]
    static ByteFloat GetByteFloat(long x) => new ByteFloat { F0 = (byte)x, F1 = x };

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvSwift) })]
    static LongFloatUShort GetLongFloatUShort(long x) => new LongFloatUShort { F0 = x, F1 = x, F2 = (ushort)x };

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvSwift) })]
    static LongFloatFloat GetLongFloatFloat(long x) => new LongFloatFloat { F0 = x, F1 = x, F2 = x };

    [MethodImpl(MethodImplOptions.NoInlining)]
    static long Value(long x) => x;

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void CheckArguments(long a, long b, ushort c)
    {
        Assert.Equal(0x1111111122222222, a);
        Assert.Equal(0x3333333344444444, b);
        Assert.Equal(38017, (int)c);
    }

    // The elements of these structs have 1, 2, 4 and 8 bytes
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReturnFloatUShort(delegate* unmanaged[Swift]<long, FloatUShort> f)
    {
        FloatUShort r = f(38017);
        Assert.Equal(38017f, r.F0);
        Assert.Equal(38017, (int)r.F1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReturnByteFloat(delegate* unmanaged[Swift]<long, ByteFloat> f)
    {
        ByteFloat r = f(201);
        Assert.Equal(201, (int)r.F0);
        Assert.Equal(201f, r.F1);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReturnLongFloatUShort(delegate* unmanaged[Swift]<long, LongFloatUShort> f)
    {
        LongFloatUShort r = f(-7);
        Assert.Equal(-7L, r.F0);
        Assert.Equal(-7f, r.F1);
        Assert.Equal(65529, (int)r.F2);
    }

    // The first two arguments have their final values already when the Swift function returns
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReturnBetweenArguments(delegate* unmanaged[Swift]<long, LongFloatUShort> f)
    {
        CheckArguments(Value(0x1111111122222222), Value(0x3333333344444444), f(38017).F2);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ReturnFloatBetweenArguments(delegate* unmanaged[Swift]<long, LongFloatFloat> f)
    {
        CheckArguments(Value(0x1111111122222222), Value(0x3333333344444444), (ushort)f(38017).F2);
    }

    [DllImport("SwiftStructSizes", EntryPoint = "getSavedFramePointerOfCaller")]
    [UnmanagedCallConv(CallConvs = new[] { typeof(CallConvSwift) })]
    static extern nuint GetSavedFramePointerOfCaller(
        double a0, double a1, double a2, double a3, double a4, double a5, double a6, double a7, FourFloats s, long x);

    [Fact]
    public static void TestReturnValues()
    {
        for (int i = 0; i < 50; i++)
        {
            ReturnFloatUShort(&GetFloatUShort);
            ReturnByteFloat(&GetByteFloat);
            ReturnLongFloatUShort(&GetLongFloatUShort);
            ReturnBetweenArguments(&GetLongFloatUShort);
            ReturnFloatBetweenArguments(&GetLongFloatFloat);
        }
    }

    [Fact]
    public static void TestStructOnStack()
    {
        for (int i = 0; i < 50; i++)
        {
            nuint framePointer = GetSavedFramePointerOfCaller(
                1, 2, 3, 4, 5, 6, 7, 8, new FourFloats { F0 = 1, F1 = 2, F2 = 3, F3 = 4 }, -1);
            Assert.NotEqual((nuint)0, framePointer);
            Assert.Equal((nuint)0, framePointer % 16);
        }
    }
}
