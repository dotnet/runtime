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
using static ILDisassembler.MetadataHelpers;
using static System.Globalization.CultureInfo;

namespace ILDisassembler;

/// <summary>
/// Custom attributes, default values, parameters and permissions.
/// </summary>
internal sealed partial class Dasm
{
    private void DumpCustomAttributes(EntityHandle owner)
    {
        if (!ShowCustomAttributes)
        {
            return;
        }

        foreach (CustomAttributeHandle h in GetCustomAttributes(owner))
        {
            DumpCustomAttribute(h, withOwner: false);
        }
    }

    private void DumpCustomAttribute(CustomAttributeHandle h, bool withOwner)
    {
        CustomAttribute ca = _md.GetCustomAttribute(h);
        if (ca.Parent.IsNil)
        {
            return;
        }

        DumpCustomAttributeProps(h, ca.Constructor, ca.Parent, Blob(ca.Value), withOwner);
        _caDumped.Add(h);
    }

    private void DumpCustomAttributeProps(CustomAttributeHandle ca, EntityHandle ctor, EntityHandle owner, byte[] blob, bool withOwner)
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
                    PrettyPrintToken(sb, owner);
                    break;
                case HandleKind.MemberReference:
                    sb.Append(KEYWORD(IsFieldMemberRef((MemberReferenceHandle)owner) ? "field " : "method "));
                    PrettyPrintToken(sb, owner);
                    break;
                case HandleKind.MethodDefinition:
                    sb.Append(KEYWORD("method "));
                    PrettyPrintToken(sb, owner);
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
                PrettyPrintToken(sb, ctor);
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
                sb.Append($" = {KEYWORD("int8")}(0x{ValueOrZero(v, 1):X2})");
                break;
            case ConstantTypeCode.Byte:
                sb.Append($" = {KEYWORD("uint8")}(0x{ValueOrZero(v, 1):X2})");
                break;
            case ConstantTypeCode.Int16:
                sb.Append($" = {KEYWORD("int16")}(0x{ValueOrZero(v, 2):X4})");
                break;
            case ConstantTypeCode.UInt16:
                sb.Append($" = {KEYWORD("uint16")}(0x{ValueOrZero(v, 2):X4})");
                break;
            case ConstantTypeCode.Int32:
                sb.Append($" = {KEYWORD("int32")}(0x{ValueOrZero(v, 4):X8})");
                break;
            case ConstantTypeCode.UInt32:
                sb.Append($" = {KEYWORD("uint32")}(0x{ValueOrZero(v, 4):X8})");
                break;
            case ConstantTypeCode.Char:
                sb.Append($" = {KEYWORD("char")}(0x{ValueOrZero(v, 2):X4})");
                break;
            case ConstantTypeCode.Boolean:
                sb.Append($" = {KEYWORD("bool")}({KEYWORD(ValueOrZero(v, 1) != 0 ? "true" : "false")})");
                break;
            case ConstantTypeCode.Int64:
                sb.Append($" = {KEYWORD("int64")}(0x{ValueOrZero(v, 8):X})");
                break;
            case ConstantTypeCode.UInt64:
                sb.Append($" = {KEYWORD("uint64")}(0x{ValueOrZero(v, 8):X})");
                break;
            case ConstantTypeCode.Single:
            {
                // The value is printed when it reads back to the same bits, else its bits are.
                uint bits = (uint)ValueOrZero(v, 4);
                float f = BitConverter.UInt32BitsToSingle(bits);
                string szf = FormatG(f, 8, alternate: true);
                float df = (float)Atof(szf);
                sb.Append(BitConverter.SingleToUInt32Bits(df) == bits && !IsSpecialNumber(szf)
                    ? $" = {KEYWORD("float32")}({szf})"
                    : $" = {KEYWORD("float32")}(0x{bits:X8})");
                break;
            }

            case ConstantTypeCode.Double:
            {
                ulong bits = ValueOrZero(v, 8);
                double d = BitConverter.UInt64BitsToDouble(bits);
                string szf = FormatG(d, 17, alternate: true);
                double df = Atof(szf);
                sb.Append(BitConverter.DoubleToUInt64Bits(df) == bits && !IsSpecialNumber(szf)
                    ? $" = {KEYWORD("float64")}({szf})"
                    : $" = {KEYWORD("float64")}(0x{bits:X}) // {szf}");
                break;
            }

            case ConstantTypeCode.String:
                sb.Append(" = ");
                DumpUnicodeString(sb, v);
                break;

