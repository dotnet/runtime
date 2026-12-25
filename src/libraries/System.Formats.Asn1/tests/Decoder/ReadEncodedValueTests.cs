// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Test.Cryptography;
using Xunit;

namespace System.Formats.Asn1.Tests.Decoder
{
    public sealed class ReadEncodedValueTests
    {
        [Theory]
        [InlineData(AsnEncodingRules.BER)]
        [InlineData(AsnEncodingRules.CER)]
        [InlineData(AsnEncodingRules.DER)]
        public static void ReadEncodedValue_Primitive(AsnEncodingRules ruleSet)
        {
            // OCTET STRING (6 content bytes)
            // NULL
            ReadOnlySpan<byte> data =
            [
                0x04, 0x06, 0x01, 0x02, 0x03, 0x04, 0x05, 0x06,
                0x05, 0x00,
            ];

            ExpectSuccess(data, ruleSet, Asn1Tag.PrimitiveOctetString, 2, 6);
        }

        [Theory]
        [InlineData(AsnEncodingRules.BER)]
        [InlineData(AsnEncodingRules.CER)]
        [InlineData(AsnEncodingRules.DER)]
        public static void ReadEncodedValue_Indefinite(AsnEncodingRules ruleSet)
        {
            // CONSTRUCTED OCTET STRING (indefinite)
            //   OCTET STRING (1 byte)
            //   OCTET STRING (5 bytes)
            // END OF CONTENTS
            // NULL
            ReadOnlySpan<byte> data =
            [
                0x24, 0x80,
                0x04, 0x01, 0x01,
                0x04, 0x05, 0x02, 0x03, 0x04, 0x05, 0x06,
                0x00, 0x00,
                0x05, 0x00,
            ];

            // BER: Indefinite length encoding is OK, no requirements on the contents.
            // CER: Indefinite length encoding is required for CONSTRUCTED, the contents are invalid for OCTET STRING,
            //      but (Try)ReadEncodedValue doesn't pay attention to that.
            // DER: Indefinite length encoding is never permitted.

            if (ruleSet == AsnEncodingRules.DER)
            {
                ExpectFailure(data, ruleSet);
            }
            else
            {
                ExpectSuccess(data, ruleSet, Asn1Tag.ConstructedOctetString, 2, 10, indefiniteLength: true);
            }
        }

        [Theory]
        [InlineData(AsnEncodingRules.BER)]
        [InlineData(AsnEncodingRules.CER)]
        [InlineData(AsnEncodingRules.DER)]
        public static void ReadEncodedValue_DefiniteConstructed(AsnEncodingRules ruleSet)
        {
            // CONSTRUCTED OCTET STRING (11 bytes)
            //   OCTET STRING (1 byte)
            //   OCTET STRING (5 bytes)
            // NULL
            ReadOnlySpan<byte> data =
            [
                0x24, 0x0A,
                0x04, 0x01, 0x01,
                0x04, 0x05, 0x02, 0x03, 0x04, 0x05, 0x06,
                0x05, 0x00,
            ];

            // BER: Indefinite length encoding is OK, no requirements on the contents.
            // CER: Indefinite length encoding is required for CONSTRUCTED, so fail.
            // DER: CONSTRUCTED OCTET STRING is not permitted, but ReadEncodedValue doesn't check for that,
            //      since the length is in minimal representation, the read is successful

            if (ruleSet == AsnEncodingRules.CER)
            {
                ExpectFailure(data, ruleSet);
            }
            else
            {
                ExpectSuccess(data, ruleSet, Asn1Tag.ConstructedOctetString, 2, 10);
            }
        }

        [Theory]
        [InlineData(AsnEncodingRules.BER)]
        [InlineData(AsnEncodingRules.CER)]
        [InlineData(AsnEncodingRules.DER)]
        public static void ReadEncodedValue_OutOfBoundsLength(AsnEncodingRules ruleSet)
        {
            // SEQUENCE (3 bytes), but only one byte remains.
            ReadOnlySpan<byte> data = [0x30, 0x03, 0x00];

            ExpectFailure(data, ruleSet);
        }

