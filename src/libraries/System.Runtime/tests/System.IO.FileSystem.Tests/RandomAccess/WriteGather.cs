// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace System.IO.Tests
{
    public class RandomAccess_WriteGather : RandomAccess_Base<long>
    {
        protected override long MethodUnderTest(SafeFileHandle handle, byte[] bytes, long fileOffset)
        {
            RandomAccess.Write(handle, new ReadOnlyMemory<byte>[] { bytes }, fileOffset);
            return bytes?.Length ?? 0;
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public void ThrowsArgumentNullExceptionForNullBuffers(FileOptions options)
        {
            using (SafeFileHandle handle = File.OpenHandle(GetTestFilePath(), FileMode.CreateNew, FileAccess.Write, options: options))
            {
                AssertExtensions.Throws<ArgumentNullException>("buffers", () => RandomAccess.Write(handle, buffers: null, 0));
            }
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public void ThrowsOnReadAccess(FileOptions options)
        {
            using (SafeFileHandle handle = GetHandleToExistingFile(FileAccess.Read, options))
            {
                Assert.Throws<UnauthorizedAccessException>(() => RandomAccess.Write(handle, new ReadOnlyMemory<byte>[] { new byte[1] }, 0));
            }
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public void WriteUsingEmptyBufferReturns(FileOptions options)
        {
            using (SafeFileHandle handle = File.OpenHandle(GetTestFilePath(), FileMode.Create, FileAccess.Write, options: options))
            {
                RandomAccess.Write(handle, new ReadOnlyMemory<byte>[] { Array.Empty<byte>() }, fileOffset: 0);
            }
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public void WriteBeyondEndOfFileExtendsTheFile(FileOptions options)
        {
            string filePath = GetTestFilePath();

            using (SafeFileHandle handle = File.OpenHandle(filePath, FileMode.CreateNew, FileAccess.Write, options: options))
            {
                Assert.Equal(0, RandomAccess.GetLength(handle));
                RandomAccess.Write(handle, new ReadOnlyMemory<byte>[] { new byte[1] { 1 } }, fileOffset: 1);
                Assert.Equal(2, RandomAccess.GetLength(handle));
            }

            Assert.Equal(new byte[] { 0, 1 }, File.ReadAllBytes(filePath));
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public void WritesBytesFromGivenBuffersToGivenFileAtGivenOffset(FileOptions options)
        {
            const int fileSize = 4_001;
            string filePath = GetTestFilePath();
            byte[] content = RandomNumberGenerator.GetBytes(fileSize);

            using (SafeFileHandle handle = File.OpenHandle(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, options))
            {
                long total = 0;

                while (total != fileSize)
                {
                    int firstBufferLength = (int)Math.Min(content.Length - total, fileSize / 4);
                    Memory<byte> buffer_1 = content.AsMemory((int)total, firstBufferLength);
                    Memory<byte> buffer_2 = content.AsMemory((int)total + firstBufferLength);

                    RandomAccess.Write(
                        handle,
                        new ReadOnlyMemory<byte>[]
                        {
                            buffer_1,
                            Array.Empty<byte>(),
                            buffer_2
                        },
                        fileOffset: total);

                    total += buffer_1.Length + buffer_2.Length;
                }
            }

            Assert.Equal(content, File.ReadAllBytes(filePath));
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public void DuplicatedBufferDuplicatesContent(FileOptions options)
        {
            const byte value = 1;
            const int repeatCount = 2;
            string filePath = GetTestFilePath();
            ReadOnlyMemory<byte> buffer = new byte[1] { value };
            List<ReadOnlyMemory<byte>> buffers = Enumerable.Repeat(buffer, repeatCount).ToList();

            using (SafeFileHandle handle = File.OpenHandle(filePath, FileMode.Create, FileAccess.Write, options: options))
            {
                RandomAccess.Write(handle, buffers, fileOffset: 0);
            }

            byte[] actualContent = File.ReadAllBytes(filePath);
            Assert.Equal(repeatCount, actualContent.Length);
            Assert.All(actualContent, actual => Assert.Equal(value, actual));
        }

        [Theory]
        [MemberData(nameof(GetSyncAsyncOptions))]
        public async Task AppendAtomic_IgnoresFileOffsetAndKeepsGatherBuffersContiguous(FileOptions options)
        {
            string filePath = GetTestFilePath();
            File.WriteAllBytes(filePath, "HDR\n"u8);

            using (SafeFileHandle h1 = File.OpenHandle(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, options))
            using (SafeFileHandle h2 = File.OpenHandle(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, options))
            {
                RandomAccess.Write(h1, new ReadOnlyMemory<byte>[] { ReadOnlyMemory<byte>.Empty }, fileOffset: 100);
                RandomAccess.Write(h1, new ReadOnlyMemory<byte>[] { "A1"u8.ToArray(), ReadOnlyMemory<byte>.Empty, "-B1\n"u8.ToArray() }, fileOffset: 0);
                RandomAccess.Write(h2, new ReadOnlyMemory<byte>[] { "A2"u8.ToArray(), "-B2\n"u8.ToArray() }, fileOffset: 500);
            }

            Assert.Equal("HDR\nA1-B1\nA2-B2\n", File.ReadAllText(filePath));

            const int WriterCount = 6;
            const int WritesPerWriter = 40;
            string concurrentPath = GetTestFilePath();

            Task[] writers = new Task[WriterCount];
            for (int w = 0; w < WriterCount; w++)
            {
                int writerId = w;
                writers[w] = Task.Run(() =>
                {
                    using SafeFileHandle handle = File.OpenHandle(concurrentPath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, options);
                    for (int i = 0; i < WritesPerWriter; i++)
                    {
                        ReadOnlyMemory<byte>[] buffers =
                        [
                            Encoding.ASCII.GetBytes($"G{writerId:D2}"),
                            ReadOnlyMemory<byte>.Empty,
                            Encoding.ASCII.GetBytes($"-{i:D3}"),
                            "\n"u8.ToArray()
                        ];
                        RandomAccess.Write(handle, buffers, fileOffset: 0);
                    }
                });
            }

            await Task.WhenAll(writers);

            string[] lines = File.ReadAllLines(concurrentPath);
            Assert.Equal(WriterCount * WritesPerWriter, lines.Length);
            foreach (string line in lines)
            {
                Assert.Equal(7, line.Length);
                Assert.Equal('G', line[0]);
                Assert.Equal('-', line[3]);
            }
        }
    }
}
