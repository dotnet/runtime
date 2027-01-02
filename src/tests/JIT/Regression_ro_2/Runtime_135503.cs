// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public static unsafe class Runtime_135503
{
    [ConditionalTheory(typeof(Sve), nameof(Sve.IsSupported))]
    [InlineData(0x80000000u)]
    [InlineData(uint.MaxValue)]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void TestEntryPoint(uint offset)
    {
        Vector<int> mask = Sve.CreateTrueMaskInt32(SveMaskPattern.VectorCount1);
        Vector<int> data = new Vector<int>(0x12345678);
        Vector<uint> offsets = new Vector<uint>(offset);

        // Bias each base pointer so the large unsigned offset lands on a stack local.
        int intResult = 0;
        Sve.ScatterWithByteOffsets(mask, (int*)((byte*)&intResult - offset), offsets, data);
        Assert.Equal(0x12345678, intResult);

        short shortResult = 0;
        Sve.Scatter16BitNarrowing(mask, (short*)((byte*)&shortResult - (ulong)offset * sizeof(short)), offsets, data);
        Assert.Equal((short)0x5678, shortResult);

        shortResult = 0;
        Sve.Scatter16BitWithByteOffsetsNarrowing(mask, (short*)((byte*)&shortResult - offset), offsets, data);
        Assert.Equal((short)0x5678, shortResult);

        sbyte byteResult = 0;
        Sve.Scatter8BitWithByteOffsetsNarrowing(mask, (sbyte*)&byteResult - offset, offsets, data);
        Assert.Equal((sbyte)0x78, byteResult);

        intResult = 0;
        int signedOffset = unchecked((int)offset);
        Sve.ScatterWithByteOffsets(mask, (int*)((byte*)&intResult - signedOffset), new Vector<int>(signedOffset), data);
        Assert.Equal(0x12345678, intResult);
    }
}