        [Theory]
        [InlineData(AsnEncodingRules.BER)]
        [InlineData(AsnEncodingRules.CER)]
        [InlineData(AsnEncodingRules.DER)]
        public static void ReadEncodedValue_LargeOutOfBoundsLength(AsnEncodingRules ruleSet)
        {
            // SEQUENCE (int.MaxValue bytes), but no bytes remain.
            ReadOnlySpan<byte> data = [0x30, 0x84, 0x7F, 0xFF, 0xFF, 0xFF];

            ExpectFailure(data, ruleSet);
        }

        [Theory]
        [MemberData(nameof(IndefiniteLengthWithUnusableContents))]
        public static void ReadEncodedValue_IndefiniteLengthWithUnusableContents(
            AsnEncodingRules ruleSet,
            string hex)
        {
            ExpectFailure(hex.HexToByteArray(), ruleSet);
        }

        public static TheoryData<AsnEncodingRules, string> IndefiniteLengthWithUnusableContents
        {
            get
            {
                string[] data =
                [
                    // SEQUENCE, indefinite length, no end-of-contents marker at all.
                    "3080",
                    // SEQUENCE, indefinite length, one readable value inside, no end-of-contents marker.
                    "3080020103",
                    // SEQUENCE, indefinite length, INTEGER inside declares three bytes with two remaining.
                    "30800203060D",
                    // SEQUENCE, indefinite length, nested indefinite length, input ends.
                    "30803080",
                    // SEQUENCE, indefinite length, the nested value is closed, the enclosing one is not.
                    "308030800000",
                    // SEQUENCE, indefinite length, truncated multi-byte tag inside.
                    "30801F",
                    // SEQUENCE, indefinite length, reserved length octet (0xFF) inside.
                    "308004FF",
                    // SEQUENCE, indefinite length, value inside declares int.MaxValue bytes.
                    "308004847FFFFFFF",
                    // SEQUENCE, indefinite length, OCTET STRING inside uses the indefinite form, which is
                    // reserved for constructed values.
                    "30800480",
                    // SEQUENCE, indefinite length, end-of-contents marker with a non-zero length.
                    "3080000100",
                    // SEQUENCE, indefinite length, end-of-contents marker using the BER 8100 form.
                    "3080008100",
                ];

                TheoryData<AsnEncodingRules, string> theoryData = new();

                AsnEncodingRules[] ruleSets = [AsnEncodingRules.BER, AsnEncodingRules.CER, AsnEncodingRules.DER];

                foreach (AsnEncodingRules ruleSet in ruleSets)
                {
                    foreach (string hex in data)
                    {
                        theoryData.Add(ruleSet, hex);
                    }
                }

                return theoryData;
            }
        }

        [Theory]
        [InlineData(AsnEncodingRules.BER)]
        [InlineData(AsnEncodingRules.CER)]
        [InlineData(AsnEncodingRules.DER)]
        public static void ReadEncodedValue_NestedIndefiniteLengths(AsnEncodingRules ruleSet)
        {
            // SEQUENCE (indefinite)
            //   SEQUENCE (indefinite)
            //   END OF CONTENTS
            // END OF CONTENTS
            ReadOnlySpan<byte> data =
            [
                0x30, 0x80,
                0x30, 0x80,
                0x00, 0x00,
                0x00, 0x00,
            ];

            if (ruleSet == AsnEncodingRules.DER)
            {
                ExpectFailure(data, ruleSet);
            }
            else
            {
                ExpectSuccess(data, ruleSet, Asn1Tag.Sequence, 2, 4, indefiniteLength: true);
            }
        }

        [Theory]
        [InlineData(AsnEncodingRules.BER)]
        [InlineData(AsnEncodingRules.CER)]
        [InlineData(AsnEncodingRules.DER)]
        public static void ReadEncodedValue_ConstructedDefiniteInsideIndefinite(AsnEncodingRules ruleSet)
        {
            // SEQUENCE (indefinite)
            //   SEQUENCE (3 bytes)
            //     INTEGER (3)
            // END OF CONTENTS
            ReadOnlySpan<byte> data =
            [
                0x30, 0x80,
                0x30, 0x03,
                0x02, 0x01, 0x03,
                0x00, 0x00,
            ];

            // BER: the nested definite length is scanned past, the marker closes the outer value.
            // CER: a CONSTRUCTED value must use the indefinite form, so the nested SEQUENCE leaves the
            //      end-of-contents marker unreachable.
            // DER: indefinite lengths are never permitted, so the outer SEQUENCE fails on its own.
            if (ruleSet == AsnEncodingRules.BER)
            {
                ExpectSuccess(data, ruleSet, Asn1Tag.Sequence, 2, 5, indefiniteLength: true);
            }
            else
            {
                ExpectFailure(data, ruleSet);
            }
        }

