// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

#pragma warning disable CA1822

namespace System.Collections.Generic
{
#if CORECLR
    // Use one introsort for span rows and boxed array rows, with or without payloads.
    internal static class UnifiedArraySort<T>
    {
        internal interface IStorage<TRow>
        {
            TRow this[int index] { get; set; }
        }

        internal readonly ref struct SpanStorage : IStorage<T>
        {
            private readonly Array.SoaStridedView<T> _rows;
            public SpanStorage(Span<T> span) => _rows = new(span);
            public T this[int index] { get => _rows[index]; set => _rows[index] = value; }
        }

        private readonly ref struct ContiguousStorage(Span<T> rows) : IStorage<T>
        {
            private readonly ref T _first = ref MemoryMarshal.GetReference(rows);

            // Built-in primitive ordering stops both partition scans at the sentinels.
            public T this[int index]
            {
                get => Unsafe.Add(ref _first, index);
                set => Unsafe.Add(ref _first, index) = value;
            }
        }

        private readonly ref struct PairedSpanStorage<TValue> :
            UnifiedArraySort<(T, TValue)>.IStorage<(T, TValue)>
        {
            private readonly Array.SoaStridedView<T> _keys;
            private readonly Array.SoaStridedView<TValue> _values;

            public PairedSpanStorage(Span<T> keys, Span<TValue> values)
            {
                _keys = new(keys);
                _values = new(values);
            }

            public (T, TValue) this[int index]
            {
                get => (_keys[index], _values[index]);
                set
                {
                    _keys[index] = value.Item1;
                    _values[index] = value.Item2;
                }
            }
        }

        private readonly struct BoxedStorage(Array keys, int start) : UnifiedArraySort<object?>.IStorage<object?>
        {
            public object? this[int index] { get => keys.GetValue(start + index); set => keys.SetValue(value, start + index); }
        }

        private readonly struct PairedBoxedStorage(Array keys, Array values, int start) :
            UnifiedArraySort<(object?, object?)>.IStorage<(object?, object?)>
        {
            public (object?, object?) this[int index]
            {
                get => (keys.GetValue(start + index), values.GetValue(start + index));
                set
                {
                    keys.SetValue(value.Item1, start + index);
                    values.SetValue(value.Item2, start + index);
                }
            }
        }

        internal static void SortPairs<TValue>(Span<T> keys, Span<TValue> values, Comparison<T> comparison)
        {
            if (Unsafe.AreSame(ref Unsafe.As<T, byte>(ref keys._reference), ref Unsafe.As<TValue, byte>(ref values._reference)) &&
                keys._soaStart == values._soaStart)
            {
                ArraySortHelper<T>.SortStrided(keys, comparison);
                return;
            }

            UnifiedArraySort<(T, TValue)>.Sort(new PairedSpanStorage<TValue>(keys, values), keys.Length,
                (left, right) => comparison(left.Item1, right.Item1));
        }

        internal static void SortWithValueComparer<TComparer>(Span<T> keys, TComparer comparer)
            where TComparer : IComparer<T>? =>
            Sort(new SpanStorage(keys), keys.Length, new ValueComparison<TComparer>(ref comparer), comparer);

        internal static void SortPairsWithValueComparer<TValue, TComparer>(Span<T> keys, Span<TValue> values, TComparer comparer)
            where TComparer : IComparer<T>?
        {
            if (Unsafe.AreSame(ref Unsafe.As<T, byte>(ref keys._reference), ref Unsafe.As<TValue, byte>(ref values._reference)) &&
                keys._soaStart == values._soaStart)
            {
                SortWithValueComparer(keys, comparer);
                return;
            }

            UnifiedArraySort<(T, TValue)>.Sort(new PairedSpanStorage<TValue>(keys, values), keys.Length,
                new PairedValueComparison<TValue, TComparer>(ref comparer), comparer);
        }

        internal static void SortBoxed(Array keys, Array? values, int index, int length, System.Collections.IComparer comparer)
        {
            if (values == null || ReferenceEquals(keys, values))
            {
                UnifiedArraySort<object?>.Sort(new BoxedStorage(keys, index), length, comparer.Compare);
                return;
            }

            UnifiedArraySort<(object?, object?)>.Sort(new PairedBoxedStorage(keys, values, index), length,
                (left, right) => comparer.Compare(left.Item1, right.Item1));
        }

        private interface IRowComparison
        {
            bool IsPrimitiveComparison { get; }
            bool LessThan(T left, T right);
            bool GreaterThan(T left, T right);
        }

        private readonly struct DelegateComparison(Comparison<T> comparison) : IRowComparison
        {
            public bool IsPrimitiveComparison => false;
            public bool LessThan(T left, T right) => comparison(left, right) < 0;
            public bool GreaterThan(T left, T right) => comparison(left, right) > 0;
        }

        private readonly ref struct ValueComparison<TComparer> : IRowComparison
            where TComparer : IComparer<T>?
        {
            private readonly ref TComparer comparer;

            public ValueComparison(ref TComparer comparer) => this.comparer = ref comparer;

            public bool IsPrimitiveComparison => false;
            public bool LessThan(T left, T right) => comparer!.Compare(left, right) < 0;
            public bool GreaterThan(T left, T right) => comparer!.Compare(left, right) > 0;
        }

        private readonly ref struct PairedValueComparison<TValue, TComparer> : UnifiedArraySort<(T, TValue)>.IRowComparison
            where TComparer : IComparer<T>?
        {
            private readonly ref TComparer comparer;

            public PairedValueComparison(ref TComparer comparer) => this.comparer = ref comparer;

            public bool IsPrimitiveComparison => false;
            public bool LessThan((T, TValue) left, (T, TValue) right) => comparer!.Compare(left.Item1, right.Item1) < 0;
            public bool GreaterThan((T, TValue) left, (T, TValue) right) => comparer!.Compare(left.Item1, right.Item1) > 0;
        }

