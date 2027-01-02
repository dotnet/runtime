// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace System.Collections.Tests
{
    public partial class PriorityQueue_NonGeneric_Tests : TestBase
    {
        protected PriorityQueue<string, int> CreateSmallPriorityQueue(out HashSet<(string, int)> items)
        {
            items = new HashSet<(string, int)>
            {
                ("one", 1),
                ("two", 2),
                ("three", 3)
            };
            var queue = new PriorityQueue<string, int>(items);

            return queue;
        }

        protected PriorityQueue<int, int> CreatePriorityQueue(int initialCapacity, int count)
        {
            var pq = new PriorityQueue<int, int>(initialCapacity);
            for (int i = 0; i < count; i++)
            {
                pq.Enqueue(i, i);
            }

            return pq;
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueDequeue_Empty()
        {
            PriorityQueue<string, int> queue = new PriorityQueue<string, int>();

            Assert.Equal("hello", queue.EnqueueDequeue("hello", 42));
            Assert.Equal(0, queue.Count);
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueDequeue_SmallerThanMin()
        {
            PriorityQueue<string, int> queue = CreateSmallPriorityQueue(out HashSet<(string, int)> enqueuedItems);

            string actualElement = queue.EnqueueDequeue("zero", 0);

            Assert.Equal("zero", actualElement);
            Assert.True(enqueuedItems.SetEquals(queue.UnorderedItems));
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueDequeue_LargerThanMin()
        {
            PriorityQueue<string, int> queue = CreateSmallPriorityQueue(out HashSet<(string, int)> enqueuedItems);

            string actualElement = queue.EnqueueDequeue("four", 4);

            Assert.Equal("one", actualElement);
            Assert.Equal("two", queue.Dequeue());
            Assert.Equal("three", queue.Dequeue());
            Assert.Equal("four", queue.Dequeue());
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueDequeue_EqualToMin()
        {
            PriorityQueue<string, int> queue = CreateSmallPriorityQueue(out HashSet<(string, int)> enqueuedItems);

            string actualElement = queue.EnqueueDequeue("one-not-to-enqueue", 1);

            Assert.Equal("one-not-to-enqueue", actualElement);
            Assert.True(enqueuedItems.SetEquals(queue.UnorderedItems));
        }

        [Fact]
        public void PriorityQueue_EmptyCollection_DequeueEnqueue_ShouldThrowInvalidOperationException()
        {
            var queue = new PriorityQueue<int, int>();

            Assert.Equal(0, queue.Count);
            Assert.Throws<InvalidOperationException>(() => queue.DequeueEnqueue(1, 1));
            Assert.Equal(0, queue.Count);
        }

        [Fact]
        public void PriorityQueue_Generic_DequeueEnqueue_SmallerThanMin()
        {
            PriorityQueue<string, int> queue = CreateSmallPriorityQueue(out HashSet<(string, int)> enqueuedItems);

            string actualElement = queue.DequeueEnqueue("zero", 0);

            Assert.Equal("one", actualElement);
            Assert.Equal("zero", queue.Dequeue());
            Assert.Equal("two", queue.Dequeue());
            Assert.Equal("three", queue.Dequeue());
        }

        [Fact]
        public void PriorityQueue_Generic_DequeueEnqueue_LargerThanMin()
        {
            PriorityQueue<string, int> queue = CreateSmallPriorityQueue(out HashSet<(string, int)> enqueuedItems);

            string actualElement = queue.DequeueEnqueue("four", 4);

            Assert.Equal("one", actualElement);
            Assert.Equal("two", queue.Dequeue());
            Assert.Equal("three", queue.Dequeue());
            Assert.Equal("four", queue.Dequeue());
        }

        [Fact]
        public void PriorityQueue_Generic_DequeueEnqueue_EqualToMin()
        {
            PriorityQueue<string, int> queue = CreateSmallPriorityQueue(out HashSet<(string, int)> enqueuedItems);

            string actualElement = queue.DequeueEnqueue("one-to-replace", 1);

            Assert.Equal("one", actualElement);
            Assert.Equal("one-to-replace", queue.Dequeue());
            Assert.Equal("two", queue.Dequeue());
            Assert.Equal("three", queue.Dequeue());
        }

        [Fact]
        public void PriorityQueue_Generic_Constructor_IEnumerable_Null()
        {
            (string, int)[] itemsToEnqueue = new(string, int)[] { (null, 0), ("one", 1) } ;
            PriorityQueue<string, int> queue = new PriorityQueue<string, int>(itemsToEnqueue);
            Assert.Null(queue.Dequeue());
            Assert.Equal("one", queue.Dequeue());
        }

        [Fact]
        public void PriorityQueue_Generic_Enqueue_Null()
        {
            PriorityQueue<string, int> queue = new PriorityQueue<string, int>();

            queue.Enqueue(element: null, 1);
            queue.Enqueue(element: "zero", 0);
            queue.Enqueue(element: "two", 2);

            Assert.Equal("zero", queue.Dequeue());
            Assert.Null(queue.Dequeue());
            Assert.Equal("two", queue.Dequeue());
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueRange_Null()
        {
            PriorityQueue<string, int> queue = new PriorityQueue<string, int>();

            queue.EnqueueRange(new string[] { null, null, null }, 0);
            queue.EnqueueRange(new string[] { "not null" }, 1);
            queue.EnqueueRange(new string[] { null, null, null }, 0);

            for (int i = 0; i < 6; ++i)
            {
                Assert.Null(queue.Dequeue());
            }

            Assert.Equal("not null", queue.Dequeue());
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueRange_ArrayBatchSiftsNewNodesUp()
        {
            PriorityQueue<int, int> queue = new();

            for (int i = 199; i >= 100; i--)
            {
                queue.Enqueue(i, i);
            }

            (int Element, int Priority)[] batch = Enumerable.Range(0, 100)
                .Reverse()
                .Select(i => (i, i))
                .ToArray();

            queue.EnqueueRange(batch);

            Assert.Equal(200, queue.Count);
            for (int expected = 0; expected < 200; expected++)
            {
                Assert.Equal(expected, queue.Dequeue());
            }

            Assert.Empty(queue.UnorderedItems);
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueRange_NonArrayCollectionWithCustomComparer()
        {
            IComparer<int> comparer = Comparer<int>.Create(static (x, y) => y.CompareTo(x));
            PriorityQueue<int, int> queue = new(comparer);

            for (int i = 100; i >= 1; i--)
            {
                queue.Enqueue(i, i);
            }

            List<(int Element, int Priority)> batch = Enumerable.Range(101, 100)
                .Select(i => (i, i))
                .ToList();

            queue.EnqueueRange(batch);

            Assert.Equal(200, queue.Count);
            for (int expected = 200; expected >= 1; expected--)
            {
                Assert.Equal(expected, queue.Dequeue());
            }

            Assert.Empty(queue.UnorderedItems);
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueRange_ElementsCollectionWithCustomComparer()
        {
            IComparer<int> comparer = Comparer<int>.Create(static (x, y) => y.CompareTo(x));
            PriorityQueue<int, int> queue = new(comparer);

            for (int i = 100; i >= 1; i--)
            {
                queue.Enqueue(i, i);
            }

            List<int> batch = Enumerable.Range(101, 100).ToList();
            queue.EnqueueRange(batch, priority: 200);

            Assert.Equal(200, queue.Count);
            HashSet<int> dequeuedBatch = Enumerable.Range(0, 100).Select(_ => queue.Dequeue()).ToHashSet();
            Assert.Equal(batch.Count, dequeuedBatch.Count);
            Assert.All(batch, item => Assert.Contains(item, dequeuedBatch));

            for (int expected = 100; expected >= 1; expected--)
            {
                Assert.Equal(expected, queue.Dequeue());
            }

            Assert.Empty(queue.UnorderedItems);
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueRange_EqualPriorityArrayWithCustomComparer()
        {
            IComparer<int> comparer = Comparer<int>.Create(static (x, y) => y.CompareTo(x));
            PriorityQueue<int, int> queue = new(comparer);

            for (int i = 100; i >= 1; i--)
            {
                queue.Enqueue(i, i);
            }

            int[] batch = Enumerable.Range(101, 100).ToArray();
            queue.EnqueueRange(batch, priority: 200);

            Assert.Equal(200, queue.Count);
            HashSet<int> dequeuedBatch = Enumerable.Range(0, 100).Select(_ => queue.Dequeue()).ToHashSet();
            Assert.Equal(batch.Length, dequeuedBatch.Count);
            Assert.All(batch, item => Assert.Contains(item, dequeuedBatch));

            for (int expected = 100; expected >= 1; expected--)
            {
                Assert.Equal(expected, queue.Dequeue());
            }

            Assert.Empty(queue.UnorderedItems);
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueRange_LargeBatchIntoNonEmptyQueue()
        {
            PriorityQueue<int, int> queue = new();

            for (int i = 100; i >= 1; i--)
            {
                queue.Enqueue(i, i);
            }

            (int Element, int Priority)[] batch = Enumerable.Range(101, 200)
                .Select(i => (i, i))
                .ToArray();

            queue.EnqueueRange(batch);

            Assert.Equal(300, queue.Count);
            for (int expected = 1; expected <= 300; expected++)
            {
                Assert.Equal(expected, queue.Dequeue());
            }

            Assert.Empty(queue.UnorderedItems);
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueRange_EqualPriorityLargeBatchIntoNonEmptyQueue()
        {
            PriorityQueue<int, int> queue = new();

            for (int i = 100; i >= 1; i--)
            {
                queue.Enqueue(i, i);
            }

            int[] batch = Enumerable.Range(101, 200).ToArray();
            queue.EnqueueRange(batch, priority: 0);

            Assert.Equal(300, queue.Count);
            HashSet<int> dequeuedBatch = Enumerable.Range(0, 200).Select(_ => queue.Dequeue()).ToHashSet();
            Assert.Equal(batch.Length, dequeuedBatch.Count);
            Assert.All(batch, item => Assert.Contains(item, dequeuedBatch));
            for (int expected = 1; expected <= 100; expected++)
            {
                Assert.Equal(expected, queue.Dequeue());
            }

            Assert.Empty(queue.UnorderedItems);
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueRange_VeryLargeBatchIntoNonEmptyQueue()
        {
            PriorityQueue<int, int> queue = new();

            for (int i = 4; i >= 1; i--)
            {
                queue.Enqueue(i, i);
            }

            (int Element, int Priority)[] batch = Enumerable.Range(5, 200)
                .Select(i => (i, i))
                .ToArray();

            queue.EnqueueRange(batch);

            Assert.Equal(204, queue.Count);
            for (int expected = 1; expected <= 204; expected++)
            {
                Assert.Equal(expected, queue.Dequeue());
            }

            Assert.Empty(queue.UnorderedItems);
        }

        [Fact]
        public void PriorityQueue_Generic_EnqueueRange_EqualPriorityVeryLargeBatchIntoNonEmptyQueue()
        {
            PriorityQueue<int, int> queue = new();

            for (int i = 4; i >= 1; i--)
            {
                queue.Enqueue(i, i);
            }

            int[] batch = Enumerable.Range(5, 200).ToArray();
            queue.EnqueueRange(batch, priority: 0);

            Assert.Equal(204, queue.Count);
            HashSet<int> dequeuedBatch = Enumerable.Range(0, 200).Select(_ => queue.Dequeue()).ToHashSet();
            Assert.Equal(batch.Length, dequeuedBatch.Count);
            Assert.All(batch, item => Assert.Contains(item, dequeuedBatch));
            for (int expected = 1; expected <= 4; expected++)
            {
                Assert.Equal(expected, queue.Dequeue());
            }

            Assert.Empty(queue.UnorderedItems);
        }

        [Fact]
        public void PriorityQueue_Generic_Remove_MatchingElement()
        {
            PriorityQueue<string, int> queue = new PriorityQueue<string, int>();
            queue.EnqueueRange([("value0", 0), ("value1", 1), ("value2", 2)]);

            Assert.True(queue.Remove("value1", out string removedElement, out int removedPriority));
            Assert.Equal("value1", removedElement);
            Assert.Equal(1, removedPriority);
            Assert.Equal(2, queue.Count);
        }

        [Fact]
        public void PriorityQueue_Generic_Remove_MismatchElement()
        {
            PriorityQueue<string, int> queue = new PriorityQueue<string, int>();
            queue.EnqueueRange([("value0", 0), ("value1", 1), ("value2", 2)]);

            Assert.False(queue.Remove("value4", out string removedElement, out int removedPriority));
            Assert.Null(removedElement);
            Assert.Equal(0, removedPriority);
            Assert.Equal(3, queue.Count);
        }

        [Fact]
        public void PriorityQueue_Generic_Remove_DuplicateElement()
        {
            PriorityQueue<string, int> queue = new PriorityQueue<string, int>();
            queue.EnqueueRange([("value0", 0), ("value1", 1), ("value0", 2)]);

            Assert.True(queue.Remove("value0", out string removedElement, out int removedPriority));
            Assert.Equal("value0", removedElement);
            Assert.True(removedPriority is 0 or 2);
            Assert.Equal(2, queue.Count);
        }

        [Fact]
        public void PriorityQueue_Generic_Remove_CustomEqualityComparer()
        {
            PriorityQueue<string, int> queue = new PriorityQueue<string, int>();
            queue.EnqueueRange([("value0", 0), ("value1", 1), ("value2", 2)]);
            EqualityComparer<string> equalityComparer = EqualityComparer<string>.Create((left, right) => left[^1] == right[^1]);

            Assert.True(queue.Remove("someOtherValue1", out string removedElement, out int removedPriority, equalityComparer));
            Assert.Equal("value1", removedElement);
            Assert.Equal(1, removedPriority);
            Assert.Equal(2, queue.Count);
        }

        [Fact]
        public void PriorityQueue_Constructor_int_Negative_ThrowsArgumentOutOfRangeException()
        {
            AssertExtensions.Throws<ArgumentOutOfRangeException>("initialCapacity", () => new PriorityQueue<int, int>(-1));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("initialCapacity", () => new PriorityQueue<int, int>(int.MinValue));
        }

        [Fact]
        public void PriorityQueue_Constructor_Enumerable_null_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("items", () => new PriorityQueue<int, int>(items: null));
            AssertExtensions.Throws<ArgumentNullException>("items", () => new PriorityQueue<int, int>(items: null, comparer: Comparer<int>.Default));
        }

        [Fact]
        public void PriorityQueue_EnqueueRange_null_ThrowsArgumentNullException()
        {
            var queue = new PriorityQueue<int, int>();
            AssertExtensions.Throws<ArgumentNullException>("items", () => queue.EnqueueRange(null));
        }

        [Fact]
        public void PriorityQueue_EmptyCollection_Dequeue_ShouldThrowException()
        {
            var queue = new PriorityQueue<int, int>();

            Assert.Equal(0, queue.Count);
            Assert.False(queue.TryDequeue(out _, out _));
            Assert.Throws<InvalidOperationException>(() => queue.Dequeue());
        }

        [Fact]
        public void PriorityQueue_EmptyCollection_Peek_ShouldReturnFalse()
        {
            var queue = new PriorityQueue<int, int>();

            Assert.False(queue.TryPeek(out _, out _));
            Assert.Throws<InvalidOperationException>(() => queue.Peek());
        }

        [Fact]
        public void PriorityQueue_EmptyCollection_Remove_ShouldReturnFalse()
        {
            var queue = new PriorityQueue<string, string>();

            Assert.False(queue.Remove(element: "element", out string removedElement, out string removedPriority));
            Assert.Null(removedElement);
            Assert.Null(removedPriority);
        }

        [Fact]
        public void PriorityQueue_LargeCollection_Remove_ShouldPreserveHeapInvariant()
        {
            // Regression test for https://github.com/dotnet/runtime/issues/107292

            PriorityQueue<int, int> queue = new();
            for (int i = 19; i >= 0; i--)
            {
                queue.Enqueue(i, i);
            }

            queue.Remove(10, out int _, out int _);

            List<int> sortedValues = queue.UnorderedItems
                .OrderBy(e => e.Priority)
                .Select(e => e.Element)
                .ToList();

            List<int> dequeuedValues = new();
            while (queue.Count > 0)
            {
                dequeuedValues.Add(queue.Dequeue());
            }

            Assert.Equal(sortedValues, dequeuedValues);
        }

        #region EnsureCapacity, TrimExcess

        [Fact]
        public void PriorityQueue_EnsureCapacity_Negative_ShouldThrowException()
        {
            PriorityQueue<int, int> queue = new PriorityQueue<int, int>();
            AssertExtensions.Throws<ArgumentOutOfRangeException>("capacity", () => queue.EnsureCapacity(-1));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("capacity", () => queue.EnsureCapacity(int.MinValue));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(0, 5)]
        [InlineData(1, 1)]
        [InlineData(3, 100)]
        public void PriorityQueue_TrimExcess_ShouldNotChangeCount(int initialCapacity, int count)
        {
            PriorityQueue<int, int> queue = CreatePriorityQueue(initialCapacity, count);

            Assert.Equal(count, queue.Count);
            queue.TrimExcess();
            Assert.Equal(count, queue.Count);
        }

        [Theory]
        [MemberData(nameof(ValidPositiveCollectionSizes))]
        public void PriorityQueue_TrimExcess_Repeatedly_ShouldNotChangeCount(int count)
        {
            PriorityQueue<int, int> queue = CreatePriorityQueue(initialCapacity: count, count);

            Assert.Equal(count, queue.Count);
            queue.TrimExcess();
            queue.TrimExcess();
            queue.TrimExcess();
            Assert.Equal(count, queue.Count);
        }

        [Theory]
        [MemberData(nameof(ValidPositiveCollectionSizes))]
        public void PriorityQueue_Generic_EnsureCapacityAndTrimExcess(int count)
        {
            IReadOnlyCollection<(int, int)> itemsToEnqueue = Enumerable.Range(1, count).Select(i => (i, i)).ToArray();
            var queue = new PriorityQueue<int, int>();
            int expectedCount = 0;
            Random random = new Random(Seed: 34);
            int getNextEnsureCapacity() => random.Next(0, count * 2);
            void trimAndEnsureCapacity()
            {
                queue.TrimExcess();

                int capacityAfterEnsureCapacity = queue.EnsureCapacity(getNextEnsureCapacity());
                Assert.Equal(capacityAfterEnsureCapacity, GetUnderlyingBufferCapacity(queue));

                int capacityAfterTrimExcess = (queue.Count < (int)(capacityAfterEnsureCapacity * 0.9)) ? queue.Count : capacityAfterEnsureCapacity;
                queue.TrimExcess();
                Assert.Equal(capacityAfterTrimExcess, GetUnderlyingBufferCapacity(queue));
            };

            foreach ((int element, int priority) in itemsToEnqueue)
            {
                trimAndEnsureCapacity();
                queue.Enqueue(element, priority);
                expectedCount++;
                Assert.Equal(expectedCount, queue.Count);
            }

            while (expectedCount > 0)
            {
                queue.Dequeue();
                trimAndEnsureCapacity();
                expectedCount--;
                Assert.Equal(expectedCount, queue.Count);
            }

            trimAndEnsureCapacity();
            Assert.Equal(0, queue.Count);
        }

        private static int GetUnderlyingBufferCapacity<TPriority, TElement>(PriorityQueue<TPriority, TElement> queue)
        {
            FieldInfo nodesField = typeof(PriorityQueue<TPriority, TElement>).GetField("_nodes", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(nodesField);
            var nodes = ((TElement Element, TPriority Priority)[])nodesField.GetValue(queue);
            return nodes.Length;
        }

        #endregion

        #region Enumeration

        [Theory]
        [MemberData(nameof(GetNonModifyingOperations))]
        public void PriorityQueue_Enumeration_ValidOnNonModifyingOperation(Action<PriorityQueue<int, int>> nonModifyingOperation, int count)
        {
            PriorityQueue<int, int> queue = CreatePriorityQueue(initialCapacity: count, count: count);
            using var enumerator = queue.UnorderedItems.GetEnumerator();
            nonModifyingOperation(queue);
            enumerator.MoveNext();
        }

        [Theory]
        [MemberData(nameof(GetModifyingOperations))]
        public void PriorityQueue_Enumeration_InvalidationOnModifyingOperation(Action<PriorityQueue<int, int>> modifyingOperation, int count)
        {
            PriorityQueue<int, int> queue = CreatePriorityQueue(initialCapacity: count, count: count);
            using var enumerator = queue.UnorderedItems.GetEnumerator();
            modifyingOperation(queue);
            Assert.Throws<InvalidOperationException>(() => enumerator.MoveNext());
        }

        public static IEnumerable<object[]> GetModifyingOperations()
        {
            yield return WrapArg(queue => queue.Enqueue(42, 0), 0);
            yield return WrapArg(queue => queue.Dequeue(), 5);
            yield return WrapArg(queue => queue.TryDequeue(out _, out _), 5);
            yield return WrapArg(queue => queue.EnqueueDequeue(5, priority: int.MaxValue), 5);
            yield return WrapArg(queue => queue.EnqueueDequeue(5, priority: int.MaxValue), 5);
            yield return WrapArg(queue => queue.EnqueueRange(new[] { (1,2) }), 0);
            yield return WrapArg(queue => queue.EnqueueRange(new[] { (1, 2) }), 10);
            yield return WrapArg(queue => queue.EnqueueRange(new[] { 1, 2 }, 42), 0);
            yield return WrapArg(queue => queue.EnqueueRange(new[] { 1, 2 }, 42), 10);
            yield return WrapArg(queue => queue.Clear(), 5);
            yield return WrapArg(queue => queue.Clear(), 0);

            static object[] WrapArg(Action<PriorityQueue<int, int>> arg, int queueCount) => new object[] { arg, queueCount };
        }

        public static IEnumerable<object[]> GetNonModifyingOperations()
        {
            yield return WrapArg(queue => queue.Peek(), 1);
            yield return WrapArg(queue => queue.TryPeek(out _, out _), 1);
            yield return WrapArg(queue => queue.TryDequeue(out _, out _), 0);
            yield return WrapArg(queue => queue.EnqueueDequeue(5, priority: int.MinValue), 1);
            yield return WrapArg(queue => queue.EnqueueDequeue(5, priority: int.MaxValue), 0);
            yield return WrapArg(queue => queue.EnqueueRange(Array.Empty<(int, int)>()), 5);
            yield return WrapArg(queue => queue.EnqueueRange(Array.Empty<int>(), 42), 5);
            yield return WrapArg(queue => queue.EnsureCapacity(5), 5);
            yield return WrapArg(queue => queue.EnsureCapacity(2 * queue.Count), 4);

            static object[] WrapArg(Action<PriorityQueue<int, int>> arg, int queueCount) => new object[] { arg, queueCount };
        }

        [Theory]
        [MemberData(nameof(ValidPositiveCollectionSizes))]
        public void PriorityQueue_Enumeration_ValidOnCapacityChange(int count)
        {
            PriorityQueue<int, int> queue = CreatePriorityQueue(initialCapacity: count, count: count);
            var expected = new List<(int, int)>(queue.UnorderedItems);

            using var enumerator = queue.UnorderedItems.GetEnumerator();
            Assert.True(enumerator.MoveNext());
            var actual = new List<(int, int)> { enumerator.Current };

            queue.EnsureCapacity(count * 4);
            Assert.InRange(queue.Capacity, count * 4, int.MaxValue);
            if (enumerator.MoveNext())
            {
                actual.Add(enumerator.Current);
            }

            queue.TrimExcess();
            Assert.Equal(count, queue.Capacity);
            while (enumerator.MoveNext())
            {
                actual.Add(enumerator.Current);
            }

            Assert.Equal(expected, actual);
        }

        #endregion
    }
}
