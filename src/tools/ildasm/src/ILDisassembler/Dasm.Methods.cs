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
/// Methods: their signatures, overrides and bodies.
/// </summary>
internal sealed partial class Dasm
{
    private string PrettyPrintMethodSig(SignatureWriter sigWriter, StringBuilder line, byte[] sig, string buff, SigLabel? label)
    {
        int uMaxWidth = _formatter.SignatureWrapWidth;
        if (buff.Length != 0 && Utf8Length(line) > uMaxWidth)
        {
            PrintLine(line);
            line.Clear();
            line.Append($"{Indent}        ");
        }

        string tail = sigWriter.PrettyPrintSig(sig, buff, line.ToString(), label);
        if (buff.Length == 0)
        {
            return tail;
        }

        string newbuff = " " + buff + "(";
        int offset = tail.IndexOf(newbuff, StringComparison.Ordinal);
        if (offset < 0)
        {
            return tail;
        }

        // When the line is too long before the name, the name starts a new line, as does marshal(...) of the return type.
        if (Encoding.UTF8.GetByteCount(tail.AsSpan(0, offset)) > uMaxWidth)
        {
            int offset2 = tail.IndexOf(" marshal(", StringComparison.Ordinal);
            if (offset2 >= 0 && offset2 < offset)
            {
                PrintLine(tail.Substring(0, offset2));
                tail = Indent + "        " + tail.Substring(offset2 + 1);
                offset = tail.IndexOf(newbuff, StringComparison.Ordinal);
            }

            PrintLine(tail.Substring(0, offset));
            tail = Indent + "        " + tail.Substring(offset + 1);
            offset = tail.IndexOf(newbuff, StringComparison.Ordinal);
        }

        // One parameter per line: the line is split after each comma that separates two parameters, that is, a comma
        // outside of brackets (array bounds), generic arguments, and quoted names and strings (a backslash escapes the
        // next character); the continuation lines are aligned after the opening parenthesis of the parameters.
        int indent = Encoding.UTF8.GetByteCount(tail.AsSpan(0, offset)) + Encoding.UTF8.GetByteCount(buff) + 2;
        string ltn = LTN();
        string gtn = GTN();
        int pComma = tail.IndexOf(',', Math.Min(tail.Length, ByteOffsetToCharIndex(tail, Encoding.UTF8.GetByteCount(buff))));
        while (pComma >= 0)
        {
            int brackets = 0;
            int inQuotes = 0;
            int inString = 0;
            int genericArguments = 0;
            for (int pch = 0; pch < pComma; pch++)
            {
                char c = tail[pch];
                if (c == '\\')
                {
                    pch++;
                }
                else if (c == '\'')
                {
                    inQuotes = 1 - inQuotes;
                }
                else if (c == '"')
                {
                    inString = 1 - inString;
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
            if (brackets == 0 && inQuotes == 0 && inString == 0 && genericArguments == 0)
            {
                PrintLine(tail.Substring(0, pComma));
                tail = new string(' ', indent) + tail.Substring(pComma);
                pComma = tail.IndexOf(',');
            }
            else
            {
                pComma = tail.IndexOf(',', pComma);
            }
        }

        return tail;
    }

    private string PrettyPrintOverrideDecl(SignatureWriter sigWriter, MethodImplRecord mi, EntityHandle overrider, out bool overridingTypeSpec)
    {
        StringBuilder sb = new();
        sb.Append($"{Indent}{KEYWORD(".override")} ");
        EntityHandle decl = mi.Decl;
        EntityHandle declParent = default;
        string tailSig = "";
        string memberName;
        overridingTypeSpec = false;

        if (IsValid(decl))
        {
            bool needsFullTokenPrint = false;
            bool hasDeclParent = false;
            declParent = GetParent(decl);
            if (IsValid(declParent) || declParent.Kind == HandleKind.ModuleDefinition)
            {
                if (declParent.Kind == HandleKind.MethodDefinition)
                {
                    declParent = GetParent(declParent);
                }

                if (!declParent.IsNil)
                {
                    if (declParent.Kind == HandleKind.TypeSpecification)
                    {
                        needsFullTokenPrint = true;
                    }

                    hasDeclParent = true;
                }
            }
            else
            {
                sb.Append(ERRORMSG("INVALID OVERRIDDEN METHOD'S PARENT TOKEN"));
            }

            if (overrider.Kind == HandleKind.MethodDefinition && !needsFullTokenPrint)
            {
                EntityHandle declMethod = decl.Kind == HandleKind.MethodSpecification
                    ? NilAsDefault(_md.GetMethodSpecification((MethodSpecificationHandle)decl).Method)
                    : decl;
                byte[]? declSig = GetMethodSig(declMethod);
                byte[] bodySig = Blob(_md.GetMethodDefinition((MethodDefinitionHandle)overrider).Signature);
                if (declSig is not null)
                {
                    if (!declSig.AsSpan().SequenceEqual(bodySig))
                    {
                        needsFullTokenPrint = true;
                    }
                }
                else
                {
                    sb.Append(ERRORMSG("INVALID BODY OR DECL SIG"));
                }
            }

            if (needsFullTokenPrint)
            {
                sb.Append($" {KEYWORD("method")} ");
                sigWriter.PrettyPrintToken(sb, decl);
                overridingTypeSpec = true;
                return sb.ToString();
            }

            if (hasDeclParent)
            {
                sigWriter.PrettyPrintToken(sb, declParent);
                sb.Append("::");
            }

            if (decl.Kind == HandleKind.MethodSpecification)
            {
                MethodSpecification ms = _md.GetMethodSpecification((MethodSpecificationHandle)decl);
                byte[] inst = Blob(ms.Signature);
                if (inst.Length != 0)
                {
                    tailSig = sigWriter.PrettyPrintSig(inst, "");
                }

                decl = NilAsDefault(ms.Method);
            }

            memberName = decl.Kind switch
            {
                HandleKind.MethodDefinition => Str(_md.GetMethodDefinition((MethodDefinitionHandle)decl).Name),
                HandleKind.MemberReference => Str(_md.GetMemberReference((MemberReferenceHandle)decl).Name),
                _ => ERRORMSG($"INVALID TOKEN: 0x{Token(decl):X8}"),
            };
            memberName = MakeNameIfNone(memberName, decl);
        }
        else
        {
            memberName = ERRORMSG($"INVALID TOKEN: 0x{Token(decl):X8}");
        }

        sb.Append($"{ProperName(memberName)}{tailSig}");
        if (_options.ShowTokens)
        {
            // A nil MemberRef parent keeps its table.
            sb.Append(COMMENT($" /*{MetadataTokens.GetToken(declParent):X8}::{Token(mi.Decl):X8}*/ "));
        }

        return sb.ToString();
    }

    private bool IsHiddenMethod(MethodAttributes a)
    {
        if (!_limitedVisibility)
        {
            return false;
        }

        return (a & MethodAttributes.MemberAccessMask) switch
        {
            MethodAttributes.Public => _hidePub,
            MethodAttributes.Private => _hidePriv,
            MethodAttributes.Family => _hideFam,
            MethodAttributes.Assembly => _hideAsm,
            MethodAttributes.FamORAssem => _hideFOA,
            MethodAttributes.FamANDAssem => _hideFAA,
            _ => _hidePrivScope,
        };
    }

    private bool IsHiddenField(FieldAttributes a) => IsHiddenMethod((MethodAttributes)(int)(a & FieldAttributes.FieldAccessMask));

    private bool DumpMethod(SignatureWriter classSigWriter, MethodDefinitionHandle method, string? className, bool dumpBody)
    {
        MethodDefinition md = _md.GetMethodDefinition(method);
        MethodAttributes attrs = md.Attributes;
        if (IsHiddenMethod(attrs))
        {
            return false;
        }

        MethodImplAttributes implAttrs = md.ImplAttributes;
        uint rva = (uint)md.RelativeVirtualAddress;
        string memberName = MakeNameIfNone(Str(md.Name), method);
        byte[] sig = Blob(md.Signature);
        if (sig.Length == 0)
        {
            PrintError(ERRORMSG($"{Indent}ERROR: method '{memberName}' has no signature"));
            return false;
        }

        SignatureWriter sigWriter = classSigWriter.ForMethod(method);
        string plainSig = sigWriter.PrettyPrintSig(sig, DumpGenericPars(sigWriter, method, "", false));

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

        if (!dumpBody)
        {
            PrintLine(plainSig);
            return true;
        }

        StringBuilder sb = new();
        sb.Append($"{Indent}{ANCHORPT(KEYWORD(".method"), method)} ");
        if (_options.ShowTokens)
        {
            sb.Append(TokenComment(Token(method)));
        }

        sb.Append(KeywordPrefix);
        switch (attrs & MethodAttributes.MemberAccessMask)
        {
            case MethodAttributes.Public: sb.Append("public "); break;
            case MethodAttributes.Private: sb.Append("private "); break;
            case MethodAttributes.Family: sb.Append("family "); break;
            case MethodAttributes.Assembly: sb.Append("assembly "); break;
            case MethodAttributes.FamANDAssem: sb.Append("famandassem "); break;
            case MethodAttributes.FamORAssem: sb.Append("famorassem "); break;
            case MethodAttributes.PrivateScope: sb.Append("privatescope "); break;
        }

        if ((attrs & MethodAttributes.HideBySig) != 0) sb.Append("hidebysig ");
        if ((attrs & MethodAttributes.NewSlot) != 0) sb.Append("newslot ");
        if ((attrs & MethodAttributes.SpecialName) != 0) sb.Append("specialname ");
        if ((attrs & MethodAttributes.RTSpecialName) != 0) sb.Append("rtspecialname ");
        if ((attrs & MethodAttributes.Static) != 0) sb.Append("static ");
        if ((attrs & MethodAttributes.Abstract) != 0) sb.Append("abstract ");
        if ((attrs & MethodAttributes.CheckAccessOnOverride) != 0) sb.Append("strict ");
        if ((attrs & MethodAttributes.Virtual) != 0) sb.Append("virtual ");
        if ((attrs & MethodAttributes.Final) != 0) sb.Append("final ");
        if ((attrs & MethodAttributes.UnmanagedExport) != 0) sb.Append("unmanagedexp ");
        if ((attrs & MethodAttributes.RequireSecObject) != 0) sb.Append("reqsecobj ");
        sb.Append(KeywordPostfix);

        if ((attrs & MethodAttributes.PinvokeImpl) != 0)
        {
            sb.Append($"{KEYWORD("pinvokeimpl")}(");
            var map = GetPinvokeMap(method);
            if (map is null)
            {
                sb.Append(COMMENT("/* No map */"));
            }
            else
            {
                DumpPinvokeMap(sb, map.Value.Flags, map.Value.Name != memberName ? map.Value.Name : null, map.Value.ModuleRef);
            }

            sb.Append(") ");
        }

        _thisIsInstanceMethod = (attrs & MethodAttributes.Static) == 0;
        string buff = IsPrivateScope(attrs) ? PrivateScopeName(memberName, method) : memberName;
        buff = DumpGenericPars(sigWriter, method, ProperName(buff), false);

        // Argument names and attributes: names[n] for parameter n+1, names[numArgs] for the return value.
        BlobReader sigReader = _md.GetBlobReader(md.Signature);
        if (sigReader.ReadSignatureHeader().IsGeneric)
        {
            sigReader.ReadCompressedInteger();
        }

        int numArgs = sigReader.ReadCompressedInteger() + 1;

        ParameterHandleCollection paramHandles = md.GetParameters();
        int ulArgs = Math.Max(paramHandles.Count, numArgs);
        int retParamIx = numArgs - 1;
        ParamDescriptor[]? names = null;
        SigLabel? label = null;
        if (ulArgs != 0)
        {
            names = new ParamDescriptor[ulArgs + 2];
            int j = 0;
            foreach (ParameterHandle ph in paramHandles)
            {
                Parameter prm = _md.GetParameter(ph);
                int seq = prm.SequenceNumber;
                if (seq > ulArgs + 1)
                {
                    PrintError($"// error : parameter {j} has sequence number {seq} (0x{seq:X}), parameter info skipped");
                }
                else
                {
                    int ix = retParamIx;
                    if (seq != 0)
                    {
                        ix = seq - 1;
                        string pname = Str(prm.Name);
                        if (pname.Length != 0)
                        {
                            names[ix].Name = pname;
                        }
                    }

                    names[ix].Attr = prm.Attributes;
                    names[ix].Param = ph;
                }

                j++;
            }

            for (j = 0; j < numArgs; j++)
            {
                if (string.IsNullOrEmpty(names[j].Name))
                {
                    names[j].Name = string.Create(InvariantCulture, $"A_{(_thisIsInstanceMethod ? j + 1 : j)}");
                }
            }

            label = new SigLabel { Names = names, StartIndex = 0 };
        }
        else
        {
            label = new SigLabel { Prefix = "A", StartIndex = _thisIsInstanceMethod ? 1 : 0 };
        }

        string line = PrettyPrintMethodSig(sigWriter, sb, sig, buff, label);
        sb.Clear();
        sb.Append($"{line}{KeywordPrefix}");
        MethodImplAttributes codeType = implAttrs & MethodImplAttributes.CodeTypeMask;
        switch (codeType)
        {
            case MethodImplAttributes.Native: sb.Append(" native"); break;
            case MethodImplAttributes.IL: sb.Append(" cil"); break;
            case MethodImplAttributes.OPTIL: sb.Append(" optil"); break;
            case MethodImplAttributes.Runtime: sb.Append(" runtime"); break;
        }

        bool unmanaged = (implAttrs & MethodImplAttributes.Unmanaged) != 0;
        sb.Append(unmanaged ? " unmanaged" : " managed");
        if ((implAttrs & MethodImplAttributes.PreserveSig) != 0) sb.Append(" preservesig");
        if ((implAttrs & MethodImplAttributes.ForwardRef) != 0) sb.Append(" forwardref");
        if ((implAttrs & MethodImplAttributes.InternalCall) != 0) sb.Append(" internalcall");
        if ((implAttrs & MethodImplAttributes.Synchronized) != 0) sb.Append(" synchronized");
        if ((implAttrs & MethodImplAttributes.NoInlining) != 0) sb.Append(" noinlining");
        if ((implAttrs & MethodImplAttributes.AggressiveInlining) != 0) sb.Append(" aggressiveinlining");
        if ((implAttrs & MethodImplAttributes.NoOptimization) != 0) sb.Append(" nooptimization");
        if ((implAttrs & MethodImplAttributes.AggressiveOptimization) != 0) sb.Append(" aggressiveoptimization");
        if ((implAttrs & MethodImplAttributes.Async) != 0) sb.Append(" async");
        sb.Append(KeywordPostfix);
        PrintLine(sb);

        if (_options.ShowBytes)
        {
            string szt = "SIG:";
            for (int i = 0; i < sig.Length;)
            {
                StringBuilder hex = new(szt);
                while (i < sig.Length)
                {
                    hex.Append($" {sig[i]:X2}");
                    i++;
                    if ((i & 0x1F) == 0)
                    {
                        break;
                    }
                }

                PrintLine(COMMENT(hex.ToString(), CommentFormat.SingleLine, Indent));
                szt = "    ";
            }
        }

        PrintLine(Indent + SCOPE());
        PushIndent();

        if (method == _entryPoint)
        {
            PrintLine(Indent + KEYWORD(".entrypoint"));
        }

        DumpCustomAttributes(sigWriter, method);
        DumpGenericParsCA(sigWriter, method);
        if (names is not null)
        {
            DumpParams(sigWriter, names.AsSpan(0, retParamIx + 1));
        }

        DumpPermissions(sigWriter, method);

        foreach (VTableRef vt in _vtableRefs)
        {
            if (vt.Method == method)
            {
                PrintLine($"{Indent}{KEYWORD(".vtentry")} {vt.Entry + 1} : {vt.Slot + 1}");
                break;
            }
        }

        for (int j = 0; j < _eatRefs.Count; j++)
        {
            if (_eatRefs[j].Method == method)
            {
                string? name = _eatRefs[j].Name;
                PrintLine(name is null
                    ? $"{Indent}{KEYWORD(".export")} [{j + _eatBase}]"
                    : $"{Indent}{KEYWORD(".export")} [{j + _eatBase}] {KEYWORD("as")} {ProperName(name)}");
                break;
            }
        }

        foreach (MethodImplRecord mi in _methodImpls)
        {
            if (mi.Body == method)
            {
                PrintLine(PrettyPrintOverrideDecl(sigWriter, mi, method, out _));
            }
        }

        bool done = false;
        if ((attrs & MethodAttributes.PinvokeImpl) != 0)
        {
            if (rva != 0)
            {
                PrintLine(COMMENT("Embedded native code", CommentFormat.SingleLine, Indent));
                DumpNativeMethodComment(rva);
            }
            else
            {
                PopIndent();
                PrintLine(Indent + UNSCOPE());
                return true;
            }

            done = true;
        }

        if (!done)
        {
            if (!unmanaged)
            {
                if (codeType is MethodImplAttributes.IL or MethodImplAttributes.OPTIL)
                {
                    if (_options.ShowBytes)
                    {
                        PrintLine(COMMENT($"Method begins at RVA 0x{rva:x}", CommentFormat.SingleLine, Indent));
                    }

                    if (rva != 0)
                    {
                        DisassembleWrapper(sigWriter, rva, method, names is null ? default : names.AsSpan(0, ulArgs));
                    }
                }
                else if (codeType == MethodImplAttributes.Native)
                {
                    DumpNativeMethodComment(rva);
                }
            }
            else if (codeType == MethodImplAttributes.Native)
            {
                PrintLine(COMMENT($"{Indent}//  Unmanaged TargetRVA = 0x{rva:X8}"));
            }
            else if (codeType == MethodImplAttributes.Runtime)
            {
                PrintLine(COMMENT("Method provided by Runtime", CommentFormat.SingleLine, Indent));
            }
        }

        PopIndent();
        sb.Clear();
        sb.Append($"{Indent}{UNSCOPE()} ");
        if (className is not null)
        {
            sb.Append(COMMENT($"end of method {ProperName(className)}::", CommentFormat.SingleLine));
            sb.Append(COMMENT(ProperName(memberName)));
        }
        else
        {
            sb.Append(COMMENT($"end of global method {ProperName(memberName)}", CommentFormat.SingleLine));
        }

        PrintLine(sb);
        PrintLine("");
        return true;
    }

    private void DumpNativeMethodComment(uint rva)
    {
        PrintLine(COMMENT("Disassembly of native methods is not supported.", CommentFormat.SingleLine, Indent));
        PrintLine(COMMENT($"{Indent}//  Managed TargetRVA = 0x{rva:X8}"));
    }

    /// <param name="names">The names of the arguments; empty when the method has no parameter rows nor arguments.</param>
    private void DisassembleWrapper(SignatureWriter sigWriter, uint rva, MethodDefinitionHandle method, ReadOnlySpan<ParamDescriptor> names)
    {
        MethodBody? body;
        try
        {
            body = DecodeMethodBody(rva);
        }
        catch (BadImageFormatException)
        {
            PrintLine(ERRORMSG($"{Indent}// ERROR: bad method body at RVA 0x{rva:X8}"));
            return;
        }

        if (body is null)
        {
            PrintError($"INVALID METHOD ADDRESS: 0x{0:X8} (RVA: 0x{rva:X8})");
            return;
        }

        try
        {
            Disassemble(sigWriter, body, method, names);
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException or BadImageFormatException)
        {
            PrintLine($"{Indent} ********* ERROR DISASSEMBLING THE METHOD IL CODE ***********");
        }
    }

    private void DumpPinvokeMap(StringBuilder sb, MethodImportAttributes flags, string? importName, ModuleReferenceHandle moduleRef)
    {
        string dll = IsValid(moduleRef) ? Str(_md.GetModuleReference(moduleRef).Name) : "";
        if (dll.Length != 0)
        {
            DumpQString(sb, dll, Indent, 80);
        }

        if (!string.IsNullOrEmpty(importName))
        {
            sb.Append(KEYWORD(" as "));
            DumpQString(sb, importName, Indent, 80);
        }

        sb.Append(KeywordPrefix);
        if ((flags & MethodImportAttributes.ExactSpelling) != 0) sb.Append(" nomangle");
        switch (flags & MethodImportAttributes.CharSetMask)
        {
            case MethodImportAttributes.CharSetAnsi: sb.Append(" ansi"); break;
            case MethodImportAttributes.CharSetUnicode: sb.Append(" unicode"); break;
            case MethodImportAttributes.CharSetAuto: sb.Append(" autochar"); break;
        }

        if ((flags & MethodImportAttributes.SetLastError) != 0) sb.Append(" lasterr");
        switch (flags & MethodImportAttributes.CallingConventionMask)
        {
            case MethodImportAttributes.CallingConventionWinApi: sb.Append(" winapi"); break;
            case MethodImportAttributes.CallingConventionCDecl: sb.Append(" cdecl"); break;
            case MethodImportAttributes.CallingConventionThisCall: sb.Append(" thiscall"); break;
            case MethodImportAttributes.CallingConventionFastCall: sb.Append(" fastcall"); break;
            case MethodImportAttributes.CallingConventionStdCall: sb.Append(" stdcall"); break;
        }

        switch (flags & MethodImportAttributes.BestFitMappingMask)
        {
            case MethodImportAttributes.BestFitMappingEnable: sb.Append(" bestfit:on"); break;
            case MethodImportAttributes.BestFitMappingDisable: sb.Append(" bestfit:off"); break;
        }

        switch (flags & MethodImportAttributes.ThrowOnUnmappableCharMask)
        {
            case MethodImportAttributes.ThrowOnUnmappableCharEnable: sb.Append(" charmaperror:on"); break;
            case MethodImportAttributes.ThrowOnUnmappableCharDisable: sb.Append(" charmaperror:off"); break;
        }

        sb.Append(KeywordPostfix);
    }
}
