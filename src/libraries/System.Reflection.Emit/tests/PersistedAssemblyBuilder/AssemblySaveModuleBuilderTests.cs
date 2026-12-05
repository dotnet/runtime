// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

namespace System.Reflection.Emit.Tests
{
    [ConditionalClass(typeof(PlatformDetection), nameof(PlatformDetection.HasAssemblyFiles))]
    public class AssemblySaveModuleBuilderTests
    {
        private const int FirstStandaloneSignatureToken = 0x11000001; // StandAloneSig table, row 1

        [Fact]
        public void DefineGlobalMethodAndCreateGlobalFunctionsTest()
        {
            using (TempFile file = TempFile.Create())
            {
                PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));
                ModuleBuilder module = ab.DefineDynamicModule("MyModule");
                MethodBuilder method = module.DefineGlobalMethod("TestMethod", MethodAttributes.Static | MethodAttributes.Public, null, null);
                ILGenerator ilGenerator = method.GetILGenerator();
                ilGenerator.EmitWriteLine("Hello World from global method.");
                ilGenerator.Emit(OpCodes.Ret);

                MethodBuilder method2 = module.DefineGlobalMethod("MyMethod", MethodAttributes.Static | MethodAttributes.Public, CallingConventions.Standard, typeof(int), [typeof(string), typeof(int)]);
                ilGenerator = method2.GetILGenerator();
                ilGenerator.Emit(OpCodes.Ldarg_0);
                ilGenerator.Emit(OpCodes.Call, typeof(Console).GetMethod("WriteLine", [typeof(string)]));
                ilGenerator.Emit(OpCodes.Ldarg_1);
                ilGenerator.Emit(OpCodes.Ret);

                module.CreateGlobalFunctions();
                Assert.Null(method.DeclaringType);
                Assert.Equal(typeof(void), method.ReturnType);
                Assert.Equal(method, module.GetMethod("TestMethod"));
                Assert.Equal(method2, module.GetMethod("MyMethod", [typeof(string), typeof(int)]));
                Assert.Equal(2, module.GetMethods().Length);

                ab.Save(file.Path);

