// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using static System.IO.Compression.ZipArchiveEntryConstants;

namespace System.IO.Compression
{
    // The disposable fields that this class owns get disposed when the ZipArchive it belongs to gets disposed
    public partial class ZipArchiveEntry
    {
        private ZipArchive _archive;
        private readonly bool _originallyInArchive;
        private readonly uint _diskNumberStart;
        private readonly ZipVersionMadeByPlatform _versionMadeByPlatform;
        private ZipVersionNeededValues _versionMadeBySpecification;
        private ZipVersionNeededValues _versionToExtract;
        private BitFlagValues _generalPurposeBitFlag;
        private ZipCompressionMethod _storedCompressionMethod;
        private DateTimeOffset _lastModified;
        // Original timestamp from the central directory, used to detect metadata changes
        // and validate existing ZipCrypto ciphertext.
        private readonly DateTimeOffset _originalLastModified;
        private long _compressedSize;
        private long _uncompressedSize;
        private long _offsetOfLocalHeader;
        private long? _storedOffsetOfCompressedData;
        private long _endOfLocalEntryData;
        private uint _crc32;
        // An array of buffers, each a maximum of MaxSingleBufferSize in size
        private byte[][]? _compressedBytes;
        private MemoryStream? _storedUncompressedData;
        private bool _currentlyOpenForWrite;
        private bool _everOpenedForWrite;
        private Stream? _outstandingWriteStream;
        private uint _externalFileAttr;
        private string _storedEntryName;
        private byte[] _storedEntryNameBytes;
        // only apply to update mode
        private List<ZipGenericExtraField>? _cdUnknownExtraFields;
        private byte[]? _cdTrailingExtraFieldData;
        private List<ZipGenericExtraField>? _lhUnknownExtraFields;
        private bool _lhUsesZip64;
        private byte[]? _lhTrailingExtraFieldData;
        private byte[] _fileComment;
        private ZipEncryptionMethod _encryptionMethod;
        private readonly CompressionLevel _compressionLevel;
        private ushort? _aeVersion;
        // Cached derived key material for encrypted entries to allow updating in place.
        // Only one of these is set at a time, depending on the encryption method.
        private ZipCryptoKeys? _derivedZipCryptoKeyMaterial;
        private WinZipAesKeyMaterial? _derivedAesKeyMaterial;
        // Pre-read AES salt from the local file data area during central directory parsing.
        // This allows async open methods to derive keys without synchronous I/O.
        private byte[]? _aesSalt;
        internal const ushort WinZipAesMethod = 99;
        // Initializes a ZipArchiveEntry instance for an existing archive entry.
        internal ZipArchiveEntry(ZipArchive archive, ZipCentralDirectoryFileHeader cd)
        {
            _archive = archive;

            _originallyInArchive = true;
            // It's possible for the CompressionMethod setter and DetectEntryNameVersion to update this, even without any explicit
            // changes. This can occur if a ZipArchive instance runs in Update mode and opens a stream with invalid data. In such
            // a situation, both the local file header and the central directory header will be rewritten (to prevent the headers
            // from falling out of sync when the central directory header is rewritten.)
            Changes = ZipArchive.ChangeState.Unchanged;

            _diskNumberStart = cd.DiskNumberStart;
            _versionMadeByPlatform = (ZipVersionMadeByPlatform)cd.VersionMadeByCompatibility;
            _versionMadeBySpecification = (ZipVersionNeededValues)cd.VersionMadeBySpecification;
            _versionToExtract = (ZipVersionNeededValues)cd.VersionNeededToExtract;
            _generalPurposeBitFlag = (BitFlagValues)cd.GeneralPurposeBitFlag;
            // For AES-encrypted entries, the real compression method is stored in the AES extra field (0x9901)
            // Parse it now so that people can see the actual value before opening the entry.
            if (IsEncrypted && cd.CompressionMethod == WinZipAesMethod)
            {
                if (cd.AesExtraField is not WinZipAesExtraField aesField)
                {
                    throw new InvalidDataException(SR.InvalidAesExtraField);
                }

                // Set the real compression method from the AES extra field
                CompressionMethod = (ZipCompressionMethod)aesField.CompressionMethod;

                // Also parse remaining needed metadata now
                _aeVersion = aesField.VendorVersion;
                Encryption = aesField.AesStrength switch
                {
                    1 => ZipEncryptionMethod.Aes128,
                    2 => ZipEncryptionMethod.Aes192,
                    3 => ZipEncryptionMethod.Aes256,
                    _ => throw new InvalidDataException(SR.InvalidAesStrength)
                };
            }
            else if (IsEncrypted)
            {
                if ((_generalPurposeBitFlag & BitFlagValues.StrongEncryption) != 0)
                {
                    Encryption = ZipEncryptionMethod.Unknown;
                }
                else
                {
                    // Encrypted entries without the AES method indicator use ZipCrypto.
                    Encryption = ZipEncryptionMethod.ZipCrypto;
                }
                CompressionMethod = (ZipCompressionMethod)cd.CompressionMethod;
            }
            else
            {
                // Non-AES entry: compression method from CD is the real method
                CompressionMethod = (ZipCompressionMethod)cd.CompressionMethod;
            }

            _lastModified = new DateTimeOffset(ZipHelper.DosTimeToDateTime(cd.LastModified));
            // Remember the time this entry was originally encrypted with, so we can detect an attempt
            // to change LastWriteTime on a ZipCrypto entry without re-encrypting its data (which would
            // make the password verification bytes inconsistent with the rewritten header).
            _originalLastModified = _lastModified;
            _compressedSize = cd.CompressedSize;
            _uncompressedSize = cd.UncompressedSize;
            _externalFileAttr = cd.ExternalFileAttributes;
            _offsetOfLocalHeader = cd.RelativeOffsetOfLocalHeader;
            // we don't know this yet: should be _offsetOfLocalHeader + 30 + _storedEntryNameBytes.Length + extrafieldlength
            // but entryname/extra length could be different in LH
            _storedOffsetOfCompressedData = null;
            _crc32 = cd.Crc32;

            _compressedBytes = null;
            _storedUncompressedData = null;
            _currentlyOpenForWrite = false;
            _everOpenedForWrite = false;
            _outstandingWriteStream = null;

            _storedEntryNameBytes = cd.Filename;
            _storedEntryName = DecodeEntryString(_storedEntryNameBytes);
            DetectEntryNameVersion();

            _lhUnknownExtraFields = null;
            // the cd should have this as null if we aren't in Update mode
            _cdUnknownExtraFields = cd.ExtraFields;
            _cdTrailingExtraFieldData = cd.TrailingExtraFieldData;

            _fileComment = cd.FileComment;

            _compressionLevel = MapCompressionLevel(_generalPurposeBitFlag, CompressionMethod);
        }
        // Initializes a ZipArchiveEntry instance for a new archive entry with a specified compression level.
        internal ZipArchiveEntry(ZipArchive archive, string entryName, CompressionLevel compressionLevel)
            : this(archive, entryName)
        {
            _compressionLevel = compressionLevel;
            if (_compressionLevel == CompressionLevel.NoCompression)
            {
                CompressionMethod = ZipCompressionMethod.Stored;
            }
            _generalPurposeBitFlag = MapDeflateCompressionOption(_generalPurposeBitFlag, _compressionLevel, CompressionMethod);
        }

        // Initializes a ZipArchiveEntry instance for a new archive entry.
        internal ZipArchiveEntry(ZipArchive archive, string entryName)
        {
            _archive = archive;

            _originallyInArchive = false;

            _diskNumberStart = 0;
            _versionMadeByPlatform = CurrentZipPlatform;
            _versionMadeBySpecification = ZipVersionNeededValues.Default;
            _versionToExtract = ZipVersionNeededValues.Default; // this must happen before following two assignment
            _compressionLevel = CompressionLevel.Optimal;
            CompressionMethod = ZipCompressionMethod.Deflate;
            _generalPurposeBitFlag = MapDeflateCompressionOption(0, _compressionLevel, CompressionMethod);
            _lastModified = DateTimeOffset.Now;

            _compressedSize = 0; // we don't know these yet
            _uncompressedSize = 0;
            _externalFileAttr = entryName.EndsWith(Path.DirectorySeparatorChar) || entryName.EndsWith(Path.AltDirectorySeparatorChar)
                                        ? DefaultDirectoryExternalAttributes
                                        : DefaultFileExternalAttributes;

            _offsetOfLocalHeader = 0;
            _storedOffsetOfCompressedData = null;
            _crc32 = 0;

            _compressedBytes = null;
            _storedUncompressedData = null;
            _currentlyOpenForWrite = false;
            _everOpenedForWrite = false;
            _outstandingWriteStream = null;

            FullName = entryName;

            _cdUnknownExtraFields = null;
            _lhUnknownExtraFields = null;

            _fileComment = Array.Empty<byte>();

            if (_storedEntryNameBytes.Length > ushort.MaxValue)
            {
                throw new ArgumentException(SR.EntryNamesTooLong);
            }

            // grab the stream if we're in create mode
            if (_archive.Mode == ZipArchiveMode.Create)
            {
                _archive.AcquireArchiveStream(this);
            }

            Changes = ZipArchive.ChangeState.Unchanged;
        }

        /// <summary>
        /// The ZipArchive that this entry belongs to. If this entry has been deleted, this will return null.
        /// </summary>
        public ZipArchive Archive => _archive;

        [CLSCompliant(false)]
        public uint Crc32 => _crc32;

        /// <summary>
        /// Gets a value that indicates whether the entry is encrypted.
        /// </summary>
        public bool IsEncrypted => (_generalPurposeBitFlag & BitFlagValues.IsEncrypted) != 0;

        /// <summary>
        /// Gets the encryption method used to encrypt the entry.
        /// </summary>
        /// <value>
        /// <see cref="ZipEncryptionMethod.None"/> if the entry is not encrypted;
        /// <see cref="ZipEncryptionMethod.Unknown"/> if the entry uses an unsupported encryption method;
        /// otherwise, the specific encryption method (e.g., <see cref="ZipEncryptionMethod.ZipCrypto"/>,
        /// <see cref="ZipEncryptionMethod.Aes128"/>, <see cref="ZipEncryptionMethod.Aes192"/>,
        /// or <see cref="ZipEncryptionMethod.Aes256"/>).
        /// </value>
        public ZipEncryptionMethod EncryptionMethod => _encryptionMethod;

        /// <summary>
        /// Gets the compression method used to compress the entry.
        /// </summary>
        public ZipCompressionMethod CompressionMethod
        {
            get => _storedCompressionMethod;
            private set
            {
                if (value == ZipCompressionMethod.Deflate)
                {
                    VersionToExtractAtLeast(ZipVersionNeededValues.Deflate);
                }
                else if (value == ZipCompressionMethod.Deflate64)
                {
                    VersionToExtractAtLeast(ZipVersionNeededValues.Deflate64);
                }
                _storedCompressionMethod = value;
            }
        }

        /// <summary>
        /// The compressed size of the entry. If the archive that the entry belongs to is in Create mode, attempts to get this property will always throw an exception. If the archive that the entry belongs to is in update mode, this property will only be valid if the entry has not been opened.
        /// </summary>
        /// <exception cref="InvalidOperationException">This property is not available because the entry has been written to or modified.</exception>
        public long CompressedLength
        {
            get
            {
                if (_everOpenedForWrite)
                {
                    throw new InvalidOperationException(SR.LengthAfterWrite);
                }
                return _compressedSize;
            }
        }

        public int ExternalAttributes
        {
            get
            {
                return (int)_externalFileAttr;
            }
            set
            {
                ThrowIfInvalidArchive();
                _externalFileAttr = (uint)value;
                Changes |= ZipArchive.ChangeState.FixedLengthMetadata;
            }
        }

        /// <summary>
        /// Gets or sets the optional entry comment.
        /// </summary>
        /// <remarks>
        ///The comment encoding is determined by the <c>entryNameEncoding</c> parameter of the <see cref="ZipArchive(Stream,ZipArchiveMode,bool,Encoding?)"/> constructor.
        /// If the comment byte length is larger than <see cref="ushort.MaxValue"/>, it will be truncated when disposing the archive.
        /// </remarks>
        [AllowNull]
        public string Comment
        {
            get => DecodeEntryString(_fileComment);
            set
            {
                _fileComment = ZipHelper.GetEncodedTruncatedBytesFromString(value, _archive.EntryNameAndCommentEncoding, ushort.MaxValue, out bool isUTF8);

                if (isUTF8)
                {
                    _generalPurposeBitFlag |= BitFlagValues.UnicodeFileNameAndComment;
                }
                Changes |= ZipArchive.ChangeState.DynamicLengthMetadata;
            }
        }

        /// <summary>
        /// The relative path of the entry as stored in the Zip archive. Note that Zip archives allow any string to be the path of the entry, including invalid and absolute paths.
        /// </summary>
        public string FullName
        {
            get
            {
                return _storedEntryName;
            }

            [MemberNotNull(nameof(_storedEntryNameBytes))]
            [MemberNotNull(nameof(_storedEntryName))]
            private set
            {
                ArgumentNullException.ThrowIfNull(value, nameof(FullName));

                _storedEntryNameBytes = ZipHelper.GetEncodedTruncatedBytesFromString(
                    value, _archive.EntryNameAndCommentEncoding, 0 /* No truncation */, out bool isUTF8);

                _storedEntryName = value;

                if (isUTF8)
                {
                    _generalPurposeBitFlag |= BitFlagValues.UnicodeFileNameAndComment;
                }
                else
                {
                    _generalPurposeBitFlag &= ~BitFlagValues.UnicodeFileNameAndComment;
                }

                DetectEntryNameVersion();
            }
        }

        /// <summary>
        /// Returns the relative path of the entry in the Zip archive, equivalent to <see cref="FullName"/>.
        /// </summary>
        public override string ToString() => FullName;

        /// <summary>
        /// The last write time of the entry as stored in the Zip archive. When setting this property, the DateTime will be converted to the
        /// Zip timestamp format, which supports a resolution of two seconds. If the data in the last write time field is not a valid Zip timestamp,
        /// an indicator value of 1980 January 1 at midnight will be returned.
        /// </summary>
        /// <remarks>
        /// For a ZipCrypto-encrypted entry that uses a data descriptor and is read from an existing archive in <see cref="ZipArchiveMode.Update"/>,
        /// changing this property in a way that changes the password verification byte without also reopening the entry with its password to
        /// rewrite its data will cause a <see cref="NotSupportedException"/> when the archive is disposed, because the existing encrypted data
        /// can't be kept consistent with the new timestamp without re-encrypting.
        /// </remarks>
        /// <exception cref="NotSupportedException">An attempt to set this property was made, but the ZipArchive that this entry belongs to was
        /// opened in read-only mode.</exception>
        /// <exception cref="ArgumentOutOfRangeException">An attempt was made to set this property to a value that cannot be represented in the
        /// Zip timestamp format. The earliest date/time that can be represented is 1980 January 1 0:00:00 (midnight), and the last date/time
        /// that can be represented is 2107 December 31 23:59:58 (one second before midnight).</exception>
        public DateTimeOffset LastWriteTime
        {
            get
            {
                return _lastModified;
            }
            set
            {
                ThrowIfInvalidArchive();
                if (_archive.Mode == ZipArchiveMode.Read)
                {
                    throw new NotSupportedException(SR.ReadOnlyArchive);
                }
                if (_archive.Mode == ZipArchiveMode.Create && _everOpenedForWrite)
                {
                    throw new IOException(SR.FrozenAfterWrite);
                }
                if (value.DateTime.Year < ZipHelper.ValidZipDate_YearMin || value.DateTime.Year > ZipHelper.ValidZipDate_YearMax)
                {
                    throw new ArgumentOutOfRangeException(nameof(value), SR.DateTimeOutOfRange);
                }

                _lastModified = value;
                Changes |= ZipArchive.ChangeState.FixedLengthMetadata;
            }
        }

        /// <summary>
        /// The uncompressed size of the entry. This property is not valid in Create mode, and it is only valid in Update mode if the entry has not been opened.
        /// </summary>
        /// <exception cref="InvalidOperationException">This property is not available because the entry has been written to or modified.</exception>
        public long Length
        {
            get
            {
                if (_everOpenedForWrite)
                {
                    throw new InvalidOperationException(SR.LengthAfterWrite);
                }
                return _uncompressedSize;
            }
        }

        /// <summary>
        /// The filename of the entry. This is equivalent to the substring of Fullname that follows the final directory separator character.
        /// </summary>
        public string Name => ParseFileName(FullName, _versionMadeByPlatform);

        /// <summary>
        /// Gets the "version made by" field of the entry as stored in the archive's central directory record.
        /// </summary>
        /// <remarks>
        /// As defined by the ZIP file format specification, the low byte contains the version of the specification used to create the entry, and the high byte identifies the host system (platform) compatibility.
        /// </remarks>
        [CLSCompliant(false)]
        public ushort VersionMadeBy => (ushort)(((byte)_versionMadeByPlatform << 8) | (byte)_versionMadeBySpecification);

        internal ZipArchive.ChangeState Changes { get; private set; }

        internal bool OriginallyInArchive => _originallyInArchive;

        internal long OffsetOfLocalHeader => _offsetOfLocalHeader;

