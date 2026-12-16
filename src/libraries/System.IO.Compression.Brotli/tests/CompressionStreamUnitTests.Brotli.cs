// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Xunit;

namespace System.IO.Compression
{
    public partial class BrotliStreamUnitTests : CompressionStreamUnitTestBase
    {
        private const string ParallelCompressionSwitch = "System.IO.Compression.Brotli.EnableParallelCompression";
        private const int ParallelCompressionInputLength = 16 * 1024 * 1024;
        private const int ParallelStreamMinimum = 8 * 1024 * 1024;
        private const int ParallelStreamBatchLength = 32 * 1024 * 1024;
        private static byte[]? s_pinnedCompressionTestSource;

        // These child processes use DOTNET_PROCESSOR_COUNT to force an exact topology.
        public static bool IsParallelCompressionTestSupported => RemoteExecutor.IsSupported &&
            PlatformDetection.IsCoreCLR && PlatformDetection.Is64BitProcess &&
            PlatformDetection.IsMultithreadingSupported && !PlatformDetection.IsWasm;

        public override Stream CreateStream(Stream stream, CompressionMode mode) => new BrotliStream(stream, mode);
        public override Stream CreateStream(Stream stream, CompressionMode mode, bool leaveOpen) => new BrotliStream(stream, mode, leaveOpen);
        public override Stream CreateStream(Stream stream, CompressionLevel level) => new BrotliStream(stream, level);
        public override Stream CreateStream(Stream stream, CompressionLevel level, bool leaveOpen) => new BrotliStream(stream, level, leaveOpen);
        public override Stream CreateStream(Stream stream, ZLibCompressionOptions options, bool leaveOpen) =>
            new BrotliStream(stream, options == null ? null : new BrotliCompressionOptions() { Quality = options.CompressionLevel }, leaveOpen);
        public override Stream BaseStream(Stream stream) => ((BrotliStream)stream).BaseStream;

        protected override bool FlushGuaranteesAllDataWritten => false;

        public static IEnumerable<object[]> UncompressedTestFilesBrotli()
        {
            yield return new object[] { Path.Combine("UncompressedTestFiles", "TestDocument.txt") };
            yield return new object[] { Path.Combine("UncompressedTestFiles", "alice29.txt") };
            yield return new object[] { Path.Combine("UncompressedTestFiles", "asyoulik.txt") };
            yield return new object[] { Path.Combine("UncompressedTestFiles", "cp.html") };
            yield return new object[] { Path.Combine("UncompressedTestFiles", "fields.c") };
            yield return new object[] { Path.Combine("UncompressedTestFiles", "lcet10.txt") };
            yield return new object[] { Path.Combine("UncompressedTestFiles", "plrabn12.txt") };
            yield return new object[] { Path.Combine("UncompressedTestFiles", "sum") };
            yield return new object[] { Path.Combine("UncompressedTestFiles", "xargs.1") };
        }

        // The tests are relying on an implementation detail of BrotliStream, using knowledge of its internal buffer size
        // in various test calculations.  Currently the implementation is using the ArrayPool, which will round up to a
        // power-of-2. If the buffer size employed changes (which could also mean that ArrayPool<byte>.Shared starts giving
        // out different array sizes), the tests will need to be tweaked.
        public override int BufferSize => 1 << 16;

        protected override string CompressedTestFile(string uncompressedPath) => Path.Combine("BrotliTestData", Path.GetFileName(uncompressedPath) + ".br");

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Read_InvalidData_ThrowsInvalidDataException(bool async)
        {
            // The Large Window Brotli escape followed by a zero window size is invalid.
            using MemoryStream input = new(new byte[] { 0x11, 0x00 });
            using BrotliStream decompressor = new(input, CompressionMode.Decompress);
            byte[] buffer = new byte[1];

            if (async)
            {
                await Assert.ThrowsAsync<InvalidDataException>(() => decompressor.ReadAsync(buffer, 0, buffer.Length));
            }
            else
            {
                Assert.Throws<InvalidDataException>(() => decompressor.Read(buffer, 0, buffer.Length));
            }
        }

        [Fact]
        [OuterLoop("Test takes ~6 seconds to run")]
        public override void FlushAsync_DuringWriteAsync() { base.FlushAsync_DuringWriteAsync(); }

        [Fact]
        public void InvalidQuality()
        {
            Assert.Throws<ArgumentOutOfRangeException>("quality", () => new BrotliEncoder(-1, 11));
            Assert.Throws<ArgumentOutOfRangeException>("quality", () => new BrotliEncoder(12, 11));
            Assert.Throws<ArgumentOutOfRangeException>("quality", () => BrotliEncoder.TryCompress(new ReadOnlySpan<byte>(), new Span<byte>(), out int bytesWritten, -1, 13));
            Assert.Throws<ArgumentOutOfRangeException>("quality", () => BrotliEncoder.TryCompress(new ReadOnlySpan<byte>(), new Span<byte>(), out int bytesWritten, 12, 13));
        }

        [Fact]
        public void InvalidWindow()
        {
            Assert.Throws<ArgumentOutOfRangeException>("window", () => new BrotliEncoder(10, -1));
            Assert.Throws<ArgumentOutOfRangeException>("window", () => new BrotliEncoder(10, 9));
            Assert.Throws<ArgumentOutOfRangeException>("window", () => new BrotliEncoder(10, 25));
            Assert.Throws<ArgumentOutOfRangeException>("window", () => BrotliEncoder.TryCompress(new ReadOnlySpan<byte>(), new Span<byte>(), out int bytesWritten, 6, -1));
            Assert.Throws<ArgumentOutOfRangeException>("window", () => BrotliEncoder.TryCompress(new ReadOnlySpan<byte>(), new Span<byte>(), out int bytesWritten, 6, 9));
            Assert.Throws<ArgumentOutOfRangeException>("window", () => BrotliEncoder.TryCompress(new ReadOnlySpan<byte>(), new Span<byte>(), out int bytesWritten, 6, 25));
        }

        [Fact]
        public void GetMaxCompressedSize_Basic()
        {
            Assert.Throws<ArgumentOutOfRangeException>("inputSize", () => BrotliEncoder.GetMaxCompressedLength(-1));
            Assert.Throws<ArgumentOutOfRangeException>("inputSize", () => BrotliEncoder.GetMaxCompressedLength(2_146_959_482));
            Assert.InRange(BrotliEncoder.GetMaxCompressedLength(2_146_959_481), 0, int.MaxValue); // 2_146_959_481 produces int.MaxValue
            Assert.Equal(2, BrotliEncoder.GetMaxCompressedLength(0));
        }

        [Fact]
        public void DestinationBufferWithSizeEqualToMaxCompressedLength_ShouldAlwaysSucceed()
        {
            byte[] source = new byte[256000];
            var rng = new Random(1234);
            rng.NextBytes(source);

            int maxLength = BrotliEncoder.GetMaxCompressedLength(source.Length);
            var resultBuffer = new byte[maxLength];

            Assert.True(BrotliEncoder.TryCompress(source, resultBuffer, out int bytesWritten, quality: 5, window: 10));
            Assert.True(maxLength >= bytesWritten);
        }

        [ConditionalFact(nameof(IsParallelCompressionTestSupported))]
        [OuterLoop("Runs quality-11 compression in several child processes")]
        public void ParallelCompression_DefaultOffAndDeterministicAcrossProcessorCounts()
        {
            // Use an uneven partition that takes more than one job per worker on two CPUs.
            const int SourceLength = ParallelCompressionInputLength + 123;
            byte[] serial = CompressRemotely(SourceLength, 2, enabled: false);
            Assert.Equal<byte>(serial, CompressRemotely(SourceLength, 2, enabled: null));
            Assert.Equal<byte>(serial, CompressRemotely(SourceLength, 1, enabled: true));

            bool supportsStreamOffset = NativeBrotliSupportsStreamOffset();
            byte[] compressed = CompressRemotely(SourceLength, 2, enabled: true);
            AssertParallelOrSerialOutput(supportsStreamOffset, serial, compressed);
            Assert.Equal<byte>(compressed, CompressRemotely(SourceLength, 12, enabled: true));

            Assert.Equal<byte>(
                CompressRemotely(SourceLength, 2, enabled: false, quality: 4),
                CompressRemotely(SourceLength, 2, enabled: true, quality: 4));
        }

