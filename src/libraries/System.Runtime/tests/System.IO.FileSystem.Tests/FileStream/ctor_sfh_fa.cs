// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Win32.SafeHandles;
using Xunit;

namespace System.IO.Tests
{
    public class FileStream_ctor_sfh_fa : FileSystemTest
    {
        protected virtual FileStream CreateFileStream(SafeFileHandle handle, FileAccess access)
        {
            return new FileStream(handle, access);
        }

        [Fact]
        public void InvalidHandle_Throws()
        {
            using (var handle = new SafeFileHandle(new IntPtr(-1), ownsHandle: false))
            {
                AssertExtensions.Throws<ArgumentException>("handle", () => CreateFileStream(handle, FileAccess.Read));
            }
        }

        [Fact]
        public void InvalidAccess_Throws()
        {
            using (var handle = File.OpenHandle(GetTestFilePath(), FileMode.Create, FileAccess.Write))
            {
                AssertExtensions.Throws<ArgumentOutOfRangeException>("access", () => CreateFileStream(handle, ~FileAccess.Read));
            }
        }

        [Fact]
        public void InvalidAccess_DoesNotCloseHandle()
        {
            using (var handle = File.OpenHandle(GetTestFilePath(), FileMode.Create, FileAccess.Write))
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => CreateFileStream(handle, ~FileAccess.Read));
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Assert.False(handle.IsClosed);
            }
        }

        [Fact]
        public void FileAccessRead()
        {
            string fileName = GetTestFilePath();

            using (FileStream fs = new FileStream(fileName, FileMode.Create))
            {
                fs.WriteByte(0);
            }

            using (FileStream fs = new FileStream(fileName, FileMode.Open, FileAccess.Read))
            {
                using (FileStream fsr = CreateFileStream(fs.SafeFileHandle, FileAccess.Read))
                {
                    Assert.True(fsr.CanRead);
                    Assert.Equal(0, fsr.ReadByte());
                    Assert.False(fsr.CanWrite);
                    Assert.Throws<NotSupportedException>(() => fsr.WriteByte(0));
                    Assert.True(fsr.CanSeek);
                }
            }
        }

        [Theory]
        [InlineData(FileMode.Create, true)]
        [InlineData(FileMode.Append, true)]
        [InlineData(FileMode.AppendAtomic, false)]
        public void FileAccessWrite(FileMode mode, bool canSeek)
        {
            using (FileStream fs = new FileStream(GetTestFilePath(), mode, FileAccess.Write))
            {
                using (FileStream fsw = CreateFileStream(fs.SafeFileHandle, FileAccess.Write))
                {
                    Assert.False(fsw.CanRead);
                    Assert.Throws<NotSupportedException>(() => fsw.ReadByte());
                    Assert.True(fsw.CanWrite);
                    fsw.WriteByte(0); // should not throw
                    Assert.Equal(canSeek, fsw.CanSeek);
                }
            }
        }

        [Fact]
        public void FileAccessReadWrite()
        {
            string fileName = GetTestFilePath();

            using (FileStream fs = new FileStream(fileName, FileMode.Create))
            {
                fs.WriteByte(0);
            }

            using (FileStream fs = new FileStream(fileName, FileMode.Open, FileAccess.ReadWrite))
            {
                using (FileStream fsrw = CreateFileStream(fs.SafeFileHandle, FileAccess.ReadWrite))
                {
                    Assert.True(fsrw.CanRead);
                    Assert.Equal(0, fsrw.ReadByte());
                    Assert.True(fsrw.CanWrite);
                    fsrw.WriteByte(0); // should not throw
                    Assert.True(fsrw.CanSeek);
                }
            }
        }

        [Fact]
        public void InconsistentFileAccessThrows()
        {
            string fileName = GetTestFilePath();

            using (FileStream fs = new FileStream(fileName, FileMode.Create))
            {
                fs.WriteByte(0);
            }

            using (FileStream fs = new FileStream(fileName, FileMode.Open, FileAccess.Read))
            {
                FileStream fsw = CreateFileStream(fs.SafeFileHandle, FileAccess.Write);
                Assert.False(fsw.CanRead);
                Assert.Throws<NotSupportedException>(() => fsw.ReadByte());
                Assert.True(fsw.CanWrite);
                // doesn't throw due to buffering.
                fsw.WriteByte(0);
                Assert.True(fsw.CanSeek);
                // throws due to FS trying to flush write buffer
                Assert.Throws<UnauthorizedAccessException>(() => fsw.Dispose());
            }

            using (FileStream fs = new FileStream(fileName, FileMode.Open, FileAccess.Write))
            {
                using (FileStream fsr = CreateFileStream(fs.SafeFileHandle, FileAccess.Read))
                {
                    Assert.True(fsr.CanRead);
                    Assert.Throws<UnauthorizedAccessException>(() => fsr.ReadByte());
                    Assert.False(fsr.CanWrite);
                    Assert.Throws<NotSupportedException>(() => fsr.WriteByte(0));
                    Assert.True(fsr.CanSeek);
                }
            }
        }

    }

    public class DerivedFileStream_ctor_sfh_fa : FileSystemTest
    {
        [Fact]
        public void VirtualCanReadWrite_ShouldNotBeCalledDuringCtor()
        {
            using (var fs = File.Create(GetTestFilePath()))
            using (var dfs = new DerivedFileStream(fs.SafeFileHandle, FileAccess.ReadWrite))
            {
                Assert.False(dfs.CanReadCalled);
                Assert.False(dfs.CanWriteCalled);
                Assert.False(dfs.CanSeekCalled);
            }
        }

        [Fact]
        public void DerivedFileStream_AppendAtomic_SupportsLengthAndPositionGetter()
        {
            string filePath = GetTestFilePath();
            File.WriteAllText(filePath, "hello");

            using (SafeFileHandle handle = File.OpenHandle(filePath, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite))
            using (DerivedFileStream dfs = new DerivedFileStream(handle, FileAccess.Write))
            {
                Assert.False(dfs.CanSeek);
                Assert.Equal(5, dfs.Length);
                Assert.Equal(5, dfs.Position);
                dfs.Write("_world"u8);
                Assert.Equal(11, dfs.Length);
                Assert.Equal(11, dfs.Position);
            }

            Assert.Equal("hello_world", File.ReadAllText(filePath));
        }

        [Fact]
        public void DerivedFileStream_AppendAtomic_CannotSeekOrTruncateEvenWithCanSeekOverride()
        {
            string path = GetTestFilePath();
            using (FileStream stream = new SeekableFileStream(path))
            {
                stream.WriteByte(42);

                Assert.Throws<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
                Assert.Throws<NotSupportedException>(() => stream.Position = 0);
                Assert.Throws<NotSupportedException>(() => stream.SetLength(0));
                Assert.Equal(1, stream.Length);
            }

            Assert.Equal(new byte[] { 42 }, File.ReadAllBytes(path));
        }

        private sealed class SeekableFileStream(string path)
            : FileStream(path, FileMode.AppendAtomic, FileAccess.Write, FileShare.None, bufferSize: 16)
        {
            public override bool CanSeek => true;
        }

        private sealed class DerivedFileStream : FileStream
        {
            public DerivedFileStream(SafeFileHandle handle, FileAccess access) : base(handle, access) { }

            public bool CanReadCalled { get; set; }
            public bool CanWriteCalled { get; set; }
            public bool CanSeekCalled { get; set; }

            public override bool CanRead
            {
                get
                {
                    CanReadCalled = true;
                    return base.CanRead;
                }
            }

            public override bool CanWrite
            {
                get
                {
                    CanWriteCalled = true;
                    return base.CanWrite;
                }
            }

            public override bool CanSeek
            {
                get
                {
                    CanSeekCalled = true;
                    return base.CanSeek;
                }
            }
        }
    }
}
