// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using static Microsoft.DotNet.ILDisassembler.MetadataHelpers;
using static System.Globalization.CultureInfo;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>Assembly and manifest disassembly.</summary>
internal sealed partial class Dasm
{
    private void DumpManifest()
    {
        PrintLine("// Metadata version: " + _md.MetadataVersion);
        DumpModuleRefs();
        if (_md.IsAssembly || RowCount(TableIndex.AssemblyRef) != 0)
        {
            DumpAssemblyRefs();
            DumpAssembly();
            DumpFiles();
            DumpExportedTypes();
            DumpManifestResources();
        }
        else
        {
            PrintLine(COMMENT("Module contains no Manifest data", CommentFormat.SingleLine));
        }

        DumpScope();

        // An object file has no image settings, exports or vtable fixups.
        if (!_objectFile)
        {
            DumpVtable();
        }
    }

    private void DumpModuleRefs()
    {
        // SRM has no ModuleReference collection.
        int n = RowCount(TableIndex.ModuleRef);
        for (int i = 1; i <= n; i++)
        {
            ModuleReferenceHandle h = MetadataTokens.ModuleReferenceHandle(i);
            string name = Str(_md.GetModuleReference(h).Name);
            if (name.Length == 0)
            {
                continue; // the no-name ModuleRef is an IJW artifact
            }

            StringBuilder sb = new();
            sb.Append($"{Indent}{KEYWORD(".module extern")} {ANCHORPT(ProperName(name), h)}");
            if (_options.ShowTokens)
            {
                sb.Append(COMMENT($"{Token(h):X8}", CommentFormat.MultiLine, " "));
            }

            PrintLine(sb);
            DumpCustomAttributes(_signatureWriter, h);
            DumpPermissions(_signatureWriter, h);
        }
    }

    /// <summary>
    /// The keywords of the flags of an assembly or assembly reference. The processor architecture is bits 4-7
    /// of the flags, which <see cref="AssemblyFlags"/> does not define: <see cref="ProcessorArchitecture"/> shifted by 4.
    /// </summary>
    private static IEnumerable<string> AssemblyFlagsKeywords(AssemblyFlags flags, bool isDef)
    {
        if ((flags & AssemblyFlags.Retargetable) != 0)
        {
            yield return "retargetable";
        }

        if ((flags & AssemblyFlags.ContentTypeMask) == AssemblyFlags.WindowsRuntime)
        {
            yield return "windowsruntime";
        }

        const int ProcessorArchitectureShift = 4;
        const int NoPlatform = 7;
        // NoPlatform (0x70) with the Specified bit (0x80) clear.
        const int ProcessorArchitectureMask = 0x7;
        const int ProcessorArchitectureFullMask = 0xF;
        int pa = (int)flags >> ProcessorArchitectureShift;
        if (isDef && (pa & ProcessorArchitectureFullMask) == NoPlatform)
        {
            yield return "noplatform";
        }

        string? arch = (ProcessorArchitecture)(pa & ProcessorArchitectureMask) switch
        {
            ProcessorArchitecture.MSIL => "cil",
            ProcessorArchitecture.X86 => "x86",
            ProcessorArchitecture.Amd64 => "amd64",
            ProcessorArchitecture.Arm => "arm",
            (ProcessorArchitecture)6 => "arm64",
            _ => null,
        };
        if (arch is not null)
        {
            yield return arch;
        }
    }

    private void DumpAssemblyMetaData(Version v, string culture)
    {
        PrintLine($"{Indent}{KEYWORD(".ver")} {v.Major}:{v.Minor}:{v.Build}:{v.Revision}");
        if (culture.Length != 0)
        {
            StringBuilder sb = new();
            sb.Append($"{Indent}{KEYWORD(".locale")} = (");
            // The terminating NUL character is included.
            byte[] bytes = new byte[(culture.Length + 1) * 2];
            Encoding.Unicode.GetBytes(culture, 0, culture.Length, bytes, 0);
            DumpByteArray(sb, bytes);
            PrintLine(sb);
        }
    }

