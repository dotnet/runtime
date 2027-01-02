// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Shows custom attribute blobs (/CAVERBAL) and permission set blobs as their values. A blob that cannot be shown
/// losslessly is shown as bytes.
///
/// The blobs are walked with BlobReader instead of being decoded with CustomAttribute.DecodeValue, which cannot
/// produce output that reassembles to the same blob:
///  - It reports a boxed (object) argument by the type of its value, so object(int32(5)) and int32(5) look the
///    same, but ilasm encodes them differently. For a named argument, the declared type is not available otherwise.
///  - It needs the underlying type of every enum through the type provider, without access to the blob. The
///    underlying type of an enum from another assembly is not known, and is instead inferred from the size of
///    the remaining value.
///  - It does not report whether the whole blob was consumed, so trailing data would be lost.
/// System.Reflection.Metadata has no decoder for the binary permission set format.
/// </summary>
internal sealed class VerbalCustomAttributeDisassembler : ICustomAttributeDisassembler, IPermissionSetDisassembler
{
    public static VerbalCustomAttributeDisassembler Instance { get; } = new();

    public void AppendValue(Dasm dasm, StringBuilder line, EntityHandle constructor, byte[] blob)
    {
        if (!PrettyPrintCustomAttributeBlob(dasm, constructor, blob, line))
        {
            ByteArrayCustomAttributeDisassembler.Instance.AppendValue(dasm, line, constructor, blob);
        }
    }

    public void AppendPermissionSet(Dasm dasm, StringBuilder line, BlobHandle permissionSet)
    {
        if (!DumpPermissionSetBlob(dasm, line, permissionSet))
        {
            ByteArrayCustomAttributeDisassembler.Instance.AppendPermissionSet(dasm, line, permissionSet);
        }
    }

    /// <summary>The type of a value in a custom attribute blob.</summary>
    private sealed record CAType(SerializationTypeCode Code, CAType? Element = null, EntityHandle EnumType = default, string? EnumName = null);

    private static TypeDefinitionHandle FindTypeDef(Dasm dasm, string ns, string name, TypeDefinitionHandle encloser)
    {
        foreach (TypeDefinitionHandle h in dasm.Metadata.TypeDefinitions)
        {
            TypeDefinition td = dasm.Metadata.GetTypeDefinition(h);
            if (td.GetDeclaringType() == encloser && dasm.Str(td.Name) == name && dasm.Str(td.Namespace) == ns)
            {
                return h;
            }
        }

        return default;
    }

    private static EntityHandle FindTypeRefByName(Dasm dasm, string ns, string name, EntityHandle resolutionScope)
    {
        foreach (TypeReferenceHandle h in dasm.Metadata.TypeReferences)
        {
            TypeReference tr = dasm.Metadata.GetTypeReference(h);
            if (tr.ResolutionScope == resolutionScope && dasm.Str(tr.Name) == name && dasm.Str(tr.Namespace) == ns)
            {
                return h;
            }
        }

        return default;
    }

    /// <summary>A nil handle when not found.</summary>
    private static TypeDefinitionHandle ResolveTypeDefReflectionNotation(Dasm dasm, string ns, string name, TypeDefinitionHandle encloser)
    {
        int plus = name.LastIndexOf('+');
        if (plus >= 0)
        {
            encloser = ResolveTypeDefReflectionNotation(dasm, ns, name.Substring(0, plus), encloser);
            if (encloser.IsNil)
            {
                return default;
            }

            ns = "";
            name = name.Substring(plus + 1);
        }

        return FindTypeDef(dasm, ns, name, encloser);
    }

    /// <summary>
    /// A nil handle when not found. A nested name whose encloser is not found is looked up among the TypeRefs
    /// without a resolution scope.
    /// </summary>
    private static EntityHandle ResolveTypeRefReflectionNotation(Dasm dasm, string ns, string name, EntityHandle resolutionScope)
    {
        int plus = name.LastIndexOf('+');
        if (plus >= 0)
        {
            resolutionScope = ResolveTypeRefReflectionNotation(dasm, ns, name.Substring(0, plus), resolutionScope);
            ns = "";
            name = name.Substring(plus + 1);
        }

        return FindTypeRefByName(dasm, ns, name, resolutionScope);
    }

