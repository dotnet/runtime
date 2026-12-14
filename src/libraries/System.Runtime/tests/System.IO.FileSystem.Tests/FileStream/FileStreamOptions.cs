// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Text;
using Xunit;

namespace System.IO.Tests
{
    public class FileStream_FileStreamOptions : FileSystemTest
    {
        [Fact]
        public void NullOptionsThrows()
        {
            AssertExtensions.Throws<ArgumentNullException>("options", () => new FileStream(GetTestFilePath(), options: null));
        }

        [Theory]
        [InlineData(FileMode.Create)]
        [InlineData(FileMode.CreateNew)]
        [InlineData(FileMode.Append)]
        [InlineData(FileMode.AppendAtomic)]
        [InlineData(FileMode.Truncate)]
        public void ModesThatRequireWriteAccessThrowWhenReadAccessIsProvided(FileMode fileMode)
        {
            Assert.Throws<ArgumentException>(() => new FileStream(GetTestFilePath(), new FileStreamOptions
            {
                Mode = fileMode,
                Access = FileAccess.Read
            }));
        }

        [Theory]
        [InlineData(FileMode.Append, FileAccess.Read)]
        [InlineData(FileMode.Append, FileAccess.ReadWrite)]
        [InlineData(FileMode.AppendAtomic, FileAccess.Read)]
        [InlineData(FileMode.AppendAtomic, FileAccess.ReadWrite)]
        public void AppendWorksOnlyForWriteAccess(FileMode mode, FileAccess fileAccess)
        {
            Assert.Throws<ArgumentException>(() => new FileStream(GetTestFilePath(), new FileStreamOptions
            {
                Mode = mode,
                Access = fileAccess
            }));
        }

        [Fact]
        public void AppendAtomicBufferSizeDisabledByDefaultAndEnabledWhenSpecified()
        {
            FileStreamOptions defaultOptions = new FileStreamOptions
            {
                Mode = FileMode.AppendAtomic,
                Access = FileAccess.Write,
                Share = FileShare.ReadWrite
            };
            Assert.Equal(0, defaultOptions.BufferSize);

            string filePath = GetTestFilePath();
            using (FileStream fs = new FileStream(filePath, defaultOptions))
            {
                fs.Write("atomic"u8);
                Assert.Equal("atomic", File.ReadAllText(filePath));
            }

            FileStreamOptions bufferedOptions = new FileStreamOptions
            {
                Mode = FileMode.AppendAtomic,
                Access = FileAccess.Write,
                Share = FileShare.ReadWrite,
                BufferSize = 4096
            };
            Assert.Equal(4096, bufferedOptions.BufferSize);

            using (FileStream fs = new FileStream(filePath, bufferedOptions))
            {
                fs.Write("_buffered"u8);
                Assert.Equal("atomic", File.ReadAllText(filePath));
            }

            Assert.Equal("atomic_buffered", File.ReadAllText(filePath));
        }

        [Fact]
        public void Mode()
        {
            Assert.Equal(FileMode.Open, new FileStreamOptions().Mode);

            FileMode[] validValues = Enum.GetValues<FileMode>();

            foreach (var validValue in validValues)
            {
                Assert.Equal(validValue, (new FileStreamOptions { Mode = validValue }).Mode);
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { Mode = validValues.Min() - 1 });
            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { Mode = validValues.Max() + 1 });
        }

