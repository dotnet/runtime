// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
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
/// Classes, their members, and the global members.
/// </summary>
internal sealed partial class Dasm
{
    private void DumpMembers(TypeDefinitionHandle cl, string className)
    {
        TypeDefinition td = _md.GetTypeDefinition(cl);
        List<EntityHandle> members = new();
        foreach (FieldDefinitionHandle h in td.GetFields())
        {
            members.Add(h);
        }

        foreach (MethodDefinitionHandle h in td.GetMethods())
        {
            members.Add(h);
        }

        foreach (EventDefinitionHandle h in td.GetEvents())
        {
            members.Add(h);
        }

        foreach (PropertyDefinitionHandle h in td.GetProperties())
        {
            members.Add(h);
        }

        foreach (EntityHandle h in members)
        {
            bool ret = false;
            if (!IsValid(h))
            {
                PrintLine(ERRORMSG($"INVALID MEMBER TOKEN: 0x{Token(h):X8}"));
                continue;
            }

            try
            {
                ret = h.Kind switch
                {
                    HandleKind.FieldDefinition => DumpField((FieldDefinitionHandle)h, className, true),
                    HandleKind.MethodDefinition => DumpMethod((MethodDefinitionHandle)h, className, true),
                    HandleKind.EventDefinition => DumpEvent((EventDefinitionHandle)h, className, true),
                    HandleKind.PropertyDefinition => DumpProp((PropertyDefinitionHandle)h, className, true),
                    _ => false,
                };
            }
            catch (BadImageFormatException)
            {
                PrintLine(ERRORMSG($"{Indent}// ERROR: bad metadata in member 0x{Token(h):X8}"));
            }

            if (ret && _mode == DumpMode.ClassMethodSig)
            {
                break;
            }
        }
    }

    private bool GetClassLayout(TypeDefinitionHandle cl, out uint packSize, out uint classSize)
    {
        _fieldOffsets.Clear();
        packSize = 0xFFFFFFFF;
        classSize = 0xFFFFFFFF;
        if (cl.IsNil)
        {
            return true;
        }

        bool ret = false;
        TypeDefinition td = _md.GetTypeDefinition(cl);
        TypeLayout layout = td.GetLayout();
        if (HasClassLayoutRow(cl))
        {
            packSize = (uint)layout.PackingSize;
            classSize = (uint)layout.Size;
            ret = true;
        }

        foreach (FieldDefinitionHandle fh in td.GetFields())
        {
            int off = _md.GetFieldDefinition(fh).GetOffset();
            if (off != -1)
            {
                _fieldOffsets[fh] = (uint)off;
                ret = true;
            }
        }

        return ret;
    }

