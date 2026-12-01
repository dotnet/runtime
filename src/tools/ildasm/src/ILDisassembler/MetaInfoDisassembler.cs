// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.InteropServices;
using System.Text;
using Internal.TypeSystem;
using static ILDisassembler.MetadataHelpers;
using static System.Globalization.CultureInfo;

namespace ILDisassembler;

/// <summary>
/// /METADATA[=&lt;specifier&gt;]: the MetaInfo dump. The metadata is read with System.Reflection.Metadata; the raw dumps
/// (RAW, SCHEMA, MDHEADER, CSV, STATS, HEAPS) also show the stored layout of the tables and heaps. If the metadata cannot
/// be read, the dump stops with an error line and the rest of the disassembly goes on.
/// </summary>
/// <remarks>
/// The dump reproduces the MetaInfo text format, which differs from the IL syntax of <see cref="Dasm"/> (type names,
/// flags, signatures, custom attribute arguments), so only the decoding is shared with it.
/// </remarks>
internal sealed class MetaInfoDisassembler : IMetadataDisassembler
{
    private readonly string[] _filters;

    /// <summary>Creates the dump.</summary>
    /// <param name="filters">What to show (MDHEADER, HEX, CSV, UNREX, SCHEMA, RAW, HEAPS, VALIDATE, STATS), recognized by
    /// their first three characters.</param>
    public MetaInfoDisassembler(string[] filters)
    {
        _filters = filters;
    }

    /// <inheritdoc/>
    public DisassemblyPhase Phase => DisassemblyPhase.Summary;

    /// <inheritdoc/>
    public void Disassemble(Dasm dasm)
    {
        MetadataDumpOptions options = MetadataDumpOptions.None;
        foreach (string spec in _filters)
        {
            // The specifier is recognized by its first 3 characters.
            options |= (spec.Length >= 3 ? spec.Substring(0, 3) : spec).ToLowerInvariant() switch
            {
                "hex" => MetadataDumpOptions.MoreHex,
                "csv" => MetadataDumpOptions.Csv,
                "mdh" => MetadataDumpOptions.Header,
                "raw" => MetadataDumpOptions.Raw,
                "hea" => MetadataDumpOptions.RawHeaps,
                "sch" => MetadataDumpOptions.Schema,
                "unr" => MetadataDumpOptions.Unresolved,
                "val" => MetadataDumpOptions.Validate,
                "sta" => MetadataDumpOptions.Statistics,
                _ => MetadataDumpOptions.None,
            };
        }

        MetaInfo mi = new(dasm, options);
        dasm.PrintLine("// ================================= M E T A I N F O ================================================\n");
        mi.DisplayMD();
        dasm.PrintLine("// ================================= END OF METAINFO ================================================\n");
    }

    /// <summary>What the dump shows.</summary>
    [Flags]
    private enum MetadataDumpOptions : uint
    {
        None = 0,

        /// <summary>The schema of the tables.</summary>
        Schema = 0x00000002,

        /// <summary>The rows of the tables, with their schema.</summary>
        Raw = 0x00000004,

        /// <summary>The metadata headers and the table sizes.</summary>
        Header = 0x00000008,

        /// <summary>The table and heap sizes as comma-separated values.</summary>
        Csv = 0x00000010,

        /// <summary>The unresolved method definitions and references.</summary>
        Unresolved = 0x00000020,

        /// <summary>The heap data referenced by the columns, with the raw dumps.</summary>
        Statistics = 0x00000080,

        /// <summary>The signature bytes, the metadata header and the string heap in hex.</summary>
        MoreHex = 0x00000100,

        /// <summary>Accepted for compatibility; it shows nothing more.</summary>
        Validate = 0x00000200,

        /// <summary>The contents of the heaps.</summary>
        RawHeaps = 0x00000400,

        /// <summary>The options that select the raw dumps instead of the dump of the declarations.</summary>
        RawDumps = Schema | Header | Csv | Raw | Statistics | RawHeaps,
    }

    /// <summary>The type of a metadata table column in the stored layout.</summary>
    private enum ColumnType : byte
    {
        /// <summary>A row number of <see cref="Column.Table"/>.</summary>
        RowIndex,

        /// <summary>A coded index of the kind <see cref="Column.Coded"/>.</summary>
        CodedIndex,
        Int16,
        UInt16,
        Int32,
        UInt32,
        Byte,
        String,
        Guid,
        Blob,
    }

    /// <summary>The coded index kinds (ECMA-335 II.24.2.6), in the order of the stored layout.</summary>
    private enum CodedIndex : byte
    {
        TypeDefOrRef,
        HasConstant,
        HasCustomAttribute,
        HasFieldMarshal,
        HasDeclSecurity,
        MemberRefParent,

        // COMPAT: the stored layout names it in the singular (ECMA-335: HasSemantics).
        HasSemantic,
        MethodDefOrRef,
        MemberForwarded,
        Implementation,
        CustomAttributeType,
        ResolutionScope,
        TypeOrMethodDef,
    }

    /// <summary>A column of the schema of a table.</summary>
    private readonly record struct Column(string Name, ColumnType Type, TableIndex Table = TableIndex.Module, CodedIndex Coded = CodedIndex.TypeDefOrRef);

    /// <summary>The columns of a table, and the column the table is sorted by (-1 if none).</summary>
    private sealed record TableSchema(int Key, Column[] Columns);

    /// <summary>The place of a column in a row.</summary>
    private readonly record struct ColumnLayout(int Offset, int Size);

    /// <summary>A stream header of the metadata root (ECMA-335 II.24.2.2).</summary>
    private readonly record struct StreamHeader(string Name, int Offset, int Size);

    /// <summary>The HeapSizes flags of the table stream header (ECMA-335 II.24.2.6): the heaps indexed with 4 bytes.</summary>
    [Flags]
    private enum HeapSizes : byte
    {
        StringHeapLarge = 0x01,
        GuidHeapLarge = 0x02,
        BlobHeapLarge = 0x04,
    }

    /// <summary>The tables of the stored layout: the ECMA-335 tables, the 3 unused ones and the Portable PDB tables up to ImportScope.</summary>
    private const int TableCount = (int)TableIndex.ImportScope + 1;

    /// <summary>The tables of version 1.0 of the table stream, which end before GenericParam.</summary>
    private const int TableCountV1 = (int)TableIndex.GenericParam;

    private static Column Index(string name, TableIndex table) => new(name, ColumnType.RowIndex, Table: table);

    private static Column Coded(string name, CodedIndex index) => new(name, ColumnType.CodedIndex, Coded: index);

    private static Column Value(string name, ColumnType type) => new(name, type);

    private static TableSchema Table(int key, params Column[] columns) => new(key, columns);

    /// <summary>
    /// The schema of the tables, indexed by <see cref="TableIndex"/>. System.Reflection.Metadata only exposes the sizes of
    /// the tables and rows, so the columns (names, types and sort keys) of ECMA-335 II.22 and the Portable PDB format are
    /// listed here; their sizes are computed from the row counts and heap sizes.
    /// </summary>
    private static readonly TableSchema[] s_tables =
    [
        // Module
        Table(-1, Value("Generation", ColumnType.UInt16), Value("Name", ColumnType.String), Value("Mvid", ColumnType.Guid), Value("EncId", ColumnType.Guid), Value("EncBaseId", ColumnType.Guid)),
        // TypeRef
        Table(-1, Coded("ResolutionScope", CodedIndex.ResolutionScope), Value("Name", ColumnType.String), Value("Namespace", ColumnType.String)),
        // TypeDef
        Table(-1, Value("Flags", ColumnType.UInt32), Value("Name", ColumnType.String), Value("Namespace", ColumnType.String), Coded("Extends", CodedIndex.TypeDefOrRef),
            Index("FieldList", TableIndex.Field), Index("MethodList", TableIndex.MethodDef)),
        // FieldPtr
        Table(-1, Index("Field", TableIndex.Field)),
        // Field
        Table(-1, Value("Flags", ColumnType.UInt16), Value("Name", ColumnType.String), Value("Signature", ColumnType.Blob)),
        // MethodPtr
        Table(-1, Index("Method", TableIndex.MethodDef)),
        // MethodDef
        Table(-1, Value("RVA", ColumnType.UInt32), Value("ImplFlags", ColumnType.UInt16), Value("Flags", ColumnType.UInt16), Value("Name", ColumnType.String),
            Value("Signature", ColumnType.Blob), Index("ParamList", TableIndex.Param)),
        // ParamPtr
        Table(-1, Index("Param", TableIndex.Param)),
        // Param
        Table(-1, Value("Flags", ColumnType.UInt16), Value("Sequence", ColumnType.UInt16), Value("Name", ColumnType.String)),
        // InterfaceImpl
        Table(0, Index("Class", TableIndex.TypeDef), Coded("Interface", CodedIndex.TypeDefOrRef)),
        // MemberRef
        Table(-1, Coded("Class", CodedIndex.MemberRefParent), Value("Name", ColumnType.String), Value("Signature", ColumnType.Blob)),
        // Constant
        Table(1, Value("Type", ColumnType.Byte), Coded("Parent", CodedIndex.HasConstant), Value("Value", ColumnType.Blob)),
        // CustomAttribute
        Table(0, Coded("Parent", CodedIndex.HasCustomAttribute), Coded("Type", CodedIndex.CustomAttributeType), Value("Value", ColumnType.Blob)),
        // FieldMarshal
        Table(0, Coded("Parent", CodedIndex.HasFieldMarshal), Value("NativeType", ColumnType.Blob)),
        // DeclSecurity
        Table(1, Value("Action", ColumnType.Int16), Coded("Parent", CodedIndex.HasDeclSecurity), Value("PermissionSet", ColumnType.Blob)),
        // ClassLayout
        Table(2, Value("PackingSize", ColumnType.UInt16), Value("ClassSize", ColumnType.UInt32), Index("Parent", TableIndex.TypeDef)),
        // FieldLayout
        Table(1, Value("OffSet", ColumnType.UInt32), Index("Field", TableIndex.Field)),
        // StandAloneSig
        Table(-1, Value("Signature", ColumnType.Blob)),
        // EventMap
        Table(-1, Index("Parent", TableIndex.TypeDef), Index("EventList", TableIndex.Event)),
        // EventPtr
        Table(-1, Index("Event", TableIndex.Event)),
        // Event
        Table(-1, Value("EventFlags", ColumnType.UInt16), Value("Name", ColumnType.String), Coded("EventType", CodedIndex.TypeDefOrRef)),
        // PropertyMap
        Table(-1, Index("Parent", TableIndex.TypeDef), Index("PropertyList", TableIndex.Property)),
        // PropertyPtr
        Table(-1, Index("Property", TableIndex.Property)),
        // Property
        Table(-1, Value("PropFlags", ColumnType.UInt16), Value("Name", ColumnType.String), Value("Type", ColumnType.Blob)),
        // MethodSemantics
        Table(2, Value("Semantic", ColumnType.UInt16), Index("Method", TableIndex.MethodDef), Coded("Association", CodedIndex.HasSemantic)),
        // MethodImpl
        Table(0, Index("Class", TableIndex.TypeDef), Coded("MethodBody", CodedIndex.MethodDefOrRef), Coded("MethodDeclaration", CodedIndex.MethodDefOrRef)),
        // ModuleRef
        Table(-1, Value("Name", ColumnType.String)),
        // TypeSpec
        Table(-1, Value("Signature", ColumnType.Blob)),
        // ImplMap
        Table(1, Value("MappingFlags", ColumnType.UInt16), Coded("MemberForwarded", CodedIndex.MemberForwarded), Value("ImportName", ColumnType.String),
            Index("ImportScope", TableIndex.ModuleRef)),
        // FieldRva
        Table(1, Value("RVA", ColumnType.UInt32), Index("Field", TableIndex.Field)),
        // EncLog
        Table(-1, Value("Token", ColumnType.UInt32), Value("FuncCode", ColumnType.UInt32)),
        // EncMap
        Table(-1, Value("Token", ColumnType.UInt32)),
        // Assembly
        Table(-1, Value("HashAlgId", ColumnType.UInt32), Value("MajorVersion", ColumnType.UInt16), Value("MinorVersion", ColumnType.UInt16),
            Value("BuildNumber", ColumnType.UInt16), Value("RevisionNumber", ColumnType.UInt16), Value("Flags", ColumnType.UInt32), Value("PublicKey", ColumnType.Blob),
            Value("Name", ColumnType.String), Value("Locale", ColumnType.String)),
        // AssemblyProcessor
        Table(-1, Value("Processor", ColumnType.UInt32)),
        // AssemblyOS
        Table(-1, Value("OSPlatformId", ColumnType.UInt32), Value("OSMajorVersion", ColumnType.UInt32), Value("OSMinorVersion", ColumnType.UInt32)),
        // AssemblyRef
        Table(-1, Value("MajorVersion", ColumnType.UInt16), Value("MinorVersion", ColumnType.UInt16), Value("BuildNumber", ColumnType.UInt16),
            Value("RevisionNumber", ColumnType.UInt16), Value("Flags", ColumnType.UInt32), Value("PublicKeyOrToken", ColumnType.Blob), Value("Name", ColumnType.String),
            Value("Locale", ColumnType.String), Value("HashValue", ColumnType.Blob)),
        // AssemblyRefProcessor
        Table(-1, Value("Processor", ColumnType.UInt32), Index("AssemblyRef", TableIndex.AssemblyRef)),
        // AssemblyRefOS
        Table(-1, Value("OSPlatformId", ColumnType.UInt32), Value("OSMajorVersion", ColumnType.UInt32), Value("OSMinorVersion", ColumnType.UInt32),
            Index("AssemblyRef", TableIndex.AssemblyRef)),
        // File
        Table(-1, Value("Flags", ColumnType.UInt32), Value("Name", ColumnType.String), Value("HashValue", ColumnType.Blob)),
        // ExportedType
        Table(-1, Value("Flags", ColumnType.UInt32), Value("TypeDefId", ColumnType.UInt32), Value("TypeName", ColumnType.String), Value("TypeNamespace", ColumnType.String),
            Coded("Implementation", CodedIndex.Implementation)),
        // ManifestResource
        Table(-1, Value("Offset", ColumnType.UInt32), Value("Flags", ColumnType.UInt32), Value("Name", ColumnType.String), Coded("Implementation", CodedIndex.Implementation)),
        // NestedClass
        Table(0, Index("NestedClass", TableIndex.TypeDef), Index("EnclosingClass", TableIndex.TypeDef)),
        // GenericParam
        Table(2, Value("Number", ColumnType.UInt16), Value("Flags", ColumnType.UInt16), Coded("Owner", CodedIndex.TypeOrMethodDef), Value("Name", ColumnType.String)),
        // MethodSpec
        Table(-1, Coded("Method", CodedIndex.MethodDefOrRef), Value("Instantiation", ColumnType.Blob)),
        // GenericParamConstraint
        Table(0, Index("Owner", TableIndex.GenericParam), Coded("Constraint", CodedIndex.TypeDefOrRef)),
        // The 3 unused tables.
        Table(-1, Index("", TableIndex.Module)),
        Table(-1, Index("", TableIndex.Module)),
        Table(-1, Index("", TableIndex.Module)),
        // Document
        Table(-1, Value("Name", ColumnType.Blob), Value("HashAlgorithm", ColumnType.Guid), Value("Hash", ColumnType.Blob), Value("Language", ColumnType.Guid)),
        // MethodDebugInformation
        Table(-1, Index("Document", TableIndex.Document), Value("SequencePoints", ColumnType.Blob)),
        // LocalScope
        Table(-1, Index("Method", TableIndex.MethodDef), Index("ImportScope", TableIndex.ImportScope), Index("VariableList", TableIndex.LocalVariable),
            Index("ConstantList", TableIndex.LocalConstant), Value("StartOffset", ColumnType.UInt32), Value("Length", ColumnType.UInt32)),
        // LocalVariable
        Table(-1, Value("Attributes", ColumnType.UInt16), Value("Index", ColumnType.UInt16), Value("Name", ColumnType.String)),
        // LocalConstant
        Table(-1, Value("Name", ColumnType.String), Value("Signature", ColumnType.Blob)),
        // ImportScope
        Table(-1, Index("Parent", TableIndex.ImportScope), Value("Imports", ColumnType.Blob)),
    ];

