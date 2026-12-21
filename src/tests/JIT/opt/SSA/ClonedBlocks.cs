// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class ClonedBlocks
{
    private static int s_observed;

    // Both arms return directly. Even without a join, definitions in the
    // checked arm need distinct names.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Sum(int[] a, int i) => a[i] + a[i + 1] + a[i + 2] + a[i + 3];

    // The stores to x and y are cloned. The trailing statements consume
    // the original names through the new block parameters.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Join(int[] a, int i)
    {
        int x = a[i] + a[i + 1];
        int y = a[i + 2] + a[i + 3];
        s_observed = x;
        return x + y;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Overlap(int[] a, int[] b, int i)
    {
        int x = a[i] + b[i] + a[i + 1] + b[i + 1];
        int y = a[i + 2] + b[i + 2] + a[i + 3] + b[i + 3];
        s_observed = y;
        return x + y;
    }

    // A negative base can still be valid. The checked path must preserve
    // stores that precede an out-of-range access.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Write(int[] a, int i)
    {
        a[i + 1] = 1;
        a[i + 2] = 2;
        a[i + 3] = 3;
        a[i + 4] = 4;
        return a[i + 1] + a[i + 4];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int InTry(int[] a, int i)
    {
        try
        {
            return a[i] + a[i + 1] + a[i + 2] + a[i + 3];
        }
        catch (IndexOutOfRangeException)
        {
            return -1;
        }
    }

    // Range check cloning splits this single-block loop. The offset update
    // moves to the join, but the loop header still reads it on the backedge.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void WriteBytes(uint[] values, byte[] bytes, int offset)
    {
        for (int i = 0; i < values.Length; i++)
        {
            uint value = values[i];
            bytes[offset] = (byte)(value >> 24);
            bytes[offset + 1] = (byte)(value >> 16);
            bytes[offset + 2] = (byte)(value >> 8);
            bytes[offset + 3] = (byte)value;
            offset += 4;
        }
    }

    [Fact]
    public static int TestEntryPoint()
    {
        int[] a = { 1, 2, 3, 4, 5 };
        if (Sum(a, 1) != 14 || Join(a, 0) != 10 || s_observed != 3)
            return 1;
        int[] b = { 10, 20, 30, 40, 50 };
        if (Overlap(a, b, 1) != 154 || s_observed != 99)
            return 2;

        Assert.Throws<IndexOutOfRangeException>(() => Sum(a, int.MaxValue));
        Assert.Throws<IndexOutOfRangeException>(() => Join(a, 2));
        if (s_observed != 99 || InTry(a, 1) != 14 || InTry(a, 2) != -1)
            return 3;

        byte[] bytes = new byte[9];
        WriteBytes(new uint[] { 0x01020304, 0x05060708 }, bytes, 1);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] != i)
                return 6;
        }

        if (Write(a, -1) != 5)
            return 4;
        Assert.Throws<IndexOutOfRangeException>(() => Write(a, 1));
        return a[2] == 1 && a[3] == 2 && a[4] == 3 ? 100 : 5;
    }
}
