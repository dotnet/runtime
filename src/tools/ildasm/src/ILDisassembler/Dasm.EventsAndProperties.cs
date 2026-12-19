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
/// Events and properties.
/// </summary>
internal sealed partial class Dasm
{
    private bool AllAssociatesHidden(List<(MethodDefinitionHandle Method, MethodSemanticsAttributes Semantics)> assoc)
    {
        if (!_limitedVisibility || assoc.Count == 0)
        {
            return false;
        }

        foreach ((MethodDefinitionHandle m, _) in assoc)
        {
            if (IsValid(m) && !IsHiddenMethod(_md.GetMethodDefinition(m).Attributes))
            {
                return false;
            }
        }

        return true;
    }

    private void AppendAccessor(SignatureWriter sigWriter, StringBuilder sb, MethodDefinitionHandle m)
    {
        if (IsValid(m))
        {
            sigWriter.PrettyPrintToken(sb, m);
        }
        else
        {
            sb.Append(ERRORMSG($"INVALID TOKEN 0x{MetadataTokens.GetToken(m):X8}"));
        }
    }

    private bool DumpEvent(SignatureWriter sigWriter, EventDefinitionHandle evh, string className, bool dumpBody)
    {
        EventDefinition ev = _md.GetEventDefinition(evh);
        string psz = MakeNameIfNone(Str(ev.Name), evh);
        EventAttributes attrs = ev.Attributes;
        EntityHandle eventType = ev.Type;
        if (_mode is DumpMode.ClassMethod or DumpMode.ClassMethodSig && psz != _methodToDump)
        {
            return false;
        }

        List<(MethodDefinitionHandle Method, MethodSemanticsAttributes Semantics)> assoc = GetAssociates(evh);
        if (AllAssociatesHidden(assoc))
        {
            return false;
        }

        StringBuilder sb = new();
        if (dumpBody)
        {
            sb.Append($"{Indent}{KEYWORD(".event")} ");
            if (_options.ShowTokens)
            {
                sb.Append(TokenComment(Token(evh)));
            }
        }
        else
        {
            sb.Append($"{ProperName(psz)} : ");
        }

        if ((attrs & EventAttributes.SpecialName) != 0)
        {
            sb.Append(KEYWORD("specialname "));
        }

        if ((attrs & EventAttributes.RTSpecialName) != 0)
        {
            sb.Append(KEYWORD("rtspecialname "));
        }

        if (IsValid(eventType) && eventType.Kind is HandleKind.TypeReference or HandleKind.TypeDefinition or HandleKind.TypeSpecification)
        {
            sigWriter.PrettyPrintToken(sb, eventType);
        }

        if (!dumpBody)
        {
            PrintLine(sb);
            return true;
        }

        sb.Append($" {ProperName(psz)}");
        PrintLine(sb);
        PrintLine(Indent + SCOPE());
        PushIndent();
        DumpCustomAttributes(sigWriter, evh);
        DumpPermissions(sigWriter, evh);
        foreach ((MethodDefinitionHandle m, MethodSemanticsAttributes sem) in assoc)
        {
            sb.Clear();
            if ((sem & MethodSemanticsAttributes.Adder) != 0) sb.Append($"{Indent}{KEYWORD(".addon")} ");
            else if ((sem & MethodSemanticsAttributes.Remover) != 0) sb.Append($"{Indent}{KEYWORD(".removeon")} ");
            else if ((sem & MethodSemanticsAttributes.Raiser) != 0) sb.Append($"{Indent}{KEYWORD(".fire")} ");
            else if ((sem & MethodSemanticsAttributes.Other) != 0) sb.Append($"{Indent}{KEYWORD(".other")} ");
            else sb.Append(ERRORMSG($"UNKNOWN SEMANTICS: 0x{(int)sem:X} "));

            AppendAccessor(sigWriter, sb, m);

            PrintLine(sb);
        }

        PopIndent();
        sb.Clear();
        sb.Append($"{Indent}{UNSCOPE()} ");
        sb.Append(COMMENT($"end of event {ProperName(className)}::", CommentFormat.SingleLine));
        sb.Append(COMMENT(ProperName(psz)));
        PrintLine(sb);
        return true;
    }

    private bool DumpProp(SignatureWriter sigWriter, PropertyDefinitionHandle prh, string className, bool dumpBody)
    {
        PropertyDefinition pr = _md.GetPropertyDefinition(prh);
        string psz = MakeNameIfNone(Str(pr.Name), prh);
        PropertyAttributes attrs = pr.Attributes;
        byte[] sig = Blob(pr.Signature);
        if (sig.Length == 0)
        {
            PrintError($"{Indent}ERROR: property '{psz}' has no signature");
            return false;
        }

        if (_mode is DumpMode.ClassMethod or DumpMode.ClassMethodSig && psz != _methodToDump)
        {
            return false;
        }

        List<(MethodDefinitionHandle Method, MethodSemanticsAttributes Semantics)> assoc = GetAssociates(prh);
        if (AllAssociatesHidden(assoc))
        {
            return false;
        }

        StringBuilder sb = new();
        if (dumpBody)
        {
            sb.Append($"{Indent}{KEYWORD(".property")} ");
            if (_options.ShowTokens)
            {
                sb.Append(TokenComment(Token(prh)));
            }
        }
        else
        {
            sb.Append($"{ProperName(psz)} : ");
        }

        if ((attrs & PropertyAttributes.SpecialName) != 0)
        {
            sb.Append(KEYWORD("specialname "));
        }

        if ((attrs & PropertyAttributes.RTSpecialName) != 0)
        {
            sb.Append(KEYWORD("rtspecialname "));
        }

        string line = PrettyPrintMethodSig(sigWriter, sb, sig, dumpBody ? ProperName(psz) : "", null);
        sb.Clear();
        sb.Append(line);
        if ((attrs & PropertyAttributes.HasDefault) != 0 && dumpBody)
        {
            DumpDefaultValue(prh, sb);
        }

        PrintLine(sb);
        if (dumpBody)
        {
            PrintLine(Indent + SCOPE());
            PushIndent();
            DumpCustomAttributes(sigWriter, prh);
            DumpPermissions(sigWriter, prh);
            foreach ((MethodDefinitionHandle m, MethodSemanticsAttributes sem) in assoc)
            {
                sb.Clear();
                if ((sem & MethodSemanticsAttributes.Setter) != 0) sb.Append($"{Indent}{KEYWORD(".set")} ");
                else if ((sem & MethodSemanticsAttributes.Getter) != 0) sb.Append($"{Indent}{KEYWORD(".get")} ");
                else if ((sem & MethodSemanticsAttributes.Other) != 0) sb.Append($"{Indent}{KEYWORD(".other")} ");
                else sb.Append(ERRORMSG($"UNKNOWN SEMANTICS: 0x{(int)sem:X} "));

                AppendAccessor(sigWriter, sb, m);

                PrintLine(sb);
            }

            PopIndent();
            sb.Clear();
            sb.Append($"{Indent}{UNSCOPE()} ");
            sb.Append(COMMENT($"end of property {ProperName(className)}::", CommentFormat.SingleLine));
            sb.Append(COMMENT(ProperName(psz)));
            PrintLine(sb);
        }

        return true;
    }
}
