// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;

namespace ILDisassembler;

/// <summary>
/// The IL disassembler. Its output can be reassembled by ilasm with the same result.
/// </summary>
internal sealed partial class Dasm
{
    private enum DumpMode
    {
        All,
        Class,
        ClassMethod,
        ClassMethodSig,
    }

    private sealed class MethodImplRecord
    {
        public TypeDefinitionHandle Class;
        public EntityHandle Body;
        public EntityHandle Decl;
        public EntityHandle BodyParent;
    }

    private readonly PEReader _pe;

    /// <summary>The image was made from an object file: its PE headers are not the input's.</summary>
    private readonly bool _objectFile;
    private readonly MetadataReader _md;
    private readonly Options _options;
    private readonly TextWriter _out;
    private readonly TextWriter _error;
    private readonly string _inputFileName;
    private readonly string _newLine;
    private readonly string _lineTerminator;
    private readonly IOutputFormatter _formatter;
    private readonly ICustomAttributeDisassembler _customAttributeDisassembler;
    private readonly IPermissionSetDisassembler _permissionSetDisassembler;
    private readonly IReadOnlyList<IMetadataDisassembler> _metadataDisassemblers;
    private readonly ResourceExtractor? _resourceExtractor;

    /// <summary>The signature writer outside of classes: !n and !!n stay numbered.</summary>
    private readonly SignatureWriter _signatureWriter;

    private readonly bool _limitedVisibility;
    private readonly bool _hidePub;
    private readonly bool _hidePriv;
    private readonly bool _hideFam;
    private readonly bool _hideAsm;
    private readonly bool _hideFAA;
    private readonly bool _hideFOA;
    private readonly bool _hidePrivScope;

    private readonly DumpMode _mode;
    private readonly string _classToDumpName = "";
    private readonly string _methodToDump = "";
    private readonly string _sigToDump = "";
    private TypeDefinitionHandle _classToDump;
    private EntityHandle _entryPoint;

    /// <summary>The classes (all but the global &lt;Module&gt; type).</summary>
    private readonly List<TypeDefinitionHandle> _classList = new();

    /// <summary>The enclosing classes of <see cref="_classList"/> (nil for top level ones).</summary>
    private readonly List<TypeDefinitionHandle> _classEnclosing = new();
    private readonly List<MethodImplRecord> _methodImpls = new();
    private readonly HashSet<EntityHandle> _dups = new();
    private readonly HashSet<CustomAttributeHandle> _caDumped = new();
    private string?[] _asmRefNames = Array.Empty<string?>();

    /// <param name="pe">The image; null only for <see cref="DumpArchive"/>.</param>
    public Dasm(PEReader? pe, Options options, TextWriter output, TextWriter error, bool objectFile = false)
    {
        _pe = pe!;
        _objectFile = objectFile;
        // A PE file without metadata is only accepted for /HEADERS; DumpFile stops after the headers without using metadata.
        if (pe is null)
        {
            _md = null!;
        }
        else if (options.R2RNativeMetadata)
        {
            _md = GetR2RManifestReader(pe);
        }
        else if (pe.HasMetadata)
        {
            _md = pe.GetMetadataReader(MetadataReaderOptions.None);
        }
        else
        {
            _md = null!;
        }

        _options = options;
        _out = output;
        _error = error;
        _inputFileName = options.InputFileName ?? "<stream>";
        _newLine = options.NewLine;
        _formatter = options.Formatter;
        _lineTerminator = _formatter.LineTerminator(_newLine);
        _customAttributeDisassembler = options.CustomAttributeDisassembler;
        _permissionSetDisassembler = options.PermissionSetDisassembler;
        _metadataDisassemblers = options.MetadataDisassemblers;
        // Resource files are saved by the extractor as the manifest lists them.
        foreach (IMetadataDisassembler d in _metadataDisassemblers)
        {
            _resourceExtractor ??= d as ResourceExtractor;
        }

        string? vis = options.Visibility;
        if (options.PublicOnly || !string.IsNullOrEmpty(vis))
        {
            _hidePub = true;
            _hidePriv = true;
            _hideFam = true;
            _hideAsm = true;
            _hideFAA = true;
            _hideFOA = true;
            _hidePrivScope = true;
            if (options.PublicOnly)
            {
                _hidePub = false;
            }

            if (!string.IsNullOrEmpty(vis))
            {
                foreach (string part in vis.Split('+'))
                {
                    switch (part.Trim('"').ToLowerInvariant())
                    {
                        case "pub": _hidePub = false; break;
                        case "pri": _hidePriv = false; break;
                        case "fam": _hideFam = false; break;
                        case "asm": _hideAsm = false; break;
                        case "faa": _hideFAA = false; break;
                        case "foa": _hideFOA = false; break;
                        case "psc": _hidePrivScope = false; break;
                    }
                }
            }

            _limitedVisibility = _hidePub || _hidePriv || _hideFam || _hideAsm || _hideFAA || _hideFOA || _hidePrivScope;
        }

        if (!string.IsNullOrEmpty(options.Item))
        {
            string item = options.Item;
            int p = item.IndexOf(':');
            if (p < 0)
            {
                _mode = DumpMode.Class;
                _classToDumpName = item;
            }
            else
            {
                if (p + 1 >= item.Length || item[p + 1] != ':')
                {
                    throw new ArgumentException($"Invalid item specification: {item}");
                }

                _classToDumpName = item.Substring(0, p);
                string rest = item.Substring(p + 2);
                int q = rest.IndexOf('(');
                if (q < 0)
                {
                    _mode = DumpMode.ClassMethod;
                    _methodToDump = rest;
                }
                else
                {
                    _mode = DumpMode.ClassMethodSig;
                    _methodToDump = rest.Substring(0, q);
                    _sigToDump = rest.Substring(q + 1);
                }
            }
        }

        _signatureWriter = new SignatureWriter(this);
    }

