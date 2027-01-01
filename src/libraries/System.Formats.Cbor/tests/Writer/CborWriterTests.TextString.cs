// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Test.Cryptography;
using Xunit;

namespace System.Formats.Cbor.Tests
{
    public partial class CborWriterTests
    {
        [Theory]
        [InlineData("", "60")]
        [InlineData("a", "6161")]
        [InlineData("IETF", "6449455446")]
        [InlineData("\"\\", "62225c")]
        [InlineData("\u00fc", "62c3bc")]
        [InlineData("\u6c34", "63e6b0b4")]
        [InlineData("\ud800\udd51", "64f0908591")]
        public static void WriteTextString_SingleValue_HappyPath(string input, string hexExpectedEncoding)
        {
            byte[] expectedEncoding = hexExpectedEncoding.HexToByteArray();
            var writer = new CborWriter();
            writer.WriteTextString(input);
            AssertHelper.HexEqual(expectedEncoding, writer.Encode());
        }

        [Theory]
        [InlineData(new string[] { }, "7fff")]
        [InlineData(new string[] { "" }, "7f60ff")]
        [InlineData(new string[] { "ab", "" }, "7f62616260ff")]
        [InlineData(new string[] { "ab", "bc", "" }, "7f62616262626360ff")]
        public static void WriteTextString_IndefiniteLength_NoPatching_SingleValue_HappyPath(string[] chunkInputs, string hexExpectedEncoding)
        {
            byte[] expectedEncoding = hexExpectedEncoding.HexToByteArray();
            var writer = new CborWriter(convertIndefiniteLengthEncodings: false);
            Helpers.WriteChunkedTextString(writer, chunkInputs);
            AssertHelper.HexEqual(expectedEncoding, writer.Encode());
        }

        [Theory]
        [InlineData(new string[] { }, "60")]
        [InlineData(new string[] { "" }, "60")]
        [InlineData(new string[] { "ab", "" }, "626162")]
        [InlineData(new string[] { "ab", "bc", "" }, "6461626263")]
        [InlineData(new string[] { "\u00fca" }, "63c3bc61")]
        [InlineData(new string[] { "\u6c34" }, "63e6b0b4")]
        [InlineData(new string[] { "\ud800\udd51" }, "64f0908591")]
        [InlineData(new string[] { "\u00fc", "\u6c34" }, "65c3bce6b0b4")]
        public static void WriteTextString_IndefiniteLength_WithPatching_SingleValue_HappyPath(string[] chunkInputs, string hexExpectedEncoding)
        {
            byte[] expectedEncoding = hexExpectedEncoding.HexToByteArray();
            var writer = new CborWriter(convertIndefiniteLengthEncodings: true);
            Helpers.WriteChunkedTextString(writer, chunkInputs);
            AssertHelper.HexEqual(expectedEncoding, writer.Encode());
        }

        [Fact]
        public static void WriteTextString_NullValue_ShouldThrowArgumentNullException()
        {
            var writer = new CborWriter();
            Assert.Throws<ArgumentNullException>(() => writer.WriteTextString((string)null!));
        }

        [Theory]
        [InlineData(CborConformanceMode.Lax)]
        public static void WriteTextString_InvalidUnicodeString_LaxConformance_ShouldSucceed(CborConformanceMode conformanceMode)
        {
            string invalidUnicodeString = "\ud800";
            byte[] expectedEncoding = { 0x63, 0xef, 0xbf, 0xbd };

            var writer = new CborWriter(conformanceMode);
            writer.WriteTextString(invalidUnicodeString);
            AssertHelper.HexEqual(expectedEncoding, writer.Encode());
        }

