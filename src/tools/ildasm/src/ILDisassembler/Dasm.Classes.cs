// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Text;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Classes, their members, and the global members.
/// </summary>
internal sealed partial class Dasm
{
    private void DumpMembers(SignatureWriter sigWriter, TypeDefinitionHandle cl, string className, IReadOnlyDictionary<FieldDefinitionHandle, uint> fieldOffsets)
    {
        TypeDefinition td = _md.GetTypeDefinition(cl);
        foreach (FieldDefinitionHandle h in td.GetFields())
        {
            if (DumpMember(h, () => DumpField(sigWriter, h, className, fieldOffsets, true)))
            {
                return;
            }
        }

        foreach (MethodDefinitionHandle h in td.GetMethods())
        {
            if (DumpMember(h, () => DumpMethod(sigWriter, h, className, true)))
            {
                return;
            }
        }

        foreach (EventDefinitionHandle h in td.GetEvents())
        {
            if (DumpMember(h, () => DumpEvent(sigWriter, h, className, true)))
            {
                return;
            }
        }

        foreach (PropertyDefinitionHandle h in td.GetProperties())
        {
            if (DumpMember(h, () => DumpProp(sigWriter, h, className, true)))
            {
                return;
            }
        }
    }

    /// <summary>
    /// Dumps a member, or reports its invalid token or bad metadata. Returns true when the member is the one /ITEM asks
    /// for with a signature, which ends the dump of the members.
    /// </summary>
    private bool DumpMember(EntityHandle h, Func<bool> dump)
    {
        if (!IsValid(h))
        {
            PrintLine(ERRORMSG($"INVALID MEMBER TOKEN: 0x{Token(h):X8}"));
            return false;
        }

        try
        {
            return dump() && _mode == DumpMode.ClassMethodSig;
        }
        catch (BadImageFormatException)
        {
            PrintLine(ERRORMSG($"{Indent}// ERROR: bad metadata in member 0x{Token(h):X8}"));
            return false;
        }
    }

    /// <summary>
    /// The .pack and .size of a class (0xFFFFFFFF without a ClassLayout row) and the explicit offsets of its fields.
    /// </summary>
    private Dictionary<FieldDefinitionHandle, uint> GetClassLayout(TypeDefinitionHandle cl, out uint packSize, out uint classSize)
    {
        packSize = 0xFFFFFFFF;
        classSize = 0xFFFFFFFF;
        Dictionary<FieldDefinitionHandle, uint> fieldOffsets = new();
        TypeDefinition td = _md.GetTypeDefinition(cl);
        TypeLayout layout = td.GetLayout();
        if (HasClassLayoutRow(cl))
        {
            packSize = (uint)layout.PackingSize;
            classSize = (uint)layout.Size;
        }

        foreach (FieldDefinitionHandle fh in td.GetFields())
        {
            int off = _md.GetFieldDefinition(fh).GetOffset();
            if (off != -1)
            {
                fieldOffsets[fh] = (uint)off;
            }
        }

        return fieldOffsets;
    }

    private bool IsTypeNestedIn(TypeDefinitionHandle type, TypeDefinitionHandle encloser)
    {
        TypeDefinitionHandle a = type;
        while (true)
        {
            int ix = _classList.IndexOf(a);
            if (ix < 0)
            {
                return false;
            }

            a = _classEnclosing[ix];
            if (a == encloser)
            {
                return true;
            }

            if (a.IsNil)
            {
                return false;
            }
        }
    }

    private TypeDefinitionHandle TopEncloser(TypeDefinitionHandle a)
    {
        while (true)
        {
            int ix = _classList.IndexOf(a);
            if (ix < 0 || _classEnclosing[ix].IsNil)
            {
                return a;
            }

            a = _classEnclosing[ix];
        }
    }