        [Theory]
        [InlineData(AsnEncodingRules.BER)]
        [InlineData(AsnEncodingRules.CER)]
        [InlineData(AsnEncodingRules.DER)]
        public static void TryReadEncodedValue_AgreesWithReadEncodedValue(AsnEncodingRules ruleSet)
        {
            // The indefinite-length scan exists twice: once throwing (ReadEncodedValue), once reporting
            // false (TryReadEncodedValue).  Drive both over data that starts as a whole value and is then
            // cut short and refilled with octets from a small alphabet, so that the scan is entered often
            // and closed again often enough for the offsets to be compared, not just the verdict.
            //
            // Under DER the scan is never reached, its indefinite lengths die in the length decode, so
            // DER's share of the successes comes from the two definite-length seeds below.  DER stays in
            // the theory because the two implementations must agree for every rule set, not because this
            // data exercises the scan there.
            string[] seeds =
            [
                // SEQUENCE, indefinite length, closed right away.
                "30800000",
                // SEQUENCE, indefinite length, one value inside, closed.
                "30800201030000",
                // SEQUENCE, indefinite length, nested indefinite length, both closed.
                "3080308000000000",
                // CONSTRUCTED OCTET STRING, indefinite length, one value inside, closed.
                "24800401FF0000",
                // Context-specific 0 CONSTRUCTED, indefinite length, nested, both closed.
                "A080308000000000",
                // SEQUENCE, definite length, so that DER has something to read at all.
                "3003020103",
                // The same with the BER non-minimal definite form.
                "308103020103",
            ];

            // End-of-contents markers, the tags used above, and the length forms they use.
            byte[] alphabet = [0x00, 0x01, 0x03, 0x05, 0x30, 0x80, 0x81];

            const int Iterations = 512;

            // Deterministic, and seeded here rather than shared, since xUnit runs tests concurrently.
            Random random = new Random(0xF11E);
            byte[] buffer = new byte[32];
            int successes = 0;

            for (int i = 0; i < Iterations; i++)
            {
                byte[] seed = seeds[random.Next(seeds.Length)].HexToByteArray();
                int kept = random.Next(seed.Length + 1);
                int length = kept + random.Next(0, buffer.Length - kept + 1);

                seed.AsSpan(0, kept).CopyTo(buffer);

                for (int j = kept; j < length; j++)
                {
                    buffer[j] = alphabet[random.Next(alphabet.Length)];
                }

                if (VerifyTryReadAgreement(buffer.AsSpan(0, length), ruleSet, i))
                {
                    successes++;
                }
            }

            // Were none of them readable, the offset assertions in VerifyTryReadAgreement would be dead
            // code, which is the half of the contract that a copy of the scan is most likely to break.
            Assert.InRange(successes, 1, Iterations);
        }

        private static bool VerifyTryReadAgreement(ReadOnlySpan<byte> data, AsnEncodingRules ruleSet, int iteration)
        {
            bool result = AsnDecoder.TryReadEncodedValue(
                data,
                ruleSet,
                out Asn1Tag tag,
                out int contentOffset,
                out int contentLength,
                out int bytesConsumed);

            try
            {
                Asn1Tag readTag = AsnDecoder.ReadEncodedValue(
                    data,
                    ruleSet,
                    out int readContentOffset,
                    out int readContentLength,
                    out int readBytesConsumed);

                Assert.True(
                    result,
                    $"Iteration {iteration}, {ruleSet}: TryReadEncodedValue returned false, " +
                    $"ReadEncodedValue returned {readTag}. {BitConverter.ToString(data.ToArray())}");

                Assert.Equal(readTag, tag);
                Assert.Equal(readContentOffset, contentOffset);
                Assert.Equal(readContentLength, contentLength);
                Assert.Equal(readBytesConsumed, bytesConsumed);
                return true;
            }
            catch (AsnContentException)
            {
                Assert.False(
                    result,
                    $"Iteration {iteration}, {ruleSet}: TryReadEncodedValue returned true, " +
                    $"ReadEncodedValue threw AsnContentException. {BitConverter.ToString(data.ToArray())}");

                return false;
            }
        }