        private readonly struct PrimitiveComparison : IRowComparison
        {
            public bool IsPrimitiveComparison => true;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool LessThan(T left, T right)
            {
                if (typeof(T) == typeof(int))
                    return (int)(object)left! < (int)(object)right!;
                if (typeof(T) == typeof(long))
                    return (long)(object)left! < (long)(object)right!;
                Debug.Assert(typeof(T) == typeof(double));
                return (double)(object)left! < (double)(object)right!;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public bool GreaterThan(T left, T right) => LessThan(right, left);
        }

        internal static void Sort<TStorage>(TStorage rows, int length, Comparison<T> comparison)
            where TStorage : IStorage<T>, allows ref struct =>
            Sort(rows, length, new DelegateComparison(comparison), comparison);

        internal static void SortPrimitives(Span<T> rows)
        {
            Debug.Assert(typeof(T) == typeof(int) || typeof(T) == typeof(long) || typeof(T) == typeof(double));
            if (rows.Length < 2)
                return;

            // Sort the remaining doubles with ordered comparisons once all NaNs are at the front.
            if (typeof(T) == typeof(double))
            {
                int firstNumber = 0;
                for (int i = 0; i < rows.Length; i++)
                {
                    T value = rows[i];
                    if (double.IsNaN((double)(object)value!))
                    {
                        rows[i] = rows[firstNumber];
                        rows[firstNumber++] = value;
                    }
                }
                rows = rows.Slice(firstNumber);
            }

            Sort(new ContiguousStorage(rows), rows.Length, new PrimitiveComparison(), comparer: (object?)null);
        }

        private static void Sort<TStorage, TComparison, TComparer>(TStorage rows, int length, TComparison comparison, TComparer comparer)
            where TStorage : IStorage<T>, allows ref struct
            where TComparison : struct, IRowComparison, allows ref struct
        {
            if (length < 2)
                return;

            try
            {
                IntroSortStrided(rows, 0, length - 1, 2 * (BitOperations.Log2((uint)length) + 1), comparison);
            }
            catch (IndexOutOfRangeException)
            {
                ThrowHelper.ThrowArgumentException_BadComparer(comparer);
            }
            catch (Exception exception)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, exception);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void IntroSortStrided<TStorage, TComparison>(TStorage keys, int first, int last, int depth, TComparison compare)
            where TStorage : IStorage<T>, allows ref struct
            where TComparison : struct, IRowComparison, allows ref struct
        {
            while (last > first)
            {
                int size = last - first + 1;
                if (size <= Array.IntrosortSizeThreshold)
                {
                    if (size == 2)
                        SwapIfGreaterStrided(keys, first, last, compare);
                    else if (size == 3)
                    {
                        SwapIfGreaterStrided(keys, first, last - 1, compare);
                        SwapIfGreaterStrided(keys, first, last, compare);
                        SwapIfGreaterStrided(keys, last - 1, last, compare);
                    }
                    else
                        InsertionSortStrided(keys, first, last, compare);
                    return;
                }
                if (depth-- == 0)
                {
                    HeapSortStrided(keys, first, size, compare);
                    return;
                }
                int pivot = PartitionStrided(keys, first, last, compare);
                IntroSortStrided(keys, pivot + 1, last, depth, compare);
                last = pivot - 1;
            }
        }

        private static int PartitionStrided<TStorage, TComparison>(TStorage keys, int first, int last, TComparison compare)
            where TStorage : IStorage<T>, allows ref struct
            where TComparison : struct, IRowComparison, allows ref struct
        {
            int middle = first + ((last - first) >> 1);
            SwapIfGreaterStrided(keys, first, middle, compare);
            SwapIfGreaterStrided(keys, first, last, compare);
            SwapIfGreaterStrided(keys, middle, last, compare);
            T pivot = keys[middle];
            int pivotIndex = last - 1;
            keys[middle] = keys[pivotIndex];
            keys[pivotIndex] = pivot;
            int left = first, right = pivotIndex;
            while (left < right)
            {
                T leftKey;
                while (compare.LessThan(leftKey = keys[++left], pivot))
                {
                    // Reject comparers that step past the sentinel of this partition.
                    if (!compare.IsPrimitiveComparison && left == pivotIndex)
                        throw new IndexOutOfRangeException();
                }
                T rightKey;
                while (compare.LessThan(pivot, rightKey = keys[--right]))
                {
                    if (!compare.IsPrimitiveComparison && right == first)
                        throw new IndexOutOfRangeException();
                }
                if (left >= right)
                    break;
                keys[left] = rightKey;
                keys[right] = leftKey;
            }
            if (left != pivotIndex)
            {
                keys[pivotIndex] = keys[left];
                keys[left] = pivot;
            }
            return left;
        }

        private static void SwapIfGreaterStrided<TStorage, TComparison>(TStorage keys, int i, int j, TComparison compare)
            where TStorage : IStorage<T>, allows ref struct
            where TComparison : struct, IRowComparison, allows ref struct
        {
            T a = keys[i], b = keys[j];
            if (compare.GreaterThan(a, b))
            {
                keys[i] = b;
                keys[j] = a;
            }
        }

        private static void InsertionSortStrided<TStorage, TComparison>(TStorage keys, int first, int last, TComparison compare)
            where TStorage : IStorage<T>, allows ref struct
            where TComparison : struct, IRowComparison, allows ref struct
        {
            for (int i = first + 1; i <= last; i++)
            {
                T key = keys[i];
                int hole = i;
                if (compare.IsPrimitiveComparison)
                {
                    ShiftInsertion(keys, first, key, ref hole, compare);
                }
                else
                {
                    try
                    {
                        ShiftInsertion(keys, first, key, ref hole, compare);
                    }
                    catch
                    {
                        // Keep the rows a permutation if a user comparison throws.
                        if (hole != i)
                            keys[hole] = key;
                        throw;
                    }
                }

                if (hole != i)
                    keys[hole] = key;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ShiftInsertion<TStorage, TComparison>(TStorage keys, int first, T key, ref int hole, TComparison compare)
            where TStorage : IStorage<T>, allows ref struct
            where TComparison : struct, IRowComparison, allows ref struct
        {
            while (hole > first)
            {
                T previous = keys[hole - 1];
                if (!compare.LessThan(key, previous))
                    break;
                keys[hole] = previous;
                hole--;
            }
        }

        private static void HeapSortStrided<TStorage, TComparison>(TStorage keys, int first, int count, TComparison compare)
            where TStorage : IStorage<T>, allows ref struct
            where TComparison : struct, IRowComparison, allows ref struct
        {
            for (int root = count / 2 - 1; root >= 0; root--)
                DownHeapStrided(keys, first, root, count, compare);
            for (int end = count - 1; end > 0; end--)
            {
                T root = keys[first];
                keys[first] = keys[first + end];
                keys[first + end] = root;
                DownHeapStrided(keys, first, 0, end, compare);
            }
        }

        private static void DownHeapStrided<TStorage, TComparison>(TStorage keys, int first, int root, int count, TComparison compare)
            where TStorage : IStorage<T>, allows ref struct
            where TComparison : struct, IRowComparison, allows ref struct
        {
            int original = root;
            T value = keys[first + root];
            try
            {
                while (root < count / 2)
                {
                    int child = 2 * root + 1;
                    T childValue = keys[first + child];
                    if (child + 1 < count)
                    {
                        T right = keys[first + child + 1];
                        if (compare.LessThan(childValue, right))
                        {
                            child++;
                            childValue = right;
                        }
                    }
                    if (!compare.LessThan(value, childValue))
                        break;
                    keys[first + root] = childValue;
                    root = child;
                }
            }
            finally
            {
                if (root != original)
                    keys[first + root] = value;
            }
        }
    }
#endif

    #region ArraySortHelper for single arrays

    internal sealed partial class ArraySortHelper<T>
    {
        #region IArraySortHelper<T> Members

        public void Sort(Span<T> keys, IComparer<T>? comparer)
        {
#if CORECLR
            SortWithComparer(keys, comparer);
#else
            // Add a try block here to detect IComparers (or their
            // underlying IComparables, etc) that are bogus.
            try
            {
                comparer ??= Comparer<T>.Default;
                IntrospectiveSort(keys, comparer.Compare);
            }
            catch (IndexOutOfRangeException)
            {
                ThrowHelper.ThrowArgumentException_BadComparer(comparer);
            }
            catch (Exception e)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, e);
            }
#endif
        }

        public int BinarySearch(T[] array, int index, int length, T value, IComparer<T>? comparer)
        {
            try
            {
                comparer ??= Comparer<T>.Default;
                return InternalBinarySearch(array, index, length, value, comparer);
            }
            catch (Exception e)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, e);
                return 0;
            }
        }

        #endregion

        internal static void Sort(Span<T> keys, Comparison<T> comparer)
        {
#if CORECLR
            SortStrided(keys, comparer);
#else
            Debug.Assert(comparer != null, "Check the arguments in the caller!");

            // Add a try block here to detect bogus comparisons
            try
            {
                IntrospectiveSort(keys, comparer);
            }
            catch (IndexOutOfRangeException)
            {
                ThrowHelper.ThrowArgumentException_BadComparer(comparer);
            }
            catch (Exception e)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, e);
            }
#endif
        }

#if CORECLR
        internal static void SortWithComparer(Span<T> span, IComparer<T>? comparer)
        {
            if ((typeof(T) == typeof(int) || typeof(T) == typeof(long) || typeof(T) == typeof(double)) &&
                (comparer == null || comparer == Comparer<T>.Default))
            {
                UnifiedArraySort<T>.SortPrimitives(span);
            }
            else
            {
                SortStrided(span, (comparer ?? Comparer<T>.Default).Compare);
            }
        }

        internal static void SortStrided(Span<T> span, Comparison<T> comparison) =>
            UnifiedArraySort<T>.Sort(new UnifiedArraySort<T>.SpanStorage(span), span.Length, comparison);
#endif

        internal static int InternalBinarySearch(T[] array, int index, int length, T value, IComparer<T> comparer)
        {
            Debug.Assert(array != null, "Check the arguments in the caller!");
            Debug.Assert(index >= 0 && length >= 0 && (array.Length - index >= length), "Check the arguments in the caller!");

            int lo = index;
            int hi = index + length - 1;
            while (lo <= hi)
            {
                int i = lo + ((hi - lo) >> 1);
                int order = comparer.Compare(array[i], value);

                if (order == 0) return i;
                if (order < 0)
                {
                    lo = i + 1;
                }
                else
                {
                    hi = i - 1;
                }
            }

            return ~lo;
        }

