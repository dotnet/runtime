// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// Checks that loop cloning removes MD-array bounds checks from the fast path.
// The fast path is laid out first, so no range check precedes the first element access.
// MdArrayCloning.cs covers correctness.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class MdArrayCloningDisasm
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Sum2D(int[,] a)
    {
        // X64-NOT: jae
        // X64: dword ptr [{{[a-z0-9]+}}+4*{{[a-z0-9]+}}+0x20]
        int sum = 0;
        for (int i = 0; i < a.GetLength(0); i++)
            for (int j = 0; j < a.GetLength(1); j++)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Sum2DBoundedRange(int[,] a)
    {
        // X64-NOT: jae
        // X64: dword ptr [{{[a-z0-9]+}}+4*{{[a-z0-9]+}}+0x20]
        int sum = 0;
        for (int i = a.GetLowerBound(0); i <= a.GetUpperBound(0); i++)
            for (int j = a.GetLowerBound(1); j <= a.GetUpperBound(1); j++)
                sum += a[i, j];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int Sum3D(int[,,] a)
    {
        // X64-NOT: jae
        // X64: dword ptr [{{[a-z0-9]+}}+4*{{[a-z0-9]+}}+0x28]
        int sum = 0;
        for (int i = 0; i < a.GetLength(0); i++)
            for (int j = 0; j < a.GetLength(1); j++)
                for (int k = 0; k < a.GetLength(2); k++)
                    sum += a[i, j, k];
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static int SumRow(int[,] a, int row)
    {
        // X64-NOT: jae
        // X64: dword ptr [{{[a-z0-9]+}}+4*{{[a-z0-9]+}}+0x20]
        int sum = 0;
        for (int j = 0; j < a.GetLength(1); j++)
            sum += a[row, j];
        return sum;
    }

    [Fact]
    public static void TestEntryPoint()
    {
        var a2 = new int[3, 4];
        var a3 = new int[2, 3, 4];
        int expected2 = 0;
        int expected3 = 0;
        int expectedRow = 0;
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 4; j++)
            {
                a2[i, j] = (i * 4) + j;
                expected2 += a2[i, j];
            }
        for (int i = 0; i < 2; i++)
            for (int j = 0; j < 3; j++)
                for (int k = 0; k < 4; k++)
                {
                    a3[i, j, k] = (((i * 3) + j) * 4) + k;
                    expected3 += a3[i, j, k];
                }

        Assert.Equal(expected2, Sum2D(a2));
        Assert.Equal(expected2, Sum2DBoundedRange(a2));
        Assert.Equal(expected3, Sum3D(a3));

        for (int j = 0; j < 4; j++)
            expectedRow += a2[1, j];
        Assert.Equal(expectedRow, SumRow(a2, 1));
    }
}
