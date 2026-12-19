// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Xunit;

namespace System.IO.Compression.Tests
{
    public partial class ZipFile_Unix : ZipFileTestBase
    {
        private const byte WindowsMadeByPlatform = 0;
        private const byte UnixMadeByPlatform = 3;

        [Fact]
        public void UnixCreateSetsPermissionsInExternalAttributes()
        {
            // '7600' tests that S_ISUID, S_ISGID, and S_ISVTX bits get preserved in ExternalAttributes
            string[] testPermissions = new[] { "777", "755", "644", "600", "7600" };

            using (var tempFolder = new TempDirectory(Path.Combine(GetTestFilePath(), "testFolder")))
            {
                string[] expectedPermissions = CreateFiles(tempFolder.Path, testPermissions);

                string archivePath = GetTestFilePath();
                ZipFile.CreateFromDirectory(tempFolder.Path, archivePath);

                using (ZipArchive archive = ZipFile.OpenRead(archivePath))
                {
                    Assert.Equal(expectedPermissions.Length, archive.Entries.Count);

                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        Assert.EndsWith(".txt", entry.Name, StringComparison.Ordinal);
                        EnsureExternalAttributes(entry.Name.Substring(0, entry.Name.Length - 4), entry);
                    }

                    void EnsureExternalAttributes(string permissions, ZipArchiveEntry entry)
                    {
                        Assert.Equal(Convert.ToInt32(permissions, 8), (entry.ExternalAttributes >> 16) & 0xFFF);
                    }
                }

                // test that round tripping the archive has the same file permissions
                using (var extractFolder = new TempDirectory(Path.Combine(GetTestFilePath(), "extract")))
                {
                    ZipFile.ExtractToDirectory(archivePath, extractFolder.Path);

                    foreach (string permission in expectedPermissions)
                    {
                        string filename = Path.Combine(extractFolder.Path, permission + ".txt");
                        Assert.True(File.Exists(filename));

                        EnsureFilePermissions(filename, permission);
                    }
                }
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void UnixCreateSetsPermissionsInExternalAttributesUMaskZero()
        {
            RemoteExecutor.Invoke(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    umask(0);
                }
                new ZipFile_Unix().UnixCreateSetsPermissionsInExternalAttributes();
            }).Dispose();
        }

        [Fact]
        public void UnixExtractSetsFilePermissionsFromExternalAttributes()
        {
            // '7600' tests that S_ISUID, S_ISGID, and S_ISVTX bits don't get extracted to file permissions
            string[] testPermissions = new[] { "777", "755", "644", "754", "7600" };

            string archivePath = GetTestFilePath();
            using (FileStream fileStream = new FileStream(archivePath, FileMode.CreateNew))
            using (ZipArchive archive = new ZipArchive(fileStream, ZipArchiveMode.Create))
            {
                foreach (string permission in testPermissions)
                {
                    ZipArchiveEntry entry = archive.CreateEntry(permission + ".txt");
                    entry.ExternalAttributes = Convert.ToInt32(permission, 8) << 16;
                    using Stream stream = entry.Open();
                    stream.Write("contents"u8);
                    stream.Flush();
                }
            }

            using (var tempFolder = new TempDirectory(GetTestFilePath()))
            {
                foreach (bool overwrite in _bools)
                {
                    ZipFile.ExtractToDirectory(archivePath, tempFolder.Path, overwriteFiles: overwrite);

                    foreach (string permission in testPermissions)
                    {
                        string filename = Path.Combine(tempFolder.Path, permission + ".txt");
                        Assert.True(File.Exists(filename));

                        EnsureFilePermissions(filename, permission);
                    }
                }
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void UnixExtractSetsFilePermissionsFromExternalAttributesUMaskZero()
        {
            RemoteExecutor.Invoke(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    umask(0);
                }
                new ZipFile_Unix().UnixExtractSetsFilePermissionsFromExternalAttributes();
            }).Dispose();
        }

