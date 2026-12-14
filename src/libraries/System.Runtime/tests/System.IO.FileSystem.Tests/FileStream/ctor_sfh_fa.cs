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

        [Fact]
        public void FileAccessWrite()
        {
            using (FileStream fs = new FileStream(GetTestFilePath(), FileMode.Create, FileAccess.Write))
            {
                using (FileStream fsw = CreateFileStream(fs.SafeFileHandle, FileAccess.Write))
                {
                    Assert.False(fsw.CanRead);
                    Assert.Throws<NotSupportedException>(() => fsw.ReadByte());
                    Assert.True(fsw.CanWrite);
                    fsw.WriteByte(0); // should not throw
                    Assert.True(fsw.CanSeek);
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

        [Fact]
        public void FileAccessAppendAtomicHandle()
        {
            string fileName = GetTestFilePath();
            File.WriteAllText(fileName, "start_");

            using (SafeFileHandle handle = File.OpenHandle(fileName, FileMode.AppendAtomic, FileAccess.Write, FileShare.ReadWrite))
            {
                Assert.Throws<ArgumentException>(() => CreateFileStream(handle, FileAccess.Read));
                Assert.Throws<ArgumentException>(() => CreateFileStream(handle, FileAccess.ReadWrite));
                Assert.False(handle.IsClosed);

                using (FileStream fsw = CreateFileStream(handle, FileAccess.Write))
                {
                    Assert.False(fsw.CanRead);
                    Assert.False(fsw.CanSeek);
                    Assert.True(fsw.CanWrite);
                    Assert.Equal(6, fsw.Length);
                    Assert.Equal(6, fsw.Position);

                    Assert.Throws<NotSupportedException>(() => fsw.ReadByte());
                    Assert.Throws<NotSupportedException>(() => fsw.Seek(0, SeekOrigin.Begin));
                    Assert.Throws<NotSupportedException>(() => fsw.Position = 0);
                    Assert.Throws<NotSupportedException>(() => fsw.SetLength(0));

                    fsw.Write("end"u8);
                    Assert.Equal(9, fsw.Length);
                    Assert.Equal(9, fsw.Position);
                }
            }

            Assert.Equal("start_end", File.ReadAllText(fileName));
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