    private void DumpAssemblyRefs()
    {
        List<string> names = new();
        _asmRefNames = new string?[_md.AssemblyReferences.Count];
        int ix = 0;
        foreach (AssemblyReferenceHandle h in _md.AssemblyReferences)
        {
            AssemblyReference ar = _md.GetAssemblyReference(h);
            string name = Str(ar.Name);
            names.Add(name);

            StringBuilder sb = new();
            sb.Append($"{Indent}{KEYWORD(".assembly extern")} ");
            if (_options.ShowTokens)
            {
                sb.Append(TokenComment(Token(h)));
            }

            foreach (string f in AssemblyFlagsKeywords(ar.Flags, isDef: false))
            {
                sb.Append(KEYWORD(f + " "));
            }

            // A duplicate name gets an alias.
            bool dup = names.IndexOf(name) < ix;

            string alias = name;
            if (dup)
            {
                alias = name + "_" + ix.ToString(CultureInfo.InvariantCulture);
                sb.Append($"{ProperName(name)} {KEYWORD("as")} {ANCHORPT(ProperName(alias), h)}");
            }
            else
            {
                sb.Append(ANCHORPT(ProperName(name), h));
            }

            _asmRefNames[ix] = alias;
            PrintLine(sb);
            PrintLine(Indent + SCOPE());
            PushIndent();
            DumpCustomAttributes(_signatureWriter, h);
            byte[] key = Blob(ar.PublicKeyOrToken);
            if (key.Length != 0)
            {
                sb.Clear();
                sb.Append($"{Indent}{KEYWORD((ar.Flags & AssemblyFlags.PublicKey) != 0 ? ".publickey" : ".publickeytoken")} = (");
                DumpByteArray(sb, key);
                PrintLine(sb);
            }

            byte[] hash = Blob(ar.HashValue);
            if (hash.Length != 0)
            {
                sb.Clear();
                sb.Append($"{Indent}{KEYWORD(".hash")} = (");
                DumpByteArray(sb, hash);
                PrintLine(sb);
            }

            DumpAssemblyMetaData(ar.Version, Str(ar.Culture));
            PopIndent();
            PrintLine(Indent + UNSCOPE());
            ix++;
        }
    }

    private void DumpAssembly()
    {
        if (!_md.IsAssembly)
        {
            return;
        }

        EntityHandle h = EntityHandle.AssemblyDefinition;
        AssemblyDefinition ad = _md.GetAssemblyDefinition();
        StringBuilder sb = new();
        sb.Append($"{Indent}{KEYWORD(".assembly")} ");
        if (_options.ShowTokens)
        {
            sb.Append(TokenComment(Token(h)));
        }

        foreach (string f in AssemblyFlagsKeywords(ad.Flags, isDef: true))
        {
            sb.Append(KEYWORD(f + " "));
        }

        sb.Append(ANCHORPT(ProperName(Str(ad.Name)), h));
        PrintLine(sb);
        PrintLine(Indent + SCOPE());
        PushIndent();
        DumpCustomAttributes(_signatureWriter, h);
        DumpPermissions(_signatureWriter, h);
        byte[] key = Blob(ad.PublicKey);
        if (key.Length != 0)
        {
            sb.Clear();
            sb.Append($"{Indent}{KEYWORD(".publickey")} = (");
            DumpByteArray(sb, key);
            PrintLine(sb);
        }

        if (ad.HashAlgorithm != 0)
        {
            PrintLine($"{Indent}{KEYWORD(".hash algorithm")} 0x{(uint)ad.HashAlgorithm:X8}");
        }

        DumpAssemblyMetaData(ad.Version, Str(ad.Culture));
        PopIndent();
        PrintLine(Indent + UNSCOPE());
    }

    private void DumpFiles()
    {
        foreach (AssemblyFileHandle h in _md.AssemblyFiles)
        {
            AssemblyFile f = _md.GetAssemblyFile(h);
            string name = Str(f.Name);
            StringBuilder sb = new();
            sb.Append($"{Indent}{KEYWORD(".file")} ");
            if (_options.ShowTokens)
            {
                sb.Append(TokenComment(Token(h)));
            }

            if (!f.ContainsMetadata)
            {
                sb.Append(KEYWORD("nometadata "));
            }

            sb.Append(ANCHORPT(ProperName(name), h));
            PrintLine(sb);
            if (_entryPoint == h)
            {
                PrintLine(KEYWORD("    .entrypoint"));
            }

            byte[] hash = Blob(f.HashValue);
            if (hash.Length != 0)
            {
                sb.Clear();
                sb.Append($"    {KEYWORD(".hash")} = (");
                DumpByteArray(sb, hash);
                PrintLine(sb);
            }

            DumpCustomAttributes(_signatureWriter, h);
        }
    }

