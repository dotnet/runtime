// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using Internal.TypeSystem;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// A COFF object file of a mixed-mode (C++/CLI) compilation. Its metadata is in the .cormeta section, with zero RVAs:
/// the method bodies and the field data are in the sections of the "CLR token" symbols of their MethodDef and Field
/// tokens, and the tokens in the IL are filled in by TOKEN relocations. The object file is converted to a PE image
/// with these RVAs set, which the disassembler reads like any other.
/// </summary>
internal static class ObjectFile
{
    private const int FileHeaderSize = 20;
    private const int BigObjHeaderSize = 56;
    private const int SectionHeaderSize = 40;
    private const int RelocationSize = 10;
    private const int CorHeaderSize = 72;
    private const byte ClrTokenStorageClass = 0x6B; // IMAGE_SYM_CLASS_CLR_TOKEN
    private const uint ContainsCode = 0x20; // IMAGE_SCN_CNT_CODE
    private const uint UninitializedData = 0x80; // IMAGE_SCN_CNT_UNINITIALIZED_DATA
    private const uint RelocationsOverflow = 0x01000000; // IMAGE_SCN_LNK_NRELOC_OVFL

    // The class ID of an object file compiled with /bigobj (ANON_OBJECT_HEADER_BIGOBJ).
    private static ReadOnlySpan<byte> BigObjClassId => [0xC7, 0xA1, 0xBA, 0xD1, 0xEE, 0xBA, 0xA9, 0x4B, 0xAF, 0x20, 0xFA, 0xF6, 0x6A, 0xA4, 0xDC, 0xB8];

    private readonly record struct ObjSection(string Name, int RawOffset, int RawSize, int RelocOffset, int RelocCount, uint Characteristics);

