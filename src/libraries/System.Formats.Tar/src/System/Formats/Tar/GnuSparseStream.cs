// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace System.Formats.Tar
{
    // Stream that wraps the raw data section of a GNU sparse format 1.0 PAX entry and
    // expands it to the virtual file size by inserting zeros for sparse holes.
    //
    // The raw data section layout:
    //   [sparse map text: numSegs\n, then pairs of offset\n numbytes\n]
    //   [zero padding to the next 512-byte block boundary]
    //   [packed non-zero data segments, stored sequentially]
    //
    // This stream presents a virtual file of size 'realSize' where:
    //   - regions covered by sparse map segments contain the packed data
    //   - all other regions (holes) read as zero bytes
    internal sealed class GnuSparseStream : Stream
    {
        // Caps the segment count to prevent excessive memory allocation from malformed archives.
        // Each segment entry occupies 24 bytes, so 1M segments = 24 MB.
        private const int MaxSparseSegments = 1_000_000;
        private const int InitialSparseSegmentCapacity = 16;

        private readonly Stream _rawStream;
        private bool _isDisposed;
        private readonly long _realSize;

        // Sparse map state — initialized lazily on first Read to avoid consuming the raw
        // stream before TarWriter has a chance to copy the condensed data.
        // Published only after all declared records have been parsed and validated.
        private List<SparseSegment>? _segments;

        private long _virtualPosition; // current position in the virtual (expanded) file

        // For non-seekable streams: tracks how many bytes of packed data have been consumed
        // so we can skip forward when there are holes between segments.
        private long _nextPackedOffset;

        // Cached segment index for sequential read optimization.
        // For typical forward sequential reads, this avoids repeated binary searches.
        private int _currentSegmentIndex;

        internal GnuSparseStream(Stream rawStream, long realSize)
        {
            _rawStream = rawStream;
            _realSize = realSize;
        }

        // Parses the sparse map on first read. Populates _segments once all declared
        // records have been read and validated.
        // Throws InvalidDataException if the sparse map is malformed.
        private async ValueTask EnsureInitializedCoreAsync<TAdapter>(CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            if (_segments is not null)
            {
                return;
            }

            _segments = await ParseSparseMapCoreAsync<TAdapter>(_rawStream, _realSize, cancellationToken).ConfigureAwait(false);
        }

        public override bool CanRead => !_isDisposed;
        public override bool CanSeek => !_isDisposed && _rawStream.CanSeek;
        public override bool CanWrite => false;

        public override long Length
        {
            get
            {
                ThrowIfDisposed();
                return _realSize;
            }
        }

        public override long Position
        {
            get
            {
                ThrowIfDisposed();
                return _virtualPosition;
            }
            set
            {
                ThrowIfDisposed();
                if (!_rawStream.CanSeek)
                {
                    throw new NotSupportedException(SR.IO_NotSupported_UnseekableStream);
                }
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                _virtualPosition = value;
                // _currentSegmentIndex is not reset here; FindSegmentFromCurrent handles
                // backward seeks using binary search.
            }
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            ThrowIfDisposed();
            if (!_rawStream.CanSeek)
            {
                throw new NotSupportedException(SR.IO_NotSupported_UnseekableStream);
            }

            long newPosition = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _virtualPosition + offset,
                SeekOrigin.End => _realSize + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin)),
            };

            if (newPosition < 0)
            {
                throw new IOException(SR.IO_SeekBeforeBegin);
            }

            _virtualPosition = newPosition;
            // _currentSegmentIndex is not reset here; see the Position setter for why.
            return _virtualPosition;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> destination)
        {
            ThrowIfDisposed();
            if (destination.IsEmpty || _virtualPosition >= _realSize)
            {
                return 0;
            }

            int toRead = (int)Math.Min(destination.Length, _realSize - _virtualPosition);
            byte[] rented = ArrayPool<byte>.Shared.Rent(toRead);
            try
            {
                ValueTask<int> vt = ReadCoreAsync<SyncReadWriteAdapter>(rented.AsMemory(0, toRead), CancellationToken.None);
                Debug.Assert(vt.IsCompleted, "Synchronous Read completed asynchronously.");
                int bytesRead = vt.GetAwaiter().GetResult();
                rented.AsSpan(0, bytesRead).CopyTo(destination);
                return bytesRead;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<int>(cancellationToken);
            }
            ValidateBufferArguments(buffer, offset, count);
            return ReadAsync(new Memory<byte>(buffer, offset, count), cancellationToken).AsTask();
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromCanceled<int>(cancellationToken);
            }
            ThrowIfDisposed();
            if (buffer.IsEmpty || _virtualPosition >= _realSize)
            {
                return ValueTask.FromResult(0);
            }
            return ReadCoreAsync<AsyncReadWriteAdapter>(buffer, cancellationToken);
        }

        private async ValueTask<int> ReadCoreAsync<TAdapter>(Memory<byte> buffer, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            await EnsureInitializedCoreAsync<TAdapter>(cancellationToken).ConfigureAwait(false);
            Debug.Assert(_segments is not null);

            int toRead = (int)Math.Min(buffer.Length, _realSize - _virtualPosition);
            buffer = buffer.Slice(0, toRead);

            int totalFilled = 0;
            while (totalFilled < toRead)
            {
                long vPos = _virtualPosition + totalFilled;
                int segIdx = FindSegmentFromCurrent(vPos);

                if (segIdx < 0)
                {
                    long nextSegStart = ~segIdx < _segments.Count ? _segments[~segIdx].Offset : _realSize;
                    int zeroCount = (int)Math.Min(toRead - totalFilled, nextSegStart - vPos);
                    buffer.Slice(totalFilled, zeroCount).Span.Clear();
                    totalFilled += zeroCount;
                }
                else
                {
                    SparseSegment segment = _segments[segIdx];
                    long offsetInSeg = vPos - segment.Offset;
                    long remainingInSeg = segment.Length - offsetInSeg;
                    int countToRead = (int)Math.Min(toRead - totalFilled, remainingInSeg);

                    long packedOffset = segment.PackedOffset + offsetInSeg;
                    int bytesRead = await ReadFromPackedDataCoreAsync<TAdapter>(buffer.Slice(totalFilled, countToRead), packedOffset, cancellationToken).ConfigureAwait(false);
                    totalFilled += bytesRead;
                    break;
                }
            }

            _virtualPosition += totalFilled;
            return totalFilled;
        }

        // Exposes the underlying raw stream for callers that need to access the condensed data.
        internal Stream BaseStream => _rawStream;

        // Copies only the populated segments of this sparse entry to the given destination FileStream,
        // seeking over holes so they remain unwritten. On file systems that support sparse files (most
        // modern Unix file systems and NTFS when the file has been marked sparse via FSCTL_SET_SPARSE),
        // the holes will not consume disk space. On file systems without sparse support, the OS will
        // zero-fill the holes when SetLength is called below, producing an equivalent on-disk result
        // to a plain CopyTo (just without the up-front PreallocationSize reservation).
        //
        // The destination must be writable and seekable. The destination's final length will equal
        // the entry's real (expanded) size.
        internal void CopyPopulatedDataTo(FileStream destination)
        {
            ValueTask vt = CopyPopulatedDataToCoreAsync<SyncReadWriteAdapter>(destination, CancellationToken.None);
            Debug.Assert(vt.IsCompleted, "Synchronous CopyPopulatedDataTo completed asynchronously.");
            vt.GetAwaiter().GetResult();
        }

        // Async counterpart to CopyPopulatedDataTo.
        internal ValueTask CopyPopulatedDataToAsync(FileStream destination, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return ValueTask.FromCanceled(cancellationToken);
            }

            return CopyPopulatedDataToCoreAsync<AsyncReadWriteAdapter>(destination, cancellationToken);
        }

        private async ValueTask CopyPopulatedDataToCoreAsync<TAdapter>(FileStream destination, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            ThrowIfDisposed();
            await EnsureInitializedCoreAsync<TAdapter>(cancellationToken).ConfigureAwait(false);
            Debug.Assert(_segments is not null);

            byte[] buffer = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                for (int i = 0; i < _segments.Count; i++)
                {
                    SparseSegment segment = _segments[i];
                    if (segment.Length == 0)
                    {
                        continue;
                    }

                    destination.Position = segment.Offset;
                    long written = 0;
                    while (written < segment.Length)
                    {
                        int toRead = (int)Math.Min(segment.Length - written, buffer.Length);
                        int bytesRead = await ReadFromPackedDataCoreAsync<TAdapter>(buffer.AsMemory(0, toRead), segment.PackedOffset + written, cancellationToken).ConfigureAwait(false);
                        if (bytesRead == 0)
                        {
                            throw new EndOfStreamException();
                        }
                        await TAdapter.WriteAsync(destination, buffer.AsMemory(0, bytesRead), cancellationToken).ConfigureAwait(false);
                        written += bytesRead;
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            // Extend the destination to the full real size so any trailing hole is materialized
            // (as an unallocated extent on sparse-capable file systems, or as zeros otherwise).
            if (destination.Length < _realSize)
            {
                destination.SetLength(_realSize);
            }

            _virtualPosition = _realSize;
        }

        // Reads from the packed data at the given packedOffset.
        // After EnsureInitialized, the raw stream is positioned at the start of the packed data and
        // _nextPackedOffset tracks how far into the packed data we've read.
        // Returns the number of bytes actually read (may be less than destination.Length).
        private async ValueTask<int> ReadFromPackedDataCoreAsync<TAdapter>(Memory<byte> destination, long packedOffset, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            long skipBytes = packedOffset - _nextPackedOffset;
            if (skipBytes < 0 && !_rawStream.CanSeek)
            {
                throw new InvalidOperationException(SR.IO_NotSupported_UnseekableStream);
            }
            if (skipBytes != 0)
            {
                await TarHelpers.AdvanceStreamCoreAsync<TAdapter>(_rawStream, skipBytes, cancellationToken).ConfigureAwait(false);
            }
            int bytesRead = await TAdapter.ReadAsync(_rawStream, destination, cancellationToken).ConfigureAwait(false);
            _nextPackedOffset = packedOffset + bytesRead;
            return bytesRead;
        }

        // Finds the segment containing virtualPosition.
        // Uses a sequential hint (_currentSegmentIndex) for O(1) amortized forward reads,
        // and falls back to binary search when seeking backward or jumping into already-passed regions.
        // Returns the segment index if found, or the bitwise complement of the
        // insertion point (a negative number) if virtualPosition is in a hole.
        private int FindSegmentFromCurrent(long virtualPosition)
        {
            Debug.Assert(_segments is not null);

            if (_segments.Count == 0)
            {
                return ~0;
            }

            // If the hint is past all segments, check for backward seek.
            if (_currentSegmentIndex >= _segments.Count)
            {
                SparseSegment lastSegment = _segments[_segments.Count - 1];
                long lastEnd = lastSegment.Offset + lastSegment.Length;
                if (virtualPosition >= lastEnd)
                {
                    // Still in the trailing hole — no search needed.
                    return ~_segments.Count;
                }
                // Seeked back into segment range; use binary search over the full list.
                int result = BinarySearchSegment(virtualPosition, 0, _segments.Count - 1);
                _currentSegmentIndex = result >= 0 ? result : ~result;
                return result;
            }

            // If position is before the current hint, use binary search (handles backward seeks).
            if (virtualPosition < _segments[_currentSegmentIndex].Offset)
            {
                int result = BinarySearchSegment(virtualPosition, 0, _currentSegmentIndex - 1);
                _currentSegmentIndex = result >= 0 ? result : ~result;
                return result;
            }

            // Scan forward from the current hint (O(1) amortized for sequential reads).
            while (_currentSegmentIndex < _segments.Count)
            {
                SparseSegment segment = _segments[_currentSegmentIndex];
                if (virtualPosition < segment.Offset)
                {
                    // Position is in a hole before the current segment.
                    return ~_currentSegmentIndex;
                }
                if (virtualPosition < segment.Offset + segment.Length)
                {
                    // Position is within the current segment.
                    return _currentSegmentIndex;
                }
                // Position is past this segment; advance to the next.
                _currentSegmentIndex++;
            }
            return ~_segments.Count; // Past all segments.
        }

        // Binary search over sorted segments in the range [lo, hi].
        // Returns the segment index if found, or ~insertionPoint if virtualPosition is in a hole.
        private int BinarySearchSegment(long virtualPosition, int lo, int hi)
        {
            Debug.Assert(_segments is not null);
            while (lo <= hi)
            {
                int mid = lo + (hi - lo) / 2;
                SparseSegment segment = _segments[mid];
                if (virtualPosition < segment.Offset)
                {
                    hi = mid - 1;
                }
                else if (virtualPosition >= segment.Offset + segment.Length)
                {
                    lo = mid + 1;
                }
                else
                {
                    return mid;
                }
            }
            return ~lo;
        }

        // Parses the sparse map from rawStream (positioned at the start of the data section).
        // The map format is: numSegments\n, then pairs of offset\n numbytes\n.
        // After the map text, there is zero-padding to the next 512-byte block boundary,
        // and then the packed data begins.
        //
        // Returns the validated parsed segments once all declared records have been received.
        private static async ValueTask<List<SparseSegment>> ParseSparseMapCoreAsync<TAdapter>(
            Stream rawStream, long realSize, CancellationToken cancellationToken)
            where TAdapter : IReadWriteAdapter
        {
            // The buffer is 2 * RecordSize (1024 bytes) and each fill reads exactly RecordSize (512)
            // bytes. This guarantees that the total bytes read is always a multiple of RecordSize,
            // so the stream is already positioned at the start of the packed data when this method returns.
            int bufferSize = 2 * TarHelpers.RecordSize;
            byte[] bytes = ArrayPool<byte>.Shared.Rent(bufferSize);

            try
            {
                int activeStart = 0;
                int availableStart = 0;

                // Compact the buffer and read exactly one RecordSize (512) block.
                // Returns true if bytes were read, false on EOF.
                async ValueTask<bool> FillBufferAsync()
                {
                    int active = availableStart - activeStart;
                    if (active > 0 && activeStart > 0)
                    {
                        bytes.AsSpan(activeStart, active).CopyTo(bytes);
                    }
                    activeStart = 0;
                    availableStart = active;

                    int newBytes = await TAdapter.ReadAtLeastAsync(rawStream, bytes.AsMemory(availableStart, TarHelpers.RecordSize), TarHelpers.RecordSize, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);

                    availableStart += newBytes;
                    return newBytes > 0;
                }

                // Reads a newline-terminated decimal line from the buffer, refilling as needed.
                // Returns the parsed value. Throws InvalidDataException if the line is malformed.
                async ValueTask<long> ReadLineAsync()
                {
                    while (true)
                    {
                        int nlIdx = bytes.AsSpan(activeStart, availableStart - activeStart).IndexOf((byte)'\n');
                        if (nlIdx >= 0)
                        {
                            ReadOnlySpan<byte> span = bytes.AsSpan(activeStart, nlIdx);
                            if (!Utf8Parser.TryParse(span, out long value, out int consumed) || consumed != span.Length)
                            {
                                throw new InvalidDataException(SR.TarInvalidNumber);
                            }
                            activeStart += nlIdx + 1;
                            return value;
                        }

                        if ((availableStart - activeStart) + TarHelpers.RecordSize > bufferSize)
                        {
                            // Even after compaction, another block would not fit: the line is too long.
                            throw new InvalidDataException(SR.TarInvalidNumber);
                        }

                        if (!await FillBufferAsync().ConfigureAwait(false))
                        {
                            // EOF before newline.
                            throw new InvalidDataException(SR.TarInvalidNumber);
                        }
                    }
                }

                await FillBufferAsync().ConfigureAwait(false);

                long numSegments = await ReadLineAsync().ConfigureAwait(false);
                if ((ulong)numSegments > MaxSparseSegments)
                {
                    throw new InvalidDataException(SR.TarInvalidNumber);
                }

                int declaredCount = (int)numSegments;
                List<SparseSegment> segments = new List<SparseSegment>(Math.Min(declaredCount, InitialSparseSegmentCapacity));
                long packedOffsetSum = 0;
                long previousEnd = 0;
                for (int i = 0; i < declaredCount; i++)
                {
                    long offset = await ReadLineAsync().ConfigureAwait(false);
                    long length = await ReadLineAsync().ConfigureAwait(false);

                    // Validate segment ordering and bounds. Avoid overflow by checking length separately.
                    if (offset < previousEnd || length < 0 || offset > realSize || length > realSize - offset)
                    {
                        throw new InvalidDataException(SR.TarInvalidNumber);
                    }

                    long nextPackedOffsetSum;
                    try
                    {
                        nextPackedOffsetSum = checked(packedOffsetSum + length);
                    }
                    catch (OverflowException ex)
                    {
                        throw new InvalidDataException(SR.TarInvalidNumber, ex);
                    }

                    previousEnd = offset + length;

                    if (segments.Count == segments.Capacity)
                    {
                        segments.Capacity = Math.Min(segments.Capacity * 2, declaredCount);
                    }
                    segments.Add(new SparseSegment(offset, length, packedOffsetSum));
                    packedOffsetSum = nextPackedOffsetSum;
                }

                // Since each FillBuffer call reads exactly RecordSize (512) bytes, the total bytes
                // read is always a multiple of RecordSize (mapBytesConsumed + padding), so the stream
                // is already positioned at the start of the packed data.
                return segments;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(bytes);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_isDisposed)
            {
                _rawStream.Dispose();
            }
            _isDisposed = true;
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_isDisposed)
            {
                await _rawStream.DisposeAsync().ConfigureAwait(false);
            }
            _isDisposed = true;
            await base.DisposeAsync().ConfigureAwait(false);
        }

        public override void Flush() { }

        public override Task FlushAsync(CancellationToken cancellationToken) =>
            cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

        public override void SetLength(long value) => throw new NotSupportedException(SR.IO_NotSupported_UnwritableStream);

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException(SR.IO_NotSupported_UnwritableStream);

        private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_isDisposed, this);

        private readonly struct SparseSegment(long offset, long length, long packedOffset)
        {
            public long Offset { get; } = offset;
            public long Length { get; } = length;
            public long PackedOffset { get; } = packedOffset;
        }
    }
}
