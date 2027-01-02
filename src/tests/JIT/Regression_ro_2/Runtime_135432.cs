// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Runtime_135432;

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Threading;
using Xunit;

public class Runtime_135432
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector128<float> GetFloat128(float x) => Vector128.Create(x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector256<float> GetFloat256(float x) => Vector256.Create(x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector512<float> GetFloat512(float x) => Vector512.Create(x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector128<double> GetDouble128(double x) => Vector128.Create(x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector128<long> GetLong128(long lane0, long lane1) => Vector128.Create(lane0, lane1);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector256<long> GetLong256(long lane0, long other) => Vector256.Create(lane0, other, other, other);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector128<int> GetInt128(int x) => Vector128.Create(x);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector128<byte> GetByte128(byte x) => Vector128.Create(x);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<float> Min128FloatInlineRight(float mut)
    {
        Vector128<float> v = GetFloat128(3f);
        return Vector128.Min(
            v,
            Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<float>, float>(ref v), mut) == 3f ? 3f : 3f));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<float> Max128FloatInlineRight(float mut)
    {
        Vector128<float> v = GetFloat128(3f);
        return Vector128.Max(
            v,
            Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<float>, float>(ref v), mut) == 3f ? 3f : 3f));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<float> MinNumber128Float(float mut)
    {
        Vector128<float> v = GetFloat128(3f);
        return Vector128.MinNumber(
            v,
            Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<float>, float>(ref v), mut) == 3f ? 3f : 3f));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<float> MaxNumber128Float(float mut)
    {
        Vector128<float> v = GetFloat128(3f);
        return Vector128.MaxNumber(
            v,
            Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<float>, float>(ref v), mut) == 3f ? 3f : 3f));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<float> MinMagnitude128Float(float mut)
    {
        Vector128<float> v = GetFloat128(3f);
        return Vector128.MinMagnitude(
            v,
            Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<float>, float>(ref v), mut) == 3f ? 3f : 3f));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<float> MaxMagnitude128Float(float mut)
    {
        Vector128<float> v = GetFloat128(3f);
        return Vector128.MaxMagnitude(
            v,
            Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<float>, float>(ref v), mut) == 3f ? 3f : 3f));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector256<float> Min256Float(float mut)
    {
        Vector256<float> v = GetFloat256(3f);
        return Vector256.Min(
            v,
            Vector256.Create(Interlocked.Exchange(ref Unsafe.As<Vector256<float>, float>(ref v), mut) == 3f ? 3f : 3f));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector512<float> Max512Float(float mut)
    {
        Vector512<float> v = GetFloat512(3f);
        return Vector512.Max(
            v,
            Vector512.Create(Interlocked.Exchange(ref Unsafe.As<Vector512<float>, float>(ref v), mut) == 3f ? 3f : 3f));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector128<double> Min128Double(double mut)
    {
        Vector128<double> v = GetDouble128(3.0);
        return Vector128.Min(
            v,
            Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<double>, double>(ref v), mut) == 3.0 ? 3.0 : 3.0));
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static long MulLong128InlineRight()
    {
        Vector128<long> v = GetLong128(3L, 2L);
        return (v * Vector128.Create(
            Interlocked.Exchange(ref Unsafe.As<Vector128<long>, long>(ref v), (1L << 32) | 5L) == 3L ? ((2L << 32) | 3L) : 0L,
            1L)).ToScalar();
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static long MulLong256InlineRight()
    {
        Vector256<long> v = GetLong256(3L, 2L);
        return (v * Vector256.Create(
            Interlocked.Exchange(ref Unsafe.As<Vector256<long>, long>(ref v), (1L << 32) | 5L) == 3L ? ((2L << 32) | 3L) : 0L,
            1L, 1L, 1L)).ToScalar();
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int IntMinMagnitudeInlineRight()
    {
        Vector128<int> v = GetInt128(3);
        return Vector128.MinMagnitude(
            v,
            Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<int>, int>(ref v), 1) == 3 ? 3 : 3)).ToScalar();
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int IntDivInlineRight()
    {
        Vector128<int> v = GetInt128(10);
        return (v / Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<int>, int>(ref v), 99) == 10 ? 2 : 1)).ToScalar();
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static byte ByteMulInlineRight()
    {
        Vector128<byte> v = GetByte128(3);
        return (v * Vector128.Create(Interlocked.Exchange(ref Unsafe.As<Vector128<byte>, int>(ref v), 99) != 0 ? (byte)4 : (byte)4)).ToScalar();
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(42f)]
    [InlineData(-42f)]
    public static void FloatMinMaxPreservesLeftOperand(float mut)
    {
        Assert.Equal(3f, Min128FloatInlineRight(mut).ToScalar());
        Assert.Equal(3f, Max128FloatInlineRight(mut).ToScalar());
        Assert.Equal(3f, MinNumber128Float(mut).ToScalar());
        Assert.Equal(3f, MaxNumber128Float(mut).ToScalar());
        Assert.Equal(3f, MinMagnitude128Float(mut).ToScalar());
        Assert.Equal(3f, MaxMagnitude128Float(mut).ToScalar());
        Assert.Equal(3f, Min256Float(mut).ToScalar());
        Assert.Equal(3f, Max512Float(mut).ToScalar());
        Assert.Equal(3.0, Min128Double(mut).ToScalar());
    }

    [Fact]
    public static void SimdArithmeticPreservesLeftOperand()
    {
        Assert.Equal(25_769_803_785L, MulLong128InlineRight());
        Assert.Equal(25_769_803_785L, MulLong256InlineRight());
        Assert.Equal(3, IntMinMagnitudeInlineRight());
        Assert.Equal(5, IntDivInlineRight());
        Assert.Equal((byte)12, ByteMulInlineRight());
    }
}
