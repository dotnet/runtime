// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
using static System.Globalization.CultureInfo;

namespace Microsoft.DotNet.ILDisassembler;

internal sealed partial class Dasm
{
    /// <summary>
    /// Formats signatures, types and member references. Generic parameters (!n and !!n) are named after those of the
    /// type and the method the writer is created for, and stay numbered without them.
    /// </summary>
    internal sealed class SignatureWriter
    {
        private readonly Dasm _dasm;
        private readonly MetadataReader _md;
        private readonly Options _options;

        /// <summary>The owner of the generic parameters referenced as !n: a TypeDef, or nil.</summary>
        private readonly EntityHandle _varOwner;

        /// <summary>The owner of the generic parameters referenced as !!n: a MethodDef, or nil.</summary>
        private readonly EntityHandle _mvarOwner;

        public SignatureWriter(Dasm dasm, EntityHandle varOwner = default, EntityHandle mvarOwner = default)
        {
            _dasm = dasm;
            _md = dasm._md;
            _options = dasm._options;
            _varOwner = varOwner;
            _mvarOwner = mvarOwner;
        }

        /// <summary>The writer for the signatures in a method of the type of this writer.</summary>
        public SignatureWriter ForMethod(MethodDefinitionHandle method) => new(_dasm, _varOwner, method);

        /// <summary>
        /// PrettyPrintSig: returns the formatted signature appended to 'prefix'; name==null means a local var sig.
        /// </summary>
        internal unsafe string PrettyPrintSig(byte[] sig, string? name, string prefix = "", SigLabel? label = null, bool printTyArity = false)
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
        internal void PrettyPrintSignature(ref BlobReader r, string? name, StringBuilder builder, SigLabel? label, bool printTyArity)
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
                    builder.Append(_dasm.KEYWORD("explicit "));
                }

                if (header.IsInstance)
                {
                    builder.Append(_dasm.KEYWORD("instance "));
                }

                if (header.Kind == SignatureKind.MethodSpecification)
                {
                    openpar = _dasm.LTN();
                    closepar = _dasm.GTN();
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
                    builder.Append(_dasm.KEYWORD(cc ?? $"callconv({(int)callConv}) "));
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
                        builder.Append(_dasm.DumpParamAttr(argNames[ixArg + numArgs].Attr));
                    }

                    PrettyPrintType(ref r, builder);
                    if (argNames is not null)
                    {
                        builder.Append($" {_dasm.DumpMarshaling(argNames[ixArg + numArgs].Param)}");
                    }

                    if (name.Length != 0)
                    {
                        builder.Append($" {name}");
                    }

                    if (numTyArgs != 0 && printTyArity)
                    {
                        builder.Append(InvariantCulture, $"{_dasm.LTN()}[{numTyArgs}]{_dasm.GTN()}");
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
                            builder.Append(_dasm.DumpParamAttr(argNames[ixArg].Attr));
                        }

                        PrettyPrintType(ref r, builder);
                        if (label is not null)
                        {
                            if (argNames is not null)
                            {
                                builder.Append($" {_dasm.DumpMarshaling(argNames[ixArg].Param)}{_dasm.ProperName(argNames[ixArg].Name ?? "")}");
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
                            builder.Append($" {_dasm.ProperLocalName(argNames[ixArg++].Name ?? "")}");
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
                builder.Append(_dasm.ERRORMSG(" [SIGNATURE ENDED PREMATURELY]"));
            }

            builder.Append(closepar);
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
                    builder.Append(_dasm.KEYWORD(str));
                    continue;
                }

