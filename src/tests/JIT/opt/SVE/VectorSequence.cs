// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using Xunit;

public class VectorSequence
{
    [Fact]
    public static void TestEntryPoint()
    {
        Check<byte>(250, 3);
        Check<sbyte>(-120, -3);
        Check<short>(32760, 7);
        Check<ushort>(65530, 7);
        Check<int>(int.MaxValue - 2, 3);
        Check<uint>(uint.MaxValue - 2, 3);
        Check<long>(long.MinValue + 2, -3);
        Check<ulong>(ulong.MaxValue - 2, 3);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Check<T>(T start, T step) where T : struct, IBinaryInteger<T>
    {
        Vector<T> value = Vector.CreateSequence(start, step);
        T expected = start;
        for (int i = 0; i < Vector<T>.Count; i++)
        {
            Assert.Equal(expected, value[i]);
            expected = unchecked(expected + step);
        }
    }
}