    /// <summary>"Namespace.Name, Assembly, ..." -&gt; a TypeDef or TypeRef, or a nil handle.</summary>
    private static EntityHandle ResolveReflectionNotation(Dasm dasm, string str)
    {
        string? assembly = null;
        int comma = str.IndexOf(',');
        if (comma >= 0)
        {
            string rest = str.Substring(comma + 1).TrimStart(' ');
            int comma2 = rest.IndexOf(',');
            assembly = comma2 >= 0 ? rest.Substring(0, comma2) : rest;
            str = str.Substring(0, comma);
        }

        string ns = "";
        string name = str;
        int dot = str.LastIndexOf('.');
        if (dot >= 0)
        {
            ns = str.Substring(0, dot);
            name = str.Substring(dot + 1);
        }

        if (assembly is null)
        {
            TypeDefinitionHandle td = ResolveTypeDefReflectionNotation(dasm, ns, name, default);
            if (!td.IsNil)
            {
                return td;
            }

            assembly = "mscorlib";
        }

        foreach (AssemblyReferenceHandle h in dasm.Metadata.AssemblyReferences)
        {
            if (dasm.Str(dasm.Metadata.GetAssemblyReference(h).Name) == assembly)
            {
                return ResolveTypeRefReflectionNotation(dasm, ns, name, h);
            }
        }

        return default;
    }

    /// <summary>
    /// The underlying type of an enum defined in this module, or null (enums of other assemblies cannot be resolved).
    /// </summary>
    internal static PrimitiveTypeCode? UnderlyingTypeOfEnum(Dasm dasm, EntityHandle type)
    {
        if (type.Kind != HandleKind.TypeDefinition || !dasm.IsValid(type))
        {
            return null;
        }

        TypeDefinition td = dasm.Metadata.GetTypeDefinition((TypeDefinitionHandle)type);
        if (!dasm.IsValid(td.BaseType))
        {
            return null;
        }

        (string name, string ns) = dasm.GetNameOfType(td.BaseType);
        if (name != "Enum" || ns != "System")
        {
            return null;
        }

        foreach (FieldDefinitionHandle fh in td.GetFields())
        {
            FieldDefinition fd = dasm.Metadata.GetFieldDefinition(fh);
            if ((fd.Attributes & FieldAttributes.Static) != 0)
            {
                continue;
            }

            BlobReader sig = dasm.Metadata.GetBlobReader(fd.Signature);
            if (sig.ReadSignatureHeader().Kind != SignatureKind.Field)
            {
                return null;
            }

            SignatureTypeCode code = sig.ReadSignatureTypeCode();
            return code is >= SignatureTypeCode.Boolean and <= SignatureTypeCode.UInt64 ? (PrimitiveTypeCode)code : null;
        }

        return null;
    }

    private static bool IsPrimitive(SerializationTypeCode code)
        => code is >= SerializationTypeCode.Boolean and <= SerializationTypeCode.String;

