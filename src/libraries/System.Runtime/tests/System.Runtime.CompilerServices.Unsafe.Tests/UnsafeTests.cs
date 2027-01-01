// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Xunit;

namespace System.Runtime.CompilerServices
{
    public class UnsafeTests
    {
        [Fact]
        public static void ReadInt32()
        {
            int expected = 10;
            int ret;
            // SAFETY: To be audited
            unsafe
            {
                void* address = Unsafe.AsPointer(ref expected); // Unsafe.AsPointer is safe since expected is on stack
                ret = Unsafe.Read<int>(address);
            }
            Assert.Equal(expected, ret);
        }

        [Fact]
        public static void ReadSpan()
        {
            int i = 42;
            Span<int> span = new Span<int>(ref i);
            // SAFETY: To be audited
            unsafe
            {
                void* address = Unsafe.AsPointer(ref span); // Unsafe.AsPointer is safe since expected is on stack
                Span<int> ret = Unsafe.Read<Span<int>>(address);
                Assert.Equal(1, ret.Length);
                Assert.Equal(42, ret[0]);
            }
        }

        [Fact]
        public static void WriteInt32()
        {
            int value = 10;
            int* address;
            // SAFETY: To be audited
            unsafe
            {
                address = (int*)Unsafe.AsPointer(ref value); // Unsafe.AsPointer is safe since value is on stack
            }
            int expected = 20;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.Write(address, expected);

                Assert.Equal(expected, value);
                Assert.Equal(expected, *address);
                Assert.Equal(expected, Unsafe.Read<int>(address));
            }
        }

        [Fact]
        public static void WriteSpan()
        {
            int value = 10;
            int value2 = 20;
            Span<int> span = new Span<int>(ref value);
            // SAFETY: To be audited
            unsafe
            {
                Span<int>* address = (Span<int>*)Unsafe.AsPointer(ref span); // Unsafe.AsPointer is safe since value is on stack
                Unsafe.Write(address, new Span<int>(ref value2));
            }

            Assert.Equal(1, span.Length);
            Assert.Equal(20, span[0]);
            Assert.True(Unsafe.AreSame(ref value2, ref span[0]));
        }

        [Fact]
        public static void WriteBytesIntoInt32()
        {
            int value = 20;
            int* intAddress;
            // SAFETY: To be audited
            unsafe
            {
                intAddress = (int*)Unsafe.AsPointer(ref value); // Unsafe.AsPointer is safe since value is on stack
            }
            byte* byteAddress = (byte*)intAddress;
            for (int i = 0; i < 4; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Unsafe.Write(byteAddress + i, (byte)i);
                }
            }


