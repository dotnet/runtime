// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace System.IO.Compression;

public partial struct BrotliEncoder
{
    internal const int MinimumParallelBatchLength = 8 * 1024 * 1024;
    internal const int MaximumParallelBatchLength = 32 * 1024 * 1024;
    private const int MinimumParallelInputLength = 16 * 1024 * 1024;
    private const int MaximumParallelInputLength = 128 * 1024 * 1024;
    private const int PreferredParallelChunkSize = 4 * 1024 * 1024;
    private const int MaximumParallelChunkCount = 12;
    private const int MaximumParallelWorkerCount = 4;
    private const int MaximumChunksInFlightPerWorker = 2;
    private const int InitialChunkOutputSize = 64 * 1024;
    private const int MaximumParallelChunkOverhead = 32;
    private const int MaximumContinuationOffset = 1 << BrotliUtils.WindowBits_Default;
    private static volatile StreamOffsetSupport s_streamOffsetSupport;
    private static int s_parallelCompressionInUse;
    private static int s_parallelWorkerCallbacks;

    internal static bool CanUseParallelCompression(int quality, int window) =>
        quality == BrotliUtils.Quality_Max && window == BrotliUtils.WindowBits_Default &&
        ParallelCompressionSwitch.IsEnabled && Environment.Is64BitProcess &&
        !OperatingSystem.IsBrowser() && !OperatingSystem.IsWasi() &&
        RuntimeFeature.IsMultithreadingSupported && Environment.ProcessorCount > 1;

    internal static bool TryWriteParallelBatch(ReadOnlySpan<byte> source, Stream destination, bool hasPredecessor) =>
        TryCompressParallel(source, Span<byte>.Empty, out _, destination, hasPredecessor);

