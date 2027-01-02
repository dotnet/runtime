// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace System.IO.Compression
{
    /// <summary>
    /// Provides methods and static methods to encode data in a streamless, non-allocating, and performant manner using the Deflate data format specification.
    /// </summary>
    public sealed class DeflateEncoder : IDisposable
    {
        private ZLibNative.ZLibStreamHandle? _state;
        private bool _disposed;
        private bool _finished;
        private bool _hasStashedByte;
        private byte _stashedByte;

        /// <summary>
        /// Initializes a new instance of the <see cref="DeflateEncoder"/> class using the default quality.
        /// </summary>
        /// <exception cref="IOException">Failed to create the <see cref="DeflateEncoder"/> instance.</exception>
        public DeflateEncoder()
            : this(ZLibNative.DefaultQuality)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DeflateEncoder"/> class using the specified quality.
        /// </summary>
        /// <param name="quality">The compression quality value between 0 (no compression) and 9 (maximum compression), or -1 to use the default value.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="quality"/> is not in the valid range (0-9 or -1).</exception>
        /// <exception cref="IOException">Failed to create the <see cref="DeflateEncoder"/> instance.</exception>
        public DeflateEncoder(int quality)
            : this(quality, ZLibNative.DefaultWindowLog)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DeflateEncoder"/> class using the specified options.
        /// </summary>
        /// <param name="options">The compression options.</param>
        /// <exception cref="ArgumentNullException"><paramref name="options"/> is null.</exception>
        /// <exception cref="IOException">Failed to create the <see cref="DeflateEncoder"/> instance.</exception>
        public DeflateEncoder(ZLibCompressionOptions options)
            : this(options, CompressionFormat.Deflate)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DeflateEncoder"/> class using the specified quality and window size.
        /// </summary>
        /// <param name="quality">The compression quality value between 0 (no compression) and 9 (maximum compression), or -1 to use the default value.</param>
        /// <param name="windowLog2">The base-2 logarithm of the window size (8-15), or -1 to use the default value. Larger values result in better compression at the expense of memory usage.</param>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="quality"/> is not in the valid range (0-9 or -1), or <paramref name="windowLog2"/> is not in the valid range (8-15 or -1).</exception>
        /// <exception cref="IOException">Failed to create the <see cref="DeflateEncoder"/> instance.</exception>
        public DeflateEncoder(int quality, int windowLog2)
            : this(quality, windowLog2, CompressionFormat.Deflate)
        {
        }

        /// <summary>
        /// Internal constructor that accepts quality, windowLog2 (8-15), and format.
        /// Validates both parameters and transforms windowLog2 to windowBits based on format.
        /// </summary>
        internal DeflateEncoder(int quality, int windowLog2, CompressionFormat format)
        {
            ValidateQuality(quality);
            ValidateWindowLog(windowLog2);

            int windowBits = CompressionFormatHelper.ResolveWindowBits(windowLog2, format);

            int memLevel = quality == (int)ZLibNative.CompressionLevel.NoCompression
                ? ZLibNative.Deflate_NoCompressionMemLevel
                : ZLibNative.Deflate_DefaultMemLevel;

            _state = ZLibNative.ZLibStreamHandle.CreateForDeflate(
                (ZLibNative.CompressionLevel)quality,
                windowBits,
                memLevel,
                ZLibNative.CompressionStrategy.DefaultStrategy);
        }

        /// <summary>
        /// Internal constructor that accepts ZLibCompressionOptions and format.
        /// </summary>
        internal DeflateEncoder(ZLibCompressionOptions options, CompressionFormat format)
        {
            ArgumentNullException.ThrowIfNull(options);

            int windowBits = CompressionFormatHelper.ResolveWindowBits(options.WindowLog2, format);

            int memLevel = options.CompressionLevel == (int)ZLibNative.CompressionLevel.NoCompression
                ? ZLibNative.Deflate_NoCompressionMemLevel
                : ZLibNative.Deflate_DefaultMemLevel;

            _state = ZLibNative.ZLibStreamHandle.CreateForDeflate(
                (ZLibNative.CompressionLevel)options.CompressionLevel,
                windowBits,
                memLevel,
                (ZLibNative.CompressionStrategy)options.CompressionStrategy);
        }

        private static void ValidateQuality(int quality)
        {
            if (quality != -1)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(quality, ZLibNative.MinQuality, nameof(quality));
                ArgumentOutOfRangeException.ThrowIfGreaterThan(quality, ZLibNative.MaxQuality, nameof(quality));
            }
        }

        private static void ValidateWindowLog(int windowLog2)
        {
            if (windowLog2 != -1)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(windowLog2, ZLibNative.MinWindowLog, nameof(windowLog2));
                ArgumentOutOfRangeException.ThrowIfGreaterThan(windowLog2, ZLibNative.MaxWindowLog, nameof(windowLog2));
            }
        }

        /// <summary>
        /// Frees and disposes unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            _disposed = true;
            _state?.Dispose();
            _state = null;
        }

        private void EnsureNotDisposed()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
        }

        /// <summary>
        /// Gets the maximum expected compressed length for the provided input size.
        /// </summary>
        /// <param name="inputLength">The input size to get the maximum expected compressed length from.</param>
        /// <returns>A number representing the maximum compressed length for the provided input size.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="inputLength"/> is negative.</exception>
        public static long GetMaxCompressedLength(long inputLength)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(inputLength);

            // This method does not know which windowLog2 or quality the caller will use, so
            // compute the maximum of the bounds used by zlib-ng's deflateBound(). The code below mimics the logic
            // to compute the maximum possible size returned by deflateBound. Our API doesn't expose all knobs
            // so z_stream's strstart and gzhead are always null. We also don't handle the s390 corner case.
            ulong sourceLength = (ulong)inputLength;
            const ulong wrapLength = 6; // GZIP_WRAPLEN is 18, GZipEncoder compensates for the rest
            ulong maxCompressedLength = sourceLength + ((sourceLength + 7) >> 3) + ((sourceLength + 63) >> 6) + 5;
            ulong storedBlockBound = sourceLength + (sourceLength >> 5) + (sourceLength >> 7) + (sourceLength >> 11) + 7;

            maxCompressedLength = Math.Max(maxCompressedLength, storedBlockBound) + wrapLength;

            if (maxCompressedLength > long.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(inputLength));
            }

            return (long)maxCompressedLength;
        }

        /// <summary>
        /// Compresses a read-only byte span into a destination span.
        /// </summary>
        /// <param name="source">A read-only span of bytes containing the source data to compress.</param>
        /// <param name="destination">When this method returns, a byte span where the compressed data is stored.</param>
        /// <param name="bytesConsumed">When this method returns, the total number of bytes that were read from <paramref name="source"/>.</param>
        /// <param name="bytesWritten">When this method returns, the total number of bytes that were written to <paramref name="destination"/>.</param>
        /// <param name="isFinalBlock"><see langword="true"/> to finalize the internal stream, which prevents adding more input data when this method returns; <see langword="false"/> to allow the encoder to postpone the production of output until it has processed enough input.</param>
        /// <returns>One of the enumeration values that describes the status with which the span-based operation finished.</returns>
        public OperationStatus Compress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesConsumed, out int bytesWritten, bool isFinalBlock)
        {
            EnsureNotDisposed();
            Debug.Assert(_state is not null);

            bytesConsumed = 0;
            bytesWritten = 0;

            if (_hasStashedByte)
            {
                if (destination.IsEmpty)
                {
                    return OperationStatus.DestinationTooSmall;
                }

                WriteStashedByte(ref destination, ref bytesWritten);
            }

            if (_finished)
            {
                return OperationStatus.Done;
            }

            if (source.IsEmpty && !isFinalBlock)
            {
                return OperationStatus.Done;
            }

            if (destination.IsEmpty)
            {
                // The stashed byte may have been the last byte of the stream; probe to find out.
                if (bytesWritten > 0 && source.IsEmpty)
                {
                    Debug.Assert(isFinalBlock);
                    return GetCompressStatus(FinishWithFullOutput(), isFinalBlock, inputRemaining: false, outputFull: true);
                }

                return OperationStatus.DestinationTooSmall;
            }

            ZLibNative.FlushCode flushCode = isFinalBlock ? ZLibNative.FlushCode.Finish : ZLibNative.FlushCode.NoFlush;

            // SAFETY: To be audited
            unsafe
            {
                fixed (byte* inputPtr = &MemoryMarshal.GetReference(source))
                fixed (byte* outputPtr = &MemoryMarshal.GetReference(destination))
                {
                    _state.NextIn = (IntPtr)inputPtr;
                    _state.AvailIn = (uint)source.Length;
                    _state.NextOut = (IntPtr)outputPtr;
                    _state.AvailOut = (uint)destination.Length;

                    ZLibNative.ErrorCode errorCode = _state.Deflate(flushCode);

                    bytesConsumed = source.Length - (int)_state.AvailIn;
                    bytesWritten += destination.Length - (int)_state.AvailOut;

                    bool inputRemaining = _state.AvailIn != 0;
                    bool outputFull = _state.AvailOut == 0;

                    if (errorCode == ZLibNative.ErrorCode.Ok && isFinalBlock && !inputRemaining && outputFull)
                    {
                        errorCode = FinishWithFullOutput();
                    }

                    return GetCompressStatus(errorCode, isFinalBlock, inputRemaining, outputFull);
                }
            }
        }

        private OperationStatus GetCompressStatus(ZLibNative.ErrorCode errorCode, bool isFinalBlock, bool inputRemaining, bool outputFull)
        {
            Debug.Assert(_state is not null);

            OperationStatus status = errorCode switch
            {
                ZLibNative.ErrorCode.Ok when isFinalBlock => OperationStatus.DestinationTooSmall,
                ZLibNative.ErrorCode.Ok => inputRemaining
                    ? OperationStatus.DestinationTooSmall
                    : OperationStatus.Done,
                ZLibNative.ErrorCode.StreamEnd => _hasStashedByte
                    ? OperationStatus.DestinationTooSmall
                    : OperationStatus.Done,
                ZLibNative.ErrorCode.BufError => outputFull
                    ? OperationStatus.DestinationTooSmall
                    : OperationStatus.Done,
                _ => throw new ZLibException(SR.ZLibErrorUnexpected, "deflate", (int)errorCode, _state.GetErrorMessage())
            };

            // Track if compression is finished
            if (isFinalBlock && errorCode == ZLibNative.ErrorCode.StreamEnd)
            {
                _finished = true;
            }

            return status;
        }

        // Workaround for a zlib-ng bug: when the final deflate block exactly fills the output buffer,
        // deflate(Z_FINISH) returns Z_OK instead of Z_STREAM_END even if no output is pending, and it
        // rejects a subsequent call with an empty output buffer. Probe with an internal one-byte buffer
        // so that an exactly-sized destination is reported as Done; a byte produced by the probe is
        // stashed and returned at the start of the next call.
        // Upstream report: https://github.com/madler/zlib/issues/1300
        // zlib-ng fix: https://github.com/zlib-ng/zlib-ng/pull/2559
        private ZLibNative.ErrorCode FinishWithFullOutput()
        {
            Debug.Assert(_state is not null);
            Debug.Assert(!_hasStashedByte);

            byte probe = 0;
            ZLibNative.ErrorCode errorCode;

            // SAFETY: The pointer to the local probe byte is only used by the Deflate call below and is cleared before returning.
            unsafe
            {
                _state.NextIn = IntPtr.Zero;
                _state.AvailIn = 0;
                _state.NextOut = (IntPtr)(&probe);
                _state.AvailOut = 1;

                errorCode = _state.Deflate(ZLibNative.FlushCode.Finish);

                _state.NextOut = IntPtr.Zero;
            }

            if (_state.AvailOut == 0)
            {
                _stashedByte = probe;
                _hasStashedByte = true;
            }

            return errorCode;
        }

        private void WriteStashedByte(ref Span<byte> destination, ref int bytesWritten)
        {
            Debug.Assert(_hasStashedByte && !destination.IsEmpty);

            destination[0] = _stashedByte;
            destination = destination.Slice(1);
            bytesWritten++;
            _hasStashedByte = false;
        }

        /// <summary>
        /// Compresses an empty read-only span of bytes into its destination, ensuring that output is produced for all the processed input.
        /// </summary>
        /// <param name="destination">When this method returns, a span of bytes where the compressed data will be stored.</param>
        /// <param name="bytesWritten">When this method returns, the total number of bytes that were written to <paramref name="destination"/>.</param>
        /// <returns>One of the enumeration values that describes the status with which the operation finished.</returns>
        public OperationStatus Flush(Span<byte> destination, out int bytesWritten)
        {
            EnsureNotDisposed();
            Debug.Assert(_state is not null);

            if (_hasStashedByte)
            {
                // The probe used Z_FINISH, so continue finalizing instead of calling Z_SYNC_FLUSH.
                return Compress(ReadOnlySpan<byte>.Empty, destination, out _, out bytesWritten, isFinalBlock: true);
            }

            if (_finished)
            {
                bytesWritten = 0;
                return OperationStatus.Done;
            }

            // SAFETY: To be audited
            unsafe
            {
                fixed (byte* outputPtr = &MemoryMarshal.GetReference(destination))
                {
                    _state.NextIn = IntPtr.Zero;
                    _state.AvailIn = 0;
                    _state.NextOut = (IntPtr)outputPtr;
                    _state.AvailOut = (uint)destination.Length;

                    ZLibNative.ErrorCode errorCode = _state.Deflate(ZLibNative.FlushCode.SyncFlush);

                    bytesWritten = destination.Length - (int)_state.AvailOut;

                    return errorCode switch
                    {
                        ZLibNative.ErrorCode.Ok => _state.AvailOut == 0
                            ? OperationStatus.DestinationTooSmall
                            : OperationStatus.Done,
                        ZLibNative.ErrorCode.StreamEnd => OperationStatus.Done,
                        ZLibNative.ErrorCode.BufError => _state.AvailOut == 0
                            ? OperationStatus.DestinationTooSmall
                            : OperationStatus.Done,
                        _ => throw new ZLibException(SR.ZLibErrorUnexpected, "deflate", (int)errorCode, _state.GetErrorMessage())
                    };
                }
            }
        }

        /// <summary>
        /// Resets the encoder to its initial state so the same instance can be reused for a new, independent compression operation.
        /// </summary>
        /// <remarks>
        /// The encoder keeps the compression quality and window size it was created with. Any pending output or unflushed input from a previous, unfinished compression is discarded.
        /// </remarks>
        /// <exception cref="ObjectDisposedException">The encoder has been disposed.</exception>
        public void Reset()
        {
            EnsureNotDisposed();
            Debug.Assert(_state is not null);

            _state.DeflateReset();
            _finished = false;
            _hasStashedByte = false;
        }

        /// <summary>
        /// Tries to compress a source byte span into a destination span using the default quality.
        /// </summary>
        /// <param name="source">A read-only span of bytes containing the source data to compress.</param>
        /// <param name="destination">When this method returns, a span of bytes where the compressed data is stored.</param>
        /// <param name="bytesWritten">When this method returns, the total number of bytes that were written to <paramref name="destination"/>.</param>
        /// <returns><see langword="true"/> if the compression operation was successful; <see langword="false"/> otherwise.</returns>
        public static bool TryCompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten)
            => TryCompress(source, destination, out bytesWritten, ZLibNative.DefaultQuality, ZLibNative.DefaultWindowLog);

        /// <summary>
        /// Tries to compress a source byte span into a destination span using the specified quality.
        /// </summary>
        /// <param name="source">A read-only span of bytes containing the source data to compress.</param>
        /// <param name="destination">When this method returns, a span of bytes where the compressed data is stored.</param>
        /// <param name="bytesWritten">When this method returns, the total number of bytes that were written to <paramref name="destination"/>.</param>
        /// <param name="quality">The compression quality value between 0 (no compression) and 9 (maximum compression), or -1 to use the default value.</param>
        /// <returns><see langword="true"/> if the compression operation was successful; <see langword="false"/> otherwise.</returns>
        public static bool TryCompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten, int quality)
            => TryCompress(source, destination, out bytesWritten, quality, ZLibNative.DefaultWindowLog);

        /// <summary>
        /// Tries to compress a source byte span into a destination span using the specified quality and window size.
        /// </summary>
        /// <param name="source">A read-only span of bytes containing the source data to compress.</param>
        /// <param name="destination">When this method returns, a span of bytes where the compressed data is stored.</param>
        /// <param name="bytesWritten">When this method returns, the total number of bytes that were written to <paramref name="destination"/>.</param>
        /// <param name="quality">The compression quality value between 0 (no compression) and 9 (maximum compression), or -1 to use the default value.</param>
        /// <param name="windowLog2">The base-2 logarithm of the window size (8-15), or -1 to use the default value. Larger values result in better compression at the expense of memory usage.</param>
        /// <returns><see langword="true"/> if the compression operation was successful; <see langword="false"/> otherwise.</returns>
        public static bool TryCompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten, int quality, int windowLog2)
        {
            using var encoder = new DeflateEncoder(quality, windowLog2);
            OperationStatus status = encoder.Compress(source, destination, out int consumed, out bytesWritten, isFinalBlock: true);

            bool success = status == OperationStatus.Done && consumed == source.Length;
            if (!success)
            {
                bytesWritten = 0;
            }

            return success;
        }
    }
}
