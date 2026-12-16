// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Linq
{
    public static partial class Enumerable
    {
        [FeatureSwitchDefinition("System.Linq.Enumerable.IsSizeOptimized")]
        internal static bool IsSizeOptimized { get; } = AppContext.TryGetSwitch("System.Linq.Enumerable.IsSizeOptimized", out bool isEnabled) ? isEnabled : false;

        public static IEnumerable<TSource> AsEnumerable<TSource>(this IEnumerable<TSource> source) => source;

        /// <summary>Returns an empty <see cref="IEnumerable{TResult}"/>.</summary>
        public static IEnumerable<TResult> Empty<TResult>() =>
            Array.Empty<TResult>(); // explicitly not using [] in case the compiler ever changed to using Enumerable.Empty

        /// <summary>Gets whether the enumerable is an empty array</summary>
        /// <remarks>
        /// If <see cref="Empty{TResult}"/> is ever changed to return something other than an empty array,
        /// this helper should also be updated to return true for that in addition to for an empty array.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsEmptyArray<TSource>(IEnumerable<TSource> source) =>
            source is TSource[] { Length: 0 };

        /// <summary>
        /// Sets the <paramref name="list"/>'s <see cref="List{T}.Count"/> to be <paramref name="count"/>
        /// and returns the relevant portion of the list's backing array as a span.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Span<T> SetCountAndGetSpan<T>(List<T> list, int count)
        {
            CollectionsMarshal.SetCount(list, count);
            return CollectionsMarshal.AsSpan(list);
        }

        /// <summary>Validates that source is not null and then tries to extract a span from the source.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)] // fast type checks that don't add a lot of overhead
        internal static bool TryGetSpan<TSource>(this IEnumerable<TSource> source, out ReadOnlySpan<TSource> span)
        {
            // Use `GetType() == typeof(...)` rather than `is` to avoid cast helpers.  This is measurably cheaper
            // but does mean we could end up missing some rare cases where we could get a span but don't (e.g. a uint[]
            // masquerading as an int[]).  That's an acceptable tradeoff.  The Unsafe usage is only after we've
            // validated the exact type; this could be changed to a cast in the future if the JIT starts to recognize it.
            // We only pay the comparison/branching costs here for super common types we expect to be used frequently
            // with LINQ methods.

            bool result = true;
            if (source.GetType() == typeof(TSource[]))
            {
                span = Unsafe.As<TSource[]>(source);
            }
            else if (source.GetType() == typeof(List<TSource>))
            {
                span = CollectionsMarshal.AsSpan(Unsafe.As<List<TSource>>(source));
            }
            else
            {
                span = default;
                result = false;
            }

            return result;
        }

        private enum GreaterThanScan
        {
            Count,
            FirstMatch,
            FirstFailure,
        }

        private static bool TryScanGreaterThan<T>(ReadOnlySpan<T> span, Func<T, bool> predicate, GreaterThanScan scan, out int result)
        {
            result = 0;
            // Inspecting the delegate has a fixed cost, as with the Sum column projection.
            if (!Vector.IsHardwareAccelerated || span.Length < 256)
                return false;

            T[]? rows = SoaSpanAccess<T>.GetRows(ref span, out int start);
            return TryScanGreaterThan<T, int>(span, predicate, rows, start, scan, out result) ||
                   TryScanGreaterThan<T, long>(span, predicate, rows, start, scan, out result) ||
                   TryScanGreaterThan<T, float>(span, predicate, rows, start, scan, out result) ||
                   TryScanGreaterThan<T, double>(span, predicate, rows, start, scan, out result);
        }

        private static bool TryScanGreaterThan<T, TValue>(ReadOnlySpan<T> span, Func<T, bool> predicate, T[]? rows, int start,
                                                          GreaterThanScan scan, out int result)
            where TValue : struct, INumber<TValue>
        {
            if ((rows != null || typeof(T) == typeof(TValue)) &&
                SoaSpanAccess<T>.TryGetGreaterThanColumn(ref span, predicate, rows, start, out ReadOnlySpan<TValue> column, out TValue threshold))
            {
                result = ScanGreaterThan(column, threshold, scan);
                return true;
            }

            result = 0;
            return false;
        }

        private static int ScanGreaterThan<T>(ReadOnlySpan<T> values, T threshold, GreaterThanScan scan)
            where T : struct, INumber<T>
        {
            Vector<T> thresholds = new Vector<T>(threshold);
            int width = Vector<T>.Count;
            int count = 0;
            int i = 0;
            bool match = scan == GreaterThanScan.FirstMatch;
            for (; i <= values.Length - width; i += width)
            {
                Vector<T> mask = Vector.GreaterThan(new Vector<T>(values.Slice(i, width)), thresholds);
                // A matching lane is all ones, which represents -1 as a signed integer.
                int matches = Unsafe.SizeOf<T>() == sizeof(int)
                    ? -Vector.Sum(Vector.AsVectorInt32(mask))
                    : (int)-Vector.Sum(Vector.AsVectorInt64(mask));

                if (scan == GreaterThanScan.Count)
                {
                    count += matches;
                }
                else if (match ? matches != 0 : matches != width)
                {
                    // The vector established that this block has the requested result.
                    while ((values[i] > threshold) != match)
                        i++;
                    return i;
                }
            }

            for (; i < values.Length; i++)
            {
                bool greater = values[i] > threshold;
                if (scan == GreaterThanScan.Count)
                    count += greater ? 1 : 0;
                else if (greater == match)
                    return i;
            }

            return scan == GreaterThanScan.Count ? count : -1;
        }

        private static class SoaSpanAccess<T>
        {
            [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetSoaRows")]
            internal static extern T[]? GetRows(ref ReadOnlySpan<T> span, out int start);

            [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "TryGetGreaterThanPredicateColumn")]
            internal static extern bool TryGetGreaterThanColumn<TValue>(ref ReadOnlySpan<T> span, Func<T, bool> predicate,
                T[]? rows, int start, out ReadOnlySpan<TValue> column, out TValue threshold);

            [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SequenceEqualPrepared")]
            internal static extern bool? SequenceEqualPrepared(ref ReadOnlySpan<T> span, T[] first, int firstStart,
                T[] second, int secondStart, int length, IEqualityComparer<T>? comparer);
        }
    }
}
