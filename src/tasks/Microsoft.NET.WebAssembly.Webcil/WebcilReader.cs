// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Immutable;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Microsoft.NET.WebAssembly.Webcil;


public sealed partial class WebcilReader : IDisposable
{
    // WISH:
    // This should be implemented in terms of System.Reflection.Internal.MemoryBlockProvider like the PEReader,
    // but the memory block classes are internal to S.R.M.

    private readonly Stream _stream;
    private WebcilHeader _header;
    private DirectoryEntry _corHeaderMetadataDirectory;
    private MetadataReaderProvider? _metadataReaderProvider;
    private ImmutableArray<WebcilSectionHeader>? _sections;

    private string? InputPath { get; }

    private readonly long _webcilInWasmOffset;

    public WebcilReader(Stream stream)
    {
        this._stream = stream;
        if (!stream.CanRead || !stream.CanSeek)
        {
            throw new ArgumentException("Stream must be readable and seekable", nameof(stream));
        }
        if (TryReadWasmWrapper(out var webcilInWasmOffset)) {
            _webcilInWasmOffset = webcilInWasmOffset;
            _stream.Seek(_webcilInWasmOffset, SeekOrigin.Begin);
        }
        if (!ReadHeader())
        {
            throw new BadImageFormatException("Stream does not contain a valid Webcil file", nameof(stream));
        }
        if (!ReadCorHeader())
        {
            throw new BadImageFormatException("Stream does not contain a valid COR header in the Webcil file", nameof(stream));
        }
    }

    public WebcilReader (Stream stream, string inputPath) : this(stream)
    {
        InputPath = inputPath;
    }

    // V0 header is 28 bytes, V1 adds a 4-byte TableBase field (32 bytes total)
    private const int V0HeaderSize = 28;
    private const int V1HeaderSize = 32;

    private unsafe bool ReadHeader()
    {
        // Read the V0 portion of the header first (28 bytes)
        WebcilHeader header = default;
        var buffer = new byte[V0HeaderSize];
        if (_stream.Read(buffer, 0, buffer.Length) != buffer.Length)
        {
            return false;
        }
        fixed (byte* p = buffer)
        {
            // Copy V0 fields only (28 bytes) into the 32-byte struct
            Buffer.MemoryCopy(p, &header, Marshal.SizeOf<WebcilHeader>(), V0HeaderSize);
        }
        if (!BitConverter.IsLittleEndian)
        {
            header.Id = BinaryPrimitives.ReverseEndianness(header.Id);
            header.VersionMajor = BinaryPrimitives.ReverseEndianness(header.VersionMajor);
            header.VersionMinor = BinaryPrimitives.ReverseEndianness(header.VersionMinor);
            header.CoffSections = BinaryPrimitives.ReverseEndianness(header.CoffSections);
            header.PeCliHeaderRva = BinaryPrimitives.ReverseEndianness(header.PeCliHeaderRva);
            header.PeCliHeaderSize = BinaryPrimitives.ReverseEndianness(header.PeCliHeaderSize);
            header.PeDebugRva = BinaryPrimitives.ReverseEndianness(header.PeDebugRva);
            header.PeDebugSize = BinaryPrimitives.ReverseEndianness(header.PeDebugSize);
        }
        if (header.Id != WebcilConstants.WEBCIL_MAGIC
            || (header.VersionMajor != 0 && header.VersionMajor != 1)
            || header.VersionMinor != WebcilConstants.WC_VERSION_MINOR)
        {
            return false;
        }
        if (header.VersionMajor >= 1)
        {
            // V1 has an additional TableBase field
            var extra = new byte[V1HeaderSize - V0HeaderSize];
            if (_stream.Read(extra, 0, extra.Length) != extra.Length)
            {
                return false;
            }
            header.TableBase = BitConverter.ToUInt32(extra, 0);
            if (!BitConverter.IsLittleEndian)
            {
                header.TableBase = BinaryPrimitives.ReverseEndianness(header.TableBase);
            }
        }
        else
        {
            header.TableBase = uint.MaxValue;
        }
        _header = header;
        return true;
    }

