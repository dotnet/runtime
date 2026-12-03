// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Runtime_135395;

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using Xunit;

public class Runtime_135395
{
    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal(779470980, Test(1, 2, 10));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int H(int s) => ~BinaryPrimitives.ReverseEndianness(s);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int H4(int s) => H(H(H(H(s))));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int H16(int s) => H4(H4(H4(H4(s))));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int H64(int s) => H16(H16(H16(H16(s))));

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int Test(int s, int b, int n)
    {
        // 127 inlined H() calls = 254 rev/mvn instructions in front of the loop
        s = H(H(H(H4(H4(H4(H16(H16(H16(H64(s))))))))));
        do
        {
            s = s * 31 + b;
            b ^= s >> 3;
        } while (--n > 0);

        return s;
    }
}
