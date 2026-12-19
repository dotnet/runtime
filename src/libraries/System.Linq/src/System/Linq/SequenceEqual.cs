// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;

namespace System.Linq
{
    public static partial class Enumerable
    {
        public static bool SequenceEqual<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second) =>
            SequenceEqual(first, second, null);

        public static bool SequenceEqual<TSource>(this IEnumerable<TSource> first, IEnumerable<TSource> second, IEqualityComparer<TSource>? comparer)
        {
            if (first is null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.first);
            }

            if (second is null)
            {
                ThrowHelper.ThrowArgumentNullException(ExceptionArgument.second);
            }

            if (first is ICollection<TSource> firstCol && second is ICollection<TSource> secondCol)
            {
                if (first.TryGetSpan(out ReadOnlySpan<TSource> firstSpan) && second.TryGetSpan(out ReadOnlySpan<TSource> secondSpan))
                {
                    if (!typeof(TSource).IsPrimitive &&
                        SoaSpanAccess<TSource>.GetRows(ref firstSpan, out int firstStart) is TSource[] firstRows &&
                        SoaSpanAccess<TSource>.GetRows(ref secondSpan, out int secondStart) is TSource[] secondRows)
                    {
                        if (firstSpan.Length != secondSpan.Length)
                            return false;
                        return SoaSpanAccess<TSource>.SequenceEqualPrepared(ref firstSpan, firstRows, firstStart,
                            secondRows, secondStart, firstSpan.Length, comparer) ??
                            SequenceEqualSoa(firstRows, firstStart, secondRows, secondStart, firstSpan.Length, comparer);
                    }

                    return firstSpan.SequenceEqual(secondSpan, comparer);
                }

                if (firstCol.Count != secondCol.Count)
                {
                    return false;
                }

                if (firstCol is IList<TSource> firstList && secondCol is IList<TSource> secondList)
                {
                    comparer ??= EqualityComparer<TSource>.Default;

                    int count = firstCol.Count;
                    for (int i = 0; i < count; i++)
                    {
                        if (!comparer.Equals(firstList[i], secondList[i]))
                        {
                            return false;
                        }
                    }

                    return true;
                }
            }

            using IEnumerator<TSource> e1 = first.GetEnumerator();
            using IEnumerator<TSource> e2 = second.GetEnumerator();
            comparer ??= EqualityComparer<TSource>.Default;

            while (e1.MoveNext())
            {
                if (!(e2.MoveNext() && comparer.Equals(e1.Current, e2.Current)))
                {
                    return false;
                }
            }

            return !e2.MoveNext();
        }

        private static bool SequenceEqualSoa<TSource>(TSource[] first, int firstStart, TSource[] second, int secondStart,
                                                       int length, IEqualityComparer<TSource>? comparer)
        {
            if (comparer is null || comparer == EqualityComparer<TSource>.Default)
            {
                for (int i = 0; i < length; i++)
                {
                    if (!EqualityComparer<TSource>.Default.Equals(first[firstStart + i], second[secondStart + i]))
                        return false;
                }
            }
            else
            {
                for (int i = 0; i < length; i++)
                {
                    if (!comparer.Equals(first[firstStart + i], second[secondStart + i]))
                        return false;
                }
            }

            return true;
        }
    }
}