    /// <summary>
    /// The PE image of an object file with a .cormeta section; false when <paramref name="file"/> is not one, or is
    /// malformed.
    /// </summary>
    /// <param name="setRvas">Whether to set the RVAs of the method bodies and field data in the metadata.</param>
    public static bool TryCreateImage(byte[] file, out byte[]? image, bool setRvas = true)
    {
        image = null;
        try
        {
            return TryCreateImageCore(file, out image, setRvas);
        }
        catch (Exception e) when (e is BadImageFormatException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// The object files (the members named *.obj) of a library (.lib): their name, and their PE image or null when they
    /// have no .cormeta section. False when <paramref name="file"/> is not a library.
    /// </summary>
    public static bool TryReadArchive(byte[] file, out List<(string Name, byte[]? Image)> members)
    {
        const int MemberHeaderSize = 60;
        members = new();
        ReadOnlySpan<byte> f = file;
        if (!f.StartsWith("!<arch>\n"u8))
        {
            return false;
        }

        ReadOnlySpan<byte> longNames = default;
        int pos = 8;
        while (pos + MemberHeaderSize <= f.Length)
        {
            ReadOnlySpan<byte> header = f.Slice(pos, MemberHeaderSize);
            if (!int.TryParse(header.Slice(48, 10), NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out int size) ||
                size < 0 || size > f.Length - pos - MemberHeaderSize)
            {
                break;
            }

            ReadOnlySpan<byte> data = f.Slice(pos + MemberHeaderSize, size);
            ReadOnlySpan<byte> name = header.Slice(0, 16).TrimEnd((byte)' ');
            if (name.SequenceEqual("//"u8))
            {
                longNames = data;
            }
            else if (name.Length > 1 && name[0] == '/' && int.TryParse(name.Slice(1), NumberStyles.None, CultureInfo.InvariantCulture, out int offset))
            {
                // An offset in the long names: the name ends with a NUL (or "/\n" in GNU archives).
                if (offset < longNames.Length)
                {
                    ReadOnlySpan<byte> longName = longNames.Slice(offset);
                    int end = longName.IndexOfAny((byte)0, (byte)'\n');
                    longName = end < 0 ? longName : longName.Slice(0, end);
                    AddMember(members, Encoding.UTF8.GetString(longName.EndsWith("/"u8) ? longName[..^1] : longName), data);
                }
            }
            else if (name.Length > 1 && name[0] != '/' && name.EndsWith("/"u8))
            {
                // The linker members ("/" and the others starting with '/') have no metadata.
                AddMember(members, Encoding.UTF8.GetString(name[..^1]), data);
            }

            pos += MemberHeaderSize + size + (size & 1);
        }

        return true;

        static void AddMember(List<(string Name, byte[]? Image)> members, string name, ReadOnlySpan<byte> data)
        {
            if (name.EndsWith(".obj", StringComparison.OrdinalIgnoreCase))
            {
                // The metadata is shown as it is in the object file, with its zero RVAs.
                members.Add((name, TryCreateImage(data.ToArray(), out byte[]? image, setRvas: false) ? image : null));
            }
        }
    }

    private static bool TryCreateImageCore(byte[] file, out byte[]? image, bool setRvas)
    {
        image = null;
        ReadOnlySpan<byte> f = file;
        if (f.Length < FileHeaderSize)
        {
            return false;
        }

        Machine machine;
        int sectionCount, sectionTable, symbolTable, symbolCount, symbolSize;
        if (U16(f, 0) == 0 && U16(f, 2) == 0xFFFF)
        {
            if (f.Length < BigObjHeaderSize || U16(f, 4) < 2 || !f.Slice(12, 16).SequenceEqual(BigObjClassId))
            {
                return false;
            }

            machine = (Machine)U16(f, 6);
            sectionCount = (int)U32(f, 44);
            symbolTable = (int)U32(f, 48);
            symbolCount = (int)U32(f, 52);
            sectionTable = BigObjHeaderSize;
            symbolSize = 20;
        }
        else
        {
            // An object file has no optional header.
            machine = (Machine)U16(f, 0);
            if (U16(f, 16) != 0)
            {
                return false;
            }

            sectionCount = U16(f, 2);
            symbolTable = (int)U32(f, 8);
            symbolCount = (int)U32(f, 12);
            sectionTable = FileHeaderSize;
            symbolSize = 18;
        }

        if (machine == Machine.Unknown || !Enum.IsDefined(machine) || sectionCount < 0 || symbolCount < 0)
        {
            return false;
        }

        var sections = new ObjSection[sectionCount];
        int cormeta = -1;
        for (int i = 0; i < sectionCount; i++)
        {
            ReadOnlySpan<byte> sh = Slice(f, sectionTable + i * SectionHeaderSize, SectionHeaderSize);
            ReadOnlySpan<byte> name = sh.Slice(0, 8);
            int nul = name.IndexOf((byte)0);
            uint characteristics = U32(sh, 36);
            int relocOffset = (int)U32(sh, 24);
            int relocCount = U16(sh, 32);
            if ((characteristics & RelocationsOverflow) != 0 && relocCount == 0xFFFF)
            {
                // The count is in the first relocation, which counts itself.
                relocCount = (int)U32(f, relocOffset) - 1;
                relocOffset += RelocationSize;
            }

            sections[i] = new ObjSection(Encoding.ASCII.GetString(nul < 0 ? name : name.Slice(0, nul)),
                (int)U32(sh, 20), (int)U32(sh, 16), relocOffset, relocCount, characteristics);
            if (cormeta < 0 && sections[i].Name == ".cormeta")
            {
                cormeta = i;
            }
        }

        if (cormeta < 0)
        {
            return false;
        }

        // The CLR token symbols: their token (in the name, as 8 hex digits) and, for the methods and fields defined
        // here, where their body or data is (the 1-based section number and the offset in it).
        Dictionary<int, uint> tokenOfSymbol = new();
        Dictionary<uint, (int Section, uint Offset)> definitions = new();
        for (int i = 0; i < symbolCount; i++)
        {
            ReadOnlySpan<byte> sym = Slice(f, symbolTable + i * symbolSize, symbolSize);
            int section = symbolSize == 20 ? (int)U32(sym, 12) : (short)U16(sym, 12);
            if (sym[symbolSize - 2] == ClrTokenStorageClass && sym[0] != 0 &&
                uint.TryParse(sym.Slice(0, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint token))
            {
                tokenOfSymbol[i] = token;
                if (section > 0 && section <= sectionCount && (token >> 24) is (uint)TableIndex.MethodDef or (uint)TableIndex.Field)
                {
                    definitions.TryAdd(token, (section, U32(sym, 8)));
                }
            }

            // Skip the auxiliary records.
            i += sym[symbolSize - 1];
        }

        ObjSection meta = sections[cormeta];
        byte[] metadata = Slice(f, meta.RawOffset, meta.RawSize).ToArray();

        // The sections with bodies or data, with the tokens of their TOKEN relocations filled in, and where they go in
        // the image: the code after the CLR header and the metadata in .text, and the data in .data or .tls (which
        // give the labels of the data their prefix).
        List<ImageSection> imageSections = [new(".text", (CorHeaderSize + metadata.Length).AlignUp(sizeof(uint)))];
        Dictionary<int, (ImageSection In, int Offset)> placement = new();
        foreach ((int section, _) in definitions.Values)
        {
            if (placement.ContainsKey(section))
            {
                continue;
            }

            ObjSection s = sections[section - 1];
            byte[] data = (s.Characteristics & UninitializedData) != 0 ? new byte[s.RawSize] : Slice(f, s.RawOffset, s.RawSize).ToArray();
            for (int r = 0; r < s.RelocCount; r++)
            {
                ReadOnlySpan<byte> reloc = Slice(f, s.RelocOffset + r * RelocationSize, RelocationSize);
                uint at = U32(reloc, 0);
                if (tokenOfSymbol.TryGetValue((int)U32(reloc, 4), out uint token) && data.Length >= sizeof(uint) && at <= (uint)(data.Length - sizeof(uint)))
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan((int)at), token);
                }
            }

            string imageSectionName = s.Name.StartsWith(".tls", StringComparison.Ordinal) ? ".tls" : (s.Characteristics & ContainsCode) != 0 ? ".text" : ".data";
            ImageSection? into = imageSections.Find(i => i.Name == imageSectionName);
            if (into is null)
            {
                // .text goes last: when it is written, with the metadata, the RVAs of the others are known.
                imageSections.Insert(0, into = new ImageSection(imageSectionName, 0));
            }

            // IMAGE_SCN_ALIGN_xBYTES, and at least the 4-byte alignment of a fat method header.
            int alignment = Math.Max(sizeof(uint), 1 << Math.Max(0, (int)((s.Characteristics >> 20) & 0xF) - 1));
            int offset = into.Size.AlignUp(alignment);
            placement[section] = (into, offset);
            into.Contents.Add((offset, data));
            into.Size = offset + data.Length;
        }

        image = new ObjectFileBuilder(machine, metadata, imageSections, () =>
        {
            if (setRvas)
            {
                PatchRvas(metadata, token => definitions.TryGetValue(token, out var d) ? (uint)(placement[d.Section].In.Rva + placement[d.Section].Offset) + d.Offset : 0);
            }
        }).Build();
        return true;
    }

    /// <summary>Sets the RVA columns of the MethodDef and FieldRVA tables: zero for those not defined in the object file.</summary>
    private static unsafe void PatchRvas(byte[] metadata, Func<uint, uint> rvaOf)
    {
        fixed (byte* p = metadata)
        {
            MetadataReader md = new(p, metadata.Length);

            // The RVA is the first column of both tables.
            int table = md.GetTableMetadataOffset(TableIndex.MethodDef);
            int rowSize = md.GetTableRowSize(TableIndex.MethodDef);
            for (int r = 0; r < md.GetTableRowCount(TableIndex.MethodDef); r++)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(metadata.AsSpan(table + r * rowSize), rvaOf(((uint)TableIndex.MethodDef << 24) | (uint)(r + 1)));
            }

            table = md.GetTableMetadataOffset(TableIndex.FieldRva);
            rowSize = md.GetTableRowSize(TableIndex.FieldRva);
            for (int r = 0; r < md.GetTableRowCount(TableIndex.FieldRva); r++)
            {
                // The field (a 2 or 4 byte index) follows the RVA.
                ReadOnlySpan<byte> field = metadata.AsSpan(table + r * rowSize + sizeof(uint), rowSize - sizeof(uint));
                uint index = field.Length == sizeof(ushort) ? BinaryPrimitives.ReadUInt16LittleEndian(field) : BinaryPrimitives.ReadUInt32LittleEndian(field);
                BinaryPrimitives.WriteUInt32LittleEndian(metadata.AsSpan(table + r * rowSize), rvaOf(((uint)TableIndex.Field << 24) | index));
            }
        }
    }

