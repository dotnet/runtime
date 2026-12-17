// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Swift;
using Xunit;

// Swift struct layouts whose lowering does not line up with the managed
// fields. Both sides of each call are managed, so no Swift library is needed.
[PlatformSpecific(TestPlatforms.AnyApple)]
public unsafe class SwiftStructAbiEdgeCasesTests
{
    private struct Vector2AndTwoInts
    {
        // Swift lowering sees two scalar floats; JIT promotion sees one SIMD field.
        public Vector2 Vector;
        public int A;
        public int B;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TouchVector2AndTwoInts(Vector2AndTwoInts* value) { }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector2AndTwoInts ReturnVector2AndTwoInts()
    {
        Vector2AndTwoInts value = new() { Vector = new Vector2(1.5f, 2.5f), A = 0x11223344, B = 0x55667788 };
        TouchVector2AndTwoInts(&value);
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void CheckVector2AndTwoInts(delegate* unmanaged[Swift]<Vector2AndTwoInts> callback)
    {
        Vector2AndTwoInts value = callback();
        Assert.Equal(1.5f, value.Vector.X);
        Assert.Equal(2.5f, value.Vector.Y);
        Assert.Equal(0x11223344, value.A);
        Assert.Equal(0x55667788, value.B);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckVector2AndTwoIntsDefault(delegate* unmanaged[Swift]<Vector2AndTwoInts> callback)
    {
        Vector2AndTwoInts value = callback();
        Assert.Equal(1.5f, value.Vector.X);
        Assert.Equal(2.5f, value.Vector.Y);
        Assert.Equal(0x11223344, value.A);
        Assert.Equal(0x55667788, value.B);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TestReturnVector2AndTwoInts(bool optimized)
    {
        if (optimized)
            CheckVector2AndTwoInts(&ReturnVector2AndTwoInts);
        else
            CheckVector2AndTwoIntsDefault(&ReturnVector2AndTwoInts);
    }

    [StructLayout(LayoutKind.Sequential, Size = 16)]
    private struct TailPaddedFloat
    {
        public float Value;
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct LeadingEmptyDouble
    {
        [FieldOffset(8)]
        public double Value;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct LeadingEmptyDoubleAfterStackArgument
    {
        [FieldOffset(16)]
        public double Value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClearTailPaddedFloat(ref TailPaddedFloat value) => value = default;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClearLeadingEmptyDouble(ref LeadingEmptyDouble value) => value = default;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClearLeadingEmptyDoubleAfterStackArgument(ref LeadingEmptyDoubleAfterStackArgument value) => value = default;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double ReadDouble(ref double value) => value;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReversePInvokeOverwriteTailPaddedFloat(
        double d0, double d1, double d2, double d3, double d4, double d5, double d6, double d7,
        TailPaddedFloat value, double next)
    {
        int incoming = (int)value.Value;
        value = new TailPaddedFloat { Value = 10.0f };
        ClearTailPaddedFloat(ref value);
        return incoming + (int)value.Value + (int)ReadDouble(ref next) + (int)(d0 + d1 + d2 + d3 + d4 + d5 + d6 + d7);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReversePInvokeOverwriteLeadingEmptyDouble(
        double d0, double d1, double d2, double d3, double d4, double d5, double d6, double d7,
        double previous, LeadingEmptyDouble value, double next)
    {
        if (value.Value != 125.0)
            return -1;

        ClearLeadingEmptyDouble(ref value);
        return (long)(d0 + d1 + d2 + d3 + d4 + d5 + d6 + d7) + (long)ReadDouble(ref previous) +
            (long)value.Value + (long)next;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReversePInvokeOverwriteLeadingEmptyDoubleAfterStackArgument(
        double d0, double d1, double d2, double d3, double d4, double d5, double d6, double d7,
        double previous, LeadingEmptyDoubleAfterStackArgument value, double next)
    {
        if (value.Value != 125.0)
            return -1;

        ClearLeadingEmptyDoubleAfterStackArgument(ref value);
        return (long)(d0 + d1 + d2 + d3 + d4 + d5 + d6 + d7) + (long)ReadDouble(ref previous) +
            (long)value.Value + (long)ReadDouble(ref next);
    }

    [Fact]
    public static void TestReversePInvokeSingleStackSegmentTailPadding()
    {
        delegate* unmanaged[Swift]<double, double, double, double, double, double, double, double, TailPaddedFloat, double, int> callback =
            &ReversePInvokeOverwriteTailPaddedFloat;
        Assert.Equal(833, callback(1, 2, 3, 4, 5, 6, 7, 8, new TailPaddedFloat { Value = 20.0f }, 777.0));
    }

    [Fact]
    public static void TestReversePInvokeSingleStackSegmentLeadingEmpty()
    {
        delegate* unmanaged[Swift]<double, double, double, double, double, double, double, double, double, LeadingEmptyDouble, double, long> callback =
            &ReversePInvokeOverwriteLeadingEmptyDouble;
        Assert.Equal(1813, callback(1, 2, 3, 4, 5, 6, 7, 8, 777.0, new LeadingEmptyDouble { Value = 125.0 }, 1000.0));
    }

    [Fact]
    public static void TestReversePInvokeSingleStackSegmentLeadingEmptyAfterStackArgument()
    {
        delegate* unmanaged[Swift]<double, double, double, double, double, double, double, double, double,
            LeadingEmptyDoubleAfterStackArgument, double, long> callback = &ReversePInvokeOverwriteLeadingEmptyDoubleAfterStackArgument;
        Assert.Equal(1813, callback(1, 2, 3, 4, 5, 6, 7, 8, 777.0, new LeadingEmptyDoubleAfterStackArgument { Value = 125.0 }, 1000.0));
    }

    // Swift lowers this as (float @0, int8 @4, int32 @8): the padding after
    // B separates the last two elements, so the offset of each lowered element
    // is not the sum of the sizes of the elements before it.
    private struct FloatByteInt
    {
        public float F;
        public byte B;
        public int I;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static FloatByteInt ReturnFloatByteInt(float f, byte b, int i)
    {
        FloatByteInt value;
        value.F = f;
        value.B = b;
        value.I = i;
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void CheckFloatByteInt(delegate* unmanaged[Swift]<float, byte, int, FloatByteInt> callback)
    {
        FloatByteInt value = callback(1.5f, 0xAB, 0x12345678);
        Assert.Equal(1.5f, value.F);
        Assert.Equal(0xAB, value.B);
        Assert.Equal(0x12345678, value.I);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CheckFloatByteIntDefault(delegate* unmanaged[Swift]<float, byte, int, FloatByteInt> callback)
    {
        FloatByteInt value = callback(1.5f, 0xAB, 0x12345678);
        Assert.Equal(1.5f, value.F);
        Assert.Equal(0xAB, value.B);
        Assert.Equal(0x12345678, value.I);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void TestReturnFloatByteInt(bool optimized)
    {
        if (optimized)
            CheckFloatByteInt(&ReturnFloatByteInt);
        else
            CheckFloatByteIntDefault(&ReturnFloatByteInt);
    }
}