        [Fact]
        public void Access()
        {
            Assert.Equal(FileAccess.Read, new FileStreamOptions().Access);

            FileAccess[] validValues = Enum.GetValues<FileAccess>();

            foreach (var validValue in validValues)
            {
                Assert.Equal(validValue, (new FileStreamOptions { Access = validValue }).Access);
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { Access = validValues.Min() - 1 });
            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { Access = validValues.Max() + 1 });
        }

        [Fact]
        public void Share()
        {
            Assert.Equal(FileShare.Read, new FileStreamOptions().Share);

            FileShare[] validValues = Enum.GetValues<FileShare>();

            foreach (var validValue in validValues)
            {
                Assert.Equal(validValue, (new FileStreamOptions { Share = validValue }).Share);
            }

            FileShare all = validValues.Aggregate((x, y) => x | y);
            Assert.Equal(all, (new FileStreamOptions { Share = all }).Share);

            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { Share = validValues.Min() - 1 });
            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { Share = all + 1 });
        }

        [Fact]
        public void Options()
        {
            Assert.Equal(FileOptions.None, new FileStreamOptions().Options);

            FileOptions[] validValues = Enum.GetValues<FileOptions>();

            foreach (var option in validValues)
            {
                Assert.Equal(option, (new FileStreamOptions { Options = option }).Options);
            }

            FileOptions all = validValues.Aggregate((x, y) => x | y);
            Assert.Equal(all, (new FileStreamOptions { Options = all }).Options);

            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { Options = validValues.Min() - 1 });
            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { Options = all + 1 });
        }

        [Fact]
        public void PreallocationSize()
        {
            Assert.Equal(0, new FileStreamOptions().PreallocationSize);

            Assert.Equal(0, new FileStreamOptions { PreallocationSize = 0 }.PreallocationSize);
            Assert.Equal(1, new FileStreamOptions { PreallocationSize = 1 }.PreallocationSize);
            Assert.Equal(123, new FileStreamOptions { PreallocationSize = 123 }.PreallocationSize);

            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { PreallocationSize = -1 });
        }

        [Fact]
        public void BufferSize()
        {
            Assert.Equal(4096, new FileStreamOptions().BufferSize);

            Assert.Equal(0, new FileStreamOptions { BufferSize = 0 }.BufferSize);
            Assert.Equal(1, new FileStreamOptions { BufferSize = 1 }.BufferSize);
            Assert.Equal(123, new FileStreamOptions { BufferSize = 123 }.BufferSize);

            Assert.Throws<ArgumentOutOfRangeException>(() => new FileStreamOptions { BufferSize = -1 });
        }

        public static IEnumerable<object[]> GetSettingsArePropagatedArguments()
        {
            yield return new object[] { FileMode.Create, FileAccess.Write, FileOptions.None };
            yield return new object[] { FileMode.Open, FileAccess.Read, FileOptions.None };
            yield return new object[] { FileMode.Create, FileAccess.ReadWrite, FileOptions.None };

            if (PlatformDetection.IsAsyncFileIOSupported)
            {
                yield return new object[] { FileMode.Create, FileAccess.Write, FileOptions.Asynchronous };
                yield return new object[] { FileMode.Open, FileAccess.Read, FileOptions.Asynchronous };
                yield return new object[] { FileMode.Create, FileAccess.ReadWrite, FileOptions.Asynchronous };
            }
        }

        [Theory]
        [MemberData(nameof(GetSettingsArePropagatedArguments))]
        public void SettingsArePropagated(FileMode mode, FileAccess access, FileOptions fileOptions)
        {
            string filePath = GetTestFilePath();
            if (mode == FileMode.Open)
            {
                File.Create(filePath).Dispose();
            }

            bool canRead = (access & FileAccess.Read) != 0;
            bool canWrite = (access & FileAccess.Write) != 0;
            bool isAsync = (fileOptions & FileOptions.Asynchronous) != 0;

            var options = new FileStreamOptions
            {
                Mode = mode,
                Access = access,
                Options = fileOptions
            };

            Validate(new FileStream(filePath, options), filePath, isAsync, canRead, canWrite);
            Validate(File.Open(filePath, options), filePath, isAsync, canRead, canWrite);
            Validate(new FileInfo(filePath).Open(options), filePath, isAsync, canRead, canWrite);

            if (canWrite)
            {
                Validate((FileStream)new StreamWriter(filePath, options).BaseStream, filePath, isAsync, canRead, canWrite);
                Validate((FileStream)new StreamWriter(filePath, Encoding.UTF8, options).BaseStream, filePath, isAsync, canRead, canWrite);
            }

            if (canRead)
            {
                Validate((FileStream)new StreamReader(filePath, options).BaseStream, filePath, isAsync, canRead, canWrite);
                Validate((FileStream)new StreamReader(filePath, Encoding.UTF8, false, options).BaseStream, filePath, isAsync, canRead, canWrite);
            }

            static void Validate(FileStream fs, string expectedPath, bool expectedAsync, bool expectedCanRead, bool expectedCanWrite)
            {
                using (fs)
                {
                    Assert.Equal(expectedPath, fs.Name);
                    Assert.Equal(expectedAsync && IsAsyncIoSupportedForRegularFiles, fs.IsAsync);
                    Assert.Equal(expectedCanRead, fs.CanRead);
                    Assert.Equal(expectedCanWrite, fs.CanWrite);
                }
            }
        }

        [Fact]
        public void UnixCreateModeDefaultsToNull()
        {
            Assert.Null(new FileStreamOptions().UnixCreateMode);
        }

        [PlatformSpecific(TestPlatforms.Windows)]
        [Fact]
        public void UnixCreateMode_Unsupported()
        {
            Assert.Throws<PlatformNotSupportedException>(() => new FileStreamOptions { UnixCreateMode = null });
            Assert.Throws<PlatformNotSupportedException>(() => new FileStreamOptions { UnixCreateMode = UnixFileMode.None });
            Assert.Throws<PlatformNotSupportedException>(() => new FileStreamOptions { UnixCreateMode = UnixFileMode.UserRead });
        }

        [PlatformSpecific(TestPlatforms.AnyUnix)]
        [Fact]
        public void UnixCreateMode_Supported()
        {
            Assert.Null(new FileStreamOptions { UnixCreateMode = null }.UnixCreateMode);
            Assert.Equal(UnixFileMode.None, new FileStreamOptions { UnixCreateMode = UnixFileMode.None }.UnixCreateMode);
            Assert.Equal(UnixFileMode.UserRead, new FileStreamOptions { UnixCreateMode = UnixFileMode.UserRead }.UnixCreateMode);

            Assert.Throws<ArgumentException>(() => new FileStreamOptions { UnixCreateMode = (UnixFileMode)(1 << 12) });
        }
    }
}