    private static ReadOnlySpan<byte> Slice(ReadOnlySpan<byte> f, int offset, int length)
    {
        if (offset < 0 || length < 0 || (uint)offset + (uint)length > (uint)f.Length)
        {
            throw new BadImageFormatException();
        }

        return f.Slice(offset, length);
    }

    private static ushort U16(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Slice(b, offset, sizeof(ushort)));

    private static uint U32(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(Slice(b, offset, sizeof(uint)));

    /// <summary>A section of the image, and the contents of the object file in it.</summary>
    private sealed class ImageSection(string name, int size)
    {
        public string Name { get; } = name;
        public int Size { get; set; } = size;
        public int Rva { get; set; }
        public List<(int Offset, byte[] Data)> Contents { get; } = new();
    }

    /// <summary>A PE image of the CLR header, the metadata and the contents of the object file.</summary>
    private sealed class ObjectFileBuilder : PEBuilder
    {
        private readonly byte[] _metadata;
        private readonly List<ImageSection> _sections;
        private readonly Action _setRvas;
        private int _corHeaderRva;

        public ObjectFileBuilder(Machine machine, byte[] metadata, List<ImageSection> sections, Action setRvas)
            : base(new PEHeaderBuilder(machine: machine, imageCharacteristics: Characteristics.ExecutableImage | Characteristics.Dll), deterministicIdProvider: null)
        {
            _metadata = metadata;
            _sections = sections;
            _setRvas = setRvas;
        }

        public byte[] Build()
        {
            BlobBuilder blob = new();
            Serialize(blob);
            return blob.ToArray();
        }

        protected override ImmutableArray<Section> CreateSections()
            => _sections.Select(s => new Section(s.Name, s.Name == ".text"
                ? SectionCharacteristics.ContainsCode | SectionCharacteristics.MemExecute | SectionCharacteristics.MemRead
                : SectionCharacteristics.ContainsInitializedData | SectionCharacteristics.MemRead | SectionCharacteristics.MemWrite)).ToImmutableArray();

        protected override BlobBuilder SerializeSection(string name, SectionLocation location)
        {
            ImageSection s = _sections.Find(s => s.Name == name)!;
            s.Rva = location.RelativeVirtualAddress;
            BlobBuilder section = new();
            if (name == ".text")
            {
                // The metadata gets its RVAs before it is written.
                _setRvas();
                _corHeaderRva = s.Rva;
                section.WriteInt32(CorHeaderSize);
                section.WriteUInt16(2); // MajorRuntimeVersion
                section.WriteUInt16(5); // MinorRuntimeVersion
                section.WriteInt32(s.Rva + CorHeaderSize);
                section.WriteInt32(_metadata.Length);
                section.WriteBytes(0, CorHeaderSize - section.Count); // the flags, the entry point and the other directories
                section.WriteBytes(_metadata);
            }

            foreach ((int offset, byte[] data) in s.Contents)
            {
                section.WriteBytes(0, offset - section.Count);
                section.WriteBytes(data);
            }

            section.WriteBytes(0, s.Size - section.Count);
            return section;
        }

        protected override PEDirectoriesBuilder GetDirectories()
            => new() { CorHeaderTable = new DirectoryEntry(_corHeaderRva, CorHeaderSize) };
    }
}
