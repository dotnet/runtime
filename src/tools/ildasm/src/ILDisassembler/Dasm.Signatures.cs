// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.InteropServices;
using System.Text;
using static ILDisassembler.MetadataHelpers;
using static System.Globalization.CultureInfo;

namespace ILDisassembler;

/// <summary>Signature formatting.</summary>
internal sealed partial class Dasm
{
    // The owners used to resolve !n and !!n to generic parameter names.
    private EntityHandle _varOwner;
    private EntityHandle _mvarOwner;

    /// <summary>Names and attributes of the parameters (or locals) printed with a signature.</summary>
    internal struct ParamDescriptor
    {
        public string? Name;
        public ParameterAttributes Attr;
        public ParameterHandle Param;
    }

    /// <summary>
    /// Labels of instruction offsets: either a "&lt;prefix&gt;_&lt;n&gt;" name generator or an explicit name table.
    /// </summary>
    internal sealed class SigLabel
    {
        public string Prefix = "";
        public int StartIndex;
        public ParamDescriptor[]? Names;
    }

    /// <summary>
    /// PrettyPrintSig: returns the formatted signature appended to 'prefix'; name==null means a local var sig.
    /// </summary>
    private unsafe string PrettyPrintSig(byte[] sig, string? name, string prefix = "", SigLabel? label = null, bool printTyArity = false)
    {
        StringBuilder sb = new(prefix);
        try
        {
            fixed (byte* p = sig)
            {
                BlobReader r = new(p, sig.Length);
                PrettyPrintSignature(ref r, name, sb, label, printTyArity);
            }
        }
        catch (Exception e) when (e is IndexOutOfRangeException or BadImageFormatException)
        {
            sb.Clear();
            sb.Append("ERROR PARSING THE SIGNATURE");
        }

        return sb.ToString();
    }

