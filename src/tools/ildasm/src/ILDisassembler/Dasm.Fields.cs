// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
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
/// Fields.
/// </summary>
internal sealed partial class Dasm
{
    private bool DumpField(SignatureWriter sigWriter, FieldDefinitionHandle field, string? className, IReadOnlyDictionary<FieldDefinitionHandle, uint> fieldOffsets, bool dumpBody)
    {
        FieldDefinition fd = _md.GetFieldDefinition(field);
        string psz = MakeNameIfNone(Str(fd.Name), field);
        FieldAttributes attrs = fd.Attributes;
        if (IsHiddenField(attrs))
        {
            return false;
        }

        string memberName = ProperName(IsPrivateScope(attrs) ? PrivateScopeName(psz, field) : psz);
        byte[] sig = Blob(fd.Signature);
        if (sig.Length == 0)
        {
            PrintError($"{Indent}ERROR: field '{memberName}' has no signature");
            return false;
        }

        string szStr = sigWriter.PrettyPrintSig(sig, dumpBody ? memberName : "");

        if (_mode is DumpMode.ClassMethod or DumpMode.ClassMethodSig)
        {
            if (memberName != _methodToDump)
            {
                return false;
            }

            if (_mode == DumpMode.ClassMethodSig)
            {
                bool tokens = _options.ShowTokens;
                _options.ShowTokens = false;
                string s = sigWriter.PrettyPrintSig(sig, "");
                _options.ShowTokens = tokens;
                if (s != _sigToDump)
                {
                    return false;
                }
            }
        }

        StringBuilder sb = new();
        if (dumpBody)
        {
            sb.Append($"{Indent}{ANCHORPT(KEYWORD(".field"), field)} ");
            if (_options.ShowTokens)
            {
                sb.Append(TokenComment(Token(field)));
            }
        }

        if (fieldOffsets.TryGetValue(field, out uint offset) && offset != 0xFFFFFFFF)
        {
            sb.Append(InvariantCulture, $"[{(int)offset}] ");
        }

        sb.Append(KeywordPrefix);
        switch (attrs & FieldAttributes.FieldAccessMask)
        {
            case FieldAttributes.Public: sb.Append("public "); break;
            case FieldAttributes.Private: sb.Append("private "); break;
        }

        if ((attrs & FieldAttributes.Static) != 0) sb.Append("static ");
        switch (attrs & FieldAttributes.FieldAccessMask)
        {
            case FieldAttributes.Family: sb.Append("family "); break;
            case FieldAttributes.Assembly: sb.Append("assembly "); break;
            case FieldAttributes.FamANDAssem: sb.Append("famandassem "); break;
            case FieldAttributes.FamORAssem: sb.Append("famorassem "); break;
            case FieldAttributes.PrivateScope: sb.Append("privatescope "); break;
        }

        if ((attrs & FieldAttributes.InitOnly) != 0) sb.Append("initonly ");
        if ((attrs & FieldAttributes.Literal) != 0) sb.Append("literal ");
#pragma warning disable SYSLIB0050 // Obsolete for formatter-based serialization, still a metadata flag.
        if ((attrs & FieldAttributes.NotSerialized) != 0) sb.Append("notserialized ");
#pragma warning restore SYSLIB0050
        if ((attrs & FieldAttributes.SpecialName) != 0) sb.Append("specialname ");
        if ((attrs & FieldAttributes.RTSpecialName) != 0) sb.Append("rtspecialname ");
        sb.Append(KeywordPostfix);

        if ((attrs & FieldAttributes.PinvokeImpl) != 0)
        {
            sb.Append($"{KEYWORD("pinvokeimpl")}(");
            var map = GetPinvokeMap(field);
            if (map is null)
            {
                sb.Append(COMMENT("/* No map */"));
            }
            else
            {
                DumpPinvokeMap(sb, map.Value.Flags, map.Value.Name != psz ? map.Value.Name : null, map.Value.ModuleRef);
            }

            sb.Append(") ");
        }

        sb.Append(DumpMarshaling(field));
        sb.Append(szStr);

        if ((attrs & FieldAttributes.HasFieldRVA) != 0)
        {
            sb.Append(KEYWORD(" at "));
            DumpDataPtr(sb, (uint)fd.GetRelativeVirtualAddress(), SizeOfField(field));
        }

        if ((attrs & FieldAttributes.HasDefault) != 0 && dumpBody)
        {
            DumpDefaultValue(field, sb);
        }

        PrintLine(sb);
        if (dumpBody)
        {
            DumpCustomAttributes(sigWriter, field);
            DumpPermissions(sigWriter, field);
        }

        return true;
    }
}