    /// <summary>A parameter type of the attribute constructor signature.</summary>
    private static CAType ReadParameterType(ref BlobReader sig)
    {
        while (true)
        {
            byte b = sig.ReadByte();
            switch ((SignatureTypeCode)b)
            {
                case SignatureTypeCode.RequiredModifier:
                case SignatureTypeCode.OptionalModifier:
                    sig.ReadTypeHandle();
                    continue;
                case SignatureTypeCode.Pinned:
                case SignatureTypeCode.Sentinel:
                    continue;
                case SignatureTypeCode.Object:
                    return new CAType(SerializationTypeCode.TaggedObject);
                case SignatureTypeCode.SZArray:
                    return new CAType(SerializationTypeCode.SZArray, ElementType(ReadParameterType(ref sig)));
                case (SignatureTypeCode)SignatureTypeKind.Class:
                    // Only System.Type is valid here.
                    sig.ReadTypeHandle();
                    return new CAType(SerializationTypeCode.Type);
                case (SignatureTypeCode)SignatureTypeKind.ValueType:
                    // Only an enum is valid here.
                    return new CAType(SerializationTypeCode.Enum, EnumType: sig.ReadTypeHandle());
                default:
                    return IsPrimitive((SerializationTypeCode)b) ? new CAType((SerializationTypeCode)b) : throw new BadImageFormatException();
            }
        }
    }

    /// <summary>A type encoded in the blob: the type of a named argument or of a boxed value.</summary>
    private static CAType ReadEncodedType(ref BlobReader r)
    {
        SerializationTypeCode code = r.ReadSerializationTypeCode();
        return code switch
        {
            SerializationTypeCode.Type or SerializationTypeCode.TaggedObject => new CAType(code),
            SerializationTypeCode.SZArray => new CAType(code, ElementType(ReadEncodedType(ref r))),
            SerializationTypeCode.Enum => new CAType(code, EnumName: ReadString(ref r) ?? throw new BadImageFormatException()),
            _ => IsPrimitive(code) ? new CAType(code) : throw new BadImageFormatException(),
        };
    }

    /// <summary>Arrays of arrays are not valid in custom attributes.</summary>
    private static CAType ElementType(CAType t) => t.Code != SerializationTypeCode.SZArray ? t : throw new BadImageFormatException();

    /// <summary>
    /// A SerString that can be written losslessly: one with embedded NULs or invalid UTF-8 (decoded as U+FFFD) cannot.
    /// </summary>
    private static string? ReadString(ref BlobReader r)
    {
        string? s = r.ReadSerializedString();
        if (s is not null && (s.Contains('\0') || s.Contains('\uFFFD')))
        {
            throw new BadImageFormatException();
        }

        return s;
    }

    private static string Keyword(SerializationTypeCode code) => code switch
    {
        SerializationTypeCode.Boolean => "bool",
        SerializationTypeCode.Char => "char",
        SerializationTypeCode.SByte => "int8",
        SerializationTypeCode.Byte => "uint8",
        SerializationTypeCode.Int16 => "int16",
        SerializationTypeCode.UInt16 => "uint16",
        SerializationTypeCode.Int32 => "int32",
        SerializationTypeCode.UInt32 => "uint32",
        SerializationTypeCode.Int64 => "int64",
        SerializationTypeCode.UInt64 => "uint64",
        SerializationTypeCode.Single => "float32",
        SerializationTypeCode.Double => "float64",
        SerializationTypeCode.String => "string",
        SerializationTypeCode.Type => "type",
        SerializationTypeCode.TaggedObject => "object",
        _ => throw new BadImageFormatException(),
    };

    private static void AppendResolvedType(Dasm dasm, StringBuilder builder, string name)
    {
        EntityHandle type = ResolveReflectionNotation(dasm, name);
        if (type.IsNil)
        {
            builder.Append($"{dasm.KEYWORD("class ")}'{dasm.UnquotedProperName(name)}'");
        }
        else
        {
            dasm.Signatures.PrettyPrintClass(builder, type);
        }
    }

    /// <summary>The type of a named argument: "int32", "string[]", "type", "object[]", "enum class 'N.E'"...</summary>
    private static void AppendEncodedType(Dasm dasm, StringBuilder builder, CAType t)
    {
        switch (t.Code)
        {
            case SerializationTypeCode.SZArray:
                AppendEncodedType(dasm, builder, t.Element!);
                builder.Append("[]");
                break;
            case SerializationTypeCode.Enum:
                builder.Append(dasm.KEYWORD("enum "));
                AppendResolvedType(dasm, builder, t.EnumName!);
                break;
            default:
                builder.Append(dasm.KEYWORD(Keyword(t.Code)));
                break;
        }
    }

