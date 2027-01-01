// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace System
{
    internal static partial class SpanHelpers // .X64
    {
        // Handles the copies that Memmove doesn't: those that overlap or exceed MemmoveNativeThreshold. This is
        // separate from Memmove, and not inlined, to keep it from affecting the codegen for small sizes.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MemmoveLargeOrOverlapped(ref byte dest, ref byte src, nuint len)
        {
            // The largest size for which the MSVC runtime uses "rep movsb". glibc stops earlier, at the L2 cache size.
            const nuint RepMovsbMaxLength = 1536 * 1024;

            if (Vector256.IsHardwareAccelerated && len > MemmoveNativeThreshold && len <= RepMovsbMaxLength)
            {
                // The buffers aren't pinned, so the GC may move them and change this offset. Buffers that don't
                // overlap still won't after that, and the check for slow offsets only affects performance.
                nuint offset = (nuint)Unsafe.ByteOffset(ref src, ref dest);

                if ((offset & 4095) < 64 && (offset & 31) != 0 &&
                    offset >= len && (nuint)Unsafe.ByteOffset(ref dest, ref src) >= len)
                {
                    MemmoveAtSlowOffset(ref dest, ref src, len);
                    return;
                }
            }

            MemmoveNative(ref dest, ref src, len);
        }

        // The native memmove may use "rep movsb" for large sizes. On AMD Zen 4, that is slow when dest is slightly past
        // src, modulo the 4 KB page size: 14 to 30 times slower at 1 to 15 bytes, and up to 3 times slower at 16 to 31
        // bytes. At 33 to 63 bytes it is up to 9 times slower, mostly when the buffers are a multiple of 64 KB apart,
        // plus that offset. 0 and 32 bytes aren't affected. This applies to:
        // - glibc without the fix for https://sourceware.org/bugzilla/show_bug.cgi?id=30994, which uses it on Zen 3
        //   and Zen 4 from about 2 KB up to the size of the L2 cache.
        // - The MSVC runtime that coreclr links on Windows, which uses it from 8 KB to 1.5 MB on processors that
        //   report enhanced "rep movsb" support.
        //
        // This is separate from its caller because checking the processor needs a call in precompiled code.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MemmoveAtSlowOffset(ref byte dest, ref byte src, nuint len)
        {
            Debug.Assert(len > 160);

            if (!Vector256.IsHardwareAccelerated || !AmdRepMovsb.IsSupported)
            {
                MemmoveNative(ref dest, ref src, len);
                return;
            }

            ref byte srcEnd = ref Unsafe.Add(ref src, len);
            ref byte destEnd = ref Unsafe.Add(ref dest, len);

            // Copy one vector, then advance by 1 to 32 bytes to align dest. As in Memmove, the alignment
            // is opportunistic.
            nuint misalignedElements = 32 - Unsafe.OpportunisticMisalignment(ref dest, 32);
            Vector256.LoadUnsafe(ref src).StoreUnsafe(ref dest);
            src = ref Unsafe.Add(ref src, misalignedElements);
            dest = ref Unsafe.Add(ref dest, misalignedElements);
            len -= misalignedElements;

            do
            {
                Copy128(ref dest, ref src);
                src = ref Unsafe.Add(ref src, 128);
                dest = ref Unsafe.Add(ref dest, 128);
                len -= 128;
            }
            while (len > 128);

            // Between 1 and 128 bytes remain. Copy the last 128 bytes, some of which may already be copied.
            Copy128(ref Unsafe.Add(ref destEnd, -128), ref Unsafe.Add(ref srcEnd, -128));

            // Loads everything before storing because interleaving them is slower at some offsets.
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static void Copy128(ref byte dest, ref byte src)
            {
                Vector256<byte> v0 = Vector256.LoadUnsafe(ref src);
                Vector256<byte> v1 = Vector256.LoadUnsafe(ref src, 32);
                Vector256<byte> v2 = Vector256.LoadUnsafe(ref src, 64);
                Vector256<byte> v3 = Vector256.LoadUnsafe(ref src, 96);
                v0.StoreUnsafe(ref dest);
                v1.StoreUnsafe(ref dest, 32);
                v2.StoreUnsafe(ref dest, 64);
                v3.StoreUnsafe(ref dest, 96);
            }
        }

        private static unsafe partial class AmdRepMovsb
        {
            // Whether this is an AMD Zen 3 or Zen 4 processor (family 19h) that reports enhanced "rep movsb" support (ERMS),
            // without which neither native memmove uses it. No CPUID feature bit identifies the slow processors. Zen 5 isn't
            // affected, and there the loop can be slower than the native memmove.
            internal static readonly bool IsSupported = GetIsSupported();

            private static bool GetIsSupported()
            {
                int* cpuInfo = stackalloc int[4]; // EAX, EBX, ECX, EDX

                CpuId(cpuInfo, 0, 0);

                bool isAuthenticAmd = cpuInfo[1] == 0x68747541 && // Auth
                                      cpuInfo[3] == 0x69746E65 && // enti
                                      cpuInfo[2] == 0x444D4163;   // cAMD

                if (!isAuthenticAmd || cpuInfo[0] < 7)
                {
                    return false;
                }

                // The family is the sum of the base family, in bits 8 to 11, and the extended family, in bits 20 to 27.
                CpuId(cpuInfo, 1, 0);

                if (((cpuInfo[0] >> 8) & 0xF) + ((cpuInfo[0] >> 20) & 0xFF) != 0x19)
                {
                    return false;
                }

                CpuId(cpuInfo, 7, 0);
                return (cpuInfo[1] & (1 << 9)) != 0;
            }

            // Not X86Base.CpuId because that isn't precompiled, and this may run early in startup.
            [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "X86Base_CpuId")]
            private static partial void CpuId(int* cpuInfo, int functionId, int subFunctionId);
        }
    }
}
