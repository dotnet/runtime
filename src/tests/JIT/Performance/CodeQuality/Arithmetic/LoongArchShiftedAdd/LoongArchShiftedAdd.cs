// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Xunit;

public class LoongArchShiftedAdd
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddShift1Int32(int baseValue, int index)
    {
        return unchecked(baseValue + (index << 1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddShift2Int32(int baseValue, int index)
    {
        return unchecked(baseValue + (index << 2));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddShift3Int32(int baseValue, int index)
    {
        return unchecked(baseValue + (index << 3));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddMultiply2Int32(int baseValue, int index)
    {
        return unchecked(baseValue + (index * 2));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddMultiply4Int32(int baseValue, int index)
    {
        return unchecked(baseValue + (index * 4));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddMultiply8Int32(int baseValue, int index)
    {
        return unchecked(baseValue + (index * 8));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddShift5Int32(int baseValue, int index)
    {
        return unchecked(baseValue + (index << 5));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddMultiply32Int32(int baseValue, int index)
    {
        return unchecked(baseValue + (index * 32));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long AddShiftedInt32ToInt64(long baseValue, int index)
    {
        return unchecked(baseValue + (long)(index << 3));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long AddShift1(long baseValue, long index)
    {
        return unchecked(baseValue + (index << 1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long AddShift2(long baseValue, long index)
    {
        return unchecked(baseValue + (index << 2));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long AddShift3(long baseValue, long index)
    {
        return unchecked(baseValue + (index << 3));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long AddMultiply2(long baseValue, long index)
    {
        return unchecked(baseValue + (index * 2));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long AddMultiply4(long baseValue, long index)
    {
        return unchecked(baseValue + (index * 4));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long AddMultiply8(long baseValue, long index)
    {
        return unchecked(baseValue + (index * 8));
    }

    [Fact]
    public static int TestEntryPoint()
    {
        int[] intValues =
        {
            int.MinValue, int.MinValue + 1, -1000000, -9, -1, 0, 1, 9, 1000000, int.MaxValue - 1, int.MaxValue
        };

        foreach (int baseValue in intValues)
        {
            foreach (int index in intValues)
            {
                if (AddShift1Int32(baseValue, index) != unchecked(baseValue + (index << 1)) ||
                    AddShift2Int32(baseValue, index) != unchecked(baseValue + (index << 2)) ||
                    AddShift3Int32(baseValue, index) != unchecked(baseValue + (index << 3)) ||
                    AddMultiply2Int32(baseValue, index) != unchecked(baseValue + (index * 2)) ||
                    AddMultiply4Int32(baseValue, index) != unchecked(baseValue + (index * 4)) ||
                    AddMultiply8Int32(baseValue, index) != unchecked(baseValue + (index * 8)) ||
                    AddShift5Int32(baseValue, index) != unchecked(baseValue + (index << 5)) ||
                    AddMultiply32Int32(baseValue, index) != unchecked(baseValue + (index * 32)))
                {
                    return -1;
                }
            }
        }

        long[] values =
        {
            long.MinValue, long.MinValue + 1, -1000000, -9, -1, 0, 1, 9, 1000000, long.MaxValue - 1, long.MaxValue
        };

        foreach (long baseValue in values)
        {
            foreach (long index in values)
            {
                foreach (int intIndex in intValues)
                {
                    if (AddShiftedInt32ToInt64(baseValue, intIndex) != unchecked(baseValue + (long)(intIndex << 3)))
                    {
                        return -1;
                    }
                }

                if (AddShift1(baseValue, index) != unchecked(baseValue + (index << 1)) ||
                    AddShift2(baseValue, index) != unchecked(baseValue + (index << 2)) ||
                    AddShift3(baseValue, index) != unchecked(baseValue + (index << 3)) ||
                    AddMultiply2(baseValue, index) != unchecked(baseValue + (index * 2)) ||
                    AddMultiply4(baseValue, index) != unchecked(baseValue + (index * 4)) ||
                    AddMultiply8(baseValue, index) != unchecked(baseValue + (index * 8)))
                {
                    return -1;
                }
            }
        }

        return 100;
    }
}
