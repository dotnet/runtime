// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;
using System.IO.Pipes;
using System.Linq;
using Microsoft.Win32.SafeHandles;

namespace System.IO.Tests
{
    public class File_ReadWriteAllBytesAsync : FileSystemTest
    {
        [Fact]
        public async Task NullParametersAsync()
        {
            string path = GetTestFilePath();
            await Assert.ThrowsAsync<ArgumentNullException>("path", async () => await File.WriteAllBytesAsync(null, new byte[0]));
            await Assert.ThrowsAsync<ArgumentNullException>("path", async () => await File.WriteAllBytesAsync(null, ReadOnlyMemory<byte>.Empty));
            await Assert.ThrowsAsync<ArgumentNullException>("bytes", async () => await File.WriteAllBytesAsync(path, null));
            await Assert.ThrowsAsync<ArgumentNullException>("path", async () => await File.ReadAllBytesAsync(null));
        }

        [Fact]
        public async Task InvalidParametersAsync()
        {
            await Assert.ThrowsAsync<ArgumentException>("path", async () => await File.WriteAllBytesAsync(string.Empty, new byte[0]));
            await Assert.ThrowsAsync<ArgumentException>("path", async () => await File.WriteAllBytesAsync(string.Empty, ReadOnlyMemory<byte>.Empty));
            await Assert.ThrowsAsync<ArgumentException>("path", async () => await File.ReadAllBytesAsync(string.Empty));
        }

        [Fact]
        public Task Read_FileNotFoundAsync()
        {
            string path = GetTestFilePath();
            return Assert.ThrowsAsync<FileNotFoundException>(async () => await File.ReadAllBytesAsync(path));
        }

        [Fact]
        public async Task EmptyContentCreatesFileAsync()
        {
            string path = GetTestFilePath();
            await File.WriteAllBytesAsync(path, new byte[0]);
            await File.WriteAllBytesAsync(path, ReadOnlyMemory<byte>.Empty);
            Assert.True(File.Exists(path));
            Assert.Empty(await File.ReadAllTextAsync(path));
            File.Delete(path);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(100)]
        public async Task ValidWriteAsync(int size)
        {
            string path = GetTestFilePath();
            byte[] buffer = Encoding.UTF8.GetBytes(new string('c', size));
            await File.WriteAllBytesAsync(path, buffer);
            Assert.Equal(buffer, await File.ReadAllBytesAsync(path));
            await File.WriteAllBytesAsync(path, buffer.AsMemory());
            Assert.Equal(buffer, await File.ReadAllBytesAsync(path));
            File.Delete(path);
        }

        [Fact]
        public async Task AlreadyCanceledAsync()
        {
            string path = GetTestFilePath();
            CancellationTokenSource source = new CancellationTokenSource();
            CancellationToken token = source.Token;
            source.Cancel();
            Assert.True(File.WriteAllBytesAsync(path, new byte[0], token).IsCanceled);
            Assert.True(File.WriteAllBytesAsync(path, ReadOnlyMemory<byte>.Empty, token).IsCanceled);
            await Assert.ThrowsAsync<TaskCanceledException>(async () => await File.WriteAllBytesAsync(path, new byte[0], token));
            await Assert.ThrowsAsync<TaskCanceledException>(async () => await File.WriteAllBytesAsync(path, ReadOnlyMemory<byte>.Empty, token));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task OverwriteAsync(bool useMemory)
        {
            string path = GetTestFilePath();
            byte[] bytes = Encoding.UTF8.GetBytes(new string('c', 100));
            byte[] overwriteBytes = Encoding.UTF8.GetBytes(new string('b', 50));
            await File.WriteAllBytesAsync(path, bytes);
            if (useMemory)
            {
                await File.WriteAllBytesAsync(path, overwriteBytes);
            }
            else
            {
                await File.WriteAllBytesAsync(path, overwriteBytes);
            }
            Assert.Equal(overwriteBytes, await File.ReadAllBytesAsync(path));
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsFileLockingEnabled))]
        public async Task OpenFile_ThrowsIOExceptionAsync()
        {
            string path = GetTestFilePath();
            byte[] bytes = Encoding.UTF8.GetBytes(new string('c', 100));
            using (File.Create(path))
            {
                await Assert.ThrowsAsync<IOException>(async () => await File.WriteAllBytesAsync(path, bytes));
                await Assert.ThrowsAsync<IOException>(async () => await File.WriteAllBytesAsync(path, bytes.AsMemory()));
                await Assert.ThrowsAsync<IOException>(async () => await File.ReadAllBytesAsync(path));
            }
        }

