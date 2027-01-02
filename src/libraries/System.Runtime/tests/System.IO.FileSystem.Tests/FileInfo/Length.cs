// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using Xunit;

namespace System.IO.Tests
{
    public class FileInfo_Length : FileSystemTest
    {
        [Fact]
        public void ZeroLength()
        {
            var testFile = new FileInfo(GetTestFilePath());
            testFile.Create().Dispose();
            Assert.Equal(0, testFile.Length);
        }

        [Fact]
        public void SetPositionThenWrite()
        {
            string path = GetTestFilePath();
            using (var fileStream = new FileStream(path, FileMode.Create))
            {
                fileStream.SetLength(100);
                fileStream.Position = 100;
                var writer = new StreamWriter(fileStream);
                writer.Write("four");
                writer.Flush();
            }
            var testFile = new FileInfo(path);
            Assert.Equal(104, testFile.Length);
        }

        [Fact]
        public void Length_Of_Directory_Throws_FileNotFoundException()
        {
            string path = GetTestFilePath();
            Directory.CreateDirectory(path);
            FileInfo info = new FileInfo(path);
            Assert.Throws<FileNotFoundException>(() => info.Length);
        }

        // Windows returns FILE_NOT_FOUND if the path exists up to the last directory separator,
        // or PATH_NOT_FOUND otherwise. Normally we convert those to FileNotFound and
        // DirectoryNotFound exceptions, but in this particular case we ignored the actual
        // result and always gave FileNotFound.
        //
        // https://github.com/dotnet/runtime/issues/21745

        [Theory, MemberData(nameof(TrailingCharacters))]
        public void Length_MissingFile_ThrowsFileNotFound(char trailingChar)
        {
            string path = GetTestFilePath();
            FileInfo info = new FileInfo(path + trailingChar);
            Assert.Throws<FileNotFoundException>(() => info.Length);
        }

        [Theory, MemberData(nameof(TrailingCharacters))]
        public void Length_MissingDirectory_ThrowsFileNotFound(char trailingChar)
        {
            string path = GetTestFilePath();
            FileInfo info = new FileInfo(Path.Combine(path, "file" + trailingChar));
            Assert.Throws<FileNotFoundException>(() => info.Length);
        }

        [ConditionalFact(typeof(MountHelper), nameof(MountHelper.CanCreateSymbolicLinks))]
        public void SymLinkLength()
        {
            string path = GetTestFilePath();
            string linkPath = GetRandomLinkPath();

            const int FileSize = 2000;
            using (var tempFile = new TempFile(path, FileSize))
            {
                Assert.True(MountHelper.CreateSymbolicLink(linkPath, path, isDirectory: false));

                var info = new FileInfo(path);
                Assert.Equal(FileSize, info.Length);

                var linkInfo = new FileInfo(linkPath);
                if (OperatingSystem.IsWindows())
                {
                    // On Windows, symlinks have length 0.
                    Assert.Equal(0, linkInfo.Length);
                }
                else
                {
                    // On Unix, a symlink contains the path to the target, and thus has that length.
                    // But the length could actually be longer if it's not just ASCII characters.
                    // We just verify it's at least that big, but also verify that we're not accidentally
                    // getting the target file size.
                    Assert.InRange(linkInfo.Length, path.Length, FileSize - 1);
                }

                // On both, FileStream should however open the target such that its length is the target length
                using (FileStream linkFs = File.OpenRead(linkPath))
                {
                    Assert.Equal(FileSize, linkFs.Length);
                }
            }
        }

        [ConditionalFact(typeof(MountHelper), nameof(MountHelper.CanCreateSymbolicLinks))]
        public void Length_Of_SymbolicLinkToDirectory_ThrowsFileNotFoundException()
        {
            string dirPath = GetTestFilePath();
            string linkPath = GetRandomLinkPath();
            Directory.CreateDirectory(dirPath);

            Assert.True(MountHelper.CreateSymbolicLink(linkPath, dirPath, isDirectory: true));

            FileInfo linkInfo = new FileInfo(linkPath);
            Assert.Throws<FileNotFoundException>(() => linkInfo.Length);
        }

        [ConditionalFact(typeof(MountHelper), nameof(MountHelper.CanCreateSymbolicLinks))]
        public void Length_Of_BrokenSymbolicLink_DoesNotThrow()
        {
            string missingTarget = GetTestFilePath();
            string linkPath = GetRandomLinkPath();

            Assert.True(MountHelper.CreateSymbolicLink(linkPath, missingTarget, isDirectory: false));

            FileInfo linkInfo = new FileInfo(linkPath);
            if (OperatingSystem.IsWindows())
            {
                Assert.Equal(0, linkInfo.Length);
            }
            else
            {
                Assert.Equal(Encoding.UTF8.GetByteCount(missingTarget), linkInfo.Length);
            }
        }

        [Fact]
        public void Length_ParentIsFile_ThrowsFileNotFoundException()
        {
            string filePath = GetTestFilePath();
            File.Create(filePath).Dispose();

            FileInfo info = new FileInfo(Path.Combine(filePath, "child"));
            Assert.Throws<FileNotFoundException>(() => info.Length);
        }

        [Fact]
        public void Length_ReadOnlyFile_And_Refresh()
        {
            string path = GetTestFilePath();
            File.WriteAllBytes(path, new byte[42]);
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                FileInfo info = new FileInfo(path);
                Assert.Equal(42, info.Length);

                File.SetAttributes(path, FileAttributes.Normal);
                File.WriteAllBytes(path, new byte[128]);
                Assert.Equal(42, info.Length); // cached

                info.Refresh();
                Assert.Equal(128, info.Length);
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
        }
    }
}