    private static bool SupportsStreamOffset()
    {
        StreamOffsetSupport support = s_streamOffsetSupport;
        if (support != StreamOffsetSupport.Unknown)
        {
            return support == StreamOffsetSupport.Supported;
        }

        // Older system Brotli libraries do not support stream offsets.
        using SafeBrotliEncoderHandle state = Interop.Brotli.BrotliEncoderCreateInstance(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (state.IsInvalid)
        {
            // Do not cache an allocation failure as lack of support.
            return false;
        }

        bool supported = Interop.Brotli.BrotliEncoderSetParameter(state, BrotliEncoderParameter.StreamOffset, 1) != Interop.BOOL.FALSE;
        s_streamOffsetSupport = supported ? StreamOffsetSupport.Supported : StreamOffsetSupport.Unsupported;
        return supported;
    }

    private static unsafe bool TryCompressParallel(ReadOnlySpan<byte> source, Span<byte> destination,
        out int bytesWritten, Stream? stream = null, bool hasPredecessor = false)
    {
        Debug.Assert(stream is null
            ? source.Length is >= MinimumParallelInputLength and <= MaximumParallelInputLength
            : source.Length is >= MinimumParallelBatchLength and <= MaximumParallelBatchLength);
        Debug.Assert(!hasPredecessor || stream is not null);

        // Bound the additional native quality-11 encoder state across concurrent calls.
        bytesWritten = 0;
        if (Interlocked.CompareExchange(ref s_parallelCompressionInUse, 1, 0) != 0)
        {
            return false;
        }

        try
        {
            if (!SupportsStreamOffset())
            {
                return false;
            }

            // Keep chunk boundaries independent of the worker count.
            int chunkCount = source.Length switch
            {
                < MinimumParallelInputLength => 2,
                <= MaximumParallelBatchLength => 4,
                _ => Math.Min(MaximumParallelChunkCount, ((source.Length - 1) / PreferredParallelChunkSize) + 1)
            };
            int workerCount = Math.Min(Math.Min(Environment.ProcessorCount, MaximumParallelWorkerCount), chunkCount);
            if (stream is null)
            {
                destination = destination.Slice(0, Math.Min(destination.Length, GetMaxCompressedLength(source.Length)));
            }

            using var context = new ParallelCompressionContext(source.Length, chunkCount, workerCount,
                hasPredecessor, writeToStream: stream is not null);
            fixed (byte* sourcePointer = source)
            {
                if (!context.Compress((nint)sourcePointer, workerCount, destination, out bytesWritten))
                {
                    return false;
                }
            }

            if (stream is not null)
            {
                // Commit the batch only after all chunks succeed.
                context.WriteResults(stream);
            }

            return true;
        }
        finally
        {
            Volatile.Write(ref s_parallelCompressionInUse, 0);
        }
    }

    internal void StartContinuation() => SetStreamOffset(MaximumContinuationOffset);

    private void SetStreamOffset(int streamOffset)
    {
        Debug.Assert(streamOffset > 0);
        Debug.Assert(_state is not null);
        // Brotli clamps offsets to its window; the total stream length need not fit here.
        uint offset = (uint)Math.Min(streamOffset, MaximumContinuationOffset);
        if (Interop.Brotli.BrotliEncoderSetParameter(_state, BrotliEncoderParameter.StreamOffset, offset) == Interop.BOOL.FALSE)
        {
            throw new InvalidOperationException(SR.Format(SR.BrotliEncoder_InvalidSetParameter, nameof(BrotliEncoderParameter.StreamOffset)));
        }
    }

    private static class ParallelCompressionSwitch
    {
        private const string SwitchName = "System.IO.Compression.Brotli.EnableParallelCompression";

        [FeatureSwitchDefinition(SwitchName)]
        internal static bool IsEnabled { get; }

        static ParallelCompressionSwitch() =>
            IsEnabled = AppContext.TryGetSwitch(SwitchName, out bool enabled) && enabled;
    }

    private enum StreamOffsetSupport
    {
        Unknown,
        Supported,
        Unsupported
    }

    private sealed class ParallelCompressionContext : IDisposable
    {
        private const int StopRequested = int.MinValue;
        private const int ScheduleWaitMilliseconds = 50;

        private readonly int _sourceLength;
        private readonly int _chunkCount;
        private readonly bool _hasPredecessor;
        private readonly bool _writeToStream;
        private readonly ChunkOutput?[] _outputs;
        private readonly object _sync = new();

        private nint _source;
        private int _nextChunk;
        private int _nextChunkToCopy;
        // The sign bit closes admission; the low bits count workers still borrowing the source.
        private int _workerState;
        private Exception? _workerException;

        internal ParallelCompressionContext(int sourceLength, int chunkCount, int workerCount, bool hasPredecessor, bool writeToStream)
        {
            _sourceLength = sourceLength;
            _chunkCount = chunkCount;
            _hasPredecessor = hasPredecessor;
            _writeToStream = writeToStream;
            // Allow a second wave of chunks while earlier results await ordered copying.
            _outputs = new ChunkOutput?[Math.Min(chunkCount, workerCount * MaximumChunksInFlightPerWorker)];
        }

        internal bool Compress(nint source, int workerCount, Span<byte> destination, out int bytesWritten)
        {
            Debug.Assert(workerCount > 1);
            Debug.Assert(!_writeToStream || _outputs.Length == _chunkCount);
            _source = source;
            ThreadInterruptedException? interrupt = null;
            bool result;
            try
            {
                for (int i = 1; i < workerCount; i++)
                {
                    // Include callbacks still queued after earlier batches finished.
                    if (Interlocked.Increment(ref s_parallelWorkerCallbacks) >= MaximumParallelWorkerCount)
                    {
                        Interlocked.Decrement(ref s_parallelWorkerCallbacks);
                        break;
                    }

                    bool queued = false;
                    try
                    {
                        queued = ThreadPool.UnsafeQueueUserWorkItem(static context => context.RunWorker(), this, preferLocal: false);
                    }
                    finally
                    {
                        if (!queued)
                        {
                            Interlocked.Decrement(ref s_parallelWorkerCallbacks);
                        }
                    }
                }

                result = CompressAndCopyResults(destination, out bytesWritten);
            }
            finally
            {
                // Close admission and drain borrowers before releasing the pin.
                Interlocked.Or(ref _workerState, StopRequested);
                try
                {
                    while (Volatile.Read(ref _workerState) != StopRequested)
                    {
                        try
                        {
                            Thread.Sleep(1);
                        }
                        catch (ThreadInterruptedException exception)
                        {
                            interrupt ??= exception;
                        }
                    }
                }
                finally
                {
                    // A throwing wait must not let the caller unpin the source early.
                    while (Volatile.Read(ref _workerState) != StopRequested)
                    {
                    }

                    _source = 0;
                }
            }

            if ((_workerException ?? interrupt) is Exception failure)
            {
                ExceptionDispatchInfo.Throw(failure);
            }

            return result;
        }

        public void Dispose()
        {
            for (int i = 0; i < _outputs.Length; i++)
            {
                if (_outputs[i] is ChunkOutput output)
                {
                    ArrayPool<byte>.Shared.Return(output.Buffer);
                    _outputs[i] = null;
                }
            }
        }

        internal void WriteResults(Stream destination)
        {
            Debug.Assert(_writeToStream && _outputs.Length == _chunkCount);
            foreach (ChunkOutput? result in _outputs)
            {
                Debug.Assert(result.HasValue);
                ChunkOutput output = result.GetValueOrDefault();
                // The base Stream span overload would rent and copy this array.
                destination.Write(output.Buffer, 0, output.Length);
            }
        }

        private bool CompressAndCopyResults(Span<byte> destination, out int bytesWritten)
        {
            bytesWritten = 0;
            int destinationOffset = 0;

            while (true)
            {
                ChunkOutput? output = null;
                int chunkIndex = -1;

                lock (_sync)
                {
                    if (IsStopRequested)
                    {
                        return false;
                    }

                    if (_nextChunkToCopy == _chunkCount)
                    {
                        bytesWritten = destinationOffset;
                        return true;
                    }

                    int slot = _nextChunkToCopy % _outputs.Length;
                    if (_outputs[slot] is ChunkOutput available)
                    {
                        if (_writeToStream)
                        {
                            _nextChunkToCopy++;
                            continue;
                        }

                        output = available;
                        _outputs[slot] = null;
                    }
                    else if (HasUnclaimedSlot)
                    {
                        // The caller must make progress even on a starved pool.
                        chunkIndex = _nextChunk++;
                    }
                    else
                    {
                        Monitor.Wait(_sync, ScheduleWaitMilliseconds);
                        continue;
                    }
                }

                if (output is ChunkOutput ready)
                {
                    try
                    {
                        if (ready.Length > destination.Length - destinationOffset)
                        {
                            Interlocked.Or(ref _workerState, StopRequested);
                            return false;
                        }

                        ready.Buffer.AsSpan(0, ready.Length).CopyTo(destination.Slice(destinationOffset));
                        destinationOffset += ready.Length;
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(ready.Buffer);
                    }

                    lock (_sync)
                    {
                        _nextChunkToCopy++;
                        Monitor.PulseAll(_sync);
                    }
                }
                else
                {
                    Debug.Assert(chunkIndex >= 0);
                    if (!CompressAndPublishChunk(chunkIndex))
                    {
                        return false;
                    }
                }
            }
        }

        private bool HasUnclaimedSlot =>
            _nextChunk < _chunkCount && _nextChunk - _nextChunkToCopy < _outputs.Length;

        private bool IsStopRequested => Volatile.Read(ref _workerState) < 0;

        private void RunWorker()
        {
            bool registered = TryRegisterWorker();
            try
            {
                if (!registered)
                {
                    return;
                }

                while (ClaimChunk() is int chunkIndex)
                {
                    if (!CompressAndPublishChunk(chunkIndex))
                    {
                        return;
                    }
                }
            }
            catch (Exception exception)
            {
                // Forward the worker failure to the synchronous caller after all workers leave.
                Interlocked.CompareExchange(ref _workerException, exception, null);
                Interlocked.Or(ref _workerState, StopRequested);
            }
            finally
            {
                if (registered)
                {
                    Interlocked.Decrement(ref _workerState);
                }

                Interlocked.Decrement(ref s_parallelWorkerCallbacks);
            }
        }

        private bool TryRegisterWorker()
        {
            int state = Volatile.Read(ref _workerState);
            while (state >= 0)
            {
                int previous = Interlocked.CompareExchange(ref _workerState, state + 1, state);
                if (previous == state)
                {
                    return true;
                }

                state = previous;
            }

            return false;
        }

        private int? ClaimChunk()
        {
            lock (_sync)
            {
                while (!IsStopRequested && _nextChunk < _chunkCount && !HasUnclaimedSlot)
                {
                    // Shutdown does not depend on a notification reaching this waiter.
                    Monitor.Wait(_sync, ScheduleWaitMilliseconds);
                }

                return IsStopRequested || _nextChunk >= _chunkCount ? null : _nextChunk++;
            }
        }

        private bool CompressAndPublishChunk(int chunkIndex)
        {
            ChunkOutput? output = CompressChunk(chunkIndex);
            try
            {
                lock (_sync)
                {
                    if (IsStopRequested)
                    {
                        return false;
                    }

                    if (!output.HasValue)
                    {
                        Interlocked.Or(ref _workerState, StopRequested);
                        return false;
                    }

                    int slot = chunkIndex % _outputs.Length;
                    Debug.Assert(!_outputs[slot].HasValue);
                    _outputs[slot] = output;
                    output = null;
                    Monitor.PulseAll(_sync);
                    return true;
                }
            }
            finally
            {
                if (output is ChunkOutput unused)
                {
                    ArrayPool<byte>.Shared.Return(unused.Buffer);
                }
            }
        }

        private unsafe ChunkOutput? CompressChunk(int chunkIndex)
        {
            Debug.Assert((uint)chunkIndex < (uint)_chunkCount);
            int sourceOffset = (int)(((long)chunkIndex * _sourceLength) / _chunkCount);
            int sourceEnd = (int)(((long)(chunkIndex + 1) * _sourceLength) / _chunkCount);
            ReadOnlySpan<byte> source = new((byte*)_source + sourceOffset, sourceEnd - sourceOffset);

            // The one-shot bound excludes flush padding and continuation overhead.
            int maximumOutputLength = GetMaxCompressedLength(source.Length) + MaximumParallelChunkOverhead;
            SafeBrotliEncoderHandle state = Interop.Brotli.BrotliEncoderCreateInstance(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            using BrotliEncoder encoder = new() { _state = state };
            if (state.IsInvalid)
            {
                return null;
            }

            encoder.SetQuality(BrotliUtils.Quality_Max);
            encoder.SetWindow(BrotliUtils.WindowBits_Default);
            int streamOffset = _hasPredecessor ? MaximumContinuationOffset : sourceOffset;
            if (streamOffset != 0)
            {
                encoder.SetStreamOffset(streamOffset);
            }

            // Flush before a headerless continuation. Only the one-shot path finishes here.
            BrotliEncoderOperation operation = !_writeToStream && chunkIndex == _chunkCount - 1
                ? BrotliEncoderOperation.Finish
                : BrotliEncoderOperation.Flush;
            byte[]? outputBuffer = ArrayPool<byte>.Shared.Rent(Math.Min(maximumOutputLength, InitialChunkOutputSize));
            int totalBytesWritten = 0;
            try
            {
                while (true)
                {
                    int availableOutputLength = Math.Min(outputBuffer.Length, maximumOutputLength) - totalBytesWritten;
                    OperationStatus status = encoder.Compress(
                        source,
                        outputBuffer.AsSpan(totalBytesWritten, availableOutputLength),
                        out int bytesConsumed,
                        out int bytesWritten,
                        operation);

                    source = source.Slice(bytesConsumed);
                    totalBytesWritten += bytesWritten;

                    if (status == OperationStatus.Done && source.IsEmpty)
                    {
                        ChunkOutput result = new(outputBuffer, totalBytesWritten);
                        outputBuffer = null;
                        return result;
                    }

                    if (status != OperationStatus.DestinationTooSmall)
                    {
                        throw new InvalidOperationException(SR.BrotliStream_Compress_InvalidData);
                    }

                    if (outputBuffer.Length >= maximumOutputLength)
                    {
                        return null;
                    }

                    byte[] largerBuffer = ArrayPool<byte>.Shared.Rent(Math.Min(maximumOutputLength, checked(outputBuffer.Length * 2)));
                    outputBuffer.AsSpan(0, totalBytesWritten).CopyTo(largerBuffer);
                    ArrayPool<byte>.Shared.Return(outputBuffer);
                    outputBuffer = largerBuffer;
                }
            }
            finally
            {
                if (outputBuffer is not null)
                {
                    ArrayPool<byte>.Shared.Return(outputBuffer);
                }
            }
        }
    }

    private readonly struct ChunkOutput(byte[] buffer, int length)
    {
        internal byte[] Buffer { get; } = buffer;
        internal int Length { get; } = length;
    }
}