#if !CORECLR
        private static void SwapIfGreater(Span<T> keys, Comparison<T> comparer, int i, int j)
        {
            Debug.Assert(i != j);

            if (comparer(keys[i], keys[j]) > 0)
            {
                T key = keys[i];
                keys[i] = keys[j];
                keys[j] = key;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Swap(Span<T> a, int i, int j)
        {
            Debug.Assert(i != j);

            T t = a[i];
            a[i] = a[j];
            a[j] = t;
        }

        internal static void IntrospectiveSort(Span<T> keys, Comparison<T> comparer)
        {
            Debug.Assert(comparer != null);

            if (keys.Length > 1)
            {
                IntroSort(keys, 2 * (BitOperations.Log2((uint)keys.Length) + 1), comparer);
            }
        }

        // IntroSort is recursive; block it from being inlined into itself as
        // this is currenly not profitable.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void IntroSort(Span<T> keys, int depthLimit, Comparison<T> comparer)
        {
            Debug.Assert(!keys.IsEmpty);
            Debug.Assert(depthLimit >= 0);
            Debug.Assert(comparer != null);

            int partitionSize = keys.Length;
            while (partitionSize > 1)
            {
                if (partitionSize <= Array.IntrosortSizeThreshold)
                {

                    if (partitionSize == 2)
                    {
                        SwapIfGreater(keys, comparer, 0, 1);
                        return;
                    }

                    if (partitionSize == 3)
                    {
                        SwapIfGreater(keys, comparer, 0, 1);
                        SwapIfGreater(keys, comparer, 0, 2);
                        SwapIfGreater(keys, comparer, 1, 2);
                        return;
                    }

                    InsertionSort(keys.Slice(0, partitionSize), comparer);
                    return;
                }

                if (depthLimit == 0)
                {
                    HeapSort(keys.Slice(0, partitionSize), comparer);
                    return;
                }
                depthLimit--;

                int p = PickPivotAndPartition(keys.Slice(0, partitionSize), comparer);

                // Note we've already partitioned around the pivot and do not have to move the pivot again.
                IntroSort(keys[(p + 1)..partitionSize], depthLimit, comparer);
                partitionSize = p;
            }
        }

        private static int PickPivotAndPartition(Span<T> keys, Comparison<T> comparer)
        {
            Debug.Assert(keys.Length >= Array.IntrosortSizeThreshold);
            Debug.Assert(comparer != null);

            int hi = keys.Length - 1;

            // Compute median-of-three.  But also partition them, since we've done the comparison.
            int middle = hi >> 1;

            // Sort lo, mid and hi appropriately, then pick mid as the pivot.
            SwapIfGreater(keys, comparer, 0, middle);  // swap the low with the mid point
            SwapIfGreater(keys, comparer, 0, hi);   // swap the low with the high
            SwapIfGreater(keys, comparer, middle, hi); // swap the middle with the high

            T pivot = keys[middle];
            Swap(keys, middle, hi - 1);
            int left = 0, right = hi - 1;  // We already partitioned lo and hi and put the pivot in hi - 1.  And we pre-increment & decrement below.

            while (left < right)
            {
                while (comparer(keys[++left], pivot) < 0) ;
                while (comparer(pivot, keys[--right]) < 0) ;

                if (left >= right)
                    break;

                Swap(keys, left, right);
            }

            // Put pivot in the right location.
            if (left != hi - 1)
            {
                Swap(keys, left, hi - 1);
            }
            return left;
        }

        private static void HeapSort(Span<T> keys, Comparison<T> comparer)
        {
            Debug.Assert(comparer != null);
            Debug.Assert(!keys.IsEmpty);

            int n = keys.Length;
            for (int i = n >> 1; i >= 1; i--)
            {
                DownHeap(keys, i, n, comparer);
            }

            for (int i = n; i > 1; i--)
            {
                Swap(keys, 0, i - 1);
                DownHeap(keys, 1, i - 1, comparer);
            }
        }

        private static void DownHeap(Span<T> keys, int i, int n, Comparison<T> comparer)
        {
            Debug.Assert(comparer != null);

            T d = keys[i - 1];
            while (i <= n >> 1)
            {
                int child = 2 * i;
                if (child < n && comparer(keys[child - 1], keys[child]) < 0)
                {
                    child++;
                }

                if (!(comparer(d, keys[child - 1]) < 0))
                    break;

                keys[i - 1] = keys[child - 1];
                i = child;
            }

            keys[i - 1] = d;
        }

        private static void InsertionSort(Span<T> keys, Comparison<T> comparer)
        {
            for (int i = 0; i < keys.Length - 1; i++)
            {
                T t = keys[i + 1];

                int j = i;
                while (j >= 0 && comparer(t, keys[j]) < 0)
                {
                    keys[j + 1] = keys[j];
                    j--;
                }

                keys[j + 1] = t;
            }
        }
#endif
    }

    internal sealed partial class GenericArraySortHelper<T>
        where T : IComparable<T>
    {
        // Do not add a constructor to this class because ArraySortHelper<T>.CreateSortHelper will not execute it

        #region IArraySortHelper<T> Members

        public void Sort(Span<T> keys, IComparer<T>? comparer)
        {
#if CORECLR
            ArraySortHelper<T>.SortWithComparer(keys, comparer);
#else
            try
            {
                if (comparer == null || comparer == Comparer<T>.Default)
                {
                    if (keys.Length > 1)
                    {
                        // For floating-point, do a pre-pass to move all NaNs to the beginning
                        // so that we can do an optimized comparison as part of the actual sort
                        // on the remainder of the values.
                        if (typeof(T) == typeof(double) ||
                            typeof(T) == typeof(float) ||
                            typeof(T) == typeof(Half))
                        {
                            int nanLeft = SortUtils.MoveNansToFront(keys, default(Span<byte>));
                            if (nanLeft == keys.Length)
                            {
                                return;
                            }
                            keys = keys.Slice(nanLeft);
                        }

                        IntroSort(keys, 2 * (BitOperations.Log2((uint)keys.Length) + 1));
                    }
                }
                else
                {
                    ArraySortHelper<T>.IntrospectiveSort(keys, comparer.Compare);
                }
            }
            catch (IndexOutOfRangeException)
            {
                ThrowHelper.ThrowArgumentException_BadComparer(comparer);
            }
            catch (Exception e)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, e);
            }
#endif
        }

        public int BinarySearch(T[] array, int index, int length, T value, IComparer<T>? comparer)
        {
            Debug.Assert(array != null, "Check the arguments in the caller!");
            Debug.Assert(index >= 0 && length >= 0 && (array.Length - index >= length), "Check the arguments in the caller!");

            try
            {
                if (comparer == null || comparer == Comparer<T>.Default)
                {
                    return BinarySearch(array, index, length, value);
                }
                else
                {
                    return ArraySortHelper<T>.InternalBinarySearch(array, index, length, value, comparer);
                }
            }
            catch (Exception e)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, e);
                return 0;
            }
        }

        #endregion

        // This function is called when the user doesn't specify any comparer.
        // Since T is constrained here, we can call IComparable<T>.CompareTo here.
        // We can avoid boxing for value type and casting for reference types.
#if CORECLR
        private static class BinarySearchComparerTraits
        {
            private static readonly Reflection.MethodInfo s_implementation =
                typeof(T).GetInterfaceMap(typeof(IComparable<T>)).TargetMethods[0];
            internal static readonly Array.SoaPrototypeSegment? DecimalColumn =
                Array.FindSoaDecimalComparisonColumn<T>(s_implementation);
            internal static readonly bool CompareOnCopy = HasReadOnlyComparison();

            private static bool HasReadOnlyComparison()
            {
                return s_implementation.DeclaringType == typeof(T) &&
                    (s_implementation.IsDefined(typeof(IsReadOnlyAttribute), inherit: false) ||
                     typeof(T).IsDefined(typeof(IsReadOnlyAttribute), inherit: false));
            }
        }