    private unsafe bool ReadCorHeader()
    {
        // we can't construct CorHeader because it's constructor is internal
        // but we don't care, really, we only want the metadata directory entry
        var pos = TranslateRVA(_header.PeCliHeaderRva);
        if (_stream.Seek(pos, SeekOrigin.Begin) != pos)
        {
            return false;
        }
        using var reader = new BinaryReader(_stream, System.Text.Encoding.UTF8, leaveOpen: true);
        reader.ReadInt32(); // byte count
        reader.ReadUInt16(); // major version
        reader.ReadUInt16(); // minor version
        _corHeaderMetadataDirectory = new DirectoryEntry(reader.ReadInt32(), reader.ReadInt32());
        return true;
    }

    public MetadataReaderProvider GetMetadataReaderProvider()
    {
        // FIXME threading
        if (_metadataReaderProvider == null)
        {
            long pos = TranslateRVA((uint)_corHeaderMetadataDirectory.RelativeVirtualAddress);
            if (_stream.Seek(pos, SeekOrigin.Begin) != pos)
            {
                throw new BadImageFormatException("Could not seek to metadata in ", InputPath);
            }
            _metadataReaderProvider = MetadataReaderProvider.FromMetadataStream(_stream, MetadataStreamOptions.LeaveOpen);
        }
        return _metadataReaderProvider;
    }

    public MetadataReader GetMetadataReader() => GetMetadataReaderProvider().GetMetadataReader();

    public ImmutableArray<DebugDirectoryEntry> ReadDebugDirectory()
    {
        var debugRVA = _header.PeDebugRva;
        if (debugRVA == 0)
        {
            return ImmutableArray<DebugDirectoryEntry>.Empty;
        }
        var debugSize = _header.PeDebugSize;
        if (debugSize == 0)
        {
            return ImmutableArray<DebugDirectoryEntry>.Empty;
        }
        var debugOffset = TranslateRVA(debugRVA);
        _stream.Seek(debugOffset, SeekOrigin.Begin);
        var buffer = new byte[debugSize];
        if (_stream.Read(buffer, 0, buffer.Length) != buffer.Length)
        {
            throw new BadImageFormatException("Could not read debug directory", InputPath);
        }
        unsafe
        {
            fixed (byte* p = buffer)
            {
                return ReadDebugDirectoryEntries(new BlobReader(p, buffer.Length));
            }
        }
    }

    // FIXME: copied from DebugDirectoryEntry.Size
    internal const int DebugDirectoryEntrySize =
        sizeof(uint) +   // Characteristics
        sizeof(uint) +   // TimeDataStamp
        sizeof(uint) +   // Version
        sizeof(uint) +   // Type
        sizeof(uint) +   // SizeOfData
        sizeof(uint) +   // AddressOfRawData
        sizeof(uint);    // PointerToRawData


    // FIXME: copy-pasted from PEReader
    private static ImmutableArray<DebugDirectoryEntry> ReadDebugDirectoryEntries(BlobReader reader)
    {
        int entryCount = reader.Length / DebugDirectoryEntrySize;
        var builder = ImmutableArray.CreateBuilder<DebugDirectoryEntry>(entryCount);
        for (int i = 0; i < entryCount; i++)
        {
            // Reserved, must be zero.
            int characteristics = reader.ReadInt32();
            if (characteristics != 0)
            {
                throw new BadImageFormatException();
            }

            uint stamp = reader.ReadUInt32();
            ushort majorVersion = reader.ReadUInt16();
            ushort minorVersion = reader.ReadUInt16();

            var type = (DebugDirectoryEntryType)reader.ReadInt32();

            int dataSize = reader.ReadInt32();
            int dataRva = reader.ReadInt32();
            int dataPointer = reader.ReadInt32();

            builder.Add(new DebugDirectoryEntry(stamp, majorVersion, minorVersion, type, dataSize, dataRva, dataPointer));
        }

        return builder.MoveToImmutable();
    }

    public CodeViewDebugDirectoryData ReadCodeViewDebugDirectoryData(DebugDirectoryEntry entry)
    {
        var pos = entry.DataPointer + _webcilInWasmOffset;
        var buffer = new byte[entry.DataSize];
        if (_stream.Seek(pos, SeekOrigin.Begin) != pos)
        {
            throw new BadImageFormatException("Could not seek to CodeView debug directory data", nameof(_stream));
        }
        if (_stream.Read(buffer, 0, buffer.Length) != buffer.Length)
        {
            throw new BadImageFormatException("Could not read CodeView debug directory data", nameof(_stream));
        }
        unsafe
        {
            fixed (byte* p = buffer)
            {
                return DecodeCodeViewDebugDirectoryData(new BlobReader(p, buffer.Length));
            }
        }
    }

