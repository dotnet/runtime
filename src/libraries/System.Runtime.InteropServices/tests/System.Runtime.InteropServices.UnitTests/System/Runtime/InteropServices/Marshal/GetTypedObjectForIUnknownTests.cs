// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices.Tests.Common;
using Xunit;

namespace System.Runtime.InteropServices.Tests
{
    public partial class GetTypedObjectForIUnknownTests
    {
        public static IEnumerable<object> GetTypedObjectForIUnknown_RoundtrippableType_TestData()
        {
            yield return new object();
            yield return 10;
            yield return "string";

            yield return new NonGenericClass();
            yield return new NonGenericStruct();
            yield return Int32Enum.Value1;

            MethodInfo method = typeof(GetTypedObjectForIUnknownTests).GetMethod(nameof(NonGenericMethod), BindingFlags.NonPublic | BindingFlags.Static);
            Delegate d = method.CreateDelegate(typeof(NonGenericDelegate));
            yield return d;
        }

        public static IEnumerable<object[]> GetTypedObjectForIUnknown_TestData()
        {
            foreach (object o in GetTypedObjectForIUnknown_RoundtrippableType_TestData())
            {
                yield return new object[] { o, o.GetType() };
                yield return new object[] { o, typeof(GenericClass<>).GetTypeInfo().GenericTypeParameters[0] };
                yield return new object[] { o, typeof(int).MakeByRefType() };

                Type baseType = o.GetType().BaseType;
                while (baseType != null)
                {
                    yield return new object[] { o, baseType };
                    baseType = baseType.BaseType;
                }
            }

            yield return new object[] { new ClassWithInterface(), typeof(INonGenericInterface) };
            yield return new object[] { new StructWithInterface(), typeof(INonGenericInterface) };

            yield return new object[] { new GenericClass<string>(), typeof(object) };
            yield return new object[] { new Dictionary<string, int>(), typeof(object) };
            yield return new object[] { new GenericStruct<string>(), typeof(object) };
            yield return new object[] { new GenericStruct<string>(), typeof(ValueType) };

            yield return new object[] { new int[] { 10 }, typeof(object) };
            yield return new object[] { new int[] { 10 }, typeof(Array) };

            yield return new object[] { new int[][] { new int[] { 10 } }, typeof(object) };
            yield return new object[] { new int[][] { new int[] { 10 } }, typeof(Array) };

            yield return new object[] { new int[,] { { 10 } }, typeof(object) };
            yield return new object[] { new int[,] { { 10 } }, typeof(Array) };

            yield return new object[] { new KeyValuePair<string, int>("key", 10), typeof(object) };
            yield return new object[] { new KeyValuePair<string, int>("key", 10), typeof(ValueType) };
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        [MemberData(nameof(GetTypedObjectForIUnknown_TestData))]
        public void GetTypedObjectForIUnknown_ValidPointer_ReturnsExpected(object o, Type type)
        {
            IntPtr ptr = Marshal.GetIUnknownForObject(o);
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(o, Marshal.GetTypedObjectForIUnknown(ptr, type));
                }
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Release(ptr);
                }
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public void GetTypedObjectForIUnknown_Unix_ThrowsPlatformNotSupportedException()
        {
            Assert.Throws<PlatformNotSupportedException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.GetTypedObjectForIUnknown(IntPtr.Zero, typeof(int));
                }
            });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void GetTypedObjectForIUnknown_ZeroUnknown_ThrowsArgumentNullException()
        {
            AssertExtensions.Throws<ArgumentNullException>("pUnk", () =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Marshal.GetTypedObjectForIUnknown(IntPtr.Zero, typeof(int));
                }
            });
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        public void GetTypedObjectForIUnknown_NullType_ThrowsArgumentNullException()
        {
            IntPtr iUnknown = Marshal.GetIUnknownForObject(new object());
            try
            {
                AssertExtensions.Throws<ArgumentNullException>("t", () =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return Marshal.GetTypedObjectForIUnknown(iUnknown, null);
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Release(iUnknown);
                }
            }
        }

        public static IEnumerable<object[]> GetTypedObjectForIUnknown_Invalid_TestData()
        {
            yield return new object[] { typeof(GenericClass<string>) };
            yield return new object[] { typeof(GenericStruct<string>) };
            yield return new object[] { typeof(IGenericInterface<string>) };

            yield return new object[] { typeof(GenericClass<>) };

            AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Assembly"), AssemblyBuilderAccess.Run);
            ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule("Module");
            TypeBuilder typeBuilder = moduleBuilder.DefineType("Type");
            yield return new object[] { typeBuilder };
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        [MemberData(nameof(GetTypedObjectForIUnknown_Invalid_TestData))]
        public void GetTypedObjectForIUnknown_InvalidType_ThrowsArgumentException(Type type)
        {
            IntPtr ptr = Marshal.GetIUnknownForObject(new object());
            try
            {
                AssertExtensions.Throws<ArgumentException>("t", () =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return Marshal.GetTypedObjectForIUnknown(ptr, type);
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Release(ptr);
                }
            }
        }

        public static IEnumerable<object[]> GetTypedObjectForIUnknownType_UncastableObject_TestData()
        {
            yield return new object[] { new object(), typeof(AbstractClass) };
            yield return new object[] { new object(), typeof(NonGenericClass) };
            yield return new object[] { new object(), typeof(NonGenericStruct) };
            yield return new object[] { new object(), typeof(NonGenericStruct) };
            yield return new object[] { new object(), typeof(INonGenericInterface) };

            yield return new object[] { new NonGenericClass(), typeof(IFormattable) };
            yield return new object[] { new ClassWithInterface(), typeof(IFormattable) };

            yield return new object[] { new object(), typeof(int).MakePointerType() };

            AssemblyBuilder assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Assembly"), AssemblyBuilderAccess.RunAndCollect);
            ModuleBuilder moduleBuilder = assemblyBuilder.DefineDynamicModule("Module");
            TypeBuilder typeBuilder = moduleBuilder.DefineType("Type");
            Type collectibleType = typeBuilder.CreateType();
            yield return new object[] { new object(), collectibleType };
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        [MemberData(nameof(GetTypedObjectForIUnknownType_UncastableObject_TestData))]
        public void GetTypedObjectForIUnknown_UncastableObject_ThrowsInvalidCastException(object o, Type type)
        {
            IntPtr ptr = Marshal.GetIUnknownForObject(o);
            try
            {
                Assert.Throws<InvalidCastException>(() =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return Marshal.GetTypedObjectForIUnknown(ptr, type);
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Release(ptr);
                }
            }
        }

        public static IEnumerable<object[]> GetTypedObjectForIUnknown_ArrayObjects_TestData()
        {
            yield return new object[] { new int[] { 10 } };
            yield return new object[] { new int[][] { new int[] { 10 } } };
            yield return new object[] { new int[,] { { 10 } } };
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsBuiltInComEnabled))]
        [MemberData(nameof(GetTypedObjectForIUnknown_ArrayObjects_TestData))]
        public void GetTypedObjectForIUnknown_ArrayType_ThrowsBadImageFormatException(object o)
        {
            IntPtr ptr = Marshal.GetIUnknownForObject(o);
            try
            {
                Assert.Throws<BadImageFormatException>(() =>
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return Marshal.GetTypedObjectForIUnknown(ptr, o.GetType());
                    }
                });
            }
            finally
            {
                // SAFETY: To be audited
                unsafe
                {
                    Marshal.Release(ptr);
                }
            }
        }

        public class ClassWithInterface : INonGenericInterface { }
        public struct StructWithInterface : INonGenericInterface { }

        private static void NonGenericMethod(int i) { }
        public delegate void NonGenericDelegate(int i);

        public enum Int32Enum : int { Value1, Value2 }
    }
}