#endif

        private static int BinarySearch(T[] array, int index, int length, T value)
        {
#if CORECLR
            bool canSortStrided = Array.CanSortStrided<T>() && Array.CanUseDeclaredMethodBody;
            // Preparing the column costs more than a few inline comparisons on short ranges.
            const int MinColumnSearchLength = 16 * 1024;
            if (canSortStrided && length >= MinColumnSearchLength &&
                BinarySearchComparerTraits.DecimalColumn is { } column && Array.HasSoaLayout(array))
                return Array.BinarySearchSoaDecimalColumn(array, index, length, value, column);

            // A copy enables inlining for small ranges. Larger ranges benefit from reading
            // only the fields used by the comparer through the logical receiver.
            const int MaxCopySearchBytes = 1024 * 1024;
            bool compareOnCopy = canSortStrided &&
                length <= MaxCopySearchBytes / Unsafe.SizeOf<T>() &&
                BinarySearchComparerTraits.CompareOnCopy;
#endif
            int lo = index;
            int hi = index + length - 1;
            while (lo <= hi)
            {
                int i = lo + ((hi - lo) >> 1);
                int order;
                if (array[i] == null)
                {
                    order = (value == null) ? 0 : -1;
                }
                else
                {
#if CORECLR
                    if (compareOnCopy)
                    {
                        T row = array[i];
                        order = row.CompareTo(value);
                    }
                    else
#endif
                    {
                        order = array[i].CompareTo(value);
                    }
                }

                if (order == 0)
                {
                    return i;
                }

                if (order < 0)
                {
                    lo = i + 1;
                }
                else
                {
                    hi = i - 1;
                }
            }

            return ~lo;
        }

#if !CORECLR
        /// <summary>Swaps the values in the two references if the first is greater than the second.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void SwapIfGreater(ref T i, ref T j)
        {
            if (i != null && GreaterThan(ref i, ref j))
            {
                Swap(ref i, ref j);
            }
        }

        /// <summary>Swaps the values in the two references, regardless of whether the two references are the same.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Swap(ref T i, ref T j)
        {
            Debug.Assert(!Unsafe.AreSame(ref i, ref j));

            T t = i;
            i = j;
            j = t;
        }

        // IntroSort is recursive; block it from being inlined into itself as
        // this is currenly not profitable.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void IntroSort(Span<T> keys, int depthLimit)
        {
            Debug.Assert(!keys.IsEmpty);
            Debug.Assert(depthLimit >= 0);

            int partitionSize = keys.Length;
            while (partitionSize > 1)
            {
                if (partitionSize <= Array.IntrosortSizeThreshold)
                {
                    if (partitionSize == 2)
                    {
                        SwapIfGreater(ref keys[0], ref keys[1]);
                        return;
                    }

                    if (partitionSize == 3)
                    {
                        ref T hiRef = ref keys[2];
                        ref T him1Ref = ref keys[1];
                        ref T loRef = ref keys[0];

                        SwapIfGreater(ref loRef, ref him1Ref);
                        SwapIfGreater(ref loRef, ref hiRef);
                        SwapIfGreater(ref him1Ref, ref hiRef);
                        return;
                    }

                    InsertionSort(keys.Slice(0, partitionSize));
                    return;
                }

                if (depthLimit == 0)
                {
                    HeapSort(keys.Slice(0, partitionSize));
                    return;
                }
                depthLimit--;

                int p = PickPivotAndPartition(keys.Slice(0, partitionSize));

                // Note we've already partitioned around the pivot and do not have to move the pivot again.
                IntroSort(keys[(p + 1)..partitionSize], depthLimit);
                partitionSize = p;
            }
        }

        private static unsafe int PickPivotAndPartition(Span<T> keys)
        {
            Debug.Assert(keys.Length >= Array.IntrosortSizeThreshold);

            // Use median-of-three to select a pivot. Grab a reference to the 0th, Length-1th, and Length/2th elements, and sort them.
            ref T zeroRef = ref MemoryMarshal.GetReference(keys);
            ref T lastRef = ref Unsafe.Add(ref zeroRef, keys.Length - 1);
            ref T middleRef = ref Unsafe.Add(ref zeroRef, (keys.Length - 1) >> 1);
            SwapIfGreater(ref zeroRef, ref middleRef);
            SwapIfGreater(ref zeroRef, ref lastRef);
            SwapIfGreater(ref middleRef, ref lastRef);

            // Select the middle value as the pivot, and move it to be just before the last element.
            ref T nextToLastRef = ref Unsafe.Add(ref zeroRef, keys.Length - 2);
            T pivot = middleRef;
            Swap(ref middleRef, ref nextToLastRef);

            // Walk the left and right pointers, swapping elements as necessary, until they cross.
            ref T leftRef = ref zeroRef, rightRef = ref nextToLastRef;
            while (Unsafe.IsAddressLessThan(ref leftRef, ref rightRef))
            {
                if (pivot == null)
                {
                    while (Unsafe.IsAddressLessThan(ref leftRef, ref nextToLastRef) && (leftRef = ref Unsafe.Add(ref leftRef, 1)) == null) ;
                    while (Unsafe.IsAddressGreaterThan(ref rightRef, ref zeroRef) && (rightRef = ref Unsafe.Add(ref rightRef, -1)) != null) ;
                }
                else
                {
                    while (Unsafe.IsAddressLessThan(ref leftRef, ref nextToLastRef) && GreaterThan(ref pivot, ref leftRef = ref Unsafe.Add(ref leftRef, 1))) ;
                    while (Unsafe.IsAddressGreaterThan(ref rightRef, ref zeroRef) && LessThan(ref pivot, ref rightRef = ref Unsafe.Add(ref rightRef, -1))) ;
                }

                if (Unsafe.IsAddressGreaterThanOrEqualTo(ref leftRef, ref rightRef))
                {
                    break;
                }

                Swap(ref leftRef, ref rightRef);
            }

            // Put the pivot in the correct location.
            if (!Unsafe.AreSame(ref leftRef, ref nextToLastRef))
            {
                Swap(ref leftRef, ref nextToLastRef);
            }

            return (int)((nint)Unsafe.ByteOffset(ref zeroRef, ref leftRef) / sizeof(T));
        }

        private static void HeapSort(Span<T> keys)
        {
            Debug.Assert(!keys.IsEmpty);

            int n = keys.Length;
            for (int i = n >> 1; i >= 1; i--)
            {
                DownHeap(keys, i, n);
            }

            for (int i = n; i > 1; i--)
            {
                Swap(ref keys[0], ref keys[i - 1]);
                DownHeap(keys, 1, i - 1);
            }
        }

        private static void DownHeap(Span<T> keys, int i, int n)
        {
            T d = keys[i - 1];
            while (i <= n >> 1)
            {
                int child = 2 * i;
                if (child < n && (keys[child - 1] == null || LessThan(ref keys[child - 1], ref keys[child])))
                {
                    child++;
                }

                if (keys[child - 1] == null || !LessThan(ref d, ref keys[child - 1]))
                    break;

                keys[i - 1] = keys[child - 1];
                i = child;
            }

            keys[i - 1] = d;
        }

        private static void InsertionSort(Span<T> keys)
        {
            for (int i = 0; i < keys.Length - 1; i++)
            {
                T t = Unsafe.Add(ref MemoryMarshal.GetReference(keys), i + 1);

                int j = i;
                while (j >= 0 && (t == null || LessThan(ref t, ref Unsafe.Add(ref MemoryMarshal.GetReference(keys), j))))
                {
                    Unsafe.Add(ref MemoryMarshal.GetReference(keys), j + 1) = Unsafe.Add(ref MemoryMarshal.GetReference(keys), j);
                    j--;
                }

                Unsafe.Add(ref MemoryMarshal.GetReference(keys), j + 1) = t!;
            }
        }

        // - These methods exist for use in sorting, where the additional operations present in
        //   the CompareTo methods that would otherwise be used on these primitives add non-trivial overhead,
        //   in particular for floating point where the CompareTo methods need to factor in NaNs.
        // - The floating-point comparisons here assume no NaNs, which is valid only because the sorting routines
        //   themselves special-case NaN with a pre-pass that ensures none are present in the values being sorted
        //   by moving them all to the front first and then sorting the rest.
        // - These are duplicated here rather than being on a helper type due to current limitations around generic inlining.

        [MethodImpl(MethodImplOptions.AggressiveInlining)] // compiles to a single comparison or method call
        private static bool LessThan(ref T left, ref T right)
        {
            if (typeof(T) == typeof(byte)) return (byte)(object)left < (byte)(object)right;
            if (typeof(T) == typeof(sbyte)) return (sbyte)(object)left < (sbyte)(object)right;
            if (typeof(T) == typeof(ushort)) return (ushort)(object)left < (ushort)(object)right;
            if (typeof(T) == typeof(short)) return (short)(object)left < (short)(object)right;
            if (typeof(T) == typeof(uint)) return (uint)(object)left < (uint)(object)right;
            if (typeof(T) == typeof(int)) return (int)(object)left < (int)(object)right;
            if (typeof(T) == typeof(ulong)) return (ulong)(object)left < (ulong)(object)right;
            if (typeof(T) == typeof(long)) return (long)(object)left < (long)(object)right;
            if (typeof(T) == typeof(nuint)) return (nuint)(object)left < (nuint)(object)right;
            if (typeof(T) == typeof(nint)) return (nint)(object)left < (nint)(object)right;
            if (typeof(T) == typeof(float)) return (float)(object)left < (float)(object)right;
            if (typeof(T) == typeof(double)) return (double)(object)left < (double)(object)right;
            if (typeof(T) == typeof(Half)) return (Half)(object)left < (Half)(object)right;
            return left.CompareTo(right) < 0 ? true : false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)] // compiles to a single comparison or method call
        private static bool GreaterThan(ref T left, ref T right)
        {
            if (typeof(T) == typeof(byte)) return (byte)(object)left > (byte)(object)right;
            if (typeof(T) == typeof(sbyte)) return (sbyte)(object)left > (sbyte)(object)right;
            if (typeof(T) == typeof(ushort)) return (ushort)(object)left > (ushort)(object)right;
            if (typeof(T) == typeof(short)) return (short)(object)left > (short)(object)right;
            if (typeof(T) == typeof(uint)) return (uint)(object)left > (uint)(object)right;
            if (typeof(T) == typeof(int)) return (int)(object)left > (int)(object)right;
            if (typeof(T) == typeof(ulong)) return (ulong)(object)left > (ulong)(object)right;
            if (typeof(T) == typeof(long)) return (long)(object)left > (long)(object)right;
            if (typeof(T) == typeof(nuint)) return (nuint)(object)left > (nuint)(object)right;
            if (typeof(T) == typeof(nint)) return (nint)(object)left > (nint)(object)right;
            if (typeof(T) == typeof(float)) return (float)(object)left > (float)(object)right;
            if (typeof(T) == typeof(double)) return (double)(object)left > (double)(object)right;
            if (typeof(T) == typeof(Half)) return (Half)(object)left > (Half)(object)right;
            return left.CompareTo(right) > 0 ? true : false;
        }