    /// <summary>Formats the method, field or local signature at the reader, which ends with the blob.</summary>
    private void PrettyPrintSignature(ref BlobReader r, string? name, StringBuilder builder, SigLabel? label, bool printTyArity)
    {
        int numArgs;
        int numTyArgs = 0;
        int ixArg = 0;
        string openpar = "(";
        string closepar = ")";
        ParamDescriptor[]? argNames = null;
        string labelPrefix = "";

        if (label is not null)
        {
            ixArg = label.StartIndex;
            labelPrefix = label.Prefix;
            argNames = label.Names;
        }

        if (name is not null)
        {
            SignatureHeader header = r.ReadSignatureHeader();

            if (header.Kind == SignatureKind.Field)
            {
                PrettyPrintType(ref r, builder);
                if (name.Length != 0)
                {
                    builder.Append($" {name}");
                }

                return;
            }

            if (header.HasExplicitThis)
            {
                builder.Append(KEYWORD("explicit "));
            }

            if (header.IsInstance)
            {
                builder.Append(KEYWORD("instance "));
            }

            if (header.Kind == SignatureKind.MethodSpecification)
            {
                openpar = LTN();
                closepar = GTN();
            }
            else
            {
                // Not header.CallingConvention, which is Default for the values it does not define.
                SignatureCallingConvention callConv = (SignatureCallingConvention)(header.RawValue & SignatureHeader.CallingConventionOrKindMask);
                string? cc = callConv switch
                {
                    SignatureCallingConvention.Default => "",
                    SignatureCallingConvention.CDecl => "unmanaged cdecl ",
                    SignatureCallingConvention.StdCall => "unmanaged stdcall ",
                    SignatureCallingConvention.ThisCall => "unmanaged thiscall ",
                    SignatureCallingConvention.FastCall => "unmanaged fastcall ",
                    SignatureCallingConvention.VarArgs => "vararg ",
                    SignatureCallingConvention.Unmanaged => "unmanaged ",
                    _ => null,
                };
                builder.Append(KEYWORD(cc ?? $"callconv({(int)callConv}) "));
            }

            if (header.IsGeneric)
            {
                numTyArgs = r.ReadCompressedInteger();
            }

            numArgs = r.ReadCompressedInteger();
            if (header.Kind != SignatureKind.MethodSpecification)
            {
                // return type
                if (argNames is not null)
                {
                    builder.Append(DumpParamAttr(argNames[ixArg + numArgs].Attr));
                }

                PrettyPrintType(ref r, builder);
                if (argNames is not null)
                {
                    builder.Append($" {DumpMarshaling(argNames[ixArg + numArgs].Param)}");
                }

                if (name.Length != 0)
                {
                    builder.Append($" {name}");
                }

                if (numTyArgs != 0 && printTyArity)
                {
                    builder.Append(InvariantCulture, $"{LTN()}[{numTyArgs}]{GTN()}");
                }
            }
        }
        else
        {
            r.ReadSignatureHeader(); // SignatureKind.LocalVariables
            numArgs = r.ReadCompressedInteger();
        }

        builder.Append(openpar);

        bool needComma = false;
        while (r.RemainingBytes > 0)
        {
            if (name is not null)
            {
                if ((SignatureTypeCode)PeekByte(r) == SignatureTypeCode.Sentinel)
                {
                    if (needComma)
                    {
                        builder.Append(',');
                    }

                    builder.Append("...");
                    r.ReadByte();
                }
                else
                {
                    if (numArgs == 0)
                    {
                        break;
                    }

                    if (needComma)
                    {
                        builder.Append(',');
                    }

                    if (argNames is not null)
                    {
                        builder.Append(DumpParamAttr(argNames[ixArg].Attr));
                    }

                    PrettyPrintType(ref r, builder);
                    if (label is not null)
                    {
                        if (argNames is not null)
                        {
                            builder.Append($" {DumpMarshaling(argNames[ixArg].Param)}{ProperName(argNames[ixArg].Name ?? "")}");
                            ixArg++;
                        }
                        else
                        {
                            builder.Append(InvariantCulture, $" {labelPrefix}_{ixArg++}");
                        }
                    }

                    --numArgs;
                }
            }
            else
            {
                if (numArgs == 0)
                {
                    break;
                }

                if (argNames is not null && (uint)argNames[ixArg].Attr == 0xFFFFFFFF)
                {
                    PrettyPrintType(ref r, new StringBuilder());
                    ixArg++;
                    numArgs--;
                    continue;
                }

                if (needComma)
                {
                    builder.Append(',');
                }

                if (argNames is not null)
                {
                    builder.Append(InvariantCulture, $"[{((int)argNames[ixArg].Attr)}] ");
                }

                PrettyPrintType(ref r, builder);
                if (label is not null)
                {
                    if (argNames is not null)
                    {
                        builder.Append($" {ProperLocalName(argNames[ixArg++].Name ?? "")}");
                    }
                    else
                    {
                        builder.Append(InvariantCulture, $" {labelPrefix}_{ixArg++}");
                    }
                }

                --numArgs;
            }

            needComma = true;
        }

        if (numArgs > 0)
        {
            builder.Append(ERRORMSG(" [SIGNATURE ENDED PREMATURELY]"));
        }

        builder.Append(closepar);
    }

    private static byte PeekByte(BlobReader r) => r.ReadByte();

    /// <summary>A TypeDefOrRefOrSpecEncoded token (ECMA-335 II.23.2.8).</summary>
    private static EntityHandle ReadTypeHandle(ref BlobReader r)
    {
        EntityHandle h = r.ReadTypeHandle();
        return h.Kind == HandleKind.ModuleDefinition ? throw new BadImageFormatException() : h;
    }

