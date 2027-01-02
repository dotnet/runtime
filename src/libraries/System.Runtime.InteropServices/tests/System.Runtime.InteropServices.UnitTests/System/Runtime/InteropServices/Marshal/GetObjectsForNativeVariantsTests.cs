// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public class GetObjectsForNativeVariantsTests
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Record
        {
            private IntPtr _record;
            private IntPtr _recordInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct UnionTypes
        {
            [FieldOffset(0)] internal unsafe SByte _i1;
            [FieldOffset(0)] internal unsafe Int16 _i2;
            [FieldOffset(0)] internal unsafe Int32 _i4;
            [FieldOffset(0)] internal unsafe Int64 _i8;
            [FieldOffset(0)] internal unsafe Byte _ui1;
            [FieldOffset(0)] internal unsafe UInt16 _ui2;
            [FieldOffset(0)] internal unsafe UInt32 _ui4;
            [FieldOffset(0)] internal unsafe UInt64 _ui8;
            [FieldOffset(0)] internal unsafe Int32 _int;
            [FieldOffset(0)] internal unsafe UInt32 _uint;
            [FieldOffset(0)] internal unsafe Single _r4;
            [FieldOffset(0)] internal unsafe Double _r8;
            [FieldOffset(0)] internal unsafe Int64 _cy;
            [FieldOffset(0)] internal unsafe double _date;
            [FieldOffset(0)] internal unsafe IntPtr _bstr;
            [FieldOffset(0)] internal unsafe IntPtr _unknown;
            [FieldOffset(0)] internal unsafe IntPtr _dispatch;
            [FieldOffset(0)] internal unsafe IntPtr _pvarVal;
            [FieldOffset(0)] internal unsafe IntPtr _byref;
            [FieldOffset(0)] internal unsafe Record _record;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct TypeUnion
        {
            public ushort vt;
            public ushort wReserved1;
            public ushort wReserved2;
            public ushort wReserved3;
            public UnionTypes _unionTypes;
        }

        [StructLayout(LayoutKind.Explicit)]
        internal struct Variant
        {
            [FieldOffset(0)] public unsafe TypeUnion m_Variant;
            [FieldOffset(0)] public unsafe decimal m_decimal;
        }
#pragma warning disable 618
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void SByteType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                sbyte[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<sbyte>(99, pNative);
                    Marshal.GetNativeVariantForObject<sbyte>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<sbyte>(pNative, 2);
                }
                Assert.Equal(99, actual[0]);
                Assert.Equal(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void ByteType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                byte[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<byte>(99, pNative);
                    Marshal.GetNativeVariantForObject<byte>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<byte>(pNative, 2);
                }
                Assert.Equal(99, actual[0]);
                Assert.Equal(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void DoubleType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                double[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<double>(99, pNative);
                    Marshal.GetNativeVariantForObject<double>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<double>(pNative, 2);
                }
                Assert.Equal(99, actual[0]);
                Assert.Equal(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void ShortType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                short[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<short>(99, pNative);
                    Marshal.GetNativeVariantForObject<short>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<short>(pNative, 2);
                }
                Assert.Equal(99, actual[0]);
                Assert.Equal(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void UshortType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                ushort[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<ushort>(99, pNative);
                    Marshal.GetNativeVariantForObject<ushort>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<ushort>(pNative, 2);
                }
                Assert.Equal(99, actual[0]);
                Assert.Equal(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void IntType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                int[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<int>(99, pNative);
                    Marshal.GetNativeVariantForObject<int>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<int>(pNative, 2);
                }
                Assert.Equal(99, actual[0]);
                Assert.Equal(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void UIntType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                uint[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<uint>(99, pNative);
                    Marshal.GetNativeVariantForObject<uint>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<uint>(pNative, 2);
                }
                Assert.Equal<uint>(99, actual[0]);
                Assert.Equal<uint>(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void LongType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                long[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<long>(99, pNative);
                    Marshal.GetNativeVariantForObject<long>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<long>(pNative, 2);
                }
                Assert.Equal(99, actual[0]);
                Assert.Equal(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void ULongType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                ulong[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<ulong>(99, pNative);
                    Marshal.GetNativeVariantForObject<ulong>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<ulong>(pNative, 2);
                }
                Assert.Equal<ulong>(99, actual[0]);
                Assert.Equal<ulong>(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void FloatType()
        {
            Variant v = new Variant();

            IntPtr pNative = Marshal.AllocHGlobal(2 * Marshal.SizeOf(v));
            try
            {
                float[] actual;
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<float>(99, pNative);
                    Marshal.GetNativeVariantForObject<float>(100, pNative + Marshal.SizeOf(v));
                    actual = Marshal.GetObjectsForNativeVariants<float>(pNative, 2);
                }
                Assert.Equal(99, actual[0]);
                Assert.Equal(100, actual[1]);
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(pNative);
                }
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public static void GetObjectsForNativeVariants_Unix_ThrowsPlatformNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.GetObjectsForNativeVariants(IntPtr.Zero, 10);
                }
            });
            Assert.Throws<PlatformNotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.GetObjectsForNativeVariants<int>(IntPtr.Zero, 10);
                }
            });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public static void GetObjectsForNativeVariants_ZeroPointer_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("aSrcNativeVariant", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.GetObjectsForNativeVariants(IntPtr.Zero, 10);
                }
            });
            AssertExtensions.Throws<ArgumentNullException>("aSrcNativeVariant", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.GetObjectsForNativeVariants<int>(IntPtr.Zero, 10);
                }
            });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public static void GetObjectsForNativeVariants_NegativeCount_ThrowsArgumentOutOfRangeException()
        {
            AssertExtensions.Throws<ArgumentOutOfRangeException>("cVars", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.GetObjectsForNativeVariants((IntPtr)1, -1);
                }
            });
            AssertExtensions.Throws<ArgumentOutOfRangeException>("cVars", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.GetObjectsForNativeVariants<int>((IntPtr)1, -1);
                }
            });
        }
#pragma warning restore 618
    }
}
