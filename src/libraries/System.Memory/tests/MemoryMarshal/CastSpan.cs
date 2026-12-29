// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.SpanTests
{
    public static partial class MemoryMarshalTests
    {

        [Fact]
        public static void CastSpanUIntToUShort()
        {
            uint[] a;
            if (BitConverter.IsLittleEndian)
            {
                a = new uint[] { 0x44332211, 0x88776655 };
            }
            else
            {
                a = new uint[] { 0x22114433, 0x66558877 };
            }
            Span<uint> span = new Span<uint>(a);
            // SAFETY: To be audited
            unsafe
            {
                Span<ushort> asUShort = MemoryMarshal.Cast<uint, ushort>(span);

                Assert.True(Unsafe.AreSame<ushort>(ref Unsafe.As<uint, ushort>(ref MemoryMarshal.GetReference(span)), ref MemoryMarshal.GetReference(asUShort)));
                asUShort.Validate<ushort>(0x2211, 0x4433, 0x6655, 0x8877);
            }
        }

        struct EmptyStruct { }

        [Fact]
        public static void CastSpanToEmptyStruct()
        {
            Span<uint> span = new Span<uint>(new uint[] { 1 });
            // SAFETY: To be audited
            unsafe
            {
                Span<EmptyStruct> emptyspan = MemoryMarshal.Cast<uint, EmptyStruct>(span);
                Assert.Equal(1, sizeof(EmptyStruct));
                Assert.Equal(4, emptyspan.Length);
            }
        }

        [Fact]
        public static void CastSpanShortToLong()
        {
            short[] a;
            if (BitConverter.IsLittleEndian)
            {
                a = new short[] { 0x1234, 0x2345, 0x3456, 0x4567, 0x5678 };
            }
            else
            {
                a = new short[] { 0x4567, 0x3456, 0x2345, 0x1234, 0x5678 };
            }
            Span<short> span = new Span<short>(a);
            // SAFETY: To be audited
            unsafe
            {
                Span<long> asLong = MemoryMarshal.Cast<short, long>(span);

                Assert.True(Unsafe.AreSame<long>(ref Unsafe.As<short, long>(ref MemoryMarshal.GetReference(span)), ref MemoryMarshal.GetReference(asLong)));
                asLong.Validate<long>(0x4567345623451234);
            }
        }

        [Fact]
        public static void CastSpanOverflow()
        {
            Span<TestHelpers.TestStructExplicit> span = /* SAFETY: To be audited */ unsafe(new Span<TestHelpers.TestStructExplicit>(null, int.MaxValue));

            TestHelpers.AssertThrows<OverflowException, TestHelpers.TestStructExplicit>(span, (_span) =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    MemoryMarshal.Cast<TestHelpers.TestStructExplicit, byte>(_span).DontBox();
                }
            });
            TestHelpers.AssertThrows<OverflowException, TestHelpers.TestStructExplicit>(span, (_span) =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    MemoryMarshal.Cast<TestHelpers.TestStructExplicit, ulong>(_span).DontBox();
                }
            });
        }

        [Fact]
        public static void CastSpanToTypeContainsReferences()
        {
            Span<uint> span = new Span<uint>(Array.Empty<uint>());
            TestHelpers.AssertThrows<ArgumentException, uint>(span, (_span) =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    MemoryMarshal.Cast<uint, TestHelpers.StructWithReferences>(_span).DontBox();
                }
            });
        }

        [Fact]
        public static void CastSpanFromTypeContainsReferences()
        {
            Span<TestHelpers.StructWithReferences> span = new Span<TestHelpers.StructWithReferences>(Array.Empty<TestHelpers.StructWithReferences>());
            TestHelpers.AssertThrows<ArgumentException, TestHelpers.StructWithReferences>(span, (_span) =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    MemoryMarshal.Cast<TestHelpers.StructWithReferences, uint>(_span).DontBox();
                }
            });
        }

        [Fact]
        public static void CastSpan_ImplicitSpanConversion_ReturnsMutableSpan()
        {
            // Validates that when an array (which is convertible to both Span<T> and ReadOnlySpan<T>)
            // is passed to Cast, the Span<T> overload is selected, returning Span<TTo>.
            // This is enabled by [OverloadResolutionPriority(1)] on the Span<T> overload.
            int[] array = [0x44332211];
            // SAFETY: To be audited
            unsafe
            {
                Span<byte> asBytes = MemoryMarshal.Cast<int, byte>(array);
                Assert.Equal(4, asBytes.Length);
            }
        }
    }
}