        [ConditionalTheory(nameof(IsParallelCompressionTestSupported))]
        [OuterLoop("Checks chunk boundaries by compressing large inputs at quality 11")]
        [InlineData(ParallelCompressionInputLength - 1, 0)]
        [InlineData(ParallelCompressionInputLength, 4)]
        [InlineData(ParallelCompressionInputLength + 123, 4)]
        [InlineData(32 * 1024 * 1024, 4)]
        [InlineData((32 * 1024 * 1024) + 1, 9)]
        public void ParallelCompression_UsesExpectedLayout(int sourceLength, int expectedChunkCount)
        {
            byte[] compressed = CompressRemotely(sourceLength, 4, enabled: true);
            byte[] source = CreateParallelCompressionInput(sourceLength);
            if (expectedChunkCount > 0 && NativeBrotliSupportsStreamOffset())
            {
                AssertStartsWithFlushedChunk(source.AsSpan(0, sourceLength / expectedChunkCount), compressed);
            }
            else
            {
                Assert.Equal<byte>(CompressRemotely(sourceLength, 4, enabled: false), compressed);
            }

            AssertRoundTrips(source, compressed);
        }

        [ConditionalTheory(nameof(IsParallelCompressionTestSupported))]
        [OuterLoop("Runs quality-11 compression in child processes")]
        [InlineData(0, true, 4, 0)]
        [InlineData(ParallelStreamMinimum - 1, true, 4, 0)]
        [InlineData(ParallelStreamMinimum, true, 4, 2)]
        [InlineData(ParallelStreamMinimum + 123, true, 2, 2)]
        [InlineData(ParallelStreamMinimum, true, 1, 0)]
        [InlineData(ParallelStreamMinimum, null, 4, 0)]
        public void ParallelCompression_StreamUsesExpectedLayout(int sourceLength, bool? enabled, int processorCount, int expectedChunkCount)
        {
            RemoteExecutor.Invoke(static async (length, setting, chunks) =>
            {
                if (setting != "default")
                {
                    AppContext.SetSwitch(ParallelCompressionSwitch, bool.Parse(setting));
                }

                int chunkCount = int.Parse(chunks, CultureInfo.InvariantCulture);
                int size = int.Parse(length, CultureInfo.InvariantCulture);
                byte[] source = size == 0 ? [] : CreateParallelCompressionInput(size);
                bool parallel = chunkCount > 0 && NativeBrotliSupportsStreamOffset();
                using var output = new MemoryStream();
                using (var stream = new BrotliStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
                {
                    stream.Write(source);
                    if (parallel)
                    {
                        AssertStartsWithFlushedChunk(source.AsSpan(0, size / chunkCount),
                            output.GetBuffer().AsSpan(0, (int)output.Length));
                    }
                }

                byte[] compressed = output.ToArray();
                AssertRoundTrips(source, compressed);
                if (!parallel)
                {
                    using var serial = new MemoryStream();
                    await using (var stream = new BrotliStream(serial, CompressionLevel.SmallestSize, leaveOpen: true))
                    {
                        await stream.WriteAsync(source);
                    }

                    Assert.Equal<byte>(serial.ToArray(), compressed);
                }
            }, sourceLength.ToString(CultureInfo.InvariantCulture), enabled?.ToString() ?? "default",
                expectedChunkCount.ToString(CultureInfo.InvariantCulture), ParallelCompressionOptions(processorCount)).Dispose();
        }

        [ConditionalTheory(nameof(IsParallelCompressionTestSupported))]
        [OuterLoop("Encodes multiple 32 MiB batches at quality 11")]
        [InlineData(false)]
        [InlineData(true)]
        public void ParallelCompression_StreamFinishesMultipleBatches(bool asyncTail)
        {
            RemoteExecutor.Invoke(static async (tail) =>
            {
                AppContext.SetSwitch(ParallelCompressionSwitch, true);
                bool hasTail = bool.Parse(tail);
                const int PrefixLength = 2 * ParallelStreamBatchLength;
                byte[] source = CreateParallelCompressionInput(PrefixLength + (hasTail ? 123 : 0));
                for (int i = 0; i < source.Length; i += 8 * 1024 * 1024)
                {
                    source[i] ^= (byte)(1 + i / (8 * 1024 * 1024));
                }

                using var output = new MemoryStream();
                await using (var stream = new BrotliStream(output, new BrotliCompressionOptions { Quality = 11, WindowLog2 = 22 }, leaveOpen: true))
                {
                    if (hasTail)
                    {
                        stream.Write(source.AsSpan(0, ParallelStreamBatchLength));
                        stream.Flush();
                        // Pre-cancellation must not consume input or switch the continuation to serial.
                        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                            stream.WriteAsync(source.AsMemory(ParallelStreamBatchLength), new CancellationToken(canceled: true)).AsTask());
                        stream.Write(source.AsSpan(ParallelStreamBatchLength, ParallelStreamBatchLength));
                        await stream.FlushAsync();
                    }
                    else
                    {
                        // A single large write is split into bounded batches too.
                        stream.Write(source);
                    }

                    if (NativeBrotliSupportsStreamOffset())
                    {
                        AssertRoundTrips(source.AsSpan(0, PrefixLength), output.GetBuffer().AsSpan(0, (int)output.Length),
                            expectedStatus: OperationStatus.NeedMoreData);
                    }

                    if (hasTail)
                    {
                        await stream.WriteAsync(source.AsMemory(PrefixLength));
                    }
                }

                AssertRoundTrips(source, output.ToArray());
            }, asyncTail.ToString(), ParallelCompressionOptions(4)).Dispose();
        }

        [ConditionalFact(nameof(IsParallelCompressionTestSupported))]
        [OuterLoop("Runs quality-11 compression before injecting a destination failure")]
        public void ParallelCompression_StreamDestinationFailureDoesNotFinishPartialBatch()
        {
            RemoteExecutor.Invoke(static () =>
            {
                if (!NativeBrotliSupportsStreamOffset())
                {
                    return;
                }

                AppContext.SetSwitch(ParallelCompressionSwitch, true);
                using var output = new ThrowsAfterNWritesStream(writesAllowedBeforeThrow: 1);
                byte[] source = CreateParallelCompressionInput(ParallelStreamMinimum);
                int partialLength;
                using (var stream = new BrotliStream(output, CompressionLevel.SmallestSize, leaveOpen: true))
                {
                    Assert.Throws<IOException>(() => stream.Write(source));
                    Assert.True(output.DidThrow);
                    partialLength = (int)output.Length;
                    AssertStartsWithFlushedChunk(source.AsSpan(0, source.Length / 2), output.GetBuffer().AsSpan(0, partialLength));
                    output.StopThrowing();
                    Assert.Throws<InvalidOperationException>(() => stream.WriteByte(0));
                }

                Assert.Equal(partialLength, output.Length);
            }, ParallelCompressionOptions(4)).Dispose();
        }