    /// <summary>The name of an exported type, with its namespace and the names of its enclosing types.</summary>
    private void DumpExportedTypeFullyQualifiedName(ExportedTypeHandle h, StringBuilder sb)
    {
        ExportedType e = _md.GetExportedType(h);
        if (e.Implementation.Kind == HandleKind.ExportedType && IsValid(e.Implementation))
        {
            DumpExportedTypeFullyQualifiedName((ExportedTypeHandle)e.Implementation, sb);
            sb.Append('/');
        }

        sb.Append(JUMPPT(ProperName(ExportedTypeName(e)), h));
    }

    private string ExportedTypeName(ExportedType e)
    {
        string ns = Str(e.Namespace);
        string name = Str(e.Name);
        return ns.Length != 0 ? $"{ns}.{name}" : name;
    }

    private void DumpImplementation(EntityHandle impl, uint offset)
    {
        if (impl.IsNil)
        {
            return;
        }

        StringBuilder sb = new();
        switch (impl.Kind)
        {
            case HandleKind.AssemblyFile:
            {
                if (IsValid(impl))
                {
                    string name = Str(_md.GetAssemblyFile((AssemblyFileHandle)impl).Name);
                    sb.Append($"{Indent}{KEYWORD(".file")} {JUMPPT(ProperName(name), impl)}");
                    if (_options.ShowTokens)
                    {
                        sb.Append(TokenComment(Token(impl)));
                    }

                    if (offset != 0xFFFFFFFF)
                    {
                        sb.Append($" {KEYWORD("at")} 0x{offset:X8}");
                    }

                    PrintLine(sb);
                }

                break;
            }

            case HandleKind.AssemblyReference:
            {
                if (IsValid(impl))
                {
                    int row = MetadataTokens.GetRowNumber(impl);
                    string name = _asmRefNames[row - 1] ?? Str(_md.GetAssemblyReference((AssemblyReferenceHandle)impl).Name);
                    sb.Append($"{Indent}{KEYWORD(".assembly extern")} {JUMPPT(ProperName(name), impl)}");
                    if (_options.ShowTokens)
                    {
                        sb.Append(COMMENT($" /*{Token(impl):X8}*/ "));
                    }

                    PrintLine(sb);
                }

                break;
            }

            case HandleKind.ExportedType:
            {
                if (IsValid(impl))
                {
                    sb.Append($"{Indent}{KEYWORD(".class extern")} ");
                    DumpExportedTypeFullyQualifiedName((ExportedTypeHandle)impl, sb);
                    if (_options.ShowTokens)
                    {
                        sb.Append(COMMENT($" /*{Token(impl):X8}*/ "));
                    }

                    PrintLine(sb);
                }

                break;
            }
        }
    }

    private void DumpExportedType(ExportedTypeHandle h, StringBuilder sb)
    {
        ExportedType e = _md.GetExportedType(h);
        if (_options.ShowTokens)
        {
            sb.Append(TokenComment(Token(h)));
        }

        TypeAttributes vis = e.Attributes & TypeAttributes.VisibilityMask;
        if (vis == TypeAttributes.Public) sb.Append(KEYWORD("public "));
        if ((e.Attributes & TypeAttributes.Forwarder) != 0) sb.Append(KEYWORD("forwarder "));
        switch (vis)
        {
            case TypeAttributes.NestedPublic: sb.Append(KEYWORD("nested public ")); break;
            case TypeAttributes.NestedPrivate: sb.Append(KEYWORD("nested private ")); break;
            case TypeAttributes.NestedFamily: sb.Append(KEYWORD("nested family ")); break;
            case TypeAttributes.NestedAssembly: sb.Append(KEYWORD("nested assembly ")); break;
            case TypeAttributes.NestedFamANDAssem: sb.Append(KEYWORD("nested famandassem ")); break;
            case TypeAttributes.NestedFamORAssem: sb.Append(KEYWORD("nested famorassem ")); break;
        }

        sb.Append(ANCHORPT(ProperName(ExportedTypeName(e)), h));
        PrintLine(sb);
        PrintLine(Indent + SCOPE());
        PushIndent();
        DumpCustomAttributes(_signatureWriter, h);
        DumpImplementation(e.Implementation, 0xFFFFFFFF);

        // The TypeDef id hint, printed as is.
        int typeDef = e.GetTypeDefinitionId();
        if (RowId(typeDef) != 0)
        {
            PrintLine($"{Indent}{KEYWORD(".class")} 0x{typeDef:X8}");
        }

        PopIndent();
        PrintLine(Indent + UNSCOPE());
    }

