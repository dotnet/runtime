// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Linq
{
    public static partial class Enumerable
    {
        public static int Sum(this IEnumerable<int> source) => Sum<int, int>(source);

        public static long Sum(this IEnumerable<long> source) => Sum<long, long>(source);

        public static float Sum(this IEnumerable<float> source) => (float)Sum<float, double>(source);

        public static double Sum(this IEnumerable<double> source) => Sum<double, double>(source);

        public static decimal Sum(this IEnumerable<decimal> source) => Sum<decimal, decimal>(source);

        private static TResult Sum<TSource, TResult>(this IEnumerable<TSource> source)
            where TSource : struct, INumber<TSource>
            where TResult : struct, INumber<TResult>
        {
            if (source is null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.source);
            }

            if (source.TryGetSpan(out ReadOnlySpan<TSource> span))
            {
                return Sum<TSource, TResult>(span);
            }

            TResult sum = TResult.Zero;
            foreach (TSource value in source)
            {
                checked { sum += TResult.CreateChecked(value); }
            }

            return sum;
        }

        private static TResult Sum<T, TResult>(ReadOnlySpan<T> span)
            where T : struct, INumber<T>
            where TResult : struct, INumber<TResult>
        {
            if (typeof(T) == typeof(TResult)
                && Vector<T>.IsSupported
                && Vector.IsHardwareAccelerated
                && Vector<T>.Count > 2
                && span.Length >= Vector<T>.Count * 4)
            {
                // For cases where the vector may only contain two elements vectorization doesn't add any benefit
                // due to the expense of overflow checking. This means that architectures where Vector<T> is 128 bit,
                // such as ARM or Intel without AVX, will only vectorize spans of ints and not longs.

                if (typeof(T) == typeof(long))
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return (TResult)(object)SumSignedIntegersVectorized(Unsafe.BitCast<ReadOnlySpan<T>, ReadOnlySpan<long>>(span));
                    }
                }
                if (typeof(T) == typeof(int))
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return (TResult)(object)SumSignedIntegersVectorized(Unsafe.BitCast<ReadOnlySpan<T>, ReadOnlySpan<int>>(span));
                    }
                }
            }

            TResult sum = TResult.Zero;
            foreach (T value in span)
            {
                checked { sum += TResult.CreateChecked(value); }
            }

            return sum;
        }

        private static T SumSignedIntegersVectorized<T>(ReadOnlySpan<T> span)
            where T : struct, IBinaryInteger<T>, ISignedNumber<T>, IMinMaxValue<T>
        {
            Debug.Assert(span.Length >= Vector<T>.Count * 4);
            Debug.Assert(Vector<T>.Count > 2);
            Debug.Assert(Vector.IsHardwareAccelerated);

            // Overflow testing for vectors is based on setting the sign bit of the overflowTracking
            // vector for an element if the following are all true:
            //   - The two elements being summed have the same sign bit. If one element is positive
            //     and the other is negative then an overflow is not possible.
            //   - The sign bit of the sum is not the same as the sign bit of the previous accumulator.
            //     This indicates that the new sum wrapped around to the opposite sign.
            //
            // This is done by:
            //   overflowTracking |= (result ^ input1) & (result ^ input2);
            //
            // The general premise here is that we're doing signof(result) ^ signof(input1). This will produce
            // a sign-bit of 1 if they differ and 0 if they are the same. We do the same with
            // signof(result) ^ signof(input2), then combine both results together with a logical &.
            //
            // Thus, if we had a sign swap compared to both inputs, then signof(input1) == signof(input2) and
            // we must have overflowed.
            //
            // By bitwise or-ing the overflowTracking vector throughout the entire loop and
            // only testing it once at the end we save the cost of an in-loop test+branch per
            // iteration. If any accumulation across the whole input has the sign bit set in
            // any element it indicates there was an overflow.
            //
            // Note: The overflow checking in this algorithm is only correct for signed integers.
            // If support is ever added for unsigned integers then the overflow check should be:
            //   overflowTracking |= (input1 & input2) | Vector.AndNot(input1 | input2, result);

            Vector<T> accumulator = Vector<T>.Zero;
            Vector<T> overflowTracking = Vector<T>.Zero;

            // Build a test vector with only the sign bit set in each element.
            Vector<T> overflowTestVector = new(T.MinValue);

            // Unroll the loop to sum 4 vectors per iteration. This allows us to eliminate
            // move operations swapping accumulators, and may have pipelining benefits.
            while (span.Length >= Vector<T>.Count * 4)
            {
                // Switch accumulators with each step to avoid an additional move operation
                Vector<T> data = Vector.Create(span);
                Vector<T> accumulator2 = accumulator + data;
                overflowTracking |= (accumulator2 ^ accumulator) & (accumulator2 ^ data);

                data = Vector.Create(span.Slice(Vector<T>.Count));
                accumulator = accumulator2 + data;
                overflowTracking |= (accumulator ^ accumulator2) & (accumulator ^ data);

                data = Vector.Create(span.Slice(Vector<T>.Count * 2));
                accumulator2 = accumulator + data;
                overflowTracking |= (accumulator2 ^ accumulator) & (accumulator2 ^ data);

                data = Vector.Create(span.Slice(Vector<T>.Count * 3));
                accumulator = accumulator2 + data;
                overflowTracking |= (accumulator ^ accumulator2) & (accumulator ^ data);

                span = span.Slice(Vector<T>.Count * 4);
            }

            // Process remaining vectors, if any, without unrolling
            while (span.Length >= Vector<T>.Count)
            {
                Vector<T> data = Vector.Create(span);
                Vector<T> accumulator2 = accumulator + data;
                overflowTracking |= (accumulator2 ^ accumulator) & (accumulator2 ^ data);
                accumulator = accumulator2;

                span = span.Slice(Vector<T>.Count);
            }

            if ((overflowTracking & overflowTestVector) != Vector<T>.Zero)
            {
                ThrowHelper.ThrowOverflowException();
            }

            // Add the elements in the vector horizontally.
            // Vector.Sum doesn't perform overflow checking, instead add elements individually.
            T result = T.Zero;
            for (int i = 0; i < Vector<T>.Count; i++)
            {
                checked { result += accumulator[i]; }
            }

            // Add any remaining elements
            foreach (T value in span)
            {
                checked { result += value; }
            }

            return result;
        }

        public static int? Sum(this IEnumerable<int?> source) => Sum<int, int>(source);

        public static long? Sum(this IEnumerable<long?> source) => Sum<long, long>(source);

        public static float? Sum(this IEnumerable<float?> source) => Sum<float, double>(source);

        public static double? Sum(this IEnumerable<double?> source) => Sum<double, double>(source);

        public static decimal? Sum(this IEnumerable<decimal?> source) => Sum<decimal, decimal>(source);

        private static TSource? Sum<TSource, TAccumulator>(this IEnumerable<TSource?> source)
            where TSource : struct, INumber<TSource>
            where TAccumulator : struct, INumber<TAccumulator>
        {
            if (source is null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.source);
            }

            TAccumulator sum = TAccumulator.Zero;
            foreach (TSource? value in source)
            {
                if (value is not null)
                {
                    checked { sum += TAccumulator.CreateChecked(value.GetValueOrDefault()); }
                }
            }

            return TSource.CreateTruncating(sum);
        }


        public static int Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, int> selector) => Sum<TSource, int, int>(source, selector);

        public static long Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, long> selector) => Sum<TSource, long, long>(source, selector);

        public static float Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, float> selector) => Sum<TSource, float, double>(source, selector);

        public static double Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, double> selector) => Sum<TSource, double, double>(source, selector);

        public static decimal Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal> selector) => Sum<TSource, decimal, decimal>(source, selector);

        private static TResult Sum<TSource, TResult, TAccumulator>(this IEnumerable<TSource> source, Func<TSource, TResult> selector)
            where TResult : struct, INumber<TResult>
            where TAccumulator : struct, INumber<TAccumulator>
        {
            if (source is null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.source);
            }

            if (selector is null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.selector);
            }

            // The two loops are separate methods so that each is optimized based on its own use,
            // rather than one of them being treated as cold if the other is all that's been seen.
            if (source.TryGetSpan(out ReadOnlySpan<TSource> span))
            {
                if (SoaSpanAccess<TSource>.GetRows(ref span, out int start) is TSource[] rows)
                    return SumSoa<TSource, TResult, TAccumulator>(span, rows, start, selector);

                return Sum<TSource, TResult, TAccumulator>(span, selector);
            }
            return SumEnumerable<TSource, TResult, TAccumulator>(source, selector);
        }

        private static TResult SumSoa<TSource, TResult, TAccumulator>(ReadOnlySpan<TSource> span, TSource[] rows, int start,
                                                                     Func<TSource, TResult> selector)
            where TResult : struct, INumber<TResult>
            where TAccumulator : struct, INumber<TAccumulator>
        {
            if (span.Length >= 256 && !SoaSumSettings.DisableColumnProjection &&
                SoaSumAccess<TSource>.TryGetColumn(ref span, rows, selector, start, out ReadOnlySpan<TResult> column))
            {
                if (typeof(TResult) == typeof(TAccumulator) && Vector.IsHardwareAccelerated && !SoaSumSettings.DisableColumnSimd)
                {
                    if (typeof(TResult) == typeof(int) && Vector<int>.Count > 2 &&
                        TrySumColumnVectorized(Unsafe.BitCast<ReadOnlySpan<TResult>, ReadOnlySpan<int>>(column), out int intSum))
                    {
                        return (TResult)(object)intSum;
                    }

                    if (typeof(TResult) == typeof(long) && Vector<long>.Count > 2 &&
                        TrySumColumnVectorized(Unsafe.BitCast<ReadOnlySpan<TResult>, ReadOnlySpan<long>>(column), out long longSum))
                    {
                        return (TResult)(object)longSum;
                    }
                }

                TAccumulator columnSum = TAccumulator.Zero;
                foreach (TResult value in column)
                {
                    checked { columnSum += TAccumulator.CreateChecked(value); }
                }
                return TResult.CreateTruncating(columnSum);
            }

            TAccumulator rowSum = TAccumulator.Zero;
            int end = start + span.Length;
            for (int i = start; i < end; i++)
            {
                checked { rowSum += TAccumulator.CreateChecked(selector(rows[i])); }
            }
            return TResult.CreateTruncating(rowSum);
        }

        private static bool TrySumColumnVectorized<T>(ReadOnlySpan<T> column, out T sum)
            where T : struct, IBinaryInteger<T>, ISignedNumber<T>, IMinMaxValue<T>
        {
            // A sufficient bound for every prefix and vector lane to fit in T.
            // On failure, the caller sums in source order to preserve checked overflow semantics.
            T limit = T.MaxValue / T.CreateChecked(column.Length) - T.One;
            int lanes = Vector<T>.Count;
            Vector<T> accumulator = Vector<T>.Zero;
            Vector<T> magnitudes = Vector<T>.Zero;
            ref T first = ref MemoryMarshal.GetReference(column);
            int i = 0;
            for (; i <= column.Length - lanes; i += lanes)
            {
                Vector<T> values = Vector.LoadUnsafe(ref first, (nuint)i);
                accumulator += values;
                // For negatives, the complemented value is abs(value) - 1, including T.MinValue.
                magnitudes |= values ^ Vector.LessThan(values, Vector<T>.Zero);
            }

            if (Vector.GreaterThanAny(magnitudes, new Vector<T>(limit)))
            {
                sum = T.Zero;
                return false;
            }

            sum = Vector.Sum(accumulator);
            for (; i < column.Length; i++)
            {
                checked { sum += column[i]; }
            }
            return true;
        }

        private static TResult Sum<TSource, TResult, TAccumulator>(ReadOnlySpan<TSource> span, Func<TSource, TResult> selector)
            where TResult : struct, INumber<TResult>
            where TAccumulator : struct, INumber<TAccumulator>
        {
            TAccumulator sum = TAccumulator.Zero;
            foreach (TSource value in span)
            {
                checked { sum += TAccumulator.CreateChecked(selector(value)); }
            }

            return TResult.CreateTruncating(sum);
        }

        private static class SoaSumSettings
        {
            internal static readonly bool DisableColumnProjection =
                AppContext.TryGetSwitch("System.Linq.DisableExperimentalSoaSumProjection", out bool disabled) && disabled;

            internal static readonly bool DisableColumnSimd =
                AppContext.TryGetSwitch("System.Linq.DisableExperimentalSoaSumSimd", out bool disabled) && disabled;
        }

        private static class SoaSumAccess<T>
        {
            [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "TryGetSoaSelectorColumn")]
            internal static extern bool TryGetColumn<TResult>(ref ReadOnlySpan<T> span, T[] rows, Func<T, TResult> selector,
                                                              int start, out ReadOnlySpan<TResult> column);
        }

        private static TResult SumEnumerable<TSource, TResult, TAccumulator>(IEnumerable<TSource> source, Func<TSource, TResult> selector)
            where TResult : struct, INumber<TResult>
            where TAccumulator : struct, INumber<TAccumulator>
        {
            TAccumulator sum = TAccumulator.Zero;
            foreach (TSource value in source)
            {
                checked { sum += TAccumulator.CreateChecked(selector(value)); }
            }

            return TResult.CreateTruncating(sum);
        }


        public static int? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, int?> selector) => Sum<TSource, int, int>(source, selector);

        public static long? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, long?> selector) => Sum<TSource, long, long>(source, selector);

        public static float? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, float?> selector) => Sum<TSource, float, double>(source, selector);

        public static double? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, double?> selector) => Sum<TSource, double, double>(source, selector);

        public static decimal? Sum<TSource>(this IEnumerable<TSource> source, Func<TSource, decimal?> selector) => Sum<TSource, decimal, decimal>(source, selector);

        private static TResult? Sum<TSource, TResult, TAccumulator>(this IEnumerable<TSource> source, Func<TSource, TResult?> selector)
            where TResult : struct, INumber<TResult>
            where TAccumulator : struct, INumber<TAccumulator>
        {
            if (source is null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.source);
            }

            if (selector is null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.selector);
            }

            // The loops return the accumulator rather than a TResult? so that the value merged here is a
            // primitive and the nullable result is created once, without going through memory.
            TAccumulator sum = source.TryGetSpan(out ReadOnlySpan<TSource> span) ?
                Sum<TSource, TResult, TAccumulator>(span, selector) :
                SumEnumerable<TSource, TResult, TAccumulator>(source, selector);

            return TResult.CreateTruncating(sum);
        }

        private static TAccumulator Sum<TSource, TResult, TAccumulator>(ReadOnlySpan<TSource> span, Func<TSource, TResult?> selector)
            where TResult : struct, INumber<TResult>
            where TAccumulator : struct, INumber<TAccumulator>
        {
            TAccumulator sum = TAccumulator.Zero;
            foreach (TSource item in span)
            {
                if (selector(item) is TResult selectedValue)
                {
                    checked { sum += TAccumulator.CreateChecked(selectedValue); }
                }
            }

            return sum;
        }

        private static TAccumulator SumEnumerable<TSource, TResult, TAccumulator>(IEnumerable<TSource> source, Func<TSource, TResult?> selector)
            where TResult : struct, INumber<TResult>
            where TAccumulator : struct, INumber<TAccumulator>
        {
            TAccumulator sum = TAccumulator.Zero;
            foreach (TSource item in source)
            {
                if (selector(item) is TResult selectedValue)
                {
                    checked { sum += TAccumulator.CreateChecked(selectedValue); }
                }
            }

            return sum;
        }
    }
}
