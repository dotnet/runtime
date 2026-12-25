// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO.Enumeration;
using Xunit;

namespace System.IO.Tests.Enumeration
{
    public class AttributeTests : FileSystemTest
    {
        private class FileSystemEntryProperties
        {
            public string FileName { get; init; }
            public FileAttributes Attributes { get; init; }
            public DateTimeOffset CreationTimeUtc { get; init; }
            public bool IsDirectory { get; init; }
            public bool IsHidden { get; init; }
            public DateTimeOffset LastAccessTimeUtc { get; init; }
            public DateTimeOffset LastWriteTimeUtc { get; init; }
            public long Length { get; init; }
            public string Directory { get; init; }
            public string FullPath { get; init; }
            public string SpecifiedFullPath { get; init; }
        }

        private class GetPropertiesEnumerator : FileSystemEnumerator<FileSystemEntryProperties>
        {
            public GetPropertiesEnumerator(string directory, EnumerationOptions options)
                : base(directory, options)
            { }

            protected override bool ContinueOnError(int error)
            {
                Assert.Fail($"Should not have errored {error}");
                return false;
            }

            protected override FileSystemEntryProperties TransformEntry(ref FileSystemEntry entry)
            {
                return new FileSystemEntryProperties
                {
                    FileName = new string(entry.FileName),
                    Attributes = entry.Attributes,
                    CreationTimeUtc = entry.CreationTimeUtc,
                    IsDirectory = entry.IsDirectory,
                    IsHidden = entry.IsHidden,
                    LastAccessTimeUtc = entry.LastAccessTimeUtc,
                    LastWriteTimeUtc = entry.LastWriteTimeUtc,
                    Length = entry.Length,
                    Directory = new string(entry.Directory),
                    FullPath = entry.ToFullPath(),
                    SpecifiedFullPath = entry.ToSpecifiedFullPath()
                };
            }
        }

        public static IEnumerable<object[]> PropertiesWhenItemNoLongerExists_Data
        {
            get
            {
                yield return new object[] { "file1", "dir2" };
                yield return new object[] { "dir1", "dir2" };
                yield return new object[] { "dir1", "file2" };
                yield return new object[] { "file1", "file2" };

                if (MountHelper.CanCreateSymbolicLinks)
                {
                    yield return new object[] { "dir1", "link2" };
                    yield return new object[] { "file1", "link2" };
                    yield return new object[] { "link1", "file2" };
                    yield return new object[] { "link1", "dir2" };
                    yield return new object[] { "link1", "link2" };
                }
            }
        }