        /// <summary>
        /// Deletes the entry from the archive.
        /// </summary>
        /// <exception cref="IOException">The entry is already open for reading or writing.</exception>
        /// <exception cref="NotSupportedException">The ZipArchive that this entry belongs to was opened in a mode other than ZipArchiveMode.Update. </exception>
        /// <exception cref="ObjectDisposedException">The ZipArchive that this entry belongs to has been disposed.</exception>
        public void Delete()
        {
            if (_archive == null)
            {
                return;
            }

            if (_currentlyOpenForWrite)
            {
                throw new IOException(SR.DeleteOpenEntry);
            }

            if (_archive.Mode != ZipArchiveMode.Update)
            {
                throw new NotSupportedException(SR.DeleteOnlyInUpdate);
            }

            _archive.ThrowIfDisposed();

            _archive.RemoveEntry(this);
            _archive = null!;
            UnloadStreams();
        }

        /// <summary>
        /// Opens the entry. If the archive that the entry belongs to was opened in Read mode, the returned stream will be readable, and it may or may not be seekable. If Create mode, the returned stream will be writable and not seekable. If Update mode, the returned stream will be readable, writable, seekable, and support SetLength.
        /// </summary>
        /// <returns>A Stream that represents the contents of the entry.</returns>
        /// <exception cref="IOException">The entry is already currently open for writing. -or- The entry has been deleted from the archive. -or- The archive that this entry belongs to was opened in ZipArchiveMode.Create, and this entry has already been written to once.</exception>
        /// <exception cref="InvalidDataException">The entry is missing from the archive or is corrupt and cannot be read. -or- The entry has been compressed using a compression method that is not supported.</exception>
        /// <exception cref="ObjectDisposedException">The ZipArchive that this entry belongs to has been disposed.</exception>
        public Stream Open()
        {
            ThrowIfInvalidArchive();
            return OpenCore(InferAccessFromMode());
        }


        /// <summary>
        /// Opens the entry for reading or updating with the specified password.
        /// If the entry is not encrypted, the password is ignored and the entry is opened normally.
        /// </summary>
        /// <returns>A Stream that represents the contents of the entry.</returns>
        /// <exception cref="IOException">The entry is already currently open for writing. -or- The entry has been deleted from the archive. -or- The archive that this entry belongs to was opened in ZipArchiveMode.Create, and this entry has already been written to once.</exception>
        /// <exception cref="InvalidDataException">The entry is missing from the archive or is corrupt and cannot be read. -or- The entry has been compressed using a compression method that is not supported.</exception>
        /// <exception cref="ObjectDisposedException">The ZipArchive that this entry belongs to has been disposed.</exception>
        /// <exception cref="InvalidOperationException">The requested access is not compatible with the archive's open mode.</exception>
        /// <param name="password">The password used to decrypt the entry. If the entry is not encrypted, this parameter is ignored.</param>
        public Stream Open(ReadOnlySpan<char> password)
        {
            ThrowIfInvalidArchive();

            if (IsEncrypted && password.IsEmpty)
            {
                throw new ArgumentException(SR.PasswordRequired, nameof(password));
            }

            return OpenCore(InferAccessFromMode(), password);
        }

        /// <summary>
        /// Opens the entry with the specified access mode. This allows for more granular control over the returned stream's capabilities.
        /// </summary>
        /// <param name="access">The file access mode for the returned stream.</param>
        /// <returns>A <see cref="Stream"/> that represents the contents of the entry with the specified access capabilities.</returns>
        /// <remarks>
        /// <para>The allowed <paramref name="access"/> values depend on the <see cref="ZipArchiveMode"/>:</para>
        /// <list type="bullet">
        /// <item><description><see cref="ZipArchiveMode.Read"/>: Only <see cref="FileAccess.Read"/> is allowed.</description></item>
        /// <item><description><see cref="ZipArchiveMode.Create"/>: <see cref="FileAccess.Write"/> and <see cref="FileAccess.ReadWrite"/> are allowed (both write-only).</description></item>
        /// <item><description><see cref="ZipArchiveMode.Update"/>: All values are allowed. <see cref="FileAccess.Read"/> provides a read-only stream over the entry's current content, including any modifications made in the current session. <see cref="FileAccess.Write"/> discards existing content and provides an empty writable stream. <see cref="FileAccess.ReadWrite"/> loads existing content into memory (equivalent to <see cref="Open()"/>).</description></item>
        /// </list>
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="access"/> is not a valid <see cref="FileAccess"/> value.</exception>
        /// <exception cref="InvalidOperationException">The requested access is not compatible with the archive's open mode.</exception>
        /// <exception cref="IOException">The entry is already currently open for writing. -or- The entry has been deleted from the archive. -or- The archive that this entry belongs to was opened in ZipArchiveMode.Create, and this entry has already been written to once.</exception>
        /// <exception cref="InvalidDataException">The entry is missing from the archive or is corrupt and cannot be read. -or- The entry has been compressed using a compression method that is not supported.</exception>
        /// <exception cref="ObjectDisposedException">The ZipArchive that this entry belongs to has been disposed.</exception>
        public Stream Open(FileAccess access)
        {
            ThrowIfInvalidArchive();
            ValidateAccessForMode(access);
            return OpenCore(access);
        }

        public Stream Open(FileAccess access, ReadOnlySpan<char> password)
        {
            ThrowIfInvalidArchive();
            ValidateAccessForMode(access);

            if (IsEncrypted && password.IsEmpty)
            {
                throw new ArgumentException(SR.PasswordRequired, nameof(password));
            }

            return OpenCore(access, password);
        }

        /// <summary>
        /// Asynchronously opens the entry. If the archive that the entry belongs to was opened in Read mode, the returned stream will be readable, and it may or may not be seekable. If Create mode, the returned stream will be writable and not seekable. If Update mode, the returned stream will be readable, writable, seekable, and support SetLength.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A Stream that represents the contents of the entry.</returns>
        /// <exception cref="IOException">The entry is already currently open for writing. -or- The entry has been deleted from the archive. -or- The archive that this entry belongs to was opened in ZipArchiveMode.Create, and this entry has already been written to once.</exception>
        /// <exception cref="InvalidDataException">The entry is missing from the archive or is corrupt and cannot be read. -or- The entry has been compressed using a compression method that is not supported.</exception>
        /// <exception cref="ObjectDisposedException">The ZipArchive that this entry belongs to has been disposed.</exception>
        public Task<Stream> OpenAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfInvalidArchive();
            return OpenCoreAsync<AsyncReadWriteAdapter>(InferAccessFromMode(), default, cancellationToken).AsTask();
        }

        /// <summary>
        /// Asynchronously opens the entry with the specified access mode. This allows for more granular control over the returned stream's capabilities.
        /// </summary>
        /// <param name="access">The file access mode for the returned stream.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A <see cref="Task{Stream}"/> that represents the asynchronous open operation.</returns>
        /// <remarks>
        /// <para>The allowed <paramref name="access"/> values depend on the <see cref="ZipArchiveMode"/>:</para>
        /// <list type="bullet">
        /// <item><description><see cref="ZipArchiveMode.Read"/>: Only <see cref="FileAccess.Read"/> is allowed.</description></item>
        /// <item><description><see cref="ZipArchiveMode.Create"/>: <see cref="FileAccess.Write"/> and <see cref="FileAccess.ReadWrite"/> are allowed (both write-only).</description></item>
        /// <item><description><see cref="ZipArchiveMode.Update"/>: All values are allowed. <see cref="FileAccess.Read"/> provides a read-only stream over the entry's current content, including any modifications made in the current session. <see cref="FileAccess.Write"/> discards existing content and provides an empty writable stream. <see cref="FileAccess.ReadWrite"/> loads existing content into memory (equivalent to <see cref="OpenAsync(CancellationToken)"/>).</description></item>
        /// </list>
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="access"/> is not a valid <see cref="FileAccess"/> value.</exception>
        /// <exception cref="InvalidOperationException">The requested access is not compatible with the archive's open mode.</exception>
        /// <exception cref="IOException">The entry is already currently open for writing. -or- The entry has been deleted from the archive. -or- The archive that this entry belongs to was opened in ZipArchiveMode.Create, and this entry has already been written to once.</exception>
        /// <exception cref="InvalidDataException">The entry is missing from the archive or is corrupt and cannot be read. -or- The entry has been compressed using a compression method that is not supported.</exception>
        /// <exception cref="ObjectDisposedException">The ZipArchive that this entry belongs to has been disposed.</exception>
        public Task<Stream> OpenAsync(FileAccess access, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfInvalidArchive();
            ValidateAccessForMode(access);
            return OpenCoreAsync<AsyncReadWriteAdapter>(access, default, cancellationToken).AsTask();
        }

        /// <summary>
        /// Asynchronously opens the entry with the specified access mode and password for decrypting encrypted entries.
        /// </summary>
        /// <param name="access">The file access mode for the returned stream.</param>
        /// <param name="password">The password used to decrypt the encrypted entry.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A <see cref="Task{Stream}"/> that represents the asynchronous open operation.</returns>
        /// <remarks>
        /// <para>The allowed <paramref name="access"/> values depend on the <see cref="ZipArchiveMode"/>:</para>
        /// <list type="bullet">
        /// <item><description><see cref="ZipArchiveMode.Read"/>: Only <see cref="FileAccess.Read"/> is allowed.</description></item>
        /// <item><description><see cref="ZipArchiveMode.Create"/>: <see cref="FileAccess.Write"/> and <see cref="FileAccess.ReadWrite"/> are allowed; <see cref="FileAccess.Read"/> is not allowed. The <paramref name="password"/> is only used when decrypting existing encrypted entries and is not used when opening a newly created entry for writing.</description></item>
        /// <item><description><see cref="ZipArchiveMode.Update"/>: All values are allowed for encrypted entries.</description></item>
        /// </list>
        /// </remarks>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="access"/> is not a valid <see cref="FileAccess"/> value.</exception>
        /// <exception cref="InvalidOperationException">The requested access is not compatible with the archive's open mode.</exception>
        /// <exception cref="IOException">The entry is already currently open for writing. -or- The entry has been deleted from the archive.</exception>
        /// <exception cref="ObjectDisposedException">The ZipArchive that this entry belongs to has been disposed.</exception>
        public Task<Stream> OpenAsync(FileAccess access, ReadOnlySpan<char> password, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfInvalidArchive();
            ValidateAccessForMode(access);

            if (IsEncrypted && password.IsEmpty)
            {
                throw new ArgumentException(SR.PasswordRequired, nameof(password));
            }

            return OpenCoreAsync<AsyncReadWriteAdapter>(access, password, cancellationToken).AsTask();
        }

        /// <summary>
        /// Asynchronously opens the entry and uses the specified password to decrypt it if it is encrypted.
        /// If the archive that the entry belongs to was opened in Read mode, the returned stream will be readable, and it may or may not be seekable. If Create mode, the returned stream will be writable and not seekable. If Update mode, the returned stream will be readable, writable, seekable, and support <see cref="Stream.SetLength(long)" />.
        /// </summary>
        /// <param name="password">The password used to decrypt the encrypted entry.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task whose result is a stream that represents the contents of the entry.</returns>
        /// <remarks>
        /// <para>If the entry is not encrypted, <paramref name="password" /> is ignored.</para>
        /// </remarks>
        /// <exception cref="ArgumentException">The entry is encrypted and <paramref name="password" /> is empty.</exception>
        /// <exception cref="IOException">The entry is already currently open for writing. -or- The entry has been deleted from the archive. -or- The archive that this entry belongs to was opened in <see cref="ZipArchiveMode.Create" />, and this entry has already been written to once.</exception>
        /// <exception cref="InvalidDataException">The entry is missing from the archive or is corrupt and cannot be read. -or- The entry has been compressed using a compression method that is not supported.</exception>
        /// <exception cref="ObjectDisposedException">The <see cref="ZipArchive" /> that this entry belongs to has been disposed.</exception>
        public Task<Stream> OpenAsync(ReadOnlySpan<char> password, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfInvalidArchive();

            if (IsEncrypted && password.IsEmpty)
            {
                throw new ArgumentException(SR.PasswordRequired, nameof(password));
            }

            return OpenCoreAsync<AsyncReadWriteAdapter>(InferAccessFromMode(), password, cancellationToken).AsTask();
        }

        private FileAccess InferAccessFromMode() => _archive.Mode switch
        {
            ZipArchiveMode.Read => FileAccess.Read,
            ZipArchiveMode.Create => FileAccess.Write,
            _ => FileAccess.ReadWrite
        };

        private void ValidateAccessForMode(FileAccess access)
        {
            if (access is not (FileAccess.Read or FileAccess.Write or FileAccess.ReadWrite))
            {
                throw new ArgumentOutOfRangeException(nameof(access), SR.InvalidFileAccess);
            }

            switch (_archive.Mode)
            {
                case ZipArchiveMode.Read:
                    if (access != FileAccess.Read)
                    {
                        throw new InvalidOperationException(SR.CannotBeWrittenInReadMode);
                    }
                    break;
                case ZipArchiveMode.Create:
                    if (access == FileAccess.Read)
                    {
                        throw new InvalidOperationException(SR.CannotBeReadInCreateMode);
                    }
                    break;
            }
        }

