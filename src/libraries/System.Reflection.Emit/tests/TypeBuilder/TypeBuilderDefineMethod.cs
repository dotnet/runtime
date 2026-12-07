// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Xunit;

namespace System.Reflection.Emit.Tests
{
    public class TypeBuilderDefineMethodTests
    {
        // A modifier is its tag and a one-byte token (see AssertModifiers); a modified Int32 here has one required and
        // one optional modifier, then I4.
        private const int ModifierSize = 2;
        private const int ModifiedInt32Size = 2 * ModifierSize + 1;

        public static IEnumerable<object[]> TestData()
        {
            yield return new object[] { "Name", MethodAttributes.Abstract, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Assembly, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.CheckAccessOnOverride, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.FamANDAssem, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Family, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.FamORAssem, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Final, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.HasSecurity, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.HideBySig, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.MemberAccessMask, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.NewSlot, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.PinvokeImpl, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Private, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.PrivateScope, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Public, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.RequireSecObject, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.ReuseSlot, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.RTSpecialName, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.SpecialName, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Static, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.UnmanagedExport, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Virtual, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.VtableLayoutMask, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Abstract | MethodAttributes.Public | MethodAttributes.NewSlot | MethodAttributes.Virtual, CallingConventions.Standard, null, null };
            yield return new object[] { "A!?123C\"", MethodAttributes.Final | MethodAttributes.Private | MethodAttributes.SpecialName | MethodAttributes.Static, CallingConventions.Standard, null, null };

            // Static
            yield return new object[] { "`Name", MethodAttributes.Static, CallingConventions.Any, null, null };
            yield return new object[] { "Name", MethodAttributes.Static, CallingConventions.ExplicitThis, null, null };
            yield return new object[] { "Name", MethodAttributes.Static, CallingConventions.HasThis, null, null };
            yield return new object[] { "Name", MethodAttributes.Static, CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Static, CallingConventions.VarArgs, null, null };
            yield return new object[] { "Name", MethodAttributes.Static, CallingConventions.Any | CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Static, CallingConventions.Any | CallingConventions.VarArgs, null, null };
            yield return new object[] { "Name", MethodAttributes.Static, CallingConventions.HasThis | CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Static, CallingConventions.HasThis | CallingConventions.ExplicitThis, null, null };
            yield return new object[] { "\uD800\uDC00", MethodAttributes.Static, (CallingConventions)(-1), null, null };

            // Instance
            yield return new object[] { "Name", MethodAttributes.Public, CallingConventions.Any, null, null };
            yield return new object[] { "Name", MethodAttributes.Public, CallingConventions.ExplicitThis, null, null };
            yield return new object[] { "Na.me", MethodAttributes.Public, CallingConventions.HasThis, null, null };
            yield return new object[] { "Name", MethodAttributes.Public, CallingConventions.Standard, null, null };
            yield return new object[] { "Na{m}e", MethodAttributes.Public, CallingConventions.VarArgs, null, null };
            yield return new object[] { "Na*me", MethodAttributes.Public, CallingConventions.Any | CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Public, CallingConventions.Any | CallingConventions.VarArgs, null, null };
            yield return new object[] { "Name$", MethodAttributes.Public, CallingConventions.HasThis | CallingConventions.Standard, null, null };
            yield return new object[] { "Name", MethodAttributes.Public, CallingConventions.HasThis | CallingConventions.ExplicitThis, null, null };
            yield return new object[] { "42", MethodAttributes.Public, (CallingConventions)(-1), null, null };
        }

        [Theory]
        [MemberData(nameof(TestData))]
        public void DefineMethod(string name, MethodAttributes attributes, CallingConventions callingConvention, Type returnType, Type[] parameterTypes)
        {
            bool defaultReturnTypeAndParameters = returnType == null && parameterTypes == null;
            if (callingConvention == CallingConventions.Standard)
            {
                if (defaultReturnTypeAndParameters)
                {
                    // Use DefineMethod(string, MethodAttributes)
                    TypeBuilder type1 = Helpers.DynamicType(TypeAttributes.Public);
                    MethodBuilder method1 = type1.DefineMethod(name, attributes);
                    VerifyMethod(type1, method1, name, attributes, callingConvention, returnType, parameterTypes);
                }
                // Use DefineMethod(string, MethodAttributes, Type, Type[])
                TypeBuilder type2 = Helpers.DynamicType(TypeAttributes.Public);
                MethodBuilder method2 = type2.DefineMethod(name, attributes, returnType, parameterTypes);
                VerifyMethod(type2, method2, name, attributes, callingConvention, returnType, parameterTypes);
            }
            if (defaultReturnTypeAndParameters)
            {
                // Use DefineMethod(string, MethodAttributes, CallingConventions)
                TypeBuilder type3 = Helpers.DynamicType(TypeAttributes.Public);
                MethodBuilder method3 = type3.DefineMethod(name, attributes, callingConvention);
                VerifyMethod(type3, method3, name, attributes, callingConvention, returnType, parameterTypes);
            }
            // Use DefineMethod(string, MethodAttributes, CallingConventions, Type, Type[])
            TypeBuilder type4 = Helpers.DynamicType(TypeAttributes.Public);
            MethodBuilder method4 = type4.DefineMethod(name, attributes, callingConvention, returnType, parameterTypes);
            VerifyMethod(type4, method4, name, attributes, callingConvention, returnType, parameterTypes);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
        [MemberData(nameof(TestData))]
        public void DefineMethodPersistedAssembly(string name, MethodAttributes attributes, CallingConventions callingConvention, Type returnType, Type[] parameterTypes)
        {
            AssemblySaveTools.PopulateAssemblyBuilderAndTypeBuilder(out TypeBuilder type);
            bool defaultReturnTypeAndParameters = returnType == null && parameterTypes == null;
            if (callingConvention == CallingConventions.Standard)
            {
                if (defaultReturnTypeAndParameters)
                {
                    // Use DefineMethod(string, MethodAttributes)
                    MethodBuilder method1 = type.DefineMethod(name, attributes);
                    VerifyMethod(type, method1, name, attributes, callingConvention, returnType, parameterTypes);
                }
                // Use DefineMethod(string, MethodAttributes, Type, Type[])
                MethodBuilder method2 = type.DefineMethod(name, attributes, returnType, parameterTypes);
                VerifyMethod(type, method2, name, attributes, callingConvention, returnType, parameterTypes);
            }
            if (defaultReturnTypeAndParameters)
            {
                // Use DefineMethod(string, MethodAttributes, CallingConventions)
                MethodBuilder method3 = type.DefineMethod(name, attributes, callingConvention);
                VerifyMethod(type, method3, name, attributes, callingConvention, returnType, parameterTypes);
            }
            // Use DefineMethod(string, MethodAttributes, CallingConventions, Type, Type[])
            MethodBuilder method4 = type.DefineMethod(name, attributes, callingConvention, returnType, parameterTypes);
            VerifyMethod(type, method4, name, attributes, callingConvention, returnType, parameterTypes);
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2389", TestRuntimes.Mono)]
        public void DefineMethod_65536Methods()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            for (int i = 0; i < 65536; i++)
            {
                type.DefineMethod($"M_{i}", MethodAttributes.Public).GetILGenerator().Emit(OpCodes.Ret);
            }

            // System.TypeLoadException : Type 'TestType' from assembly 'TestAssembly, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null'
            // contains more methods than the current implementation allows.
            Assert.Throws<TypeLoadException>(() => type.CreateType());
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2389", TestRuntimes.Mono)]
        public void DefineMethod_65536MethodsPersistedAssembly()
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("DefineMethod_65536MethodsPersistedAssembly"));
            TypeBuilder type = ab.DefineDynamicModule("MyModule").DefineType("MyType", TypeAttributes.Public);
            for (int i = 0; i < 65536; i++)
            {
                MethodBuilder method = type.DefineMethod($"M_{i}", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes);
                ILGenerator il = method.GetILGenerator();
                il.Emit(OpCodes.Ldc_I4, i);
                il.Emit(OpCodes.Ret);
            }
            type.CreateType();

            using (var stream = new MemoryStream())
            {
                ab.Save(stream);
                stream.Seek(0, SeekOrigin.Begin);
                var assembly = AssemblyLoadContext.Default.LoadFromStream(stream);
                // System.TypeLoadException : Type 'MyType' from assembly 'MyDynamicAssembly, Version=1.2.3.4, Culture=neutral, PublicKeyToken=null'
                // contains more methods than the current implementation allows.
                Assert.Throws<TypeLoadException>(() => assembly.GetType("MyType"));

                using (MetadataLoadContext mlc = new MetadataLoadContext(new CoreMetadataAssemblyResolver()))
                {
                    Type createdType = mlc.LoadFromStream(stream).GetType("MyType"); // Loads with MLC
                    MethodInfo[] methods = createdType.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
                    Assert.Equal(65536, methods.Length);
                    Assert.Equal("M_65535", methods[65535].Name);
                }
            }
        }