    private void PrettyPrintType(ref BlobReader r, StringBuilder builder)
    {
        StringBuilder appendix = new();
        bool reiterate;
        do
        {
            reiterate = false;
            SignatureTypeCode typ = (SignatureTypeCode)r.ReadByte();
            string? str = typ switch
            {
                SignatureTypeCode.Void => "void",
                SignatureTypeCode.Boolean => "bool",
                SignatureTypeCode.Char => "char",
                SignatureTypeCode.SByte => "int8",
                SignatureTypeCode.Byte => "uint8",
                SignatureTypeCode.Int16 => "int16",
                SignatureTypeCode.UInt16 => "uint16",
                SignatureTypeCode.Int32 => "int32",
                SignatureTypeCode.UInt32 => "uint32",
                SignatureTypeCode.Int64 => "int64",
                SignatureTypeCode.UInt64 => "uint64",
                SignatureTypeCode.Single => "float32",
                SignatureTypeCode.Double => "float64",
                SignatureTypeCode.UIntPtr => "native uint",
                SignatureTypeCode.IntPtr => "native int",
                SignatureTypeCode.Object => "object",
                SignatureTypeCode.String => "string",
                SignatureTypeCode.TypedReference => "typedref",
                _ => null,
            };
            if (str is not null)
            {
                builder.Append(KEYWORD(str));
                continue;
            }

            switch (typ)
            {
                case ValueTypeTypeCode:
                case ClassTypeCode:
                {
                    builder.Append(KEYWORD(typ == ValueTypeTypeCode ? "valuetype " : "class "));
                    PrettyPrintClass(builder, ReadTypeHandle(ref r));
                    break;
                }

                case SignatureTypeCode.SZArray:
                    appendix.Insert(0, "[]");
                    reiterate = true;
                    break;

                case SignatureTypeCode.Array:
                    PrettyPrintType(ref r, builder);
                    AppendArrayShape(builder, ReadArrayShape(ref r));
                    break;

                case SignatureTypeCode.GenericTypeParameter:
                {
                    builder.Append('!');
                    int n = r.ReadCompressedInteger();
                    if (!PrettyPrintGP(_varOwner, builder, n))
                    {
                        builder.Append(n.ToString(CultureInfo.InvariantCulture));
                    }

                    break;
                }

                case SignatureTypeCode.GenericMethodParameter:
                {
                    builder.Append("!!");
                    int n = r.ReadCompressedInteger();
                    if (!PrettyPrintGP(_mvarOwner, builder, n))
                    {
                        builder.Append(n.ToString(CultureInfo.InvariantCulture));
                    }

                    break;
                }

                case SignatureTypeCode.FunctionPointer:
                    builder.Append(KEYWORD("method "));
                    PrettyPrintSignature(ref r, "*", builder, null, false);
                    break;

                case SignatureTypeCode.GenericTypeInstance:
                {
                    PrettyPrintType(ref r, builder);
                    builder.Append(LTN());
                    int numArgs = r.ReadCompressedInteger();
                    bool needComma = false;
                    while (numArgs-- > 0)
                    {
                        if (needComma)
                        {
                            builder.Append(',');
                        }

                        PrettyPrintType(ref r, builder);
                        needComma = true;
                    }

                    builder.Append(GTN());
                    break;
                }

                case SignatureTypeCode.OptionalModifier:
                case SignatureTypeCode.RequiredModifier:
                {
                    EntityHandle modifier = ReadTypeHandle(ref r);
                    StringBuilder tmp = new();
                    tmp.Append(KEYWORD(typ == SignatureTypeCode.OptionalModifier ? " modopt(" : " modreq("));
                    PrettyPrintClass(tmp, modifier);
                    tmp.Append(')');
                    appendix.Insert(0, tmp.ToString());
                    reiterate = true;
                    break;
                }

                case SignatureTypeCode.Pinned:
                    appendix.Insert(0, " pinned");
                    reiterate = true;
                    break;

                case SignatureTypeCode.Pointer:
                    appendix.Insert(0, "*");
                    reiterate = true;
                    break;

                case SignatureTypeCode.ByReference:
                    appendix.Insert(0, AMP());
                    reiterate = true;
                    break;

                default:
                    builder.Append(ERRORMSG($"/* UNKNOWN TYPE (0x{(byte)typ:X})*/"));
                    break;
            }
        }
        while (reiterate);

        builder.Append(appendix);
    }

    /// <summary>An ArrayShape (ECMA-335 II.23.2.13), read as <see cref="SignatureDecoder{TType, TGenericContext}"/> does.</summary>
    private static ArrayShape ReadArrayShape(ref BlobReader r)
    {
        int rank = r.ReadCompressedInteger();
        ImmutableArray<int>.Builder sizes = ImmutableArray.CreateBuilder<int>(r.ReadCompressedInteger());
        for (int i = 0; i < sizes.Capacity; i++)
        {
            sizes.Add(r.ReadCompressedInteger());
        }

        ImmutableArray<int>.Builder lowerBounds = ImmutableArray.CreateBuilder<int>(r.ReadCompressedInteger());
        for (int i = 0; i < lowerBounds.Capacity; i++)
        {
            lowerBounds.Add(r.ReadCompressedSignedInteger());
        }

        return new ArrayShape(rank, sizes.MoveToImmutable(), lowerBounds.MoveToImmutable());
    }

