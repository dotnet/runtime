// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Formats.Tar
{
    // Reads the header attributes from a tar archive entry.
    internal sealed partial class TarHeader
    {
        // Attempts to retrieve the next header from the specified tar archive stream.
        // Throws if end of stream is reached or if any data type conversion fails.
        // Returns a valid TarHeader object if the attributes were read successfully, null otherwise.
        internal static async ValueTask<TarHeader?> TryGetNextHeaderCoreAsync<TAdapter>(Stream archiveStream, bool copyData, TarEntryFormat initialFormat, bool processDataBlock, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            // The four supported formats have a header that fits in the default record size
            byte[] rented = ArrayPool<byte>.Shared.Rent(minimumLength: TarHelpers.RecordSize);
            Memory<byte> buffer = rented.AsMemory(0, TarHelpers.RecordSize); // minimumLength means the array could've been larger
            try
            {
                await TAdapter.ReadExactlyAsync(archiveStream, buffer, cancellationToken).ConfigureAwait(false);

                TarHeader? header = TryReadAttributes(initialFormat, buffer.Span, archiveStream);
                if (header != null && processDataBlock)
                {
                    await header.ProcessDataBlockCoreAsync<TAdapter>(archiveStream, copyData, cancellationToken).ConfigureAwait(false);
                }

                return header;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        private static TarHeader? TryReadAttributes(TarEntryFormat initialFormat, ReadOnlySpan<byte> buffer, Stream archiveStream)
        {
            // Confirms if v7 or pax, or tentatively selects ustar
            TarHeader? header = TryReadCommonAttributes(buffer, initialFormat);
            if (header != null)
            {
                // Confirms if gnu, or tentatively selects ustar
                header.ReadMagicAttribute(buffer);

                if (header._format != TarEntryFormat.V7)
                {
                    // Confirms if gnu
                    header.ReadVersionAttribute(buffer);

                    // Fields that ustar, pax and gnu share identically
                    header.ReadPosixAndGnuSharedAttributes(buffer);

                    Debug.Assert(header._format is TarEntryFormat.Ustar or TarEntryFormat.Pax or TarEntryFormat.Gnu);
                    if (header._format is TarEntryFormat.Ustar or TarEntryFormat.Pax)
                    {
                        // PAX extends USTAR and uses the same header layout including the
                        // prefix field.  When an actual entry follows a PAX extended
                        // attributes header, the entry's prefix may still carry part of
                        // the path.  The PAX "path" extended attribute, if present, will
                        // override the combined prefix/name afterward in
                        // ReplaceNormalAttributesWithExtended.
                        header.ReadUstarAttributes(buffer);
                    }
                    else if (header._format == TarEntryFormat.Gnu)
                    {
                        header.ReadGnuAttributes(buffer);
                    }
                }
                // Finished reading the header metadata, next byte belongs to the data section, save the position
                SetDataOffset(header, archiveStream);
            }
            return header;
        }

        // Reads the elements from the passed dictionary, which comes from the previous extended attributes entry,
        // and inserts or replaces those elements into the current header's dictionary.
        // If any of the dictionary entries use the name of a standard attribute, that attribute's value gets replaced with the one from the dictionary.
        // Unlike the historic header, numeric values in extended attributes are stored using decimal, not octal.
        // Throws if any conversion from string to the expected data type fails.
        internal void ReplaceNormalAttributesWithExtended(IEnumerable<KeyValuePair<string, string>>? extendedAttributes)
        {
            if (extendedAttributes == null)
            {
                return;
            }

            ExtendedAttributeValues values = default;
            using IEnumerator<KeyValuePair<string, string>> enumerator = extendedAttributes.GetEnumerator();
            while (enumerator.MoveNext())
            {
                KeyValuePair<string, string> extendedAttribute = enumerator.Current;

                ValidateExtendedAttribute(extendedAttribute);
                _ea ??= new Dictionary<string, string>();
                _ea.Add(extendedAttribute.Key, extendedAttribute.Value);

                switch (extendedAttribute.Key)
                {
                    case PaxEaName:
                        values.Name = extendedAttribute.Value;
                        break;
                    case PaxEaLinkName:
                        values.LinkName = extendedAttribute.Value;
                        break;
                    case PaxEaMTime:
                        values.MTime = extendedAttribute.Value;
                        break;
                    case PaxEaMode:
                        values.Mode = extendedAttribute.Value;
                        break;
                    case PaxEaSize:
                        values.Size = extendedAttribute.Value;
                        break;
                    case PaxEaGnuSparseName:
                        values.GnuSparseName = extendedAttribute.Value;
                        break;
                    case PaxEaGnuSparseRealSize:
                        values.GnuSparseRealSize = extendedAttribute.Value;
                        break;
                    case PaxEaGnuSparseMajor:
                        values.GnuSparseMajor = extendedAttribute.Value;
                        break;
                    case PaxEaGnuSparseMinor:
                        values.GnuSparseMinor = extendedAttribute.Value;
                        break;
                    case PaxEaUid:
                        values.Uid = extendedAttribute.Value;
                        break;
                    case PaxEaGid:
                        values.Gid = extendedAttribute.Value;
                        break;
                    case PaxEaUName:
                        values.UName = extendedAttribute.Value;
                        break;
                    case PaxEaGName:
                        values.GName = extendedAttribute.Value;
                        break;
                    case PaxEaDevMajor:
                        values.DevMajor = extendedAttribute.Value;
                        break;
                    case PaxEaDevMinor:
                        values.DevMinor = extendedAttribute.Value;
                        break;
                }
            }

            if (_ea == null || _ea.Count == 0)
            {
                // no extended attributes were added, so we can skip the rest of the processing
                return;
            }

            // Find all the extended attributes with known names and save them
            // in the expected standard attribute. Extended attributes are preserved
            // as-is to avoid data loss during roundtripping.

            // The 'name' header field only fits 100 bytes, so we always store the full name text to the dictionary.
            if (values.Name is not null)
            {
                _name = values.Name;
            }

            // The 'linkName' header field only fits 100 bytes, so we always store the full linkName text to the dictionary.
            // Only apply to link entries to avoid setting _linkName on non-link entry types.
            if (_typeFlag is TarEntryType.HardLink or TarEntryType.SymbolicLink &&
                values.LinkName is not null)
            {
                _linkName = values.LinkName;
            }

            // The 'mtime' header field only fits 12 bytes, so a more precise timestamp goes in the extended attributes
            if (TarHelpers.TryGetDateTimeOffsetFromTimestampString(values.MTime, out DateTimeOffset mTime))
            {
                _mTime = mTime;
            }

            // The user could've stored an override in the extended attributes
            if (TarHelpers.TryGetStringAsBaseTenInteger(values.Mode, out int mode))
            {
                _mode = mode;
            }

            // The 'size' header field only fits 12 bytes, so the data section length that surpasses that limit needs to be retrieved
            if (TarHelpers.TryGetStringAsBaseTenLong(values.Size, out long size))
            {
                if (size < 0)
                {
                    throw new InvalidDataException(SR.Format(SR.TarSizeFieldNegative));
                }

                _size = size;
            }

            // GNU sparse format 1.0 (encoded via PAX) uses RegularFile type flag ('0') and stores sparse metadata in
            // PAX extended attributes. Process all GNU sparse 1.0 attributes together in this block.
            if (_typeFlag is TarEntryType.RegularFile or TarEntryType.V7RegularFile)
            {
                // 'GNU.sparse.name' overrides the placeholder path (e.g. 'GNUSparseFile.0/...') in the header's 'path' field.
                if (values.GnuSparseName is not null)
                {
                    _name = values.GnuSparseName;
                }

                // 'GNU.sparse.realsize' is the expanded (virtual) file size; stored separately from _size so that
                // _size retains the archive data section length needed for correct stream positioning.
                if (TarHelpers.TryGetStringAsBaseTenLong(values.GnuSparseRealSize, out long gnuSparseRealSize))
                {
                    if (gnuSparseRealSize < 0)
                    {
                        throw new InvalidDataException(SR.TarSizeFieldNegative);
                    }
                    _gnuSparseRealSize = gnuSparseRealSize;
                }

                // 'GNU.sparse.major=1' and 'GNU.sparse.minor=0' identify format 1.0, where the data section begins
                // with an embedded text-format sparse map followed by the packed non-zero data segments.
                if (values.GnuSparseMajor == "1" && values.GnuSparseMinor == "0")
                {
                    _isGnuSparse10 = true;
                }
            }

            // The 'uid' header field only fits 8 bytes, or the user could've stored an override in the extended attributes
            if (TarHelpers.TryGetStringAsUidGid(values.Uid, out int uid))
            {
                _uid = uid;
            }

            // The 'gid' header field only fits 8 bytes, or the user could've stored an override in the extended attributes
            if (TarHelpers.TryGetStringAsUidGid(values.Gid, out int gid))
            {
                _gid = gid;
            }

            // The 'uname' header field only fits 32 bytes
            if (values.UName is not null)
            {
                _uName = values.UName;
            }

            // The 'gname' header field only fits 32 bytes
            if (values.GName is not null)
            {
                _gName = values.GName;
            }

            // The 'devmajor' header field only fits 8 bytes, or the user could've stored an override in the extended attributes
            if (TarHelpers.TryGetStringAsBaseTenInteger(values.DevMajor, out int devMajor))
            {
                _devMajor = devMajor;
            }

            // The 'devminor' header field only fits 8 bytes, or the user could've stored an override in the extended attributes
            if (TarHelpers.TryGetStringAsBaseTenInteger(values.DevMinor, out int devMinor))
            {
                _devMinor = devMinor;
            }
        }

        private struct ExtendedAttributeValues
        {
            internal string? Name;
            internal string? LinkName;
            internal string? MTime;
            internal string? Mode;
            internal string? Size;
            internal string? GnuSparseName;
            internal string? GnuSparseRealSize;
            internal string? GnuSparseMajor;
            internal string? GnuSparseMinor;
            internal string? Uid;
            internal string? Gid;
            internal string? UName;
            internal string? GName;
            internal string? DevMajor;
            internal string? DevMinor;
        }

        // Determines what kind of stream needs to be saved for the data section.
        // - Metadata typeflag entries (Extended Attributes and Global Extended Attributes in PAX, LongLink and LongPath in GNU)
        //   will get all the data section read and the stream pointer positioned at the beginning of the next header.
        // - Block, Character, Directory, Fifo, HardLink and SymbolicLink typeflag entries have no data section so the archive stream pointer will be positioned at the beginning of the next header.
        // - All other typeflag entries with a data section will generate a SubReadStream wrapping the data section.
        //   When the archive stream is seekable, the SubReadStream is seekable too.
        internal async ValueTask ProcessDataBlockCoreAsync<TAdapter>(Stream archiveStream, bool copyData, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            bool skipBlockAlignmentPadding = true;

            switch (_typeFlag)
            {
                case TarEntryType.ExtendedAttributes or TarEntryType.GlobalExtendedAttributes:
                    await ReadExtendedAttributesBlockCoreAsync<TAdapter>(archiveStream, cancellationToken).ConfigureAwait(false);
                    break;
                case TarEntryType.LongLink or TarEntryType.LongPath:
                    await ReadGnuLongPathDataBlockCoreAsync<TAdapter>(archiveStream, cancellationToken).ConfigureAwait(false);
                    break;
                case TarEntryType.BlockDevice:
                case TarEntryType.CharacterDevice:
                case TarEntryType.Directory:
                case TarEntryType.Fifo:
                case TarEntryType.HardLink:
                case TarEntryType.SymbolicLink:
                    // No data section
                    if (_size > 0)
                    {
                        throw new InvalidDataException(SR.Format(SR.TarSizeFieldTooLargeForEntryType, _typeFlag));
                    }
                    break;
                case TarEntryType.RegularFile:
                case TarEntryType.V7RegularFile: // Treated as regular file
                case TarEntryType.ContiguousFile: // Treated as regular file
                case TarEntryType.DirectoryList: // Contains the list of filesystem entries in the data section
                case TarEntryType.MultiVolume: // Contains portion of a file
                case TarEntryType.RenamedOrSymlinked: // Might contain data
                case TarEntryType.SparseFile: // Contains portion of a file
                case TarEntryType.TapeVolume: // Might contain data
                default: // Unrecognized entry types could potentially have a data section
                    _dataStream = await GetDataStreamCoreAsync<TAdapter>(archiveStream, copyData, cancellationToken).ConfigureAwait(false);

                    // GNU sparse format 1.0 PAX entries embed a sparse map at the start of the
                    // data section. Create a GnuSparseStream wrapper that presents the expanded
                    // virtual file content. The sparse map is parsed lazily on first Read, so
                    // _dataStream remains unconsumed here — TarWriter can copy the raw condensed
                    // data, and AdvanceDataStreamIfNeeded can advance past it normally.
                    if (_isGnuSparse10 && _gnuSparseRealSize > 0 && _dataStream is not null)
                    {
                        _gnuSparseDataStream = new GnuSparseStream(_dataStream, _gnuSparseRealSize);
                    }

                    if (_dataStream is SubReadStream)
                    {
                        if (archiveStream.CanSeek)
                        {
                            await TarHelpers.AdvanceStreamCoreAsync<TAdapter>(archiveStream, _size, cancellationToken).ConfigureAwait(false);
                        }
                        else
                        {
                            // This stream gives the user the chance to optionally read the data section
                            // when the underlying archive stream is unseekable
                            skipBlockAlignmentPadding = false;
                        }
                    }

                    break;
            }

            if (skipBlockAlignmentPadding)
            {
                if (_size > 0)
                {
                    await TarHelpers.SkipBlockAlignmentPaddingCoreAsync<TAdapter>(archiveStream, _size, cancellationToken).ConfigureAwait(false);
                }

                if (archiveStream.CanSeek)
                {
                    _endOfHeaderAndDataAndBlockAlignment = archiveStream.Position;
                }
            }
        }

        // Returns a stream that represents the data section of the current header.
        // If copyData is true, then a total number of _size bytes will be copied to a new MemoryStream, which is then returned.
        // Otherwise, if the archive stream is seekable, returns a seekable wrapper stream.
        // Otherwise, it returns an unseekable wrapper stream.
        private async ValueTask<Stream?> GetDataStreamCoreAsync<TAdapter>(Stream archiveStream, bool copyData, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (_size == 0)
            {
                return null;
            }

            // A size field that goes past the end of the archive is malformed: reject it before it
            // reaches the seek that skips the data section, which would throw on the size itself.
            if (archiveStream.CanSeek && _size > archiveStream.Length - archiveStream.Position)
            {
                throw new InvalidDataException(SR.TarSizeFieldExceedsStreamLength);
            }

            if (copyData)
            {
                MemoryStream copiedData = new MemoryStream();
                await TarHelpers.CopyBytesCoreAsync<TAdapter>(archiveStream, copiedData, _size, cancellationToken).ConfigureAwait(false);
                // Reset position pointer so the user can do the first DataStream read from the beginning
                copiedData.Position = 0;
                return copiedData;
            }

            return new SubReadStream(archiveStream, archiveStream.CanSeek ? archiveStream.Position : 0, _size);
        }

        // Attempts to read the fields shared by all formats and stores them in their expected data type.
        // Throws if any data type conversion fails.
        // Returns true on success, false if checksum is zero.
        private static TarHeader? TryReadCommonAttributes(ReadOnlySpan<byte> buffer, TarEntryFormat initialFormat)
        {
            // Start by collecting fields that need special checks that return early when data is wrong

            // Empty checksum means this is an invalid (all blank) entry, finish early
            ReadOnlySpan<byte> spanChecksum = buffer.Slice(FieldLocations.Checksum, FieldLengths.Checksum);
            if (TarHelpers.IsAllNullBytes(spanChecksum))
            {
                return null;
            }

            int checksum;
            try
            {
                checksum = (int)TarHelpers.ParseOctal<uint>(spanChecksum);
            }
            catch (InvalidDataException)
            {
                // Check if this might be a compressed file by looking at the buffer for compression magic numbers
                ThrowIfCompressedArchive(buffer);
                // If not a compressed file, re-throw the original parsing exception
                throw;
            }

            // Zero checksum means the whole header is empty
            if (checksum == 0)
            {
                return null;
            }

            // Verify checksum by calculating it from the buffer
            if (!IsChecksumValid(buffer, checksum))
            {
                throw new InvalidDataException(SR.TarInvalidChecksum);
            }

            long size = TarHelpers.ParseNumeric<long>(buffer.Slice(FieldLocations.Size, FieldLengths.Size));
            if (size < 0)
            {
                throw new InvalidDataException(SR.TarSizeFieldNegative);
            }

            // Continue with the rest of the fields that require no special checks
            TarHeader header = new(initialFormat,
                name: TarHelpers.ParseUtf8String(buffer.Slice(FieldLocations.Name, FieldLengths.Name)),
                mode: TarHelpers.ParseNumeric<int>(buffer.Slice(FieldLocations.Mode, FieldLengths.Mode)),
                mTime: ParseAsTimestamp(buffer.Slice(FieldLocations.MTime, FieldLengths.MTime)),
                typeFlag: (TarEntryType)buffer[FieldLocations.TypeFlag])
            {
                _checksum = checksum,
                _size = size,
                _uid = TarHelpers.ParseUidGid(buffer.Slice(FieldLocations.Uid, FieldLengths.Uid)),
                _gid = TarHelpers.ParseUidGid(buffer.Slice(FieldLocations.Gid, FieldLengths.Gid)),
                _linkName = TarHelpers.ParseUtf8String(buffer.Slice(FieldLocations.LinkName, FieldLengths.LinkName))
            };

            if (header._format == TarEntryFormat.Unknown)
            {
                header._format = header._typeFlag switch
                {
                    TarEntryType.ExtendedAttributes or
                    TarEntryType.GlobalExtendedAttributes => TarEntryFormat.Pax,

                    TarEntryType.DirectoryList or
                    TarEntryType.LongLink or
                    TarEntryType.LongPath or
                    TarEntryType.MultiVolume or
                    TarEntryType.RenamedOrSymlinked or
                    TarEntryType.TapeVolume => TarEntryFormat.Gnu,

                    // V7 is the only one that uses 'V7RegularFile'.
                    TarEntryType.V7RegularFile => TarEntryFormat.V7,

                    TarEntryType.SparseFile => throw new NotSupportedException(SR.Format(SR.TarEntryTypeNotSupported, header._typeFlag)),

                    // We can quickly determine the *minimum* possible format if the entry type
                    // is the POSIX 'RegularFile', although later we could upgrade it to PAX or GNU
                    _ => (header._typeFlag == TarEntryType.RegularFile) ? TarEntryFormat.Ustar : TarEntryFormat.V7
                };
            }

            return header;
        }

        // Returns true if the stored checksum matches the header, summed either as unsigned bytes or as signed bytes.
        // POSIX defines the checksum as the sum of the header bytes as unsigned values, which is what TarWriter writes.
        // Some historic implementations (such as Sun and BSD tar) summed them as signed chars instead.
        // The two sums are equal unless the header contains bytes >= 0x80, each of which makes the signed sum 256 lower.
        private static bool IsChecksumValid(ReadOnlySpan<byte> buffer, int checksum)
        {
            int unsignedChecksum = CalculateHeaderChecksum(buffer);
            if (unsignedChecksum == checksum)
            {
                return true;
            }

            // The checksum field itself is counted as spaces, so it never contributes bytes >= 0x80.
            int highByteCount =
                CountBytesAbove0x7F(buffer.Slice(0, FieldLocations.Checksum)) +
                CountBytesAbove0x7F(buffer.Slice(FieldLocations.Checksum + FieldLengths.Checksum, TarHelpers.RecordSize - (FieldLocations.Checksum + FieldLengths.Checksum)));

            // Catch any single-byte change: it moves either sum by at most 255, not the multiple of 256 between them.
            return highByteCount != 0 && unsignedChecksum - (highByteCount * 256) == checksum;

            // Counts the bytes >= 0x80, the ones whose value differs between the unsigned and the signed checksum.
            static int CountBytesAbove0x7F(ReadOnlySpan<byte> bytes)
            {
                int count = 0;
                int vectorSize = Vector<byte>.Count;
                int i = 0;

                if (Vector.IsHardwareAccelerated && bytes.Length >= vectorSize)
                {
                    // The tar header is 512 bytes, so each byte accumulator counts at most
                    // 512 / Vector<byte>.Count (32 for 16-byte vectors) and cannot overflow.
                    Debug.Assert(bytes.Length <= 512);
                    Vector<byte> accumulator = Vector<byte>.Zero;

                    // Process full vectors
                    for (; i <= bytes.Length - vectorSize; i += vectorSize)
                    {
                        Vector<byte> vector = new(bytes.Slice(i, vectorSize));

                        // Shifting each byte right by 7 leaves 1 for bytes >= 0x80 and 0 otherwise.
                        accumulator += Vector.ShiftRightLogical(vector, 7);
                    }

                    // Horizontal sum of accumulator, which can exceed a byte, so widen first
                    Vector.Widen(accumulator, out Vector<ushort> lower, out Vector<ushort> upper);
                    count = Vector.Sum(lower) + Vector.Sum(upper);
                }

                // Process remaining bytes (or entire range if no vectorization)
                for (; i < bytes.Length; i++)
                {
                    count += bytes[i] >> 7;
                }

                return count;
            }
        }

        // Calculates the checksum for a TAR header by summing all bytes,
        // but treating the checksum field as if it contained spaces (ASCII 32)
        private static int CalculateHeaderChecksum(ReadOnlySpan<byte> buffer)
        {
            int calculatedChecksum = 0;

            // Process bytes before the checksum field
            calculatedChecksum += Checksum(buffer.Slice(0, FieldLocations.Checksum));

            // For the checksum field, treat all bytes as spaces (ASCII 32)
            calculatedChecksum += (byte)' ' * FieldLengths.Checksum;

            // Process bytes after the checksum field
            calculatedChecksum += Checksum(buffer.Slice(FieldLocations.Checksum + FieldLengths.Checksum, TarHelpers.RecordSize - (FieldLocations.Checksum + FieldLengths.Checksum)));

            return calculatedChecksum;
        }

        // Reads fields only found in ustar format or above and converts them to their expected data type.
        // Throws if any conversion fails.
        private void ReadMagicAttribute(ReadOnlySpan<byte> buffer)
        {
            ReadOnlySpan<byte> magic = buffer.Slice(FieldLocations.Magic, FieldLengths.Magic);

            // If at this point the magic value is all nulls, we definitely have a V7
            if (TarHelpers.IsAllNullBytes(magic))
            {
                _format = TarEntryFormat.V7;
                return;
            }

            // When the magic field is set, the archive is newer than v7.
            if (magic.SequenceEqual(GnuMagicBytes))
            {
                _magic = GnuMagic;
                _format = TarEntryFormat.Gnu;
            }
            else if (magic.SequenceEqual(UstarMagicBytes))
            {
                _magic = UstarMagic;
                if (_format == TarEntryFormat.V7)
                {
                    // Important: Only change to ustar if we had not changed the format to pax already
                    _format = TarEntryFormat.Ustar;
                }
            }
            else
            {
                _magic = Encoding.ASCII.GetString(magic);
            }
        }

        // Reads the version string and determines the format depending on its value.
        // Throws if converting the bytes to string fails or if an unexpected version string is found.
        private void ReadVersionAttribute(ReadOnlySpan<byte> buffer)
        {
            if (_format == TarEntryFormat.V7)
            {
                return;
            }

            ReadOnlySpan<byte> version = buffer.Slice(FieldLocations.Version, FieldLengths.Version);
            switch (_format)
            {
                case TarEntryFormat.Ustar or TarEntryFormat.Pax:
                    // The POSIX formats have a 6 byte Magic "ustar\0", followed by a 2 byte Version "00"
                    if (!version.SequenceEqual(UstarVersionBytes))
                    {
                        // Check for gnu version header for mixed case
                        if (!version.SequenceEqual(GnuVersionBytes))
                        {
                            throw new InvalidDataException(SR.Format(SR.TarPosixFormatExpected, _name));
                        }

                        _version = GnuVersion;
                    }
                    else
                    {
                        _version = UstarVersion;
                    }
                    break;

                case TarEntryFormat.Gnu:
                    // The GNU format has a Magic+Version 8 byte string "ustar  \0"
                    if (!version.SequenceEqual(GnuVersionBytes))
                    {
                        // Check for ustar or pax version header for mixed case
                        if (!version.SequenceEqual(UstarVersionBytes))
                        {
                            throw new InvalidDataException(SR.Format(SR.TarGnuFormatExpected, _name));
                        }

                        _version = UstarVersion;
                    }
                    else
                    {
                        _version = GnuVersion;
                    }
                    break;

                default:
                    _version = Encoding.ASCII.GetString(version);
                    break;
            }
        }

        // Reads the attributes shared by the POSIX and GNU formats.
        // Throws if converting the bytes to their expected data type fails.
        private void ReadPosixAndGnuSharedAttributes(ReadOnlySpan<byte> buffer)
        {
            // Convert the byte arrays
            _uName = TarHelpers.ParseUtf8String(buffer.Slice(FieldLocations.UName, FieldLengths.UName));
            _gName = TarHelpers.ParseUtf8String(buffer.Slice(FieldLocations.GName, FieldLengths.GName));

            // DevMajor and DevMinor only have values with character devices and block devices.
            // For all other typeflags, the values in these fields are irrelevant.
            if (_typeFlag is TarEntryType.CharacterDevice or TarEntryType.BlockDevice)
            {
                // Major number for a character device or block device entry.
                _devMajor = TarHelpers.ParseNumeric<int>(buffer.Slice(FieldLocations.DevMajor, FieldLengths.DevMajor));

                // Minor number for a character device or block device entry.
                _devMinor = TarHelpers.ParseNumeric<int>(buffer.Slice(FieldLocations.DevMinor, FieldLengths.DevMinor));
            }
        }

        // Reads attributes specific to the GNU format.
        // Throws if any conversion fails.
        private void ReadGnuAttributes(ReadOnlySpan<byte> buffer)
        {
            _aTime = ParseAsTimestamp(buffer.Slice(FieldLocations.ATime, FieldLengths.ATime));

            _cTime = ParseAsTimestamp(buffer.Slice(FieldLocations.CTime, FieldLengths.CTime));

            // Preserve the raw bytes of the GNU fields that are not exposed publicly, so they can be written back into another GNU archive.
            // GNU tar only sets them for multi-volume and old GNU sparse entries, while other readers (e.g. libarchive) interpret them
            // for any entry type, so they are dropped for other entry types. Sparse entries followed by extension blocks are excluded
            // because those blocks are not round-tripped.
            ReadOnlySpan<byte> unusedBytes = buffer.Slice(FieldLocations.GnuUnused, FieldLengths.AllGnuUnused);
            if ((_typeFlag is TarEntryType.MultiVolume ||
                 (_typeFlag is TarEntryType.SparseFile && buffer[FieldLocations.IsExtended] == 0)) &&
                unusedBytes.ContainsAnyExcept((byte)0))
            {
                _gnuUnusedBytes = unusedBytes.ToArray();
            }
        }

        private static DateTimeOffset ParseAsTimestamp(ReadOnlySpan<byte> buffer)
        {
            // When all bytes are zero, the timestamp is not initialized, and we map it to default.
            bool allZeros = !buffer.ContainsAnyExcept((byte)0);
            if (allZeros)
            {
                return default(DateTimeOffset);
            }

            long time = TarHelpers.ParseNumeric<long>(buffer);
            return TarHelpers.GetDateTimeOffsetFromSecondsSinceEpoch(time);
        }

        // Reads the ustar prefix attribute.
        // Throws if a conversion to an expected data type fails.
        private void ReadUstarAttributes(ReadOnlySpan<byte> buffer)
        {
            _prefix = TarHelpers.ParseUtf8String(buffer.Slice(FieldLocations.Prefix, FieldLengths.Prefix));

            // In ustar, Prefix is used to store the *leading* path segments of
            // Name, if the full path did not fit in the Name byte array.
            if (!string.IsNullOrEmpty(_prefix))
            {
                // Prefix should not have a trailing separator, but to avoid producing a
                // synthesized double slash for archives that do include one, only add
                // the separator when it is not already present.
                // It should always be a forward slash for compatibility.
                _name = _prefix.EndsWith('/') ? $"{_prefix}{_name}" : $"{_prefix}/{_name}";
            }
        }

        // Collects the extended attributes found in the data section of a PAX entry of type 'x' or 'g'.
        // Throws if end of stream is reached or if an attribute is malformed.
        private async ValueTask ReadExtendedAttributesBlockCoreAsync<TAdapter>(Stream archiveStream, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (_size != 0)
            {
                ValidateSize();
                byte[] buffer = ArrayPool<byte>.Shared.Rent((int)_size);
                try
                {
                    Memory<byte> memory = buffer.AsMemory(0, (int)_size);
                    await TAdapter.ReadExactlyAsync(archiveStream, memory, cancellationToken).ConfigureAwait(false);
                    ReadExtendedAttributesFromBuffer(memory.Span, _name);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }

        private void ValidateSize()
        {
            if ((ulong)_size > (ulong)MaxMetadataBlockSize)
            {
                ThrowSizeFieldTooLarge();
            }

            [DoesNotReturn]
            void ThrowSizeFieldTooLarge() =>
                throw new InvalidOperationException(SR.Format(SR.TarSizeFieldTooLargeForEntryType, _typeFlag.ToString()));
        }

        // Returns a dictionary containing the extended attributes collected from the provided byte buffer.
        private void ReadExtendedAttributesFromBuffer(ReadOnlySpan<byte> buffer, string name)
        {
            while (TryGetNextExtendedAttribute(ref buffer, out string? key, out string? value))
            {
                if (!ExtendedAttributes.TryAdd(key, value))
                {
                    throw new InvalidDataException(SR.Format(SR.TarDuplicateExtendedAttribute, name));
                }
            }

            if (buffer.Length > 0)
            {
                throw new InvalidDataException(SR.ExtHeaderInvalidRecords);
            }
        }

        // Reads the long path found in the data section of a GNU entry of type 'K' or 'L'
        // and replaces Name or LinkName, respectively, with the found string.
        // Throws if end of stream is reached.
        private async ValueTask ReadGnuLongPathDataBlockCoreAsync<TAdapter>(Stream archiveStream, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (_size != 0)
            {
                ValidateSize();
                byte[] buffer = ArrayPool<byte>.Shared.Rent((int)_size);
                try
                {
                    Memory<byte> memory = buffer.AsMemory(0, (int)_size);
                    await TAdapter.ReadExactlyAsync(archiveStream, memory, cancellationToken).ConfigureAwait(false);
                    ReadGnuLongPathDataFromBuffer(memory.Span);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }

        // Collects the GNU long path info from the buffer and sets it in the right field depending on the type flag.
        private void ReadGnuLongPathDataFromBuffer(ReadOnlySpan<byte> buffer)
        {
            string longPath = TarHelpers.ParseUtf8String(buffer);

            if (_typeFlag == TarEntryType.LongLink)
            {
                _linkName = longPath;
            }
            else if (_typeFlag == TarEntryType.LongPath)
            {
                _name = longPath;
            }
        }

        // Tries to collect the next extended attribute from the string.
        // Extended attributes are saved in the ISO/IEC 10646-1:2000 standard UTF-8 encoding format.
        // https://pubs.opengroup.org/onlinepubs/9699919799/utilities/pax.html
        // "LENGTH KEY=VALUE\n"
        // Where LENGTH is the total number of bytes of that line, from LENGTH itself to the endline, inclusive.
        // Throws if end of stream is reached or if an attribute is malformed.
        private static bool TryGetNextExtendedAttribute(
            ref ReadOnlySpan<byte> buffer,
            [NotNullWhen(returnValue: true)] out string? key,
            [NotNullWhen(returnValue: true)] out string? value)
        {
            key = null;
            value = null;

            // Slice off the next line.
            int newlinePos = buffer.IndexOf((byte)'\n');
            if (newlinePos < 0)
            {
                return false;
            }
            ReadOnlySpan<byte> line = buffer.Slice(0, newlinePos);

            // Find the end of the length
            int spacePos = line.IndexOf((byte)' ');
            if (spacePos < 0)
            {
                return false;
            }

            // Check the length matches the line length
            ReadOnlySpan<byte> length = buffer.Slice(0, spacePos);
            if (!int.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out int lengthValue) || lengthValue != (line.Length + 1))
            {
                return false;
            }

            // Remove the length
            line = line.Slice(spacePos + 1);

            // Find the equal separator.
            int equalPos = line.IndexOf((byte)'=');
            if (equalPos < 0)
            {
                return false;
            }

            ReadOnlySpan<byte> keySlice = line.Slice(0, equalPos);
            ReadOnlySpan<byte> valueSlice = line.Slice(equalPos + 1);

            // Return the parsed key and value.
            key = Encoding.UTF8.GetString(keySlice);
            value = Encoding.UTF8.GetString(valueSlice);

            // Update buffer to point to the next line for the next call
            buffer = buffer.Slice(newlinePos + 1);
            return true;
        }

        /// <summary>
        /// Analyzes the buffer for known compression format magic numbers and throws an InvalidDataException
        /// with a specific error message if a compression format is detected.
        /// If no compression format is detected, the method returns without throwing.
        /// </summary>
        /// <exception cref="InvalidDataException">
        /// Thrown if a compression format is detected.
        /// </exception>
        private static void ThrowIfCompressedArchive(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length < 2)
            {
                return;
            }

            byte firstByte = buffer[0];
            switch (firstByte)
            {
                case 0x37: // 7-Zip
                    if (buffer.Length >= 6 &&
                        buffer[1] == 0x7A && buffer[2] == 0xBC &&
                        buffer[3] == 0xAF && buffer[4] == 0x27 && buffer[5] == 0x1C)
                    {
                        throw new InvalidDataException(SR.Format(SR.TarCompressionArchiveDetected, "7-Zip"));
                    }
                    break;

                case 0x50: // ZIP files start with "PK"
                    if (buffer.Length >= 2 && buffer[1] == 0x4B)
                    {
                        throw new InvalidDataException(SR.Format(SR.TarCompressionArchiveDetected, "ZIP"));
                    }
                    break;

                case 0x1F: // GZIP
                    if (buffer.Length >= 2 && buffer[1] == 0x8B)
                    {
                        throw new InvalidDataException(SR.Format(SR.TarCompressionArchiveDetected, "GZIP"));
                    }
                    break;

                case 0x42: // BZIP2 - "BZh"
                    if (buffer.Length >= 3 && buffer[1] == 0x5A && buffer[2] == 0x68)
                    {
                        throw new InvalidDataException(SR.Format(SR.TarCompressionArchiveDetected, "BZIP2"));
                    }
                    break;

                case 0xFD: // XZ
                    if (buffer.Length >= 6 &&
                        buffer[1] == 0x37 && buffer[2] == 0x7A &&
                        buffer[3] == 0x58 && buffer[4] == 0x5A && buffer[5] == 0x00)
                    {
                        throw new InvalidDataException(SR.Format(SR.TarCompressionArchiveDetected, "XZ"));
                    }
                    break;

                case 0x28: // Could be Zstandard or ZLIB
                    if (buffer.Length >= 4 &&
                        buffer[1] == 0xB5 && buffer[2] == 0x2F && buffer[3] == 0xFD)
                    {
                        throw new InvalidDataException(SR.Format(SR.TarCompressionArchiveDetected, "Zstandard"));
                    }
                    // If not Zstandard, check if it's ZLIB
                    goto CheckZlib;

                // ZLIB (deflate compression) - various compression methods and window sizes
                case 0x08:
                case 0x18:
                case 0x38:
                case 0x48:
                case 0x58:
                case 0x68:
                case 0x78:
                CheckZlib:
                    if (buffer.Length >= 2)
                    {
                        byte secondByte = buffer[1];
                        // Check if this is a valid ZLIB header (must be divisible by 31)
                        if (((firstByte * 256) + secondByte) % 31 == 0)
                        {
                            throw new InvalidDataException(SR.Format(SR.TarCompressionArchiveDetected, "ZLIB"));
                        }
                    }
                    break;
            }
        }
    }
}
