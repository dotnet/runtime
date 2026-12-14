// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

#nullable enable

namespace Wasm.Build.Tests;

/// <summary>A native entrypoint name and the linker symbol of the function it resolves to.</summary>
public readonly record struct CallHelperEntry(string EntryPoint, string Target);

/// <summary>
/// The interop tables in the relocatable wasm object (<c>callhelpers.o</c>) that crossgen2 generates for a
/// CoreCLR relink, read back from the object's data segments, relocations and linking symbol table.
/// </summary>
public sealed class CallHelpersObject
{
    public const string FileName = "callhelpers.o";
    public const string RuntimeHelperResolverSymbol = "_Z30ResolveRuntimeHelperEntrypointPKc";

    private const int PointerSize = 4;
    private const int EntrySize = 2 * PointerSize;
    private const int ModuleRecordSize = 3 * PointerSize;
    private const int WasmImportRecordSize = 3 * PointerSize;

    private const byte FuncType = 0x60;

    // https://webassembly.github.io/spec/core/binary/modules.html
    private enum SectionId : byte
    {
        Custom = 0,
        Type = 1,
        Import = 2,
        Data = 11,
    }

    private enum ImportKind : byte
    {
        Function = 0,
        Table = 1,
        Memory = 2,
        Global = 3,
        Tag = 4,
    }

    private enum WasmValueType : byte
    {
        I32 = 0x7f,
        I64 = 0x7e,
        F32 = 0x7d,
        F64 = 0x7c,
        V128 = 0x7b,
    }

    // https://github.com/WebAssembly/tool-conventions/blob/main/Linking.md
    private enum LinkingSubsection : byte
    {
        SymbolTable = 8, // WASM_SYMBOL_TABLE
    }

    private enum SymbolKind : byte
    {
        Function = 0, // SYMTAB_FUNCTION
        Data = 1, // SYMTAB_DATA
        Global = 2, // SYMTAB_GLOBAL
        Section = 3, // SYMTAB_SECTION
        Tag = 4, // SYMTAB_EVENT
        Table = 5, // SYMTAB_TABLE
    }

    [Flags]
    private enum SymbolFlags
    {
        Undefined = 0x10, // WASM_SYM_UNDEFINED
        ExplicitName = 0x40, // WASM_SYM_EXPLICIT_NAME
    }

    private enum RelocationType : byte
    {
        TableIndexI32 = 2, // R_WASM_TABLE_INDEX_I32
        MemoryAddrLeb = 3, // R_WASM_MEMORY_ADDR_LEB
        MemoryAddrSleb = 4, // R_WASM_MEMORY_ADDR_SLEB
        MemoryAddrI32 = 5, // R_WASM_MEMORY_ADDR_I32
        FunctionOffsetI32 = 8, // R_WASM_FUNCTION_OFFSET_I32
        SectionOffsetI32 = 9, // R_WASM_SECTION_OFFSET_I32
        MemoryAddrRelSleb = 11, // R_WASM_MEMORY_ADDR_REL_SLEB
        MemoryAddrLeb64 = 14, // R_WASM_MEMORY_ADDR_LEB64
        MemoryAddrSleb64 = 15, // R_WASM_MEMORY_ADDR_SLEB64
        MemoryAddrI64 = 16, // R_WASM_MEMORY_ADDR_I64
        MemoryAddrRelSleb64 = 17, // R_WASM_MEMORY_ADDR_REL_SLEB64
        MemoryAddrTlsSleb = 21, // R_WASM_MEMORY_ADDR_TLS_SLEB
        FunctionOffsetI64 = 22, // R_WASM_FUNCTION_OFFSET_I64
        MemoryAddrLocrelI32 = 23, // R_WASM_MEMORY_ADDR_LOCREL_I32
        MemoryAddrTlsSleb64 = 25, // R_WASM_MEMORY_ADDR_TLS_SLEB64
    }

    private readonly List<(SymbolKind Kind, string? Name, int Segment, int Offset, int Size)> _symbols = [];
    private readonly List<(int Start, byte[] Bytes)> _segments = [];
    private readonly Dictionary<int, (RelocationType Type, int Symbol, int Addend)> _dataRelocations = [];

