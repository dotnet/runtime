// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading.Tasks;
using Xunit;

namespace System.IO.Tests
{
    public class FileStream_ctor_str_fm_fa_fs_buffer : FileStream_ctor_str_fm_fa_fs
    {
        protected const int c_DefaultBufferSize = 4096;

        protected sealed override FileStream CreateFileStream(string path, FileMode mode, FileAccess access, FileShare share)
        {
            return CreateFileStream(path, mode, access, share, mode == FileMode.AppendAtomic ? 0 : c_DefaultBufferSize);
        }

        protected virtual FileStream CreateFileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize)
        {
            return new FileStream(path, mode, access, share, bufferSize);
        }

        [Fact]
        public void NegativeBufferSizeThrows()
        {
            AssertExtensions.Throws<ArgumentOutOfRangeException>(
                GetExpectedParamName("bufferSize"),
                () => CreateFileStream(GetTestFilePath(), FileMode.Create, FileAccess.ReadWrite, FileShare.Read, -1));
        }

        [Fact]
        public void ZeroBufferSizeDoesNotThrow()
        {
            using (CreateFileStream(GetTestFilePath(), FileMode.Create, FileAccess.ReadWrite, FileShare.Read, 0))
            {
            }
        }

        [Fact]
        public void ValidBufferSize()
        {
            using (FileStream fs = CreateFileStream(GetTestFilePath(), FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite, 64 * 1024))
            { }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void AppendAtomicUnbufferedBufferSizeWritesImmediately(int bufferSize)
        {
            string filePath = GetTestFilePath();
            using (FileStream fs = CreateFileStream(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, bufferSize))
            {
                fs.Write("unbuffered"u8);
                Assert.Equal("unbuffered", ReadAllTextWithWriteSharing(filePath));
            }
        }

        [Fact]
        public void AppendAtomicFlushAppendsAfterAnotherWriter()
        {
            string filePath = GetTestFilePath();
            using (FileStream fs = CreateFileStream(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, bufferSize: 16))
            {
                fs.Write("A"u8);
                using (FileStream other = File.Open(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                {
                    other.Write("0"u8);
                }
                Assert.Equal("0", ReadAllTextWithWriteSharing(filePath));

                fs.Flush();
                Assert.Equal("0A", ReadAllTextWithWriteSharing(filePath));
            }
        }

        [Fact]
        public async Task AppendAtomicFlushAsyncAppendsAfterAnotherWriter()
        {
            string filePath = GetTestFilePath();
            await using (FileStream fs = CreateFileStream(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, bufferSize: 16))
            {
                await fs.WriteAsync("A"u8.ToArray());
                await using (FileStream other = File.Open(filePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
                {
                    await other.WriteAsync("0"u8.ToArray());
                }
                Assert.Equal(1, new FileInfo(filePath).Length);

                await fs.FlushAsync();
                Assert.Equal(2, new FileInfo(filePath).Length);
            }

            Assert.Equal("0A", await File.ReadAllTextAsync(filePath));
        }
    }
}
