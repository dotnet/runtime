// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Win32.SafeHandles;
using Microsoft.DotNet.RemoteExecutor;
using Xunit;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO.Tests
{
    [Collection(nameof(DisableParallelization))] // make sure no other tests are calling GC.Collect()
    public class FileStream_Dispose : FileSystemTest
    {
        [Fact]
        public void DisposeClosesHandle()
        {
            SafeFileHandle handle;
            using (FileStream fs = new FileStream(GetTestFilePath(), FileMode.Create))
            {
                handle = fs.SafeFileHandle;
            }

            Assert.True(handle.IsClosed);
        }

        private class MyFileStream : FileStream
        {
            public MyFileStream(string path, FileMode mode)
                : base(path, mode)
            { }

            public MyFileStream(SafeFileHandle handle, FileAccess access, Action<bool> disposeMethod) : base(handle, access)
            {
                DisposeMethod = disposeMethod;
            }

            public Action<bool> DisposeMethod { get; set; }

            protected override void Dispose(bool disposing)
            {
                Action<bool> disposeMethod = DisposeMethod;

                if (disposeMethod != null)
                    disposeMethod(disposing);

                base.Dispose(disposing);
            }
        }

        [ConditionalFact(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        public void Dispose_CallsVirtualDisposeTrueArg_ThrowsDuringFlushWriteBuffer_DisposeThrows()
        {
            RemoteExecutor.Invoke(() =>
            {
                string fileName = GetTestFilePath();
                using (FileStream fscreate = new FileStream(fileName, FileMode.Create))
                {
                    fscreate.WriteByte(0);
                }
                bool writeDisposeInvoked = false;
                Action<bool> writeDisposeMethod = _ => writeDisposeInvoked = true;
                using (var fsread = new FileStream(fileName, FileMode.Open, FileAccess.Read))
                {
                    Action act = () => // separate method to avoid JIT lifetime-extension issues
                    {
                        using (var fswrite = new MyFileStream(fsread.SafeFileHandle, FileAccess.Write, writeDisposeMethod))
                        {
                            fswrite.WriteByte(0);

                            // Normal dispose should call Dispose(true). Throws due to FS trying to flush write buffer
                            Assert.Throws<UnauthorizedAccessException>(() => fswrite.Dispose());
                            Assert.True(writeDisposeInvoked, "Expected Dispose(true) to be called from Dispose()");
                            writeDisposeInvoked = false;

                            // Only throws on first Dispose call
                            fswrite.Dispose();
                            Assert.True(writeDisposeInvoked, "Expected Dispose(true) to be called from Dispose()");
                            writeDisposeInvoked = false;
                        }
                        Assert.True(writeDisposeInvoked, "Expected Dispose(true) to be called from Dispose() again");
                        writeDisposeInvoked = false;
                    };
                    act();

                    for (int i = 0; i < 2; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }
                    Assert.False(writeDisposeInvoked, "Expected finalizer to have been suppressed");
                }
            }).Dispose();
        }

        private static bool IsPreciseGcSupportedAndRemoteExecutorSupported => PlatformDetection.IsPreciseGcSupported && RemoteExecutor.IsSupported;

        [ConditionalFact(typeof(FileStream_Dispose), nameof(IsPreciseGcSupportedAndRemoteExecutorSupported))]
        public void NoDispose_CallsVirtualDisposeFalseArg_ThrowsDuringFlushWriteBuffer_FinalizerWontThrow()
        {
            RemoteExecutor.Invoke(() =>
            {
                string fileName = GetTestFilePath();
                using (FileStream fscreate = new FileStream(fileName, FileMode.Create))
                {
                    fscreate.WriteByte(0);
                }
                bool writeDisposeInvoked = false;
                Action<bool> writeDisposeMethod = (disposing) =>
                {
                    writeDisposeInvoked = true;
                    Assert.False(disposing, "Expected false arg to Dispose(bool)");
                };
                using (var fsread = new FileStream(fileName, FileMode.Open, FileAccess.Read))
                {
                    Action act = () => // separate method to avoid JIT lifetime-extension issues
                    {
                        var fswrite = new MyFileStream(fsread.SafeFileHandle, FileAccess.Write, writeDisposeMethod);
                        fswrite.WriteByte(0);
                    };
                    act();

                    // Dispose is not getting called here.
                    // instead, make sure finalizer gets called and doesnt throw exception
                    for (int i = 0; i < 2; i++)
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                    }
                    Assert.True(writeDisposeInvoked, "Expected finalizer to be invoked but not throw exception");
                }
            }).Dispose();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        public void Dispose_CallsVirtualDispose_TrueArg()
        {
            bool disposeInvoked = false;

            Action act = () => // separate method to avoid JIT lifetime-extension issues
            {
                using (MyFileStream fs = new MyFileStream(GetTestFilePath(), FileMode.Create))
                {
                    fs.DisposeMethod = (disposing) =>
                    {
                        disposeInvoked = true;
                        Assert.True(disposing, "Expected true arg to Dispose(bool)");
                    };

                    // Normal dispose should call Dispose(true)
                    fs.Dispose();
                    Assert.True(disposeInvoked, "Expected Dispose(true) to be called from Dispose()");

                    disposeInvoked = false;
                }

                // Second dispose leaving the using should still call dispose
                Assert.True(disposeInvoked, "Expected Dispose(true) to be called from Dispose() again");
                disposeInvoked = false;
            };
            act();

            // Make sure we suppressed finalization
            for (int i = 0; i < 2; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.False(disposeInvoked, "Expected finalizer to have been suppressed");
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported), nameof(PlatformDetection.IsNotBrowser))]
        public void Finalizer_CallsVirtualDispose_FalseArg()
        {
            bool disposeInvoked = false;

            Action act = () => // separate method to avoid JIT lifetime-extension issues
            {
                new MyFileStream(GetTestFilePath(), FileMode.Create)
                {
                    DisposeMethod = (disposing) =>
                    {
                        disposeInvoked = true;
                        Assert.False(disposing, "Expected false arg to Dispose(bool)");
                    }
                };
            };
            act();

            for (int i = 0; i < 2; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.True(disposeInvoked, "Expected finalizer to be invoked and set called");
        }

        [Fact]
        public void DisposeFlushesWriteBuffer()
        {
            string fileName = GetTestFilePath();
            using (FileStream fs = new FileStream(fileName, FileMode.Create))
            {
                fs.Write(TestBuffer, 0, TestBuffer.Length);
            }

            using (FileStream fs = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                byte[] buffer = new byte[TestBuffer.Length];
                Assert.Equal(buffer.Length, fs.Length);
                fs.Read(buffer, 0, buffer.Length);
                Assert.Equal(TestBuffer, buffer);
            }
        }

        [Fact]
        public void DerivedFileStream_PropertiesDontThrow_OnDispose()
        {
            var fs = new DerivedFileStreamAccessingPropertiesOnDispose(GetTestFilePath(), FileMode.Create);
            fs.Dispose();
            fs.VerifyAfterDispose();
        }

        public class DerivedFileStreamWithFinalizer : FileStream
        {
            public static int DisposeTrueCalled = 0;
            public static int DisposeFalseCalled = 0;

            public DerivedFileStreamWithFinalizer(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, FileOptions options)
                : base(path, mode, access, share, bufferSize, options)
            {
            }

            public DerivedFileStreamWithFinalizer(SafeFileHandle handle, FileAccess access, int bufferSize, bool isAsync)
                : base(handle, access, bufferSize, isAsync)
            {
            }

            public DerivedFileStreamWithFinalizer(IntPtr handle, FileAccess access, bool ownsHandle)
#pragma warning disable CS0618 // Type or member is obsolete
                : base(handle, access, ownsHandle)
#pragma warning restore CS0618 // Type or member is obsolete
            {
            }

            ~DerivedFileStreamWithFinalizer() => Dispose(false);

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    DisposeTrueCalled++;
                }
                else
                {
                    DisposeFalseCalled++;
                }

                base.Dispose(disposing);
            }
        }

        public class DerivedFileStreamWithoutFinalizer : FileStream
        {
            public static int DisposeTrueCalled = 0;
            public static int DisposeFalseCalled = 0;

            public DerivedFileStreamWithoutFinalizer(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, FileOptions options)
                : base(path, mode, access, share, bufferSize, options)
            {
            }

            public DerivedFileStreamWithoutFinalizer(SafeFileHandle handle, FileAccess access, int bufferSize, bool isAsync)
                : base(handle, access, bufferSize, isAsync)
            {
            }

            public DerivedFileStreamWithoutFinalizer(IntPtr handle, FileAccess access, bool ownsHandle)
#pragma warning disable CS0618 // Type or member is obsolete
                : base(handle, access, ownsHandle)
#pragma warning restore CS0618 // Type or member is obsolete
            {
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    DisposeTrueCalled++;
                }
                else
                {
                    DisposeFalseCalled++;
                }

                base.Dispose(disposing);
            }
        }

        public sealed class DerivedFileStreamAccessingPropertiesOnDispose : FileStream
        {
            private readonly string _name;
            private bool _disposed;

            public DerivedFileStreamAccessingPropertiesOnDispose(string path, FileMode mode) : base(path, mode, FileAccess.ReadWrite)
            {
                _name = path;
            }

            protected override void Dispose(bool disposing)
            {
                if (!_disposed)
                {
                    Assert.Equal(_name, Name);
                    Assert.False(IsAsync);
                    Assert.True(CanRead);
                    Assert.True(CanSeek);
                    Assert.True(CanWrite);
                    Assert.False(CanTimeout);
                    Assert.Equal(0, Length);
                    Assert.Equal(0, Position);
#pragma warning disable CS0618 // Type or member is obsolete
                    Assert.NotEqual(nint.Zero, Handle);
#pragma warning restore CS0618 // Type or member is obsolete
                    Assert.NotNull(SafeFileHandle);
                    _disposed = true;
                }

                base.Dispose(disposing);
            }

            public void VerifyAfterDispose()
            {
                Assert.True(_disposed, "This method must be called only after the object has been disposed.");
                Assert.Throws<ObjectDisposedException>(() => Length);
                Assert.Throws<ObjectDisposedException>(() => Position);
#pragma warning disable CS0618 // Type or member is obsolete
                Assert.Throws<ObjectDisposedException>(() => Handle);
#pragma warning restore CS0618 // Type or member is obsolete
                Assert.Throws<ObjectDisposedException>(() => SafeFileHandle);
                Assert.False(CanRead);
                Assert.False(CanSeek);
                Assert.False(CanWrite);
                Assert.False(CanTimeout);
            }
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported), nameof(PlatformDetection.IsNotBrowser))]
        public void FinalizeFlushesWriteBuffer()
            => VerifyFlushedBufferOnFinalization(
                filePath => new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, useAsync: false));

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported), nameof(PlatformDetection.IsNotBrowser))]
        public void FinalizeFlushesWriteBufferForDerivedFileStreamWithFinalizerCreatedFromPath()
            => VerifyFlushedBufferOnFinalization(
                filePath => new DerivedFileStreamWithFinalizer(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, FileOptions.None));

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported), nameof(PlatformDetection.IsNotBrowser))]
        public void FinalizeFlushesWriteBufferForDerivedFileStreamWithFinalizerCreatedFromSafeFileHandle()
            => VerifyFlushedBufferOnFinalization(
                filePath => new DerivedFileStreamWithFinalizer(
                    File.OpenHandle(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, FileOptions.None),
                    FileAccess.Write, bufferSize: 4096, isAsync: false));

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported), nameof(PlatformDetection.IsNotBrowser))]
        public void FinalizeFlushesWriteBufferForDerivedFileStreamWithFinalizerCreatedFromIntPtr()
             => VerifyFlushedBufferOnFinalization(
                filePath => new DerivedFileStreamWithFinalizer(
                    File.OpenHandle(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, FileOptions.None).DangerousGetHandle(),
                    FileAccess.Write,
                    ownsHandle: true));

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported), nameof(PlatformDetection.IsNotBrowser))]
        public void FinalizeFlushesWriteBufferForDerivedFileStreamWithoutFinalizerCreatedFromPath()
            => VerifyFlushedBufferOnFinalization(
                filePath => new DerivedFileStreamWithoutFinalizer(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 4096, FileOptions.None));

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported), nameof(PlatformDetection.IsNotBrowser))]
        public void FinalizeFlushesWriteBufferForDerivedFileStreamWithoutFinalizerCreatedFromSafeFileHandle()
            => VerifyFlushedBufferOnFinalization(
                filePath => new DerivedFileStreamWithoutFinalizer(
                    File.OpenHandle(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, FileOptions.None),
                    FileAccess.Write, bufferSize: 4096, isAsync: false));

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported), nameof(PlatformDetection.IsNotBrowser))]
        public void FinalizeFlushesWriteBufferForDerivedFileStreamWithoutFinalizerCreatedFromIntPtr()
             => VerifyFlushedBufferOnFinalization(
                filePath => new DerivedFileStreamWithoutFinalizer(
                    File.OpenHandle(filePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, FileOptions.None).DangerousGetHandle(),
                    FileAccess.Write,
                    ownsHandle: true));

        private void VerifyFlushedBufferOnFinalization(Func<string, FileStream> factory)
        {
            string fileName = GetTestFilePath();

            // use a separate method to be sure that fs isn't rooted at time of GC.
            Func<string, Type> leakFs = filePath =>
            {
                // we must specify useAsync:false, otherwise the finalizer just kicks off an async write.
                FileStream fs = factory(filePath);
                fs.Write(TestBuffer, 0, TestBuffer.Length);
                return fs.GetType();
            };

            int beforeWithFinalizer = DerivedFileStreamWithFinalizer.DisposeFalseCalled;
            int beforeWithoutFinalizer = DerivedFileStreamWithoutFinalizer.DisposeFalseCalled;
            Type type = leakFs(fileName);

            GC.Collect();
            GC.WaitForPendingFinalizers();

            using (FileStream fsr = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                byte[] buffer = new byte[TestBuffer.Length];
                Assert.Equal(buffer.Length, fsr.Length);
                fsr.Read(buffer, 0, buffer.Length);
                Assert.Equal(TestBuffer, buffer);
            }

            if (type == typeof(DerivedFileStreamWithFinalizer))
            {
                // derived type finalizer implicitly calls base type finalizer, hence +2
                Assert.Equal(beforeWithFinalizer + 2, DerivedFileStreamWithFinalizer.DisposeFalseCalled);
                Assert.Equal(0, DerivedFileStreamWithFinalizer.DisposeTrueCalled);
            }
            else if (type == typeof(DerivedFileStreamWithoutFinalizer))
            {
                Assert.Equal(beforeWithoutFinalizer + 1, DerivedFileStreamWithoutFinalizer.DisposeFalseCalled);
                Assert.Equal(0, DerivedFileStreamWithoutFinalizer.DisposeTrueCalled);
            }
        }

        // this type exists so DerivedFileStreamStrategy can be tested as well
        public class DerivedFileStream : FileStream
        {
            public DerivedFileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize, FileOptions options)
                : base(path, mode, access, share, bufferSize, options)
            {
            }
        }

        public static IEnumerable<object[]> GetFileStreamDisposeSuppressesStrategyFinalizationArgs()
        {
            foreach (int bufferSize in new[] { 1, 4096 })
            {
                foreach (FileOptions fileOptions in new[] { FileOptions.Asynchronous, FileOptions.None })
                {
                    yield return new object[] { bufferSize, fileOptions };
                }
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        [MemberData(nameof(GetFileStreamDisposeSuppressesStrategyFinalizationArgs))]
        public Task DisposeSuppressesStrategyFinalization(int bufferSize, FileOptions options)
            => VerifyStrategyFinalization(
                () => new FileStream(GetTestFilePath(), FileMode.Create, FileAccess.Write, FileShare.None, bufferSize, options | FileOptions.DeleteOnClose),
                false);

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        [MemberData(nameof(GetFileStreamDisposeSuppressesStrategyFinalizationArgs))]
        public Task DisposeSuppressesStrategyFinalizationAsync(int bufferSize, FileOptions options)
            => VerifyStrategyFinalization(
                () => new FileStream(GetTestFilePath(), FileMode.Create, FileAccess.Write, FileShare.None, bufferSize, options | FileOptions.DeleteOnClose),
                true);

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        [MemberData(nameof(GetFileStreamDisposeSuppressesStrategyFinalizationArgs))]
        public Task DerivedFileStreamDisposeSuppressesStrategyFinalization(int bufferSize, FileOptions options)
            => VerifyStrategyFinalization(
                () => new DerivedFileStream(GetTestFilePath(), FileMode.Create, FileAccess.Write, FileShare.None, bufferSize, options | FileOptions.DeleteOnClose),
                false);

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        [MemberData(nameof(GetFileStreamDisposeSuppressesStrategyFinalizationArgs))]
        public Task DerivedFileStreamDisposeSuppressesStrategyFinalizationAsync(int bufferSize, FileOptions options)
            => VerifyStrategyFinalization(
                () => new DerivedFileStream(GetTestFilePath(), FileMode.Create, FileAccess.Write, FileShare.None, bufferSize, options | FileOptions.DeleteOnClose),
                true);

        private static async Task VerifyStrategyFinalization(Func<FileStream> factory, bool useAsync)
        {
            WeakReference weakReference = await EnsureFileStreamIsNotRooted(factory, useAsync);
            Assert.True(weakReference.IsAlive);
            GC.Collect();
            Assert.False(weakReference.IsAlive);

            // Must not be inlined: the JIT can keep the FileStream and its strategy reachable (for example in GC spill
            // temps, which are reported as live for the whole method) until the frame that inlined this method returns.
            [MethodImpl(MethodImplOptions.NoInlining)]
            static async Task<WeakReference> EnsureFileStreamIsNotRooted(Func<FileStream> factory, bool useAsync)
            {
                FileStream fs = factory();
                WeakReference weakReference = new WeakReference(
                    (Stream)typeof(FileStream)
                        .GetField("_strategy", Reflection.BindingFlags.NonPublic | Reflection.BindingFlags.Instance)
                        .GetValue(fs),
                    trackResurrection: true);

                Assert.True(weakReference.IsAlive);

                if (useAsync)
                {
                    await fs.DisposeAsync();
                }
                {
                    fs.Dispose();
                }

                return weakReference;
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.IsPreciseGcSupported))]
        [SkipOnPlatform(TestPlatforms.Browser | TestPlatforms.Wasi, "Pipes are not supported on Browser or WASI.")]
        [InlineData(false, false, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, false, true)]
        [InlineData(true, true, true)]
        public void PipeHandlesAreFinalizedWhenNotDisposed(bool asyncRead, bool asyncWrite, bool cancellable)
        {
            (WeakReference<SafeFileHandle> readHandle, WeakReference<SafeFileHandle> writeHandle) = ReadAndWrite(asyncRead, asyncWrite, cancellable);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();

            Assert.False(readHandle.TryGetTarget(out _));
            Assert.False(writeHandle.TryGetTarget(out _));

            // The helper is synchronous on purpose: the continuation of an async helper references the streams
            // until the thread that completed it is done with it, which races with the GC above.
            [MethodImpl(MethodImplOptions.NoInlining)]
            static (WeakReference<SafeFileHandle>, WeakReference<SafeFileHandle>) ReadAndWrite(bool asyncRead, bool asyncWrite, bool cancellable)
            {
                SafeFileHandle.CreateAnonymousPipe(out SafeFileHandle readHandle, out SafeFileHandle writeHandle, asyncRead, asyncWrite);
                FileStream reader = new(readHandle, FileAccess.Read, bufferSize: 0, isAsync: asyncRead);
                FileStream writer = new(writeHandle, FileAccess.Write, bufferSize: 0, isAsync: asyncWrite);

                CancellationToken cancellationToken = default;
                if (cancellable)
                {
                    // The registration makes the reader reachable from the cancellation token source.
                    CancellationTokenSource cts = new();
                    cts.Token.Register(() => reader.Dispose());
                    cancellationToken = cts.Token;
                }

                byte[] buffer = new byte[1];
                Task<int> readTask = reader.ReadAsync(buffer, cancellationToken).AsTask();
                writer.WriteAsync(new byte[] { 42 }).AsTask().Wait();
                Assert.Equal(1, readTask.Result);

                return (new(readHandle, trackResurrection: true), new(writeHandle, trackResurrection: true));
            }
        }
    }
}
