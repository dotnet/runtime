// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;
using System.Reflection;

namespace System.Reflection.Tests
{
    public class PointerTests
    {
        public struct BitwiseComparable
        {
            public unsafe int* PublicInt;
        }

        public struct MemberwiseComparable
        {
            public string ReferenceType;
            public unsafe int* PublicInt;
        }

        [Fact]
        public void EqualBitwiseComparables_AreEqual()
        {
            int someNumber = 1;
            var a = new BitwiseComparable();
            // SAFETY: To be audited
            unsafe
            {
                a.PublicInt = &someNumber;
            }
            BitwiseComparable b = a;

            Assert.True(a.Equals(b));
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
        }

        [Fact]
        public void UnequalBitwiseComparables_AreUnequal()
        {
            int someNumber = 1;
            var a = new BitwiseComparable();
            // SAFETY: To be audited
            unsafe
            {
                a.PublicInt = &someNumber;
            }
            var b = new BitwiseComparable();

            Assert.False(a.Equals(b));
        }

        [Fact]
        public void SameBitwiseComparable_EqualWithSelf()
        {
            int someNumber = 1;
            var a = new BitwiseComparable();
            // SAFETY: To be audited
            unsafe
            {
                a.PublicInt = &someNumber;
            }

            Assert.True(a.Equals(a));
        }

        [Fact]
        public void EqualMemberwiseComparables_AreEqual()
        {
            int someNumber = 1;
            var a = new MemberwiseComparable();
            // SAFETY: To be audited
            unsafe
            {
                a.PublicInt = &someNumber;
            }
            MemberwiseComparable b = a;

            Assert.True(a.Equals(b));
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
        }

        [Fact]
        public void UnequalMemberwiseComparables_AreUnequal()
        {
            int someNumber = 1;
            var a = new MemberwiseComparable();
            // SAFETY: To be audited
            unsafe
            {
                a.PublicInt = &someNumber;
            }
            var b = new MemberwiseComparable();

            Assert.False(a.Equals(b));
        }

        [Fact]
        public void SameMemberwiseComparable_EqualWithSelf()
        {
            int someNumber = 1;
            var a = new MemberwiseComparable();
            // SAFETY: To be audited
            unsafe
            {
                a.PublicInt = &someNumber;
            }

            Assert.True(a.Equals(a));
        }

        [Fact]
        public void EqualPointers_AreEqual()
        {
            object a;
            object b;
            // SAFETY: To be audited
            unsafe
            {
                a = Pointer.Box((void*)0x12340000, typeof(int*));
                b = Pointer.Box((void*)0x12340000, typeof(int*));
            }

            Assert.True(a.Equals(b));
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
        }

        [Fact]
        public void Nullptrs_AreEqual()
        {
            object a;
            object b;
            // SAFETY: To be audited
            unsafe
            {
                a = Pointer.Box(null, typeof(int*));
                b = Pointer.Box(null, typeof(int*));
            }

            Assert.True(a.Equals(b));
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
        }

        [Fact]
        public void DifferentPointerTypes_AreEqual()
        {
            object a;
            object b;
            // SAFETY: To be audited
            unsafe
            {
                a = Pointer.Box((void*)0x12340000, typeof(int*));
                b = Pointer.Box((void*)0x12340000, typeof(uint*));
            }

            Assert.True(a.Equals(b));
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
        }

        [Fact]
        public void DifferentPointers_AreUnequal()
        {
            object a;
            object b;
            // SAFETY: To be audited
            unsafe
            {
                a = Pointer.Box((void*)0x12340000, typeof(int*));
                b = Pointer.Box((void*)0x56780000, typeof(int*));
            }

            Assert.False(a.Equals(b));
        }

        [Fact]
        public void DifferentPointerTypes_Null_AreEqual()
        {
            object a;
            object b;
            // SAFETY: To be audited
            unsafe
            {
                a = Pointer.Box(null, typeof(int*));
                b = Pointer.Box(null, typeof(long*));
            }

            Assert.True(a.Equals(b));
        }
    }
}