        [ConditionalFact(nameof(IsParallelCompressionTestSupported))]
        public void ParallelCompression_LegacyAndTightDestinations()
        {
            using TempFile serialFile = TempFile.Create(CompressRemotely(ParallelCompressionInputLength, 2, enabled: false));
            RemoteExecutor.Invoke(static serialPath =>
            {
                AppContext.SetSwitch(ParallelCompressionSwitch, true);
                byte[] source = CreateParallelCompressionInput(ParallelCompressionInputLength);
                byte[] serial = File.ReadAllBytes(serialPath);
                byte[] oversizedDestination = new byte[BrotliEncoder.GetMaxCompressedLength(source.Length) + (64 * 1024)];
                Assert.Throws<ArgumentOutOfRangeException>("quality", () =>
                    BrotliEncoder.TryCompress(source, oversizedDestination, out _, quality: 12, window: 25));
                Assert.Throws<ArgumentOutOfRangeException>("window", () =>
                    BrotliEncoder.TryCompress(source, oversizedDestination, out _, quality: 11, window: 25));

                bool supportsStreamOffset = NativeBrotliSupportsStreamOffset();
                byte[] compressed = CompressAtLegacyCapacity(source);
                AssertParallelOrSerialOutput(supportsStreamOffset, serial, compressed);
                AssertRoundTrips(source, compressed);
                AssertCompressionFitsExactly(source, compressed);

                const byte Sentinel = 0xCC;
                oversizedDestination.AsSpan().Fill(Sentinel);
                Assert.True(BrotliEncoder.TryCompress(source, oversizedDestination, out int bytesWritten, quality: 11, window: 22));
                Assert.Equal(compressed.Length, bytesWritten);
                Assert.True(oversizedDestination.AsSpan(0, bytesWritten).SequenceEqual(compressed));
                Assert.Equal(-1, oversizedDestination.AsSpan(bytesWritten).IndexOfAnyExcept(Sentinel));

                // When parallel compression is supported this capacity only fits the serial retry.
                AssertCompressionFitsExactly(source, serial);
                Assert.False(BrotliEncoder.TryCompress(source, new byte[serial.Length - 1], out bytesWritten, quality: 11, window: 22));
                Assert.Equal(0, bytesWritten);
                Assert.False(BrotliEncoder.TryCompress(source, Span<byte>.Empty, out bytesWritten, quality: 11, window: 22));
                Assert.Equal(0, bytesWritten);
            }, serialFile.Path, ParallelCompressionOptions(2)).Dispose();
        }

        [ConditionalFact(nameof(IsParallelCompressionTestSupported))]
        [OuterLoop("Compresses 16 MiB of incompressible data at quality 11")]
        public void ParallelCompression_IncompressibleInputFitsLegacyBound()
        {
            RemoteExecutor.Invoke(static () =>
            {
                AppContext.SetSwitch(ParallelCompressionSwitch, true);
                byte[] source = new byte[ParallelCompressionInputLength];
                new Random(42).NextBytes(source);

                byte[] compressed = CompressAtLegacyCapacity(source);
                Assert.True(compressed.Length >= source.Length - (64 * 1024));
                AssertRoundTrips(source, compressed);
            }, ParallelCompressionOptions(4)).Dispose();
        }

        [ConditionalFact(nameof(IsParallelCompressionTestSupported))]
        public void ParallelCompression_OverlappingBuffersStaySerial()
        {
            using TempFile serialFile = TempFile.Create(CompressRemotely(ParallelCompressionInputLength, 2, enabled: false));
            RemoteExecutor.Invoke(static serialPath =>
            {
                AppContext.SetSwitch(ParallelCompressionSwitch, true);
                byte[] expected = File.ReadAllBytes(serialPath);
                byte[] buffer = new byte[ParallelCompressionInputLength + 1];
                Span<byte> source = buffer.AsSpan(1);
                FillParallelCompressionInput(source);

                // The original one-shot encoder can write this short output behind the input it has read.
                Assert.True(BrotliEncoder.TryCompress(
                    source, buffer.AsSpan(0, ParallelCompressionInputLength), out int bytesWritten, quality: 11, window: 22));
                Assert.Equal<byte>(expected, buffer.AsSpan(0, bytesWritten).ToArray());
            }, serialFile.Path, ParallelCompressionOptions(2)).Dispose();
        }

