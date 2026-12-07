// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace System.Reflection.Emit.Tests
{
    public class TypeBuilderDefineFieldTests
    {
        public static IEnumerable<object[]> TestData()
        {
            yield return new object[] { "TestName", typeof(object), FieldAttributes.Public, FieldAttributes.Public };
            yield return new object[] { "A!?123C", typeof(int), FieldAttributes.Assembly, FieldAttributes.Assembly };
            yield return new object[] { "a\0b\0c", typeof(string), FieldAttributes.FamANDAssem, FieldAttributes.FamANDAssem };
            yield return new object[] { "\uD800\uDC00", Helpers.DynamicType(TypeAttributes.Public).AsType(), FieldAttributes.Family, FieldAttributes.Family };
            yield return new object[] { "\u043F\u0440\u0438\u0432\u0435\u0442", typeof(EmptyNonGenericInterface1), FieldAttributes.FamORAssem, FieldAttributes.FamORAssem };
            yield return new object[] { "Test Name With Spaces", typeof(EmptyEnum), FieldAttributes.Public, FieldAttributes.Public };
            yield return new object[] { "Test(N)ame", typeof(EmptyNonGenericClass), FieldAttributes.HasDefault, FieldAttributes.PrivateScope };
            yield return new object[] { "Test.Name", typeof(EmptyNonGenericStruct), FieldAttributes.HasFieldMarshal, FieldAttributes.PrivateScope };
            yield return new object[] { "Test/Name", typeof(EmptyGenericClass<int>), FieldAttributes.HasFieldRVA, FieldAttributes.PrivateScope };
            yield return new object[] { "Test-Name", typeof(EmptyGenericStruct<int>), FieldAttributes.Literal, FieldAttributes.Literal };
            yield return new object[] { "Test&Name", typeof(int), FieldAttributes.NotSerialized, FieldAttributes.NotSerialized };
            yield return new object[] { "Test^Name", typeof(int[]), FieldAttributes.PinvokeImpl, FieldAttributes.PinvokeImpl };
            yield return new object[] { "Test%Name", typeof(int).MakePointerType(), FieldAttributes.Private, FieldAttributes.Private };
            yield return new object[] { "Test$Name", typeof(EmptyGenericClass<>), FieldAttributes.PrivateScope, FieldAttributes.PrivateScope };
            yield return new object[] { "Test\"Name", typeof(int), FieldAttributes.Public, FieldAttributes.Public };
            yield return new object[] { "1Test'Name", typeof(int), FieldAttributes.RTSpecialName, FieldAttributes.PrivateScope };
            yield return new object[] { "#Test`Name", typeof(int), FieldAttributes.SpecialName, FieldAttributes.SpecialName };
            yield return new object[] { "42", typeof(int), FieldAttributes.Public | FieldAttributes.Static, FieldAttributes.Public | FieldAttributes.Static };
        }

        [Theory]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2389", TestRuntimes.Mono)]
        [MemberData(nameof(TestData))]
        public void DefineField(string name, Type fieldType, FieldAttributes attributes, FieldAttributes expectedAttributes)
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            FieldBuilder field = type.DefineField(name, fieldType, attributes);
            Assert.Equal(name, field.Name);
            Assert.Equal(fieldType, field.FieldType);
            Assert.Equal(expectedAttributes, field.Attributes);
            Assert.Equal(type.AsType(), field.DeclaringType);
            Assert.Equal(field.Module, field.Module);

            Type createdType = type.CreateType();
            Assert.Equal(type.AsType().GetFields(Helpers.AllFlags), createdType.GetFields(Helpers.AllFlags));

            FieldInfo fieldInfo = createdType.GetField(name, Helpers.AllFlags);
            Assert.Equal(type.AsType().GetField(name, Helpers.AllFlags), fieldInfo);

            if (fieldInfo != null)
            {
                // Verify MetadataToken
                Assert.Equal(field.MetadataToken, fieldInfo.MetadataToken);
                FieldInfo fieldFromToken = (FieldInfo)fieldInfo.Module.ResolveField(fieldInfo.MetadataToken);
                Assert.Equal(fieldInfo, fieldFromToken);
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
        [MemberData(nameof(TestData))]
        public void DefineFieldPersistedAssembly(string name, Type fieldType, FieldAttributes attributes, FieldAttributes expectedAttributes)
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilderAndTypeBuilder(out TypeBuilder type);
            FieldBuilder field = type.DefineField(name, fieldType, attributes);
            Assert.Equal(name, field.Name);
            Assert.Equal(fieldType, field.FieldType);
            Assert.Equal(expectedAttributes, field.Attributes);
            Assert.Equal(type.AsType(), field.DeclaringType);
            Assert.Equal(field.Module, field.Module);

            Type createdType = type.CreateType();
            Assert.Equal(type.AsType().GetFields(Helpers.AllFlags), createdType.GetFields(Helpers.AllFlags));

            using (var stream = new MemoryStream())
            using (MetadataLoadContext mlc = new MetadataLoadContext(new CoreMetadataAssemblyResolver()))
            {
                ab.Save(stream);
                createdType = mlc.LoadFromStream(stream).GetType("MyType");
                FieldInfo fieldInfo = createdType.GetField(name, Helpers.AllFlags);
                if (fieldInfo != null)
                {
                    Assert.Equal(name, fieldInfo.Name);
                    Assert.Equal(expectedAttributes, field.Attributes);
                }
            }
        }

        [Fact]
        public void DefineField_NameCollision()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            FieldBuilder field1 = type.DefineField("FieldName", typeof(int), FieldAttributes.Public);
            FieldBuilder field2 = type.DefineField("FieldName", typeof(int), FieldAttributes.Public);
            FieldBuilder field3 = type.DefineField("FieldName", typeof(string), FieldAttributes.Public);
            FieldBuilder field4 = type.DefineField("FieldName", typeof(string), FieldAttributes.Public);
            Type createdType = type.CreateType();

            FieldInfo[] fields = createdType.GetFields(Helpers.AllFlags);
            Assert.Equal(4, fields.Length);
            Assert.Equal("FieldName", fields[0].Name);
            Assert.Equal("FieldName", fields[1].Name);
            Assert.Equal("FieldName", fields[2].Name);
            Assert.Equal("FieldName", fields[3].Name);
            Assert.Throws<AmbiguousMatchException>(() => createdType.GetField("FieldName", Helpers.AllFlags));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
        public void DefineField_NameCollisionPersistedAssembly()
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilderAndTypeBuilder(out TypeBuilder type);
            FieldBuilder field1 = type.DefineField("FieldName", typeof(int), FieldAttributes.Public);
            FieldBuilder field2 = type.DefineField("FieldName", typeof(int), FieldAttributes.Public);
            FieldBuilder field3 = type.DefineField("FieldName", typeof(string), FieldAttributes.Public);
            type.CreateType();

            using (var stream = new MemoryStream())
            using (MetadataLoadContext mlc = new MetadataLoadContext(new CoreMetadataAssemblyResolver()))
            {
                ab.Save(stream);
                Type createdType = mlc.LoadFromStream(stream).GetType("MyType");
                FieldInfo[] fields = createdType.GetFields(Helpers.AllFlags);
                Assert.Equal(3, fields.Length);
                Assert.Equal("FieldName", fields[0].Name);
                Assert.Equal("FieldName", fields[1].Name);
                Assert.Throws<AmbiguousMatchException>(() => createdType.GetField("FieldName", Helpers.AllFlags));
            }
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2389", TestRuntimes.Mono)]
        public void DefineField_65536Fields()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            for (int i = 0; i < 65536; i++)
            {
                type.DefineField($"F_{i}", typeof(int), FieldAttributes.Public);
            }

            // System.TypeLoadException : Internal limitation: too many fields.
            Assert.Throws<TypeLoadException>(() => type.CreateType());
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
        public void DefineField_65536FieldsPersistedAssembly()
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilderAndTypeBuilder(out TypeBuilder type);
            for (int i = 0; i < 65536; i++)
            {
                type.DefineField($"F_{i}", typeof(int), FieldAttributes.Public);
            }
            type.CreateType();

            using (var stream = new MemoryStream())
            using (MetadataLoadContext mlc = new MetadataLoadContext(new CoreMetadataAssemblyResolver()))
            {
                ab.Save(stream);
                Type createdType = mlc.LoadFromStream(stream).GetType("MyType");
                FieldInfo[] fields = createdType.GetFields(Helpers.AllFlags);
                Assert.Equal(65536, fields.Length);
                Assert.Equal("F_65535", fields[65535].Name);
            }
        }

        [Fact]
        public void DefineFieldMethod_LongName()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineField(Helpers.s_512Chars, typeof(int), FieldAttributes.Public);
            type.DefineMethod(Helpers.s_512Chars, MethodAttributes.Public, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);

            Type createdType = type.CreateType();
            FieldInfo field = createdType.GetField(Helpers.s_512Chars);
            Assert.Equal(Helpers.s_512Chars, field.Name);
            MethodInfo method = createdType.GetMethod(Helpers.s_512Chars);
            Assert.Equal(Helpers.s_512Chars, method.Name);
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
        public void DefineFieldMethod_LongNamePersistedAssembly()
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilderAndTypeBuilder(out TypeBuilder type);
            type.DefineField(Helpers.s_512Chars, typeof(int), FieldAttributes.Public);
            type.DefineMethod(Helpers.s_512Chars, MethodAttributes.Public, typeof(void), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
            type.CreateType();
            using (var stream = new MemoryStream())
            using (MetadataLoadContext mlc = new MetadataLoadContext(new CoreMetadataAssemblyResolver()))
            {
                ab.Save(stream);
                Type createdType = mlc.LoadFromStream(stream).GetType("MyType");
                FieldInfo field = createdType.GetField(Helpers.s_512Chars);
                Assert.Equal(Helpers.s_512Chars, field.Name);
                MethodInfo method = createdType.GetMethod(Helpers.s_512Chars);
                Assert.Equal(Helpers.s_512Chars, method.Name);
            }
        }

        [Fact]
        public void DefineField_CalledTwice_Works()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineField("Name", typeof(int), FieldAttributes.Public);
            type.DefineField("Name", typeof(int), FieldAttributes.Public);

            Type createdType = type.CreateType();
            FieldInfo[] fields = createdType.GetFields();
            Assert.Equal(2, fields.Length);
            Assert.Equal(fields[0].Name, fields[1].Name);
        }

        [Fact]
        public void DefineField_NullFieldName_ThrowsArgumentNullException()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            AssertExtensions.Throws<ArgumentNullException>("fieldName", () => type.DefineField(null, typeof(int), FieldAttributes.Public));
        }

        [Fact]
        public void DefineField_TypeAlreadyCreated_ThrowsInvalidOperationException()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.CreateTypeInfo();

            Assert.Throws<InvalidOperationException>(() => type.DefineField("Name", typeof(int), FieldAttributes.Public));
        }

        [Theory]
        [InlineData("")]
        [InlineData("\0")]
        [InlineData("\0TestName")]
        public void DefineField_InvalidFieldName_ThrowsArgumentException(string fieldName)
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            AssertExtensions.Throws<ArgumentException>("fieldName", () => type.DefineField(fieldName, typeof(int), FieldAttributes.Public));
        }

        [Fact]
        public void DefineField_NullFieldType_ThrowsArgumentNullException()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            AssertExtensions.Throws<ArgumentNullException>("type", () => type.DefineField("Name", null, FieldAttributes.Public));
        }

        [Fact]
        public void DefineField_VoidFieldType_ThrowsArgumentException()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            AssertExtensions.Throws<ArgumentException>(null, () => type.DefineField("Name", typeof(void), FieldAttributes.Public));
        }

        [Theory]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2389", TestRuntimes.Mono)]
        [InlineData((FieldAttributes)(-1), (FieldAttributes)(-38145))]
        [InlineData(FieldAttributes.FieldAccessMask, FieldAttributes.FieldAccessMask)]
        [InlineData((FieldAttributes)int.MaxValue, (FieldAttributes)2147445503)]
        public void DefineField_InvalidFieldAttributes_ThrowsTypeLoadExceptionOnCreation(FieldAttributes attributes, FieldAttributes expected)
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            FieldBuilder field = type.DefineField("Name", typeof(int), attributes);
            Assert.Equal(expected, field.Attributes);

            Assert.Throws<TypeLoadException>(() => type.CreateTypeInfo());
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2389", TestRuntimes.Mono)]
        public void DefineField_DynamicFieldTypeNotCreated_ThrowsTypeLoadException()
        {
            ModuleBuilder module = Helpers.DynamicModule();
            TypeBuilder type = module.DefineType("Name", TypeAttributes.Public);
            TypeBuilder fieldType = module.DefineType("FieldType", TypeAttributes.Public);
            type.DefineField("Name", fieldType.AsType(), FieldAttributes.Public);

            Type createdType = type.CreateType();
            FieldInfo field = createdType.GetField("Name");
            Assert.Throws<TypeLoadException>(() => field.FieldType);

            Type createdFieldType = fieldType.CreateType();
            Assert.Equal(createdFieldType, field.FieldType);
        }

        [Fact]
        public void DefineByRefField_Class_ThrowsTypeLoadExceptionOnCreation()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineField("Name", typeof(int).MakeByRefType(), FieldAttributes.Public);

            Assert.Throws<TypeLoadException>(() => type.CreateTypeInfo());
        }

        [Fact]
        public void DefineByRefField_ValueType_NonByRefLike_ThrowsTypeLoadExceptionOnCreation()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public, baseType: typeof(ValueType));
            type.DefineField("Name", typeof(int).MakeByRefType(), FieldAttributes.Public);

            Assert.Throws<TypeLoadException>(() => type.CreateTypeInfo());
        }

        [Fact]
        public void DefineByRefField_ValueType_ByRefLike()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public, baseType: typeof(ValueType));

            // Define type to be ByRefLike
            CustomAttributeBuilder ca = new(typeof(IsByRefLikeAttribute).GetConstructors()[0], new object[] { });
            type.SetCustomAttribute(ca);

            type.DefineField("Name", typeof(int).MakeByRefType(), FieldAttributes.Public);

            Type createdType = type.CreateType();
            FieldInfo[] fields = createdType.GetFields();
            Assert.Equal(1, fields.Length);
            Assert.True(fields[0].FieldType.IsByRef);
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/45152")]
        public void Instantiate_ValueType_With_ByRefField()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public, baseType: typeof(ValueType));

            // Define type to be ByRefLike
            CustomAttributeBuilder ca = new(typeof(IsByRefLikeAttribute).GetConstructors()[0], new object[] { });
            type.SetCustomAttribute(ca);

            var field = type.DefineField("Name", typeof(int).MakeByRefType(), FieldAttributes.Public);

            var ctor = type.DefineConstructor(MethodAttributes.Public, CallingConventions.HasThis, new Type[] { typeof(string) });
            {
                ILGenerator il = ctor.GetILGenerator();
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldarga_S, 1);
                il.Emit(OpCodes.Stfld, field);
                il.Emit(OpCodes.Ret);
            }

            Type createdType = type.CreateType();

            var ctorToCall = createdType.GetConstructor(BindingFlags.Public | BindingFlags.Instance, new[] { typeof(string) });
            var str = "12345";
            ctorToCall.Invoke(new[] { str });
        }

        [Fact]
        public void DefineField_ModifiedSignatureType_ModifiersRoundTrip()
        {
            Type fieldType = Type.MakeModifiedSignatureType(typeof(int), [typeof(IsVolatile), typeof(IsConst)], [typeof(IsLong)]);

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineField("F", fieldType, FieldAttributes.Public | FieldAttributes.Static);
            FieldInfo field = type.CreateType().GetField("F");

            Assert.Equal(typeof(int), field.FieldType);
            Assert.Equal([typeof(IsVolatile), typeof(IsConst)], field.GetModifiedFieldType().GetRequiredCustomModifiers());
            Assert.Equal([typeof(IsLong)], field.GetModifiedFieldType().GetOptionalCustomModifiers());
        }

        public sealed class VolatileEnumField
        {
            public volatile DayOfWeek Value;
        }

        [Theory]
        [InlineData("SignatureModifiedInt32")]
        [InlineData("SignatureModifiedEnum")]
        [InlineData("ReflectedModifiedEnum")]
        public void DefineField_TypeDelegatorOverModifiedType_ModifiersRoundTrip(string modifiedTypeKind)
        {
            // A modified type throws from BaseType, which IsEnum reads, and a signature type also from Module, so the
            // delegator is unwrapped without reading them, over an enum too.
            Type modifiedType = modifiedTypeKind switch
            {
                "SignatureModifiedInt32" => Type.MakeModifiedSignatureType(typeof(int), [typeof(IsVolatile)], [typeof(IsLong)]),
                "SignatureModifiedEnum" => Type.MakeModifiedSignatureType(typeof(DayOfWeek), [typeof(IsVolatile)], [typeof(IsLong)]),
                "ReflectedModifiedEnum" => typeof(VolatileEnumField).GetField(nameof(VolatileEnumField.Value)).GetModifiedFieldType(),
                _ => throw new ArgumentOutOfRangeException(nameof(modifiedTypeKind)),
            };
            Type[] expectedOptionalModifiers = modifiedTypeKind == "ReflectedModifiedEnum" ? [] : [typeof(IsLong)];

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineField("F", new TypeDelegator(modifiedType), FieldAttributes.Public | FieldAttributes.Static);
            FieldInfo field = type.CreateType().GetField("F");

            Assert.Equal(modifiedTypeKind == "SignatureModifiedInt32" ? typeof(int) : typeof(DayOfWeek), field.FieldType);
            Assert.Equal([typeof(IsVolatile)], field.GetModifiedFieldType().GetRequiredCustomModifiers());
            Assert.Equal(expectedOptionalModifiers, field.GetModifiedFieldType().GetOptionalCustomModifiers());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DefineField_EnumTypeBuilderFieldType_WritesEnumType(bool valueFieldFirst)
        {
            // An enum TypeBuilder's UnderlyingSystemType is its underlying type, or throws before its value__ field, so
            // the field's type is read as the builder itself.
            ModuleBuilder module = Helpers.DynamicModule();
            TypeBuilder enumType = module.DefineType("E", TypeAttributes.Public | TypeAttributes.Sealed, typeof(Enum));
            if (valueFieldFirst)
            {
                enumType.DefineField("value__", typeof(int), FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName);
            }

            TypeBuilder type = module.DefineType("C", TypeAttributes.Public);
            type.DefineField("F", enumType, FieldAttributes.Public | FieldAttributes.Static);
            if (!valueFieldFirst)
            {
                enumType.DefineField("value__", typeof(int), FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName);
            }

            Type createdEnum = enumType.CreateType();
            FieldInfo field = type.CreateType().GetField("F");

            Assert.Equal(createdEnum, field.FieldType);
        }

        [Theory]
        [InlineData("TypeDelegatorOverEnumTypeBuilder")]
        [InlineData("TypeDelegatorOverEnumTypeBuilderBeforeValueField")]
        [InlineData("TypeDelegatorOverEnumBuilder")]
        [InlineData("TypeDelegatorOverNestedEnumTypeBuilder")]
        [InlineData("UserTypeOverEnumTypeBuilder")]
        [InlineData("TypeDelegatorOverNestedRuntimeEnum")]
        public void DefineField_WrapperOverEnum_WritesEnumType(string fieldTypeKind)
        {
            // A runtime enum builder's UnderlyingSystemType is its underlying type, and a wrapper may forward it, so a
            // wrapper is read as the type its name and module report.
            ModuleBuilder module = Helpers.DynamicModule();
            TypeBuilder enumTypeBuilder = module.DefineType("E", TypeAttributes.Public | TypeAttributes.Sealed, typeof(Enum));
            EnumBuilder enumBuilder = module.DefineEnum("G", TypeAttributes.Public, typeof(int));
            TypeBuilder outer = module.DefineType("Outer", TypeAttributes.Public);
            TypeBuilder nestedEnum = outer.DefineNestedType("N", TypeAttributes.NestedPublic | TypeAttributes.Sealed, typeof(Enum));
            DefineValueField(nestedEnum);
            if (fieldTypeKind != "TypeDelegatorOverEnumTypeBuilderBeforeValueField")
            {
                DefineValueField(enumTypeBuilder);
            }

            Type fieldType = fieldTypeKind switch
            {
                // Before value__, the builder's UnderlyingSystemType throws.
                "TypeDelegatorOverEnumTypeBuilder" or "TypeDelegatorOverEnumTypeBuilderBeforeValueField" => new TypeDelegator(enumTypeBuilder),
                "TypeDelegatorOverEnumBuilder" => new TypeDelegator(enumBuilder),
                // TypeDelegator doesn't override DeclaringType, so by its name alone the type reads as a top-level one.
                "TypeDelegatorOverNestedEnumTypeBuilder" => new TypeDelegator(nestedEnum),
                // Not a TypeDelegator: reports only the builder's FullName, Module and UnderlyingSystemType.
                "UserTypeOverEnumTypeBuilder" => new NamingType(enumTypeBuilder),
                // A runtime type's UnderlyingSystemType is itself, enclosing type included.
                "TypeDelegatorOverNestedRuntimeEnum" => new TypeDelegator(typeof(Environment.SpecialFolder)),
                _ => throw new ArgumentOutOfRangeException(nameof(fieldTypeKind)),
            };

            TypeBuilder type = module.DefineType("C", TypeAttributes.Public);
            type.DefineField("F", fieldType, FieldAttributes.Public | FieldAttributes.Static);
            if (fieldTypeKind == "TypeDelegatorOverEnumTypeBuilderBeforeValueField")
            {
                DefineValueField(enumTypeBuilder);
            }

            Type createdEnumTypeBuilder = enumTypeBuilder.CreateType();
            Type createdEnumBuilder = enumBuilder.CreateType();
            outer.CreateType();
            Type createdNestedEnum = nestedEnum.CreateType();
            FieldInfo field = type.CreateType().GetField("F");

            Type expected = fieldTypeKind switch
            {
                "TypeDelegatorOverEnumBuilder" => createdEnumBuilder,
                "TypeDelegatorOverNestedEnumTypeBuilder" => createdNestedEnum,
                "TypeDelegatorOverNestedRuntimeEnum" => typeof(Environment.SpecialFolder),
                _ => createdEnumTypeBuilder,
            };
            Assert.Equal(expected, field.FieldType);

            static void DefineValueField(TypeBuilder enumType) =>
                enumType.DefineField("value__", typeof(int), FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName);
        }

        [Fact]
        public void GetFieldSigHelper_TypeDelegatorOverEnumTypeBuilderOfAnotherAssembly_WritesThatEnum()
        {
            // The enum builder is found in its own assembly's module, not in the signature's, which has a type of the
            // same name; the builder's UnderlyingSystemType is the underlying type. The builder's own signature and
            // token are the expected ones.
            TypeBuilder otherEnum = Helpers.DynamicModule("OtherAssembly").DefineType("E", TypeAttributes.Public | TypeAttributes.Sealed, typeof(Enum));
            otherEnum.DefineField("value__", typeof(int), FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RTSpecialName);
            ModuleBuilder module = Helpers.DynamicModule();
            module.DefineType("E", TypeAttributes.Public);
            Type wrapper = new TypeDelegator(otherEnum);

            SignatureHelper builderSignature = SignatureHelper.GetFieldSigHelper(module);
            builderSignature.AddArgument(otherEnum);
            SignatureHelper wrapperSignature = SignatureHelper.GetFieldSigHelper(module);
            wrapperSignature.AddArgument(wrapper);

            Assert.Equal(builderSignature.GetSignature(), wrapperSignature.GetSignature());
            Assert.Equal(module.GetTypeMetadataToken(otherEnum), module.GetTypeMetadataToken(wrapper));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsMultithreadingSupported))]
        public void GetTypeMetadataToken_TypeDelegatorsOverEachOthersBuilders_DoNotDeadlock()
        {
            // Each call holds its own assembly's lock while it reads the wrapper's FullName, where the two calls meet, and
            // then finds the builder in the other assembly's module.
            ModuleBuilder firstModule = Helpers.DynamicModule("FirstAssembly");
            ModuleBuilder secondModule = Helpers.DynamicModule("SecondAssembly");
            TypeBuilder first = firstModule.DefineType("First", TypeAttributes.Public);
            TypeBuilder second = secondModule.DefineType("Second", TypeAttributes.Public);
            using Barrier barrier = new Barrier(2);

            Task<int> firstToken = Task.Run(() => firstModule.GetTypeMetadataToken(new MeetingTypeDelegator(second, barrier)));
            Task<int> secondToken = Task.Run(() => secondModule.GetTypeMetadataToken(new MeetingTypeDelegator(first, barrier)));

            Assert.True(Task.WaitAll([firstToken, secondToken], TimeSpan.FromSeconds(30)), "The two lookups did not finish within 30 seconds.");
            Assert.Equal(firstModule.GetTypeMetadataToken(second), firstToken.Result);
            Assert.Equal(secondModule.GetTypeMetadataToken(first), secondToken.Result);
        }

        // Waits in its first FullName read until the other thread reads its own, at most 30 seconds.
        private sealed class MeetingTypeDelegator(Type type, Barrier barrier) : TypeDelegator(type)
        {
            private int _read;

            public override string? FullName
            {
                get
                {
                    if (Interlocked.Exchange(ref _read, 1) == 0)
                        barrier.SignalAndWait(TimeSpan.FromSeconds(30));

                    return base.FullName;
                }
            }
        }

        [Fact]
        public void DefineField_ArrayOfInstantiationOverModifiedType_ModifiersRoundTrip()
        {
            // The array's and the instantiation's FullName read the modified type argument's DeclaringType, which throws.
            Type modifiedEnum = typeof(VolatileEnumField).GetField(nameof(VolatileEnumField.Value)).GetModifiedFieldType();

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineField("F", typeof(List<>).MakeGenericType(modifiedEnum).MakeArrayType(), FieldAttributes.Public | FieldAttributes.Static);
            FieldInfo field = type.CreateType().GetField("F");

            Assert.Equal(typeof(List<DayOfWeek>[]), field.FieldType);
            Assert.Equal([typeof(IsVolatile)], field.GetModifiedFieldType().GetElementType().GetGenericArguments()[0].GetRequiredCustomModifiers());
        }

        [Theory]
        [InlineData("ModifiedVoid")]
        [InlineData("ReflectedModifiedVoid")]
        [InlineData("TypeDelegatorOverVoid")]
        public void DefineField_TypeOverVoid_ThrowsArgumentException(string fieldTypeKind)
        {
            Type fieldType = fieldTypeKind switch
            {
                "ModifiedVoid" => Type.MakeModifiedSignatureType(typeof(void), [typeof(IsConst)], null),
                "ReflectedModifiedVoid" => ReturnTypeOfMethodReturningModifiedVoid(),
                "TypeDelegatorOverVoid" => new TypeDelegator(typeof(void)),
                _ => throw new ArgumentOutOfRangeException(nameof(fieldTypeKind)),
            };

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            AssertExtensions.Throws<ArgumentException>(null, () => type.DefineField("F", fieldType, FieldAttributes.Public | FieldAttributes.Static));
            AssertExtensions.Throws<ArgumentException>(null, () => type.DefineField("F", fieldType, null, null, FieldAttributes.Public | FieldAttributes.Static));

            static Type ReturnTypeOfMethodReturningModifiedVoid()
            {
                TypeBuilder source = Helpers.DynamicType(TypeAttributes.Public);
                source.DefineMethod("M", MethodAttributes.Public | MethodAttributes.Static, Type.MakeModifiedSignatureType(typeof(void), [typeof(IsConst)], null), Type.EmptyTypes).GetILGenerator().Emit(OpCodes.Ret);
                return source.CreateType().GetMethod("M").ReturnParameter.GetModifiedParameterType();
            }
        }

        public static IEnumerable<object[]> InvalidCustomModifiers_TestData()
        {
            string[] modifierKinds =
            [
                "Array", "Pointer", "ByRef", "GenericTypeDefinition", "GenericTypeParameter",
                "TypeDelegatorOverGenericTypeDefinition", "TypeDelegatorOverGenericTypeParameter", "UserTypeOverArray",
                "UserTypeReportingElementType", "UserTypeReportingGenericParameter",
            ];
            foreach (string modifierKind in modifierKinds)
            {
                foreach (string position in (string[])["Required", "Optional", "ElementRequired", "ElementOptional"])
                {
                    yield return [modifierKind, position];
                }
            }
        }

        // The checks read both the modifier and the type its token names. The three wrappers don't report the members
        // the checks read on the type they stand for: TypeDelegator doesn't override IsGenericType or
        // IsGenericParameter, which ContainsGenericParameters reads, and ProjectingType reports no element type.
        // ShapeReportingType reports what its UnderlyingSystemType lacks, so only the checks on the modifier reject it.
        private static Type InvalidCustomModifier(string modifierKind) => modifierKind switch
        {
            "Array" => typeof(int[]),
            "Pointer" => typeof(int).MakePointerType(),
            "ByRef" => typeof(int).MakeByRefType(),
            "GenericTypeDefinition" => typeof(List<>),
            "GenericTypeParameter" => typeof(List<>).GetGenericArguments()[0],
            "TypeDelegatorOverGenericTypeDefinition" => new TypeDelegator(typeof(List<>)),
            "TypeDelegatorOverGenericTypeParameter" => new TypeDelegator(typeof(List<>).GetGenericArguments()[0]),
            "UserTypeOverArray" => new ProjectingType(typeof(int[])),
            "UserTypeReportingElementType" => new ShapeReportingType(reportsElementType: true),
            "UserTypeReportingGenericParameter" => new ShapeReportingType(reportsElementType: false),
            _ => throw new ArgumentOutOfRangeException(nameof(modifierKind)),
        };

        // Breaks the Type contract: it reports an element type or a generic parameter that its UnderlyingSystemType,
        // Int32, doesn't have.
        private sealed class ShapeReportingType(bool reportsElementType) : NonRuntimeType
        {
            public override Type UnderlyingSystemType => typeof(int);
            public override bool IsGenericParameter => !reportsElementType;
            public override Type GetElementType() => reportsElementType ? typeof(int) : null;
            protected override bool HasElementTypeImpl() => reportsElementType;
        }

        [Theory]
        [MemberData(nameof(InvalidCustomModifiers_TestData))]
        public void DefineField_ModifiedSignatureTypeWithInvalidModifier_ThrowsArgumentException(string modifierKind, string position)
        {
            Type[] modifiers = [InvalidCustomModifier(modifierKind)];
            // An element type's modifiers are written by another call than the field type's.
            Type fieldType = position switch
            {
                "Required" => Type.MakeModifiedSignatureType(typeof(int), modifiers, null),
                "Optional" => Type.MakeModifiedSignatureType(typeof(int), null, modifiers),
                "ElementRequired" => Type.MakeModifiedSignatureType(typeof(int), modifiers, null).MakeArrayType(),
                "ElementOptional" => Type.MakeModifiedSignatureType(typeof(int), null, modifiers).MakeArrayType(),
                _ => throw new ArgumentOutOfRangeException(nameof(position)),
            };

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            AssertExtensions.Throws<ArgumentException>(null, () => type.DefineField("F", fieldType, FieldAttributes.Public | FieldAttributes.Static));
        }

        [Theory]
        [InlineData("TypeDelegatorOverGenericTypeDefinition", false)]
        [InlineData("TypeDelegatorOverGenericTypeDefinition", true)]
        [InlineData("TypeDelegatorOverGenericTypeParameter", false)]
        [InlineData("TypeDelegatorOverGenericTypeParameter", true)]
        [InlineData("UserTypeOverArray", false)]
        [InlineData("UserTypeOverArray", true)]
        [InlineData("UserTypeReportingElementType", false)]
        [InlineData("UserTypeReportingElementType", true)]
        [InlineData("UserTypeReportingGenericParameter", false)]
        [InlineData("UserTypeReportingGenericParameter", true)]
        public void DefineField_ModifierArrayWithNonRuntimeInvalidModifier_ThrowsArgumentException(string modifierKind, bool isOptional)
        {
            Type[] modifiers = [InvalidCustomModifier(modifierKind)];

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            AssertExtensions.Throws<ArgumentException>(isOptional ? "optionalCustomModifiers" : "requiredCustomModifiers",
                () => type.DefineField("F", typeof(int), isOptional ? null : modifiers, isOptional ? modifiers : null, FieldAttributes.Public | FieldAttributes.Static));
        }

        public static IEnumerable<object[]> WrapperOverModifier_TestData()
        {
            foreach (string wrapperKind in (string[])["TypeDelegator", "UserType"])
            {
                foreach (string position in (string[])["Required", "Optional", "RequiredArray", "OptionalArray"])
                {
                    yield return [wrapperKind, position];
                }
            }
        }

        [Theory]
        [MemberData(nameof(WrapperOverModifier_TestData))]
        public void DefineField_WrapperOverModifier_WritesItsUnmodifiedType(string wrapperKind, string position)
        {
            Type[] modifiers = wrapperKind switch
            {
                "TypeDelegator" => [new TypeDelegator(typeof(IsConst))],
                "UserType" => [new ProjectingType(typeof(IsConst))],
                _ => throw new ArgumentOutOfRangeException(nameof(wrapperKind)),
            };

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            FieldAttributes attributes = FieldAttributes.Public | FieldAttributes.Static;
            _ = position switch
            {
                "Required" => type.DefineField("F", Type.MakeModifiedSignatureType(typeof(int), modifiers, null), attributes),
                "Optional" => type.DefineField("F", Type.MakeModifiedSignatureType(typeof(int), null, modifiers), attributes),
                "RequiredArray" => type.DefineField("F", typeof(int), modifiers, null, attributes),
                "OptionalArray" => type.DefineField("F", typeof(int), null, modifiers, attributes),
                _ => throw new ArgumentOutOfRangeException(nameof(position)),
            };
            Type created = type.CreateType().GetField("F").GetModifiedFieldType();

            bool isOptional = position.StartsWith("Optional", StringComparison.Ordinal);
            Assert.Equal([typeof(IsConst)], isOptional ? created.GetOptionalCustomModifiers() : created.GetRequiredCustomModifiers());
            Assert.Empty(isOptional ? created.GetRequiredCustomModifiers() : created.GetOptionalCustomModifiers());
        }

        // Breaks the Type contract: one of its modifier arrays holds null.
        private sealed class NullModifierType(bool isOptional) : TypeDelegator(typeof(int))
        {
            public override Type[] GetRequiredCustomModifiers() => isOptional ? [] : [null];
            public override Type[] GetOptionalCustomModifiers() => isOptional ? [null] : [];
        }

        [Theory]
        [InlineData(false, "FieldType")]
        [InlineData(true, "FieldType")]
        [InlineData(false, "TypeArgument")]
        [InlineData(true, "TypeArgument")]
        public void DefineField_TypeWithNullModifier_ThrowsArgumentNullException(bool isOptional, string position)
        {
            Type modifiedType = new NullModifierType(isOptional);
            // A type argument's modifiers are written by another call than the field type's.
            Type fieldType = position switch
            {
                "FieldType" => modifiedType,
                "TypeArgument" => Type.MakeGenericSignatureType(typeof(List<>), modifiedType),
                _ => throw new ArgumentOutOfRangeException(nameof(position)),
            };

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            AssertExtensions.Throws<ArgumentNullException>(null, () => type.DefineField("F", fieldType, FieldAttributes.Public | FieldAttributes.Static));
        }

        [Theory]
        [InlineData("TypeBuilder")]
        [InlineData("Guid")]
        [InlineData("Array")]
        [InlineData("VoidPointer")]
        [InlineData("Enum")]
        public void DefineField_ModifiedNonPrimitiveSignatureType_ModifiersRoundTrip(string unmodifiedTypeKind)
        {
            ModuleBuilder module = Helpers.DynamicModule();
            TypeBuilder holder = module.DefineType("Holder", TypeAttributes.Public);
            Type unmodifiedType = unmodifiedTypeKind switch
            {
                "TypeBuilder" => holder,
                "Guid" => typeof(Guid),
                "Array" => typeof(int[]),
                // A pointer to void is a valid field type; void itself is rejected.
                "VoidPointer" => typeof(void).MakePointerType(),
                "Enum" => typeof(DayOfWeek),
                _ => throw new ArgumentOutOfRangeException(nameof(unmodifiedTypeKind)),
            };
            TypeBuilder type = module.DefineType("C", TypeAttributes.Public);
            type.DefineField("F", Type.MakeModifiedSignatureType(unmodifiedType, [typeof(IsConst)], null), FieldAttributes.Public | FieldAttributes.Static);

            Type createdHolder = holder.CreateType();
            FieldInfo field = type.CreateType().GetField("F");

            Assert.Equal(unmodifiedTypeKind == "TypeBuilder" ? createdHolder : unmodifiedType, field.FieldType);
            Assert.Equal([typeof(IsConst)], field.GetModifiedFieldType().GetRequiredCustomModifiers());
        }

        [Fact]
        public void DefineField_ModifiedCustomModifier_WritesUnmodifiedModifier()
        {
            // A custom modifier is written as its unmodified type's token: IsConst's TypeRef has no place for IsVolatile.
            Type modifier = Type.MakeModifiedSignatureType(typeof(IsConst), [typeof(IsVolatile)], null);

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineField("F", typeof(int), [modifier], null, FieldAttributes.Public | FieldAttributes.Static);
            FieldInfo field = type.CreateType().GetField("F");

            Assert.Equal([typeof(IsConst)], field.GetModifiedFieldType().GetRequiredCustomModifiers());
        }

        // Implements only Type's abstract members, so it reports no element or type argument types, and its
        // IsConstructedGenericType throws.
        private sealed class ProjectingType(Type underlyingSystemType) : NonRuntimeType
        {
            public override Type UnderlyingSystemType => underlyingSystemType;
        }

        // Forwards only the FullName, Module and UnderlyingSystemType of the type it wraps; its other members are
        // NonRuntimeType's.
        private sealed class NamingType(Type type) : NonRuntimeType
        {
            public override string FullName => type.FullName;
            public override Module Module => type.Module;
            public override Type UnderlyingSystemType => type.UnderlyingSystemType;
        }

        [Theory]
        [InlineData("UserTypeOverInt32")]
        [InlineData("UserTypeOverArray")]
        [InlineData("TypeDelegatorOverGeneric")]
        public void DefineField_TypeNotReportingItsShape_WritesUnderlyingSystemType(string fieldTypeKind)
        {
            Type fieldType = fieldTypeKind switch
            {
                "UserTypeOverInt32" => new ProjectingType(typeof(int)),
                "UserTypeOverArray" => new ProjectingType(typeof(int[])),
                // TypeDelegator doesn't override IsGenericType.
                "TypeDelegatorOverGeneric" => new TypeDelegator(typeof(List<int>)),
                _ => throw new ArgumentOutOfRangeException(nameof(fieldTypeKind)),
            };

            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            type.DefineField("F", fieldType, FieldAttributes.Public | FieldAttributes.Static);

            Assert.Equal(fieldType.UnderlyingSystemType, type.CreateType().GetField("F").FieldType);
        }

        [Fact]
        public void GetField_TypeNotCreated_ThrowsNotSupportedException()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            Assert.Throws<NotSupportedException>(() => type.AsType().GetField("Any"));
        }

        [Fact]
        public void GetFields_TypeNotCreated_ThrowsNotSupportedException()
        {
            TypeBuilder type = Helpers.DynamicType(TypeAttributes.Public);
            Assert.Throws<NotSupportedException>(() => type.AsType().GetFields());
        }
    }
}