    /// <summary>
    /// Appends a value of type t, such as "int32(5)", "string[2]('a' nullref)" or "object(type(class C))",
    /// read from r, which must not go past end.
    /// </summary>
    private static void AppendArgument(Dasm dasm, ref BlobReader r, int end, CAType t, StringBuilder builder)
    {
        if (r.Offset >= end)
        {
            throw new BadImageFormatException();
        }

        string appendix = "";
        int count = 1;
        bool isArray = t.Code == SerializationTypeCode.SZArray;
        if (isArray)
        {
            int n = r.ReadInt32();
            if (n < -1)
            {
                throw new BadImageFormatException();
            }

            appendix = "[" + n.ToString(CultureInfo.InvariantCulture) + "]";
            count = n == -1 ? 0 : n; // -1 is a null array
            t = t.Element!;
        }

        // An enum value is shown as its underlying type.
        SerializationTypeCode code = t.Code == SerializationTypeCode.Enum ? UnderlyingTypeOfEnumValue(dasm, t, end - r.Offset, isArray) : t.Code;
        builder.Append($"{dasm.KEYWORD(Keyword(code))}{appendix}(");
        for (int i = 0; i < count; i++)
        {
            if (i != 0)
            {
                builder.Append(' ');
            }

            AppendElement(dasm, ref r, end, code, builder);
            if (r.Offset > end)
            {
                throw new BadImageFormatException();
            }
        }

        builder.Append(')');
    }

    private static SerializationTypeCode UnderlyingTypeOfEnumValue(Dasm dasm, CAType t, int remaining, bool isArray)
    {
        PrimitiveTypeCode? underlying = UnderlyingTypeOfEnum(dasm, !t.EnumType.IsNil ? t.EnumType : ResolveReflectionNotation(dasm, t.EnumName!));
        if (underlying is not null)
        {
            return (SerializationTypeCode)underlying.Value;
        }

        // Unknown enum: infer the size from the rest of the value, which only works for the last one.
        return isArray ? throw new BadImageFormatException() : remaining switch
        {
            1 => SerializationTypeCode.Byte,
            2 => SerializationTypeCode.Int16,
            4 => SerializationTypeCode.Int32,
            8 => SerializationTypeCode.Int64,
            _ => throw new BadImageFormatException(),
        };
    }

