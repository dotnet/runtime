// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO.Enumeration;
using System.Linq;
using Xunit;

namespace System.IO.Tests.Enumeration
{
    public class Enumeration_SymbolicLinksTests : BaseSymbolicLinks
    {
        [Fact]
        public void EnumerateDirectories_LinksWithCycles_ShouldNotThrow()
        {
            DirectoryInfo testDirectory = CreateDirectoryContainingSelfReferencingSymbolicLink();

            IEnumerable<string> enumerable = new FileSystemEnumerable<string>(
                testDirectory.FullName,
                (ref FileSystemEntry entry) => entry.ToFullPath(),
                // Skipping attributes would force a disk hit which enters the cyclic symlink
                new EnumerationOptions(){ AttributesToSkip = 0 })
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => entry.IsDirectory
            };

            // Windows differentiates between dir symlinks and file symlinks
            int expected = OperatingSystem.IsWindows() ? 1 : 0;
            Assert.Equal(expected, enumerable.Count());
        }

        [Fact]
        public void EnumerateFiles_LinksWithCycles_ShouldNotThrow()
        {
            DirectoryInfo testDirectory = CreateDirectoryContainingSelfReferencingSymbolicLink();

            IEnumerable<string> enumerable = new FileSystemEnumerable<string>(
                testDirectory.FullName,
                (ref FileSystemEntry entry) => entry.ToFullPath(),
                // Skipping attributes would force a disk hit which enters the cyclic symlink
                new EnumerationOptions(){ AttributesToSkip = 0 })
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory
            };

