// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using Xunit;

namespace System.IO.Compression
{
    public abstract class ZLibEncoderDecoderTestBase : EncoderDecoderTestBase
    {
        protected override bool SupportsDictionaries => false;
        protected override bool SupportsReset => true;

        protected override string WindowLogParamName => "windowLog2";
        protected override string InputLengthParamName => "inputLength";

        // Quality maps to zlib compression level (0-9)
        protected override int ValidQuality => 6;
        protected override int ValidWindowLog => 15;
        protected override int MinQuality => 0;
        protected override int MaxQuality => 9;
        protected override int MinWindowLog => 8;
        protected override int MaxWindowLog => 15;

        protected override int InvalidQualityTooLow => -2;
        protected override int InvalidQualityTooHigh => 10;
        protected override int InvalidWindowLogTooLow => 7;
        protected override int InvalidWindowLogTooHigh => 16;

        protected abstract EncoderAdapter CreateEncoder(ZLibCompressionOptions options);

        protected override EncoderAdapter CreateEncoder(DictionaryAdapter dictionary, int windowLog) =>
            throw new NotSupportedException();

        protected override DecoderAdapter CreateDecoder(DictionaryAdapter dictionary) =>
            throw new NotSupportedException();

        protected override DictionaryAdapter CreateDictionary(ReadOnlySpan<byte> dictionaryData, int quality) =>
            throw new NotSupportedException();

        protected override bool TryCompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten, DictionaryAdapter dictionary, int windowLog2) =>
            throw new NotSupportedException();

        protected override bool TryDecompress(ReadOnlySpan<byte> source, Span<byte> destination, out int bytesWritten, DictionaryAdapter dictionary) =>
            throw new NotSupportedException();

