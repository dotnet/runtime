// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Xunit;

public static class Runtime_137346
{
    private const ulong ExpectedVecLo = 0x0123456789ABCDEFUL;
    private const ulong ExpectedVecHi = 0xFEDCBA9876543210UL;
    private const double ExpectedDouble = 3.141592653589793;
    private const float ExpectedFloat = 1.2345679f;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector128<ulong> LoadVector128() => Vector128.Create(ExpectedVecLo, ExpectedVecHi);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector64<ulong> LoadVector64() => Vector64.Create(ExpectedVecLo);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double LoadDouble() => ExpectedDouble;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float LoadFloat() => ExpectedFloat;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double SwitchAndConstants(int x)
    {
        double result = LoadDouble();
        switch (x)
        {
            case 1:
                result += 1.0;
                break;
            case 2:
                result += 2.0;
                break;
            case 3:
                result += 3.0;
                break;
            case 4:
                result += 4.0;
                break;
            case 5:
                result += 5.0;
                break;
            default:
                result += 10.0;
                break;
        }

        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double CatchReturn(bool shouldThrow)
    {
        try
        {
            if (shouldThrow)
            {
                throw new InvalidOperationException();
            }

            return 1.0;
        }
        catch (InvalidOperationException)
        {
            return ExpectedDouble;
        }
    }

    [Fact]
    public static void ConstantLoads()
    {
        Vector128<ulong> v128 = LoadVector128();
        Assert.Equal(ExpectedVecLo, v128.GetElement(0));
        Assert.Equal(ExpectedVecHi, v128.GetElement(1));

        Vector64<ulong> v64 = LoadVector64();
        Assert.Equal(ExpectedVecLo, v64.GetElement(0));

        Assert.Equal(ExpectedDouble, LoadDouble());
        Assert.Equal(ExpectedFloat, LoadFloat());
    }

    [Theory]
    [InlineData(0, ExpectedDouble + 10.0)]
    [InlineData(1, ExpectedDouble + 1.0)]
    [InlineData(3, ExpectedDouble + 3.0)]
    [InlineData(5, ExpectedDouble + 5.0)]
    public static void JumpTableSwitch(int x, double expected)
    {
        Assert.Equal(expected, SwitchAndConstants(x));
    }

    [Theory]
    [InlineData(false, 1.0)]
    [InlineData(true, ExpectedDouble)]
    public static void CatchReturnLabel(bool shouldThrow, double expected)
    {
        Assert.Equal(expected, CatchReturn(shouldThrow));
    }
}
