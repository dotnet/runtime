// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace System.IO.Tests
{
    // to avoid a lot of code duplication, we reuse FileStream tests
    public class File_OpenHandle : FileStream_ctor_options
    {
        protected override string GetExpectedParamName(string paramName) => paramName;

        protected override FileStream CreateFileStream(string path, FileMode mode) =>
            CreateFileStream(path, mode, mode is FileMode.Append or FileMode.AppendAtomic ? FileAccess.Write : FileAccess.ReadWrite);

        protected override FileStream CreateFileStream(string path, FileMode mode, FileAccess access)
        {
            SafeFileHandle handle = File.OpenHandle(path, mode, access);
            try
            {
                return new FileStream(handle, access);
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        protected override FileStream CreateFileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, FileOptions options)
        {
            SafeFileHandle handle = File.OpenHandle(path, mode, access, share, options);
            try
            {
                return new FileStream(handle, access, bufferSize, (options & FileOptions.Asynchronous) != 0);
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        protected override FileStream CreateFileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, FileOptions options, long preallocationSize)
        {
            SafeFileHandle handle = File.OpenHandle(path, mode, access, share, options, preallocationSize);
            try
            {
                return new FileStream(handle, access, bufferSize, (options & FileOptions.Asynchronous) != 0);
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }

        [ActiveIssue("https://github.com/dotnet/runtime/issues/53432")]
        [Theory, MemberData(nameof(StreamSpecifiers))]
        public override void FileModeAppendExisting(string streamSpecifier)
        {
            _ = streamSpecifier; // to keep the xUnit analyser happy
        }

        [Theory]
        [InlineData(FileOptions.None)]
        [InlineData(FileOptions.Asynchronous)]
        public void SafeFileHandle_IsAsync_ReturnsCorrectInformation_ForRegularFiles(FileOptions options)
        {
            using (var handle = File.OpenHandle(GetTestFilePath(), FileMode.Create, FileAccess.Write, options: options))
            {
                Assert.Equal((options & FileOptions.Asynchronous) != 0 && IsAsyncIoSupportedForRegularFiles, handle.IsAsync);

                // the following code exercises the code path where we don't know FileOptions used for opening the handle
                // and instead we ask the OS about it
                if (IsAsyncIoSupportedForRegularFiles)
                {
                    SafeFileHandle createdFromIntPtr = new SafeFileHandle(handle.DangerousGetHandle(), ownsHandle: false);
                    Assert.Equal((options & FileOptions.Asynchronous) != 0, createdFromIntPtr.IsAsync);
                }
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [SkipOnPlatform(TestPlatforms.Browser, "Pipes are not supported on browser")]
        public void SafeFileHandle_IsAsync_ReturnsCorrectInformation_ForPipes(bool useAsync)
        {
            SafeFileHandle.CreateAnonymousPipe(out SafeFileHandle readHandle, out SafeFileHandle writeHandle, asyncRead: useAsync, asyncWrite: useAsync);

            using (readHandle)
            using (writeHandle)
            {
                Verify(readHandle, useAsync);
                Verify(writeHandle, useAsync);
            }

            static void Verify(SafeFileHandle fileHandle, bool useAsyncIO)
            {
                Assert.Equal(useAsyncIO, fileHandle.IsAsync);
                Assert.Equal(FileHandleType.Pipe, fileHandle.Type);

                // The following code exercises the code path where the information is fetched from OS.
                using SafeFileHandle createdFromIntPtr = new(fileHandle.DangerousGetHandle(), ownsHandle: false);
                Assert.Equal(useAsyncIO, createdFromIntPtr.IsAsync);
                Assert.Equal(FileHandleType.Pipe, createdFromIntPtr.Type);
            }
        }

        [Theory]
        [InlineData(FileOptions.DeleteOnClose)]
        [InlineData(FileOptions.DeleteOnClose | FileOptions.Asynchronous)]
        public void DeleteOnClose_FileDeletedAfterSafeHandleDispose(FileOptions options)
        {
            string path = GetTestFilePath();
            Assert.False(File.Exists(path));
            using (SafeFileHandle sfh = File.OpenHandle(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, options))
            {
                Assert.True(File.Exists(path));
            }
            Assert.False(File.Exists(path));
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)]
        public void PreallocationSizeVeryLargeThrowsCorrectHResult()
        {
            const long VeryLargeFileSize = (long)128 * 1024 * 1024 * 1024 * 1024; // 128TB

            // The largest file size depends on cluster size.
            // See https://learn.microsoft.com/en-us/windows-server/storage/file-server/ntfs-overview#support-for-large-volumes


            const int ERROR_INVALID_PARAMETER = unchecked((int)0x80070057);
            const int ERROR_DISK_FULL = unchecked((int)0x80070070);

            string path = GetTestFilePath();
            if (!IOServices.IsDriveNTFS(Path.GetPathRoot(path)))
            {
                // Skip the test for non-NTFS filesystems
                return;
            }

            if (new DriveInfo(path).TotalFreeSpace >= VeryLargeFileSize)
            {
                // Skip the test if somehow the drive is really big.
                return;
            }

            try
            {
                using (File.OpenHandle(path, mode: FileMode.Create, access: FileAccess.ReadWrite, preallocationSize: VeryLargeFileSize)) { }
                Assert.Fail("File.OpenHandle should throw due to failure to preallocate a very large file.");
            }
            catch (IOException ex)
            {
                // Accept both results since we cannot assume the cluster size of testing volume
                Assert.True(ex.HResult is ERROR_INVALID_PARAMETER or ERROR_DISK_FULL);
            }
        }

        [Theory]
        [InlineData(2)]
        [InlineData(c_DefaultBufferSize)]
        public override void AppendAtomicNonDefaultBufferSizeThrows(int bufferSize)
        {
            // Wrapping a SafeFileHandle in FileStream with an explicit bufferSize allows buffering.
            string filePath = GetTestFilePath();
            using (FileStream fs = CreateFileStream(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, bufferSize))
            {
                fs.WriteByte((byte)'a');
                Assert.Equal(string.Empty, File.ReadAllText(filePath));
                fs.Flush();
                Assert.Equal("a", File.ReadAllText(filePath));
            }
        }

        [Theory]
        [InlineData(FileOptions.None)]
        [InlineData(FileOptions.Asynchronous)]
        public void SafeFileHandle_AppendAtomic_DetectsAppendModeFromRawHandle(FileOptions options)
        {
            string filePath = GetTestFilePath();
            File.WriteAllText(filePath, "prefix_");

            using (SafeFileHandle handle = File.OpenHandle(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, options))
            using (SafeFileHandle rawHandle = new SafeFileHandle(handle.DangerousGetHandle(), ownsHandle: false))
            {
                Assert.Throws<ArgumentException>(() => new FileStream(rawHandle, FileAccess.Read));
                Assert.Throws<ArgumentException>(() => new FileStream(rawHandle, FileAccess.ReadWrite));
                Assert.Throws<NotSupportedException>(() => RandomAccess.SetLength(rawHandle, 0));

                using (FileStream fs = new FileStream(rawHandle, FileAccess.Write))
                {
                    Assert.False(fs.CanRead);
                    Assert.False(fs.CanSeek);
                    Assert.True(fs.CanWrite);
                    Assert.Equal(7, fs.Length);
                    Assert.Equal(7, fs.Position);

                    fs.Write("suffix"u8);
                    // Unbuffered by default on append handles: immediately visible on disk before Flush/Dispose.
                    Assert.Equal("prefix_suffix", File.ReadAllText(filePath));
                    Assert.Equal(13, fs.Length);
                    Assert.Equal(13, fs.Position);
                }
            }
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [SkipOnPlatform(TestPlatforms.Browser, "Async file IO and multi-threading are restricted on browser")]
        public async Task AppendAtomic_ConcurrentStreams_AllWritesPreservedWithoutCorruption(bool useAsync)
        {
            const int writerCount = 8;
            const int recordsPerWriter = 32;

            string filePath = GetTestFilePath();
            string header = "HEADER_LINE\n";
            await File.WriteAllTextAsync(filePath, header);

            Task[] tasks = new Task[writerCount];
            for (int w = 0; w < writerCount; w++)
            {
                int writerId = w;
                tasks[w] = Task.Run(async () =>
                {
                    FileOptions options = useAsync ? FileOptions.Asynchronous : FileOptions.None;
                    using (FileStream fs = new FileStream(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0, options))
                    {
                        for (int r = 0; r < recordsPerWriter; r++)
                        {
                            byte[] record = Encoding.ASCII.GetBytes($"W{writerId:D2}_R{r:D3}_PAYLOAD\n");
                            if (useAsync)
                            {
                                await fs.WriteAsync(record);
                            }
                            else
                            {
                                fs.Write(record);
                            }
                        }
                    }
                });
            }

            await Task.WhenAll(tasks);

            string content = await File.ReadAllTextAsync(filePath);
            Assert.StartsWith(header, content, StringComparison.Ordinal);

            string[] lines = content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(1 + (writerCount * recordsPerWriter), lines.Length);
            Assert.Equal("HEADER_LINE", lines[0]);

            for (int w = 0; w < writerCount; w++)
            {
                for (int r = 0; r < recordsPerWriter; r++)
                {
                    string expected = $"W{w:D2}_R{r:D3}_PAYLOAD";
                    Assert.Contains(expected, lines);
                }
            }
        }
    }
}
