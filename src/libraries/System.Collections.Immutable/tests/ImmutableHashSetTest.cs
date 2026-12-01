// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Xunit;

namespace System.Collections.Immutable.Tests
{
    public partial class ImmutableHashSetTest : ImmutableSetTest
    {
        protected override bool IncludesGetHashCodeDerivative
        {
            get { return true; }
        }

        [Fact]
        public void CustomSort()
        {
            this.CustomSortTestHelper(
                ImmutableHashSet<string>.Empty.WithComparer(StringComparer.Ordinal),
                false,
                new[] { "apple", "APPLE" },
                new[] { "apple", "APPLE" });
            this.CustomSortTestHelper(
                ImmutableHashSet<string>.Empty.WithComparer(StringComparer.OrdinalIgnoreCase),
                false,
                new[] { "apple", "APPLE" },
                new[] { "apple" });
        }

        [Fact]
        public void SetEqualsMismatchedComparersOriginInsensitiveOtherSensitive()
        {
            var ignoreCaseSet = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "a");
            var sensitiveSet = ImmutableHashSet.Create(StringComparer.Ordinal, "a", "A");

            Assert.True(ignoreCaseSet.SetEquals(sensitiveSet));
        }

        [Fact]
        public void SetEqualsMismatchedComparersOriginSensitiveOtherInsensitive()
        {
            var sensitiveSetMain = ImmutableHashSet.Create(StringComparer.Ordinal, "a");
            var insensitiveMutable = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a", "A" };

            Assert.True(sensitiveSetMain.SetEquals(insensitiveMutable));
        }

        [Fact]
        public void SetEqualsICollectionWithDuplicatesValidatesCorrectness()
        {
            var ignoreCaseSet = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "a");
            var listWithDupes = new List<string> { "a", "a", "a", "a" };