        [Fact]
        public void DefineMethod_MultipleOverloads_Works()
        {
            const string Name = "Name";
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Abstract);
            MethodBuilder method1 = type.DefineMethod(Name, MethodAttributes.Public);
            Assert.Equal(Name, method1.Name);

            MethodBuilder method2 = type.DefineMethod(Name, MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, typeof(void), new Type[] { typeof(int) });
            Assert.Equal(Name, method2.Name);
        }

        [Fact]
        public void DefineMethod_ModifiedSignatureTypes_ModifiersRoundTrip()
        {
            Type parameterType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsConst), typeof(IsVolatile)], [typeof(IsLong), typeof(IsBoxed)]);
            Type returnType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsVolatile), typeof(IsConst)], null);
            Type byRefType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsConst)], null).MakeByRefType();
            Type genericType = Type.MakeGenericSignatureType(typeof(List<>), Type.MakeModifiedSignatureType(typeof(int), null, [typeof(IsLong)]));

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            MethodBuilder method = type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, returnType, [parameterType, byRefType, genericType]);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ret);

            MethodInfo created = type.CreateType().GetMethod("M");
            ParameterInfo[] parameters = created.GetParameters();
            Type createdParameterType = parameters[0].GetModifiedParameterType();
            Assert.Equal([typeof(IsConst), typeof(IsVolatile)], createdParameterType.GetRequiredCustomModifiers());
            Assert.Equal([typeof(IsLong), typeof(IsBoxed)], createdParameterType.GetOptionalCustomModifiers());
            Assert.Equal([typeof(IsVolatile), typeof(IsConst)], created.ReturnParameter.GetModifiedParameterType().GetRequiredCustomModifiers());
            Assert.Equal([typeof(IsConst)], parameters[1].GetModifiedParameterType().GetElementType().GetRequiredCustomModifiers());
            Assert.Equal(typeof(int).MakeByRefType(), parameters[1].ParameterType);
            Assert.Equal([typeof(IsLong)], parameters[2].GetModifiedParameterType().GetGenericArguments()[0].GetOptionalCustomModifiers());
            Assert.Equal(typeof(List<int>), parameters[2].ParameterType);
            Assert.Equal(42, created.Invoke(null, [42, 0, null]));
        }

        [Fact]
        public void DefineMethod_ModifiedConstructedGenericSignatureType_KeepsModifiers()
        {
            Type parameterType = Type.MakeModifiedSignatureType(typeof(List<int>), [typeof(IsConst)], null);

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [parameterType]).GetILGenerator().Emit(OpCodes.Ret);
            ParameterInfo parameter = type.CreateType().GetMethod("M").GetParameters()[0];

            Assert.Equal(typeof(List<int>), parameter.ParameterType);
            Assert.Equal([typeof(IsConst)], parameter.GetModifiedParameterType().GetRequiredCustomModifiers());
        }

        [Fact]
        public void DefineMethod_ModifiedParameterTypes_CopiesSignature()
        {
            Type pointerType = Type.MakeModifiedSignatureType(typeof(int), null, [typeof(IsConst)]).MakePointerType();
            Type genericType = Type.MakeGenericSignatureType(typeof(List<>), Type.MakeModifiedSignatureType(typeof(int), null, [typeof(IsLong)]));

            TypeBuilder sourceType = Helpers.DynamicType(TypeAttributes.Public | TypeAttributes.Abstract);
            sourceType.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, CallingConventions.Standard,
                typeof(int), null, [typeof(IsLong), typeof(IsBoxed)],
                [typeof(int), pointerType, genericType], [[typeof(IsConst), typeof(IsVolatile)], null, null], null);
            MethodInfo source = sourceType.CreateType().GetMethod("M");
            ParameterInfo[] sourceParameters = source.GetParameters();

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public | TypeAttributes.Abstract, assemblyName: "CopyAssembly");
            type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, CallingConventions.Standard,
                source.ReturnParameter.GetModifiedParameterType(),
                [sourceParameters[0].GetModifiedParameterType(), sourceParameters[1].GetModifiedParameterType(), sourceParameters[2].GetModifiedParameterType()]);
            MethodInfo copy = type.CreateType().GetMethod("M");
            ParameterInfo[] copyParameters = copy.GetParameters();

            Assert.Equal([typeof(IsConst), typeof(IsVolatile)], sourceParameters[0].GetModifiedParameterType().GetRequiredCustomModifiers());
            Assert.Equal([typeof(IsConst), typeof(IsVolatile)], copyParameters[0].GetModifiedParameterType().GetRequiredCustomModifiers());
            Assert.Equal([typeof(IsLong), typeof(IsBoxed)], copy.ReturnParameter.GetModifiedParameterType().GetOptionalCustomModifiers());
            Assert.Equal(typeof(int).MakePointerType(), copyParameters[1].ParameterType);
            Assert.Equal([typeof(IsConst)], copyParameters[1].GetModifiedParameterType().GetElementType().GetOptionalCustomModifiers());
            Assert.Equal(typeof(List<int>), copyParameters[2].ParameterType);
            Assert.Equal([typeof(IsLong)], copyParameters[2].GetModifiedParameterType().GetGenericArguments()[0].GetOptionalCustomModifiers());
        }

        [Fact]
        public void DefineMethod_ModifiedParameterTypeWithoutSignature_WritesUnmodifiedType()
        {
            // A DynamicMethod's parameters have no signature to read modifiers from.
            Type parameterType = new DynamicMethod("Source", typeof(void), [typeof(int)]).GetParameters()[0].GetModifiedParameterType();

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [parameterType]).GetILGenerator().Emit(OpCodes.Ret);
            ParameterInfo parameter = type.CreateType().GetMethod("M").GetParameters()[0];

            Assert.Equal(typeof(int), parameter.ParameterType);
            Assert.Empty(parameter.GetModifiedParameterType().GetRequiredCustomModifiers());
            Assert.Empty(parameter.GetModifiedParameterType().GetOptionalCustomModifiers());
        }

        public class GenericParameterHolder<T>
        {
            public static void M(T value) { }
            public static void N<U>(U value) { }
        }

        public class OpenGenericParameterHolder<TA, TB>
        {
            public static void M<UA, UB>(UB methodParameter, TA typeParameter) { }
        }

        [Fact]
        public void DefineMethod_ModifiedOpenGenericParameterTypes_KeepParameterKinds()
        {
            // The modified type of a method type parameter doesn't report the method that declares it, so the parameter
            // kind must come from the unmodified type.
            ParameterInfo[] source = typeof(OpenGenericParameterHolder<,>).GetMethod(nameof(OpenGenericParameterHolder<int, int>.M)).GetParameters();
            Type[] parameterTypes = Array.ConvertAll(source, p => p.GetModifiedParameterType());

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineGenericParameters("TA", "TB");
            MethodBuilder method = type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static);
            method.DefineGenericParameters("UA", "UB");
            method.SetParameters(parameterTypes);
            method.GetILGenerator().Emit(OpCodes.Ret);
            ParameterInfo[] parameters = type.CreateType().GetMethod("M").GetParameters();

            Assert.True(parameters[0].ParameterType.IsGenericMethodParameter);
            Assert.Equal(1, parameters[0].ParameterType.GenericParameterPosition);
            Assert.True(parameters[1].ParameterType.IsGenericTypeParameter);
            Assert.Equal(0, parameters[1].ParameterType.GenericParameterPosition);
        }

        [Theory]
        [InlineData("TypeParameterAsGenericType")]
        [InlineData("TypeParameterAsArray")]
        [InlineData("MethodParameterAsGenericType")]
        public void DefineMethod_ModifiedParameterTypeFromGenericParameter_WritesUnmodifiedTypes(string substitution)
        {
            // A parameter declared as T or U has no signature for the element and generic argument types substituted for it.
            MethodInfo source = substitution switch
            {
                "TypeParameterAsGenericType" => typeof(GenericParameterHolder<List<int>>).GetMethod(nameof(GenericParameterHolder<int>.M)),
                "TypeParameterAsArray" => typeof(GenericParameterHolder<int[]>).GetMethod(nameof(GenericParameterHolder<int>.M)),
                "MethodParameterAsGenericType" => typeof(GenericParameterHolder<int>).GetMethod(nameof(GenericParameterHolder<int>.N)).MakeGenericMethod(typeof(List<int>)),
                _ => throw new ArgumentOutOfRangeException(nameof(substitution)),
            };
            Type parameterType = source.GetParameters()[0].GetModifiedParameterType();

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [parameterType]).GetILGenerator().Emit(OpCodes.Ret);
            ParameterInfo parameter = type.CreateType().GetMethod("M").GetParameters()[0];

            bool isArray = substitution == "TypeParameterAsArray";
            Assert.Equal(isArray ? typeof(int[]) : typeof(List<int>), parameter.ParameterType);
            Type created = parameter.GetModifiedParameterType();
            Type nestedType = isArray ? created.GetElementType() : created.GetGenericArguments()[0];
            Assert.Equal(typeof(int), nestedType.UnderlyingSystemType);
            Assert.Empty(nestedType.GetRequiredCustomModifiers());
            Assert.Empty(nestedType.GetOptionalCustomModifiers());
        }

        public interface IInParameter
        {
            int M(in int value);
        }

        [Fact]
        public void DefineMethod_InParameterTypeFromInterface_ImplementsInterfaceMethod()
        {
            // The C# compiler puts modreq(InAttribute) on the by-ref of an interface method's in parameter.
            Type parameterType = typeof(IInParameter).GetMethod(nameof(IInParameter.M)).GetParameters()[0].GetModifiedParameterType();
            Assert.Equal([typeof(System.Runtime.InteropServices.InAttribute)], parameterType.GetRequiredCustomModifiers());

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.AddInterfaceImplementation(typeof(IInParameter));
            ILGenerator il = type.DefineMethod(nameof(IInParameter.M), MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot | MethodAttributes.Final | MethodAttributes.HideBySig, typeof(int), [parameterType]).GetILGenerator();
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldind_I4);
            il.Emit(OpCodes.Ret);
            Type created = type.CreateType();

            Assert.Equal(42, ((IInParameter)Activator.CreateInstance(created)).M(42));
            Assert.Equal([typeof(System.Runtime.InteropServices.InAttribute)], created.GetMethod(nameof(IInParameter.M)).GetParameters()[0].GetModifiedParameterType().GetRequiredCustomModifiers());
        }

        public static IEnumerable<object[]> ModifierArrays_TestData()
        {
            yield return [new[] { typeof(IsVolatile), typeof(IsBoxed) }, null];
            yield return [null, new[] { typeof(IsCopyConstructed), typeof(IsUdtReturn) }];
            yield return [new[] { typeof(IsVolatile), typeof(IsBoxed) }, new[] { typeof(IsCopyConstructed), typeof(IsUdtReturn) }];
            yield return [Type.EmptyTypes, null];
            yield return [null, Type.EmptyTypes];
            yield return [null, null];
        }

        [Theory]
        [MemberData(nameof(ModifierArrays_TestData))]
        public void DefineMethod_ModifiedTypeAndModifierArrays_ArraysReplaceModifiersOfTheirKind(Type[] requiredModifiers, Type[] optionalModifiers)
        {
            Type parameterType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsConst), typeof(IsSignUnspecifiedByte)], [typeof(IsLong), typeof(IsExplicitlyDereferenced)]);

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public | TypeAttributes.Abstract);
            type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, CallingConventions.Standard,
                typeof(void), null, null,
                [parameterType], [requiredModifiers], [optionalModifiers]);
            MethodInfo method = type.CreateType().GetMethod("M");
            Type created = method.GetParameters()[0].GetModifiedParameterType();

            // An array is read in reflection order, so it comes back unchanged.
            Type[] expectedRequired = requiredModifiers ?? parameterType.GetRequiredCustomModifiers();
            Type[] expectedOptional = optionalModifiers ?? parameterType.GetOptionalCustomModifiers();
            Assert.Equal(expectedRequired, created.GetRequiredCustomModifiers());
            Assert.Equal(expectedOptional, created.GetOptionalCustomModifiers());

            // Reflection returns each kind separately, so only the blob shows that required modifiers come first. The
            // modifiers start after HASTHIS, the parameter count and VOID.
            const int FirstModifierOffset = 3;
            byte[] signature = method.Module.ResolveSignature(method.MetadataToken);
            for (int i = 0; i < expectedRequired.Length + expectedOptional.Length; i++)
                Assert.Equal((byte)(i < expectedRequired.Length ? SignatureTypeCode.RequiredModifier : SignatureTypeCode.OptionalModifier), signature[FirstModifierOffset + ModifierSize * i]);
        }

        [Fact]
        public void DefineMethod_ModifiedTypeAndNullInModifierArray_ThrowsArgumentNullException()
        {
            Type parameterType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsConst)], null);

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public | TypeAttributes.Abstract);
            // The signature, with its modifier arrays, is built at CreateType at the latest.
            AssertExtensions.Throws<ArgumentNullException>("requiredCustomModifiers", () =>
            {
                type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual, CallingConventions.Standard,
                    typeof(void), null, null,
                    [parameterType], [[null]], null);
                type.CreateType();
            });
        }

        [Fact]
        public void DefineMethod_LocalOfModifiedSignatureType_Runs()
        {
            Type localType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsConst)], [typeof(IsLong)]);

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            MethodBuilder method = type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int)]);
            ILGenerator il = method.GetILGenerator();
            LocalBuilder local = il.DeclareLocal(localType);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Stloc, local);
            il.Emit(OpCodes.Ldloc, local);
            il.Emit(OpCodes.Ret);
            MethodInfo created = type.CreateType().GetMethod("M");

            Assert.Equal(42, created.Invoke(null, [42]));
            // Neither the call nor LocalVariableInfo shows a local's modifiers, so the test reads the local signature.
            byte[] localSignature = created.Module.ResolveSignature(created.GetMethodBody().LocalSignatureMetadataToken);
            // LOCAL_SIG and the local count, then the local.
            Assert.Equal(2 + ModifiedInt32Size, localSignature.Length);
            Assert.Equal((byte)SignatureKind.LocalVariables, localSignature[0]);
            Assert.Equal(1, localSignature[1]);
            AssertModifiedInt32(created.Module, localSignature, 2);
        }

        [Fact]
        public void DefineMethod_CalliWithModifiedTypes_KeepsModifiers()
        {
            Type modifiedType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsConst)], [typeof(IsLong)]);

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            MethodBuilder target = type.DefineMethod("Target", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int)]);
            ILGenerator targetIL = target.GetILGenerator();
            targetIL.Emit(OpCodes.Ldarg_0);
            targetIL.Emit(OpCodes.Ret);
            ILGenerator managedIL = type.DefineMethod("Managed", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int)]).GetILGenerator();
            managedIL.Emit(OpCodes.Ldarg_0);
            managedIL.Emit(OpCodes.Ldftn, target);
            managedIL.EmitCalli(OpCodes.Calli, CallingConventions.Standard, modifiedType, [modifiedType], null);
            managedIL.Emit(OpCodes.Ret);
            ILGenerator unmanagedIL = type.DefineMethod("Unmanaged", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int), typeof(IntPtr)]).GetILGenerator();
            unmanagedIL.Emit(OpCodes.Ldarg_0);
            unmanagedIL.Emit(OpCodes.Ldarg_1);
            unmanagedIL.EmitCalli(OpCodes.Calli, System.Runtime.InteropServices.CallingConvention.Cdecl, modifiedType, [modifiedType]);
            unmanagedIL.Emit(OpCodes.Ret);
            Type created = type.CreateType();

            Assert.Equal(42, created.GetMethod("Managed").Invoke(null, [42]));
            AssertCalliSignature("Managed", OpCodes.Ldarg_0.Size + OpCodes.Ldftn.Size + sizeof(int), (byte)SignatureCallingConvention.Default);
            AssertCalliSignature("Unmanaged", OpCodes.Ldarg_0.Size + OpCodes.Ldarg_1.Size, (byte)SignatureCallingConvention.CDecl);

            // Calling Managed doesn't show the modifiers in its calli's signature, and Unmanaged isn't called, so the
            // test reads each signature.
            void AssertCalliSignature(string name, int calliOffset, byte callingConvention)
            {
                MethodInfo method = created.GetMethod(name);
                byte[] signature = method.Module.ResolveSignature(BinaryPrimitives.ReadInt32LittleEndian(method.GetMethodBody().GetILAsByteArray().AsSpan(calliOffset + OpCodes.Calli.Size)));
                // The calling convention and the parameter count, then the return type and the parameter.
                Assert.Equal(2 + 2 * ModifiedInt32Size, signature.Length);
                Assert.Equal(callingConvention, signature[0]);
                Assert.Equal(1, signature[1]);
                AssertModifiedInt32(created.Module, signature, 2);
                AssertModifiedInt32(created.Module, signature, 2 + ModifiedInt32Size);
            }
        }

        [Fact]
        public void DefineMethod_LdtokenOfModifiedSignatureType_LoadsUnmodifiedType()
        {
            Type modifiedType = Type.MakeModifiedSignatureType(typeof(List<int>), [typeof(IsConst)], null);

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            MethodBuilder method = type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(Type), Type.EmptyTypes);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldtoken, modifiedType);
            il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle)));
            il.Emit(OpCodes.Ret);

            MethodInfo created = type.CreateType().GetMethod("M");
            Assert.Equal(typeof(List<int>), created.Invoke(null, null));

            // The runtime loads List<int> with or without the modifier in the type spec, so the test checks that the blob
            // starts with GENERICINST, not with the modifier.
            int typeSpecToken = BinaryPrimitives.ReadInt32LittleEndian(created.GetMethodBody().GetILAsByteArray().AsSpan(OpCodes.Ldtoken.Size));
            Assert.Equal((byte)SignatureTypeCode.GenericTypeInstance, created.Module.ResolveSignature(typeSpecToken)[0]);
        }

        public sealed class VolatileField
        {
            public volatile int Value;
        }

        [Fact]
        public void DefineMethod_ModifiedTypeAsILOperand_LoadsUnmodifiedType()
        {
            Type reflectedType = typeof(VolatileField).GetField(nameof(VolatileField.Value)).GetModifiedFieldType();
            Type signatureType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsConst)], [typeof(IsLong)]);
            Assert.Equal([typeof(IsVolatile)], reflectedType.GetRequiredCustomModifiers());

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            DefineLdtoken("LdtokenReflected", reflectedType);
            DefineLdtoken("LdtokenSignature", signatureType);
            DefineLdtoken("LdtokenArray", signatureType.MakeArrayType());
            DefineLdtoken("LdtokenGeneric", Type.MakeGenericSignatureType(typeof(List<>), signatureType));
            DefineUnbox("UnboxReflected", reflectedType);
            DefineUnbox("UnboxSignature", signatureType);
            MethodBuilder identity = type.DefineMethod("Identity", MethodAttributes.Public | MethodAttributes.Static);
            GenericTypeParameterBuilder typeParameter = identity.DefineGenericParameters("T")[0];
            identity.SetSignature(typeParameter, null, null, [typeParameter], null, null);
            ILGenerator identityIL = identity.GetILGenerator();
            identityIL.Emit(OpCodes.Ldarg_0);
            identityIL.Emit(OpCodes.Ret);
            DefineCall("CallReflected", reflectedType);
            DefineCall("CallSignature", signatureType);
            ILGenerator callArrayIL = type.DefineMethod("CallArray", MethodAttributes.Public | MethodAttributes.Static, typeof(object), Type.EmptyTypes).GetILGenerator();
            callArrayIL.Emit(OpCodes.Ldnull);
            callArrayIL.Emit(OpCodes.Call, identity.MakeGenericMethod(signatureType.MakeArrayType()));
            callArrayIL.Emit(OpCodes.Ret);
            Type created = type.CreateType();

            Assert.Equal(typeof(int), created.GetMethod("LdtokenReflected").Invoke(null, null));
            Assert.Equal(typeof(int), created.GetMethod("LdtokenSignature").Invoke(null, null));
            Assert.Equal(typeof(int[]), created.GetMethod("LdtokenArray").Invoke(null, null));
            Assert.Equal(typeof(List<int>), created.GetMethod("LdtokenGeneric").Invoke(null, null));
            Assert.Equal(42, created.GetMethod("UnboxReflected").Invoke(null, [42]));
            Assert.Equal(42, created.GetMethod("UnboxSignature").Invoke(null, [42]));
            Assert.Equal(42, created.GetMethod("CallReflected").Invoke(null, [42]));
            Assert.Equal(42, created.GetMethod("CallSignature").Invoke(null, [42]));
            Assert.Null(created.GetMethod("CallArray").Invoke(null, null));

            // The runtime loads int[] and List<int> with or without these modifiers, so only the blob shows that an
            // array element or type argument keeps them: SZARRAY, or GENERICINST CLASS List`1 1, then CMOD_REQD IsConst
            // CMOD_OPT IsLong I4.
            byte[] arraySpec = GetLdtokenTypeSpec("LdtokenArray");
            Assert.Equal(6, arraySpec.Length);
            Assert.Equal((byte)SignatureTypeCode.SZArray, arraySpec[0]);
            AssertModifiedInt32(created.Module, arraySpec, 1);

            byte[] genericSpec = GetLdtokenTypeSpec("LdtokenGeneric");
            Assert.Equal(9, genericSpec.Length);
            Assert.Equal((byte)SignatureTypeCode.GenericTypeInstance, genericSpec[0]);
            Assert.Equal((byte)SignatureTypeKind.Class, genericSpec[1]);
            Assert.Equal(typeof(List<>), ResolveSignatureToken(created.Module, genericSpec[2]));
            Assert.Equal(1, genericSpec[3]);
            AssertModifiedInt32(created.Module, genericSpec, 4);

            byte[] GetLdtokenTypeSpec(string name)
            {
                MethodInfo method = created.GetMethod(name);
                return method.Module.ResolveSignature(BinaryPrimitives.ReadInt32LittleEndian(method.GetMethodBody().GetILAsByteArray().AsSpan(OpCodes.Ldtoken.Size)));
            }

            void DefineLdtoken(string name, Type operand)
            {
                ILGenerator il = type.DefineMethod(name, MethodAttributes.Public | MethodAttributes.Static, typeof(Type), Type.EmptyTypes).GetILGenerator();
                il.Emit(OpCodes.Ldtoken, operand);
                il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle)));
                il.Emit(OpCodes.Ret);
            }

            void DefineUnbox(string name, Type operand)
            {
                ILGenerator il = type.DefineMethod(name, MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(object)]).GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Unbox_Any, operand);
                il.Emit(OpCodes.Ret);
            }

            void DefineCall(string name, Type typeArgument)
            {
                ILGenerator il = type.DefineMethod(name, MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int)]).GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Call, identity.MakeGenericMethod(typeArgument));
                il.Emit(OpCodes.Ret);
            }
        }

        [Fact]
        public void DefineMethod_ModifiedTypeInTypeToken_MatchesSameModifiedTypeInSignature()
        {
            Type reflectedType = typeof(VolatileField).GetField(nameof(VolatileField.Value)).GetModifiedFieldType();
            Type signatureType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsConst)], null);

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.AddInterfaceImplementation(typeof(IEquatable<>).MakeGenericType(reflectedType));
            ILGenerator equalsIL = type.DefineMethod(nameof(IEquatable<int>.Equals), MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.NewSlot | MethodAttributes.Final | MethodAttributes.HideBySig, typeof(bool), [reflectedType]).GetILGenerator();
            equalsIL.Emit(OpCodes.Ldc_I4_1);
            equalsIL.Emit(OpCodes.Ret);
            MethodInfo arrayGet = ((ModuleBuilder)type.Module).GetArrayMethod(signatureType.MakeArrayType(2), "Get", CallingConventions.HasThis, signatureType, [typeof(int), typeof(int)]);
            ILGenerator getIL = type.DefineMethod("Get", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int[,])]).GetILGenerator();
            getIL.Emit(OpCodes.Ldarg_0);
            getIL.Emit(OpCodes.Ldc_I4_0);
            getIL.Emit(OpCodes.Ldc_I4_0);
            getIL.Emit(OpCodes.Call, arrayGet);
            getIL.Emit(OpCodes.Ret);
            Type created = type.CreateType();

            Assert.True(((IEquatable<int>)Activator.CreateInstance(created)).Equals(5));
            Assert.Equal(7, created.GetMethod("Get").Invoke(null, [new int[,] { { 7 } }]));
        }

        // The runtime compares a reference's signature with the definition's, custom modifiers included, and a
        // parameter's ParameterType doesn't carry its type arguments' modifiers.
        [Theory]
        [InlineData("GenericTypeMethod", false)]
        [InlineData("GenericTypeConstructor", false)]
        [InlineData("GenericMethod", false)]
        [InlineData("GenericMethod", true)]
        [InlineData("GenericTypeMethodOverTypeBuilder", false)]
        [InlineData("GenericTypeConstructorOverTypeBuilder", false)]
        public void DefineMethod_CallOfMemberWithModifiedTypeArgument_BindsToDefinition(string calleeKind, bool callerInCalleeModule)
        {
            Type parameterType = typeof(IEnumerable<>).MakeGenericType(Type.MakeModifiedSignatureType(typeof(List<int>), [typeof(IsConst)], null));

            TypeBuilder calleeType = Helpers.DynamicType(TypeAttributes.Public);
            TypeBuilder callerType = callerInCalleeModule
                ? ((ModuleBuilder)calleeType.Module).DefineType("Caller", TypeAttributes.Public)
                : Helpers.DynamicType(TypeAttributes.Public, assemblyName: "CallerAssembly");
            MethodBase definition;
            MethodBase callee;
            switch (calleeKind)
            {
                case "GenericTypeMethod":
                case "GenericTypeMethodOverTypeBuilder":
                {
                    calleeType.DefineGenericParameters("T");
                    ReturnOne(calleeType.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [parameterType]).GetILGenerator());
                    Type created = calleeType.CreateType();
                    definition = created.GetMethod("M");
                    // Over a type being built, TypeBuilder.GetMethod returns the method of the instantiation.
                    callee = calleeKind == "GenericTypeMethod"
                        ? created.MakeGenericType(typeof(int)).GetMethod("M")
                        : TypeBuilder.GetMethod(created.MakeGenericType(callerType), (MethodInfo)definition);
                    break;
                }
                case "GenericTypeConstructor":
                case "GenericTypeConstructorOverTypeBuilder":
                {
                    calleeType.DefineGenericParameters("T");
                    ILGenerator constructorIL = calleeType.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [parameterType]).GetILGenerator();
                    constructorIL.Emit(OpCodes.Ldarg_0);
                    constructorIL.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
                    constructorIL.Emit(OpCodes.Ret);
                    Type created = calleeType.CreateType();
                    definition = created.GetConstructors()[0];
                    callee = calleeKind == "GenericTypeConstructor"
                        ? created.MakeGenericType(typeof(int)).GetConstructors()[0]
                        : TypeBuilder.GetConstructor(created.MakeGenericType(callerType), (ConstructorInfo)definition);
                    break;
                }
                case "GenericMethod":
                {
                    MethodBuilder method = calleeType.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static);
                    method.DefineGenericParameters("T");
                    method.SetSignature(typeof(int), null, null, [parameterType], null, null);
                    ReturnOne(method.GetILGenerator());
                    definition = calleeType.CreateType().GetMethod("M");
                    callee = ((MethodInfo)definition).MakeGenericMethod(typeof(int));
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(calleeKind));
            }

            Assert.Equal([typeof(IsConst)], definition.GetParameters()[0].GetModifiedParameterType().GetGenericArguments()[0].GetRequiredCustomModifiers());

            ILGenerator il = callerType.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, typeof(object), Type.EmptyTypes).GetILGenerator();
            il.Emit(OpCodes.Ldnull);
            if (callee is ConstructorInfo constructor)
            {
                il.Emit(OpCodes.Newobj, constructor);
            }
            else
            {
                il.Emit(OpCodes.Call, (MethodInfo)callee);
                il.Emit(OpCodes.Box, typeof(int));
            }
            il.Emit(OpCodes.Ret);
            object result = callerType.CreateType().GetMethod("Call").Invoke(null, null);

            if (callee is ConstructorInfo)
                Assert.Equal(definition.DeclaringType, result.GetType().GetGenericTypeDefinition());
            else
                Assert.Equal(1, result);

            static void ReturnOne(ILGenerator il)
            {
                il.Emit(OpCodes.Ldc_I4_1);
                il.Emit(OpCodes.Ret);
            }
        }

        // The caller's reference names a type of a third AssemblyBuilder, which loads only through an assembly
        // reference bound when the reference is emitted. A return type is compared as parameter types are.
        [Theory]
        [InlineData("Method", false)]
        [InlineData("Method", true)]
        [InlineData("Constructor", false)]
        [InlineData("Constructor", true)]
        [InlineData("MethodReturn", false)]
        [InlineData("MethodReturn", true)]
        public void DefineMethod_CallOfGenericTypeMemberNamingTypeOfAnotherAssembly_BindsToDefinition(string calleeKind, bool modifiedTypeArgument)
        {
            Type otherAssemblyType = Helpers.DynamicType(TypeAttributes.Public, assemblyName: "OtherAssembly", typeName: "OtherType").CreateType();
            Type signatureType = modifiedTypeArgument
                ? typeof(IEnumerable<>).MakeGenericType(Type.MakeModifiedSignatureType(typeof(List<>).MakeGenericType(otherAssemblyType), [typeof(IsConst)], null))
                : otherAssemblyType;

            TypeBuilder calleeType = Helpers.DynamicType(TypeAttributes.Public);
            calleeType.DefineGenericParameters("T");
            TypeBuilder callerType = Helpers.DynamicType(TypeAttributes.Public, assemblyName: "CallerAssembly");
            ILGenerator il = callerType.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, typeof(object), Type.EmptyTypes).GetILGenerator();
            ParameterInfo definitionParameter;
            Type? expectedResultType;
            switch (calleeKind)
            {
                case "Method":
                {
                    ILGenerator methodIL = calleeType.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [signatureType]).GetILGenerator();
                    methodIL.Emit(OpCodes.Ldc_I4_1);
                    methodIL.Emit(OpCodes.Ret);
                    Type created = calleeType.CreateType();
                    definitionParameter = created.GetMethod("M").GetParameters()[0];
                    il.Emit(OpCodes.Ldnull);
                    il.Emit(OpCodes.Call, created.MakeGenericType(typeof(int)).GetMethod("M"));
                    il.Emit(OpCodes.Box, typeof(int));
                    expectedResultType = typeof(int);
                    break;
                }
                case "Constructor":
                {
                    ILGenerator constructorIL = calleeType.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [signatureType]).GetILGenerator();
                    constructorIL.Emit(OpCodes.Ldarg_0);
                    constructorIL.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes));
                    constructorIL.Emit(OpCodes.Ret);
                    Type created = calleeType.CreateType();
                    definitionParameter = created.GetConstructors()[0].GetParameters()[0];
                    il.Emit(OpCodes.Ldnull);
                    il.Emit(OpCodes.Newobj, created.MakeGenericType(typeof(int)).GetConstructors()[0]);
                    expectedResultType = created.MakeGenericType(typeof(int));
                    break;
                }
                case "MethodReturn":
                {
                    ILGenerator methodIL = calleeType.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, signatureType, Type.EmptyTypes).GetILGenerator();
                    methodIL.Emit(OpCodes.Ldnull);
                    methodIL.Emit(OpCodes.Ret);
                    Type created = calleeType.CreateType();
                    definitionParameter = created.GetMethod("M").ReturnParameter;
                    il.Emit(OpCodes.Call, created.MakeGenericType(typeof(int)).GetMethod("M"));
                    expectedResultType = null;
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(calleeKind));
            }
            il.Emit(OpCodes.Ret);

            if (modifiedTypeArgument)
                Assert.Equal([typeof(IsConst)], definitionParameter.GetModifiedParameterType().GetGenericArguments()[0].GetRequiredCustomModifiers());

            object result = callerType.CreateType().GetMethod("Call").Invoke(null, null);

            Assert.Equal(expectedResultType, result?.GetType());
        }

        // Reflection reports a generic type instantiated over its own type parameters as its definition, whose type
        // arguments still carry the definition's modifiers.
        [Theory]
        [InlineData("Parameter")]
        [InlineData("ParameterTypeArgument")]
        [InlineData("Return")]
        public void DefineMethod_CallOfMemberWithModifiedArgumentOfOwnType_BindsToDefinition(string position)
        {
            TypeBuilder calleeType = Helpers.DynamicType(TypeAttributes.Public);
            GenericTypeParameterBuilder typeParameter = calleeType.DefineGenericParameters("T")[0];
            Type ownType = calleeType.MakeGenericType(Type.MakeModifiedSignatureType(typeParameter, [typeof(IsConst)], null));
            Type signatureType = position == "ParameterTypeArgument" ? typeof(List<>).MakeGenericType(ownType) : ownType;
            bool isReturn = position == "Return";
            ILGenerator methodIL = calleeType.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, isReturn ? signatureType : typeof(int), isReturn ? Type.EmptyTypes : [signatureType]).GetILGenerator();
            methodIL.Emit(isReturn ? OpCodes.Ldnull : OpCodes.Ldc_I4_1);
            methodIL.Emit(OpCodes.Ret);
            Type created = calleeType.CreateType();
            MethodInfo definition = created.GetMethod("M");
            Type definitionOwnType = (isReturn ? definition.ReturnParameter : definition.GetParameters()[0]).GetModifiedParameterType();
            if (position == "ParameterTypeArgument")
                definitionOwnType = definitionOwnType.GetGenericArguments()[0];

            Assert.Equal([typeof(IsConst)], definitionOwnType.GetGenericArguments()[0].GetRequiredCustomModifiers());

            TypeBuilder callerType = Helpers.DynamicType(TypeAttributes.Public, assemblyName: "CallerAssembly");
            ILGenerator il = callerType.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, typeof(object), Type.EmptyTypes).GetILGenerator();
            if (!isReturn)
                il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Call, created.MakeGenericType(typeof(int)).GetMethod("M"));
            if (!isReturn)
                il.Emit(OpCodes.Box, typeof(int));
            il.Emit(OpCodes.Ret);
            object result = callerType.CreateType().GetMethod("Call").Invoke(null, null);

            object? expected = isReturn ? null : 1;
            Assert.Equal(expected, result);
        }

        // A varargs call's reference has the definition's calling convention and parameters, then the extra argument
        // types.
        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsArgIteratorSupported))]
        [InlineData("Static", true, false)]
        [InlineData("Static", false, false)]
        [InlineData("Static", true, true)]
        [InlineData("Instance", true, false)]
        public void DefineMethod_VarArgsCallOfMethodWithModifiedTypeArgument_BindsToDefinition(string calleeKind, bool extraArguments, bool callerInCalleeModule)
        {
            Type parameterType = typeof(IEnumerable<>).MakeGenericType(Type.MakeModifiedSignatureType(typeof(List<int>), [typeof(IsConst)], null));
            bool instance = calleeKind == "Instance";

            TypeBuilder calleeType = Helpers.DynamicType(TypeAttributes.Public);
            TypeBuilder callerType = callerInCalleeModule
                ? ((ModuleBuilder)calleeType.Module).DefineType("Caller", TypeAttributes.Public)
                : Helpers.DynamicType(TypeAttributes.Public, assemblyName: "CallerAssembly");
            calleeType.DefineDefaultConstructor(MethodAttributes.Public);
            MethodAttributes attributes = instance ? MethodAttributes.Public : MethodAttributes.Public | MethodAttributes.Static;
            ILGenerator calleeIL = calleeType.DefineMethod("M", attributes, CallingConventions.VarArgs, typeof(int), [parameterType]).GetILGenerator();
            LocalBuilder iterator = calleeIL.DeclareLocal(typeof(ArgIterator));
            calleeIL.Emit(OpCodes.Ldloca_S, iterator);
            calleeIL.Emit(OpCodes.Arglist);
            calleeIL.Emit(OpCodes.Call, typeof(ArgIterator).GetConstructor([typeof(RuntimeArgumentHandle)]));
            calleeIL.Emit(OpCodes.Ldloca_S, iterator);
            calleeIL.Emit(OpCodes.Call, typeof(ArgIterator).GetMethod(nameof(ArgIterator.GetRemainingCount)));
            calleeIL.Emit(OpCodes.Ret);
            Type created = calleeType.CreateType();
            MethodInfo callee = created.GetMethod("M");

            Assert.Equal(instance ? CallingConventions.VarArgs | CallingConventions.HasThis : CallingConventions.VarArgs, callee.CallingConvention);
            Assert.Equal([typeof(IsConst)], callee.GetParameters()[0].GetModifiedParameterType().GetGenericArguments()[0].GetRequiredCustomModifiers());

            ILGenerator il = callerType.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes).GetILGenerator();
            if (instance)
                il.Emit(OpCodes.Newobj, created.GetConstructor(Type.EmptyTypes));
            il.Emit(OpCodes.Ldnull);
            Type[]? extraArgumentTypes = null;
            if (extraArguments)
            {
                il.Emit(OpCodes.Ldc_I4_5);
                il.Emit(OpCodes.Ldstr, "extra");
                extraArgumentTypes = [typeof(int), typeof(string)];
            }
            il.EmitCall(OpCodes.Call, callee, extraArgumentTypes);
            il.Emit(OpCodes.Ret);

            Assert.Equal(extraArguments ? 2 : 0, callerType.CreateType().GetMethod("Call").Invoke(null, null));
        }

        // The call must be rejected before the callee gets its token: a MethodBuilder with one ignores SetParameters.
        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsArgIteratorSupported))]
        public void DefineMethod_RejectedVarArgsCall_KeepsCalleeSignatureSettable()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            MethodBuilder callee = type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, CallingConventions.VarArgs, typeof(int), [typeof(string)]);
            ILGenerator il = type.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes).GetILGenerator();

            Assert.Throws<ArgumentNullException>(() => il.EmitCall(OpCodes.Call, callee, [null]));

            callee.SetParameters(typeof(int));
            ILGenerator calleeIL = callee.GetILGenerator();
            calleeIL.Emit(OpCodes.Ldarg_0);
            calleeIL.Emit(OpCodes.Ret);
            il.Emit(OpCodes.Ldc_I4, 42);
            il.Emit(OpCodes.Ldc_I4_5);
            il.EmitCall(OpCodes.Call, callee, [typeof(int)]);
            il.Emit(OpCodes.Ret);
            Type created = type.CreateType();

            Assert.Equal(typeof(int), Assert.Single(created.GetMethod("M").GetParameters()).ParameterType);
            Assert.Equal(42, created.GetMethod("Call").Invoke(null, null));
        }

        // Another implementation's MethodInfo; its parameters keep the base GetModifiedParameterType, which throws.
        private sealed class DelegatingMethodInfo : MethodInfo
        {
            private readonly MethodInfo _method;

            public DelegatingMethodInfo(MethodInfo method) => _method = method;

            public override string Name => _method.Name;
            public override Type? DeclaringType => _method.DeclaringType;
            public override Type? ReflectedType => _method.ReflectedType;
            public override Module Module => _method.Module;
            public override MethodAttributes Attributes => _method.Attributes;
            public override CallingConventions CallingConvention => _method.CallingConvention;
            public override RuntimeMethodHandle MethodHandle => _method.MethodHandle;
            public override Type ReturnType => _method.ReturnType;
            public override ParameterInfo ReturnParameter => new DelegatingParameterInfo(_method.ReturnParameter, this);
            public override ICustomAttributeProvider ReturnTypeCustomAttributes => _method.ReturnTypeCustomAttributes;
            public override MethodInfo GetBaseDefinition() => this;
            public override MethodImplAttributes GetMethodImplementationFlags() => _method.GetMethodImplementationFlags();
            public override ParameterInfo[] GetParameters() => Array.ConvertAll(_method.GetParameters(), p => (ParameterInfo)new DelegatingParameterInfo(p, this));
            public override object? Invoke(object? obj, BindingFlags invokeAttr, Binder? binder, object?[]? parameters, System.Globalization.CultureInfo? culture) =>
                _method.Invoke(obj, invokeAttr, binder, parameters, culture);
            public override object[] GetCustomAttributes(bool inherit) => _method.GetCustomAttributes(inherit);
            public override object[] GetCustomAttributes(Type attributeType, bool inherit) => _method.GetCustomAttributes(attributeType, inherit);
            public override bool IsDefined(Type attributeType, bool inherit) => _method.IsDefined(attributeType, inherit);
        }

        private sealed class DelegatingParameterInfo : ParameterInfo
        {
            public DelegatingParameterInfo(ParameterInfo parameter, MemberInfo member)
            {
                AttrsImpl = parameter.Attributes;
                ClassImpl = parameter.ParameterType;
                MemberImpl = member;
                NameImpl = parameter.Name;
                PositionImpl = parameter.Position;
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsArgIteratorSupported))]
        public void DefineMethod_VarArgsCallOfMethodInfoOfAnotherImplementation_BindsToDefinition()
        {
            TypeBuilder calleeType = Helpers.DynamicType(TypeAttributes.Public);
            ILGenerator calleeIL = calleeType.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, CallingConventions.VarArgs, typeof(int), [typeof(int)]).GetILGenerator();
            calleeIL.Emit(OpCodes.Ldarg_0);
            calleeIL.Emit(OpCodes.Ret);
            MethodInfo callee = new DelegatingMethodInfo(calleeType.CreateType().GetMethod("M"));

            // Varargs: a non-varargs call to a non-generic method of a non-generic type builds its reference on another path.
            TypeBuilder callerType = Helpers.DynamicType(TypeAttributes.Public, assemblyName: "CallerAssembly");
            ILGenerator il = callerType.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, typeof(int), Type.EmptyTypes).GetILGenerator();
            il.Emit(OpCodes.Ldc_I4, 42);
            il.Emit(OpCodes.Ldc_I4_5);
            il.EmitCall(OpCodes.Call, callee, [typeof(int)]);
            il.Emit(OpCodes.Ret);

            Assert.Equal(42, callerType.CreateType().GetMethod("Call").Invoke(null, null));
        }

        [Theory]
        [InlineData("Array")]
        [InlineData("TypeBuilder")]
        [InlineData("MethodTypeParameter")]
        public void DefineMethod_LdtokenOfModifiedType_WritesTokenOfUnmodifiedType(string unmodifiedTypeKind)
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            MethodBuilder method = type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(Type), Type.EmptyTypes);
            Type unmodifiedType = unmodifiedTypeKind switch
            {
                "Array" => typeof(int[]),
                "TypeBuilder" => type,
                "MethodTypeParameter" => method.DefineGenericParameters("T")[0],
                _ => throw new ArgumentOutOfRangeException(nameof(unmodifiedTypeKind)),
            };
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldtoken, Type.MakeModifiedSignatureType(unmodifiedType, [typeof(IsConst)], null));
            il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle)));
            il.Emit(OpCodes.Ret);
            Type created = type.CreateType();
            MethodInfo createdMethod = created.GetMethod("M");

            switch (unmodifiedTypeKind)
            {
                case "Array":
                    Assert.Equal(typeof(int[]), createdMethod.Invoke(null, null));
                    // The runtime loads an array with a modifier in its type spec too, so only the type spec shows that
                    // the token names the unmodified type.
                    Assert.Equal([(byte)SignatureTypeCode.SZArray, (byte)SignatureTypeCode.Int32], created.Module.ResolveSignature(LdtokenOperand()));
                    break;
                case "TypeBuilder":
                    Assert.Equal(created, createdMethod.Invoke(null, null));
                    // A type spec naming the type would load as the type too, so only the token shows it is the TypeDef.
                    Assert.Equal(created.MetadataToken, LdtokenOperand());
                    break;
                case "MethodTypeParameter":
                    Assert.Equal(typeof(int), createdMethod.MakeGenericMethod(typeof(int)).Invoke(null, null));
                    // As for the array: MVAR and the parameter's position, with no modifier.
                    Assert.Equal([(byte)SignatureTypeCode.GenericMethodParameter, 0], created.Module.ResolveSignature(LdtokenOperand()));
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(unmodifiedTypeKind));
            }

            int LdtokenOperand() =>
                BinaryPrimitives.ReadInt32LittleEndian(createdMethod.GetMethodBody().GetILAsByteArray().AsSpan(OpCodes.Ldtoken.Size));
        }

        [Theory]
        [InlineData("ModifiedType")]
        [InlineData("TypeDelegator")]
        public void DefineMethod_LdtokenOfWrapperOverGenericTypeDefinition_WritesDefinitionToken(string wrapperKind)
        {
            Type wrapper = wrapperKind switch
            {
                "ModifiedType" => Type.MakeModifiedSignatureType(typeof(List<>), [typeof(IsConst)], null),
                // TypeDelegator doesn't override IsGenericTypeDefinition.
                "TypeDelegator" => new TypeDelegator(typeof(List<>)),
                _ => throw new ArgumentOutOfRangeException(nameof(wrapperKind)),
            };

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            ILGenerator il = type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(Type), Type.EmptyTypes).GetILGenerator();
            il.Emit(OpCodes.Ldtoken, wrapper);
            il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle)));
            il.Emit(OpCodes.Ret);
            MethodInfo method = type.CreateType().GetMethod("M");

            // A type spec instantiating the definition over its own parameters would name another type.
            int token = BinaryPrimitives.ReadInt32LittleEndian(method.GetMethodBody().GetILAsByteArray().AsSpan(OpCodes.Ldtoken.Size));
            Assert.Equal(TableIndex.TypeRef, (TableIndex)(token >>> 24));
            Assert.Equal(typeof(List<>), method.Invoke(null, null));
        }

        [Fact]
        public void DefineMethod_LdtokenOfTypeDelegatorOverEnumTypeBuilder_LoadsEnum()
        {
            // The delegator forwards the builder's UnderlyingSystemType, which is the enum's underlying type.
            ModuleBuilder module = Helpers.DynamicModule();
            TypeBuilder enumType = module.DefineType("E", TypeAttributes.Public | TypeAttributes.Sealed, typeof(Enum));
            enumType.DefineField("value__", typeof(int), FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName);
            TypeBuilder type = module.DefineType("C", TypeAttributes.Public);
            ILGenerator il = type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(Type), Type.EmptyTypes).GetILGenerator();
            il.Emit(OpCodes.Ldtoken, new TypeDelegator(enumType));
            il.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle)));
            il.Emit(OpCodes.Ret);

            Type createdEnum = enumType.CreateType();

            Assert.Equal(createdEnum, type.CreateType().GetMethod("M").Invoke(null, null));
        }

        [Fact]
        public void DefineMethod_ModifiedVoidReturnType_ModifiersRoundTrip()
        {
            // Unlike a field's type, a return type may be void, so a modified one is written.
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, Type.MakeModifiedSignatureType(typeof(void), [typeof(IsConst)], null), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            MethodInfo method = type.CreateType().GetMethod("M");

            Assert.Equal(typeof(void), method.ReturnType);
            Assert.Equal([typeof(IsConst)], method.ReturnParameter.GetModifiedParameterType().GetRequiredCustomModifiers());
            Assert.Null(method.Invoke(null, null));
        }

        [Theory]
        [InlineData("ModifiedInt32")]
        [InlineData("ByRefToModifiedInt32")]
        [InlineData("ModifiedByRef")]
        public void DefineMethod_PinnedLocalOfModifiedType_WritesOwnModifiersBeforePinned(string localTypeKind)
        {
            Type modifiedType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsConst)], [typeof(IsLong)]);
            Type localType = localTypeKind switch
            {
                "ModifiedInt32" => modifiedType,
                "ByRefToModifiedInt32" => modifiedType.MakeByRefType(),
                "ModifiedByRef" => Type.MakeModifiedSignatureType(typeof(int).MakeByRefType(), [typeof(IsConst)], [typeof(IsLong)]),
                _ => throw new ArgumentOutOfRangeException(nameof(localTypeKind)),
            };

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            MethodBuilder method = type.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int)]);
            ILGenerator il = method.GetILGenerator();
            il.DeclareLocal(localType, pinned: true);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ret);
            MethodInfo created = type.CreateType().GetMethod("M");

            Assert.Equal(42, created.Invoke(null, [42]));
            Assert.True(created.GetMethodBody().LocalVariables[0].IsPinned);
            // No API returns a local's modifiers, so the test reads the local signature: LOCAL_SIG, the local count, then
            // the local. A local's own modifiers come before PINNED, since those of a by-ref can't follow it (LocalVarType
            // in docs/design/specs/Ecma-335-Augments.md); a by-ref's element type carries its own after BYREF.
            byte[] signature = created.Module.ResolveSignature(created.GetMethodBody().LocalSignatureMetadataToken);
            Assert.Equal([(byte)SignatureKind.LocalVariables, 1], signature[..2]);
            byte[] local = signature[2..];
            switch (localTypeKind)
            {
                case "ModifiedInt32":
                    Assert.Equal([(byte)SignatureTypeCode.Pinned, (byte)SignatureTypeCode.Int32], local[AssertModifiers(created.Module, local, 0)..]);
                    break;
                case "ByRefToModifiedInt32":
                    Assert.Equal([(byte)SignatureTypeCode.Pinned, (byte)SignatureTypeCode.ByReference], local[..2]);
                    Assert.Equal([(byte)SignatureTypeCode.Int32], local[AssertModifiers(created.Module, local, 2)..]);
                    break;
                case "ModifiedByRef":
                    Assert.Equal([(byte)SignatureTypeCode.Pinned, (byte)SignatureTypeCode.ByReference, (byte)SignatureTypeCode.Int32], local[AssertModifiers(created.Module, local, 0)..]);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(localTypeKind));
            }
        }

        // TypeDefOrRefOrSpecEncoded (ECMA-335 II.23.2.8): two tag bits pick the table (tag 3 is unused), the rest is the
        // row. The callers' tokens are one byte, a compressed integer with its high bit clear.
        private static Type ResolveSignatureToken(Module module, byte encoded)
        {
            Assert.Equal(0, encoded & 0x80);
            TableIndex table = (encoded & 3) switch
            {
                0 => TableIndex.TypeDef,
                1 => TableIndex.TypeRef,
                2 => TableIndex.TypeSpec,
                _ => throw new ArgumentOutOfRangeException(nameof(encoded)),
            };
            return module.ResolveType((int)table << 24 | (encoded >> 2));
        }

        private static void AssertModifiedInt32(Module module, byte[] blob, int offset)
        {
            Assert.Equal((byte)SignatureTypeCode.Int32, blob[AssertModifiers(module, blob, offset)]);
        }

        // Returns the offset after the modifiers. Each modifier's token takes one byte, as a new module's TypeRef rows
        // are below 32.
        private static int AssertModifiers(Module module, byte[] blob, int offset)
        {
            Assert.Equal((byte)SignatureTypeCode.RequiredModifier, blob[offset]);
            Assert.Equal(typeof(IsConst), ResolveSignatureToken(module, blob[offset + 1]));
            Assert.Equal((byte)SignatureTypeCode.OptionalModifier, blob[offset + 2]);
            Assert.Equal(typeof(IsLong), ResolveSignatureToken(module, blob[offset + 3]));
            return offset + 4;
        }

        private static void VerifyMethod(TypeBuilder type, MethodBuilder method, string name, MethodAttributes attributes, CallingConventions callingConvention, Type returnType, Type[] parameterTypes)
        {
            CallingConventions expectedCallingConvention = callingConvention;
            if ((attributes & MethodAttributes.Static) == 0)
            {
                expectedCallingConvention |= CallingConventions.HasThis;
            }

            Assert.Equal(type.AsType(), method.DeclaringType);
            Assert.Equal(name, method.Name);
            Assert.Equal(attributes, method.Attributes);
            Assert.Equal(expectedCallingConvention, method.CallingConvention);
            Assert.Equal(returnType ?? typeof(void), method.ReturnType);
        }
    }
}
