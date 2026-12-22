// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection.Metadata;
using System.Text;
using ILCompiler.Reflection.ReadyToRun;
using Internal.TypeSystem;
using Internal.TypeSystem.Ecma;

namespace Microsoft.Diagnostics.Tools.Pgo;

// Match MethodDesc::GetMethodInfo's legacy signature format without substituting generic parameters.
internal sealed class EventPipeMethodNameFormatter : StringTypeProviderBase<object>
{
    private static readonly EventPipeMethodNameFormatter s_instance = new();

    internal static string Format(MethodDesc method)
    {
        var definition = (EcmaMethod)method.GetTypicalMethodDefinition();
        MetadataReader reader = definition.MetadataReader;
        MethodSignature<string> signature = reader.GetMethodDefinition(definition.Handle).DecodeSignature(s_instance, null);
        return $"{GetDeclaringTypeName(method.OwningType)}.{definition.GetName()}{FormatParameters(signature)}";
    }

    private static string GetDeclaringTypeName(TypeDesc type)
    {
        if (type is ArrayType array)
        {
            string suffix = !array.IsSzArray && array.Rank == 1 ? "[*]" : "[" + new string(',', array.Rank - 1) + "]";
            return GetDeclaringTypeName(array.ElementType) + suffix;
        }

        if (type is GenericParameterDesc parameter)
            return parameter.DiagnosticName;

        string name = GetTypeDefinitionName((DefType)type.GetTypeDefinition());

        if (type.HasInstantiation)
        {
            var builder = new StringBuilder(name);
            builder.Append('[');
            for (int i = 0; i < type.Instantiation.Length; i++)
            {
                if (i != 0)
                    builder.Append(',');
                builder.Append(GetDeclaringTypeName(type.Instantiation[i]));
            }
            return builder.Append(']').ToString();
        }

        return name;
    }

    private static string GetTypeDefinitionName(DefType type) => type.ContainingType is DefType containingType
        ? $"{GetTypeDefinitionName(containingType)}+{type.GetName()}"
        : Qualify(type.GetNamespace(), type.GetName());

    private static string Qualify(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;

    private static string FormatParameters(MethodSignature<string> signature)
    {
        ImmutableArray<string> parameters = signature.ParameterTypes;
        int required = signature.RequiredParameterCount;
        if (required == parameters.Length)
            return "(" + string.Join(",", parameters) + ")";

        string requiredParameters = required == 0 ? "" : string.Join(",", parameters.AsSpan(0, required)) + ",";
        return "(" + requiredParameters + "...," + string.Join(",", parameters.AsSpan()[required..]) + ")";
    }

    public override string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
    {
        PrimitiveTypeCode.Char => "wchar",
        PrimitiveTypeCode.SByte => "int8",
        PrimitiveTypeCode.Byte => "unsigned int8",
        PrimitiveTypeCode.Int16 => "int16",
        PrimitiveTypeCode.UInt16 => "unsigned int16",
        PrimitiveTypeCode.Int32 => "int32",
        PrimitiveTypeCode.UInt32 => "unsigned int32",
        PrimitiveTypeCode.Int64 => "int64",
        PrimitiveTypeCode.UInt64 => "unsigned int64",
        PrimitiveTypeCode.Single => "float32",
        PrimitiveTypeCode.Double => "float64",
        PrimitiveTypeCode.String => "class System.String",
        PrimitiveTypeCode.TypedReference => "refany",
        PrimitiveTypeCode.IntPtr => "int",
        PrimitiveTypeCode.UIntPtr => "unsigned int",
        PrimitiveTypeCode.Object => "class System.Object",
        _ => base.GetPrimitiveType(typeCode),
    };

    private static string TypePrefix(byte rawTypeKind) => (SignatureTypeKind)rawTypeKind switch
    {
        SignatureTypeKind.Class => "class ",
        SignatureTypeKind.ValueType => "value class ",
        _ => "",
    };

    public override string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        TypeDefinition type = reader.GetTypeDefinition(handle);
        return TypePrefix(rawTypeKind) + Qualify(reader.GetString(type.Namespace), reader.GetString(type.Name));
    }

    public override string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        TypeReference type = reader.GetTypeReference(handle);
        return TypePrefix(rawTypeKind) + Qualify(reader.GetString(type.Namespace), reader.GetString(type.Name));
    }

    public override string GetTypeFromSpecification(MetadataReader reader, object context, TypeSpecificationHandle handle, byte rawTypeKind)
        => TypePrefix(rawTypeKind) + reader.GetTypeSpecification(handle).DecodeSignature(this, context);

    public override string GetGenericMethodParameter(object context, int index) => "!!" + index.ToString(CultureInfo.InvariantCulture);

    public override string GetGenericTypeParameter(object context, int index) => "!" + index.ToString(CultureInfo.InvariantCulture);

    public override string GetByReferenceType(string elementType) => elementType + "&";

    public override string GetModifiedType(string modifier, string type, bool isRequired)
        => (isRequired ? "required_modifier " : "optional_modifier ") + modifier + " " + type;

    public override string GetArrayType(string elementType, ArrayShape shape)
    {
        var builder = new StringBuilder(elementType);
        builder.Append('[');
        for (int i = 0; i < shape.Rank; i++)
        {
            if (i != 0)
                builder.Append(',');
            if (i < shape.Sizes.Length && shape.Sizes[i] != 0 && i < shape.LowerBounds.Length && shape.LowerBounds[i] != 0)
            {
                int lowerBound = shape.LowerBounds[i];
                builder.Append(CultureInfo.InvariantCulture, $"{lowerBound}...{lowerBound + shape.Sizes[i] + 1}");
            }
        }
        return builder.Append(']').ToString();
    }

    public override string GetFunctionPointerType(MethodSignature<string> signature)
    {
        string callingConvention = signature.Header.CallingConvention switch
        {
            SignatureCallingConvention.CDecl => "unmanaged cdecl ",
            SignatureCallingConvention.StdCall => "unmanaged stdcall ",
            SignatureCallingConvention.ThisCall => "unmanaged thiscall ",
            SignatureCallingConvention.FastCall => "unmanaged fastcall ",
            SignatureCallingConvention.VarArgs => "vararg ",
            _ => "",
        };
        string instance = signature.Header.IsInstance ? "instance " : "";
        string generic = signature.Header.IsGeneric ? "generic " : "";
        return $"fnptr {instance}{generic}{callingConvention}{signature.ReturnType}{FormatParameters(signature)}";
    }
}
