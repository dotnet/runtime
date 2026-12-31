// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace System.Formats.Tar.Tests
{
    public class TarFile_CreateFromDirectory_Roundtrip_Tests : TarTestsBase
    {
        [ConditionalTheory(typeof(MountHelper), nameof(MountHelper.CanCreateSymbolicLinks))]
        [InlineData("./file.txt", "subDirectory", false)]
        [InlineData("./file.txt", "subDirectory", true)]
        [InlineData("../file.txt", "subDirectory", false)]
        [InlineData("../file.txt", "subDirectory", true)]
        [InlineData("../file.txt", "subDirectory1/subDirectory1.1", false)]
        [InlineData("../file.txt", "subDirectory1/subDirectory1.1", true)]
        [InlineData("./file.txt", "subDirectory1/subDirectory1.1", false)]
        [InlineData("./file.txt", "subDirectory1/subDirectory1.1", true)]
        [InlineData("./file.txt", null, false)]
        [InlineData("./file.txt", null, true)]
        public async Task SymlinkRelativeTargets_InsideTheArchive_RoundtripsSuccessfully(string symlinkTargetPath, string? subDirectory, bool async)
        {
            using TempDirectory root = new TempDirectory();

            string destinationArchive = Path.Join(root.Path, "destination.tar");

            string sourceDirectoryName = Path.Join(root.Path, "baseDirectory");
            Directory.CreateDirectory(sourceDirectoryName);

            string destinationDirectoryName = Path.Join(root.Path, "destinationDirectory");
            Directory.CreateDirectory(destinationDirectoryName);

            string sourceSubDirectory = Path.Join(sourceDirectoryName, subDirectory);
            if (subDirectory != null)
            {
                Directory.CreateDirectory(sourceSubDirectory);
            }

            File.Create(Path.Join(sourceDirectoryName, subDirectory, symlinkTargetPath)).Dispose();
            File.CreateSymbolicLink(Path.Join(sourceSubDirectory, "linkToFile"), symlinkTargetPath.Replace('/', Path.DirectorySeparatorChar));

            await CreateFromDirectory(sourceDirectoryName, destinationArchive, includeBaseDirectory: false, async);

            using FileStream archiveStream = File.OpenRead(destinationArchive);
            using (TarReader reader = new(archiveStream, leaveOpen: true))
            {
                TarEntry? symlinkEntry;
                do
                {
                    symlinkEntry = reader.GetNextEntry();
                }
                while (symlinkEntry is not null && symlinkEntry.EntryType is not TarEntryType.SymbolicLink);

                Assert.NotNull(symlinkEntry);
                Assert.Equal(TarEntryFormat.Pax, symlinkEntry.Format);
                Assert.Equal(symlinkTargetPath, symlinkEntry.LinkName);
                Assert.Equal(symlinkTargetPath, ((PaxTarEntry)symlinkEntry).ExtendedAttributes[PaxEaLinkName]);
            }

            archiveStream.Position = 0;
            await ExtractToDirectory(archiveStream, destinationDirectoryName, overwriteFiles: true, async);

            string destinationSubDirectory = Path.Join(destinationDirectoryName, subDirectory);
            string symlinkPath = Path.Join(destinationSubDirectory, "linkToFile");
            Assert.True(File.Exists(symlinkPath));

            FileInfo? fileInfo = new(symlinkPath);
            string expectedTargetPath = OperatingSystem.IsWindows() ? symlinkTargetPath.Replace('/', '\\') : symlinkTargetPath;
            Assert.Equal(expectedTargetPath, fileInfo.LinkTarget);

            FileSystemInfo? symlinkTarget = File.ResolveLinkTarget(symlinkPath, returnFinalTarget: true);
            Assert.True(File.Exists(symlinkTarget.FullName));
        }

        [ConditionalTheory(typeof(MountHelper), nameof(MountHelper.CanCreateSymbolicLinks))]
        [InlineData("../file.txt", null, false)]
        [InlineData("../file.txt", null, true)]
        [InlineData("../../file.txt", "subDirectory", false)]
        [InlineData("../../file.txt", "subDirectory", true)]
        public async Task SymlinkRelativeTargets_OutsideTheArchive_Fails(string symlinkTargetPath, string? subDirectory, bool async)
        {
            using TempDirectory root = new TempDirectory();

            string destinationArchive = Path.Join(root.Path, "destination.tar");

            string sourceDirectoryName = Path.Join(root.Path, "baseDirectory");
            Directory.CreateDirectory(sourceDirectoryName);

            string destinationDirectoryName = Path.Join(root.Path, "destinationDirectory");
            Directory.CreateDirectory(destinationDirectoryName);

            string sourceSubDirectory = Path.Join(sourceDirectoryName, subDirectory);
            if (subDirectory != null)
            {
                Directory.CreateDirectory(sourceSubDirectory);
            }

            File.CreateSymbolicLink(Path.Join(sourceSubDirectory, "linkToFile"), symlinkTargetPath);

            await CreateFromDirectory(sourceDirectoryName, destinationArchive, includeBaseDirectory: false, async);

            using FileStream archiveStream = File.OpenRead(destinationArchive);
            Exception exception = await Assert.ThrowsAsync<IOException>(() => ExtractToDirectory(archiveStream, destinationDirectoryName, overwriteFiles: true, async));

            string expectedTargetPath = OperatingSystem.IsWindows() ? symlinkTargetPath.Replace('/', '\\') : symlinkTargetPath;
            Assert.Equal(SR.Format(SR.TarExtractingResultsLinkOutside, expectedTargetPath, $"{destinationDirectoryName}{Path.DirectorySeparatorChar}"), exception.Message);
        }
    }
}
