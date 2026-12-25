// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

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
                // SAFETY: To be audited
                unsafe
                {
                    span = Unsafe.As<TSource[]>(source);
                }
            }
            else if (source.GetType() == typeof(List<TSource>))
            {
                // SAFETY: To be audited
                unsafe
                {
                    span = CollectionsMarshal.AsSpan(Unsafe.As<List<TSource>>(source));
                }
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
            if (rows == null && typeof(T) != typeof(int) && typeof(T) != typeof(long) &&
                typeof(T) != typeof(float) && typeof(T) != typeof(double))
                return false;

            TypeCode type = SoaSpanAccess<T>.ReadGreaterThanPredicate(ref span, predicate, rows != null,
                out MethodInfo? selector, out byte[]? il, out int offset);
            return type switch
            {
                TypeCode.Int32 => TryScanGreaterThan<T, int>(span, selector!, il!, offset, rows, start, scan, out result),
                TypeCode.Int64 => TryScanGreaterThan<T, long>(span, selector!, il!, offset, rows, start, scan, out result),
                TypeCode.Single => TryScanGreaterThan<T, float>(span, selector!, il!, offset, rows, start, scan, out result),
                TypeCode.Double => TryScanGreaterThan<T, double>(span, selector!, il!, offset, rows, start, scan, out result),
                _ => false,
            };
        }

        private static bool TryScanGreaterThan<T, TValue>(ReadOnlySpan<T> span, MethodInfo selector, byte[] il, int offset, T[]? rows, int start,
                                                          GreaterThanScan scan, out int result)
            where TValue : struct, INumber<TValue>
        {
            if (SoaSpanAccess<T>.TryGetGreaterThanColumn(ref span, selector, il, offset, rows, start,
                out ReadOnlySpan<TValue> column, out TValue threshold))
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
            ulong allLanes = (1UL << width) - 1;
            for (; i <= values.Length - width; i += width)
            {
                Vector<T> mask = Vector.GreaterThan(new Vector<T>(values.Slice(i, width)), thresholds);
                ulong lanes = Vector<byte>.Count switch
                {
                    64 => Vector512.ExtractMostSignificantBits(Unsafe.BitCast<Vector<T>, Vector512<T>>(mask)),
                    32 => Vector256.ExtractMostSignificantBits(Unsafe.BitCast<Vector<T>, Vector256<T>>(mask)),
                    _ => Vector128.ExtractMostSignificantBits(Unsafe.BitCast<Vector<T>, Vector128<T>>(mask)),
                };

                if (scan == GreaterThanScan.Count)
                {
                    count += BitOperations.PopCount(lanes);
                }
                else
                {
                    ulong selected = match ? lanes : lanes ^ allLanes;
                    if (selected != 0)
                        return i + BitOperations.TrailingZeroCount(selected);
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

            [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ReadGreaterThanPredicate")]
            internal static extern TypeCode ReadGreaterThanPredicate(ref ReadOnlySpan<T> span, Func<T, bool> predicate,
                bool hasRows, out MethodInfo? selector, out byte[]? il, out int constantOffset);

            [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "TryGetGreaterThanPredicateColumn")]
            internal static extern bool TryGetGreaterThanColumn<TValue>(ref ReadOnlySpan<T> span, MethodInfo selector,
                byte[] il, int offset, T[]? rows, int start, out ReadOnlySpan<TValue> column, out TValue threshold);

            [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "SequenceEqualPrepared")]
            internal static extern bool? SequenceEqualPrepared(ref ReadOnlySpan<T> span, T[] first, int firstStart,
                T[] second, int secondStart, int length, IEqualityComparer<T>? comparer);
        }
    }
}