    /// <summary>
    /// The tables of each coded index, indexed by <see cref="CodedIndex"/>, in tag order. The unused tags of
    /// HasCustomAttribute and CustomAttributeType decode to row numbers without a token type, which is that of Module.
    /// </summary>
    private static readonly TableIndex[][] s_codedIndexTables =
    [
        // TypeDefOrRef
        [TableIndex.TypeDef, TableIndex.TypeRef, TableIndex.TypeSpec],
        // HasConstant
        [TableIndex.Field, TableIndex.Param, TableIndex.Property],
        // HasCustomAttribute
        [
            TableIndex.MethodDef, TableIndex.Field, TableIndex.TypeRef, TableIndex.TypeDef, TableIndex.Param, TableIndex.InterfaceImpl, TableIndex.MemberRef,
            TableIndex.Module, TableIndex.DeclSecurity, TableIndex.Property, TableIndex.Event, TableIndex.StandAloneSig, TableIndex.ModuleRef, TableIndex.TypeSpec,
            TableIndex.Assembly, TableIndex.AssemblyRef, TableIndex.File, TableIndex.ExportedType, TableIndex.ManifestResource, TableIndex.GenericParam,
            TableIndex.GenericParamConstraint, TableIndex.MethodSpec, TableIndex.Module, TableIndex.Module,
        ],
        // HasFieldMarshal
        [TableIndex.Field, TableIndex.Param],
        // HasDeclSecurity
        [TableIndex.TypeDef, TableIndex.MethodDef, TableIndex.Assembly],
        // MemberRefParent
        [TableIndex.TypeDef, TableIndex.TypeRef, TableIndex.ModuleRef, TableIndex.MethodDef, TableIndex.TypeSpec],
        // HasSemantic
        [TableIndex.Event, TableIndex.Property],
        // MethodDefOrRef
        [TableIndex.MethodDef, TableIndex.MemberRef],
        // MemberForwarded
        [TableIndex.Field, TableIndex.MethodDef],
        // Implementation
        [TableIndex.File, TableIndex.AssemblyRef, TableIndex.ExportedType],
        // CustomAttributeType
        [TableIndex.Module, TableIndex.Module, TableIndex.MethodDef, TableIndex.MemberRef, TableIndex.Module],
        // ResolutionScope
        [TableIndex.Module, TableIndex.ModuleRef, TableIndex.AssemblyRef, TableIndex.TypeRef],
        // TypeOrMethodDef
        [TableIndex.TypeDef, TableIndex.MethodDef],
    ];

    /// <summary>The number of tag bits of a coded index.</summary>
    private static int TagBits(TableIndex[] tables) => BitOperations.Log2(BitOperations.RoundUpToPowerOf2((uint)tables.Length));

    /// <summary>The name of a table in the raw dumps.</summary>
    private static string TableName(TableIndex table) => table switch
    {
        // COMPAT: the stored layout names these differently.
        TableIndex.MethodDef => "Method",
        TableIndex.FieldRva => "FieldRVA",
        TableIndex.EncLog => "ENCLog",
        TableIndex.EncMap => "ENCMap",
        TableIndex.GenericParamConstraint + 1 => "Dummy1",
        TableIndex.GenericParamConstraint + 2 => "Dummy2",
        TableIndex.GenericParamConstraint + 3 => "Dummy3",
        _ => table.ToString(),
    };

    /// <summary>The name of a column type in the raw dumps.</summary>
    private static string ColumnTypeName(Column column) => column.Type switch
    {
        ColumnType.RowIndex => TableName(column.Table),
        ColumnType.CodedIndex => column.Coded.ToString(),
        // COMPAT: the names of the column types of the stored layout.
        ColumnType.Byte => "BYTE",
        ColumnType.Int16 => "short",
        ColumnType.UInt16 => "USHORT",
        ColumnType.Int32 => "long",
        ColumnType.UInt32 => "ULONG",
        ColumnType.String => "string",
        ColumnType.Guid => "GUID",
        _ => "blob",
    };

    /// <summary>The token of a row as the raw dumps show it, for any stored row number.</summary>
    private static uint RawToken(TableIndex table, uint row) => (uint)MetadataTokens.GetToken(MetadataTokens.EntityHandle(table, 0)) | row;

    /// <summary>The dump of one module.</summary>
    private sealed class MetaInfo
    {
        private const string Separator = "===========================================================";
        private const string Dashes = "-------------------------------------------------------";

        /// <summary>The global &lt;Module&gt; type, the owner of the global members.</summary>
        private static readonly TypeDefinitionHandle s_moduleType = MetadataTokens.TypeDefinitionHandle(1);

        private readonly Dasm _dasm;
        private readonly MetadataDumpOptions _options;
        private readonly MetadataReader _md;
        private readonly int _entryPointToken;

        /// <summary>The size of the __DecoratedName custom attributes, shown as the COFF symbol name overhead.</summary>
        private ulong _coffNames;

        /// <summary>The text of the line being built, which starts with "// ".</summary>
        private readonly StringBuilder _line = new("// ");

        /// <summary>The element types appended by <see cref="GetOneElementType"/>.</summary>
        private readonly StringBuilder _sigBuf = new();

        private readonly List<StreamHeader> _streams = new();
        private int _tablesStreamOffset = -1;
        private int _tableCount;
        private readonly int[] _rowSizes = new int[TableCount];
        private readonly ColumnLayout[][] _columnLayouts = new ColumnLayout[TableCount][];
        private HashSet<TypeDefinitionHandle>? _classLayoutParents;

        public MetaInfo(Dasm dasm, MetadataDumpOptions options)
        {
            _dasm = dasm;
            _options = options;
            _md = dasm.Metadata;
            _entryPointToken = dasm.PE.PEHeaders.CorHeader?.EntryPointTokenOrRelativeVirtualAddress ?? 0;
        }

        /// <summary>
        /// Appends the text and prints the line buffer up to the first newline, keeping the rest for later: only one line
        /// goes out per call, so text with several newlines lags behind, and what is left at the end is lost. The text
        /// ends at its first NUL.
        /// </summary>
        private void Write(string s)
        {
            int nul = s.IndexOf('\0');
            if (nul >= 0)
            {
                s = s.Substring(0, nul);
            }

            _line.Append(s);
            for (int i = 0; i < _line.Length; i++)
            {
                if (_line[i] == '\n')
                {
                    _dasm.PrintLine(_line.ToString(0, i));
                    string rest = _line.ToString(i + 1, _line.Length - i - 1);
                    _line.Clear().Append($"// {rest}");
                    break;
                }
            }
        }

        /// <summary><see cref="Write"/> of the text and of a newline.</summary>
        private void WriteLine(string s)
        {
            Write(s);
            Write("\n");
        }

        /// <summary>printf("%#x"): hex with a 0x prefix, except for 0.</summary>
        private static string AlternateHex(uint value) => value == 0 ? "0" : $"0x{value:x}";

        /// <summary>printf("%#08x"): hex padded to 8 characters with the 0x prefix, except for 0.</summary>
        private static string AlternateHex08(uint value) => value == 0 ? "00000000" : $"0x{value:x6}";

        /// <summary>
        /// Stops the dump where MetaInfo stops on a failed call; the message, the name of that call, is not printed.
        /// </summary>
        private sealed class DumpAbortedException : Exception
        {
            public DumpAbortedException(string message) : base(message)
            {
            }
        }

        /// <summary>
        /// The token of a handle, as compared with tokens read from the image. A nil handle keeps its token type, which
        /// the dump prints.
        /// </summary>
        private static int Token(EntityHandle h) => MetadataTokens.GetToken(h);

        /// <summary>The metadata, from the metadata root.</summary>
        private unsafe ReadOnlySpan<byte> MetadataBytes => new(_md.MetadataPointer, _md.MetadataLength);

        /// <summary>The bytes of a blob.</summary>
        private unsafe ReadOnlySpan<byte> BlobBytes(BlobHandle h)
        {
            BlobReader reader = _md.GetBlobReader(h);
            return new ReadOnlySpan<byte>(reader.StartPointer, reader.Length);
        }

        /// <summary>The bytes of a heap; empty for a missing heap.</summary>
        private ReadOnlySpan<byte> HeapBytes(HeapIndex heap)
        {
            int size = _md.GetHeapSize(heap);
            return size == 0 ? default : MetadataBytes.Slice(_md.GetHeapMetadataOffset(heap), size);
        }

        /// <summary>The size of a heap as shown by the raw dumps; a missing or empty heap counts as its single empty entry.</summary>
        private int HeapSize(HeapIndex heap)
        {
            int size = _md.GetHeapSize(heap);
            return size == 0 && heap != HeapIndex.Guid ? 1 : size;
        }

        /// <summary>The UTF-8 bytes of the string heap entry at the offset; false if the offset is out of the heap.</summary>
        private bool TryGetStringBytes(uint offset, out ReadOnlySpan<byte> bytes)
        {
            ReadOnlySpan<byte> heap = HeapBytes(HeapIndex.String);
            if (offset >= (uint)heap.Length)
            {
                bytes = default;
                return false;
            }

            bytes = heap.Slice((int)offset);
            int nul = bytes.IndexOf((byte)0);
            if (nul >= 0)
            {
                bytes = bytes.Slice(0, nul);
            }

            return true;
        }

        /// <summary>The size of the blob or user string heap entry at the offset.</summary>
        private unsafe int HeapEntrySize(HeapIndex heap, int offset)
        {
            byte* start = _md.MetadataPointer + _md.GetHeapMetadataOffset(heap);
            return new BlobReader(start + offset, _md.GetHeapSize(heap) - offset).ReadCompressedInteger();
        }

        /// <summary>A byte of the data; past its end, 0.</summary>
        private static byte ByteAt(ReadOnlySpan<byte> data, long index) => (ulong)index < (ulong)data.Length ? data[(int)index] : (byte)0;

        /// <summary>Copies the bytes at the offset into <paramref name="destination"/>; the bytes past the end of the data are 0.</summary>
        private static void CopyZeroExtended(ReadOnlySpan<byte> data, long offset, Span<byte> destination)
        {
            for (int i = 0; i < destination.Length; i++)
            {
                destination[i] = ByteAt(data, offset + i);
            }
        }

        /// <summary>
        /// The data, extended with zeros to <paramref name="length"/> bytes: some dumps show the bytes past the end of the
        /// data as 0.
        /// </summary>
        private static ReadOnlySpan<byte> ZeroExtended(ReadOnlySpan<byte> data, int length)
        {
            if (length <= data.Length)
            {
                return data.Slice(0, length);
            }

            byte[] extended = new byte[length];
            data.CopyTo(extended);
            return extended;
        }

        /// <summary>Reads a little-endian value of up to 8 bytes at the offset; the bytes past the end of the data are 0.</summary>
        private static ulong ReadZeroExtended(ReadOnlySpan<byte> data, int offset, int size)
        {
            Span<byte> bytes = stackalloc byte[sizeof(ulong)];
            bytes.Clear();
            CopyZeroExtended(data, offset, bytes.Slice(0, size));
            return BinaryPrimitives.ReadUInt64LittleEndian(bytes);
        }

        /// <summary>
        /// <see cref="DecodeCompressedInteger"/> at the offset, with the bytes past the end of the data read as 0.
        /// </summary>
        private static int DecodeCompressedIntegerAt(ReadOnlySpan<byte> data, long offset, out uint value)
        {
            Span<byte> bytes = stackalloc byte[sizeof(uint)];
            CopyZeroExtended(data, offset, bytes);
            return DecodeCompressedInteger(bytes, out value);
        }

        /// <summary>
        /// CorSigUncompressData(PCCOR_SIGNATURE, ULONG*): the size read, or <see cref="uint.MaxValue"/> (with 0) on an
        /// invalid encoding.
        /// </summary>
        private static uint Uncompress(ReadOnlySpan<byte> sig, long offset, out uint value)
        {
            int length = DecodeCompressedIntegerAt(sig, offset, out value);
            if (length == 0)
            {
                value = 0;
                return uint.MaxValue;
            }

            return (uint)length;
        }

        /// <summary>
        /// CorSigUncompressData(PCCOR_SIGNATURE&amp;): advances past the value, without validation: any first byte that
        /// does not start a 1 or 2 byte encoding starts a 4 byte one.
        /// </summary>
        private static uint ReadCompressedUnchecked(ReadOnlySpan<byte> sig, ref long offset)
        {
            Span<byte> bytes = stackalloc byte[sizeof(uint)];
            CopyZeroExtended(sig, offset, bytes);
            int length = DecodeCompressedInteger(bytes, out uint value);
            if (length == 0)
            {
                value = BinaryPrimitives.ReadUInt32BigEndian(bytes) & 0x1FFFFFFF;
                length = sizeof(uint);
            }

            offset += length;
            return value;
        }

        /// <summary>Reads a TypeDefOrRefOrSpecEncoded token like <see cref="Uncompress"/>.</summary>
        private static uint UncompressToken(ReadOnlySpan<byte> sig, long offset, out int token)
        {
            uint size = Uncompress(sig, offset, out uint value);
            token = TypeDefOrRefOrSpecToken(value);
            return size;
        }

        /// <summary>Reads a compressed signed integer like <see cref="Uncompress"/>.</summary>
        private static uint UncompressSignedInt(ReadOnlySpan<byte> sig, long offset, out int value)
        {
            uint size = Uncompress(sig, offset, out uint data);
            value = size == uint.MaxValue ? 0 : DecodeCompressedSignedInteger(data, (int)size);
            return size;
        }

        /// <summary>"Namespace.Name", or the name alone when there is no namespace.</summary>
        private static string FullName(string ns, string name) => ns.Length == 0 ? name : $"{ns}.{name}";

        /// <summary>Lays out the stream headers and the table columns (ECMA-335 II.24.2) for the raw dumps.</summary>
        private void LoadLayout()
        {
            ReadOnlySpan<byte> metadata = MetadataBytes;
            int versionLength = (int)ReadUInt32(metadata, MetadataRootVersionLengthOffset);
            int p = MetadataRootVersionOffset + versionLength;
            int count = ReadUInt16(metadata, p + MetadataRootStreamCountOffset);
            p += MetadataRootStreamHeadersOffset;
            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> name = metadata.Slice(p + 8);
                int nameLength = name.IndexOf((byte)0);
                if (nameLength < 0)
                {
                    nameLength = name.Length;
                }

                StreamHeader stream = new(Encoding.Latin1.GetString(name.Slice(0, nameLength)), (int)ReadUInt32(metadata, p), (int)ReadUInt32(metadata, p + 4));
                // The name is NUL-terminated and padded to 4 bytes.
                p = (p + 8 + nameLength + 1).AlignUp(4);
                _streams.Add(stream);
                if (_tablesStreamOffset < 0 && stream.Name is "#~" or "#-")
                {
                    _tablesStreamOffset = stream.Offset;
                }
            }

            if (_tablesStreamOffset < 0)
            {
                return;
            }

            int t = _tablesStreamOffset;
            HeapSizes heapSizes = (HeapSizes)metadata[t + TablesHeaderHeapSizesOffset];
            bool version1 = metadata[t + TablesHeaderMajorVersionOffset] == 1 && metadata[t + TablesHeaderMinorVersionOffset] == 0;
            _tableCount = version1 ? TableCountV1 : TableCount;
            for (int i = 0; i < TableCount; i++)
            {
                Column[] columns = s_tables[i].Columns;
                ColumnLayout[] layouts = new ColumnLayout[columns.Length];
                int offset = 0;
                for (int c = 0; c < columns.Length; c++)
                {
                    Column column = columns[c];
                    int size = column.Type switch
                    {
                        ColumnType.RowIndex => TableIndexSize(_md, column.Table),
                        ColumnType.CodedIndex => CodedIndexSize(_md, TagBits(s_codedIndexTables[(int)column.Coded]), s_codedIndexTables[(int)column.Coded]),
                        ColumnType.Byte => 1,
                        ColumnType.Int16 or ColumnType.UInt16 => 2,
                        ColumnType.Int32 or ColumnType.UInt32 => 4,
                        ColumnType.String => (heapSizes & HeapSizes.StringHeapLarge) != 0 ? 4 : 2,
                        ColumnType.Guid => (heapSizes & HeapSizes.GuidHeapLarge) != 0 ? 4 : 2,
                        _ => (heapSizes & HeapSizes.BlobHeapLarge) != 0 ? 4 : 2,
                    };
                    layouts[c] = new ColumnLayout(offset, size);
                    // A column of an odd size is padded to 2 bytes.
                    offset += size + (size & 1);
                }

                _columnLayouts[i] = layouts;
                _rowSizes[i] = offset;
            }
        }

        // The offsets of the fields of the metadata root and of the table stream header (ECMA-335 II.24.2.1, II.24.2.6).
        private const int MetadataRootMajorVersionOffset = 4;
        private const int MetadataRootMinorVersionOffset = 6;
        private const int MetadataRootReservedOffset = 8;
        private const int MetadataRootVersionLengthOffset = 12;
        private const int MetadataRootVersionOffset = 16;

        // The offsets of the fields that follow the version string.
        private const int MetadataRootStreamCountOffset = 2;
        private const int MetadataRootStreamHeadersOffset = 4;

        private const int TablesHeaderMajorVersionOffset = 4;
        private const int TablesHeaderMinorVersionOffset = 5;
        private const int TablesHeaderHeapSizesOffset = 6;
        private const int TablesHeaderReservedOffset = 7;
        private const int TablesHeaderValidOffset = 8;
        private const int TablesHeaderSortedOffset = 16;
        private const int TablesHeaderSize = 24;

        /// <summary>The stored value of a column; a signed 16-bit value is sign-extended.</summary>
        private uint ColumnValue(TableIndex table, int column, int row)
        {
            ColumnLayout layout = _columnLayouts[(int)table][column];
            int offset = _md.GetTableMetadataOffset(table) + (row - 1) * _md.GetTableRowSize(table) + layout.Offset;
            ReadOnlySpan<byte> metadata = MetadataBytes;
            uint value = layout.Size switch
            {
                1 => metadata[offset],
                2 => ReadUInt16(metadata, offset),
                _ => ReadUInt32(metadata, offset),
            };
            if (s_tables[(int)table].Columns[column].Type == ColumnType.Int16)
            {
                value = (uint)(short)value;
            }

            return value;
        }

        /// <summary>A row index column as a token of its table, or the token of a coded index column.</summary>
        private uint ColumnToken(TableIndex table, int column, int row)
        {
            Column c = s_tables[(int)table].Columns[column];
            uint value = ColumnValue(table, column, row);
            if (c.Type == ColumnType.RowIndex)
            {
                return RawToken(c.Table, value);
            }

            TableIndex[] tables = s_codedIndexTables[(int)c.Coded];
            int bits = TagBits(tables);
            uint tag = value & ~(uint.MaxValue << bits);
            // An invalid tag decodes to the token type of the first table, without a row.
            return tag >= tables.Length ? RawToken(tables[0], 0) : RawToken(tables[tag], value >> bits);
        }

