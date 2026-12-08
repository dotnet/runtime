// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace System.Text.Tests
{
    public class EncodingOverflow
    {
        [Theory]
        [InlineData(54936)] // GB18030
        [InlineData(57002)] // ISCII Devanagari
        [InlineData(50220)] // ISO-2022-JP
        [InlineData(50221)] // ISO-2022-JP (with 1-byte Kana)
        [InlineData(50222)] // ISO-2022-JP (with 1-byte Kana SO/SI)
        [InlineData(50225)] // ISO-2022-KR
        [InlineData(52936)] // HZ-GB-2312
        public void GetMaxByteCount_LargeFallbackMaxCharCount_ThrowsArgumentOutOfRangeException(int codePage)
        {
            const int encoderMaxCharCount = 2_000_000_000;
            const int charCount = 2_147_483_640;

            Encoding enc = CodePagesEncodingProvider.Instance.GetEncoding(
                codePage,
                new CustomEncoderFallback(encoderMaxCharCount),
                DecoderFallback.ReplacementFallback);

            AssertExtensions.Throws<ArgumentOutOfRangeException>("charCount", () => enc.GetMaxByteCount(charCount));
        }

        private sealed class CustomEncoderFallback : EncoderFallback
        {
            public CustomEncoderFallback(int maxCharCount) => MaxCharCount = maxCharCount;
            public override int MaxCharCount { get; }
            public override EncoderFallbackBuffer CreateFallbackBuffer() => throw new NotImplementedException();
        }
    }
}