        [ConditionalTheory(nameof(IsParallelCompressionTestSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public void ParallelCompression_ConcurrentCalls(bool throwOnWait)
        {
            using TempFile serialFile = TempFile.Create(CompressRemotely(ParallelCompressionInputLength + 123, 2, enabled: false));
            RemoteExecutor.Invoke(static (serialPath, throwOnWaitString) =>
            {
                AppContext.SetSwitch(ParallelCompressionSwitch, true);
                Assert.Equal(2, Environment.ProcessorCount);
                bool failWait = bool.Parse(throwOnWaitString);
                byte[] serial = File.ReadAllBytes(serialPath);

                if (!NativeBrotliSupportsStreamOffset())
                {
                    byte[] serialSource = CreateParallelCompressionInput(ParallelCompressionInputLength + 123);
                    byte[] compressed = CompressAtLegacyCapacity(serialSource);
                    Assert.Equal<byte>(serial, compressed);
                    AssertRoundTrips(serialSource, compressed);
                    return;
                }

                // Keep the source independently pinned and rooted for the child process, even
                // if a regressing encoder returns before its worker has finished reading it.
                s_pinnedCompressionTestSource = GC.AllocateArray<byte>(ParallelCompressionInputLength + 123, pinned: true);
                byte[] source = s_pinnedCompressionTestSource;
                FillParallelCompressionInput(source);

                TimeSpan timeout = TimeSpan.FromMinutes(3);
                using var workerParked = new ManualResetEventSlim();
                using var releaseWorker = new ManualResetEventSlim();
                var context = new ThrowOnCompressionWaitContext(workerParked);
                byte[]? parallel = null;
                Exception? failure = null;
                var caller = new Thread(() =>
                {
                    if (failWait)
                    {
                        SynchronizationContext.SetSynchronizationContext(context);
                    }

                    try
                    {
                        parallel = CompressAtLegacyCapacity(source);
                    }
                    catch (Exception exception)
                    {
                        failure = exception;
                    }
                    finally
                    {
                        SynchronizationContext.SetSynchronizationContext(null);
                    }
                }) { IsBackground = true };

                int workerId = 0;
                int sawAdditionalWorker = 0;
                int workerTimedOut = 0;
                using var listener = new CompressionBufferRentListener(() =>
                {
                    if (Thread.CurrentThread == caller)
                    {
                        // Wait without routing through the test's SynchronizationContext.
                        SpinWait.SpinUntil(() => workerParked.IsSet, timeout);
                    }
                    else if (Thread.CurrentThread.IsThreadPoolThread)
                    {
                        int id = Environment.CurrentManagedThreadId;
                        int existingWorker = Interlocked.CompareExchange(ref workerId, id, 0);
                        if (existingWorker == 0)
                        {
                            workerParked.Set();
                            if (!releaseWorker.Wait(timeout))
                            {
                                Volatile.Write(ref workerTimedOut, 1);
                            }
                        }
                        else if (existingWorker != id && !releaseWorker.IsSet)
                        {
                            Volatile.Write(ref sawAdditionalWorker, 1);
                        }
                    }
                });

                caller.Start();
                try
                {
                    Assert.True(workerParked.Wait(timeout), "The compression worker did not reach the barrier.");
                    if (failWait)
                    {
                        Assert.True(SpinWait.SpinUntil(
                            () => !caller.IsAlive || (context.WaitCount > 0 && (caller.ThreadState & ThreadState.WaitSleepJoin) != 0),
                            timeout), "The caller did not drain its worker after the wait threw.");
                    }

                    Assert.True(caller.IsAlive, "The caller returned while its worker was still parked.");
                    byte[] competing = CompressAtLegacyCapacity(source);
                    Assert.Equal<byte>(serial, competing);
                    AssertRoundTrips(source, competing);
                    Assert.Equal(0, Volatile.Read(ref sawAdditionalWorker));
                    Assert.True(caller.IsAlive, "The parallel lease was released before the worker left.");
                }
                finally
                {
                    releaseWorker.Set();
                    Assert.True(caller.Join(timeout), "The caller did not return after its worker was released.");
                }

                Assert.Equal(0, Volatile.Read(ref workerTimedOut));
                if (failWait)
                {
                    Assert.Same(context.Failure, failure);
                    Assert.Equal(1, context.WaitCount);
                    // The lease must also be reusable after an exceptional exit.
                    parallel = CompressAtLegacyCapacity(source);
                }
                else
                {
                    Assert.Null(failure);
                }

                byte[] completed = Assert.IsType<byte[]>(parallel);
                Assert.True(completed.Length > serial.Length);
                AssertRoundTrips(source, completed);
            }, serialFile.Path, throwOnWait.ToString(), ParallelCompressionOptions(2)).Dispose();
        }

        [ConditionalTheory(nameof(IsParallelCompressionTestSupported))]
        [InlineData(false)]
        [InlineData(true)]
        public void ParallelCompression_MakesProgressFromOnlyThreadPoolWorker(bool tightDestination)
        {
            using TempFile serialFile = TempFile.Create(CompressRemotely(ParallelCompressionInputLength, 2, enabled: false));
            RemoteInvokeOptions options = ParallelCompressionOptions(2);
            options.StartInfo.EnvironmentVariables["DOTNET_ThreadPool_UseWindowsThreadPool"] = "0";

            RemoteExecutor.Invoke(static (serialPath, tightDestinationString) =>
            {
                AppContext.SetSwitch(ParallelCompressionSwitch, true);
                Assert.Equal(2, Environment.ProcessorCount);
                bool supportsStreamOffset = NativeBrotliSupportsStreamOffset();
                ThreadPool.GetMinThreads(out int minWorkers, out int minCompletionPorts);
                ThreadPool.GetMaxThreads(out int maxWorkers, out int maxCompletionPorts);
                Assert.True(ThreadPool.SetMinThreads(1, minCompletionPorts));
                Assert.True(ThreadPool.SetMaxThreads(1, maxCompletionPorts));

                try
                {
                    Task compressionTask = Task.Run(() =>
                    {
                        byte[] source = CreateParallelCompressionInput(ParallelCompressionInputLength);
                        byte[] serial = File.ReadAllBytes(serialPath);
                        if (bool.Parse(tightDestinationString))
                        {
                            AssertCompressionFitsExactly(source, serial);
                        }
                        else
                        {
                            byte[] compressed = CompressAtLegacyCapacity(source);
                            AssertParallelOrSerialOutput(supportsStreamOffset, serial, compressed);
                            AssertRoundTrips(source, compressed);
                        }
                    });

                    Assert.True(compressionTask.Wait(TimeSpan.FromMinutes(3)), "Compression did not complete on the sole ThreadPool worker.");
                }
                finally
                {
                    Assert.True(ThreadPool.SetMaxThreads(maxWorkers, maxCompletionPorts));
                    Assert.True(ThreadPool.SetMinThreads(minWorkers, minCompletionPorts));
                }
            }, serialFile.Path, tightDestination.ToString(), options).Dispose();
        }

        private static byte[] CompressRemotely(int sourceLength, int processorCount, bool? enabled, int quality = 11)
        {
            using TempFile result = TempFile.Create();
            RemoteExecutor.Invoke(static (outputPath, lengthString, qualityString, switchSetting) =>
            {
                if (switchSetting != "default")
                {
                    AppContext.SetSwitch(ParallelCompressionSwitch, bool.Parse(switchSetting));
                }

                Assert.Equal(Environment.GetEnvironmentVariable("DOTNET_PROCESSOR_COUNT"), Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture));
                byte[] source = CreateParallelCompressionInput(int.Parse(lengthString, CultureInfo.InvariantCulture));
                File.WriteAllBytes(outputPath, CompressAtLegacyCapacity(source, int.Parse(qualityString, CultureInfo.InvariantCulture)));
            }, result.Path, sourceLength.ToString(CultureInfo.InvariantCulture), quality.ToString(CultureInfo.InvariantCulture),
                enabled?.ToString() ?? "default", ParallelCompressionOptions(processorCount)).Dispose();
            return File.ReadAllBytes(result.Path);
        }

        private static RemoteInvokeOptions ParallelCompressionOptions(int processorCount)
        {
            var options = new RemoteInvokeOptions { TimeOut = 240_000 };
            options.StartInfo.EnvironmentVariables["DOTNET_PROCESSOR_COUNT"] = processorCount.ToString(CultureInfo.InvariantCulture);
            return options;
        }

        private static byte[] CompressAtLegacyCapacity(byte[] source, int quality = 11)
        {
            int capacity = BrotliEncoder.GetMaxCompressedLength(source.Length);
            byte[] destination = new byte[capacity + 2];
            const byte Sentinel = 0xCC;
            destination[0] = destination[^1] = Sentinel;

            Assert.True(BrotliEncoder.TryCompress(source, destination.AsSpan(1, capacity), out int bytesWritten, quality, window: 22));
            Assert.InRange(bytesWritten, 1, capacity);
            Assert.Equal(Sentinel, destination[0]);
            Assert.Equal(Sentinel, destination[^1]);
            return destination.AsSpan(1, bytesWritten).ToArray();
        }

        private static void AssertParallelOrSerialOutput(bool supportsStreamOffset, byte[] serial, byte[] compressed)
        {
            if (supportsStreamOffset)
            {
                Assert.True(compressed.Length > serial.Length, "Independent chunks must each encode the repeated input pattern.");
            }
            else
            {
                Assert.Equal<byte>(serial, compressed);
            }
        }

        private static bool NativeBrotliSupportsStreamOffset()
        {
            // Query the native encoder directly; output equality must not hide a managed dispatch regression.
            const int StreamOffset = 9; // BROTLI_PARAM_STREAM_OFFSET
            using SafeNativeEncoderHandle state = NativeMethods.BrotliEncoderCreateInstance(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            Assert.False(state.IsInvalid, "Could not create a native Brotli encoder to probe stream offsets.");
            return NativeMethods.BrotliEncoderSetParameter(state, StreamOffset, 1) != 0;
        }

        private static unsafe void AssertStartsWithFlushedChunk(ReadOnlySpan<byte> source, ReadOnlySpan<byte> compressed)
        {
            // A standalone FLUSH of the first range includes the header and ends at the
            // first continuation boundary, regardless of which worker encodes the range.
            const int Quality = 1;
            const int Window = 2;
            const int Flush = 1;
            using SafeNativeEncoderHandle state = NativeMethods.BrotliEncoderCreateInstance(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            Assert.False(state.IsInvalid);
            Assert.NotEqual(0, NativeMethods.BrotliEncoderSetParameter(state, Quality, 11));
            Assert.NotEqual(0, NativeMethods.BrotliEncoderSetParameter(state, Window, 22));

            byte[] expected = new byte[BrotliEncoder.GetMaxCompressedLength(source.Length) + 32];
            nuint availableInput = (nuint)source.Length, availableOutput = (nuint)expected.Length;
            fixed (byte* input = source, output = expected)
            {
                byte* nextInput = input, nextOutput = output;
                Assert.NotEqual(0, NativeMethods.BrotliEncoderCompressStream(state, Flush, ref availableInput,
                    &nextInput, ref availableOutput, &nextOutput, out nuint totalOutput));
                Assert.Equal((nuint)0, availableInput);
                Assert.InRange((int)totalOutput, 1, expected.Length - 1);
                Assert.Equal(totalOutput, (nuint)expected.Length - availableOutput);
                Assert.True(compressed.StartsWith(expected.AsSpan(0, (int)totalOutput)),
                    "The stream does not start with the expected flushed chunk.");
            }
        }

        private static void AssertCompressionFitsExactly(byte[] source, byte[] expected)
        {
            byte[] destination = new byte[expected.Length];
            Assert.True(BrotliEncoder.TryCompress(source, destination, out int bytesWritten, quality: 11, window: 22));
            Assert.Equal(expected.Length, bytesWritten);
            Assert.Equal<byte>(expected, destination);
        }

        private static byte[] CreateParallelCompressionInput(int length)
        {
            byte[] source = new byte[length];
            FillParallelCompressionInput(source);
            return source;
        }

        private static void FillParallelCompressionInput(Span<byte> source)
        {
            // Repetition makes one-shot output smaller. Each independent chunk still needs
            // to encode a full copy of the pattern, exercising pooled output growth.
            ReadOnlySpan<byte> pattern = source.Slice(0, 96 * 1024);
            new Random(42).NextBytes(source.Slice(0, pattern.Length));
            for (int i = pattern.Length; i < source.Length; i += pattern.Length)
            {
                pattern.Slice(0, Math.Min(pattern.Length, source.Length - i)).CopyTo(source.Slice(i));
            }
        }

        private static void AssertRoundTrips(ReadOnlySpan<byte> source, ReadOnlySpan<byte> compressed,
            OperationStatus expectedStatus = OperationStatus.Done)
        {
            using BrotliDecoder decoder = default;
            byte[] decoded = new byte[source.Length + 1];
            Assert.Equal(expectedStatus, decoder.Decompress(compressed, decoded, out int consumed, out int written));
            Assert.Equal(compressed.Length, consumed);
            Assert.Equal(source.Length, written);
            Assert.True(source.SequenceEqual(decoded.AsSpan(0, written)));
        }

        private static partial class NativeMethods
        {
            private const string CompressionNative = "System.IO.Compression.Native";

            [LibraryImport(CompressionNative)]
            internal static partial SafeNativeEncoderHandle BrotliEncoderCreateInstance(IntPtr allocFunc, IntPtr freeFunc, IntPtr opaque);

            [LibraryImport(CompressionNative)]
            internal static partial int BrotliEncoderSetParameter(SafeNativeEncoderHandle state, int parameter, uint value);

            [LibraryImport(CompressionNative)]
            internal static unsafe partial int BrotliEncoderCompressStream(SafeNativeEncoderHandle state, int operation,
                ref nuint availableIn, byte** nextIn, ref nuint availableOut, byte** nextOut, out nuint totalOut);

            [LibraryImport(CompressionNative)]
            internal static partial void BrotliEncoderDestroyInstance(IntPtr state);
        }

        private sealed class SafeNativeEncoderHandle : SafeHandle
        {
            public SafeNativeEncoderHandle() : base(IntPtr.Zero, ownsHandle: true) { }

            public override bool IsInvalid => handle == IntPtr.Zero;

            protected override bool ReleaseHandle()
            {
                NativeMethods.BrotliEncoderDestroyInstance(handle);
                return true;
            }
        }

        private sealed class CompressionBufferRentListener : EventListener
        {
            private readonly Action _onRent;
            private readonly int _poolId;

            internal CompressionBufferRentListener(Action onRent)
            {
                _onRent = onRent;
                _poolId = ArrayPool<byte>.Shared.GetHashCode();
                // Initialize the event source before looking it up; do not add a product test hook.
                ArrayPool<byte>.Shared.Return(ArrayPool<byte>.Shared.Rent(1));
                EventSource poolSource = EventSource.GetSources().Single(source => source.Name == "System.Buffers.ArrayPoolEventSource");
                EnableEvents(poolSource, EventLevel.Verbose);
            }

            protected override void OnEventWritten(EventWrittenEventArgs eventData)
            {
                const int InitialChunkBufferSize = 64 * 1024;
                if (eventData.EventName == "BufferRented" && eventData.Payload is [_, InitialChunkBufferSize, int poolId, _] && poolId == _poolId)
                {
                    _onRent();
                }
            }
        }

        private sealed class ThrowOnCompressionWaitContext : SynchronizationContext
        {
            private readonly ManualResetEventSlim _workerParked;
            private int _waitCount;

            internal ThrowOnCompressionWaitContext(ManualResetEventSlim workerParked)
            {
                _workerParked = workerParked;
                SetWaitNotificationRequired();
            }

            internal Exception Failure { get; } = new InvalidOperationException("Compression scheduling wait failed.");

            internal int WaitCount => Volatile.Read(ref _waitCount);

            public override int Wait(IntPtr[] waitHandles, bool waitAll, int millisecondsTimeout)
            {
                if (!_workerParked.IsSet)
                {
                    return base.Wait(waitHandles, waitAll, millisecondsTimeout);
                }

                throw Interlocked.Increment(ref _waitCount) == 1 ? Failure : new InvalidOperationException("Compression cleanup pumped a wait.");
            }
        }

        [Fact]
        public void InvalidBrotliCompressionQuality()
        {
            BrotliCompressionOptions options = new();

            Assert.Equal(4, options.Quality); // default value
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.Quality = -1);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.Quality = 12);
        }

        [Fact]
        public void InvalidBrotliCompressionWindowLog2()
        {
            BrotliCompressionOptions options = new();

            Assert.Equal(22, options.WindowLog2); // default value
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.WindowLog2 = -1);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.WindowLog2 = 9);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.WindowLog2 = 25);
        }

