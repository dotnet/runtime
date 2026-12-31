// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

public static unsafe class Runtime_135388
{
    private const int MaxNonOverflowOffset = int.MaxValue - 8; // 0x7FFFFFF7
    private const int FirstOverflowOffset = int.MaxValue - 7;  // 0x7FFFFFF8
    private const int ReproOffset = 0x7FFFFFFC;
    private const int MaxInt32Offset = int.MaxValue;           // 0x7FFFFFFF

    [Fact]
    public static int TestEntryPoint()
    {
        if (!Environment.Is64BitProcess)
        {
            return 100;
        }

        byte* storage = (byte*)NativeMemory.AllocZeroed(64);
        try
        {
            Vector3 expected = new Vector3(1.0f, 2.0f, 3.0f);

            // Offset 0x7FFFFFF7: offset + 8 == INT32_MAX (valid disp32 boundary)
            StoreAtMaxNonOverflowOffset(storage - MaxNonOverflowOffset, expected);
            if (LoadAtMaxNonOverflowOffset(storage - MaxNonOverflowOffset) != expected)
            {
                return 1;
            }
            StoreZeroAtMaxNonOverflowOffset(storage - MaxNonOverflowOffset);
            if (LoadAtMaxNonOverflowOffset(storage - MaxNonOverflowOffset) != Vector3.Zero)
            {
                return 2;
            }

            // Offset 0x7FFFFFF8: first offset where offset + 8 overflows signed int32
            StoreAtFirstOverflowOffset(storage - FirstOverflowOffset, expected);
            if (LoadAtFirstOverflowOffset(storage - FirstOverflowOffset) != expected)
            {
                return 3;
            }
            StoreZeroAtFirstOverflowOffset(storage - FirstOverflowOffset);
            if (LoadAtFirstOverflowOffset(storage - FirstOverflowOffset) != Vector3.Zero)
            {
                return 4;
            }

            // Offset 0x7FFFFFFC: exact offset from issue #135388
            StoreAtReproOffset(storage - ReproOffset, expected);
            if (LoadAtReproOffset(storage - ReproOffset) != expected)
            {
                return 5;
            }
            StoreZeroAtReproOffset(storage - ReproOffset);
            if (LoadAtReproOffset(storage - ReproOffset) != Vector3.Zero)
            {
                return 6;
            }

            // Offset 0x7FFFFFFF: maximum positive signed int32 offset
            StoreAtMaxInt32Offset(storage - MaxInt32Offset, expected);
            if (LoadAtMaxInt32Offset(storage - MaxInt32Offset) != expected)
            {
                return 7;
            }
            StoreZeroAtMaxInt32Offset(storage - MaxInt32Offset);
            if (LoadAtMaxInt32Offset(storage - MaxInt32Offset) != Vector3.Zero)
            {
                return 8;
            }

            return 100;
        }
        finally
        {
            NativeMemory.Free(storage);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector3 LoadAtMaxNonOverflowOffset(byte* basePtr) => *(Vector3*)(basePtr + MaxNonOverflowOffset);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void StoreAtMaxNonOverflowOffset(byte* basePtr, Vector3 value) => *(Vector3*)(basePtr + MaxNonOverflowOffset) = value;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void StoreZeroAtMaxNonOverflowOffset(byte* basePtr) => *(Vector3*)(basePtr + MaxNonOverflowOffset) = Vector3.Zero;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector3 LoadAtFirstOverflowOffset(byte* basePtr) => *(Vector3*)(basePtr + FirstOverflowOffset);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void StoreAtFirstOverflowOffset(byte* basePtr, Vector3 value) => *(Vector3*)(basePtr + FirstOverflowOffset) = value;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void StoreZeroAtFirstOverflowOffset(byte* basePtr) => *(Vector3*)(basePtr + FirstOverflowOffset) = Vector3.Zero;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector3 LoadAtReproOffset(byte* basePtr) => *(Vector3*)(basePtr + ReproOffset);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void StoreAtReproOffset(byte* basePtr, Vector3 value) => *(Vector3*)(basePtr + ReproOffset) = value;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void StoreZeroAtReproOffset(byte* basePtr) => *(Vector3*)(basePtr + ReproOffset) = Vector3.Zero;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static Vector3 LoadAtMaxInt32Offset(byte* basePtr) => *(Vector3*)(basePtr + MaxInt32Offset);

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void StoreAtMaxInt32Offset(byte* basePtr, Vector3 value) => *(Vector3*)(basePtr + MaxInt32Offset) = value;

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static void StoreZeroAtMaxInt32Offset(byte* basePtr) => *(Vector3*)(basePtr + MaxInt32Offset) = Vector3.Zero;
}