    private static CodeViewDebugDirectoryData DecodeCodeViewDebugDirectoryData(BlobReader reader)
    {
        // FIXME: copy-pasted from PEReader.DecodeCodeViewDebugDirectoryData

        if (reader.ReadByte() != (byte)'R' ||
            reader.ReadByte() != (byte)'S' ||
            reader.ReadByte() != (byte)'D' ||
            reader.ReadByte() != (byte)'S')
        {
            throw new BadImageFormatException("Unexpected CodeView data signature");
        }

        Guid guid = reader.ReadGuid();
        int age = reader.ReadInt32();
        string path = ReadUtf8NullTerminated(ref reader)!;

        return MakeCodeViewDebugDirectoryData(guid, age, path);
    }

    private static string? ReadUtf8NullTerminated(ref BlobReader reader) => Reflection.ReadUtf8NullTerminated(ref reader);

    private static CodeViewDebugDirectoryData MakeCodeViewDebugDirectoryData(Guid guid, int age, string path) => Reflection.MakeCodeViewDebugDirectoryData(guid, age, path);

    private static PdbChecksumDebugDirectoryData MakePdbChecksumDebugDirectoryData(string algorithmName, ImmutableArray<byte> checksum) => Reflection.MakePdbChecksumDebugDirectoryData(algorithmName, checksum);

    public MetadataReaderProvider ReadEmbeddedPortablePdbDebugDirectoryData(DebugDirectoryEntry entry)
    {
        var pos = entry.DataPointer + _webcilInWasmOffset;
        var buffer = new byte[entry.DataSize];
        if (_stream.Seek(pos, SeekOrigin.Begin) != pos)
        {
            throw new BadImageFormatException("Could not seek to Embedded Portable PDB debug directory data", nameof(_stream));
        }
        if (_stream.Read(buffer, 0, buffer.Length) != buffer.Length)
        {
            throw new BadImageFormatException("Could not read Embedded Portable PDB debug directory data", nameof(_stream));
        }
        unsafe
        {
            fixed (byte* p = buffer)
            {
                return DecodeEmbeddedPortablePdbDirectoryData(new BlobReader(p, buffer.Length));
            }
        }
    }