            Assert.True(ignoreCaseSet.SetEquals(listWithDupes));
        }

        [Fact]
        public void SetEqualsDifferentContent()
        {
            var ignoreCaseSet = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "a");
            var setB = ImmutableHashSet.Create(StringComparer.Ordinal, "b");

            Assert.False(ignoreCaseSet.SetEquals(setB));
        }

        [Fact]
        public void SetEqualsMismatchedComparersOtherCountSmaller()
        {
            var originTwoElements = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "a", "b");
            var otherOneElement = ImmutableHashSet.Create(StringComparer.Ordinal, "a");

            Assert.False(originTwoElements.SetEquals(otherOneElement));
        }

        [Fact]
        public void SetEqualsMatchedComparersDifferentCounts()
        {
            var matchedSet1 = ImmutableHashSet.Create(StringComparer.Ordinal, "a", "b");
            var matchedSet2 = ImmutableHashSet.Create(StringComparer.Ordinal, "a");

            Assert.False(matchedSet1.SetEquals(matchedSet2));
        }

        [Fact]
        public void SetEqualsMatchedComparersSameContent()
        {
            var matchedSet1 = ImmutableHashSet.Create(StringComparer.Ordinal, "a", "b");
            var matchedSet2 = ImmutableHashSet.Create(StringComparer.Ordinal, "a", "b");

            Assert.True(matchedSet1.SetEquals(matchedSet2));
        }

        [Fact]
        public void SetEqualsEmptySetsDifferentComparers()
        {
            var empty1 = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.Ordinal);
            var empty2 = ImmutableHashSet<string>.Empty.WithComparer(StringComparer.OrdinalIgnoreCase);

            Assert.True(empty1.SetEquals(empty2));
        }

        [Fact]
        public void SetEqualsMismatchedComparersOriginSensitiveOtherInsensitiveSameCount()
        {
            var sensitiveSet = ImmutableHashSet.Create(StringComparer.Ordinal, "a", "A");
            var insensitiveSet = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "a", "b");

            Assert.False(sensitiveSet.SetEquals(insensitiveSet));
        }

        [Fact]
        public void SetEqualsMismatchedComparersOtherIsLarger()
        {
            var origin = ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "a");
            var other = ImmutableHashSet.Create(StringComparer.Ordinal, "a", "b");

            Assert.False(origin.SetEquals(other));
        }

        [Fact]
        public void IsProperSupersetOfWithDuplicateElements()
        {
            ImmutableHashSet<int> set = ImmutableHashSet.Create(1, 2);

            Assert.True(set.IsProperSupersetOf(new[] { 1, 1 }));
        }

        [Fact]
        public void IsProperSupersetOfWithDuplicateElementsUsingCustomComparer()
        {
            ImmutableHashSet<string> set = ImmutableHashSet.Create(
                StringComparer.OrdinalIgnoreCase, "a", "b");

            Assert.True(set.IsProperSupersetOf(new[] { "a", "A" }));
        }

        [Fact]
        public void IsProperSupersetOfWithImmutableHashSet()
        {
            ImmutableHashSet<int> set = ImmutableHashSet.Create(1, 2, 3);
            ImmutableHashSet<int> other = ImmutableHashSet.Create(1, 2);

            Assert.True(set.IsProperSupersetOf(other));
        }

        [Fact]
        public void IsProperSupersetOfWithHashSet()
        {
            ImmutableHashSet<int> set = ImmutableHashSet.Create(1, 2, 3);
            HashSet<int> other = new() { 1, 2 };

            Assert.True(set.IsProperSupersetOf(other));
        }

        [Fact]
        public void IsProperSupersetOfWithDifferentComparers()
        {
            ImmutableHashSet<string> set = ImmutableHashSet.Create(
                StringComparer.OrdinalIgnoreCase, "a", "b");

            HashSet<string> other = new(StringComparer.Ordinal)
            {
                "a",
                "A"
            };

            Assert.True(set.IsProperSupersetOf(other));
        }

        [Fact]
        public void IsProperSupersetOfWithEqualCount()
        {
            ImmutableHashSet<int> set = ImmutableHashSet.Create(1, 2);
            HashSet<int> other = new() { 1, 2 };

            Assert.False(set.IsProperSupersetOf(other));
        }

        [Fact]
        public void IsProperSupersetOfWithDifferentComparersAndLargerInputCount()
        {
            ImmutableHashSet<string> set = ImmutableHashSet.Create(
                StringComparer.OrdinalIgnoreCase,
                "a", "b", "c");

            HashSet<string> other = new(StringComparer.Ordinal)
            {
                "A",
                "a",
                "B",
                "b"
            };

            Assert.True(set.IsProperSupersetOf(other));
        }

        [Fact]
        public void IsProperSupersetOfWithDifferentComparersAndEqualDistinctCount()
        {
            ImmutableHashSet<string> set = ImmutableHashSet.Create(
                StringComparer.OrdinalIgnoreCase,
                "a", "b");

            HashSet<string> other = new(StringComparer.Ordinal)
            {
                "A",
                "a",
                "B"
            };

            Assert.False(set.IsProperSupersetOf(other));
        }

        [Fact]
        public void IsProperSupersetOfWithCollectionContainingMoreDuplicateElements()
        {
            ImmutableHashSet<int> set = ImmutableHashSet.Create(1, 2, 3);
            int[] other = { 1, 1, 1, 1, 2 };

            Assert.True(set.IsProperSupersetOf(other));
        }

        [Fact]
        public void ChangeUnorderedEqualityComparer()
        {
            ImmutableHashSet<string> ordinalSet = ImmutableHashSet<string>.Empty
                .WithComparer(StringComparer.Ordinal)
                .Add("apple")
                .Add("APPLE");
            Assert.Equal(2, ordinalSet.Count); // claimed count
            Assert.False(ordinalSet.Contains("aPpLe"));

            ImmutableHashSet<string> ignoreCaseSet = ordinalSet.WithComparer(StringComparer.OrdinalIgnoreCase);
            Assert.Equal(1, ignoreCaseSet.Count);
            Assert.True(ignoreCaseSet.Contains("aPpLe"));
        }

        [Fact]
        public void ToSortTest()
        {
            ImmutableHashSet<string> set = ImmutableHashSet<string>.Empty
                .Add("apple")
                .Add("APPLE");
            ImmutableSortedSet<string> sorted = set.ToImmutableSortedSet();
            CollectionAssertAreEquivalent(set.ToList(), sorted.ToList());
        }

        [Fact]
        public void EnumeratorWithHashCollisionsTest()
        {
            ImmutableHashSet<int> emptySet = this.EmptyTyped<int>().WithComparer(new BadHasher<int>());
            this.EnumeratorTestHelper(emptySet, null, 3, 1, 5);
        }

        [Fact]
        public void EnumeratorWithHashCollisionsTest_RefType()
        {
            ImmutableHashSet<string> emptySet = this.EmptyTyped<string>().WithComparer(new BadHasher<string>());
            this.EnumeratorTestHelper(emptySet, null, "c", "a", "e");
        }

        [Fact]
        public void EnumeratorRecyclingMisuse()
        {
            ImmutableHashSet<int> collection = ImmutableHashSet.Create<int>().Add(5);
            ImmutableHashSet<int>.Enumerator enumerator = collection.GetEnumerator();
            ImmutableHashSet<int>.Enumerator enumeratorCopy = enumerator;
            Assert.True(enumerator.MoveNext());
            Assert.False(enumerator.MoveNext());
            enumerator.Dispose();
            Assert.Throws<ObjectDisposedException>(() => enumerator.MoveNext());
            Assert.Throws<ObjectDisposedException>(() => enumerator.Reset());
            Assert.Throws<ObjectDisposedException>(() => enumerator.Current);
            Assert.Throws<ObjectDisposedException>(() => enumeratorCopy.MoveNext());
            Assert.Throws<ObjectDisposedException>(() => enumeratorCopy.Reset());
            Assert.Throws<ObjectDisposedException>(() => enumeratorCopy.Current);
            enumerator.Dispose(); // double-disposal should not throw
            enumeratorCopy.Dispose();

            // We expect that acquiring a new enumerator will use the same underlying Stack<T> object,
            // but that it will not throw exceptions for the new enumerator.
            enumerator = collection.GetEnumerator();
            Assert.True(enumerator.MoveNext());
            Assert.False(enumerator.MoveNext());
            Assert.Throws<InvalidOperationException>(() => enumerator.Current);
            enumerator.Dispose();
        }

        [Fact]
        public void Create()
        {
            StringComparer comparer = StringComparer.OrdinalIgnoreCase;

            ImmutableHashSet<string> set = ImmutableHashSet.Create<string>();
            Assert.Equal(0, set.Count);
            Assert.Same(EqualityComparer<string>.Default, set.KeyComparer);

            set = ImmutableHashSet.Create<string>(comparer);
            Assert.Equal(0, set.Count);
            Assert.Same(comparer, set.KeyComparer);

            set = ImmutableHashSet.Create("a");
            Assert.Equal(1, set.Count);
            Assert.Same(EqualityComparer<string>.Default, set.KeyComparer);

            set = ImmutableHashSet.Create(comparer, "a");
            Assert.Equal(1, set.Count);
            Assert.Same(comparer, set.KeyComparer);

            set = ImmutableHashSet.Create(new[] { "a", "b" });
            Assert.Equal(2, set.Count);
            Assert.Same(EqualityComparer<string>.Default, set.KeyComparer);

            set = ImmutableHashSet.Create((ReadOnlySpan<string>)new[] { "a", "b" });
            Assert.Equal(2, set.Count);
            Assert.Same(EqualityComparer<string>.Default, set.KeyComparer);

            set = ImmutableHashSet.Create(comparer, new[] { "a", "b" });
            Assert.Equal(2, set.Count);
            Assert.Same(comparer, set.KeyComparer);

            set = ImmutableHashSet.Create(comparer, (ReadOnlySpan<string>)new[] { "a", "b" });
            Assert.Equal(2, set.Count);
            Assert.Same(comparer, set.KeyComparer);

            set = ImmutableHashSet.CreateRange((IEnumerable<string>)new[] { "a", "b" });
            Assert.Equal(2, set.Count);
            Assert.Same(EqualityComparer<string>.Default, set.KeyComparer);

            set = ImmutableHashSet.CreateRange(comparer, (IEnumerable<string>)new[] { "a", "b" });
            Assert.Equal(2, set.Count);
            Assert.Same(comparer, set.KeyComparer);

            set = ImmutableHashSet.Create(default(string));
            Assert.Equal(1, set.Count);

            set = ImmutableHashSet.CreateRange(new[] { null, "a", null, "b" });
            Assert.Equal(3, set.Count);
        }

        /// <summary>
        /// Verifies the non-removal of an item that does not belong to the set,
        /// but which happens to have a colliding hash code with another value
        /// that *is* in the set.
        /// </summary>
        [Fact]
        public void RemoveValuesFromCollidedHashCode()
        {
            var set = ImmutableHashSet.Create<int>(new BadHasher<int>(), 5, 6);
            Assert.Same(set, set.Remove(2));
            ImmutableHashSet<int> setAfterRemovingFive = set.Remove(5);
            Assert.Equal(1, setAfterRemovingFive.Count);
            Assert.Equal(new[] { 6 }, setAfterRemovingFive);
        }

        /// <summary>
        /// Verifies the non-removal of an item that does not belong to the set,
        /// but which happens to have a colliding hash code with another value
        /// that *is* in the set.
        /// </summary>
        [Fact]
        public void RemoveValuesFromCollidedHashCode_RefType()
        {
            var set = ImmutableHashSet.Create<string>(new BadHasher<string>(), "a", "b");
            Assert.Same(set, set.Remove("c"));
            ImmutableHashSet<string> setAfterRemovingA = set.Remove("a");
            Assert.Equal(1, setAfterRemovingA.Count);
            Assert.Equal(new[] { "b" }, setAfterRemovingA);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsDebuggerTypeProxyAttributeSupported))]
        public void DebuggerAttributesValid()
        {
            DebuggerAttributes.ValidateDebuggerDisplayReferences(ImmutableHashSet.Create<string>());
            ImmutableHashSet<int> set = ImmutableHashSet.Create(1, 2, 3);
            DebuggerAttributeInfo info = DebuggerAttributes.ValidateDebuggerTypeProxyProperties(set);
            PropertyInfo itemProperty = info.Properties.Single(pr => pr.GetCustomAttribute<DebuggerBrowsableAttribute>().State == DebuggerBrowsableState.RootHidden);
            int[] items = itemProperty.GetValue(info.Instance) as int[];
            Assert.Equal(set, items);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsDebuggerTypeProxyAttributeSupported))]
        public static void TestDebuggerAttributes_Null()
        {
            Type proxyType = DebuggerAttributes.GetProxyType(ImmutableHashSet.Create<string>());
            TargetInvocationException tie = Assert.Throws<TargetInvocationException>(() => Activator.CreateInstance(proxyType, (object)null));
            Assert.IsType<ArgumentNullException>(tie.InnerException);
        }

        [Fact]
        public void SymmetricExceptWithComparerTests()
        {
            ImmutableHashSet<string> set = ImmutableHashSet.Create<string>("a").WithComparer(StringComparer.OrdinalIgnoreCase);
            var otherCollection = new[] { "A" };

            var expectedSet = new HashSet<string>(set, set.KeyComparer);
            expectedSet.SymmetricExceptWith(otherCollection);

            ImmutableHashSet<string> actualSet = set.SymmetricExcept(otherCollection);
            CollectionAssertAreEquivalent(expectedSet.ToList(), actualSet.ToList());
        }

        protected override IImmutableSet<T> Empty<T>()
        {
            return ImmutableHashSet<T>.Empty;
        }

        protected ImmutableHashSet<T> EmptyTyped<T>()
        {
            return ImmutableHashSet<T>.Empty;
        }

        protected override ISet<T> EmptyMutable<T>()
        {
            return new HashSet<T>();
        }
    }
}