    private bool IsANestedInB(TypeDefinitionHandle a, TypeDefinitionHandle b)
    {
        while (true)
        {
            int ix = _classList.IndexOf(a);
            if (ix < 0)
            {
                return false;
            }

            a = _classEnclosing[ix];
            if (a == b)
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

    /// <summary>The parts of a class to dump (DumpClass's whatToDump).</summary>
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

    private bool DumpClass(TypeDefinitionHandle cl, ClassParts whatToDump)
    {
        EntityHandle savedVarOwner = _varOwner;
        ClassParts whatToDumpOrig = whatToDump;
        (string pc1, string pc2) = GetNameOfTypeDef(cl);
        pc1 = MakeNameIfNone(pc1, cl);

        if (_mode is DumpMode.Class or DumpMode.ClassMethod or DumpMode.ClassMethodSig)
        {
            if (cl != _classToDump)
            {
                if (IsANestedInB(_classToDump, cl))
                {
                    whatToDump = ClassParts.NestedClasses;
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

        _varOwner = cl;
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
            case TypeAttributes.ExtendedLayout: sb.Append("extended "); break;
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

        sb.Append(whatToDump > ClassParts.NestedClasses ? ANCHORPT(ProperName(className), cl) : JUMPPT(ProperName(className), cl));
        string header = DumpGenericPars(cl, sb.ToString(), split: true);
        PrintLine(header);

        if (!extends.IsNil)
        {
            sb.Clear();
            sb.Append($"{Indent}       {KEYWORD("extends")} ");
            if (IsValid(extends))
            {
                PrettyPrintToken(sb, extends);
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

            AppendInterface(sb, iih);
            if (i < numInterfaces - 1)
            {
                sb.Append(',');
            }

            PrintLine(sb);
            i++;
        }

        if (whatToDump == ClassParts.Header)
        {
            PrintLine($"{Indent}{SCOPE()} {UNSCOPE()}");
            _varOwner = savedVarOwner;
            return true;
        }

        PrintLine(Indent + SCOPE());
        PushIndent();

        if ((whatToDump & ClassParts.Declaration) != 0)
        {
            if (GetClassLayout(cl, out uint packSize, out uint classSize))
            {
                if (packSize != 0xFFFFFFFF)
                {
                    PrintLine($"{Indent}{KEYWORD(".pack")} {(int)packSize}");
                }

                if (classSize != 0xFFFFFFFF)
                {
                    PrintLine($"{Indent}{KEYWORD(".size")} {(int)classSize}");
                }
            }

            DumpCustomAttributes(cl);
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
                            AppendInterface(sb, iih);
                            PrintLine(sb);
                            first = false;
                        }

                        DumpCustomAttribute(cah, withOwner: false);
                    }
                }
            }

            DumpGenericParsCA(cl);
            DumpPermissions(cl);

            foreach (MethodImplRecord mi in _methodImpls)
            {
                if (mi.Class == cl && mi.BodyParent != cl)
                {
                    sb.Clear();
                    sb.Append(PrettyPrintOverrideDecl(mi, cl, out bool overridingTypeSpec));
                    sb.Append(KEYWORD(" with "));
                    if (overridingTypeSpec)
                    {
                        sb.Append(KEYWORD("method "));
                    }

                    PrettyPrintToken(sb, mi.Body);
                    PrintLine(sb);
                }
            }
        }
        else
        {
            _fieldOffsets.Clear();
        }

        if ((whatToDump & ClassParts.NestedClasses) != 0)
        {
            bool regetLayout = false;
            DumpMode mode = _mode;
            if (_mode == DumpMode.Class)
            {
                _mode = DumpMode.All;
            }

            for (int k = 0; k < _classList.Count; k++)
            {
                if (_classEnclosing[k] == cl)
                {
                    DumpClass(_classList[k], whatToDumpOrig);
                    regetLayout = true;
                }
            }

            if (regetLayout)
            {
                GetClassLayout(cl, out _, out _);
            }

            _mode = mode;
        }

        if ((whatToDump & ClassParts.Members) != 0)
        {
            DumpMembers(cl, className);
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
        _varOwner = savedVarOwner;
        return true;
    }

    private void DumpGlobalMethods()
    {
        int i = 0;
        foreach (MethodDefinitionHandle h in GlobalType().GetMethods())
        {
            if (i == 0)
            {
                PrintLine("");
                PrintLine(COMMENT("================== GLOBAL METHODS =========================", CommentFormat.SingleLine));
                PrintLine("");
            }

            i++;
            if (DumpMethod(h, null, true) && _mode is DumpMode.ClassMethod or DumpMode.ClassMethodSig)
            {
                break;
            }
        }

        if (i != 0)
        {
            PrintLine("");
            PrintLine(COMMENT(SeparatorLine, CommentFormat.SingleLine));
            PrintLine("");
        }
    }

    private void DumpGlobalFields()
    {
        int i = 0;
        foreach (FieldDefinitionHandle h in GlobalType().GetFields())
        {
            if (i == 0)
            {
                PrintLine("");
                PrintLine(COMMENT("================== GLOBAL FIELDS ==========================", CommentFormat.SingleLine));
                PrintLine("");
            }

            i++;
            if (DumpField(h, null, true) && _mode is DumpMode.ClassMethod or DumpMode.ClassMethodSig)
            {
                break;
            }
        }

        if (i != 0)
        {
            PrintLine("");
            PrintLine(COMMENT(SeparatorLine, CommentFormat.SingleLine));
            PrintLine("");
        }
    }

    /// <summary>The interface of an InterfaceImpl row.</summary>
    private void AppendInterface(StringBuilder sb, InterfaceImplementationHandle h)
    {
        EntityHandle iface = _md.GetInterfaceImplementation(h).Interface;
        if (IsValid(iface))
        {
            PrettyPrintToken(sb, iface);
        }
        else
        {
            sb.Append(ERRORMSG($"INVALID TOKEN: 0x{Token(iface):X8}"));
        }
    }

    private TypeDefinition GlobalType()
        => RowCount(TableIndex.TypeDef) > 0 ? _md.GetTypeDefinition(s_moduleType) : default;
}