        [Theory]
        [InlineData(CborConformanceMode.Strict)]
        [InlineData(CborConformanceMode.Canonical)]
        [InlineData(CborConformanceMode.Ctap2Canonical)]
        public static void WriteTextString_InvalidUnicodeString_StrictConformance_ShouldThrowArgumentException(CborConformanceMode conformanceMode)
        {
            // NB Xunit's InlineDataAttribute will corrupt string literals containing invalid unicode
            string invalidUnicodeString = "\ud800";
            var writer = new CborWriter(conformanceMode);
            ArgumentException exn = Assert.Throws<ArgumentException>(() => writer.WriteTextString(invalidUnicodeString));
            Assert.NotNull(exn.InnerException);
            Assert.IsType<System.Text.EncoderFallbackException>(exn.InnerException);
        }

        [Theory]
        [InlineData(nameof(CborWriter.WriteInt64))]
        [InlineData(nameof(CborWriter.WriteByteString))]
        [InlineData(nameof(CborWriter.WriteStartIndefiniteLengthTextString))]
        [InlineData(nameof(CborWriter.WriteStartIndefiniteLengthByteString))]
        [InlineData(nameof(CborWriter.WriteStartArray))]
        [InlineData(nameof(CborWriter.WriteStartMap))]
        public static void WriteTextString_IndefiniteLength_NestedWrites_ShouldThrowInvalidOperationException(string opName)
        {
            var writer = new CborWriter();
            writer.WriteStartIndefiniteLengthTextString();
            Assert.Throws<InvalidOperationException>(() => Helpers.ExecOperation(writer, opName));
        }

        [Theory]
        [InlineData(nameof(CborWriter.WriteEndIndefiniteLengthByteString))]
        [InlineData(nameof(CborWriter.WriteEndArray))]
        [InlineData(nameof(CborWriter.WriteEndMap))]
        public static void WriteTextString_IndefiniteLength_ImbalancedWrites_ShouldThrowInvalidOperationException(string opName)
        {
            var writer = new CborWriter();
            writer.WriteStartIndefiniteLengthTextString();
            Assert.Throws<InvalidOperationException>(() => Helpers.ExecOperation(writer, opName));
        }

        [Theory]
        [InlineData(CborConformanceMode.Canonical)]
        [InlineData(CborConformanceMode.Ctap2Canonical)]
        public static void WriteStartTextStringIndefiniteLength_NoPatching_UnsupportedConformance_ShouldThrowInvalidOperationException(CborConformanceMode conformanceMode)
        {
            var writer = new CborWriter(conformanceMode, convertIndefiniteLengthEncodings: false);
            Assert.Throws<InvalidOperationException>(() => writer.WriteStartIndefiniteLengthTextString());
        }

        [Theory]
        [InlineData(0, 1)]
        [InlineData(1, 1)]
        [InlineData(23, 1)]
        [InlineData(24, 2)]
        [InlineData(255, 2)]
        [InlineData(256, 3)]
        [InlineData(65535, 3)]
        [InlineData(65536, 5)]
        public static void WriteTextString_AsciiHeaderBoundaries_RoundTrips(int charCount, int expectedHeaderLength)
        {
            string input = new string('a', charCount);
            var writer = new CborWriter();
            writer.WriteTextString(input);
            byte[] encoded = writer.Encode();

            Assert.Equal(expectedHeaderLength + charCount, encoded.Length);

            var reader = new CborReader(encoded);
            Assert.Equal(input, reader.ReadTextString());
            Assert.Equal(0, reader.BytesRemaining);
        }

        [Theory]
        [InlineData(23, 0, '\u00e9', 2)]    // 23 * 2 = 46 bytes: header 1 -> 2
        [InlineData(12, 11, '\u00e9', 2)]   // 11 + 24 = 35 bytes: header 1 -> 2
        [InlineData(255, 0, '\u00e9', 3)]   // 255 * 2 = 510 bytes: header 2 -> 3
        [InlineData(250, 5, '\u6c34', 3)]   // 5 + 750 = 755 bytes: header 2 -> 3
        [InlineData(300, 10, '\u00e9', 3)]  // >256 remaining non-ASCII chars: header 2 -> 3
        [InlineData(10, 300, '\u00e9', 3)]  // >256 ASCII prefix + short non-ASCII suffix
        [InlineData(300, 300, '\u6c34', 3)] // >256 ASCII prefix + >256 non-ASCII suffix
        public static void WriteTextString_NonAsciiHeaderBoundaryCrossing_RoundTrips(int nonAsciiCount, int asciiPrefixCount, char ch, int expectedHeaderLength)
        {
            string input = new string('a', asciiPrefixCount) + new string(ch, nonAsciiCount);
            byte[] expectedUtf8 = System.Text.Encoding.UTF8.GetBytes(input);

            var writer = new CborWriter();
            writer.WriteTextString(input);
            byte[] encoded = writer.Encode();

            Assert.Equal(expectedHeaderLength + expectedUtf8.Length, encoded.Length);

            var reader = new CborReader(encoded);
            Assert.Equal(input, reader.ReadTextString());
            Assert.Equal(0, reader.BytesRemaining);
        }