        [Theory]
        [InlineData(AsnEncodingRules.BER)]
        [InlineData(AsnEncodingRules.CER)]
        [InlineData(AsnEncodingRules.DER)]
        public static void ReadEncodedValue_ExtremelyLargeLength(AsnEncodingRules ruleSet)
        {
            if (!Environment.Is64BitProcess)
            {
                return;
            }

            // OCTET STRING ((int.MaxValue - 6) bytes), span will be inflated to make it look valid.
            byte[] data = "04847FFFFFF9".HexToByteArray();

            // SAFETY: To be audited
            unsafe
            {
                fixed (byte* ptr = data)
                {
                    // Verify that the length can be interpreted this large, but that it doesn't read that far.
                    ReadOnlySpan<byte> span = new ReadOnlySpan<byte>(ptr, int.MaxValue);
                    ExpectSuccess(span, ruleSet, Asn1Tag.PrimitiveOctetString, 6, int.MaxValue - 6);
                }
            }
        }

        private static void ExpectSuccess(
            ReadOnlySpan<byte> data,
            AsnEncodingRules ruleSet,
            Asn1Tag expectedTag,
            int expectedContentOffset,
            int expectedContentLength,
            bool indefiniteLength = false)
        {
            Asn1Tag tag;
            int contentOffset;
            int contentLength;
            int bytesConsumed;

            bool read = AsnDecoder.TryReadEncodedValue(
                data,
                ruleSet,
                out tag,
                out contentOffset,
                out contentLength,
                out bytesConsumed);

            Assert.True(read, "AsnDecoder.TryReadEncodedValue unexpectedly returned false");
            Assert.Equal(expectedTag, tag);
            Assert.Equal(expectedContentOffset, contentOffset);
            Assert.Equal(expectedContentLength, contentLength);

            int expectedBytesConsumed = expectedContentOffset + expectedContentLength + (indefiniteLength ? 2 : 0);
            Assert.Equal(expectedBytesConsumed, bytesConsumed);

            contentOffset = contentLength = bytesConsumed = default;

            tag = AsnDecoder.ReadEncodedValue(
                data,
                ruleSet,
                out contentOffset,
                out contentLength,
                out bytesConsumed);

            Assert.Equal(expectedTag, tag);
            Assert.Equal(expectedContentOffset, contentOffset);
            Assert.Equal(expectedContentLength, contentLength);
            Assert.Equal(expectedBytesConsumed, bytesConsumed);
        }

        private static void ExpectFailure(ReadOnlySpan<byte> data, AsnEncodingRules ruleSet)
        {
            Asn1Tag tag;
            int contentOffset;
            int contentLength;
            int bytesConsumed;

            bool read = AsnDecoder.TryReadEncodedValue(
                data,
                ruleSet,
                out tag,
                out contentOffset,
                out contentLength,
                out bytesConsumed);

            Assert.False(read, "AsnDecoder.TryReadEncodedValue unexpectedly returned true");
            Assert.Equal(default, tag);
            Assert.Equal(default, contentOffset);
            Assert.Equal(default, contentLength);
            Assert.Equal(default, bytesConsumed);

            int seed = Environment.CurrentManagedThreadId;
            Asn1Tag seedTag = new Asn1Tag(TagClass.Private, seed, (seed & 1) == 0);
            tag = seedTag;
            contentOffset = contentLength = bytesConsumed = seed;

            try
            {
                tag = AsnDecoder.ReadEncodedValue(
                    data,
                    ruleSet,
                    out contentOffset,
                    out contentLength,
                    out bytesConsumed);

                Assert.Fail("ReadEncodedValue should have thrown AsnContentException");
            }
            catch (AsnContentException e)
            {
                Assert.IsType<AsnContentException>(e);
            }

            Assert.Equal(seedTag, tag);
            Assert.Equal(seed, contentOffset);
            Assert.Equal(seed, contentLength);
            Assert.Equal(seed, bytesConsumed);
        }
    }
}
