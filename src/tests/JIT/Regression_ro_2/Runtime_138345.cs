// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Xunit;

namespace Runtime_138345;

public class Runtime_138345
{
    [ConditionalFact(typeof(Avx512F), nameof(Avx512F.IsSupported))]
    public static void TestEntryPoint()
    {
        Vector128<int> narrow = TestNarrow(
            Vector256.Create(1, 2, 3, 4, 5, 6, 7, 8),
            Vector256.Create(-1),
            Vector128.Create(0, 1, 0, 1),
            Vector128<int>.Zero,
            Vector128.Create(-1));

        Vector256<long> wide = TestWide(
            Vector128.Create(1, 2, 3, 4),
            Vector128.Create(10),
            Vector256.Create(0L, 1, 1, 1),
            Vector256<long>.Zero,
            Vector256.Create(-1L));

        Vector512<long> extracted = TestExtractAndWiden(
            Vector512.Create(Vector256<int>.Zero, Vector256.Create(1, 2, 3, 4, 5, 6, 7, 8)),
            Vector512.Create(0L, 1, 1, 1, 1, 1, 1, 1),
            Vector512<long>.Zero,
            Vector512.Create(-1L));

        Assert.Equal(Vector128.Create(1, -1, 3, -1), narrow);
        Assert.Equal(Vector256.Create(51539607563L, -1, -1, -1), wide);
        Assert.Equal(Vector512.Create(0x00000002_00000001L, -1, -1, -1, -1, -1, -1, -1), extracted);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<int> TestNarrow(
        Vector256<int> x, Vector256<int> y, Vector128<int> a, Vector128<int> b, Vector128<int> fallback)
    {
        return Vector128.ConditionalSelect(Vector128.Equals(a, b), (x & y).GetLower(), fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector256<long> TestWide(
        Vector128<int> x, Vector128<int> y, Vector256<long> a, Vector256<long> b, Vector256<long> fallback)
    {
        return Vector256.ConditionalSelect(Vector256.Equals(a, b), (x + y).ToVector256Unsafe().AsInt64(), fallback);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector512<long> TestExtractAndWiden(
        Vector512<int> x, Vector512<long> a, Vector512<long> b, Vector512<long> fallback)
    {
        return Vector512.ConditionalSelect(Vector512.Equals(a, b), x.GetUpper().ToVector512Unsafe().AsInt64(), fallback);
    }
}
