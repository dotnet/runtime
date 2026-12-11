// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Reflection.Metadata;

using Internal.CorConstants;
using Internal.JitInterface;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace ILCompiler.DependencyAnalysis.ReadyToRun;

// Inspect the metadata behind tokens as well as resolved types: a TypeRef can
// require loading another assembly even if its final destination is CoreLib.
internal sealed class CoreLibFixupValidator(IEcmaModule coreLib) : ISignatureTypeProvider<bool, object>
{
    private string _failure;

    internal string Failure => _failure;

    internal static bool RequiresCoreLibOnlyEagerFixups(NodeFactory factory)
    {
        foreach (ModuleDesc module in factory.CompilationModuleGroup.CompilationModuleSet)
        {
            if (module == factory.TypeSystemContext.SystemModule)
            {
                return true;
            }
        }
        return false;
    }

    private bool Reject(string dependency)
    {
        _failure ??= dependency;
        return false;
    }

    internal bool CheckModule(IEcmaModule module) =>
        module is null || module == coreLib || Reject($"module {module}");

    internal bool CheckType(TypeDesc type)
    {
        if (type is null)
            return true;

        if (type is InstantiatedType instantiated)
        {
            if (!CheckType(instantiated.GetTypeDefinition()))
                return false;
            foreach (TypeDesc argument in instantiated.Instantiation)
            {
                if (!CheckType(argument))
                    return false;
            }
            return true;
        }

        if (type is EcmaType ecmaType)
            return CheckModule(ecmaType.Module);
        if (type is ParameterizedType parameterized)
            return CheckType(parameterized.ParameterType);
        if (type is FunctionPointerType functionPointer)
        {
            Internal.TypeSystem.MethodSignature signature = functionPointer.Signature;
            if (!CheckType(signature.ReturnType))
                return false;
            for (int i = 0; i < signature.Length; i++)
            {
                if (!CheckType(signature[i]))
                    return false;
            }
            return true;
        }
        if (type is RuntimeDeterminedType or SignatureVariable || type.IsCanonicalDefinitionType(CanonicalFormKind.Any))
            return true;

        return Reject($"type {type}");
    }

    internal bool CheckMethod(MethodWithToken method) =>
        CheckToken(method.Token) &&
        CheckType(method.OwningType) &&
        CheckType(method.ConstrainedType) &&
        CheckMethodDesc(method.Method);

    internal bool CheckMethodDesc(MethodDesc method)
    {
        if (!CheckType(method.OwningType))
        {
            return false;
        }

        // A generic method definition encodes its token, not its formal parameters.
        if (!method.IsGenericMethodDefinition)
        {
            foreach (TypeDesc argument in method.Instantiation)
            {
                if (!CheckType(argument))
                    return false;
            }
        }
        return true;
    }

    internal bool CheckField(FieldWithToken field) =>
        CheckToken(field.Token) && CheckType(field.Field.OwningType);

    internal bool CheckToken(ModuleToken token)
    {
        if (token.IsNull)
            return Reject("a token without a module");
        if (!CheckModule(token.Module))
            return false;

        MetadataReader reader = token.MetadataReader;
        switch (token.TokenType)
        {
            case CorTokenType.mdtTypeDef:
            case CorTokenType.mdtMethodDef:
            case CorTokenType.mdtFieldDef:
                return true;
            case CorTokenType.mdtTypeRef:
                return CheckTypeReference(reader, (TypeReferenceHandle)token.Handle);
            case CorTokenType.mdtTypeSpec:
                reader.GetTypeSpecification((TypeSpecificationHandle)token.Handle).DecodeSignature(this, null);
                break;
            case CorTokenType.mdtMethodSpec:
                MethodSpecification methodSpec = reader.GetMethodSpecification((MethodSpecificationHandle)token.Handle);
                if (!CheckToken(new ModuleToken(token.Module, methodSpec.Method)))
                    return false;
                methodSpec.DecodeSignature(this, null);
                break;
            case CorTokenType.mdtMemberRef:
                MemberReference member = reader.GetMemberReference((MemberReferenceHandle)token.Handle);
                if (!CheckToken(new ModuleToken(token.Module, member.Parent)))
                    return false;
                if (member.GetKind() == MemberReferenceKind.Method)
                    member.DecodeMethodSignature(this, null);
                else
                    member.DecodeFieldSignature(this, null);
                break;
            default:
                return Reject($"unsupported metadata token {token}");
        }

        return _failure is null;
    }

    private bool CheckTypeReference(MetadataReader reader, TypeReferenceHandle handle)
    {
        TypeReference typeRef = reader.GetTypeReference(handle);
        EntityHandle scope = typeRef.ResolutionScope;
        return scope.Kind switch
        {
            HandleKind.ModuleDefinition => true,
            HandleKind.TypeReference => CheckTypeReference(reader, (TypeReferenceHandle)scope),
            HandleKind.AssemblyReference => Reject($"assembly {reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name)}"),
            _ => Reject($"resolution scope {scope.Kind} for {reader.GetString(typeRef.Name)}"),
        };
    }

    bool ISimpleTypeProvider<bool>.GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => true;
    bool ISimpleTypeProvider<bool>.GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) =>
        CheckTypeReference(reader, handle);
    bool ISignatureTypeProvider<bool, object>.GetTypeFromSpecification(MetadataReader reader, object context, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, context);
    bool ISimpleTypeProvider<bool>.GetPrimitiveType(PrimitiveTypeCode typeCode) => true;
    bool IConstructedTypeProvider<bool>.GetArrayType(bool elementType, ArrayShape shape) => elementType;
    bool IConstructedTypeProvider<bool>.GetByReferenceType(bool elementType) => elementType;
    bool IConstructedTypeProvider<bool>.GetGenericInstantiation(bool genericType, ImmutableArray<bool> typeArguments) => _failure is null;
    bool IConstructedTypeProvider<bool>.GetPointerType(bool elementType) => elementType;
    bool ISZArrayTypeProvider<bool>.GetSZArrayType(bool elementType) => elementType;
    bool ISignatureTypeProvider<bool, object>.GetFunctionPointerType(System.Reflection.Metadata.MethodSignature<bool> signature) => _failure is null;
    bool ISignatureTypeProvider<bool, object>.GetGenericMethodParameter(object context, int index) => true;
    bool ISignatureTypeProvider<bool, object>.GetGenericTypeParameter(object context, int index) => true;
    bool ISignatureTypeProvider<bool, object>.GetModifiedType(bool modifier, bool unmodifiedType, bool isRequired) => modifier && unmodifiedType;
    bool ISignatureTypeProvider<bool, object>.GetPinnedType(bool elementType) => elementType;
}
