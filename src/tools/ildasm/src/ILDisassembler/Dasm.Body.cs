// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Internal.TypeSystem;
using static ILDisassembler.MetadataHelpers;

namespace ILDisassembler;

/// <summary>
/// Method body decoding: the header, the code and the EH clauses.
/// </summary>
internal sealed partial class Dasm
{
    /// <summary>A method body as decoded by <see cref="MethodBodyBlock"/>.</summary>
    private sealed class MethodBody
    {
        public bool InitLocals;
        public int MaxStack;
        public uint CodeSize => (uint)Code.Length;

        public StandaloneSignatureHandle LocalSignature;
        public ImmutableArray<byte> Code = [];
        public ImmutableArray<EHClause> EH = [];
    }

    /// <summary>The method body at <paramref name="rva"/>; null if the RVA is outside the image.</summary>
    /// <exception cref="BadImageFormatException">The method body is malformed.</exception>
    private MethodBody? DecodeMethodBody(uint rva)
    {
        ReadOnlySpan<byte> data = BytesAtRva(rva);
        if (data.Length == 0)
        {
            return null;
        }

        MethodBodyBlock block = _pe.GetMethodBody((int)rva);
        ImmutableArray<byte> code = block.GetILContent();
        MethodBody m = new()
        {
            InitLocals = block.LocalVariablesInitialized,
            MaxStack = block.MaxStack,
            LocalSignature = block.LocalSignature,
            Code = code,
        };

        if (!block.ExceptionRegions.IsEmpty)
        {
            // For /BYTES: the EH section follows the code (of a fat method) 4-byte aligned and ends the body; after
            // its header, the clauses all have the same size (small or fat format).
            int ehSection = (FatMethodHeaderSize + code.Length).AlignUp(SectionAlignment);
            int clauseSize = (block.Size - ehSection - SectionHeaderSize) / block.ExceptionRegions.Length;
            int clause = ehSection + SectionHeaderSize;
            ImmutableArray<EHClause>.Builder eh = ImmutableArray.CreateBuilder<EHClause>(block.ExceptionRegions.Length);
            foreach (ExceptionRegion e in block.ExceptionRegions)
            {
                eh.Add(new EHClause
                {
                    Kind = e.Kind,
                    TryOffset = (uint)e.TryOffset,
                    TryLength = (uint)e.TryLength,
                    HandlerOffset = (uint)e.HandlerOffset,
                    HandlerLength = (uint)e.HandlerLength,
                    ClassTokenOrFilterOffset = e.Kind switch
                    {
                        ExceptionRegionKind.Catch => (uint)MetadataTokens.GetToken(e.CatchType),
                        ExceptionRegionKind.Filter => (uint)e.FilterOffset,
                        _ => 0,
                    },
                    Bytes = _options.ShowBytes ? data.Slice(clause, clauseSize).ToArray() : null,
                });
                clause += clauseSize;
            }

            m.EH = eh.MoveToImmutable();
        }

        return m;
    }

    // The method header and EH section formats (ECMA-335 II.25.4), which SRM does not expose.
    internal const byte MethodHeaderFormatMask = 0x03;
    internal const byte TinyFormat = 0x02;
    internal const byte FatFormat = 0x03;
    internal const byte FatFormatMoreSects = 0x08;
    private const int FatMethodHeaderSize = 12;
    internal const byte SectionFatFormat = 0x40;
    internal const byte SectionMoreSects = 0x80;
    internal const int SectionAlignment = 4;
    private const int SectionHeaderSize = 4;

    /// <summary>
    /// The data size of an extra section of a method body: 3 bytes after the kind byte in the fat format, 1 byte in the
    /// small format.
    /// </summary>
    internal static int SectionDataSize(ReadOnlySpan<byte> section)
        => (section[0] & SectionFatFormat) != 0 ? (int)(ReadUInt32(section, 0) >> 8) : section[1];
}
