// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using Xunit;

public class ExtendedIndices
{
    [Fact]
    public static void CheckedByteIndex()
    {
        byte[] data = { 11, 22 };
        Assert.Equal((byte)22, ReadChecked(ref data[0], 1));
        Assert.Throws<System.OverflowException>(() => ReadChecked(ref data[1], -1));
        Assert.Throws<System.OverflowException>(() => WriteChecked(ref data[1], -1));
        Assert.Equal((byte)11, data[0]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static byte ReadChecked(ref byte start, int index) => Unsafe.Add(ref start, checked((nuint)index));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteChecked(ref byte start, int index) => Unsafe.Add(ref start, checked((nuint)index)) = 42;

    [Fact]
    public static void UnscaledIndices()
    {
        int[] words = { 7, 11, 13, 17, 19, 23 };
        for (int i = -1; i <= 1; i++)
        {
            int sum = words[1 + i] + words[4 + i];
            Assert.Equal(sum, ReadAtByteOffset(ref words[1], ref words[4], i * sizeof(int)));
        }

        long[] longs = { 3, 5, 7 };
        WriteAtByteOffset(ref longs[0], sizeof(long), 42);
        Assert.Equal(42L, longs[1]);

        Assert.Throws<System.OverflowException>(() => ReadCheckedOffset(ref words[1], -sizeof(int)));
        Assert.Throws<System.OverflowException>(() => WriteCheckedOffset(ref longs[1], -sizeof(long)));
        Assert.Equal(3L, longs[0]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadAtByteOffset(ref int p, ref int q, int offset)
    {
        // ARM64: ldr {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW]
        // ARM64: ldr {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW]
        return Unsafe.AddByteOffset(ref p, (nint)offset) + Unsafe.AddByteOffset(ref q, (nint)offset);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteAtByteOffset(ref long p, uint offset, long value)
    {
        // ARM64: str {{x[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW]
        Unsafe.AddByteOffset(ref p, (nuint)offset) = value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ReadCheckedOffset(ref int p, int offset) => Unsafe.AddByteOffset(ref p, checked((nuint)offset));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteCheckedOffset(ref long p, int offset) => Unsafe.AddByteOffset(ref p, checked((nuint)offset)) = 42;

    [Fact]
    public static void VectorByteOffsets()
    {
        byte[] left = new byte[64];
        byte[] right = new byte[64];
        for (int i = 0; i < left.Length; i++)
        {
            left[i] = (byte)i;
            right[i] = (byte)(i + 1);
        }

        byte[] expected = (byte[])left.Clone();
        for (int i = 17; i < 17 + Vector128<byte>.Count; i++)
        {
            expected[i] ^= right[i];
        }
        XorVector128(ref left[0], ref right[0], 17);
        Assert.Equal(expected, left);

        Array.Copy(expected, 0, expected, 48, Vector64<byte>.Count);
        CopyVector64(ref left[16], -16, 32);
        Assert.Equal(expected, left);

        Assert.Throws<OverflowException>(() => ReadCheckedVector(ref left[16], -1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void XorVector128(ref byte left, ref byte right, uint offset)
    {
        // BitArray uses the same byte offset for both loads and the store.
        // ARM64: ldr {{q[0-9]+}}, [{{x[0-9]+}}, [[IDX:w[0-9]+]], UXTW]
        // ARM64: ldr {{q[0-9]+}}, [{{x[0-9]+}}, [[IDX]], UXTW]
        // ARM64: str {{q[0-9]+}}, [{{x[0-9]+}}, [[IDX]], UXTW]
        var result = Vector128.LoadUnsafe(ref left, offset) ^ Vector128.LoadUnsafe(ref right, offset);
        result.StoreUnsafe(ref left, offset);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyVector64(ref byte start, int source, uint destination)
    {
        // ARM64: ldr {{d[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW]
        // ARM64: str {{d[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW]
        Vector64.LoadUnsafe(ref start, (nuint)(nint)source).StoreUnsafe(ref start, destination);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector128<byte> ReadCheckedVector(ref byte start, int offset)
        => Vector128.LoadUnsafe(ref start, checked((nuint)offset));

    [Fact]
    public static void VectorIndices()
    {
        Vector64<byte>[] small = { Vector64.Create((byte)42), default, default };
        CopyVector64ByIndex(ref small[1], -1, 1);
        Assert.Equal(small[0], small[2]);

        Vector128<byte>[] large = { Vector128.Create((byte)43), default, default };
        CopyVector128ByIndex(ref large[1], -1, 1);
        Assert.Equal(large[0], large[2]);

        large[2] = default;
        CopyVector128ByNativeIndex(ref large[1], -1, 1);
        Assert.Equal(large[0], large[2]);

        long[] values = { 11, 22, 33 };
        Assert.Equal(33L, ReadDoublewordAtStride16(ref values[0], 1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyVector64ByIndex(ref Vector64<byte> start, int source, uint destination)
    {
        // ARM64: ldr {{d[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW #3]
        // ARM64: str {{d[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW #3]
        Unsafe.Add(ref start, (nuint)destination) = Unsafe.Add(ref start, source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyVector128ByIndex(ref Vector128<byte> start, int source, uint destination)
    {
        // ARM64: ldr {{q[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW #4]
        // ARM64: str {{q[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW #4]
        Unsafe.Add(ref start, (nuint)destination) = Unsafe.Add(ref start, source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyVector128ByNativeIndex(ref Vector128<byte> start, nint source, nuint destination)
    {
        // ARM64: ldr {{q[0-9]+}}, [{{x[0-9]+}}, {{x[0-9]+}}, LSL #4]
        // ARM64: str {{q[0-9]+}}, [{{x[0-9]+}}, {{x[0-9]+}}, LSL #4]
        Unsafe.Add(ref start, destination) = Unsafe.Add(ref start, source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReadDoublewordAtStride16(ref long start, nint index)
    {
        // A doubleword load cannot encode a 16-byte stride.
        // ARM64: lsl {{x[0-9]+}}, {{x[0-9]+}}, #4
        // ARM64: ldr {{x[0-9]+}}, [{{x[0-9]+}}, {{x[0-9]+}}]
        return Unsafe.AddByteOffset(ref start, index << 4);
    }

    [Fact]
    public static void SpanLoad()
    {
        int[] elements = { 10, 20, 30, 40 };
        Assert.Equal(30, Load(elements, 2));
        Assert.Throws<IndexOutOfRangeException>(() => Load(elements, 4));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Load(Span<int> span, int index) => span[index];

    [Fact]
    public static void RegisterOffsets()
    {
        // Read before the base using a signed index and write after it using an unsigned index.
        byte[] bytes = { 11, 22, 33 };
        CopyByte(ref bytes[1], -1, 1);
        Assert.Equal((byte)11, bytes[2]);

        ushort[] halfwords = { 11, 22, 33 };
        CopyHalfwordByByteOffset(ref halfwords[1], -sizeof(ushort), sizeof(ushort));
        Assert.Equal((ushort)11, halfwords[2]);
        halfwords[2] = 0;
        CopyHalfwordByIndex(ref halfwords[1], -1, 1);
        Assert.Equal((ushort)11, halfwords[2]);

        int[] words = { 11, 22, 33 };
        CopyWordByByteOffset(ref words[1], -sizeof(int), sizeof(int));
        Assert.Equal(11, words[2]);
        words[2] = 0;
        CopyWordByIndex(ref words[1], -1, 1);
        Assert.Equal(11, words[2]);

        long[] longs = { 11, 22, 33 };
        CopyDoublewordByByteOffset(ref longs[1], -sizeof(long), sizeof(long));
        Assert.Equal(11L, longs[2]);
        longs[2] = 0;
        CopyDoublewordByIndex(ref longs[1], -1, 1);
        Assert.Equal(11L, longs[2]);

        int[] pair = { 0, 1, 1 };
        Assert.Equal(0x0000000100000001L, ReadPair(ref pair[0], 1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyByte(ref byte start, int source, uint destination)
    {
        // ARM64: ldrb {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW]
        // ARM64: strb {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW]
        Unsafe.AddByteOffset(ref start, (nuint)destination) = Unsafe.AddByteOffset(ref start, (nint)source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyHalfwordByByteOffset(ref ushort start, int source, uint destination)
    {
        // ARM64: ldrh {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW]
        // ARM64: strh {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW]
        Unsafe.AddByteOffset(ref start, (nuint)destination) = Unsafe.AddByteOffset(ref start, (nint)source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyHalfwordByIndex(ref ushort start, int source, uint destination)
    {
        // ARM64: ldrh {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW #1]
        // ARM64: strh {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW #1]
        Unsafe.Add(ref start, (nuint)destination) = Unsafe.Add(ref start, (nint)source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyWordByByteOffset(ref int start, int source, uint destination)
    {
        // ARM64: ldr {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW]
        // ARM64: str {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW]
        Unsafe.AddByteOffset(ref start, (nuint)destination) = Unsafe.AddByteOffset(ref start, (nint)source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyWordByIndex(ref int start, int source, uint destination)
    {
        // ARM64: ldr {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW #2]
        // ARM64: str {{w[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW #2]
        Unsafe.Add(ref start, (nuint)destination) = Unsafe.Add(ref start, (nint)source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyDoublewordByByteOffset(ref long start, int source, uint destination)
    {
        // ARM64: ldr {{x[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW]
        // ARM64: str {{x[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW]
        Unsafe.AddByteOffset(ref start, (nuint)destination) = Unsafe.AddByteOffset(ref start, (nint)source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void CopyDoublewordByIndex(ref long start, int source, uint destination)
    {
        // ARM64: ldr {{x[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, SXTW #3]
        // ARM64: str {{x[0-9]+}}, [{{x[0-9]+}}, {{w[0-9]+}}, UXTW #3]
        Unsafe.Add(ref start, (nuint)destination) = Unsafe.Add(ref start, (nint)source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReadPair(ref int start, int index)
    {
        // The index scales by four, but a doubleword load can only scale by eight.
        // ARM64: sbfiz {{x[0-9]+}}, {{x[0-9]+}}, #2, #32
        // ARM64: ldr {{x[0-9]+}}, [{{x[0-9]+}}, {{x[0-9]+}}]
        return Unsafe.ReadUnaligned<long>(ref Unsafe.As<int, byte>(ref Unsafe.Add(ref start, index)));
    }
}