        [Theory]
        [InlineData(10)]
        [InlineData(15)]
        [InlineData(22)]
        [InlineData(24)]
        public void BrotliCompressionWindowLog2_RoundTrip(int windowLog2)
        {
            byte[] testData = new byte[10000];
            Random.Shared.NextBytes(testData);

            // Compress with specific window size
            byte[] compressed;
            using (var ms = new MemoryStream())
            {
                using (var compressor = new BrotliStream(ms, new BrotliCompressionOptions() { WindowLog2 = windowLog2 }, leaveOpen: true))
                {
                    compressor.Write(testData);
                }
                compressed = ms.ToArray();
            }

            // Decompress and verify
            byte[] decompressed;
            using (var ms = new MemoryStream(compressed))
            using (var decompressor = new BrotliStream(ms, CompressionMode.Decompress))
            using (var resultStream = new MemoryStream())
            {
                decompressor.CopyTo(resultStream);
                decompressed = resultStream.ToArray();
            }

            Assert.Equal(testData.Length, decompressed.Length);
            Assert.Equal<byte>(testData, decompressed);
        }

        [Theory]
        [MemberData(nameof(UncompressedTestFilesBrotli))]
        public async Task BrotliCompressionQuality_SizeInOrder(string testFile)
        {
            using var uncompressedStream = await LocalMemoryStream.ReadAppFileAsync(testFile);

            async Task<long> GetLengthAsync(int compressionQuality)
            {
                uncompressedStream.Position = 0;
                using var mms = new MemoryStream();
                using var compressor = new BrotliStream(mms, new BrotliCompressionOptions() { Quality = compressionQuality });
                await uncompressedStream.CopyToAsync(compressor);
                await compressor.FlushAsync();
                await uncompressedStream.FlushAsync();
                return mms.Length;
            }

            long prev = await GetLengthAsync(0);
            for (int i = 1; i < 12; i++)
            {
                long cur = await GetLengthAsync(i);
                Assert.True(cur <= prev, $"Expected {cur} <= {prev} for quality {i}");
                prev = cur;
            }
        }

        [Fact]
        public void GetMaxCompressedSize()
        {
            string uncompressedFile = UncompressedTestFile();
            string compressedFile = CompressedTestFile(uncompressedFile);
            int maxCompressedSize = BrotliEncoder.GetMaxCompressedLength((int)new FileInfo(uncompressedFile).Length);
            int actualCompressedSize = (int)new FileInfo(compressedFile).Length;
            Assert.True(maxCompressedSize >= actualCompressedSize, $"MaxCompressedSize: {maxCompressedSize}, ActualCompressedSize: {actualCompressedSize}");
        }

        /// <summary>
        /// Test to ensure that when given an empty Destination span, the decoder will consume no input and write no output.
        /// </summary>
        [Fact]
        public void Decompress_WithEmptyDestination()
        {
            string testFile = UncompressedTestFile();
            byte[] sourceBytes = File.ReadAllBytes(CompressedTestFile(testFile));
            byte[] destinationBytes = new byte[0];
            ReadOnlySpan<byte> source = new ReadOnlySpan<byte>(sourceBytes);
            Span<byte> destination = new Span<byte>(destinationBytes);

            Assert.False(BrotliDecoder.TryDecompress(source, destination, out int bytesWritten), "TryDecompress completed successfully but should have failed due to too short of a destination array");
            Assert.Equal(0, bytesWritten);

            BrotliDecoder decoder = default;
            var result = decoder.Decompress(source, destination, out int bytesConsumed, out bytesWritten);
            Assert.Equal(0, bytesWritten);
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(OperationStatus.DestinationTooSmall, result);
        }