    private void DumpExportedTypes()
    {
        foreach (ExportedTypeHandle h in _md.ExportedTypes)
        {
            // The ComType of a nested class has its nester's ComType as implementation.
            EntityHandle impl = _md.GetExportedType(h).Implementation;
            while (impl.Kind == HandleKind.ExportedType && IsValid(impl))
            {
                impl = _md.GetExportedType((ExportedTypeHandle)impl).Implementation;
            }

            if (!impl.IsNil)
            {
                StringBuilder sb = new();
                sb.Append($"{Indent}{KEYWORD(".class extern")} ");
                DumpExportedType(h, sb);
            }
        }
    }

    /// <summary> Escapes reserved names and replaces characters invalid in file names. </summary>
    /// <remarks>
    /// COMPAT: A reserved Win32 device name (CON, PRN, AUX, NUL, COM1-9, LPT1-9, alone or before an extension) gets '_'
    /// as its first character, the name ends at a NUL character, control characters become '~', and each character
    /// invalid in Windows file names is replaced with a character that looks like it. The return value tells whether the
    /// name was changed, in which case the resource is declared with "as".
    /// </remarks>
    private static bool ConvertToLegalFileName(ref string name)
    {
        bool alias = false;
        char[] c = name.ToCharArray();
        string[] reserved = ["COM", "LPT", "CON", "PRN", "AUX", "NUL"];
        for (int i = 0; i < reserved.Length; i++)
        {
            if (c.Length >= 3 && string.Compare(name, 0, reserved[i], 0, 3, StringComparison.OrdinalIgnoreCase) == 0)
            {
                int p = 3;
                if (i <= 1)
                {
                    if (p < c.Length && c[p] >= '1' && c[p] <= '9')
                    {
                        p++;
                    }
                    else
                    {
                        continue;
                    }
                }

                if (p >= c.Length || c[p] == '.')
                {
                    c[0] = '_';
                    alias = true;
                    break;
                }
            }
        }

        for (int i = 0; i < c.Length; i++)
        {
            char ch = c[i];
            if (ch == 0)
            {
                Array.Resize(ref c, i);
                break;
            }

            if (ch < 32)
            {
                c[i] = '~';
                alias = true;
                continue;
            }

            char r = ch switch
            {
                ':' => '!',
                '\\' => '$',
                ',' => '&',
                ';' => '@',
                '<' => '(',
                '>' => ')',
                '"' => '`',
                '/' => '_',
                '|' => '-',
                '*' => '+',
                '?' => '=',
                _ => ch,
            };
            if (r != ch)
            {
                c[i] = r;
                alias = true;
            }
        }

        name = new string(c);
        return alias;
    }

