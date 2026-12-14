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
                Assert.Equal("unbuffered", File.ReadAllText(filePath));
            }
        }

        [Theory]
        [InlineData(2)]
        [InlineData(16)]
        [InlineData(c_DefaultBufferSize)]
        public void AppendAtomicExplicitBufferSizeBuffersUntilFlushOrOverflow(int bufferSize)
        {
            string filePath = GetTestFilePath();
            using (FileStream fs = CreateFileStream(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, bufferSize))
            {
                Assert.False(fs.CanSeek);
                Assert.True(fs.CanWrite);

                fs.WriteByte((byte)'A');
                Assert.Equal(string.Empty, File.ReadAllText(filePath));
                Assert.Equal(1, fs.Length);
                Assert.Equal(1, fs.Position);

                File.AppendAllText(filePath, "0");
                Assert.Equal("0", File.ReadAllText(filePath));
                Assert.Equal(2, fs.Length);
                Assert.Equal(2, fs.Position);

                fs.Flush();
                Assert.Equal("0A", File.ReadAllText(filePath));

                string overflowPayload = new string('B', bufferSize) + "C";
                fs.Write(Text.Encoding.ASCII.GetBytes(overflowPayload));
                Assert.Equal(2 + overflowPayload.Length, fs.Length);
                Assert.Equal(2 + overflowPayload.Length, fs.Position);
            }

            Assert.Equal("0A" + new string('B', bufferSize) + "C", File.ReadAllText(filePath));
        }

        [Theory]
        [InlineData(2)]
        [InlineData(16)]
        [InlineData(c_DefaultBufferSize)]
        public async Task AppendAtomicExplicitBufferSizeAsyncBuffersUntilFlushOrOverflow(int bufferSize)
        {
            string filePath = GetTestFilePath();
            await using (FileStream fs = CreateFileStream(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, bufferSize))
            {
                ValueTask smallWrite = fs.WriteAsync(new byte[] { (byte)'A' });
                Assert.True(smallWrite.IsCompletedSuccessfully);
                await smallWrite;

                Assert.Equal(string.Empty, File.ReadAllText(filePath));
                Assert.Equal(1, fs.Length);
                Assert.Equal(1, fs.Position);

                File.AppendAllText(filePath, "0");
                await fs.FlushAsync();
                Assert.Equal("0A", File.ReadAllText(filePath));

                byte[] largePayload = new byte[bufferSize];
                Array.Fill(largePayload, (byte)'B');
                await fs.WriteAsync(largePayload);
                await fs.WriteAsync(new byte[] { (byte)'C' });
                Assert.Equal("0A" + new string('B', bufferSize), File.ReadAllText(filePath));
            }

            Assert.Equal("0A" + new string('B', bufferSize) + "C", File.ReadAllText(filePath));
        }
    }
}