        /// <summary>
        /// Test to ensure that when given an empty source span, the decoder will consume no input and write no output
        /// </summary>
        [Fact]
        public void Decompress_WithEmptySource()
        {
            byte[] sourceBytes = new byte[0];
            byte[] destinationBytes = new byte[100000];
            ReadOnlySpan<byte> source = new ReadOnlySpan<byte>(sourceBytes);
            Span<byte> destination = new Span<byte>(destinationBytes);

            Assert.False(BrotliDecoder.TryDecompress(source, destination, out int bytesWritten), "TryDecompress completed successfully but should have failed due to too short of a source array");
            Assert.Equal(0, bytesWritten);

            BrotliDecoder decoder = default;
            var result = decoder.Decompress(source, destination, out int bytesConsumed, out bytesWritten);
            Assert.Equal(0, bytesWritten);
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(OperationStatus.NeedMoreData, result);
        }

        /// <summary>
        /// Test to ensure that when given an empty Destination span, the encoder consume no input and write no output
        /// </summary>
        [Fact]
        public void Compress_WithEmptyDestination()
        {
            string testFile = UncompressedTestFile();
            byte[] correctUncompressedBytes = File.ReadAllBytes(testFile);
            byte[] empty = new byte[0];
            ReadOnlySpan<byte> source = new ReadOnlySpan<byte>(correctUncompressedBytes);
            Span<byte> destination = new Span<byte>(empty);

            Assert.False(BrotliEncoder.TryCompress(source, destination, out int bytesWritten), "TryCompress completed successfully but should have failed due to too short of a destination array");
            Assert.Equal(0, bytesWritten);

            BrotliEncoder encoder = default;
            var result = encoder.Compress(source, destination, out int bytesConsumed, out bytesWritten, false);
            Assert.Equal(0, bytesWritten);
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(OperationStatus.DestinationTooSmall, result);

            result = encoder.Compress(source, destination, out bytesConsumed, out bytesWritten, isFinalBlock: true);
            Assert.Equal(0, bytesWritten);
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(OperationStatus.DestinationTooSmall, result);
        }

        /// <summary>
        /// Test to ensure that when given an empty source span, the decoder will consume no input and write no output (until the finishing block)
        /// </summary>
        [Fact]
        public void Compress_WithEmptySource()
        {
            byte[] sourceBytes = new byte[0];
            byte[] destinationBytes = new byte[100000];
            ReadOnlySpan<byte> source = new ReadOnlySpan<byte>(sourceBytes);
            Span<byte> destination = new Span<byte>(destinationBytes);

            Assert.True(BrotliEncoder.TryCompress(source, destination, out int bytesWritten));
            // The only byte written should be the Brotli end of stream byte which varies based on the window/quality
            Assert.Equal(1, bytesWritten);

            BrotliEncoder encoder = default;
            var result = encoder.Compress(source, destination, out int bytesConsumed, out bytesWritten, false);
            Assert.Equal(0, bytesWritten);
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(OperationStatus.Done, result);

            result = encoder.Compress(source, destination, out bytesConsumed, out bytesWritten, isFinalBlock: true);
            Assert.Equal(1, bytesWritten);
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(OperationStatus.Done, result);
        }

        /// <summary>
        /// Test that the decoder can handle partial chunks of flushed encoded data sent from the BrotliEncoder
        /// </summary>
        [Fact]
        public void RoundTrip_Chunks()
        {
            int chunkSize = 100;
            int totalSize = 20000;
            BrotliEncoder encoder = default;
            BrotliDecoder decoder = default;
            for (int i = 0; i < totalSize; i += chunkSize)
            {
                byte[] uncompressed = new byte[chunkSize];
                Random.Shared.NextBytes(uncompressed);
                byte[] compressed = new byte[BrotliEncoder.GetMaxCompressedLength(chunkSize)];
                byte[] decompressed = new byte[chunkSize];
                var uncompressedSpan = new ReadOnlySpan<byte>(uncompressed);
                var compressedSpan = new Span<byte>(compressed);
                var decompressedSpan = new Span<byte>(decompressed);

                int totalWrittenThisIteration = 0;
                var compress = encoder.Compress(uncompressedSpan, compressedSpan, out int bytesConsumed, out int bytesWritten, isFinalBlock: false);
                totalWrittenThisIteration += bytesWritten;
                compress = encoder.Flush(compressedSpan.Slice(bytesWritten), out bytesWritten);
                totalWrittenThisIteration += bytesWritten;

                var res = decoder.Decompress(compressedSpan.Slice(0, totalWrittenThisIteration), decompressedSpan, out int decompressbytesConsumed, out int decompressbytesWritten);
                Assert.Equal(totalWrittenThisIteration, decompressbytesConsumed);
                Assert.Equal(bytesConsumed, decompressbytesWritten);
                Assert.Equal<byte>(uncompressed, decompressedSpan.ToArray());
            }
        }

        [Theory]
        [OuterLoop("Full set of UncompressedTestFiles takes around 15s to run")]
        [MemberData(nameof(UncompressedTestFiles))]
        public void ReadFully(string testFile)
        {
            byte[] correctUncompressedBytes = File.ReadAllBytes(testFile);
            byte[] compressedBytes = File.ReadAllBytes(CompressedTestFile(testFile));
            byte[] actualUncompressedBytes = new byte[correctUncompressedBytes.Length + 10000];
            ReadOnlySpan<byte> source = new ReadOnlySpan<byte>(compressedBytes);
            Span<byte> destination = new Span<byte>(actualUncompressedBytes);
            Assert.True(BrotliDecoder.TryDecompress(source, destination, out int bytesWritten), "TryDecompress did not complete successfully");
            Assert.Equal(correctUncompressedBytes.Length, bytesWritten);
            Assert.Equal<byte>(correctUncompressedBytes, actualUncompressedBytes.AsSpan(0, correctUncompressedBytes.Length).ToArray());
        }

        [Theory]
        [OuterLoop("Full set of UncompressedTestFiles takes around 15s to run")]
        [MemberData(nameof(UncompressedTestFiles))]
        public void ReadWithState(string testFile)
        {
            byte[] correctUncompressedBytes = File.ReadAllBytes(testFile);
            byte[] compressedBytes = File.ReadAllBytes(CompressedTestFile(testFile));
            byte[] actualUncompressedBytes = new byte[correctUncompressedBytes.Length];
            Decompress_WithState(compressedBytes, actualUncompressedBytes);

            Assert.Equal<byte>(correctUncompressedBytes, actualUncompressedBytes);
        }

        [Theory]
        [OuterLoop("Full set of UncompressedTestFiles takes around 15s to run")]
        [MemberData(nameof(UncompressedTestFiles))]
        public void ReadWithoutState(string testFile)
        {
            byte[] correctUncompressedBytes = File.ReadAllBytes(testFile);
            byte[] compressedBytes = File.ReadAllBytes(CompressedTestFile(testFile));
            byte[] actualUncompressedBytes = new byte[correctUncompressedBytes.Length];
            Decompress_WithoutState(compressedBytes, actualUncompressedBytes);

            Assert.Equal<byte>(correctUncompressedBytes, actualUncompressedBytes);
        }

        [Theory]
        [OuterLoop("Full set of UncompressedTestFiles takes around 15s to run")]
        [MemberData(nameof(UncompressedTestFiles))]
        public void WriteFully(string testFile)
        {
            byte[] correctUncompressedBytes = File.ReadAllBytes(testFile);
            byte[] compressedBytes = new byte[BrotliEncoder.GetMaxCompressedLength(correctUncompressedBytes.Length)];
            byte[] actualUncompressedBytes = new byte[BrotliEncoder.GetMaxCompressedLength(correctUncompressedBytes.Length)];

            Span<byte> destination = new Span<byte>(compressedBytes);

            Assert.True(BrotliEncoder.TryCompress(correctUncompressedBytes, destination, out int bytesWritten));
            Assert.True(BrotliDecoder.TryDecompress(destination, actualUncompressedBytes, out bytesWritten));
            Assert.Equal(correctUncompressedBytes.Length, bytesWritten);

            Assert.Equal<byte>(correctUncompressedBytes, actualUncompressedBytes.AsSpan(0, correctUncompressedBytes.Length).ToArray());
        }