#endif
    }

    #endregion

#if !CORECLR
    #region ArraySortHelper for paired key and value arrays

    internal sealed partial class ArraySortHelper<TKey, TValue>
    {
        public void Sort(Span<TKey> keys, Span<TValue> values, IComparer<TKey>? comparer)
        {
            // Add a try block here to detect IComparers (or their
            // underlying IComparables, etc) that are bogus.
            try
            {
                IntrospectiveSort(keys, values, comparer ?? Comparer<TKey>.Default);
            }
            catch (IndexOutOfRangeException)
            {
                ThrowHelper.ThrowArgumentException_BadComparer(comparer);
            }
            catch (Exception e)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, e);
            }
        }

        private static void SwapIfGreaterWithValues(Span<TKey> keys, Span<TValue> values, IComparer<TKey> comparer, int i, int j)
        {
            Debug.Assert(comparer != null);
            Debug.Assert(0 <= i && i < keys.Length && i < values.Length);
            Debug.Assert(0 <= j && j < keys.Length && j < values.Length);
            Debug.Assert(i != j);

            if (comparer.Compare(keys[i], keys[j]) > 0)
            {
                TKey key = keys[i];
                keys[i] = keys[j];
                keys[j] = key;

                TValue value = values[i];
                values[i] = values[j];
                values[j] = value;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Swap(Span<TKey> keys, Span<TValue> values, int i, int j)
        {
            Debug.Assert(i != j);

            TKey k = keys[i];
            keys[i] = keys[j];
            keys[j] = k;

            TValue v = values[i];
            values[i] = values[j];
            values[j] = v;
        }

        internal static void IntrospectiveSort(Span<TKey> keys, Span<TValue> values, IComparer<TKey> comparer)
        {
            Debug.Assert(comparer != null);
            Debug.Assert(keys.Length == values.Length);

            if (keys.Length > 1)
            {
                IntroSort(keys, values, 2 * (BitOperations.Log2((uint)keys.Length) + 1), comparer);
            }
        }

        private static void IntroSort(Span<TKey> keys, Span<TValue> values, int depthLimit, IComparer<TKey> comparer)
        {
            Debug.Assert(!keys.IsEmpty);
            Debug.Assert(values.Length == keys.Length);
            Debug.Assert(depthLimit >= 0);
            Debug.Assert(comparer != null);

            int partitionSize = keys.Length;
            while (partitionSize > 1)
            {
                if (partitionSize <= Array.IntrosortSizeThreshold)
                {

                    if (partitionSize == 2)
                    {
                        SwapIfGreaterWithValues(keys, values, comparer, 0, 1);
                        return;
                    }

                    if (partitionSize == 3)
                    {
                        SwapIfGreaterWithValues(keys, values, comparer, 0, 1);
                        SwapIfGreaterWithValues(keys, values, comparer, 0, 2);
                        SwapIfGreaterWithValues(keys, values, comparer, 1, 2);
                        return;
                    }

                    InsertionSort(keys.Slice(0, partitionSize), values.Slice(0, partitionSize), comparer);
                    return;
                }

                if (depthLimit == 0)
                {
                    HeapSort(keys.Slice(0, partitionSize), values.Slice(0, partitionSize), comparer);
                    return;
                }
                depthLimit--;

                int p = PickPivotAndPartition(keys.Slice(0, partitionSize), values.Slice(0, partitionSize), comparer);

                // Note we've already partitioned around the pivot and do not have to move the pivot again.
                IntroSort(keys[(p + 1)..partitionSize], values[(p + 1)..partitionSize], depthLimit, comparer);
                partitionSize = p;
            }
        }

        private static int PickPivotAndPartition(Span<TKey> keys, Span<TValue> values, IComparer<TKey> comparer)
        {
            Debug.Assert(keys.Length >= Array.IntrosortSizeThreshold);
            Debug.Assert(comparer != null);

            int hi = keys.Length - 1;

            // Compute median-of-three.  But also partition them, since we've done the comparison.
            int middle = hi >> 1;

            // Sort lo, mid and hi appropriately, then pick mid as the pivot.
            SwapIfGreaterWithValues(keys, values, comparer, 0, middle);  // swap the low with the mid point
            SwapIfGreaterWithValues(keys, values, comparer, 0, hi);   // swap the low with the high
            SwapIfGreaterWithValues(keys, values, comparer, middle, hi); // swap the middle with the high

            TKey pivot = keys[middle];
            Swap(keys, values, middle, hi - 1);
            int left = 0, right = hi - 1;  // We already partitioned lo and hi and put the pivot in hi - 1.  And we pre-increment & decrement below.

            while (left < right)
            {
                while (comparer.Compare(keys[++left], pivot) < 0) ;
                while (comparer.Compare(pivot, keys[--right]) < 0) ;

                if (left >= right)
                    break;

                Swap(keys, values, left, right);
            }

            // Put pivot in the right location.
            if (left != hi - 1)
            {
                Swap(keys, values, left, hi - 1);
            }
            return left;
        }

        private static void HeapSort(Span<TKey> keys, Span<TValue> values, IComparer<TKey> comparer)
        {
            Debug.Assert(comparer != null);
            Debug.Assert(!keys.IsEmpty);

            int n = keys.Length;
            for (int i = n >> 1; i >= 1; i--)
            {
                DownHeap(keys, values, i, n, comparer);
            }

            for (int i = n; i > 1; i--)
            {
                Swap(keys, values, 0, i - 1);
                DownHeap(keys, values, 1, i - 1, comparer);
            }
        }

        private static void DownHeap(Span<TKey> keys, Span<TValue> values, int i, int n, IComparer<TKey> comparer)
        {
            Debug.Assert(comparer != null);

            TKey d = keys[i - 1];
            TValue dValue = values[i - 1];

            while (i <= n >> 1)
            {
                int child = 2 * i;
                if (child < n && comparer.Compare(keys[child - 1], keys[child]) < 0)
                {
                    child++;
                }

                if (!(comparer.Compare(d, keys[child - 1]) < 0))
                    break;

                keys[i - 1] = keys[child - 1];
                values[i - 1] = values[child - 1];
                i = child;
            }

            keys[i - 1] = d;
            values[i - 1] = dValue;
        }

        private static void InsertionSort(Span<TKey> keys, Span<TValue> values, IComparer<TKey> comparer)
        {
            Debug.Assert(comparer != null);

            for (int i = 0; i < keys.Length - 1; i++)
            {
                TKey t = keys[i + 1];
                TValue tValue = values[i + 1];

                int j = i;
                while (j >= 0 && comparer.Compare(t, keys[j]) < 0)
                {
                    keys[j + 1] = keys[j];
                    values[j + 1] = values[j];
                    j--;
                }

                keys[j + 1] = t;
                values[j + 1] = tValue;
            }
        }
    }

    internal sealed partial class GenericArraySortHelper<TKey, TValue>
        where TKey : IComparable<TKey>
    {
        public void Sort(Span<TKey> keys, Span<TValue> values, IComparer<TKey>? comparer)
        {
            // Add a try block here to detect IComparers (or their
            // underlying IComparables, etc) that are bogus.
            try
            {
                if (comparer == null || comparer == Comparer<TKey>.Default)
                {
                    if (keys.Length > 1)
                    {
                        // For floating-point, do a pre-pass to move all NaNs to the beginning
                        // so that we can do an optimized comparison as part of the actual sort
                        // on the remainder of the values.
                        if (typeof(TKey) == typeof(double) ||
                            typeof(TKey) == typeof(float) ||
                            typeof(TKey) == typeof(Half))
                        {
                            int nanLeft = SortUtils.MoveNansToFront(keys, values);
                            if (nanLeft == keys.Length)
                            {
                                return;
                            }
                            keys = keys.Slice(nanLeft);
                            values = values.Slice(nanLeft);
                        }

                        IntroSort(keys, values, 2 * (BitOperations.Log2((uint)keys.Length) + 1));
                    }
                }
                else
                {
                    ArraySortHelper<TKey, TValue>.IntrospectiveSort(keys, values, comparer);
                }
            }
            catch (IndexOutOfRangeException)
            {
                ThrowHelper.ThrowArgumentException_BadComparer(comparer);
            }
            catch (Exception e)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, e);
            }
        }

        private static void SwapIfGreaterWithValues(Span<TKey> keys, Span<TValue> values, int i, int j)
        {
            Debug.Assert(i != j);

            ref TKey keyRef = ref keys[i];
            if (keyRef != null && GreaterThan(ref keyRef, ref keys[j]))
            {
                TKey key = keyRef;
                keys[i] = keys[j];
                keys[j] = key;

                TValue value = values[i];
                values[i] = values[j];
                values[j] = value;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Swap(Span<TKey> keys, Span<TValue> values, int i, int j)
        {
            Debug.Assert(i != j);

            TKey k = keys[i];
            keys[i] = keys[j];
            keys[j] = k;

            TValue v = values[i];
            values[i] = values[j];
            values[j] = v;
        }

        private static void IntroSort(Span<TKey> keys, Span<TValue> values, int depthLimit)
        {
            Debug.Assert(!keys.IsEmpty);
            Debug.Assert(values.Length == keys.Length);
            Debug.Assert(depthLimit >= 0);

            int partitionSize = keys.Length;
            while (partitionSize > 1)
            {
                if (partitionSize <= Array.IntrosortSizeThreshold)
                {

                    if (partitionSize == 2)
                    {
                        SwapIfGreaterWithValues(keys, values, 0, 1);
                        return;
                    }

                    if (partitionSize == 3)
                    {
                        SwapIfGreaterWithValues(keys, values, 0, 1);
                        SwapIfGreaterWithValues(keys, values, 0, 2);
                        SwapIfGreaterWithValues(keys, values, 1, 2);
                        return;
                    }

                    InsertionSort(keys.Slice(0, partitionSize), values.Slice(0, partitionSize));
                    return;
                }

                if (depthLimit == 0)
                {
                    HeapSort(keys.Slice(0, partitionSize), values.Slice(0, partitionSize));
                    return;
                }
                depthLimit--;

                int p = PickPivotAndPartition(keys.Slice(0, partitionSize), values.Slice(0, partitionSize));

                // Note we've already partitioned around the pivot and do not have to move the pivot again.
                IntroSort(keys[(p + 1)..partitionSize], values[(p + 1)..partitionSize], depthLimit);
                partitionSize = p;
            }
        }

        private static int PickPivotAndPartition(Span<TKey> keys, Span<TValue> values)
        {
            Debug.Assert(keys.Length >= Array.IntrosortSizeThreshold);

            int hi = keys.Length - 1;

            // Compute median-of-three.  But also partition them, since we've done the comparison.
            int middle = hi >> 1;

            // Sort lo, mid and hi appropriately, then pick mid as the pivot.
            SwapIfGreaterWithValues(keys, values, 0, middle);  // swap the low with the mid point
            SwapIfGreaterWithValues(keys, values, 0, hi);   // swap the low with the high
            SwapIfGreaterWithValues(keys, values, middle, hi); // swap the middle with the high

            TKey pivot = keys[middle];
            Swap(keys, values, middle, hi - 1);
            int left = 0, right = hi - 1;  // We already partitioned lo and hi and put the pivot in hi - 1.  And we pre-increment & decrement below.

            while (left < right)
            {
                if (pivot == null)
                {
                    while (left < (hi - 1) && keys[++left] == null) ;
                    while (right > 0 && keys[--right] != null) ;
                }
                else
                {
                    while (GreaterThan(ref pivot, ref keys[++left])) ;
                    while (LessThan(ref pivot, ref keys[--right])) ;
                }

                if (left >= right)
                    break;

                Swap(keys, values, left, right);
            }

            // Put pivot in the right location.
            if (left != hi - 1)
            {
                Swap(keys, values, left, hi - 1);
            }
            return left;
        }

        private static void HeapSort(Span<TKey> keys, Span<TValue> values)
        {
            Debug.Assert(!keys.IsEmpty);

            int n = keys.Length;
            for (int i = n >> 1; i >= 1; i--)
            {
                DownHeap(keys, values, i, n);
            }

            for (int i = n; i > 1; i--)
            {
                Swap(keys, values, 0, i - 1);
                DownHeap(keys, values, 1, i - 1);
            }
        }

        private static void DownHeap(Span<TKey> keys, Span<TValue> values, int i, int n)
        {
            TKey d = keys[i - 1];
            TValue dValue = values[i - 1];

            while (i <= n >> 1)
            {
                int child = 2 * i;
                if (child < n && (keys[child - 1] == null || LessThan(ref keys[child - 1], ref keys[child])))
                {
                    child++;
                }

                if (keys[child - 1] == null || !LessThan(ref d, ref keys[child - 1]))
                    break;

                keys[i - 1] = keys[child - 1];
                values[i - 1] = values[child - 1];
                i = child;
            }

            keys[i - 1] = d;
            values[i - 1] = dValue;
        }

        private static void InsertionSort(Span<TKey> keys, Span<TValue> values)
        {
            for (int i = 0; i < keys.Length - 1; i++)
            {
                TKey t = keys[i + 1];
                TValue tValue = values[i + 1];

                int j = i;
                while (j >= 0 && (t == null || LessThan(ref t, ref keys[j])))
                {
                    keys[j + 1] = keys[j];
                    values[j + 1] = values[j];
                    j--;
                }

                keys[j + 1] = t!;
                values[j + 1] = tValue;
            }
        }

        // - These methods exist for use in sorting, where the additional operations present in
        //   the CompareTo methods that would otherwise be used on these primitives add non-trivial overhead,
        //   in particular for floating point where the CompareTo methods need to factor in NaNs.
        // - The floating-point comparisons here assume no NaNs, which is valid only because the sorting routines
        //   themselves special-case NaN with a pre-pass that ensures none are present in the values being sorted
        //   by moving them all to the front first and then sorting the rest.
        // - These are duplicated here rather than being on a helper type due to current limitations around generic inlining.

        [MethodImpl(MethodImplOptions.AggressiveInlining)] // compiles to a single comparison or method call
        private static bool LessThan(ref TKey left, ref TKey right)
        {
            if (typeof(TKey) == typeof(byte)) return (byte)(object)left < (byte)(object)right;
            if (typeof(TKey) == typeof(sbyte)) return (sbyte)(object)left < (sbyte)(object)right;
            if (typeof(TKey) == typeof(ushort)) return (ushort)(object)left < (ushort)(object)right;
            if (typeof(TKey) == typeof(short)) return (short)(object)left < (short)(object)right;
            if (typeof(TKey) == typeof(uint)) return (uint)(object)left < (uint)(object)right;
            if (typeof(TKey) == typeof(int)) return (int)(object)left < (int)(object)right;
            if (typeof(TKey) == typeof(ulong)) return (ulong)(object)left < (ulong)(object)right;
            if (typeof(TKey) == typeof(long)) return (long)(object)left < (long)(object)right;
            if (typeof(TKey) == typeof(nuint)) return (nuint)(object)left < (nuint)(object)right;
            if (typeof(TKey) == typeof(nint)) return (nint)(object)left < (nint)(object)right;
            if (typeof(TKey) == typeof(float)) return (float)(object)left < (float)(object)right;
            if (typeof(TKey) == typeof(double)) return (double)(object)left < (double)(object)right;
            if (typeof(TKey) == typeof(Half)) return (Half)(object)left < (Half)(object)right;
            return left.CompareTo(right) < 0 ? true : false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)] // compiles to a single comparison or method call
        private static bool GreaterThan(ref TKey left, ref TKey right)
        {
            if (typeof(TKey) == typeof(byte)) return (byte)(object)left > (byte)(object)right;
            if (typeof(TKey) == typeof(sbyte)) return (sbyte)(object)left > (sbyte)(object)right;
            if (typeof(TKey) == typeof(ushort)) return (ushort)(object)left > (ushort)(object)right;
            if (typeof(TKey) == typeof(short)) return (short)(object)left > (short)(object)right;
            if (typeof(TKey) == typeof(uint)) return (uint)(object)left > (uint)(object)right;
            if (typeof(TKey) == typeof(int)) return (int)(object)left > (int)(object)right;
            if (typeof(TKey) == typeof(ulong)) return (ulong)(object)left > (ulong)(object)right;
            if (typeof(TKey) == typeof(long)) return (long)(object)left > (long)(object)right;
            if (typeof(TKey) == typeof(nuint)) return (nuint)(object)left > (nuint)(object)right;
            if (typeof(TKey) == typeof(nint)) return (nint)(object)left > (nint)(object)right;
            if (typeof(TKey) == typeof(float)) return (float)(object)left > (float)(object)right;
            if (typeof(TKey) == typeof(double)) return (double)(object)left > (double)(object)right;
            if (typeof(TKey) == typeof(Half)) return (Half)(object)left > (Half)(object)right;
            return left.CompareTo(right) > 0 ? true : false;
        }
    }

    #endregion

    /// <summary>Helper methods for use in array/span sorting routines.</summary>
    internal static class SortUtils
    {
        public static int MoveNansToFront<TKey, TValue>(Span<TKey> keys, Span<TValue> values) where TKey : notnull
        {
            Debug.Assert(typeof(TKey) == typeof(double) || typeof(TKey) == typeof(float));

            int left = 0;

            for (int i = 0; i < keys.Length; i++)
            {
                if ((typeof(TKey) == typeof(double) && double.IsNaN((double)(object)keys[i])) ||
                    (typeof(TKey) == typeof(float) && float.IsNaN((float)(object)keys[i])) ||
                    (typeof(TKey) == typeof(Half) && Half.IsNaN((Half)(object)keys[i])))
                {
                    TKey temp = keys[left];
                    keys[left] = keys[i];
                    keys[i] = temp;

                    if ((uint)i < (uint)values.Length) // check to see if we have values
                    {
                        TValue tempValue = values[left];
                        values[left] = values[i];
                        values[i] = tempValue;
                    }

                    left++;
                }
            }

            return left;
        }
    }

    #region ArraySortHelper for TComparer

    #region ArraySortHelper for single arrays

    internal sealed class ArraySortHelperForTComparer<T, TComparer>
        where TComparer : IComparer<T>
    {
        internal static void Sort(Span<T> keys, TComparer comparer)
        {
            Debug.Assert(comparer != null);

            // Add a try block here to detect bogus comparisons
            try
            {
                IntrospectiveSort(keys, comparer);
            }
            catch (IndexOutOfRangeException)
            {
                ThrowHelper.ThrowArgumentException_BadComparer(comparer);
            }
            catch (Exception e)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, e);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Swap(Span<T> a, int i, int j)
        {
            Debug.Assert(i != j);

            T t = a[i];
            a[i] = a[j];
            a[j] = t;
        }

        private static void SwapIfGreater(Span<T> keys, TComparer comparer, int i, int j)
        {
            Debug.Assert(i != j);

            if (comparer.Compare(keys[i], keys[j]) > 0)
            {
                T key = keys[i];
                keys[i] = keys[j];
                keys[j] = key;
            }
        }

        internal static void IntrospectiveSort(Span<T> keys, TComparer comparer)
        {
            Debug.Assert(comparer != null);

            if (keys.Length > 1)
            {
                IntroSort(keys, 2 * (BitOperations.Log2((uint)keys.Length) + 1), comparer);
            }
        }

        // IntroSort is recursive; block it from being inlined into itself as
        // this is currenly not profitable.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void IntroSort(Span<T> keys, int depthLimit, TComparer comparer)
        {
            Debug.Assert(!keys.IsEmpty);
            Debug.Assert(depthLimit >= 0);
            Debug.Assert(comparer != null);

            int partitionSize = keys.Length;
            while (partitionSize > 1)
            {
                if (partitionSize <= Array.IntrosortSizeThreshold)
                {
                    if (partitionSize == 2)
                    {
                        SwapIfGreater(keys, comparer, 0, 1);
                        return;
                    }

                    if (partitionSize == 3)
                    {
                        SwapIfGreater(keys, comparer, 0, 1);
                        SwapIfGreater(keys, comparer, 0, 2);
                        SwapIfGreater(keys, comparer, 1, 2);
                        return;
                    }

                    InsertionSort(keys.Slice(0, partitionSize), comparer);
                    return;
                }

                if (depthLimit == 0)
                {
                    HeapSort(keys.Slice(0, partitionSize), comparer);
                    return;
                }
                depthLimit--;

                int p = PickPivotAndPartition(keys.Slice(0, partitionSize), comparer);

                // Note we've already partitioned around the pivot and do not have to move the pivot again.
                IntroSort(keys[(p + 1)..partitionSize], depthLimit, comparer);
                partitionSize = p;
            }
        }

        private static int PickPivotAndPartition(Span<T> keys, TComparer comparer)
        {
            Debug.Assert(keys.Length >= Array.IntrosortSizeThreshold);
            Debug.Assert(comparer != null);

            int hi = keys.Length - 1;

            // Compute median-of-three.  But also partition them, since we've done the comparison.
            int middle = hi >> 1;

            // Sort lo, mid and hi appropriately, then pick mid as the pivot.
            SwapIfGreater(keys, comparer, 0, middle); // swap the low with the mid point
            SwapIfGreater(keys, comparer, 0, hi); // swap the low with the high
            SwapIfGreater(keys, comparer, middle, hi); // swap the middle with the high

            T pivot = keys[middle];
            Swap(keys, middle, hi - 1);
            int left = 0, right = hi - 1; // We already partitioned lo and hi and put the pivot in hi - 1.  And we pre-increment & decrement below.

            while (left < right)
            {
                while (comparer.Compare(keys[++left], pivot) < 0) ;
                while (comparer.Compare(pivot, keys[--right]) < 0) ;

                if (left >= right)
                    break;

                Swap(keys, left, right);
            }

            // Put pivot in the right location.
            if (left != hi - 1)
            {
                Swap(keys, left, hi - 1);
            }
            return left;
        }

        private static void HeapSort(Span<T> keys, TComparer comparer)
        {
            Debug.Assert(comparer != null);
            Debug.Assert(!keys.IsEmpty);

            int n = keys.Length;
            for (int i = n >> 1; i >= 1; i--)
            {
                DownHeap(keys, i, n, comparer);
            }

            for (int i = n; i > 1; i--)
            {
                Swap(keys, 0, i - 1);
                DownHeap(keys, 1, i - 1, comparer);
            }
        }

        private static void DownHeap(Span<T> keys, int i, int n, TComparer comparer)
        {
            Debug.Assert(comparer != null);

            T d = keys[i - 1];
            while (i <= n >> 1)
            {
                int child = 2 * i;
                if (child < n && comparer.Compare(keys[child - 1], keys[child]) < 0)
                {
                    child++;
                }

                if (!(comparer.Compare(d, keys[child - 1]) < 0))
                    break;

                keys[i - 1] = keys[child - 1];
                i = child;
            }

            keys[i - 1] = d;
        }

        private static void InsertionSort(Span<T> keys, TComparer comparer)
        {
            for (int i = 0; i < keys.Length - 1; i++)
            {
                T t = keys[i + 1];

                int j = i;
                while (j >= 0 && comparer.Compare(t, keys[j]) < 0)
                {
                    keys[j + 1] = keys[j];
                    j--;
                }

                keys[j + 1] = t;
            }
        }
    }

    #endregion

    #region ArraySortHelper for paired key and value arrays

    internal sealed class ArraySortHelperForTComparer<TKey, TValue, TComparer>
        where TComparer : IComparer<TKey>
    {
        public static void Sort(Span<TKey> keys, Span<TValue> values, TComparer comparer)
        {
            Debug.Assert(comparer != null);

            // Add a try block here to detect IComparers (or their
            // underlying IComparables, etc) that are bogus.
            try
            {
                IntrospectiveSort(keys, values, comparer);
            }
            catch (IndexOutOfRangeException)
            {
                ThrowHelper.ThrowArgumentException_BadComparer(comparer);
            }
            catch (Exception e)
            {
                ThrowHelper.ThrowInvalidOperationException(ExceptionResource.InvalidOperation_IComparerFailed, e);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Swap(Span<TKey> keys, Span<TValue> values, int i, int j)
        {
            Debug.Assert(i != j);

            TKey k = keys[i];
            keys[i] = keys[j];
            keys[j] = k;

            TValue v = values[i];
            values[i] = values[j];
            values[j] = v;
        }

        private static void SwapIfGreaterWithValues(Span<TKey> keys, Span<TValue> values, TComparer comparer, int i, int j)
        {
            Debug.Assert(comparer != null);
            Debug.Assert(0 <= i && i < keys.Length && i < values.Length);
            Debug.Assert(0 <= j && j < keys.Length && j < values.Length);
            Debug.Assert(i != j);

            if (comparer.Compare(keys[i], keys[j]) > 0)
            {
                TKey key = keys[i];
                keys[i] = keys[j];
                keys[j] = key;

                TValue value = values[i];
                values[i] = values[j];
                values[j] = value;
            }
        }

        internal static void IntrospectiveSort(Span<TKey> keys, Span<TValue> values, TComparer comparer)
        {
            Debug.Assert(comparer != null);
            Debug.Assert(keys.Length == values.Length);

            if (keys.Length > 1)
            {
                IntroSort(keys, values, 2 * (BitOperations.Log2((uint)keys.Length) + 1), comparer);
            }
        }

        private static void IntroSort(Span<TKey> keys, Span<TValue> values, int depthLimit, TComparer comparer)
        {
            Debug.Assert(!keys.IsEmpty);
            Debug.Assert(values.Length == keys.Length);
            Debug.Assert(depthLimit >= 0);
            Debug.Assert(comparer != null);

            int partitionSize = keys.Length;
            while (partitionSize > 1)
            {
                if (partitionSize <= Array.IntrosortSizeThreshold)
                {
                    if (partitionSize == 2)
                    {
                        SwapIfGreaterWithValues(keys, values, comparer, 0, 1);
                        return;
                    }

                    if (partitionSize == 3)
                    {
                        SwapIfGreaterWithValues(keys, values, comparer, 0, 1);
                        SwapIfGreaterWithValues(keys, values, comparer, 0, 2);
                        SwapIfGreaterWithValues(keys, values, comparer, 1, 2);
                        return;
                    }

                    InsertionSort(keys.Slice(0, partitionSize), values.Slice(0, partitionSize), comparer);
                    return;
                }

                if (depthLimit == 0)
                {
                    HeapSort(keys.Slice(0, partitionSize), values.Slice(0, partitionSize), comparer);
                    return;
                }
                depthLimit--;

                int p = PickPivotAndPartition(keys.Slice(0, partitionSize), values.Slice(0, partitionSize), comparer);

                // Note we've already partitioned around the pivot and do not have to move the pivot again.
                IntroSort(keys[(p + 1)..partitionSize], values[(p + 1)..partitionSize], depthLimit, comparer);
                partitionSize = p;
            }
        }

        private static int PickPivotAndPartition(Span<TKey> keys, Span<TValue> values, TComparer comparer)
        {
            Debug.Assert(keys.Length >= Array.IntrosortSizeThreshold);
            Debug.Assert(comparer != null);

            int hi = keys.Length - 1;

            // Compute median-of-three.  But also partition them, since we've done the comparison.
            int middle = hi >> 1;

            // Sort lo, mid and hi appropriately, then pick mid as the pivot.
            SwapIfGreaterWithValues(keys, values, comparer, 0, middle); // swap the low with the mid point
            SwapIfGreaterWithValues(keys, values, comparer, 0, hi); // swap the low with the high
            SwapIfGreaterWithValues(keys, values, comparer, middle, hi); // swap the middle with the high

            TKey pivot = keys[middle];
            Swap(keys, values, middle, hi - 1);
            int left = 0, right = hi - 1; // We already partitioned lo and hi and put the pivot in hi - 1.  And we pre-increment & decrement below.

            while (left < right)
            {
                while (comparer.Compare(keys[++left], pivot) < 0) ;
                while (comparer.Compare(pivot, keys[--right]) < 0) ;

                if (left >= right)
                    break;

                Swap(keys, values, left, right);
            }

            // Put pivot in the right location.
            if (left != hi - 1)
            {
                Swap(keys, values, left, hi - 1);
            }
            return left;
        }

        private static void HeapSort(Span<TKey> keys, Span<TValue> values, TComparer comparer)
        {
            Debug.Assert(comparer != null);
            Debug.Assert(!keys.IsEmpty);

            int n = keys.Length;
            for (int i = n >> 1; i >= 1; i--)
            {
                DownHeap(keys, values, i, n, comparer);
            }

            for (int i = n; i > 1; i--)
            {
                Swap(keys, values, 0, i - 1);
                DownHeap(keys, values, 1, i - 1, comparer);
            }
        }

        private static void DownHeap(Span<TKey> keys, Span<TValue> values, int i, int n, TComparer comparer)
        {
            Debug.Assert(comparer != null);

            TKey d = keys[i - 1];
            TValue dValue = values[i - 1];

            while (i <= n >> 1)
            {
                int child = 2 * i;
                if (child < n && comparer.Compare(keys[child - 1], keys[child]) < 0)
                {
                    child++;
                }

                if (!(comparer.Compare(d, keys[child - 1]) < 0))
                    break;

                keys[i - 1] = keys[child - 1];
                values[i - 1] = values[child - 1];
                i = child;
            }

            keys[i - 1] = d;
            values[i - 1] = dValue;
        }

        private static void InsertionSort(Span<TKey> keys, Span<TValue> values, TComparer comparer)
        {
            Debug.Assert(comparer != null);

            for (int i = 0; i < keys.Length - 1; i++)
            {
                TKey t = keys[i + 1];
                TValue tValue = values[i + 1];

                int j = i;
                while (j >= 0 && comparer.Compare(t, keys[j]) < 0)
                {
                    keys[j + 1] = keys[j];
                    values[j + 1] = values[j];
                    j--;
                }

                keys[j + 1] = t;
                values[j + 1] = tValue;
            }
        }
    }


    #endregion

    #endregion
#endif
}
