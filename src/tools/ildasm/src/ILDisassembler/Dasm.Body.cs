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
    /// <summary>
    /// A method body as decoded by <see cref="MethodBodyBlock"/>, or by <see cref="DecodeMalformedMethodBody"/> for one
    /// it rejects.
    /// </summary>
    private sealed class MethodBody
    {
        public bool InitLocals;
        public int MaxStack;

        /// <summary>The code size from the header; <see cref="Code"/> is shorter when the image ends before the code does.</summary>
        public uint CodeSize;

        /// <summary>
        /// The local signature token from the header. When it is a valid token, it points to a StandAloneSig row.
        /// </summary>
        public int LocalVariablesSignatureToken;
        public ImmutableArray<byte> Code = [];
        public ImmutableArray<EHClause> EH = [];
    }

    private MethodBody? DecodeMethodBody(uint rva)
    {
        ReadOnlySpan<byte> data = BytesAtRva(rva);
        if (data.Length == 0)
        {
            return null;
        }

        MethodBodyBlock block;
        try
        {
            block = _pe.GetMethodBody((int)rva);
        }
        catch (BadImageFormatException)
        {
            return DecodeMalformedMethodBody(data);
        }

        ImmutableArray<byte> code = block.GetILContent();
        MethodBody m = new()
        {
            InitLocals = block.LocalVariablesInitialized,
            MaxStack = block.MaxStack,
            CodeSize = (uint)code.Length,
            LocalVariablesSignatureToken = Token(block.LocalSignature),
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
    private const byte FatFormatInitLocals = 0x10;
    private const int FatMethodHeaderSize = 12;
    private const int TinyFormatMaxStack = 8;
    private const byte SectionEHTable = 0x01;
    private const byte SectionKindMask = 0x3F;
    internal const byte SectionFatFormat = 0x40;
    internal const byte SectionMoreSects = 0x80;
    internal const int SectionAlignment = 4;
    private const int SectionHeaderSize = 4;
    private const int SmallClauseSize = 12;
    private const int FatClauseSize = 24;

    /// <summary>
    /// The data size of an extra section of a method body: 3 bytes after the kind byte in the fat format, 1 byte in the
    /// small format.
    /// </summary>
    internal static int SectionDataSize(ReadOnlySpan<byte> section)
        => (section[0] & SectionFatFormat) != 0 ? (int)(ReadUInt32(section, 0) >> 8) : section[1];

    /// <summary>
    /// Basic method body decoder for the bodies MethodBodyBlock rejects (code past the end of the section, an invalid local
    /// signature token, a header size other than 3 dwords, a first extra section that is not an EH table...), which are
    /// disassembled as far as possible.
    /// </summary>
    private static MethodBody? DecodeMalformedMethodBody(ReadOnlySpan<byte> data)
    {
        MethodBody m = new();
        int p;
        bool moreSects = false;
        byte b0 = data[0];
        if ((b0 & MethodHeaderFormatMask) == TinyFormat)
        {
            m.CodeSize = (uint)(b0 >> 2);
            m.MaxStack = TinyFormatMaxStack;
            p = 1;
        }
        else if ((b0 & MethodHeaderFormatMask) == FatFormat)
        {
            // Flags (12 bits), header size in dwords (4 bits), MaxStack (2), CodeSize (4), LocalVarSigTok (4)
            moreSects = (b0 & FatFormatMoreSects) != 0;
            m.InitLocals = (b0 & FatFormatInitLocals) != 0;
            p = (data[1] >> 4) * 4;
            m.MaxStack = ReadUInt16(data, 2);
            m.CodeSize = ReadUInt32(data, 4);
            m.LocalVariablesSignatureToken = (int)ReadUInt32(data, 8);
        }
        else
        {
            return null;
        }

        int codeLen = (int)Math.Min(m.CodeSize, (uint)Math.Max(0, data.Length - p));
        m.Code = ImmutableArray.Create(data.Slice(p, codeLen));

        if (moreSects)
        {
            // More sections follow the code, 4-byte aligned. Only the first EH section is used.
            int sect = (int)Math.Min(p + m.CodeSize, int.MaxValue - 8);
            while (true)
            {
                sect = sect.AlignUp(SectionAlignment);
                if (sect >= data.Length)
                {
                    break;
                }

                byte kind = data[sect];
                bool fat = (kind & SectionFatFormat) != 0;
                bool more = (kind & SectionMoreSects) != 0;
                int dataSize = SectionDataSize(data.Slice(sect));
                if ((kind & SectionKindMask) == SectionEHTable)
                {
                    int clauseSize = fat ? FatClauseSize : SmallClauseSize;
                    int count = (dataSize - SectionHeaderSize) / clauseSize;
                    ImmutableArray<EHClause>.Builder eh = ImmutableArray.CreateBuilder<EHClause>(Math.Max(count, 0));
                    int c = sect + SectionHeaderSize;
                    for (int i = 0; i < count; i++)
                    {
                        ReadOnlySpan<byte> clause = data.Slice(c, clauseSize);
                        EHClause e = new() { Bytes = clause.ToArray() };
                        if (fat)
                        {
                            // Flags (4), TryOffset (4), TryLength (4), HandlerOffset (4), HandlerLength (4), ClassToken or FilterOffset (4)
                            e.Kind = (ExceptionRegionKind)ReadUInt32(clause, 0);
                            e.TryOffset = ReadUInt32(clause, 4);
                            e.TryLength = ReadUInt32(clause, 8);
                            e.HandlerOffset = ReadUInt32(clause, 12);
                            e.HandlerLength = ReadUInt32(clause, 16);
                            e.ClassTokenOrFilterOffset = ReadUInt32(clause, 20);
                        }
                        else
                        {
                            // Flags (2), TryOffset (2), TryLength (1), HandlerOffset (2), HandlerLength (1), ClassToken or FilterOffset (4)
                            e.Kind = (ExceptionRegionKind)ReadUInt16(clause, 0);
                            e.TryOffset = ReadUInt16(clause, 2);
                            e.TryLength = clause[4];
                            e.HandlerOffset = ReadUInt16(clause, 5);
                            e.HandlerLength = clause[7];
                            e.ClassTokenOrFilterOffset = ReadUInt32(clause, 8);
                        }

                        eh.Add(e);
                        c += clauseSize;
                    }

                    m.EH = eh.ToImmutable();
                    break;
                }

                if (!more)
                {
                    break;
                }

                sect += dataSize;
            }
        }

        return m;
    }
}
