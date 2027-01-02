// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Runtime.InteropServices.Tests.Common;
using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public class StructureToPtrTests
    {
        [Fact]
        public void StructureToPtr_ByValBoolArray_Success()
        {
            var structure1 = new StructWithBoolArray()
            {
                array = new bool[] { true, true, true, true }
            };

            int size = Marshal.SizeOf(structure1);
            IntPtr memory = Marshal.AllocHGlobal(size + sizeof(int));
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.WriteInt32(memory, size, 0xFF);
                    Marshal.StructureToPtr(structure1, memory, false);
                    Marshal.StructureToPtr(structure1, memory, true);
                    Assert.Equal(0xFF, Marshal.ReadInt32(memory, size));
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(memory);
                }
            }
        }

        [Fact]
        public void StructureToPtr_ByValArrayInStruct_Success()
        {
            var structure = new StructWithByValArray()
            {
                array = new StructWithIntField[]
                {
                    new StructWithIntField { value = 1 },
                    new StructWithIntField { value = 2 },
                    new StructWithIntField { value = 3 },
                    new StructWithIntField { value = 4 },
                    new StructWithIntField { value = 5 }
                }
            };
            int size = Marshal.SizeOf(structure);
            IntPtr memory = Marshal.AllocHGlobal(size);
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(structure, memory, false);
                    Marshal.StructureToPtr(structure, memory, true);
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(memory);
                }
            }
        }

        [Fact]
        public void StructureToPtr_OverflowByValArrayInStruct_Success()
        {
            var structure = new StructWithByValArray()
            {
                array = new StructWithIntField[]
                {
                    new StructWithIntField { value = 1 },
                    new StructWithIntField { value = 2 },
                    new StructWithIntField { value = 3 },
                    new StructWithIntField { value = 4 },
                    new StructWithIntField { value = 5 },
                    new StructWithIntField { value = 6 }
                }
            };

            int size = Marshal.SizeOf(structure);
            IntPtr memory = Marshal.AllocHGlobal(size);
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(structure, memory, false);
                    Marshal.StructureToPtr(structure, memory, true);
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(memory);
                }
            }
        }

        [Fact]
        public void StructureToPtr_ByValDateArray_Success()
        {
            var structure = new StructWithDateArray()
            {
                array = new DateTime[]
                {
                    DateTime.Now, DateTime.Now , DateTime.Now, DateTime.Now, DateTime.Now, DateTime.Now , DateTime.Now, DateTime.Now
                }
            };

            int size = Marshal.SizeOf(structure);
            IntPtr memory = Marshal.AllocHGlobal(size);
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(structure, memory, false);
                    Marshal.StructureToPtr(structure, memory, true);
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.DestroyStructure(memory, structure.GetType());
                    Marshal.FreeHGlobal(memory);
                }
            }
        }

        [Fact]
        public void StructureToPtr_NullPtr_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("ptr", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr((object)new SomeTestStruct_Auto(), IntPtr.Zero, fDeleteOld: true);
                }
            });
            AssertExtensions.Throws<ArgumentNullException>("ptr", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(new SomeTestStruct_Auto(), IntPtr.Zero, fDeleteOld: true);
                }
            });
        }

        [Fact]
        public void StructureToPtr_NullStructure_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("structure", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(null, (IntPtr)1, fDeleteOld: true);
                }
            });
            AssertExtensions.Throws<ArgumentNullException>("structure", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr<object>(null, (IntPtr)1, fDeleteOld: true);
                }
            });
        }

        public static IEnumerable<object[]> StructureToPtr_GenericClass_TestData()
        {
            yield return new object[] { new GenericClass<string>() };
            yield return new object[] { new GenericStruct<string>() };
        }

        [Theory]
        [MemberData(nameof(StructureToPtr_GenericClass_TestData))]
        public void StructureToPtr_GenericObject_ThrowsArgumentException(object o)
        {
            AssertExtensions.Throws<ArgumentException>("structure", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(o, (IntPtr)1, fDeleteOld: true);
                }
            });
            AssertExtensions.Throws<ArgumentException>("structure", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr<object>(o, (IntPtr)1, fDeleteOld: true);
                }
            });
        }

        public static IEnumerable<object[]> StructureToPtr_NonBlittableObject_TestData()
        {
            yield return new object[] { new NonGenericClass() };
            yield return new object[] { "string" };
        }

        [Theory]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/75666", typeof(PlatformDetection), nameof(PlatformDetection.IsNativeAot))]
        [MemberData(nameof(StructureToPtr_NonBlittableObject_TestData))]
        public void StructureToPtr_NonBlittable_ThrowsArgumentException(object o)
        {
            AssertExtensions.Throws<ArgumentException>("structure", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(o, (IntPtr)1, fDeleteOld: true);
                }
            });
            AssertExtensions.Throws<ArgumentException>("structure", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr<object>(o, (IntPtr)1, fDeleteOld: true);
                }
            });
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/75666", typeof(PlatformDetection), nameof(PlatformDetection.IsNativeAot))]
        public void StructureToPtr_AutoLayout_ThrowsArgumentException()
        {
            var someTs_Auto = new SomeTestStruct_Auto();
            AssertExtensions.Throws<ArgumentException>("structure", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr((object)someTs_Auto, (IntPtr)1, fDeleteOld: true);
                }
            });
            AssertExtensions.Throws<ArgumentException>("structure", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(someTs_Auto, (IntPtr)1, fDeleteOld: true);
                }
            });
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/75666", typeof(PlatformDetection), nameof(PlatformDetection.IsNativeAot))]
        public void StructureToPtr_InvalidLengthByValArrayInStruct_ThrowsArgumentException()
        {
            var structure = new StructWithByValArray
            {
                array = new StructWithIntField[]
                {
                    new StructWithIntField { value = 1 },
                    new StructWithIntField { value = 2 },
                    new StructWithIntField { value = 3 },
                    new StructWithIntField { value = 4 }
                }
            };
            int size = Marshal.SizeOf(structure);
            IntPtr memory = Marshal.AllocHGlobal(size);
            try
            {
                Assert.Throws<ArgumentException>(() =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.StructureToPtr(structure, memory, false);
                    }
                });
                Assert.Throws<ArgumentException>(() =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.StructureToPtr(structure, memory, true);
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(memory);
                }
            }
        }

        [Fact]
        public void StructureToPtr_StructWithBlittableFixedBuffer_In_NonBlittable_Success()
        {
            var str = default(NonBlittableContainingBuffer);

            // Assign values to the bytes.
            byte* ptr = (byte*)&str.bufferStruct;
            for (int i = 0; i < sizeof(HasFixedBuffer); i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    ptr[i] = (byte)(0x11 * (i + 1));
                }
            }

            HasFixedBuffer* original = (HasFixedBuffer*)ptr;

            // Marshal the parent struct.
            var parentStructIntPtr = Marshal.AllocHGlobal(Marshal.SizeOf<NonBlittableContainingBuffer>());
            // SAFETY: To be audited
            unsafe
            {
                Marshal.StructureToPtr(str, parentStructIntPtr, false);
            }
            try
            {
                HasFixedBuffer* bufferStructPtr = (HasFixedBuffer*)parentStructIntPtr.ToPointer();
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(original->buffer[0], bufferStructPtr->buffer[0]);
                    Assert.Equal(original->buffer[1], bufferStructPtr->buffer[1]);
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.DestroyStructure<NonBlittableContainingBuffer>(parentStructIntPtr);
                    Marshal.FreeHGlobal(parentStructIntPtr);
                }
            }
        }

        [Fact]
        public void StructureToPtr_NonBlittableStruct_WithBlittableFixedBuffer_Success()
        {
            NonBlittableWithBlittableBuffer x = new NonBlittableWithBlittableBuffer();
            // SAFETY: To be audited
            unsafe
            {
                x.f[0] = 1;
                x.f[1] = 2;
                x.f[2] = 3;
            }
            x.s = null;

            int size = Marshal.SizeOf(typeof(NonBlittableWithBlittableBuffer));
            byte* p = stackalloc byte[size];
            // SAFETY: To be audited
            unsafe
            {
                Marshal.StructureToPtr(x, (IntPtr)p, false);
                NonBlittableWithBlittableBuffer y = Marshal.PtrToStructure<NonBlittableWithBlittableBuffer>((IntPtr)p);

                Assert.Equal(x.f[0], y.f[0]);
                Assert.Equal(x.f[1], y.f[1]);
                Assert.Equal(x.f[2], y.f[2]);
            }
        }

        [Fact]
        public void StructureToPtr_OpaqueStruct_In_NonBlittableStructure_Success()
        {
            NonBlittableWithOpaque x = new NonBlittableWithOpaque();
            byte* opaqueData = (byte*)&x.opaque;
            // SAFETY: To be audited
            unsafe
            {
                *opaqueData = 1;
            }

            int size = Marshal.SizeOf(typeof(NonBlittableWithOpaque));
            byte* p = stackalloc byte[size];
            NonBlittableWithOpaque y;
            // SAFETY: To be audited
            unsafe
            {
                Marshal.StructureToPtr(x, (IntPtr)p, false);
                y = Marshal.PtrToStructure<NonBlittableWithOpaque>((IntPtr)p);
            }

            byte* marshaledOpaqueData = (byte*)&y.opaque;

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(*opaqueData, *marshaledOpaqueData);
            }
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/73008", TestPlatforms.iOS | TestPlatforms.tvOS)]
        public void StructureToPtr_Flat_And_Nested_NonBlittableStructure_Success()
        {
            MarshalAndDestroy(new NonBlittableStruct_Flat
            {
                del = null,
                b = 0x55,
            });

            MarshalAndDestroy(new NonBlittableStruct_Nested
            {
                s = { del = null },
                b = 0x55,
            });

            static void MarshalAndDestroy<T>(T value) where T : struct
            {
                int sizeof_T = Marshal.SizeOf<T>();
                void* ptr = stackalloc byte[sizeof_T];
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(value, (IntPtr)ptr, false);
                    Marshal.DestroyStructure<T>((IntPtr)ptr);
                }
            }
        }

        public struct StructWithIntField
        {
            public int value;
        }

        public struct StructWithByValArray
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 5)]
            public StructWithIntField[] array;
        }

        public struct StructWithBoolArray
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)]
            public bool[] array;
        }

        public struct StructWithDateArray
        {
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 2)]
            public DateTime[] array;
        }

        [StructLayout(LayoutKind.Auto)]
        public struct SomeTestStruct_Auto
        {
            public int i;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HasFixedBuffer
        {
            public short member;
            public fixed byte buffer[2];
            public short member2;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct NonBlittableContainingBuffer
        {
            public HasFixedBuffer bufferStruct;
            public string str;
            public IntPtr intPtr;
        }

        struct NonBlittableWithBlittableBuffer
        {
            public fixed int f[100];
            public string s;
        }

        [StructLayout(LayoutKind.Explicit, Size = 1)]
        public struct OpaqueStruct
        {

        }

        public struct NonBlittableWithOpaque
        {
            public OpaqueStruct opaque;
            public string str;
        }

        public struct NonBlittableStruct_Flat
        {
            public Delegate del;
            public byte b;
        }

        public struct NonBlittableStruct_Nested
        {
            public struct InnerStruct
            {
                public Delegate del;
            }

            public InnerStruct s;
            public byte b;
        }
    }
}