                switch (typ)
                {
                    case var _ when typ == SignatureTypeCode.ValueType || typ == SignatureTypeCode.Class:
                    {
                        builder.Append(_dasm.KEYWORD(typ == SignatureTypeCode.ValueType ? "valuetype " : "class "));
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
                        if (!_dasm.PrettyPrintGP(_varOwner, builder, n))
                        {
                            builder.Append(n.ToString(CultureInfo.InvariantCulture));
                        }

                        break;
                    }

                    case SignatureTypeCode.GenericMethodParameter:
                    {
                        builder.Append("!!");
                        int n = r.ReadCompressedInteger();
                        if (!_dasm.PrettyPrintGP(_mvarOwner, builder, n))
                        {
                            builder.Append(n.ToString(CultureInfo.InvariantCulture));
                        }

                        break;
                    }

                    case SignatureTypeCode.FunctionPointer:
                        builder.Append(_dasm.KEYWORD("method "));
                        PrettyPrintSignature(ref r, "*", builder, null, false);
                        break;

                    case SignatureTypeCode.GenericTypeInstance:
                    {
                        PrettyPrintType(ref r, builder);
                        builder.Append(_dasm.LTN());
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

                        builder.Append(_dasm.GTN());
                        break;
                    }

                    case SignatureTypeCode.OptionalModifier:
                    case SignatureTypeCode.RequiredModifier:
                    {
                        EntityHandle modifier = ReadTypeHandle(ref r);
                        StringBuilder tmp = new();
                        tmp.Append(_dasm.KEYWORD(typ == SignatureTypeCode.OptionalModifier ? " modopt(" : " modreq("));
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
                        appendix.Insert(0, _dasm.AMP());
                        reiterate = true;
                        break;

                    default:
                        builder.Append(_dasm.ERRORMSG($"/* UNKNOWN TYPE (0x{(byte)typ:X})*/"));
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

        internal void PrettyPrintClass(StringBuilder builder, EntityHandle h)
        {
            if (h.IsNil && h.Kind == HandleKind.ModuleDefinition)
            {
                builder.Append("[*]");
                return;
            }

            if (!_dasm.IsValid(h) && h.Kind != HandleKind.ModuleDefinition)
            {
                builder.Append(_dasm.ERRORMSG($" [ERROR: INVALID TOKEN 0x{MetadataTokens.GetToken(h):X8}] "));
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
                        (name, ns) = (_dasm.Str(tr.Name), _dasm.Str(tr.Namespace));
                    }
                    else
                    {
                        TypeDefinition td = _md.GetTypeDefinition((TypeDefinitionHandle)h);
                        encloser = td.GetDeclaringType();
                        (name, ns) = (_dasm.Str(td.Name), _dasm.Str(td.Namespace));
                    }

                    name = _dasm.MakeNameIfNone(name, h);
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
                        string fn = ns.Length != 0 ? _dasm.ProperName(ns) + "." + _dasm.ProperName(name) : _dasm.ProperName(name);
                        builder.Append(_dasm.JUMPPT(fn, h));
                    }
                    else
                    {
                        if (ns.Length != 0)
                        {
                            builder.Append($"{_dasm.ProperName(ns)}.");
                        }

                        builder.Append(_dasm.ProperName(name));
                    }

                    if (_options.ShowTokens)
                    {
                        builder.Append(_dasm.COMMENT($"{Token(h):X8}", CommentFormat.MultiLine));
                    }

                    break;
                }

                case HandleKind.AssemblyReference:
                {
                    int row = MetadataTokens.GetRowNumber(h);
                    string? name = row <= _dasm._asmRefNames.Length ? _dasm._asmRefNames[row - 1] : null;
                    name ??= _dasm.Str(_md.GetAssemblyReference((AssemblyReferenceHandle)h).Name);
                    if (name.Length != 0)
                    {
                        builder.Append($"[{_dasm.JUMPPT(_dasm.ProperName(name), h)}");
                        if (_options.ShowTokens)
                        {
                            builder.Append(_dasm.COMMENT($"{Token(h):X8}", CommentFormat.MultiLine));
                        }

                        builder.Append(']');
                    }

                    break;
                }

                case HandleKind.AssemblyDefinition:
                {
                    string name = _dasm.Str(_md.GetAssemblyDefinition().Name);
                    if (name.Length != 0)
                    {
                        builder.Append($"[{_dasm.JUMPPT(_dasm.ProperName(name), h)}");
                        if (_options.ShowTokens)
                        {
                            builder.Append(_dasm.COMMENT($"/* {Token(h):X8} */"));
                        }

                        builder.Append(']');
                    }

                    break;
                }

                case HandleKind.ModuleReference:
                {
                    string name = _dasm.Str(_md.GetModuleReference((ModuleReferenceHandle)h).Name);
                    if (name.Length != 0)
                    {
                        builder.Append($"[{_dasm.KEYWORD(".module ")}{_dasm.JUMPPT(_dasm.ProperName(name), h)}");
                        if (_options.ShowTokens)
                        {
                            builder.Append(_dasm.COMMENT($"{Token(h):X8}", CommentFormat.MultiLine));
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
                        builder.Append(_dasm.ERRORMSG($" [ERROR: INVALID TYPE SIGNATURE 0x{Token(h):X8}] "));
                    }

                    if (_options.ShowTokens)
                    {
                        builder.Append(_dasm.COMMENT($"{Token(h):X8}", CommentFormat.MultiLine));
                    }

                    break;
                }

                case HandleKind.ModuleDefinition:
                    break;

                default:
                    builder.Append(_dasm.ERRORMSG($" [ERROR: INVALID TOKEN TYPE 0x{Token(h):X8}] "));
                    break;
            }
        }