    private bool ShowCustomAttributes => !_options.NoCustomAttributes;

    /// <summary>The signature writer outside of classes: !n and !!n stay numbered.</summary>
    internal SignatureWriter Signatures => _signatureWriter;

    internal Options Options => _options;

    internal PEReader PE => _pe;

    internal MetadataReader Metadata => _md;

    /// <summary>The classes, all but the global &lt;Module&gt; type, for /TYPELIST and /CLASSLIST.</summary>
    internal IReadOnlyList<TypeDefinitionHandle> Classes => _classList;

    /// <summary>Runs the metadata disassemblers of a phase; false if there are none.</summary>
    private bool RunMetadataDisassemblers(DisassemblyPhase phase)
    {
        bool any = false;
        foreach (IMetadataDisassembler d in _metadataDisassemblers)
        {
            if (d.Phase == phase)
            {
                d.Disassemble(this);
                any = true;
            }
        }

        return any;
    }

    private void DumpMscorlib()
    {
        if (FindTypeDefByName("System", "Object", out TypeDefinitionHandle obj))
        {
            TypeDefinition td = _md.GetTypeDefinition(obj);
            bool isClass = (td.Attributes & TypeAttributes.ClassSemanticsMask) == TypeAttributes.Class;
            if (isClass && !IsValid(td.BaseType))
            {
                PrintLine("");
                PrintLine($"{Indent}{KEYWORD(".mscorlib")} ");
                PrintLine("");
            }
        }
    }

    public bool DumpFile()
    {
        try
        {
            return DumpFileCore();
        }
        finally
        {
            _pdbProvider?.Dispose();
            _pdbProvider = null;
            _pdb = null;
        }
    }

    private bool DumpFileCore()
    {
        _out.Write(_formatter.Prolog(_inputFileName, _newLine));
        DumpPreamble();

        CorHeader? cor = _pe.PEHeaders.CorHeader;
        if (cor is null)
        {
            PrintError($"error : '{_inputFileName}' has no valid CLR header and cannot be disassembled");
            RunMetadataDisassemblers(DisassemblyPhase.Headers);
            return false;
        }

        if (cor.MajorRuntimeVersion == 1 || cor.MajorRuntimeVersion > 2)
        {
            PrintError($"CORHeader->MajorRuntimeVersion = {cor.MajorRuntimeVersion}");
            PrintError("error : Bad CLR header, or the version of the file format is not supported");
            return false;
        }

        _entryPoint = TryGetHandle(cor.EntryPointTokenOrRelativeVirtualAddress, out EntityHandle entryPoint) ? entryPoint : default;
        OpenPdb();

        EnumClasses();

        // The headers, statistics and metadata info go inside a "multiline comment" block (empty in plain text).
        PrintLine(CommentPrefix);
        if (_objectFile || !RunMetadataDisassemblers(DisassemblyPhase.Headers))
        {
            DumpVTables();
        }

        RunMetadataDisassemblers(DisassemblyPhase.Summary);
        PrintLine(CommentPostfix);

        if (!_options.NoIL)
        {
            if (!_classToDump.IsNil)
            {
                DumpClass(TopEncloser(_classToDump), ClassParts.All);
                PrintLine(COMMENT("*********** DISASSEMBLY COMPLETE ***********************", CommentFormat.SingleLine));
                return FinishFile();
            }

            DumpMscorlib();
            RunMetadataDisassemblers(DisassemblyPhase.BeforeManifest);

            DumpManifest();
            PrintLine("");

            if (_options.ForwardDeclarations && _classList.Count != 0)
            {
                PrintLine(COMMENT("//"));
                PrintLine(COMMENT("============== CLASS STRUCTURE DECLARATION ==================", CommentFormat.SingleLine));
                PrintLine(COMMENT("//"));
                for (int i = 0; i < _classList.Count; i++)
                {
                    if (_classEnclosing[i].IsNil)
                    {
                        DumpClass(_classList[i], ClassParts.NestedClasses);
                    }
                }

                PrintLine("");
                PrintLine(COMMENT(SeparatorLine, CommentFormat.SingleLine));
                PrintLine("");
            }

            DumpGlobalFields();
            DumpGlobalMethods();

            if (_classList.Count != 0)
            {
                PrintLine("");
                PrintLine(COMMENT("=============== CLASS MEMBERS DECLARATION ===================", CommentFormat.SingleLine));
                if (_options.ForwardDeclarations)
                {
                    PrintLine(COMMENT("//   note that class flags, 'extends' and 'implements' clauses"));
                    PrintLine(COMMENT("//          are provided here for information only"));
                }

                PrintLine("");
                for (int i = 0; i < _classList.Count; i++)
                {
                    if (_classEnclosing[i].IsNil)
                    {
                        DumpClass(_classList[i], ClassParts.All);
                    }
                }

                PrintLine("");
                PrintLine(COMMENT(SeparatorLine, CommentFormat.SingleLine));
                PrintLine("");
            }

            if (ShowCustomAttributes)
            {
                foreach (CustomAttributeHandle h in _md.CustomAttributes)
                {
                    if (!_caDumped.Contains(h))
                    {
                        DumpCustomAttribute(_signatureWriter, h, withOwner: true);
                    }
                }
            }

            DumpDataSections();
            PrintLine(COMMENT("*********** DISASSEMBLY COMPLETE ***********************", CommentFormat.SingleLine));
        }

        return FinishFile();
    }

