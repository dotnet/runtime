// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

public class ClonedUses
{
    // Unrolling a copy or fill duplicates the destination, and for Fill
    // also the value. Each store needs its own SSA uses.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Copy(ref byte destination) =>
        "abcdefghijklmno"u8.CopyTo(MemoryMarshal.CreateSpan(ref destination, 15));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Fill(ref int destination, int value) =>
        MemoryMarshal.CreateSpan(ref destination, 5).Fill(value);

    // Once the cast folds to null, the array and index are needed for
    // both the bounds check and the address of the store.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Store(object[] array, int index, object value)
    {
        if (value == null)
            array[index] = (string)value;
    }

    // After CSE and bounds check removal, remorphing can turn the
    // multiply into an addition with two uses of the same CSE temp.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double Twice(double[] a)
    {
        if (a.Length < 2)
            return 0;

        return a[0] + a[1] + a[0] * 2.0;
    }

    [Fact]
    public static int TestEntryPoint()
    {
        byte[] bytes = new byte[16];
        Copy(ref bytes[0]);
        for (int i = 0; i < 15; i++)
        {
            if (bytes[i] != 'a' + i)
                return 1;
        }
        if (bytes[15] != 0)
            return 2;

        int[] values = new int[6];
        Fill(ref values[0], 42);
        for (int i = 0; i < 5; i++)
        {
            if (values[i] != 42)
                return 3;
        }
        if (values[5] != 0)
            return 4;

        object[] objects = { new object() };
        Store(objects, 0, null);
        if (objects[0] != null)
            return 5;

        return Twice(new[] { 2.0, 3.0 }) == 9.0 ? 100 : 6;
    }
}