    /// <summary>The parts of a class to dump.</summary>
    [Flags]
    private enum ClassParts
    {
        // The title, flags, extends and implements.
        Header = 0,
        // The pack, size, custom attributes and the rest of the class declaration.
        Declaration = 1,
        NestedClasses = 2,
        Members = 4,
        All = Declaration | NestedClasses | Members,
    }

    /// <param name="cl">The class.</param>
    /// <param name="dumpFilter">The parts of the class to dump.</param>
    /// <param name="inItem">
    /// Whether the class is nested in a class dumped for /ITEM &lt;class&gt;, which dumps all of its nested classes.
    /// </param>
    private bool DumpClass(TypeDefinitionHandle cl, ClassParts dumpFilter, bool inItem = false)
    {
        ClassParts nestedClassDumpFilter = dumpFilter;
        (string pc1, string pc2) = GetNameOfTypeDef(cl);
        pc1 = MakeNameIfNone(pc1, cl);

        if (!inItem && _mode is DumpMode.Class or DumpMode.ClassMethod or DumpMode.ClassMethodSig)
        {
            if (cl != _classToDump)
            {
                if (IsTypeNestedIn(_classToDump, cl))
                {
                    dumpFilter = ClassParts.NestedClasses;
                }
                else
                {
                    return true;
                }
            }
        }

        TypeDefinition td = _md.GetTypeDefinition(cl);
        TypeAttributes attrs = td.Attributes;
        EntityHandle extends = td.BaseType;
        TypeAttributes vis = attrs & TypeAttributes.VisibilityMask;
        if (_limitedVisibility)
        {
            if (_hidePub && vis is TypeAttributes.Public or TypeAttributes.NestedPublic) return false;
            if (_hidePriv && vis is TypeAttributes.NotPublic or TypeAttributes.NestedPrivate) return false;
            if (_hideFam && vis == TypeAttributes.NestedFamily) return false;
            if (_hideAsm && vis == TypeAttributes.NestedAssembly) return false;
            if (_hideFOA && vis == TypeAttributes.NestedFamORAssem) return false;
            if (_hideFAA && vis == TypeAttributes.NestedFamANDAssem) return false;
        }

        SignatureWriter sigWriter = new(this, cl);
        string className = pc1;
        string ns = pc2;

        StringBuilder sb = new();
        sb.Append($"{Indent}{KEYWORD(".class")} ");
        if (_options.ShowTokens)
        {
            sb.Append(TokenComment(Token(cl)));
        }

        sb.Append(KeywordPrefix);
        if ((attrs & TypeAttributes.Interface) != 0) sb.Append("interface ");
        switch (vis)
        {
            case TypeAttributes.Public: sb.Append("public "); break;
            case TypeAttributes.NotPublic: sb.Append("private "); break;
        }

        if ((attrs & TypeAttributes.Abstract) != 0) sb.Append("abstract ");
        switch (attrs & TypeAttributes.LayoutMask)
        {
            case TypeAttributes.AutoLayout: sb.Append("auto "); break;
            case TypeAttributes.SequentialLayout: sb.Append("sequential "); break;
            case TypeAttributes.ExplicitLayout: sb.Append("explicit "); break;
            case var layout when layout == TypeAttributes.ExtendedLayout: sb.Append("extended "); break;
        }

        switch (attrs & TypeAttributes.StringFormatMask)
        {
            case TypeAttributes.AnsiClass: sb.Append("ansi "); break;
            case TypeAttributes.UnicodeClass: sb.Append("unicode "); break;
            case TypeAttributes.AutoClass: sb.Append("autochar "); break;
        }

        if ((attrs & TypeAttributes.Import) != 0) sb.Append("import ");
        if ((attrs & TypeAttributes.WindowsRuntime) != 0) sb.Append("windowsruntime ");
#pragma warning disable SYSLIB0050 // Obsolete for formatter-based serialization, still a metadata flag.
        if ((attrs & TypeAttributes.Serializable) != 0) sb.Append("serializable ");
#pragma warning restore SYSLIB0050
        if ((attrs & TypeAttributes.Sealed) != 0) sb.Append("sealed ");
        switch (vis)
        {
            case TypeAttributes.NestedPublic: sb.Append("nested public "); break;
            case TypeAttributes.NestedPrivate: sb.Append("nested private "); break;
            case TypeAttributes.NestedFamily: sb.Append("nested family "); break;
            case TypeAttributes.NestedAssembly: sb.Append("nested assembly "); break;
            case TypeAttributes.NestedFamANDAssem: sb.Append("nested famandassem "); break;
            case TypeAttributes.NestedFamORAssem: sb.Append("nested famorassem "); break;
        }

        if ((attrs & TypeAttributes.BeforeFieldInit) != 0) sb.Append("beforefieldinit ");
        if ((attrs & TypeAttributes.SpecialName) != 0) sb.Append("specialname ");
        if ((attrs & TypeAttributes.RTSpecialName) != 0) sb.Append("rtspecialname ");
        sb.Append(KeywordPostfix);
        if (ns.Length != 0)
        {
            sb.Append($"{ProperName(ns)}.");
        }

        sb.Append(dumpFilter > ClassParts.NestedClasses ? ANCHORPT(ProperName(className), cl) : JUMPPT(ProperName(className), cl));
        string header = DumpGenericPars(sigWriter, cl, sb.ToString(), split: true);
        PrintLine(header);

        if (!extends.IsNil)
        {
            sb.Clear();
            sb.Append($"{Indent}       {KEYWORD("extends")} ");
            if (IsValid(extends))
            {
                sigWriter.PrettyPrintToken(sb, extends);
            }
            else
            {
                sb.Append(ERRORMSG($"INVALID TOKEN: 0x{Token(extends):X8}"));
            }

            PrintLine(sb);
        }

        InterfaceImplementationHandleCollection iis = td.GetInterfaceImplementations();
        int numInterfaces = iis.Count;
        int i = 0;
        foreach (InterfaceImplementationHandle iih in iis)
        {
            sb.Clear();
            if (i != 0)
            {
                sb.Append($"{Indent}                  ");
            }
            else
            {
                sb.Append($"{Indent}       {KEYWORD("implements")} ");
            }

            AppendInterface(sigWriter, sb, iih);
            if (i < numInterfaces - 1)
            {
                sb.Append(',');
            }

            PrintLine(sb);
            i++;
        }

        if (dumpFilter == ClassParts.Header)
        {
            PrintLine($"{Indent}{SCOPE()} {UNSCOPE()}");
            return true;
        }

        PrintLine(Indent + SCOPE());
        PushIndent();

        // The field offsets are shown with the declaration of the class.
        IReadOnlyDictionary<FieldDefinitionHandle, uint> fieldOffsets = ImmutableDictionary<FieldDefinitionHandle, uint>.Empty;
        if ((dumpFilter & ClassParts.Declaration) != 0)
        {
            fieldOffsets = GetClassLayout(cl, out uint packSize, out uint classSize);
            if (packSize != 0xFFFFFFFF)
            {
                PrintLine($"{Indent}{KEYWORD(".pack")} {(int)packSize}");
            }

            if (classSize != 0xFFFFFFFF)
            {
                PrintLine($"{Indent}{KEYWORD(".size")} {(int)classSize}");
            }

            DumpCustomAttributes(sigWriter, cl);
            if (numInterfaces > 0 && ShowCustomAttributes)
            {
                foreach (InterfaceImplementationHandle iih in iis)
                {
                    bool first = true;
                    foreach (CustomAttributeHandle cah in _md.GetCustomAttributes(iih))
                    {
                        if (first)
                        {
                            sb.Clear();
                            sb.Append($"{Indent}.{KEYWORD("interfaceimpl type")} ");
                            AppendInterface(sigWriter, sb, iih);
                            PrintLine(sb);
                            first = false;
                        }

                        DumpCustomAttribute(sigWriter, cah, withOwner: false);
                    }
                }
            }

            DumpGenericParsCA(sigWriter, cl);
            DumpPermissions(sigWriter, cl);

            foreach (MethodImplRecord mi in _methodImpls)
            {
                if (mi.Class == cl && mi.BodyParent != cl)
                {
                    sb.Clear();
                    sb.Append(PrettyPrintOverrideDecl(sigWriter, mi, cl, out bool overridingTypeSpec));
                    sb.Append(KEYWORD(" with "));
                    if (overridingTypeSpec)
                    {
                        sb.Append(KEYWORD("method "));
                    }

                    sigWriter.PrettyPrintToken(sb, mi.Body);
                    PrintLine(sb);
                }
            }
        }

        if ((dumpFilter & ClassParts.NestedClasses) != 0)
        {
            // /ITEM <class> dumps all the nested classes of the classes it dumps.
            bool nestedInItem = inItem || _mode == DumpMode.Class;
            for (int k = 0; k < _classList.Count; k++)
            {
                if (_classEnclosing[k] == cl)
                {
                    DumpClass(_classList[k], nestedClassDumpFilter, nestedInItem);
                }
            }
        }

        if ((dumpFilter & ClassParts.Members) != 0)
        {
            DumpMembers(sigWriter, cl, className, fieldOffsets);
        }

        PopIndent();
        sb.Clear();
        sb.Append($"{Indent}{UNSCOPE()} {CommentPrefix}// end of class ");
        if (ns.Length != 0)
        {
            sb.Append($"{ProperName(ns)}.");
        }

        sb.Append($"{ProperName(className)}{CommentPostfix}");
        PrintLine(sb);
        PrintLine("");
        return true;
    }

