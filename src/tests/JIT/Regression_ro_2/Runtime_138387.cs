// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public class Runtime_138387
{
    [ConditionalFact(typeof(AdvSimd), nameof(AdvSimd.IsSupported))]
    public static void TestEntryPoint()
    {
        foreach (byte c in new byte[] { 9, 128, 255 })
        {
            Assert.Equal((byte)0, ShiftLeft(Vector64.Create((byte)2), c).GetElement(0));
            Assert.Equal((byte)0, ShiftRight(Vector64.Create((byte)2), c).GetElement(0));
            Assert.Equal((sbyte)-1, ShiftRightArith(Vector64.Create((sbyte)-2), c).GetElement(0));
        }

        Assert.Equal((byte)0, AdvSimd.ShiftLeftLogical(Vector64.Create((byte)2), 255).GetElement(0));
        Assert.Equal((byte)0, AdvSimd.ShiftRightLogical(Vector64.Create((byte)2), 255).GetElement(0));
        Assert.Equal((sbyte)-1, AdvSimd.ShiftRightArithmetic(Vector64.Create((sbyte)-2), 255).GetElement(0));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector64<byte> ShiftLeft(Vector64<byte> v, byte c) => AdvSimd.ShiftLeftLogical(v, c);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector64<byte> ShiftRight(Vector64<byte> v, byte c) => AdvSimd.ShiftRightLogical(v, c);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector64<sbyte> ShiftRightArith(Vector64<sbyte> v, byte c) => AdvSimd.ShiftRightArithmetic(v, c);
}