        /// <summary>Shows the dump, or the error that stopped it.</summary>
        public void DisplayMD()
        {
            try
            {
                DisplayMDCore();
            }
            catch (DumpAbortedException)
            {
                // MetaInfo stops here; there is nothing more to show.
            }
            catch (Exception e) when (e is BadImageFormatException or ArgumentException)
            {
                // The line being built is dropped along with the rest of the dump.
                _dasm.PrintLine($"// Error: the metadata cannot be read: {e.Message}");
            }
        }

        private void DisplayMDCore()
        {
            WriteLine(Separator);
            LoadLayout();
            if ((_options & MetadataDumpOptions.RawDumps) != 0)
            {
                DisplayRaw();
            }
            else
            {
                DisplayVersionInfo();
                DisplayScopeInfo();
                WriteLine(Separator);
                DisplayGlobalFunctions();
                DisplayGlobalFields();
                DisplayGlobalMemberRefs();
                DisplayTypeDefs();
                DisplayTypeRefs();
                DisplayTypeSpecs();
                DisplayMethodSpecs();
                DisplayModuleRefs();
                DisplaySignatures();
                DisplayAssembly();
                DisplayUserStrings();
                Write($"\n\nCoff symbol name overhead:  {_coffNames}\n");
            }

            WriteLine(Separator);
            if ((_options & MetadataDumpOptions.Unresolved) != 0)
            {
                DisplayUnresolvedExternals();
            }

            WriteLine(Separator);
        }

        /// <summary>The version text that compilers put at the start of the string heap, if there is one.</summary>
        private void DisplayVersionInfo()
        {
            if (!TryGetStringBytes(1, out ReadOnlySpan<byte> bytes))
            {
                throw new DumpAbortedException("GetString() failed.");
            }

            string s = Encoding.UTF8.GetString(bytes);
            if (s.StartsWith("Version of runtime against which the binary is built : ", StringComparison.Ordinal))
            {
                WriteLine(s);
            }
        }

        private void DisplayScopeInfo()
        {
            if (_md.GetTableRowCount(TableIndex.Module) == 0)
            {
                throw new DumpAbortedException("GetScopeProps failed.");
            }

            ModuleDefinition module = _md.GetModuleDefinition();
            WriteLine($"ScopeName : {_md.GetString(module.Name)}");
            WriteLine($"MVID      : {_md.GetGuid(module.Mvid):B}");
            DisplayCustomAttributes(EntityHandle.ModuleDefinition, "\t");
        }

        /// <summary>The name of the token type of the tokens that the dump describes, or "[UnknownTokenType]".</summary>
        private static string TokenTypeName(EntityHandle h)
        {
            MetadataTokens.TryGetTableIndex(h.Kind, out TableIndex table);
            return table switch
            {
                // COMPAT: the names of the token types (mdtFieldDef, mdtParamDef).
                TableIndex.Field => "FieldDef",
                TableIndex.Param => "ParamDef",
                TableIndex.TypeDef or TableIndex.InterfaceImpl or TableIndex.MethodDef or TableIndex.TypeRef or TableIndex.MemberRef
                    or TableIndex.CustomAttribute or TableIndex.Property or TableIndex.Event or TableIndex.TypeSpec => table.ToString(),
                _ => "[UnknownTokenType]",
            };
        }

        /// <summary>
        /// The "Namespace.Name" of a TypeDef or TypeRef: "" for a nil TypeDef, null for a row that does not exist.
        /// </summary>
        private string? TypeDefOrRefFullName(EntityHandle h)
        {
            if (h.Kind == HandleKind.TypeDefinition && h.IsNil)
            {
                return "";
            }

            if (!_dasm.IsValid(h))
            {
                return null;
            }

            (string name, string ns) = _dasm.GetNameOfType(h);
            return FullName(ns, name);
        }

        /// <summary>The name of a type token: "" for a nil one, a marker for a TypeSpec, an invalid row or another token type.</summary>
        private string TypeDefOrRefName(EntityHandle h)
        {
            if (h.IsNil)
            {
                return "";
            }

            return h.Kind switch
            {
                HandleKind.TypeDefinition => TypeDefOrRefFullName(h) ?? "[Invalid TypeDef]",
                HandleKind.TypeReference => TypeDefOrRefFullName(h) ?? "[Invalid TypeRef]",
                HandleKind.TypeSpecification => "[TypeSpec]",
                _ => "[InvalidReference]",
            };
        }

        /// <summary>The name of a member token: "" for a nil one, a marker for another token type.</summary>
        private string MemberDefOrRefName(EntityHandle h)
        {
            if (h.IsNil)
            {
                return "";
            }

            switch (h.Kind)
            {
                case HandleKind.MethodDefinition:
                case HandleKind.FieldDefinition:
                    if (!_dasm.IsValid(h))
                    {
                        throw new DumpAbortedException("GetMemberProps failed.");
                    }

                    return h.Kind == HandleKind.MethodDefinition
                        ? _md.GetString(_md.GetMethodDefinition((MethodDefinitionHandle)h).Name)
                        : _md.GetString(_md.GetFieldDefinition((FieldDefinitionHandle)h).Name);
                case HandleKind.MemberReference:
                    return MemberRefName((MemberReferenceHandle)h);
                default:
                    return "[InvalidReference]";
            }
        }

        private string MemberRefName(MemberReferenceHandle h)
        {
            if (!_dasm.IsValid(h))
            {
                throw new DumpAbortedException("GetMemberRefProps failed.");
            }

            return _md.GetString(_md.GetMemberReference(h).Name);
        }

        /// <summary>Appends "[name] " if the flag is set.</summary>
        private static void AppendFlag(StringBuilder sb, bool set, string name)
        {
            if (set)
            {
                sb.Append($"[{name}] ");
            }
        }

        private static string NoneIfEmpty(StringBuilder sb) => sb.Length == 0 ? "[none]" : sb.ToString();

        private static string ClassFlags(TypeAttributes flags)
        {
            StringBuilder sb = new();
            TypeAttributes visibility = flags & TypeAttributes.VisibilityMask;
            AppendFlag(sb, visibility == TypeAttributes.NotPublic, "NotPublic");
            AppendFlag(sb, visibility == TypeAttributes.Public, "Public");
            AppendFlag(sb, visibility == TypeAttributes.NestedPublic, "NestedPublic");
            AppendFlag(sb, visibility == TypeAttributes.NestedPrivate, "NestedPrivate");
            AppendFlag(sb, visibility == TypeAttributes.NestedFamily, "NestedFamily");
            AppendFlag(sb, visibility == TypeAttributes.NestedAssembly, "NestedAssembly");
            AppendFlag(sb, visibility == TypeAttributes.NestedFamANDAssem, "NestedFamANDAssem");
            AppendFlag(sb, visibility == TypeAttributes.NestedFamORAssem, "NestedFamORAssem");
            TypeAttributes layout = flags & TypeAttributes.LayoutMask;
            AppendFlag(sb, layout == TypeAttributes.AutoLayout, "AutoLayout");
            AppendFlag(sb, layout == TypeAttributes.SequentialLayout, "SequentialLayout");
            AppendFlag(sb, layout == TypeAttributes.ExplicitLayout, "ExplicitLayout");
            AppendFlag(sb, (flags & TypeAttributes.Interface) == 0, "Class");
            AppendFlag(sb, (flags & TypeAttributes.Interface) != 0, "Interface");
            AppendFlag(sb, (flags & TypeAttributes.Abstract) != 0, "Abstract");
            AppendFlag(sb, (flags & TypeAttributes.Sealed) != 0, "Sealed");
            AppendFlag(sb, (flags & TypeAttributes.SpecialName) != 0, "SpecialName");
            AppendFlag(sb, (flags & TypeAttributes.Import) != 0, "Import");
#pragma warning disable SYSLIB0050 // Obsolete for formatter-based serialization, still a metadata flag.
            AppendFlag(sb, (flags & TypeAttributes.Serializable) != 0, "Serializable");
#pragma warning restore SYSLIB0050
            TypeAttributes stringFormat = flags & TypeAttributes.StringFormatMask;
            AppendFlag(sb, stringFormat == TypeAttributes.AnsiClass, "AnsiClass");
            AppendFlag(sb, stringFormat == TypeAttributes.UnicodeClass, "UnicodeClass");
            AppendFlag(sb, stringFormat == TypeAttributes.AutoClass, "AutoClass");
            AppendFlag(sb, (flags & TypeAttributes.BeforeFieldInit) != 0, "BeforeFieldInit");
            AppendFlag(sb, (flags & TypeAttributeForwarder) != 0, "Forwarder");
            AppendFlag(sb, (flags & TypeAttributes.RTSpecialName) != 0, "RTSpecialName");
            AppendFlag(sb, (flags & TypeAttributes.HasSecurity) != 0, "HasSecurity");
            AppendFlag(sb, (flags & TypeAttributes.WindowsRuntime) != 0, "WindowsRuntime");
            return NoneIfEmpty(sb);
        }

        /// <summary>The type definition, if the row exists.</summary>
        private TypeDefinition? TryGetTypeDefinition(TypeDefinitionHandle h) => _dasm.IsValid(h) ? _md.GetTypeDefinition(h) : null;

        private void DisplayGlobalFunctions()
        {
            WriteLine("Global functions");
            WriteLine(Dashes);
            DisplayMethods(s_moduleType);
            WriteLine("");
        }

        private void DisplayGlobalFields()
        {
            WriteLine("Global fields");
            WriteLine(Dashes);
            DisplayFields(s_moduleType, null);
            WriteLine("");
        }

        private void DisplayGlobalMemberRefs()
        {
            WriteLine("Global MemberRefs");
            WriteLine(Dashes);
            DisplayMemberRefs(s_moduleType, "");
            WriteLine("");
        }

        private void DisplayMethods(TypeDefinitionHandle type)
        {
            if (TryGetTypeDefinition(type) is not TypeDefinition t)
            {
                return;
            }

            int n = 1;
            foreach (MethodDefinitionHandle h in t.GetMethods())
            {
                int token = Token(h);
                WriteLine($"\tMethod #{n++} ({token:x8}) {(token == _entryPointToken ? "[ENTRYPOINT]" : "")}");
                WriteLine($"\t{Dashes}");
                MethodAttributes flags = DisplayMethodInfo(h);
                MethodDefinition m = _md.GetMethodDefinition(h);
                DisplayParams(m);
                DisplayCustomAttributes(h, "\t\t");
                DisplayPermissions(m.GetDeclarativeSecurityAttributes(), "\t");
                DisplayMemberRefs(h, "\t");
                if ((flags & MethodAttributes.PinvokeImpl) != 0)
                {
                    DisplayPinvokeInfo(m);
                }

                WriteLine("");
            }
        }

        private MethodAttributes DisplayMethodInfo(MethodDefinitionHandle h)
        {
            if (!_dasm.IsValid(h))
            {
                throw new DumpAbortedException("GetMethodProps failed.");
            }

            MethodDefinition m = _md.GetMethodDefinition(h);
            string name = _md.GetString(m.Name);
            MethodAttributes flags = m.Attributes;
            MethodImplAttributes implFlags = m.ImplAttributes;
            ReadOnlySpan<byte> sig = BlobBytes(m.Signature);

            WriteLine($"\t\tMethodName: {name} ({Token(h):X8})");

            StringBuilder sb = new();
            MethodAttributes access = flags & MethodAttributes.MemberAccessMask;
            AppendFlag(sb, access == MethodAttributes.Public, "Public");
            AppendFlag(sb, access == MethodAttributes.Private, "Private");
            AppendFlag(sb, access == MethodAttributes.Family, "Family");
            AppendFlag(sb, access == MethodAttributes.Assembly, "Assem");
            AppendFlag(sb, access == MethodAttributes.FamANDAssem, "FamANDAssem");
            AppendFlag(sb, access == MethodAttributes.FamORAssem, "FamORAssem");
            AppendFlag(sb, access == MethodAttributes.PrivateScope, "PrivateScope");
            AppendFlag(sb, (flags & MethodAttributes.Static) != 0, "Static");
            AppendFlag(sb, (flags & MethodAttributes.Final) != 0, "Final");
            AppendFlag(sb, (flags & MethodAttributes.Virtual) != 0, "Virtual");
            AppendFlag(sb, (flags & MethodAttributes.HideBySig) != 0, "HideBySig");
            AppendFlag(sb, (flags & MethodAttributes.NewSlot) == 0, "ReuseSlot");
            AppendFlag(sb, (flags & MethodAttributes.NewSlot) != 0, "NewSlot");
            AppendFlag(sb, (flags & MethodAttributes.Abstract) != 0, "Abstract");
            AppendFlag(sb, (flags & MethodAttributes.SpecialName) != 0, "SpecialName");
            AppendFlag(sb, (flags & MethodAttributes.RTSpecialName) != 0, "RTSpecialName");
            AppendFlag(sb, (flags & MethodAttributes.PinvokeImpl) != 0, "PinvokeImpl");
            AppendFlag(sb, (flags & MethodAttributes.UnmanagedExport) != 0, "UnmanagedExport");
            if (sb.Length == 0)
            {
                sb.Append("[none]");
            }

            if ((flags & MethodAttributes.RTSpecialName) != 0 && name == ".ctor")
            {
                sb.Append("[.ctor] ");
            }

            if ((flags & MethodAttributes.RTSpecialName) != 0 && name == ".cctor")
            {
                sb.Append("[.cctor] ");
            }

            AppendFlag(sb, (flags & MethodAttributes.HasSecurity) != 0, "HasSecurity");
            AppendFlag(sb, (flags & MethodAttributes.RequireSecObject) != 0, "RequireSecObject");
            WriteLine($"\t\tFlags     : {sb} ({(uint)flags:x8})");
            WriteLine($"\t\tRVA       : 0x{m.RelativeVirtualAddress:x8}");

            sb.Clear();
            MethodImplAttributes codeType = implFlags & MethodImplAttributes.CodeTypeMask;
            AppendFlag(sb, codeType == MethodImplAttributes.Native, "Native");
            AppendFlag(sb, codeType == MethodImplAttributes.IL, "IL");
            AppendFlag(sb, codeType == MethodImplAttributes.OPTIL, "OPTIL");
            AppendFlag(sb, codeType == MethodImplAttributes.Runtime, "Runtime");
            AppendFlag(sb, (implFlags & MethodImplAttributes.Unmanaged) != 0, "Unmanaged");
            AppendFlag(sb, (implFlags & MethodImplAttributes.Unmanaged) == 0, "Managed");
            AppendFlag(sb, (implFlags & MethodImplAttributes.ForwardRef) != 0, "ForwardRef");
            AppendFlag(sb, (implFlags & MethodImplAttributes.PreserveSig) != 0, "PreserveSig");
            AppendFlag(sb, (implFlags & MethodImplAttributes.InternalCall) != 0, "InternalCall");
            AppendFlag(sb, (implFlags & MethodImplAttributes.Synchronized) != 0, "Synchronized");
            AppendFlag(sb, (implFlags & MethodImplAttributes.NoInlining) != 0, "NoInlining");
            WriteLine($"\t\tImplFlags : {NoneIfEmpty(sb)} ({(uint)implFlags:x8})");

            if (sig.Length != 0)
            {
                DisplaySignature(sig, "");
            }
            else
            {
                WriteLine("\t\tERROR: no valid signature ");
            }

            DisplayGenericParams(m.GetGenericParameters(), "\t\t");
            return flags;
        }

        private void DisplayParams(MethodDefinition m)
        {
            ParameterHandleCollection parameters = m.GetParameters();
            if (parameters.Count == 0)
            {
                return;
            }

            WriteLine($"\t\t{parameters.Count} Parameters");
            foreach (ParameterHandle h in parameters)
            {
                DisplayParamInfo(h);
                DisplayFieldMarshal(_md.GetParameter(h).GetMarshallingDescriptor());
            }
        }

        private void DisplayParamInfo(ParameterHandle h)
        {
            Parameter param = _md.GetParameter(h);
            ParameterAttributes flags = param.Attributes;
            StringBuilder sb = new();
            AppendFlag(sb, (flags & ParameterAttributes.In) != 0, "In");
            AppendFlag(sb, (flags & ParameterAttributes.Out) != 0, "Out");
            AppendFlag(sb, (flags & ParameterAttributes.Optional) != 0, "Optional");
            AppendFlag(sb, (flags & ParameterAttributes.HasDefault) != 0, "HasDefault");
            AppendFlag(sb, (flags & ParameterAttributes.HasFieldMarshal) != 0, "HasFieldMarshal");
            Write($"\t\t\t({(uint)param.SequenceNumber}) ParamToken : ({Token(h):x8}) Name : {_md.GetString(param.Name)} flags: {NoneIfEmpty(sb)} ({(uint)flags:x8})");
            WriteLine("");
            DisplayCustomAttributes(h, "\t\t\t");
        }

        private void DisplayGenericParams(GenericParameterHandleCollection list, string prefix)
        {
            if (list.Count == 0)
            {
                return;
            }

            WriteLine($"{prefix}{list.Count} Generic Parameters");
            foreach (GenericParameterHandle gp in list)
            {
                DisplayGenericParamInfo(gp, prefix);
            }
        }

