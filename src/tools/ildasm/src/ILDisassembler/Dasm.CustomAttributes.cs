// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;
using static Microsoft.DotNet.ILDisassembler.MetadataHelpers;
using static System.Globalization.CultureInfo;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Custom attributes, default values, parameters and permissions.
/// </summary>
internal sealed partial class Dasm
{
    private void DumpCustomAttributes(SignatureWriter sigWriter, EntityHandle owner)
    {
        if (!ShowCustomAttributes)
        {
            return;
        }

        foreach (CustomAttributeHandle h in GetCustomAttributes(owner))
        {
            DumpCustomAttribute(sigWriter, h, withOwner: false);
        }
    }

    private void DumpCustomAttribute(SignatureWriter sigWriter, CustomAttributeHandle h, bool withOwner)
    {
        CustomAttribute ca = _md.GetCustomAttribute(h);
        if (ca.Parent.IsNil)
        {
            return;
        }

        DumpCustomAttributeProps(sigWriter, h, ca.Constructor, ca.Parent, Blob(ca.Value), withOwner);
        _caDumped.Add(h);
    }

    private void DumpCustomAttributeProps(SignatureWriter sigWriter, CustomAttributeHandle ca, EntityHandle ctor, EntityHandle owner, byte[] blob, bool withOwner)
    {
        bool commentItOut = false;
        if (ctor.Kind is HandleKind.MemberReference or HandleKind.MethodDefinition)
        {
            EntityHandle parent = GetParent(ctor);
            if (parent.Kind is HandleKind.TypeDefinition or HandleKind.TypeReference && IsValid(parent))
            {
                (string className, string ns) = GetNameOfType(parent);
                commentItOut = ns == "System.Diagnostics" && className == "DebuggableAttribute";
            }
        }

        if (commentItOut)
        {
            PrintLine(CommentPrefix);
            PrintLine($"{Indent}// --- The following custom attribute is added automatically, do not uncomment -------");
            PushIndent("//  ");
        }

        StringBuilder sb = new();
        sb.Append($"{Indent}{KEYWORD(".custom")} ");
        if (withOwner)
        {
            if (_options.ShowTokens)
            {
                sb.Append(TokenComment(Token(ca)));
            }

            sb.Append('(');
            switch (owner.Kind)
            {
                case HandleKind.TypeDefinition:
                case HandleKind.TypeReference:
                case HandleKind.TypeSpecification:
                    sigWriter.PrettyPrintToken(sb, owner);
                    break;
                case HandleKind.MemberReference:
                    sb.Append(KEYWORD(IsFieldMemberRef((MemberReferenceHandle)owner) ? "field " : "method "));
                    sigWriter.PrettyPrintToken(sb, owner);
                    break;
                case HandleKind.MethodDefinition:
                    sb.Append(KEYWORD("method "));
                    sigWriter.PrettyPrintToken(sb, owner);
                    break;
                default:
                    sb.Append(ERRORMSG("UNKNOWN_OWNER"));
                    break;
            }

            if (_options.ShowTokens)
            {
                sb.Append(TokenComment(Token(owner)));
            }

            sb.Append(") ");
        }
        else if (_options.ShowTokens)
        {
            sb.Append(COMMENT($"/*{Token(ca):X8}:{Token(ctor):X8}*/ "));
        }

        switch (ctor.Kind)
        {
            case HandleKind.TypeDefinition:
            case HandleKind.TypeReference:
            case HandleKind.MemberReference:
            case HandleKind.MethodDefinition:
                sigWriter.PrettyPrintToken(sb, ctor);
                break;
            default:
                sb.Append(ERRORMSG("UNNAMED_CUSTOM_ATTR"));
                break;
        }

        if (blob.Length != 0)
        {
            _customAttributeDisassembler.AppendValue(this, sb, ctor, blob);
        }

        PrintLine(sb);
        if (commentItOut)
        {
            PopIndent(4);
            PrintLine(CommentPostfix);
        }
    }