            // Windows differentiates between dir symlinks and file symlinks
            int expected = OperatingSystem.IsWindows() ? 0 : 1;
            Assert.Equal(expected, enumerable.Count());
        }

        [Fact]
        public void EnumerateFileSystemEntries_LinksWithCycles_ShouldNotThrow()
        {
            DirectoryInfo testDirectory = CreateDirectoryContainingSelfReferencingSymbolicLink();

            IEnumerable<string> enumerable = new FileSystemEnumerable<string>(
                testDirectory.FullName,
                (ref FileSystemEntry entry) => entry.ToFullPath(),
                // Skipping attributes would force a disk hit which enters the cyclic symlink
                new EnumerationOptions(){ AttributesToSkip = 0 });

            Assert.Single(enumerable);
        }

        [Theory]
        [InlineData(false, false)] // OK
        [InlineData(false, true)] // throw
        [InlineData(true, false)] // throw, OK on Unix
        [InlineData(true, true)] // throw
        public void EnumerateGet_SelfReferencingLink_Instance(bool recurse, bool linkAsRoot)
        {
            var options = new EnumerationOptions() { RecurseSubdirectories = recurse };

            DirectoryInfo testDirectory = linkAsRoot ?
                CreateSelfReferencingSymbolicLink() :
                CreateDirectoryContainingSelfReferencingSymbolicLink();

            // Unix doesn't have a problem when it steps in a self-referencing link through the directory recursion.
            if ((!recurse || !OperatingSystem.IsWindows()) && !linkAsRoot)
            {
                testDirectory.EnumerateFileSystemInfos("*", options).Count();
                testDirectory.GetFileSystemInfos("*", options).Count();

                testDirectory.EnumerateDirectories("*", options).Count();
                testDirectory.GetDirectories("*", options).Count();

                testDirectory.EnumerateFiles("*", options).Count();
                testDirectory.GetFiles("*", options).Count();
            }
            else
            {
                Assert.Throws<IOException>(() => testDirectory.EnumerateFileSystemInfos("*", options).Count());
                Assert.Throws<IOException>(() => testDirectory.GetFileSystemInfos("*", options).Count());

                Assert.Throws<IOException>(() => testDirectory.EnumerateDirectories("*", options).Count());
                Assert.Throws<IOException>(() => testDirectory.GetDirectories("*", options).Count());

                Assert.Throws<IOException>(() => testDirectory.EnumerateFiles("*", options).Count());
                Assert.Throws<IOException>(() => testDirectory.GetFiles("*", options).Count());
            }
        }

        [Theory]
        [InlineData(false, false)] // OK
        [InlineData(false, true)] // throw
        [InlineData(true, false)] // throw, OK on Unix
        [InlineData(true, true)] // throw
        public void EnumerateGet_SelfReferencingLink_Static(bool recurse, bool linkAsRoot)
        {
            var options = new EnumerationOptions() { RecurseSubdirectories = recurse };

            DirectoryInfo testDirectory = linkAsRoot ?
                CreateSelfReferencingSymbolicLink() :
                CreateDirectoryContainingSelfReferencingSymbolicLink();

            // Unix doesn't have a problem when it steps in a self-referencing link through the directory recursion.
            if ((!recurse || !OperatingSystem.IsWindows()) && !linkAsRoot)
            {
                Directory.EnumerateFileSystemEntries(testDirectory.FullName, "*", options).Count();
                Directory.GetFileSystemEntries(testDirectory.FullName, "*", options).Count();

                Directory.EnumerateDirectories(testDirectory.FullName, "*", options).Count();
                Directory.GetDirectories(testDirectory.FullName, "*", options).Count();

                Directory.EnumerateFiles(testDirectory.FullName, "*", options).Count();
                Directory.GetFiles(testDirectory.FullName, "*", options).Count();
            }
            else
            {
                Assert.Throws<IOException>(() => Directory.EnumerateFileSystemEntries(testDirectory.FullName, "*", options).Count());
                Assert.Throws<IOException>(() => Directory.GetFileSystemEntries(testDirectory.FullName, "*", options).Count());

                Assert.Throws<IOException>(() => Directory.EnumerateDirectories(testDirectory.FullName, "*", options).Count());
                Assert.Throws<IOException>(() => Directory.GetDirectories(testDirectory.FullName, "*", options).Count());

                Assert.Throws<IOException>(() => Directory.EnumerateFiles(testDirectory.FullName, "*", options).Count());
                Assert.Throws<IOException>(() => Directory.GetFiles(testDirectory.FullName, "*", options).Count());
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix & ~TestPlatforms.Browser)]
        public void PropertiesArePopulatedLazily()
        {
            Assert.True(Directory.EnumerateFileSystemEntries("/dev/fd").Count() >= 0);
        }

        [Fact]
        public void EnumerateNestedDirectory_RelativeAbsoluteAndBrokenSymlinks()
        {
            DirectoryInfo root = Directory.CreateDirectory(GetTestFilePath());
            string targetFile = Path.Combine(root.FullName, "target.txt");
            File.WriteAllBytes(targetFile, new byte[500]);
            DirectoryInfo targetDir = root.CreateSubdirectory("targetDir");
            DirectoryInfo linksDir = root.CreateSubdirectory("links");

            string relFileLink = Path.Combine(linksDir.FullName, "rel_file.link");
            string relDirLink = Path.Combine(linksDir.FullName, "rel_dir.link");
            string absFileLink = Path.Combine(linksDir.FullName, "abs_file.link");
            string absDirLink = Path.Combine(linksDir.FullName, "abs_dir.link");
            string brokenLink = Path.Combine(linksDir.FullName, "broken.link");

            Assert.True(MountHelper.CreateSymbolicLink(relFileLink, Path.Combine("..", "target.txt"), isDirectory: false));
            Assert.True(MountHelper.CreateSymbolicLink(relDirLink, Path.Combine("..", "targetDir"), isDirectory: true));
            Assert.True(MountHelper.CreateSymbolicLink(absFileLink, targetFile, isDirectory: false));
            Assert.True(MountHelper.CreateSymbolicLink(absDirLink, targetDir.FullName, isDirectory: true));
            Assert.True(MountHelper.CreateSymbolicLink(brokenLink, "does_not_exist", isDirectory: false));

            Dictionary<string, (bool IsDir, FileAttributes Attrs, FileSystemInfo Info)> entries = new();
            var enumerable = new FileSystemEnumerable<(string Name, bool IsDir, FileAttributes Attrs, FileSystemInfo Info)>(
                linksDir.FullName,
                (ref FileSystemEntry entry) => (new string(entry.FileName), entry.IsDirectory, entry.Attributes, entry.ToFileSystemInfo()),
                new EnumerationOptions { AttributesToSkip = 0 });

            foreach ((string name, bool isDir, FileAttributes attrs, FileSystemInfo info) in enumerable)
            {
                entries[name] = (isDir, attrs, info);
            }

            Assert.Equal(5, entries.Count);

            Assert.False(entries["rel_file.link"].IsDir);
            Assert.True(entries["rel_file.link"].Attrs.HasFlag(FileAttributes.ReparsePoint));
            Assert.False(entries["rel_file.link"].Attrs.HasFlag(FileAttributes.Directory));
            Assert.IsType<FileInfo>(entries["rel_file.link"].Info);

            Assert.True(entries["rel_dir.link"].IsDir);
            Assert.True(entries["rel_dir.link"].Attrs.HasFlag(FileAttributes.ReparsePoint));
            Assert.True(entries["rel_dir.link"].Attrs.HasFlag(FileAttributes.Directory));
            Assert.IsType<DirectoryInfo>(entries["rel_dir.link"].Info);

            Assert.False(entries["abs_file.link"].IsDir);
            Assert.True(entries["abs_file.link"].Attrs.HasFlag(FileAttributes.ReparsePoint));
            Assert.IsType<FileInfo>(entries["abs_file.link"].Info);

            Assert.True(entries["abs_dir.link"].IsDir);
            Assert.True(entries["abs_dir.link"].Attrs.HasFlag(FileAttributes.ReparsePoint));
            Assert.True(entries["abs_dir.link"].Attrs.HasFlag(FileAttributes.Directory));
            Assert.IsType<DirectoryInfo>(entries["abs_dir.link"].Info);

            Assert.False(entries["broken.link"].IsDir);
            Assert.True(entries["broken.link"].Attrs.HasFlag(FileAttributes.ReparsePoint));
            Assert.False(entries["broken.link"].Attrs.HasFlag(FileAttributes.Directory));
            Assert.IsType<FileInfo>(entries["broken.link"].Info);
        }
    }
}