    /// <summary>The bounds of an array: "[...]" for a single dimension without bounds, lower...upper or the size of each dimension.</summary>
    internal static void AppendArrayShape(StringBuilder builder, ArrayShape shape)
    {
        builder.Append('[');
        if (shape.Rank == 1 && shape.Sizes.IsEmpty && shape.LowerBounds.IsEmpty)
        {
            builder.Append("...");
        }
        else
        {
            for (int i = 0; i < shape.Rank; i++)
            {
                int lowerBound = i < shape.LowerBounds.Length ? shape.LowerBounds[i] : 0;
                if (lowerBound == 0 && i < shape.Sizes.Length)
                {
                    builder.Append(shape.Sizes[i].ToString(CultureInfo.InvariantCulture));
                }
                else if (i < shape.LowerBounds.Length)
                {
                    builder.Append(lowerBound.ToString(CultureInfo.InvariantCulture));
                    builder.Append("...");
                    if (i < shape.Sizes.Length)
                    {
                        builder.Append((lowerBound + shape.Sizes[i] - 1).ToString(CultureInfo.InvariantCulture));
                    }
                }

                if (i < shape.Rank - 1)
                {
                    builder.Append(',');
                }
            }
        }

        builder.Append(']');
    }

    internal string PrettyPrintClass(EntityHandle h)
    {
        StringBuilder sb = new();
        PrettyPrintClass(sb, h);
        return sb.ToString();
    }

    internal void PrettyPrintClass(StringBuilder builder, EntityHandle h)
    {
        if (h.IsNil && h.Kind == HandleKind.ModuleDefinition)
        {
            builder.Append("[*]");
            return;
        }

        if (!IsValid(h) && h.Kind != HandleKind.ModuleDefinition)
        {
            builder.Append(ERRORMSG($" [ERROR: INVALID TOKEN 0x{MetadataTokens.GetToken(h):X8}] "));
            return;
        }

        switch (h.Kind)
        {
            case HandleKind.TypeReference:
            case HandleKind.TypeDefinition:
            {
                string name, ns;
                EntityHandle encloser;
                if (h.Kind == HandleKind.TypeReference)
                {
                    TypeReference tr = _md.GetTypeReference((TypeReferenceHandle)h);
                    // A nil resolution scope prints as [*].
                    encloser = NilAsDefault(tr.ResolutionScope);
                    (name, ns) = (Str(tr.Name), Str(tr.Namespace));
                }
                else
                {
                    TypeDefinition td = _md.GetTypeDefinition((TypeDefinitionHandle)h);
                    encloser = td.GetDeclaringType();
                    (name, ns) = (Str(td.Name), Str(td.Namespace));
                }

                name = MakeNameIfNone(name, h);
                if (encloser.Kind == HandleKind.ModuleDefinition || !encloser.IsNil)
                {
                    PrettyPrintClass(builder, encloser);
                    if (encloser.Kind is HandleKind.TypeReference or HandleKind.TypeDefinition)
                    {
                        builder.Append('/');
                    }
                }

                if (h.Kind == HandleKind.TypeDefinition)
                {
                    string fn = ns.Length != 0 ? ProperName(ns) + "." + ProperName(name) : ProperName(name);
                    builder.Append(JUMPPT(fn, h));
                }
                else
                {
                    if (ns.Length != 0)
                    {
                        builder.Append($"{ProperName(ns)}.");
                    }

                    builder.Append(ProperName(name));
                }

                if (_options.ShowTokens)
                {
                    builder.Append(COMMENT($"{Token(h):X8}", CommentFormat.MultiLine));
                }

                break;
            }

            case HandleKind.AssemblyReference:
            {
                int row = MetadataTokens.GetRowNumber(h);
                string? name = row <= _asmRefNames.Length ? _asmRefNames[row - 1] : null;
                name ??= Str(_md.GetAssemblyReference((AssemblyReferenceHandle)h).Name);
                if (name.Length != 0)
                {
                    builder.Append($"[{JUMPPT(ProperName(name), h)}");
                    if (_options.ShowTokens)
                    {
                        builder.Append(COMMENT($"{Token(h):X8}", CommentFormat.MultiLine));
                    }

                    builder.Append(']');
                }

                break;
            }

            case HandleKind.AssemblyDefinition:
            {
                string name = Str(_md.GetAssemblyDefinition().Name);
                if (name.Length != 0)
                {
                    builder.Append($"[{JUMPPT(ProperName(name), h)}");
                    if (_options.ShowTokens)
                    {
                        builder.Append(COMMENT($"/* {Token(h):X8} */"));
                    }

                    builder.Append(']');
                }

                break;
            }

            case HandleKind.ModuleReference:
            {
                string name = Str(_md.GetModuleReference((ModuleReferenceHandle)h).Name);
                if (name.Length != 0)
                {
                    builder.Append($"[{KEYWORD(".module ")}{JUMPPT(ProperName(name), h)}");
                    if (_options.ShowTokens)
                    {
                        builder.Append(COMMENT($"{Token(h):X8}", CommentFormat.MultiLine));
                    }

                    builder.Append(']');
                }

                break;
            }

            case HandleKind.TypeSpecification:
            {
                BlobReader r = _md.GetBlobReader(_md.GetTypeSpecification((TypeSpecificationHandle)h).Signature);
                try
                {
                    PrettyPrintType(ref r, builder);
                }
                catch (BadImageFormatException)
                {
                    builder.Append(ERRORMSG($" [ERROR: INVALID TYPE SIGNATURE 0x{Token(h):X8}] "));
                }

                if (_options.ShowTokens)
                {
                    builder.Append(COMMENT($"{Token(h):X8}", CommentFormat.MultiLine));
                }

                break;
            }

            case HandleKind.ModuleDefinition:
                break;

            default:
                builder.Append(ERRORMSG($" [ERROR: INVALID TOKEN TYPE 0x{Token(h):X8}] "));
                break;
        }
    }

