// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using JIT.HardwareIntrinsics.X86;
using Xunit;

namespace IntelHardwareIntrinsicTest._Avx512BitAlg
{
    public partial class Program
    {
        [Fact]
        public static unsafe void ShuffleBits()
        {
            if (!Avx512BitAlg.IsSupported)
                return;

            ulong[] value = new ulong[Vector512<ulong>.Count];
            for (int i = 0; i < value.Length; ++i) value[i] = TestLibrary.Generator.GetUInt64();
            byte[] control = new byte[Vector512<byte>.Count];
            for (int i = 0; i < control.Length; ++i) control[i] = TestLibrary.Generator.GetByte();

            using var table = new SimpleBinaryOpTest__DataTable<byte, ulong, byte>(value, control, new byte[64], 64);

            Vector512<ulong> op1 = Unsafe.Read<Vector512<ulong>>(table.inArray1Ptr);
            Vector512<byte> op2 = Unsafe.Read<Vector512<byte>>(table.inArray2Ptr);
            Vector512<byte> actual = Avx512BitAlg.ShuffleBits(op1, op2);

            for (int i = 0; i < Vector512<byte>.Count; ++i)
            {
                ulong iQword = op1[i / 8];
                int idxShift = op2[i] & 63;
                ulong shufBit = (iQword >> idxShift) & 1ul;
                byte expected = (byte)(shufBit == 1ul ? 0xFF : 0x00);
                Assert.Equal(expected, actual[i]);
            }
        }

        [Fact]
        public static unsafe void MaskShuffleBits()
        {
            if (!Avx512BitAlg.IsSupported)
                return;

            byte[] mask = new byte[Vector512<byte>.Count];
            for (int i = 0; i < mask.Length; ++i) mask[i] = TestLibrary.Generator.GetByte();
            ulong[] value = new ulong[Vector512<ulong>.Count];
            for (int i = 0; i < value.Length; ++i) value[i] = TestLibrary.Generator.GetUInt64();
            byte[] control = new byte[Vector512<byte>.Count];
            for (int i = 0; i < control.Length; ++i) control[i] = TestLibrary.Generator.GetByte();

            using var table = new SimpleTernaryOpTest__DataTable<byte, byte, ulong, byte>(mask, value, control, new byte[64], 64);

            Vector512<byte> op1 = Unsafe.Read<Vector512<byte>>(table.inArray1Ptr);
            Vector512<ulong> op2 = Unsafe.Read<Vector512<ulong>>(table.inArray2Ptr);
            Vector512<byte> op3 = Unsafe.Read<Vector512<byte>>(table.inArray3Ptr);
            Vector512<byte> actual = Avx512BitAlg.MaskShuffleBits(op1, op2, op3);

            for (int i = 0; i < Vector512<byte>.Count; ++i)
            {
                bool mask_i = (op1[i] & 0x80) == 0x80;

                ulong iQword = op2[i / 8];
                int idxShift = op3[i] & 63;
                ulong shufBit = (iQword >> idxShift) & 1ul;
                byte expected = (byte)((mask_i && shufBit == 1ul) ? 0xFF : 0x00);
                Assert.Equal(expected, actual[i]);
            }
        }
    }
}

