// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace System.IO.Tests
{
    [SkipOnPlatform(TestPlatforms.Browser, "async file IO is not supported on browser")]
    public class RandomAccess_WriteAsync : RandomAccess_Base<ValueTask>
    {
        protected override ValueTask MethodUnderTest(SafeFileHandle handle, byte[] bytes, long fileOffset)
            => RandomAccess.WriteAsync(handle, bytes, fileOffset);

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public async Task TaskAlreadyCanceledAsync(FileOptions options)
        {
            using (SafeFileHandle handle = File.OpenHandle(GetTestFilePath(), FileMode.CreateNew, FileAccess.ReadWrite, options: options))
            {
                CancellationTokenSource cts = GetCancelledTokenSource();
                CancellationToken token = cts.Token;

                Assert.True(RandomAccess.WriteAsync(handle, new byte[1], 0, token).IsCanceled);

                TaskCanceledException ex = await Assert.ThrowsAsync<TaskCanceledException>(() => RandomAccess.WriteAsync(handle, new byte[1], 0, token).AsTask());
                Assert.Equal(token, ex.CancellationToken);
            }
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public async Task ThrowsOnReadAccess(FileOptions options)
        {
            using (SafeFileHandle handle = GetHandleToExistingFile(FileAccess.Read, options))
            {
                await Assert.ThrowsAsync<UnauthorizedAccessException>(async () => await RandomAccess.WriteAsync(handle, new byte[1], 0));
            }
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public async Task WriteUsingEmptyBufferReturnsAsync(FileOptions options)
        {
            using (SafeFileHandle handle = File.OpenHandle(GetTestFilePath(), FileMode.Create, FileAccess.Write, options: options))
            {
                await RandomAccess.WriteAsync(handle, Array.Empty<byte>(), fileOffset: 0);
            }
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public async Task WriteBeyondEndOfFileExtendsTheFileAsync(FileOptions options)
        {
            string filePath = GetTestFilePath();

            using (SafeFileHandle handle = File.OpenHandle(filePath, FileMode.CreateNew, FileAccess.Write, options: options))
            {
                Assert.Equal(0, RandomAccess.GetLength(handle));
                await RandomAccess.WriteAsync(handle, new byte[1] { 1 }, fileOffset: 1);
                Assert.Equal(2, RandomAccess.GetLength(handle));
            }

            Assert.Equal(new byte[] { 0, 1 }, await File.ReadAllBytesAsync(filePath));
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public async Task WritesBytesFromGivenBufferToGivenFileAtGivenOffsetAsync(FileOptions options)
        {
            const int fileSize = 4_001;
            string filePath = GetTestFilePath();
            byte[] content = RandomNumberGenerator.GetBytes(fileSize);

            using (SafeFileHandle handle = File.OpenHandle(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, options))
            {
                int total = 0;

                while (total != fileSize)
                {
                    Memory<byte> buffer = content.AsMemory(total, Math.Min(content.Length - total, fileSize / 4));

                    await RandomAccess.WriteAsync(handle, buffer, fileOffset: total);

                    total += buffer.Length;
                }
            }

            Assert.Equal(content, File.ReadAllBytes(filePath));
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public async Task AppendAtomic_IgnoresFileOffsetAndAppendsAtomicallyAsync(FileOptions options)
        {
            string filePath = GetTestFilePath();
            await File.WriteAllBytesAsync(filePath, "init:"u8.ToArray());

            using (SafeFileHandle handle1 = File.OpenHandle(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, options))
            using (SafeFileHandle handle2 = File.OpenHandle(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, options))
            {
                await RandomAccess.WriteAsync(handle1, ReadOnlyMemory<byte>.Empty, fileOffset: 50);
                await RandomAccess.WriteAsync(handle1, "first,"u8.ToArray(), fileOffset: 0);
                await RandomAccess.WriteAsync(handle2, "second"u8.ToArray(), fileOffset: 1000);

                Assert.Equal(17, RandomAccess.GetLength(handle1));
            }

            Assert.Equal("init:first,second", await File.ReadAllTextAsync(filePath));
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public async Task AppendAtomic_ConcurrentWritesFromMultipleHandles_NoDataLossAsync(FileOptions options)
        {
            const int WriterCount = 8;
            const int WritesPerWriter = 50;
            string filePath = GetTestFilePath();

            Task[] writers = new Task[WriterCount];
            for (int w = 0; w < WriterCount; w++)
            {
                int writerId = w;
                writers[w] = Task.Run(async () =>
                {
                    using SafeFileHandle handle = File.OpenHandle(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, options);
                    for (int i = 0; i < WritesPerWriter; i++)
                    {
                        byte[] line = Encoding.ASCII.GetBytes($"W{writerId:D2}-I{i:D3}\n");
                        await RandomAccess.WriteAsync(handle, line, fileOffset: 0);
                    }
                });
            }

            await Task.WhenAll(writers);

            string[] lines = await File.ReadAllLinesAsync(filePath);
            Assert.Equal(WriterCount * WritesPerWriter, lines.Length);

            int[,] seen = new int[WriterCount, WritesPerWriter];
            foreach (string line in lines)
            {
                Assert.Equal(8, line.Length);
                int w = int.Parse(line.AsSpan(1, 2));
                int i = int.Parse(line.AsSpan(5, 3));
                seen[w, i]++;
            }

            for (int w = 0; w < WriterCount; w++)
            {
                for (int i = 0; i < WritesPerWriter; i++)
                {
                    Assert.Equal(1, seen[w, i]);
                }
            }
        }
    }
}