    private void DumpDefaultValue(EntityHandle parent, StringBuilder sb)
    {
        ConstantHandle ch = GetConstant(parent);
        if (ch.IsNil)
        {
            sb.Append(" /* NO CORRESPONDING RECORD IN CONSTANTS TABLE */");
            return;
        }

        Constant c = _md.GetConstant(ch);
        byte[] v = Blob(c.Value);
        switch (c.TypeCode)
        {
            case ConstantTypeCode.SByte:
                sb.Append($" = {KEYWORD("int8")}(0x{(byte)ValueOrZero(v):X2})");
                break;
            case ConstantTypeCode.Byte:
                sb.Append($" = {KEYWORD("uint8")}(0x{(byte)ValueOrZero(v):X2})");
                break;
            case ConstantTypeCode.Int16:
                sb.Append($" = {KEYWORD("int16")}(0x{(ushort)ValueOrZero(v):X4})");
                break;
            case ConstantTypeCode.UInt16:
                sb.Append($" = {KEYWORD("uint16")}(0x{(ushort)ValueOrZero(v):X4})");
                break;
            case ConstantTypeCode.Int32:
                sb.Append($" = {KEYWORD("int32")}(0x{(uint)ValueOrZero(v):X8})");
                break;
            case ConstantTypeCode.UInt32:
                sb.Append($" = {KEYWORD("uint32")}(0x{(uint)ValueOrZero(v):X8})");
                break;
            case ConstantTypeCode.Char:
                sb.Append($" = {KEYWORD("char")}(0x{(ushort)ValueOrZero(v):X4})");
                break;
            case ConstantTypeCode.Boolean:
                sb.Append($" = {KEYWORD("bool")}({KEYWORD((byte)ValueOrZero(v) != 0 ? "true" : "false")})");
                break;
            case ConstantTypeCode.Int64:
                sb.Append($" = {KEYWORD("int64")}(0x{ValueOrZero(v):X})");
                break;
            case ConstantTypeCode.UInt64:
                sb.Append($" = {KEYWORD("uint64")}(0x{ValueOrZero(v):X})");
                break;
            case ConstantTypeCode.Single:
            {
                // The value is printed when it reads back to the same bits, else its bits are.
                uint bits = (uint)ValueOrZero(v);
                float f = BitConverter.UInt32BitsToSingle(bits);
                string szf = ToStringWithDecimalSeparator(f, 8);
                sb.Append(float.IsFinite(f) && BitConverter.SingleToUInt32Bits(float.Parse(szf, InvariantCulture)) == bits
                    ? $" = {KEYWORD("float32")}({szf})"
                    : $" = {KEYWORD("float32")}(0x{bits:X8})");
                break;
            }

            case ConstantTypeCode.Double:
            {
                ulong bits = ValueOrZero(v);
                double d = BitConverter.UInt64BitsToDouble(bits);
                string szf = ToStringWithDecimalSeparator(d, 17);
                sb.Append(double.IsFinite(d) && BitConverter.DoubleToUInt64Bits(double.Parse(szf, InvariantCulture)) == bits
                    ? $" = {KEYWORD("float64")}({szf})"
                    : $" = {KEYWORD("float64")}(0x{bits:X}) // {szf}");
                break;
            }

            case ConstantTypeCode.String:
                sb.Append(" = ");
                DumpUnicodeString(sb, v);
                break;

            // A null reference: at most 4 zero bytes.
            case ConstantTypeCode.NullReference when v.Length <= sizeof(uint) && !v.AsSpan().ContainsAnyExcept((byte)0):
                sb.Append($" = {KEYWORD("nullref")}");
                break;

            default:
                sb.Append(ERRORMSG($" /* ILLEGAL CONSTANT type:0x{(byte)c.TypeCode:X2}, size:{v.Length} bytes, blob: "));
                if (v.Length != 0)
                {
                    sb.Append('(');
                    DumpByteArray(sb, v);
                }
                else
                {
                    sb.Append("NULL");
                }

                sb.Append(" */");
                break;
        }

        // The little-endian value of the first 8 bytes of the blob, which may be shorter; the casts to smaller types
        // keep the first bytes.
        static ulong ValueOrZero(ReadOnlySpan<byte> v)
        {
            Span<byte> value = stackalloc byte[sizeof(ulong)];
            value.Clear();
            v.Slice(0, Math.Min(sizeof(ulong), v.Length)).CopyTo(value);
            return BinaryPrimitives.ReadUInt64LittleEndian(value);
        }
    }

