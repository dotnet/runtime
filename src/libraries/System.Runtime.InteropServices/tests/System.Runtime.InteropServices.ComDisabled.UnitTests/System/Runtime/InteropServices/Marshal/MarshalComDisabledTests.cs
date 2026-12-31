// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    [PlatformSpecific(TestPlatforms.Windows)]
    public partial class MarshalComDisabledTests
    {
        [Fact]
        public void GetTypeFromCLSID_ThrowsNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() => Marshal.GetTypeFromCLSID(Guid.Empty));
        }

        [Fact]
        public void CreateAggregatedObject_ThrowsNotSupportedException()
        {
            object value = new object();
            Assert.Throws<PlatformNotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.CreateAggregatedObject(IntPtr.Zero, value);
                }
            });
        }

        [Fact]
        public void CreateAggregatedObject_T_ThrowsNotSupportedException()
        {
            object value = new object();
            Assert.Throws<PlatformNotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.CreateAggregatedObject<object>(IntPtr.Zero, value);
                }
            });
        }


        [Fact]
        public void ReleaseComObject_ThrowsNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() => Marshal.ReleaseComObject(new object()));
        }
        
        [Fact]
        public void FinalReleaseComObject_ThrowsNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() => Marshal.FinalReleaseComObject(new object()));
        }        

        [Fact]
        public void GetComObjectData_ThrowsNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() => Marshal.GetComObjectData("key", "value"));
        }        

        [Fact]
        public void SetComObjectData_ThrowsNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() => Marshal.SetComObjectData(new object(), "key", "value"));
        }        

        [Fact]
        public void CreateWrapperOfType_ThrowsNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() => Marshal.CreateWrapperOfType(new object(), typeof(object)));
        }        

        [Fact]
        public void CreateWrapperOfType_T_TWrapper_ThrowsNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() => Marshal.CreateWrapperOfType<object, object>(new object()));
        }        

        [Fact]
        public void GetNativeVariantForObject_ThrowsNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject(99, IntPtr.Zero);
                }
            });
        }

        [Fact]
        public void GetNativeVariantForObject_T_ThrowsNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.GetNativeVariantForObject<double>(99, IntPtr.Zero);
                }
            });
        }

        public struct NativeVariant{}

        [Fact]
        public void GetObjectForNativeVariant_ThrowsNotSupportedException()
        {
            NativeVariant variant = new NativeVariant();
            IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf<NativeVariant>());
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(variant, ptr, fDeleteOld: false);
                }
                Assert.Throws<PlatformNotSupportedException>(() =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return Marshal.GetObjectForNativeVariant(ptr);
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.DestroyStructure<NativeVariant>(ptr);
                    Marshal.FreeHGlobal(ptr);
                }
            }
        }        

        public struct NativeVariant_T{}

        [Fact]
        public void GetObjectForNativeVariant_T_ThrowsNotSupportedException()
        {
            NativeVariant_T variant = new NativeVariant_T();
            IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf<NativeVariant_T>());
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(variant, ptr, fDeleteOld: false);
                }
                Assert.Throws<PlatformNotSupportedException>(() =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return Marshal.GetObjectForNativeVariant<NativeVariant_T>(ptr);
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.DestroyStructure<NativeVariant_T>(ptr);
                    Marshal.FreeHGlobal(ptr);
                }
            }
        }        

        [Fact]
        public void GetObjectsForNativeVariants_ThrowsNotSupportedException()
        {
            IntPtr ptr = Marshal.AllocHGlobal(2 * Marshal.SizeOf<NativeVariant>());
            try
            {
                Assert.Throws<PlatformNotSupportedException>(() =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return Marshal.GetObjectsForNativeVariants(ptr, 2);
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
        }        

        [Fact]
        public void GetObjectsForNativeVariants_T_ThrowsNotSupportedException()
        {
            IntPtr ptr = Marshal.AllocHGlobal(2 * Marshal.SizeOf<NativeVariant_T>());
            try
            {
                Assert.Throws<PlatformNotSupportedException>(() =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return Marshal.GetObjectsForNativeVariants<sbyte>(ptr, 2);
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.FreeHGlobal(ptr);
                }
            }
        }        

        [Fact]
        public void BindToMoniker_ThrowsNotSupportedException()
        {            
#pragma warning disable IL2026 // With COM disabled, this always throws so it's safe
            Assert.Throws<PlatformNotSupportedException>(() => Marshal.BindToMoniker("test"));
#pragma warning restore IL2026
        }        

        [Fact]
        public void GetIUnknownForObject_ThrowsNotSupportedException()
        {
            Assert.ThrowsAny<NotSupportedException>(() => Marshal.GetIUnknownForObject(new object()));
        }        

        [Fact]
        public void GetIDispatchForObject_ThrowsNotSupportedException()
        {
            Assert.ThrowsAny<NotSupportedException>(() => Marshal.GetIDispatchForObject(new object()));
        }        

        public struct StructForIUnknown{}

        [Fact]
        public void GetObjectForIUnknown_ThrowsNotSupportedException()
        {
            StructForIUnknown test = new StructForIUnknown();
            IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf<StructForIUnknown>());
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.StructureToPtr(test, ptr, fDeleteOld: false);
                }
                Assert.ThrowsAny<NotSupportedException>(() =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return Marshal.GetObjectForIUnknown(ptr);
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.DestroyStructure<StructForIUnknown>(ptr);
                    Marshal.FreeHGlobal(ptr);
                }
            }
        }        
    }
}
