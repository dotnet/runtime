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
/// Generic parameters.
/// </summary>
internal sealed partial class Dasm
{
    private string DumpGenericPars(SignatureWriter sigWriter, EntityHandle owner, string prefix, bool split)
    {
        StringBuilder sb = new(prefix);
        ImmutableArray<GenericParameterHandle> gps = GetGenericParams(owner);
        if (gps.Length == 0)
        {
            return sb.ToString();
        }

        sb.Append(LTN());
        int begin = sb.Length;
        int i = 1;
        int n = 0;
        foreach (GenericParameterHandle gph in gps)
        {
            GenericParameter gp = _md.GetGenericParameter(gph);
            GenericParameterAttributes attr = gp.Attributes;
            switch (attr & GenericParameterAttributes.VarianceMask)
            {
                case GenericParameterAttributes.Covariant: sb.Append("+ "); break;
                case GenericParameterAttributes.Contravariant: sb.Append("- "); break;
            }

            if ((attr & GenericParameterAttributes.ReferenceTypeConstraint) != 0)
            {
                sb.Append("class ");
            }

            if ((attr & GenericParameterAttributes.NotNullableValueTypeConstraint) != 0)
            {
                sb.Append("valuetype ");
            }

            if ((attr & GenericParameterAttributes.AllowByRefLike) != 0)
            {
                sb.Append("byreflike ");
            }

            if ((attr & GenericParameterAttributes.DefaultConstructorConstraint) != 0)
            {
                sb.Append(".ctor ");
            }

            int unknown = (int)(attr & ~(GenericParameterAttributes.VarianceMask | GenericParameterAttributes.SpecialConstraintMask | GenericParameterAttributes.AllowByRefLike));
            if (unknown != 0)
            {
                sb.Append($"flags(0x{unknown:x}) ");
            }

            GenericParameterConstraintHandleCollection constraints = gp.GetConstraints();
            if (constraints.Count != 0)
            {
                sb.Append('(');
                int ix = 0;
                foreach (GenericParameterConstraintHandle c in constraints)
                {
                    if (ix++ != 0)
                    {
                        sb.Append(", ");
                    }

                    sb.Append(sigWriter.PrettyPrintClass(NilAsDefault(_md.GetGenericParameterConstraint(c).Type)));
                }

                sb.Append(") ");
            }

            string name = Str(gp.Name);
            if (name.Length != 0)
            {
                sb.Append(ProperName(name));
            }

            n++;
            if (n < gps.Length)
            {
                sb.Append(',');
                if (split && i == 4)
                {
                    PrintLine(sb);
                    i = 0;
                    int pad = Utf8Length(sb.Remove(begin, sb.Length - begin)) ;
                    sb.Clear();
                    sb.Append(' ', pad);
                }
            }

            i++;
        }

        sb.Append(GTN());
        return sb.ToString();
    }

    private void DumpGenericParsCA(SignatureWriter sigWriter, EntityHandle owner)
    {
        if (!ShowCustomAttributes)
        {
            return;
        }

        int i = 0;
        foreach (GenericParameterHandle gph in GetGenericParams(owner))
        {
            GenericParameter gp = _md.GetGenericParameter(gph);
            int tkTyPar = Token(gph);
            CustomAttributeHandleCollection cas = _md.GetCustomAttributes(gph);
            if (cas.Count != 0)
            {
                StringBuilder sb = new();
                sb.Append($"{Indent}{KEYWORD(".param type")} ");
                string name = Str(gp.Name);
                if (name.Length != 0)
                {
                    sb.Append($"{ProperName(name)} ");
                }
                else
                {
                    sb.Append(InvariantCulture, $"[{i + 1}] ");
                }

                if (_options.ShowTokens)
                {
                    sb.Append(TokenComment(tkTyPar));
                }

                PrintLine(sb);
                PushIndent();
                foreach (CustomAttributeHandle h in cas)
                {
                    DumpCustomAttribute(sigWriter, h, withOwner: false);
                }

                PopIndent();
            }

            foreach (GenericParameterConstraintHandle ch in gp.GetConstraints())
            {
                GenericParameterConstraint c = _md.GetGenericParameterConstraint(ch);
                CustomAttributeHandleCollection ccas = _md.GetCustomAttributes(ch);
                if (ccas.Count == 0)
                {
                    continue;
                }

                StringBuilder sb = new();
                sb.Append($"{Indent}{KEYWORD(".param constraint")} ");
                string name = Str(gp.Name);
                if (name.Length != 0)
                {
                    sb.Append($"  {ProperName(name)}");
                }
                else
                {
                    sb.Append(InvariantCulture, $"  [{gp.Index + 1}]");
                }

                if (_options.ShowTokens)
                {
                    sb.Append(TokenComment(tkTyPar));
                }

                sb.Append($", {sigWriter.PrettyPrintClass(NilAsDefault(c.Type))}");
                PrintLine(sb);
                PushIndent();
                foreach (CustomAttributeHandle h in ccas)
                {
                    DumpCustomAttribute(sigWriter, h, withOwner: false);
                }

                PopIndent();
            }

            i++;
        }
    }
}