        private void DisplayGenericParamInfo(GenericParameterHandle h, string prefix)
        {
            GenericParameter p = _md.GetGenericParameter(h);
            WriteLine($"{prefix}\t({(uint)p.Index}) GenericParamToken : ({Token(h):x8}) Name : {_md.GetString(p.Name)} flags: {(uint)p.Attributes:x8} Owner: {Token(p.Parent):x8}");

            GenericParameterConstraintHandleCollection constraints = p.GetConstraints();
            // The constraints are enumerated 4 at a time, one line per batch.
            for (int i = 0; i < constraints.Count; i += 4)
            {
                if (i == 0)
                {
                    WriteLine($"{prefix}\t\t{constraints.Count} Constraint(s)");
                }

                Write($"{prefix}\t\t");
                for (int j = i; j < constraints.Count && j < i + 4; j++)
                {
                    Write($"{Token(_md.GetGenericParameterConstraint(constraints[j]).Type):x8}  ");
                }

                WriteLine("");
            }

            string newPrefix = $"{prefix}\t";
            DisplayCustomAttributes(h, newPrefix.Length < 30 ? newPrefix : newPrefix.Substring(0, 29));
        }

        /// <param name="type">The type; the global fields are the fields of &lt;Module&gt;.</param>
        /// <param name="offsets">The offsets of the fields, if the type has a layout.</param>
        private void DisplayFields(TypeDefinitionHandle type, Dictionary<FieldDefinitionHandle, uint>? offsets)
        {
            if (TryGetTypeDefinition(type) is not TypeDefinition t)
            {
                return;
            }

            int n = 1;
            foreach (FieldDefinitionHandle h in t.GetFields())
            {
                WriteLine($"\tField #{n++} ({Token(h):x8})");
                WriteLine($"\t{Dashes}");
                FieldDefinition field = _md.GetFieldDefinition(h);
                DisplayFieldInfo(h, field);
                DisplayCustomAttributes(h, "\t\t");
                DisplayFieldMarshal(field.GetMarshallingDescriptor());
                if (type == s_moduleType)
                {
                    WriteLine($"\t\tRVA       : 0x{field.GetRelativeVirtualAddress():x8}");
                }

                // A PinvokeImpl field has no P/Invoke data to show: ImplMap rows only map methods.
                if (offsets is not null && offsets.TryGetValue(h, out uint offset))
                {
                    WriteLine($"\t\tOffset : 0x{offset:x8}");
                }

                WriteLine("");
            }
        }

        private void DisplayFieldInfo(FieldDefinitionHandle h, FieldDefinition field)
        {
            FieldAttributes flags = field.Attributes;
            ReadOnlySpan<byte> sig = BlobBytes(field.Signature);
            StringBuilder sb = new();
            FieldAttributes access = flags & FieldAttributes.FieldAccessMask;
            AppendFlag(sb, access == FieldAttributes.Public, "Public");
            AppendFlag(sb, access == FieldAttributes.Private, "Private");
            AppendFlag(sb, access == FieldAttributes.Family, "Family");
            AppendFlag(sb, access == FieldAttributes.Assembly, "Assembly");
            AppendFlag(sb, access == FieldAttributes.FamANDAssem, "FamANDAssem");
            AppendFlag(sb, access == FieldAttributes.FamORAssem, "FamORAssem");
            AppendFlag(sb, access == FieldAttributes.PrivateScope, "PrivateScope");
            AppendFlag(sb, (flags & FieldAttributes.Static) != 0, "Static");
            AppendFlag(sb, (flags & FieldAttributes.InitOnly) != 0, "InitOnly");
            AppendFlag(sb, (flags & FieldAttributes.Literal) != 0, "Literal");
#pragma warning disable SYSLIB0050 // Obsolete for formatter-based serialization, still a metadata flag.
            AppendFlag(sb, (flags & FieldAttributes.NotSerialized) != 0, "NotSerialized");
#pragma warning restore SYSLIB0050
            AppendFlag(sb, (flags & FieldAttributes.SpecialName) != 0, "SpecialName");
            AppendFlag(sb, (flags & FieldAttributes.RTSpecialName) != 0, "RTSpecialName");
            AppendFlag(sb, (flags & FieldAttributes.PinvokeImpl) != 0, "PinvokeImpl");
            AppendFlag(sb, (flags & FieldAttributes.HasDefault) != 0, "HasDefault");
            WriteLine($"\t\tField Name: {_md.GetString(field.Name)} ({Token(h):X8})");
            WriteLine($"\t\tFlags     : {NoneIfEmpty(sb)} ({(uint)flags:x8})");
            if (sig.Length == 0)
            {
                WriteLine("\t\tERROR: no valid signature ");
            }
            else
            {
                DisplaySignature(sig, "");
            }
        }

        /// <summary>The MemberRefs of the parent; the global MemberRefs are those of &lt;Module&gt;.</summary>
        private void DisplayMemberRefs(EntityHandle parent, string prefix)
        {
            int n = 1;
            foreach (MemberReferenceHandle h in _md.MemberReferences)
            {
                if (_md.GetMemberReference(h).Parent != parent)
                {
                    continue;
                }

                WriteLine($"{prefix}\tMemberRef #{n++} ({Token(h):x8})");
                WriteLine($"{prefix}\t{Dashes}");
                DisplayMemberRefInfo(h, prefix);
            }
        }

        private void DisplayMemberRefInfo(MemberReferenceHandle h, string prefix)
        {
            string name = MemberRefName(h);
            ReadOnlySpan<byte> sig = BlobBytes(_md.GetMemberReference(h).Signature);
            WriteLine($"{prefix}\t\tMember: ({Token(h):x8}) {name}: ");
            if (sig.Length != 0)
            {
                DisplaySignature(sig, prefix);
            }
            else
            {
                WriteLine($"{prefix}\t\tERROR: no valid signature ");
            }

            DisplayCustomAttributes(h, $"\t\t{prefix}");
        }

        private void DisplayTypeDefs()
        {
            int n = 1;
            foreach (TypeDefinitionHandle h in _md.TypeDefinitions)
            {
                if (h == s_moduleType)
                {
                    continue;
                }

                WriteLine($"TypeDef #{n++} ({Token(h):x8})");
                WriteLine(Dashes);
                DisplayTypeDefInfo(h);
                WriteLine("");
            }
        }

        private void DisplayTypeDefProps(TypeDefinitionHandle h, TypeDefinition t)
        {
            string name = TypeDefOrRefFullName(h) ?? throw new DumpAbortedException("GetTypeDefProps failed.");
            TypeAttributes flags = t.Attributes;
            // A nil base type shows as a nil TypeRef.
            EntityHandle extends = t.BaseType.IsNil ? MetadataTokens.EntityHandle(TableIndex.TypeRef, 0) : t.BaseType;

            WriteLine($"\tTypDefName: {name}  ({Token(h):X8})");
            WriteLine($"\tFlags     : {ClassFlags(flags)} ({(uint)flags:x8})");
            WriteLine($"\tExtends   : {Token(extends):X8} [{TokenTypeName(extends)}] {TypeDefOrRefName(extends)}");

            TypeLayout layout = t.GetLayout();
            if (HasClassLayout(h, layout))
            {
                WriteLine(string.Create(InvariantCulture, $"\tLayout    : Packing:{layout.PackingSize}, Size:{layout.Size}"));
            }

            if ((flags & TypeAttributes.VisibilityMask) >= TypeAttributes.NestedPublic)
            {
                TypeDefinitionHandle enclosing = t.GetDeclaringType();
                if (!enclosing.IsNil)
                {
                    WriteLine($"\tEnclosingClass : {TypeDefOrRefName(enclosing)} ({Token(enclosing):X8})");
                }
                else
                {
                    WriteLine("ERROR: EnclosingClass not found for NestedClass");
                }
            }
        }

        /// <summary>
        /// Whether the type has a ClassLayout row. System.Reflection.Metadata reports a row with packing 0 and size 0 (as
        /// emitted for explicit layout without .pack or .size) like a missing row, so that case is looked up in the table.
        /// </summary>
        private bool HasClassLayout(TypeDefinitionHandle h, TypeLayout layout)
        {
            if (!layout.IsDefault)
            {
                return true;
            }

            if (_classLayoutParents is null)
            {
                _classLayoutParents = new HashSet<TypeDefinitionHandle>();
                foreach (ClassLayoutRow row in _md.GetClassLayoutRows())
                {
                    _classLayoutParents.Add(row.Parent);
                }
            }

            return _classLayoutParents.Contains(h);
        }

        private void DisplayTypeDefInfo(TypeDefinitionHandle h)
        {
            TypeDefinition t = _md.GetTypeDefinition(h);
            DisplayTypeDefProps(h, t);

            // The field offsets, if the type has a layout or any of its fields has an offset.
            bool hasLayout = HasClassLayout(h, t.GetLayout());
            Dictionary<FieldDefinitionHandle, uint> offsets = new();
            foreach (FieldDefinitionHandle field in t.GetFields())
            {
                int offset = _md.GetFieldDefinition(field).GetOffset();
                if (offset != -1)
                {
                    hasLayout = true;
                }

                offsets.TryAdd(field, (uint)offset);
            }

            DisplayGenericParams(t.GetGenericParameters(), "\t");
            DisplayFields(h, hasLayout && offsets.Count > 0 ? offsets : null);
            DisplayMethods(h);
            DisplayProperties(t);
            DisplayEvents(t);
            DisplayMethodImpls(t);
            DisplayPermissions(t.GetDeclarativeSecurityAttributes(), "");
            DisplayInterfaceImpls(h, t);
            DisplayCustomAttributes(h, "\t");
        }

        private void DisplayInterfaceImpls(TypeDefinitionHandle type, TypeDefinition t)
        {
            int n = 1;
            foreach (InterfaceImplementationHandle h in t.GetInterfaceImplementations())
            {
                EntityHandle itf = _md.GetInterfaceImplementation(h).Interface;
                WriteLine($"\tInterfaceImpl #{n++} ({Token(h):x8})");
                WriteLine($"\t{Dashes}");
                WriteLine($"\t\tClass     : {TypeDefOrRefName(type)}");
                WriteLine($"\t\tToken     : {Token(itf):X8} [{TokenTypeName(itf)}] {TypeDefOrRefName(itf)}");
                DisplayCustomAttributes(h, "\t\t");
                WriteLine("");
            }
        }

        private void DisplayMethodImpls(TypeDefinition t)
        {
            int n = 1;
            foreach (MethodImplementationHandle h in t.GetMethodImplementations())
            {
                MethodImplementation impl = _md.GetMethodImplementation(h);
                // COMPAT: the number is shown in place of the token.
                WriteLine($"\n\tMethodImpl #{n} ({n:x8})");
                n++;
                WriteLine($"\t{Dashes}");
                WriteLine($"\t\tMethod Body Token : 0x{Token(impl.MethodBody):x8}");
                WriteLine($"\t\tMethod Declaration Token : 0x{Token(impl.MethodDeclaration):x8}");
                WriteLine("");
            }
        }

        private void DisplayProperties(TypeDefinition t)
        {
            int n = 1;
            foreach (PropertyDefinitionHandle h in t.GetProperties())
            {
                WriteLine($"\tProperty #{n++} ({Token(h):x8})");
                WriteLine($"\t{Dashes}");
                DisplayPropertyInfo(h, _md.GetPropertyDefinition(h));
                WriteLine("");
            }
        }

        private void DisplayPropertyInfo(PropertyDefinitionHandle h, PropertyDefinition p)
        {
            PropertyAttributes flags = p.Attributes;
            ReadOnlySpan<byte> sig = BlobBytes(p.Signature);
            PropertyAccessors accessors = p.GetAccessors();
            WriteLine($"\t\tProp.Name : {_md.GetString(p.Name)} ({Token(h):X8})");
            StringBuilder sb = new();
            AppendFlag(sb, (flags & PropertyAttributes.SpecialName) != 0, "SpecialName");
            AppendFlag(sb, (flags & PropertyAttributes.RTSpecialName) != 0, "RTSpecialName");
            AppendFlag(sb, (flags & PropertyAttributes.HasDefault) != 0, "HasDefault");
            WriteLine($"\t\tFlags     : {NoneIfEmpty(sb)} ({(uint)flags:x8})");
            if (sig.Length != 0)
            {
                DisplaySignature(sig, "");
            }
            else
            {
                WriteLine("\t\tERROR: no valid signature ");
            }

            WriteLine($"\t\tSetter    : ({Token(accessors.Setter):x8}) {MemberDefOrRefName(accessors.Setter)}");
            WriteLine($"\t\tGetter    : ({Token(accessors.Getter):x8}) {MemberDefOrRefName(accessors.Getter)}");
            WriteLine($"\t\t{(uint)accessors.Others.Length} Others");
            DisplayCustomAttributes(h, "\t\t");
        }

        private void DisplayEvents(TypeDefinition t)
        {
            int n = 1;
            foreach (EventDefinitionHandle h in t.GetEvents())
            {
                WriteLine($"\tEvent #{n++} ({Token(h):x8})");
                WriteLine($"\t{Dashes}");
                DisplayEventInfo(h, _md.GetEventDefinition(h));
                WriteLine("");
            }
        }

        private void DisplayEventInfo(EventDefinitionHandle h, EventDefinition e)
        {
            EventAttributes flags = e.Attributes;
            EventAccessors accessors = e.GetAccessors();
            WriteLine($"\t\tName      : {_md.GetString(e.Name)} ({Token(h):X8})");
            StringBuilder sb = new();
            AppendFlag(sb, (flags & EventAttributes.SpecialName) != 0, "SpecialName");
            AppendFlag(sb, (flags & EventAttributes.RTSpecialName) != 0, "RTSpecialName");
            WriteLine($"\t\tFlags     : {NoneIfEmpty(sb)} ({(uint)flags:x8})");
            WriteLine($"\t\tEventType : {Token(e.Type):X8} [{TokenTypeName(e.Type)}]");
            WriteLine($"\t\tAddOnMethd: ({Token(accessors.Adder):x8}) {MemberDefOrRefName(accessors.Adder)}");
            WriteLine($"\t\tRmvOnMethd: ({Token(accessors.Remover):x8}) {MemberDefOrRefName(accessors.Remover)}");
            WriteLine($"\t\tFireMethod: ({Token(accessors.Raiser):x8}) {MemberDefOrRefName(accessors.Raiser)}");
            WriteLine($"\t\t{(uint)accessors.Others.Length} OtherMethods");
            DisplayCustomAttributes(h, "\t\t");
        }

        /// <summary>The custom attributes of the owner; all of them for a nil owner.</summary>
        private void DisplayCustomAttributes(EntityHandle owner, string prefix)
        {
            int n = 1;
            foreach (CustomAttributeHandle h in owner.IsNil ? _md.CustomAttributes : _md.GetCustomAttributes(owner))
            {
                WriteLine($"{prefix}CustomAttribute #{n++} ({Token(h):x8})");
                WriteLine($"{prefix}{Dashes}");
                DisplayCustomAttributeInfo(_md.GetCustomAttribute(h), prefix);
            }
        }

        private void DisplayCustomAttributeInfo(CustomAttribute ca, string prefix)
        {
            EntityHandle ctor = ca.Constructor;
            ReadOnlySpan<byte> value = BlobBytes(ca.Value);
            WriteLine($"{prefix}\tCustomAttribute Type: {Token(ctor):x8}");

            EntityHandle type = ctor;
            string? methodName = null;
            ReadOnlySpan<byte> sig = default;
            bool hasSig = false;
            switch (ctor.Kind)
            {
                case HandleKind.MemberReference:
                    if (!_dasm.IsValid(ctor))
                    {
                        throw new DumpAbortedException("GetNameFromToken failed.");
                    }

                    MemberReference mr = _md.GetMemberReference((MemberReferenceHandle)ctor);
                    methodName = _md.GetString(mr.Name);
                    sig = BlobBytes(mr.Signature);
                    hasSig = true;
                    type = mr.Parent;
                    break;
                case HandleKind.MethodDefinition:
                    if (!_dasm.IsValid(ctor))
                    {
                        throw new DumpAbortedException("GetNameFromToken failed.");
                    }

                    MethodDefinition md = _md.GetMethodDefinition((MethodDefinitionHandle)ctor);
                    methodName = _md.GetString(md.Name);
                    sig = BlobBytes(md.Signature);
                    hasSig = true;
                    type = md.GetDeclaringType();
                    break;
            }

            string typeName = type.Kind switch
            {
                HandleKind.TypeDefinition => TypeDefOrRefFullName(type) ?? throw new DumpAbortedException("GetTypeDefProps failed."),
                HandleKind.TypeReference => TypeDefOrRefFullName(type) ?? throw new DumpAbortedException("GetTypeRefProps failed."),
                _ => "",
            };

            Write($"{prefix}\tCustomAttributeName: {typeName}");
            if (hasSig && methodName is not null)
            {
                string pretty = PrettyPrintSignature(sig, methodName);
                // The UTF-16 text is converted into a buffer of 2 bytes per character plus 3.
                int limit = 2 * (pretty.Length + 1) + 1;
                Write($" :: {(Encoding.UTF8.GetByteCount(pretty) + 1 <= limit ? pretty : "")}");
            }

            bool coff = typeName == "__DecoratedName";
            if (coff)
            {
                _coffNames += (ulong)value.Length + 6;
            }

            WriteLine("");
            WriteLine($"{prefix}\tLength: {value.Length}");
            DumpHex($"{prefix}\tValue ", value, true, 16);
            if (coff)
            {
                WriteLine($"{prefix}\t            {CString(value)}");
            }

            if (hasSig)
            {
                DecodeCustomAttributeArgs(sig, value, prefix);
            }

            WriteLine("");
        }