    /// <summary>
    /// PrettyPrintGP: prints the name of generic parameter n of owner, unless the name is missing or ambiguous.
    /// </summary>
    private bool PrettyPrintGP(EntityHandle owner, StringBuilder builder, int n)
    {
        if (owner.Kind is not (HandleKind.TypeDefinition or HandleKind.MethodDefinition) || !IsValid(owner))
        {
            return false;
        }

        ImmutableArray<GenericParameterHandle> gps = GetGenericParams(owner);
        if (gps.Length <= n)
        {
            return false;
        }

        string[] names = new string[gps.Length];
        int nx = -1;
        int ix = 0;
        foreach (GenericParameterHandle gph in gps)
        {
            GenericParameter gp = _md.GetGenericParameter(gph);
            names[ix] = Str(gp.Name);
            if (gp.Index == n)
            {
                nx = ix;
            }

            ix++;
        }

        if (nx < 0)
        {
            return false;
        }

        for (int i = 0; i < names.Length; i++)
        {
            if (i != nx && names[i] == names[nx])
            {
                return false;
            }
        }

        builder.Append(ProperName(names[nx]));
        return true;
    }

    private string DumpParamAttr(ParameterAttributes attr)
    {
        StringBuilder sb = new();
        if ((attr & ParameterAttributes.In) != 0)
        {
            sb.Append(KEYWORD("[in]"));
        }

        if ((attr & ParameterAttributes.Out) != 0)
        {
            sb.Append(KEYWORD("[out]"));
        }

        if ((attr & ParameterAttributes.Optional) != 0)
        {
            sb.Append(KEYWORD("[opt]"));
        }

        if (sb.Length != 0)
        {
            sb.Append(' ');
        }

        return sb.ToString();
    }

#pragma warning disable CS0618 // Some marshaling types are obsolete, but marshaling descriptors still use them.
    private static string? SimpleNativeType(UnmanagedType t) => t switch
    {
        UnmanagedType.Bool => " bool",
        UnmanagedType.I1 => " int8",
        UnmanagedType.U1 => " unsigned int8",
        UnmanagedType.I2 => " int16",
        UnmanagedType.U2 => " unsigned int16",
        UnmanagedType.I4 => " int32",
        UnmanagedType.U4 => " unsigned int32",
        UnmanagedType.I8 => " int64",
        UnmanagedType.U8 => " unsigned int64",
        UnmanagedType.R4 => " float32",
        UnmanagedType.R8 => " float64",
        UnmanagedType.Currency => " currency",
        UnmanagedType.BStr => " bstr",
        UnmanagedType.LPStr => " lpstr",
        UnmanagedType.LPWStr => " lpwstr",
        UnmanagedType.LPTStr => " lptstr",
        UnmanagedType.Struct => " struct",
        UnmanagedType.Error => " error",
        UnmanagedType.SysInt => " int",
        UnmanagedType.SysUInt => " uint",
        UnmanagedType.VBByRefStr => " byvalstr",
        UnmanagedType.AnsiBStr => " ansi bstr",
        UnmanagedType.TBStr => " tbstr",
        UnmanagedType.VariantBool => " variant bool",
        UnmanagedType.FunctionPtr => " method",
        UnmanagedType.AsAny => " as any",
        UnmanagedType.LPStruct => " lpstruct",
        // The types with arguments, handled by FormatMarshaling.
        UnmanagedType.SafeArray or UnmanagedType.LPArray or UnmanagedType.ByValTStr or UnmanagedType.ByValArray
            or UnmanagedType.Interface or UnmanagedType.IUnknown or UnmanagedType.IDispatch or UnmanagedType.CustomMarshaler => "",
        // The native types that UnmanagedType does not define.
        _ when t == UnmanagedType.Void => " void",
        _ when t == UnmanagedType.SysChar => " syschar",
        _ when t == UnmanagedType.Variant => " variant",
        _ when t == UnmanagedType.Decimal => " decimal",
        _ when t == UnmanagedType.Date => " date",
        _ when t == UnmanagedType.ObjectRef => " objectref",
        _ when t == UnmanagedType.NestedStruct => " nested struct",
        _ when t == UnmanagedType.Ptr || t == UnmanagedType.End || t == UnmanagedType.Max => "",
        _ => null,
    };