                using (MetadataLoadContext mlc = new MetadataLoadContext(new CoreMetadataAssemblyResolver()))
                {
                    Assembly assemblyFromDisk = mlc.LoadFromAssemblyPath(file.Path);
                    MethodInfo globalMethod1 = assemblyFromDisk.ManifestModule.GetMethod("TestMethod");
                    Assert.NotNull(globalMethod1);
                    Assert.True(globalMethod1.IsStatic);
                    Assert.True(globalMethod1.IsPublic);
                    Assert.Equal(0, globalMethod1.GetParameters().Length);
                    Assert.Equal(method.ReturnType.FullName, globalMethod1.ReturnType.FullName);
                    Assert.NotNull(globalMethod1.DeclaringType);

                    MethodInfo globalMethod2 = assemblyFromDisk.ManifestModule.GetMethod("MyMethod");
                    Assert.NotNull(globalMethod2);
                    Assert.True(globalMethod2.IsStatic);
                    Assert.True(globalMethod2.IsPublic);
                    Assert.Equal(2, globalMethod2.GetParameters().Length);
                    Assert.Equal(method.ReturnType.FullName, globalMethod1.ReturnType.FullName);
                    Assert.Equal("<Module>", globalMethod2.DeclaringType.Name);
                }
            }
        }

        [Fact]
        public void DefineGlobalMethodAndCreateGlobalFunctions_Validations()
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));
            ModuleBuilder module = ab.DefineDynamicModule("MyModule");
            Assert.Throws<ArgumentException>(() => module.DefineGlobalMethod("TestMethod", MethodAttributes.Public, null, null)); // must be static
            MethodBuilder method = module.DefineGlobalMethod("TestMethod", MethodAttributes.Static | MethodAttributes.Public, null, null);
            ILGenerator ilGenerator = method.GetILGenerator();
            ilGenerator.EmitWriteLine("Hello World from global method.");
            ilGenerator.Emit(OpCodes.Ret);

            Assert.Throws<NotSupportedException>(() => module.GetMethod("TestMethod")); // not supported when not created
            Assert.Throws<NotSupportedException>(() => module.GetMethods());
            module.CreateGlobalFunctions();

            Assert.Null(method.DeclaringType);
            Assert.Throws<InvalidOperationException>(() => module.CreateGlobalFunctions()); // already created
            Assert.Throws<InvalidOperationException>(() => module.DefineGlobalMethod("TestMethod2", MethodAttributes.Static | MethodAttributes.Public, null, null));
        }

        [Fact]
        public static void DefinePInvokeMethodTest()
        {
            using (TempFile file = TempFile.Create())
            {
                PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));
                DpmParams p = new DpmParams() { MethodName = "A2", LibName = "Foo2.dll", EntrypointName = "Wha2", ReturnType = typeof(int),
                    ParameterTypes = [typeof(int)], NativeCallConv = CallingConvention.Cdecl };

                ModuleBuilder modb = ab.DefineDynamicModule("MyModule");
                MethodBuilder mb = modb.DefinePInvokeMethod(p.MethodName, p.LibName, p.EntrypointName, p.Attributes, p.ManagedCallConv, p.ReturnType,
                    p.ParameterTypes, p.NativeCallConv, p.Charset);
                mb.SetImplementationFlags(mb.GetMethodImplementationFlags() | MethodImplAttributes.PreserveSig);

                modb.CreateGlobalFunctions();
                ab.Save(file.Path);
                MethodInfo m = modb.GetMethod(p.MethodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static, null, CallingConventions.Any, p.ParameterTypes, null);
                Assert.NotNull(m);

                using (MetadataLoadContext mlc = new MetadataLoadContext(new CoreMetadataAssemblyResolver()))
                {
                    Module moduleFromDisk = mlc.LoadFromAssemblyPath(file.Path).GetModule("MyModule");
                    Assert.Equal(1, moduleFromDisk.GetMethods().Length);
                    MethodInfo method = moduleFromDisk.GetMethod(p.MethodName);
                    Assert.NotNull(method);
                    AssemblySaveTypeBuilderAPIsTests.VerifyPInvokeMethod(method.DeclaringType, method, p, mlc.CoreAssembly);
                }
            }
        }

        [Theory]
        [InlineData(FieldAttributes.Static | FieldAttributes.Public)]
        [InlineData(FieldAttributes.Private)]
        [InlineData(FieldAttributes.FamANDAssem)]
        [InlineData(FieldAttributes.Assembly | FieldAttributes.SpecialName)]
        public void DefineUninitializedDataTest(FieldAttributes attributes)
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));
            ModuleBuilder module = ab.DefineDynamicModule("MyModule");
            foreach (int size in new int[] { 1, 2, 0x003f0000 - 1 })
            {
                FieldBuilder field = module.DefineUninitializedData(size.ToString(), size, attributes);

                Assert.Equal(size.ToString(), field.Name);
                Assert.True(field.IsStatic);
                Assert.True((field.Attributes & FieldAttributes.HasFieldRVA) != 0);
                Assert.Equal(attributes | FieldAttributes.Static | FieldAttributes.HasFieldRVA, field.Attributes);
                Assert.Equal(typeof(ValueType), field.FieldType.BaseType);
            }
        }

        [Fact]
        public void DefineUninitializedDataFromMLC()
        {
            using (MetadataLoadContext mlc = new MetadataLoadContext(new CoreMetadataAssemblyResolver()))
            {
                PersistedAssemblyBuilder ab = new PersistedAssemblyBuilder(new AssemblyName("MyAssembly"), mlc.CoreAssembly);
                ModuleBuilder module = ab.DefineDynamicModule("MyModule");
                FieldBuilder field = module.DefineUninitializedData("UninitializedDataField", 100, FieldAttributes.Public);

                Assert.Equal("UninitializedDataField", field.Name);
                Assert.True(field.IsStatic);
                Assert.True((field.Attributes & FieldAttributes.HasFieldRVA) != 0);
                Assert.Equal(FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.HasFieldRVA, field.Attributes);
                Assert.NotEqual(typeof(ValueType), field.FieldType.BaseType);
                Assert.Equal(mlc.CoreAssembly.GetType("System.ValueType"), field.FieldType.BaseType);
            }
        }

        [Fact]
        public void DefineUninitializedData_Validations()
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));
            ModuleBuilder module = ab.DefineDynamicModule("MyModule");

            AssertExtensions.Throws<ArgumentNullException>("name", () => module.DefineUninitializedData(null, 1, FieldAttributes.Family));
            AssertExtensions.Throws<ArgumentException>("name", () => module.DefineUninitializedData("", 1, FieldAttributes.Public));

            foreach (int size in new int[] { -1, 0, 0x003f0000, 0x003f0000 + 1 })
            {
                AssertExtensions.Throws<ArgumentException>("size", () => module.DefineUninitializedData("TestField", size, FieldAttributes.Private));
            }

            module.CreateGlobalFunctions();
            Assert.Throws<InvalidOperationException>(() => module.DefineUninitializedData("TestField", 1, FieldAttributes.HasDefault));
        }

        [Theory]
        [InlineData(FieldAttributes.Static | FieldAttributes.Public)]
        [InlineData(FieldAttributes.Static | FieldAttributes.Private)]
        [InlineData(FieldAttributes.Private)]
        public void DefineInitializedDataTest(FieldAttributes attributes)
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));
            ModuleBuilder module = ab.DefineDynamicModule("MyModule");
            FieldBuilder field = module.DefineInitializedData("MyField", [01, 00, 01], attributes);

            Assert.True(field.IsStatic);
            Assert.Equal((attributes & FieldAttributes.Public) != 0, field.IsPublic);
            Assert.Equal((attributes & FieldAttributes.Private) != 0, field.IsPrivate);
            Assert.Equal("MyField", field.Name);
        }

        [Fact]
        public void DefineInitializedData_Validations()
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));
            ModuleBuilder module = ab.DefineDynamicModule("MyModule");

            AssertExtensions.Throws<ArgumentNullException>("name", () => module.DefineInitializedData(null, [1, 0, 1], FieldAttributes.Public));
            AssertExtensions.Throws<ArgumentException>("name", () => module.DefineInitializedData("", [1, 0, 1], FieldAttributes.Private));
            AssertExtensions.Throws<ArgumentNullException>("data", () => module.DefineInitializedData("MyField", null, FieldAttributes.Public));
            AssertExtensions.Throws<ArgumentException>("Length", () => module.DefineInitializedData("MyField", [], FieldAttributes.Public));
            AssertExtensions.Throws<ArgumentException>("Length", () => module.DefineInitializedData("MyField", new byte[0x3f0000], FieldAttributes.Public));

            FieldBuilder field = module.DefineInitializedData("MyField", [1, 0, 1], FieldAttributes.Public);
            module.CreateGlobalFunctions();

            Assert.Null(field.DeclaringType);
            Assert.Throws<InvalidOperationException>(() => module.DefineInitializedData("MyField2", new byte[] { 1, 0, 1 }, FieldAttributes.Public));
        }

        [Fact]
        // Field RVA alignment is not working on mono
        [ActiveIssue("https://github.com/dotnet/runtime/issues/97172", TestRuntimes.Mono)]
        public void DefineInitializedData_EnsureAlignmentIsMinimumNeededForUseOfCreateSpan()
        {
            using (TempFile file = TempFile.Create())
            {
                PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));
                ModuleBuilder module = ab.DefineDynamicModule("MyModule");
                TypeBuilder tb = module.DefineType("MyType", TypeAttributes.Public);
                // Create static field data in a variety of orders that requires the runtime to actively apply alignment
                // RuntimeHelpers.CreateSpan requires data to be naturally aligned within the "PE" file. At this time CreateSpan only
                // requires alignments up to 8 bytes.
                FieldBuilder field1Byte = module.DefineInitializedData("Field1Byte", new byte[] { 1 }, FieldAttributes.Public);
                byte[] field4Byte_1_data = new byte[] { 1, 2, 3, 4 };
                byte[] field8Byte_1_data = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
                byte[] field4Byte_2_data = new byte[] { 5, 6, 7, 8 };
                byte[] field8Byte_2_data = new byte[] { 9, 10, 11, 12, 13, 14, 15, 16 };
                FieldBuilder field4Byte_1 = module.DefineInitializedData("Field4Bytes_1", field4Byte_1_data, FieldAttributes.Public);
                FieldBuilder tbField4Byte_1 = tb.DefineInitializedData("Field4Bytes_1", field4Byte_1_data, FieldAttributes.Public);
                FieldBuilder field8Byte_1 = module.DefineInitializedData("Field8Bytes_1", field8Byte_1_data, FieldAttributes.Public);
                FieldBuilder field4Byte_2 = module.DefineInitializedData("Field4Bytes_2", field4Byte_2_data, FieldAttributes.Public);
                FieldBuilder field8Byte_2 = module.DefineInitializedData("Field8Bytes_2", field8Byte_2_data, FieldAttributes.Public);
                FieldBuilder tbField8Byte_2 = tb.DefineInitializedData("Field8Bytes_2", field8Byte_2_data, FieldAttributes.Public);
                module.CreateGlobalFunctions();
                tb.CreateType();
                Assert.Null(field4Byte_1.DeclaringType);
                Assert.Null(field8Byte_1.DeclaringType);
                Assert.Null(field4Byte_2.DeclaringType);
                Assert.Null(field8Byte_2.DeclaringType);

                TypeBuilder checkTypeBuilder = module.DefineType("CheckType", TypeAttributes.Public);
                CreateLoadAddressMethod("LoadAddress1", field1Byte);
                CreateLoadAddressMethod("LoadAddress4_1", field4Byte_1);
                CreateLoadAddressMethod("LoadAddress4_3", tbField4Byte_1);
                CreateLoadAddressMethod("LoadAddress4_2", field4Byte_2);
                CreateLoadAddressMethod("LoadAddress8_1", field8Byte_1);
                CreateLoadAddressMethod("LoadAddress8_2", field8Byte_2);
                CreateLoadAddressMethod("LoadAddress8_3", tbField8Byte_2);

                void CreateLoadAddressMethod(string name, FieldBuilder fieldBuilder)
                {
                    MethodBuilder loadAddressMethod = checkTypeBuilder.DefineMethod(name, MethodAttributes.Public | MethodAttributes.Static, typeof(IntPtr), null);
                    ILGenerator methodIL = loadAddressMethod.GetILGenerator();
                    methodIL.Emit(OpCodes.Ldsflda, fieldBuilder);
                    methodIL.Emit(OpCodes.Ret);
                }

                checkTypeBuilder.CreateType();
                ab.Save(file.Path);

                TestAssemblyLoadContext tlc = new TestAssemblyLoadContext();
                Assembly assemblyFromDisk = tlc.LoadFromAssemblyPath(file.Path);
                Type checkType = assemblyFromDisk.GetType("CheckType");

                CheckFieldAlignment(assemblyFromDisk.ManifestModule.GetField("Field4Bytes_1"), 4);
                CheckFieldAlignment(assemblyFromDisk.GetType("MyType").GetField("Field4Bytes_1"), 4);
                CheckFieldAlignment(assemblyFromDisk.ManifestModule.GetField("Field8Bytes_1"), 8);
                CheckFieldAlignment(assemblyFromDisk.ManifestModule.GetField("Field4Bytes_2"), 4);
                CheckFieldAlignment(assemblyFromDisk.ManifestModule.GetField("Field8Bytes_2"), 8);
                CheckFieldAlignment(assemblyFromDisk.GetType("MyType").GetField("Field8Bytes_2"), 8);

                CheckMethod("LoadAddress4_1", 4, field4Byte_1_data);
                CheckMethod("LoadAddress4_3", 4, field4Byte_1_data);
                CheckMethod("LoadAddress4_2", 4, field4Byte_2_data);
                CheckMethod("LoadAddress8_1", 8, field8Byte_1_data);
                CheckMethod("LoadAddress8_2", 8, field8Byte_2_data);
                CheckMethod("LoadAddress8_3", 8, field8Byte_2_data);
                tlc.Unload();

                void CheckFieldAlignment(FieldInfo field, int expectedAlignment)
                {
                    var layout = field.FieldType.StructLayoutAttribute;
                    Assert.NotNull(layout);
                    Assert.Equal(expectedAlignment, layout.Pack);
                }

                void CheckMethod(string name, int minAlignmentRequired, byte[] dataToVerify)
                {
                    MethodInfo methodToCall = checkType.GetMethod(name);
                    nint address = (nint)methodToCall.Invoke(null, null);

                    for (int i = 0; i < dataToVerify.Length; i++)
                    {
                        Assert.Equal(dataToVerify[i], Marshal.ReadByte(address + (nint)i));
                    }
                    Assert.Equal(name + "_0" + "_" + address.ToString(), name + "_" + (address % minAlignmentRequired).ToString() + "_" + address.ToString());
                }
            }
        }

        [Fact]
        // Standalone signature is not supported on mono
        [ActiveIssue("https://github.com/dotnet/runtime/issues/96389", TestRuntimes.Mono)]
        public void GetABCMetadataToken_Validations()
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));
            ModuleBuilder module = ab.DefineDynamicModule("MyModule");
            TypeBuilder type = module.DefineType("MyType", TypeAttributes.Public);
            MethodBuilder method = type.DefineMethod("TestMethod", MethodAttributes.Static | MethodAttributes.Public);
            FieldBuilder field = type.DefineField("MyField", typeof(int), FieldAttributes.Public);
            ConstructorBuilder constructor = type.DefineDefaultConstructor(MethodAttributes.Public);

            Assert.Throws<InvalidOperationException>(() => module.GetMethodMetadataToken(method));
            Assert.Throws<InvalidOperationException>(() => module.GetMethodMetadataToken(constructor));
            Assert.Throws<InvalidOperationException>(() => module.GetFieldMetadataToken(field));
            Assert.Throws<InvalidOperationException>(() => module.GetTypeMetadataToken(type));

            SignatureHelper signature = SignatureHelper.GetMethodSigHelper(CallingConventions.HasThis, typeof(void));
            signature.AddArgument(typeof(string));
            signature.AddArgument(typeof(int));

            int signatureToken = module.GetSignatureMetadataToken(signature);
            int stringToken = module.GetStringMetadataToken("Hello");

            Assert.True(signatureToken > 0);
            Assert.True(stringToken > 0);
        }

        // A SignatureHelper created without a module writes Version, List<> and TimeSpan, alone or inside these types, as
        // type handles of the current process. Each type that holds another has a row with a handle only there: an
        // array's, a by-ref's and a pointer's element type, a function pointer's parameter and return type, and the
        // return type of a function pointer that is another's parameter. No row has one only in a generic type's
        // argument, as the generic type is written as a handle too.
        public static unsafe IEnumerable<object[]> ProcessLocalSignatureTypes_TestData() =>
            WithEachSignatureKind(typeof(Version), typeof(Version[]), typeof(List<int>), typeof(delegate*<Version, TimeSpan>), typeof(delegate*<delegate*<TimeSpan>, void>),
                typeof(Version[,]), typeof(Version).MakeByRefType(), typeof(TimeSpan*), typeof(delegate*<Version, int>), typeof(delegate*<TimeSpan>));

        // Created with the module, a SignatureHelper writes Version, List<> and TimeSpan, alone or inside these types,
        // as metadata tokens instead. It throws for a function pointer type, so the function pointer rows above are
        // matched by portable ones below. A type of this module has no token until the assembly's metadata is generated
        // (Save or GenerateMetadata), so no row holds one.
        public static unsafe IEnumerable<object[]> MetadataTokenSignatureTypes_TestData() =>
            WithEachSignatureKind(typeof(Version), typeof(TimeSpan), typeof(Version[]), typeof(List<int>), typeof(Version[,]), typeof(Version).MakeByRefType(), typeof(TimeSpan*));

        // After the function pointers come the other kinds of type a SignatureHelper writes without a type handle, one
        // each, so that a validator rejecting any of them fails a row: a by-ref, a pointer, an array with a rank, and a
        // generic parameter of a type and of a method.
        public static unsafe IEnumerable<object[]> PortableSignatureTypes_TestData() =>
            WithEachSignatureKind(typeof(string), typeof(int[]), typeof(delegate*<int, int>), typeof(delegate*<int>), typeof(delegate*<delegate*<int>, void>), typeof(delegate* unmanaged<delegate*<int>, void>),
                typeof(int).MakeByRefType(), typeof(int*), typeof(int[,]), typeof(List<>).GetGenericArguments()[0], typeof(Array).GetMethod(nameof(Array.Empty))!.GetGenericArguments()[0]);

        // Each kind puts the type in another place of a signature, so that the rows check the type in each of them: a
        // method's and a property's parameter, a local, a field, a parameter after a vararg sentinel (decoded apart from
        // the parameters before it), and a pinned local. A pair that its kind's signature can't hold is left out, so
        // that an accepted row is a valid signature of its kind and a rejected row's only fault is the one its theory
        // tests. A standalone signature describes a method or local variables (ECMA-335 II.22.36), but the module also
        // stores a field's or a property's signature, so the rows cover those too.
        private static IEnumerable<object[]> WithEachSignatureKind(params Type[] types)
        {
            foreach (string kind in new[] { "Method", "Local", "Field", "Property", "VarargParameter", "PinnedLocal" })
            {
                foreach (Type type in types)
                {
                    if (IsValidIn(kind, type))
                    {
                        yield return [kind, type];
                    }
                }
            }
        }

        // ECMA-335 II.23.2.9: a pinned local's type is a reference type or includes BYREF. ELEMENT_TYPE_MVAR is a generic
        // parameter in a generic method definition (II.23.1.16); a field's or a property's signature belongs to no method,
        // so it has none. A field's signature may hold a by-ref type: docs/design/specs/Ecma-335-Augments.md, "Ref
        // Fields", allows one in an instance field of a byref-like type (I.8.2.1.1).
        private static bool IsValidIn(string kind, Type type) => kind switch
        {
            "PinnedLocal" => type.IsByRef || !(type.IsValueType || type.IsPointer || type.IsFunctionPointer || type.IsGenericParameter),
            "Field" or "Property" => !type.IsGenericMethodParameter,
            _ => true,
        };

        private static SignatureHelper CreateSignature(ModuleBuilder? module, string kind, Type type)
        {
            SignatureHelper signature = kind switch
            {
                "Method" => SignatureHelper.GetMethodSigHelper(module, CallingConventions.Standard, typeof(void)),
                "VarargParameter" => SignatureHelper.GetMethodSigHelper(module, CallingConventions.VarArgs, typeof(void)),
                "Local" or "PinnedLocal" => SignatureHelper.GetLocalVarSigHelper(module),
                "Field" => SignatureHelper.GetFieldSigHelper(module),
                "Property" => SignatureHelper.GetPropertySigHelper(module, typeof(int), Type.EmptyTypes),
                _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
            };

            if (kind == "VarargParameter")
            {
                signature.AddSentinel();
            }

            if (kind == "PinnedLocal")
            {
                signature.AddArgument(type, pinned: true);
            }
            else
            {
                signature.AddArgument(type);
            }

            return signature;
        }

        [Theory]
        [MemberData(nameof(ProcessLocalSignatureTypes_TestData))]
        public void GetSignatureMetadataToken_ProcessLocalTypeHandle_ThrowsArgumentException(string kind, Type type)
        {
            AssemblySaveTools.PopulateAssemblyAndModule(out ModuleBuilder module);
            SignatureHelper signature = CreateSignature(null, kind, type);

            AssertExtensions.Throws<ArgumentException>("signature", () => module.GetSignatureMetadataToken(signature));

            // A row for the rejected signature would be saved with the module, so none is added: the next signature gets
            // the table's first row.
            Assert.Equal(FirstStandaloneSignatureToken, module.GetSignatureMetadataToken(CreateSignature(module, kind, typeof(string))));
        }

        // The rejected signature's bytes, type handle included, would reach the saved file even with no row pointing at
        // them, so the blob heap must be the one of a module that never saw them.
        [Fact]
        public void GetSignatureMetadataToken_ProcessLocalTypeHandle_AddsNoBlob()
        {
            Assert.Equal(SavedBlobHeapSize(addRejectedSignature: false), SavedBlobHeapSize(addRejectedSignature: true));
        }

        private static int SavedBlobHeapSize(bool addRejectedSignature)
        {
            PersistedAssemblyBuilder assembly = AssemblySaveTools.PopulateAssemblyAndModule(out ModuleBuilder module);
            if (addRejectedSignature)
            {
                SignatureHelper rejected = CreateSignature(null, "Local", typeof(Version));
                AssertExtensions.Throws<ArgumentException>("signature", () => module.GetSignatureMetadataToken(rejected));
            }

            using MemoryStream stream = new();
            assembly.Save(stream);
            stream.Position = 0;
            using PEReader peReader = new(stream);
            return peReader.GetMetadataReader().GetHeapSize(HeapIndex.Blob);
        }

        [Theory]
        [MemberData(nameof(MetadataTokenSignatureTypes_TestData))]
        public void GetSignatureMetadataToken_SignatureCreatedWithThisModule_ReturnsToken(string kind, Type type)
        {
            AssemblySaveTools.PopulateAssemblyAndModule(out ModuleBuilder module);
            SignatureHelper signature = CreateSignature(module, kind, type);

            Assert.Equal(FirstStandaloneSignatureToken, module.GetSignatureMetadataToken(signature));
        }

        private static SignatureHelper CreateReturnTypeSignature(ModuleBuilder? module, string kind, Type parameterType) => kind switch
        {
            "Method" => SignatureHelper.GetMethodSigHelper(module, typeof(TimeSpan), [parameterType]),
            "Property" => SignatureHelper.GetPropertySigHelper(module, typeof(TimeSpan), [parameterType]),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

        // The theory above never puts these types in a return type; here a method and a property return one. An int row
        // differs from its ProcessLocalReturnType row below only in the module, so a check rejecting a metadata token
        // in the return type fails it.
        [Theory]
        [InlineData("Method", typeof(int))]
        [InlineData("Method", typeof(Version))]
        [InlineData("Property", typeof(int))]
        [InlineData("Property", typeof(Version))]
        public void GetSignatureMetadataToken_ReturnTypeCreatedWithThisModule_ReturnsToken(string kind, Type parameterType)
        {
            AssemblySaveTools.PopulateAssemblyAndModule(out ModuleBuilder module);
            SignatureHelper signature = CreateReturnTypeSignature(module, kind, parameterType);

            Assert.Equal(FirstStandaloneSignatureToken, module.GetSignatureMetadataToken(signature));
        }

        // Created without the module, the return type is the only type written as a type handle of the current
        // process; the rows of the ProcessLocalTypeHandle theory have none there, so this theory alone fails for a
        // check that skips the signature's own return type.
        [Theory]
        [InlineData("Method")]
        [InlineData("Property")]
        public void GetSignatureMetadataToken_ProcessLocalReturnType_ThrowsArgumentException(string kind)
        {
            AssemblySaveTools.PopulateAssemblyAndModule(out ModuleBuilder module);
            SignatureHelper signature = CreateReturnTypeSignature(null, kind, typeof(int));

            AssertExtensions.Throws<ArgumentException>("signature", () => module.GetSignatureMetadataToken(signature));
        }

        [Theory]
        [MemberData(nameof(PortableSignatureTypes_TestData))]
        public void GetSignatureMetadataToken_PortableSignature_ReturnsToken(string kind, Type type)
        {
            AssemblySaveTools.PopulateAssemblyAndModule(out ModuleBuilder module);
            SignatureHelper signature = CreateSignature(null, kind, type);

            Assert.Equal(FirstStandaloneSignatureToken, module.GetSignatureMetadataToken(signature));
        }

        public static IEnumerable<object[]> GenericTypeParameter_TestData() => WithEachSignatureKind(typeof(List<>).GetGenericArguments()[0]);

        // Nullable<>'s T has the struct constraint, so it reports IsValueType.
        public static IEnumerable<object[]> ValueTypeGenericParameter_TestData() => WithEachSignatureKind(typeof(Nullable<>).GetGenericArguments()[0]);

        // A TypeDelegator reports IsGenericTypeParameter but not IsGenericParameter, so the SignatureHelper writes the
        // parameter as a class, or with the struct constraint as a value type (ELEMENT_TYPE_CLASS,
        // ELEMENT_TYPE_VALUETYPE), followed by the module's type specification token for it. Only a TypeDef or TypeRef
        // token may follow either (docs/design/specs/Ecma-335-Augments.md); the MetadataTokenSignatureTypes rows for
        // Version and TimeSpan have a type reference token there.
        [Theory]
        [MemberData(nameof(GenericTypeParameter_TestData))]
        [MemberData(nameof(ValueTypeGenericParameter_TestData))]
        public void GetSignatureMetadataToken_TypeSpecificationAfterClassOrValueType_ThrowsArgumentException(string kind, Type type)
        {
            AssemblySaveTools.PopulateAssemblyAndModule(out ModuleBuilder module);
            SignatureHelper signature = CreateSignature(module, kind, new TypeDelegator(type));

            AssertExtensions.Throws<ArgumentException>("signature", () => module.GetSignatureMetadataToken(signature));
        }

        // The module writes IsVolatile as a type reference, here as a required and as an optional modifier, each with an
        // element type of its own (ELEMENT_TYPE_CMOD_REQD, ELEMENT_TYPE_CMOD_OPT). No row has a type specification as a
        // modifier: ECMA-335 II.23.1.16 has a TypeDef or TypeRef token follow either, and
        // docs/design/specs/Ecma-335-Augments.md makes a TypeSpec token there invalid metadata.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void GetSignatureMetadataToken_CustomModifierCreatedWithThisModule_ReturnsToken(bool optional)
        {
            AssemblySaveTools.PopulateAssemblyAndModule(out ModuleBuilder module);
            SignatureHelper signature = SignatureHelper.GetMethodSigHelper(module, typeof(void), null);
            Type[] modifiers = [typeof(IsVolatile)];
            signature.AddArgument(typeof(int), optional ? null : modifiers, optional ? modifiers : null);

            Assert.Equal(FirstStandaloneSignatureToken, module.GetSignatureMetadataToken(signature));
        }

        // A SignatureHelper can write these, though ECMA-335 II.23.2 has no such signature: a local signature (0x07) with
        // no local (count 0x00), a field signature (0x06) with no type, and one whose type is ELEMENT_TYPE_SENTINEL (0x41)
        // followed by ELEMENT_TYPE_STRING (0x0E). Each fails to decode for a reason other than a type handle; the
        // PortableSignature rows hold a local signature with one local and the field signature 06 0E.
        [Theory]
        [InlineData("NoLocal", new byte[] { 0x07, 0x00 })]
        [InlineData("NoFieldType", new byte[] { 0x06 })]
        [InlineData("SentinelAsFieldType", new byte[] { 0x06, 0x41, 0x0E })]
        public void GetSignatureMetadataToken_InvalidSignature_ThrowsArgumentException(string shape, byte[] expectedSignature)
        {
            AssemblySaveTools.PopulateAssemblyAndModule(out ModuleBuilder module);
            SignatureHelper signature = shape switch
            {
                "NoLocal" => SignatureHelper.GetLocalVarSigHelper(module),
                "NoFieldType" or "SentinelAsFieldType" => SignatureHelper.GetFieldSigHelper(module),
                _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
            };

            if (shape == "SentinelAsFieldType")
            {
                signature.AddSentinel();
                signature.AddArgument(typeof(string));
            }

            Assert.Equal(expectedSignature, signature.GetSignature());
            ArgumentException exception = AssertExtensions.Throws<ArgumentException>("signature", () => module.GetSignatureMetadataToken(signature));
            Assert.IsType<BadImageFormatException>(exception.InnerException);
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/98013", TestRuntimes.Mono)]
        public static void GetArrayMethodTest()
        {
            using (TempFile file = TempFile.Create())
            {
                PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly"));

                ModuleBuilder mb = ab.DefineDynamicModule("MyModule");
                TypeBuilder tb = mb.DefineType("TestClass", TypeAttributes.Public);
                Type tbArray = tb.MakeArrayType(2);
                Type[] paramArray = { tbArray, typeof(int), typeof(int) };
                MethodBuilder getMethod = tb.DefineMethod("GetArray", MethodAttributes.Public | MethodAttributes.Static, tb, paramArray);

                MethodInfo arrayGetMethod = mb.GetArrayMethod(tbArray, "Get", CallingConventions.HasThis, tb, [typeof(int), typeof(int)]);
                Assert.Equal(tbArray, arrayGetMethod.DeclaringType);
                Assert.Equal("Get", arrayGetMethod.Name);
                Assert.Equal(CallingConventions.HasThis, arrayGetMethod.CallingConvention);
                Assert.Equal(tb, arrayGetMethod.ReturnType);

                ILGenerator getIL = getMethod.GetILGenerator();
                getIL.Emit(OpCodes.Ldarg_0);
                getIL.Emit(OpCodes.Ldarg_1);
                getIL.Emit(OpCodes.Ldarg_2);
                getIL.Emit(OpCodes.Call, arrayGetMethod);
                getIL.Emit(OpCodes.Ret);

                MethodInfo arraySetMethod = mb.GetArrayMethod(tbArray, "Set", CallingConventions.HasThis, typeof(void), [typeof(int), typeof(int), tb]);
                MethodBuilder setMethod = tb.DefineMethod("SetArray", MethodAttributes.Public | MethodAttributes.Static, typeof(void), [tbArray, typeof(int), typeof(int), tb]);
                ILGenerator setIL = setMethod.GetILGenerator();
                setIL.Emit(OpCodes.Ldarg_0);
                setIL.Emit(OpCodes.Ldarg_1);
                setIL.Emit(OpCodes.Ldarg_2);
                setIL.Emit(OpCodes.Ldarg_3);
                setIL.Emit(OpCodes.Call, arraySetMethod);
                setIL.Emit(OpCodes.Ret);

                tb.CreateType();
                ab.Save(file.Path);

                TestAssemblyLoadContext tlc = new TestAssemblyLoadContext();
                Assembly assemblyFromDisk = tlc.LoadFromAssemblyPath(file.Path);
                Type typeFromDisk = assemblyFromDisk.GetType("TestClass");
                object instance = Activator.CreateInstance(typeFromDisk);
                Array a = Array.CreateInstance(typeFromDisk, 2, 2);
                MethodInfo setArray = typeFromDisk.GetMethod("SetArray");
                setArray.Invoke(null, [a, 0, 0, instance]);
                MethodInfo getArray = typeFromDisk.GetMethod("GetArray");
                object obj = getArray.Invoke(null, [a, 0, 0]);
                Assert.NotNull(obj);
                Assert.Equal(instance, obj);
                tlc.Unload();
            }
        }

        [Fact]
        public void GetArrayMethod_InvalidArgument_ThrowsArgumentException()
        {
            ModuleBuilder module = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly")).DefineDynamicModule("MyModule");

            AssertExtensions.Throws<ArgumentNullException>("arrayClass", () => module.GetArrayMethod(null, "TestMethod", CallingConventions.Standard, null, null));
            AssertExtensions.Throws<ArgumentNullException>("methodName", () => module.GetArrayMethod(typeof(string[]), null, CallingConventions.Standard, typeof(void), null));
            AssertExtensions.Throws<ArgumentException>("methodName", () => module.GetArrayMethod(typeof(string[]), "", CallingConventions.Standard, null, null));
            AssertExtensions.Throws<ArgumentNullException>("parameterTypes", () => module.GetArrayMethod(typeof(string[]), "TestMethod", CallingConventions.Standard, null, [null]));
            AssertExtensions.Throws<ArgumentException>(null, () => module.GetArrayMethod(typeof(Array), "TestMethod", CallingConventions.Standard, null, null));
        }

        [Fact]
        public void GetArrayMethodNullReturnType()
        {
            ModuleBuilder module = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("MyAssembly")).DefineDynamicModule("MyModule");
            MethodInfo method = module.GetArrayMethod(typeof(int[]), "MethodName", CallingConventions.Standard, null, null);

            Assert.Equal(typeof(int[]), method.DeclaringType);
            Assert.Equal("MethodName", method.Name);
            Assert.Equal(CallingConventions.Standard, method.CallingConvention);
            Assert.Equal(typeof(void), method.ReturnType);
        }

        [Fact]
        public void GetArrayMethodNullReturnTypeFromMLC()
        {
            using (MetadataLoadContext mlc = new MetadataLoadContext(new CoreMetadataAssemblyResolver()))
            {
                ModuleBuilder module = new PersistedAssemblyBuilder(new AssemblyName("MyAssembly"), mlc.CoreAssembly).DefineDynamicModule("MyModule");
                Type arrayType = mlc.CoreAssembly.GetType("System.Int32").MakeArrayType();
                MethodInfo method = module.GetArrayMethod(arrayType, "MethodName", CallingConventions.Standard, null, null);

                Assert.Equal(arrayType, method.DeclaringType);
                Assert.Equal("MethodName", method.Name);
                Assert.Equal(CallingConventions.Standard, method.CallingConvention);
                Assert.NotEqual(typeof(void), method.ReturnType);
                Assert.Equal(mlc.CoreAssembly.GetType("System.Void"), method.ReturnType);
            }
        }
    }
}