    /// <summary>The line that ends the sections of the output.</summary>
    private const string SeparatorLine = "=============================================================";

    /// <summary>
    /// The metadata of the object files of a library (.lib) or, with <see cref="Options.ObjectFileName"/>, of one of them,
    /// whatever the other options.
    /// </summary>
    public bool DumpArchive(IReadOnlyList<(string Name, byte[]? Image)> members)
    {
        _out.Write(_formatter.Prolog(_inputFileName, _newLine));
        DumpPreamble();

        MetaInfoDisassembler? metaInfo = null;
        foreach (IMetadataDisassembler d in _metadataDisassemblers)
        {
            metaInfo ??= d as MetaInfoDisassembler;
        }

        metaInfo ??= new MetaInfoDisassembler([]);
        PrintLine("// ////////////////////////////////////////////////////////////////");
        PrintLine("// ");
        PrintLine($"// File {Path.GetFileName(_inputFileName)}: ");
        PrintLine("// ");
        string? only = _options.ObjectFileName;
        foreach ((string name, byte[]? image) in members)
        {
            // The name in the library may be a path.
            if (only is not null && !name.Equals(only, StringComparison.OrdinalIgnoreCase) &&
                !Path.GetFileName(name.Replace('\\', '/')).Equals(only, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (image is null)
            {
                PrintLine($"// MetaData not found for object file {name}!");
                PrintLine("// ");
                continue;
            }

            PrintLine($"// MetaData for object file {name}:");
            using PEReader pe = new(ImmutableCollectionsMarshal.AsImmutableArray(image));
            metaInfo.DisplayMetadata(new Dasm(pe, _options, _out, _error, objectFile: true));
        }

        _out.Write(_formatter.Epilog(_newLine));
        return true;
    }

    private bool FinishFile()
    {
        RunMetadataDisassemblers(DisassemblyPhase.End);
        _out.Write(_formatter.Epilog(_newLine));
        return true;
    }

    private void DumpPreamble()
    {
        PrintLine("");
        if (_formatter.TitlePrefix.Length != 0)
        {
            PrintLine(_formatter.TitlePrefix);
        }

        PrintLine(COMMENT($"//  .NET IL Disassembler.  Version {ProductVersion}"));
        if (_formatter.TitlePostfix.Length != 0)
        {
            PrintLine(_formatter.TitlePostfix);
        }

        PrintLine("");
        if (_limitedVisibility || !ShowCustomAttributes || _options.NoIL || _mode != DumpMode.All)
        {
            PrintLine("");
            PrintLine(COMMENT("warning : THIS IS A PARTIAL DISASSEMBLY, NOT SUITABLE FOR RE-ASSEMBLING", CommentFormat.SingleLine));
            PrintLine("");
        }

        if (_limitedVisibility)
        {
            StringBuilder builder = new("Only shown items having accessibility:");
            if (!_hidePub) builder.Append(" Public");
            if (!_hidePriv) builder.Append(" Private");
            if (!_hideFam) builder.Append(" Family");
            if (!_hideAsm) builder.Append(" Assembly");
            if (!_hideFAA) builder.Append(" FamilyANDAssembly");
            if (!_hidePrivScope) builder.Append(" PrivateScope");
            PrintLine(COMMENT(builder.ToString(), CommentFormat.SingleLine));
        }
    }

    internal static string ProductVersion
    {
        get
        {
            // The SDK always generates the attribute.
            string v = typeof(Dasm).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
            int plus = v.IndexOf('+');
            return plus >= 0 ? v.Substring(0, plus) : v;
        }
    }
}