    private static void AppendElement(Dasm dasm, ref BlobReader r, int end, SerializationTypeCode code, StringBuilder builder)
    {
        CultureInfo inv = CultureInfo.InvariantCulture;
        switch (code)
        {
            case SerializationTypeCode.Boolean:
                builder.Append(dasm.KEYWORD(r.ReadByte() switch
                {
                    0 => "false",
                    1 => "true",
                    _ => throw new BadImageFormatException(), // not representable as bool(...)
                }));
                break;
            case SerializationTypeCode.Char:
                builder.Append($"0x{r.ReadUInt16().ToString("X4", inv)}");
                break;
            case SerializationTypeCode.SByte:
                builder.Append(r.ReadSByte().ToString(inv));
                break;
            case SerializationTypeCode.Byte:
                builder.Append(r.ReadByte().ToString(inv));
                break;
            case SerializationTypeCode.Int16:
                builder.Append(r.ReadInt16().ToString(inv));
                break;
            case SerializationTypeCode.UInt16:
                builder.Append(r.ReadUInt16().ToString(inv));
                break;
            case SerializationTypeCode.Int32:
            case SerializationTypeCode.UInt32:
                // Both are shown as signed.
                builder.Append(r.ReadInt32().ToString(inv));
                break;
            case SerializationTypeCode.Int64:
            case SerializationTypeCode.UInt64:
                builder.Append(r.ReadInt64().ToString(inv));
                break;
            case SerializationTypeCode.Single:
            {
                uint bits = r.ReadUInt32();
                float f = BitConverter.UInt32BitsToSingle(bits);
                string s = Dasm.ToStringWithDecimalSeparator(f, 8);
                if (!float.IsFinite(f) || BitConverter.SingleToUInt32Bits(float.Parse(s, inv)) != bits)
                {
                    s = "0x" + bits.ToString("X8", inv);
                }

                builder.Append(s);
                break;
            }

            case SerializationTypeCode.Double:
            {
                ulong bits = r.ReadUInt64();
                double d = BitConverter.UInt64BitsToDouble(bits);
                string s = Dasm.ToStringWithDecimalSeparator(d, 17);
                if (!double.IsFinite(d) || BitConverter.DoubleToUInt64Bits(double.Parse(s, inv)) != bits)
                {
                    s = "0x" + bits.ToString("X", inv);
                }

                builder.Append(s);
                break;
            }

            case SerializationTypeCode.String:
            {
                string? s = ReadString(ref r);
                if (s is null)
                {
                    builder.Append(dasm.KEYWORD("nullref"));
                }
                else
                {
                    builder.Append($"'{dasm.UnquotedProperName(s)}'");
                }

                break;
            }

            case SerializationTypeCode.Type:
            {
                string? s = ReadString(ref r);
                if (s is null)
                {
                    builder.Append(dasm.KEYWORD("nullref"));
                }
                else
                {
                    AppendResolvedType(dasm, builder, s);
                }

                break;
            }

            case SerializationTypeCode.TaggedObject:
                AppendArgument(dasm, ref r, end, ReadEncodedType(ref r), builder);
                break;
            default:
                throw new BadImageFormatException();
        }
    }

    /// <summary>Appends count named arguments, one per line, which must end exactly at end.</summary>
    private static void AppendNamedArguments(Dasm dasm, ref BlobReader r, int count, int end, StringBuilder builder)
    {
        for (int i = 0; i < count; i++)
        {
            if (r.Offset >= end)
            {
                throw new BadImageFormatException();
            }

            builder.Append(dasm.KEYWORD((CustomAttributeNamedArgumentKind)r.ReadByte() switch
            {
                CustomAttributeNamedArgumentKind.Field => "field ",
                CustomAttributeNamedArgumentKind.Property => "property ",
                _ => throw new BadImageFormatException(),
            }));
            CAType t = ReadEncodedType(ref r);
            AppendEncodedType(dasm, builder, t);
            string name = ReadString(ref r) ?? throw new BadImageFormatException();
            builder.Append($" '{dasm.UnquotedProperName(name)}' = ");
            AppendArgument(dasm, ref r, end, t, builder);
            builder.Append('\n');
        }

        if (r.Offset != end)
        {
            throw new BadImageFormatException();
        }
    }

    /// <summary>
    /// Appends " = {...}" to line (possibly emitting preceding lines); returns false if the blob cannot be shown verbally.
    /// </summary>
    private static bool PrettyPrintCustomAttributeBlob(Dasm dasm, EntityHandle ctor, byte[] blob, StringBuilder line)
    {
        byte[]? sig = dasm.GetMethodSig(ctor);
        if (sig is null)
        {
            return false;
        }

        StringBuilder builder = new();
        int numElements;
        try
        {
            numElements = AppendCustomAttributeValue(dasm, sig, blob, builder);
        }
        catch (BadImageFormatException)
        {
            return false;
        }

        string[] segments = builder.ToString().Split('\n');
        int init = line.Length;
        if (Dasm.Utf8Length(line) > 80)
        {
            dasm.PrintLine(line);
            line.Clear();
            line.Append($"{dasm.Indent}        ");
            init = line.Length;
        }

        line.Append(segments[0]);
        init += 4;
        int bl = dasm.Indent.Length;
        for (int n = 1; n < numElements; n++)
        {
            dasm.PrintLine(line);
            line.Length = init;
            for (int i = bl; i < init; i++)
            {
                line[i] = ' ';
            }

            line.Append(n < segments.Length ? segments[n] : "");
        }

        line.Append('}');
        if (dasm.Options.ShowBytes)
        {
            dasm.PrintLine(line);
            dasm.PushIndent("  //    ");
            line.Clear();
            line.Append($"{dasm.Indent} = ( ");
            dasm.DumpByteArray(line, blob);
            dasm.PopIndent(8);
        }

        return true;
    }

