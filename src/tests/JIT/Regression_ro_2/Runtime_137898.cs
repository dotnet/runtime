// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Xunit;

namespace Runtime_137898;

public class Runtime_137898
{
    [ConditionalFact(typeof(Avx512F), nameof(Avx512F.IsSupported))]
    public static void TestEntryPoint()
    {
        Vector512<long> a = Vector512.Create(0L, 1, 2, 3, 4, 5, 6, 7);
        Vector512<long> b = Vector512.Create(9L, 9, 9, 9, 4, 5, 6, 7);

        bool test = Test(a, b);
        bool test2 = Test2(a, b);
        bool test3 = Test3(a, b);

        Assert.True(test);
        Assert.True(test2);
        Assert.False(test3);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Test(Vector512<long> a, Vector512<long> b)
    {
        return Vector512.Equals(a, b).GetLower() == Vector256<long>.Zero;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Test2(Vector512<long> a, Vector512<long> b)
    {
        return Vector512.Equals(a, b).GetLower().GetLower() == Vector128<long>.Zero;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool Test3(Vector512<long> a, Vector512<long> b)
    {
        return Vector512.Equals(a, b).GetLower() != Vector256<long>.Zero;
    }
}