        private Stream OpenCore(FileAccess access, ReadOnlySpan<char> password = default)
        {
            ValueTask<Stream> vt = OpenCoreAsync<SyncReadWriteAdapter>(access, password, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous Open completed asynchronously.");
            return vt.GetAwaiter().GetResult();
        }

        private ValueTask<Stream> OpenCoreAsync<TAdapter>(FileAccess access, ReadOnlySpan<char> password, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            bool usePassword = IsEncrypted && !password.IsEmpty;

            switch (_archive.Mode)
            {
                case ZipArchiveMode.Read:
                    return OpenInReadModeCoreAsync<TAdapter>(checkOpenable: true, password, cancellationToken);
                case ZipArchiveMode.Create:
                    return ValueTask.FromResult<Stream>(OpenInWriteMode());
                case ZipArchiveMode.Update:
                default:
                    Debug.Assert(_archive.Mode == ZipArchiveMode.Update);
                    if (IsEncrypted && password.IsEmpty && access != FileAccess.Read)
                    {
                        throw new ArgumentException(SR.PasswordRequired, nameof(password));
                    }

                    return access switch
                    {
                        FileAccess.Read => _storedUncompressedData is not null || !_originallyInArchive
                            ? OpenInUpdateModeForReadCoreAsync<TAdapter>(cancellationToken)
                            : OpenInReadModeCoreAsync<TAdapter>(checkOpenable: true, password, cancellationToken),
                        FileAccess.Write => usePassword
                            ? OpenInUpdateModeWithPasswordCoreAsync<TAdapter>(loadExistingContent: false, password, cancellationToken)
                            : OpenInUpdateModeCoreAsync<TAdapter>(loadExistingContent: false, cancellationToken),
                        _ => usePassword
                            ? OpenInUpdateModeWithPasswordCoreAsync<TAdapter>(loadExistingContent: true, password, cancellationToken)
                            : OpenInUpdateModeCoreAsync<TAdapter>(loadExistingContent: true, cancellationToken),
                    };
            }
        }

        private string DecodeEntryString(byte[] entryStringBytes)
        {
            Debug.Assert(entryStringBytes != null);

            Encoding readEntryStringEncoding =
                (_generalPurposeBitFlag & BitFlagValues.UnicodeFileNameAndComment) == BitFlagValues.UnicodeFileNameAndComment
                ? Encoding.UTF8
                : _archive?.EntryNameAndCommentEncoding ?? Encoding.UTF8;

            return readEntryStringEncoding.GetString(entryStringBytes);
        }

        // Only allow opening ZipArchives with large ZipArchiveEntries in update mode when running in a 64-bit process.
        // This is for compatibility with old behavior that threw an exception for all process bitnesses, because this
        // will not work in a 32-bit process.
        private static readonly bool s_allowLargeZipArchiveEntriesInUpdateMode = IntPtr.Size > 4;

        internal bool EverOpenedForWrite => _everOpenedForWrite;

        internal long GetOffsetOfCompressedData()
        {
            ValueTask<long> vt = GetOffsetOfCompressedDataCoreAsync<SyncReadWriteAdapter>(CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous GetOffsetOfCompressedData completed asynchronously.");
            return vt.GetAwaiter().GetResult();
        }

        internal Task<long> GetOffsetOfCompressedDataAsync(CancellationToken cancellationToken) =>
            GetOffsetOfCompressedDataCoreAsync<AsyncReadWriteAdapter>(cancellationToken).AsTask();

        private async ValueTask<long> GetOffsetOfCompressedDataCoreAsync<TAdapter>(CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_storedOffsetOfCompressedData == null)
            {
                _archive.ArchiveStream.Seek(_offsetOfLocalHeader, SeekOrigin.Begin);

                if (!await TrySkipLocalFileHeaderBlockCoreAsync<TAdapter>(_archive.ArchiveStream, cancellationToken).ConfigureAwait(false))
                {
                    throw new InvalidDataException(SR.LocalFileHeaderCorrupt);
                }

                _storedOffsetOfCompressedData = _archive.ArchiveStream.Position;
            }

            return _storedOffsetOfCompressedData.Value;
        }

        /// <summary>
        /// Reads and caches the AES encryption salt from the local file data area.
        /// Called during central directory parsing for AES-encrypted entries so that
        /// the salt is available for key derivation without additional I/O at open time.
        /// </summary>
        internal void ReadEncryptionSaltIfNeeded()
        {
            ValueTask vt = ReadEncryptionSaltIfNeededCoreAsync<SyncReadWriteAdapter>(CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous ReadEncryptionSaltIfNeeded completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        internal Task ReadEncryptionSaltIfNeededAsync(CancellationToken cancellationToken) =>
            ReadEncryptionSaltIfNeededCoreAsync<AsyncReadWriteAdapter>(cancellationToken).AsTask();

        internal async ValueTask ReadEncryptionSaltIfNeededCoreAsync<TAdapter>(CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (!IsAesEncrypted || !_originallyInArchive || OperatingSystem.IsBrowser() || OperatingSystem.IsWasi())
            {
                return;
            }

            // A corrupt central directory can point the local header offset past the end of the
            // archive. Seeking there throws ArgumentOutOfRangeException on some streams (e.g.
            // MemoryStream). Mirror the check in IsOpenableInitialVerifications and defer the error
            // to when the entry is actually opened, same as for non AES encrypted entries.
            if (_offsetOfLocalHeader > _archive.ArchiveStream.Length)
            {
                return;
            }

            long savedPosition = _archive.ArchiveStream.Position;
            try
            {
                long offset = await GetOffsetOfCompressedDataCoreAsync<TAdapter>(cancellationToken).ConfigureAwait(false);
                _archive.ArchiveStream.Seek(offset, SeekOrigin.Begin);

                int keySizeBits = GetAesKeySizeBits(Encryption);
                int saltSize = WinZipAesStream.GetSaltSize(keySizeBits);
                _aesSalt = new byte[saltSize];
                await TAdapter.ReadExactlyAsync(_archive.ArchiveStream, _aesSalt, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
            {
                _aesSalt = null;
            }
            finally
            {
                _archive.ArchiveStream.Seek(savedPosition, SeekOrigin.Begin);
            }
        }

        private MemoryStream GetUncompressedData(ReadOnlySpan<char> password = default)
        {
            ValueTask<MemoryStream> vt = GetUncompressedDataCoreAsync<SyncReadWriteAdapter>(password, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous GetUncompressedData completed asynchronously.");
            return vt.GetAwaiter().GetResult();
        }

        private Task<MemoryStream> GetUncompressedDataAsync(CancellationToken cancellationToken) =>
            GetUncompressedDataCoreAsync<AsyncReadWriteAdapter>(default, cancellationToken).AsTask();

        private ValueTask<MemoryStream> GetUncompressedDataCoreAsync<TAdapter>(ReadOnlySpan<char> password, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_storedUncompressedData is not null)
            {
                return ValueTask.FromResult(_storedUncompressedData);
            }

            if ((ulong)_uncompressedSize > (ulong)Array.MaxLength)
            {
                _currentlyOpenForWrite = false;
                throw new InvalidDataException(SR.EntryUncompressedSizeTooLargeForUpdateMode);
            }

            GetReadModeDecryptionState(password, out WinZipAesKeyMaterial? aesKeys, out ZipCryptoKeys? zipCryptoKeys, out byte zipCryptoCheckByte);
            return GetUncompressedDataCoreAsync<TAdapter>(aesKeys, zipCryptoKeys, zipCryptoCheckByte, cancellationToken);
        }

        private ValueTask<MemoryStream> GetUncompressedDataCoreAsync<TAdapter>(WinZipAesKeyMaterial? aesKeys, ZipCryptoKeys? zipCryptoKeys, byte zipCryptoCheckByte, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (_storedUncompressedData is not null)
            {
                return ValueTask.FromResult(_storedUncompressedData);
            }

            if ((ulong)_uncompressedSize > (ulong)Array.MaxLength)
            {
                _currentlyOpenForWrite = false;
                throw new InvalidDataException(SR.EntryUncompressedSizeTooLargeForUpdateMode);
            }

            ValueTask<Stream> decompressorTask = default;
            bool readOriginalData = _originallyInArchive;
            if (readOriginalData)
            {
                decompressorTask = OpenInReadModeCoreAsync<TAdapter>(checkOpenable: false, aesKeys, zipCryptoKeys, zipCryptoCheckByte, cancellationToken);
            }

            return GetUncompressedDataCoreAsync(decompressorTask, readOriginalData, cancellationToken);

            async ValueTask<MemoryStream> GetUncompressedDataCoreAsync(ValueTask<Stream> streamTask, bool readOriginalData, CancellationToken token)
            {
                _storedUncompressedData = new MemoryStream((int)_uncompressedSize);

                if (readOriginalData)
                {
                    Stream? decompressor = null;
                    try
                    {
                        // Acquiring the stream (e.g. validating the ZipCrypto check byte or AES auth code) can
                        // fail with InvalidDataException on a wrong password, so it must be inside this try/catch
                        // too, not just the copy below - otherwise a wrong-password failure would leave
                        // _currentlyOpenForWrite set and _storedUncompressedData allocated, and a subsequent
                        // retry with the correct password would fail with UpdateModeOneStream.
                        decompressor = await streamTask.ConfigureAwait(false);
                        await TAdapter.CopyToAsync(decompressor, _storedUncompressedData, token).ConfigureAwait(false);
                    }
                    catch (InvalidDataException)
                    {
                        MemoryStream storedUncompressedData = _storedUncompressedData;
                        await TAdapter.DisposeAsync(storedUncompressedData).ConfigureAwait(false);
                        _storedUncompressedData = null;
                        _currentlyOpenForWrite = false;
                        _everOpenedForWrite = false;
                        _derivedZipCryptoKeyMaterial = null;
                        _derivedAesKeyMaterial = null;
                        throw;
                    }
                    finally
                    {
                        if (decompressor is not null)
                        {
                            await TAdapter.DisposeAsync(decompressor).ConfigureAwait(false);
                        }
                    }
                }

                return _storedUncompressedData;
            }
        }
        // does almost everything you need to do to forget about this entry
        // writes the local header/data, gets rid of all the data,
        // closes all of the streams except for the very outermost one that
        // the user holds on to and is responsible for closing
        //
        // after calling this, and only after calling this can we be guaranteed
        // that we are reading to write the central directory
        //
        // should only throw an exception in extremely exceptional cases because it is called from dispose
        internal void WriteAndFinishLocalEntry(bool forceWrite)
        {
            ValueTask vt = WriteAndFinishLocalEntryCoreAsync<SyncReadWriteAdapter>(forceWrite, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous WriteAndFinishLocalEntry completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        internal Task WriteAndFinishLocalEntryAsync(bool forceWrite, CancellationToken cancellationToken) =>
            WriteAndFinishLocalEntryCoreAsync<AsyncReadWriteAdapter>(forceWrite, cancellationToken).AsTask();

        internal async ValueTask WriteAndFinishLocalEntryCoreAsync<TAdapter>(bool forceWrite, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            await CloseStreamsCoreAsync<TAdapter>().ConfigureAwait(false);
            await WriteLocalFileHeaderAndDataIfNeededCoreAsync<TAdapter>(forceWrite, cancellationToken).ConfigureAwait(false);
            await UnloadStreamsCoreAsync<TAdapter>().ConfigureAwait(false);
        }

        private bool WriteCentralDirectoryFileHeaderInitialize(bool forceWrite, out Zip64ExtraField? zip64ExtraField, out uint compressedSizeTruncated, out uint uncompressedSizeTruncated, out ushort extraFieldLength, out uint offsetOfLocalHeaderTruncated)
        {
            // This part is simple, because we should definitely know the sizes by this time

            // _storedEntryNameBytes only gets set when we read in or call moveTo. MoveTo does a check, and
            // reading in should not be able to produce an entryname longer than ushort.MaxValue
            // _fileComment only gets set when we read in or set the FileComment property. This performs its own
            // length check.
            Debug.Assert(_storedEntryNameBytes.Length <= ushort.MaxValue);
            Debug.Assert(_fileComment.Length <= ushort.MaxValue);

            // decide if we need the Zip64 extra field:
            zip64ExtraField = null;

            if (AreSizesTooLarge
#if DEBUG_FORCE_ZIP64
                || _archive._forceZip64
#endif
                )
            {
                compressedSizeTruncated = ZipHelper.Mask32Bit;
                uncompressedSizeTruncated = ZipHelper.Mask32Bit;

                // If we have one of the sizes, the other must go in there as speced for LH, but not necessarily for CH, but we do it anyways
                zip64ExtraField = new()
                {
                    CompressedSize = _compressedSize,
                    UncompressedSize = _uncompressedSize
                };
            }
            else
            {
                compressedSizeTruncated = (uint)_compressedSize;
                uncompressedSizeTruncated = (uint)_uncompressedSize;
            }


            if (IsOffsetTooLarge
#if DEBUG_FORCE_ZIP64
                || _archive._forceZip64
#endif
                )
            {
                offsetOfLocalHeaderTruncated = ZipHelper.Mask32Bit;

                // If we already created a zip64 extra field for sizes, add the offset to it
                // Otherwise, create a new one for just the offset
                zip64ExtraField ??= new();
                zip64ExtraField.LocalHeaderOffset = _offsetOfLocalHeader;
            }
            else
            {
                offsetOfLocalHeaderTruncated = (uint)_offsetOfLocalHeader;
            }

            if (zip64ExtraField != null)
            {
                VersionToExtractAtLeast(ZipVersionNeededValues.Zip64);
            }


            WinZipAesExtraField? aesExtraField = null;
            int aesExtraFieldSize = 0;

            if (IsAesEncrypted)
            {
                aesExtraField = CreateAesExtraField();
                aesExtraFieldSize = WinZipAesExtraField.TotalSize;
            }

            // determine if we can fit zip64 extra field and original extra fields all in
            // When using AES encryption, exclude the AES tag from currExtraFieldDataLength since we're writing a new one
            int currExtraFieldDataLength = IsAesEncrypted
                ? ZipGenericExtraField.TotalSizeExcludingTag(_cdUnknownExtraFields, _cdTrailingExtraFieldData?.Length ?? 0, WinZipAesExtraField.HeaderId)
                : ZipGenericExtraField.TotalSize(_cdUnknownExtraFields, _cdTrailingExtraFieldData?.Length ?? 0);
            int bigExtraFieldLength = (zip64ExtraField != null ? zip64ExtraField.TotalSize : 0)
                                      + aesExtraFieldSize
                                      + currExtraFieldDataLength;

            if (bigExtraFieldLength > ushort.MaxValue)
            {
                extraFieldLength = (ushort)((zip64ExtraField != null ? zip64ExtraField.TotalSize : 0) + aesExtraFieldSize);
                _cdUnknownExtraFields = null;
            }
            else
            {
                extraFieldLength = (ushort)bigExtraFieldLength;
            }

            if (_originallyInArchive && Changes == ZipArchive.ChangeState.Unchanged && !forceWrite)
            {
                long centralDirectoryHeaderLength = ZipCentralDirectoryFileHeader.FieldLocations.DynamicData
                    + _storedEntryNameBytes.Length
                    + extraFieldLength
                    + _fileComment.Length;

                _archive.ArchiveStream.Seek(centralDirectoryHeaderLength, SeekOrigin.Current);

                return false;
            }

            return true;
        }

        private void WriteCentralDirectoryFileHeaderPrepare(Span<byte> cdStaticHeader, uint compressedSizeTruncated, uint uncompressedSizeTruncated, ushort extraFieldLength, uint offsetOfLocalHeaderTruncated)
        {
            // The central directory file header begins with the below constant-length structure:
            // Central directory file header signature  (4 bytes)
            // Version made by Specification (version)  (1 byte)
            // Version made by Compatibility (type)     (1 byte)
            // Minimum version needed to extract        (2 bytes)
            // General Purpose bit flag                 (2 bytes)
            // The Compression method                   (2 bytes)
            // File last modification time and date     (4 bytes)
            // CRC-32                                   (4 bytes)
            // Compressed Size                          (4 bytes)
            // Uncompressed Size                        (4 bytes)
            // File Name Length                         (2 bytes)
            // Extra Field Length                       (2 bytes)
            // File Comment Length                      (2 bytes)
            // Start Disk Number                        (2 bytes)
            // Internal File Attributes                 (2 bytes)
            // External File Attributes                 (4 bytes)
            // Offset Of Local Header                   (4 bytes)

            ZipCentralDirectoryFileHeader.SignatureConstantBytes.CopyTo(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.Signature..]);
            cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.VersionMadeBySpecification] = (byte)_versionMadeBySpecification;
            cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.VersionMadeByCompatibility] = (byte)CurrentZipPlatform;
            BinaryPrimitives.WriteUInt16LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.VersionNeededToExtract..], (ushort)_versionToExtract);
            BinaryPrimitives.WriteUInt16LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.GeneralPurposeBitFlags..], (ushort)_generalPurposeBitFlag);

            // For AES encryption, write compression method 99 (Aes) in the header
            ushort compressionMethodToWrite = IsAesEncrypted ? (ushort)WinZipAesMethod : (ushort)CompressionMethod;
            BinaryPrimitives.WriteUInt16LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.CompressionMethod..], compressionMethodToWrite);

            BinaryPrimitives.WriteUInt32LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.LastModified..], ZipHelper.DateTimeToDosTime(_lastModified.DateTime));
            BinaryPrimitives.WriteUInt32LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.Crc32..], Crc32ToWrite);
            BinaryPrimitives.WriteUInt32LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.CompressedSize..], compressedSizeTruncated);
            BinaryPrimitives.WriteUInt32LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.UncompressedSize..], uncompressedSizeTruncated);
            BinaryPrimitives.WriteUInt16LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.FilenameLength..], (ushort)_storedEntryNameBytes.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.ExtraFieldLength..], extraFieldLength);
            BinaryPrimitives.WriteUInt16LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.FileCommentLength..], (ushort)_fileComment.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.DiskNumberStart..], 0);
            BinaryPrimitives.WriteUInt16LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.InternalFileAttributes..], 0);
            BinaryPrimitives.WriteUInt32LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.ExternalFileAttributes..], _externalFileAttr);
            BinaryPrimitives.WriteUInt32LittleEndian(cdStaticHeader[ZipCentralDirectoryFileHeader.FieldLocations.RelativeOffsetOfLocalHeader..], offsetOfLocalHeaderTruncated);
        }

        // should only throw an exception in extremely exceptional cases because it is called from dispose
        internal void WriteCentralDirectoryFileHeader(bool forceWrite)
        {
            ValueTask vt = WriteCentralDirectoryFileHeaderCoreAsync<SyncReadWriteAdapter>(forceWrite, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous WriteCentralDirectoryFileHeader completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        internal Task WriteCentralDirectoryFileHeaderAsync(bool forceWrite, CancellationToken cancellationToken) =>
            WriteCentralDirectoryFileHeaderCoreAsync<AsyncReadWriteAdapter>(forceWrite, cancellationToken).AsTask();

        internal async ValueTask WriteCentralDirectoryFileHeaderCoreAsync<TAdapter>(bool forceWrite, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (WriteCentralDirectoryFileHeaderInitialize(forceWrite, out Zip64ExtraField? zip64ExtraField, out uint compressedSizeTruncated, out uint uncompressedSizeTruncated, out ushort extraFieldLength, out uint offsetOfLocalHeaderTruncated))
            {
                byte[] rented = ArrayPool<byte>.Shared.Rent(ZipCentralDirectoryFileHeader.BlockConstantSectionSize);
                try
                {
                    Memory<byte> cdStaticHeader = rented.AsMemory(0, ZipCentralDirectoryFileHeader.BlockConstantSectionSize);
                    WriteCentralDirectoryFileHeaderPrepare(cdStaticHeader.Span, compressedSizeTruncated, uncompressedSizeTruncated, extraFieldLength, offsetOfLocalHeaderTruncated);

                    await TAdapter.WriteAsync(_archive.ArchiveStream, cdStaticHeader, cancellationToken).ConfigureAwait(false);
                    await TAdapter.WriteAsync(_archive.ArchiveStream, _storedEntryNameBytes, cancellationToken).ConfigureAwait(false);

                    if (zip64ExtraField is not null)
                    {
                        await WriteZip64ExtraFieldCoreAsync<TAdapter>(zip64ExtraField, _archive.ArchiveStream, cancellationToken).ConfigureAwait(false);
                    }

                    if (UseAesEncryption)
                    {
                        await WriteWinZipAesExtraFieldCoreAsync<TAdapter>(CreateAesExtraField(), _archive.ArchiveStream, cancellationToken).ConfigureAwait(false);
                        await WriteGenericExtraFieldsExcludingTagCoreAsync<TAdapter>(_cdUnknownExtraFields, _cdTrailingExtraFieldData ?? Array.Empty<byte>(), _archive.ArchiveStream, WinZipAesExtraField.HeaderId, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await WriteGenericExtraFieldsCoreAsync<TAdapter>(_cdUnknownExtraFields, _cdTrailingExtraFieldData ?? Array.Empty<byte>(), _archive.ArchiveStream, cancellationToken).ConfigureAwait(false);
                    }

                    if (_fileComment.Length > 0)
                    {
                        await TAdapter.WriteAsync(_archive.ArchiveStream, _fileComment, cancellationToken).ConfigureAwait(false);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            }
        }

        // throws exception if fails, will get called on every relevant entry before closing in update mode
        // can throw InvalidDataException
        internal void LoadLocalHeaderExtraFieldIfNeeded()
        {
            ValueTask vt = LoadLocalHeaderExtraFieldIfNeededCoreAsync<SyncReadWriteAdapter>(CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous LoadLocalHeaderExtraFieldIfNeeded completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        internal Task LoadLocalHeaderExtraFieldIfNeededAsync(CancellationToken cancellationToken) =>
            LoadLocalHeaderExtraFieldIfNeededCoreAsync<AsyncReadWriteAdapter>(cancellationToken).AsTask();

        internal async ValueTask LoadLocalHeaderExtraFieldIfNeededCoreAsync<TAdapter>(CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            Debug.Assert((await IsOpenableCoreAsync<TAdapter>(false, true, cancellationToken).ConfigureAwait(false)).Openable);

            if (_originallyInArchive)
            {
                _archive.ArchiveStream.Seek(_offsetOfLocalHeader, SeekOrigin.Begin);
                (_lhUnknownExtraFields, _lhTrailingExtraFieldData, _lhUsesZip64) =
                    await GetLocalHeaderExtraFieldsCoreAsync<TAdapter>(_archive.ArchiveStream, cancellationToken).ConfigureAwait(false);
            }
        }

        private byte[][] LoadCompressedBytesIfNeededInitialize(out int maxSingleBufferSize)
        {
            // we know that it is openable at this point
            maxSingleBufferSize = Array.MaxLength;

            byte[][] compressedBytes = new byte[(_compressedSize / maxSingleBufferSize) + 1][];
            for (int i = 0; i < compressedBytes.Length - 1; i++)
            {
                compressedBytes[i] = new byte[maxSingleBufferSize];
            }
            compressedBytes[compressedBytes.Length - 1] = new byte[_compressedSize % maxSingleBufferSize];

            return compressedBytes;
        }

        // throws exception if fails, will get called on every relevant entry before closing in update mode
        // can throw InvalidDataException
        internal void LoadCompressedBytesIfNeeded()
        {
            ValueTask vt = LoadCompressedBytesIfNeededCoreAsync<SyncReadWriteAdapter>(CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous LoadCompressedBytesIfNeeded completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        internal Task LoadCompressedBytesIfNeededAsync(CancellationToken cancellationToken) =>
            LoadCompressedBytesIfNeededCoreAsync<AsyncReadWriteAdapter>(cancellationToken).AsTask();

        internal async ValueTask LoadCompressedBytesIfNeededCoreAsync<TAdapter>(CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            Debug.Assert((await IsOpenableCoreAsync<TAdapter>(false, true, cancellationToken).ConfigureAwait(false)).Openable);

            if (!_everOpenedForWrite && _originallyInArchive)
            {
                _compressedBytes = LoadCompressedBytesIfNeededInitialize(out int maxSingleBufferSize);

                _archive.ArchiveStream.Seek(await GetOffsetOfCompressedDataCoreAsync<TAdapter>(cancellationToken).ConfigureAwait(false), SeekOrigin.Begin);

                for (int i = 0; i < _compressedBytes.Length - 1; i++)
                {
                    await TAdapter.ReadAtLeastAsync(_archive.ArchiveStream, _compressedBytes[i], maxSingleBufferSize, throwOnEndOfStream: true, cancellationToken).ConfigureAwait(false);
                }

                await TAdapter.ReadAtLeastAsync(_archive.ArchiveStream, _compressedBytes[_compressedBytes.Length - 1], (int)(_compressedSize % maxSingleBufferSize), throwOnEndOfStream: true, cancellationToken).ConfigureAwait(false);
            }
        }

        internal void ThrowIfNotOpenable(bool needToUncompress, bool needToLoadIntoMemory)
        {
            ValueTask vt = ThrowIfNotOpenableCoreAsync<SyncReadWriteAdapter>(needToUncompress, needToLoadIntoMemory, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous ThrowIfNotOpenable completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        internal Task ThrowIfNotOpenableAsync(bool needToUncompress, bool needToLoadIntoMemory, CancellationToken cancellationToken) =>
            ThrowIfNotOpenableCoreAsync<AsyncReadWriteAdapter>(needToUncompress, needToLoadIntoMemory, cancellationToken).AsTask();

        private async ValueTask ThrowIfNotOpenableCoreAsync<TAdapter>(bool needToUncompress, bool needToLoadIntoMemory, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            (bool openable, string? message) = await IsOpenableCoreAsync<TAdapter>(needToUncompress, needToLoadIntoMemory, cancellationToken).ConfigureAwait(false);
            if (!openable)
            {
                throw new InvalidDataException(message);
            }
        }

        private void DetectEntryNameVersion()
        {
            if (ParseFileName(_storedEntryName, _versionMadeByPlatform) == "")
            {
                VersionToExtractAtLeast(ZipVersionNeededValues.ExplicitDirectory);
            }
        }


        private CheckSumAndSizeWriteStream GetDataCompressor(Stream backingStream, bool leaveBackingStreamOpen, EventHandler? onClose, Stream? streamForPosition = null)
        {
            // stream stack: backingStream -> DeflateStream -> CheckSumWriteStream

            // By default we compress with deflate, except if compression level
            // is set to NoCompression then stored is used.
            //
            // Stored is also used for empty files, but we can't know at this
            // point if user will write anything to the stream or not. For that
            // reason, we defer the instantiation of the compression stream
            // until the first write to the CheckSumAndSizeWriteStream happens.
            // If the user never writes anything, this will be detected during
            // saving and the compression method in the file header will be
            // changed to Stored.
            //
            // Note: Deflate64 is not supported on all platforms
            Debug.Assert(CompressionMethod == ZipCompressionMethod.Deflate
                || CompressionMethod == ZipCompressionMethod.Stored);
            Func<Stream> compressorStreamFactory;

            bool isIntermediateStream = true;

            switch (CompressionMethod)
            {
                case ZipCompressionMethod.Stored:
                    compressorStreamFactory = () => backingStream;
                    isIntermediateStream = false;
                    break;
                case ZipCompressionMethod.Deflate:
                case ZipCompressionMethod.Deflate64:
                default:
                    compressorStreamFactory = () => new DeflateStream(backingStream, _compressionLevel, leaveBackingStreamOpen);
                    break;
            }
            bool leaveCompressorStreamOpenOnClose = leaveBackingStreamOpen && !isIntermediateStream;
            var checkSumStream = new CheckSumAndSizeWriteStream(
                compressorStreamFactory,
                streamForPosition ?? backingStream,
                leaveCompressorStreamOpenOnClose,
                this,
                onClose,
                (long initialPosition, long currentPosition, uint checkSum, Stream backing, ZipArchiveEntry thisRef, EventHandler? closeHandler) =>
                {
                    thisRef._crc32 = checkSum;
                    thisRef._uncompressedSize = currentPosition;
                    thisRef._compressedSize = backing.Position - initialPosition;
                    closeHandler?.Invoke(thisRef, EventArgs.Empty);
                });

            return checkSumStream;
        }

        private byte CalculateZipCryptoCheckByte()
        {
            // If data descriptor NOT used, the check byte is the MSB of CRC32
            if ((_generalPurposeBitFlag & BitFlagValues.DataDescriptor) == 0)
            {
                return (byte)((_crc32 >> 24) & 0xFF);
            }

            // If data descriptor IS used, the check byte is the MSB of the DOS time from the *local* header.
            // Use _originalLastModified (the time baked into the entry's on-disk ciphertext), not
            // _lastModified, since LastWriteTime may have been changed since without re-encrypting.
            return GetZipCryptoTimeCheckByte(_originalLastModified);
        }

        private static byte GetZipCryptoTimeCheckByte(DateTimeOffset timestamp) =>
            (byte)(ZipHelper.DateTimeToDosTime(timestamp.DateTime) >> 8);

        internal void ThrowIfZipCryptoLastWriteTimeChangedWithoutReencrypting()
        {
            if (_originallyInArchive
                && Encryption == ZipEncryptionMethod.ZipCrypto
                && (_generalPurposeBitFlag & BitFlagValues.DataDescriptor) != 0
                && (Changes & ZipArchive.ChangeState.StoredData) == 0
                && GetZipCryptoTimeCheckByte(_lastModified) != GetZipCryptoTimeCheckByte(_originalLastModified))
            {
                throw new NotSupportedException(SR.ZipCryptoLastWriteTimeChangeNotSupported);
            }
        }

        private bool IsAesEncrypted => EncryptionMethod is ZipEncryptionMethod.Aes128 or ZipEncryptionMethod.Aes192 or ZipEncryptionMethod.Aes256;

        // AE-1 retains the CRC; AE-2 requires zero (WinZip AES specification, "CRC value").
        private uint Crc32ToWrite => IsAesEncrypted && _aeVersion is not 1 ? 0 : _crc32;

        private static int GetAesKeySizeBits(ZipEncryptionMethod encryption)
        {
            // Get number of bits for AES key size based on the encryption method
            // Only possible values are: AES-128 = 128 bits, AES-192 = 192 bits, AES-256 as per the specs
            return encryption switch
            {
                ZipEncryptionMethod.Aes128 => 128,
                ZipEncryptionMethod.Aes192 => 192,
                ZipEncryptionMethod.Aes256 => 256,
                _ => throw new InvalidDataException(SR.InvalidAesStrength)
            };
        }

        private void GetReadModeDecryptionState(ReadOnlySpan<char> password, out WinZipAesKeyMaterial? aesKeys, out ZipCryptoKeys? zipCryptoKeys, out byte zipCryptoCheckByte)
        {
            aesKeys = null;
            zipCryptoKeys = null;
            zipCryptoCheckByte = 0;

            if (!IsEncrypted)
            {
                return;
            }

            if (Encryption == ZipEncryptionMethod.Unknown)
            {
                throw new NotSupportedException(SR.UnsupportedEncryptionMethod);
            }

            if (password.IsEmpty)
            {
                throw new InvalidDataException(SR.PasswordRequired);
            }

            if (IsAesEncrypted)
            {
                if (OperatingSystem.IsBrowser() || OperatingSystem.IsWasi())
                {
                    throw new PlatformNotSupportedException(SR.WinZipEncryptionNotSupportedOnPlatform);
                }

                if (_aesSalt is null)
                {
                    throw new InvalidDataException(SR.LocalFileHeaderCorrupt);
                }

                int keySizeBits = GetAesKeySizeBits(Encryption);
                aesKeys = WinZipAesStream.CreateKey(password, _aesSalt, keySizeBits);
                return;
            }

            if (IsZipCryptoEncrypted)
            {
                zipCryptoCheckByte = CalculateZipCryptoCheckByte();
                zipCryptoKeys = ZipCryptoStream.CreateKey(password);
                return;
            }

            throw new NotSupportedException(SR.UnsupportedEncryptionMethod);
        }

        /// <summary>
        /// Creates the appropriate decryption stream for an encrypted entry.
        /// For AES entries, uses the salt that was pre-read during central directory parsing.
        /// </summary>
        private Stream WrapWithDecryptionIfNeeded(Stream compressedStream, ReadOnlySpan<char> password)
        {
            if (Encryption == ZipEncryptionMethod.Unknown)
            {
                throw new NotSupportedException(SR.UnsupportedEncryptionMethod);
            }

            if (password.IsEmpty)
            {
                throw new InvalidDataException(SR.PasswordRequired);
            }

            if (IsAesEncrypted)
            {
                if (_aesSalt is null)
                {
                    throw new InvalidDataException(SR.LocalFileHeaderCorrupt);
                }

                int keySizeBits = GetAesKeySizeBits(Encryption);
                WinZipAesKeyMaterial keyMaterial = WinZipAesStream.CreateKey(password, _aesSalt, keySizeBits);
                return WinZipAesStream.Create(
                    baseStream: compressedStream,
                    keyMaterial: keyMaterial,
                    totalStreamSize: _compressedSize,
                    encrypting: false);
            }

            if (EncryptionMethod == ZipEncryptionMethod.ZipCrypto)
            {
                byte expectedCheckByte = CalculateZipCryptoCheckByte();
                ZipCryptoKeys keyMaterial = ZipCryptoStream.CreateKey(password);
                return ZipCryptoStream.Create(compressedStream, keyMaterial, expectedCheckByte, encrypting: false);
            }

            throw new NotSupportedException(SR.UnsupportedEncryptionMethod);
        }

        private Stream GetDataDecompressor(Stream compressedStreamToRead)
        {
            Stream? uncompressedStream;
            switch (CompressionMethod)
            {
                case ZipCompressionMethod.Deflate:
                    uncompressedStream = new DeflateStream(compressedStreamToRead, CompressionMode.Decompress, _uncompressedSize);
                    break;
                case ZipCompressionMethod.Deflate64:
                    uncompressedStream = new DeflateManagedStream(compressedStreamToRead, ZipCompressionMethod.Deflate64, _uncompressedSize);
                    break;
                case ZipCompressionMethod.Stored:
                    uncompressedStream = compressedStreamToRead;
                    break;
                default:
                    // We should not get here with Aes as CompressionMethod anymore
                    // as it should have been replaced with the actual compression method
                    Debug.Assert((ushort)CompressionMethod != WinZipAesMethod,
                        "AES compression method should have been replaced with actual compression method");

                    // Fallback to stored if we somehow get here
                    uncompressedStream = compressedStreamToRead;
                    break;
            }

            return uncompressedStream;
        }

        private Stream OpenInReadMode(bool checkOpenable, ReadOnlySpan<char> password = default)
        {
            ValueTask<Stream> vt = OpenInReadModeCoreAsync<SyncReadWriteAdapter>(checkOpenable, password, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous OpenInReadMode completed asynchronously.");
            return vt.GetAwaiter().GetResult();
        }

        private Task<Stream> OpenInReadModeAsync(bool checkOpenable, ReadOnlySpan<char> password, CancellationToken cancellationToken) =>
            OpenInReadModeCoreAsync<AsyncReadWriteAdapter>(checkOpenable, password, cancellationToken).AsTask();

        private ValueTask<Stream> OpenInReadModeCoreAsync<TAdapter>(bool checkOpenable, ReadOnlySpan<char> password, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            GetReadModeDecryptionState(password, out WinZipAesKeyMaterial? aesKeys, out ZipCryptoKeys? zipCryptoKeys, out byte zipCryptoCheckByte);

            return OpenInReadModeCoreAsync<TAdapter>(checkOpenable, aesKeys, zipCryptoKeys, zipCryptoCheckByte, cancellationToken);
        }

        private async ValueTask<Stream> OpenInReadModeCoreAsync<TAdapter>(bool checkOpenable, WinZipAesKeyMaterial? aesKeys, ZipCryptoKeys? zipCryptoKeys, byte zipCryptoCheckByte, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (checkOpenable)
            {
                await ThrowIfNotOpenableCoreAsync<TAdapter>(needToUncompress: true, needToLoadIntoMemory: false, cancellationToken).ConfigureAwait(false);
            }

            long offset = await GetOffsetOfCompressedDataCoreAsync<TAdapter>(cancellationToken).ConfigureAwait(false);
            Stream compressedStream = new SubReadStream(_archive.ArchiveStream, offset, _compressedSize);

            Stream streamToDecompress;
            if (aesKeys is not null)
            {
                streamToDecompress = await CreateWinZipAesReadStreamCoreAsync<TAdapter>(compressedStream, aesKeys.Value, cancellationToken).ConfigureAwait(false);
            }
            else if (zipCryptoKeys is not null)
            {
                streamToDecompress = await CreateZipCryptoReadStreamCoreAsync<TAdapter>(compressedStream, zipCryptoKeys.Value, zipCryptoCheckByte, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                streamToDecompress = compressedStream;
            }

            return BuildDecompressionPipeline(streamToDecompress);
        }

        /// <summary>
        /// Wraps a (possibly decrypted) stream with decompression and CRC validation.
        /// Shared by both sync and async read paths.
        /// </summary>
        private Stream BuildDecompressionPipeline(Stream streamToDecompress)
        {
            Stream decompressedStream = GetDataDecompressor(streamToDecompress);

            // AE-2 encrypted entries store CRC as 0 so skip CRC validation for those.
            // AE-1 version entries store a valid CRC.
            if (IsAesEncrypted && _aeVersion == 2)
            {
                return decompressedStream;
            }

            return new CrcValidatingReadStream(decompressedStream, _crc32, _uncompressedSize);
        }

        private WrappedStream OpenInWriteMode()
        {
            if (_everOpenedForWrite)
            {
                throw new IOException(SR.CreateModeWriteOnceAndOneEntryAtATime);
            }

            // we assume that if another entry grabbed the archive stream, that it set this entry's _everOpenedForWrite property to true by calling WriteLocalFileHeaderAndDataIfNeeded
            _archive.DebugAssertIsStillArchiveStreamOwner(this);

            return OpenInWriteModeCore();
        }

        private WrappedStream OpenInWriteModeCore()
        {
            _everOpenedForWrite = true;
            Changes |= ZipArchive.ChangeState.StoredData;

            // Use the encryption method pre-configured via PrepareEncryption (CreateEntry with password).
            ZipEncryptionMethod encryptionMethod = Encryption;

            // Build the stream stack with encryption if needed
            Stream targetStream = _archive.ArchiveStream;
            Stream? encryptionStream = null;

            if (encryptionMethod == ZipEncryptionMethod.ZipCrypto)
            {
                ZipCryptoKeys keyMaterial = _derivedZipCryptoKeyMaterial
                    ?? throw new InvalidOperationException(SR.EmptyPassword);

                ushort verifierLow2Bytes = (ushort)ZipHelper.DateTimeToDosTime(_lastModified.DateTime);

                targetStream = ZipCryptoStream.Create(
                    baseStream: _archive.ArchiveStream,
                    keys: keyMaterial,
                    passwordVerifierLow2Bytes: verifierLow2Bytes,
                    encrypting: true,
                    crc32: null,
                    leaveOpen: true);
                encryptionStream = targetStream;
            }
            else if (IsAesEncrypted)
            {
                WinZipAesKeyMaterial keyMaterial = _derivedAesKeyMaterial
                    ?? throw new InvalidOperationException(SR.EmptyPassword);

                targetStream = WinZipAesStream.Create(
                    baseStream: _archive.ArchiveStream,
                    keyMaterial: keyMaterial,
                    totalStreamSize: -1,
                    encrypting: true,
                    leaveOpen: true);
                encryptionStream = targetStream;
            }

            CheckSumAndSizeWriteStream crcSizeStream = GetDataCompressor(
                targetStream,
                leaveBackingStreamOpen: !IsAesEncrypted,
                (object? o, EventArgs e) =>
                {
                    // release the archive stream
                    var entry = (ZipArchiveEntry)o!;
                    entry._archive.ReleaseArchiveStream(entry);
                    entry._outstandingWriteStream = null;
                },
                streamForPosition: encryptionMethod != ZipEncryptionMethod.None ? _archive.ArchiveStream : null);

            _outstandingWriteStream = new DirectToArchiveWriterStream(crcSizeStream, this, encryptionMethod, encryptionStream);

            return new WrappedStream(baseStream: _outstandingWriteStream, closeBaseStream: true);
        }

        private async ValueTask<Stream> OpenInUpdateModeCoreAsync<TAdapter>(bool loadExistingContent, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_currentlyOpenForWrite)
            {
                throw new IOException(SR.UpdateModeOneStream);
            }

            if (Encryption == ZipEncryptionMethod.Unknown)
            {
                throw new NotSupportedException(SR.UnsupportedEncryptionMethod);
            }

            if (loadExistingContent)
            {
                await ThrowIfNotOpenableCoreAsync<TAdapter>(needToUncompress: true, needToLoadIntoMemory: true, cancellationToken).ConfigureAwait(false);
            }

            _currentlyOpenForWrite = true;

            if (loadExistingContent)
            {
                _storedUncompressedData = await GetUncompressedDataCoreAsync<TAdapter>(default, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                if (_storedUncompressedData is not null)
                {
                    await TAdapter.DisposeAsync(_storedUncompressedData).ConfigureAwait(false);
                }

                _storedUncompressedData = new MemoryStream();
                MarkAsModified();
            }

            _storedUncompressedData.Seek(0, SeekOrigin.Begin);

            return new WrappedStream(_storedUncompressedData, this,
                onClosed: thisRef => thisRef!._currentlyOpenForWrite = false,
                notifyEntryOnWrite: true);
        }

        private ValueTask<Stream> OpenInUpdateModeWithPasswordCoreAsync<TAdapter>(bool loadExistingContent, ReadOnlySpan<char> password, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_currentlyOpenForWrite)
            {
                throw new IOException(SR.UpdateModeOneStream);
            }

            if (Encryption == ZipEncryptionMethod.Unknown)
            {
                throw new NotSupportedException(SR.UnsupportedEncryptionMethod);
            }

            if (IsEncrypted && password.IsEmpty)
            {
                throw new ArgumentException(SR.PasswordRequired, nameof(password));
            }

            if (IsEncrypted)
            {
                SetupEncryptionKeyMaterial(password);
            }

            WinZipAesKeyMaterial? aesKeys = null;
            ZipCryptoKeys? zipCryptoKeys = null;
            byte zipCryptoCheckByte = 0;

            // Decryption state is only needed when existing encrypted content actually has to be loaded from the
            // archive: entries not originally in the archive have no salt to derive keys from, and if the
            // uncompressed data is already buffered in memory there's nothing left to decrypt.
            if (loadExistingContent && _originallyInArchive && _storedUncompressedData is null)
            {
                GetReadModeDecryptionState(password, out aesKeys, out zipCryptoKeys, out zipCryptoCheckByte);
            }

            return OpenInUpdateModeWithPasswordCoreAsync<TAdapter>(loadExistingContent, aesKeys, zipCryptoKeys, zipCryptoCheckByte, cancellationToken);
        }

        private async ValueTask<Stream> OpenInUpdateModeWithPasswordCoreAsync<TAdapter>(bool loadExistingContent, WinZipAesKeyMaterial? aesKeys, ZipCryptoKeys? zipCryptoKeys, byte zipCryptoCheckByte, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (loadExistingContent)
            {
                await ThrowIfNotOpenableCoreAsync<TAdapter>(needToUncompress: true, needToLoadIntoMemory: true, cancellationToken).ConfigureAwait(false);
            }

            _currentlyOpenForWrite = true;

            if (loadExistingContent)
            {
                _storedUncompressedData = await GetUncompressedDataCoreAsync<TAdapter>(aesKeys, zipCryptoKeys, zipCryptoCheckByte, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                if (_storedUncompressedData is not null)
                {
                    await TAdapter.DisposeAsync(_storedUncompressedData).ConfigureAwait(false);
                }

                _storedUncompressedData = new MemoryStream();
                MarkAsModified();
            }

            _storedUncompressedData.Seek(0, SeekOrigin.Begin);

            return new WrappedStream(_storedUncompressedData, this,
                onClosed: thisRef => thisRef!._currentlyOpenForWrite = false,
                notifyEntryOnWrite: true);
        }

        // Returns a read-only, seekable view over the entry's current uncompressed buffer in Update mode.
        // It reflects modifications made earlier in the current session (and is empty for a freshly created
        // entry), unlike OpenInReadMode which reads the original bytes directly from the archive. The stream
        // shares the underlying buffer with the entry rather than copying it, so it is not isolated from later
        // in-place writes; callers are expected to finish reading before reopening the entry for writing.
        private Stream OpenInUpdateModeForRead()
        {
            ValueTask<Stream> vt = OpenInUpdateModeForReadCoreAsync<SyncReadWriteAdapter>(CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous OpenInUpdateModeForRead completed asynchronously.");
            return vt.GetAwaiter().GetResult();
        }

        private Task<Stream> OpenInUpdateModeForReadAsync(CancellationToken cancellationToken) =>
            OpenInUpdateModeForReadCoreAsync<AsyncReadWriteAdapter>(cancellationToken).AsTask();

        private async ValueTask<Stream> OpenInUpdateModeForReadCoreAsync<TAdapter>(CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (_currentlyOpenForWrite)
            {
                throw new IOException(SR.UpdateModeOneStream);
            }

            MemoryStream uncompressedData = await GetUncompressedDataCoreAsync<TAdapter>(default, cancellationToken).ConfigureAwait(false);
            return new MemoryStream(uncompressedData.GetBuffer(), 0, (int)uncompressedData.Length, writable: false);
        }

        /// <summary>
        /// Marks this entry as modified, indicating that its data has changed and needs to be rewritten.
        /// </summary>
        internal void MarkAsModified()
        {
            _everOpenedForWrite = true;
            Changes |= ZipArchive.ChangeState.StoredData;

            // Normalize compression method when actually modifying - Deflate64 data will be
            // re-compressed as Deflate since we don't support writing Deflate64.
            if (CompressionMethod != ZipCompressionMethod.Stored)
            {
                CompressionMethod = ZipCompressionMethod.Deflate;
            }
        }

        /// <summary>
        /// Sets up encryption key material for re-encryption when writing back to the archive.
        /// </summary>
        private void SetupEncryptionKeyMaterial(ReadOnlySpan<char> password)
        {
            // Derive and save key material for re-encryption
            if (EncryptionMethod == ZipEncryptionMethod.ZipCrypto)
            {
                _derivedZipCryptoKeyMaterial = ZipCryptoStream.CreateKey(password);
            }
            else if (IsAesEncrypted)
            {
                // Generate new salt and derive key material for AES
                // This ensures each write uses a fresh random salt for security
                int keySizeBits = GetAesKeySizeBits(Encryption);
                _derivedAesKeyMaterial = WinZipAesStream.CreateKey(password, salt: null, keySizeBits);
            }
        }

        /// <summary>
        /// Pre-derives encryption key material from a password for use when the entry is later opened for writing.
        /// Called by <see cref="ZipArchive.CreateEntry(string, ReadOnlySpan{char}, ZipEncryptionMethod)"/>.
        /// </summary>
        internal void PrepareEncryption(ReadOnlySpan<char> password, ZipEncryptionMethod encryptionMethod)
        {
            if (password.IsEmpty)
            {
                throw new ArgumentException(SR.EmptyPassword, nameof(password));
            }

            if (encryptionMethod == ZipEncryptionMethod.ZipCrypto)
            {
                Encryption = encryptionMethod;
                _derivedZipCryptoKeyMaterial = ZipCryptoStream.CreateKey(password);
            }
            else if (encryptionMethod is ZipEncryptionMethod.Aes128 or ZipEncryptionMethod.Aes192 or ZipEncryptionMethod.Aes256)
            {

                Encryption = encryptionMethod;
                int keySizeBits = GetAesKeySizeBits(encryptionMethod);
                _derivedAesKeyMaterial = WinZipAesStream.CreateKey(password, salt: null, keySizeBits);
            }
            else
            {
                // Covers ZipEncryptionMethod.None, ZipEncryptionMethod.Unknown, and any undefined/out-of-range value.
                throw new ArgumentOutOfRangeException(nameof(encryptionMethod), encryptionMethod, SR.EncryptionNotSpecified);
            }
        }

        /// <summary>
        /// Creates a WinZip AES extra field for writing to local/central directory headers.
        /// </summary>
        private WinZipAesExtraField CreateAesExtraField()
        {
            // Preserve the AES version when reusing ciphertext so local and central metadata stay consistent.
            // AE-1 to AE-2 conversion needs no re-encryption, but requires updating both AES extra fields
            // and zeroing CRCs in both headers and any data descriptor. Preserving AE-1 avoids those patches.
            // See https://www.winzip.com/en/support/aes-encryption/#CRC.
            return new WinZipAesExtraField
            {
                VendorVersion = _aeVersion ?? 2,
                AesStrength = Encryption switch
                {
                    ZipEncryptionMethod.Aes128 => (byte)1,
                    ZipEncryptionMethod.Aes192 => (byte)2,
                    ZipEncryptionMethod.Aes256 => (byte)3,
                    _ => throw new InvalidDataException(SR.InvalidAesStrength)
                },
                CompressionMethod = _compressionLevel == CompressionLevel.NoCompression
                    ? (ushort)ZipCompressionMethod.Stored
                    : (ushort)ZipCompressionMethod.Deflate
            };
        }

        private static ValueTask<bool> TrySkipLocalFileHeaderBlockCoreAsync<TAdapter>(Stream stream, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter =>
            typeof(TAdapter) == typeof(SyncReadWriteAdapter)
                ? ValueTask.FromResult(ZipLocalFileHeader.TrySkipBlock(stream))
                : ZipLocalFileHeader.TrySkipBlockAsync(stream, cancellationToken);

        private static ValueTask<(List<ZipGenericExtraField> Fields, byte[] TrailingData, bool UsesZip64)> GetLocalHeaderExtraFieldsCoreAsync<TAdapter>(Stream stream, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (typeof(TAdapter) == typeof(SyncReadWriteAdapter))
            {
                List<ZipGenericExtraField> fields = ZipLocalFileHeader.GetExtraFields(stream, out byte[] trailingData, out bool usesZip64);
                return ValueTask.FromResult((fields, trailingData, usesZip64));
            }

            return ZipLocalFileHeader.GetExtraFieldsAsync(stream, cancellationToken);
        }

        private static ValueTask<Stream> CreateZipCryptoReadStreamCoreAsync<TAdapter>(Stream compressedStream, ZipCryptoKeys keyMaterial, byte expectedCheckByte, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (typeof(TAdapter) == typeof(SyncReadWriteAdapter))
            {
                return ValueTask.FromResult<Stream>(ZipCryptoStream.Create(compressedStream, keyMaterial, expectedCheckByte, encrypting: false));
            }

            return CreateZipCryptoReadStreamAsync(compressedStream, keyMaterial, expectedCheckByte, cancellationToken);

            static async ValueTask<Stream> CreateZipCryptoReadStreamAsync(Stream compressedStream, ZipCryptoKeys keyMaterial, byte expectedCheckByte, CancellationToken cancellationToken)
            {
                return await ZipCryptoStream.CreateAsync(compressedStream, keyMaterial, expectedCheckByte, encrypting: false, cancellationToken).ConfigureAwait(false);
            }
        }

        private ValueTask<Stream> CreateWinZipAesReadStreamCoreAsync<TAdapter>(Stream compressedStream, WinZipAesKeyMaterial keyMaterial, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (typeof(TAdapter) == typeof(SyncReadWriteAdapter))
            {
                return ValueTask.FromResult<Stream>(WinZipAesStream.Create(
                    baseStream: compressedStream,
                    keyMaterial: keyMaterial,
                    totalStreamSize: _compressedSize,
                    encrypting: false));
            }

            return CreateWinZipAesReadStreamAsync(compressedStream, keyMaterial, cancellationToken);

            async ValueTask<Stream> CreateWinZipAesReadStreamAsync(Stream compressedStream, WinZipAesKeyMaterial keyMaterial, CancellationToken cancellationToken)
            {
                return await WinZipAesStream.CreateAsync(
                    baseStream: compressedStream,
                    keyMaterial: keyMaterial,
                    totalStreamSize: _compressedSize,
                    encrypting: false,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }

        private static ValueTask WriteZip64ExtraFieldCoreAsync<TAdapter>(Zip64ExtraField field, Stream stream, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter =>
            typeof(TAdapter) == typeof(SyncReadWriteAdapter)
                ? WriteZip64ExtraFieldSync(field, stream)
                : field.WriteBlockAsync(stream, cancellationToken);

        private static ValueTask WriteWinZipAesExtraFieldCoreAsync<TAdapter>(WinZipAesExtraField field, Stream stream, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter =>
            typeof(TAdapter) == typeof(SyncReadWriteAdapter)
                ? WriteWinZipAesExtraFieldSync(field, stream)
                : field.WriteBlockAsync(stream, cancellationToken);

        private static ValueTask WriteGenericExtraFieldsCoreAsync<TAdapter>(List<ZipGenericExtraField>? fields, ReadOnlyMemory<byte> trailingExtraFieldData, Stream stream, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter =>
            typeof(TAdapter) == typeof(SyncReadWriteAdapter)
                ? WriteGenericExtraFieldsSync(fields, trailingExtraFieldData, stream)
                : ZipGenericExtraField.WriteAllBlocksAsync(fields, trailingExtraFieldData, stream, cancellationToken);

        private static ValueTask WriteGenericExtraFieldsExcludingTagCoreAsync<TAdapter>(List<ZipGenericExtraField>? fields, ReadOnlyMemory<byte> trailingExtraFieldData, Stream stream, ushort excludeTag, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter =>
            typeof(TAdapter) == typeof(SyncReadWriteAdapter)
                ? WriteGenericExtraFieldsExcludingTagSync(fields, trailingExtraFieldData, stream, excludeTag)
                : ZipGenericExtraField.WriteAllBlocksExcludingTagAsync(fields, trailingExtraFieldData, stream, excludeTag, cancellationToken);

        private static ValueTask WriteZip64ExtraFieldSync(Zip64ExtraField field, Stream stream)
        {
            field.WriteBlock(stream);
            return default;
        }

        private static ValueTask WriteWinZipAesExtraFieldSync(WinZipAesExtraField field, Stream stream)
        {
            field.WriteBlock(stream);
            return default;
        }

        private static ValueTask WriteGenericExtraFieldsSync(List<ZipGenericExtraField>? fields, ReadOnlyMemory<byte> trailingExtraFieldData, Stream stream)
        {
            ZipGenericExtraField.WriteAllBlocks(fields, trailingExtraFieldData, stream);
            return default;
        }

        private static ValueTask WriteGenericExtraFieldsExcludingTagSync(List<ZipGenericExtraField>? fields, ReadOnlyMemory<byte> trailingExtraFieldData, Stream stream, ushort excludeTag)
        {
            ZipGenericExtraField.WriteAllBlocksExcludingTag(fields, trailingExtraFieldData, stream, excludeTag);
            return default;
        }

        private bool IsOpenable(bool needToUncompress, bool needToLoadIntoMemory, out string? message)
        {
            ValueTask<(bool Openable, string? Message)> vt = IsOpenableCoreAsync<SyncReadWriteAdapter>(needToUncompress, needToLoadIntoMemory, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous IsOpenable completed asynchronously.");
            (bool openable, message) = vt.GetAwaiter().GetResult();
            return openable;
        }

        private async ValueTask<(bool Openable, string? Message)> IsOpenableCoreAsync<TAdapter>(bool needToUncompress, bool needToLoadIntoMemory, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            string? message = null;

            if (!_originallyInArchive)
            {
                return (true, message);
            }

            if (!IsOpenableInitialVerifications(needToUncompress, out message))
            {
                return (false, message);
            }

            if (!IsEncrypted)
            {
                if (!await TrySkipLocalFileHeaderBlockCoreAsync<TAdapter>(_archive.ArchiveStream, cancellationToken).ConfigureAwait(false))
                {
                    message = SR.LocalFileHeaderCorrupt;
                    return (false, message);
                }
            }
            else if (IsAesEncrypted)
            {
                _archive.ArchiveStream.Seek(_offsetOfLocalHeader, SeekOrigin.Begin);
                if (!await TrySkipLocalFileHeaderBlockCoreAsync<TAdapter>(_archive.ArchiveStream, cancellationToken).ConfigureAwait(false))
                {
                    message = SR.LocalFileHeaderCorrupt;
                    return (false, message);
                }
            }

            long offsetOfCompressedData = await GetOffsetOfCompressedDataCoreAsync<TAdapter>(cancellationToken).ConfigureAwait(false);
            if (!IsOpenableFinalVerifications(needToLoadIntoMemory, offsetOfCompressedData, out message))
            {
                return (false, message);
            }

            return (true, message);
        }

        private bool IsOpenableInitialVerifications(bool needToUncompress, out string? message)
        {
            message = null;
            if (needToUncompress)
            {
                // For AES-encrypted entries, CompressionMethod now contains the actual compression
                // method (from the AES extra field), not the wrapper value 99. So we can use
                // the same validation logic for both encrypted and non-encrypted entries.
                if (CompressionMethod != ZipCompressionMethod.Stored &&
                    CompressionMethod != ZipCompressionMethod.Deflate &&
                    CompressionMethod != ZipCompressionMethod.Deflate64)
                {
                    message = SR.UnsupportedCompression;
                    return false;
                }
            }
            if (_diskNumberStart != _archive.NumberOfThisDisk)
            {
                message = SR.SplitSpanned;
                return false;
            }
            if (_offsetOfLocalHeader > _archive.ArchiveStream.Length)
            {
                message = SR.LocalFileHeaderCorrupt;
                return false;
            }

            _archive.ArchiveStream.Seek(_offsetOfLocalHeader, SeekOrigin.Begin);
            return true;
        }

        private bool IsOpenableFinalVerifications(bool needToLoadIntoMemory, long offsetOfCompressedData, out string? message)
        {
            message = null;
            // Use an overflow-safe form: corrupt zip64 archives can report compressed sizes / offsets
            // near long.MaxValue, which would wrap around in 'offsetOfCompressedData + _compressedSize'.
            if (offsetOfCompressedData < 0 ||
                _compressedSize < 0 ||
                _compressedSize > _archive.ArchiveStream.Length - offsetOfCompressedData)
            {
                message = SR.LocalFileHeaderCorrupt;
                return false;
            }
            // This limitation originally existed because a) it is unreasonable to load > 4GB into memory
            // but also because the stream reading functions make it hard.  This has been updated to handle
            // this scenario in a 64-bit process using multiple buffers, delivered first as an OOB for
            // compatibility.
            if (needToLoadIntoMemory)
            {
                if (_compressedSize > int.MaxValue)
                {
                    if (!s_allowLargeZipArchiveEntriesInUpdateMode)
                    {
                        message = SR.EntryTooLarge;
                        return false;
                    }
                }
            }

            return true;
        }

        private bool AreSizesTooLarge => _compressedSize > uint.MaxValue || _uncompressedSize > uint.MaxValue;

        /// <summary>
        /// The position immediately after all entry data (including any trailing data descriptor).
        /// Computed while reading the central directory from the next entry's local header offset
        /// or, for the last entry, the central directory start offset.
        /// </summary>
        internal long EndOfLocalEntryData
        {
            get => _endOfLocalEntryData;
            set => _endOfLocalEntryData = value;
        }

        private static CompressionLevel MapCompressionLevel(BitFlagValues generalPurposeBitFlag, ZipCompressionMethod compressionMethod)
        {
            // Information about the Deflate compression option is stored in bits 1 and 2 of the general purpose bit flags.
            // If the compression method is not Deflate, the Deflate compression option is invalid - default to NoCompression.
            if (compressionMethod == ZipCompressionMethod.Deflate || compressionMethod == ZipCompressionMethod.Deflate64)
            {
                return ((int)generalPurposeBitFlag & 0x6) switch
                {
                    0 => CompressionLevel.Optimal,
                    2 => CompressionLevel.SmallestSize,
                    4 => CompressionLevel.Fastest,
                    6 => CompressionLevel.Fastest,
                    _ => CompressionLevel.Optimal
                };
            }
            else
            {
                return CompressionLevel.NoCompression;
            }
        }

        private static BitFlagValues MapDeflateCompressionOption(BitFlagValues generalPurposeBitFlag, CompressionLevel compressionLevel, ZipCompressionMethod compressionMethod)
        {
            ushort deflateCompressionOptions = (ushort)(
                // The Deflate compression level is only valid if the compression method is actually Deflate (or Deflate64). If it's not, the
                // value of the two bits is undefined and they should be zeroed out.
                compressionMethod == ZipCompressionMethod.Deflate || compressionMethod == ZipCompressionMethod.Deflate64
                    ? compressionLevel switch
                    {
                        CompressionLevel.Optimal => 0,
                        CompressionLevel.SmallestSize => 2,
                        CompressionLevel.Fastest => 6,
                        CompressionLevel.NoCompression => 6,
                        _ => 0
                    }
                    : 0);

            return (BitFlagValues)(((int)generalPurposeBitFlag & ~0x6) | deflateCompressionOptions);
        }

        private bool IsOffsetTooLarge => _offsetOfLocalHeader > uint.MaxValue;

        private bool ShouldUseZIP64 => AreSizesTooLarge || IsOffsetTooLarge;
        internal ZipEncryptionMethod Encryption { get => _encryptionMethod; private set => _encryptionMethod = value; }

        private bool WriteLocalFileHeaderInitialize(bool isEmptyFile, bool forceWrite, bool preserveDataDescriptor, out Zip64ExtraField? zip64ExtraField, out uint compressedSizeTruncated, out uint uncompressedSizeTruncated, out ushort extraFieldLength, out uint crc32ToWrite)
        {
            // _entryname only gets set when we read in or call moveTo. MoveTo does a check, and
            // reading in should not be able to produce an entryname longer than ushort.MaxValue
            Debug.Assert(_storedEntryNameBytes.Length <= ushort.MaxValue);

            // decide if we need the Zip64 extra field:
            zip64ExtraField = null;

            // save offset
            _offsetOfLocalHeader = _archive.ArchiveStream.Position;

            // for extra winzip aes header
            WinZipAesExtraField? aesExtraField = null;
            int aesExtraFieldSize = 0;

            // if we already know that we have an empty file don't worry about anything, just do a straight shot of the header
            if (isEmptyFile)
            {
                CompressionMethod = ZipCompressionMethod.Stored;
                compressedSizeTruncated = 0;
                uncompressedSizeTruncated = 0;
                Debug.Assert(_uncompressedSize == 0);
                Debug.Assert(_crc32 == 0);
            }
            else
            {
                bool isCreateMode = _archive.Mode == ZipArchiveMode.Create;

                if (Encryption == ZipEncryptionMethod.ZipCrypto)
                {
                    _generalPurposeBitFlag |= BitFlagValues.IsEncrypted;
                    // If DataDescriptor is used, then ZipCrypto password validation is done against the modification time of the entry,
                    // not the CRC (which is not known in DataDescriptor mode). The current implementation always uses DataDescriptor
                    // for ZipCrypto to avoid needing to seek back and update the header with the CRC that is known only after the entry is closed.
                    _generalPurposeBitFlag |= BitFlagValues.DataDescriptor;
                    compressedSizeTruncated = 0;
                    uncompressedSizeTruncated = 0;
                }
                else if (IsAesEncrypted)
                {
                    // Generating new ciphertext always uses AE-2; copying existing ciphertext bypasses this branch.
                    _aeVersion = 2;
                    _generalPurposeBitFlag |= BitFlagValues.IsEncrypted;
                    if (!_archive.ArchiveStream.CanSeek)
                    {
                        _generalPurposeBitFlag |= BitFlagValues.DataDescriptor;
                    }
                    CompressionMethod = (ZipCompressionMethod)WinZipAesMethod;
                    compressedSizeTruncated = 0;
                    uncompressedSizeTruncated = 0;
                    aesExtraField = CreateAesExtraField();
                    aesExtraFieldSize = WinZipAesExtraField.TotalSize;
                }
                else if (isCreateMode && !_archive.ArchiveStream.CanSeek)
                {
                    _generalPurposeBitFlag |= BitFlagValues.DataDescriptor;
                    compressedSizeTruncated = 0;
                    uncompressedSizeTruncated = 0;
                    Debug.Assert(_crc32 == 0);
                }
                else
                {

                    // Copied descriptors use Zip64 only for large sizes; large offsets are recorded centrally.
                    if ((preserveDataDescriptor ? AreSizesTooLarge : ShouldUseZIP64)
#if DEBUG_FORCE_ZIP64
                || (_archive._forceZip64 && _archive.Mode == ZipArchiveMode.Update)
#endif
                        )
                    {
                        compressedSizeTruncated = ZipHelper.Mask32Bit;
                        uncompressedSizeTruncated = ZipHelper.Mask32Bit;

                        zip64ExtraField = new()
                        {
                            CompressedSize = _compressedSize,
                            UncompressedSize = _uncompressedSize,
                        };

                        VersionToExtractAtLeast(ZipVersionNeededValues.Zip64);
                    }
                    else
                    {
                        compressedSizeTruncated = (uint)_compressedSize;
                        uncompressedSizeTruncated = (uint)_uncompressedSize;
                    }
                }
            }

            if ((!isEmptyFile && !_archive.ArchiveStream.CanSeek) || (preserveDataDescriptor && _lhUsesZip64))
            {
                // The final sizes are unknown and the header cannot be updated later.
                // ZIP APPNOTE 4.3.9.2 allows Zip64 for any size and requires 64-bit
                // descriptor sizes when a Zip64 extra field is present.
                // Retained Zip64 descriptors also need to keep this declaration.
                compressedSizeTruncated = ZipHelper.Mask32Bit;
                uncompressedSizeTruncated = ZipHelper.Mask32Bit;
                zip64ExtraField = new() { CompressedSize = 0, UncompressedSize = 0 };
                VersionToExtractAtLeast(ZipVersionNeededValues.Zip64);
            }

            // save offset
            _offsetOfLocalHeader = _archive.ArchiveStream.Position;

            // Calculate extra field
            // When using AES encryption, exclude the AES tag from currExtraFieldDataLength since we're writing a new one
            int currExtraFieldDataLength = IsAesEncrypted
                ? ZipGenericExtraField.TotalSizeExcludingTag(_lhUnknownExtraFields, _lhTrailingExtraFieldData?.Length ?? 0, WinZipAesExtraField.HeaderId)
                : ZipGenericExtraField.TotalSize(_lhUnknownExtraFields, _lhTrailingExtraFieldData?.Length ?? 0);
            int bigExtraFieldLength = (zip64ExtraField != null ? zip64ExtraField.TotalSize : 0)
                                      + aesExtraFieldSize
                                      + currExtraFieldDataLength;

            if (bigExtraFieldLength > ushort.MaxValue)
            {
                extraFieldLength = (ushort)((zip64ExtraField != null ? zip64ExtraField.TotalSize : 0) + aesExtraFieldSize);
                _lhUnknownExtraFields = null;
            }
            else
            {
                extraFieldLength = (ushort)bigExtraFieldLength;
            }

            crc32ToWrite = Crc32ToWrite;

            // If this is an existing, unchanged entry then silently skip forwards.
            // If it's new or changed, write the header.
            if (_originallyInArchive && Changes == ZipArchive.ChangeState.Unchanged && !forceWrite)
            {
                _archive.ArchiveStream.Seek(ZipLocalFileHeader.SizeOfLocalHeader + _storedEntryNameBytes.Length + extraFieldLength, SeekOrigin.Current);



                return false;
            }

            // We are writing the header. For seekable/empty-file paths the sizes are written
            // directly into the header, so a data descriptor is not needed.
            if (isEmptyFile || _archive.ArchiveStream.CanSeek)
            {
                if (preserveDataDescriptor)
                {
                    compressedSizeTruncated = zip64ExtraField is null ? 0 : ZipHelper.Mask32Bit;
                    uncompressedSizeTruncated = compressedSizeTruncated;

                    // The actual CRC and sizes are stored in the retained data descriptor.
                    crc32ToWrite = 0;

                    if (zip64ExtraField is not null)
                    {
                        zip64ExtraField = new() { CompressedSize = 0, UncompressedSize = 0 };
                    }
                }
                else if (Encryption != ZipEncryptionMethod.ZipCrypto)
                {
                    _generalPurposeBitFlag &= ~BitFlagValues.DataDescriptor;
                }
            }

            return true;
        }

        private void WriteLocalFileHeaderPrepare(Span<byte> lfStaticHeader, uint crc32, uint compressedSizeTruncated, uint uncompressedSizeTruncated, ushort extraFieldLength)
        {
            ZipLocalFileHeader.SignatureConstantBytes.CopyTo(lfStaticHeader[ZipLocalFileHeader.FieldLocations.Signature..]);
            BinaryPrimitives.WriteUInt16LittleEndian(lfStaticHeader[ZipLocalFileHeader.FieldLocations.VersionNeededToExtract..], (ushort)_versionToExtract);
            BinaryPrimitives.WriteUInt16LittleEndian(lfStaticHeader[ZipLocalFileHeader.FieldLocations.GeneralPurposeBitFlags..], (ushort)_generalPurposeBitFlag);

            // For AES encryption, write compression method 99 (Aes) in the header
            ushort compressionMethodToWrite = IsAesEncrypted ? (ushort)WinZipAesMethod : (ushort)CompressionMethod;
            BinaryPrimitives.WriteUInt16LittleEndian(lfStaticHeader[ZipLocalFileHeader.FieldLocations.CompressionMethod..], compressionMethodToWrite);

            BinaryPrimitives.WriteUInt32LittleEndian(lfStaticHeader[ZipLocalFileHeader.FieldLocations.LastModified..], ZipHelper.DateTimeToDosTime(_lastModified.DateTime));
            BinaryPrimitives.WriteUInt32LittleEndian(lfStaticHeader[ZipLocalFileHeader.FieldLocations.Crc32..], crc32);
            BinaryPrimitives.WriteUInt32LittleEndian(lfStaticHeader[ZipLocalFileHeader.FieldLocations.CompressedSize..], compressedSizeTruncated);
            BinaryPrimitives.WriteUInt32LittleEndian(lfStaticHeader[ZipLocalFileHeader.FieldLocations.UncompressedSize..], uncompressedSizeTruncated);
            BinaryPrimitives.WriteUInt16LittleEndian(lfStaticHeader[ZipLocalFileHeader.FieldLocations.FilenameLength..], (ushort)_storedEntryNameBytes.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(lfStaticHeader[ZipLocalFileHeader.FieldLocations.ExtraFieldLength..], extraFieldLength);
        }

        // return value is true if we allocated an extra field for 64 bit headers, un/compressed size
        private bool WriteLocalFileHeader(bool isEmptyFile, bool forceWrite, bool preserveDataDescriptor = false)
        {
            ValueTask<bool> vt = WriteLocalFileHeaderCoreAsync<SyncReadWriteAdapter>(isEmptyFile, forceWrite, preserveDataDescriptor, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous WriteLocalFileHeader completed asynchronously.");
            return vt.GetAwaiter().GetResult();
        }

        private Task<bool> WriteLocalFileHeaderAsync(bool isEmptyFile, bool forceWrite, bool preserveDataDescriptor, CancellationToken cancellationToken) =>
            WriteLocalFileHeaderCoreAsync<AsyncReadWriteAdapter>(isEmptyFile, forceWrite, preserveDataDescriptor, cancellationToken).AsTask();

        private async ValueTask<bool> WriteLocalFileHeaderCoreAsync<TAdapter>(bool isEmptyFile, bool forceWrite, bool preserveDataDescriptor, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (WriteLocalFileHeaderInitialize(isEmptyFile, forceWrite, preserveDataDescriptor, out Zip64ExtraField? zip64ExtraField, out uint compressedSizeTruncated, out uint uncompressedSizeTruncated, out ushort extraFieldLength, out uint crc32ToWrite))
            {
                byte[] rented = ArrayPool<byte>.Shared.Rent(ZipLocalFileHeader.SizeOfLocalHeader);
                try
                {
                    Memory<byte> lfStaticHeader = rented.AsMemory(0, ZipLocalFileHeader.SizeOfLocalHeader);
                    WriteLocalFileHeaderPrepare(lfStaticHeader.Span, crc32ToWrite, compressedSizeTruncated, uncompressedSizeTruncated, extraFieldLength);

                    await TAdapter.WriteAsync(_archive.ArchiveStream, lfStaticHeader, cancellationToken).ConfigureAwait(false);
                    await TAdapter.WriteAsync(_archive.ArchiveStream, _storedEntryNameBytes, cancellationToken).ConfigureAwait(false);

                    if (zip64ExtraField is not null)
                    {
                        await WriteZip64ExtraFieldCoreAsync<TAdapter>(zip64ExtraField, _archive.ArchiveStream, cancellationToken).ConfigureAwait(false);
                    }

                    if (UseAesEncryption)
                    {
                        await WriteWinZipAesExtraFieldCoreAsync<TAdapter>(CreateAesExtraField(), _archive.ArchiveStream, cancellationToken).ConfigureAwait(false);
                        await WriteGenericExtraFieldsExcludingTagCoreAsync<TAdapter>(_lhUnknownExtraFields, _lhTrailingExtraFieldData ?? Array.Empty<byte>(), _archive.ArchiveStream, WinZipAesExtraField.HeaderId, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        await WriteGenericExtraFieldsCoreAsync<TAdapter>(_lhUnknownExtraFields, _lhTrailingExtraFieldData ?? Array.Empty<byte>(), _archive.ArchiveStream, cancellationToken).ConfigureAwait(false);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            }

            return zip64ExtraField is not null;
        }

        private void WriteLocalFileHeaderAndDataIfNeeded(bool forceWrite)
        {
            ValueTask vt = WriteLocalFileHeaderAndDataIfNeededCoreAsync<SyncReadWriteAdapter>(forceWrite, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous WriteLocalFileHeaderAndDataIfNeeded completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        private async ValueTask WriteLocalFileHeaderAndDataIfNeededCoreAsync<TAdapter>(bool forceWrite, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();

            bool storedDataModified = (Changes & ZipArchive.ChangeState.StoredData) != 0;

            if (_storedUncompressedData is not null && !storedDataModified)
            {
                await TAdapter.DisposeAsync(_storedUncompressedData).ConfigureAwait(false);
                _storedUncompressedData = null;
            }

            if (_storedUncompressedData is not null || _compressedBytes is not null)
            {
                if (_storedUncompressedData is not null)
                {
                    MemoryStream storedUncompressedData = _storedUncompressedData;
                    _uncompressedSize = storedUncompressedData.Length;

                    if (Encryption == ZipEncryptionMethod.ZipCrypto && _derivedZipCryptoKeyMaterial is not null)
                    {
                        await WriteLocalFileHeaderCoreAsync<TAdapter>(isEmptyFile: false, forceWrite: true, preserveDataDescriptor: false, cancellationToken).ConfigureAwait(false);

                        long startPosition = _archive.ArchiveStream.Position;
                        ushort verifierLow2Bytes = (ushort)ZipHelper.DateTimeToDosTime(_lastModified.DateTime);

                        Stream encryptionStream = ZipCryptoStream.Create(
                            baseStream: _archive.ArchiveStream,
                            keys: _derivedZipCryptoKeyMaterial.Value,
                            passwordVerifierLow2Bytes: verifierLow2Bytes,
                            encrypting: true,
                            crc32: null,
                            leaveOpen: true);
                        try
                        {
                            CheckSumAndSizeWriteStream crcStream = GetDataCompressor(encryptionStream, leaveBackingStreamOpen: true, onClose: null, streamForPosition: _archive.ArchiveStream);
                            try
                            {
                                storedUncompressedData.Seek(0, SeekOrigin.Begin);
                                await TAdapter.CopyToAsync(storedUncompressedData, crcStream, cancellationToken).ConfigureAwait(false);
                            }
                            finally
                            {
                                await TAdapter.DisposeAsync(crcStream).ConfigureAwait(false);
                            }
                        }
                        finally
                        {
                            await TAdapter.DisposeAsync(encryptionStream).ConfigureAwait(false);
                        }

                        _compressedSize = _archive.ArchiveStream.Position - startPosition;
                        await WriteDataDescriptorCoreAsync<TAdapter>(cancellationToken).ConfigureAwait(false);
                        await TAdapter.DisposeAsync(storedUncompressedData).ConfigureAwait(false);
                        _storedUncompressedData = null;
                    }
                    else if (IsAesEncrypted && _derivedAesKeyMaterial is not null)
                    {
                        if (OperatingSystem.IsBrowser() || OperatingSystem.IsWasi())
                        {
                            throw new PlatformNotSupportedException(SR.WinZipEncryptionNotSupportedOnPlatform);
                        }

                        bool usedZip64InLH = await WriteLocalFileHeaderCoreAsync<TAdapter>(isEmptyFile: false, forceWrite: true, preserveDataDescriptor: false, cancellationToken).ConfigureAwait(false);
                        long startPosition = _archive.ArchiveStream.Position;
                        bool useDeflate = _compressionLevel != CompressionLevel.NoCompression;

                        Stream encryptionStream = WinZipAesStream.Create(
                            baseStream: _archive.ArchiveStream,
                            keyMaterial: _derivedAesKeyMaterial.Value,
                            totalStreamSize: -1,
                            encrypting: true,
                            leaveOpen: true);
                        try
                        {
                            if (storedUncompressedData.Length > 0)
                            {
                                ZipCompressionMethod savedMethod = CompressionMethod;
                                CompressionMethod = useDeflate ? ZipCompressionMethod.Deflate : ZipCompressionMethod.Stored;

                                try
                                {
                                    CheckSumAndSizeWriteStream crcStream = GetDataCompressor(encryptionStream, leaveBackingStreamOpen: true, onClose: null, streamForPosition: _archive.ArchiveStream);
                                    try
                                    {
                                        storedUncompressedData.Seek(0, SeekOrigin.Begin);
                                        await TAdapter.CopyToAsync(storedUncompressedData, crcStream, cancellationToken).ConfigureAwait(false);
                                    }
                                    finally
                                    {
                                        await TAdapter.DisposeAsync(crcStream).ConfigureAwait(false);
                                    }
                                }
                                finally
                                {
                                    CompressionMethod = savedMethod;
                                }
                            }
                            else
                            {
                                _crc32 = 0;
                                _uncompressedSize = 0;
                            }
                        }
                        finally
                        {
                            await TAdapter.DisposeAsync(encryptionStream).ConfigureAwait(false);
                        }

                        _compressedSize = _archive.ArchiveStream.Position - startPosition;
                        await WriteCrcAndSizesInLocalHeaderCoreAsync<TAdapter>(usedZip64InLH, cancellationToken).ConfigureAwait(false);
                        await TAdapter.DisposeAsync(storedUncompressedData).ConfigureAwait(false);
                        _storedUncompressedData = null;
                    }
                    else
                    {
                        DirectToArchiveWriterStream entryWriter = new(GetDataCompressor(_archive.ArchiveStream, true, null, null), this);
                        try
                        {
                            storedUncompressedData.Seek(0, SeekOrigin.Begin);
                            await TAdapter.CopyToAsync(storedUncompressedData, entryWriter, cancellationToken).ConfigureAwait(false);
                        }
                        finally
                        {
                            await TAdapter.DisposeAsync(entryWriter).ConfigureAwait(false);
                        }

                        await TAdapter.DisposeAsync(storedUncompressedData).ConfigureAwait(false);
                        _storedUncompressedData = null;
                    }
                }
                else
                {
                    bool emptyEncryptedEntry = _uncompressedSize == 0 && Encryption != ZipEncryptionMethod.None;
                    if (_uncompressedSize == 0 && !emptyEncryptedEntry)
                    {
                        _compressedSize = 0;
                    }

                    // For unchanged entries, we need to write the header correctly but avoid
                    // WriteLocalFileHeader creating new encryption structures.
                    // The original AES extra field is preserved in _lhUnknownExtraFields.
                    BitFlagValues savedFlags = _generalPurposeBitFlag;
                    ZipEncryptionMethod savedEncryption = Encryption;
                    ZipCompressionMethod savedCompressionMethod = CompressionMethod;

                    try
                    {
                        // For AES entries: set CompressionMethod to Aes so the header writes method 99.
                        if (savedEncryption is ZipEncryptionMethod.Aes128 or ZipEncryptionMethod.Aes192 or ZipEncryptionMethod.Aes256)
                        {
                            CompressionMethod = (ZipCompressionMethod)WinZipAesMethod;
                        }
                        // Clear Encryption so WriteLocalFileHeader doesn't create new encryption structures.
                        // The original encryption flags are preserved when copying the existing ciphertext.
                        Encryption = ZipEncryptionMethod.None;

                        await WriteLocalFileHeaderCoreAsync<TAdapter>(isEmptyFile: _uncompressedSize == 0 && !emptyEncryptedEntry, forceWrite: true,
                            preserveDataDescriptor: (savedFlags & BitFlagValues.DataDescriptor) != 0, cancellationToken).ConfigureAwait(false);
                    }
                    finally
                    {
                        _generalPurposeBitFlag = savedFlags;
                        Encryption = savedEncryption;
                        CompressionMethod = savedCompressionMethod;
                    }

                    if (_uncompressedSize != 0 || emptyEncryptedEntry)
                    {
                        Debug.Assert(_compressedBytes is not null);
                        foreach (byte[] compressedBytes in _compressedBytes)
                        {
                            await TAdapter.WriteAsync(_archive.ArchiveStream, compressedBytes, cancellationToken).ConfigureAwait(false);
                        }
                    }

                    if ((savedFlags & BitFlagValues.DataDescriptor) != 0)
                    {
                        await WriteDataDescriptorCoreAsync<TAdapter>(cancellationToken).ConfigureAwait(false);
                    }
                }
            }
            else if (_archive.Mode == ZipArchiveMode.Update || !_everOpenedForWrite)
            {
                _everOpenedForWrite = true;
                if (_originallyInArchive)
                {
                    Debug.Assert(!forceWrite);
                    await WriteVersionAndLastModifiedInLocalHeaderCoreAsync<TAdapter>(cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await WriteLocalFileHeaderCoreAsync<TAdapter>(isEmptyFile: _uncompressedSize == 0, forceWrite: forceWrite, preserveDataDescriptor: false, cancellationToken).ConfigureAwait(false);
                }

                if (_endOfLocalEntryData > _archive.ArchiveStream.Position)
                {
                    _archive.ArchiveStream.Seek(_endOfLocalEntryData, SeekOrigin.Begin);
                }
            }
        }

        private bool PrepareToWriteVersionAndLastModifiedInLocalHeader(Span<byte> buffer)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(buffer, (ushort)_versionToExtract);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer[sizeof(ushort)..], ZipHelper.DateTimeToDosTime(_lastModified.DateTime));
            _archive.ArchiveStream.Seek(_offsetOfLocalHeader + ZipLocalFileHeader.FieldLocations.VersionNeededToExtract, SeekOrigin.Begin);

            return _lastModified.DateTime != _originalLastModified.DateTime;
        }

        // Writes version-needed and, if changed, the timestamp for an existing entry whose data stays in place.
        // With data left in place, preserve the local header layout (APPNOTE 4.3.7),
        // including Zip64 extra fields and the flags describing existing ciphertext.
        private async ValueTask WriteVersionAndLastModifiedInLocalHeaderCoreAsync<TAdapter>(CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (Changes == ZipArchive.ChangeState.Unchanged)
            {
                return;
            }

            const int BufferLength = sizeof(ushort) + sizeof(uint);
            byte[] rented = ArrayPool<byte>.Shared.Rent(BufferLength);
            try
            {
                bool lastModifiedChanged = PrepareToWriteVersionAndLastModifiedInLocalHeader(rented.AsSpan(0, BufferLength));
                await TAdapter.WriteAsync(_archive.ArchiveStream, rented.AsMemory(0, sizeof(ushort)), cancellationToken).ConfigureAwait(false);
                if (lastModifiedChanged)
                {
                    _archive.ArchiveStream.Seek(_offsetOfLocalHeader + ZipLocalFileHeader.FieldLocations.LastModified, SeekOrigin.Begin);
                    await TAdapter.WriteAsync(_archive.ArchiveStream, rented.AsMemory(sizeof(ushort), sizeof(uint)), cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        private const int MetadataBufferLength = ZipLocalFileHeader.FieldLengths.VersionNeededToExtract + ZipLocalFileHeader.FieldLengths.GeneralPurposeBitFlags;
        private const int CrcAndSizesBufferLength = ZipLocalFileHeader.FieldLengths.Crc32 + ZipLocalFileHeader.FieldLengths.CompressedSize + ZipLocalFileHeader.FieldLengths.UncompressedSize;
        private const int Zip64SizesBufferLength = Zip64ExtraField.FieldLengths.UncompressedSize + Zip64ExtraField.FieldLengths.CompressedSize;
        private const int Zip64DataDescriptorCrcAndSizesBufferLength = ZipLocalFileHeader.Zip64DataDescriptor.FieldLengths.Crc32
            + ZipLocalFileHeader.Zip64DataDescriptor.FieldLengths.CompressedSize + ZipLocalFileHeader.Zip64DataDescriptor.FieldLengths.UncompressedSize;

        // Using _offsetOfLocalHeader, seeks back to where CRC and sizes should be in the header,
        // writes them, then seeks back to where you started
        // Assumes that the stream is currently at the end of the data
        private void WriteCrcAndSizesInLocalHeader(bool zip64HeaderUsed)
        {
            ValueTask vt = WriteCrcAndSizesInLocalHeaderCoreAsync<SyncReadWriteAdapter>(zip64HeaderUsed, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous WriteCrcAndSizesInLocalHeader completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        private Task WriteCrcAndSizesInLocalHeaderAsync(bool zip64HeaderUsed, CancellationToken cancellationToken) =>
            WriteCrcAndSizesInLocalHeaderCoreAsync<AsyncReadWriteAdapter>(zip64HeaderUsed, cancellationToken).AsTask();

        private async ValueTask WriteCrcAndSizesInLocalHeaderCoreAsync<TAdapter>(bool zip64HeaderUsed, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] rented = ArrayPool<byte>.Shared.Rent(Zip64DataDescriptorCrcAndSizesBufferLength);
            try
            {
                WriteCrcAndSizesInLocalHeaderInitialize(zip64HeaderUsed, out long finalPosition, out bool pretendStreaming, out uint compressedSizeTruncated, out uint uncompressedSizeTruncated);

                if (pretendStreaming)
                {
                    WriteCrcAndSizesInLocalHeaderPrepareForZip64PretendStreaming(rented.AsSpan(0, Zip64DataDescriptorCrcAndSizesBufferLength));
                    await TAdapter.WriteAsync(_archive.ArchiveStream, rented.AsMemory(0, MetadataBufferLength), cancellationToken).ConfigureAwait(false);
                }

                WriteCrcAndSizesInLocalHeaderPrepareFor32bitValuesWriting(pretendStreaming, rented.AsSpan(0, Zip64DataDescriptorCrcAndSizesBufferLength), compressedSizeTruncated, uncompressedSizeTruncated);
                await TAdapter.WriteAsync(_archive.ArchiveStream, rented.AsMemory(0, CrcAndSizesBufferLength), cancellationToken).ConfigureAwait(false);

                if (zip64HeaderUsed)
                {
                    WriteCrcAndSizesInLocalHeaderPrepareForWritingWhenZip64HeaderUsed(rented.AsSpan(0, Zip64DataDescriptorCrcAndSizesBufferLength));
                    await TAdapter.WriteAsync(_archive.ArchiveStream, rented.AsMemory(0, Zip64SizesBufferLength), cancellationToken).ConfigureAwait(false);
                }

                _archive.ArchiveStream.Seek(finalPosition, SeekOrigin.Begin);

                if (pretendStreaming)
                {
                    WriteCrcAndSizesInLocalHeaderPrepareForWritingDataDescriptor(rented.AsSpan(0, Zip64DataDescriptorCrcAndSizesBufferLength));
                    await TAdapter.WriteAsync(_archive.ArchiveStream, rented.AsMemory(0, Zip64DataDescriptorCrcAndSizesBufferLength), cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        private void WriteCrcAndSizesInLocalHeaderInitialize(bool zip64HeaderUsed, out long finalPosition, out bool pretendStreaming, out uint compressedSizeTruncated, out uint uncompressedSizeTruncated)
        {
            finalPosition = _archive.ArchiveStream.Position;

            bool zip64Needed = ShouldUseZIP64
#if DEBUG_FORCE_ZIP64
                || _archive._forceZip64
#endif
            ;

            pretendStreaming = zip64Needed && !zip64HeaderUsed;
            compressedSizeTruncated = zip64Needed ? ZipHelper.Mask32Bit : (uint)_compressedSize;
            uncompressedSizeTruncated = zip64Needed ? ZipHelper.Mask32Bit : (uint)_uncompressedSize;
        }

        private void WriteCrcAndSizesInLocalHeaderPrepareForZip64PretendStreaming(Span<byte> writeBuffer)
        {
            int relativeVersionToExtractLocation = ZipLocalFileHeader.FieldLocations.VersionNeededToExtract - ZipLocalFileHeader.FieldLocations.VersionNeededToExtract;
            int relativeGeneralPurposeBitFlagsLocation = ZipLocalFileHeader.FieldLocations.GeneralPurposeBitFlags - ZipLocalFileHeader.FieldLocations.VersionNeededToExtract;

            VersionToExtractAtLeast(ZipVersionNeededValues.Zip64);
            _generalPurposeBitFlag |= BitFlagValues.DataDescriptor;

            _archive.ArchiveStream.Seek(_offsetOfLocalHeader + ZipLocalFileHeader.FieldLocations.VersionNeededToExtract,
                                        SeekOrigin.Begin);
            BinaryPrimitives.WriteUInt16LittleEndian(writeBuffer[relativeVersionToExtractLocation..], (ushort)_versionToExtract);
            BinaryPrimitives.WriteUInt16LittleEndian(writeBuffer[relativeGeneralPurposeBitFlagsLocation..], (ushort)_generalPurposeBitFlag);
        }

        private void WriteCrcAndSizesInLocalHeaderPrepareFor32bitValuesWriting(bool pretendStreaming, Span<byte> writeBuffer, uint compressedSizeTruncated, uint uncompressedSizeTruncated)
        {
            _archive.ArchiveStream.Seek(_offsetOfLocalHeader + ZipLocalFileHeader.FieldLocations.Crc32,
                                            SeekOrigin.Begin);
            if (!pretendStreaming)
            {
                int relativeCrc32Location = ZipLocalFileHeader.FieldLocations.Crc32 - ZipLocalFileHeader.FieldLocations.Crc32;
                int relativeCompressedSizeLocation = ZipLocalFileHeader.FieldLocations.CompressedSize - ZipLocalFileHeader.FieldLocations.Crc32;
                int relativeUncompressedSizeLocation = ZipLocalFileHeader.FieldLocations.UncompressedSize - ZipLocalFileHeader.FieldLocations.Crc32;
                BinaryPrimitives.WriteUInt32LittleEndian(writeBuffer[relativeCrc32Location..], Crc32ToWrite);
                BinaryPrimitives.WriteUInt32LittleEndian(writeBuffer[relativeCompressedSizeLocation..], compressedSizeTruncated);
                BinaryPrimitives.WriteUInt32LittleEndian(writeBuffer[relativeUncompressedSizeLocation..], uncompressedSizeTruncated);
            }
            else // but if we are pretending to stream, we want to fill in with zeroes
            {
                writeBuffer[..CrcAndSizesBufferLength].Clear();
            }
        }

        private void WriteCrcAndSizesInLocalHeaderPrepareForWritingWhenZip64HeaderUsed(Span<byte> writeBuffer)
        {
            int relativeUncompressedSizeLocation = Zip64ExtraField.FieldLocations.UncompressedSize - Zip64ExtraField.FieldLocations.UncompressedSize;
            int relativeCompressedSizeLocation = Zip64ExtraField.FieldLocations.CompressedSize - Zip64ExtraField.FieldLocations.UncompressedSize;

            _archive.ArchiveStream.Seek(_offsetOfLocalHeader + ZipLocalFileHeader.SizeOfLocalHeader
                                        + _storedEntryNameBytes.Length + Zip64ExtraField.OffsetToFirstField,
                                        SeekOrigin.Begin);
            BinaryPrimitives.WriteInt64LittleEndian(writeBuffer[relativeUncompressedSizeLocation..], _uncompressedSize);
            BinaryPrimitives.WriteInt64LittleEndian(writeBuffer[relativeCompressedSizeLocation..], _compressedSize);
        }

        private void WriteCrcAndSizesInLocalHeaderPrepareForWritingDataDescriptor(Span<byte> writeBuffer)
        {
            int relativeCrc32Location = ZipLocalFileHeader.Zip64DataDescriptor.FieldLocations.Crc32 - ZipLocalFileHeader.Zip64DataDescriptor.FieldLocations.Crc32;
            int relativeCompressedSizeLocation = ZipLocalFileHeader.Zip64DataDescriptor.FieldLocations.CompressedSize - ZipLocalFileHeader.Zip64DataDescriptor.FieldLocations.Crc32;
            int relativeUncompressedSizeLocation = ZipLocalFileHeader.Zip64DataDescriptor.FieldLocations.UncompressedSize - ZipLocalFileHeader.Zip64DataDescriptor.FieldLocations.Crc32;
            BinaryPrimitives.WriteUInt32LittleEndian(writeBuffer.Slice(relativeCrc32Location), Crc32ToWrite);
            BinaryPrimitives.WriteInt64LittleEndian(writeBuffer.Slice(relativeCompressedSizeLocation), _compressedSize);
            BinaryPrimitives.WriteInt64LittleEndian(writeBuffer.Slice(relativeUncompressedSizeLocation), _uncompressedSize);

        }

        // Data descriptor sizes must match the format declared in the local header.
        // signature is optional but recommended by the spec
        private const int MaxSizeOfDataDescriptor = 24;

        private void WriteDataDescriptor()
        {
            ValueTask vt = WriteDataDescriptorCoreAsync<SyncReadWriteAdapter>(CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous WriteDataDescriptor completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        private ValueTask WriteDataDescriptorAsync(CancellationToken cancellationToken) =>
            WriteDataDescriptorCoreAsync<AsyncReadWriteAdapter>(cancellationToken);

        private async ValueTask WriteDataDescriptorCoreAsync<TAdapter>(CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            cancellationToken.ThrowIfCancellationRequested();
            byte[] rented = ArrayPool<byte>.Shared.Rent(MaxSizeOfDataDescriptor);
            try
            {
                Span<byte> dataDescriptor = rented.AsSpan(0, MaxSizeOfDataDescriptor);
                int bytesToWrite = PrepareToWriteDataDescriptor(dataDescriptor);
                await TAdapter.WriteAsync(_archive.ArchiveStream, rented.AsMemory(0, bytesToWrite), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        private int PrepareToWriteDataDescriptor(Span<byte> dataDescriptor)
        {
            // We enter here because we cannot seek, so the data descriptor bit should be on
            Debug.Assert((_generalPurposeBitFlag & BitFlagValues.DataDescriptor) != 0);

            int bytesToWrite;

            ZipLocalFileHeader.DataDescriptorSignatureConstantBytes.CopyTo(dataDescriptor[ZipLocalFileHeader.ZipDataDescriptor.FieldLocations.Signature..]);
            BinaryPrimitives.WriteUInt32LittleEndian(dataDescriptor[ZipLocalFileHeader.ZipDataDescriptor.FieldLocations.Crc32..], Crc32ToWrite);

            if (AreSizesTooLarge || !_archive.ArchiveStream.CanSeek)
            {
                BinaryPrimitives.WriteInt64LittleEndian(dataDescriptor[ZipLocalFileHeader.Zip64DataDescriptor.FieldLocations.CompressedSize..], _compressedSize);
                BinaryPrimitives.WriteInt64LittleEndian(dataDescriptor[ZipLocalFileHeader.Zip64DataDescriptor.FieldLocations.UncompressedSize..], _uncompressedSize);

                bytesToWrite = ZipLocalFileHeader.Zip64DataDescriptor.FieldLocations.UncompressedSize + ZipLocalFileHeader.Zip64DataDescriptor.FieldLengths.UncompressedSize;
            }
            else
            {
                BinaryPrimitives.WriteUInt32LittleEndian(dataDescriptor[ZipLocalFileHeader.ZipDataDescriptor.FieldLocations.CompressedSize..], (uint)_compressedSize);
                BinaryPrimitives.WriteUInt32LittleEndian(dataDescriptor[ZipLocalFileHeader.ZipDataDescriptor.FieldLocations.UncompressedSize..], (uint)_uncompressedSize);

                bytesToWrite = ZipLocalFileHeader.ZipDataDescriptor.FieldLocations.UncompressedSize + ZipLocalFileHeader.ZipDataDescriptor.FieldLengths.UncompressedSize;
            }

            return bytesToWrite;
        }

        internal void UnloadStreams()
        {
            ValueTask vt = UnloadStreamsCoreAsync<SyncReadWriteAdapter>();
            Debug.Assert(vt.IsCompleted, "Synchronous UnloadStreams completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        internal Task UnloadStreamsAsync() =>
            UnloadStreamsCoreAsync<AsyncReadWriteAdapter>().AsTask();

        private async ValueTask UnloadStreamsCoreAsync<TAdapter>()
            where TAdapter : IReadWriteAdapter
        {
            if (_storedUncompressedData is not null)
            {
                await TAdapter.DisposeAsync(_storedUncompressedData).ConfigureAwait(false);
            }

            _compressedBytes = null;
            _outstandingWriteStream = null;
        }

        private void CloseStreams()
        {
            ValueTask vt = CloseStreamsCoreAsync<SyncReadWriteAdapter>();
            Debug.Assert(vt.IsCompleted, "Synchronous CloseStreams completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        private Task CloseStreamsAsync() =>
            CloseStreamsCoreAsync<AsyncReadWriteAdapter>().AsTask();

        private async ValueTask CloseStreamsCoreAsync<TAdapter>()
            where TAdapter : IReadWriteAdapter
        {
            if (_outstandingWriteStream is not null)
            {
                await TAdapter.DisposeAsync(_outstandingWriteStream).ConfigureAwait(false);
            }
        }

        private void VersionToExtractAtLeast(ZipVersionNeededValues value)
        {
            if (_versionToExtract < value)
            {
                _versionToExtract = value;
                Changes |= ZipArchive.ChangeState.FixedLengthMetadata;
            }
            if (_versionMadeBySpecification < value)
            {
                _versionMadeBySpecification = value;
                Changes |= ZipArchive.ChangeState.FixedLengthMetadata;
            }
        }

        private void ThrowIfInvalidArchive()
        {
            if (_archive == null)
            {
                throw new InvalidOperationException(SR.DeletedEntry);
            }
            _archive.ThrowIfDisposed();
        }

        /// <summary>
        /// Gets the file name of the path based on Windows path separator characters
        /// </summary>
        private static string GetFileName_Windows(string path)
        {
            int i = path.AsSpan().LastIndexOfAny('\\', '/', ':');
            return i >= 0 ?
                path.Substring(i + 1) :
                path;
        }

        /// <summary>
        /// Gets the file name of the path based on Unix path separator characters
        /// </summary>
        private static string GetFileName_Unix(string path)
        {
            int i = path.LastIndexOf('/');
            return i >= 0 ?
                path.Substring(i + 1) :
                path;
        }

        private sealed class DirectToArchiveWriterStream : Stream
        {
            private long _position;
            private readonly CheckSumAndSizeWriteStream _crcSizeStream;
            private bool _everWritten;
            private bool _isDisposed;
            private readonly ZipArchiveEntry _entry;
            private bool _usedZip64inLH;
            private bool _canWrite;
            private readonly ZipEncryptionMethod _encryption;
            private readonly Stream? _encryptionStream;

            // makes the assumption that somewhere down the line, crcSizeStream is eventually writing directly to the archive
            // this class calls other functions on ZipArchiveEntry that write directly to the archive
            public DirectToArchiveWriterStream(CheckSumAndSizeWriteStream crcSizeStream, ZipArchiveEntry entry, ZipEncryptionMethod encryptionMethod = ZipEncryptionMethod.None, Stream? encryptionStream = null)
            {
                _position = 0;
                _crcSizeStream = crcSizeStream;
                _everWritten = false;
                _isDisposed = false;
                _entry = entry;
                _usedZip64inLH = false;
                _canWrite = true;
                _encryption = encryptionMethod;
                _encryptionStream = encryptionStream;
            }

            public override long Length
            {
                get
                {
                    ThrowIfDisposed();
                    throw new NotSupportedException(SR.SeekingNotSupported);
                }
            }
            public override long Position
            {
                get
                {
                    ThrowIfDisposed();
                    return _position;
                }
                set
                {
                    ThrowIfDisposed();
                    throw new NotSupportedException(SR.SeekingNotSupported);
                }
            }

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => _canWrite;

            private void ThrowIfDisposed()
            {
                if (_isDisposed)
                {
                    throw new ObjectDisposedException(GetType().ToString(), SR.HiddenStreamName);
                }
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                ThrowIfDisposed();
                throw new NotSupportedException(SR.ReadingNotSupported);
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                ThrowIfDisposed();
                throw new NotSupportedException(SR.ReadingNotSupported);
            }

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                ThrowIfDisposed();
                throw new NotSupportedException(SR.ReadingNotSupported);
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                ThrowIfDisposed();
                throw new NotSupportedException(SR.SeekingNotSupported);
            }

            public override void SetLength(long value)
            {
                ThrowIfDisposed();
                throw new NotSupportedException(SR.SetLengthRequiresSeekingAndWriting);
            }

            // careful: assumes that write is the only way to write to the stream, if writebyte/beginwrite are implemented
            // they must set _everWritten, etc.
            public override void Write(byte[] buffer, int offset, int count)
            {
                ValidateBufferArguments(buffer, offset, count);

                ThrowIfDisposed();
                Debug.Assert(CanWrite);

                // if we're not actually writing anything, we don't want to trigger the header
                if (count == 0)
                {
                    return;
                }

                if (!_everWritten)
                {
                    _everWritten = true;
                    // write local header, we are good to go
                    _usedZip64inLH = _entry.WriteLocalFileHeader(isEmptyFile: false, forceWrite: true);
                }

                _crcSizeStream.Write(buffer, offset, count);
                _position += count;
            }

            public override void Write(ReadOnlySpan<byte> source)
            {
                ThrowIfDisposed();
                Debug.Assert(CanWrite);

                // if we're not actually writing anything, we don't want to trigger the header
                if (source.Length == 0)
                {
                    return;
                }

                if (!_everWritten)
                {
                    _everWritten = true;
                    // write local header, we are good to go
                    _usedZip64inLH = _entry.WriteLocalFileHeader(isEmptyFile: false, forceWrite: true);
                }

                _crcSizeStream.Write(source);
                _position += source.Length;
            }

            public override void WriteByte(byte value) =>
                Write(new ReadOnlySpan<byte>(in value));

            public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            {
                ValidateBufferArguments(buffer, offset, count);
                return WriteAsync(new ReadOnlyMemory<byte>(buffer, offset, count), cancellationToken).AsTask();
            }

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                ThrowIfDisposed();
                Debug.Assert(CanWrite);

                return !buffer.IsEmpty ?
                    Core(buffer, cancellationToken) :
                    default;

                async ValueTask Core(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken)
                {
                    if (!_everWritten)
                    {
                        _everWritten = true;
                        // write local header, we are good to go
                        _usedZip64inLH = await _entry.WriteLocalFileHeaderAsync(isEmptyFile: false, forceWrite: true, preserveDataDescriptor: false, cancellationToken).ConfigureAwait(false);
                    }

                    await _crcSizeStream.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
                    _position += buffer.Length;
                }
            }

            public override void Flush()
            {
                ThrowIfDisposed();
                Debug.Assert(CanWrite);

                _crcSizeStream.Flush();
            }

            public override Task FlushAsync(CancellationToken cancellationToken)
            {
                ThrowIfDisposed();
                Debug.Assert(CanWrite);

                return _crcSizeStream.FlushAsync(cancellationToken);
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing && !_isDisposed)
                {
                    _crcSizeStream.Dispose(); // now we have size/crc info

                    bool finishHeader = _everWritten;

                    if (!_everWritten)
                    {
                        if (_encryptionStream is null)
                        {
                            // write local header, no data, so we use stored
                            _entry.WriteLocalFileHeader(isEmptyFile: true, forceWrite: true);
                        }
                        else
                        {
                            // No data was written through CheckSumAndSizeWriteStream, but an encrypted entry
                            // still stores its encryption header (and, for AES, the authentication code), so
                            // the local file header must describe an encrypted entry. Write it first, then
                            // dispose the encryption stream (its lazy _baseStream was never created, so it
                            // would otherwise be orphaned) to emit those bytes after the header.
                            _usedZip64inLH = _entry.WriteLocalFileHeader(isEmptyFile: false, forceWrite: true);

                            long startPosition = _entry._archive.ArchiveStream.Position;

                            _encryptionStream.Dispose();

                            _entry._compressedSize = _entry._archive.ArchiveStream.Position - startPosition;
                            finishHeader = true;
                        }
                    }

                    if (finishHeader)
                    {
                        // go back and finish writing
                        if (_entry._archive.ArchiveStream.CanSeek)
                        {
                            // finish writing local header if we have seek capabilities
                            _entry.WriteCrcAndSizesInLocalHeader(_usedZip64inLH);

                            // ZipCrypto entries retain DataDescriptor for check byte correctness;
                            // write the trailing descriptor so the archive is consistent.
                            if ((_entry._generalPurposeBitFlag & BitFlagValues.DataDescriptor) != 0)
                            {
                                _entry.WriteDataDescriptor();
                            }
                        }
                        else
                            // write out data descriptor if we don't have seek capabilities
                            _entry.WriteDataDescriptor();
                    }
                    _canWrite = false;
                    _isDisposed = true;
                }

                base.Dispose(disposing);
            }

            public override async ValueTask DisposeAsync()
            {
                if (!_isDisposed)
                {
                    await _crcSizeStream.DisposeAsync().ConfigureAwait(false); // now we have size/crc info

                    bool finishHeader = _everWritten;

                    if (!_everWritten)
                    {
                        if (_encryptionStream is null)
                        {
                            // write local header, no data, so we use stored
                            await _entry.WriteLocalFileHeaderAsync(isEmptyFile: true, forceWrite: true, preserveDataDescriptor: false, cancellationToken: default).ConfigureAwait(false);
                        }
                        else
                        {
                            // No data was written through CheckSumAndSizeWriteStream, but an encrypted entry
                            // still stores its encryption header (and, for AES, the authentication code), so
                            // the local file header must describe an encrypted entry. Write it first, then
                            // dispose the encryption stream (its lazy _baseStream was never created, so it
                            // would otherwise be orphaned) to emit those bytes after the header.
                            _usedZip64inLH = await _entry.WriteLocalFileHeaderAsync(isEmptyFile: false, forceWrite: true, preserveDataDescriptor: false, cancellationToken: default).ConfigureAwait(false);

                            long startPosition = _entry._archive.ArchiveStream.Position;

                            await _encryptionStream.DisposeAsync().ConfigureAwait(false);

                            _entry._compressedSize = _entry._archive.ArchiveStream.Position - startPosition;
                            finishHeader = true;
                        }
                    }

                    if (finishHeader)
                    {
                        // go back and finish writing
                        if (_entry._archive.ArchiveStream.CanSeek)
                        {
                            // finish writing local header if we have seek capabilities
                            await _entry.WriteCrcAndSizesInLocalHeaderAsync(_usedZip64inLH, cancellationToken: default).ConfigureAwait(false);

                            // ZipCrypto entries retain DataDescriptor for check byte correctness;
                            // write the trailing descriptor so the archive is consistent.
                            if ((_entry._generalPurposeBitFlag & BitFlagValues.DataDescriptor) != 0)
                            {
                                await _entry.WriteDataDescriptorAsync(cancellationToken: default).ConfigureAwait(false);
                            }
                        }
                        else
                            // write out data descriptor if we don't have seek capabilities
                            await _entry.WriteDataDescriptorAsync(cancellationToken: default).ConfigureAwait(false);
                    }
                    _canWrite = false;
                    _isDisposed = true;
                }

                await base.DisposeAsync().ConfigureAwait(false);
            }
        }
        [Flags]
        internal enum BitFlagValues : ushort
        {
            IsEncrypted = 0x1,
            DataDescriptor = 0x8,
            StrongEncryption = 0x40,
            UnicodeFileNameAndComment = 0x800
        }

        internal sealed class LocalHeaderOffsetComparer : Comparer<ZipArchiveEntry>
        {
            private static readonly LocalHeaderOffsetComparer s_instance = new LocalHeaderOffsetComparer();

            public static LocalHeaderOffsetComparer Instance => s_instance;

            // Newly added ZipArchiveEntry records should always go to the end of the file.
            public override int Compare(ZipArchiveEntry? x, ZipArchiveEntry? y)
            {
                long xOffset = x != null && !x.OriginallyInArchive ? long.MaxValue : x?.OffsetOfLocalHeader ?? long.MinValue;
                long yOffset = y != null && !y.OriginallyInArchive ? long.MaxValue : y?.OffsetOfLocalHeader ?? long.MinValue;

                return xOffset.CompareTo(yOffset);
            }
        }
    }
}
