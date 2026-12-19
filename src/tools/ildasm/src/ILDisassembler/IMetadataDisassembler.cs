// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Where the output of an <see cref="IMetadataDisassembler"/> goes. Those of the same phase run in the order they are given.
/// </summary>
internal enum DisassemblyPhase
{
    /// <summary>
    /// In the comment block at the start, in place of the vtable fixup summary. This also runs for an image without a
    /// CLR header, which cannot be disassembled otherwise.
    /// </summary>
    Headers,

    /// <summary>In the comment block at the start, after the headers.</summary>
    Summary,

    /// <summary>Before the manifest, unless there is no IL to show or only one item is disassembled.</summary>
    BeforeManifest,

    /// <summary>At the end of the output.</summary>
    End,
}

/// <summary>
/// An operation over the whole image whose output goes at a fixed place in the disassembly.
/// </summary>
internal interface IMetadataDisassembler
{
    DisassemblyPhase Phase { get; }

    void Disassemble(Dasm dasm);
}
