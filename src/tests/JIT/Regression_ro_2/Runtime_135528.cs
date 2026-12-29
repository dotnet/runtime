// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public class Runtime_135528
{
    [ConditionalFact(typeof(AdvSimd.Arm64), nameof(AdvSimd.Arm64.IsSupported))]
    public static void TestEntryPoint()
    {
        Vector128<byte> a = Sequence(0x10);
        Vector128<byte> b = Sequence(0x20);
        Vector128<byte> c = Sequence(0x30);
        Vector128<byte> d = Sequence(0x40);
        Vector128<byte> indices = Vector128.Create((byte)0, 15, 16, 31, 32, 47, 48, 63, 64, 255, 7, 23, 39, 55, 1, 200);

        Assert.Equal(Expected(a, indices, a, b), LookupTwoFirst(a, b, indices));
        Assert.Equal(Expected(b, indices, a, b), LookupTwoSecond(a, b, indices));
        Assert.Equal(Expected(c, indices, a, b, c), LookupThreeLast(a, b, c, indices));
        Assert.Equal(Expected(a, indices, a, b, c, d), LookupFourFirst(a, b, c, d, indices));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<byte> LookupTwoFirst(Vector128<byte> a, Vector128<byte> b, Vector128<byte> indices) =>
        AdvSimd.Arm64.VectorTableLookupExtension(a, (a, b), indices);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<byte> LookupTwoSecond(Vector128<byte> a, Vector128<byte> b, Vector128<byte> indices) =>
        AdvSimd.Arm64.VectorTableLookupExtension(b, (a, b), indices);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<byte> LookupThreeLast(Vector128<byte> a, Vector128<byte> b, Vector128<byte> c, Vector128<byte> indices) =>
        AdvSimd.Arm64.VectorTableLookupExtension(c, (a, b, c), indices);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<byte> LookupFourFirst(Vector128<byte> a, Vector128<byte> b, Vector128<byte> c, Vector128<byte> d, Vector128<byte> indices) =>
        AdvSimd.Arm64.VectorTableLookupExtension(a, (a, b, c, d), indices);

    private static Vector128<byte> Sequence(byte start) => Vector128.Create(start) + Vector128<byte>.Indices;

    private static Vector128<byte> Expected(Vector128<byte> defaults, Vector128<byte> indices, params Vector128<byte>[] table)
    {
        Vector128<byte> result = defaults;

        for (int i = 0; i < Vector128<byte>.Count; i++)
        {
            int index = indices[i];

            if (index < table.Length * Vector128<byte>.Count)
            {
                result = result.WithElement(i, table[index / Vector128<byte>.Count][index % Vector128<byte>.Count]);
            }
        }

        return result;
    }
}