    private const uint PortablePdbVersions_DebugDirectoryEmbeddedSignature = 0x4244504d;
    private static MetadataReaderProvider DecodeEmbeddedPortablePdbDirectoryData(BlobReader reader)
    {
        // FIXME: inspired by PEReader.DecodeEmbeddedPortablePdbDebugDirectoryData
        // but not using its internal utility classes.

        if (reader.ReadUInt32() != PortablePdbVersions_DebugDirectoryEmbeddedSignature)
        {
            throw new BadImageFormatException("Unexpected embedded portable PDB data signature");
        }

        int decompressedSize = reader.ReadInt32();

        byte[] decompressedBuffer;

        byte[] compressedBuffer = reader.ReadBytes(reader.RemainingBytes);

        using (var compressedStream = new MemoryStream(compressedBuffer, writable: false))
        using (var deflateStream = new System.IO.Compression.DeflateStream(compressedStream, System.IO.Compression.CompressionMode.Decompress, leaveOpen: true))
        {
#if NET
            decompressedBuffer = GC.AllocateUninitializedArray<byte>(decompressedSize);
#else
            decompressedBuffer = new byte[decompressedSize];
#endif
            using (var decompressedStream = new MemoryStream(decompressedBuffer, writable: true))
            {
                deflateStream.CopyTo(decompressedStream);
            }
        }


        return MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(decompressedBuffer, writable: false));

    }

    public PdbChecksumDebugDirectoryData ReadPdbChecksumDebugDirectoryData(DebugDirectoryEntry entry)
    {
        if (entry.Type != DebugDirectoryEntryType.PdbChecksum)
        {
            throw new ArgumentException($"expected debug directory entry type {nameof(DebugDirectoryEntryType.PdbChecksum)}", nameof(entry));
        }

        var pos = entry.DataPointer + _webcilInWasmOffset;
        var buffer = new byte[entry.DataSize];
        if (_stream.Seek(pos, SeekOrigin.Begin) != pos)
        {
            throw new BadImageFormatException("Could not seek to CodeView debug directory data", nameof(_stream));
        }
        if (_stream.Read(buffer, 0, buffer.Length) != buffer.Length)
        {
            throw new BadImageFormatException("Could not read CodeView debug directory data", nameof(_stream));
        }
        unsafe
        {
            fixed (byte* p = buffer)
            {
                return DecodePdbChecksumDebugDirectoryData(new BlobReader(p, buffer.Length));
            }
        }
    }

    private static PdbChecksumDebugDirectoryData DecodePdbChecksumDebugDirectoryData(BlobReader reader)
    {
        var algorithmName = ReadUtf8NullTerminated(ref reader);
        byte[]? checksum = reader.ReadBytes(reader.RemainingBytes);
        if (string.IsNullOrEmpty(algorithmName) || checksum == null || checksum.Length == 0)
        {
            throw new BadImageFormatException("Invalid PdbChecksum data format");
        }

        return MakePdbChecksumDebugDirectoryData(algorithmName!, ImmutableArray.Create(checksum));
    }

    private long TranslateRVA(uint rva)
    {
        if (_sections == null)
        {
            _sections = ReadSections();
        }
        foreach (var section in _sections.Value)
        {
            if (rva >= section.VirtualAddress && rva < section.VirtualAddress + section.VirtualSize)
            {
                uint offset = rva - section.VirtualAddress;
                if (offset >= section.SizeOfRawData)
                {
                    throw new BadImageFormatException("RVA maps to an offset beyond the section's raw data", nameof(_stream));
                }
                return section.PointerToRawData + offset + _webcilInWasmOffset;
            }
        }
        throw new BadImageFormatException("RVA not found in any section", nameof(_stream));
    }

    // V0 header is 28 bytes (no TableBase), V1 is 32 bytes
    private long SectionDirectoryOffset => _header.VersionMajor >= 1
        ? V1HeaderSize
        : V0HeaderSize;

    private unsafe ImmutableArray<WebcilSectionHeader> ReadSections()
    {
        WebcilSectionHeader sectionHeader;
        var sections = ImmutableArray.CreateBuilder<WebcilSectionHeader>(_header.CoffSections);
        var buffer = new byte[Marshal.SizeOf<WebcilSectionHeader>()];
        _stream.Seek(SectionDirectoryOffset + _webcilInWasmOffset, SeekOrigin.Begin);
        for (int i = 0; i < _header.CoffSections; i++)
        {
            if (_stream.Read(buffer, 0, buffer.Length) != buffer.Length)
            {
                throw new BadImageFormatException("Stream does not contain a valid Webcil file", nameof(_stream));
            }
            fixed (byte* p = buffer)
            {
                sectionHeader = (*(WebcilSectionHeader*)p);
            }
            if (!BitConverter.IsLittleEndian)
            {
                sections.Add
                (
                    new WebcilSectionHeader
                    (
                        virtualSize: BinaryPrimitives.ReverseEndianness(sectionHeader.VirtualSize),
                        virtualAddress: BinaryPrimitives.ReverseEndianness(sectionHeader.VirtualAddress),
                        sizeOfRawData: BinaryPrimitives.ReverseEndianness(sectionHeader.SizeOfRawData),
                        pointerToRawData: BinaryPrimitives.ReverseEndianness(sectionHeader.PointerToRawData)
                    )
                );
            }
            else
            {
                sections.Add(sectionHeader);
            }
        }
        return sections.MoveToImmutable();
    }

    public void Dispose()
    {
        // The provider owns a memory-mapped section over _stream; leaving it to the finalizer keeps the file
        // mapped inside long-lived MSBuild task hosts and later writers fail with "user-mapped section open".
        _metadataReaderProvider?.Dispose();
        _metadataReaderProvider = null;
        _stream.Dispose();
    }

    /// <summary>
    /// Reads payloadSize and (for ReadyToRun images) tableSize from data segment 0 of a
    /// webcil-in-wasm image, without instantiating it. tableSize &gt; 0 indicates an R2R image.
    /// The webcil payload lives in a later data segment, so only the small size header is read.
    /// All multi-byte integers in the wasm binary format are little-endian. See docs/design/features/webcil.md.
    /// </summary>
    public static bool TryReadWebcilInWasmSizes(string path, out int payloadSize, out int tableSize, out string? failureReason)
    {
        using var fs = File.OpenRead(path);
        return TryReadWebcilInWasmSizes(fs, out payloadSize, out tableSize, out failureReason);
    }

    /// <summary>
    /// Stream overload of <see cref="TryReadWebcilInWasmSizes(string,out int,out int,out string)"/>.
    /// The stream must be readable and seekable.
    /// </summary>
    public static bool TryReadWebcilInWasmSizes(Stream stream, out int payloadSize, out int tableSize, out string? failureReason)
    {
        payloadSize = 0;
        tableSize = 0;
        failureReason = null;
        try
        {
            using var reader = new WebcilSizesModuleReader(stream);
            if (!reader.IsWasmModule)
            {
                failureReason = "not a WebAssembly module (missing '\\0asm' magic)";
                return false;
            }
            if (!reader.Visit() || !reader.HasSizes)
            {
                failureReason = reader.FailureReason ?? "no webcil size header found in the data section";
                return false;
            }
            payloadSize = reader.PayloadSize;
            tableSize = reader.TableSize;
            return true;
        }
        catch (Exception ex)
        {
            failureReason = ex.Message;
            return false;
        }
    }

    private static bool TryFill(Stream stream, byte[] buffer, int count)
    {
        int read = 0;
        while (read < count)
        {
            int r = stream.Read(buffer, read, count - read);
            if (r == 0)
                return false;
            read += r;
        }
        return true;
    }

    private static uint ReadUInt32LE(byte[] bytes, int offset)
        => (uint)(bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24));

    private sealed class WebcilSizesModuleReader : WasmModuleReader
    {
        internal bool HasSizes { get; private set; }
        internal int PayloadSize { get; private set; }
        internal int TableSize { get; private set; }
        internal string? FailureReason { get; private set; }

        public WebcilSizesModuleReader(Stream stream) : base(stream)
        {
        }

        protected override bool VisitSection(Section sec, out bool shouldStop)
        {
            shouldStop = false;
            if (sec != Section.Data)
                return true;
            shouldStop = true;

            uint numSegments = ReadULEB128();
            if (numSegments < 1)
            {
                FailureReason = "data section has no segments";
                return false;
            }

            // Segment 0 holds payloadSize (u32) followed, for R2R images, by tableSize (u32).
            if (!TryReadPassiveDataSegment(out long length, out long start))
            {
                FailureReason = "data segment 0 is not a passive segment";
                return false;
            }
            if (length < 4)
            {
                FailureReason = "data segment 0 is too small to hold a payload size";
                return false;
            }

            int want = length >= 8 ? 8 : 4;
            byte[] sizes = new byte[8];
            BaseStream.Seek(start, SeekOrigin.Begin);
            if (!TryFill(BaseStream, sizes, want))
            {
                FailureReason = "data segment 0 was truncated before the sizes could be read";
                return false;
            }

            PayloadSize = (int)ReadUInt32LE(sizes, 0);
            TableSize = want == 8 ? (int)ReadUInt32LE(sizes, 4) : 0;
            HasSizes = true;
            return true;
        }
    }

    private bool TryReadWasmWrapper(out long webcilInWasmOffset)
    {
        webcilInWasmOffset = 0;
        using var reader = new WasmWrapperModuleReader(_stream);
        if (!reader.IsWasmModule)
            return false;
        if (!reader.Visit())
            return false;
        if (!reader.HasWebcil)
            return false;
        webcilInWasmOffset = reader.WebcilPayloadOffset;
        return true;
    }

    private sealed class WasmWrapperModuleReader : WasmModuleReader
    {
        internal bool HasWebcil {get; private set;}
        internal long WebcilPayloadOffset {get; private set; }
        public WasmWrapperModuleReader(Stream stream) : base (stream)
        {
        }

        protected override bool VisitSection (WasmModuleReader.Section sec, out bool shouldStop)
        {
            shouldStop = false;
            if (sec != WasmModuleReader.Section.Data)
                return true;
            shouldStop = true;

            uint numSegments = ReadULEB128();
            if (numSegments != 2)
                return false;

            // skip the first segment
            if (!TryReadPassiveDataSegment (out long _, out long _))
                return false;

            if (!TryReadDataSegment (allowActive: true, out long _, out long segmentStart))
                return false;

            HasWebcil = true;
            WebcilPayloadOffset = segmentStart;
            return true;
        }
    }
}