    /// <summary>
    /// The .param directives of the parameters with custom attributes or a default value: the return value first, then
    /// the parameters in order.
    /// </summary>
    /// <param name="pd">The parameters, then the return value.</param>
    private void DumpParams(SignatureWriter sigWriter, ReadOnlySpan<ParamDescriptor> pd)
    {
        if (pd.IsEmpty)
        {
            return;
        }

        DumpParam(sigWriter, pd[^1], 0);
        int sequence = 1;
        foreach (ParamDescriptor p in pd[..^1])
        {
            DumpParam(sigWriter, p, sequence++);
        }
    }

    /// <summary>The .param directive of a parameter (0 for the return value), if it has custom attributes or a default value.</summary>
    private void DumpParam(SignatureWriter sigWriter, ParamDescriptor pd, int sequence)
    {
        ParameterHandle param = pd.Param;
        if (param.IsNil)
        {
            return;
        }

        ImmutableArray<CustomAttributeHandle> cas = ShowCustomAttributes ? GetCustomAttributes(param) : ImmutableArray<CustomAttributeHandle>.Empty;
        bool hasDefault = (pd.Attr & ParameterAttributes.HasDefault) != 0;
        if (cas.IsEmpty && !hasDefault)
        {
            return;
        }

        StringBuilder sb = new();
        sb.Append($"{Indent}{KEYWORD(".param")} [{sequence}]");
        if (_options.ShowTokens)
        {
            sb.Append(TokenComment(Token(param)));
        }

        if (hasDefault)
        {
            DumpDefaultValue(param, sb);
        }

        PrintLine(sb);
        foreach (CustomAttributeHandle h in cas)
        {
            DumpCustomAttribute(sigWriter, h, withOwner: false);
        }
    }

    private void DumpPermissions(SignatureWriter sigWriter, EntityHandle owner)
    {
        foreach (DeclarativeSecurityAttributeHandle h in GetDeclSecurity(owner))
        {
            DeclarativeSecurityAttribute ds = _md.GetDeclarativeSecurityAttribute(h);
            byte[] blob = Blob(ds.PermissionSet);
            StringBuilder sb = new();
            sb.Append($"{Indent}{KEYWORD(".permissionset")} ");
            string action = ds.Action switch
            {
                DeclarativeSecurityAction.None => "",
                _ when ds.Action == DeclarativeSecurityAction.Request => KEYWORD("request"),
                DeclarativeSecurityAction.Demand => KEYWORD("demand"),
                DeclarativeSecurityAction.Assert => KEYWORD("assert"),
                DeclarativeSecurityAction.Deny => KEYWORD("deny"),
                DeclarativeSecurityAction.PermitOnly => KEYWORD("permitonly"),
                DeclarativeSecurityAction.LinkDemand => KEYWORD("linkcheck"),
                DeclarativeSecurityAction.InheritanceDemand => KEYWORD("inheritcheck"),
                DeclarativeSecurityAction.RequestMinimum => KEYWORD("reqmin"),
                DeclarativeSecurityAction.RequestOptional => KEYWORD("reqopt"),
                DeclarativeSecurityAction.RequestRefuse => KEYWORD("reqrefuse"),
                _ when ds.Action == DeclarativeSecurityAction.PrejitGrant => KEYWORD("prejitgrant"),
                _ when ds.Action == DeclarativeSecurityAction.PrejitDeny => KEYWORD("prejitdeny"),
                _ when ds.Action == DeclarativeSecurityAction.NonCasDemand => KEYWORD("noncasdemand"),
                _ when ds.Action == DeclarativeSecurityAction.NonCasLinkDemand => KEYWORD("noncaslinkdemand"),
                _ when ds.Action == DeclarativeSecurityAction.NonCasInheritance => KEYWORD("noncasinheritance"),
                _ => ERRORMSG("<UNKNOWN_ACTION>"),
            };
            sb.Append(action);
            if (blob.Length != 0)
            {
                PrintLine(sb);
                sb.Clear();
                sb.Append($"{Indent}          ");
                _permissionSetDisassembler.AppendPermissionSet(this, sb, ds.PermissionSet);

                PrintLine(sb);
            }
            else
            {
                sb.Append(" = ()");
                PrintLine(sb);
            }

            DumpCustomAttributes(sigWriter, h);
        }
    }
}