        [Theory]
        [OuterLoop("Full set of UncompressedTestFiles takes around 15s to run")]
        [MemberData(nameof(UncompressedTestFiles))]
        public void WriteWithState(string testFile)
        {
            byte[] correctUncompressedBytes = File.ReadAllBytes(testFile);
            byte[] compressedBytes = new byte[BrotliEncoder.GetMaxCompressedLength(correctUncompressedBytes.Length)];
            byte[] actualUncompressedBytes = new byte[correctUncompressedBytes.Length];

            Compress_WithState(correctUncompressedBytes, compressedBytes);
            Decompress_WithState(compressedBytes, actualUncompressedBytes);

            Assert.Equal<byte>(correctUncompressedBytes, actualUncompressedBytes);
        }

        [Theory]
        [OuterLoop("Full set of UncompressedTestFiles takes around 15s to run")]
        [MemberData(nameof(UncompressedTestFiles))]
        public void WriteWithoutState(string testFile)
        {
            byte[] correctUncompressedBytes = File.ReadAllBytes(testFile);
            byte[] compressedBytes = new byte[BrotliEncoder.GetMaxCompressedLength(correctUncompressedBytes.Length)];
            byte[] actualUncompressedBytes = new byte[correctUncompressedBytes.Length];

            Compress_WithoutState(correctUncompressedBytes, compressedBytes);
            Decompress_WithoutState(compressedBytes, actualUncompressedBytes);

            Assert.Equal<byte>(correctUncompressedBytes, actualUncompressedBytes);
        }

        [Theory]
        [OuterLoop("Full set of UncompressedTestFiles takes around 15s to run")]
        [MemberData(nameof(UncompressedTestFiles))]
        public void WriteStream(string testFile)
        {
            byte[] correctUncompressedBytes = File.ReadAllBytes(testFile);
            byte[] compressedBytes = Compress_Stream(correctUncompressedBytes, CompressionLevel.Optimal).ToArray();
            byte[] actualUncompressedBytes = Decompress_Stream(compressedBytes).ToArray();

            Assert.Equal<byte>(correctUncompressedBytes, actualUncompressedBytes);
        }

        [Theory]
        [InlineData(1000, CompressionLevel.Fastest)]
        [InlineData(1000, CompressionLevel.Optimal)]
        [InlineData(1000, CompressionLevel.NoCompression)]
        public static void Roundtrip_WriteByte_ReadByte_Success(int totalLength, CompressionLevel level)
        {
            byte[] correctUncompressedBytes = Enumerable.Range(0, totalLength).Select(i => (byte)i).ToArray();

            byte[] compressedBytes;
            using (var ms = new MemoryStream())
            {
                var bs = new BrotliStream(ms, level);
                foreach (byte b in correctUncompressedBytes)
                {
                    bs.WriteByte(b);
                }
                bs.Dispose();
                compressedBytes = ms.ToArray();
            }

            byte[] decompressedBytes = new byte[correctUncompressedBytes.Length];
            using (var ms = new MemoryStream(compressedBytes))
            using (var bs = new BrotliStream(ms, CompressionMode.Decompress))
            {
                for (int i = 0; i < decompressedBytes.Length; i++)
                {
                    int b = bs.ReadByte();
                    Assert.InRange(b, 0, 255);
                    decompressedBytes[i] = (byte)b;
                }
                Assert.Equal(-1, bs.ReadByte());
                Assert.Equal(-1, bs.ReadByte());
            }

            Assert.Equal<byte>(correctUncompressedBytes, decompressedBytes);
        }

        private static void Compress_WithState(ReadOnlySpan<byte> input, Span<byte> output)
        {
            BrotliEncoder encoder = default;
            while (!input.IsEmpty && !output.IsEmpty)
            {
                encoder.Compress(input, output, out int bytesConsumed, out int written, isFinalBlock: false);
                input = input.Slice(bytesConsumed);
                output = output.Slice(written);
            }
            encoder.Compress(ReadOnlySpan<byte>.Empty, output, out int bytesConsumed2, out int bytesWritten, isFinalBlock: true);
        }

        private static void Decompress_WithState(ReadOnlySpan<byte> input, Span<byte> output)
        {
            BrotliDecoder decoder = default;
            while (!input.IsEmpty && !output.IsEmpty)
            {
                decoder.Decompress(input, output, out int bytesConsumed, out int written);
                input = input.Slice(bytesConsumed);
                output = output.Slice(written);
            }
        }

        private static void Compress_WithoutState(ReadOnlySpan<byte> input, Span<byte> output)
        {
            BrotliEncoder.TryCompress(input, output, out int bytesWritten);
        }

        private static void Decompress_WithoutState(ReadOnlySpan<byte> input, Span<byte> output)
        {
            BrotliDecoder.TryDecompress(input, output, out int bytesWritten);
        }