        /// <summary>
        /// Returns the full line (prefix + signature) and, in indent, the byte column just after the opening parenthesis.
        /// </summary>
        private string PrettyPrintMemberRef(string prefix, EntityHandle h, byte[]? instSig, out int indent)
        {
            string memberName;
            byte[] sig;
            EntityHandle cr;
            if (_dasm.IsValid(h))
            {
                MemberReference mr = _md.GetMemberReference((MemberReferenceHandle)h);
                memberName = _dasm.Str(mr.Name);
                sig = _dasm.Blob(mr.Signature);
                cr = _dasm.GetParent(h);
            }
            else
            {
                (memberName, sig, cr) = ("Invalid MemberRef record", Array.Empty<byte>(), default(TypeReferenceHandle));
            }

            memberName = _dasm.MakeNameIfNone(memberName, h);
            MethodAttributes dwAttrs = (MethodAttributes)0xFFFF;
            MethodDefinitionHandle methodDef = default;
            StringBuilder curPos = new();
            SignatureWriter writer = this;
            if (cr.Kind == HandleKind.MethodDefinition)
            {
                methodDef = (MethodDefinitionHandle)cr;
                dwAttrs = _md.GetMethodDefinition(methodDef).Attributes;
                cr = _dasm.GetParent(cr);
            }

            if (!cr.IsNil && cr != s_moduleType)
            {
                curPos.Append($"{PrettyPrintClass(cr)}::");
                if (_dasm.IsGenericInst(cr))
                {
                    // The signature of a member of a generic instantiation refers to the type parameters of its
                    // generic type definition, not to those of the type being dumped.
                    writer = new SignatureWriter(_dasm, default, _mvarOwner);
                }
            }

            string namePart = !methodDef.IsNil && IsPrivateScope(dwAttrs) ? PrivateScopeName(memberName, methodDef) : memberName;
            curPos.Append(!methodDef.IsNil ? _dasm.JUMPPT(_dasm.ProperName(namePart), methodDef) : _dasm.ProperName(namePart));

            if (instSig is not null)
            {
                curPos.Append(writer.PrettyPrintSig(instSig, curPos.ToString()));
            }

            string cur = curPos.ToString();
            string tail = writer.PrettyPrintSig(sig, cur, prefix, printTyArity: instSig is null);
            indent = ComputeIndent(tail, cur);
            return tail;
        }

        private string PrettyPrintMethodDef(string prefix, MethodDefinitionHandle h, byte[]? instSig, out int indent)
        {
            MethodDefinition md = _md.GetMethodDefinition(h);
            string memberName = _dasm.MakeNameIfNone(_dasm.Str(md.Name), h);
            MethodAttributes dwAttrs = md.Attributes;
            byte[] sig = _dasm.Blob(md.Signature);
            EntityHandle cr = _dasm.GetParent(h);
            StringBuilder curPos = new();
            SignatureWriter writer = this;
            if (!cr.IsNil && cr != s_moduleType)
            {
                curPos.Append($"{PrettyPrintClass(cr)}::");
                if (_dasm.IsGenericInst(cr))
                {
                    // The signature of a member of a generic instantiation refers to the type parameters of its
                    // generic type definition, not to those of the type being dumped.
                    writer = new SignatureWriter(_dasm, default, _mvarOwner);
                }
            }

            string namePart = IsPrivateScope(dwAttrs) ? PrivateScopeName(memberName, h) : memberName;
            curPos.Append(_dasm.JUMPPT(_dasm.ProperName(namePart), h));

            if (instSig is not null)
            {
                curPos.Append(writer.PrettyPrintSig(instSig, curPos.ToString()));
            }

            string cur = curPos.ToString();
            string tail = writer.PrettyPrintSig(sig, cur, prefix, printTyArity: instSig is null);
            indent = ComputeIndent(tail, cur);
            return tail;
        }

        private void PrettyPrintTokenWithSplit(StringBuilder line, EntityHandle h)
        {
            string prefix = line.ToString();
            string tail;
            int indent;
            switch (h.Kind)
            {
                case HandleKind.MethodDefinition:
                    tail = PrettyPrintMethodDef(prefix, (MethodDefinitionHandle)h, null, out indent);
                    break;
                case HandleKind.MemberReference:
                    tail = PrettyPrintMemberRef(prefix, h, null, out indent);
                    break;
                case HandleKind.MethodSpecification:
                {
                    // The instantiation and the signature of the method do not refer to the method being dumped.
                    SignatureWriter writer = new(_dasm, _varOwner, default);
                    MethodSpecification ms = _md.GetMethodSpecification((MethodSpecificationHandle)h);
                    byte[] inst = _dasm.Blob(ms.Signature);
                    EntityHandle method = NilAsDefault(ms.Method);
                    tail = method.Kind == HandleKind.MethodDefinition
                        ? writer.PrettyPrintMethodDef(prefix, (MethodDefinitionHandle)method, inst, out indent)
                        : writer.PrettyPrintMemberRef(prefix, method, inst, out indent);
                    break;
                }

                default:
                    return;
            }

            SplitSignatureByCommas(line, tail, h, indent);
        }