    private void DumpGlobalMethods()
    {
        bool first = true;
        foreach (MethodDefinitionHandle h in GlobalType().GetMethods())
        {
            if (first)
            {
                PrintLine("");
                PrintLine(COMMENT("================== GLOBAL METHODS =========================", CommentFormat.SingleLine));
                PrintLine("");
                first = false;
            }

            if (DumpMethod(_signatureWriter, h, null, true) && _mode is DumpMode.ClassMethod or DumpMode.ClassMethodSig)
            {
                break;
            }
        }

        if (!first)
        {
            PrintLine("");
            PrintLine(COMMENT(SeparatorLine, CommentFormat.SingleLine));
            PrintLine("");
        }
    }

    private void DumpGlobalFields()
    {
        bool first = true;
        foreach (FieldDefinitionHandle h in GlobalType().GetFields())
        {
            if (first)
            {
                PrintLine("");
                PrintLine(COMMENT("================== GLOBAL FIELDS ==========================", CommentFormat.SingleLine));
                PrintLine("");
                first = false;
            }

            if (DumpField(_signatureWriter, h, null, ImmutableDictionary<FieldDefinitionHandle, uint>.Empty, true) && _mode is DumpMode.ClassMethod or DumpMode.ClassMethodSig)
            {
                break;
            }
        }

        if (!first)
        {
            PrintLine("");
            PrintLine(COMMENT(SeparatorLine, CommentFormat.SingleLine));
            PrintLine("");
        }
    }

    /// <summary>The interface of an InterfaceImpl row.</summary>
    private void AppendInterface(SignatureWriter sigWriter, StringBuilder sb, InterfaceImplementationHandle h)
    {
        EntityHandle iface = _md.GetInterfaceImplementation(h).Interface;
        if (IsValid(iface))
        {
            sigWriter.PrettyPrintToken(sb, iface);
        }
        else
        {
            sb.Append(ERRORMSG($"INVALID TOKEN: 0x{Token(iface):X8}"));
        }
    }

    private TypeDefinition GlobalType()
        => RowCount(TableIndex.TypeDef) > 0 ? _md.GetTypeDefinition(s_moduleType) : default;
}
