// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using Xunit;

namespace System.Reflection.Emit.Tests
{
    public class SignatureHelperGetMethodSigHelper
    {
        private const byte Fnptr = (byte)SignatureTypeCode.FunctionPointer;
        private const byte DefaultCall = (byte)SignatureCallingConvention.Default;
        private const byte UnmanagedCall = (byte)SignatureCallingConvention.Unmanaged;
        private const byte Void = (byte)SignatureTypeCode.Void;
        private const byte I4 = (byte)SignatureTypeCode.Int32;
        private const byte Ptr = (byte)SignatureTypeCode.Pointer;
        private const byte ByRef = (byte)SignatureTypeCode.ByReference;
        private const byte SzArray = (byte)SignatureTypeCode.SZArray;
        private const byte Internal = 0x21; // ELEMENT_TYPE_INTERNAL, followed by a type handle; System.Reflection.Metadata has no name for it.

        [Theory]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2383", TestRuntimes.Mono)]
        [InlineData(CallingConventions.Any, typeof(int))]
        [InlineData(CallingConventions.ExplicitThis, typeof(string))]
        [InlineData(CallingConventions.HasThis, typeof(string))]
        [InlineData(CallingConventions.Standard, typeof(string))]
        [InlineData(CallingConventions.VarArgs, typeof(string))]
        public void GetMethodSigHelper_CallingConventions_Type_Length_ReturnsThree(CallingConventions callingConventions, Type type)
        {
            SignatureHelper helper = SignatureHelper.GetMethodSigHelper(callingConventions, type);
            Assert.Equal(3, helper.GetSignature().Length);
        }