    private void DumpManifestResources()
    {
        List<string> names = new();
        bool first = true;
        bool resourcesRead = false;
        ReadOnlySpan<byte> resources = default;
        foreach (ManifestResourceHandle h in _md.ManifestResources)
        {
            if (first)
            {
                // The names of the resource files cannot conflict with the output and the Win32 resource file.
                string outName = _resourceExtractor?.OutputFileName ?? "";

                names.Add(outName);
                int dot = outName.LastIndexOf('.');
                names.Add((dot < 0 ? outName : outName.Substring(0, dot)) + ".res");
                first = false;
            }

            ManifestResource mr = _md.GetManifestResource(h);
            string name = Str(mr.Name);
            StringBuilder sb = new();
            sb.Append($"{Indent}{KEYWORD(".mresource")} ");
            if (_options.ShowTokens)
            {
                sb.Append(TokenComment(Token(h)));
            }

            ManifestResourceAttributes vis = mr.Attributes & ManifestResourceAttributes.VisibilityMask;
            if (vis == ManifestResourceAttributes.Public) sb.Append(KEYWORD("public "));
            if (vis == ManifestResourceAttributes.Private) sb.Append(KEYWORD("private "));
            sb.Append(ProperName(name));

            string fileName = name;
            bool alias = ConvertToLegalFileName(ref fileName);
            string baseName = fileName;
            for (int index = 1; ; index++)
            {
                bool conflict = fileName.Length == 0;
                if (!conflict)
                {
                    foreach (string prev in names)
                    {
                        if (string.Equals(prev, fileName, StringComparison.OrdinalIgnoreCase))
                        {
                            conflict = true;
                            break;
                        }
                    }
                }

                if (!conflict)
                {
                    break;
                }

                fileName = baseName + index.ToString(CultureInfo.InvariantCulture);
                alias = true;
            }

            names.Add(fileName);
            if (alias)
            {
                sb.Append($" {KEYWORD("as")} {ProperName(fileName)}");
            }

            PrintLine(sb);
            PrintLine(Indent + SCOPE());
            PushIndent();
            DumpCustomAttributes(_signatureWriter, h);
            EntityHandle impl = mr.Implementation;
            uint offset = (uint)mr.Offset;
            if (impl.IsNil)
            {
                if (!resourcesRead)
                {
                    DirectoryEntry resDir = _pe.PEHeaders.CorHeader!.ResourcesDirectory;
                    resources = resDir.RelativeVirtualAddress != 0 ? BytesAtRva((uint)resDir.RelativeVirtualAddress) : default;
                    if (resources.IsEmpty)
                    {
                        PrintError("Failed to read import data.");
                    }

                    resources = resources.Slice(0, Math.Min(resDir.Size, resources.Length));

                    resourcesRead = true;
                }

                if (!resources.IsEmpty)
                {
                    DumpResourceFile(resources, offset, name, fileName);
                }
            }
            else
            {
                DumpImplementation(impl, offset);
            }

            PopIndent();
            PrintLine(Indent + UNSCOPE());
        }
    }

    private void DumpResourceFile(ReadOnlySpan<byte> res, uint offset, string name, string fileName)
    {
        if (offset + 4 > res.Length)
        {
            PrintError($"ERROR retrieving/saving embedded managed resource '{name}' at offset 0x{offset:X8}");
            return;
        }

        uint len = ReadUInt32(res, (int)offset);
        PrintLine(COMMENT($"Offset: 0x{offset:X8} Length: 0x{len:X8}", CommentFormat.SingleLine, Indent));
        if (_resourceExtractor is null)
        {
            return;
        }

        try
        {
            int start = (int)offset + 4;
            int count = (int)Math.Min(len, (uint)Math.Max(0, res.Length - start));
            _resourceExtractor.SaveManagedResource(fileName, res.Slice(start, count));
            if (count < len)
            {
                throw new IOException();
            }

            PrintLine(COMMENT($"WARNING: managed resource file {ProperName(fileName)} created", CommentFormat.SingleLine, Indent));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            PrintError($"{Indent}// ERROR: reading managed resource {ProperName(fileName)} at offset 0x{offset:X}");
        }
    }

    private void DumpScope()
    {
        ModuleDefinition mod = _md.GetModuleDefinition();
        string name = Str(mod.Name);
        if (name.Length == 0)
        {
            return;
        }

        PrintLine($"{Indent}{KEYWORD(".module")} {ProperName(name)}");
        Guid mvid = _md.GetGuid(mod.Mvid);
        // "B" rather than "{{{mvid:D}}}", which .NET Framework's string.Format parses as the invalid format "D}".
        PrintLine(COMMENT($"{Indent}// MVID: {mvid:B}"));
        DumpCustomAttributes(_signatureWriter, EntityHandle.ModuleDefinition);
        DumpPermissions(_signatureWriter, EntityHandle.ModuleDefinition);
    }
}