        // The test is performed using two items with different properties (file/dir, file length)
        // to check cached values from the previous entry don't leak into the non-existing entry.
        [Theory]
        [MemberData(nameof(PropertiesWhenItemNoLongerExists_Data))]
        public void PropertiesWhenItemNoLongerExists(string item1, string item2)
        {
            DirectoryInfo testDirectory = Directory.CreateDirectory(GetTestFilePath());

            FileSystemInfo item1Info = CreateItem(testDirectory, item1);
            FileSystemInfo item2Info = CreateItem(testDirectory, item2);

            using (var enumerator = new GetPropertiesEnumerator(testDirectory.FullName, new EnumerationOptions() { AttributesToSkip = 0 }))
            {
                // Move to the first item.
                Assert.True(enumerator.MoveNext(), "Move first");
                FileSystemEntryProperties entry = enumerator.Current;

                Assert.True(entry.FileName == item1 || entry.FileName == item2, "Unexpected item");

                // Delete both items.
                DeleteItem(testDirectory, item1);
                DeleteItem(testDirectory, item2);

                // Move to the second item.
                FileSystemInfo expected = entry.FileName == item1 ? item2Info : item1Info;
                Assert.True(enumerator.MoveNext(), "Move second");
                entry = enumerator.Current;

                // Names and paths.
                Assert.Equal(expected.Name, entry.FileName);
                Assert.Equal(testDirectory.FullName, entry.Directory);
                Assert.Equal(expected.FullName, entry.FullPath);
                Assert.Equal(expected.FullName, entry.SpecifiedFullPath);

                // Values determined during enumeration.
                if (PlatformDetection.IsBrowser)
                {
                    // For Browser, all items are typed as DT_UNKNOWN.
                    Assert.False(entry.IsDirectory);
                    Assert.Equal(entry.FileName.StartsWith('.') ? FileAttributes.Hidden : FileAttributes.Normal, entry.Attributes);
                }
                else
                {
                    Assert.Equal(expected is DirectoryInfo, entry.IsDirectory);
                    Assert.Equal(expected.Attributes, entry.Attributes);
                }

                if (PlatformDetection.IsWindows)
                {
                    Assert.Equal((expected.Attributes & FileAttributes.Hidden) != 0, entry.IsHidden);
                    Assert.Equal(expected.CreationTimeUtc, entry.CreationTimeUtc);
                    Assert.Equal(expected.LastAccessTimeUtc, entry.LastAccessTimeUtc);
                    Assert.Equal(expected.LastWriteTimeUtc, entry.LastWriteTimeUtc);
                    if (expected is FileInfo fileInfo)
                    {
                        Assert.Equal(fileInfo.Length, entry.Length);
                    }
                }
                else
                {
                    // On Unix, these values were not determined during enumeration.
                    // Because the file was deleted, the values can no longer be retrieved and sensible defaults are returned.
                    Assert.Equal(entry.FileName.StartsWith('.'), entry.IsHidden);
                    DateTimeOffset defaultTime = new DateTimeOffset(DateTime.FromFileTimeUtc(0));
                    Assert.Equal(defaultTime, entry.CreationTimeUtc);
                    Assert.Equal(defaultTime, entry.LastAccessTimeUtc);
                    Assert.Equal(defaultTime, entry.LastWriteTimeUtc);
                    Assert.Equal(0, entry.Length);
                }

                Assert.False(enumerator.MoveNext(), "Move final");
            }

            static FileSystemInfo CreateItem(DirectoryInfo testDirectory, string item)
            {
                string fullPath = Path.Combine(testDirectory.FullName, item);

                // use the last char to have different lengths for different files.
                Assert.True(item.EndsWith('1') || item.EndsWith('2'));
                int length = (int)item[item.Length - 1];

                if (item.StartsWith("dir"))
                {
                    Directory.CreateDirectory(fullPath);
                    var info = new DirectoryInfo(fullPath);
                    info.Refresh();
                    return info;
                }
                else if (item.StartsWith("link"))
                {
                    File.CreateSymbolicLink(fullPath, new string('_', length));
                    var info = new FileInfo(fullPath);
                    info.Refresh();
                    return info;
                }
                else
                {
                    File.WriteAllBytes(fullPath, new byte[length]);
                    var info = new FileInfo(fullPath);
                    info.Refresh();
                    return info;
                }
            }

            static void DeleteItem(DirectoryInfo testDirectory, string item)
            {
                string fullPath = Path.Combine(testDirectory.FullName, item);
                if (item.StartsWith("dir"))
                {
                    Directory.Delete(fullPath);
                }
                else
                {
                    File.Delete(fullPath);
                }
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.OSX)]
        public void IsHiddenAttribute_Windows_OSX()
        {
            // Windows and MacOS hide a file by setting the hidden attribute
            IsHiddenAttributeInternal(useDotPrefix: false, useHiddenFlag: true);
        }


        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public void IsHiddenAttribute_Unix()
        {
            // Put a period in front to make it hidden on Unix
            IsHiddenAttributeInternal(useDotPrefix: true, useHiddenFlag: false);
        }

        private void IsHiddenAttributeInternal(bool useDotPrefix, bool useHiddenFlag)
        {
            string prefix = useDotPrefix ? "." : "";

            DirectoryInfo testDirectory = Directory.CreateDirectory(GetTestFilePath());

            FileInfo fileOne = new FileInfo(Path.Combine(testDirectory.FullName, GetTestFileName()));
            FileInfo fileTwo = new FileInfo(Path.Combine(testDirectory.FullName, prefix + GetTestFileName()));

            fileOne.Create().Dispose();
            fileTwo.Create().Dispose();

            if (useHiddenFlag)
            {
                fileTwo.Attributes |= FileAttributes.Hidden;
            }

            FileInfo fileCheck = new FileInfo(fileTwo.FullName);
            Assert.Equal(fileTwo.Attributes, fileCheck.Attributes);

            IEnumerable<string> enumerable = new FileSystemEnumerable<string>(
                testDirectory.FullName,
                (ref FileSystemEntry entry) => entry.ToFullPath(),
                new EnumerationOptions() { AttributesToSkip = 0 })
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => entry.IsHidden
            };

            Assert.Equal(new string[] { fileTwo.FullName }, enumerable);
        }