        [Theory]
        [InlineData(CborConformanceMode.Strict, 0)]
        [InlineData(CborConformanceMode.Strict, 10)]
        [InlineData(CborConformanceMode.Strict, 300)]
        [InlineData(CborConformanceMode.Canonical, 10)]
        [InlineData(CborConformanceMode.Ctap2Canonical, 10)]
        public static void WriteTextString_InvalidSurrogateAfterAsciiPrefix_ThrowsAndLeavesWriterReusable(CborConformanceMode mode, int asciiPrefixCount)
        {
            string invalid = new string('x', asciiPrefixCount) + "\ud800";
            var writer = new CborWriter(mode, allowMultipleRootLevelValues: true);

            ArgumentException exn = Assert.Throws<ArgumentException>(() => writer.WriteTextString(invalid));
            Assert.NotNull(exn.InnerException);
            Assert.IsType<System.Text.EncoderFallbackException>(exn.InnerException);
            Assert.Equal(0, writer.BytesWritten);

            writer.WriteTextString("ok");
            var reader = new CborReader(writer.Encode());
            Assert.Equal("ok", reader.ReadTextString());
        }

        [Fact]
        public static void WriteTextString_InvalidSurrogateLargeRemaining_ThrowsAndLeavesWriterReusable()
        {
            string invalid = new string('a', 10) + new string('\u00e9', 300) + "\ud800";
            var writer = new CborWriter(CborConformanceMode.Strict, allowMultipleRootLevelValues: true);

            ArgumentException exn = Assert.Throws<ArgumentException>(() => writer.WriteTextString(invalid));
            Assert.NotNull(exn.InnerException);
            Assert.IsType<System.Text.EncoderFallbackException>(exn.InnerException);
            Assert.Equal(0, writer.BytesWritten);

            writer.WriteTextString("recovered");
            var reader = new CborReader(writer.Encode());
            Assert.Equal("recovered", reader.ReadTextString());
        }

        [Theory]
        [InlineData(0)]
        [InlineData(21)]  // 21 + 3 (EF BF BD) = 24 bytes: header 1 -> 2
        [InlineData(300)] // >256 ASCII prefix
        public static void WriteTextString_InvalidSurrogate_LaxConformance_ReplacesWithReplacementChar(int asciiPrefixCount)
        {
            string invalid = new string('a', asciiPrefixCount) + "\ud800";
            byte[] expectedPayload = new byte[asciiPrefixCount + 3];
            expectedPayload.AsSpan(0, asciiPrefixCount).Fill((byte)'a');
            expectedPayload[asciiPrefixCount] = 0xef;
            expectedPayload[asciiPrefixCount + 1] = 0xbf;
            expectedPayload[asciiPrefixCount + 2] = 0xbd;

            var writer = new CborWriter(CborConformanceMode.Lax);
            writer.WriteTextString(invalid);
            byte[] encoded = writer.Encode();

            var reader = new CborReader(encoded, CborConformanceMode.Lax);
            Assert.Equal(new string('a', asciiPrefixCount) + "\ufffd", reader.ReadTextString());
            Assert.True(encoded.AsSpan().EndsWith(expectedPayload));
        }

