// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Options for controlling IL disassembly output.
/// </summary>
public sealed class Options
{
    /// <summary>
    /// Show actual bytes (in hex) as instruction comments.
    /// </summary>
    public bool ShowBytes { get; set; }

    /// <summary>
    /// Show the PE and CLR headers in a comment block at the start (/HEADERS).
    /// </summary>
    public bool ShowHeaders { get; set; }

    /// <summary>
    /// Show the image statistics in a comment block at the start (/STATS).
    /// </summary>
    public bool ShowStatistics { get; set; }

    /// <summary>
    /// Show the list of classes defined in the module in a comment block at the start (/CLASSLIST).
    /// </summary>
    public bool ShowClassList { get; set; }

    /// <summary>
    /// Show exception handling clauses in raw form.
    /// </summary>
    public bool RawExceptionHandling { get; set; }

    /// <summary>
    /// Show metadata tokens of classes and members.
    /// </summary>
    public bool ShowTokens { get; set; }

    /// <summary>
    /// Include references to original source lines (.line directives) from the portable PDB, when one is found:
    /// embedded, at the path in the debug directory, or next to the input file.
    /// </summary>
    public bool ShowLineNumbers { get; set; }

    /// <summary>
    /// Only disassemble the items with one of these accessibilities; all items when null.
    /// </summary>
    public MemberVisibility? Visibility { get; set; }

    /// <summary>
    /// Include all names in single quotes.
    /// </summary>
    public bool QuoteAllNames { get; set; }

    /// <summary>
    /// Suppress output of custom attributes.
    /// </summary>
    public bool NoCustomAttributes { get; set; }

    /// <summary>
    /// Output the metadata from the R2R Native manifest.
    /// </summary>
    public bool R2RNativeMetadata { get; set; }

    /// <summary>
    /// Suppress IL assembler code output.
    /// </summary>
    public bool NoIL { get; set; }

    /// <summary>
    /// Use forward class declaration.
    /// </summary>
    public bool ForwardDeclarations { get; set; }

    /// <summary>
    /// Disassemble the specified item only.
    /// </summary>
    public ItemFilter? Item { get; set; }

    /// <summary>
    /// The name of the input file, shown in the output and in messages. A portable PDB for <see cref="ShowLineNumbers"/>
    /// is looked for only when it is set.
    /// </summary>
    public string? InputFileName { get; set; }

    /// <summary>
    /// The object file of a library (.lib) whose metadata is shown, by its name in the library or its file name; all of
    /// them when null.
    /// </summary>
    public string? ObjectFileName { get; set; }

    /// <summary>
    /// Opens a portable PDB file by path, or returns null if there is none. Without it, only an embedded PDB is used.
    /// </summary>
    public Func<string, Stream?>? PdbFileStreamProvider { get; set; }

    /// <summary>
    /// The path of the file the caller writes the disassembly to (/OUT). When set, the resources embedded in the image
    /// are saved as files next to it: the managed resources as the manifest names them, and the Win32 resources as a
    /// .res file named after it.
    /// </summary>
    public string? OutputFilePath { get; set; }

    /// <summary>
    /// Also write the error messages into the output (in addition to the error writer).
    /// </summary>
    public bool WriteErrorsToOutput { get; set; }

    /// <summary>
    /// What ends the lines of the output.
    /// </summary>
    public string NewLine { get; set; } = "\n";

    /// <summary>The format of the output.</summary>
    internal IOutputFormatter Formatter { get; set; } = PlainTextFormatter.Instance;

    /// <summary>How custom attribute blobs and permission set blobs are shown.</summary>
    internal ICustomAttributeDisassembler CustomAttributeDisassembler { get; set; } = ByteArrayCustomAttributeDisassembler.Instance;

    internal IPermissionSetDisassembler PermissionSetDisassembler { get; set; } = VerbalCustomAttributeDisassembler.Instance;

    /// <summary>
    /// Operations over the whole image, such as the headers or statistics, that add to the disassembly.
    /// </summary>
    internal IReadOnlyList<IMetadataDisassembler> MetadataDisassemblers { get; set; } = [];
}

/// <summary>The accessibilities of the items to disassemble (/VISIBILITY, /PUBONLY).</summary>
[Flags]
public enum MemberVisibility
{
    None = 0,
    Public = 1,
    Private = 2,
    Family = 4,
    Assembly = 8,
    FamilyAndAssembly = 16,
    FamilyOrAssembly = 32,
    PrivateScope = 64,
}

/// <summary>The item to disassemble (/ITEM): a class, a method of it, or the method with this signature.</summary>
/// <param name="ClassName">The full name of the class.</param>
/// <param name="MethodName">The name of the method; the whole class when null.</param>
/// <param name="Signature">The signature of the method, after its opening parenthesis; any when null.</param>
public sealed record ItemFilter(string ClassName, string? MethodName = null, string? Signature = null);