        /// <summary>
        /// On Unix, modifying a file that is ReadOnly will fail under normal permissions.
        /// If the test is being run under the superuser, however, modification of a ReadOnly
        /// file is allowed. On Windows, modifying a file that is ReadOnly will always fail.
        /// </summary>
        [Fact]
        public async Task WriteToReadOnlyFileAsync()
        {
            string path = GetTestFilePath();
            File.Create(path).Dispose();
            File.SetAttributes(path, FileAttributes.ReadOnly);
            try
            {
                if (PlatformDetection.IsNotWindows && PlatformDetection.IsPrivilegedProcess)
                {
                    await File.WriteAllBytesAsync(path, "text1"u8.ToArray());
                    Assert.Equal("text1"u8.ToArray(), await File.ReadAllBytesAsync(path));

                    await File.WriteAllBytesAsync(path, "text2"u8.ToArray().AsMemory());
                    Assert.Equal("text2"u8.ToArray(), await File.ReadAllBytesAsync(path));
                }
                else
                {
                    await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await File.WriteAllBytesAsync(path, "text"u8.ToArray()));
                    await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await File.WriteAllBytesAsync(path, "text"u8.ToArray().AsMemory()));
                }
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
            }
        }

        [Fact]
        public async Task EmptyFile_ReturnsEmptyArray()
        {
            string path = GetTestFilePath();
            File.Create(path).Dispose();
            Assert.Equal(0, (await File.ReadAllBytesAsync(path)).Length);
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.Linux)]
        [InlineData("/proc/cmdline")]
        [InlineData("/proc/version")]
        [InlineData("/proc/filesystems")]
        public async Task ProcFs_EqualsReadAllText(string path)
        {
            byte[] bytes = null;
            string text = null;

            const int NumTries = 3; // some of these could theoretically change between reads, so allow retries just in case
            for (int i = 1; i <= NumTries; i++)
            {
                try
                {
                    bytes = await File.ReadAllBytesAsync(path);
                    text = await File.ReadAllTextAsync(path);
                    Assert.Equal(text, Encoding.UTF8.GetString(bytes));
                }
                catch when (i < NumTries) { }
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Linux)]
        public async Task ReadAllBytes_ProcFs_Uptime_ContainsTwoNumbers()
        {
            string text = Encoding.UTF8.GetString(await File.ReadAllBytesAsync("/proc/uptime"));
            string[] parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, parts.Length);
            Assert.True(double.TryParse(parts[0].Trim(), out _));
            Assert.True(double.TryParse(parts[1].Trim(), out _));
        }

        [Theory]
        [PlatformSpecific(TestPlatforms.Linux)]
        [InlineData("/proc/meminfo")]
        [InlineData("/proc/stat")]
        [InlineData("/proc/cpuinfo")]
        public async Task ProcFs_NotEmpty(string path)
        {
            Assert.InRange((await File.ReadAllBytesAsync(path)).Length, 1, int.MaxValue);
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)] // DOS device paths (\\.\ and \\?\) are a Windows concept
        public async Task ReadAllBytesAsync_NonSeekableFileStream_InWindows()
        {
            string pipeName = GetNamedPipeServerStreamName();
            string pipePath = Path.GetFullPath($@"\\.\pipe\{pipeName}");

            var namedPipeWriterStream = new NamedPipeServerStream(pipeName, PipeDirection.Out);
            var contentBytes = new byte[] { 1, 2, 3 };

            using (var cts = new CancellationTokenSource())
            {
                Task writingServerTask = WaitConnectionAndWritePipeStreamAsync(namedPipeWriterStream, contentBytes, cts.Token);
                Task<byte[]> readTask = File.ReadAllBytesAsync(pipePath, cts.Token);
                cts.CancelAfter(TimeSpan.FromSeconds(50));

                await writingServerTask;
                byte[] readBytes = await readTask;
                Assert.Equal<byte>(contentBytes, readBytes);
            }

            static async Task WaitConnectionAndWritePipeStreamAsync(NamedPipeServerStream namedPipeWriterStream, byte[] contentBytes, CancellationToken cancellationToken)
            {
                await using (namedPipeWriterStream)
                {
                    await namedPipeWriterStream.WaitForConnectionAsync(cancellationToken);
                    await namedPipeWriterStream.WriteAsync(contentBytes, cancellationToken);
                }
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix & ~TestPlatforms.Browser & ~TestPlatforms.iOS & ~TestPlatforms.tvOS)]
        public async Task ReadAllBytesAsync_NonSeekableFileStream_InUnix()
        {
            // A fifo would create a non-seekable file that can be opened by path,
            // but macOS kqueue doesn't reliably report EOF for a fifo (https://github.com/dotnet/runtime/issues/139100).
            // Use an anonymous pipe instead, with its read end opened by path via /dev/fd/<n>.
            SafeFileHandle.CreateAnonymousPipe(out SafeFileHandle readHandle, out SafeFileHandle writeHandle);

            var contentBytes = new byte[] { 1, 2, 3 };

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));

            try
            {
                Task writeTask = Task.Run(() =>
                {
                    using var fs = new FileStream(writeHandle, FileAccess.Write);
                    foreach (byte content in contentBytes)
                    {
                        fs.WriteByte(content);
                    }
                });

                byte[] readBytes = await File.ReadAllBytesAsync($"/dev/fd/{readHandle.DangerousGetHandle()}", cts.Token);
                Assert.Equal<byte>(contentBytes, readBytes);

                await writeTask;
            }
            finally
            {
                readHandle.Dispose();
                writeHandle.Dispose();
            }
        }

        [Fact]
        public async Task Read_Directory_ThrowsUnauthorizedAccessExceptionAsync()
        {
            string dirPath = GetTestFilePath();
            Directory.CreateDirectory(dirPath);
            await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await File.ReadAllBytesAsync(dirPath));
        }

        [ConditionalFact(typeof(MountHelper), nameof(MountHelper.CanCreateSymbolicLinks))]
        public async Task Read_SymbolicLink_ReadsTargetContentAsync()
        {
            string targetPath = GetTestFilePath();
            string linkPath = GetRandomLinkPath();
            byte[] expected = Enumerable.Range(0, 2000).Select(i => (byte)(i % 251)).ToArray();

            await File.WriteAllBytesAsync(targetPath, expected);
            Assert.True(MountHelper.CreateSymbolicLink(linkPath, targetPath, isDirectory: false));

            Assert.Equal(expected, await File.ReadAllBytesAsync(linkPath));
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.AnyUnix)]
        public async Task Read_DevNull_ReturnsEmptyArrayAsync()
        {
            Assert.Empty(await File.ReadAllBytesAsync("/dev/null"));
        }
    }
}
