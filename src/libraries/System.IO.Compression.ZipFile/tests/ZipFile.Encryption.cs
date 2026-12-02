// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Xunit;

namespace System.IO.Compression.Tests
{
    public class ZipFile_EncryptionTests : ZipFileTestBase
    {
        public static IEnumerable<object[]> EncryptionMethodAndBoolTestData()
        {
            foreach (var method in new[]
            {
                ZipEncryptionMethod.ZipCrypto,
                ZipEncryptionMethod.Aes128,
                ZipEncryptionMethod.Aes192,
                ZipEncryptionMethod.Aes256
            })
            {
                yield return new object[] { method, false };
                yield return new object[] { method, true };
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task Encryption_SingleEntry_RoundTrip(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string entryName = "test.txt";
            string content = "Secret Content";
            string password = "password123";

            var entries = new[] { (entryName, content, (string?)password, (ZipEncryptionMethod?)encryptionMethod) };

            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);

                await AssertEntryTextEquals(entry, content, password, async);
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task Encryption_MultipleEntries_SamePassword_RoundTrip(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "SharedPassword";
            var entries = new[]
            {
                ("file1.txt", "Content 1", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                ("folder/file2.txt", "Content 2", (string?)password, (ZipEncryptionMethod?)encryptionMethod)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                foreach (var (name, content, pwd, _) in entries)
                {
                    var entry = archive.GetEntry(name);
                    Assert.NotNull(entry);
                    await AssertEntryTextEquals(entry, content, pwd, async);
                }
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task Encryption_EmptyEntry_RoundTrip(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "PLACEHOLDER";
            var entries = new[]
            {
                ("readme.txt", "hello world", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                (".gitkeep", "", (string?)password, (ZipEncryptionMethod?)encryptionMethod)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                foreach (var (name, content, pwd, _) in entries)
                {
                    ZipArchiveEntry entry = archive.GetEntry(name);
                    Assert.NotNull(entry);
                    Assert.True(entry.IsEncrypted);
                    Assert.Equal(encryptionMethod, entry.EncryptionMethod);
                    await AssertEntryTextEquals(entry, content, pwd, async);
                }
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task Encryption_EmptyEntry_NonSeekableStream_WritesDataDescriptorFlag(ZipEncryptionMethod encryptionMethod, bool async)
        {
            using var memoryStream = new MemoryStream();
            using var destination = new WrappedStream(memoryStream, canRead: false, canWrite: true, canSeek: false);
            string entryName = ".gitkeep";
            string password = "PLACEHOLDER";

            ZipArchive archive = await CreateZipArchive(async, destination, ZipArchiveMode.Create, leaveOpen: true);
            ZipArchiveEntry entry = archive.CreateEntry(entryName, password, encryptionMethod);
            Stream entryStream = await OpenEntryStream(async, entry);
            await DisposeStream(async, entryStream);
            await DisposeZipArchive(async, archive);

            AssertFirstLocalHeaderHasDataDescriptor(memoryStream);
            AssertFirstLocalHeaderUsesStoredCompression(memoryStream);

            memoryStream.Position = 0;
            using (ZipArchive readArchive = await CreateZipArchive(async, memoryStream, ZipArchiveMode.Read))
            {
                ZipArchiveEntry readEntry = readArchive.GetEntry(entryName);
                Assert.NotNull(readEntry);
                Assert.True(readEntry.IsEncrypted);
                Assert.Equal(encryptionMethod, readEntry.EncryptionMethod);
                Assert.Equal(ZipCompressionMethod.Stored, readEntry.CompressionMethod);
                await AssertEntryTextEquals(readEntry, "", password, async);
            }
        }

        public static IEnumerable<object[]> EncryptionMethodAsyncAndRewriteTestData()
        {
            foreach (object[] data in EncryptionMethodAndBoolTestData())
            {
                yield return [data[0], data[1], false];
                yield return [data[0], data[1], true];
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAsyncAndRewriteTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_ByteEmptyEncryptedEntry_PreservesHeaders(ZipEncryptionMethod encryptionMethod, bool async, bool rewriteArchive)
        {
            using var memoryStream = new MemoryStream();
            string precedingEntryName = "preceding.txt";
            string emptyEntryName = "empty.txt";
            string password = "PLACEHOLDER";
            long expectedCompressedSize = GetEmptyEncryptedPayloadSize(encryptionMethod);

            ZipArchive createArchive = await CreateZipArchive(async, memoryStream, ZipArchiveMode.Create, leaveOpen: true);
            Stream precedingStream = await OpenEntryStream(async, createArchive.CreateEntry(precedingEntryName));
            precedingStream.Write("Original content"u8);
            await DisposeStream(async, precedingStream);
            Stream emptyStream = await OpenEntryStream(async, createArchive.CreateEntry(emptyEntryName, CompressionLevel.Optimal, password, encryptionMethod));
            await DisposeStream(async, emptyStream);
            await DisposeZipArchive(async, createArchive);

            AssertEntryHeadersConsistent(memoryStream, emptyEntryName, expectedCompressedSize);

            memoryStream.Position = 0;
            ZipArchive updateArchive = await CreateZipArchive(async, memoryStream, ZipArchiveMode.Update, leaveOpen: true);
            if (rewriteArchive)
            {
                // Growing the preceding entry shifts the empty entry, forcing its local header and data to be rewritten.
                Stream stream = await OpenEntryStream(async, updateArchive.GetEntry(precedingEntryName));
                stream.SetLength(0);
                stream.Write("Updated content that is longer than the original."u8);
                await DisposeStream(async, stream);
            }
            Assert.NotNull(updateArchive.GetEntry(emptyEntryName));
            await DisposeZipArchive(async, updateArchive);

            AssertEntryHeadersConsistent(memoryStream, emptyEntryName, expectedCompressedSize);

            memoryStream.Position = 0;
            using (ZipArchive readArchive = await CreateZipArchive(async, memoryStream, ZipArchiveMode.Read))
            {
                ZipArchiveEntry readEntry = readArchive.GetEntry(emptyEntryName);
                Assert.NotNull(readEntry);
                Assert.True(readEntry.IsEncrypted);
                Assert.Equal(encryptionMethod, readEntry.EncryptionMethod);
                Assert.Equal(ZipCompressionMethod.Stored, readEntry.CompressionMethod);
                Assert.Equal(0, readEntry.Length);
                await AssertEntryTextEquals(readEntry, "", password, async);
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_EmptyEncryptedEntry_UnchangedAfterRewrite_RoundTrip(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string modifiedEntryName = "modified.txt";
            string emptyEntryName = ".gitkeep";
            string password = "PLACEHOLDER";
            string modifiedContent = "Updated content that forces the archive to be rewritten.";
            var entries = new[]
            {
                (modifiedEntryName, "Original content", (string?)null, (ZipEncryptionMethod?)null),
                (emptyEntryName, "", (string?)password, (ZipEncryptionMethod?)encryptionMethod)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                ZipArchiveEntry modifiedEntry = archive.GetEntry(modifiedEntryName);
                Assert.NotNull(modifiedEntry);

                using (Stream stream = await OpenEntryStream(async, modifiedEntry))
                {
                    stream.SetLength(0);
                    byte[] modifiedContentBytes = Encoding.UTF8.GetBytes(modifiedContent);
                    if (async)
                        await stream.WriteAsync(modifiedContentBytes, 0, modifiedContentBytes.Length);
                    else
                        stream.Write(modifiedContentBytes, 0, modifiedContentBytes.Length);
                }

                ZipArchiveEntry emptyEntry = archive.GetEntry(emptyEntryName);
                Assert.NotNull(emptyEntry);
                Assert.True(emptyEntry.IsEncrypted);
                Assert.Equal(encryptionMethod, emptyEntry.EncryptionMethod);
            }

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry modifiedEntry = archive.GetEntry(modifiedEntryName);
                Assert.NotNull(modifiedEntry);
                await AssertEntryTextEquals(modifiedEntry, modifiedContent, null, async);

                ZipArchiveEntry entry = archive.GetEntry(emptyEntryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);
                Assert.Equal(encryptionMethod, entry.EncryptionMethod);
                await AssertEntryTextEquals(entry, "", password, async);
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_EmptyEncryptedEntry_OpenedNotModified_RoundTrip(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string emptyEntryName = ".gitkeep";
            string password = "PLACEHOLDER";
            var entries = new[]
            {
                (emptyEntryName, "", (string?)password, (ZipEncryptionMethod?)encryptionMethod)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                ZipArchiveEntry emptyEntry = archive.GetEntry(emptyEntryName);
                Assert.NotNull(emptyEntry);

                // Open the empty encrypted entry for read-write and dispose it without writing anything.
                // The entry must still be re-encrypted with valid encryption headers so it can be decrypted.
                Stream stream = await OpenEntryStream(async, emptyEntry, password);
                await DisposeStream(async, stream);
            }

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(emptyEntryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);
                Assert.Equal(encryptionMethod, entry.EncryptionMethod);
                await AssertEntryTextEquals(entry, "", password, async);
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task Encryption_MixedPlainAndEncrypted_RoundTrip(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            var entries = new[]
            {
                ("plain.txt", "Plain Content", (string?)null, (ZipEncryptionMethod?)null),
                ("encrypted.txt", "Encrypted Content", (string?)"pass", (ZipEncryptionMethod?)encryptionMethod)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                // Check plain
                var plainEntry = archive.GetEntry("plain.txt");
                Assert.NotNull(plainEntry);
                await AssertEntryTextEquals(plainEntry, "Plain Content", null, async);

                // Check encrypted
                var encEntry = archive.GetEntry("encrypted.txt");
                Assert.NotNull(encEntry);
                await AssertEntryTextEquals(encEntry, "Encrypted Content", "pass", async);
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task Encryption_Combinations_RoundTrip(bool async)
        {
            string archivePath = GetTempArchivePath();
            var entries = new[]
            {
                ("zipcrypto.txt", "ZipCrypto Content", (string?)"pass1", (ZipEncryptionMethod?)ZipEncryptionMethod.ZipCrypto),
                ("aes128.txt", "AES128 Content", (string?)"pass2", (ZipEncryptionMethod?)ZipEncryptionMethod.Aes128),
                ("aes256.txt", "AES256 Content", (string?)"pass3", (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                foreach (var (name, content, pwd, _) in entries)
                {
                    var entry = archive.GetEntry(name);
                    Assert.NotNull(entry);
                    await AssertEntryTextEquals(entry, content, pwd, async);
                }
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task Encryption_LargeFile_RoundTrip(bool async)
        {
            string archivePath = GetTempArchivePath();
            string entryName = "large.bin";
            int size = 1024 * 1024; // 1MB
            byte[] content = new byte[size];
            new Random(42).NextBytes(content);
            string password = "password123";
            var encryptionMethod = ZipEncryptionMethod.Aes256;

            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = archive.CreateEntry(entryName, password, encryptionMethod);
                Stream s = entry.Open();
                using (s)
                {
                    if (async)
                        await s.WriteAsync(content, 0, content.Length);
                    else
                        s.Write(content, 0, content.Length);
                }
            }

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);

                Stream s = entry.Open(password);
                using (s)
                using (MemoryStream ms = new MemoryStream())
                {
                    if (async)
                        await s.CopyToAsync(ms);
                    else
                        s.CopyTo(ms);

                    Assert.Equal(content, ms.ToArray());
                }
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public void WrongPassword_Throws_InvalidDataException()
        {
            string archivePath = GetTempArchivePath();
            string password = "correct";
            var entries = new[] { ("test.txt", "content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256) };
            CreateArchiveWithEntries(archivePath, entries, async: false).GetAwaiter().GetResult();

            using (ZipArchive archive = ZipFile.OpenRead(archivePath))
            {
                var entry = archive.GetEntry("test.txt");
                Assert.Throws<InvalidDataException>(() => entry.Open("wrong"));
            }
        }

        [Fact]
        public void MissingPassword_Throws_InvalidDataException()
        {
            string archivePath = GetTempArchivePath();
            string password = "correct";
            var entries = new[] { ("test.txt", "content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.ZipCrypto) };
            CreateArchiveWithEntries(archivePath, entries, async: false).GetAwaiter().GetResult();

            using (ZipArchive archive = ZipFile.OpenRead(archivePath))
            {
                var entry = archive.GetEntry("test.txt");
                Assert.Throws<InvalidDataException>(() => entry.Open());
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        public async Task OpeningPlainEntryWithPassword_Succeeds(bool async)
        {
            string archivePath = GetTempArchivePath();
            var entries = new[] { ("plain.txt", "content", (string?)null, (ZipEncryptionMethod?)null) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry("plain.txt");
                Assert.NotNull(entry);

                // Password is ignored for unencrypted entries
                using Stream s = entry.Open("password");
                using var reader = new StreamReader(s);
                Assert.Equal("content", reader.ReadToEnd());
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task ExtractToFile_Encrypted_Success(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "pass";
            var entries = new[] { ("test.txt", "content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                var entry = archive.GetEntry("test.txt");
                string destFile = GetTestFilePath();

                if (async)
                {
                    await entry.ExtractToFileAsync(destFile, new ZipExtractionOptions { OverwriteFiles = true, Password = password.AsMemory() });
                    Assert.Equal("content", await File.ReadAllTextAsync(destFile));
                }
                else
                {
                    entry.ExtractToFile(destFile, new ZipExtractionOptions { OverwriteFiles = true, Password = password.AsMemory() });
                    Assert.Equal("content", File.ReadAllText(destFile));
                }
            }
        }

        private string GetTempArchivePath() => GetTestFilePath();

        private static void AssertFirstLocalHeaderHasDataDescriptor(MemoryStream memoryStream)
        {
            const int LocalHeaderGeneralPurposeBitFlagsOffset = 6;
            const ushort DataDescriptorBitFlag = 0x0008;

            ushort generalPurposeBitFlags = BinaryPrimitives.ReadUInt16LittleEndian(
                ReadAt(memoryStream, LocalHeaderGeneralPurposeBitFlagsOffset, sizeof(ushort)));
            Assert.True((generalPurposeBitFlags & DataDescriptorBitFlag) != 0);
        }

        private static void AssertFirstLocalHeaderUsesStoredCompression(MemoryStream memoryStream)
        {
            const int CompressionMethodOffset = 8;
            const int FileNameLengthOffset = 26;
            const int ExtraFieldLengthOffset = 28;
            const int LocalHeaderFixedSize = 30;

            ReadOnlySpan<byte> header = ReadAt(memoryStream, 0, LocalHeaderFixedSize);
            ushort fileNameLength = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(FileNameLengthOffset));
            ushort extraFieldLength = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(ExtraFieldLengthOffset));
            ushort compressionMethod = GetActualCompressionMethod(
                BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(CompressionMethodOffset)),
                ReadAt(memoryStream, LocalHeaderFixedSize + fileNameLength, extraFieldLength));

            Assert.Equal((ushort)ZipCompressionMethod.Stored, compressionMethod);
        }

        private static byte[] ReadAt(Stream stream, long offset, int count)
        {
            byte[] buffer = new byte[count];
            stream.Position = offset;
            stream.ReadExactly(buffer);
            return buffer;
        }

        // For WinZip AES entries (method 99) the actual compression method is in the 0x9901 extra field.
        private static ushort GetActualCompressionMethod(ushort headerCompressionMethod, ReadOnlySpan<byte> extraFields)
        {
            const ushort WinZipAesMethod = 99;
            const ushort WinZipAesExtraFieldId = 0x9901;
            const int AesExtraFieldCompressionMethodOffset = 9;

            if (headerCompressionMethod != WinZipAesMethod)
            {
                return headerCompressionMethod;
            }

            while (extraFields.Length >= 4)
            {
                ushort id = BinaryPrimitives.ReadUInt16LittleEndian(extraFields);
                ushort size = BinaryPrimitives.ReadUInt16LittleEndian(extraFields.Slice(2));
                if (id == WinZipAesExtraFieldId)
                {
                    return BinaryPrimitives.ReadUInt16LittleEndian(extraFields.Slice(AesExtraFieldCompressionMethodOffset));
                }
                extraFields = extraFields.Slice(4 + size);
            }

            return ushort.MaxValue;
        }

        // Verifies that the local header, central directory header and (if present) data descriptor
        // of the given entry agree on compression method and compressed size.
        private static void AssertEntryHeadersConsistent(MemoryStream memoryStream, string entryName, long expectedCompressedSize)
        {
            const ushort DataDescriptorBitFlag = 0x0008;
            const uint DataDescriptorSignature = 0x08074B50;
            const uint EndOfCentralDirectorySignature = 0x06054B50;
            const int EndOfCentralDirectorySize = 22;
            const int CentralHeaderFixedSize = 46;
            const int LocalHeaderFixedSize = 30;
            const int DataDescriptorSize = 16;

            // The archives under test have no archive comment, so the EOCD record is at the very end.
            ReadOnlySpan<byte> endOfCentralDirectory = ReadAt(memoryStream, memoryStream.Length - EndOfCentralDirectorySize, EndOfCentralDirectorySize);
            Assert.Equal(EndOfCentralDirectorySignature, BinaryPrimitives.ReadUInt32LittleEndian(endOfCentralDirectory));

            ushort entryCount = BinaryPrimitives.ReadUInt16LittleEndian(endOfCentralDirectory.Slice(10));
            long centralHeaderOffset = BinaryPrimitives.ReadUInt32LittleEndian(endOfCentralDirectory.Slice(16));
            byte[] expectedName = Encoding.UTF8.GetBytes(entryName);

            for (int i = 0; i < entryCount; i++)
            {
                ReadOnlySpan<byte> centralHeader = ReadAt(memoryStream, centralHeaderOffset, CentralHeaderFixedSize);
                ushort centralNameLength = BinaryPrimitives.ReadUInt16LittleEndian(centralHeader.Slice(28));
                ushort centralExtraLength = BinaryPrimitives.ReadUInt16LittleEndian(centralHeader.Slice(30));
                ushort centralCommentLength = BinaryPrimitives.ReadUInt16LittleEndian(centralHeader.Slice(32));

                if (ReadAt(memoryStream, centralHeaderOffset + CentralHeaderFixedSize, centralNameLength).AsSpan().SequenceEqual(expectedName))
                {
                    ushort centralMethod = GetActualCompressionMethod(
                        BinaryPrimitives.ReadUInt16LittleEndian(centralHeader.Slice(10)),
                        ReadAt(memoryStream, centralHeaderOffset + CentralHeaderFixedSize + centralNameLength, centralExtraLength));
                    uint centralCompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(centralHeader.Slice(20));
                    long localHeaderOffset = BinaryPrimitives.ReadUInt32LittleEndian(centralHeader.Slice(42));

                    ReadOnlySpan<byte> localHeader = ReadAt(memoryStream, localHeaderOffset, LocalHeaderFixedSize);
                    ushort localFlags = BinaryPrimitives.ReadUInt16LittleEndian(localHeader.Slice(6));
                    ushort localNameLength = BinaryPrimitives.ReadUInt16LittleEndian(localHeader.Slice(26));
                    ushort localExtraLength = BinaryPrimitives.ReadUInt16LittleEndian(localHeader.Slice(28));
                    ushort localMethod = GetActualCompressionMethod(
                        BinaryPrimitives.ReadUInt16LittleEndian(localHeader.Slice(8)),
                        ReadAt(memoryStream, localHeaderOffset + LocalHeaderFixedSize + localNameLength, localExtraLength));
                    uint localCompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(localHeader.Slice(18));

                    // ZipCrypto entries always use a data descriptor, so the local header sizes are zero
                    // and the actual sizes follow the encrypted data.
                    if ((localFlags & DataDescriptorBitFlag) != 0)
                    {
                        long dataDescriptorOffset = localHeaderOffset + LocalHeaderFixedSize + localNameLength + localExtraLength + centralCompressedSize;
                        ReadOnlySpan<byte> dataDescriptor = ReadAt(memoryStream, dataDescriptorOffset, DataDescriptorSize);
                        if (BinaryPrimitives.ReadUInt32LittleEndian(dataDescriptor) == DataDescriptorSignature)
                        {
                            dataDescriptor = dataDescriptor.Slice(4);
                        }
                        localCompressedSize = BinaryPrimitives.ReadUInt32LittleEndian(dataDescriptor.Slice(4));
                    }

                    Assert.Equal((ushort)ZipCompressionMethod.Stored, centralMethod);
                    Assert.Equal(centralMethod, localMethod);
                    Assert.Equal(expectedCompressedSize, centralCompressedSize);
                    Assert.Equal(centralCompressedSize, localCompressedSize);

                    return;
                }

                centralHeaderOffset += CentralHeaderFixedSize + centralNameLength + centralExtraLength + centralCommentLength;
            }

            Assert.Fail($"Entry '{entryName}' not found in central directory.");
        }

        // An empty encrypted payload still carries the encryption header (ZipCrypto) or salt, password verifier and MAC (AES).
        private static long GetEmptyEncryptedPayloadSize(ZipEncryptionMethod encryptionMethod) => encryptionMethod switch
        {
            ZipEncryptionMethod.ZipCrypto => 12,
            ZipEncryptionMethod.Aes128 => 8 + 2 + 10,
            ZipEncryptionMethod.Aes192 => 12 + 2 + 10,
            ZipEncryptionMethod.Aes256 => 16 + 2 + 10,
            _ => throw new ArgumentOutOfRangeException(nameof(encryptionMethod)),
        };

        private async Task CreateArchiveWithEntries(string archivePath, (string Name, string Content, string? Password, ZipEncryptionMethod? Encryption)[] entries, bool async)
        {
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Create))
            {
                foreach (var (name, content, password, encryption) in entries)
                {
                    ZipArchiveEntry entry;
                    if (password != null && encryption.HasValue)
                    {
                        entry = archive.CreateEntry(name, password, encryption.Value);
                    }
                    else
                    {
                        entry = archive.CreateEntry(name);
                    }
                    Stream s = await OpenEntryStream(async, entry);

                    using (s)
                    using (StreamWriter w = new StreamWriter(s, Encoding.UTF8))
                    {
                        if (async)
                            await w.WriteAsync(content);
                        else
                            w.Write(content);
                    }
                }
            }
        }

        private async Task AssertEntryTextEquals(ZipArchiveEntry entry, string expected, string? password, bool async)
        {
            Stream s;
            if (password != null)
            {
                s = entry.Open(password);
            }
            else
            {
                s = await OpenEntryStream(async, entry);
            }

            using (s)
            using (StreamReader r = new StreamReader(s, Encoding.UTF8))
            {
                string actual;
                if (async)
                    actual = await r.ReadToEndAsync();
                else
                    actual = r.ReadToEnd();

                Assert.Equal(expected, actual);
            }
        }

        #region Update Mode Tests for Encrypted Entries

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_ModifyEncryptedEntry_RoundTrip(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string entryName = "test.txt";
            string originalContent = "Original Content";
            string modifiedContent = "Modified Content After Update";
            string password = "password123";

            // Create archive with encrypted entry
            var entries = new[] { (entryName, originalContent, (string?)password, (ZipEncryptionMethod?)encryptionMethod) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            // Verify original content
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);
                await AssertEntryTextEquals(entry, originalContent, password, async);
            }

            // Open in Update mode and modify the encrypted entry
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);

                // Open with password for editing
                using (Stream stream = entry.Open(password))
                {
                    // Clear existing content and write new content
                    stream.SetLength(0);
                    byte[] newContentBytes = Encoding.UTF8.GetBytes(modifiedContent);
                    if (async)
                        await stream.WriteAsync(newContentBytes, 0, newContentBytes.Length);
                    else
                        stream.Write(newContentBytes, 0, newContentBytes.Length);
                }
            }

            // Verify modified content
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);
                await AssertEntryTextEquals(entry, modifiedContent, password, async);
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_ReadOnlyEncryptedEntry_NoModification(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string entryName = "test.txt";
            string content = "Unmodified Content";
            string password = "password123";

            // Create archive with encrypted entry
            var entries = new[] { (entryName, content, (string?)password, (ZipEncryptionMethod?)encryptionMethod) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            // Open in Update mode, read the entry but don't modify it
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);

                using (Stream stream = entry.Open(password))
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string readContent = async ? await reader.ReadToEndAsync() : reader.ReadToEnd();
                    Assert.Equal(content, readContent);
                }
            }

            // Verify content is still intact after update mode
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);
                await AssertEntryTextEquals(entry, content, password, async);
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_MultipleEncryptedEntries_ModifyOne(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "password123";
            var encryptionMethod = ZipEncryptionMethod.Aes256;

            var entries = new[]
            {
                ("file1.txt", "Content 1", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                ("file2.txt", "Content 2", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                ("file3.txt", "Content 3", (string?)password, (ZipEncryptionMethod?)encryptionMethod)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            // Modify only file2.txt
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                ZipArchiveEntry entry = archive.GetEntry("file2.txt");
                Assert.NotNull(entry);

                using (Stream stream = entry.Open(password))
                {
                    stream.SetLength(0);
                    byte[] newContent = Encoding.UTF8.GetBytes("Modified Content 2");
                    if (async)
                        await stream.WriteAsync(newContent, 0, newContent.Length);
                    else
                        stream.Write(newContent, 0, newContent.Length);
                }
            }

            // Verify: file1 and file3 unchanged, file2 modified
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                await AssertEntryTextEquals(archive.GetEntry("file1.txt"), "Content 1", password, async);
                await AssertEntryTextEquals(archive.GetEntry("file2.txt"), "Modified Content 2", password, async);
                await AssertEntryTextEquals(archive.GetEntry("file3.txt"), "Content 3", password, async);
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_MixedEncryption_ModifyEncrypted(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "password123";

            var entries = new[]
            {
                ("plain.txt", "Plain Content", (string?)null, (ZipEncryptionMethod?)null),
                ("encrypted.txt", "Encrypted Content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            // Modify the encrypted entry
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                ZipArchiveEntry entry = archive.GetEntry("encrypted.txt");
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);

                using (Stream stream = entry.Open(password))
                {
                    stream.SetLength(0);
                    byte[] newContent = Encoding.UTF8.GetBytes("Modified Encrypted Content");
                    if (async)
                        await stream.WriteAsync(newContent, 0, newContent.Length);
                    else
                        stream.Write(newContent, 0, newContent.Length);
                }
            }

            // Verify both entries
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                // Plain entry should be unchanged
                var plainEntry = archive.GetEntry("plain.txt");
                Assert.NotNull(plainEntry);
                Assert.False(plainEntry.IsEncrypted);
                await AssertEntryTextEquals(plainEntry, "Plain Content", null, async);

                // Encrypted entry should be modified
                var encryptedEntry = archive.GetEntry("encrypted.txt");
                Assert.NotNull(encryptedEntry);
                Assert.True(encryptedEntry.IsEncrypted);
                await AssertEntryTextEquals(encryptedEntry, "Modified Encrypted Content", password, async);
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_LargeEncryptedEntry_Modify(bool async)
        {
            string archivePath = GetTempArchivePath();
            string entryName = "large.bin";
            int originalSize = 512 * 1024; // 512KB
            int modifiedSize = 768 * 1024; // 768KB
            byte[] originalContent = new byte[originalSize];
            byte[] modifiedContent = new byte[modifiedSize];
            new Random(42).NextBytes(originalContent);
            new Random(43).NextBytes(modifiedContent);
            string password = "password123";
            var encryptionMethod = ZipEncryptionMethod.Aes256;

            // Create archive with large encrypted entry
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = archive.CreateEntry(entryName, password, encryptionMethod);
                using (Stream s = entry.Open())
                {
                    if (async)
                        await s.WriteAsync(originalContent, 0, originalContent.Length);
                    else
                        s.Write(originalContent, 0, originalContent.Length);
                }
            }

            // Update with different content
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);

                using (Stream stream = entry.Open(password))
                {
                    stream.SetLength(0);
                    if (async)
                        await stream.WriteAsync(modifiedContent, 0, modifiedContent.Length);
                    else
                        stream.Write(modifiedContent, 0, modifiedContent.Length);
                }
            }

            // Verify modified content
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);

                using (Stream s = entry.Open(password))
                using (MemoryStream ms = new MemoryStream())
                {
                    if (async)
                        await s.CopyToAsync(ms);
                    else
                        s.CopyTo(ms);

                    Assert.Equal(modifiedContent, ms.ToArray());
                }
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_EncryptedEntry_EmptyAfterModification(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string entryName = "test.txt";
            string originalContent = "Original Content";
            string password = "password123";

            // Create archive with encrypted entry
            var entries = new[] { (entryName, originalContent, (string?)password, (ZipEncryptionMethod?)encryptionMethod) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            // Open in Update mode and clear the content
            ZipArchive updateArchive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update);
            ZipArchiveEntry updateEntry = updateArchive.GetEntry(entryName);
            Assert.NotNull(updateEntry);

            using (Stream stream = updateEntry.Open(password))
            {
                stream.SetLength(0); // Make it empty
            }

            await DisposeZipArchive(async, updateArchive);

            // Verify entry is now empty
            using (var archiveContents = new MemoryStream(File.ReadAllBytes(archivePath)))
            {
                AssertFirstLocalHeaderUsesStoredCompression(archiveContents);
            }
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);
                Assert.Equal(ZipCompressionMethod.Stored, entry.CompressionMethod);
                await AssertEntryTextEquals(entry, "", password, async);
            }
        }

        [Fact]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public void UpdateMode_EncryptedEntry_WrongPassword_Throws()
        {
            string archivePath = GetTempArchivePath();
            string password = "correct";
            var entries = new[] { ("test.txt", "content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256) };
            CreateArchiveWithEntries(archivePath, entries, async: false).GetAwaiter().GetResult();

            using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
            {
                var entry = archive.GetEntry("test.txt");
                Assert.NotNull(entry);
                Assert.Throws<InvalidDataException>(() => entry.Open("wrong"));
            }
        }

        [Fact]
        public void UpdateMode_EncryptedEntry_NoPassword_Throws()
        {
            string archivePath = GetTempArchivePath();
            string password = "correct";
            var entries = new[] { ("test.txt", "content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.ZipCrypto) };
            CreateArchiveWithEntries(archivePath, entries, async: false).GetAwaiter().GetResult();

            using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Update))
            {
                var entry = archive.GetEntry("test.txt");
                Assert.NotNull(entry);
                // Opening an encrypted entry without password in update mode should throw
                Assert.ThrowsAny<ArgumentException>(() => entry.Open());
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_DeleteEntryAndModifyAnother(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "password123";

            var entries = new[]
            {
                ("keep.txt", "Keep This Content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256),
                ("delete.txt", "Delete This Content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256),
                ("modify.txt", "Original Content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            // Verify initial state
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                Assert.Equal(3, archive.Entries.Count);
            }

            // Delete one entry and modify another
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                // Delete delete.txt
                ZipArchiveEntry deleteEntry = archive.GetEntry("delete.txt");
                Assert.NotNull(deleteEntry);
                deleteEntry.Delete();

                // Modify modify.txt
                ZipArchiveEntry modifyEntry = archive.GetEntry("modify.txt");
                Assert.NotNull(modifyEntry);
                using (Stream stream = modifyEntry.Open(password))
                {
                    stream.SetLength(0);
                    byte[] content = Encoding.UTF8.GetBytes("Modified Content");
                    if (async)
                        await stream.WriteAsync(content, 0, content.Length);
                    else
                        stream.Write(content, 0, content.Length);
                }
            }

            // Verify final state
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                Assert.Equal(2, archive.Entries.Count);

                // Verify deleted entry is gone
                Assert.Null(archive.GetEntry("delete.txt"));

                // Verify kept entry is unchanged
                var keepEntry = archive.GetEntry("keep.txt");
                Assert.NotNull(keepEntry);
                Assert.True(keepEntry.IsEncrypted);
                await AssertEntryTextEquals(keepEntry, "Keep This Content", password, async);

                // Verify modified entry
                var modifyEntry = archive.GetEntry("modify.txt");
                Assert.NotNull(modifyEntry);
                Assert.True(modifyEntry.IsEncrypted);
                await AssertEntryTextEquals(modifyEntry, "Modified Content", password, async);
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_DeleteEncryptedAndModifyPlain(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "password123";

            var entries = new[]
            {
                ("plain.txt", "Plain Content", (string?)null, (ZipEncryptionMethod?)null),
                ("encrypted.txt", "Encrypted Content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            // Delete encrypted entry and modify plain entry
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                // Delete encrypted entry
                ZipArchiveEntry encryptedEntry = archive.GetEntry("encrypted.txt");
                Assert.NotNull(encryptedEntry);
                encryptedEntry.Delete();

                // Modify plain entry
                ZipArchiveEntry plainEntry = archive.GetEntry("plain.txt");
                Assert.NotNull(plainEntry);
                using (Stream stream = await OpenEntryStream(async, plainEntry))
                {
                    stream.SetLength(0);
                    byte[] content = Encoding.UTF8.GetBytes("Modified Plain Content");
                    if (async)
                        await stream.WriteAsync(content, 0, content.Length);
                    else
                        stream.Write(content, 0, content.Length);
                }
            }

            // Verify
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                Assert.Single(archive.Entries);
                Assert.Null(archive.GetEntry("encrypted.txt"));

                var plainEntry = archive.GetEntry("plain.txt");
                Assert.NotNull(plainEntry);
                Assert.False(plainEntry.IsEncrypted);
                await AssertEntryTextEquals(plainEntry, "Modified Plain Content", null, async);
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_DeletePlainAndModifyEncrypted(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "password123";

            var entries = new[]
            {
                ("plain.txt", "Plain Content", (string?)null, (ZipEncryptionMethod?)null),
                ("encrypted.txt", "Encrypted Content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            // Delete plain entry and modify encrypted entry
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                // Delete plain entry
                ZipArchiveEntry plainEntry = archive.GetEntry("plain.txt");
                Assert.NotNull(plainEntry);
                plainEntry.Delete();

                // Modify encrypted entry
                ZipArchiveEntry encryptedEntry = archive.GetEntry("encrypted.txt");
                Assert.NotNull(encryptedEntry);
                using (Stream stream = encryptedEntry.Open(password))
                {
                    stream.SetLength(0);
                    byte[] content = Encoding.UTF8.GetBytes("Modified Encrypted Content");
                    if (async)
                        await stream.WriteAsync(content, 0, content.Length);
                    else
                        stream.Write(content, 0, content.Length);
                }
            }

            // Verify
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                Assert.Single(archive.Entries);
                Assert.Null(archive.GetEntry("plain.txt"));

                var encryptedEntry = archive.GetEntry("encrypted.txt");
                Assert.NotNull(encryptedEntry);
                Assert.True(encryptedEntry.IsEncrypted);
                await AssertEntryTextEquals(encryptedEntry, "Modified Encrypted Content", password, async);
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_DeleteMultipleEntriesAndModifyRemaining(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "password123";

            var entries = new[]
            {
                ("keep1.txt", "Keep 1", (string?)null, (ZipEncryptionMethod?)null),
                ("delete1.txt", "Delete 1", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256),
                ("keep2.txt", "Keep 2", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.ZipCrypto),
                ("delete2.txt", "Delete 2", (string?)null, (ZipEncryptionMethod?)null),
                ("modify.txt", "Original", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes128)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            // Delete some entries and modify one
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                archive.GetEntry("delete1.txt")?.Delete();
                archive.GetEntry("delete2.txt")?.Delete();

                ZipArchiveEntry modifyEntry = archive.GetEntry("modify.txt");
                Assert.NotNull(modifyEntry);
                using (Stream stream = modifyEntry.Open(password))
                {
                    stream.SetLength(0);
                    byte[] content = Encoding.UTF8.GetBytes("Modified");
                    if (async)
                        await stream.WriteAsync(content, 0, content.Length);
                    else
                        stream.Write(content, 0, content.Length);
                }
            }

            // Verify
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                Assert.Equal(3, archive.Entries.Count);

                Assert.Null(archive.GetEntry("delete1.txt"));
                Assert.Null(archive.GetEntry("delete2.txt"));

                await AssertEntryTextEquals(archive.GetEntry("keep1.txt"), "Keep 1", null, async);
                await AssertEntryTextEquals(archive.GetEntry("keep2.txt"), "Keep 2", password, async);
                await AssertEntryTextEquals(archive.GetEntry("modify.txt"), "Modified", password, async);
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task UpdateMode_AllEncryptionTypes_EditAllEntries(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "password123";

            // Create archive with multiple entries using the same encryption method
            var entries = new[]
            {
                ("entry1.txt", "Content 1", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                ("entry2.txt", "Content 2", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                ("entry3.txt", "Content 3", (string?)password, (ZipEncryptionMethod?)encryptionMethod)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            // Edit all entries
            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                for (int i = 1; i <= 3; i++)
                {
                    ZipArchiveEntry entry = archive.GetEntry($"entry{i}.txt");
                    Assert.NotNull(entry);
                    Assert.True(entry.IsEncrypted);

                    using (Stream stream = entry.Open(password))
                    {
                        stream.SetLength(0);
                        byte[] content = Encoding.UTF8.GetBytes($"Modified Content {i}");
                        if (async)
                            await stream.WriteAsync(content, 0, content.Length);
                        else
                            stream.Write(content, 0, content.Length);
                    }
                }
            }

            // Verify all modifications
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                for (int i = 1; i <= 3; i++)
                {
                    ZipArchiveEntry entry = archive.GetEntry($"entry{i}.txt");
                    Assert.NotNull(entry);
                    Assert.True(entry.IsEncrypted);
                    await AssertEntryTextEquals(entry, $"Modified Content {i}", password, async);
                }
            }
        }

        #endregion

        #region CompressionMethod Property Tests for Encrypted Entries

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task CompressionMethod_AesEncryptedEntries_ReturnsActualCompressionMethod(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "password123";

            // Create archive with entries using different AES strengths
            var entries = new[]
            {
                ("aes128.txt", "AES-128 content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes128),
                ("aes192.txt", "AES-192 content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes192),
                ("aes256.txt", "AES-256 content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256),
                ("zipcrypto.txt", "ZipCrypto content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.ZipCrypto),
                ("plain.txt", "Plain content", (string?)null, (ZipEncryptionMethod?)null)
            };

            await CreateArchiveWithEntries(archivePath, entries, async);

            // Verify CompressionMethod without opening entry streams
            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                // AES entries should report the actual compression method from the AES extra field (Deflate)
                Assert.Equal(ZipCompressionMethod.Deflate, archive.GetEntry("aes128.txt")!.CompressionMethod);
                Assert.Equal(ZipCompressionMethod.Deflate, archive.GetEntry("aes192.txt")!.CompressionMethod);
                Assert.Equal(ZipCompressionMethod.Deflate, archive.GetEntry("aes256.txt")!.CompressionMethod);

                // ZipCrypto uses actual compression method (Deflate)
                Assert.Equal(ZipCompressionMethod.Deflate, archive.GetEntry("zipcrypto.txt")!.CompressionMethod);

                // Plain entry uses actual compression method (Deflate)
                Assert.Equal(ZipCompressionMethod.Deflate, archive.GetEntry("plain.txt")!.CompressionMethod);
            }
        }

        #endregion

        #region Zip64 Tests for Encrypted Entries

        [Theory]
        [OuterLoop("Takes a long time to run locally")]
        [SkipOnCI("Takes significant time and disk space to create 4GB+ files")]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        public async Task Encryption_TrueZip64_LargeEntry_RoundTrip(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();

            try
            {
                // Skip if insufficient disk space
                long requiredSpace = 5L * 1024 * 1024 * 1024; // 5GB
                string? root = Path.GetPathRoot(Path.GetFullPath(archivePath));
                if (root is null)
                    return;

                DriveInfo drive = new DriveInfo(root);
                if (drive.AvailableFreeSpace < requiredSpace * 2)
                    return;

                string entryName = "zip64_large.bin";
                long size = (long)uint.MaxValue + (1024 * 1024); // Just over 4GB
                string password = "Zip64Password!";
                int bufferSize = 64 * 1024 * 1024; // 64MB buffer

                byte[] buffer = new byte[bufferSize];
                new Random(42).NextBytes(buffer);

                // Create archive
                using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Create))
                {
                    ZipArchiveEntry entry = archive.CreateEntry(entryName, CompressionLevel.NoCompression, password, encryptionMethod);
                    using (Stream s = entry.Open())
                    {
                        long written = 0;
                        while (written < size)
                        {
                            int toWrite = (int)Math.Min(buffer.Length, size - written);
                            if (async)
                                await s.WriteAsync(buffer.AsMemory(0, toWrite));
                            else
                                s.Write(buffer, 0, toWrite);
                            written += toWrite;
                        }
                    }
                }

                // Verify
                using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
                {
                    ZipArchiveEntry entry = archive.GetEntry(entryName);
                    Assert.NotNull(entry);
                    Assert.True(entry.IsEncrypted);
                    Assert.Equal(size, entry.Length);

                    // Only verify first and last chunks to reduce test time
                    using (Stream s = entry.Open(password))
                    {
                        byte[] readBuffer = new byte[bufferSize];

                        // Verify first chunk
                        int firstRead = async
                            ? await s.ReadAsync(readBuffer)
                            : s.Read(readBuffer);
                        Assert.Equal(bufferSize, firstRead);
                        Assert.True(readBuffer.AsSpan().SequenceEqual(buffer.AsSpan()));

                        // Skip to near the end (seek not supported, so we read through)
                        long toSkip = size - (2L * bufferSize);
                        while (toSkip > 0)
                        {
                            int skipRead = async
                                ? await s.ReadAsync(readBuffer.AsMemory(0, (int)Math.Min(bufferSize, toSkip)))
                                : s.Read(readBuffer, 0, (int)Math.Min(bufferSize, toSkip));
                            if (skipRead == 0) break;
                            toSkip -= skipRead;
                        }

                        // Verify we can still read (stream integrity)
                        int lastRead = async
                            ? await s.ReadAsync(readBuffer)
                            : s.Read(readBuffer);
                        Assert.True(lastRead > 0);
                    }
                }
            }
            finally
            {
                if (File.Exists(archivePath))
                    File.Delete(archivePath);
            }
        }

        [Theory]
        [OuterLoop("Takes a long time to run locally")]
        [SkipOnCI("Takes significant time and disk space to create 4GB+ files")]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        public async Task Encryption_TrueZip64_LargeEntry_UpdateMode_Throws(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();

            try
            {
                long requiredSpace = 5L * 1024 * 1024 * 1024;
                string? root = Path.GetPathRoot(Path.GetFullPath(archivePath));
                if (root is null)
                    return;

                DriveInfo drive = new DriveInfo(root);
                if (drive.AvailableFreeSpace < requiredSpace * 2)
                    return;

                string entryName = "zip64_large.bin";
                long size = (long)uint.MaxValue + (1024 * 1024);
                string password = "Zip64Password!";
                int bufferSize = 64 * 1024 * 1024;

                byte[] buffer = new byte[bufferSize];
                new Random(42).NextBytes(buffer);

                using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Create))
                {
                    ZipArchiveEntry entry = archive.CreateEntry(entryName, CompressionLevel.NoCompression, password, encryptionMethod);
                    using (Stream s = entry.Open())
                    {
                        long written = 0;
                        while (written < size)
                        {
                            int toWrite = (int)Math.Min(buffer.Length, size - written);
                            if (async)
                                await s.WriteAsync(buffer.AsMemory(0, toWrite));
                            else
                                s.Write(buffer, 0, toWrite);
                            written += toWrite;
                        }
                    }
                }

                using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
                {
                    ZipArchiveEntry entry = archive.GetEntry(entryName);
                    Assert.NotNull(entry);
                    Assert.True(entry.IsEncrypted);
                    Assert.Throws<InvalidDataException>(() => entry.Open(password));
                }
            }
            finally
            {
                if (File.Exists(archivePath))
                    File.Delete(archivePath);
            }
        }

        #endregion

        #region ExtractToFile Tests for Encrypted Entries

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task ExtractToFile_EncryptedEntry_Success(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "TestPassword123";
            string content = "Encrypted content for ExtractToFile test";
            var entries = new[] { ("encrypted.txt", content, (string?)password, (ZipEncryptionMethod?)encryptionMethod) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry("encrypted.txt");
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);

                string destFile = GetTestFilePath();

                if (async)
                {
                    await entry.ExtractToFileAsync(destFile, new ZipExtractionOptions { OverwriteFiles = false, Password = password.AsMemory() });
                    Assert.Equal(content, await File.ReadAllTextAsync(destFile));
                }
                else
                {
                    entry.ExtractToFile(destFile, new ZipExtractionOptions { OverwriteFiles = false, Password = password.AsMemory() });
                    Assert.Equal(content, File.ReadAllText(destFile));
                }
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task ExtractToFile_EncryptedEntry_Overwrite_Success(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "TestPassword123";
            string content = "Updated encrypted content";
            var entries = new[] { ("encrypted.txt", content, (string?)password, (ZipEncryptionMethod?)encryptionMethod) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            string destFile = GetTestFilePath();
            // Create an existing file to be overwritten
            File.WriteAllText(destFile, "Original content to be overwritten");

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry("encrypted.txt");
                Assert.NotNull(entry);

                if (async)
                {
                    await entry.ExtractToFileAsync(destFile, new ZipExtractionOptions { OverwriteFiles = true, Password = password.AsMemory() });
                    Assert.Equal(content, await File.ReadAllTextAsync(destFile));
                }
                else
                {
                    entry.ExtractToFile(destFile, new ZipExtractionOptions { OverwriteFiles = true, Password = password.AsMemory() });
                    Assert.Equal(content, File.ReadAllText(destFile));
                }
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task ExtractToFile_EncryptedEntry_WrongPassword_Throws(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "CorrectPassword";
            var entries = new[] { ("encrypted.txt", "content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry("encrypted.txt");
                Assert.NotNull(entry);
                string destFile = GetTestFilePath();

                if (async)
                {
                    await Assert.ThrowsAsync<InvalidDataException>(() => entry.ExtractToFileAsync(destFile, new ZipExtractionOptions { OverwriteFiles = false, Password = "WrongPassword".AsMemory() }));
                }
                else
                {
                    Assert.Throws<InvalidDataException>(() => entry.ExtractToFile(destFile, new ZipExtractionOptions { OverwriteFiles = false, Password = "WrongPassword".AsMemory() }));
                }
            }
        }

        #endregion

        #region ExtractToDirectory Tests for Encrypted Entries

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task ExtractToDirectory_MultipleEncryptedEntries_SamePassword_Success(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "SharedPassword";
            var entries = new[]
            {
                ("file1.txt", "Content 1", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                ("file2.txt", "Content 2", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                ("subfolder/file3.txt", "Content 3", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                ("subfolder/nested/file4.txt", "Content 4", (string?)password, (ZipEncryptionMethod?)encryptionMethod)
            };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using TempDirectory tempDir = new TempDirectory(GetTestFilePath());

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                if (async)
                {
                    await archive.ExtractToDirectoryAsync(tempDir.Path, new ZipExtractionOptions { OverwriteFiles = false, Password = password.AsMemory() });
                }
                else
                {
                    archive.ExtractToDirectory(tempDir.Path, new ZipExtractionOptions { OverwriteFiles = false, Password = password.AsMemory() });
                }
            }

            // Verify all files were extracted correctly
            foreach (var (name, content, _, _) in entries)
            {
                string extractedPath = Path.Combine(tempDir.Path, name.Replace('/', Path.DirectorySeparatorChar));
                Assert.True(File.Exists(extractedPath), $"File {name} should exist");
                Assert.Equal(content, File.ReadAllText(extractedPath));
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task ExtractToDirectory_MultipleEntries_DifferentPasswords_Throws(bool async)
        {
            string archivePath = GetTempArchivePath();
            // Create entries with different passwords
            var entries = new[]
            {
                ("file1.txt", "Content 1", (string?)"Password1", (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256),
                ("file2.txt", "Content 2", (string?)"Password2", (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256),
                ("file3.txt", "Content 3", (string?)"Password3", (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256)
            };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using TempDirectory tempDir = new TempDirectory(GetTestFilePath());

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                // Using Password1 should fail for file2 and file3
                if (async)
                {
                    await Assert.ThrowsAsync<InvalidDataException>(() =>
                        archive.ExtractToDirectoryAsync(tempDir.Path, new ZipExtractionOptions { OverwriteFiles = false, Password = "Password1".AsMemory() }));
                }
                else
                {
                    Assert.Throws<InvalidDataException>(() =>
                        archive.ExtractToDirectory(tempDir.Path, new ZipExtractionOptions { OverwriteFiles = false, Password = "Password1".AsMemory() }));
                }
            }
        }

        [Theory]
        [MemberData(nameof(EncryptionMethodAndBoolTestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task ExtractToDirectory_EncryptedWithOverwrite_Success(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "TestPassword";
            var entries = new[]
            {
                ("file1.txt", "New Content 1", (string?)password, (ZipEncryptionMethod?)encryptionMethod),
                ("file2.txt", "New Content 2", (string?)password, (ZipEncryptionMethod?)encryptionMethod)
            };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using TempDirectory tempDir = new TempDirectory(GetTestFilePath());

            // Create existing files to be overwritten
            File.WriteAllText(Path.Combine(tempDir.Path, "file1.txt"), "Old Content 1");
            File.WriteAllText(Path.Combine(tempDir.Path, "file2.txt"), "Old Content 2");

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                if (async)
                {
                    await archive.ExtractToDirectoryAsync(tempDir.Path, new ZipExtractionOptions { OverwriteFiles = true, Password = password.AsMemory() });
                }
                else
                {
                    archive.ExtractToDirectory(tempDir.Path, new ZipExtractionOptions { OverwriteFiles = true, Password = password.AsMemory() });
                }
            }

            // Verify files were overwritten with new content
            Assert.Equal("New Content 1", File.ReadAllText(Path.Combine(tempDir.Path, "file1.txt")));
            Assert.Equal("New Content 2", File.ReadAllText(Path.Combine(tempDir.Path, "file2.txt")));
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task ExtractToDirectory_EncryptedWithoutOverwrite_ExistingFile_Throws(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "TestPassword";
            var entries = new[]
            {
                ("file1.txt", "New Content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256)
            };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using TempDirectory tempDir = new TempDirectory(GetTestFilePath());

            // Create existing file that should not be overwritten
            File.WriteAllText(Path.Combine(tempDir.Path, "file1.txt"), "Existing Content");

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                if (async)
                {
                    await Assert.ThrowsAsync<IOException>(() =>
                        archive.ExtractToDirectoryAsync(tempDir.Path, new ZipExtractionOptions { OverwriteFiles = false, Password = password.AsMemory() }));
                }
                else
                {
                    Assert.Throws<IOException>(() =>
                        archive.ExtractToDirectory(tempDir.Path, new ZipExtractionOptions { OverwriteFiles = false, Password = password.AsMemory() }));
                }
            }

            // Verify existing file was not modified
            Assert.Equal("Existing Content", File.ReadAllText(Path.Combine(tempDir.Path, "file1.txt")));
        }

        #endregion

        #region Open(FileAccess, ...) Tests

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        public async Task Open_FileAccess_ReadMode_WriteAccess_Throws(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "secret";
            var entries = new[] { ("test.txt", "content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.ZipCrypto) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry("test.txt");
                Assert.NotNull(entry);


                if (async)
                {
                    await Assert.ThrowsAsync<InvalidOperationException>(
                        () => entry.OpenAsync(FileAccess.Write, password));

                    await Assert.ThrowsAsync<InvalidOperationException>(
                        () => entry.OpenAsync(FileAccess.ReadWrite, password));
                }

                else
                {
                    Assert.Throws<InvalidOperationException>(() => entry.Open(FileAccess.Write, password));
                    Assert.Throws<InvalidOperationException>(() => entry.Open(FileAccess.ReadWrite, password));
                }
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task Open_FileAccess_CreateMode_InvalidAccess_Throws(bool async)
        {
            string archivePath = GetTempArchivePath();

            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = archive.CreateEntry("test.txt");

                if (async)
                {
                    // Read access in create mode throws
                    await Assert.ThrowsAsync<InvalidOperationException>(() => entry.OpenAsync(FileAccess.Read, "password"));
                    // Encryption without password throws
                    Assert.Throws<ArgumentException>(() => archive.CreateEntry("test_null.txt", (string)null!, ZipEncryptionMethod.Aes256));
                    Assert.Throws<ArgumentException>(() => archive.CreateEntry("test_empty.txt", "", ZipEncryptionMethod.Aes256));
                }
                else
                {
                    Assert.Throws<InvalidOperationException>(() => entry.Open(FileAccess.Read, "password"));
                    Assert.Throws<ArgumentException>(() => archive.CreateEntry("test_null.txt", (string)null!, ZipEncryptionMethod.Aes256));
                    Assert.Throws<ArgumentException>(() => archive.CreateEntry("test_empty.txt", "", ZipEncryptionMethod.Aes256));
                }
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task Open_FileAccess_UpdateMode_EncryptedEntry_NoPassword_Throws(bool async)
        {
            string archivePath = GetTempArchivePath();
            string password = "secret";
            var entries = new[] { ("test.txt", "content", (string?)password, (ZipEncryptionMethod?)ZipEncryptionMethod.Aes256) };
            await CreateArchiveWithEntries(archivePath, entries, async);

            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Update))
            {
                ZipArchiveEntry entry = archive.GetEntry("test.txt");
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);

                if (async)
                {
                    await Assert.ThrowsAsync<ArgumentException>(() => entry.OpenAsync(FileAccess.Read, null!));
                    await Assert.ThrowsAsync<ArgumentException>(() => entry.OpenAsync(FileAccess.Read, ""));
                    await Assert.ThrowsAsync<ArgumentException>(() => entry.OpenAsync(FileAccess.ReadWrite, null!));
                    await Assert.ThrowsAsync<ArgumentException>(() => entry.OpenAsync(FileAccess.ReadWrite, ""));
                }
                else
                {
                    Assert.ThrowsAny<ArgumentException>(() => entry.Open(FileAccess.Read, null!));
                    Assert.ThrowsAny<ArgumentException>(() => entry.Open(FileAccess.Read, ""));
                    Assert.ThrowsAny<ArgumentException>(() => entry.Open(FileAccess.ReadWrite, null!));
                    Assert.ThrowsAny<ArgumentException>(() => entry.Open(FileAccess.ReadWrite, ""));
                }
            }
        }

        #endregion

        #region CreateEntryFromFile Overload Tests

        public static IEnumerable<object[]> CreateEntryFromFile_Encrypted_TestData()
        {
            foreach (var row in EncryptionMethodAndBoolTestData())
            {
                var method = (ZipEncryptionMethod)row[0];
                var async = (bool)row[1];

                yield return new object[] { method, false, async }; // no compression overload
                yield return new object[] { method, true, async };  // compression overload
            }
        }

        [Theory]
        [MemberData(nameof(CreateEntryFromFile_Encrypted_TestData))]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public async Task CreateEntryFromFile_Encrypted_RoundTrip(ZipEncryptionMethod encryptionMethod, bool useCompression, bool async)
        {
            string archivePath = GetTempArchivePath();
            string sourcePath = GetTestFilePath();
            string entryName = useCompression ? "fromfile-compressed.txt" : "fromfile.txt";
            string password = "password123";
            string content = useCompression ? "Secret content with compression from file" : "Secret content from file";

            if (async)
                await File.WriteAllTextAsync(sourcePath, content, Encoding.UTF8);
            else
                File.WriteAllText(sourcePath, content, Encoding.UTF8);

            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Create))
            {
                if (async)
                {
                    if (useCompression)
                        await archive.CreateEntryFromFileAsync(sourcePath, entryName, CompressionLevel.Optimal, password.AsMemory(), encryptionMethod);
                    else
                        await archive.CreateEntryFromFileAsync(sourcePath, entryName, password.AsMemory(), encryptionMethod);
                }
                else
                {
                    if (useCompression)
                        archive.CreateEntryFromFile(sourcePath, entryName, CompressionLevel.Optimal, password, encryptionMethod);
                    else
                        archive.CreateEntryFromFile(sourcePath, entryName, password, encryptionMethod);
                }
            }

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);

                await AssertEntryTextEquals(entry, content, password, async);
            }
        }

        #endregion

        #region Browser Platform Tests

        public static IEnumerable<object[]> AesEncryptionMethodAndBoolTestData()
        {
            foreach (var method in new[]
            {
                ZipEncryptionMethod.Aes128,
                ZipEncryptionMethod.Aes192,
                ZipEncryptionMethod.Aes256
            })
            {
                yield return new object[] { method, false };
                yield return new object[] { method, true };
            }
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [PlatformSpecific(TestPlatforms.Browser)]
        public async Task Browser_ZipCrypto_Encryption_Works(bool async)
        {
            string archivePath = GetTempArchivePath();
            string entryName = "test.txt";
            string content = "ZipCrypto Content on Browser";
            string password = "password123";

            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = archive.CreateEntry(entryName, password, ZipEncryptionMethod.ZipCrypto);
                using (Stream s = entry.Open())
                using (StreamWriter w = new StreamWriter(s, Encoding.UTF8))
                {
                    if (async)
                        await w.WriteAsync(content);
                    else
                        w.Write(content);
                }
            }

            using (ZipArchive archive = await CallZipFileOpenRead(async, archivePath))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName);
                Assert.NotNull(entry);
                Assert.True(entry.IsEncrypted);
                await AssertEntryTextEquals(entry, content, password, async);
            }
        }

        [Theory]
        [MemberData(nameof(AesEncryptionMethodAndBoolTestData))]
        [PlatformSpecific(TestPlatforms.Browser)]
        public async Task Browser_AesEncryption_Throws_PlatformNotSupportedException(ZipEncryptionMethod encryptionMethod, bool async)
        {
            string archivePath = GetTempArchivePath();
            string entryName = "test.txt";
            string password = "password123";

            using (ZipArchive archive = await CallZipFileOpen(async, archivePath, ZipArchiveMode.Create))
            {
                Assert.Throws<PlatformNotSupportedException>(() => archive.CreateEntry(entryName, password, encryptionMethod));
            }
        }

        #endregion

        [Theory]
        [InlineData(ZipEncryptionMethod.None)]
        [InlineData(ZipEncryptionMethod.ZipCrypto)]
        [InlineData(ZipEncryptionMethod.Aes128)]
        [InlineData(ZipEncryptionMethod.Aes192)]
        [InlineData(ZipEncryptionMethod.Aes256)]
        [SkipOnPlatform(TestPlatforms.Browser, "WinZip AES encryption is not supported on Browser")]
        public void EncryptionMethod_Property_ReflectsEntryEncryption(ZipEncryptionMethod expectedMethod)
        {
            string archivePath = GetTempArchivePath();
            string entryName = "test.txt";
            string content = "Hello";
            string password = "password123";

            using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = expectedMethod != ZipEncryptionMethod.None
                    ? archive.CreateEntry(entryName, password, expectedMethod)
                    : archive.CreateEntry(entryName);

                using (StreamWriter writer = new StreamWriter(entry.Open()))
                {
                    writer.Write(content);
                }
            }

            using (ZipArchive archive = ZipFile.Open(archivePath, ZipArchiveMode.Read))
            {
                ZipArchiveEntry entry = archive.GetEntry(entryName)!;
                Assert.Equal(expectedMethod, entry.EncryptionMethod);
                Assert.Equal(expectedMethod != ZipEncryptionMethod.None, entry.IsEncrypted);
            }
        }

    }
}
