// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace System.Runtime.Intrinsics.Wasm
{
    /// <summary>Provides access to the WebAssembly packed SIMD instructions via intrinsics.</summary>
    [Intrinsic]
    [CLSCompliant(false)]
    public abstract class PackedSimd
    {
        /// <summary>Gets a value that indicates whether the APIs in this class are supported.</summary>
        /// <value><see langword="true" /> if the APIs are supported; otherwise, <see langword="false" />.</value>
        /// <remarks>A value of <see langword="false" /> indicates that the APIs will throw <see cref="PlatformNotSupportedException" />.</remarks>
        public static bool IsSupported { get { return IsSupported; } }

        // Constructing SIMD Values

        // cut (lives somewhere else, use Vector128.Create)
        // public static Vector128<T> Constant(ImmByte[16] imm);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_splat (int8_t a)</para>
        ///   <para>i8x16.splat : [i32] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  Splat(sbyte  value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_splat (uint8_t a)</para>
        ///   <para>i8x16.splat : [i32] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   Splat(byte   value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_splat (int16_t a)</para>
        ///   <para>i16x8.splat : [i32] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Splat(short  value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_splat (uint16_t a)</para>
        ///   <para>i16x8.splat : [i32] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Splat(ushort value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_splat (int32_t a)</para>
        ///   <para>i32x4.splat : [i32] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Splat(int    value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_splat (uint32_t a)</para>
        ///   <para>i32x4.splat : [i32] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Splat(uint   value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_splat (int64_t a)</para>
        ///   <para>i64x2.splat : [i64] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   Splat(long   value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_u64x2_splat (uint64_t a)</para>
        ///   <para>i64x2.splat : [i64] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  Splat(ulong  value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_f32x4_splat (float a)</para>
        ///   <para>f32x4.splat : [f32] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Splat(float  value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_splat (double a)</para>
        ///   <para>f64x2.splat : [f64] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Splat(double value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_splat (int32_t a)</para>
        ///   <para>i32x4.splat : [i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   Splat(nint   value) => Splat(value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_splat (uint32_t a)</para>
        ///   <para>i32x4.splat : [i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  Splat(nuint  value) => Splat(value);

        // Accessing lanes

        /// <summary>
        ///   <para>int8_t wasm_i8x16_extract_lane (v128_t a, int i)</para>
        ///   <para>i8x16.extract_lane_s laneidx : [v128] -> [i32]</para>
        /// </summary>
        public static int    ExtractScalar(Vector128<sbyte>  value, [ConstantExpected(Max = (byte)(15))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx16
        /// <summary>
        ///   <para>uint8_t wasm_u8x16_extract_lane (v128_t a, int i)</para>
        ///   <para>i8x16.extract_lane_u laneidx : [v128] -> [i32]</para>
        /// </summary>
        public static uint   ExtractScalar(Vector128<byte>   value, [ConstantExpected(Max = (byte)(15))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx16
        /// <summary>
        ///   <para>int16_t wasm_i16x8_extract_lane (v128_t a, int i)</para>
        ///   <para>i16x8.extract_lane_s laneidx : [v128] -> [i32]</para>
        /// </summary>
        public static int    ExtractScalar(Vector128<short>  value, [ConstantExpected(Max = (byte)(7))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx8
        /// <summary>
        ///   <para>uint16_t wasm_u16x8_extract_lane (v128_t a, int i)</para>
        ///   <para>i16x8.extract_lane_u laneidx : [v128] -> [i32]</para>
        /// </summary>
        public static uint   ExtractScalar(Vector128<ushort> value, [ConstantExpected(Max = (byte)(7))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx8
        /// <summary>
        ///   <para>int32_t wasm_i32x4_extract_lane (v128_t a, int i)</para>
        ///   <para>i32x4.extract_lane laneidx : [v128] -> [i32]</para>
        /// </summary>
        public static int    ExtractScalar(Vector128<int>    value, [ConstantExpected(Max = (byte)(3))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx4
        /// <summary>
        ///   <para>uint32_t wasm_u32x4_extract_lane (v128_t a, int i)</para>
        ///   <para>i32x4.extract_lane laneidx : [v128] -> [i32]</para>
        /// </summary>
        public static uint   ExtractScalar(Vector128<uint>   value, [ConstantExpected(Max = (byte)(3))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx4
        /// <summary>
        ///   <para>int64_t wasm_i64x2_extract_lane (v128_t a, int i)</para>
        ///   <para>i64x2.extract_lane laneidx : [v128] -> [i64]</para>
        /// </summary>
        public static long   ExtractScalar(Vector128<long>   value, [ConstantExpected(Max = (byte)(1))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx2
        /// <summary>
        ///   <para>uint64_t wasm_u64x2_extract_lane (v128_t a, int i)</para>
        ///   <para>i64x2.extract_lane laneidx : [v128] -> [i64]</para>
        /// </summary>
        public static ulong  ExtractScalar(Vector128<ulong>  value, [ConstantExpected(Max = (byte)(1))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx2
        /// <summary>
        ///   <para>float wasm_f32x4_extract_lane (v128_t a, int i)</para>
        ///   <para>f32x4.extract_lane laneidx : [v128] -> [f32]</para>
        /// </summary>
        public static float  ExtractScalar(Vector128<float>  value, [ConstantExpected(Max = (byte)(3))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx4
        /// <summary>
        ///   <para>double wasm_f64x2_extract_lane (v128_t a, int i)</para>
        ///   <para>f64x2.extract_lane laneidx : [v128] -> [f64]</para>
        /// </summary>
        public static double ExtractScalar(Vector128<double> value, [ConstantExpected(Max = (byte)(1))] byte index) => ExtractScalar(value, index);    // takes ImmLaneIdx2
        /// <summary>
        ///   <para>int32_t wasm_i32x4_extract_lane (v128_t a, int i)</para>
        ///   <para>i32x4.extract_lane laneidx : [v128] -> [i32]</para>
        /// </summary>
        public static nint   ExtractScalar(Vector128<nint>   value, [ConstantExpected(Max = (byte)(3))] byte index) => ExtractScalar(value, index);
        /// <summary>
        ///   <para>uint32_t wasm_u32x4_extract_lane (v128_t a, int i)</para>
        ///   <para>i32x4.extract_lane laneidx : [v128] -> [i32]</para>
        /// </summary>
        public static nuint  ExtractScalar(Vector128<nuint>  value, [ConstantExpected(Max = (byte)(3))] byte index) => ExtractScalar(value, index);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_replace_lane (v128_t a, int i, int8_t b)</para>
        ///   <para>i8x16.replace_lane laneidx : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  ReplaceScalar(Vector128<sbyte>  vector, [ConstantExpected(Max = (byte)(15))] byte imm, int    value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx16
        /// <summary>
        ///   <para>v128_t wasm_u8x16_replace_lane (v128_t a, int i, uint8_t b)</para>
        ///   <para>i8x16.replace_lane laneidx : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   ReplaceScalar(Vector128<byte>   vector, [ConstantExpected(Max = (byte)(15))] byte imm, uint   value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx16
        /// <summary>
        ///   <para>v128_t wasm_i16x8_replace_lane (v128_t a, int i, int16_t b)</para>
        ///   <para>i16x8.replace_lane laneidx : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  ReplaceScalar(Vector128<short>  vector, [ConstantExpected(Max = (byte)(7))] byte imm, int    value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx8
        /// <summary>
        ///   <para>v128_t wasm_u16x8_replace_lane (v128_t a, int i, uint16_t b)</para>
        ///   <para>i16x8.replace_lane laneidx : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> ReplaceScalar(Vector128<ushort> vector, [ConstantExpected(Max = (byte)(7))] byte imm, uint   value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx8
        /// <summary>
        ///   <para>v128_t wasm_i32x4_replace_lane (v128_t a, int i, int32_t b)</para>
        ///   <para>i32x4.replace_lane laneidx : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    ReplaceScalar(Vector128<int>    vector, [ConstantExpected(Max = (byte)(3))] byte imm, int    value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx4
        /// <summary>
        ///   <para>v128_t wasm_u32x4_replace_lane (v128_t a, int i, uint32_t b)</para>
        ///   <para>i32x4.replace_lane laneidx : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    ReplaceScalar(Vector128<uint>   vector, [ConstantExpected(Max = (byte)(3))] byte imm, uint   value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx4
        /// <summary>
        ///   <para>v128_t wasm_i64x2_replace_lane (v128_t a, int i, int64_t b)</para>
        ///   <para>i64x2.replace_lane laneidx : [v128 i64] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   ReplaceScalar(Vector128<long>   vector, [ConstantExpected(Max = (byte)(1))] byte imm, long   value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx2
        /// <summary>
        ///   <para>v128_t wasm_u64x2_replace_lane (v128_t a, int i, uint64_t b)</para>
        ///   <para>i64x2.replace_lane laneidx : [v128 i64] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  ReplaceScalar(Vector128<ulong>  vector, [ConstantExpected(Max = (byte)(1))] byte imm, ulong  value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx2
        /// <summary>
        ///   <para>v128_t wasm_f32x4_replace_lane (v128_t a, int i, float b)</para>
        ///   <para>f32x4.replace_lane laneidx : [v128 f32] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  ReplaceScalar(Vector128<float>  vector, [ConstantExpected(Max = (byte)(3))] byte imm, float  value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx4
        /// <summary>
        ///   <para>v128_t wasm_f64x2_replace_lane (v128_t a, int i, double b)</para>
        ///   <para>f64x2.replace_lane laneidx : [v128 f64] -> [v128]</para>
        /// </summary>
        public static Vector128<double> ReplaceScalar(Vector128<double> vector, [ConstantExpected(Max = (byte)(1))] byte imm, double value) => ReplaceScalar(vector, imm, value);   // takes ImmLaneIdx2
        /// <summary>
        ///   <para>v128_t wasm_i32x4_replace_lane (v128_t a, int i, int32_t b)</para>
        ///   <para>i32x4.replace_lane laneidx : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   ReplaceScalar(Vector128<nint>   vector, [ConstantExpected(Max = (byte)(3))] byte imm, nint   value) => ReplaceScalar(vector, imm, value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_replace_lane (v128_t a, int i, uint32_t b)</para>
        ///   <para>i32x4.replace_lane laneidx : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  ReplaceScalar(Vector128<nuint>  vector, [ConstantExpected(Max = (byte)(3))] byte imm, nuint  value) => ReplaceScalar(vector, imm, value);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_shuffle (v128_t a, v128_t b, int c0, int c1, int c2, int c3, int c4, int c5, int c6, int c7, int c8, int c9, int c10, int c11, int c12, int c13, int c14, int c15)</para>
        ///   <para>i8x16.shuffle laneidx^16 : [v128 v128] -> [v128]</para>
        /// </summary>
        /// <param name="lower">The vector that supplies the elements selected by indices 0 through 15.</param>
        /// <param name="upper">The vector that supplies the elements selected by indices 16 through 31.</param>
        /// <param name="indices">The per-element indices, each in the range 0 through 31, used to select a value from <paramref name="lower" /> or <paramref name="upper" />.</param>
        /// <returns>A new vector containing the values from <paramref name="lower" /> and <paramref name="upper" /> selected by <paramref name="indices" />.</returns>
        /// <exception cref="ArgumentOutOfRangeException">An element of <paramref name="indices" /> is greater than 31.</exception>
        /// <remarks>The <c>i8x16.shuffle</c> instruction is emitted only when <paramref name="indices" /> is a constant; otherwise, the operation is emulated with <c>i8x16.swizzle</c>.</remarks>
        public static Vector128<sbyte> Shuffle(Vector128<sbyte> lower, Vector128<sbyte> upper, Vector128<sbyte> indices) => Shuffle(lower, upper, indices);
        /// <summary>
        ///   <para>v128_t wasm_i8x16_shuffle (v128_t a, v128_t b, int c0, int c1, int c2, int c3, int c4, int c5, int c6, int c7, int c8, int c9, int c10, int c11, int c12, int c13, int c14, int c15)</para>
        ///   <para>i8x16.shuffle laneidx^16 : [v128 v128] -> [v128]</para>
        /// </summary>
        /// <param name="lower">The vector that supplies the elements selected by indices 0 through 15.</param>
        /// <param name="upper">The vector that supplies the elements selected by indices 16 through 31.</param>
        /// <param name="indices">The per-element indices, each in the range 0 through 31, used to select a value from <paramref name="lower" /> or <paramref name="upper" />.</param>
        /// <returns>A new vector containing the values from <paramref name="lower" /> and <paramref name="upper" /> selected by <paramref name="indices" />.</returns>
        /// <exception cref="ArgumentOutOfRangeException">An element of <paramref name="indices" /> is greater than 31.</exception>
        /// <remarks>The <c>i8x16.shuffle</c> instruction is emitted only when <paramref name="indices" /> is a constant; otherwise, the operation is emulated with <c>i8x16.swizzle</c>.</remarks>
        public static Vector128<byte>  Shuffle(Vector128<byte>  lower, Vector128<byte>  upper, Vector128<byte>  indices) => Shuffle(lower, upper, indices);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_swizzle (v128_t a, v128_t b)</para>
        ///   <para>i8x16.swizzle : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte> Swizzle(Vector128<sbyte> vector, Vector128<sbyte> indices) => Swizzle(vector, indices);
        /// <summary>
        ///   <para>v128_t wasm_i8x16_swizzle (v128_t a, v128_t b)</para>
        ///   <para>i8x16.swizzle : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>  Swizzle(Vector128<byte>  vector, Vector128<byte>  indices) => Swizzle(vector, indices);

        // Integer arithmetic

        /// <summary>
        ///   <para>v128_t wasm_i8x16_add (v128_t a, v128_t b)</para>
        ///   <para>i8x16.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  Add(Vector128<sbyte>  left, Vector128<sbyte>  right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i8x16_add (v128_t a, v128_t b)</para>
        ///   <para>i8x16.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   Add(Vector128<byte>   left, Vector128<byte>   right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_add (v128_t a, v128_t b)</para>
        ///   <para>i16x8.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Add(Vector128<short>  left, Vector128<short>  right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_add (v128_t a, v128_t b)</para>
        ///   <para>i16x8.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Add(Vector128<ushort> left, Vector128<ushort> right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_add (v128_t a, v128_t b)</para>
        ///   <para>i32x4.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Add(Vector128<int>    left, Vector128<int>    right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_add (v128_t a, v128_t b)</para>
        ///   <para>i32x4.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Add(Vector128<uint>   left, Vector128<uint>   right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_add (v128_t a, v128_t b)</para>
        ///   <para>i64x2.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   Add(Vector128<long>   left, Vector128<long>   right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_add (v128_t a, v128_t b)</para>
        ///   <para>i64x2.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  Add(Vector128<ulong>  left, Vector128<ulong>  right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_add (v128_t a, v128_t b)</para>
        ///   <para>i32x4.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   Add(Vector128<nint>   left, Vector128<nint>   right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_add (v128_t a, v128_t b)</para>
        ///   <para>i32x4.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  Add(Vector128<nuint>  left, Vector128<nuint>  right) => Add(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_sub (v128_t a, v128_t b)</para>
        ///   <para>i8x16.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  Subtract(Vector128<sbyte>  left, Vector128<sbyte>  right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i8x16_sub (v128_t a, v128_t b)</para>
        ///   <para>i8x16.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   Subtract(Vector128<byte>   left, Vector128<byte>   right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_sub (v128_t a, v128_t b)</para>
        ///   <para>i16x8.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Subtract(Vector128<short>  left, Vector128<short>  right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_sub (v128_t a, v128_t b)</para>
        ///   <para>i16x8.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Subtract(Vector128<ushort> left, Vector128<ushort> right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_sub (v128_t a, v128_t b)</para>
        ///   <para>i32x4.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Subtract(Vector128<int>    left, Vector128<int>    right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_sub (v128_t a, v128_t b)</para>
        ///   <para>i32x4.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Subtract(Vector128<uint>   left, Vector128<uint>   right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_sub (v128_t a, v128_t b)</para>
        ///   <para>i64x2.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   Subtract(Vector128<long>   left, Vector128<long>   right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_sub (v128_t a, v128_t b)</para>
        ///   <para>i64x2.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  Subtract(Vector128<ulong>  left, Vector128<ulong>  right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_sub (v128_t a, v128_t b)</para>
        ///   <para>i32x4.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   Subtract(Vector128<nint>   left, Vector128<nint>   right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_sub (v128_t a, v128_t b)</para>
        ///   <para>i32x4.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  Subtract(Vector128<nuint>  left, Vector128<nuint>  right) => Subtract(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i16x8_mul (v128_t a, v128_t b)</para>
        ///   <para>i16x8.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Multiply(Vector128<short>  left, Vector128<short>  right) => Multiply(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_mul (v128_t a, v128_t b)</para>
        ///   <para>i16x8.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Multiply(Vector128<ushort> left, Vector128<ushort> right) => Multiply(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_mul (v128_t a, v128_t b)</para>
        ///   <para>i32x4.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Multiply(Vector128<int>    left, Vector128<int>    right) => Multiply(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_mul (v128_t a, v128_t b)</para>
        ///   <para>i32x4.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Multiply(Vector128<uint>   left, Vector128<uint>   right) => Multiply(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_mul (v128_t a, v128_t b)</para>
        ///   <para>i64x2.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   Multiply(Vector128<long>   left, Vector128<long>   right) => Multiply(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_mul (v128_t a, v128_t b)</para>
        ///   <para>i64x2.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  Multiply(Vector128<ulong>  left, Vector128<ulong>  right) => Multiply(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_mul (v128_t a, v128_t b)</para>
        ///   <para>i32x4.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   Multiply(Vector128<nint>   left, Vector128<nint>   right) => Multiply(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_mul (v128_t a, v128_t b)</para>
        ///   <para>i32x4.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  Multiply(Vector128<nuint>  left, Vector128<nuint>  right) => Multiply(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i32x4_dot_i16x8 (v128_t a, v128_t b)</para>
        ///   <para>i32x4.dot_i16x8_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int> Dot(Vector128<short> left, Vector128<short> right) => Dot(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_neg (v128_t a)</para>
        ///   <para>i8x16.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  Negate(Vector128<sbyte>  value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_i8x16_neg (v128_t a)</para>
        ///   <para>i8x16.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   Negate(Vector128<byte>   value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_neg (v128_t a)</para>
        ///   <para>i16x8.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Negate(Vector128<short>  value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_neg (v128_t a)</para>
        ///   <para>i16x8.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Negate(Vector128<ushort> value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_neg (v128_t a)</para>
        ///   <para>i32x4.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Negate(Vector128<int>    value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_neg (v128_t a)</para>
        ///   <para>i32x4.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Negate(Vector128<uint>   value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_neg (v128_t a)</para>
        ///   <para>i64x2.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   Negate(Vector128<long>   value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_neg (v128_t a)</para>
        ///   <para>i64x2.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  Negate(Vector128<ulong>  value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_neg (v128_t a)</para>
        ///   <para>i32x4.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   Negate(Vector128<nint>   value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_neg (v128_t a)</para>
        ///   <para>i32x4.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  Negate(Vector128<nuint>  value) => Negate(value);

        // Extended integer arithmetic

        /// <summary>
        ///   <para>v128_t wasm_i16x8_extmul_low_i8x16 (v128_t a, v128_t b)</para>
        ///   <para>i16x8.extmul_low_i8x16_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  MultiplyWideningLower(Vector128<sbyte>  left, Vector128<sbyte>  right) => MultiplyWideningLower(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_extmul_low_u8x16 (v128_t a, v128_t b)</para>
        ///   <para>i16x8.extmul_low_i8x16_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> MultiplyWideningLower(Vector128<byte>   left, Vector128<byte>   right) => MultiplyWideningLower(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_extmul_low_i16x8 (v128_t a, v128_t b)</para>
        ///   <para>i32x4.extmul_low_i16x8_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    MultiplyWideningLower(Vector128<short>  left, Vector128<short>  right) => MultiplyWideningLower(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_extmul_low_u16x8 (v128_t a, v128_t b)</para>
        ///   <para>i32x4.extmul_low_i16x8_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   MultiplyWideningLower(Vector128<ushort> left, Vector128<ushort> right) => MultiplyWideningLower(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_extmul_low_i32x4 (v128_t a, v128_t b)</para>
        ///   <para>i64x2.extmul_low_i32x4_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   MultiplyWideningLower(Vector128<int>    left, Vector128<int>    right) => MultiplyWideningLower(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u64x2_extmul_low_u32x4 (v128_t a, v128_t b)</para>
        ///   <para>i64x2.extmul_low_i32x4_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  MultiplyWideningLower(Vector128<uint>   left, Vector128<uint>   right) => MultiplyWideningLower(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i16x8_extmul_high_i8x16 (v128_t a, v128_t b)</para>
        ///   <para>i16x8.extmul_high_i8x16_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  MultiplyWideningUpper(Vector128<sbyte>  left, Vector128<sbyte>  right) => MultiplyWideningUpper(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_extmul_high_u8x16 (v128_t a, v128_t b)</para>
        ///   <para>i16x8.extmul_high_i8x16_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> MultiplyWideningUpper(Vector128<byte>   left, Vector128<byte>   right) => MultiplyWideningUpper(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_extmul_high_i16x8 (v128_t a, v128_t b)</para>
        ///   <para>i32x4.extmul_high_i16x8_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    MultiplyWideningUpper(Vector128<short>  left, Vector128<short>  right) => MultiplyWideningUpper(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_extmul_high_u16x8 (v128_t a, v128_t b)</para>
        ///   <para>i32x4.extmul_high_i16x8_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   MultiplyWideningUpper(Vector128<ushort> left, Vector128<ushort> right) => MultiplyWideningUpper(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_extmul_high_i32x4 (v128_t a, v128_t b)</para>
        ///   <para>i64x2.extmul_high_i32x4_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   MultiplyWideningUpper(Vector128<int>    left, Vector128<int>    right) => MultiplyWideningUpper(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u64x2_extmul_high_u32x4 (v128_t a, v128_t b)</para>
        ///   <para>i64x2.extmul_high_i32x4_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  MultiplyWideningUpper(Vector128<uint>   left, Vector128<uint>   right) => MultiplyWideningUpper(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i16x8_extadd_pairwise_i8x16 (v128_t a)</para>
        ///   <para>i16x8.extadd_pairwise_i8x16_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  AddPairwiseWidening(Vector128<sbyte>  value) => AddPairwiseWidening(value);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_extadd_pairwise_u8x16 (v128_t a)</para>
        ///   <para>i16x8.extadd_pairwise_i8x16_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> AddPairwiseWidening(Vector128<byte>   value) => AddPairwiseWidening(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_extadd_pairwise_i16x8 (v128_t a)</para>
        ///   <para>i32x4.extadd_pairwise_i16x8_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    AddPairwiseWidening(Vector128<short>  value) => AddPairwiseWidening(value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_extadd_pairwise_u16x8 (v128_t a)</para>
        ///   <para>i32x4.extadd_pairwise_i16x8_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   AddPairwiseWidening(Vector128<ushort> value) => AddPairwiseWidening(value);

        // Saturating integer arithmetic

        /// <summary>
        ///   <para>v128_t wasm_i8x16_add_sat (v128_t a, v128_t b)</para>
        ///   <para>i8x16.add_sat_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  AddSaturate(Vector128<sbyte>  left, Vector128<sbyte>  right) => AddSaturate(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_add_sat (v128_t a, v128_t b)</para>
        ///   <para>i8x16.add_sat_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   AddSaturate(Vector128<byte>   left, Vector128<byte>   right) => AddSaturate(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_add_sat (v128_t a, v128_t b)</para>
        ///   <para>i16x8.add_sat_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  AddSaturate(Vector128<short>  left, Vector128<short>  right) => AddSaturate(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_add_sat (v128_t a, v128_t b)</para>
        ///   <para>i16x8.add_sat_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> AddSaturate(Vector128<ushort> left, Vector128<ushort> right) => AddSaturate(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_sub_sat (v128_t a, v128_t b)</para>
        ///   <para>i8x16.sub_sat_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  SubtractSaturate(Vector128<sbyte>  left, Vector128<sbyte>  right) => SubtractSaturate(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_sub_sat (v128_t a, v128_t b)</para>
        ///   <para>i8x16.sub_sat_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   SubtractSaturate(Vector128<byte>   left, Vector128<byte>   right) => SubtractSaturate(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_sub_sat (v128_t a, v128_t b)</para>
        ///   <para>i16x8.sub_sat_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  SubtractSaturate(Vector128<short>  left, Vector128<short>  right) => SubtractSaturate(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_sub_sat (v128_t a, v128_t b)</para>
        ///   <para>i16x8.sub_sat_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> SubtractSaturate(Vector128<ushort> left, Vector128<ushort> right) => SubtractSaturate(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i16x8_q15mulr_sat (v128_t a, v128_t b)</para>
        ///   <para>i16x8.q15mulr_sat_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short> MultiplyRoundedSaturateQ15(Vector128<short> left, Vector128<short> right) => MultiplyRoundedSaturateQ15(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_min (v128_t a, v128_t b)</para>
        ///   <para>i8x16.min_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  Min(Vector128<sbyte>  left, Vector128<sbyte>  right) => Min(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_min (v128_t a, v128_t b)</para>
        ///   <para>i8x16.min_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   Min(Vector128<byte>   left, Vector128<byte>   right) => Min(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_min (v128_t a, v128_t b)</para>
        ///   <para>i16x8.min_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Min(Vector128<short>  left, Vector128<short>  right) => Min(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_min (v128_t a, v128_t b)</para>
        ///   <para>i16x8.min_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Min(Vector128<ushort> left, Vector128<ushort> right) => Min(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_min (v128_t a, v128_t b)</para>
        ///   <para>i32x4.min_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Min(Vector128<int>    left, Vector128<int>    right) => Min(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_min (v128_t a, v128_t b)</para>
        ///   <para>i32x4.min_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Min(Vector128<uint>   left, Vector128<uint>   right) => Min(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_max (v128_t a, v128_t b)</para>
        ///   <para>i8x16.max_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  Max(Vector128<sbyte>  left, Vector128<sbyte>  right) => Max(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_max (v128_t a, v128_t b)</para>
        ///   <para>i8x16.max_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   Max(Vector128<byte>   left, Vector128<byte>   right) => Max(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_max (v128_t a, v128_t b)</para>
        ///   <para>i16x8.max_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Max(Vector128<short>  left, Vector128<short>  right) => Max(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_max (v128_t a, v128_t b)</para>
        ///   <para>i16x8.max_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Max(Vector128<ushort> left, Vector128<ushort> right) => Max(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_max (v128_t a, v128_t b)</para>
        ///   <para>i32x4.max_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Max(Vector128<int>    left, Vector128<int>    right) => Max(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_max (v128_t a, v128_t b)</para>
        ///   <para>i32x4.max_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Max(Vector128<uint>   left, Vector128<uint>   right) => Max(left, right);

        /// <summary>
        ///   <para>v128_t wasm_u8x16_avgr (v128_t a, v128_t b)</para>
        ///   <para>i8x16.avgr_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   AverageRounded(Vector128<byte>   left, Vector128<byte>   right) => AverageRounded(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_avgr (v128_t a, v128_t b)</para>
        ///   <para>i16x8.avgr_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> AverageRounded(Vector128<ushort> left, Vector128<ushort> right) => AverageRounded(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_abs (v128_t a)</para>
        ///   <para>i8x16.abs : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte> Abs(Vector128<sbyte> value) => Abs(value);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_abs (v128_t a)</para>
        ///   <para>i16x8.abs : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short> Abs(Vector128<short> value) => Abs(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_abs (v128_t a)</para>
        ///   <para>i32x4.abs : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>   Abs(Vector128<int>   value) => Abs(value);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_abs (v128_t a)</para>
        ///   <para>i64x2.abs : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>  Abs(Vector128<long>  value) => Abs(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_abs (v128_t a)</para>
        ///   <para>i32x4.abs : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>  Abs(Vector128<nint>  value) => Abs(value);

        // Bit shifts

        /// <summary>
        ///   <para>v128_t wasm_i8x16_shl (v128_t a, uint32_t b)</para>
        ///   <para>i8x16.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  ShiftLeft(Vector128<sbyte>  value, int count) => ShiftLeft(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i8x16_shl (v128_t a, uint32_t b)</para>
        ///   <para>i8x16.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   ShiftLeft(Vector128<byte>   value, int count) => ShiftLeft(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_shl (v128_t a, uint32_t b)</para>
        ///   <para>i16x8.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  ShiftLeft(Vector128<short>  value, int count) => ShiftLeft(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_shl (v128_t a, uint32_t b)</para>
        ///   <para>i16x8.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> ShiftLeft(Vector128<ushort> value, int count) => ShiftLeft(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_shl (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    ShiftLeft(Vector128<int>    value, int count) => ShiftLeft(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_shl (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   ShiftLeft(Vector128<uint>   value, int count) => ShiftLeft(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_shl (v128_t a, uint32_t b)</para>
        ///   <para>i64x2.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   ShiftLeft(Vector128<long>   value, int count) => ShiftLeft(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_shl (v128_t a, uint32_t b)</para>
        ///   <para>i64x2.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  ShiftLeft(Vector128<ulong>  value, int count) => ShiftLeft(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_shl (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   ShiftLeft(Vector128<nint>   value, int count) => ShiftLeft(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_shl (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shl : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  ShiftLeft(Vector128<nuint>  value, int count) => ShiftLeft(value, count);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_shr (v128_t a, uint32_t b)</para>
        ///   <para>i8x16.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  ShiftRightArithmetic(Vector128<sbyte>  value, int count) => ShiftRightArithmetic(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i8x16_shr (v128_t a, uint32_t b)</para>
        ///   <para>i8x16.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   ShiftRightArithmetic(Vector128<byte>   value, int count) => ShiftRightArithmetic(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_shr (v128_t a, uint32_t b)</para>
        ///   <para>i16x8.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  ShiftRightArithmetic(Vector128<short>  value, int count) => ShiftRightArithmetic(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_shr (v128_t a, uint32_t b)</para>
        ///   <para>i16x8.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> ShiftRightArithmetic(Vector128<ushort> value, int count) => ShiftRightArithmetic(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_shr (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    ShiftRightArithmetic(Vector128<int>    value, int count) => ShiftRightArithmetic(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_shr (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   ShiftRightArithmetic(Vector128<uint>   value, int count) => ShiftRightArithmetic(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_shr (v128_t a, uint32_t b)</para>
        ///   <para>i64x2.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   ShiftRightArithmetic(Vector128<long>   value, int count) => ShiftRightArithmetic(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_shr (v128_t a, uint32_t b)</para>
        ///   <para>i64x2.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  ShiftRightArithmetic(Vector128<ulong>  value, int count) => ShiftRightArithmetic(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_shr (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   ShiftRightArithmetic(Vector128<nint>   value, int count) => ShiftRightArithmetic(value, count);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_shr (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shr_s : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  ShiftRightArithmetic(Vector128<nuint>  value, int count) => ShiftRightArithmetic(value, count);

        /// <summary>
        ///   <para>v128_t wasm_u8x16_shr (v128_t a, uint32_t b)</para>
        ///   <para>i8x16.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  ShiftRightLogical(Vector128<sbyte>  value, int count) => ShiftRightLogical(value, count);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_shr (v128_t a, uint32_t b)</para>
        ///   <para>i8x16.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   ShiftRightLogical(Vector128<byte>   value, int count) => ShiftRightLogical(value, count);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_shr (v128_t a, uint32_t b)</para>
        ///   <para>i16x8.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  ShiftRightLogical(Vector128<short>  value, int count) => ShiftRightLogical(value, count);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_shr (v128_t a, uint32_t b)</para>
        ///   <para>i16x8.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> ShiftRightLogical(Vector128<ushort> value, int count) => ShiftRightLogical(value, count);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_shr (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    ShiftRightLogical(Vector128<int>    value, int count) => ShiftRightLogical(value, count);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_shr (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   ShiftRightLogical(Vector128<uint>   value, int count) => ShiftRightLogical(value, count);
        /// <summary>
        ///   <para>v128_t wasm_u64x2_shr (v128_t a, uint32_t b)</para>
        ///   <para>i64x2.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   ShiftRightLogical(Vector128<long>   value, int count) => ShiftRightLogical(value, count);
        /// <summary>
        ///   <para>v128_t wasm_u64x2_shr (v128_t a, uint32_t b)</para>
        ///   <para>i64x2.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  ShiftRightLogical(Vector128<ulong>  value, int count) => ShiftRightLogical(value, count);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_shr (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   ShiftRightLogical(Vector128<nint>   value, int count) => ShiftRightLogical(value, count);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_shr (v128_t a, uint32_t b)</para>
        ///   <para>i32x4.shr_u : [v128 i32] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  ShiftRightLogical(Vector128<nuint>  value, int count) => ShiftRightLogical(value, count);

        // Bitwise operations

        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  And(Vector128<sbyte>  left, Vector128<sbyte>  right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   And(Vector128<byte>   left, Vector128<byte>   right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  And(Vector128<short>  left, Vector128<short>  right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> And(Vector128<ushort> left, Vector128<ushort> right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    And(Vector128<int>    left, Vector128<int>    right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   And(Vector128<uint>   left, Vector128<uint>   right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   And(Vector128<long>   left, Vector128<long>   right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  And(Vector128<ulong>  left, Vector128<ulong>  right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  And(Vector128<float>  left, Vector128<float>  right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> And(Vector128<double> left, Vector128<double> right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   And(Vector128<nint>   left, Vector128<nint>   right) => And(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_and (v128_t a, v128_t b)</para>
        ///   <para>v128.and : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  And(Vector128<nuint>  left, Vector128<nuint>  right) => And(left, right);

        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  Or(Vector128<sbyte>  left, Vector128<sbyte>  right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   Or(Vector128<byte>   left, Vector128<byte>   right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Or(Vector128<short>  left, Vector128<short>  right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Or(Vector128<ushort> left, Vector128<ushort> right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Or(Vector128<int>    left, Vector128<int>    right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Or(Vector128<uint>   left, Vector128<uint>   right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   Or(Vector128<long>   left, Vector128<long>   right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  Or(Vector128<ulong>  left, Vector128<ulong>  right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Or(Vector128<float>  left, Vector128<float>  right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Or(Vector128<double> left, Vector128<double> right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   Or(Vector128<nint>   left, Vector128<nint>   right) => Or(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_or (v128_t a, v128_t b)</para>
        ///   <para>v128.or : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  Or(Vector128<nuint>  left, Vector128<nuint>  right) => Or(left, right);

        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  Xor(Vector128<sbyte>  left, Vector128<sbyte>  right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   Xor(Vector128<byte>   left, Vector128<byte>   right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Xor(Vector128<short>  left, Vector128<short>  right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Xor(Vector128<ushort> left, Vector128<ushort> right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Xor(Vector128<int>    left, Vector128<int>    right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Xor(Vector128<uint>   left, Vector128<uint>   right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   Xor(Vector128<long>   left, Vector128<long>   right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  Xor(Vector128<ulong>  left, Vector128<ulong>  right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Xor(Vector128<float>  left, Vector128<float>  right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Xor(Vector128<double> left, Vector128<double> right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   Xor(Vector128<nint>   left, Vector128<nint>   right) => Xor(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_xor (v128_t a, v128_t b)</para>
        ///   <para>v128.xor : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  Xor(Vector128<nuint>  left, Vector128<nuint>  right) => Xor(left, right);

        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  Not(Vector128<sbyte>  value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   Not(Vector128<byte>   value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  Not(Vector128<short>  value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> Not(Vector128<ushort> value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    Not(Vector128<int>    value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   Not(Vector128<uint>   value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   Not(Vector128<long>   value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  Not(Vector128<ulong>  value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Not(Vector128<float>  value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Not(Vector128<double> value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   Not(Vector128<nint>   value) => Not(value);
        /// <summary>
        ///   <para>v128_t wasm_v128_not (v128_t a)</para>
        ///   <para>v128.not : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  Not(Vector128<nuint>  value) => Not(value);

        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  AndNot(Vector128<sbyte>  left, Vector128<sbyte>  right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   AndNot(Vector128<byte>   left, Vector128<byte>   right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  AndNot(Vector128<short>  left, Vector128<short>  right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> AndNot(Vector128<ushort> left, Vector128<ushort> right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    AndNot(Vector128<int>    left, Vector128<int>    right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   AndNot(Vector128<uint>   left, Vector128<uint>   right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   AndNot(Vector128<long>   left, Vector128<long>   right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  AndNot(Vector128<ulong>  left, Vector128<ulong>  right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  AndNot(Vector128<float>  left, Vector128<float>  right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> AndNot(Vector128<double> left, Vector128<double> right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   AndNot(Vector128<nint>   left, Vector128<nint>   right) => AndNot(left, right);
        /// <summary>
        ///   <para>v128_t wasm_v128_andnot (v128_t a, v128_t b)</para>
        ///   <para>v128.andnot : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  AndNot(Vector128<nuint>  left, Vector128<nuint>  right) => AndNot(left, right);

        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  BitwiseSelect(Vector128<sbyte>  left, Vector128<sbyte>  right, Vector128<sbyte>  select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   BitwiseSelect(Vector128<byte>   left, Vector128<byte>   right, Vector128<byte>   select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  BitwiseSelect(Vector128<short>  left, Vector128<short>  right, Vector128<short>  select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> BitwiseSelect(Vector128<ushort> left, Vector128<ushort> right, Vector128<ushort> select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    BitwiseSelect(Vector128<int>    left, Vector128<int>    right, Vector128<int>    select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   BitwiseSelect(Vector128<uint>   left, Vector128<uint>   right, Vector128<uint>   select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   BitwiseSelect(Vector128<long>   left, Vector128<long>   right, Vector128<long>   select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  BitwiseSelect(Vector128<ulong>  left, Vector128<ulong>  right, Vector128<ulong>  select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  BitwiseSelect(Vector128<float>  left, Vector128<float>  right, Vector128<float>  select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> BitwiseSelect(Vector128<double> left, Vector128<double> right, Vector128<double> select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   BitwiseSelect(Vector128<nint>   left, Vector128<nint>   right, Vector128<nint>   select) => BitwiseSelect(left, right, select);
        /// <summary>
        ///   <para>v128_t wasm_v128_bitselect (v128_t a, v128_t b, v128_t mask)</para>
        ///   <para>v128.bitselect : [v128 v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  BitwiseSelect(Vector128<nuint>  left, Vector128<nuint>  right, Vector128<nuint>  select) => BitwiseSelect(left, right, select);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_popcnt (v128_t a)</para>
        ///   <para>i8x16.popcnt : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte> PopCount(Vector128<byte> value) => PopCount(value);

        // Boolean horizontal reductions

        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<sbyte>  value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<byte>   value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<short>  value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<ushort> value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<int>    value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<uint>   value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<long>   value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<ulong>  value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<float>  value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<double> value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<nint>   value) => AnyTrue(value);
        /// <summary>
        ///   <para>bool wasm_v128_any_true (v128_t a)</para>
        ///   <para>v128.any_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AnyTrue(Vector128<nuint>  value) => AnyTrue(value);

        /// <summary>
        ///   <para>bool wasm_i8x16_all_true (v128_t a)</para>
        ///   <para>i8x16.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<sbyte>  value) => AllTrue(value);
        /// <summary>
        ///   <para>bool wasm_i8x16_all_true (v128_t a)</para>
        ///   <para>i8x16.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<byte>   value) => AllTrue(value);
        /// <summary>
        ///   <para>bool wasm_i16x8_all_true (v128_t a)</para>
        ///   <para>i16x8.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<short>  value) => AllTrue(value);
        /// <summary>
        ///   <para>bool wasm_i16x8_all_true (v128_t a)</para>
        ///   <para>i16x8.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<ushort> value) => AllTrue(value);
        /// <summary>
        ///   <para>bool wasm_i32x4_all_true (v128_t a)</para>
        ///   <para>i32x4.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<int>    value) => AllTrue(value);
        /// <summary>
        ///   <para>bool wasm_i32x4_all_true (v128_t a)</para>
        ///   <para>i32x4.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<uint>   value) => AllTrue(value);
        /// <summary>
        ///   <para>bool wasm_i64x2_all_true (v128_t a)</para>
        ///   <para>i64x2.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<long>   value) => AllTrue(value);
        /// <summary>
        ///   <para>bool wasm_i64x2_all_true (v128_t a)</para>
        ///   <para>i64x2.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<ulong>  value) => AllTrue(value);
        /// <summary>
        ///   <para>bool wasm_i32x4_all_true (v128_t a)</para>
        ///   <para>i32x4.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<nint>   value) => AllTrue(value);
        /// <summary>
        ///   <para>bool wasm_i32x4_all_true (v128_t a)</para>
        ///   <para>i32x4.all_true : [v128] -> [i32]</para>
        /// </summary>
        public static bool AllTrue(Vector128<nuint>  value) => AllTrue(value);

        // Bitmask extraction

        /// <summary>
        ///   <para>uint32_t wasm_i8x16_bitmask (v128_t a)</para>
        ///   <para>i8x16.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<sbyte>  value) => Bitmask(value);
        /// <summary>
        ///   <para>uint32_t wasm_i8x16_bitmask (v128_t a)</para>
        ///   <para>i8x16.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<byte>   value) => Bitmask(value);
        /// <summary>
        ///   <para>uint32_t wasm_i16x8_bitmask (v128_t a)</para>
        ///   <para>i16x8.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<short>  value) => Bitmask(value);
        /// <summary>
        ///   <para>uint32_t wasm_i16x8_bitmask (v128_t a)</para>
        ///   <para>i16x8.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<ushort> value) => Bitmask(value);
        /// <summary>
        ///   <para>uint32_t wasm_i32x4_bitmask (v128_t a)</para>
        ///   <para>i32x4.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<int>    value) => Bitmask(value);
        /// <summary>
        ///   <para>uint32_t wasm_i32x4_bitmask (v128_t a)</para>
        ///   <para>i32x4.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<uint>   value) => Bitmask(value);
        /// <summary>
        ///   <para>uint32_t wasm_i64x2_bitmask (v128_t a)</para>
        ///   <para>i64x2.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<long>   value) => Bitmask(value);
        /// <summary>
        ///   <para>uint32_t wasm_i64x2_bitmask (v128_t a)</para>
        ///   <para>i64x2.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<ulong>  value) => Bitmask(value);
        /// <summary>
        ///   <para>uint32_t wasm_i32x4_bitmask (v128_t a)</para>
        ///   <para>i32x4.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<nint>   value) => Bitmask(value);
        /// <summary>
        ///   <para>uint32_t wasm_i32x4_bitmask (v128_t a)</para>
        ///   <para>i32x4.bitmask : [v128] -> [i32]</para>
        /// </summary>
        public static int Bitmask(Vector128<nuint>  value) => Bitmask(value);

        // Comparisons

        /// <summary>
        ///   <para>v128_t wasm_i8x16_eq (v128_t a, v128_t b)</para>
        ///   <para>i8x16.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  CompareEqual(Vector128<sbyte>  left, Vector128<sbyte>  right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i8x16_eq (v128_t a, v128_t b)</para>
        ///   <para>i8x16.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   CompareEqual(Vector128<byte>   left, Vector128<byte>   right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_eq (v128_t a, v128_t b)</para>
        ///   <para>i16x8.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  CompareEqual(Vector128<short>  left, Vector128<short>  right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_eq (v128_t a, v128_t b)</para>
        ///   <para>i16x8.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> CompareEqual(Vector128<ushort> left, Vector128<ushort> right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_eq (v128_t a, v128_t b)</para>
        ///   <para>i32x4.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    CompareEqual(Vector128<int>    left, Vector128<int>    right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_eq (v128_t a, v128_t b)</para>
        ///   <para>i32x4.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   CompareEqual(Vector128<uint>   left, Vector128<uint>   right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_eq (v128_t a, v128_t b)</para>
        ///   <para>i64x2.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   CompareEqual(Vector128<long>   left, Vector128<long>   right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_eq (v128_t a, v128_t b)</para>
        ///   <para>i64x2.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  CompareEqual(Vector128<ulong>  left, Vector128<ulong>  right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f32x4_eq (v128_t a, v128_t b)</para>
        ///   <para>f32x4.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  CompareEqual(Vector128<float>  left, Vector128<float>  right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_eq (v128_t a, v128_t b)</para>
        ///   <para>f64x2.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> CompareEqual(Vector128<double> left, Vector128<double> right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_eq (v128_t a, v128_t b)</para>
        ///   <para>i32x4.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   CompareEqual(Vector128<nint>   left, Vector128<nint>   right) => CompareEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_eq (v128_t a, v128_t b)</para>
        ///   <para>i32x4.eq : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  CompareEqual(Vector128<nuint>  left, Vector128<nuint>  right) => CompareEqual(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_ne (v128_t a, v128_t b)</para>
        ///   <para>i8x16.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  CompareNotEqual(Vector128<sbyte>  left, Vector128<sbyte>  right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i8x16_ne (v128_t a, v128_t b)</para>
        ///   <para>i8x16.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   CompareNotEqual(Vector128<byte>   left, Vector128<byte>   right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_ne (v128_t a, v128_t b)</para>
        ///   <para>i16x8.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  CompareNotEqual(Vector128<short>  left, Vector128<short>  right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_ne (v128_t a, v128_t b)</para>
        ///   <para>i16x8.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> CompareNotEqual(Vector128<ushort> left, Vector128<ushort> right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_ne (v128_t a, v128_t b)</para>
        ///   <para>i32x4.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    CompareNotEqual(Vector128<int>    left, Vector128<int>    right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_ne (v128_t a, v128_t b)</para>
        ///   <para>i32x4.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   CompareNotEqual(Vector128<uint>   left, Vector128<uint>   right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_ne (v128_t a, v128_t b)</para>
        ///   <para>i64x2.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   CompareNotEqual(Vector128<long>   left, Vector128<long>   right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_ne (v128_t a, v128_t b)</para>
        ///   <para>i64x2.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  CompareNotEqual(Vector128<ulong>  left, Vector128<ulong>  right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f32x4_ne (v128_t a, v128_t b)</para>
        ///   <para>f32x4.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  CompareNotEqual(Vector128<float>  left, Vector128<float>  right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_ne (v128_t a, v128_t b)</para>
        ///   <para>f64x2.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> CompareNotEqual(Vector128<double> left, Vector128<double> right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_ne (v128_t a, v128_t b)</para>
        ///   <para>i32x4.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   CompareNotEqual(Vector128<nint>   left, Vector128<nint>   right) => CompareNotEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_ne (v128_t a, v128_t b)</para>
        ///   <para>i32x4.ne : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  CompareNotEqual(Vector128<nuint>  left, Vector128<nuint>  right) => CompareNotEqual(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_lt (v128_t a, v128_t b)</para>
        ///   <para>i8x16.lt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  CompareLessThan(Vector128<sbyte>  left, Vector128<sbyte>  right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_lt (v128_t a, v128_t b)</para>
        ///   <para>i8x16.lt_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   CompareLessThan(Vector128<byte>   left, Vector128<byte>   right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_lt (v128_t a, v128_t b)</para>
        ///   <para>i16x8.lt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  CompareLessThan(Vector128<short>  left, Vector128<short>  right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_lt (v128_t a, v128_t b)</para>
        ///   <para>i16x8.lt_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> CompareLessThan(Vector128<ushort> left, Vector128<ushort> right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_lt (v128_t a, v128_t b)</para>
        ///   <para>i32x4.lt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    CompareLessThan(Vector128<int>    left, Vector128<int>    right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_lt (v128_t a, v128_t b)</para>
        ///   <para>i32x4.lt_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   CompareLessThan(Vector128<uint>   left, Vector128<uint>   right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_lt (v128_t a, v128_t b)</para>
        ///   <para>i64x2.lt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   CompareLessThan(Vector128<long>   left, Vector128<long>   right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>i64x2.lt_s : [v128 v128] -> [v128]</para>
        ///   <para>No unsigned i64x2 comparison instruction exists; the sign bit of each operand is flipped before the signed comparison.</para>
        /// </summary>
        public static Vector128<ulong>  CompareLessThan(Vector128<ulong>  left, Vector128<ulong>  right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f32x4_lt (v128_t a, v128_t b)</para>
        ///   <para>f32x4.lt : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  CompareLessThan(Vector128<float>  left, Vector128<float>  right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_lt (v128_t a, v128_t b)</para>
        ///   <para>f64x2.lt : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> CompareLessThan(Vector128<double> left, Vector128<double> right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_lt (v128_t a, v128_t b)</para>
        ///   <para>i32x4.lt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   CompareLessThan(Vector128<nint>   left, Vector128<nint>   right) => CompareLessThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_lt (v128_t a, v128_t b)</para>
        ///   <para>i32x4.lt_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  CompareLessThan(Vector128<nuint>  left, Vector128<nuint>  right) => CompareLessThan(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_le (v128_t a, v128_t b)</para>
        ///   <para>i8x16.le_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  CompareLessThanOrEqual(Vector128<sbyte>  left, Vector128<sbyte>  right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_le (v128_t a, v128_t b)</para>
        ///   <para>i8x16.le_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   CompareLessThanOrEqual(Vector128<byte>   left, Vector128<byte>   right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_le (v128_t a, v128_t b)</para>
        ///   <para>i16x8.le_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  CompareLessThanOrEqual(Vector128<short>  left, Vector128<short>  right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_le (v128_t a, v128_t b)</para>
        ///   <para>i16x8.le_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> CompareLessThanOrEqual(Vector128<ushort> left, Vector128<ushort> right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_le (v128_t a, v128_t b)</para>
        ///   <para>i32x4.le_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    CompareLessThanOrEqual(Vector128<int>    left, Vector128<int>    right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_le (v128_t a, v128_t b)</para>
        ///   <para>i32x4.le_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   CompareLessThanOrEqual(Vector128<uint>   left, Vector128<uint>   right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_le (v128_t a, v128_t b)</para>
        ///   <para>i64x2.le_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   CompareLessThanOrEqual(Vector128<long>   left, Vector128<long>   right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>i64x2.le_s : [v128 v128] -> [v128]</para>
        ///   <para>No unsigned i64x2 comparison instruction exists; the sign bit of each operand is flipped before the signed comparison.</para>
        /// </summary>
        public static Vector128<ulong>  CompareLessThanOrEqual(Vector128<ulong>  left, Vector128<ulong>  right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f32x4_le (v128_t a, v128_t b)</para>
        ///   <para>f32x4.le : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  CompareLessThanOrEqual(Vector128<float>  left, Vector128<float>  right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_le (v128_t a, v128_t b)</para>
        ///   <para>f64x2.le : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> CompareLessThanOrEqual(Vector128<double> left, Vector128<double> right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_le (v128_t a, v128_t b)</para>
        ///   <para>i32x4.le_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   CompareLessThanOrEqual(Vector128<nint>   left, Vector128<nint>   right) => CompareLessThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_le (v128_t a, v128_t b)</para>
        ///   <para>i32x4.le_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  CompareLessThanOrEqual(Vector128<nuint>  left, Vector128<nuint>  right) => CompareLessThanOrEqual(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_gt (v128_t a, v128_t b)</para>
        ///   <para>i8x16.gt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  CompareGreaterThan(Vector128<sbyte>  left, Vector128<sbyte>  right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_gt (v128_t a, v128_t b)</para>
        ///   <para>i8x16.gt_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   CompareGreaterThan(Vector128<byte>   left, Vector128<byte>   right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_gt (v128_t a, v128_t b)</para>
        ///   <para>i16x8.gt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  CompareGreaterThan(Vector128<short>  left, Vector128<short>  right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_gt (v128_t a, v128_t b)</para>
        ///   <para>i16x8.gt_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> CompareGreaterThan(Vector128<ushort> left, Vector128<ushort> right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_gt (v128_t a, v128_t b)</para>
        ///   <para>i32x4.gt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    CompareGreaterThan(Vector128<int>    left, Vector128<int>    right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_gt (v128_t a, v128_t b)</para>
        ///   <para>i32x4.gt_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   CompareGreaterThan(Vector128<uint>   left, Vector128<uint>   right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_gt (v128_t a, v128_t b)</para>
        ///   <para>i64x2.gt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   CompareGreaterThan(Vector128<long>   left, Vector128<long>   right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>i64x2.gt_s : [v128 v128] -> [v128]</para>
        ///   <para>No unsigned i64x2 comparison instruction exists; the sign bit of each operand is flipped before the signed comparison.</para>
        /// </summary>
        public static Vector128<ulong>  CompareGreaterThan(Vector128<ulong>  left, Vector128<ulong>  right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f32x4_gt (v128_t a, v128_t b)</para>
        ///   <para>f32x4.gt : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  CompareGreaterThan(Vector128<float>  left, Vector128<float>  right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_gt (v128_t a, v128_t b)</para>
        ///   <para>f64x2.gt : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> CompareGreaterThan(Vector128<double> left, Vector128<double> right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_gt (v128_t a, v128_t b)</para>
        ///   <para>i32x4.gt_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   CompareGreaterThan(Vector128<nint>   left, Vector128<nint>   right) => CompareGreaterThan(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_gt (v128_t a, v128_t b)</para>
        ///   <para>i32x4.gt_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  CompareGreaterThan(Vector128<nuint>  left, Vector128<nuint>  right) => CompareGreaterThan(left, right);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_ge (v128_t a, v128_t b)</para>
        ///   <para>i8x16.ge_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte>  CompareGreaterThanOrEqual(Vector128<sbyte>  left, Vector128<sbyte>  right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u8x16_ge (v128_t a, v128_t b)</para>
        ///   <para>i8x16.ge_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>   CompareGreaterThanOrEqual(Vector128<byte>   left, Vector128<byte>   right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_ge (v128_t a, v128_t b)</para>
        ///   <para>i16x8.ge_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  CompareGreaterThanOrEqual(Vector128<short>  left, Vector128<short>  right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_ge (v128_t a, v128_t b)</para>
        ///   <para>i16x8.ge_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> CompareGreaterThanOrEqual(Vector128<ushort> left, Vector128<ushort> right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_ge (v128_t a, v128_t b)</para>
        ///   <para>i32x4.ge_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    CompareGreaterThanOrEqual(Vector128<int>    left, Vector128<int>    right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_ge (v128_t a, v128_t b)</para>
        ///   <para>i32x4.ge_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   CompareGreaterThanOrEqual(Vector128<uint>   left, Vector128<uint>   right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_ge (v128_t a, v128_t b)</para>
        ///   <para>i64x2.ge_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   CompareGreaterThanOrEqual(Vector128<long>   left, Vector128<long>   right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>i64x2.ge_s : [v128 v128] -> [v128]</para>
        ///   <para>No unsigned i64x2 comparison instruction exists; the sign bit of each operand is flipped before the signed comparison.</para>
        /// </summary>
        public static Vector128<ulong>  CompareGreaterThanOrEqual(Vector128<ulong>  left, Vector128<ulong>  right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f32x4_ge (v128_t a, v128_t b)</para>
        ///   <para>f32x4.ge : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  CompareGreaterThanOrEqual(Vector128<float>  left, Vector128<float>  right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_ge (v128_t a, v128_t b)</para>
        ///   <para>f64x2.ge : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> CompareGreaterThanOrEqual(Vector128<double> left, Vector128<double> right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_ge (v128_t a, v128_t b)</para>
        ///   <para>i32x4.ge_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nint>   CompareGreaterThanOrEqual(Vector128<nint>   left, Vector128<nint>   right) => CompareGreaterThanOrEqual(left, right);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_ge (v128_t a, v128_t b)</para>
        ///   <para>i32x4.ge_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<nuint>  CompareGreaterThanOrEqual(Vector128<nuint>  left, Vector128<nuint>  right) => CompareGreaterThanOrEqual(left, right);

        // Load

        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<sbyte>  LoadVector128(sbyte*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<byte>   LoadVector128(byte*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<short>  LoadVector128(short*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<ushort> LoadVector128(ushort* address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<int>    LoadVector128(int*    address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<uint>   LoadVector128(uint*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<long>   LoadVector128(long*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<ulong>  LoadVector128(ulong*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<float>  LoadVector128(float*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<double> LoadVector128(double* address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<nint>   LoadVector128(nint*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load (const void *mem)</para>
        ///   <para>v128.load memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<nuint>  LoadVector128(nuint*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadVector128(address);
            }
        }

        /// <summary>
        ///   <para>v128_t wasm_v128_load32_zero (const void *mem)</para>
        ///   <para>v128.load32_zero memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<int>    LoadScalarVector128(int*    address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_zero (const void *mem)</para>
        ///   <para>v128.load32_zero memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<uint>   LoadScalarVector128(uint*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load64_zero (const void *mem)</para>
        ///   <para>v128.load64_zero memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<long>   LoadScalarVector128(long*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load64_zero (const void *mem)</para>
        ///   <para>v128.load64_zero memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<ulong>  LoadScalarVector128(ulong*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_zero (const void *mem)</para>
        ///   <para>v128.load32_zero memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<float>  LoadScalarVector128(float*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load64_zero (const void *mem)</para>
        ///   <para>v128.load64_zero memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<double> LoadScalarVector128(double* address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_zero (const void *mem)</para>
        ///   <para>v128.load32_zero memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<nint>   LoadScalarVector128(nint*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_zero (const void *mem)</para>
        ///   <para>v128.load32_zero memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<nuint>  LoadScalarVector128(nuint*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarVector128(address);
            }
        }

        /// <summary>
        ///   <para>v128_t wasm_v128_load8_splat (const void *mem)</para>
        ///   <para>v128.load8_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<sbyte>  LoadScalarAndSplatVector128(sbyte*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load8_splat (const void *mem)</para>
        ///   <para>v128.load8_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<byte>   LoadScalarAndSplatVector128(byte*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load16_splat (const void *mem)</para>
        ///   <para>v128.load16_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<short>  LoadScalarAndSplatVector128(short*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load16_splat (const void *mem)</para>
        ///   <para>v128.load16_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<ushort> LoadScalarAndSplatVector128(ushort* address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_splat (const void *mem)</para>
        ///   <para>v128.load32_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<int>    LoadScalarAndSplatVector128(int*    address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_splat (const void *mem)</para>
        ///   <para>v128.load32_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<uint>   LoadScalarAndSplatVector128(uint*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load64_splat (const void *mem)</para>
        ///   <para>v128.load64_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<long>   LoadScalarAndSplatVector128(long*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load64_splat (const void *mem)</para>
        ///   <para>v128.load64_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<ulong>  LoadScalarAndSplatVector128(ulong*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_splat (const void *mem)</para>
        ///   <para>v128.load32_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<float>  LoadScalarAndSplatVector128(float*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load64_splat (const void *mem)</para>
        ///   <para>v128.load64_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<double> LoadScalarAndSplatVector128(double* address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_splat (const void *mem)</para>
        ///   <para>v128.load32_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<nint>   LoadScalarAndSplatVector128(nint*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_splat (const void *mem)</para>
        ///   <para>v128.load32_splat memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<nuint>  LoadScalarAndSplatVector128(nuint*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndSplatVector128(address);
            }
        }

        /// <summary>
        ///   <para>v128_t wasm_v128_load8_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load8_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<sbyte>  LoadScalarAndInsert(sbyte*  address, Vector128<sbyte>  vector, [ConstantExpected(Max = (byte)(15))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx16
        /// <summary>
        ///   <para>v128_t wasm_v128_load8_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load8_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<byte>   LoadScalarAndInsert(byte*   address, Vector128<byte>   vector, [ConstantExpected(Max = (byte)(15))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx16
        /// <summary>
        ///   <para>v128_t wasm_v128_load16_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load16_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<short>  LoadScalarAndInsert(short*  address, Vector128<short>  vector, [ConstantExpected(Max = (byte)(7))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx8
        /// <summary>
        ///   <para>v128_t wasm_v128_load16_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load16_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<ushort> LoadScalarAndInsert(ushort* address, Vector128<ushort> vector, [ConstantExpected(Max = (byte)(7))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx8
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load32_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<int>    LoadScalarAndInsert(int*    address, Vector128<int>    vector, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx4
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load32_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<uint>   LoadScalarAndInsert(uint*   address, Vector128<uint>   vector, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx4
        /// <summary>
        ///   <para>v128_t wasm_v128_load64_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load64_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<long>   LoadScalarAndInsert(long*   address, Vector128<long>   vector, [ConstantExpected(Max = (byte)(1))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx2
        /// <summary>
        ///   <para>v128_t wasm_v128_load64_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load64_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<ulong>  LoadScalarAndInsert(ulong*  address, Vector128<ulong>  vector, [ConstantExpected(Max = (byte)(1))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx2
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load32_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<float>  LoadScalarAndInsert(float*  address, Vector128<float>  vector, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx4
        /// <summary>
        ///   <para>v128_t wasm_v128_load64_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load64_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<double> LoadScalarAndInsert(double* address, Vector128<double> vector, [ConstantExpected(Max = (byte)(1))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx2
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load32_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<nint>   LoadScalarAndInsert(nint*   address, Vector128<nint>   vector, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx4
        /// <summary>
        ///   <para>v128_t wasm_v128_load32_lane (const void *mem, v128_t vec, int i)</para>
        ///   <para>v128.load32_lane memarg laneidx : [i32 v128] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<nuint>  LoadScalarAndInsert(nuint*  address, Vector128<nuint>  vector, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadScalarAndInsert(address, vector, index);
            }
        } // takes ImmLaneIdx4

        // Store

        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(sbyte*  address, Vector128<sbyte>  source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(byte*   address, Vector128<byte>   source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(short*  address, Vector128<short>  source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(ushort* address, Vector128<ushort> source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(int*    address, Vector128<int>    source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(uint*   address, Vector128<uint>   source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(long*   address, Vector128<long>   source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(ulong*  address, Vector128<ulong>  source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(float*  address, Vector128<float>  source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(double* address, Vector128<double> source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(nint*   address, Vector128<nint>   source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store (void *mem, v128_t a)</para>
        ///   <para>v128.store memarg : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void Store(nuint*  address, Vector128<nuint>  source)
        {
            // SAFETY: To be audited
            unsafe
            {
                Store(address, source);
            }
        }

        /// <summary>
        ///   <para>void wasm_v128_store8_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store8_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(sbyte*  address, Vector128<sbyte>  source, [ConstantExpected(Max = (byte)(15))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx16
        /// <summary>
        ///   <para>void wasm_v128_store8_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store8_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(byte*   address, Vector128<byte>   source, [ConstantExpected(Max = (byte)(15))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx16
        /// <summary>
        ///   <para>void wasm_v128_store16_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store16_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(short*  address, Vector128<short>  source, [ConstantExpected(Max = (byte)(7))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx8
        /// <summary>
        ///   <para>void wasm_v128_store16_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store16_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(ushort* address, Vector128<ushort> source, [ConstantExpected(Max = (byte)(7))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx8
        /// <summary>
        ///   <para>void wasm_v128_store32_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store32_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(int*    address, Vector128<int>    source, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx4
        /// <summary>
        ///   <para>void wasm_v128_store32_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store32_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(uint*   address, Vector128<uint>   source, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx4
        /// <summary>
        ///   <para>void wasm_v128_store64_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store64_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(long*   address, Vector128<long>   source, [ConstantExpected(Max = (byte)(1))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx2
        /// <summary>
        ///   <para>void wasm_v128_store64_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store64_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(ulong*  address, Vector128<ulong>  source, [ConstantExpected(Max = (byte)(1))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx2
        /// <summary>
        ///   <para>void wasm_v128_store32_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store32_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(float*  address, Vector128<float>  source, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx4
        /// <summary>
        ///   <para>void wasm_v128_store64_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store64_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(double* address, Vector128<double> source, [ConstantExpected(Max = (byte)(1))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        } // takes ImmLaneIdx2
        /// <summary>
        ///   <para>void wasm_v128_store32_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store32_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(nint*   address, Vector128<nint>   source, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        }
        /// <summary>
        ///   <para>void wasm_v128_store32_lane (void *mem, v128_t vec, int i)</para>
        ///   <para>v128.store32_lane memarg laneidx : [i32 v128] -> []</para>
        /// </summary>
        public static unsafe void StoreSelectedScalar(nuint*  address, Vector128<nuint>  source, [ConstantExpected(Max = (byte)(3))] byte index)
        {
            // SAFETY: To be audited
            unsafe
            {
                StoreSelectedScalar(address, source, index);
            }
        }

        /// <summary>
        ///   <para>v128_t wasm_i16x8_load8x8 (const void *mem)</para>
        ///   <para>v128.load8x8_s memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<short>  LoadWideningVector128(sbyte*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadWideningVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_u16x8_load8x8 (const void *mem)</para>
        ///   <para>v128.load8x8_u memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<ushort> LoadWideningVector128(byte*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadWideningVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_i32x4_load16x4 (const void *mem)</para>
        ///   <para>v128.load16x4_s memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<int>    LoadWideningVector128(short*  address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadWideningVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_u32x4_load16x4 (const void *mem)</para>
        ///   <para>v128.load16x4_u memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<uint>   LoadWideningVector128(ushort* address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadWideningVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_i64x2_load32x2 (const void *mem)</para>
        ///   <para>v128.load32x2_s memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<long>   LoadWideningVector128(int*    address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadWideningVector128(address);
            }
        }
        /// <summary>
        ///   <para>v128_t wasm_u64x2_load32x2 (const void *mem)</para>
        ///   <para>v128.load32x2_u memarg : [i32] -> [v128]</para>
        /// </summary>
        public static unsafe Vector128<ulong>  LoadWideningVector128(uint*   address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return LoadWideningVector128(address);
            }
        }

        // Floating-point sign bit operations

        /// <summary>
        ///   <para>v128_t wasm_f32x4_neg (v128_t a)</para>
        ///   <para>f32x4.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Negate(Vector128<float>  value) => Negate(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_neg (v128_t a)</para>
        ///   <para>f64x2.neg : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Negate(Vector128<double> value) => Negate(value);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_abs (v128_t a)</para>
        ///   <para>f32x4.abs : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Abs(Vector128<float>  value) => Abs(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_abs (v128_t a)</para>
        ///   <para>f64x2.abs : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Abs(Vector128<double> value) => Abs(value);

        // Floating-point min and max

        /// <summary>
        ///   <para>v128_t wasm_f32x4_min (v128_t a, v128_t b)</para>
        ///   <para>f32x4.min : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Min(Vector128<float>  left, Vector128<float>  right) => Min(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_min (v128_t a, v128_t b)</para>
        ///   <para>f64x2.min : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Min(Vector128<double> left, Vector128<double> right) => Min(left, right);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_max (v128_t a, v128_t b)</para>
        ///   <para>f32x4.max : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Max(Vector128<float>  left, Vector128<float>  right) => Max(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_max (v128_t a, v128_t b)</para>
        ///   <para>f64x2.max : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Max(Vector128<double> left, Vector128<double> right) => Max(left, right);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_pmin (v128_t a, v128_t b)</para>
        ///   <para>f32x4.pmin : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  PseudoMin(Vector128<float>  left, Vector128<float>  right) => PseudoMin(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_pmin (v128_t a, v128_t b)</para>
        ///   <para>f64x2.pmin : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> PseudoMin(Vector128<double> left, Vector128<double> right) => PseudoMin(left, right);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_pmax (v128_t a, v128_t b)</para>
        ///   <para>f32x4.pmax : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  PseudoMax(Vector128<float>  left, Vector128<float>  right) => PseudoMax(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_pmax (v128_t a, v128_t b)</para>
        ///   <para>f64x2.pmax : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> PseudoMax(Vector128<double> left, Vector128<double> right) => PseudoMax(left, right);

        // Floating-point arithmetic

        /// <summary>
        ///   <para>v128_t wasm_f32x4_add (v128_t a, v128_t b)</para>
        ///   <para>f32x4.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Add(Vector128<float>  left, Vector128<float>  right) => Add(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_add (v128_t a, v128_t b)</para>
        ///   <para>f64x2.add : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Add(Vector128<double> left, Vector128<double> right) => Add(left, right);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_sub (v128_t a, v128_t b)</para>
        ///   <para>f32x4.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Subtract(Vector128<float>  left, Vector128<float>  right) => Subtract(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_sub (v128_t a, v128_t b)</para>
        ///   <para>f64x2.sub : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Subtract(Vector128<double> left, Vector128<double> right) => Subtract(left, right);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_div (v128_t a, v128_t b)</para>
        ///   <para>f32x4.div : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Divide(Vector128<float>  left, Vector128<float>  right) => Divide(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_div (v128_t a, v128_t b)</para>
        ///   <para>f64x2.div : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Divide(Vector128<double> left, Vector128<double> right) => Divide(left, right);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_mul (v128_t a, v128_t b)</para>
        ///   <para>f32x4.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Multiply(Vector128<float>  left, Vector128<float>  right) => Multiply(left, right);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_mul (v128_t a, v128_t b)</para>
        ///   <para>f64x2.mul : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Multiply(Vector128<double> left, Vector128<double> right) => Multiply(left, right);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_sqrt (v128_t a)</para>
        ///   <para>f32x4.sqrt : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Sqrt(Vector128<float>  value) => Sqrt(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_sqrt (v128_t a)</para>
        ///   <para>f64x2.sqrt : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Sqrt(Vector128<double> value) => Sqrt(value);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_ceil (v128_t a)</para>
        ///   <para>f32x4.ceil : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Ceiling(Vector128<float>  value) => Ceiling(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_ceil (v128_t a)</para>
        ///   <para>f64x2.ceil : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Ceiling(Vector128<double> value) => Ceiling(value);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_floor (v128_t a)</para>
        ///   <para>f32x4.floor : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Floor(Vector128<float>  value) => Floor(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_floor (v128_t a)</para>
        ///   <para>f64x2.floor : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Floor(Vector128<double> value) => Floor(value);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_trunc (v128_t a)</para>
        ///   <para>f32x4.trunc : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  Truncate(Vector128<float>  value) => Truncate(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_trunc (v128_t a)</para>
        ///   <para>f64x2.trunc : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> Truncate(Vector128<double> value) => Truncate(value);

        /// <summary>
        ///   <para>v128_t wasm_f32x4_nearest (v128_t a)</para>
        ///   <para>f32x4.nearest : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float>  RoundToNearest(Vector128<float>  value) => RoundToNearest(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_nearest (v128_t a)</para>
        ///   <para>f64x2.nearest : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> RoundToNearest(Vector128<double> value) => RoundToNearest(value);

        // Conversions

        /// <summary>
        ///   <para>v128_t wasm_f32x4_convert_i32x4 (v128_t a)</para>
        ///   <para>f32x4.convert_i32x4_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float> ConvertToSingle(Vector128<int>    value) => ConvertToSingle(value);
        /// <summary>
        ///   <para>v128_t wasm_f32x4_convert_u32x4 (v128_t a)</para>
        ///   <para>f32x4.convert_i32x4_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float> ConvertToSingle(Vector128<uint>   value) => ConvertToSingle(value);
        /// <summary>
        ///   <para>v128_t wasm_f32x4_demote_f64x2_zero (v128_t a)</para>
        ///   <para>f32x4.demote_f64x2_zero : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<float> ConvertToSingle(Vector128<double> value) => ConvertToSingle(value);

        /// <summary>
        ///   <para>v128_t wasm_f64x2_convert_low_i32x4 (v128_t a)</para>
        ///   <para>f64x2.convert_low_i32x4_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> ConvertToDoubleLower(Vector128<int>   value) => ConvertToDoubleLower(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_convert_low_u32x4 (v128_t a)</para>
        ///   <para>f64x2.convert_low_i32x4_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> ConvertToDoubleLower(Vector128<uint>  value) => ConvertToDoubleLower(value);
        /// <summary>
        ///   <para>v128_t wasm_f64x2_promote_low_f32x4 (v128_t a)</para>
        ///   <para>f64x2.promote_low_f32x4 : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<double> ConvertToDoubleLower(Vector128<float> value) => ConvertToDoubleLower(value);

        /// <summary>
        ///   <para>v128_t wasm_i32x4_trunc_sat_f32x4 (v128_t a)</para>
        ///   <para>i32x4.trunc_sat_f32x4_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>  ConvertToInt32Saturate(Vector128<float> value) => ConvertToInt32Saturate(value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_trunc_sat_f32x4 (v128_t a)</para>
        ///   <para>i32x4.trunc_sat_f32x4_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint> ConvertToUInt32Saturate(Vector128<float> value) => ConvertToUInt32Saturate(value);

        /// <summary>
        ///   <para>v128_t wasm_i32x4_trunc_sat_f64x2_zero (v128_t a)</para>
        ///   <para>i32x4.trunc_sat_f64x2_s_zero : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>  ConvertToInt32Saturate(Vector128<double> value) => ConvertToInt32Saturate(value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_trunc_sat_f64x2_zero (v128_t a)</para>
        ///   <para>i32x4.trunc_sat_f64x2_u_zero : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint> ConvertToUInt32Saturate(Vector128<double> value) => ConvertToUInt32Saturate(value);

        /// <summary>
        ///   <para>v128_t wasm_i8x16_narrow_i16x8 (v128_t a, v128_t b)</para>
        ///   <para>i8x16.narrow_i16x8_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<sbyte> ConvertNarrowingSaturateSigned(Vector128<short> lower, Vector128<short> upper) => ConvertNarrowingSaturateSigned(lower, upper);

        /// <summary>
        ///   <para>v128_t wasm_i16x8_narrow_i32x4 (v128_t a, v128_t b)</para>
        ///   <para>i16x8.narrow_i32x4_s : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short> ConvertNarrowingSaturateSigned(Vector128<int>   lower, Vector128<int>   upper) => ConvertNarrowingSaturateSigned(lower, upper);

        /// <summary>
        ///   <para>v128_t wasm_u8x16_narrow_i16x8 (v128_t a, v128_t b)</para>
        ///   <para>i8x16.narrow_i16x8_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<byte>  ConvertNarrowingSaturateUnsigned(Vector128<short> lower, Vector128<short> upper) => ConvertNarrowingSaturateUnsigned(lower, upper);

        /// <summary>
        ///   <para>v128_t wasm_u16x8_narrow_i32x4 (v128_t a, v128_t b)</para>
        ///   <para>i16x8.narrow_i32x4_u : [v128 v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> ConvertNarrowingSaturateUnsigned(Vector128<int>  lower, Vector128<int>   upper) => ConvertNarrowingSaturateUnsigned(lower, upper);

        /// <summary>
        ///   <para>v128_t wasm_i16x8_extend_low_i8x16 (v128_t a)</para>
        ///   <para>i16x8.extend_low_i8x16_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  SignExtendWideningLower(Vector128<sbyte>  value) => SignExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_extend_low_i8x16 (v128_t a)</para>
        ///   <para>i16x8.extend_low_i8x16_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> SignExtendWideningLower(Vector128<byte>   value) => SignExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_extend_low_i16x8 (v128_t a)</para>
        ///   <para>i32x4.extend_low_i16x8_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    SignExtendWideningLower(Vector128<short>  value) => SignExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_extend_low_i16x8 (v128_t a)</para>
        ///   <para>i32x4.extend_low_i16x8_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   SignExtendWideningLower(Vector128<ushort> value) => SignExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_extend_low_i32x4 (v128_t a)</para>
        ///   <para>i64x2.extend_low_i32x4_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   SignExtendWideningLower(Vector128<int>    value) => SignExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_extend_low_i32x4 (v128_t a)</para>
        ///   <para>i64x2.extend_low_i32x4_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  SignExtendWideningLower(Vector128<uint>   value) => SignExtendWideningLower(value);

        /// <summary>
        ///   <para>v128_t wasm_i16x8_extend_high_i8x16 (v128_t a)</para>
        ///   <para>i16x8.extend_high_i8x16_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  SignExtendWideningUpper(Vector128<sbyte>  value) => SignExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_i16x8_extend_high_i8x16 (v128_t a)</para>
        ///   <para>i16x8.extend_high_i8x16_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> SignExtendWideningUpper(Vector128<byte>   value) => SignExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_extend_high_i16x8 (v128_t a)</para>
        ///   <para>i32x4.extend_high_i16x8_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    SignExtendWideningUpper(Vector128<short>  value) => SignExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_i32x4_extend_high_i16x8 (v128_t a)</para>
        ///   <para>i32x4.extend_high_i16x8_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   SignExtendWideningUpper(Vector128<ushort> value) => SignExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_extend_high_i32x4 (v128_t a)</para>
        ///   <para>i64x2.extend_high_i32x4_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   SignExtendWideningUpper(Vector128<int>    value) => SignExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_i64x2_extend_high_i32x4 (v128_t a)</para>
        ///   <para>i64x2.extend_high_i32x4_s : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  SignExtendWideningUpper(Vector128<uint>   value) => SignExtendWideningUpper(value);

        /// <summary>
        ///   <para>v128_t wasm_u16x8_extend_low_u8x16 (v128_t a)</para>
        ///   <para>i16x8.extend_low_i8x16_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  ZeroExtendWideningLower(Vector128<sbyte>  value) => ZeroExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_extend_low_u8x16 (v128_t a)</para>
        ///   <para>i16x8.extend_low_i8x16_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> ZeroExtendWideningLower(Vector128<byte>   value) => ZeroExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_extend_low_u16x8 (v128_t a)</para>
        ///   <para>i32x4.extend_low_i16x8_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    ZeroExtendWideningLower(Vector128<short>  value) => ZeroExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_extend_low_u16x8 (v128_t a)</para>
        ///   <para>i32x4.extend_low_i16x8_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   ZeroExtendWideningLower(Vector128<ushort> value) => ZeroExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_u64x2_extend_low_u32x4 (v128_t a)</para>
        ///   <para>i64x2.extend_low_i32x4_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   ZeroExtendWideningLower(Vector128<int>    value) => ZeroExtendWideningLower(value);
        /// <summary>
        ///   <para>v128_t wasm_u64x2_extend_low_u32x4 (v128_t a)</para>
        ///   <para>i64x2.extend_low_i32x4_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  ZeroExtendWideningLower(Vector128<uint>   value) => ZeroExtendWideningLower(value);

        /// <summary>
        ///   <para>v128_t wasm_u16x8_extend_high_u8x16 (v128_t a)</para>
        ///   <para>i16x8.extend_high_i8x16_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<short>  ZeroExtendWideningUpper(Vector128<sbyte>  value) => ZeroExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_u16x8_extend_high_u8x16 (v128_t a)</para>
        ///   <para>i16x8.extend_high_i8x16_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ushort> ZeroExtendWideningUpper(Vector128<byte>   value) => ZeroExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_extend_high_u16x8 (v128_t a)</para>
        ///   <para>i32x4.extend_high_i16x8_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<int>    ZeroExtendWideningUpper(Vector128<short>  value) => ZeroExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_u32x4_extend_high_u16x8 (v128_t a)</para>
        ///   <para>i32x4.extend_high_i16x8_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<uint>   ZeroExtendWideningUpper(Vector128<ushort> value) => ZeroExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_u64x2_extend_high_u32x4 (v128_t a)</para>
        ///   <para>i64x2.extend_high_i32x4_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<long>   ZeroExtendWideningUpper(Vector128<int>    value) => ZeroExtendWideningUpper(value);
        /// <summary>
        ///   <para>v128_t wasm_u64x2_extend_high_u32x4 (v128_t a)</para>
        ///   <para>i64x2.extend_high_i32x4_u : [v128] -> [v128]</para>
        /// </summary>
        public static Vector128<ulong>  ZeroExtendWideningUpper(Vector128<uint>   value) => ZeroExtendWideningUpper(value);
    }
}