        [Fact]
        public void InvalidBrotliDecompressionMaxWindowLog2()
        {
            BrotliDecompressionOptions options = new();

            Assert.Equal(24, options.MaxWindowLog2); // default value
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.MaxWindowLog2 = -1);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.MaxWindowLog2 = 9);
            Assert.Throws<ArgumentOutOfRangeException>("value", () => options.MaxWindowLog2 = 31);
        }

        [Fact]
        public void BrotliDecompressionOptions_NullArgument_Throws()
        {
            Assert.Throws<ArgumentNullException>("decompressionOptions", () => new BrotliDecoder(null));
            Assert.Throws<ArgumentNullException>("decompressionOptions", () => new BrotliStream(new MemoryStream(), (BrotliDecompressionOptions)null));
            Assert.Throws<ArgumentNullException>("stream", () => new BrotliStream(null, new BrotliDecompressionOptions()));
        }

        [Theory]
        [InlineData(10)]
        [InlineData(16)]
        [InlineData(17)]
        [InlineData(22)]
        [InlineData(24)]
        public void BrotliDecompressionOptions_StandardWindow_RoundTrips(int windowLog2)
        {
            byte[] testData = CreateWindowTestData();
            byte[] compressed = CompressWithWindowLog2(testData, windowLog2);

            Assert.Equal<byte>(testData, DecompressWithOptions(compressed, new BrotliDecompressionOptions { MaxWindowLog2 = windowLog2 }));
        }

        [Theory]
        [InlineData(25)]
        [InlineData(30)]
        public void BrotliLargeWindow_RequiresOptIn(int windowLog2)
        {
            byte[] testData = s_largeWindowPayload;
            byte[] compressed = CreateLargeWindowCompressed(windowLog2);

            // Large Window Brotli is not part of RFC 7932, so a decoder that did not opt in rejects the stream.
            Assert.Throws<InvalidDataException>(() => DecompressWithOptions(compressed, decompressionOptions: null));

            Assert.Equal<byte>(testData, DecompressWithOptions(compressed, new BrotliDecompressionOptions { MaxWindowLog2 = windowLog2 }));

            // A window larger than the configured maximum is reported the same way as any other invalid stream.
            Assert.Throws<InvalidDataException>(() => DecompressWithOptions(compressed, new BrotliDecompressionOptions { MaxWindowLog2 = windowLog2 - 1 }));
        }

        [Fact]
        public void BrotliDecompressionOptions_RejectsWindowLargerThanMaxWindowLog2()
        {
            byte[] testData = CreateWindowTestData();
            byte[] compressed = CompressWithWindowLog2(testData, 22);

            // A window larger than the configured maximum is reported the same way as any other invalid stream.
            Assert.Throws<InvalidDataException>(() => DecompressWithOptions(compressed, new BrotliDecompressionOptions { MaxWindowLog2 = 10 }));

            Assert.Equal<byte>(testData, DecompressWithOptions(compressed, new BrotliDecompressionOptions { MaxWindowLog2 = 22 }));
        }

        [Fact]
        public void BrotliDecoder_LargeWindow_RoundTrips()
        {
            byte[] testData = s_largeWindowPayload;
            byte[] compressed = CreateLargeWindowCompressed(30);
            byte[] decompressed = new byte[testData.Length];

            using (BrotliDecoder decoder = new(new BrotliDecompressionOptions { MaxWindowLog2 = 30 }))
            {
                Assert.Equal(OperationStatus.Done, decoder.Decompress(compressed, decompressed, out int bytesConsumed, out int bytesWritten));
                Assert.Equal(compressed.Length, bytesConsumed);
                Assert.Equal(testData.Length, bytesWritten);
            }

            Assert.Equal<byte>(testData, decompressed);

            BrotliDecompressionOptions limitedOptions = new() { MaxWindowLog2 = 29 };
            using BrotliDecoder limitedDecoder = new(limitedOptions);
            Assert.Equal(OperationStatus.InvalidData, limitedDecoder.Decompress(compressed, new byte[testData.Length], out int limitedBytesConsumed, out int limitedBytesWritten));
            Assert.Equal(0, limitedBytesConsumed);
            Assert.Equal(0, limitedBytesWritten);
        }

        [Fact]
        public void BrotliDecoder_LargeWindowHeaderSplitAcrossCalls_ReportsNeedMoreData()
        {
            byte[] testData = s_largeWindowPayload;
            byte[] compressed = CreateLargeWindowCompressed(30);

            using BrotliDecoder decoder = new(new BrotliDecompressionOptions { MaxWindowLog2 = 30 });

            // The Large Window Brotli header spans two bytes, so one byte is not enough to determine the window size.
            Assert.Equal(OperationStatus.NeedMoreData, decoder.Decompress(compressed.AsSpan(0, 1), new byte[64], out int bytesConsumed, out int bytesWritten));
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(0, bytesWritten);

            // Resubmitting the unconsumed header alongside the rest of the stream, through a small nonempty destination
            // that forces repeated DestinationTooSmall calls, must still complete and retain the validated window.
            byte[] decompressed = new byte[testData.Length];
            int totalConsumed = 0, totalWritten = 0;
            ReadOnlySpan<byte> remaining = compressed;
            OperationStatus status;

            do
            {
                int chunkSize = Math.Min(4, decompressed.Length - totalWritten);
                status = decoder.Decompress(remaining, decompressed.AsSpan(totalWritten, chunkSize), out bytesConsumed, out bytesWritten);
                remaining = remaining.Slice(bytesConsumed);
                totalConsumed += bytesConsumed;
                totalWritten += bytesWritten;
            } while (status == OperationStatus.DestinationTooSmall);

            Assert.Equal(OperationStatus.Done, status);
            Assert.Equal(compressed.Length, totalConsumed);
            Assert.Equal(testData.Length, totalWritten);
            Assert.Equal<byte>(testData, decompressed);
        }

        [Fact]
        public void BrotliDecoder_EmptyDestination_DoesNotBypassWindowValidation()
        {
            byte[] testData = s_largeWindowPayload;
            byte[] largeWindowCompressed = CreateLargeWindowCompressed(30);

            using BrotliDecoder decoder = new(new BrotliDecompressionOptions { MaxWindowLog2 = 25 });

            // An empty destination makes no decompression progress, so the source below is never actually consumed.
            byte[] unconsumedSource = { 0x00 };
            Assert.Equal(OperationStatus.DestinationTooSmall, decoder.Decompress(unconsumedSource, Array.Empty<byte>(), out int bytesConsumed, out int bytesWritten));
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(0, bytesWritten);

            // Swapping in a stream whose window (30) exceeds the configured maximum (25) must still be rejected, even
            // though the previous call saw a header that would have been within range.
            Assert.Equal(OperationStatus.InvalidData, decoder.Decompress(largeWindowCompressed, new byte[testData.Length], out bytesConsumed, out bytesWritten));
            Assert.Equal(0, bytesConsumed);
            Assert.Equal(0, bytesWritten);
        }

        [Fact]
        public void BrotliStream_SingleByteLargeWindowEscape_ThrowsForBothConstructors()
        {
            // 0x11 starts the "Large Window Brotli" escape sequence. Without opting in, the native decoder rejects it
            // immediately rather than waiting for the second header byte.
            byte[] truncatedLargeWindowEscape = { 0x11 };

            Assert.Throws<InvalidDataException>(() => Decompress_Stream(truncatedLargeWindowEscape));
            Assert.Throws<InvalidDataException>(() => DecompressWithOptions(truncatedLargeWindowEscape, new BrotliDecompressionOptions()));
        }

        private static byte[] CreateWindowTestData()
        {
            // Deliberately smaller than the encoder input block size, so that declaring a large window does not make either
            // side allocate a buffer proportional to that window.
            return CreatePattern(8 * 1024);
        }

        private static byte[] CompressWithWindowLog2(byte[] input, int windowLog2)
        {
            using MemoryStream output = new();
            using (BrotliStream compressor = new(output, new BrotliCompressionOptions { WindowLog2 = windowLog2 }, leaveOpen: true))
            {
                compressor.Write(input);
            }

            return output.ToArray();
        }

        // BrotliEncoder only ever produces streams up to the standard 24-bit window (RFC 7932); it has no "Large Window
        // Brotli" support, and this test suite intentionally keeps it that way (see PR discussion on #135846). This
        // fixture was generated once, offline, by driving the native encoder directly (BrotliEncoderCompressStream with
        // BROTLI_PARAM_LARGE_WINDOW=1) to produce a genuine "Large Window Brotli" stream for s_largeWindowPayload.
        // Only byte[1] (the declared window value, 10-30, encoded in the low 6 bits) varies between window sizes; the
        // metablock payload for this tiny input is identical regardless of the configured window.
        private static readonly byte[] s_largeWindowPayload = CreatePattern(64);

        private static readonly byte[] s_largeWindowFixtureTemplate =
        {
            0x11, 0x1E, 0x7E, 0x00, 0x02, 0x00, 0x1F, 0x3E, 0x5D, 0x7C, 0x9B, 0xBA, 0xD9, 0xF8, 0x17, 0x36,
            0x55, 0x74, 0x93, 0xB2, 0xD1, 0xF0, 0x0F, 0x2E, 0x4D, 0x6C, 0x8B, 0xAA, 0xC9, 0xE8, 0x07, 0x26,
            0x45, 0x64, 0x83, 0xA2, 0xC1, 0xE0, 0xFF, 0x1E, 0x3D, 0x5C, 0x7B, 0x9A, 0xB9, 0xD8, 0xF7, 0x16,
            0x35, 0x54, 0x73, 0x92, 0xB1, 0xD0, 0xEF, 0x0E, 0x2D, 0x4C, 0x6B, 0x8A, 0xA9, 0xC8, 0xE7, 0x06,
            0x25, 0x44, 0x63, 0x82, 0xA1, 0x03
        };

        private static byte[] CreatePattern(int length)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < data.Length; i++)
            {
                data[i] = (byte)(i * 31);
            }

            return data;
        }

        private static byte[] CreateLargeWindowCompressed(int windowLog2)
        {
            byte[] compressed = (byte[])s_largeWindowFixtureTemplate.Clone();
            compressed[1] = (byte)windowLog2;
            return compressed;
        }

        private static byte[] DecompressWithOptions(byte[] compressed, BrotliDecompressionOptions decompressionOptions)
        {
            using MemoryStream input = new(compressed);
            using BrotliStream decompressor = decompressionOptions is null
                ? new BrotliStream(input, CompressionMode.Decompress)
                : new BrotliStream(input, decompressionOptions);
            using MemoryStream output = new();

            decompressor.CopyTo(output);
            return output.ToArray();
        }

        private static MemoryStream Compress_Stream(ReadOnlySpan<byte> input, CompressionLevel compressionLevel)
        {
            using (var inputStream = new MemoryStream(input.ToArray()))
            {
                var outputStream = new MemoryStream();
                var compressor = new BrotliStream(outputStream, compressionLevel, true);
                inputStream.CopyTo(compressor);
                compressor.Dispose();
                return outputStream;
            }
        }

        private static MemoryStream Decompress_Stream(ReadOnlySpan<byte> input)
        {
            using (var inputStream = new MemoryStream(input.ToArray()))
            {
                var outputStream = new MemoryStream();
                var decompressor = new BrotliStream(inputStream, CompressionMode.Decompress, true);
                decompressor.CopyTo(outputStream);
                decompressor.Dispose();
                return outputStream;
            }
        }
    }
}