        [Theory]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2383", TestRuntimes.Mono)]
        [InlineData(CallingConventions.Any, typeof(int))]
        [InlineData(CallingConventions.ExplicitThis, typeof(string))]
        [InlineData(CallingConventions.HasThis, typeof(string))]
        [InlineData(CallingConventions.Standard, typeof(string))]
        [InlineData(CallingConventions.VarArgs, typeof(string))]
        public void GetMethodSigHelper_Module_CallingConventions_Type_Length_ReturnsThree(CallingConventions callingConventions, Type type)
        {
            ModuleBuilder module = Helpers.DynamicModule();
            SignatureHelper helper1 = SignatureHelper.GetMethodSigHelper(module, callingConventions, type);
            Assert.Equal(3, helper1.GetSignature().Length);

            SignatureHelper helper2 = SignatureHelper.GetMethodSigHelper(null, callingConventions, type);
            Assert.Equal(3, helper2.GetSignature().Length);
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2383", TestRuntimes.Mono)]
        public void GetMethodSigHelper_Module_Type_TypeArray()
        {
            ModuleBuilder module = Helpers.DynamicModule();
            SignatureHelper helper1 = SignatureHelper.GetMethodSigHelper(module, typeof(string), new Type[] { typeof(char), typeof(int) });
            Assert.Equal(5, helper1.GetSignature().Length);

            SignatureHelper helper2 = SignatureHelper.GetMethodSigHelper(null, typeof(string), new Type[] { typeof(char), typeof(int) });
            Assert.Equal(5, helper2.GetSignature().Length);
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/2383", TestRuntimes.Mono)]
        public void GetMethodSigHelper_Module_Type_TypeArray_NullObjectInParameterType_ThrowsArgumentNullException()
        {
            ModuleBuilder module = Helpers.DynamicModule();
            AssertExtensions.Throws<ArgumentNullException>("argument", () => SignatureHelper.GetMethodSigHelper(module, typeof(string), new Type[] { typeof(char), null }));
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/124149", TestRuntimes.Mono)]
        public void GetMethodSigHelper_FunctionPointerParameter_ThrowsNotSupportedException()
        {
            SignatureHelper sig = SignatureHelper.GetMethodSigHelper(CallingConventions.Standard, typeof(void));
            AssertExtensions.Throws<NotSupportedException>(() => sig.AddArgument(Type.MakeFunctionPointerSignatureType(typeof(int), [typeof(bool)])));
        }

        [Fact]
        public void GetMethodSigHelper_FunctionPointerParameterWithGenericDefinitionReturn_ThrowsNotSupportedException()
        {
            // MakeFunctionPointerType rejects a generic type definition as a return type, so the later check, which
            // rebuilds a runtime function pointer type, would throw InvalidOperationException; only the early rejection
            // of a signature type gives NotSupportedException.
            SignatureHelper sig = SignatureHelper.GetMethodSigHelper(CallingConventions.Standard, typeof(void));
            AssertExtensions.Throws<NotSupportedException>(() => sig.AddArgument(Type.MakeFunctionPointerSignatureType(typeof(List<>), [])));
        }

        [Fact]
        public unsafe void GetMethodSigHelper_ModuleFunctionPointerParameter_ThrowsNotSupportedException()
        {
            ModuleBuilder module = Helpers.DynamicModule();
            AssertExtensions.Throws<NotSupportedException>(() => SignatureHelper.GetMethodSigHelper(module, typeof(int), [typeof(delegate*<int, int>)]));
        }

        // The function pointer is rejected before ELEMENT_TYPE_FNPTR is written, so a helper used again doesn't read its
        // next type as the rest of a function pointer. A field signature has no count, so it holds its header alone.
        [Fact]
        public unsafe void AddArgument_ModuleFunctionPointer_ThrowsBeforeWriting()
        {
            ModuleBuilder module = Helpers.DynamicModule();
            SignatureHelper sig = SignatureHelper.GetFieldSigHelper(module);
            AssertExtensions.Throws<NotSupportedException>(() => sig.AddArgument(typeof(delegate*<int>)));
            Assert.Equal(new byte[] { (byte)SignatureKind.Field }, sig.GetSignature());
        }

        // Each row: FNPTR, calling convention, parameter count, return type, parameter types.
        public static unsafe IEnumerable<object[]> FunctionPointerParameter_TestData() =>
        [
            [typeof(delegate*<int, int>), new byte[] { Fnptr, DefaultCall, 1, I4, I4 }],
            [typeof(delegate* unmanaged<int>), new byte[] { Fnptr, UnmanagedCall, 0, I4 }],
            [typeof(delegate* unmanaged[Cdecl]<int>), new byte[] { Fnptr, UnmanagedCall, 0, I4 }],
            [typeof(delegate*<delegate*<int>, void>), new byte[] { Fnptr, DefaultCall, 1, Void, Fnptr, DefaultCall, 0, I4 }],
            [typeof(delegate*<int[], ref int, int*>), new byte[] { Fnptr, DefaultCall, 2, Ptr, I4, SzArray, I4, ByRef, I4 }],
            [typeof(delegate*<Version, TimeSpan>), Concat([Fnptr, DefaultCall, 1], InternalType(typeof(TimeSpan)), InternalType(typeof(Version)))],
        ];

        // A call that succeeds doesn't show whether the signature holds FNPTR or a type handle for the whole function
        // pointer, which readers such as the P/Invoke marshaling check take for a class or value type; the bytes do.
        [Theory]
        [MemberData(nameof(FunctionPointerParameter_TestData))]
        public void GetMethodSigHelper_FunctionPointerParameter_EncodesFunctionPointerSignature(Type functionPointerType, byte[] expected)
        {
            SignatureHelper sig = SignatureHelper.GetMethodSigHelper(null, typeof(void), [functionPointerType]);
            Assert.Equal(Concat([DefaultCall, 1, Void], expected), sig.GetSignature());
        }

        [Theory]
        [InlineData((byte)0x05)] // vararg
        [InlineData((byte)0x20)] // instance
        [InlineData((byte)0x29)] // instance unmanaged
        public void GetMethodSigHelper_OtherCallingConventionFunctionPointerParameter_ThrowsNotSupportedException(byte callingConvention)
        {
            Type functionPointerType = GetFunctionPointerFieldType(callingConvention);
            Assert.True(functionPointerType.IsFunctionPointer);
            AssertExtensions.Throws<NotSupportedException>(() => SignatureHelper.GetMethodSigHelper(null, typeof(int), [functionPointerType]));
        }

        private static byte[] Concat(params byte[][] parts)
        {
            List<byte> bytes = new();
            foreach (byte[] part in parts)
                bytes.AddRange(part);
            return bytes.ToArray();
        }

        private static byte[] InternalType(Type type)
        {
            nint handle = type.TypeHandle.Value;
            return Concat([Internal], IntPtr.Size == 8 ? BitConverter.GetBytes((long)handle) : BitConverter.GetBytes((int)handle));
        }

        // C# and Type.MakeFunctionPointerType can't create a vararg or instance function pointer type, so read one
        // from a field whose signature (ECMA-335 II.23.2.4) is FIELD FNPTR <callingConvention>, no parameters,
        // returning int.
        private static Type GetFunctionPointerFieldType(byte callingConvention)
        {
            string name = $"FunctionPointer{callingConvention:X2}";
            MetadataBuilder metadata = new();
            metadata.AddModule(0, metadata.GetOrAddString(name + ".dll"), metadata.GetOrAddGuid(Guid.NewGuid()), default, default);
            metadata.AddAssembly(metadata.GetOrAddString(name), new Version(1, 0, 0, 0), default, default, default, AssemblyHashAlgorithm.None);
            AssemblyName coreLibName = typeof(object).Assembly.GetName();
            AssemblyReferenceHandle coreLib = metadata.AddAssemblyReference(metadata.GetOrAddString(coreLibName.Name!), coreLibName.Version!, default, default, default, default);
            TypeReferenceHandle objectType = metadata.AddTypeReference(coreLib, metadata.GetOrAddString("System"), metadata.GetOrAddString("Object"));
            metadata.AddTypeDefinition(default, default, metadata.GetOrAddString("<Module>"), default, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
            FieldDefinitionHandle field = metadata.AddFieldDefinition(FieldAttributes.Public | FieldAttributes.Static, metadata.GetOrAddString("F"), metadata.GetOrAddBlob(new byte[] { 0x06, 0x1B, callingConvention, 0x00, 0x08 }));
            metadata.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed, default, metadata.GetOrAddString("C"), objectType, field, MetadataTokens.MethodDefinitionHandle(1));

            BlobBuilder image = new();
            new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), new BlobBuilder()).Serialize(image);

            Assembly assembly = new AssemblyLoadContext(name).LoadFromStream(new MemoryStream(image.ToArray()));
            return assembly.GetType("C", throwOnError: true)!.GetField("F")!.FieldType;
        }
    }
}