    /// <summary>The functions the object imports, with their wasm signatures, for example <c>(f64)-&gt;(f32)</c>.</summary>
    public List<(string Module, string Name, string Signature)> ImportedFunctions { get; } = [];

    /// <summary>The names of the functions and data the object defines.</summary>
    public HashSet<string> DefinedSymbols { get; } = new(StringComparer.Ordinal);

    /// <summary>The P/Invoke tables <c>callhelpers_pinvoke_override</c> searches, by module name.</summary>
    public Dictionary<string, List<CallHelperEntry>> PInvokeModules { get; } = new(StringComparer.Ordinal);

    /// <summary>The QCall and FCall table <c>ResolveRuntimeHelperEntrypoint</c> searches.</summary>
    public List<CallHelperEntry> RuntimeHelpers { get; } = [];

    /// <summary>The <c>g_WasmPInvokeImports</c> records, or an empty list when no P/Invoke uses <c>WasmImportLinkage</c>.</summary>
    public List<(string Module, string EntryPoint, string Target)> WasmImports { get; } = [];

    public static CallHelpersObject Read(string directory)
    {
        string path = Path.Combine(directory, FileName);
        Assert.True(File.Exists(path), $"Expected the generated call helpers object at {path}");
        return new CallHelpersObject(File.ReadAllBytes(path));
    }

    /// <summary>All the P/Invoke entries, from every module.</summary>
    public IEnumerable<CallHelperEntry> PInvokeEntries => PInvokeModules.Values.SelectMany(entries => entries);

    private CallHelpersObject(byte[] bytes)
    {
        Dictionary<string, byte[]> sections = ReadSections(bytes);
        List<string> types = ReadTypes(sections.GetValueOrDefault(nameof(SectionId.Type)));
        List<string> functionNames = ReadImports(sections.GetValueOrDefault(nameof(SectionId.Import)), types);
        ReadSymbols(sections["linking"], functionNames);
        if (sections.TryGetValue(nameof(SectionId.Data), out byte[]? data))
            ReadSegments(data);
        if (sections.TryGetValue("reloc.DATA", out byte[]? relocations))
            ReadDataRelocations(relocations);

        foreach ((int Segment, int Offset) record in Records("__callhelpers_pinvoke_tables", ModuleRecordSize))
        {
            string module = ReadString(record.Segment, record.Offset);
            (int Segment, int Offset) entries = ReadDataPointer(record.Segment, record.Offset + PointerSize);
            int count = BinaryPrimitives.ReadInt32LittleEndian(_segments[record.Segment].Bytes.AsSpan(record.Offset + 2 * PointerSize));
            PInvokeModules.Add(module, ReadEntries(entries.Segment, entries.Offset, count));
        }

        foreach ((int Segment, int Offset) entry in Records("__callhelpers_qcalls", EntrySize))
            RuntimeHelpers.Add(ReadEntry(entry.Segment, entry.Offset));

        foreach ((int Segment, int Offset) record in Records("g_WasmPInvokeImports", WasmImportRecordSize))
        {
            WasmImports.Add((ReadString(record.Segment, record.Offset),
                ReadString(record.Segment, record.Offset + PointerSize),
                ReadFunctionPointer(record.Segment, record.Offset + 2 * PointerSize)));
        }
    }

    // The records of a table, stopping at the first record without a name; that is the terminator of a
    // null-terminated table, or alignment padding.
    private IEnumerable<(int Segment, int Offset)> Records(string table, int recordSize)
    {
        var symbol = _symbols.SingleOrDefault(s => s.Kind == SymbolKind.Data && s.Name == table && s.Segment >= 0);
        if (symbol.Name is null)
            yield break;

        for (int offset = symbol.Offset; offset + recordSize <= symbol.Offset + symbol.Size; offset += recordSize)
        {
            if (!_dataRelocations.ContainsKey(_segments[symbol.Segment].Start + offset))
                yield break;
            yield return (symbol.Segment, offset);
        }
    }

    private List<CallHelperEntry> ReadEntries(int segment, int offset, int count)
    {
        var entries = new List<CallHelperEntry>(count);
        for (int i = 0; i < count; i++)
            entries.Add(ReadEntry(segment, offset + i * EntrySize));
        return entries;
    }

    private CallHelperEntry ReadEntry(int segment, int offset)
        => new(ReadString(segment, offset), ReadFunctionPointer(segment, offset + PointerSize));

