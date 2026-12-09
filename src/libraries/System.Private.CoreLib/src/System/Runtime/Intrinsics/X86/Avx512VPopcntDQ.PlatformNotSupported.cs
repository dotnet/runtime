// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace System.Runtime.Intrinsics.X86
{
    /// <summary>Provides access to the x86 AVX512VPopcntDQ hardware instructions via intrinsics.</summary>
    [CLSCompliant(false)]
    public abstract class Avx512VPopcntDQ : Avx512DQ
    {
        internal Avx512VPopcntDQ() { }

        /// <summary>Gets a value that indicates whether the APIs in this class are supported.</summary>
        /// <value><see langword="true" /> if the APIs are supported; otherwise, <see langword="false" />.</value>
        /// <remarks>A value of <see langword="false" /> indicates that the APIs will throw <see cref="PlatformNotSupportedException" />.</remarks>
        public static new bool IsSupported { [Intrinsic] get { return false; } }

        public new abstract class X64 : Avx512DQ.X64
        {
            internal X64() { }

            /// <summary>Gets a value that indicates whether the APIs in this class are supported.</summary>
            /// <value><see langword="true" /> if the APIs are supported; otherwise, <see langword="false" />.</value>
            /// <remarks>A value of <see langword="false" /> indicates that the APIs will throw <see cref="PlatformNotSupportedException" />.</remarks>
            public static new bool IsSupported { [Intrinsic] get { return false; } }
        }

        /// <summary>
        ///   <para>__m512i _mm512_popcnt_epi32(__m512i)</para>
        ///   <para>VPOPCNTD zmm1{k1}{z}, zmm2/mm512/m32bcst</para>
        /// </summary>
        public static Vector512<int> PopCount(Vector512<int> value) { throw new PlatformNotSupportedException(); }

        /// <summary>
        ///   <para>__m512i _mm512_popcnt_epi32(__m512i)</para>
        ///   <para>VPOPCNTD zmm1{k1}{z}, zmm2/mm512/m32bcst</para>
        /// </summary>
        public static Vector512<uint> PopCount(Vector512<uint> value) { throw new PlatformNotSupportedException(); }

        /// <summary>
        ///   <para>__m512i _mm512_popcnt_epi64(__m512i)</para>
        ///   <para>VPOPCNTQ zmm1{k1}{z}, zmm2/mm512/m64bcst</para>
        /// </summary>
        public static Vector512<long> PopCount(Vector512<long> value) { throw new PlatformNotSupportedException(); }

        /// <summary>
        ///   <para>__m512i _mm512_popcnt_epi64(__m512i)</para>
        ///   <para>VPOPCNTQ zmm1{k1}{z}, zmm2/mm512/m64bcst</para>
        /// </summary>
        public static Vector512<ulong> PopCount(Vector512<ulong> value) { throw new PlatformNotSupportedException(); }

        public new abstract class VL : Avx512DQ.VL
        {
            internal VL() { }

            /// <summary>Gets a value that indicates whether the APIs in this class are supported.</summary>
            /// <value><see langword="true" /> if the APIs are supported; otherwise, <see langword="false" />.</value>
            /// <remarks>A value of <see langword="false" /> indicates that the APIs will throw <see cref="PlatformNotSupportedException" />.</remarks>
            public static new bool IsSupported { [Intrinsic] get { return false; } }

            /// <summary>
            ///   <para>__m256i _mm256_popcnt_epi32(__m256i)</para>
            ///   <para>VPOPCNTD ymm1{k1}{z}, ymm2/mm256/m32bcst</para>
            /// </summary>
            public static Vector256<int> PopCount(Vector256<int> value) { throw new PlatformNotSupportedException(); }

            /// <summary>
            ///   <para>__m256i _mm256_popcnt_epi32(__m256i)</para>
            ///   <para>VPOPCNTD ymm1{k1}{z}, ymm2/mm256/m32bcst</para>
            /// </summary>
            public static Vector256<uint> PopCount(Vector256<uint> value) { throw new PlatformNotSupportedException(); }

            /// <summary>
            ///   <para>__m256i _mm256_popcnt_epi64(__m256i)</para>
            ///   <para>VPOPCNTQ ymm1{k1}{z}, ymm2/mm256/m64bcst</para>
            /// </summary>
            public static Vector256<long> PopCount(Vector256<long> value) { throw new PlatformNotSupportedException(); }

            /// <summary>
            ///   <para>__m256i _mm256_popcnt_epi64(__m256i)</para>
            ///   <para>VPOPCNTQ ymm1{k1}{z}, ymm2/mm256/m64bcst</para>
            /// </summary>
            public static Vector256<ulong> PopCount(Vector256<ulong> value) { throw new PlatformNotSupportedException(); }

            /// <summary>
            ///   <para>__m128i _mm_popcnt_epi32(__m128i)</para>
            ///   <para>VPOPCNTD xmm1{k1}{z}, xmm2/mm128/m32bcst</para>
            /// </summary>
            public static Vector128<int> PopCount(Vector128<int> value) { throw new PlatformNotSupportedException(); }

            /// <summary>
            ///   <para>__m128i _mm_popcnt_epi32(__m128i)</para>
            ///   <para>VPOPCNTD xmm1{k1}{z}, xmm2/mm128/m32bcst</para>
            /// </summary>
            public static Vector128<uint> PopCount(Vector128<uint> value) { throw new PlatformNotSupportedException(); }

            /// <summary>
            ///   <para>__m128i _mm_popcnt_epi64(__m128i)</para>
            ///   <para>VPOPCNTQ xmm1{k1}{z}, xmm2/mm128/m64bcst</para>
            /// </summary>
            public static Vector128<long> PopCount(Vector128<long> value) { throw new PlatformNotSupportedException(); }

            /// <summary>
            ///   <para>__m128i _mm_popcnt_epi64(__m128i)</para>
            ///   <para>VPOPCNTQ xmm1{k1}{z}, xmm2/mm128/m64bcst</para>
            /// </summary>
            public static Vector128<ulong> PopCount(Vector128<ulong> value) { throw new PlatformNotSupportedException(); }
        }
    }
}
