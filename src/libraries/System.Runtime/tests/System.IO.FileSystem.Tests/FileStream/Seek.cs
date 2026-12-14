// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.IO.Tests
{
    public class FileStream_Seek : FileSystemTest
    {
        [Theory]
        [InlineData(0)]
        [InlineData(10)]
        public void SeekAppendModifyThrows(int bufferSize)
        {
            string fileName = GetTestFilePath();
            using (FileStream fs = new FileStream(fileName, FileMode.Create))
            {
                fs.Write(TestBuffer, 0, TestBuffer.Length);
            }

            using (FileStream fs = new FileStream(fileName, FileMode.Append, FileAccess.Write, FileShare.Read, bufferSize))
            {
                long length = fs.Length;
                Assert.Throws<IOException>(() => fs.Seek(length - 1, SeekOrigin.Begin));
                Assert.Equal(length, fs.Position);
                Assert.Throws<IOException>(() => fs.Seek(-1, SeekOrigin.Current));
                Assert.Equal(length, fs.Position);
                Assert.Throws<IOException>(() => fs.Seek(-1, SeekOrigin.End));
                Assert.Equal(length, fs.Position);

                Assert.Throws<IOException>(() => fs.Seek(0, SeekOrigin.Begin));
                Assert.Equal(length, fs.Position);
                Assert.Throws<IOException>(() => fs.Seek(-length, SeekOrigin.Current));
                Assert.Equal(length, fs.Position);
                Assert.Throws<IOException>(() => fs.Seek(-length, SeekOrigin.End));
                Assert.Equal(length, fs.Position);

                Assert.Throws<IOException>(() => fs.Position = length - 1);
                Assert.Equal(length, fs.Position);

                fs.Write(TestBuffer);
                Assert.Equal(length, fs.Seek(length, SeekOrigin.Begin));
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(4096)]
        public void SeekAppendAtomicThrows(int bufferSize)
        {
            string fileName = GetTestFilePath();
            File.WriteAllBytes(fileName, TestBuffer);

            using (FileStream fs = new FileStream(fileName, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite, bufferSize))
            {
                Assert.False(fs.CanSeek);
                fs.WriteByte((byte)'x');
                Assert.Throws<NotSupportedException>(() => fs.Seek(0, SeekOrigin.Begin));
                Assert.Throws<NotSupportedException>(() => fs.Seek(0, SeekOrigin.Current));
                Assert.Throws<NotSupportedException>(() => fs.Seek(0, SeekOrigin.End));
                Assert.Equal(TestBuffer.Length + 1, fs.Position);

                if (bufferSize > 1)
                {
                    Assert.Equal(TestBuffer.Length, new FileInfo(fileName).Length);
                }
            }
        }
    }
}