    private static string? VariantTypeName(VarEnum vt) => vt switch
    {
        VarEnum.VT_EMPTY => "",
        VarEnum.VT_NULL => " null",
        VarEnum.VT_VARIANT => " variant",
        VarEnum.VT_CY => " currency",
        VarEnum.VT_VOID => " void",
        VarEnum.VT_BOOL => " bool",
        VarEnum.VT_I1 => " int8",
        VarEnum.VT_I2 => " int16",
        VarEnum.VT_I4 => " int32",
        VarEnum.VT_I8 => " int64",
        VarEnum.VT_R4 => " float32",
        VarEnum.VT_R8 => " float64",
        VarEnum.VT_UI1 => " unsigned int8",
        VarEnum.VT_UI2 => " unsigned int16",
        VarEnum.VT_UI4 => " unsigned int32",
        VarEnum.VT_UI8 => " unsigned int64",
        VarEnum.VT_PTR => " *",
        VarEnum.VT_DECIMAL => " decimal",
        VarEnum.VT_DATE => " date",
        VarEnum.VT_BSTR => " bstr",
        VarEnum.VT_LPSTR => " lpstr",
        VarEnum.VT_LPWSTR => " lpwstr",
        VarEnum.VT_UNKNOWN => " iunknown",
        VarEnum.VT_DISPATCH => " idispatch",
        VarEnum.VT_SAFEARRAY => " safearray",
        VarEnum.VT_INT => " int",
        VarEnum.VT_UINT => " unsigned int",
        VarEnum.VT_ERROR => " error",
        VarEnum.VT_HRESULT => " hresult",
        VarEnum.VT_CARRAY => " carray",
        VarEnum.VT_USERDEFINED => " userdefined",
        VarEnum.VT_RECORD => " record",
        VarEnum.VT_FILETIME => " filetime",
        VarEnum.VT_BLOB => " blob",
        VarEnum.VT_STREAM => " stream",
        VarEnum.VT_STORAGE => " storage",
        VarEnum.VT_STREAMED_OBJECT => " streamed_object",
        VarEnum.VT_STORED_OBJECT => " stored_object",
        VarEnum.VT_BLOB_OBJECT => " blob_object",
        VarEnum.VT_CF => " cf",
        VarEnum.VT_CLSID => " clsid",
        _ => null,
    };

