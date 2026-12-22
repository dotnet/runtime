// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.CompilerServices;
using Xunit;

namespace System.Reflection.Emit.Tests
{
    public class TypeBuilderCustomModifierOrderTests
    {
        private static readonly Type[] s_required = [typeof(IsConst), typeof(IsVolatile)];
        private static readonly Type[] s_optional = [typeof(IsLong), typeof(IsBoxed)];

        private static readonly (bool IsOptional, Type Modifier)[] s_signatureModifiers =
            [(false, typeof(IsVolatile)), (false, typeof(IsConst)), (true, typeof(IsBoxed)), (true, typeof(IsLong))];

        [Fact]
        public void RuntimeAssemblyBuilder_CustomModifierOrder()
        {
            AssemblyBuilder ab = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("CustomModifierOrderRuntime"), AssemblyBuilderAccess.Run);
            Type type = DefineType(ab.DefineDynamicModule("CustomModifierOrderRuntime")).CreateType();

            AssertCustomModifiers(type);
        }

        [Fact]
        public void PersistedAssemblyBuilder_CustomModifierOrder()
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("CustomModifierOrderPersisted"));
            DefineType(ab.DefineDynamicModule("CustomModifierOrderPersisted")).CreateType();
            using MemoryStream stream = new MemoryStream();
            ab.Save(stream);
            stream.Position = 0;

            TestAssemblyLoadContext tlc = new TestAssemblyLoadContext();
            try
            {
                AssertCustomModifiers(tlc.LoadFromStream(stream).GetType("CustomModifierOrder"));
            }
            finally
            {
                tlc.Unload();
            }
        }

        // A call to a loaded generic method, or to a method of a loaded generic type, in another module gets
        // a member reference whose signature the runtime builder writes from the target's reflected custom modifiers;
        // the call binds only if that signature matches the target's.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RuntimeAssemblyBuilder_CallToPersistedAssemblyBuilderMethodWithCustomModifiers(bool onGenericType)
        {
            PersistedAssemblyBuilder ab = AssemblySaveTools.PopulateAssemblyBuilder(new AssemblyName("CustomModifierOrderCallee"));
            TypeBuilder calleeType = ab.DefineDynamicModule("CustomModifierOrderCallee").DefineType("Callee",
                TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            MethodBuilder calleeMethod;
            if (onGenericType)
            {
                calleeType.DefineGenericParameters("T");
                calleeMethod = calleeType.DefineMethod("Method", MethodAttributes.Public | MethodAttributes.Static, CallingConventions.Standard,
                    typeof(int), s_required, s_optional, [typeof(int)], [s_required], [s_optional]);
            }
            else
            {
                calleeMethod = calleeType.DefineMethod("Method", MethodAttributes.Public | MethodAttributes.Static);
                calleeMethod.DefineGenericParameters("T");
                calleeMethod.SetSignature(typeof(int), s_required, s_optional, [typeof(int)], [s_required], [s_optional]);
            }
            ILGenerator calleeIL = calleeMethod.GetILGenerator();
            calleeIL.Emit(OpCodes.Ldarg_0);
            calleeIL.Emit(OpCodes.Ret);
            calleeType.CreateType();
            using MemoryStream stream = new MemoryStream();
            ab.Save(stream);
            stream.Position = 0;

            TestAssemblyLoadContext tlc = new TestAssemblyLoadContext();
            try
            {
                Type callee = tlc.LoadFromStream(stream).GetType("Callee");
                MethodInfo target = onGenericType
                    ? callee.MakeGenericType(typeof(int)).GetMethod("Method")
                    : callee.GetMethod("Method").MakeGenericMethod(typeof(int));

                // Collectible, since it references the collectible callee.
                AssemblyBuilder callerAssembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("CustomModifierOrderCaller"),
                    AssemblyBuilderAccess.RunAndCollect);
                TypeBuilder callerType = callerAssembly.DefineDynamicModule("CustomModifierOrderCaller").DefineType("Caller",
                    TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
                ILGenerator callerIL = callerType.DefineMethod("Call", MethodAttributes.Public | MethodAttributes.Static, typeof(int),
                    Type.EmptyTypes).GetILGenerator();
                callerIL.Emit(OpCodes.Ldc_I4_5);
                callerIL.Emit(OpCodes.Call, target);
                callerIL.Emit(OpCodes.Ret);
                Type caller = callerType.CreateType();

                Assert.Equal(5, caller.GetMethod("Call").Invoke(null, null));
            }
            finally
            {
                tlc.Unload();
            }
        }

        private static TypeBuilder DefineType(ModuleBuilder module)
        {
            TypeBuilder type = module.DefineType("CustomModifierOrder", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
            type.DefineField("Field", typeof(int), s_required, s_optional, FieldAttributes.Public | FieldAttributes.Static);
            MethodBuilder method = type.DefineMethod("Method", MethodAttributes.Public | MethodAttributes.Static, CallingConventions.Standard,
                typeof(int), s_required, s_optional, [typeof(int)], [s_required], [s_optional]);
            ILGenerator il = method.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ret);
            return type;
        }

        // GetRequiredCustomModifiers and GetOptionalCustomModifiers return each kind separately, so only the
        // signature shows where the required modifiers sit relative to the optional ones.
        private static void AssertCustomModifiers(Type type)
        {
            FieldInfo field = type.GetField("Field");
            byte[] fieldSignature = type.Module.ResolveSignature(field.MetadataToken);
            fixed (byte* start = fieldSignature)
            {
                BlobReader reader;
                // SAFETY: To be audited
                unsafe
                {
                    reader = new BlobReader(start, fieldSignature.Length);
                }
                Assert.Equal(SignatureKind.Field, reader.ReadSignatureHeader().Kind);
                AssertModifiedInt32(type.Module, ref reader);
            }

            Assert.Equal(s_required, field.GetRequiredCustomModifiers());
            Assert.Equal(s_optional, field.GetOptionalCustomModifiers());

            MethodInfo method = type.GetMethod("Method");
            byte[] methodSignature = type.Module.ResolveSignature(method.MetadataToken);
            fixed (byte* start = methodSignature)
            {
                BlobReader reader;
                // SAFETY: To be audited
                unsafe
                {
                    reader = new BlobReader(start, methodSignature.Length);
                }
                Assert.Equal(SignatureKind.Method, reader.ReadSignatureHeader().Kind);
                Assert.Equal(1, reader.ReadCompressedInteger());
                AssertModifiedInt32(type.Module, ref reader);
                AssertModifiedInt32(type.Module, ref reader);
            }

            foreach (ParameterInfo parameter in new[] { method.ReturnParameter, method.GetParameters()[0] })
            {
                Assert.Equal(s_required, parameter.GetRequiredCustomModifiers());
                Assert.Equal(s_optional, parameter.GetOptionalCustomModifiers());
            }
        }

        private static void AssertModifiedInt32(Module module, ref BlobReader reader)
        {
            List<(bool IsOptional, Type Modifier)> modifiers = new();
            SignatureTypeCode typeCode;
            while ((typeCode = reader.ReadSignatureTypeCode()) is SignatureTypeCode.RequiredModifier or SignatureTypeCode.OptionalModifier)
            {
                modifiers.Add((typeCode == SignatureTypeCode.OptionalModifier, module.ResolveType(MetadataTokens.GetToken(reader.ReadTypeHandle()))));
            }

            Assert.Equal(s_signatureModifiers, modifiers);
            Assert.Equal(SignatureTypeCode.Int32, typeCode);
        }
    }
}
