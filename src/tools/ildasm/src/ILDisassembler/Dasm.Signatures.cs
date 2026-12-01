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
    private const SignatureTypeCode ClassTypeCode = (SignatureTypeCode)SignatureTypeKind.Class;
    private const SignatureTypeCode ValueTypeTypeCode = (SignatureTypeCode)SignatureTypeKind.ValueType;

    /// <summary>The kind of a calling convention value read as a compressed integer.</summary>
    private static SignatureKind KindOf(uint callConv) => (SignatureKind)(callConv & SignatureHeader.CallingConventionOrKindMask);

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
    private string PrettyPrintSig(byte[] sig, string? name, string prefix = "", SigLabel? label = null, bool printTyArity = false)
    {
        StringBuilder sb = new(prefix);
        try
        {
            int p = 0;
            PrettyPrintSignature(sig, ref p, sig.Length, name, sb, label, printTyArity);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException or BadImageFormatException)
        {
            sb.Clear();
            sb.Append("ERROR PARSING THE SIGNATURE");
        }

        return sb.ToString();
    }

    private void PrettyPrintSignature(byte[] sig, ref int p, int typeLen, string? name, StringBuilder builder, SigLabel? label, bool printTyArity)
    {
        uint numArgs;
        uint numTyArgs = 0;
        int typeEnd = Math.Min(p + typeLen, sig.Length);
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
            SignatureHeader header = new(sig[p++]);

            if (header.Kind == SignatureKind.Field)
            {
                PrettyPrintType(sig, ref p, builder);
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
                numTyArgs = UncompressData(sig, ref p);
            }

            numArgs = UncompressData(sig, ref p);
            if (header.Kind != SignatureKind.MethodSpecification)
            {
                // return type
                if (argNames is not null)
                {
                    builder.Append(DumpParamAttr(argNames[ixArg + (int)numArgs].Attr));
                }

                PrettyPrintType(sig, ref p, builder);
                if (argNames is not null)
                {
                    builder.Append($" {DumpMarshaling(argNames[ixArg + (int)numArgs].Param)}");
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
            p++; // SignatureKind.LocalVariables
            numArgs = UncompressData(sig, ref p);
        }

        builder.Append(openpar);

        bool needComma = false;
        while (p < typeEnd)
        {
            if (name is not null)
            {
                if ((SignatureTypeCode)sig[p] == SignatureTypeCode.Sentinel)
                {
                    if (needComma)
                    {
                        builder.Append(',');
                    }

                    builder.Append("...");
                    p++;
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

                    PrettyPrintType(sig, ref p, builder);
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
                    PrettyPrintType(sig, ref p, new StringBuilder());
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

                PrettyPrintType(sig, ref p, builder);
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

    private void PrettyPrintType(byte[] sig, ref int p, StringBuilder builder)
    {
        StringBuilder appendix = new();
        bool reiterate;
        do
        {
            reiterate = false;
            SignatureTypeCode typ = (SignatureTypeCode)sig[p++];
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
                    int tk = UncompressToken(sig, ref p);
                    // A nil row.
                    if ((tk & 0xFFFFFF) == 0)
                    {
                        builder.Append("[ERROR! NIL TOKEN]");
                    }
                    else
                    {
                        PrettyPrintSigClass(builder, tk);
                    }

                    break;
                }

                case SignatureTypeCode.SZArray:
                    appendix.Insert(0, "[]");
                    reiterate = true;
                    break;

                case SignatureTypeCode.Array:
                {
                    PrettyPrintType(sig, ref p, builder);
                    uint rank = UncompressData(sig, ref p);
                    if (rank == 0)
                    {
                        builder.Append(ERRORMSG("[BAD: RANK == 0!]"));
                    }
                    else
                    {
                        int[] lowerBounds = new int[rank];
                        int[] sizes = new int[rank];
                        uint numSizes = UncompressData(sig, ref p);
                        for (uint i = 0; i < numSizes; i++)
                        {
                            uint s = UncompressData(sig, ref p);
                            if (i < rank)
                            {
                                sizes[i] = (int)s;
                            }
                        }

                        uint numLowBounds = UncompressData(sig, ref p);
                        for (uint i = 0; i < numLowBounds; i++)
                        {
                            int lb = UncompressSignedInt(sig, ref p);
                            if (i < rank)
                            {
                                lowerBounds[i] = lb;
                            }
                        }

                        builder.Append('[');
                        if (rank == 1 && numSizes == 0 && numLowBounds == 0)
                        {
                            builder.Append("...");
                        }
                        else
                        {
                            for (uint i = 0; i < rank; i++)
                            {
                                if (lowerBounds[i] == 0 && i < numSizes)
                                {
                                    builder.Append(sizes[i].ToString(CultureInfo.InvariantCulture));
                                }
                                else if (i < numLowBounds)
                                {
                                    builder.Append(lowerBounds[i].ToString(CultureInfo.InvariantCulture));
                                    builder.Append("...");
                                    if (i < numSizes)
                                    {
                                        builder.Append((lowerBounds[i] + sizes[i] - 1).ToString(CultureInfo.InvariantCulture));
                                    }
                                }

                                if (i < rank - 1)
                                {
                                    builder.Append(',');
                                }
                            }
                        }

                        builder.Append(']');
                    }

                    break;
                }

                case SignatureTypeCode.GenericTypeParameter:
                {
                    builder.Append('!');
                    int n = (int)UncompressData(sig, ref p);
                    if (!PrettyPrintGP(_varOwner, builder, n))
                    {
                        builder.Append(n.ToString(CultureInfo.InvariantCulture));
                    }

                    break;
                }

                case SignatureTypeCode.GenericMethodParameter:
                {
                    builder.Append("!!");
                    int n = (int)UncompressData(sig, ref p);
                    if (!PrettyPrintGP(_mvarOwner, builder, n))
                    {
                        builder.Append(n.ToString(CultureInfo.InvariantCulture));
                    }

                    break;
                }

                case SignatureTypeCode.FunctionPointer:
                    builder.Append(KEYWORD("method "));
                    PrettyPrintSignature(sig, ref p, 0x7FFF, "*", builder, null, false);
                    break;

                case SignatureTypeCode.GenericTypeInstance:
                {
                    PrettyPrintType(sig, ref p, builder);
                    builder.Append(LTN());
                    uint numArgs = UncompressData(sig, ref p);
                    bool needComma = false;
                    while (numArgs-- > 0)
                    {
                        if (needComma)
                        {
                            builder.Append(',');
                        }

                        PrettyPrintType(sig, ref p, builder);
                        needComma = true;
                    }

                    builder.Append(GTN());
                    break;
                }

                case SignatureTypeCode.OptionalModifier:
                case SignatureTypeCode.RequiredModifier:
                {
                    int tk = UncompressToken(sig, ref p);
                    StringBuilder tmp = new();
                    tmp.Append(KEYWORD(typ == SignatureTypeCode.OptionalModifier ? " modopt(" : " modreq("));
                    PrettyPrintSigClass(tmp, tk);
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
                    if (typ != SignatureTypeCode.Invalid)
                    {
                        builder.Append(ERRORMSG($"/* UNKNOWN TYPE (0x{(byte)typ:X})*/"));
                    }

                    break;
            }
        }
        while (reiterate);

        builder.Append(appendix);
    }

    internal string PrettyPrintClass(EntityHandle h)
    {
        StringBuilder sb = new();
        PrettyPrintClass(sb, h);
        return sb.ToString();
    }

    /// <summary>
    /// A TypeDefOrRefOrSpecEncoded token read from a signature, which may not refer to an existing row.
    /// </summary>
    private void PrettyPrintSigClass(StringBuilder builder, int tk)
    {
        if (TryGetHandle(tk, out EntityHandle h))
        {
            PrettyPrintClass(builder, h);
        }
        else
        {
            builder.Append(ERRORMSG($" [ERROR: INVALID TOKEN 0x{tk:X8}] "));
        }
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
                byte[] sig = Blob(_md.GetTypeSpecification((TypeSpecificationHandle)h).Signature);
                int p = 0;
                PrettyPrintType(sig, ref p, builder);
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
        catch (Exception e) when (e is MarshalDirectiveException or IndexOutOfRangeException or ArgumentOutOfRangeException)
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

    private string FormatMarshaling(byte[] sig)
    {
        int cb = sig.Length;
        int cur = 0;
        uint ulData = 0;
        bool addAsterisk = false;
        bool addBrackets = false;
        StringBuilder buf = new();
        buf.Append($" {KEYWORD("marshal")}(");

        uint Uncompress()
        {
            uint v = UncompressData(sig, ref cur);
            if (v == 0xFFFFFFFF)
            {
                throw new MarshalDirectiveException();
            }

            return v;
        }

        string SimpleType(out uint data)
        {
            data = Uncompress();
            return SimpleNativeType((UnmanagedType)data) ?? throw new MarshalDirectiveException();
        }

        string ReadString()
        {
            int len = (int)GetLength(sig, ref cur);
            string s = len == 0 ? "" : Encoding.UTF8.GetString(sig, cur, Math.Min(len, sig.Length - cur));
            cur += len;
            return s;
        }

        void AppendBrackets(bool readFlags)
        {
            uint sizeParam = 0xFFFFFFFF;
            uint sizeConst = 0xFFFFFFFF;
            buf.Append('[');
            if (cur < cb)
            {
                sizeParam = ulData = Uncompress();
                if (cur < cb)
                {
                    sizeConst = ulData = Uncompress();
                    if (readFlags && cur < cb)
                    {
                        ulData = Uncompress();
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

        while (cur < cb)
        {
            ulData = (uint)UnmanagedType.Max;
            string sz = SimpleType(out ulData);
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
                        if (cur < cb)
                        {
                            ulData = Uncompress();
                        }

                        string vt = VariantTypeName((VarEnum)(ulData & 0x0FFF)) ?? throw new MarshalDirectiveException();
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
                        if (cur < cb)
                        {
                            string udt = ReadString();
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
                        if (cur < cb)
                        {
                            ulData = Uncompress();
                            buf.Append(((int)ulData).ToString(CultureInfo.InvariantCulture));
                        }

                        buf.Append(']');
                        break;

                    case UnmanagedType.ByValArray:
                        buf.Append($"{KEYWORD(" fixed array")} [");
                        if (cur < cb)
                        {
                            ulData = Uncompress();
                            buf.Append(((int)ulData).ToString(CultureInfo.InvariantCulture));
                        }

                        buf.Append(']');
                        if (cur < cb)
                        {
                            sz = SimpleType(out ulData);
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
                        if (cur < cb)
                        {
                            ulData = Uncompress();
                            buf.Append(InvariantCulture, $"({KEYWORD("iidparam")} = {((int)ulData)})");
                        }

                        break;

                    case UnmanagedType.CustomMarshaler:
                    {
                        buf.Append($"{KEYWORD(" custom")} (");
                        string guid = ReadString();
                        bool fourStrings = guid.Length != 0;
                        if (fourStrings)
                        {
                            buf.Append($"\"{UnquotedProperName(guid)}\",");
                        }

                        if (cur >= cb)
                        {
                            throw new MarshalDirectiveException();
                        }

                        string nativeName = ReadString();
                        if (fourStrings)
                        {
                            buf.Append($"\"{(nativeName.Length != 0 ? UnquotedProperName(nativeName) : "")}\",");
                        }

                        if (cur >= cb)
                        {
                            throw new MarshalDirectiveException();
                        }

                        string marshaler = ReadString();
                        buf.Append($"\"{(marshaler.Length != 0 ? UnquotedProperName(marshaler) : "")}\",");
                        if (cur >= cb)
                        {
                            throw new MarshalDirectiveException();
                        }

                        int cookieLen = (int)GetLength(sig, ref cur);
                        if (cur + cookieLen > cb)
                        {
                            throw new MarshalDirectiveException();
                        }

                        buf.Append('"');
                        for (int i = 0; i < cookieLen; i++, cur++)
                        {
                            if (sig[cur] == 0 && i < cookieLen - 1)
                            {
                                buf.Append("\\0");
                            }
                            else
                            {
                                buf.Append((char)sig[cur]);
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
                    AppendBrackets(readFlags: true);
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
            AppendBrackets(readFlags: false);
        }

        buf.Append(") ");
        return buf.ToString();
    }

#pragma warning restore CS0618

    /// <summary>
    /// The compressed length prefix of a marshaling string, and advances past it; nothing is read at the end of the
    /// descriptor or from an invalid prefix, whose length is 0.
    /// </summary>
    private static uint GetLength(byte[] b, ref int p)
    {
        if (p >= b.Length)
        {
            return 0;
        }

        p += DecodeCompressedInteger(b.AsSpan(p), out uint length);
        return length == uint.MaxValue ? 0 : length;
    }
}