            Byte4 b4;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, Unsafe.Read<byte>(byteAddress));
                Assert.Equal(1, Unsafe.Read<byte>(byteAddress + 1));
                Assert.Equal(2, Unsafe.Read<byte>(byteAddress + 2));
                Assert.Equal(3, Unsafe.Read<byte>(byteAddress + 3));
                b4 = Unsafe.Read<Byte4>(byteAddress);
                Assert.Equal(0, b4.B0);
                Assert.Equal(1, b4.B1);
                Assert.Equal(2, b4.B2);
                Assert.Equal(3, b4.B3);
            }

            int expected;
            if (BitConverter.IsLittleEndian)
            {
                // SAFETY: To be audited
                unsafe
                {
                    expected = (b4.B3 << 24) + (b4.B2 << 16) + (b4.B1 << 8) + (b4.B0);
                }
            }
            else
            {
                // SAFETY: To be audited
                unsafe
                {
                    expected = (b4.B0 << 24) + (b4.B1 << 16) + (b4.B2 << 8) + (b4.B3);
                }
            }
            Assert.Equal(expected, value);
        }

        [Fact]
        public static void LongIntoCompoundStruct()
        {
            long value = 1234567891011121314L;
            long* longAddress;
            // SAFETY: To be audited
            unsafe
            {
                longAddress = (long*)Unsafe.AsPointer(ref value); // Unsafe.AsPointer is safe since value is on stack
                Byte4Short2 b4s2 = Unsafe.Read<Byte4Short2>(longAddress);
                if (BitConverter.IsLittleEndian)
                {
                    Assert.Equal(162, b4s2.B0);
                    Assert.Equal(48, b4s2.B1);
                    Assert.Equal(210, b4s2.B2);
                    Assert.Equal(178, b4s2.B3);
                    Assert.Equal(4340, b4s2.S4);
                    Assert.Equal(4386, b4s2.S6);
                }
                else
                {
                    Assert.Equal(17, b4s2.B0);
                    Assert.Equal(34, b4s2.B1);
                    Assert.Equal(16, b4s2.B2);
                    Assert.Equal(244, b4s2.B3);
                    Assert.Equal(-19758, b4s2.S4);
                    Assert.Equal(12450, b4s2.S6);
                }

                b4s2.B0 = 1;
                b4s2.B1 = 1;
                b4s2.B2 = 1;
                b4s2.B3 = 1;
                b4s2.S4 = 1;
                b4s2.S6 = 1;
                Unsafe.Write(longAddress, b4s2);
            }

            long expected;
            if (BitConverter.IsLittleEndian)
            {
                expected = 281479288520961;
            }
            else
            {
                expected = 72340172821299201;
            }
            Assert.Equal(expected, value);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.Read<long>(longAddress));
            }
        }

        [Fact]
        public static void ReadWriteDoublePointer()
        {
            int value1 = 10;
            int value2 = 20;
            int* valueAddress;
            // SAFETY: To be audited
            unsafe
            {
                valueAddress = (int*)Unsafe.AsPointer(ref value1); // Unsafe.AsPointer is safe since value1 is on stack
            }
            int** valueAddressPtr = &valueAddress;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.Write(valueAddressPtr, new IntPtr(&value2));

                Assert.Equal(20, *(*valueAddressPtr));
                Assert.Equal(20, Unsafe.Read<int>(valueAddress));
                Assert.Equal(new IntPtr(valueAddress), Unsafe.Read<IntPtr>(valueAddressPtr));
                Assert.Equal(20, Unsafe.Read<int>(Unsafe.Read<IntPtr>(valueAddressPtr).ToPointer()));
            }
        }

        [Fact]
        public static void CopyToRef()
        {
            int value = 10;
            int destination = -1;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.Copy(ref destination, Unsafe.AsPointer(ref value)); // Unsafe.AsPointer is safe since value is on stack
            }
            Assert.Equal(10, destination);
            Assert.Equal(10, value);

            int destination2 = -1;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.Copy(ref destination2, &value);
            }
            Assert.Equal(10, destination2);
            Assert.Equal(10, value);
        }

        [Fact]
        public static void CopyToVoidPtr()
        {
            int value = 10;
            int destination = -1;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.Copy(Unsafe.AsPointer(ref destination), ref value); // Unsafe.AsPointer is safe since destination is on stack
            }
            Assert.Equal(10, destination);
            Assert.Equal(10, value);

            int destination2 = -1;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.Copy(&destination2, ref value);
            }
            Assert.Equal(10, destination2);
            Assert.Equal(10, value);
        }

        [Fact]
        public static void CopyToRefGenericStruct()
        {
            Int32Generic<string> destination = default;
            Int32Generic<string> value = new() { Int32 = 5, Value = "a" };

            // SAFETY: To be audited
            unsafe
            {
                Unsafe.Copy(ref destination, Unsafe.AsPointer(ref value)); // Unsafe.AsPointer is safe since value is on stack
            }

            Assert.Equal(5, destination.Int32);
            Assert.Equal("a", destination.Value);
        }

        [Fact]
        public static void CopyToVoidPtrGenericStruct()
        {
            Int32Generic<string> destination = default;
            Int32Generic<string> value = new() { Int32 = 5, Value = "a" };

            // SAFETY: To be audited
            unsafe
            {
                Unsafe.Copy(Unsafe.AsPointer(ref destination), ref value); // Unsafe.AsPointer is safe since destination is on stack
            }

            Assert.Equal(5, destination.Int32);
            Assert.Equal("a", destination.Value);
        }

        [Fact]
        public static void SizeOf()
        {
            Assert.Equal(1, Unsafe.SizeOf<sbyte>());
            Assert.Equal(1, Unsafe.SizeOf<byte>());
            Assert.Equal(2, Unsafe.SizeOf<short>());
            Assert.Equal(2, Unsafe.SizeOf<ushort>());
            Assert.Equal(4, Unsafe.SizeOf<int>());
            Assert.Equal(4, Unsafe.SizeOf<uint>());
            Assert.Equal(8, Unsafe.SizeOf<long>());
            Assert.Equal(8, Unsafe.SizeOf<ulong>());
            Assert.Equal(4, Unsafe.SizeOf<float>());
            Assert.Equal(8, Unsafe.SizeOf<double>());
            Assert.Equal(4, Unsafe.SizeOf<Byte4>());
            Assert.Equal(8, Unsafe.SizeOf<Byte4Short2>());
            Assert.Equal(512, Unsafe.SizeOf<Byte512>());
            Assert.Equal(IntPtr.Size * 2, Unsafe.SizeOf<ReadOnlySpan<char>>());
        }

        [Theory]
        [MemberData(nameof(InitBlockData))]
        public static void InitBlockStack(int numBytes, byte value)
        {
            byte* stackPtr = stackalloc byte[numBytes];
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.InitBlock(stackPtr, value, (uint)numBytes);
            }
            for (int i = 0; i < numBytes; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(stackPtr[i], value);
                }
            }
        }

        [Theory]
        [MemberData(nameof(InitBlockData))]
        public static void InitBlockUnmanaged(int numBytes, byte value)
        {
            IntPtr allocatedMemory = Marshal.AllocCoTaskMem(numBytes);
            byte* bytePtr = (byte*)allocatedMemory.ToPointer();
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.InitBlock(bytePtr, value, (uint)numBytes);
            }
            for (int i = 0; i < numBytes; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(bytePtr[i], value);
                }
            }
        }

        [Theory]
        [MemberData(nameof(InitBlockData))]
        public static void InitBlockRefStack(int numBytes, byte value)
        {
            byte* stackPtr = stackalloc byte[numBytes];
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.InitBlock(ref *stackPtr, value, (uint)numBytes);
            }
            for (int i = 0; i < numBytes; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(stackPtr[i], value);
                }
            }
        }

        [Theory]
        [MemberData(nameof(InitBlockData))]
        public static void InitBlockRefUnmanaged(int numBytes, byte value)
        {
            IntPtr allocatedMemory = Marshal.AllocCoTaskMem(numBytes);
            byte* bytePtr = (byte*)allocatedMemory.ToPointer();
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.InitBlock(ref *bytePtr, value, (uint)numBytes);
            }
            for (int i = 0; i < numBytes; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(bytePtr[i], value);
                }
            }
        }

        [Theory]
        [MemberData(nameof(InitBlockData))]
        public static void InitBlockUnalignedStack(int numBytes, byte value)
        {
            byte* stackPtr = stackalloc byte[numBytes + 1];
            stackPtr += 1; // +1 = make unaligned
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.InitBlockUnaligned(stackPtr, value, (uint)numBytes);
            }
            for (int i = 0; i < numBytes; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(stackPtr[i], value);
                }
            }
        }

        [Theory]
        [MemberData(nameof(InitBlockData))]
        public static void InitBlockUnalignedUnmanaged(int numBytes, byte value)
        {
            IntPtr allocatedMemory = Marshal.AllocCoTaskMem(numBytes + 1);
            byte* bytePtr = (byte*)allocatedMemory.ToPointer() + 1; // +1 = make unaligned
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.InitBlockUnaligned(bytePtr, value, (uint)numBytes);
            }
            for (int i = 0; i < numBytes; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(bytePtr[i], value);
                }
            }
        }

        [Theory]
        [MemberData(nameof(InitBlockData))]
        public static void InitBlockUnalignedRefStack(int numBytes, byte value)
        {
            byte* stackPtr = stackalloc byte[numBytes + 1];
            stackPtr += 1; // +1 = make unaligned
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.InitBlockUnaligned(ref *stackPtr, value, (uint)numBytes);
            }
            for (int i = 0; i < numBytes; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(stackPtr[i], value);
                }
            }
        }

        [Theory]
        [MemberData(nameof(InitBlockData))]
        public static void InitBlockUnalignedRefUnmanaged(int numBytes, byte value)
        {
            IntPtr allocatedMemory = Marshal.AllocCoTaskMem(numBytes + 1);
            byte* bytePtr = (byte*)allocatedMemory.ToPointer() + 1; // +1 = make unaligned
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.InitBlockUnaligned(ref *bytePtr, value, (uint)numBytes);
            }
            for (int i = 0; i < numBytes; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(bytePtr[i], value);
                }
            }
        }

        public static IEnumerable<object[]> InitBlockData()
        {
            yield return new object[] { 0, 1 };
            yield return new object[] { 1, 1 };
            yield return new object[] { 10, 0 };
            yield return new object[] { 10, 2 };
            yield return new object[] { 10, 255 };
            yield return new object[] { 10000, 255 };
        }

        [Theory]
        [MemberData(nameof(CopyBlockData))]
        public static void CopyBlock(int numBytes)
        {
            byte* source = stackalloc byte[numBytes];
            byte* destination = stackalloc byte[numBytes];

            for (int i = 0; i < numBytes; i++)
            {
                byte value = (byte)(i % 255);
                // SAFETY: To be audited
                unsafe
                {
                    source[i] = value;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                Unsafe.CopyBlock(destination, source, (uint)numBytes);
            }

            for (int i = 0; i < numBytes; i++)
            {
                byte value = (byte)(i % 255);
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(value, destination[i]);
                    Assert.Equal(source[i], destination[i]);
                }
            }
        }

        [Theory]
        [MemberData(nameof(CopyBlockData))]
        public static void CopyBlockRef(int numBytes)
        {
            byte* source = stackalloc byte[numBytes];
            byte* destination = stackalloc byte[numBytes];

            for (int i = 0; i < numBytes; i++)
            {
                byte value = (byte)(i % 255);
                // SAFETY: To be audited
                unsafe
                {
                    source[i] = value;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                Unsafe.CopyBlock(ref destination[0], ref source[0], (uint)numBytes);
            }

            for (int i = 0; i < numBytes; i++)
            {
                byte value = (byte)(i % 255);
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(value, destination[i]);
                    Assert.Equal(source[i], destination[i]);
                }
            }
        }

        [Theory]
        [MemberData(nameof(CopyBlockData))]
        public static void CopyBlockUnaligned(int numBytes)
        {
            byte* source = stackalloc byte[numBytes + 1];
            byte* destination = stackalloc byte[numBytes + 1];
            source += 1;      // +1 = make unaligned
            destination += 1; // +1 = make unaligned

            for (int i = 0; i < numBytes; i++)
            {
                byte value = (byte)(i % 255);
                // SAFETY: To be audited
                unsafe
                {
                    source[i] = value;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                Unsafe.CopyBlockUnaligned(destination, source, (uint)numBytes);
            }

            for (int i = 0; i < numBytes; i++)
            {
                byte value = (byte)(i % 255);
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(value, destination[i]);
                    Assert.Equal(source[i], destination[i]);
                }
            }
        }

        [Theory]
        [MemberData(nameof(CopyBlockData))]
        public static void CopyBlockUnalignedRef(int numBytes)
        {
            byte* source = stackalloc byte[numBytes + 1];
            byte* destination = stackalloc byte[numBytes + 1];
            source += 1;      // +1 = make unaligned
            destination += 1; // +1 = make unaligned

            for (int i = 0; i < numBytes; i++)
            {
                byte value = (byte)(i % 255);
                // SAFETY: To be audited
                unsafe
                {
                    source[i] = value;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                Unsafe.CopyBlockUnaligned(ref destination[0], ref source[0], (uint)numBytes);
            }

            for (int i = 0; i < numBytes; i++)
            {
                byte value = (byte)(i % 255);
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(value, destination[i]);
                    Assert.Equal(source[i], destination[i]);
                }
            }
        }

        public static IEnumerable<object[]> CopyBlockData()
        {
            yield return new object[] { 0 };
            yield return new object[] { 1 };
            yield return new object[] { 10 };
            yield return new object[] { 100 };
            yield return new object[] { 100000 };
        }

        [Fact]
        public static void As()
        {
            object o = "Hello";
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal("Hello", Unsafe.As<string>(o));
            }
        }

        [Fact]
        public static void ByteOffsetArray()
        {
            var a = new byte[] { 0, 1, 2, 3, 4, 5, 6, 7 };

            Assert.Equal(new IntPtr(0), Unsafe.ByteOffset(ref a[0], ref a[0]));
            Assert.Equal(new IntPtr(1), Unsafe.ByteOffset(ref a[0], ref a[1]));
            Assert.Equal(new IntPtr(-1), Unsafe.ByteOffset(ref a[1], ref a[0]));
            Assert.Equal(new IntPtr(2), Unsafe.ByteOffset(ref a[0], ref a[2]));
            Assert.Equal(new IntPtr(-2), Unsafe.ByteOffset(ref a[2], ref a[0]));
            Assert.Equal(new IntPtr(3), Unsafe.ByteOffset(ref a[0], ref a[3]));
            Assert.Equal(new IntPtr(4), Unsafe.ByteOffset(ref a[0], ref a[4]));
            Assert.Equal(new IntPtr(5), Unsafe.ByteOffset(ref a[0], ref a[5]));
            Assert.Equal(new IntPtr(6), Unsafe.ByteOffset(ref a[0], ref a[6]));
            Assert.Equal(new IntPtr(7), Unsafe.ByteOffset(ref a[0], ref a[7]));
        }

        [Fact]
        public static void ByteOffsetStackByte4()
        {
            var byte4 = new Byte4();

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(new IntPtr(0), Unsafe.ByteOffset(ref byte4.B0, ref byte4.B0));
                Assert.Equal(new IntPtr(1), Unsafe.ByteOffset(ref byte4.B0, ref byte4.B1));
                Assert.Equal(new IntPtr(-1), Unsafe.ByteOffset(ref byte4.B1, ref byte4.B0));
                Assert.Equal(new IntPtr(2), Unsafe.ByteOffset(ref byte4.B0, ref byte4.B2));
                Assert.Equal(new IntPtr(-2), Unsafe.ByteOffset(ref byte4.B2, ref byte4.B0));
                Assert.Equal(new IntPtr(3), Unsafe.ByteOffset(ref byte4.B0, ref byte4.B3));
                Assert.Equal(new IntPtr(-3), Unsafe.ByteOffset(ref byte4.B3, ref byte4.B0));
            }
        }

        private static class StaticReadonlyHolder
        {
            public static readonly unsafe void* Pointer = (void*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(StaticReadonlyHolder), 1);
        }

        [Fact]
        public static void ByteOffsetConstantRef()
        {
            // https://github.com/dotnet/runtime/pull/99019
            [MethodImpl(MethodImplOptions.NoInlining)]
            static nint NullTest(ref byte origin) => Unsafe.ByteOffset(ref origin, ref Unsafe.NullRef<byte>());
            Assert.Equal(0, NullTest(ref Unsafe.NullRef<byte>()));

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static ref byte GetStatic(ref byte x) => ref x;
            [MethodImpl(MethodImplOptions.NoInlining)]
            static nint StaticReadonlyTest(ref byte x)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.ByteOffset(ref GetStatic(ref Unsafe.AsRef<byte>(StaticReadonlyHolder.Pointer)), ref x);
                }
            }
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, StaticReadonlyTest(ref Unsafe.AsRef<byte>(StaticReadonlyHolder.Pointer)));
            }
        }

        [Fact]
        public static void AsRef()
        {
            byte[] b = new byte[4] { 0x42, 0x42, 0x42, 0x42 };
            fixed (byte* p = b)
            {
                // SAFETY: To be audited
                unsafe
                {
                    ref int r = ref Unsafe.AsRef<int>(p);
                    Assert.Equal(0x42424242, r);

                    r = 0x0EF00EF0;
                }
                Assert.Equal(0xFE, b[0] | b[1] | b[2] | b[3]);
            }
        }

        [Fact]
        public static void AsRef_RefStruct()
        {
            int i = 42;
            Span<int> span = new Span<int>(ref i);

            Span<int>* spanPtr = &span;
            // SAFETY: To be audited
            unsafe
            {
                fixed (Span<int>* spanPtrActual = &Unsafe.AsRef<Span<int>>(in span))
                {
                    Assert.Equal((IntPtr)spanPtr, (IntPtr)spanPtrActual);
                }
            }
        }

        [Fact]
        public static void InAsRef()
        {
            int[] a = new int[] { 0x123, 0x234, 0x345, 0x456 };

            // SAFETY: To be audited
            unsafe
            {
                ref int r = ref Unsafe.AsRef<int>(in a[0]);
                Assert.Equal(0x123, r);

                r = 0x42;
            }
            Assert.Equal(0x42, a[0]);
        }

        [Fact]
        public static void RefAs()
        {
            byte[] b = new byte[4] { 0x42, 0x42, 0x42, 0x42 };

            // SAFETY: To be audited
            unsafe
            {
                ref int r = ref Unsafe.As<byte, int>(ref b[0]);
                Assert.Equal(0x42424242, r);

                r = 0x0EF00EF0;
            }
            Assert.Equal(0xFE, b[0] | b[1] | b[2] | b[3]);
        }

        [Fact]
        public static void RefAdd()
        {
            int[] a = new int[] { 0x123, 0x234, 0x345, 0x456 };

            // SAFETY: To be audited
            unsafe
            {
                ref int r1 = ref Unsafe.Add(ref a[0], 1);
                Assert.Equal(0x234, r1);

                ref int r2 = ref Unsafe.Add(ref r1, 2);
                Assert.Equal(0x456, r2);

                ref int r3 = ref Unsafe.Add(ref r2, -3);
                Assert.Equal(0x123, r3);
            }
        }

        [Fact]
        public static void VoidPointerAdd()
        {
            int[] a = new int[] { 0x123, 0x234, 0x345, 0x456 };

            fixed (void* ptr = a)
            {
                // SAFETY: To be audited
                unsafe
                {
                    void* r1 = Unsafe.Add<int>(ptr, 1);
                    Assert.Equal(0x234, *(int*)r1);

                    void* r2 = Unsafe.Add<int>(r1, 2);
                    Assert.Equal(0x456, *(int*)r2);

                    void* r3 = Unsafe.Add<int>(r2, -3);
                    Assert.Equal(0x123, *(int*)r3);
                }
            }

            fixed (void* ptr = &a[1])
            {
                // SAFETY: To be audited
                unsafe
                {
                    void* r0 = Unsafe.Add<int>(ptr, -1);
                    Assert.Equal(0x123, *(int*)r0);

                    void* r3 = Unsafe.Add<int>(ptr, 2);
                    Assert.Equal(0x456, *(int*)r3);
                }
            }
        }

        [Fact]
        public static void RefAddIntPtr()
        {
            int[] a = new int[] { 0x123, 0x234, 0x345, 0x456 };

            // SAFETY: To be audited
            unsafe
            {
                ref int r1 = ref Unsafe.Add(ref a[0], (IntPtr)1);
                Assert.Equal(0x234, r1);

                ref int r2 = ref Unsafe.Add(ref r1, (IntPtr)2);
                Assert.Equal(0x456, r2);

                ref int r3 = ref Unsafe.Add(ref r2, (IntPtr)(-3));
                Assert.Equal(0x123, r3);
            }
        }

        [Fact]
        public static void RefAddIntPtr_RefStruct()
        {
            int i0 = 42, i1 = 43, i2 = 44, i3 = 45;
            FourSpans span = new()
            {
                Span0 = new Span<int>(ref i0),
                Span1 = new Span<int>(ref i1),
                Span2 = new Span<int>(ref i2),
                Span3 = new Span<int>(ref i3)
            };

            // SAFETY: To be audited
            unsafe
            {
                ref Span<int> spanRef = ref Unsafe.AsRef(in span.Span0);
                Assert.Equal(42, spanRef[0]);

                spanRef = ref Unsafe.Add(ref spanRef, 1);
                Assert.Equal(43, spanRef[0]);

                spanRef = ref Unsafe.Add(ref spanRef, 2);
                Assert.Equal(45, spanRef[0]);
            }
        }

        private ref struct FourSpans
        {
            public Span<int> Span0, Span1, Span2, Span3;
        }

        [Fact]
        public static void RefAddNuint()
        {
            int[] a = new int[] { 0x123, 0x234, 0x345, 0x456 };

            // SAFETY: To be audited
            unsafe
            {
                ref int r1 = ref Unsafe.Add(ref a[0], (nuint)1);
                Assert.Equal(0x234, r1);

                ref int r2 = ref Unsafe.Add(ref r1, (nuint)2);
                Assert.Equal(0x456, r2);
            }
        }

        [Fact]
        public static void RefAddByteOffset()
        {
            byte[] a = new byte[] { 0x12, 0x34, 0x56, 0x78 };

            // SAFETY: To be audited
            unsafe
            {
                ref byte r1 = ref Unsafe.AddByteOffset(ref a[0], (IntPtr)1);
                Assert.Equal(0x34, r1);

                ref byte r2 = ref Unsafe.AddByteOffset(ref r1, (IntPtr)2);
                Assert.Equal(0x78, r2);

                ref byte r3 = ref Unsafe.AddByteOffset(ref r2, (IntPtr)(-3));
                Assert.Equal(0x12, r3);
            }
        }

        [Fact]
        public static void RefAddNuintByteOffset()
        {
            byte[] a = new byte[] { 0x12, 0x34, 0x56, 0x78 };

            // SAFETY: To be audited
            unsafe
            {
                ref byte r1 = ref Unsafe.AddByteOffset(ref a[0], (nuint)1);
                Assert.Equal(0x34, r1);

                ref byte r2 = ref Unsafe.AddByteOffset(ref r1, (nuint)2);
                Assert.Equal(0x78, r2);
            }
        }

        [Fact]
        public static void RefSubtract()
        {
            string[] a = new string[] { "abc", "def", "ghi", "jkl" };

            // SAFETY: To be audited
            unsafe
            {
                ref string r1 = ref Unsafe.Subtract(ref a[0], -2);
                Assert.Equal("ghi", r1);

                ref string r2 = ref Unsafe.Subtract(ref r1, -1);
                Assert.Equal("jkl", r2);

                ref string r3 = ref Unsafe.Subtract(ref r2, 3);
                Assert.Equal("abc", r3);
            }

            // https://github.com/dotnet/runtime/pull/99019
            [MethodImpl(MethodImplOptions.NoInlining)]
            static ref byte NullTest(nuint offset)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ref Unsafe.Subtract(ref Unsafe.NullRef<byte>(), offset);
                }
            }
            Assert.True(Unsafe.IsNullRef(ref NullTest(0)));
        }

        [Fact]
        public static void VoidPointerSubtract()
        {
            int[] a = new int[] { 0x123, 0x234, 0x345, 0x456 };

            fixed (void* ptr = a)
            {
                // SAFETY: To be audited
                unsafe
                {
                    void* r1 = Unsafe.Subtract<int>(ptr, -2);
                    Assert.Equal(0x345, *(int*)r1);

                    void* r2 = Unsafe.Subtract<int>(r1, -1);
                    Assert.Equal(0x456, *(int*)r2);

                    void* r3 = Unsafe.Subtract<int>(r2, 3);
                    Assert.Equal(0x123, *(int*)r3);
                }
            }

            fixed (void* ptr = &a[1])
            {
                // SAFETY: To be audited
                unsafe
                {
                    void* r0 = Unsafe.Subtract<int>(ptr, 1);
                    Assert.Equal(0x123, *(int*)r0);

                    void* r3 = Unsafe.Subtract<int>(ptr, -2);
                    Assert.Equal(0x456, *(int*)r3);
                }
            }
        }

        [Fact]
        public static void RefSubtractIntPtr()
        {
            string[] a = new string[] { "abc", "def", "ghi", "jkl" };

            // SAFETY: To be audited
            unsafe
            {
                ref string r1 = ref Unsafe.Subtract(ref a[0], (IntPtr)(-2));
                Assert.Equal("ghi", r1);

                ref string r2 = ref Unsafe.Subtract(ref r1, (IntPtr)(-1));
                Assert.Equal("jkl", r2);

                ref string r3 = ref Unsafe.Subtract(ref r2, (IntPtr)3);
                Assert.Equal("abc", r3);
            }
        }

        [Fact]
        public static void RefSubtractNuint()
        {
            string[] a = new string[] { "abc", "def", "ghi", "jkl" };

            // SAFETY: To be audited
            unsafe
            {
                ref string r3 = ref Unsafe.Subtract(ref a[3], (nuint)3);
                Assert.Equal("abc", r3);
            }
        }

        [Fact]
        public static void RefSubtractByteOffset()
        {
            byte[] a = new byte[] { 0x12, 0x34, 0x56, 0x78 };

            // SAFETY: To be audited
            unsafe
            {
                ref byte r1 = ref Unsafe.SubtractByteOffset(ref a[0], (IntPtr)(-1));
                Assert.Equal(0x34, r1);

                ref byte r2 = ref Unsafe.SubtractByteOffset(ref r1, (IntPtr)(-2));
                Assert.Equal(0x78, r2);

                ref byte r3 = ref Unsafe.SubtractByteOffset(ref r2, (IntPtr)3);
                Assert.Equal(0x12, r3);
            }
        }

        [Fact]
        public static void RefSubtractNuintByteOffset()
        {
            byte[] a = new byte[] { 0x12, 0x34, 0x56, 0x78 };

            // SAFETY: To be audited
            unsafe
            {
                ref byte r3 = ref Unsafe.SubtractByteOffset(ref a[3], (nuint)3);
                Assert.Equal(0x12, r3);
            }
        }

        [Fact]
        public static void RefAreSame()
        {
            long[] a = new long[2];

            Assert.True(Unsafe.AreSame(ref a[0], ref a[0]));
            Assert.False(Unsafe.AreSame(ref a[0], ref a[1]));
        }

        [Fact]
        public static void RefIsAddressGreaterThan()
        {
            int[] a = new int[2];

            Assert.False(Unsafe.IsAddressGreaterThan(ref a[0], ref a[0]));
            Assert.False(Unsafe.IsAddressGreaterThan(ref a[0], ref a[1]));
            Assert.True(Unsafe.IsAddressGreaterThan(ref a[1], ref a[0]));
            Assert.False(Unsafe.IsAddressGreaterThan(ref a[1], ref a[1]));

            // The following tests ensure that we're using unsigned comparison logic

            // SAFETY: To be audited
            unsafe
            {
                Assert.False(Unsafe.IsAddressGreaterThan(ref Unsafe.AsRef<byte>((void*)(1)), ref Unsafe.AsRef<byte>((void*)(-1))));
                Assert.True(Unsafe.IsAddressGreaterThan(ref Unsafe.AsRef<byte>((void*)(-1)), ref Unsafe.AsRef<byte>((void*)(1))));
                Assert.True(Unsafe.IsAddressGreaterThan(ref Unsafe.AsRef<byte>((void*)(int.MinValue)), ref Unsafe.AsRef<byte>((void*)(int.MaxValue))));
                Assert.False(Unsafe.IsAddressGreaterThan(ref Unsafe.AsRef<byte>((void*)(int.MaxValue)), ref Unsafe.AsRef<byte>((void*)(int.MinValue))));
                Assert.False(Unsafe.IsAddressGreaterThan(ref Unsafe.AsRef<byte>(null), ref Unsafe.AsRef<byte>(null)));
            }
        }

        [Fact]
        public static void RefIsAddressGreaterThanOrEqualTo()
        {
            int[] a = new int[2];

            Assert.True(Unsafe.IsAddressGreaterThanOrEqualTo(ref a[0], ref a[0]));
            Assert.False(Unsafe.IsAddressGreaterThanOrEqualTo(ref a[0], ref a[1]));
            Assert.True(Unsafe.IsAddressGreaterThanOrEqualTo(ref a[1], ref a[0]));
            Assert.True(Unsafe.IsAddressGreaterThanOrEqualTo(ref a[1], ref a[1]));

            // The following tests ensure that we're using unsigned comparison logic

            // SAFETY: To be audited
            unsafe
            {
                Assert.False(Unsafe.IsAddressGreaterThanOrEqualTo(ref Unsafe.AsRef<byte>((void*)(1)), ref Unsafe.AsRef<byte>((void*)(-1))));
                Assert.True(Unsafe.IsAddressGreaterThanOrEqualTo(ref Unsafe.AsRef<byte>((void*)(-1)), ref Unsafe.AsRef<byte>((void*)(1))));
                Assert.True(Unsafe.IsAddressGreaterThanOrEqualTo(ref Unsafe.AsRef<byte>((void*)(int.MinValue)), ref Unsafe.AsRef<byte>((void*)(int.MaxValue))));
                Assert.False(Unsafe.IsAddressGreaterThanOrEqualTo(ref Unsafe.AsRef<byte>((void*)(int.MaxValue)), ref Unsafe.AsRef<byte>((void*)(int.MinValue))));
                Assert.True(Unsafe.IsAddressGreaterThanOrEqualTo(ref Unsafe.AsRef<byte>(null), ref Unsafe.AsRef<byte>(null)));
            }
        }

        [Fact]
        public static void RefIsAddressLessThan()
        {
            int[] a = new int[2];

            Assert.False(Unsafe.IsAddressLessThan(ref a[0], ref a[0]));
            Assert.True(Unsafe.IsAddressLessThan(ref a[0], ref a[1]));
            Assert.False(Unsafe.IsAddressLessThan(ref a[1], ref a[0]));
            Assert.False(Unsafe.IsAddressLessThan(ref a[1], ref a[1]));

            // The following tests ensure that we're using unsigned comparison logic

            // SAFETY: To be audited
            unsafe
            {
                Assert.True(Unsafe.IsAddressLessThan(ref Unsafe.AsRef<byte>((void*)(1)), ref Unsafe.AsRef<byte>((void*)(-1))));
                Assert.False(Unsafe.IsAddressLessThan(ref Unsafe.AsRef<byte>((void*)(-1)), ref Unsafe.AsRef<byte>((void*)(1))));
                Assert.False(Unsafe.IsAddressLessThan(ref Unsafe.AsRef<byte>((void*)(int.MinValue)), ref Unsafe.AsRef<byte>((void*)(int.MaxValue))));
                Assert.True(Unsafe.IsAddressLessThan(ref Unsafe.AsRef<byte>((void*)(int.MaxValue)), ref Unsafe.AsRef<byte>((void*)(int.MinValue))));
                Assert.False(Unsafe.IsAddressLessThan(ref Unsafe.AsRef<byte>(null), ref Unsafe.AsRef<byte>(null)));
            }
        }

        [Fact]
        public static void RefIsAddressLessThanOrEqualTo()
        {
            int[] a = new int[2];

            Assert.True(Unsafe.IsAddressLessThanOrEqualTo(ref a[0], ref a[0]));
            Assert.True(Unsafe.IsAddressLessThanOrEqualTo(ref a[0], ref a[1]));
            Assert.False(Unsafe.IsAddressLessThanOrEqualTo(ref a[1], ref a[0]));
            Assert.True(Unsafe.IsAddressLessThanOrEqualTo(ref a[1], ref a[1]));

            // The following tests ensure that we're using unsigned comparison logic

            // SAFETY: To be audited
            unsafe
            {
                Assert.True(Unsafe.IsAddressLessThanOrEqualTo(ref Unsafe.AsRef<byte>((void*)(1)), ref Unsafe.AsRef<byte>((void*)(-1))));
                Assert.False(Unsafe.IsAddressLessThanOrEqualTo(ref Unsafe.AsRef<byte>((void*)(-1)), ref Unsafe.AsRef<byte>((void*)(1))));
                Assert.False(Unsafe.IsAddressLessThanOrEqualTo(ref Unsafe.AsRef<byte>((void*)(int.MinValue)), ref Unsafe.AsRef<byte>((void*)(int.MaxValue))));
                Assert.True(Unsafe.IsAddressLessThanOrEqualTo(ref Unsafe.AsRef<byte>((void*)(int.MaxValue)), ref Unsafe.AsRef<byte>((void*)(int.MinValue))));
                Assert.True(Unsafe.IsAddressLessThanOrEqualTo(ref Unsafe.AsRef<byte>(null), ref Unsafe.AsRef<byte>(null)));
            }
        }

        [Fact]
        public static void ReadUnaligned_ByRef_Int32()
        {
            byte[] unaligned = Int32Double.Unaligned(123456789, 3.42);

            int actual;
            // SAFETY: To be audited
            unsafe
            {
                actual = Unsafe.ReadUnaligned<int>(ref unaligned[1]);
            }

            Assert.Equal(123456789, actual);
        }

        [Fact]
        public static void ReadUnaligned_ByRef_Double()
        {
            byte[] unaligned = Int32Double.Unaligned(123456789, 3.42);

            double actual;
            // SAFETY: To be audited
            unsafe
            {
                actual = Unsafe.ReadUnaligned<double>(ref unaligned[9]);
            }

            Assert.Equal(3.42, actual);
        }

        [Fact]
        public static void ReadUnaligned_ByRef_Struct()
        {
            byte[] unaligned = Int32Double.Unaligned(123456789, 3.42);

            // SAFETY: To be audited
            unsafe
            {
                Int32Double actual = Unsafe.ReadUnaligned<Int32Double>(ref unaligned[1]);

                Assert.Equal(123456789, actual.Int32);
                Assert.Equal(3.42, actual.Double);
            }
        }

        [Fact]
        public static void ReadUnaligned_ByRef_StructManaged()
        {
            Int32Generic<string> s = new() { Int32 = 5, Value = "a" };

            Int32Generic<string> actual;
            // SAFETY: To be audited
            unsafe
            {
                actual = Read<Int32Generic<string>>(ref Unsafe.As<Int32Generic<string>, byte>(ref s));
            }

            Assert.Equal(5, actual.Int32);
            Assert.Equal("a", actual.Value);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static T Read<T>(ref byte b)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.ReadUnaligned<T>(ref b);
                }
            }
        }

        [Fact]
        public static void ReadUnaligned_Ptr_Int32()
        {
            byte[] unaligned = Int32Double.Unaligned(123456789, 3.42);

            fixed (byte* p = unaligned)
            {
                int actual;
                // SAFETY: To be audited
                unsafe
                {
                    actual = Unsafe.ReadUnaligned<int>(p + 1);
                }

                Assert.Equal(123456789, actual);
            }
        }

        [Fact]
        public static void ReadUnaligned_Ptr_Double()
        {
            byte[] unaligned = Int32Double.Unaligned(123456789, 3.42);

            fixed (byte* p = unaligned)
            {
                double actual;
                // SAFETY: To be audited
                unsafe
                {
                    actual = Unsafe.ReadUnaligned<double>(p + 9);
                }

                Assert.Equal(3.42, actual);
            }
        }

        [Fact]
        public static void ReadUnaligned_Ptr_Struct()
        {
            byte[] unaligned = Int32Double.Unaligned(123456789, 3.42);

            fixed (byte* p = unaligned)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Int32Double actual = Unsafe.ReadUnaligned<Int32Double>(p + 1);

                    Assert.Equal(123456789, actual.Int32);
                    Assert.Equal(3.42, actual.Double);
                }
            }
        }

        [Fact]
        public static void WriteUnaligned_ByRef_Int32()
        {
            byte[] unaligned = new byte[sizeof(Int32Double) + 1];


            int actual;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.WriteUnaligned(ref unaligned[1], 123456789);
                actual = Int32Double.Aligned(unaligned).Int32;
            }
            Assert.Equal(123456789, actual);
        }

        [Fact]
        public static void WriteUnaligned_ByRef_Double()
        {
            byte[] unaligned = new byte[sizeof(Int32Double) + 1];


            double actual;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.WriteUnaligned(ref unaligned[9], 3.42);
                actual = Int32Double.Aligned(unaligned).Double;
            }
            Assert.Equal(3.42, actual);
        }

        [Fact]
        public static void WriteUnaligned_ByRef_Struct()
        {
            byte[] unaligned = new byte[sizeof(Int32Double) + 1];

            // SAFETY: To be audited
            unsafe
            {
                Unsafe.WriteUnaligned(ref unaligned[1], new Int32Double { Int32 = 123456789, Double = 3.42 });
            }

            Int32Double actual = Int32Double.Aligned(unaligned);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(123456789, actual.Int32);
                Assert.Equal(3.42, actual.Double);
            }
        }

        [Fact]
        public static void WriteUnaligned_ByRef_StructManaged()
        {
            Int32Generic<string> actual = default;

            // SAFETY: To be audited
            unsafe
            {
                Write(ref Unsafe.As<Int32Generic<string>, byte>(ref actual), new Int32Generic<string>() { Int32 = 5, Value = "a" });
            }

            Assert.Equal(5, actual.Int32);
            Assert.Equal("a", actual.Value);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static void Write<T>(ref byte b, T value)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Unsafe.WriteUnaligned<T>(ref b, value);
                }
            }
        }

        [Fact]
        public static void WriteUnaligned_Ptr_Int32()
        {
            byte[] unaligned = new byte[sizeof(Int32Double) + 1];

            fixed (byte* p = unaligned)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Unsafe.WriteUnaligned(p + 1, 123456789);
                }
            }

            int actual;
            // SAFETY: To be audited
            unsafe
            {
                actual = Int32Double.Aligned(unaligned).Int32;
            }
            Assert.Equal(123456789, actual);
        }

        [Fact]
        public static void WriteUnaligned_Ptr_Double()
        {
            byte[] unaligned = new byte[sizeof(Int32Double) + 1];

            fixed (byte* p = unaligned)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Unsafe.WriteUnaligned(p + 9, 3.42);
                }
            }

            double actual;
            // SAFETY: To be audited
            unsafe
            {
                actual = Int32Double.Aligned(unaligned).Double;
            }
            Assert.Equal(3.42, actual);
        }

        [Fact]
        public static void WriteUnaligned_Ptr_Struct()
        {
            byte[] unaligned = new byte[sizeof(Int32Double) + 1];

            fixed (byte* p = unaligned)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Unsafe.WriteUnaligned(p + 1, new Int32Double { Int32 = 123456789, Double = 3.42 });
                }
            }

            Int32Double actual = Int32Double.Aligned(unaligned);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(123456789, actual.Int32);
                Assert.Equal(3.42, actual.Double);
            }
        }

        [Fact]
        public static void Unbox_Int32()
        {
            object box = 42;

            // SAFETY: To be audited
            unsafe
            {
                Assert.True(Unsafe.AreSame(ref Unsafe.Unbox<int>(box), ref Unsafe.Unbox<int>(box)));

                Assert.Equal(42, (int)box);
                Assert.Equal(42, Unsafe.Unbox<int>(box));

                ref int value = ref Unsafe.Unbox<int>(box);
                value = 84;
                Assert.Equal(84, (int)box);
                Assert.Equal(84, Unsafe.Unbox<int>(box));
            }

            Assert.Throws<InvalidCastException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.Unbox<Byte4>(box);
                }
            });
        }

        [Fact]
        public static void Unbox_CustomValueType()
        {
            object box = new Int32Double();

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, ((Int32Double)box).Double);
                Assert.Equal(0, ((Int32Double)box).Int32);

                ref Int32Double value = ref Unsafe.Unbox<Int32Double>(box);
                value.Double = 42;
                value.Int32 = 84;

                Assert.Equal(42, ((Int32Double)box).Double);
                Assert.Equal(84, ((Int32Double)box).Int32);
            }

            Assert.Throws<InvalidCastException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.Unbox<bool>(box);
                }
            });
        }

        [Fact]
        public static void SkipInit()
        {
            // Validate that calling with primitive types works.


            // Validates that calling on a reference type works and it is zeroed.

            string stringValue;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out sbyte sbyteValue);
                Unsafe.SkipInit(out byte byteValue);
                Unsafe.SkipInit(out short shortValue);
                Unsafe.SkipInit(out ushort ushortValue);
                Unsafe.SkipInit(out int intValue);
                Unsafe.SkipInit(out uint uintValue);
                Unsafe.SkipInit(out long longValue);
                Unsafe.SkipInit(out ulong ulongValue);
                Unsafe.SkipInit(out float floatValue);
                Unsafe.SkipInit(out double doubleValue);

                // Validate that calling on user-defined unmanaged structs works.

                Unsafe.SkipInit(out Byte4 byte4Value);
                Unsafe.SkipInit(out Byte4Short2 byte4Short2Value);
                Unsafe.SkipInit(out Byte512 byte512Value);
                Unsafe.SkipInit(out Int32Double int32DoubleValue);

                // Validates that calling on a struct works and the reference type is still zeroed.

                Unsafe.SkipInit(out StringInt32 stringInt32Value);
                Assert.Null(stringInt32Value.String);
                Unsafe.SkipInit(out stringValue);
            }
            Assert.Null(stringValue);
        }

        [Fact]
        public static void SkipInit_PreservesPrevious()
        {
            // Validate that calling on already initialized types preserves the previous value.

            sbyte sbyteValue = 1;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out sbyteValue);
            }
            Assert.Equal<sbyte>(1, sbyteValue);

            byte byteValue = 2;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out byteValue);
            }
            Assert.Equal<byte>(2, byteValue);

            short shortValue = 3;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out shortValue);
            }
            Assert.Equal<short>(3, shortValue);

            ushort ushortValue = 4;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out ushortValue);
            }
            Assert.Equal<ushort>(4, ushortValue);

            int intValue = 5;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out intValue);
            }
            Assert.Equal<int>(5, intValue);

            uint uintValue = 6;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out uintValue);
            }
            Assert.Equal<uint>(6, uintValue);

            long longValue = 7;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out longValue);
            }
            Assert.Equal<long>(7, longValue);

            ulong ulongValue = 8;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out ulongValue);
            }
            Assert.Equal<ulong>(8, ulongValue);

            float floatValue = 9;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out floatValue);
            }
            Assert.Equal<float>(9, floatValue);

            double doubleValue = 10;
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out doubleValue);
                Assert.Equal<double>(10, doubleValue);

                Byte4 byte4Value = new Byte4 { B0 = 11, B1 = 12, B2 = 13, B3 = 14 };
                Unsafe.SkipInit(out byte4Value);
                Assert.Equal<byte>(11, byte4Value.B0);
                Assert.Equal<byte>(12, byte4Value.B1);
                Assert.Equal<byte>(13, byte4Value.B2);
                Assert.Equal<byte>(14, byte4Value.B3);

                Byte4Short2 byte4Short2Value = new Byte4Short2 { B0 = 15, B1 = 16, B2 = 17, B3 = 18, S4 = 19, S6 = 20 };
                Unsafe.SkipInit(out byte4Short2Value);
                Assert.Equal<byte>(15, byte4Short2Value.B0);
                Assert.Equal<byte>(16, byte4Short2Value.B1);
                Assert.Equal<byte>(17, byte4Short2Value.B2);
                Assert.Equal<byte>(18, byte4Short2Value.B3);
                Assert.Equal<short>(19, byte4Short2Value.S4);
                Assert.Equal<short>(20, byte4Short2Value.S6);

                Int32Double int32DoubleValue = new Int32Double { Int32 = 21, Double = 22 };
                Unsafe.SkipInit(out int32DoubleValue);
                Assert.Equal<int>(21, int32DoubleValue.Int32);
                Assert.Equal<double>(22, int32DoubleValue.Double);
            }

            StringInt32 stringInt32Value = new StringInt32 { String = "23", Int32 = 24 };
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out stringInt32Value);
            }
            Assert.Equal("23", stringInt32Value.String);
            Assert.Equal<int>(24, stringInt32Value.Int32);

            string stringValue = "25";
            // SAFETY: To be audited
            unsafe
            {
                Unsafe.SkipInit(out stringValue);
            }
            Assert.Equal("25", stringValue);
        }

        [Fact]
        public static void IsNullRef_NotNull()
        {
            // Validate that calling with a primitive type works.

            int intValue = 5;
            Assert.False(Unsafe.IsNullRef<int>(ref intValue));

            // Validate that calling on user-defined unmanaged structs works.

            Int32Double int32DoubleValue = default;
            Assert.False(Unsafe.IsNullRef<Int32Double>(ref int32DoubleValue));

            // Validate that calling on reference types works.

            object objectValue = new object();
            Assert.False(Unsafe.IsNullRef<object>(ref objectValue));

            string stringValue = nameof(IsNullRef_NotNull);
            Assert.False(Unsafe.IsNullRef<string>(ref stringValue));

            // Validate on ref created from a pointer

            int* p = (int*)1;
            // SAFETY: To be audited
            unsafe
            {
                Assert.False(Unsafe.IsNullRef<int>(ref Unsafe.AsRef<int>(p)));
            }
        }

        [Fact]
        public static void IsNullRef_Null()
        {
            // Validate that calling with a primitive type works.

            // SAFETY: To be audited
            unsafe
            {
                Assert.True(Unsafe.IsNullRef<int>(ref Unsafe.AsRef<int>(null)));

                // Validate that calling on user-defined unmanaged structs works.

                Assert.True(Unsafe.IsNullRef<Int32Double>(ref Unsafe.AsRef<Int32Double>(null)));

                // Validate that calling on reference types works.

                Assert.True(Unsafe.IsNullRef<object>(ref Unsafe.AsRef<object>(null)));
                Assert.True(Unsafe.IsNullRef<string>(ref Unsafe.AsRef<string>(null)));
            }

            // Validate that calling on ref structs works.

            Assert.True(Unsafe.IsNullRef<ReadOnlySpan<char>>(ref Unsafe.NullRef<ReadOnlySpan<char>>()));
            Assert.True(Unsafe.IsNullRef<Span<string>>(ref Unsafe.NullRef<Span<string>>()));

            // Validate on ref created from a pointer

            int* p = (int*)0;
            // SAFETY: To be audited
            unsafe
            {
                Assert.True(Unsafe.IsNullRef<int>(ref Unsafe.AsRef<int>(p)));
            }
        }

        [Fact]
        public static void NullRef()
        {
            // Validate that calling with a primitive type works.

            Assert.True(Unsafe.IsNullRef<int>(ref Unsafe.NullRef<int>()));

            // Validate that calling on user-defined unmanaged structs works.

            Assert.True(Unsafe.IsNullRef<Int32Double>(ref Unsafe.NullRef<Int32Double>()));

            // Validate that calling on reference types works.

            Assert.True(Unsafe.IsNullRef<object>(ref Unsafe.NullRef<object>()));
            Assert.True(Unsafe.IsNullRef<string>(ref Unsafe.NullRef<string>()));

            // Validate that pinning results in a null pointer

            fixed (void* p = &Unsafe.NullRef<int>())
            {
                Assert.True(p == (void*)0);
            }

            // Validate that dereferencing a null ref throws a NullReferenceException

            Assert.Throws<NullReferenceException>(() => Unsafe.NullRef<int>() = 42);
            Assert.Throws<NullReferenceException>(() => Unsafe.NullRef<int>());
        }

        [Fact]
        public static void BitCast()
        {
            // Conversion between differently sized types should fail

            Assert.Throws<NotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.BitCast<int, long>(5);
                }
            });
            Assert.Throws<NotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.BitCast<long, int>(5);
                }
            });

            // Conversion to/from a class should fail

            Assert.Throws<NotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.BitCast<string, long>(string.Empty);
                }
            });
            Assert.Throws<NotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.BitCast<long, string>(42);
                }
            });
            Assert.Throws<NotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.BitCast<string, string>(string.Empty);
                }
            });

            // Conversion between nullable value types should succeed

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal((uint)42, (uint)Unsafe.BitCast<int?, uint?>(42));
                Assert.Null(Unsafe.BitCast<long?, ulong?>(null));

                // Conversion between floating-point and same sized integral should succeed

                Assert.Equal(0x8000_0000u, Unsafe.BitCast<float, uint>(-0.0f));
                Assert.Equal(float.PositiveInfinity, Unsafe.BitCast<uint, float>(0x7F80_0000u));

                // Conversion between same sized integers should succeed

                Assert.Equal(int.MinValue, Unsafe.BitCast<uint, int>(0x8000_0000u));
                Assert.Equal(0x8000_0000u, Unsafe.BitCast<int, uint>(int.MinValue));
            }

            // Conversion between same sized ref structs should succeed

            int i = 42;
            // SAFETY: To be audited
            unsafe
            {
                Span<int> span = Unsafe.BitCast<ReadOnlySpan<int>, Span<int>>(new ReadOnlySpan<int>(&i, 1));
                Assert.Equal(42, span[0]);
            }

            // Conversion from runtime SIMD type to a custom struct should succeed

            Vector4 vector4a = new Vector4(1.0f, 2.0f, 3.0f, 4.0f);
            Single4 single4a;
            // SAFETY: To be audited
            unsafe
            {
                single4a = Unsafe.BitCast<Vector4, Single4>(vector4a);
            }

            Assert.Equal(1.0f, single4a.X);
            Assert.Equal(2.0f, single4a.Y);
            Assert.Equal(3.0f, single4a.Z);
            Assert.Equal(4.0f, single4a.W);

            // Conversion from custom struct to a runtime SIMD type should succeed

            Single4 single4b = new Single4 { X = -1.0f, Y = -2.0f, Z = -3.0f, W = -4.0f };
            Vector4 vector4b;
            // SAFETY: To be audited
            unsafe
            {
                vector4b = Unsafe.BitCast<Single4, Vector4>(single4b);
            }

            Assert.Equal(-1.0f, vector4b.X);
            Assert.Equal(-2.0f, vector4b.Y);
            Assert.Equal(-3.0f, vector4b.Z);
            Assert.Equal(-4.0f, vector4b.W);

            // Runtime requires that all types be at least 1-byte, so empty to empty should succeed

            EmptyA empty1 = new EmptyA();
            // SAFETY: To be audited
            unsafe
            {
                EmptyB empty2 = Unsafe.BitCast<EmptyA, EmptyB>(empty1);

                // ..., likewise, empty to/from byte should succeed

                byte empty3 = Unsafe.BitCast<EmptyA, byte>(empty1);
                EmptyA empty4 = Unsafe.BitCast<byte, EmptyA>(1);
            }

            // ..., however, empty to/from a larger type should fail

            Assert.Throws<NotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.BitCast<int, EmptyA>(5);
                }
            });
            Assert.Throws<NotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.BitCast<EmptyA, int>(empty1);
                }
            });

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(uint.MaxValue, (long)Unsafe.BitCast<int, uint>(-1));
                Assert.Equal(uint.MaxValue, (ulong)Unsafe.BitCast<int, uint>(-1));
            }

            byte b = 255;
            sbyte sb = -1;

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(255L, (long)Unsafe.BitCast<sbyte, byte>(sb));
                Assert.Equal(-1L, (long)Unsafe.BitCast<byte, sbyte>(b));

                Assert.Equal(255L, (long)Unsafe.BitCast<short, ushort>(b));
                Assert.Equal(ushort.MaxValue, (long)Unsafe.BitCast<short, ushort>(sb));
                Assert.Equal(255L, (long)Unsafe.BitCast<ushort, short>(b));

                Assert.Equal(255L, (long)Unsafe.BitCast<int, uint>(b));
                Assert.Equal(uint.MaxValue, (long)Unsafe.BitCast<int, uint>(sb));
                Assert.Equal(255L, (long)Unsafe.BitCast<uint, int>(b));

                Assert.Equal(255UL, Unsafe.BitCast<long, ulong>(b));
                Assert.Equal(ulong.MaxValue, Unsafe.BitCast<long, ulong>(sb));
                Assert.Equal(255L, Unsafe.BitCast<ulong, long>(b));
            }

            S2 s2 = BitConverter.IsLittleEndian ? new S2(255, 0) : new S2(0, 255);
            S4 s4 = BitConverter.IsLittleEndian ? new S4(255, 0, 0, 0) : new S4(0, 0, 0, 255);
            S8 s8 = BitConverter.IsLittleEndian ? new S8(255, 0, 0, 0, 0, 0, 0, 0) : new S8(0, 0, 0, 0, 0, 0, 0, 255);

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(s2, Unsafe.BitCast<ushort, S2>(b));
                Assert.Equal(s2, Unsafe.BitCast<short, S2>(b));
                Assert.Equal(new S2(255, 255), Unsafe.BitCast<short, S2>(sb));

                Assert.Equal(s4, Unsafe.BitCast<uint, S4>(b));
                Assert.Equal(s4, Unsafe.BitCast<int, S4>(b));
                Assert.Equal(new S4(255, 255, 255, 255), Unsafe.BitCast<int, S4>(sb));

                Assert.Equal(s8, Unsafe.BitCast<ulong, S8>(b));
                Assert.Equal(s8, Unsafe.BitCast<long, S8>(b));
                Assert.Equal(new S8(255, 255, 255, 255, 255, 255, 255, 255), Unsafe.BitCast<long, S8>(sb));

                Assert.Equal((ushort)255, Unsafe.BitCast<S2, ushort>(s2));
                Assert.Equal((short)255, Unsafe.BitCast<S2, short>(s2));
                Assert.Equal(255U, Unsafe.BitCast<S4, uint>(s4));
                Assert.Equal(255, Unsafe.BitCast<S4, int>(s4));
                Assert.Equal(255UL, Unsafe.BitCast<S8, ulong>(s8));
                Assert.Equal(255L, Unsafe.BitCast<S8, long>(s8));
            }

            byte* misalignedPtr = (byte*)NativeMemory.AlignedAlloc(9, 64) + 1;
            // SAFETY: To be audited
            unsafe
            {
                new Span<byte>(misalignedPtr, 8).Clear();

                *misalignedPtr = 255;

                Assert.Equal(s2, Unsafe.BitCast<ushort, S2>(*misalignedPtr));
                Assert.Equal(s2, Unsafe.BitCast<short, S2>(*misalignedPtr));
                Assert.Equal(new S2(255, 255), Unsafe.BitCast<short, S2>(*(sbyte*)misalignedPtr));

                Assert.Equal(s4, Unsafe.BitCast<uint, S4>(*misalignedPtr));
                Assert.Equal(s4, Unsafe.BitCast<int, S4>(*misalignedPtr));
                Assert.Equal(new S4(255, 255, 255, 255), Unsafe.BitCast<int, S4>(*(sbyte*)misalignedPtr));

                Assert.Equal(s8, Unsafe.BitCast<ulong, S8>(*misalignedPtr));
                Assert.Equal(s8, Unsafe.BitCast<long, S8>(*misalignedPtr));
                Assert.Equal(new S8(255, 255, 255, 255, 255, 255, 255, 255), Unsafe.BitCast<long, S8>(*(sbyte*)misalignedPtr));

                *(S2*)misalignedPtr = s2;
                Assert.Equal((ushort)255, Unsafe.BitCast<S2, ushort>(*(S2*)misalignedPtr));
                Assert.Equal((short)255, Unsafe.BitCast<S2, short>(*(S2*)misalignedPtr));
                *(S4*)misalignedPtr = s4;
                Assert.Equal(255U, Unsafe.BitCast<S4, uint>(*(S4*)misalignedPtr));
                Assert.Equal(255, Unsafe.BitCast<S4, int>(*(S4*)misalignedPtr));
                *(S8*)misalignedPtr = s8;
                Assert.Equal(255UL, Unsafe.BitCast<S8, ulong>(*(S8*)misalignedPtr));
                Assert.Equal(255L, Unsafe.BitCast<S8, long>(*(S8*)misalignedPtr));

                Half h = Unsafe.ReadUnaligned<Half>(ref Unsafe.As<S2, byte>(ref s2));
                float s = Unsafe.ReadUnaligned<float>(ref Unsafe.As<S4, byte>(ref s4));
                double d = Unsafe.ReadUnaligned<double>(ref Unsafe.As<S8, byte>(ref s8));

                Assert.Equal(h, Unsafe.BitCast<S2, Half>(s2));
                Assert.Equal(s, Unsafe.BitCast<S4, float>(s4));
                Assert.Equal(d, Unsafe.BitCast<S8, double>(s8));

                *(S2*)misalignedPtr = s2;
                Assert.Equal(h, Unsafe.BitCast<S2, Half>(*(S2*)misalignedPtr));
                *(S4*)misalignedPtr = s4;
                Assert.Equal(s, Unsafe.BitCast<S4, float>(*(S4*)misalignedPtr));
                *(S8*)misalignedPtr = s8;
                Assert.Equal(d, Unsafe.BitCast<S8, double>(*(S8*)misalignedPtr));
            }

            NativeMemory.AlignedFree(misalignedPtr - 1);
        }
    }

    [StructLayout(LayoutKind.Sequential)] public record struct S2(byte a, byte b);
    [StructLayout(LayoutKind.Sequential)] public record struct S4(byte a, byte b, byte c, byte d);
    [StructLayout(LayoutKind.Sequential)] public record struct S8(byte a, byte b, byte c, byte d, byte e, byte f, byte g, byte h);

    [StructLayout(LayoutKind.Explicit)]
    public struct Byte4
    {
        [FieldOffset(0)]
        public unsafe byte B0;
        [FieldOffset(1)]
        public unsafe byte B1;
        [FieldOffset(2)]
        public unsafe byte B2;
        [FieldOffset(3)]
        public unsafe byte B3;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct Byte4Short2
    {
        [FieldOffset(0)]
        public unsafe byte B0;
        [FieldOffset(1)]
        public unsafe byte B1;
        [FieldOffset(2)]
        public unsafe byte B2;
        [FieldOffset(3)]
        public unsafe byte B3;
        [FieldOffset(4)]
        public unsafe short S4;
        [FieldOffset(6)]
        public unsafe short S6;
    }

    public struct Byte512
    {
        public fixed byte Bytes[512];
    }

    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public struct Int32Double
    {
        [FieldOffset(0)]
        public unsafe int Int32;
        [FieldOffset(8)]
        public unsafe double Double;

        public static byte[] Unaligned(int i, double d)
        {
            Int32Double aligned;
            // SAFETY: To be audited
            unsafe
            {
                aligned = new Int32Double { Int32 = i, Double = d };
            }
            var unaligned = new byte[sizeof(Int32Double) + 1];

            fixed (byte* p = unaligned)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Buffer.MemoryCopy(&aligned, p + 1, sizeof(Int32Double), sizeof(Int32Double));
                }
            }

            return unaligned;
        }

        public static Int32Double Aligned(byte[] unaligned)
        {
            var aligned = new Int32Double();

            fixed (byte* p = unaligned)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Buffer.MemoryCopy(p + 1, &aligned, sizeof(Int32Double), sizeof(Int32Double));
                }
            }

            return aligned;
        }
    }

    public struct StringInt32
    {
        public string String;
        public int Int32;
    }

    public struct Int32Generic<T>
    {
        public int Int32;
        public T Value;
    }

    public struct Single4
    {
        public float X;
        public float Y;
        public float Z;
        public float W;
    }

    public struct EmptyA
    {
    }

    public struct EmptyB
    {
    }
}
