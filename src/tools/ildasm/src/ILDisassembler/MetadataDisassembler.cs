// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Where the output of a <see cref="MetadataDisassembler"/> goes. Those of the same phase run in the order they are given.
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
/// An operation over the whole image, such as the headers or statistics, whose output goes at a fixed place in the
/// disassembly. Those given in <see cref="Options.MetadataDisassemblers"/> run in their order within each place.
/// </summary>
public abstract class MetadataDisassembler
{
    private protected MetadataDisassembler()
    {
    }

    internal abstract DisassemblyPhase Phase { get; }

    internal abstract void Disassemble(Dasm dasm);
}