        /// <summary>
        /// Decodes the constructor arguments of a custom attribute blob, the common cases only: the numbers, strings and
        /// types up to the first argument of another type. A value that does not fit in the blob repeats the previous
        /// value of its size.
        /// </summary>
        private void DecodeCustomAttributeArgs(ReadOnlySpan<byte> sig, ReadOnlySpan<byte> value, string prefix)
        {
            long ps = 0;
            ReadCompressedUnchecked(sig, ref ps);
            uint paramCount = ReadCompressedUnchecked(sig, ref ps);
            if (ReadCompressedUnchecked(sig, ref ps) != (uint)SignatureTypeCode.Void)
            {
                return;
            }

            // The arguments follow the prolog, when the blob has one.
            int length = value.Length;
            int cur = length >= 2 ? 2 : 0;
            uint u1 = 0, u2 = 0, u4 = 0;
            ulong u8 = 0;
            string? str = null;

            Write($"{prefix}\tctor args: (");
            for (uint i = 0; i < paramCount; ++i)
            {
                uint data = ReadCompressedUnchecked(sig, ref ps);
                if (i != 0)
                {
                    Write(", ");
                }

                bool again;
                do
                {
                    again = false;
                    SignatureTypeCode code = data <= byte.MaxValue ? (SignatureTypeCode)data : SignatureTypeCode.Invalid;
                    switch (code)
                    {
                        case SignatureTypeCode.Object:
                            // A boxed value: the type of the value comes first.
                            if (length - cur >= 1)
                            {
                                u1 = value[cur];
                                cur += 1;
                            }

                            data = u1;
                            again = true;
                            break;
                        case SignatureTypeCode.SByte:
                        case SignatureTypeCode.Byte:
                            if (length - cur >= 1)
                            {
                                u1 = value[cur];
                                cur += 1;
                            }

                            Write($"{u1}");
                            break;
                        case SignatureTypeCode.Int16:
                        case SignatureTypeCode.UInt16:
                            if (length - cur >= 2)
                            {
                                u2 = ReadUInt16(value, cur);
                                cur += 2;
                            }

                            Write($"{u2}");
                            break;
                        case SignatureTypeCode.Int32:
                        case SignatureTypeCode.UInt32:
                            if (length - cur >= 4)
                            {
                                u4 = ReadUInt32(value, cur);
                                cur += 4;
                            }

                            Write(((int)u4).ToString(InvariantCulture));
                            break;
                        case SignatureTypeCode.String:
                            str = CustomAttributeString(value, ref cur, str);
                            Write($"\"{str ?? "(null)"}\"");
                            break;
                        case ClassTypeCode:
                            // Only System.Type, stored as a string.
                            ReadCompressedUnchecked(sig, ref ps);
                            str = CustomAttributeString(value, ref cur, str);
                            Write($"typeof({str ?? "(null)"})");
                            break;
                        case (SignatureTypeCode)SerializationTypeCode.Type:
                            str = CustomAttributeString(value, ref cur, str);
                            Write($"typeof({str ?? "(null)"})");
                            break;
                        case SignatureTypeCode.Int64:
                        case SignatureTypeCode.UInt64:
                            if (length - cur >= 8)
                            {
                                u8 = ReadUInt64(value, cur);
                                cur += 8;
                            }

                            Write($"0x{u8:x}");
                            break;
                        case SignatureTypeCode.Single:
                            // Read without a bounds check.
                            Write(FormatF(BitConverter.Int32BitsToSingle((int)ReadZeroExtended(value, cur, sizeof(float)))));
                            cur += sizeof(float);
                            break;
                        case SignatureTypeCode.Double:
                            // Read without a bounds check.
                            Write(FormatF(BitConverter.Int64BitsToDouble((long)ReadZeroExtended(value, cur, sizeof(double)))));
                            cur += sizeof(double);
                            break;
                        default:
                            i = paramCount;
                            Write(" <can not decode> ");
                            break;
                    }
                }
                while (again);
            }

            WriteLine(")");
        }

        /// <summary>
        /// A string of a custom attribute blob, printed with "%s": the text runs to the next NUL in the blob. On failure
        /// the previous string is printed again.
        /// </summary>
        private static string? CustomAttributeString(ReadOnlySpan<byte> value, ref int cur, string? previous)
        {
            int length = value.Length;
            if (length - cur <= 0)
            {
                return previous;
            }

            if (value[cur] == 0xFF)
            {
                // The null string.
                cur++;
                return null;
            }

            int prefix = DecodeCompressedIntegerAt(value, cur, out uint size);
            if (prefix == 0 || cur + prefix > length || size > (uint)(length - cur - prefix))
            {
                return previous;
            }

            int start = cur + prefix;
            cur = start + (int)size;
            return CString(value.Slice(start));
        }

        /// <summary>printf("%f")</summary>
        private static string FormatF(double v)
        {
            if (double.IsNaN(v))
            {
                return BitConverter.DoubleToInt64Bits(v) < 0 ? "-nan" : "nan";
            }

            if (double.IsInfinity(v))
            {
                return v < 0 ? "-inf" : "inf";
            }

            return v.ToString("F6", InvariantCulture);
        }

        private void DisplayPermissions(DeclarativeSecurityAttributeHandleCollection permissions, string prefix)
        {
            int n = 1;
            foreach (DeclarativeSecurityAttributeHandle h in permissions)
            {
                WriteLine($"{prefix}\tPermission #{n++} ({Token(h):x8})");
                WriteLine($"{prefix}\t{Dashes}");
                DisplayPermissionInfo(h, _md.GetDeclarativeSecurityAttribute(h), prefix);
                WriteLine("");
            }
        }

        private void DisplayPermissionInfo(DeclarativeSecurityAttributeHandle h, DeclarativeSecurityAttribute attr, string prefix)
        {
            ReadOnlySpan<byte> blob = BlobBytes(attr.PermissionSet);
            string action = attr.Action switch
            {
                DeclarativeSecurityAction.None => "ActionNil",
                SecurityActionRequest => "Request",
                DeclarativeSecurityAction.Demand => "Demand",
                DeclarativeSecurityAction.Assert => "Assert",
                DeclarativeSecurityAction.Deny => "Deny",
                DeclarativeSecurityAction.PermitOnly => "PermitOnly",
                DeclarativeSecurityAction.LinkDemand => "LinktimeCheck",
                DeclarativeSecurityAction.InheritanceDemand => "InheritanceCheck",
                DeclarativeSecurityAction.RequestMinimum => "RequestMinimum",
                DeclarativeSecurityAction.RequestOptional => "RequestOptional",
                DeclarativeSecurityAction.RequestRefuse => "RequestRefuse",
                SecurityActionPrejitGrant => "PrejitGrant",
                SecurityActionPrejitDeny => "PrejitDenied",
                SecurityActionNonCasDemand => "NonCasDemand",
                SecurityActionNonCasLinkDemand => "NonCasLinkDemand",
                SecurityActionNonCasInheritance => "NonCasInheritance",
                _ => "(null)",
            };
            WriteLine($"{prefix}\t\tAction    : {action}");
            WriteLine($"{prefix}\t\tBlobLen   : {blob.Length}");
            if (blob.Length != 0)
            {
                DumpHex($"{prefix}\tBlob", blob, false, 24);
            }

            DisplayCustomAttributes(h, $"\t\t{prefix}");
        }

        /// <summary>The names of the native types (CorNativeType), indexed by <see cref="UnmanagedType"/> value.</summary>
        private static readonly string[] s_nativeTypeNames =
        [
            "NATIVE_TYPE_END(DEPRECATED!)", "NATIVE_TYPE_VOID(DEPRECATED!)", "NATIVE_TYPE_BOOLEAN", "NATIVE_TYPE_I1",
            "NATIVE_TYPE_U1", "NATIVE_TYPE_I2", "NATIVE_TYPE_U2", "NATIVE_TYPE_I4", "NATIVE_TYPE_U4", "NATIVE_TYPE_I8",
            "NATIVE_TYPE_U8", "NATIVE_TYPE_R4", "NATIVE_TYPE_R8", "NATIVE_TYPE_SYSCHAR(DEPRECATED!)",
            "NATIVE_TYPE_VARIANT(DEPRECATED!)", "NATIVE_TYPE_CURRENCY", "NATIVE_TYPE_PTR(DEPRECATED!)",
            "NATIVE_TYPE_DECIMAL(DEPRECATED!)", "NATIVE_TYPE_DATE(DEPRECATED!)", "NATIVE_TYPE_BSTR", "NATIVE_TYPE_LPSTR",
            "NATIVE_TYPE_LPWSTR", "NATIVE_TYPE_LPTSTR", "NATIVE_TYPE_FIXEDSYSSTRING", "NATIVE_TYPE_OBJECTREF(DEPRECATED!)",
            "NATIVE_TYPE_IUNKNOWN", "NATIVE_TYPE_IDISPATCH", "NATIVE_TYPE_STRUCT", "NATIVE_TYPE_INTF", "NATIVE_TYPE_SAFEARRAY",
            "NATIVE_TYPE_FIXEDARRAY", "NATIVE_TYPE_INT", "NATIVE_TYPE_UINT", "NATIVE_TYPE_NESTEDSTRUCT(DEPRECATED!)",
            "NATIVE_TYPE_BYVALSTR", "NATIVE_TYPE_ANSIBSTR", "NATIVE_TYPE_TBSTR", "NATIVE_TYPE_VARIANTBOOL", "NATIVE_TYPE_FUNC",
            "NATIVE_TYPE_LPVOID", "NATIVE_TYPE_ASANY", "<UNDEFINED NATIVE TYPE 0x29>", "NATIVE_TYPE_ARRAY",
            "NATIVE_TYPE_LPSTRUCT", "NATIVE_TYPE_CUSTOMMARSHALER", "NATIVE_TYPE_ERROR",
        ];

        /// <summary>
        /// Reads a compressed integer of a marshaling descriptor and advances past it; false, with the position set to
        /// <see cref="uint.MaxValue"/>, on an invalid encoding.
        /// </summary>
        private static bool TryReadCompressed(ReadOnlySpan<byte> blob, ref uint position, out uint value)
        {
            int length = DecodeCompressedIntegerAt(blob, position, out value);
            if (length == 0)
            {
                value = 0;
                position = uint.MaxValue;
                return false;
            }

            position += (uint)length;
            return true;
        }

        /// <summary>CPackedLen::GetLength: a compressed length, 0 (read in 1 byte) on an invalid encoding.</summary>
        private static uint ReadPackedLength(ReadOnlySpan<byte> blob, ref uint position)
        {
            int length = DecodeCompressedIntegerAt(blob, position, out uint value);
            if (length == 0)
            {
                value = 0;
                length = 1;
            }

            position += (uint)length;
            return value;
        }

        /// <summary>A string with a packed length, up to its first NUL.</summary>
        private static string ReadPackedString(ReadOnlySpan<byte> blob, ref uint position)
        {
            uint length = ReadPackedLength(blob, ref position);
            ReadOnlySpan<byte> s = position < (uint)blob.Length ? blob.Slice((int)position) : default;
            position += length;
            // The bytes past the end of the blob read as 0, which ends the string.
            return CString(s.Slice(0, (int)Math.Min(length, (uint)s.Length)));
        }

        private void DisplayFieldMarshal(BlobHandle descriptor)
        {
            if (descriptor.IsNil)
            {
                return;
            }

            ReadOnlySpan<byte> blob = BlobBytes(descriptor);
            uint position = 0;
            while (position < (uint)blob.Length)
            {
                if (!TryDescribeNativeType(blob, ref position, out string description, out uint last))
                {
                    break;
                }

                WriteLine($"\t\t\t\t{description}");
                if (last >= (uint)UnmanagedType.Max)
                {
                    break;
                }
            }

            if (position == uint.MaxValue)
            {
                StringBuilder sb = new("\t\t\t\t{");
                foreach (byte b in blob)
                {
                    sb.Append($" {b:X2}");
                }

                Write(sb.ToString());
                WriteLine(" }");
            }
        }

        /// <summary>
        /// Describes the native type at the position and its arguments; false, with the position set to
        /// <see cref="uint.MaxValue"/>, when they cannot be read.
        /// </summary>
        /// <param name="last">The last value read.</param>
        private static bool TryDescribeNativeType(ReadOnlySpan<byte> blob, ref uint position, out string description, out uint last)
        {
            description = "";
            uint length = (uint)blob.Length;
            if (!TryReadCompressed(blob, ref position, out last))
            {
                return false;
            }

            if (last >= s_nativeTypeNames.Length)
            {
                position = uint.MaxValue;
                return false;
            }

            StringBuilder desc = new();
            desc.Append($"{s_nativeTypeNames[last]} ");
            switch ((UnmanagedType)last)
            {
                case UnmanagedType.ByValTStr:
                    if (position < length)
                    {
                        if (!TryReadCompressed(blob, ref position, out last))
                        {
                            return false;
                        }

                        desc.Append($"{{StringElementCount: {last}}} ");
                    }

                    break;
                case UnmanagedType.ByValArray:
                    if (position < length)
                    {
                        if (!TryReadCompressed(blob, ref position, out last))
                        {
                            return false;
                        }

                        desc.Append($"{{ArrayElementCount: {last}");
                        if (position < length)
                        {
                            if (!TryReadCompressed(blob, ref position, out last))
                            {
                                return false;
                            }

                            desc.Append($", ArrayElementType(NT): {last}");
                        }

                        desc.Append('}');
                    }

                    break;
                case UnmanagedType.LPArray:
                    if (position < length)
                    {
                        if (!TryReadCompressed(blob, ref position, out last))
                        {
                            return false;
                        }

                        // NATIVE_TYPE_MAX as the element type means that it is not specified.
                        bool elementTypeSpecified = last != (uint)UnmanagedType.Max;
                        desc.Append(elementTypeSpecified ? $"{{ArrayElementType(NT): {last}" : "{");
                        if (!TryAppendArrayArguments(blob, ref position, desc, elementTypeSpecified, ref last))
                        {
                            return false;
                        }

                        desc.Append('}');
                    }

                    break;
                case UnmanagedType.SafeArray:
                    if (position < length)
                    {
                        if (!TryReadCompressed(blob, ref position, out last))
                        {
                            return false;
                        }

                        desc.Append($"{{SafeArraySubType(VT): {last}, ");
                        desc.Append(position < length ? $"ElementTypeName: {ReadPackedString(blob, ref position)}}}" : "ElementTypeName: }");
                    }

                    break;
                case UnmanagedType.CustomMarshaler:
                    desc.Append($"{{Typelib: {ReadPackedString(blob, ref position)}, ");
                    desc.Append($"Native: {ReadPackedString(blob, ref position)}, ");
                    desc.Append($"Marshaler: {ReadPackedString(blob, ref position)}, ");
                    desc.Append("Cookie: ");
                    AppendCookie(blob, ref position, desc);
                    desc.Append('}');
                    break;
            }

            description = desc.ToString();
            return true;
        }

        /// <summary>The SizeParamIndex, SizeParamMultiplier and SizeConst of an array, as far as they are present.</summary>
        private static bool TryAppendArrayArguments(ReadOnlySpan<byte> blob, ref uint position, StringBuilder desc, bool elementTypeSpecified, ref uint last)
        {
            uint length = (uint)blob.Length;
            if (position >= length)
            {
                return true;
            }

            if (elementTypeSpecified)
            {
                desc.Append(", ");
            }

            if (!TryReadCompressed(blob, ref position, out last))
            {
                return false;
            }

            desc.Append($"SizeParamIndex: {last}");
            if (position >= length)
            {
                return true;
            }

            if (!TryReadCompressed(blob, ref position, out last))
            {
                return false;
            }

            desc.Append($", SizeParamMultiplier: {last}");
            if (position >= length)
            {
                return true;
            }

            if (!TryReadCompressed(blob, ref position, out last))
            {
                return false;
            }

            desc.Append($", SizeConst: {last}");
            return true;
        }

        /// <summary>The cookie of a custom marshaler, with its NULs but the last shown as \0.</summary>
        private static void AppendCookie(ReadOnlySpan<byte> blob, ref uint position, StringBuilder desc)
        {
            uint length = ReadPackedLength(blob, ref position);
            if (length == 0)
            {
                return;
            }

            List<byte> bytes = new();
            for (uint i = 0; i < length - 1; i++, position++)
            {
                byte c = ByteAt(blob, position);
                if (c == 0)
                {
                    bytes.Add((byte)'\\');
                    bytes.Add((byte)'0');
                }
                else
                {
                    bytes.Add(c);
                }
            }

            bytes.Add(ByteAt(blob, position));
            position++;
            desc.Append(Encoding.Latin1.GetString(bytes.ToArray()));
        }

