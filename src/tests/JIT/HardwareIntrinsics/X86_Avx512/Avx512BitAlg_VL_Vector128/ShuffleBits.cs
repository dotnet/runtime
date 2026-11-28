// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using JIT.HardwareIntrinsics.X86;
using Xunit;

namespace IntelHardwareIntrinsicTest._Avx512BitAlg_VL_Vector128
{
    public partial class Program
    {
        [Fact]
        public static unsafe void ShuffleBitsVector128()
        {
            if (!Avx512BitAlg.VL.IsSupported)
                return;

            ulong[] value = new ulong[Vector128<ulong>.Count];
            for (int i = 0; i < value.Length; ++i) value[i] = TestLibrary.Generator.GetUInt64();
            byte[] control = new byte[Vector128<byte>.Count];
            for (int i = 0; i < control.Length; ++i) control[i] = TestLibrary.Generator.GetByte();

            using var table = new SimpleBinaryOpTest__DataTable<byte, ulong, byte>(value, control, new byte[16], 16);

            Vector128<ulong> op1 = Unsafe.Read<Vector128<ulong>>(table.inArray1Ptr);
            Vector128<byte> op2 = Unsafe.Read<Vector128<byte>>(table.inArray2Ptr);
            Vector128<byte> actual = Avx512BitAlg.VL.ShuffleBits(op1, op2);

            for (int i = 0; i < Vector128<byte>.Count; ++i)
            {
                ulong qword_i = op1[i / 8];
                int idx_shift = op2[i] & 63;
                ulong shufbit = (qword_i >> idx_shift) & 1ul;
                byte expected = (byte)(shufbit == 1ul ? 0xFF : 0x00);
                Assert.Equal(expected, actual[i]);
            }
        }

        [Fact]
        public static unsafe void MaskShuffleBitsVector128()
        {
            if (!Avx512BitAlg.VL.IsSupported)
                return;

            byte[] mask = new byte[Vector128<byte>.Count];
            for (int i = 0; i < mask.Length; ++i) mask[i] = TestLibrary.Generator.GetByte();
            ulong[] value = new ulong[Vector128<ulong>.Count];
            for (int i = 0; i < value.Length; ++i) value[i] = TestLibrary.Generator.GetUInt64();
            byte[] control = new byte[Vector128<byte>.Count];
            for (int i = 0; i < control.Length; ++i) control[i] = TestLibrary.Generator.GetByte();

            using var table = new SimpleTernaryOpTest__DataTable<byte, byte, ulong, byte>(mask, value, control, new byte[16], 16);

            Vector128<byte> op1 = Unsafe.Read<Vector128<byte>>(table.inArray1Ptr);
            Vector128<ulong> op2 = Unsafe.Read<Vector128<ulong>>(table.inArray2Ptr);
            Vector128<byte> op3 = Unsafe.Read<Vector128<byte>>(table.inArray3Ptr);
            Vector128<byte> actual = Avx512BitAlg.VL.MaskShuffleBits(op1, op2, op3);

            for (int i = 0; i < Vector128<byte>.Count; ++i)
            {
                bool mask_i = (op1[i] & 0x80) == 0x80;

                ulong qword_i = op2[i / 8];
                int idx_shift = op3[i] & 63;
                ulong shufbit = (qword_i >> idx_shift) & 1ul;
                byte expected = (byte)((mask_i && shufbit == 1ul) ? 0xFF : 0x00);
                Assert.Equal(expected, actual[i]);
            }
        }
    }
}