        [Fact]
        public void IsReadOnlyAttribute()
        {
            DirectoryInfo testDirectory = Directory.CreateDirectory(GetTestFilePath());

            FileInfo fileOne = new FileInfo(Path.Combine(testDirectory.FullName, GetTestFileName()));
            FileInfo fileTwo = new FileInfo(Path.Combine(testDirectory.FullName, GetTestFileName()));

            fileOne.Create().Dispose();
            fileTwo.Create().Dispose();

            fileTwo.Attributes |= FileAttributes.ReadOnly;

            IEnumerable<string> enumerable = new FileSystemEnumerable<string>(
                 testDirectory.FullName,
                 (ref FileSystemEntry entry) => entry.ToFullPath(),
                 new EnumerationOptions() { AttributesToSkip = 0 })
            {
                ShouldIncludePredicate = (ref FileSystemEntry entry) => (entry.Attributes & FileAttributes.ReadOnly) != 0
            };

            Assert.Equal(new string[] { fileTwo.FullName }, enumerable);

            // Cleanup
            fileTwo.Attributes &= ~FileAttributes.ReadOnly;
        }

        [Fact]
        public void PropertiesReadWithoutMaterializingPath()
        {
            DirectoryInfo root = Directory.CreateDirectory(GetTestFilePath());
            DirectoryInfo subDir = root.CreateSubdirectory("nested");
            string filePath = Path.Combine(subDir.FullName, "data.bin");
            File.WriteAllBytes(filePath, new byte[1234]);

            long length = -1;
            DateTimeOffset lastWriteUtc = default;
            FileAttributes attributes = default;
            FileSystemInfo info = null;

            IEnumerable<int> enumerable = new FileSystemEnumerable<int>(
                root.FullName,
                (ref FileSystemEntry entry) =>
                {
                    if (!entry.IsDirectory)
                    {
                        // Read metadata before touching FileName or ToFullPath.
                        length = entry.Length;
                        lastWriteUtc = entry.LastWriteTimeUtc;
                        attributes = entry.Attributes;
                        info = entry.ToFileSystemInfo();
                    }
                    return 0;
                },
                new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 });

            foreach (int _ in enumerable)
            {
            }

            Assert.Equal(1234, length);
            Assert.NotEqual(default, lastWriteUtc);
            Assert.Equal(FileAttributes.None, attributes & FileAttributes.Directory);
            FileInfo fileInfo = Assert.IsType<FileInfo>(info);
            Assert.Equal(1234, fileInfo.Length);
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix & ~TestPlatforms.Browser)]
        public void PropertiesUseOpenDirectoryHandleAfterRename()
        {
            string dirPath = GetTestFilePath();
            string renamedDirPath = GetTestFilePath();
            Directory.CreateDirectory(dirPath);

            File.WriteAllBytes(Path.Combine(dirPath, "a.bin"), new byte[111]);
            File.WriteAllBytes(Path.Combine(dirPath, "b.bin"), new byte[222]);

            using var enumerator = new LengthAfterRenameEnumerator(dirPath, renamedDirPath);
            List<(string Name, long Length, long InfoLength)> results = new List<(string, long, long)>();
            while (enumerator.MoveNext())
            {
                results.Add(enumerator.Current);
            }

            Assert.Equal(2, results.Count);
            Assert.Contains(("a.bin", 111L, 111L), results);
            Assert.Contains(("b.bin", 222L, 222L), results);
        }

        private sealed class LengthAfterRenameEnumerator : FileSystemEnumerator<(string Name, long Length, long InfoLength)>
        {
            private readonly string _originalDir;
            private readonly string _renamedDir;
            private bool _renamed;

            public LengthAfterRenameEnumerator(string originalDir, string renamedDir)
                : base(originalDir, new EnumerationOptions { AttributesToSkip = 0 })
            {
                _originalDir = originalDir;
                _renamedDir = renamedDir;
            }

            protected override (string Name, long Length, long InfoLength) TransformEntry(ref FileSystemEntry entry)
            {
                if (!_renamed)
                {
                    // Rename the directory before reading metadata so full-path lstat would fail with ENOENT,
                    // while fstatat relative to the open directory stream still resolves the entry.
                    Directory.Move(_originalDir, _renamedDir);
                    _renamed = true;
                }

                long length = entry.Length;
                FileInfo info = Assert.IsType<FileInfo>(entry.ToFileSystemInfo());
                return (new string(entry.FileName), length, info.Length);
            }
        }
    }
}