        [Fact]
        public void UnixExtractIgnoresUnixPermissionBitsForWindowsMadeEntries()
        {
            const string permissions = "777";

            string archivePath = GetTestFilePath();
            using (FileStream fileStream = new FileStream(archivePath, FileMode.CreateNew))
            using (ZipArchive archive = new ZipArchive(fileStream, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = archive.CreateEntry("file.txt", CompressionLevel.NoCompression);
                entry.ExternalAttributes = Convert.ToInt32(permissions, 8) << 16;
                using Stream stream = entry.Open();
                stream.Write("contents"u8);
            }

            SetFirstEntryVersionMadeByPlatform(archivePath, WindowsMadeByPlatform);

            string expectedPermissions = GetExpectedPermissions(expectedPermissions: null);

            using var tempFolder = new TempDirectory(GetTestFilePath());
            ZipFile.ExtractToDirectory(archivePath, tempFolder.Path);

            string filename = Path.Combine(tempFolder.Path, "file.txt");
            Assert.True(File.Exists(filename));

            Interop.Sys.FileStatus status;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, Interop.Sys.Stat(filename, out status));
            }
            Assert.Equal(Convert.ToInt32(expectedPermissions, 8), status.Mode & 0xFFF);
        }

        [Fact]
        public void UnixExtractAppliesUnixPermissionBitsForUnixMadeEntries()
        {
            const string permissions = "777";

            string archivePath = GetTestFilePath();
            using (FileStream fileStream = new FileStream(archivePath, FileMode.CreateNew))
            using (ZipArchive archive = new ZipArchive(fileStream, ZipArchiveMode.Create))
            {
                ZipArchiveEntry entry = archive.CreateEntry("file.txt", CompressionLevel.NoCompression);
                entry.ExternalAttributes = Convert.ToInt32(permissions, 8) << 16;
                using Stream stream = entry.Open();
                stream.Write("contents"u8);
            }

            SetFirstEntryVersionMadeByPlatform(archivePath, UnixMadeByPlatform);

            using var tempFolder = new TempDirectory(GetTestFilePath());
            ZipFile.ExtractToDirectory(archivePath, tempFolder.Path);

            string filename = Path.Combine(tempFolder.Path, "file.txt");
            Assert.True(File.Exists(filename));

            EnsureFilePermissions(filename, permissions);
        }

        private static string[] CreateFiles(string folderPath, string[] testPermissions)
        {
            string[] expectedPermissions = new string[testPermissions.Length];

            for (int i = 0; i < testPermissions.Length; i++)
            {
                string permissions =  testPermissions[i];
                string filename = Path.Combine(folderPath, $"{permissions}.txt");
                File.WriteAllText(filename, "contents");

                File.SetUnixFileMode(filename, (UnixFileMode)Convert.ToInt32(permissions, 8));

                // In some environments, the file mode may be modified by the OS.
                // See the Rationale section of https://linux.die.net/man/3/chmod.

                // To workaround this, read the file mode back, and if it has changed, update the file name
                // since the name is used to compare the file mode.
                Interop.Sys.FileStatus status;
                // SAFETY: To be audited
                unsafe
                {
                    Assert.Equal(0, Interop.Sys.Stat(filename, out status));
                }
                string updatedPermissions = Convert.ToString(status.Mode & 0xFFF, 8);
                if (updatedPermissions != permissions)
                {
                    string newFileName = Path.Combine(folderPath, $"{updatedPermissions}.txt");
                    File.Move(filename, newFileName);

                    permissions = updatedPermissions;
                }

                expectedPermissions[i] = permissions;
            }

            return expectedPermissions;
        }

        private static void EnsureFilePermissions(string filename, string permissions)
        {
            permissions = GetExpectedPermissions(permissions);

            Interop.Sys.FileStatus status;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, Interop.Sys.Stat(filename, out status));
            }

            // note that we don't extract S_ISUID, S_ISGID, and S_ISVTX bits,
            // so only use the last 3 numbers of permissions to verify the file permissions
            permissions = permissions.Length > 3 ? permissions.Substring(permissions.Length - 3) : permissions;
            Assert.Equal(Convert.ToInt32(permissions, 8), status.Mode & 0xFFF);
        }

        public static IEnumerable<object[]> Get_UnixExtractFilePermissionsCompat_Data()
        {
            foreach (bool async in _bools)
            foreach (bool overwrite in _bools)
            {
                yield return new object[] { "sharpziplib.zip", null, async, overwrite }; // ExternalAttributes are not set in this .zip, use the system default
                yield return new object[] { "Linux_RW_RW_R__.zip", "664", async, overwrite };
                yield return new object[] { "Linux_RWXRW_R__.zip", "764", async, overwrite };
                yield return new object[] { "OSX_RWXRW_R__.zip", "764", async, overwrite };
            }
        }

        [Theory]
        [MemberData(nameof(Get_UnixExtractFilePermissionsCompat_Data))]
        public async Task UnixExtractFilePermissionsCompat(string zipName, string expectedPermissions, bool async, bool overwrite)
        {
            expectedPermissions = GetExpectedPermissions(expectedPermissions);

            string zipFileName = compat(zipName);
            using (var tempFolder = new TempDirectory(GetTestFilePath()))
            {
                if (overwrite)
                {
                    await CallZipFileExtractToDirectory(async, zipFileName, tempFolder.Path);
                }

                await CallZipFileExtractToDirectory(async, zipFileName, tempFolder.Path, overwriteFiles: overwrite);

                ZipArchive archive = await CallZipFileOpen(async, zipFileName, ZipArchiveMode.Read);
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string filename = Path.Combine(tempFolder.Path, entry.FullName);
                    Assert.True(File.Exists(filename), $"File '{filename}' should exist");

                    EnsureFilePermissions(filename, expectedPermissions);

                    byte[] expectedContents = File.ReadAllBytes(filename);
                    File.WriteAllText(filename, "Original content");
                    File.SetUnixFileMode(filename, UnixFileMode.UserRead | UnixFileMode.UserWrite);

                    await CallExtractToFile(async, entry, filename, overwrite: true);

                    EnsureFilePermissions(filename, expectedPermissions);
                    Assert.Equal(expectedContents, File.ReadAllBytes(filename));
                }
                await DisposeZipArchive(async, archive);
            }
        }

        [Theory]
        [InlineData(false, UnixFileMode.UserWrite)]
        [InlineData(true, UnixFileMode.UserWrite)]
        [InlineData(false, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead)]
        [InlineData(true, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead)]
        public async Task UnixExtractOverwriteStagesInDestinationDirectoryAndSetsPermissions(bool async, UnixFileMode mode)
        {
            using var tempFolder = new TempDirectory(GetTestFilePath());
            File.SetUnixFileMode(tempFolder.Path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            string destinationFile = Path.Combine(tempFolder.Path, "file.txt");
            File.WriteAllText(destinationFile, "Original content");

            using var archiveStream = new MemoryStream();
            using (var archive = new ZipArchive(archiveStream, ZipArchiveMode.Create, leaveOpen: true))
            {
                ZipArchiveEntry entry = archive.CreateEntry("file.txt");
                entry.ExternalAttributes = (int)mode << 16;
                using Stream stream = entry.Open();
                stream.Write("Replacement content"u8);
            }
            archiveStream.Position = 0;

            UnixFileMode expectedMode = (UnixFileMode)Convert.ToInt32(GetExpectedPermissions(Convert.ToString((int)mode, 8)), 8);
            bool extracting = false;
            bool stagingObserved = false;
            using var source = new DelegateStream(
                canReadFunc: () => true,
                canSeekFunc: () => true,
                lengthFunc: () => archiveStream.Length,
                positionGetFunc: () => archiveStream.Position,
                positionSetFunc: value => archiveStream.Position = value,
                seekFunc: archiveStream.Seek,
                readFunc: (buffer, offset, count) =>
                {
                    if (extracting)
                    {
                        Assert.Single(Directory.GetFiles(tempFolder.Path).Where(path => path != destinationFile));
                        Assert.Equal("Original content", File.ReadAllText(destinationFile));
                        stagingObserved = true;
                    }

                    return archiveStream.Read(buffer, offset, count);
                });
            using var readArchive = new ZipArchive(source, ZipArchiveMode.Read);
            ZipArchiveEntry readEntry = Assert.Single(readArchive.Entries);

            extracting = true;
            await CallExtractToFile(async, readEntry, destinationFile, overwrite: true);

            Assert.True(stagingObserved);
            Assert.Equal(destinationFile, Assert.Single(Directory.GetFiles(tempFolder.Path)));
            Assert.Equal(expectedMode, File.GetUnixFileMode(destinationFile));
            File.SetUnixFileMode(destinationFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            Assert.Equal("Replacement content", File.ReadAllText(destinationFile));
        }

        [Theory]
        [MemberData(nameof(Get_Booleans_Data))]
        [PlatformSpecific(TestPlatforms.AnyUnix & ~TestPlatforms.Browser & ~TestPlatforms.tvOS & ~TestPlatforms.iOS)] // browser doesn't have libc mkfifo. tvOS/iOS return an error for mkfifo.
        [SkipOnPlatform(TestPlatforms.LinuxBionic, "Bionic is not normal Linux, has no normal file permissions")]
        public async Task ZipNamedPipeIsNotSupported(bool async)
        {
            string destPath = Path.Combine(TestDirectory, "dest.zip");

            string subFolderPath = Path.Combine(TestDirectory, "subfolder");
            string fifoPath = Path.Combine(subFolderPath, "namedPipe");
            Directory.CreateDirectory(subFolderPath); // mandatory before calling mkfifo
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0, mkfifo(fifoPath, 438 /* 666 in octal */));
            }

            await Assert.ThrowsAsync<IOException>(() => CallZipFileCreateFromDirectory(async, subFolderPath, destPath));
        }

        private static void SetFirstEntryVersionMadeByPlatform(string archivePath, byte madeByPlatform)
        {
            byte[] archiveBytes = File.ReadAllBytes(archivePath);
            int endOfCentralDirectoryIndex = archiveBytes.AsSpan().LastIndexOf(new byte[] { 0x50, 0x4B, 0x05, 0x06 });
            Assert.True(endOfCentralDirectoryIndex >= 0);

            const int EndOfCentralDirectoryOffsetOfStartOfCentralDirectory = 16;
            const int EndOfCentralDirectorySize = 22;
            Assert.True(archiveBytes.Length >= endOfCentralDirectoryIndex + EndOfCentralDirectorySize);

            int centralDirectoryHeaderIndex = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(
                archiveBytes.AsSpan(endOfCentralDirectoryIndex + EndOfCentralDirectoryOffsetOfStartOfCentralDirectory, sizeof(int)));

            Assert.True(centralDirectoryHeaderIndex >= 0);
            Assert.True(archiveBytes.Length >= centralDirectoryHeaderIndex + 6);
            Assert.Equal(new byte[] { 0x50, 0x4B, 0x01, 0x02 }, archiveBytes.AsSpan(centralDirectoryHeaderIndex, 4).ToArray());

            // version made by is a little-endian ushort; upper byte is the platform.
            archiveBytes[centralDirectoryHeaderIndex + 5] = madeByPlatform;
            File.WriteAllBytes(archivePath, archiveBytes);
        }

        private static string GetExpectedPermissions(string? expectedPermissions)
        {
            using (var tempFolder = new TempDirectory())
            {
                string filename = Path.Combine(tempFolder.Path, Path.GetRandomFileName());
                FileStreamOptions fileStreamOptions = new()
                {
                    Access = FileAccess.Write,
                    Mode = FileMode.CreateNew
                };
                if (expectedPermissions != null)
                {
                    fileStreamOptions.UnixCreateMode = (UnixFileMode)Convert.ToInt32(expectedPermissions, 8);
                }
                new FileStream(filename, fileStreamOptions).Dispose();

                return Convert.ToString((int)File.GetUnixFileMode(filename), 8);
            }
        }

        [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        private static unsafe partial int mkfifo(string path, int mode);

        [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
        private static unsafe partial int umask(int umask);
    }
}