    /// <summary>
    /// DumpMarshaling: " marshal(...) " for the field or parameter, or "" if it has no marshaling info.
    /// </summary>
    private string DumpMarshaling(EntityHandle h)
    {
        byte[]? blob = GetMarshalBlob(h);
        if (blob is null || blob.Length == 0)
        {
            return "";
        }

        try
        {
            return FormatMarshaling(blob);
        }
        catch (BadImageFormatException)
        {
            StringBuilder sb = new();
            sb.Append($" {KEYWORD("marshal")}({{");
            foreach (byte b in blob)
            {
                sb.Append($" {b:X2}");
            }

            sb.Append(" }) ");
            return sb.ToString();
        }
    }

    private unsafe string FormatMarshaling(byte[] sig)
    {
        fixed (byte* p = sig)
        {
            BlobReader r = new(p, sig.Length);
            return FormatMarshaling(ref r);
        }
    }

    private string FormatMarshaling(ref BlobReader r)
    {
        uint ulData = 0;
        bool addAsterisk = false;
        bool addBrackets = false;
        StringBuilder buf = new();
        buf.Append($" {KEYWORD("marshal")}(");

        static uint Uncompress(ref BlobReader r) => (uint)r.ReadCompressedInteger();

        static string SimpleType(ref BlobReader r, out uint data)
        {
            data = Uncompress(ref r);
            return SimpleNativeType((UnmanagedType)data) ?? throw new BadImageFormatException();
        }

        static string ReadString(ref BlobReader r) => Encoding.UTF8.GetString(r.ReadBytes(r.ReadCompressedInteger()));

        void AppendBrackets(ref BlobReader r, bool readFlags)
        {
            uint sizeParam = 0xFFFFFFFF;
            uint sizeConst = 0xFFFFFFFF;
            buf.Append('[');
            if (r.RemainingBytes > 0)
            {
                sizeParam = ulData = Uncompress(ref r);
                if (r.RemainingBytes > 0)
                {
                    sizeConst = ulData = Uncompress(ref r);
                    if (readFlags && r.RemainingBytes > 0)
                    {
                        ulData = Uncompress(ref r);
                        if ((ulData & 1) == 0)
                        {
                            sizeParam = 0xFFFFFFFF;
                        }
                    }
                }
            }

            if (sizeConst != 0xFFFFFFFF)
            {
                buf.Append(((int)sizeConst).ToString(CultureInfo.InvariantCulture));
            }

            if (sizeParam != 0xFFFFFFFF)
            {
                buf.Append(InvariantCulture, $" + {(int)sizeParam}");
            }

            buf.Append(']');
        }

        while (r.RemainingBytes > 0)
        {
            ulData = (uint)UnmanagedType.Max;
            string sz = SimpleType(ref r, out ulData);
            if (sz.Length == 0)
            {
                UnmanagedType nativeType = (UnmanagedType)ulData;
                switch (nativeType)
                {
                    case var _ when nativeType == UnmanagedType.Ptr:
                        addAsterisk = true;
                        break;

                    case UnmanagedType.SafeArray:
                    {
                        buf.Append(KEYWORD(" safearray"));
                        ulData = (uint)VarEnum.VT_EMPTY;
                        if (r.RemainingBytes > 0)
                        {
                            ulData = Uncompress(ref r);
                        }

                        string vt = VariantTypeName((VarEnum)(ulData & 0x0FFF)) ?? throw new BadImageFormatException();
                        buf.Append(KEYWORD(vt));
                        string suffix = (VarEnum)(ulData & 0xF000) switch
                        {
                            VarEnum.VT_ARRAY => "[]",
                            VarEnum.VT_VECTOR => " vector",
                            VarEnum.VT_BYREF => "&",
                            VarEnum.VT_BYREF | VarEnum.VT_ARRAY => "&[]",
                            VarEnum.VT_BYREF | VarEnum.VT_VECTOR => "& vector",
                            VarEnum.VT_ARRAY | VarEnum.VT_VECTOR => "[] vector",
                            VarEnum.VT_BYREF | VarEnum.VT_ARRAY | VarEnum.VT_VECTOR => "&[] vector",
                            _ => "",
                        };
                        buf.Append(KEYWORD(suffix));
                        if (r.RemainingBytes > 0)
                        {
                            string udt = ReadString(ref r);
                            if (udt.Length != 0)
                            {
                                buf.Append($", \"{UnquotedProperName(udt)}\"");
                            }
                        }

                        break;
                    }

                    case UnmanagedType.LPArray:
                        addBrackets = true;
                        break;

                    case UnmanagedType.ByValTStr:
                        buf.Append($"{KEYWORD(" fixed sysstring")} [");
                        if (r.RemainingBytes > 0)
                        {
                            ulData = Uncompress(ref r);
                            buf.Append(((int)ulData).ToString(CultureInfo.InvariantCulture));
                        }

                        buf.Append(']');
                        break;

                    case UnmanagedType.ByValArray:
                        buf.Append($"{KEYWORD(" fixed array")} [");
                        if (r.RemainingBytes > 0)
                        {
                            ulData = Uncompress(ref r);
                            buf.Append(((int)ulData).ToString(CultureInfo.InvariantCulture));
                        }

                        buf.Append(']');
                        if (r.RemainingBytes > 0)
                        {
                            sz = SimpleType(ref r, out ulData);
                        }

                        break;

                    case UnmanagedType.Interface:
                    case UnmanagedType.IUnknown:
                    case UnmanagedType.IDispatch:
                        buf.Append(KEYWORD(nativeType switch
                        {
                            UnmanagedType.Interface => " interface",
                            UnmanagedType.IUnknown => " iunknown",
                            _ => " idispatch",
                        }));
                        sz = " ";
                        if (r.RemainingBytes > 0)
                        {
                            ulData = Uncompress(ref r);
                            buf.Append(InvariantCulture, $"({KEYWORD("iidparam")} = {((int)ulData)})");
                        }

                        break;

                    case UnmanagedType.CustomMarshaler:
                    {
                        buf.Append($"{KEYWORD(" custom")} (");
                        string guid = ReadString(ref r);
                        bool fourStrings = guid.Length != 0;
                        if (fourStrings)
                        {
                            buf.Append($"\"{UnquotedProperName(guid)}\",");
                        }

                        if (r.RemainingBytes == 0)
                        {
                            throw new BadImageFormatException();
                        }

                        string nativeName = ReadString(ref r);
                        if (fourStrings)
                        {
                            buf.Append($"\"{(nativeName.Length != 0 ? UnquotedProperName(nativeName) : "")}\",");
                        }

                        if (r.RemainingBytes == 0)
                        {
                            throw new BadImageFormatException();
                        }

                        string marshaler = ReadString(ref r);
                        buf.Append($"\"{(marshaler.Length != 0 ? UnquotedProperName(marshaler) : "")}\",");
                        if (r.RemainingBytes == 0)
                        {
                            throw new BadImageFormatException();
                        }

                        byte[] cookie = r.ReadBytes(r.ReadCompressedInteger());
                        buf.Append('"');
                        for (int i = 0; i < cookie.Length; i++)
                        {
                            if (cookie[i] == 0 && i < cookie.Length - 1)
                            {
                                buf.Append("\\0");
                            }
                            else
                            {
                                buf.Append((char)cookie[i]);
                            }
                        }

                        buf.Append('"');
                        buf.Append(')');
                        break;
                    }
                }
            }

            if (sz.Length != 0)
            {
                buf.Append(KEYWORD(sz));
                if (addAsterisk)
                {
                    buf.Append('*');
                    addAsterisk = false;
                }

                if (addBrackets)
                {
                    addBrackets = false;
                    AppendBrackets(ref r, readFlags: true);
                }
            }

            if (ulData >= (uint)UnmanagedType.Max)
            {
                break;
            }
        }

        if (addAsterisk)
        {
            buf.Append('*');
        }

        if (addBrackets)
        {
            AppendBrackets(ref r, readFlags: false);
        }

        buf.Append(") ");
        return buf.ToString();
    }

#pragma warning restore CS0618
}
