// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using Xunit;

public class VectorCreateScalar
{
    [Fact]
    public static void TestEntryPoint()
    {
        Check<byte>(255);
        Check<sbyte>(-123);
        Check<short>(-12345);
        Check<ushort>(54321);
        Check<int>(-1234567);
        Check<uint>(3456789012);
        Check<long>(-1234567890123);
        Check<ulong>(12345678901234);
        Check<nint>(-123);
        Check<nuint>(123);
        Check<float>(-1.25f);
        Check<double>(-1.25);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Check<T>(T scalar) where T : struct
    {
        Vector<T> value = Vector.CreateScalar(scalar);
        Assert.Equal(scalar, value[0]);
        for (int i = 1; i < Vector<T>.Count; i++)
        {
            Assert.Equal(default(T), value[i]);
        }

        Assert.Equal(scalar, CreateScalarUnsafe(scalar)[0]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<T> CreateScalarUnsafe<T>(T scalar) where T : struct => Vector.CreateScalarUnsafe(scalar);
}