        private void DisplayPinvokeInfo(MethodDefinition m)
        {
            MethodImport import = m.GetImport();
            if (import.Module.IsNil && import.Name.IsNil && import.Attributes == 0)
            {
                // The method has no ImplMap row.
                return;
            }

            MethodImportAttributes flags = import.Attributes;
            WriteLine("\t\tPinvoke Map Data:");
            WriteLine($"\t\tEntry point:      {_md.GetString(import.Name)}");
            WriteLine($"\t\tModule ref:       {Token(import.Module):x8}");
            StringBuilder sb = new();
            AppendFlag(sb, (flags & MethodImportAttributes.ExactSpelling) != 0, "NoMangle");
            MethodImportAttributes charSet = flags & MethodImportAttributes.CharSetMask;
            AppendFlag(sb, charSet == MethodImportAttributes.None, "CharSetNotSpec");
            AppendFlag(sb, charSet == MethodImportAttributes.CharSetAnsi, "CharSetAnsi");
            AppendFlag(sb, charSet == MethodImportAttributes.CharSetUnicode, "CharSetUnicode");
            AppendFlag(sb, charSet == MethodImportAttributes.CharSetAuto, "CharSetAuto");
            AppendFlag(sb, (flags & MethodImportAttributes.SetLastError) != 0, "SupportsLastError");
            MethodImportAttributes callConv = flags & MethodImportAttributes.CallingConventionMask;
            AppendFlag(sb, callConv == MethodImportAttributes.CallingConventionWinApi, "CallConvWinapi");
            AppendFlag(sb, callConv == MethodImportAttributes.CallingConventionCDecl, "CallConvCdecl");
            AppendFlag(sb, callConv == MethodImportAttributes.CallingConventionStdCall, "CallConvStdcall");
            AppendFlag(sb, callConv == MethodImportAttributes.CallingConventionThisCall, "CallConvThiscall");
            AppendFlag(sb, callConv == MethodImportAttributes.CallingConventionFastCall, "CallConvFastcall");
            MethodImportAttributes bestFit = flags & MethodImportAttributes.BestFitMappingMask;
            AppendFlag(sb, bestFit == MethodImportAttributes.BestFitMappingEnable, "BestFitEnabled");
            AppendFlag(sb, bestFit == MethodImportAttributes.BestFitMappingDisable, "BestFitDisabled");
            AppendFlag(sb, bestFit == MethodImportAttributes.None, "BestFitUseAssem");
            MethodImportAttributes throwOnUnmappable = flags & MethodImportAttributes.ThrowOnUnmappableCharMask;
            AppendFlag(sb, throwOnUnmappable == MethodImportAttributes.ThrowOnUnmappableCharEnable, "ThrowOnUnmappableCharEnabled");
            AppendFlag(sb, throwOnUnmappable == MethodImportAttributes.ThrowOnUnmappableCharDisable, "ThrowOnUnmappableCharDisabled");
            AppendFlag(sb, throwOnUnmappable == MethodImportAttributes.None, "ThrowOnUnmappableCharUseAssem");
            WriteLine($"\t\tMapping flags:    {NoneIfEmpty(sb)} ({(uint)flags:x8})");
        }

        /// <summary>The names of the element types, indexed by <see cref="SignatureTypeCode"/> value, up to CMOD_OPT.</summary>
        private static readonly string[] s_elementTypeNames =
        [
            "End", "Void", "Boolean", "Char", "I1", "UI1", "I2", "UI2", "I4", "UI4", "I8", "UI8", "R4", "R8", "String", "Ptr",
            "ByRef", "ValueClass", "Class", "Var", "MDArray", "GenericInst", "TypedByRef", "VALUEARRAY", "I", "U", "R", "FNPTR",
            "Object", "SZArray", "MVar", "CMOD_REQD", "CMOD_OPT",
        ];

        /// <summary>The names of the calling conventions, indexed by the kind bits of the signature header.</summary>
        private static readonly string[] s_callingConventionNames =
        [
            "[DEFAULT]", "[C]", "[STDCALL]", "[THISCALL]", "[FASTCALL]", "[VARARG]", "[FIELD]", "[LOCALSIG]", "[PROPERTY]",
            "[UNMANAGED]", "[GENERICINST]", "[NATIVEVARARG]", "[INVALID]", "[INVALID]", "[INVALID]", "[INVALID]",
        ];

        /// <summary>The calling convention bits of a signature header read as a compressed integer.</summary>
        private static uint KindBits(uint header) => header & SignatureHeader.CallingConventionOrKindMask;

        private static bool HasAttribute(uint header, SignatureAttributes attribute) => (header & (uint)attribute) != 0;

        /// <summary>The position and remaining size of the signature that <see cref="DisplaySignature"/> walks.</summary>
        private struct SignatureCursor
        {
            /// <summary>The position in the signature.</summary>
            public uint Position;

            /// <summary>The bytes left after the position.</summary>
            public uint Remaining;

            /// <summary>The size of the last element read.</summary>
            public uint LastSize;

            /// <summary>Whether an element type could not be read.</summary>
            public bool Failed;

            /// <summary>Moves past the last element read; false if it does not fit in the signature.</summary>
            public bool Advance()
            {
                if (LastSize > Remaining)
                {
                    return false;
                }

                Position += LastSize;
                Remaining -= LastSize;
                return true;
            }
        }

        /// <summary>
        /// Shows the calling convention, the types and the arguments of a signature, then, with HEX or when the signature
        /// is malformed, its bytes.
        /// </summary>
        private void DisplaySignature(ReadOnlySpan<byte> sig, string prefix)
        {
            SignatureCursor cursor = new() { Remaining = (uint)sig.Length };
            _sigBuf.Clear();
            if (DisplaySignatureElements(sig, prefix, ref cursor))
            {
                cursor.LastSize = 0;
            }

            bool dumpBytes = true;
            if ((_options & MetadataDumpOptions.MoreHex) != 0 || cursor.Remaining != 0)
            {
                if (cursor.LastSize > cursor.Remaining)
                {
                    WriteLine("\tERROR IN SIGNATURE:  Signature should be larger.");
                }
                else if (cursor.LastSize < cursor.Remaining)
                {
                    Write($"\tERROR IN SIGNATURE:  Not all of signature blob was consumed.  {cursor.Remaining} byte(s) remain");
                    if (cursor.Remaining < 4)
                    {
                        Write(": ");
                        StringBuilder sb = new();
                        for (; cursor.Remaining != 0; ++cursor.Position, --cursor.Remaining)
                        {
                            sb.Append($"{ByteAt(sig, cursor.Position):x2} ");
                        }

                        Write(sb.ToString());
                        dumpBytes = false;
                    }

                    WriteLine("");
                }

                if (dumpBytes)
                {
                    DumpHex($"{prefix}\t\tSignature ", sig, false, 24);
                }
            }

            if (cursor.Failed)
            {
                throw new DumpAbortedException("ERROR!! Bad signature blob value!");
            }
        }