    private (int Segment, int Offset) ReadDataPointer(int segment, int offset)
    {
        (RelocationType type, int symbol, int addend) = _dataRelocations[_segments[segment].Start + offset];
        Assert.Equal(RelocationType.MemoryAddrI32, type);
        var target = _symbols[symbol];
        return (target.Segment, target.Offset + addend);
    }

    private string ReadFunctionPointer(int segment, int offset)
    {
        (RelocationType type, int symbol, _) = _dataRelocations[_segments[segment].Start + offset];
        Assert.Equal(RelocationType.TableIndexI32, type);
        return _symbols[symbol].Name!;
    }

    private string ReadString(int segment, int offset)
    {
        (int stringSegment, int start) = ReadDataPointer(segment, offset);
        byte[] bytes = _segments[stringSegment].Bytes;
        return Encoding.UTF8.GetString(bytes, start, Array.IndexOf(bytes, (byte)0, start) - start);
    }

    private static Dictionary<string, byte[]> ReadSections(byte[] bytes)
    {
        using var reader = new BinaryReader(new MemoryStream(bytes));
        Assert.Equal(new byte[] { 0, 0x61, 0x73, 0x6d, 1, 0, 0, 0 }, reader.ReadBytes(8));
        var sections = new Dictionary<string, byte[]>();
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var id = (SectionId)reader.ReadByte();
            int size = reader.Read7BitEncodedInt();
            long end = reader.BaseStream.Position + size;
            string name = id == SectionId.Custom ? ReadName(reader) : id.ToString();
            sections.Add(name, reader.ReadBytes(checked((int)(end - reader.BaseStream.Position))));
        }
        return sections;
    }

    private static List<string> ReadTypes(byte[]? section)
    {
        var types = new List<string>();
        if (section is null)
            return types;

        using var reader = new BinaryReader(new MemoryStream(section));
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            Assert.Equal(FuncType, reader.ReadByte());
            string parameters = ReadValueTypes(reader);
            types.Add($"({parameters})->({ReadValueTypes(reader)})");
        }
        return types;

        static string ReadValueTypes(BinaryReader reader)
        {
            var names = new List<string>();
            for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
            {
                names.Add((WasmValueType)reader.ReadByte() switch
                {
                    WasmValueType.I32 => "i32",
                    WasmValueType.I64 => "i64",
                    WasmValueType.F32 => "f32",
                    WasmValueType.F64 => "f64",
                    WasmValueType.V128 => "v128",
                    WasmValueType other => $"0x{(byte)other:x2}",
                });
            }
            return string.Join(",", names);
        }
    }

    // Returns the name of each imported function, in function index order.
    private List<string> ReadImports(byte[]? section, List<string> types)
    {
        var functionNames = new List<string>();
        if (section is null)
            return functionNames;

        using var reader = new BinaryReader(new MemoryStream(section));
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            string module = ReadName(reader);
            string name = ReadName(reader);
            switch ((ImportKind)reader.ReadByte())
            {
                case ImportKind.Function:
                    ImportedFunctions.Add((module, name, types[reader.Read7BitEncodedInt()]));
                    functionNames.Add(name);
                    break;
                case ImportKind.Table:
                    reader.ReadByte(); // element type
                    ReadLimits(reader);
                    break;
                case ImportKind.Memory:
                    ReadLimits(reader);
                    break;
                case ImportKind.Global:
                    reader.ReadByte(); // value type
                    reader.ReadByte(); // mutability
                    break;
                case ImportKind.Tag:
                    reader.ReadByte(); // attribute
                    reader.Read7BitEncodedInt(); // type index
                    break;
                default:
                    Assert.Fail("Unexpected import kind");
                    break;
            }
        }
        return functionNames;

        static void ReadLimits(BinaryReader reader)
        {
            int flags = reader.Read7BitEncodedInt();
            reader.Read7BitEncodedInt();
            if ((flags & 1) != 0)
                reader.Read7BitEncodedInt();
        }
    }

    private void ReadSymbols(byte[] section, List<string> importedFunctionNames)
    {
        using var reader = new BinaryReader(new MemoryStream(section));
        Assert.Equal(2, reader.Read7BitEncodedInt()); // linking metadata version
        while (reader.BaseStream.Position < reader.BaseStream.Length)
        {
            var subsection = (LinkingSubsection)reader.ReadByte();
            int size = reader.Read7BitEncodedInt();
            if (subsection != LinkingSubsection.SymbolTable)
            {
                reader.BaseStream.Seek(size, SeekOrigin.Current);
                continue;
            }

            for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
            {
                var kind = (SymbolKind)reader.ReadByte();
                var flags = (SymbolFlags)reader.Read7BitEncodedInt();
                bool undefined = flags.HasFlag(SymbolFlags.Undefined);
                bool hasName = !undefined || flags.HasFlag(SymbolFlags.ExplicitName);
                switch (kind)
                {
                    case SymbolKind.Data:
                    {
                        string name = ReadName(reader);
                        if (undefined)
                        {
                            _symbols.Add((kind, name, -1, -1, 0));
                            break;
                        }

                        int segment = reader.Read7BitEncodedInt();
                        int offset = reader.Read7BitEncodedInt();
                        int dataSize = reader.Read7BitEncodedInt();
                        _symbols.Add((kind, name, segment, offset, dataSize));
                        DefinedSymbols.Add(name);
                        break;
                    }
                    case SymbolKind.Section:
                        reader.Read7BitEncodedInt();
                        _symbols.Add((kind, null, -1, -1, 0));
                        break;
                    default:
                    {
                        int index = reader.Read7BitEncodedInt();
                        string? name = hasName ? ReadName(reader)
                            : kind == SymbolKind.Function ? importedFunctionNames[index] : null;
                        _symbols.Add((kind, name, -1, -1, 0));
                        if (!undefined && name is not null)
                            DefinedSymbols.Add(name);
                        break;
                    }
                }
            }
        }
    }

    // Relocation offsets are relative to the start of the data section's contents, so each segment records
    // where its bytes start within those contents.
    private void ReadSegments(byte[] section)
    {
        using var reader = new BinaryReader(new MemoryStream(section));
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            Assert.Equal(0, reader.Read7BitEncodedInt()); // active, memory 0
            Assert.Equal(0x41, reader.ReadByte()); // i32.const
            ReadSignedLeb(reader);
            Assert.Equal(0x0b, reader.ReadByte()); // end
            int size = reader.Read7BitEncodedInt();
            _segments.Add((checked((int)reader.BaseStream.Position), reader.ReadBytes(size)));
        }
    }

    private void ReadDataRelocations(byte[] section)
    {
        using var reader = new BinaryReader(new MemoryStream(section));
        reader.Read7BitEncodedInt(); // target section index
        for (int count = reader.Read7BitEncodedInt(); count > 0; count--)
        {
            var type = (RelocationType)reader.ReadByte();
            int offset = reader.Read7BitEncodedInt();
            int symbol = reader.Read7BitEncodedInt();
            int addend = HasAddend(type) ? ReadSignedLeb(reader) : 0;
            _dataRelocations.Add(offset, (type, symbol, addend));
        }
    }

    private static bool HasAddend(RelocationType type) => type is
        RelocationType.MemoryAddrLeb or RelocationType.MemoryAddrSleb or RelocationType.MemoryAddrI32 or
        RelocationType.FunctionOffsetI32 or RelocationType.SectionOffsetI32 or RelocationType.MemoryAddrRelSleb or
        RelocationType.MemoryAddrLeb64 or RelocationType.MemoryAddrSleb64 or RelocationType.MemoryAddrI64 or
        RelocationType.MemoryAddrRelSleb64 or RelocationType.MemoryAddrTlsSleb or RelocationType.FunctionOffsetI64 or
        RelocationType.MemoryAddrLocrelI32 or RelocationType.MemoryAddrTlsSleb64;

    private static string ReadName(BinaryReader reader)
        => Encoding.UTF8.GetString(reader.ReadBytes(reader.Read7BitEncodedInt()));

    private static int ReadSignedLeb(BinaryReader reader)
    {
        int result = 0, shift = 0;
        byte value;
        do
        {
            value = reader.ReadByte();
            result |= (value & 0x7f) << shift;
            shift += 7;
        }
        while ((value & 0x80) != 0);
        if (shift < 32 && (value & 0x40) != 0)
            result |= -1 << shift;
        return result;
    }
}