        /// <summary>
        /// Prints all but the last segment of a long member signature, one parameter per line, leaving the rest in line.
        /// </summary>
        private void SplitSignatureByCommas(StringBuilder line, string tail, EntityHandle h, int indent)
        {
            if (indent < Encoding.UTF8.GetByteCount(tail))
            {
                int start = ByteOffsetToCharIndex(tail, indent);
                int pComma = tail.IndexOf(',', start);
                while (pComma >= 0)
                {
                    // A comma separates two parameters when it is outside of brackets (array bounds), generic arguments,
                    // quoted names and nested parentheses (function pointers): only in the parameter list itself.
                    int brackets = 0;
                    int inQuotes = 0;
                    int parentheses = 0;
                    int genericArguments = 0;
                    string ltn = _dasm.LTN();
                    string gtn = _dasm.GTN();
                    for (int pch = 0; pch < pComma; pch++)
                    {
                        char c = tail[pch];
                        if (c == '\\' && inQuotes != 0)
                        {
                            pch++; // skip the escaped character in a quoted name
                        }
                        else if (c == '\'')
                        {
                            inQuotes = 1 - inQuotes;
                        }
                        else if (inQuotes == 0)
                        {
                            if (c == '[')
                            {
                                brackets++;
                            }
                            else if (c == ']')
                            {
                                brackets--;
                            }
                            else if (c == '(')
                            {
                                parentheses++;
                            }
                            else if (c == ')')
                            {
                                parentheses--;
                            }
                            else if (string.CompareOrdinal(tail, pch, ltn, 0, ltn.Length) == 0)
                            {
                                genericArguments++;
                            }
                            else if (string.CompareOrdinal(tail, pch, gtn, 0, gtn.Length) == 0)
                            {
                                genericArguments--;
                            }
                        }
                    }

                    pComma++;
                    // COMPAT: the counters are unsigned, so a negative parenthesis depth never allows a split.
                    if (brackets == 0 && inQuotes == 0 && parentheses >= 0 && parentheses <= 1 && genericArguments == 0)
                    {
                        _dasm.PrintLine(tail.Substring(0, pComma));
                        string ind = _dasm.Indent;
                        int pad = indent - Encoding.UTF8.GetByteCount(ind);
                        tail = ind + new string(' ', Math.Max(0, pad)) + tail.Substring(pComma);
                        pComma = tail.IndexOf(',', 0);
                    }
                    else
                    {
                        pComma = tail.IndexOf(',', pComma);
                    }
                }
            }

            line.Clear();
            line.Append(tail);
            if (_options.ShowTokens)
            {
                line.Append(_dasm.COMMENT($" /* {Token(h):X8} */"));
            }
        }

        /// <summary>
        /// PrettyPrintToken: appends the formatted token to line (which may emit preceding lines for long signatures).
        /// </summary>
        internal void PrettyPrintToken(StringBuilder line, EntityHandle h)
        {
            if (!_dasm.IsValid(h))
            {
                line.Append(_dasm.ERRORMSG($"<invalid token 0x{Token(h):x8}>"));
                return;
            }

            switch (h.Kind)
            {
                case HandleKind.TypeDefinition:
                case HandleKind.TypeReference:
                case HandleKind.TypeSpecification:
                case HandleKind.AssemblyReference:
                case HandleKind.AssemblyDefinition:
                case HandleKind.ModuleReference:
                case HandleKind.ModuleDefinition:
                    PrettyPrintClass(line, h);
                    break;

                case HandleKind.MethodDefinition:
                case HandleKind.MemberReference:
                case HandleKind.MethodSpecification:
                    PrettyPrintTokenWithSplit(line, h);
                    break;

                case HandleKind.FieldDefinition:
                {
                    FieldDefinition fd = _md.GetFieldDefinition((FieldDefinitionHandle)h);
                    string memberName = _dasm.MakeNameIfNone(_dasm.Str(fd.Name), h);
                    EntityHandle cr = _dasm.GetParent(h);
                    StringBuilder curPos = new();
                    if (cr != s_moduleType && !cr.IsNil)
                    {
                        curPos.Append($"{PrettyPrintClass(cr)}::");
                    }

                    string namePart = IsPrivateScope(fd.Attributes) ? PrivateScopeName(memberName, h) : memberName;
                    curPos.Append(_dasm.JUMPPT(_dasm.ProperName(namePart), h));
                    string s = PrettyPrintSig(_dasm.Blob(fd.Signature), curPos.ToString(), line.ToString());
                    line.Clear();
                    line.Append(s);
                    if (_options.ShowTokens)
                    {
                        line.Append(_dasm.COMMENT($" /* {Token(h):X8} */"));
                    }

                    break;
                }

                default:
                    line.Append(_dasm.ERRORMSG($"<unknown token type 0x{(byte)h.Kind:x2}>"));
                    break;
            }
        }
    }
}