        /// <summary>The elements of <see cref="DisplaySignature"/>; false if it stops early.</summary>
        private bool DisplaySignatureElements(ReadOnlySpan<byte> sig, string prefix, ref SignatureCursor cursor)
        {
            cursor.LastSize = Uncompress(sig, 0, out uint header);
            WriteLine($"{prefix}\t\tCallCnvntn: {s_callingConventionNames[KindBits(header)]}");
            if (!cursor.Advance())
            {
                return false;
            }

            if (HasAttribute(header, SignatureAttributes.Instance))
            {
                WriteLine($"{prefix}\t\thasThis ");
            }

            if (HasAttribute(header, SignatureAttributes.ExplicitThis))
            {
                WriteLine($"{prefix}\t\texplicit ");
            }

            if (HasAttribute(header, SignatureAttributes.Generic))
            {
                WriteLine($"{prefix}\t\tgeneric ");
            }

            _sigBuf.Clear();
            if (KindBits(header) == (uint)SignatureKind.Field)
            {
                if (!TryDisplayElementType(sig, ref cursor, $"{prefix}\t\tField type: "))
                {
                    return false;
                }

                return true;
            }

            if (HasAttribute(header, SignatureAttributes.Generic))
            {
                cursor.LastSize = Uncompress(sig, cursor.Position, out uint typeArity);
                if (!cursor.Advance())
                {
                    return false;
                }

                WriteLine($"{prefix}\t\tType Arity:{typeArity} ");
            }

            cursor.LastSize = Uncompress(sig, cursor.Position, out uint argCount);
            if (!cursor.Advance())
            {
                return false;
            }

            // The whole header is compared: local and instantiation signatures have no return type.
            if (header != (uint)SignatureKind.LocalVariables && header != (uint)SignatureKind.MethodSpecification)
            {
                if (!TryDisplayElementType(sig, ref cursor, $"{prefix}\t\tReturnType:"))
                {
                    return false;
                }
            }

            WriteLine(cursor.Remaining != 0 ? $"{prefix}\t\t{argCount} Arguments" : $"{prefix}\t\tNo arguments.");

            uint i = 0;
            while (i < argCount && cursor.Remaining > 0)
            {
                ++i;
                _sigBuf.Clear();
                if (!TryDisplayElementType(sig, ref cursor, $"{prefix}\t\t\tArgument #{i}: "))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Shows the label and the element type at the cursor and moves past it; false if the signature ends.</summary>
        private bool TryDisplayElementType(ReadOnlySpan<byte> sig, ref SignatureCursor cursor, string label)
        {
            if (!GetOneElementType(sig, cursor.Position, cursor.Remaining, ref cursor.LastSize))
            {
                cursor.Failed = true;
                return false;
            }

            WriteLine($"{label}{_sigBuf}");
            return cursor.Advance();
        }

        /// <summary>
        /// Appends the element type at <paramref name="start"/> to <see cref="_sigBuf"/>; false if it cannot be read. The
        /// size is not set when the element type is not recognized at all.
        /// </summary>
        /// <remarks>
        /// The error handling is part of the output: a nested element type that cannot be read ends its enclosing one,
        /// which is still shown as far as it was read.
        /// </remarks>
        private bool GetOneElementType(ReadOnlySpan<byte> sig, uint start, uint length, ref uint size)
        {
            uint read = 0;
            bool? ok = AppendElementType(sig, start, length, ref read);
            if (ok is null)
            {
                return false;
            }

            size = read;
            return ok.Value && read <= length;
        }

        /// <summary>
        /// The element type of <see cref="GetOneElementType"/>: true if read (as far as possible), false if invalid, null if
        /// not recognized.
        /// </summary>
        private bool? AppendElementType(ReadOnlySpan<byte> sig, uint start, uint length, ref uint read)
        {
            uint size = Uncompress(sig, start, out uint code);
            read += size;

            if (HasCode(code, SignatureTypeCode.Modifier))
            {
                if (code == (uint)SignatureTypeCode.Sentinel)
                {
                    _sigBuf.Append("<ELEMENT_TYPE_SENTINEL>");
                }
                else if (code == (uint)SignatureTypeCode.Pinned)
                {
                    _sigBuf.Append("PINNED");
                }
                else
                {
                    return false;
                }

                AppendNestedElementType(sig, start, length, ref read);
                return true;
            }

            if (code >= (uint)s_elementTypeNames.Length)
            {
                return false;
            }

            while (code == (uint)SignatureTypeCode.Pointer || code == (uint)SignatureTypeCode.ByReference)
            {
                _sigBuf.Append($" {s_elementTypeNames[code]}");
                size = Uncompress(sig, start + read, out code);
                read += size;
            }

            _sigBuf.Append(' ');
            if (code >= (uint)s_elementTypeNames.Length)
            {
                return false;
            }

            _sigBuf.Append(s_elementTypeNames[code]);
            switch ((SignatureTypeCode)code)
            {
                case < SignatureTypeCode.Pointer:
                case SignatureTypeCode.TypedReference:
                case SignatureTypeCode.Object:
                case SignatureTypeCode.IntPtr:
                case SignatureTypeCode.UIntPtr:
                    return true;

                case ValueTypeTypeCode:
                case ClassTypeCode:
                case SignatureTypeCode.RequiredModifier:
                case SignatureTypeCode.OptionalModifier:
                {
                    size = UncompressToken(sig, start + read, out int token);
                    read += size;
                    if (HasTokenKind(token, HandleKind.TypeDefinition) || HasTokenKind(token, HandleKind.TypeReference))
                    {
                        _sigBuf.Append($" {TypeDefOrRefName(MetadataTokens.EntityHandle(token))}");
                    }
                    else
                    {
                        _sigBuf.Append($" {token,8:x}");
                    }

                    if ((SignatureTypeCode)code is SignatureTypeCode.RequiredModifier or SignatureTypeCode.OptionalModifier)
                    {
                        AppendNestedElementType(sig, start, length, ref read);
                    }

                    return true;
                }

                case SignatureTypeCode.SZArray:
                    AppendNestedElementType(sig, start, length, ref read);
                    return true;

                case SignatureTypeCode.GenericTypeInstance:
                {
                    if (!AppendNestedElementType(sig, start, length, ref read))
                    {
                        return true;
                    }

                    size = Uncompress(sig, start + read, out uint argCount);
                    read += size;
                    _sigBuf.Append('<');
                    if (!AppendNestedElementTypes(sig, start, length, ref read, argCount))
                    {
                        return true;
                    }

                    _sigBuf.Append('>');
                    return true;
                }

                case SignatureTypeCode.GenericTypeParameter:
                case SignatureTypeCode.GenericMethodParameter:
                {
                    size = Uncompress(sig, start + read, out uint index);
                    read += size;
                    _sigBuf.Append($"{((SignatureTypeCode)code == SignatureTypeCode.GenericTypeParameter ? "!" : "!!")}{(int)index}");
                    return true;
                }

                case SignatureTypeCode.FunctionPointer:
                {
                    size = Uncompress(sig, start + read, out uint header);
                    read += size;
                    if (HasAttribute(header, SignatureAttributes.ExplicitThis))
                    {
                        _sigBuf.Append(" explicit");
                    }

                    if (HasAttribute(header, SignatureAttributes.Instance))
                    {
                        _sigBuf.Append(" hasThis");
                    }

                    _sigBuf.Append($" {s_callingConventionNames[KindBits(header)]}");
                    size = Uncompress(sig, start + read, out uint argCount);
                    read += size;
                    if (!AppendNestedElementType(sig, start, length, ref read))
                    {
                        return true;
                    }

                    _sigBuf.Append('(');
                    if (!AppendNestedElementTypes(sig, start, length, ref read, argCount))
                    {
                        return true;
                    }

                    _sigBuf.Append(" )");
                    return true;
                }

                case SignatureTypeCode.Array:
                    AppendArrayShape(sig, start, length, ref read);
                    return true;

                default:
                    return null;
            }
        }

        private static bool HasCode(uint code, SignatureTypeCode bit) => (code & (uint)bit) != 0;

        /// <summary>Appends the nested element type and moves past it; false (without moving) if it cannot be read.</summary>
        private bool AppendNestedElementType(ReadOnlySpan<byte> sig, uint start, uint length, ref uint read)
        {
            uint size = 0;
            if (!GetOneElementType(sig, start + read, length - read, ref size))
            {
                return false;
            }

            read += size;
            return true;
        }

        /// <summary>Appends a comma-separated list of nested element types; false if one cannot be read or the signature ends.</summary>
        private bool AppendNestedElementTypes(ReadOnlySpan<byte> sig, uint start, uint length, ref uint read, uint count)
        {
            while (count > 0)
            {
                if (read > length || !AppendNestedElementType(sig, start, length, ref read))
                {
                    return false;
                }

                --count;
                if (count > 0)
                {
                    _sigBuf.Append(',');
                }
            }

            return true;
        }

        /// <summary>The element type, rank, sizes and lower bounds of an array (ECMA-335 II.23.2.13).</summary>
        private void AppendArrayShape(ReadOnlySpan<byte> sig, uint start, uint length, ref uint read)
        {
            if (!AppendNestedElementType(sig, start, length, ref read))
            {
                return;
            }

            uint size = Uncompress(sig, start + read, out uint rank);
            read += size;
            _sigBuf.Append($" {(int)rank}");
            if (rank == 0)
            {
                return;
            }

            size = Uncompress(sig, start + read, out uint sizeCount);
            read += size;
            _sigBuf.Append($" {(int)sizeCount}");
            for (; sizeCount != 0; sizeCount--)
            {
                size = Uncompress(sig, start + read, out uint arraySize);
                _sigBuf.Append($" {(int)arraySize}");
                read += size;
            }

            size = Uncompress(sig, start + read, out uint lowerBoundCount);
            read += size;
            _sigBuf.Append($" {(int)lowerBoundCount}");
            for (; lowerBoundCount != 0; lowerBoundCount--)
            {
                size = UncompressSignedInt(sig, start + read, out int lowerBound);
                _sigBuf.Append(InvariantCulture, $" {lowerBound}");
                read += size;
            }
        }

        /// <summary>
        /// The calling convention keywords of <see cref="PrettyPrintSignature(ReadOnlySpan{byte}, string)"/>, indexed by the
        /// kind bits of the signature header; null for an invalid one.
        /// </summary>
        private static readonly string?[] s_callingConventionKeywords =
        [
            "", "unmanaged cdecl ", "unmanaged stdcall ", "unmanaged thiscall ", "unmanaged fastcall ", "vararg ",
            "<error> ", "<error> ", "", "", "", "native vararg ", null,
        ];

        /// <summary>The text of a member signature with the member name, as shown with the custom attribute constructors.</summary>
        private string PrettyPrintSignature(ReadOnlySpan<byte> sig, string name)
        {
            StringBuilder builder = new();
            long p = 0;
            PrettyPrintSignature(sig, ref p, sig.Length, name, builder);
            return builder.ToString();
        }

        /// <summary>
        /// Appends the signature at <paramref name="p"/> and moves past it. Reading past <paramref name="end"/> reads zeros;
        /// unknown element types print nothing.
        /// </summary>
        private void PrettyPrintSignature(ReadOnlySpan<byte> sig, ref long p, long end, string name, StringBuilder builder)
        {
            uint header = ReadCompressedUnchecked(sig, ref p);
            if (KindBits(header) == (uint)SignatureKind.Field)
            {
                PrettyPrintType(sig, ref p, end, builder);
                if (name.Length != 0)
                {
                    builder.Append($" {name}");
                }

                return;
            }

            if (HasAttribute(header, SignatureAttributes.Instance))
            {
                builder.Append("instance ");
            }

            if (HasAttribute(header, SignatureAttributes.Generic))
            {
                builder.Append("generic ");
                ReadCompressedUnchecked(sig, ref p);
            }

            if (KindBits(header) < s_callingConventionKeywords.Length)
            {
                builder.Append(s_callingConventionKeywords[KindBits(header)] ?? throw new DumpAbortedException("PrettyPrintSig"));
            }

            uint argCount = ReadCompressedUnchecked(sig, ref p);
            PrettyPrintType(sig, ref p, end, builder);
            if (name.Length != 0)
            {
                builder.Append($" {name}");
            }

            builder.Append('(');
            bool needComma = false;
            while (argCount != 0 && p < end)
            {
                if (needComma)
                {
                    builder.Append(',');
                }

                if (ByteAt(sig, p) == (byte)SignatureTypeCode.Sentinel)
                {
                    builder.Append("...");
                    p++;
                }
                else
                {
                    PrettyPrintType(sig, ref p, end, builder);
                    --argCount;
                }

                needComma = true;
            }

            builder.Append(')');
        }

        private void PrettyPrintType(ReadOnlySpan<byte> sig, ref long p, long end, StringBuilder builder)
        {
            SignatureTypeCode code = (SignatureTypeCode)ByteAt(sig, p++);
            string? keyword = code switch
            {
                SignatureTypeCode.Void => "void",
                SignatureTypeCode.Boolean => "bool",
                SignatureTypeCode.Char => "wchar",
                SignatureTypeCode.SByte => "int8",
                SignatureTypeCode.Byte => "unsigned int8",
                SignatureTypeCode.Int16 => "int16",
                SignatureTypeCode.UInt16 => "unsigned int16",
                SignatureTypeCode.Int32 => "int32",
                SignatureTypeCode.UInt32 => "unsigned int32",
                SignatureTypeCode.Int64 => "int64",
                SignatureTypeCode.UInt64 => "unsigned int64",
                SignatureTypeCode.Single => "float32",
                SignatureTypeCode.Double => "float64",
                SignatureTypeCode.UIntPtr => "unsigned int",
                SignatureTypeCode.IntPtr => "int",
                SignatureTypeCode.Object => "class System.Object",
                SignatureTypeCode.String => "class System.String",
                SignatureTypeCode.TypedReference => "refany",
                _ when code == SignatureTypeCode.CanonZapSig => "class System.__Canon",
                _ => null,
            };
            if (keyword is not null)
            {
                builder.Append(keyword);
                return;
            }

            switch (code)
            {
                case ValueTypeTypeCode:
                case ClassTypeCode:
                {
                    int token = TypeDefOrRefOrSpecToken(ReadCompressedUnchecked(sig, ref p));
                    builder.Append(code == ValueTypeTypeCode ? "value class " : "class ");
                    builder.Append(HasTokenKind(token, HandleKind.TypeDefinition) || HasTokenKind(token, HandleKind.TypeReference)
                        ? TypeDefOrRefFullName(MetadataTokens.EntityHandle(token)) ?? ""
                        : "<UNKNOWN>");
                    break;
                }

                case SignatureTypeCode.SZArray:
                    PrettyPrintType(sig, ref p, end, builder);
                    builder.Append("[]");
                    break;
                case SignatureTypeCode.Array:
                    PrettyPrintArrayShape(sig, ref p, end, builder);
                    break;
                case SignatureTypeCode.GenericMethodParameter:
                    builder.Append($"!!{(int)ReadCompressedUnchecked(sig, ref p)}");
                    break;
                case SignatureTypeCode.GenericTypeParameter:
                    builder.Append($"!{(int)ReadCompressedUnchecked(sig, ref p)}");
                    break;
                case SignatureTypeCode.GenericTypeInstance:
                {
                    PrettyPrintType(sig, ref p, end, builder);
                    uint count = ReadCompressedUnchecked(sig, ref p);
                    builder.Append('<');
                    for (uint i = 0; i < count; i++)
                    {
                        if (i > 0)
                        {
                            builder.Append(',');
                        }

                        PrettyPrintType(sig, ref p, end, builder);
                    }

                    builder.Append('>');
                    break;
                }

                case SignatureTypeCode.FunctionPointer:
                    // COMPAT: the text so far is replaced by the method signature, without "fnptr" or a name.
                    builder.Clear();
                    PrettyPrintSignature(sig, ref p, end, "", builder);
                    break;
                case SignatureTypeCode.Pinned:
                    PrettyPrintType(sig, ref p, end, builder);
                    builder.Append(" pinned");
                    break;
                case SignatureTypeCode.Pointer:
                    PrettyPrintType(sig, ref p, end, builder);
                    builder.Append('*');
                    break;
                case SignatureTypeCode.ByReference:
                    PrettyPrintType(sig, ref p, end, builder);
                    builder.Append('&');
                    break;
                case var _ when code == SignatureTypeCode.ModuleZapSig:
                {
                    uint module = ReadCompressedUnchecked(sig, ref p);
                    int token = TypeDefOrRefOrSpecToken(ReadCompressedUnchecked(sig, ref p));
                    builder.Append($"[module#{(int)module}, token#{token:X8}]");
                    break;
                }

                case var _ when code == SignatureTypeCode.NativeValueTypeZapSig:
                    builder.Append("native ");
                    PrettyPrintType(sig, ref p, end, builder);
                    break;
            }
        }

        /// <summary>The element type and the bounds of an array: "[lower...upper]" for each dimension with both.</summary>
        private void PrettyPrintArrayShape(ReadOnlySpan<byte> sig, ref long p, long end, StringBuilder builder)
        {
            PrettyPrintType(sig, ref p, end, builder);
            uint rank = ReadCompressedUnchecked(sig, ref p);
            if (rank == 0)
            {
                builder.Append("[??]");
                return;
            }

            int[] lowerBounds = new int[rank];
            int[] sizes = new int[rank];
            uint sizeCount = ReadCompressedUnchecked(sig, ref p);
            for (uint i = 0; i < sizeCount; i++)
            {
                uint size = ReadCompressedUnchecked(sig, ref p);
                if (i < rank)
                {
                    sizes[i] = (int)size;
                }
            }

            // COMPAT: the lower bounds are read as unsigned values.
            uint lowerBoundCount = ReadCompressedUnchecked(sig, ref p);
            for (uint i = 0; i < lowerBoundCount; i++)
            {
                uint lowerBound = ReadCompressedUnchecked(sig, ref p);
                if (i < rank)
                {
                    lowerBounds[i] = (int)lowerBound;
                }
            }

            builder.Append('[');
            for (uint i = 0; i < rank; i++)
            {
                if (sizes[i] != 0 && lowerBounds[i] != 0)
                {
                    // COMPAT: the upper bound is one more than the last index.
                    builder.Append(InvariantCulture, $"{lowerBounds[i]}...{lowerBounds[i] + sizes[i] + 1}");
                }

                if (i < rank - 1)
                {
                    builder.Append(',');
                }
            }

            builder.Append(']');
        }

        private void DisplayTypeRefs()
        {
            int n = 1;
            foreach (TypeReferenceHandle h in _md.TypeReferences)
            {
                int token = Token(h);
                WriteLine($"TypeRef #{n++} ({token:x8})");
                WriteLine(Dashes);
                EntityHandle scope = _md.GetTypeReference(h).ResolutionScope;
                string name = TypeDefOrRefFullName(h)!;
                WriteLine($"Token:             0x{token:x8}");
                WriteLine($"ResolutionScope:   0x{Token(scope):x8}");
                WriteLine($"TypeRefName:       {name}");
                DisplayCustomAttributes(h, "\t");
                DisplayMemberRefs(h, "");
                WriteLine("");
            }
        }

        private void DisplayTypeSpecs()
        {
            int count = _md.GetTableRowCount(TableIndex.TypeSpec);
            for (int row = 1; row <= count; row++)
            {
                TypeSpecificationHandle h = MetadataTokens.TypeSpecificationHandle(row);
                WriteLine($"TypeSpec #{row} ({Token(h):x8})");
                WriteLine(Dashes);
                DisplayTypeSpecInfo(h, "");
                DisplayMemberRefs(h, "");
                WriteLine("");
            }
        }

        private void DisplayTypeSpecInfo(TypeSpecificationHandle h, string prefix)
        {
            _sigBuf.Clear();
            ReadOnlySpan<byte> sig = BlobBytes(_md.GetTypeSpecification(h).Signature);
            uint size = 0;
            if (!GetOneElementType(sig, 0, (uint)sig.Length, ref size))
            {
                return;
            }

            WriteLine($"{prefix}\tTypeSpec :{_sigBuf}");
            if ((_options & MetadataDumpOptions.MoreHex) != 0)
            {
                DumpHex($"{prefix}\tSignature", sig, false, 24);
            }
        }

        private void DisplayMethodSpecs()
        {
            int count = _md.GetTableRowCount(TableIndex.MethodSpec);
            for (int row = 1; row <= count; row++)
            {
                MethodSpecificationHandle h = MetadataTokens.MethodSpecificationHandle(row);
                WriteLine($"MethodSpec #{row} ({Token(h):x8})");
                MethodSpecification spec = _md.GetMethodSpecification(h);
                WriteLine($"\tParent   : 0x{Token(spec.Method):x8}");
                DisplaySignature(BlobBytes(spec.Signature), "");
                WriteLine("");
            }
        }

        private void DisplayModuleRefs()
        {
            int count = _md.GetTableRowCount(TableIndex.ModuleRef);
            for (int row = 1; row <= count; row++)
            {
                ModuleReferenceHandle h = MetadataTokens.ModuleReferenceHandle(row);
                int token = Token(h);
                WriteLine($"ModuleRef #{row} ({token:x8})");
                WriteLine(Dashes);
                WriteLine($"\t\tModuleRef: ({token:x8}) {_md.GetString(_md.GetModuleReference(h).Name)}: ");
                DisplayCustomAttributes(h, "\t\t");
                DisplayMemberRefs(h, "");
                WriteLine("");
            }
        }

        private void DisplaySignatures()
        {
            int count = _md.GetTableRowCount(TableIndex.StandAloneSig);
            for (int row = 1; row <= count; row++)
            {
                StandaloneSignatureHandle h = MetadataTokens.StandaloneSignatureHandle(row);
                WriteLine($"Signature #{row} ({AlternateHex08((uint)Token(h))})");
                WriteLine(Dashes);
                ReadOnlySpan<byte> sig = BlobBytes(_md.GetStandaloneSignature(h).Signature);
                if (sig.Length != 0)
                {
                    DisplaySignature(sig, "");
                }
                else
                {
                    WriteLine("\t\tERROR: no valid signature ");
                }

                WriteLine("");
            }
        }

        private void DisplayAssembly()
        {
            DisplayAssemblyInfo();
            DisplayAssemblyRefs();
            DisplayFiles();
            DisplayExportedTypes();
            DisplayManifestResources();
        }

        private void DisplayAssemblyMetadata(Version version, string locale)
        {
            WriteLine($"\tVersion: {version.Major}.{version.Minor}.{version.Build}.{version.Revision}");
            WriteLine($"\tMajor Version: 0x{version.Major:x8}");
            WriteLine($"\tMinor Version: 0x{version.Minor:x8}");
            WriteLine($"\tBuild Number: 0x{version.Build:x8}");
            WriteLine($"\tRevision Number: 0x{version.Revision:x8}");
            WriteLine($"\tLocale: {(locale.Length != 0 ? locale : "<null>")}");
        }

        private static string AssemblyFlagsText(AssemblyFlags flags)
        {
            StringBuilder sb = new();
            AppendFlag(sb, (flags & AssemblyFlags.PublicKey) != 0, "PublicKey");
            AppendFlag(sb, (flags & AssemblyFlags.Retargetable) != 0, "Retargetable");
            AppendFlag(sb, (flags & AssemblyFlags.ContentTypeMask) == AssemblyFlags.WindowsRuntime, "WindowsRuntime");
            return NoneIfEmpty(sb);
        }

        private void DisplayAssemblyInfo()
        {
            if (_md.GetTableRowCount(TableIndex.Assembly) == 0)
            {
                return;
            }

            AssemblyDefinition asm = _md.GetAssemblyDefinition();
            WriteLine("Assembly");
            WriteLine(Dashes);
            WriteLine($"\tToken: 0x{Token(EntityHandle.AssemblyDefinition):x8}");
            WriteLine($"\tName : {_md.GetString(asm.Name)}");
            DumpHex("\tPublic Key    ", BlobBytes(asm.PublicKey), false, 24);
            WriteLine($"\tHash Algorithm : 0x{(uint)asm.HashAlgorithm:x8}");
            DisplayAssemblyMetadata(asm.Version, _md.GetString(asm.Culture));
            WriteLine($"\tFlags : {AssemblyFlagsText(asm.Flags)} ({(uint)asm.Flags:x8})");
            DisplayCustomAttributes(EntityHandle.AssemblyDefinition, "\t");
            DisplayPermissions(asm.GetDeclarativeSecurityAttributes(), "\t");
            WriteLine("");
        }

        private void DisplayAssemblyRefs()
        {
            int n = 1;
            foreach (AssemblyReferenceHandle h in _md.AssemblyReferences)
            {
                int token = Token(h);
                WriteLine($"AssemblyRef #{n++} ({token:x8})");
                WriteLine(Dashes);
                WriteLine($"\tToken: 0x{token:x8}");
                AssemblyReference asmRef = _md.GetAssemblyReference(h);
                DumpHex("\tPublic Key or Token", BlobBytes(asmRef.PublicKeyOrToken), false, 24);
                WriteLine($"\tName: {_md.GetString(asmRef.Name)}");
                DisplayAssemblyMetadata(asmRef.Version, _md.GetString(asmRef.Culture));
                DumpHex("\tHashValue Blob", BlobBytes(asmRef.HashValue), false, 24);
                WriteLine($"\tFlags: {AssemblyFlagsText(asmRef.Flags)} ({(uint)asmRef.Flags:x8})");
                DisplayCustomAttributes(h, "\t");
                WriteLine("");
                WriteLine("");
            }
        }

        private void DisplayFiles()
        {
            int n = 1;
            foreach (AssemblyFileHandle h in _md.AssemblyFiles)
            {
                int token = Token(h);
                WriteLine($"File #{n++} ({token:x8})");
                WriteLine(Dashes);
                WriteLine($"\tToken: 0x{token:x8}");
                AssemblyFile f = _md.GetAssemblyFile(h);
                WriteLine($"\tName : {_md.GetString(f.Name)}");
                DumpHex("\tHashValue Blob ", BlobBytes(f.HashValue), false, 24);
                // The flags: ffContainsNoMetaData (1) or ffContainsMetaData (0).
                WriteLine($"\tFlags : {(f.ContainsMetadata ? "[ContainsMetaData] " : "[ContainsNoMetaData] ")} ({(f.ContainsMetadata ? 0 : 1):x8})");
                DisplayCustomAttributes(h, "\t");
                WriteLine("");
                WriteLine("");
            }
        }

        private void DisplayExportedTypes()
        {
            int n = 1;
            foreach (ExportedTypeHandle h in _md.ExportedTypes)
            {
                int token = Token(h);
                WriteLine($"ExportedType #{n++} ({token:x8})");
                WriteLine(Dashes);
                WriteLine($"\tToken: 0x{token:x8}");
                ExportedType e = _md.GetExportedType(h);
                WriteLine($"\tName: {FullName(_md.GetString(e.Namespace), _md.GetString(e.Name))}");
                WriteLine($"\tImplementation token: 0x{Token(e.Implementation):x8}");
                WriteLine($"\tTypeDef token: 0x{e.GetTypeDefinitionId():x8}");
                WriteLine($"\tFlags     : {ClassFlags(e.Attributes)} ({(uint)e.Attributes:x8})");
                DisplayCustomAttributes(h, "\t");
                WriteLine("");
                WriteLine("");
            }
        }

        private void DisplayManifestResources()
        {
            int n = 1;
            foreach (ManifestResourceHandle h in _md.ManifestResources)
            {
                int token = Token(h);
                WriteLine($"ManifestResource #{n++} ({token:x8})");
                WriteLine(Dashes);
                WriteLine($"\tToken: 0x{token:x8}");
                ManifestResource res = _md.GetManifestResource(h);
                ManifestResourceAttributes flags = res.Attributes;
                WriteLine($"Name: {_md.GetString(res.Name)}");
                WriteLine($"Implementation token: 0x{Token(res.Implementation):x8}");
                WriteLine($"Offset: 0x{(uint)res.Offset:x8}");
                StringBuilder sb = new();
                AppendFlag(sb, (flags & ManifestResourceAttributes.VisibilityMask) == ManifestResourceAttributes.Public, "Public");
                AppendFlag(sb, (flags & ManifestResourceAttributes.VisibilityMask) == ManifestResourceAttributes.Private, "Private");
                WriteLine($"\tFlags: {NoneIfEmpty(sb)} ({(uint)flags:x8})");
                DisplayCustomAttributes(h, "\t");
                WriteLine("");
                WriteLine("");
            }
        }

        private void DisplayUserStrings()
        {
            // Every non-empty entry is collected first; a bad entry fails the whole enumeration.
            List<(UserStringHandle Handle, int Size, string Value)> strings = new();
            for (UserStringHandle h = _md.GetNextHandle(default(UserStringHandle)); !h.IsNil; h = _md.GetNextHandle(h))
            {
                int size = HeapEntrySize(HeapIndex.UserString, MetadataTokens.GetHeapOffset(h));
                if (size != 0)
                {
                    strings.Add((h, size, _md.GetUserString(h)));
                }
            }

            bool first = true;
            bool unprintable = false;
            foreach ((UserStringHandle h, int size, string value) in strings)
            {
                if (first)
                {
                    WriteLine("User Strings");
                    WriteLine(Dashes);
                    first = false;
                }

                // The entry is the UTF-16 text and a final byte.
                if (size % 2 == 0)
                {
                    throw new DumpAbortedException("GetUserString failed.");
                }

                Write($"{MetadataTokens.GetToken(h):x8} : ({value.Length,2}) L\"");
                for (int j = 0; j < value.Length; j++)
                {
                    char c = value[j];
                    switch (c)
                    {
                        case '\0': Write("\\0"); break;
                        case '\r': Write("\\r"); break;
                        case '\n': Write("\\n"); break;
                        case '\t': Write("\\t"); break;
                        default:
                            if (c is >= ' ' and <= '~')
                            {
                                Write(c.ToString());
                            }
                            else
                            {
                                unprintable = true;
                                Write(".");
                            }

                            break;
                    }

                    // A line break every 128 characters.
                    if (j > 0 && j % 128 == 0)
                    {
                        WriteLine("");
                    }
                }

                WriteLine("\"");
                if (unprintable)
                {
                    unprintable = false;
                    WriteLine("\t\tUser string has unprintables, hex format below:");
                    StringBuilder sb = new();
                    int k = 0;
                    for (int j = 0; j < value.Length; j++)
                    {
                        sb.Append($"{(int)value[j]:x4} ");
                        k++;
                        if (k == 16 || j == value.Length - 1)
                        {
                            WriteLine($"\t\t{sb}");
                            sb.Clear();
                            k = 0;
                        }
                    }
                }
            }
        }

        /// <summary>
        /// The method definitions without a body that nothing implements, and the global MemberRefs that no member of
        /// &lt;Module&gt; resolves.
        /// </summary>
        private void DisplayUnresolvedExternals()
        {
            Write("\nUnresolved Externals\n");
            Write("~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~\n");

            List<EntityHandle> unresolved = new();
            foreach (TypeDefinitionHandle type in _md.TypeDefinitions)
            {
                if (type == s_moduleType)
                {
                    continue;
                }

                TypeDefinition t = _md.GetTypeDefinition(type);
                bool isInterface = (t.Attributes & TypeAttributes.Interface) != 0;
                foreach (MethodDefinitionHandle h in t.GetMethods())
                {
                    MethodDefinition m = _md.GetMethodDefinition(h);
                    MethodAttributes flags = m.Attributes;
                    MethodImplAttributes implFlags = m.ImplAttributes;
                    if (isInterface && (flags & MethodAttributes.Static) == 0)
                    {
                        continue;
                    }

                    if ((implFlags & MethodImplAttributes.ForwardRef) != 0)
                    {
                        if ((flags & MethodAttributes.PinvokeImpl) != 0
                            || (implFlags & MethodImplAttributes.CodeTypeMask) == MethodImplAttributes.Runtime
                            || (implFlags & MethodImplAttributes.InternalCall) != 0
                            || (flags & MethodAttributes.Abstract) != 0)
                        {
                            continue;
                        }

                        unresolved.Add(h);
                    }
                }
            }

            // RefToDefOptimization resolves (and reparents) the global MemberRefs that match a member of <Module>.
            foreach (MemberReferenceHandle h in _md.MemberReferences)
            {
                MemberReference mr = _md.GetMemberReference(h);
                if (mr.Parent == s_moduleType && !ResolvesToModuleMember(mr))
                {
                    unresolved.Add(h);
                }
            }

            foreach (EntityHandle h in unresolved)
            {
                if (h.Kind == HandleKind.MethodDefinition)
                {
                    DisplayMethodInfo((MethodDefinitionHandle)h);
                }
                else
                {
                    DisplayMemberRefInfo((MemberReferenceHandle)h, "");
                }
            }
        }

        private bool ResolvesToModuleMember(MemberReference mr)
        {
            if (TryGetTypeDefinition(s_moduleType) is not TypeDefinition module)
            {
                return false;
            }

            string name = _md.GetString(mr.Name);
            ReadOnlySpan<byte> refSig = BlobBytes(mr.Signature);
            foreach (MethodDefinitionHandle h in module.GetMethods())
            {
                MethodDefinition m = _md.GetMethodDefinition(h);
                if (_md.GetString(m.Name) == name && BlobBytes(m.Signature).SequenceEqual(refSig))
                {
                    return true;
                }
            }

            foreach (FieldDefinitionHandle h in module.GetFields())
            {
                FieldDefinition f = _md.GetFieldDefinition(h);
                if (_md.GetString(f.Name) == name && BlobBytes(f.Signature).SequenceEqual(refSig))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Dumps the data in hex, <paramref name="bytesPerLine"/> bytes (rounded down to a multiple of 8) per line, with the
        /// printable characters if <paramref name="text"/> is set. The lines after the first are indented to the width of
        /// the prefix. Empty data still shows one line.
        /// </summary>
        private void DumpHex(string prefix, ReadOnlySpan<byte> data, bool text, int bytesPerLine)
        {
            bytesPerLine &= ~7;
            int prefixWidth = 0;
            foreach (char c in prefix)
            {
                prefixWidth = c == '\t' ? (prefixWidth + 1).AlignUp(8) : prefixWidth + 1;
            }

            string? linePrefix = prefix;
            do
            {
                StringBuilder sb = new();
                sb.Append($"{linePrefix ?? new string(' ', prefixWidth)}:");
                linePrefix = null;
                int printed = Math.Min(data.Length, bytesPerLine);
                int missing = bytesPerLine - printed;
                for (int i = 0; i < printed; i++)
                {
                    if (i % 8 == 0)
                    {
                        sb.Append(' ');
                    }

                    sb.Append($"{data[i]:x2} ");
                }

                if (text)
                {
                    if (missing != 0)
                    {
                        sb.Append(' ', missing * 3 + missing / 8);
                    }

                    sb.Append('>');
                    for (int i = 0; i < printed; i++)
                    {
                        byte b = data[i];
                        sb.Append((char)b is >= ' ' and <= '~' ? (char)b : ' ');
                    }

                    sb.Append(' ', missing).Append('<');
                }

                Write(sb.ToString());
                WriteLine("");
                data = data.Slice(printed);
            }
            while (data.Length > 0);
        }

        private void DisplayRaw()
        {
            if ((_options & MetadataDumpOptions.Csv) != 0)
            {
                DumpRawCsv();
            }

            if ((_options & (MetadataDumpOptions.Schema | MetadataDumpOptions.Header | MetadataDumpOptions.Raw | MetadataDumpOptions.Statistics)) != 0)
            {
                DumpRawTables();
            }

            if ((_options & MetadataDumpOptions.RawHeaps) != 0)
            {
                DumpHeaps();
            }
        }

        private uint BlobSize(uint offset) => (uint)_md.GetBlobReader(MetadataTokens.BlobHandle((int)offset)).Length;

        /// <summary>The stored size of a blob heap entry: the data and its compressed size.</summary>
        private static uint StoredBlobSize(uint size)
        {
            uint stored = size + 1;
            if (size > 128)
            {
                stored++;
            }

            // COMPAT: the threshold of 3-byte sizes is off.
            if (size > 16535)
            {
                stored++;
            }

            return stored;
        }

        private string RawColumn(TableIndex table, int column, int row, bool stats)
        {
            Column c = s_tables[(int)table].Columns[column];
            switch (c.Type)
            {
                case ColumnType.RowIndex:
                    return $"{ColumnTypeName(c)}[{ColumnToken(table, column, row):x}]";
                case ColumnType.CodedIndex:
                    return $"{ColumnTypeName(c)}[{ColumnToken(table, column, row):x8}]";
            }

            uint value = ColumnValue(table, column, row);
            switch (c.Type)
            {
                case ColumnType.Byte:
                    return $"{value:x2}";
                case ColumnType.Int16:
                case ColumnType.UInt16:
                    return $"{value:x4}";
                case ColumnType.Int32:
                case ColumnType.UInt32:
                    return $"{value:x8}";
                case ColumnType.String:
                {
                    string s = $"string#{value:x}";
                    if (stats && value != 0)
                    {
                        int length = TryGetStringBytes(value, out ReadOnlySpan<byte> bytes) ? bytes.Length : 0;
                        s += $"({length + 1})";
                    }

                    return s;
                }

                case ColumnType.Guid:
                    return $"guid#{value:x}{(stats && value != 0 ? "(16)" : "")}";
                default:
                {
                    string s = $"blob#{value:x}";
                    if (stats && value != 0)
                    {
                        // COMPAT: unlike the column statistics, the thresholds apply to the size with its first length byte.
                        uint stored = BlobSize(value) + 1;
                        if (stored > 128)
                        {
                            stored++;
                        }

                        if (stored > 16535)
                        {
                            stored++;
                        }

                        s += $"({(int)stored})";
                    }

                    return s;
                }
            }
        }

        /// <summary>The heap data referenced by a column of a table.</summary>
        private uint RawColumnStatistics(TableIndex table, int column)
        {
            ColumnType type = s_tables[(int)table].Columns[column].Type;
            if (type is not (ColumnType.String or ColumnType.Guid or ColumnType.Blob))
            {
                return 0;
            }

            uint result = 0;
            int rows = _md.GetTableRowCount(table);
            for (int row = 1; row <= rows; row++)
            {
                uint value = ColumnValue(table, column, row);
                if (value == 0)
                {
                    continue;
                }

                switch (type)
                {
                    case ColumnType.String:
                        result += (uint)(TryGetStringBytes(value, out ReadOnlySpan<byte> bytes) ? bytes.Length : 0) + 1;
                        break;
                    case ColumnType.Guid:
                        result += 16;
                        break;
                    default:
                        result += StoredBlobSize(BlobSize(value));
                        break;
                }
            }

            return result;
        }

        private void DumpRawTables()
        {
            bool stats = (_options & MetadataDumpOptions.Statistics) != 0;
            bool rows = (_options & (MetadataDumpOptions.Schema | MetadataDumpOptions.Header)) == 0;
            bool schema = rows || (_options & MetadataDumpOptions.Schema) != 0;

            ReadOnlySpan<byte> metadata = MetadataBytes;
            uint versionLength = ReadUInt32(metadata, MetadataRootVersionLengthOffset);
            int header = MetadataRootVersionOffset + (int)versionLength;
            WriteLine(string.Create(InvariantCulture, $"Metadata section: 0x{ReadUInt32(metadata, 0):x8}, version: {ReadUInt16(metadata, MetadataRootMajorVersionOffset)}.{ReadUInt16(metadata, MetadataRootMinorVersionOffset)}, extra: {(int)ReadUInt32(metadata, MetadataRootReservedOffset)}, version len: {(int)versionLength}, version: {CString(metadata.Slice(MetadataRootVersionOffset))}"));
            WriteLine($"           flags: 0x{metadata[header]:x2}, streams: {ReadUInt16(metadata, header + MetadataRootStreamCountOffset)}");
            if ((_options & MetadataDumpOptions.MoreHex) != 0)
            {
                int size = header + MetadataRootStreamHeadersOffset;
                if (_streams.Count > 0)
                {
                    size = _streams[0].Offset;
                }

                DumpHex("        ", ZeroExtended(metadata, size), true, 16);
            }

            int index = 0;
            foreach (StreamHeader s in _streams)
            {
                WriteLine($"Stream {index++}: name: {s.Name}, size {s.Size}");
            }

            if (_tablesStreamOffset >= 0)
            {
                ReadOnlySpan<byte> tables = metadata.Slice(_tablesStreamOffset);
                WriteLine($"Metadata header: {tables[TablesHeaderMajorVersionOffset]}.{tables[TablesHeaderMinorVersionOffset]}, heaps: 0x{tables[TablesHeaderHeapSizesOffset]:x2}, rid: 0x{tables[TablesHeaderReservedOffset]:x2}, valid: 0x{ReadUInt64(tables, TablesHeaderValidOffset):x16}, sorted: 0x{ReadUInt64(tables, TablesHeaderSortedOffset):x16}");
                if ((_options & MetadataDumpOptions.MoreHex) != 0)
                {
                    DumpHex("        ", ZeroExtended(tables, TablesHeaderSize), true, 16);
                }
            }

            WriteLine("");

            uint strings = (uint)HeapSize(HeapIndex.String), blobs = (uint)HeapSize(HeapIndex.Blob), guids = (uint)HeapSize(HeapIndex.Guid);
            uint userStrings = (uint)HeapSize(HeapIndex.UserString);
            Write($"Strings: {strings}({AlternateHex(strings)})");
            Write($", Blobs: {blobs}({AlternateHex(blobs)})");
            Write($", Guids: {guids}({AlternateHex(guids)})");
            WriteLine($", User strings: {userStrings}({AlternateHex(userStrings)})");

            for (int i = 0; i < _tableCount; i++)
            {
                TableIndex table = (TableIndex)i;
                TableSchema def = s_tables[i];
                uint rowCount = (uint)_md.GetTableRowCount(table);
                uint rowSize = (uint)_rowSizes[i];
                uint tableSize = rowSize * rowCount;
                if (rows)
                {
                    WriteLine("=================================================");
                }

                WriteLine($"{i,2}({AlternateHex((uint)i)}): {TableName(table),-20} cRecs:{(int)rowCount,5}({AlternateHex(rowCount)}), cbRec:{(int)rowSize,3}({AlternateHex(rowSize)}), cbTable:{(int)tableSize,6}({AlternateHex(tableSize)})");
                if (!schema && !rows)
                {
                    continue;
                }

                for (int col = 0; col < def.Columns.Length; col++)
                {
                    Column column = def.Columns[col];
                    ColumnLayout layout = _columnLayouts[i][col];
                    string line = $"  col {col,2:x}:{(col == def.Key ? '*' : ' ')} {column.Name,-12} oCol:{layout.Offset,2:x}, cbCol:{layout.Size:x}, {ColumnTypeName(column),-7}";
                    if (stats)
                    {
                        uint size = RawColumnStatistics(table, col);
                        if (size != 0)
                        {
                            line += $"({(int)size})";
                        }
                    }

                    Write(line);
                    WriteLine("");
                }

                if (!rows)
                {
                    continue;
                }

                for (int row = 1; row <= (int)rowCount; row++)
                {
                    if (row == 1)
                    {
                        WriteLine("-------------------------------------------------");
                    }

                    StringBuilder sb = new();
                    sb.Append($" {row,3:x} == ");
                    for (int col = 0; col < def.Columns.Length; col++)
                    {
                        if (col != 0)
                        {
                            sb.Append(", ");
                        }

                        sb.Append($"{col}:{RawColumn(table, col, row, stats)}");
                    }

                    Write(sb.ToString());
                    WriteLine("");
                }
            }
        }

        private void DumpRawCsv()
        {
            WriteLine("Name,Size,cRecs,cbRec");
            WriteLine($"Strings,{HeapSize(HeapIndex.String)}");
            WriteLine($"Blobs,{HeapSize(HeapIndex.Blob)}");
            WriteLine($"Guids,{HeapSize(HeapIndex.Guid)}");
            for (int i = 0; i < _tableCount; i++)
            {
                int rowCount = _md.GetTableRowCount((TableIndex)i);
                int rowSize = _rowSizes[i];
                WriteLine($"{TableName((TableIndex)i)},{rowSize * rowCount},{rowCount},{rowSize}");
            }
        }

        private void DumpHeaps()
        {
            uint size = (uint)HeapSize(HeapIndex.Blob);
            WriteLine("");
            WriteLine($"Blob Heap:  {(int)size}({AlternateHex(size)}) bytes");
            BlobHandle h = default;
            do
            {
                ReadOnlySpan<byte> data = BlobBytes(h);
                DumpHex($"{MetadataTokens.GetHeapOffset(h),5:x},{data.Length,-2:x}", data, true, 16);
                h = _md.GetNextHandle(h);
            }
            while (!h.IsNil);

            size = (uint)HeapSize(HeapIndex.String);
            WriteLine("");
            WriteLine($"String Heap:  {(int)size}({AlternateHex(size)}) bytes");
            ReadOnlySpan<byte> heap = HeapBytes(HeapIndex.String);
            uint offset = 0;
            while (true)
            {
                if (!TryGetStringBytes(offset, out ReadOnlySpan<byte> s))
                {
                    s = default;
                }

                if ((_options & MetadataDumpOptions.MoreHex) != 0)
                {
                    // The entry with its terminating NUL.
                    ReadOnlySpan<byte> entry = offset < (uint)heap.Length ? heap.Slice((int)offset) : default;
                    DumpHex($"{offset:x8}", ZeroExtended(entry, s.Length + 1), true, 16);
                }
                else if (s.Length != 0)
                {
                    Write($"{offset:x8}: {Encoding.UTF8.GetString(s)}\n");
                }

                uint next = offset + (uint)s.Length + 1;
                if (next >= size)
                {
                    break;
                }

                offset = next;
            }

            WriteLine("");
            DisplayUserStrings();
        }
    }
}