            case ConstantTypeCode.NullReference when v.Length == 0 || IsAllZero(v):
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

        // The little-endian value of the first bytes of the blob, which may be shorter.
        static ulong ValueOrZero(byte[] v, int size)
        {
            Span<byte> value = stackalloc byte[sizeof(ulong)];
            value.Clear();
            v.AsSpan(0, Math.Min(size, v.Length)).CopyTo(value);
            return BinaryPrimitives.ReadUInt64LittleEndian(value);
        }

        static bool IsAllZero(byte[] v)
        {
            foreach (byte b in v)
            {
                if (b != 0)
                {
                    return false;
                }
            }

            return v.Length <= 4;
        }
    }

    /// <summary>
    /// The .param directives of the parameters with custom attributes or a default value: the return value first, then
    /// the parameters in order.
    /// </summary>
    /// <param name="pd">The parameters, then the return value.</param>
    private void DumpParams(ReadOnlySpan<ParamDescriptor> pd)
    {
        int ulParams = pd.Length - 1;
        for (int i = ulParams; i < 2 * ulParams + 1; i++)
        {
            int j = i % (ulParams + 1);
            ParameterHandle param = pd[j].Param;
            if (param.IsNil)
            {
                continue;
            }

            ImmutableArray<CustomAttributeHandle> cas = ShowCustomAttributes ? GetCustomAttributes(param) : ImmutableArray<CustomAttributeHandle>.Empty;
            int ulCAs = ShowCustomAttributes ? cas.Length : 0;
            bool hasDefault = (pd[j].Attr & ParameterAttributes.HasDefault) != 0;
            if (ulCAs != 0 || hasDefault)
            {
                StringBuilder sb = new();
                sb.Append($"{Indent}{KEYWORD(".param")} [{i - ulParams}]");
                if (_options.ShowTokens)
                {
                    sb.Append(TokenComment(Token(param)));
                }

                if (hasDefault)
                {
                    DumpDefaultValue(param, sb);
                }

                PrintLine(sb);
                if (ulCAs != 0)
                {
                    foreach (CustomAttributeHandle h in cas)
                    {
                        DumpCustomAttribute(h, withOwner: false);
                    }
                }
            }
        }
    }

    private void DumpPermissions(EntityHandle owner)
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
                SecurityActionRequest => KEYWORD("request"),
                DeclarativeSecurityAction.Demand => KEYWORD("demand"),
                DeclarativeSecurityAction.Assert => KEYWORD("assert"),
                DeclarativeSecurityAction.Deny => KEYWORD("deny"),
                DeclarativeSecurityAction.PermitOnly => KEYWORD("permitonly"),
                DeclarativeSecurityAction.LinkDemand => KEYWORD("linkcheck"),
                DeclarativeSecurityAction.InheritanceDemand => KEYWORD("inheritcheck"),
                DeclarativeSecurityAction.RequestMinimum => KEYWORD("reqmin"),
                DeclarativeSecurityAction.RequestOptional => KEYWORD("reqopt"),
                DeclarativeSecurityAction.RequestRefuse => KEYWORD("reqrefuse"),
                SecurityActionPrejitGrant => KEYWORD("prejitgrant"),
                SecurityActionPrejitDeny => KEYWORD("prejitdeny"),
                SecurityActionNonCasDemand => KEYWORD("noncasdemand"),
                SecurityActionNonCasLinkDemand => KEYWORD("noncaslinkdemand"),
                SecurityActionNonCasInheritance => KEYWORD("noncasinheritance"),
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

            DumpCustomAttributes(h);
        }
    }

    /// <summary>The CorDeclSecurity actions that DeclarativeSecurityAction does not define.</summary>
    private const DeclarativeSecurityAction SecurityActionRequest = (DeclarativeSecurityAction)1;
    private const DeclarativeSecurityAction SecurityActionPrejitGrant = (DeclarativeSecurityAction)11;
    private const DeclarativeSecurityAction SecurityActionPrejitDeny = (DeclarativeSecurityAction)12;
    private const DeclarativeSecurityAction SecurityActionNonCasDemand = (DeclarativeSecurityAction)13;
    private const DeclarativeSecurityAction SecurityActionNonCasLinkDemand = (DeclarativeSecurityAction)14;
    private const DeclarativeSecurityAction SecurityActionNonCasInheritance = (DeclarativeSecurityAction)15;
}
