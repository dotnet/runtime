// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace System.Reflection.Emit
{
    internal static class MetadataSignatureHelper
    {
        internal static BlobBuilder GetLocalSignature(List<LocalBuilder> locals, ModuleBuilderImpl module)
        {
            locals.Sort((l1, l2) => l1.LocalIndex - l2.LocalIndex); // sort by created order

            BlobBuilder localSignature = new();
            LocalVariablesEncoder encoder = new BlobEncoder(localSignature).LocalVariableSignature(locals.Count);

            foreach (LocalBuilder local in locals)
            {
                WriteSignatureForType(encoder.AddVariable().Type(local.LocalType.IsByRef, local.IsPinned),
                    local.LocalType.IsByRef ? local.LocalType.GetElementType()! : local.LocalType, module);
            }

            return localSignature;
        }

        internal static BlobBuilder GetFieldSignature(Type fieldType, Type[] requiredCustomModifiers, Type[] optionalCustomModifiers, ModuleBuilderImpl module)
        {
            BlobBuilder fieldSignature = new();
            FieldTypeEncoder encoder = new BlobEncoder(fieldSignature).Field();
            WriteSignatureForType(encoder.Type(), fieldType, module, requiredCustomModifiers, optionalCustomModifiers);

            return fieldSignature;
        }

        internal static BlobBuilder GetConstructorSignature(ParameterInfo[]? parameters, ModuleBuilderImpl module)
        {
            BlobBuilder constructorSignature = new();

            parameters ??= Array.Empty<ParameterInfo>();

            new BlobEncoder(constructorSignature).
                MethodSignature(isInstanceMethod: true).
                Parameters(parameters.Length, out ReturnTypeEncoder retType, out ParametersEncoder parameterEncoder);

            retType.Void();

            WriteParametersSignature(module, GetParameterTypes(parameters), parameterEncoder);

            return constructorSignature;
        }

        internal static BlobBuilder GetTypeSpecificationSignature(Type type, ModuleBuilderImpl module)
        {
            BlobBuilder typeSpecSignature = new();
            WriteSignatureForType(new BlobEncoder(typeSpecSignature).TypeSpecificationSignature(), type, module);

            return typeSpecSignature;
        }

        internal static BlobBuilder GetMethodSpecificationSignature(Type[] genericArguments, ModuleBuilderImpl module)
        {
            BlobBuilder methodSpecSignature = new();
            GenericTypeArgumentsEncoder encoder = new BlobEncoder(methodSpecSignature).MethodSpecificationSignature(genericArguments.Length);

            foreach (Type argument in genericArguments)
            {
                WriteSignatureForType(encoder.AddArgument(), argument, module);
            }

            return methodSpecSignature;
        }

        internal static BlobBuilder GetMethodSignature(ModuleBuilderImpl module, Type[]? parameters, Type? returnType, SignatureCallingConvention convention,
            int genParamCount = 0, bool isInstance = false, Type[]? optionalParameterTypes = null, Type[]? returnTypeRequiredModifiers = null,
            Type[]? returnTypeOptionalModifiers = null, Type[][]? parameterRequiredModifiers = null, Type[][]? parameterOptionalModifiers = null)
        {
            BlobBuilder methodSignature = new();

            int paramsLength = ((parameters == null) ? 0 : parameters.Length) + ((optionalParameterTypes == null) ? 0 : optionalParameterTypes.Length);

            new BlobEncoder(methodSignature).MethodSignature(convention, genParamCount, isInstance).
                    Parameters(paramsLength, out ReturnTypeEncoder retEncoder, out ParametersEncoder parEncoder);

            returnType ??= module.GetTypeFromCoreAssembly(CoreTypeId.Void);
            WriteSignatureForType(retEncoder.Type(), returnType, module, returnTypeRequiredModifiers, returnTypeOptionalModifiers);

            WriteParametersSignature(module, parameters, parEncoder, parameterRequiredModifiers, parameterOptionalModifiers);

            if (optionalParameterTypes != null && optionalParameterTypes.Length != 0)
            {
                WriteParametersSignature(module, optionalParameterTypes, parEncoder.StartVarArgs());
            }

            return methodSignature;
        }

        internal static Type[] GetParameterTypes(ParameterInfo[] parameterInfos)
        {
            if (parameterInfos.Length == 0)
            {
                return Type.EmptyTypes;
            }

            Type[] parameterTypes = new Type[parameterInfos.Length];

            for (int i = 0; i < parameterInfos.Length; i++)
            {
                parameterTypes[i] = parameterInfos[i].GetModifiedParameterType();
            }

            return parameterTypes;
        }

        private static void WriteCustomModifiers(CustomModifiersEncoder encoder, Type[] customModifiers, bool isOptional, ModuleBuilderImpl module)
        {
            // GetOptionalCustomModifiers and GetRequiredCustomModifiers return modifiers in reverse order
            for (int i = customModifiers.Length - 1; i >= 0; i--)
            {
                Type modifier = customModifiers[i];
                encoder.AddModifier(module.GetTypeHandle(modifier), isOptional);
            }
        }

        private static void WriteParametersSignature(ModuleBuilderImpl module, Type[]? parameters,
            ParametersEncoder parameterEncoder, Type[][]? requiredModifiers = null, Type[][]? optionalModifiers = null)
        {
            if (parameters != null) // If parameters null, just keep the ParametersEncoder empty
            {
                for (int i = 0; i < parameters.Length; i++)
                {
                    ParameterTypeEncoder encoder = parameterEncoder.AddParameter();

                    Type[]? modreqs = (requiredModifiers != null && requiredModifiers.Length > i) ? requiredModifiers[i] : null;
                    Type[]? modopts = (optionalModifiers != null && optionalModifiers.Length > i) ? optionalModifiers[i] : null;

                    WriteSignatureForType(encoder.Type(), parameters[i], module, modreqs, modopts);
                }
            }
        }

        internal static BlobBuilder GetPropertySignature(PropertyBuilderImpl property, ModuleBuilderImpl module)
        {
            BlobBuilder propertySignature = new();

            new BlobEncoder(propertySignature).
                PropertySignature(isInstanceProperty: property.CallingConventions.HasFlag(CallingConventions.HasThis)).
                Parameters(property.ParameterTypes == null ? 0 : property.ParameterTypes.Length, out ReturnTypeEncoder retType, out ParametersEncoder paramEncoder);

            WriteSignatureForType(retType.Type(), property.PropertyType, module, property._returnTypeRequiredCustomModifiers, property._returnTypeOptionalCustomModifiers);
            WriteParametersSignature(module, property.ParameterTypes, paramEncoder, property._parameterTypeRequiredCustomModifiers, property._parameterTypeOptionalCustomModifiers);

            return propertySignature;
        }

        private static void WriteSignatureForType(SignatureTypeEncoder signature, Type type, ModuleBuilderImpl module, Type[]? requiredModifiers = null, Type[]? optionalModifiers = null)
        {
            WriteCustomModifiers(signature.CustomModifiers(), requiredModifiers ?? type.GetRequiredCustomModifiers(), isOptional: false, module);
            WriteCustomModifiers(signature.CustomModifiers(), optionalModifiers ?? type.GetOptionalCustomModifiers(), isOptional: true, module);
            if (type.IsArray)
            {
                Type elementType = type.GetElementType()!;
                int rank = type.GetArrayRank();
                if (rank == 1)
                {
                    WriteSignatureForType(signature.SZArray(), elementType, module);
                }
                else
                {
                    signature.Array(out SignatureTypeEncoder elTypeSignature, out ArrayShapeEncoder arrayEncoder);
                    WriteSignatureForType(elTypeSignature, elementType, module);
                    arrayEncoder.Shape(type.GetArrayRank(), [], default);
                }
            }
            else if (type.IsPointer)
            {
                WriteSignatureForType(signature.Pointer(), type.GetElementType()!, module);
            }
            else if (type.IsByRef)
            {
                signature.Builder.WriteByte((byte)SignatureTypeCode.ByReference);
                WriteSignatureForType(signature, type.GetElementType()!, module);
            }
            else if (type.IsGenericType)
            {
                Type[] genericArguments = type.GetGenericArguments();

                GenericTypeArgumentsEncoder encoder = signature.GenericInstantiation(
                    module.GetTypeHandle(type.GetGenericTypeDefinition()), genericArguments.Length, type.IsValueType);
                foreach (Type gType in genericArguments)
                {
                    if (gType.IsGenericMethodParameter)
                    {
                        encoder.AddArgument().GenericMethodTypeParameter(gType.GenericParameterPosition);
                    }
                    else if (gType.IsGenericParameter)
                    {
                        encoder.AddArgument().GenericTypeParameter(gType.GenericParameterPosition);
                    }
                    else
                    {
                        WriteSignatureForType(encoder.AddArgument(), gType, module);
                    }
                }
            }
            else if (type.IsGenericMethodParameter)
            {
                signature.GenericMethodTypeParameter(type.GenericParameterPosition);
            }
            else if (type.IsGenericParameter)
            {
                signature.GenericTypeParameter(type.GenericParameterPosition);
            }
            else if (type.IsFunctionPointer)
            {
                WriteSignatureForFunctionPointerType(signature, type, module);
            }
            else
            {
                WriteSimpleSignature(signature, type, module);
            }
        }

        internal static void WriteSignatureForFunctionPointerType(SignatureTypeEncoder signature, Type type, ModuleBuilderImpl module)
        {
            SignatureCallingConvention callConv = SignatureCallingConvention.Default;
            FunctionPointerAttributes attribs = FunctionPointerAttributes.None;

            Type returnType = type.GetFunctionPointerReturnType();
            Type[] paramTypes = type.GetFunctionPointerParameterTypes();

            if (type.IsUnmanagedFunctionPointer)
            {
                callConv = SignatureCallingConvention.Unmanaged;

                if (type.GetFunctionPointerCallingConventions() is Type[] conventions && conventions.Length == 1)
                {
                    switch (conventions[0].FullName)
                    {
                        case "System.Runtime.CompilerServices.CallConvCdecl":
                            callConv = SignatureCallingConvention.CDecl;
                            break;
                        case "System.Runtime.CompilerServices.CallConvStdcall":
                            callConv = SignatureCallingConvention.StdCall;
                            break;
                        case "System.Runtime.CompilerServices.CallConvThiscall":
                            callConv = SignatureCallingConvention.ThisCall;
                            break;
                        case "System.Runtime.CompilerServices.CallConvFastcall":
                            callConv = SignatureCallingConvention.FastCall;
                            break;
                    }
                }
            }

            MethodSignatureEncoder sigEncoder = signature.FunctionPointer(callConv, attribs);
            sigEncoder.Parameters(paramTypes.Length, out ReturnTypeEncoder retTypeEncoder, out ParametersEncoder paramsEncoder);

            Type returnTypeToWrite = returnType;
            if (returnTypeToWrite.IsSignatureType)
                returnTypeToWrite = returnTypeToWrite.UnderlyingSystemType;

            WriteSignatureForType(
                retTypeEncoder.Type(),
                returnTypeToWrite,
                module,
                returnType.GetRequiredCustomModifiers(),
                returnType.GetOptionalCustomModifiers());

            foreach (Type paramType in paramTypes)
            {
                ParameterTypeEncoder paramEncoder = paramsEncoder.AddParameter();

                Type paramTypeToWrite = paramType;
                if (paramTypeToWrite.IsSignatureType)
                    paramTypeToWrite = paramTypeToWrite.UnderlyingSystemType;

                WriteSignatureForType(
                    paramEncoder.Type(),
                    paramTypeToWrite,
                    module,
                    paramType.GetRequiredCustomModifiers(),
                    paramType.GetOptionalCustomModifiers());
            }
        }

        private static void WriteSimpleSignature(SignatureTypeEncoder signature, Type type, ModuleBuilderImpl module)
        {
            type = type.UnderlyingSystemType;
            CoreTypeId? typeId = module.GetTypeIdFromCoreTypes(type);

            switch (typeId)
            {
                case CoreTypeId.Void:
                    signature.Builder.WriteByte((byte)SignatureTypeCode.Void);
                    break;
                case CoreTypeId.Boolean:
                    signature.Boolean();
                    break;
                case CoreTypeId.Byte:
                    signature.Byte();
                    break;
                case CoreTypeId.SByte:
                    signature.SByte();
                    break;
                case CoreTypeId.Char:
                    signature.Char();
                    break;
                case CoreTypeId.Int16:
                    signature.Int16();
                    break;
                case CoreTypeId.UInt16:
                    signature.UInt16();
                    break;
                case CoreTypeId.Int32:
                    signature.Int32();
                    break;
                case CoreTypeId.UInt32:
                    signature.UInt32();
                    break;
                case CoreTypeId.Int64:
                    signature.Int64();
                    break;
                case CoreTypeId.UInt64:
                    signature.UInt64();
                    break;
                case CoreTypeId.Single:
                    signature.Single();
                    break;
                case CoreTypeId.Double:
                    signature.Double();
                    break;
                case CoreTypeId.IntPtr:
                    signature.IntPtr();
                    break;
                case CoreTypeId.UIntPtr:
                    signature.UIntPtr();
                    break;
                case CoreTypeId.Object:
                    signature.Object();
                    break;
                case CoreTypeId.String:
                    signature.String();
                    break;
                case CoreTypeId.TypedReference:
                    signature.TypedReference();
                    break;
                default:    // handles null and all other types
                    EntityHandle typeHandle = module.GetTypeHandle(type);
                    signature.Type(typeHandle, type.IsValueType);
                    break;
            }
        }

        // A SignatureHelper created without a module writes class and value types that have no element type of their own,
        // those inside a function pointer included, as type handles of the current process (ELEMENT_TYPE_INTERNAL,
        // docs/design/datacontracts/Signature.md), which a saved module would keep pointing into the process that saved
        // it. The signature decoder (ECMA-335 II.23.2) throws on those among the signature's types, so a signature that
        // doesn't decode is rejected.
        internal static void ValidateSignature(byte[] signature)
        {
            try
            {
                // SAFETY: BlobReader takes a pointer and length; it reads only within the array, which stays pinned
                // while the decoder uses the reader.
                unsafe
                {
                    fixed (byte* pSignature = signature)
                    {
                        BlobReader reader = new(pSignature, signature.Length);
                        SignatureDecoder<bool, object?> decoder = new(SignatureValidationProvider.Instance, metadataReader: null!, genericContext: null);

                        switch (new SignatureHeader(signature[0]).Kind)
                        {
                            case SignatureKind.Field:
                                decoder.DecodeFieldSignature(ref reader);
                                break;
                            case SignatureKind.LocalVariables:
                                decoder.DecodeLocalSignature(ref reader);
                                break;
                            default: // methods and properties; DecodeMethodSignature rejects any other kind
                                decoder.DecodeMethodSignature(ref reader);
                                break;
                        }
                    }
                }
            }
            catch (BadImageFormatException e)
            {
                throw new ArgumentException(SR.Argument_InvalidMetadataSignature, nameof(signature), e);
            }
        }

        // The decoder's own checks are the validation; the decoded types aren't used.
        private sealed class SignatureValidationProvider : ISignatureTypeProvider<bool, object?>
        {
            internal static readonly SignatureValidationProvider Instance = new();

            public bool GetArrayType(bool elementType, ArrayShape shape) => true;
            public bool GetByReferenceType(bool elementType) => true;
            public bool GetFunctionPointerType(MethodSignature<bool> signature) => true;
            public bool GetGenericInstantiation(bool genericType, ImmutableArray<bool> typeArguments) => true;
            public bool GetGenericMethodParameter(object? genericContext, int index) => true;
            public bool GetGenericTypeParameter(object? genericContext, int index) => true;
            public bool GetModifiedType(bool modifier, bool unmodifiedType, bool isRequired) => true;
            public bool GetPinnedType(bool elementType) => true;
            public bool GetPointerType(bool elementType) => true;
            public bool GetPrimitiveType(PrimitiveTypeCode typeCode) => true;
            public bool GetSZArrayType(bool elementType) => true;
            public bool GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => true;
            public bool GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => true;
            public bool GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) => true;
        }
    }

    // The order of the enum values should match with the ModuleBuilderImpl.s_coreTypes array elements order.
    internal enum CoreTypeId
    {
        Void,
        Object,
        Boolean,
        Char,
        SByte,
        Byte,
        Int16,
        UInt16,
        Int32,
        UInt32,
        Int64,
        UInt64,
        Single,
        Double,
        String,
        IntPtr,
        UIntPtr,
        TypedReference,
        ValueType
    }
}