        [Fact]
        public void Encoder_Ctor_NullOptions_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => CreateEncoder(null!));
        }

        [Theory]
        [InlineData(ZLibCompressionStrategy.Default)]
        [InlineData(ZLibCompressionStrategy.Filtered)]
        [InlineData(ZLibCompressionStrategy.HuffmanOnly)]
        [InlineData(ZLibCompressionStrategy.RunLengthEncoding)]
        [InlineData(ZLibCompressionStrategy.Fixed)]
        public void Encoder_CompressionStrategies(ZLibCompressionStrategy strategy)
        {
            byte[] input = CreateTestData();
            var options = new ZLibCompressionOptions
            {
                CompressionLevel = 6,
                CompressionStrategy = strategy
            };
            using var encoder = CreateEncoder(options);
            byte[] destination = new byte[GetMaxCompressedLength(input.Length)];

            OperationStatus status = encoder.Compress(input, destination, out int consumed, out int written, isFinalBlock: true);

            Assert.Equal(OperationStatus.Done, status);
            Assert.Equal(input.Length, consumed);
            Assert.True(written > 0);
        }

        [Fact]
        public void Decoder_InvalidData_ReturnsInvalidData()
        {
            byte[] invalidData = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

            using var decoder = CreateDecoder();
            byte[] decompressed = new byte[100];

            OperationStatus status = decoder.Decompress(invalidData, decompressed, out _, out _);

            Assert.Equal(OperationStatus.InvalidData, status);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(840)]
        public void TryCompress_WithExactDestinationSize_ReturnsTrue(int inputLength)
        {
            byte[] input = CreateTestData(inputLength);
            byte[] oversizedDestination = new byte[GetMaxCompressedLength(input.Length)];

            Assert.True(TryCompress(input, oversizedDestination, out int expectedBytesWritten));

            byte[] exactDestination = new byte[expectedBytesWritten];
            Assert.True(TryCompress(input, exactDestination, out int bytesWritten));
            Assert.Equal(expectedBytesWritten, bytesWritten);
            Assert.Equal(oversizedDestination.AsSpan(0, expectedBytesWritten).ToArray(), exactDestination);
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(0, 1)]
        [InlineData(840, 0)]
        [InlineData(840, 1)]
        public void Compress_FinalBlockWithExactOrOneByteShortDestination_ProducesCompleteOutput(int inputLength, int bytesShort)
        {
            byte[] input = CreateTestData(inputLength);
            byte[] expected = new byte[GetMaxCompressedLength(input.Length)];
            Assert.True(TryCompress(input, expected, out int expectedLength));

            byte[] destination = new byte[expectedLength];
            using var encoder = CreateEncoder();

            OperationStatus status = encoder.Compress(input, destination.AsSpan(0, expectedLength - bytesShort), out int consumed, out int written, isFinalBlock: true);

            Assert.Equal(input.Length, consumed);
            Assert.Equal(expectedLength - bytesShort, written);

            if (bytesShort == 0)
            {
                Assert.Equal(OperationStatus.Done, status);
            }
            else
            {
                Assert.Equal(OperationStatus.DestinationTooSmall, status);

                status = encoder.Compress(ReadOnlySpan<byte>.Empty, destination.AsSpan(written), out consumed, out int finalWritten, isFinalBlock: true);

                Assert.Equal(OperationStatus.Done, status);
                Assert.Equal(0, consumed);
                Assert.Equal(bytesShort, finalWritten);
            }

            Assert.Equal(expected.AsSpan(0, expectedLength).ToArray(), destination);

            status = encoder.Compress(ReadOnlySpan<byte>.Empty, Span<byte>.Empty, out _, out written, isFinalBlock: true);
            Assert.Equal(OperationStatus.Done, status);
            Assert.Equal(0, written);
        }

        [Fact]
        public void Reset_WithPendingFinalOutput_StartsNewStream()
        {
            byte[] destination = new byte[GetMaxCompressedLength(0)];
            Assert.True(TryCompress(ReadOnlySpan<byte>.Empty, destination, out int emptyLength));

            using var encoder = CreateEncoder();
            Assert.Equal(OperationStatus.DestinationTooSmall,
                encoder.Compress(ReadOnlySpan<byte>.Empty, destination.AsSpan(0, emptyLength - 1), out _, out int written, isFinalBlock: true));
            Assert.Equal(emptyLength - 1, written);

            encoder.Reset();

            byte[] input = CreateTestData(840);
            byte[] expected = new byte[GetMaxCompressedLength(input.Length)];
            Assert.True(TryCompress(input, expected, out int expectedLength));
            destination = new byte[expected.Length];

            Assert.Equal(OperationStatus.Done, encoder.Compress(input, destination, out int consumed, out written, isFinalBlock: true));
            Assert.Equal(input.Length, consumed);
            Assert.Equal(expectedLength, written);
            Assert.Equal(expected.AsSpan(0, expectedLength), destination.AsSpan(0, written));
        }

        [Theory]
        [InlineData(0, 1, 0)]
        [InlineData(0, 1, 1)]
        [InlineData(0, 1, 16)]
        [InlineData(840, 2, 1)]
        [InlineData(840, 2, 16)]
        public void Flush_WithPendingFinalOutput_CompletesStream(int inputLength, int bytesRemaining, int flushSize)
        {
            byte[] input = CreateTestData(inputLength);
            byte[] expected = new byte[GetMaxCompressedLength(input.Length)];
            Assert.True(TryCompress(input, expected, out int expectedLength));

            byte[] destination = new byte[expectedLength + flushSize];
            using var encoder = CreateEncoder();
            int initialSize = expectedLength - bytesRemaining;
            Assert.Equal(OperationStatus.DestinationTooSmall,
                encoder.Compress(input, destination.AsSpan(0, initialSize), out int consumed, out int written, isFinalBlock: true));
            Assert.Equal(input.Length, consumed);
            Assert.Equal(initialSize, written);

            Assert.Equal(flushSize < bytesRemaining ? OperationStatus.DestinationTooSmall : OperationStatus.Done,
                encoder.Flush(destination.AsSpan(written, flushSize), out int flushed));
            Assert.Equal(Math.Min(flushSize, bytesRemaining), flushed);
            written += flushed;

            Assert.Equal(OperationStatus.Done, encoder.Flush(destination.AsSpan(written, expectedLength - written), out flushed));
            Assert.Equal(expectedLength, written + flushed);
            Assert.Equal(expected.AsSpan(0, expectedLength), destination.AsSpan(0, expectedLength));
        }

        [Fact]
        public void Compress_FinalBlockWithOneByteDestinations_ProducesCompleteOutput()
        {
            byte[] input = CreateTestData(840);
            byte[] expected = new byte[GetMaxCompressedLength(input.Length)];
            Assert.True(TryCompress(input, expected, out int expectedLength));

            byte[] destination = new byte[expectedLength];
            using var encoder = CreateEncoder();
            int totalConsumed = 0;
            int totalWritten = 0;
            OperationStatus status;

            do
            {
                Assert.True(totalWritten < expectedLength);
                status = encoder.Compress(input.AsSpan(totalConsumed), destination.AsSpan(totalWritten, 1), out int consumed, out int written, isFinalBlock: true);
                totalConsumed += consumed;
                totalWritten += written;
            }
            while (status == OperationStatus.DestinationTooSmall);

            Assert.Equal(OperationStatus.Done, status);
            Assert.Equal(input.Length, totalConsumed);
            Assert.Equal(expectedLength, totalWritten);
            Assert.Equal(expected.AsSpan(0, expectedLength).ToArray(), destination);
        }
    }
}
