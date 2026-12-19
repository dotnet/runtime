// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace System.Numerics.Tensors
{
    public static partial class TensorPrimitives
    {
        /// <summary>Computes the element-wise result of <c>(<paramref name="x" /> * <paramref name="y" />) + <paramref name="addend" /></c> for the specified tensors of numbers.</summary>
        /// <param name="x">The first tensor, represented as a span.</param>
        /// <param name="y">The second tensor, represented as a span.</param>
        /// <param name="addend">The third tensor, represented as a span.</param>
        /// <param name="destination">The destination tensor, represented as a span.</param>
        /// <exception cref="ArgumentException">Length of <paramref name="x" /> must be same as length of <paramref name="y" /> and length of <paramref name="addend" />.</exception>
        /// <exception cref="ArgumentException">Destination is too short.</exception>
        /// <exception cref="ArgumentException"><paramref name="x"/> and <paramref name="destination"/> reference overlapping memory locations and do not begin at the same location.</exception>
        /// <exception cref="ArgumentException"><paramref name="y"/> and <paramref name="destination"/> reference overlapping memory locations and do not begin at the same location.</exception>
        /// <exception cref="ArgumentException"><paramref name="addend"/> and <paramref name="destination"/> reference overlapping memory locations and do not begin at the same location.</exception>
        /// <remarks>
        /// <para>
        /// This method effectively computes <c><paramref name="destination" />[i] = (<paramref name="x" />[i] * <paramref name="y" />[i]) + <paramref name="addend" />[i]</c>.
        /// </para>
        /// <para>
        /// If either of the element-wise input values is equal to <see cref="IFloatingPointIeee754{TSelf}.NaN"/>, the resulting element-wise value is also NaN.
        /// </para>
        /// <para>
        /// This computes (<paramref name="x"/> * <paramref name="y"/>) as if to infinite precision, adds <paramref name="addend"/> to that result as if to
        /// infinite precision, and finally rounds to the nearest representable value. This differs from the non-fused sequence which would compute
        /// (<paramref name="x"/> * <paramref name="y"/>) as if to infinite precision, round the result to the nearest representable value, add <paramref name="addend"/> to the
        /// rounded result as if to infinite precision, and finally round to the nearest representable value.
        /// </para>
        /// </remarks>
        public static void FusedMultiplyAdd<T>(ReadOnlySpan<T> x, ReadOnlySpan<T> y, ReadOnlySpan<T> addend, Span<T> destination)
            where T : IFloatingPointIeee754<T>
        {
            if (typeof(T) == typeof(Half) && TryTernaryInvokeHalfAsInt16<T, HalfFusedMultiplyAddOperator>(x, y, addend, destination))
            {
                return;
            }

            InvokeSpanSpanSpanIntoSpan<T, FusedMultiplyAddOperator<T>>(x, y, addend, destination);
        }

        /// <summary>Computes the element-wise result of <c>(<paramref name="x" /> * <paramref name="y" />) + <paramref name="addend" /></c> for the specified tensors of numbers.</summary>
        /// <param name="x">The first tensor, represented as a span.</param>
        /// <param name="y">The second tensor, represented as a span.</param>
        /// <param name="addend">The third tensor, represented as a scalar.</param>
        /// <param name="destination">The destination tensor, represented as a span.</param>
        /// <exception cref="ArgumentException">Length of <paramref name="x" /> must be same as length of <paramref name="y" />.</exception>
        /// <exception cref="ArgumentException">Destination is too short.</exception>
        /// <exception cref="ArgumentException"><paramref name="x"/> and <paramref name="destination"/> reference overlapping memory locations and do not begin at the same location.</exception>
        /// <exception cref="ArgumentException"><paramref name="y"/> and <paramref name="destination"/> reference overlapping memory locations and do not begin at the same location.</exception>
        /// <remarks>
        /// <para>
        /// This method effectively computes <c><paramref name="destination" />[i] = (<paramref name="x" />[i] * <paramref name="y" />[i]) + <paramref name="addend" /></c>.
        /// It corresponds to the <c>axpy</c> method defined by <c>BLAS1</c>.
        /// </para>
        /// <para>
        /// If either of the element-wise input values is equal to <see cref="IFloatingPointIeee754{TSelf}.NaN"/>, the resulting element-wise value is also NaN.
        /// </para>
        /// <para>
        /// This computes (<paramref name="x"/> * <paramref name="y"/>) as if to infinite precision, adds <paramref name="addend"/> to that result as if to
        /// infinite precision, and finally rounds to the nearest representable value. This differs from the non-fused sequence which would compute
        /// (<paramref name="x"/> * <paramref name="y"/>) as if to infinite precision, round the result to the nearest representable value, add <paramref name="addend"/> to the
        /// rounded result as if to infinite precision, and finally round to the nearest representable value.
        /// </para>
        /// </remarks>
        public static void FusedMultiplyAdd<T>(ReadOnlySpan<T> x, ReadOnlySpan<T> y, T addend, Span<T> destination)
            where T : IFloatingPointIeee754<T>
        {
            if (typeof(T) == typeof(Half) && TryTernaryInvokeHalfAsInt16<T, HalfFusedMultiplyAddOperator>(x, y, addend, destination))
            {
                return;
            }

            InvokeSpanSpanScalarIntoSpan<T, FusedMultiplyAddOperator<T>>(x, y, addend, destination);
        }

        /// <summary>Computes the element-wise result of <c>(<paramref name="x" /> * <paramref name="y" />) + <paramref name="addend" /></c> for the specified tensors of numbers.</summary>
        /// <param name="x">The first tensor, represented as a span.</param>
        /// <param name="y">The second tensor, represented as a scalar.</param>
        /// <param name="addend">The third tensor, represented as a span.</param>
        /// <param name="destination">The destination tensor, represented as a span.</param>
        /// <exception cref="ArgumentException">Length of <paramref name="x" /> must be same as length of <paramref name="addend" />.</exception>
        /// <exception cref="ArgumentException">Destination is too short.</exception>
        /// <exception cref="ArgumentException"><paramref name="x"/> and <paramref name="destination"/> reference overlapping memory locations and do not begin at the same location.</exception>
        /// <exception cref="ArgumentException"><paramref name="addend"/> and <paramref name="destination"/> reference overlapping memory locations and do not begin at the same location.</exception>
        /// <remarks>
        /// <para>
        /// This method effectively computes <c><paramref name="destination" />[i] = (<paramref name="x" />[i] * <paramref name="y" />) + <paramref name="addend" />[i]</c>.
        /// </para>
        /// <para>
        /// If either of the element-wise input values is equal to <see cref="IFloatingPointIeee754{TSelf}.NaN"/>, the resulting element-wise value is also NaN.
        /// </para>
        /// <para>
        /// This computes (<paramref name="x"/> * <paramref name="y"/>) as if to infinite precision, adds <paramref name="addend"/> to that result as if to
        /// infinite precision, and finally rounds to the nearest representable value. This differs from the non-fused sequence which would compute
        /// (<paramref name="x"/> * <paramref name="y"/>) as if to infinite precision, round the result to the nearest representable value, add <paramref name="addend"/> to the
        /// rounded result as if to infinite precision, and finally round to the nearest representable value.
        /// </para>
        /// </remarks>
        public static void FusedMultiplyAdd<T>(ReadOnlySpan<T> x, T y, ReadOnlySpan<T> addend, Span<T> destination)
            where T : IFloatingPointIeee754<T>
        {
            if (typeof(T) == typeof(Half) && TryTernaryInvokeHalfAsInt16<T, HalfFusedMultiplyAddOperator>(x, y, addend, destination))
            {
                return;
            }

            InvokeSpanScalarSpanIntoSpan<T, FusedMultiplyAddOperator<T>>(x, y, addend, destination);
        }

        /// <summary>(x * y) + z</summary>
        private readonly struct FusedMultiplyAddOperator<T> : ITernaryOperator<T> where T : IFloatingPointIeee754<T>
        {
            public static bool Vectorizable => true;

            public static T Invoke(T x, T y, T z) => T.FusedMultiplyAdd(x, y, z);

            public static Vector128<T> Invoke(Vector128<T> x, Vector128<T> y, Vector128<T> z)
            {
                if (typeof(T) == typeof(double))
                {
                    return Vector128.FusedMultiplyAdd(x.AsDouble(), y.AsDouble(), z.AsDouble()).As<double, T>();
                }
                else
                {
                    Debug.Assert(typeof(T) == typeof(float));
                    return Vector128.FusedMultiplyAdd(x.AsSingle(), y.AsSingle(), z.AsSingle()).As<float, T>();
                }
            }

            public static Vector256<T> Invoke(Vector256<T> x, Vector256<T> y, Vector256<T> z)
            {
                if (typeof(T) == typeof(double))
                {
                    return Vector256.FusedMultiplyAdd(x.AsDouble(), y.AsDouble(), z.AsDouble()).As<double, T>();
                }
                else
                {
                    Debug.Assert(typeof(T) == typeof(float));
                    return Vector256.FusedMultiplyAdd(x.AsSingle(), y.AsSingle(), z.AsSingle()).As<float, T>();
                }
            }

            public static Vector512<T> Invoke(Vector512<T> x, Vector512<T> y, Vector512<T> z)
            {
                if (typeof(T) == typeof(double))
                {
                    return Vector512.FusedMultiplyAdd(x.AsDouble(), y.AsDouble(), z.AsDouble()).As<double, T>();
                }
                else
                {
                    Debug.Assert(typeof(T) == typeof(float));
                    return Vector512.FusedMultiplyAdd(x.AsSingle(), y.AsSingle(), z.AsSingle()).As<float, T>();
                }
            }
        }

        /// <summary>(x * y) + z for <see cref="Half"/> values widened to <see cref="float"/>, correctly rounded once narrowed to <see cref="Half"/>.</summary>
        /// <remarks>
        /// See S. Boldo and G. Melquiond, "Emulation of a FMA and Correctly Rounded Sums: Proved Algorithms Using Rounding to Odd"
        /// </remarks>
        private readonly struct HalfFusedMultiplyAddOperator : ITernaryOperator<float>
        {
            public static bool Vectorizable => true;

            public static float Invoke(float x, float y, float z)
            {
                // Only rounds when the result overflows Half or the dropped operand is far below a Half ulp.
                double sum = (double)(x * y) + z;
                ulong bits = BitConverter.DoubleToUInt64Bits(sum);

                // Round to odd at float precision.
                const ulong DiscardedBitsMask = (1ul << (52 - 23)) - 1;
                bits = (bits | ((bits & DiscardedBitsMask) + DiscardedBitsMask)) & ~DiscardedBitsMask;

                return (float)BitConverter.UInt64BitsToDouble(bits);
            }

            public static Vector128<float> Invoke(Vector128<float> x, Vector128<float> y, Vector128<float> z) => AddRoundToOdd(x * y, z);

            public static Vector256<float> Invoke(Vector256<float> x, Vector256<float> y, Vector256<float> z) => AddRoundToOdd(x * y, z);

            public static Vector512<float> Invoke(Vector512<float> x, Vector512<float> y, Vector512<float> z) => AddRoundToOdd(x * y, z);

            /// <summary>Round to odd: TwoSum gives the error; if inexact and even, step one ulp toward it.</summary>
            private static Vector128<float> AddRoundToOdd(Vector128<float> x, Vector128<float> y)
            {
                Vector128<float> sum = x + y;
                Vector128<float> yVirtual = sum - x;
                Vector128<float> error = (x - (sum - yVirtual)) + (y - yVirtual);

                Vector128<int> bits = sum.AsInt32();
                Vector128<int> step = Vector128.CopySign(Vector128<int>.One, error.AsInt32() ^ bits) & Vector128.IsEvenInteger(bits);

                Vector128<int> exactOrNaN = (Vector128.IsZero(error) | Vector128.IsNaN(error)).AsInt32();
                return (bits + Vector128.AndNot(step, exactOrNaN)).AsSingle();
            }

            /// <summary>Round to odd: TwoSum gives the error; if inexact and even, step one ulp toward it.</summary>
            private static Vector256<float> AddRoundToOdd(Vector256<float> x, Vector256<float> y)
            {
                Vector256<float> sum = x + y;
                Vector256<float> yVirtual = sum - x;
                Vector256<float> error = (x - (sum - yVirtual)) + (y - yVirtual);

                Vector256<int> bits = sum.AsInt32();
                Vector256<int> step = Vector256.CopySign(Vector256<int>.One, error.AsInt32() ^ bits) & Vector256.IsEvenInteger(bits);

                Vector256<int> exactOrNaN = (Vector256.IsZero(error) | Vector256.IsNaN(error)).AsInt32();
                return (bits + Vector256.AndNot(step, exactOrNaN)).AsSingle();
            }

            /// <summary>Round to odd: TwoSum gives the error; if inexact and even, step one ulp toward it.</summary>
            private static Vector512<float> AddRoundToOdd(Vector512<float> x, Vector512<float> y)
            {
                Vector512<float> sum = x + y;
                Vector512<float> yVirtual = sum - x;
                Vector512<float> error = (x - (sum - yVirtual)) + (y - yVirtual);

                Vector512<int> bits = sum.AsInt32();
                Vector512<int> step = Vector512.CopySign(Vector512<int>.One, error.AsInt32() ^ bits) & Vector512.IsEvenInteger(bits);

                Vector512<int> exactOrNaN = (Vector512.IsZero(error) | Vector512.IsNaN(error)).AsInt32();
                return (bits + Vector512.AndNot(step, exactOrNaN)).AsSingle();
            }
        }
    }
}