    /// <summary>Appends the constructor arguments and named arguments, one per line; returns their number.</summary>
    private static unsafe int AppendCustomAttributeValue(Dasm dasm, byte[] signature, byte[] blob, StringBuilder builder)
    {
        fixed (byte* pSig = signature, pBlob = blob)
        {
            BlobReader sig = new(pSig, signature.Length);
            BlobReader r = new(pBlob, blob.Length);
            SignatureHeader header = sig.ReadSignatureHeader();
            if (header.Kind != SignatureKind.Method || header.IsGeneric)
            {
                throw new BadImageFormatException();
            }

            int numArgs = sig.ReadCompressedInteger();
            SignatureTypeCode returnType;
            while ((returnType = sig.ReadSignatureTypeCode()) is SignatureTypeCode.RequiredModifier or SignatureTypeCode.OptionalModifier)
            {
                sig.ReadTypeHandle();
            }

            if (returnType != SignatureTypeCode.Void || r.ReadUInt16() != 1) // the prolog
            {
                throw new BadImageFormatException();
            }

            builder.Append(" = {");
            int argsEnd = blob.Length - 2; // the number of named arguments follows
            for (int i = 0; i < numArgs; i++)
            {
                AppendArgument(dasm, ref r, argsEnd, ReadParameterType(ref sig), builder);
                builder.Append('\n');
            }

            int numPairs = r.ReadUInt16();
            AppendNamedArguments(dasm, ref r, numPairs, blob.Length, builder);
            return numArgs + numPairs;
        }
    }

    /// <summary>
    /// DumpPermissionSetBlob: the binary (".") permission set format, shown as attribute-like name/value pairs.
    /// </summary>
    private static bool DumpPermissionSetBlob(Dasm dasm, StringBuilder line, BlobHandle permissionSet)
    {
        StringBuilder builder = new();
        try
        {
            BlobReader r = dasm.Metadata.GetBlobReader(permissionSet);
            if (r.Length == 0 || r.ReadByte() != '.')
            {
                return false;
            }

            builder.Append(" = {");
            int nAttrs = r.ReadCompressedInteger();
            for (int iAttr = 0; iAttr < nAttrs; iAttr++)
            {
                AppendResolvedType(dasm, builder, ReadString(ref r) ?? throw new BadImageFormatException());
                builder.Append(" = {");
                int l = r.ReadCompressedInteger();
                if (l > 0)
                {
                    int end = r.Offset + l;
                    int props = r.ReadCompressedInteger();
                    AppendNamedArguments(dasm, ref r, props, end, builder);
                    if (props > 0)
                    {
                        builder.Length--; // the last newline
                    }
                }

                builder.Append(iAttr == nAttrs - 1 ? "}" : "}, ");
            }

            if (r.RemainingBytes != 0)
            {
                return false;
            }

            builder.Append('}');
        }
        catch (BadImageFormatException)
        {
            return false;
        }

        string sz = builder.ToString();
        int prefixLen = line.Length;
        int szptr = prefixLen;
        int pc;
        while ((pc = sz.IndexOf("}, ", StringComparison.Ordinal)) >= 0)
        {
            line.Length = szptr;
            line.Append(sz, 0, pc + 2);
            dasm.PrintLine(line);
            sz = sz.Substring(pc + 3);
            if (szptr == prefixLen)
            {
                szptr += 4;
            }

            line.Clear();
            line.Append(' ', szptr);
        }

        line.Length = szptr;
        line.Append(sz);
        return true;
    }
}