        [Fact]
        public static void WriteTextString_InvalidSurrogateWhenCompleted_ThrowsArgumentExceptionBeforeInvalidOperationException()
        {
            var writer = new CborWriter();
            writer.WriteInt32(1);

            ArgumentException exn = Assert.Throws<ArgumentException>(() => writer.WriteTextString("\ud800"));
            Assert.NotNull(exn.InnerException);
            Assert.IsType<System.Text.EncoderFallbackException>(exn.InnerException);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public static void WriteTextString_IndefiniteLength_HeaderCrossingChunks_RoundTrips(bool convertIndefiniteLengthEncodings)
        {
            string chunk1 = new string('a', 11) + new string('\u00e9', 12); // 35 bytes (1 -> 2 header shift)
            string chunk2 = new string('b', 20) + new string('\u6c34', 90); // 290 bytes (2 -> 3 header shift)
            string expected = chunk1 + chunk2;

            var writer = new CborWriter(convertIndefiniteLengthEncodings: convertIndefiniteLengthEncodings);
            Helpers.WriteChunkedTextString(writer, new[] { chunk1, chunk2 });

            var reader = new CborReader(writer.Encode());
            if (convertIndefiniteLengthEncodings)
            {
                Assert.Equal(expected, reader.ReadTextString());
            }
            else
            {
                reader.ReadStartIndefiniteLengthTextString();
                Assert.Equal(chunk1, reader.ReadTextString());
                Assert.Equal(chunk2, reader.ReadTextString());
                reader.ReadEndIndefiniteLengthTextString();
            }
            Assert.Equal(0, reader.BytesRemaining);
        }

        [Theory]
        [InlineData(24, 0, 23, '\u6c34')]    // 23 * 3 = 69 bytes; header 1 -> 2, initial resize before Utf8.FromUtf16
        [InlineData(70, 0, 23, '\u6c34')]    // 1 + 69 = 70 fits maxRemaining, 2 + 69 = 71 forces resize at header shift
        [InlineData(70, 10, 13, '\u6c34')]   // mixed ASCII prefix + non-ASCII suffix hitting exact boundary
        [InlineData(302, 300, 10, '\u6c34')] // >256 ASCII prefix + short suffix hitting resize
        [InlineData(302, 300, 300, '\u6c34')] // >256 ASCII prefix + >256 suffix hitting resize
        public static void WriteTextString_NonAsciiExactBufferBoundaryReallocation_RoundTrips(
            int initialCapacity,
            int asciiPrefixCount,
            int nonAsciiCount,
            char ch)
        {
            string input = new string('a', asciiPrefixCount) + new string(ch, nonAsciiCount);
            var writer = new CborWriter(initialCapacity: initialCapacity);
            writer.WriteTextString(input);

            var reader = new CborReader(writer.Encode());
            Assert.Equal(input, reader.ReadTextString());
            Assert.Equal(0, reader.BytesRemaining);
        }

        [Theory]
        [InlineData("", 1)]
        [InlineData("displayName", 12)]
        [InlineData("aaaaaaaaaaaaaaaaaaaaaaaa", 26)] // 24 bytes, 2-byte header
        [InlineData("\u00e9\u00e9\u00e9", 7)]
        [InlineData("\u6c34\u6c34\u6c34\u6c34\u6c34\u6c34\u6c34\u6c34", 26)] // header grows from 1 to 2 bytes
        public static void WriteTextString_ExactInitialCapacity_DoesNotReallocate(string value, int encodedLength)
        {
            var writer = new CborWriter(initialCapacity: encodedLength);
            FieldInfo bufferField = typeof(CborWriter).GetField("_buffer", BindingFlags.Instance | BindingFlags.NonPublic)!;
            object? initialBuffer = bufferField.GetValue(writer);

            writer.WriteTextString(value);

            Assert.Equal(encodedLength, writer.BytesWritten);
            Assert.Same(initialBuffer, bufferField.GetValue(writer));
            Assert.Equal(value, new CborReader(writer.Encode()).ReadTextString());
        }
    }
}
