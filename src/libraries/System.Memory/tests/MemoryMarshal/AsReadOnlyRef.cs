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
        public static void AsReadOnlyRef()
        {
            ReadOnlySpan<byte> span = new byte[] { 0x11, 0x22, 0x22, 0x11 };
            // SAFETY: To be audited
            unsafe
            {
                ref readonly int asInt = ref MemoryMarshal.AsRef<int>(span);

                Assert.Equal(0x11222211, asInt);
                Assert.True(Unsafe.AreSame<byte>(ref Unsafe.As<int, byte>(ref Unsafe.AsRef(in asInt)), ref MemoryMarshal.GetReference(span)));
            }

            byte[] array = Array.CreateFilled<byte>(100, 0x42);
            // SAFETY: To be audited
            unsafe
            {
                ref readonly TestHelpers.TestStructExplicit asStruct = ref MemoryMarshal.AsRef<TestHelpers.TestStructExplicit>(new ReadOnlySpan<byte>(array));

                Assert.Equal((uint)0x42424242, asStruct.UI1);
            }
        }

        [Fact]
        public static void AsReadOnlyRefFail()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return MemoryMarshal.AsRef<uint>(new ReadOnlySpan<byte>(new byte[] { 1 }));
                }
            });
            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return MemoryMarshal.AsRef<TestHelpers.TestStructExplicit>(new ReadOnlySpan<byte>(new byte[] { 1 }));
                }
            });

            Assert.Throws<ArgumentException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return MemoryMarshal.AsRef<TestHelpers.StructWithReferences>(new ReadOnlySpan<byte>(new byte[100]));
                }
            });
        }
    }
}
