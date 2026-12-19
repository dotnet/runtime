// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

// Swift struct parameters passed in a single stack segment that does not
// cover the whole struct. Both sides of each call are managed, so no Swift
// library is needed.
[PlatformSpecific(TestPlatforms.AnyApple)]
public unsafe class SwiftStructAbiEdgeCasesTests
{
    [StructLayout(LayoutKind.Sequential, Size = 16)]
    private struct TailPaddedFloat
    {
        public float Value;
    }

    [StructLayout(LayoutKind.Sequential, Size = 8)]
    private struct PackedTailPaddedFloat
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
    private static void ClearPackedTailPaddedFloat(ref PackedTailPaddedFloat value) => value = default;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClearLeadingEmptyDouble(ref LeadingEmptyDouble value) => value = default;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClearLeadingEmptyDoubleAfterStackArgument(ref LeadingEmptyDoubleAfterStackArgument value) => value = default;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double ReadDouble(ref double value) => value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float ReadFloat(ref float value) => value;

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

    // On Apple arm64 the 4-byte stack segment of value is packed, so next lives
    // in the struct's tail padding at the same 8-byte stack slot.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReversePInvokeOverwritePackedTailPaddedFloat(
        double d0, double d1, double d2, double d3, double d4, double d5, double d6, double d7,
        PackedTailPaddedFloat value, float next)
    {
        int incoming = (int)value.Value;
        value = new PackedTailPaddedFloat { Value = 10.0f };
        ClearPackedTailPaddedFloat(ref value);
        return incoming + (int)value.Value + (int)ReadFloat(ref next) + (int)(d0 + d1 + d2 + d3 + d4 + d5 + d6 + d7);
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

    // The segment offset (16) is larger than the incoming stack offset of value (8),
    // so homing the struct in the caller's area would start below that area.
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
    public static void TestReversePInvokeSingleStackSegmentPackedTailPadding()
    {
        delegate* unmanaged[Swift]<double, double, double, double, double, double, double, double, PackedTailPaddedFloat, float, int> callback =
            &ReversePInvokeOverwritePackedTailPaddedFloat;
        Assert.Equal(833, callback(1, 2, 3, 4, 5, 6, 7, 8, new PackedTailPaddedFloat { Value = 20.0f }, 777.0f));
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
}
