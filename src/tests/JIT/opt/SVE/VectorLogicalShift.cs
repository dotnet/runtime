// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Xunit;

public class VectorLogicalShift
{
    [Fact]
    public static void TestEntryPoint()
    {
        foreach (int count in new[] { -1, 0, 1, 7, 8, 15, 16, 31, 32, 63, 64 })
        {
            Check(Shift(new Vector<sbyte>(-1), count), (sbyte)(255 >> (count & 7)));
            Check(Shift(new Vector<short>(-1), count), (short)(65535 >> (count & 15)));
            Check(Shift(new Vector<int>(-1), count), -1 >>> count);
            Check(Shift(new Vector<long>(-1), count), -1L >>> count);
            Check(Vector.AsVectorInt32(Shift(new Vector<float>(BitConverter.Int32BitsToSingle(-1)), count)),
                -1 >>> count);
            Check(Vector.AsVectorInt64(Shift(new Vector<double>(BitConverter.Int64BitsToDouble(-1)), count)),
                -1L >>> count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<T> Shift<T>(Vector<T> value, int count) where T : struct => value >>> count;

    private static void Check<T>(Vector<T> value, T expected) where T : struct
    {
        for (int i = 0; i < Vector<T>.Count; i++)
        {
            Assert.Equal(expected, value[i]);
        }
    }
}
