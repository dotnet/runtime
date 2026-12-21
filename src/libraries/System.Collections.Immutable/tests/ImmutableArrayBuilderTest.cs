// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Tests;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace System.Collections.Immutable.Tests
{
    public class ImmutableArrayBuilderTest : SimpleElementImmutablesTestBase
    {
        public static IEnumerable<object[]> BuilderAddRangeData()
        {
            yield return new object[] { new[] { "a", "b" }, Array.Empty<string>(), new[] { "a", "b" } };
            yield return new object[] { Array.Empty<string>(), new[] { "a", "b" }, new[] { "a", "b" } };
            yield return new object[] { new[] { "a", "b" }, new[] { "c", "d" }, new[] { "a", "b", "c", "d" } };
        }

        [Fact]
        public void CreateBuilderDefaultCapacity()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>();
            Assert.NotNull(builder);
            Assert.NotSame(builder, ImmutableArray.CreateBuilder<int>());
        }

        [Fact]
        public void CreateBuilderInvalidCapacity()
        {
            AssertExtensions.Throws<ArgumentOutOfRangeException>("capacity", () => ImmutableArray.CreateBuilder<int>(-1));
        }

        [Fact]
        public void NormalConstructionValueType()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(3);
            Assert.Equal(0, builder.Count);
            Assert.False(((ICollection<int>)builder).IsReadOnly);
            for (int i = 0; i < builder.Count; i++)
            {
                Assert.Equal(0, builder[i]);
            }

            builder.Add(5);
            builder.Add(6);
            builder.Add(7);

            Assert.Equal(5, builder[0]);
            Assert.Equal(6, builder[1]);
            Assert.Equal(7, builder[2]);
        }

        [Fact]
        public void NormalConstructionRefType()
        {
            var builder = ImmutableArray.CreateBuilder<GenericParameterHelper>();
            Assert.Equal(0, builder.Count);
            Assert.False(((ICollection<GenericParameterHelper>)builder).IsReadOnly);
            for (int i = 0; i < builder.Count; i++)
            {
                Assert.Null(builder[i]);
            }

            builder.Add(new GenericParameterHelper(5));
            builder.Add(new GenericParameterHelper(6));
            builder.Add(new GenericParameterHelper(7));

            Assert.Equal(5, builder[0].Data);
            Assert.Equal(6, builder[1].Data);
            Assert.Equal(7, builder[2].Data);
        }

        [Fact]
        public void AddRangeIEnumerable()
        {
            var builder = ImmutableArray.CreateBuilder<int>(2);
            builder.AddRange((IEnumerable<int>)new[] { 1 });
            Assert.Equal(1, builder.Count);

            builder.AddRange((IEnumerable<int>)new[] { 2 });
            Assert.Equal(2, builder.Count);

            builder.AddRange((IEnumerable<int>)new int[0]);
            Assert.Equal(2, builder.Count);

            // Exceed capacity
            builder.AddRange(Enumerable.Range(3, 2)); // use an enumerable without a breakable Count
            Assert.Equal(4, builder.Count);

            Assert.Equal(Enumerable.Range(1, 4), builder);
        }

        [Fact]
        public void AddRangeICollectionUsesCopyTo()
        {
            var builder = ImmutableArray.CreateBuilder<int>(1);
            builder.Add(1);

            var items = new CopyToTrackingCollection<int>(2, 3);
            builder.AddRange(items); // exceeds capacity

            Assert.Equal(1, items.CopyToCallCount);
            Assert.Equal(new[] { 1, 2, 3 }, builder);
        }

        [Fact]
        public void Add()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(0);
            builder.Add(1);
            builder.Add(2);
            Assert.Equal(new int[] { 1, 2 }, builder);
            Assert.Equal(2, builder.Count);

            builder = ImmutableArray.CreateBuilder<int>(1);
            builder.Add(1);
            builder.Add(2);
            Assert.Equal(new int[] { 1, 2 }, builder);
            Assert.Equal(2, builder.Count);

            builder = ImmutableArray.CreateBuilder<int>(2);
            builder.Add(1);
            builder.Add(2);
            Assert.Equal(new int[] { 1, 2 }, builder);
            Assert.Equal(2, builder.Count);
        }

        [Fact]
        public void AddRangeBuilder()
        {
            ImmutableArray<int>.Builder builder1 = ImmutableArray.CreateBuilder<int>(2);
            ImmutableArray<int>.Builder builder2 = ImmutableArray.CreateBuilder<int>(2);

            builder1.AddRange(builder2);
            Assert.Equal(0, builder1.Count);
            Assert.Equal(0, builder2.Count);

            builder2.Add(1);
            builder2.Add(2);
            builder1.AddRange(builder2);
            Assert.Equal(2, builder1.Count);
            Assert.Equal(2, builder2.Count);
            Assert.Equal(new[] { 1, 2 }, builder1);
        }

        [Fact]
        public void AddRangeImmutableArray()
        {
            ImmutableArray<int>.Builder builder1 = ImmutableArray.CreateBuilder<int>(2);
            ImmutableArray<int> array = ImmutableArray.Create(1, 2, 3);

            builder1.AddRange(array);
            Assert.Equal(new[] { 1, 2, 3 }, builder1);

            AssertExtensions.Throws<ArgumentNullException>("items", () => builder1.AddRange((int[])null));
            AssertExtensions.Throws<ArgumentNullException>("items", () => builder1.AddRange(null, 42));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("length", () => builder1.AddRange(new int[0], -1));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("length", () => builder1.AddRange(new int[0], 42));

            AssertExtensions.Throws<ArgumentNullException>("items", () => builder1.AddRange((ImmutableArray<int>.Builder)null));
            AssertExtensions.Throws<ArgumentNullException>("items", () => builder1.AddRange((IEnumerable<int>)null));

            Assert.Throws<NullReferenceException>(() => builder1.AddRange(default(ImmutableArray<int>)));
            builder1.AddRange(default(ImmutableArray<int>), 42);

            var builder2 = ImmutableArray.CreateBuilder<string>();
            AssertExtensions.Throws<NullReferenceException>(() => builder2.AddRange(default(ImmutableArray<string>)));
            AssertExtensions.Throws<ArgumentNullException>("items", () => builder2.AddRange((ImmutableArray<string>.Builder)null));
        }

        [Theory]
        [MemberData(nameof(BuilderAddRangeData))]
        public void AddRangeDerivedArray(string[] builderElements, string[] rangeElements, string[] expectedResult)
        {
            // Initialize builder
            var builder = ImmutableArray.CreateBuilder<object>();
            builder.AddRange(builderElements);

            // AddRange
            builder.AddRange(rangeElements);

            // Assert
            Assert.Equal(expectedResult, builder);
        }

        [Theory]
        [MemberData(nameof(BuilderAddRangeData))]
        public void AddRangeSpan(string[] builderElements, string[] rangeElements, string[] expectedResult)
        {
            // Initialize builder
            var builder = ImmutableArray.CreateBuilder<string>();
            builder.AddRange(builderElements);

            // AddRange
            builder.AddRange(new ReadOnlySpan<string>(rangeElements));

            // Assert
            Assert.Equal(expectedResult, builder);
        }

        [Theory]
        [MemberData(nameof(BuilderAddRangeData))]
        public void AddRangeDerivedSpan(string[] builderElements, string[] rangeElements, string[] expectedResult)
        {
            // Initialize builder
            var builder = ImmutableArray.CreateBuilder<object>();
            builder.AddRange(builderElements);

            // AddRange
            builder.AddRange(new ReadOnlySpan<string>(rangeElements));

            // Assert
            Assert.Equal(expectedResult, builder);
        }

        [Theory]
        [MemberData(nameof(BuilderAddRangeData))]
        public void AddRangeDerivedImmutableArray(string[] builderElements, string[] rangeElements, string[] expectedResult)
        {
            // Initialize builder
            var builder = ImmutableArray.CreateBuilder<object>();
            builder.AddRange(builderElements);

            // AddRange
            builder.AddRange(rangeElements.ToImmutableArray());

            // Assert
            Assert.Equal(expectedResult, builder);
        }

        [Theory]
        [MemberData(nameof(BuilderAddRangeData))]
        public void AddRangeDerivedBuilder(string[] builderElements, string[] rangeElements, string[] expectedResult)
        {
            // Initialize builder
            var builderBase = ImmutableArray.CreateBuilder<object>();
            builderBase.AddRange(builderElements);

            // Prepare another builder to add
            var builder = ImmutableArray.CreateBuilder<string>();
            builder.AddRange(rangeElements);

            // AddRange
            builderBase.AddRange(builder);

            // Assert
            Assert.Equal(expectedResult, builderBase);
        }

        [Fact]
        public void Contains()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            Assert.False(builder.Contains(1));
            builder.Add(1);
            Assert.True(builder.Contains(1));
        }

        [Fact]
        public void IndexOf()
        {
            IndexOfTests.IndexOfTest(
                seq => (ImmutableArray<int>.Builder)this.GetEnumerableOf(seq),
                (b, v) => b.IndexOf(v),
                (b, v, i) => b.IndexOf(v, i),
                (b, v, i, c) => b.IndexOf(v, i, c),
                (b, v, i, c, eq) => b.IndexOf(v, i, c, eq),
                "startIndex");
        }

        [Fact]
        public void IndexOf_WithoutCountParam()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.Create(2, 5, 8).ToBuilder();
            var absComparer = new DelegateEqualityComparer<int>(equals: (x, y) => Math.Abs(x) == Math.Abs(y));

            Assert.Equal(1, builder.IndexOf(-5, 0, absComparer));
            Assert.Equal(-1, builder.IndexOf(-5, 2, absComparer));
        }

        [Fact]
        public void IndexOfConsistentWithArray()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.Create(1, 2, 3, 4).ToBuilder();
            int[] array = new[] { 1, 2, 3, 4 };

            Assert.Equal(-1, builder.IndexOf(2, builder.Count, 0));
            Assert.Equal(-1, Array.IndexOf(array, 2, array.Length, 0));

            for (int i = 0; i < array.Length; i++)
            {
                int builderResult = builder.IndexOf(builder[i], 0, builder.Count);
                int arrayResult = Array.IndexOf(array, array[i], 0, array.Length);
                Assert.Equal(builderResult, arrayResult);
            }
        }

        [Fact]
        public void LastIndexOf()
        {
            IndexOfTests.LastIndexOfTest(
                seq => (ImmutableArray<int>.Builder)this.GetEnumerableOf(seq),
                (b, v) => b.LastIndexOf(v),
                (b, v, eq) => b.LastIndexOf(v, b.Count > 0 ? b.Count - 1 : 0, b.Count, eq),
                (b, v, i) => b.LastIndexOf(v, i),
                (b, v, i, c) => b.LastIndexOf(v, i, c),
                (b, v, i, c, eq) => b.LastIndexOf(v, i, c, eq));
        }

        [Fact]
        public void Insert()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(1, 2, 3);
            builder.Insert(1, 4);
            builder.Insert(4, 5);
            Assert.Equal(new[] { 1, 4, 2, 3, 5 }, builder);
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.Insert(-1, 0));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.Insert(builder.Count + 1, 0));
        }

        [Fact]
        public void InsertRange()
        {
            var builder = ImmutableArray.CreateBuilder<int>();

            builder.InsertRange(0, Enumerable.Range(1, 4));
            Assert.Equal(new[] { 1, 2, 3, 4 }, builder);

            builder.InsertRange(1, Enumerable.Range(5, 2));
            Assert.Equal(new[] { 1, 5, 6, 2, 3, 4 }, builder);

            builder.InsertRange(0, ImmutableArray.Create(new int[] { 7, 8 }));
            Assert.Equal(new[] { 7, 8, 1, 5, 6, 2, 3, 4 }, builder);

            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.InsertRange(-1, Enumerable.Range(1, 2)));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.InsertRange(100, Enumerable.Range(1, 2)));
            AssertExtensions.Throws<ArgumentNullException>("items", () => builder.InsertRange(2, null));

            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.InsertRange(-1, new ImmutableArray<int>()));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.InsertRange(100, new ImmutableArray<int>()));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void InsertRangeICollectionUsesCopyTo(int index)
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(1, 2);

            var items = new CopyToTrackingCollection<int>(5, 6);
            builder.InsertRange(index, items);

            Assert.Equal(1, items.CopyToCallCount);
            Assert.Equal(new[] { 1, 2 }.Take(index).Concat(new[] { 5, 6 }).Concat(new[] { 1, 2 }.Skip(index)), builder);
        }

        [Fact]
        public void Remove()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(1, 2, 3, 4);
            Assert.True(builder.Remove(1));
            Assert.False(builder.Remove(6));
            Assert.Equal(new[] { 2, 3, 4 }, builder);
            Assert.True(builder.Remove(3));
            Assert.Equal(new[] { 2, 4 }, builder);
            Assert.True(builder.Remove(4));
            Assert.Equal(new[] { 2 }, builder);
            Assert.True(builder.Remove(2));
            Assert.Equal(0, builder.Count);
        }

        [Fact]
        public void Remove_EqualityComparer()
        {
            ImmutableArray<double>.Builder builder = ImmutableArray.Create(1.5, 2.5, 3.5).ToBuilder();
            var absComparer = new DelegateEqualityComparer<double>(equals: (x, y) => Math.Abs(x) == Math.Abs(y));

            Assert.True(builder.Remove(-1.5, absComparer));
            Assert.Equal(new[] { 2.5, 3.5 }, builder);

            Assert.False(builder.Remove(5, absComparer));
            Assert.False(builder.Remove(4, null));
        }

        [Fact]
        public void RemoveAt()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(1, 2, 3, 4);
            builder.RemoveAt(0);
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.RemoveAt(-1));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.RemoveAt(3));
            Assert.Equal(new[] { 2, 3, 4 }, builder);
            builder.RemoveAt(1);
            Assert.Equal(new[] { 2, 4 }, builder);
            builder.RemoveAt(1);
            Assert.Equal(new[] { 2 }, builder);
            builder.RemoveAt(0);
            Assert.Equal(0, builder.Count);
        }

        [Fact]
        public void RemoveRange_ValueType()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(1, 2, 3, 4, 5);

            builder.RemoveRange(1, 2);
            Assert.Equal(new[] { 1, 4, 5 }, builder);

            builder.RemoveRange(1, 0);
            Assert.Equal(new[] { 1, 4, 5 }, builder);

            builder.RemoveRange(new int[] { 4, 6 });
            Assert.Equal(new[] { 1, 5 }, builder);

            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.RemoveRange(-1, 1));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.RemoveRange(10, 1));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("length", () => builder.RemoveRange(1, 10));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("length", () => builder.RemoveRange(1, -1));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("length", () => builder.RemoveRange(1, int.MaxValue));
            AssertExtensions.Throws<ArgumentNullException>("items", () => builder.RemoveRange(null));
        }

        [Fact]
        public void RemoveRange_ReferenceType()
        {
            var builder = ImmutableArray.CreateBuilder<GenericParameterHelper>();
            builder.AddRange(new GenericParameterHelper(1), new GenericParameterHelper(2), new GenericParameterHelper(3), new GenericParameterHelper(4));

            builder.RemoveRange(1, 2);

            Assert.Equal(new[] { new GenericParameterHelper(1), new GenericParameterHelper(4) }, builder);
        }

        [Fact]
        public void RemoveRange_EqualityComparer()
        {
            ImmutableArray<double>.Builder builder = ImmutableArray.Create(1.5, 2.5, 3.5, 4.5, 5.6).ToBuilder();
            var absComparer = new DelegateEqualityComparer<double>(equals: (x, y) => Math.Abs(x) == Math.Abs(y));

            builder.RemoveRange(new[] { -2.5, -4.5, 6.2 }, absComparer);
            Assert.Equal(new[] { 1.5, 3.5, 5.6 }, builder);
            AssertExtensions.Throws<ArgumentNullException>("items", () => builder.RemoveRange(null, absComparer));
        }

        [Fact]
        public void RemoveAll()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(Enumerable.Range(1, 8));
            builder.RemoveAll(n => n % 2 == 0);

            Assert.Equal(new[] { 1, 3, 5, 7 }, builder);

            AssertExtensions.Throws<ArgumentNullException>("match", () => builder.RemoveAll(match: null));
        }

        [Theory]
        [InlineData(4, 0, 0)]
        [InlineData(4, 4, 0)]
        [InlineData(4, 0, 1)]
        [InlineData(4, 1, 2)]
        [InlineData(4, 3, 1)]
        [InlineData(4, 0, 4)]
        [InlineData(70, 0, 65)]
        [InlineData(70, 1, 65)]
        [InlineData(70, 5, 65)]
        public void RemoveRange_ClearsElements(int count, int index, int length)
        {
            Verify(Enumerable.Range(1, count).ToArray());
            Verify(Enumerable.Range(1, count).Select(i => i.ToString()).ToArray());
            Verify(Enumerable.Range(1, count).Select(i => new KeyValuePair<int, string>(i, i.ToString())).ToArray());

            void Verify<T>(T[] items)
            {
                T[] expected = items.Take(index).Concat(items.Skip(index + length)).ToArray();
                AssertRemovedElementsCleared(items, expected, builder => builder.RemoveRange(index, length));
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(4)]
        [InlineData(70)]
        public void RemoveAllAndEnumerableRemoveRange_ClearsElements(int count)
        {
            Verify(Enumerable.Range(1, count).ToArray());
            Verify(Enumerable.Range(1, count).Select(i => i.ToString()).ToArray());
            Verify(Enumerable.Range(1, count).Select(i => new KeyValuePair<int, string>(i, i.ToString())).ToArray());

            void Verify<T>(T[] items)
            {
                foreach (T[] removed in new[] { Array.Empty<T>(), items, items.Where((_, i) => i % 2 == 0).ToArray() })
                {
                    T[] expected = items.Where(item => !removed.Contains(item)).ToArray();
                    AssertRemovedElementsCleared(items, expected, builder => builder.RemoveRange(removed));
                    AssertRemovedElementsCleared(items, expected, builder => builder.RemoveRange(removed, EqualityComparer<T>.Default));
                    AssertRemovedElementsCleared(items, expected, builder => builder.RemoveAll(item => removed.Contains(item)));
                }
            }
        }

        private static void AssertRemovedElementsCleared<T>(T[] items, T[] expected, Action<ImmutableArray<T>.Builder> remove)
        {
            foreach (int capacity in new[] { items.Length, items.Length + 8 })
            {
                ImmutableArray<T>.Builder builder = ImmutableArray.CreateBuilder<T>(capacity);
                builder.AddRange(items);

                remove(builder);
                Assert.Equal(expected, builder);

                builder.Count = items.Length;
                var expanded = new T[items.Length];
                Array.Copy(expected, expanded, expected.Length);
                Assert.Equal(expanded, builder);
            }
        }

        [Fact]
        public void ReverseContents()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(1, 2, 3, 4);
            builder.Reverse();
            Assert.Equal(new[] { 4, 3, 2, 1 }, builder);

            builder.RemoveAt(0);
            builder.Reverse();
            Assert.Equal(new[] { 1, 2, 3 }, builder);

            builder.RemoveAt(0);
            builder.Reverse();
            Assert.Equal(new[] { 3, 2 }, builder);

            builder.RemoveAt(0);
            builder.Reverse();
            Assert.Equal(new[] { 2 }, builder);

            builder.RemoveAt(0);
            builder.Reverse();
            Assert.Equal(new int[0], builder);
        }

        [Fact]
        public void Sort()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(2, 4, 1, 3);
            builder.Sort();
            Assert.Equal(new[] { 1, 2, 3, 4 }, builder);
        }

        [Fact]
        public void Sort_Comparison()
        {
            var builder = ImmutableArray.CreateBuilder<int>(4);

            builder.Sort((x, y) => y.CompareTo(x));
            Assert.Equal(Array.Empty<int>(), builder);

            builder.AddRange(2, 4, 1, 3);
            builder.Sort((x, y) => y.CompareTo(x));
            Assert.Equal(new[] { 4, 3, 2, 1 }, builder);

            builder.Add(5);
            builder.Sort((x, y) => x.CompareTo(y));
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, builder);
        }

        [Fact]
        public void Sort_NullComparison_Throws()
        {
            AssertExtensions.Throws<ArgumentNullException>("comparison", () => ImmutableArray.CreateBuilder<int>().Sort((Comparison<int>)null));
        }

        [Fact]
        public void SortNullComparer()
        {
            ImmutableArray<int> template = ImmutableArray.Create(2, 4, 1, 3);

            ImmutableArray<int>.Builder builder = template.ToBuilder();
            builder.Sort((IComparer<int>)null);
            Assert.Equal(new[] { 1, 2, 3, 4 }, builder);

            builder = template.ToBuilder();
            builder.Sort(1, 2, null);
            Assert.Equal(new[] { 2, 1, 4, 3 }, builder);
        }

        [Fact]
        public void SortOneElementArray()
        {
            int[] resultantArray = new[] { 4 };

            var builder1 = ImmutableArray.CreateBuilder<int>();
            builder1.Add(4);
            builder1.Sort();
            Assert.Equal(resultantArray, builder1);

            var builder2 = ImmutableArray.CreateBuilder<int>();
            builder2.Add(4);
            builder2.Sort(Comparer<int>.Default);
            Assert.Equal(resultantArray, builder2);

            var builder3 = ImmutableArray.CreateBuilder<int>();
            builder3.Add(4);
            builder3.Sort(0, 1, Comparer<int>.Default);
            Assert.Equal(resultantArray, builder3);
        }

        [Fact]
        public void SortRange()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(2, 4, 1, 3);
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.Sort(-1, 2, Comparer<int>.Default));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("count", () => builder.Sort(1, 4, Comparer<int>.Default));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("count", () => builder.Sort(0, -1, Comparer<int>.Default));

            builder.Sort(builder.Count, 0, Comparer<int>.Default);
            Assert.Equal(new int[] { 2, 4, 1, 3 }, builder);

            builder.Sort(1, 2, Comparer<int>.Default);
            Assert.Equal(new[] { 2, 1, 4, 3 }, builder);
        }

        [Fact]
        public void SortComparer()
        {
            var builder1 = ImmutableArray.CreateBuilder<string>();
            var builder2 = ImmutableArray.CreateBuilder<string>();
            builder1.AddRange("c", "B", "a");
            builder2.AddRange("c", "B", "a");
            builder1.Sort(StringComparer.OrdinalIgnoreCase);
            builder2.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "a", "B", "c" }, builder1);
            Assert.Equal(new[] { "B", "a", "c" }, builder2);
        }

        [Fact]
        public void Count()
        {
            var builder = ImmutableArray.CreateBuilder<int>(3);

            // Initial count is at zero, which is less than capacity.
            Assert.Equal(0, builder.Count);

            // Expand the accessible region of the array by increasing the count, but still below capacity.
            builder.Count = 2;
            Assert.Equal(2, builder.Count);
            Assert.Equal(2, builder.ToList().Count);
            Assert.Equal(0, builder[0]);
            Assert.Equal(0, builder[1]);
            Assert.Throws<IndexOutOfRangeException>(() => builder[2]);

            // Expand the accessible region of the array beyond the current capacity.
            builder.Count = 4;
            Assert.Equal(4, builder.Count);
            Assert.Equal(4, builder.ToList().Count);
            Assert.Equal(0, builder[0]);
            Assert.Equal(0, builder[1]);
            Assert.Equal(0, builder[2]);
            Assert.Equal(0, builder[3]);
            Assert.Throws<IndexOutOfRangeException>(() => builder[4]);
        }

        [Fact]
        public void CountContract()
        {
            var builder = ImmutableArray.CreateBuilder<int>(100);
            builder.AddRange(Enumerable.Range(1, 100));
            builder.Count = 10;
            Assert.Equal(Enumerable.Range(1, 10), builder);
            builder.Count = 100;
            Assert.Equal(Enumerable.Range(1, 10).Concat(new int[90]), builder);
        }

        [Fact]
        public void IndexSetter()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            Assert.Throws<IndexOutOfRangeException>(() => builder[0] = 1);
            Assert.Throws<IndexOutOfRangeException>(() => builder[-1] = 1);

            builder.Count = 1;
            builder[0] = 2;
            Assert.Equal(2, builder[0]);

            builder.Count = 10;
            builder[9] = 3;
            Assert.Equal(3, builder[9]);

            builder.Count = 2;
            Assert.Equal(2, builder[0]);
            Assert.Throws<IndexOutOfRangeException>(() => builder[2]);
        }

        [Fact]
        public void ToImmutable()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(1, 2, 3);

            ImmutableArray<int> array = builder.ToImmutable();
            Assert.Equal(1, array[0]);
            Assert.Equal(2, array[1]);
            Assert.Equal(3, array[2]);

            // Make sure that subsequent mutation doesn't impact the immutable array.
            builder[1] = 5;
            Assert.Equal(5, builder[1]);
            Assert.Equal(2, array[1]);

            builder.Clear();
            Assert.True(builder.ToImmutable().IsEmpty);
        }

        [Fact]
        public void ToImmutableArray()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.AddRange(0, 1, 2);

            ImmutableArray<int> array = builder.ToImmutableArray();
            Assert.Equal(0, array[0]);
            Assert.Equal(1, array[1]);
            Assert.Equal(2, array[2]);

            builder[1] = 5;
            Assert.Equal(5, builder[1]);
            Assert.Equal(1, array[1]);

            builder.Clear();
            Assert.True(builder.ToImmutableArray().IsEmpty);
            Assert.False(array.IsEmpty);

            ImmutableArray<int>.Builder nullBuilder = null;
            AssertExtensions.Throws<ArgumentNullException>("builder", () => nullBuilder.ToImmutableArray());
        }

        [Fact]
        public void CopyToArray()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.Create(1, 2, 3).ToBuilder();
            var target = new int[4];

            builder.CopyTo(target, 1);
            Assert.Equal(new[] { 0, 1, 2, 3 }, target);

            AssertExtensions.Throws<ArgumentNullException>("array", () => builder.CopyTo(null, 0));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.CopyTo(target, -1));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("index", () => builder.CopyTo(target, 2));
        }

        [Fact]
        public void CopyTo_DestinationArray()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.Create(1, 2, 3).ToBuilder();
            var target = new int[4];

            builder.CopyTo(target);
            Assert.Equal(new[] { 1, 2, 3, 0 }, target);

            AssertExtensions.Throws<ArgumentNullException>("destination", () => builder.CopyTo(null));
        }

        [Fact]
        public void CopyTo_SourceIdx_DestinationArr_DestinationIdx_Length()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.Create(1, 2, 3).ToBuilder();
            var target = new int[4];

            builder.CopyTo(1, target, 1, 2);
            Assert.Equal(new[] { 0, 2, 3, 0 }, target);

            AssertExtensions.Throws<ArgumentNullException>("destination", () => builder.CopyTo(1, null, 2, 3));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("length", () => builder.CopyTo(1, target, 2, -1));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("sourceIndex", () => builder.CopyTo(1, target, 2, 8));
            AssertExtensions.Throws<ArgumentOutOfRangeException>("destinationIndex", () => builder.CopyTo(1, target, 5, 2));
        }

        [Fact]
        public void CopyToSpan()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.Create(1, 2, 3).ToBuilder();
            Span<int> span;
            int[] target = new int[4];

            // Span is longer than immutableArray
            span = new Span<int>(target);
            builder.CopyTo(span);
            Assert.Equal(new[] { 1, 2, 3, 0 }, target);
            span.Fill(0);

            // Span has same length as immutableArray
            span = new Span<int>(target, 0, 3);
            builder.CopyTo(span);
            Assert.Equal(new[] { 1, 2, 3, 0 }, target);
            span.Fill(0);

            // Span is shorter than immutableArray
            span = new Span<int>(target, 0, 2);
            AssertExtensions.Throws<ArgumentOutOfRangeException, int>("destination", span, s => builder.CopyTo(s));
        }

        [Fact]
        public void Clear()
        {
            var builder = ImmutableArray.CreateBuilder<int>(2);
            builder.Add(1);
            builder.Add(1);
            builder.Clear();
            Assert.Equal(0, builder.Count);
            Assert.Throws<IndexOutOfRangeException>(() => builder[0]);
        }

        [Fact]
        public void MutationsSucceedAfterToImmutable()
        {
            var builder = ImmutableArray.CreateBuilder<int>(1);
            builder.Add(1);
            ImmutableArray<int> immutable = builder.ToImmutable();
            builder[0] = 0;
            Assert.Equal(0, builder[0]);
            Assert.Equal(1, immutable[0]);
        }

        [Fact]
        public void Enumerator()
        {
            var empty = ImmutableArray.CreateBuilder<int>(0);
            IEnumerator<int> enumerator = empty.GetEnumerator();
            Assert.False(enumerator.MoveNext());

            var manyElements = ImmutableArray.CreateBuilder<int>(3);
            manyElements.AddRange(1, 2, 3);
            enumerator = manyElements.GetEnumerator();

            Assert.True(enumerator.MoveNext());
            Assert.Equal(1, enumerator.Current);
            Assert.True(enumerator.MoveNext());
            Assert.Equal(2, enumerator.Current);
            Assert.True(enumerator.MoveNext());
            Assert.Equal(3, enumerator.Current);

            Assert.False(enumerator.MoveNext());
        }

        [Fact]
        public void IEnumerator()
        {
            var empty = ImmutableArray.CreateBuilder<int>(0);
            IEnumerator<int> enumerator = ((IEnumerable<int>)empty).GetEnumerator();
            Assert.False(enumerator.MoveNext());

            var manyElements = ImmutableArray.CreateBuilder<int>(3);
            manyElements.AddRange(1, 2, 3);
            enumerator = ((IEnumerable<int>)manyElements).GetEnumerator();

            Assert.True(enumerator.MoveNext());
            Assert.Equal(1, enumerator.Current);
            Assert.True(enumerator.MoveNext());
            Assert.Equal(2, enumerator.Current);
            Assert.True(enumerator.MoveNext());
            Assert.Equal(3, enumerator.Current);

            Assert.False(enumerator.MoveNext());
        }

        [Fact]
        public void MoveToImmutableNormal()
        {
            ImmutableArray<string>.Builder builder = CreateBuilderWithCount<string>(2);
            Assert.Equal(2, builder.Count);
            Assert.Equal(2, builder.Capacity);
            builder[1] = "b";
            builder[0] = "a";
            ImmutableArray<string> array = builder.MoveToImmutable();
            Assert.Equal(new[] { "a", "b" }, array);
            Assert.Equal(0, builder.Count);
            Assert.Equal(0, builder.Capacity);
        }

        [Fact]
        public void MoveToImmutableRepeat()
        {
            ImmutableArray<string>.Builder builder = CreateBuilderWithCount<string>(2);
            builder[0] = "a";
            builder[1] = "b";
            ImmutableArray<string> array1 = builder.MoveToImmutable();
            ImmutableArray<string> array2 = builder.MoveToImmutable();
            Assert.Equal(new[] { "a", "b" }, array1);
            Assert.Equal(0, array2.Length);
        }

        [Fact]
        public void MoveToImmutablePartialFill()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(4);
            builder.Add(42);
            builder.Add(13);
            Assert.Equal(4, builder.Capacity);
            Assert.Equal(2, builder.Count);
            Assert.Throws<InvalidOperationException>(() => builder.MoveToImmutable());
        }

        [Fact]
        public void MoveToImmutablePartialFillWithCountUpdate()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(4);
            builder.Add(42);
            builder.Add(13);
            Assert.Equal(4, builder.Capacity);
            Assert.Equal(2, builder.Count);
            builder.Count = builder.Capacity;
            ImmutableArray<int> array = builder.MoveToImmutable();
            Assert.Equal(new[] { 42, 13, 0, 0 }, array);
        }

        [Fact]
        public void MoveToImmutableThenUse()
        {
            ImmutableArray<string>.Builder builder = CreateBuilderWithCount<string>(2);
            Assert.Equal(2, builder.MoveToImmutable().Length);
            Assert.Equal(0, builder.Capacity);
            builder.Add("a");
            builder.Add("b");
            Assert.Equal(2, builder.Count);
            Assert.True(builder.Capacity >= 2);
            Assert.Equal(new[] { "a", "b" }, builder.MoveToImmutable());
        }

        [Fact]
        public void MoveToImmutableAfterClear()
        {
            ImmutableArray<string>.Builder builder = CreateBuilderWithCount<string>(2);
            builder[0] = "a";
            builder[1] = "b";
            builder.Clear();
            Assert.Throws<InvalidOperationException>(() => builder.MoveToImmutable());
        }

        [Fact]
        public void MoveToImmutableAddToCapacity()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(initialCapacity: 3);
            for (int i = 0; i < builder.Capacity; i++)
            {
                builder.Add(i);
            }

            Assert.Equal(new[] { 0, 1, 2 }, builder.MoveToImmutable());
        }

        [Fact]
        public void MoveToImmutableInsertToCapacity()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(initialCapacity: 3);
            for (int i = 0; i < builder.Capacity; i++)
            {
                builder.Insert(i, i);
            }

            Assert.Equal(new[] { 0, 1, 2 }, builder.MoveToImmutable());
        }

        [Fact]
        public void MoveToImmutableAddRangeToCapcity()
        {
            int[] array = new[] { 1, 2, 3, 4, 5 };
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(initialCapacity: array.Length);
            builder.AddRange(array);
            Assert.Equal(array, builder.MoveToImmutable());
        }

        [Fact]
        public void MoveToImmutableAddRemoveAddToCapacity()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(initialCapacity: 3);
            for (int i = 0; i < builder.Capacity; i++)
            {
                builder.Add(i);
                builder.RemoveAt(i);
                builder.Add(i);
            }

            Assert.Equal(new[] { 0, 1, 2 }, builder.MoveToImmutable());
        }

        [Fact]
        public void DrainToImmutableEmptyZeroCapacity()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(0);
            ImmutableArray<int> array = builder.DrainToImmutable();
            Assert.Equal(0, array.Length);
            Assert.Equal(0, builder.Capacity);
            Assert.Equal(0, builder.Count);
        }

        [Fact]
        public void DrainToImmutableEmptyNonZeroCapacity()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(10);
            ImmutableArray<int> array = builder.DrainToImmutable();
            Assert.Equal(0, array.Length);
            Assert.Equal(0, builder.Capacity);
            Assert.Equal(0, builder.Count);
        }

        [Fact]
        public void DrainToImmutableAtCapacity()
        {
            ImmutableArray<string>.Builder builder = ImmutableArray.CreateBuilder<string>(2);
            builder.Count = 2;
            builder[1] = "b";
            builder[0] = "a";
            Assert.Equal(2, builder.Count);
            Assert.Equal(2, builder.Capacity);

            ImmutableArray<string> array = builder.DrainToImmutable();
            Assert.Equal(new[] { "a", "b" }, array);
            Assert.Equal(0, builder.Count);
            Assert.Equal(0, builder.Capacity);
        }

        [Fact]
        public void DrainToImmutablePartialFill()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(4);
            builder.AddRange(42, 13);
            Assert.Equal(4, builder.Capacity);
            Assert.Equal(2, builder.Count);

            ImmutableArray<int> array = builder.DrainToImmutable();
            Assert.Equal(new[] { 42, 13 }, array);
            Assert.Equal(0, builder.Capacity);
            Assert.Equal(0, builder.Count);
        }

        [Fact]
        public void DrainToImmutablePartialFillWithCountUpdate()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(4);
            builder.AddRange(42, 13);
            builder.Count = builder.Capacity;
            Assert.Equal(4, builder.Capacity);
            Assert.Equal(4, builder.Count);

            ImmutableArray<int> array = builder.DrainToImmutable();
            Assert.Equal(new[] { 42, 13, 0, 0 }, array);
            Assert.Equal(0, builder.Capacity);
            Assert.Equal(0, builder.Count);
        }

        [Fact]
        public void DrainToImmutableRepeat()
        {
            ImmutableArray<string>.Builder builder = ImmutableArray.CreateBuilder<string>(2);
            builder.AddRange("a", "b");

            ImmutableArray<string> array1 = builder.DrainToImmutable();
            ImmutableArray<string> array2 = builder.DrainToImmutable();
            Assert.Equal(new[] { "a", "b" }, array1);
            Assert.Equal(0, array2.Length);
            Assert.Equal(0, builder.Capacity);
            Assert.Equal(0, builder.Count);
        }

        [Fact]
        public void DrainToImmutableThenUse()
        {
            ImmutableArray<string>.Builder builder = ImmutableArray.CreateBuilder<string>(2);
            builder.Count = 2;
            Assert.Equal(2, builder.DrainToImmutable().Length);
            Assert.Equal(0, builder.Capacity);
            builder.AddRange("a", "b");
            Assert.Equal(2, builder.Count);
            Assert.True(builder.Capacity >= 2);

            ImmutableArray<string> array = builder.DrainToImmutable();
            Assert.Equal(new[] { "a", "b" }, array);
        }

        [Fact]
        public void DrainToImmutableAfterClear()
        {
            ImmutableArray<string>.Builder builder = ImmutableArray.CreateBuilder<string>(2);
            builder.AddRange("a", "b");
            builder.Clear();

            ImmutableArray<string> array = builder.DrainToImmutable();
            Assert.Equal(0, array.Length);
            Assert.Equal(0, builder.Capacity);
            Assert.Equal(0, builder.Count);
        }

        [Fact]
        public void DrainToImmutableAtCapacityClearsCollection()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(2);
            builder.AddRange(1, 2);
            builder.DrainToImmutable();
            builder.Count = 4;

            ImmutableArray<int> array = builder.DrainToImmutable();
            Assert.Equal(new[] { 0, 0, 0, 0 }, array);
        }

        [Fact]
        public void DrainToImmutablePartialFillClearsCollection()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(4);
            builder.AddRange(1, 2);
            builder.DrainToImmutable();
            builder.Count = 6;

            ImmutableArray<int> array = builder.DrainToImmutable();
            Assert.Equal(new[] { 0, 0, 0, 0, 0, 0 }, array);
        }

        [Fact]
        public void CapacitySetToZero()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(initialCapacity: 10);
            builder.Capacity = 0;
            Assert.Equal(0, builder.Capacity);
            Assert.Equal(new int[] { }, builder.ToArray());
        }

        [Fact]
        public void CapacitySetToLessThanCount()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(initialCapacity: 10);
            builder.Add(1);
            builder.Add(1);
            Assert.Throws<ArgumentException>(() => builder.Capacity = 1);
        }

        [Fact]
        public void CapacitySetToCount()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(initialCapacity: 10);
            builder.Add(1);
            builder.Add(2);
            builder.Capacity = builder.Count;
            Assert.Equal(2, builder.Capacity);
            Assert.Equal(new[] { 1, 2 }, builder.ToArray());
        }

        [Fact]
        public void CapacitySetToCapacity()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(initialCapacity: 10);
            builder.Add(1);
            builder.Add(2);
            builder.Capacity = builder.Capacity;
            Assert.Equal(10, builder.Capacity);
            Assert.Equal(new[] { 1, 2 }, builder.ToArray());
        }

        [Fact]
        public void CapacitySetToBiggerCapacity()
        {
            ImmutableArray<int>.Builder builder = ImmutableArray.CreateBuilder<int>(initialCapacity: 10);
            builder.Add(1);
            builder.Add(2);
            builder.Capacity = 20;
            Assert.Equal(20, builder.Capacity);
            Assert.Equal(2, builder.Count);
            Assert.Equal(new[] { 1, 2 }, builder.ToArray());
        }

        [Fact]
        public void Replace()
        {
            ImmutableArray<double>.Builder builder = ImmutableArray.Create(1.5, 2.5, 3.5).ToBuilder();

            builder.Replace(1.5, 1.6);

            Assert.Equal(new[] { 1.6, 2.5, 3.5 }, builder);

            var absComparer = new DelegateEqualityComparer<double>(equals: (x, y) => Math.Abs(x) == Math.Abs(y));

            builder.Replace(-3.5, 4.2, absComparer);

            Assert.Equal(new[] { 1.6, 2.5, 4.2 }, builder);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsDebuggerTypeProxyAttributeSupported))]
        public void DebuggerAttributesValid()
        {
            DebuggerAttributes.ValidateDebuggerDisplayReferences(ImmutableArray.CreateBuilder<int>());
            ImmutableArray<string>.Builder builder = ImmutableArray.CreateBuilder<string>(4);
            builder.AddRange("One", "Two", "Three", "Four");
            DebuggerAttributeInfo info = DebuggerAttributes.ValidateDebuggerTypeProxyProperties(builder);
            PropertyInfo itemProperty = info.Properties.Single(pr => pr.GetCustomAttribute<DebuggerBrowsableAttribute>().State == DebuggerBrowsableState.RootHidden);
            string[] items = itemProperty.GetValue(info.Instance) as string[];
            Assert.Equal(builder, items);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsDebuggerTypeProxyAttributeSupported))]
        public static void TestDebuggerAttributes_Null()
        {
            Type proxyType = DebuggerAttributes.GetProxyType(ImmutableArray.CreateBuilder<string>(4));
            TargetInvocationException tie = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(proxyType, (object)null));
            Assert.IsType<ArgumentNullException>(tie.InnerException);
        }

        [Fact]
        public void ItemRef()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.Add(1);
            builder.Add(2);
            builder.Add(3);

            ref readonly int safeRef = ref builder.ItemRef(1);
            // SAFETY: To be audited
            unsafe
            {
                ref int unsafeRef = ref Unsafe.AsRef(in safeRef);

                Assert.Equal(2, builder.ItemRef(1));

                unsafeRef = 4;
            }

            Assert.Equal(4, builder.ItemRef(1));
        }

        [Fact]
        public void ItemRef_OutOfBounds()
        {
            var builder = ImmutableArray.CreateBuilder<int>();
            builder.Add(1);
            builder.Add(2);
            builder.Add(3);

            Assert.Throws<IndexOutOfRangeException>(() => builder.ItemRef(5));
        }

        private static ImmutableArray<T>.Builder CreateBuilderWithCount<T>(int count)
        {
            ImmutableArray<T>.Builder builder = ImmutableArray.CreateBuilder<T>(count);
            builder.Count = count;
            return builder;
        }

        protected override IEnumerable<T> GetEnumerableOf<T>(params T[] contents)
        {
            var builder = ImmutableArray.CreateBuilder<T>(contents.Length);
            builder.AddRange(contents);
            return builder;
        }
    }
}
