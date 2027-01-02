// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Tests;
using System.Text;
using Xunit;

namespace System.Numerics.Tests
{
    public class parseTest
    {
        private static readonly int s_samples = 10;
        private static readonly Random s_random = new Random(100);

        // Invariant culture is commonly used for (de-)serialization and similar to en-US
        // Ukrainian (Ukraine) added to catch regressions (https://github.com/dotnet/runtime/issues/14545)
        // Current culture to get additional value out of glob/loc test runs
        public static IEnumerable<object[]> Cultures
        {
            get
            {
                yield return new object[] { CultureInfo.InvariantCulture };
                yield return new object[] { new CultureInfo("uk-UA") };

                if (CultureInfo.CurrentCulture.ToString() != "uk-UA")
                    yield return new object[] { CultureInfo.CurrentCulture };
            }
        }

        [Theory]
        [MemberData(nameof(Cultures))]
        [OuterLoop]
        public static void RunParseToStringTests(CultureInfo culture)
        {
            byte[] tempByteArray1 = new byte[0];
            using (new ThreadCultureChange(culture))
            {
                //default style
                VerifyDefaultParse(s_random);

                //single NumberStyles
                VerifyNumberStyles(NumberStyles.None, s_random);
                VerifyNumberStyles(NumberStyles.AllowLeadingWhite, s_random);
                VerifyNumberStyles(NumberStyles.AllowTrailingWhite, s_random);
                VerifyNumberStyles(NumberStyles.AllowLeadingSign, s_random);
                VerifyNumberStyles(NumberStyles.AllowTrailingSign, s_random);
                VerifyNumberStyles(NumberStyles.AllowParentheses, s_random);
                VerifyNumberStyles(NumberStyles.AllowDecimalPoint, s_random);
                VerifyNumberStyles(NumberStyles.AllowThousands, s_random);
                VerifyNumberStyles(NumberStyles.AllowExponent, s_random);
                VerifyNumberStyles(NumberStyles.AllowCurrencySymbol, s_random);
                VerifyNumberStyles(NumberStyles.AllowHexSpecifier, s_random);
                VerifyBinaryNumberStyles(NumberStyles.AllowBinarySpecifier, s_random);

                //composite NumberStyles
                VerifyNumberStyles(NumberStyles.Integer, s_random);
                VerifyNumberStyles(NumberStyles.HexNumber, s_random);
                VerifyBinaryNumberStyles(NumberStyles.BinaryNumber, s_random);
                VerifyNumberStyles(NumberStyles.Number, s_random);
                VerifyNumberStyles(NumberStyles.Float, s_random);
                VerifyNumberStyles(NumberStyles.Currency, s_random);
                VerifyNumberStyles(NumberStyles.Any, s_random);

                //invalid number style
                // ******InvalidNumberStyles
                NumberStyles invalid = (NumberStyles)0x7c00;
                AssertExtensions.Throws<ArgumentException>("style", () =>
                {
                    BigInteger.Parse("1", invalid).ToString("d");
                });
                AssertExtensions.Throws<ArgumentException>("style", () =>
                {
                    BigInteger junk;
                    BigInteger.TryParse("1", invalid, null, out junk);
                    Assert.Equal("1", junk.ToString("d"));
                });

                AssertExtensions.Throws<ArgumentException>("style", () =>
                {
                    BigInteger.Parse("1"u8, invalid).ToString("d");
                });
                AssertExtensions.Throws<ArgumentException>("style", () =>
                {
                    BigInteger junk;
                    BigInteger.TryParse("1"u8, invalid, null, out junk);
                    Assert.Equal("1", junk.ToString("d"));
                });

                //FormatProvider tests
                RunFormatProviderParseStrings();
            }
        }

        public static IEnumerable<object[]> Parse_Subspan_Success_TestData()
        {
            yield return new object[] { "123456789", 0, 9, "123456789" };
            yield return new object[] { "123456789", 0, 1, "1" };
            yield return new object[] { "123456789", 1, 3, "234" };
            yield return new object[] { "123456789", 8, 1, "9" };
            yield return new object[] { "123456789abc", 8, 1, "9" };
            yield return new object[] { "1\03456789", 0, 1, "1" };
            yield return new object[] { "1\03456789", 0, 2, "1" };
            yield return new object[] { "123456789\0", 0, 10, "123456789" };
        }

        [Theory]
        [MemberData(nameof(Parse_Subspan_Success_TestData))]
        public static void Parse_Subspan_Success(string input, int offset, int length, string expected)
        {
            Eval(BigInteger.Parse(input.AsSpan(offset, length)), expected);
            Assert.True(BigInteger.TryParse(input.AsSpan(offset, length), out BigInteger test));
            Eval(test, expected);
        }

        [Theory]
        [MemberData(nameof(Parse_Subspan_Success_TestData))]
        public static void ParseUtf8_Subspan_Success(string input, int offset, int length, string expected)
        {
            byte[] utf8Input = Encoding.UTF8.GetBytes(input);
            Eval(BigInteger.Parse(utf8Input.AsSpan(offset, length)), expected);
            Assert.True(BigInteger.TryParse(utf8Input.AsSpan(offset, length), out BigInteger test));
            Eval(test, expected);
        }

        [Fact]
        public static void Parse_EmptySubspan_Fails()
        {
            BigInteger result;

            Assert.False(BigInteger.TryParse("12345".AsSpan(0, 0), out result));
            Assert.Equal(0, result);

            Assert.False(BigInteger.TryParse(ReadOnlySpan<char>.Empty, out result));
            Assert.Equal(0, result);
        }

        [Fact]
        public static void Parse_WhitespaceAfterLeadingSign()
        {
            NumberStyles style = NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite | NumberStyles.AllowLeadingSign;
            CultureInfo inv = CultureInfo.InvariantCulture;

            Assert.Equal(new BigInteger(-123), BigInteger.Parse("- 123", style, inv));
            Assert.Equal(new BigInteger(123), BigInteger.Parse("+ 123", style, inv));
            Assert.Equal(new BigInteger(-123), BigInteger.Parse("  -  123  ", style, inv));

            // Without AllowLeadingWhite the interior whitespace must still be rejected.
            Assert.Throws<FormatException>(() => BigInteger.Parse("- 123", NumberStyles.AllowLeadingSign, inv));
        }

        [Fact]
        public static void Parse_OverlappingSignsWithSpaceNormalization()
        {
            NumberFormatInfo nfi = new NumberFormatInfo { PositiveSign = "\u00A0", NegativeSign = " +" };
            const NumberStyles style = NumberStyles.AllowLeadingSign;
            const string input = " +123";
            byte[] utf8Input = Encoding.UTF8.GetBytes(input);
            BigInteger expected = new BigInteger(-123);

            Assert.Equal(expected, BigInteger.Parse(input, style, nfi));
            Assert.Equal(expected, BigInteger.Parse(utf8Input, style, nfi));

            Assert.True(BigInteger.TryParse(input.AsSpan(), style, nfi, out BigInteger result));
            Assert.Equal(expected, result);
            Assert.True(BigInteger.TryParse(utf8Input.AsSpan(), style, nfi, out result));
            Assert.Equal(expected, result);
        }

        [Fact]
        public static void ParseUtf8_EmptySubspan_Fails()
        {
            BigInteger result;

            Assert.False(BigInteger.TryParse("12345"u8.Slice(0, 0), out result));
            Assert.Equal(0, result);

            Assert.False(BigInteger.TryParse(ReadOnlySpan<byte>.Empty, out result));
            Assert.Equal(0, result);
        }

        [Fact]
        public void Parse_Hex32Bits()
        {
            // Regression test for: https://github.com/dotnet/runtime/issues/54251
            BigInteger result;

            Assert.True(BigInteger.TryParse("80000000", NumberStyles.HexNumber, null, out result));
            Assert.Equal(int.MinValue, result);

            Assert.True(BigInteger.TryParse("080000001", NumberStyles.HexNumber, null, out result));
            Assert.Equal(0x80000001u, result);

            Assert.True(BigInteger.TryParse("F0000001", NumberStyles.HexNumber, null, out result));
            Assert.Equal(-0xFFFFFFFL, result);

            Assert.True(BigInteger.TryParse("0F0000001", NumberStyles.HexNumber, null, out result));
            Assert.Equal(0xF0000001u, result);

            Assert.True(BigInteger.TryParse("F00000001", NumberStyles.HexNumber, null, out result));
            Assert.Equal(-0xFFFFFFFFL, result);

            Assert.True(BigInteger.TryParse("0F00000001", NumberStyles.HexNumber, null, out result));
            Assert.Equal(0xF00000001u, result);

            // Regression test for: https://github.com/dotnet/runtime/issues/74758
            Assert.True(BigInteger.TryParse("FFFFFFFFE", NumberStyles.HexNumber, null, out result));
            Assert.Equal(new BigInteger(-2), result);
            Assert.Equal(-2, result);

            Assert.True(BigInteger.TryParse("F", NumberStyles.HexNumber, null, out result));
            Assert.Equal(-1, result);

            for (int i = 0; i < 40; i++)
            {
                string test = "F" + new string('0', i);
                Assert.True(BigInteger.TryParse(test, NumberStyles.HexNumber, null, out result));
                Assert.Equal(BigInteger.MinusOne << (4 * i), result);
            }

            Assert.Throws<FormatException>(() =>
            {
                BigInteger.Parse("zzz", NumberStyles.HexNumber);
            });

            AssertExtensions.Throws<ArgumentException>("style", () =>
            {
                BigInteger.Parse("1", NumberStyles.AllowHexSpecifier | NumberStyles.AllowCurrencySymbol);
            });
        }

        [Fact]
        public void ParseUtf8_Hex32Bits()
        {
            // Regression test for: https://github.com/dotnet/runtime/issues/54251
            BigInteger result;

            Assert.True(BigInteger.TryParse("80000000"u8, NumberStyles.HexNumber, null, out result));
            Assert.Equal(int.MinValue, result);

            Assert.True(BigInteger.TryParse("080000001"u8, NumberStyles.HexNumber, null, out result));
            Assert.Equal(0x80000001u, result);

            Assert.True(BigInteger.TryParse("F0000001"u8, NumberStyles.HexNumber, null, out result));
            Assert.Equal(-0xFFFFFFFL, result);

            Assert.True(BigInteger.TryParse("0F0000001"u8, NumberStyles.HexNumber, null, out result));
            Assert.Equal(0xF0000001u, result);

            Assert.True(BigInteger.TryParse("F00000001"u8, NumberStyles.HexNumber, null, out result));
            Assert.Equal(-0xFFFFFFFFL, result);

            Assert.True(BigInteger.TryParse("0F00000001"u8, NumberStyles.HexNumber, null, out result));
            Assert.Equal(0xF00000001u, result);

            // Regression test for: https://github.com/dotnet/runtime/issues/74758
            Assert.True(BigInteger.TryParse("FFFFFFFFE"u8, NumberStyles.HexNumber, null, out result));
            Assert.Equal(new BigInteger(-2), result);
            Assert.Equal(-2, result);

            Assert.True(BigInteger.TryParse("F"u8, NumberStyles.HexNumber, null, out result));
            Assert.Equal(-1, result);

            for (int i = 0; i < 40; i++)
            {
                byte[] test = [(byte)'F', .. Enumerable.Repeat((byte)'0', i)];
                Assert.True(BigInteger.TryParse(test, NumberStyles.HexNumber, null, out result));
                Assert.Equal(BigInteger.MinusOne << (4 * i), result);
            }

            Assert.Throws<FormatException>(() =>
            {
                BigInteger.Parse("zzz"u8, NumberStyles.HexNumber);
            });

            AssertExtensions.Throws<ArgumentException>("style", () =>
            {
                BigInteger.Parse("1"u8, NumberStyles.AllowHexSpecifier | NumberStyles.AllowCurrencySymbol);
            });
        }

        [Theory]
        [InlineData("1", -1L)]
        [InlineData("01", 1L)]
        [InlineData("10000000000000000000000000000000", (long)int.MinValue)]
        [InlineData("010000000000000000000000000000001", 0x080000001L)]
        [InlineData("111111111111111111111111111111110", -2L)]
        [InlineData("100000000000000000000000000000001", -0xFFFFFFFFL)]
        [InlineData("0111111111111111111111111111111111", 0x1FFFFFFFFL)]
        public void Parse_BinSpecialCases(string input, long expectedValue)
        {
            Assert.True(BigInteger.TryParse(input, NumberStyles.BinaryNumber, null, out BigInteger result));
            Assert.Equal(expectedValue, result);
        }

        [Fact]
        public void ParseUtf8_BinSpecialCases()
        {
            Assert.True(BigInteger.TryParse("1"u8, NumberStyles.BinaryNumber, null, out BigInteger result));
            Assert.Equal(-1, result);

            Assert.True(BigInteger.TryParse("01"u8, NumberStyles.BinaryNumber, null, out result));
            Assert.Equal(1, result);

            Assert.True(BigInteger.TryParse("10000000000000000000000000000000"u8, NumberStyles.BinaryNumber, null, out result));
            Assert.Equal(int.MinValue, result);

            Assert.True(BigInteger.TryParse("010000000000000000000000000000001"u8, NumberStyles.BinaryNumber, null, out result));
            Assert.Equal(0x080000001, result);

            Assert.True(BigInteger.TryParse("111111111111111111111111111111110"u8, NumberStyles.BinaryNumber, null, out result));
            Assert.Equal(-2, result);

            Assert.True(BigInteger.TryParse("100000000000000000000000000000001"u8, NumberStyles.BinaryNumber, null, out result));
            Assert.Equal(-0xFFFFFFFF, result);

            Assert.True(BigInteger.TryParse("0111111111111111111111111111111111"u8, NumberStyles.BinaryNumber, null, out result));
            Assert.Equal(0x1FFFFFFFF, result);
        }

        public static IEnumerable<object[]> RegressionIssueRuntime94610_TestData()
        {
            yield return new object[]
            {
                new string('9', 865),
            };

            yield return new object[]
            {
                new string('9', 20161),
            };
        }

        [Theory]
        [MemberData(nameof(RegressionIssueRuntime94610_TestData))]
        public static void RegressionIssueRuntime94610(string text)
        {
            // Regression test for: https://github.com/dotnet/runtime/issues/94610
            VerifyParseToString(text, NumberStyles.Integer, true);
        }

        private static void RunFormatProviderParseStrings()
        {
            NumberFormatInfo nfi = new NumberFormatInfo();
            nfi = MarkUp(nfi);

            //Currencies
            // ***************************
            // *** FormatProvider - Currencies
            // ***************************
            VerifyFormatParse("@ 12#34#56!", NumberStyles.Any, nfi, new BigInteger(123456));
            VerifyFormatParse("(12#34#56!@)", NumberStyles.Any, nfi, new BigInteger(-123456));

            //Numbers
            // ***************************
            // *** FormatProvider - Numbers
            // ***************************
            VerifySimpleFormatParse(">1234567", nfi, new BigInteger(1234567));
            VerifySimpleFormatParse("<1234567", nfi, new BigInteger(-1234567));
            VerifyFormatParse("123&4567^", NumberStyles.Any, nfi, new BigInteger(1234567));
            VerifyFormatParse("123&4567^ <", NumberStyles.Any, nfi, new BigInteger(-1234567));
        }

        [Fact]
        [OuterLoop("The test needs ~1.2GB memory")]
        public static void TryParse_VeryLargeNegativeNumber()
        {
            const int HexDigitsPerByte = 2;
            int hexDigitsPerLimb = nint.Size * HexDigitsPerByte;
            Span<char> largeSpan = new char[BigInteger.MaxLength * hexDigitsPerLimb + 2].AsSpan();
            largeSpan.Fill('0');
            largeSpan[0] = 'F';

            Assert.False(BigInteger.TryParse(largeSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _));
            Assert.True(BigInteger.TryParse(largeSpan[..^2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _));

            // The leading 'F' is sign extension, but the magnitude still needs one extra limb.
            Assert.False(BigInteger.TryParse(largeSpan[..^1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _));
        }

        private static bool NoGrouping(int[] sizes) => sizes.Length == 0 || (sizes.Length == 1 && sizes[0] == 0);

        private static void VerifyDefaultParse(Random random)
        {
            // BasicTests
            VerifyFailParseToString(null, typeof(ArgumentNullException));
            VerifyFailParseToString(string.Empty, typeof(FormatException));

            foreach (var value in new string[]
            {
                "0",
                "000",
                "1",
                "001",
                int.MaxValue.ToString(),
                int.MinValue.ToString(),
                long.MaxValue.ToString(),
                long.MinValue.ToString(),
                Int128.MaxValue.ToString(),
                Int128.MinValue.ToString(),
            })
            {
                VerifyParseToString(value);
            }

            // SimpleNumbers - Small
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(1, 10, random));
            }

            // SimpleNumbers - Large
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(100, 1000, random));
            }

            // Trailing Zero - Small
            VerifyParseToString("99000000000");
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(1, 10, random) + new string('0', random.Next(10, 50)));
            }

            // Trailing Zero - Large
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(10, 100, random) + new string('0', random.Next(100, 1000)));
            }

            // Leading White
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString("\u0009\u0009\u0009" + GetDigitSequence(1, 100, random));
                VerifyParseToString("\u000A\u000A\u000A" + GetDigitSequence(1, 100, random));
                VerifyParseToString("\u000B\u000B\u000B" + GetDigitSequence(1, 100, random));
                VerifyParseToString("\u000C\u000C\u000C" + GetDigitSequence(1, 100, random));
                VerifyParseToString("\u000D\u000D\u000D" + GetDigitSequence(1, 100, random));
                VerifyParseToString("\u0020\u0020\u0020" + GetDigitSequence(1, 100, random));
            }

            // Trailing White
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u0009\u0009\u0009");
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u000A\u000A\u000A");
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u000B\u000B\u000B");
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u000C\u000C\u000C");
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u000D\u000D\u000D");
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u0020\u0020\u0020");
            }

            // Leading Sign
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(CultureInfo.CurrentCulture.NumberFormat.NegativeSign + GetDigitSequence(1, 100, random));
                VerifyParseToString(CultureInfo.CurrentCulture.NumberFormat.PositiveSign + GetDigitSequence(1, 100, random));
            }

            // Trailing Sign
            for (int i = 0; i < s_samples; i++)
            {
                VerifyFailParseToString(GetDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.NegativeSign, typeof(FormatException));
                VerifyFailParseToString(GetDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.PositiveSign, typeof(FormatException));
            }

            // Parentheses
            for (int i = 0; i < s_samples; i++)
            {
                VerifyFailParseToString("(" + GetDigitSequence(1, 100, random) + ")", typeof(FormatException));
            }

            // Decimal Point - end
            for (int i = 0; i < s_samples; i++)
            {
                VerifyFailParseToString(GetDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, typeof(FormatException));
            }

            // Decimal Point - middle
            for (int i = 0; i < s_samples; i++)
            {
                VerifyFailParseToString(GetDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + "000", typeof(FormatException));
            }

            // Decimal Point - non-zero decimal
            for (int i = 0; i < s_samples; i++)
            {
                VerifyFailParseToString(GetDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + GetDigitSequence(20, 25, random), typeof(FormatException));
            }

            // Thousands
            for (int i = 0; i < s_samples; i++)
            {
                int[] sizes = null;
                string separator = null;
                string digits = null;

                sizes = CultureInfo.CurrentCulture.NumberFormat.NumberGroupSizes;
                separator = CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator;
                digits = GenerateGroups(sizes, separator, random);
                if (NoGrouping(sizes))
                {
                    VerifyParseToString(digits);
                }
                else
                {
                    VerifyFailParseToString(digits, typeof(FormatException));
                }
            }

            // Exponent
            for (int i = 0; i < s_samples; i++)
            {
                VerifyFailParseToString(GetDigitSequence(1, 100, random) + "e" + CultureInfo.CurrentCulture.NumberFormat.PositiveSign + GetDigitSequence(1, 3, random), typeof(FormatException));
                VerifyFailParseToString(GetDigitSequence(1, 100, random) + "e" + CultureInfo.CurrentCulture.NumberFormat.NegativeSign + GetDigitSequence(1, 3, random), typeof(FormatException));
            }

            // Currency Symbol
            for (int i = 0; i < s_samples; i++)
            {
                VerifyFailParseToString(CultureInfo.CurrentCulture.NumberFormat.CurrencySymbol + GetDigitSequence(1, 100, random), typeof(FormatException));
            }

            // Hex Specifier
            for (int i = 0; i < s_samples; i++)
            {
                VerifyFailParseToString(GetHexDigitSequence(1, 100, random), typeof(FormatException));
            }

            // Invalid Chars
            for (int i = 0; i < s_samples; i++)
            {
                VerifyFailParseToString(GetDigitSequence(1, 50, random) + GetRandomInvalidChar(random) + GetDigitSequence(1, 50, random), typeof(FormatException));
            }
        }

        private static void VerifyBinaryNumberStyles(NumberStyles ns, Random random)
        {
            VerifyParseToString(null, ns, false, null);
            VerifyParseToString(string.Empty, ns, false);
            VerifyParseToString("0", ns, true);
            VerifyParseToString("000", ns, true);
            VerifyParseToString("1", ns, true);
            VerifyParseToString("001", ns, true);

            // SimpleNumbers - Small
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetBinaryDigitSequence(1, 10, random), ns, true);
            }

            // SimpleNumbers - Large
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetBinaryDigitSequence(100, 1000, random), ns, true);
            }

            // Leading White
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString("\u0009\u0009\u0009" + GetBinaryDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u000A\u000A\u000A" + GetBinaryDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u000B\u000B\u000B" + GetBinaryDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u000C\u000C\u000C" + GetBinaryDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u000D\u000D\u000D" + GetBinaryDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u0020\u0020\u0020" + GetBinaryDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
            }

            // Trailing White
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + "\u0009\u0009\u0009", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + "\u000A\u000A\u000A", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + "\u000B\u000B\u000B", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + "\u000C\u000C\u000C", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + "\u000D\u000D\u000D", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + "\u0020\u0020\u0020", ns, FailureNotExpectedForTrailingWhite(ns, true));
            }

            // Leading Sign
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(CultureInfo.CurrentCulture.NumberFormat.NegativeSign + GetBinaryDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingSign) != 0));
                VerifyParseToString(CultureInfo.CurrentCulture.NumberFormat.PositiveSign + GetBinaryDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingSign) != 0));
            }

            // Trailing Sign
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.NegativeSign, ns, ((ns & NumberStyles.AllowTrailingSign) != 0));
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.PositiveSign, ns, ((ns & NumberStyles.AllowTrailingSign) != 0));
            }

            // Parentheses
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString("(" + GetBinaryDigitSequence(1, 100, random) + ")", ns, ((ns & NumberStyles.AllowParentheses) != 0));
            }

            // Decimal Point - end
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, ns, ((ns & NumberStyles.AllowDecimalPoint) != 0));
            }

            // Decimal Point - middle
            for (int i = 0; i < s_samples; i++)
            {
                string digits = GetBinaryDigitSequence(1, 100, random);
                VerifyParseToString(digits + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + "000", ns, ((ns & NumberStyles.AllowDecimalPoint) != 0), digits);
            }

            // Decimal Point - non-zero decimal
            for (int i = 0; i < s_samples; i++)
            {
                string digits = GetBinaryDigitSequence(1, 100, random);
                VerifyParseToString(digits + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + GetBinaryDigitSequence(20, 25, random), ns, false, digits);
            }

            // Exponent
            for (int i = 0; i < s_samples; i++)
            {
                string digits = GetBinaryDigitSequence(1, 100, random);
                string exp = GetBinaryDigitSequence(1, 3, random);
                int expValue = int.Parse(exp);
                string zeros = new string('0', expValue);
                //Positive Exponents
                VerifyParseToString(digits + "e" + CultureInfo.CurrentCulture.NumberFormat.PositiveSign + exp, ns, ((ns & NumberStyles.AllowExponent) != 0), digits + zeros);
                //Negative Exponents
                bool valid = ((ns & NumberStyles.AllowExponent) != 0);
                for (int j = digits.Length; (valid && (j > 0) && (j > digits.Length - expValue)); j--)
                {
                    if (digits[j - 1] != '0')
                    {
                        valid = false;
                    }
                }
                if (digits.Length - int.Parse(exp) > 0)
                {
                    VerifyParseToString(digits + "e" + CultureInfo.CurrentCulture.NumberFormat.NegativeSign + exp, ns, valid, digits.Substring(0, digits.Length - int.Parse(exp)));
                }
                else
                {
                    VerifyParseToString(digits + "e" + CultureInfo.CurrentCulture.NumberFormat.NegativeSign + exp, ns, valid, "0");
                }
            }

            // Currency Symbol
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(CultureInfo.CurrentCulture.NumberFormat.CurrencySymbol + GetBinaryDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowCurrencySymbol) != 0));
            }

            // Bin Specifier
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetBinaryDigitSequence(1, 15, random), ns, ((ns & NumberStyles.AllowBinarySpecifier) != 0));
            }

            // Invalid Chars
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetBinaryDigitSequence(1, 100, random) + GetRandomInvalidChar(random) + GetBinaryDigitSequence(1, 10, random), ns, false);
            }

            // Power of 2
            for (int i = 0; i < 70; i++)
            {
                VerifyParseToString("1" + new string('0', i), ns, true);
            }
        }

        private static void VerifyNumberStyles(NumberStyles ns, Random random)
        {
            VerifyParseToString(null, ns, false, null);
            VerifyParseToString(string.Empty, ns, false);
            VerifyParseToString("0", ns, true);
            VerifyParseToString("000", ns, true);
            VerifyParseToString("1", ns, true);
            VerifyParseToString("001", ns, true);

            // SimpleNumbers - Small
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(1, 10, random), ns, true);
            }

            // SimpleNumbers - Large
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(100, 1000, random), ns, true);
            }

            // Trailing Zero
            VerifyParseToString("99000000000", ns, true);
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(1, 10, random) + "1000000000", ns, true);
            }

            // Leading White
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString("\u0009\u0009\u0009" + GetDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u000A\u000A\u000A" + GetDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u000B\u000B\u000B" + GetDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u000C\u000C\u000C" + GetDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u000D\u000D\u000D" + GetDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
                VerifyParseToString("\u0020\u0020\u0020" + GetDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingWhite) != 0));
            }

            // Trailing White
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u0009\u0009\u0009", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u000A\u000A\u000A", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u000B\u000B\u000B", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u000C\u000C\u000C", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u000D\u000D\u000D", ns, FailureNotExpectedForTrailingWhite(ns, false));
                VerifyParseToString(GetDigitSequence(1, 100, random) + "\u0020\u0020\u0020", ns, FailureNotExpectedForTrailingWhite(ns, true));
            }

            // Leading Sign
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(CultureInfo.CurrentCulture.NumberFormat.NegativeSign + GetDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingSign) != 0));
                VerifyParseToString(CultureInfo.CurrentCulture.NumberFormat.PositiveSign + GetDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowLeadingSign) != 0));
            }

            // Trailing Sign
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.NegativeSign, ns, ((ns & NumberStyles.AllowTrailingSign) != 0));
                VerifyParseToString(GetDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.PositiveSign, ns, ((ns & NumberStyles.AllowTrailingSign) != 0));
            }

            // Parentheses
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString("(" + GetDigitSequence(1, 100, random) + ")", ns, ((ns & NumberStyles.AllowParentheses) != 0));
            }

            // Decimal Point - end
            VerifyParseToString("0" + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, ns, ((ns & NumberStyles.AllowDecimalPoint) != 0), "0");
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(1, 100, random) + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, ns, ((ns & NumberStyles.AllowDecimalPoint) != 0));
            }

            // Decimal Point - middle
            VerifyParseToString("0" + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + "000", ns, ((ns & NumberStyles.AllowDecimalPoint) != 0), "0");
            for (int i = 0; i < s_samples; i++)
            {
                string digits = GetDigitSequence(1, 100, random);
                VerifyParseToString(digits + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + "000", ns, ((ns & NumberStyles.AllowDecimalPoint) != 0), digits);
            }

            // Decimal Point - non-zero decimal
            for (int i = 0; i < s_samples; i++)
            {
                string digits = GetDigitSequence(1, 100, random);
                VerifyParseToString(digits + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + GetDigitSequence(20, 25, random), ns, false, digits);
            }

            // Thousands
            for (int i = 0; i < s_samples; i++)
            {
                int[] sizes = null;
                string separator = null;
                string digits = null;

                sizes = CultureInfo.CurrentCulture.NumberFormat.NumberGroupSizes;
                separator = CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator;
                digits = GenerateGroups(sizes, separator, random);
                VerifyParseToString(digits, ns, NoGrouping(sizes) || ((ns & NumberStyles.AllowThousands) != 0));
            }

            // Exponent
            VerifyParseToString("0e" + CultureInfo.CurrentCulture.NumberFormat.PositiveSign + GetDigitSequence(1, 3, random), ns, ((ns & NumberStyles.AllowExponent) != 0), "0");
            for (int i = 0; i < s_samples; i++)
            {
                string digits = GetDigitSequence(1, 100, random);
                string exp = GetDigitSequence(1, 3, random);
                int expValue = int.Parse(exp);
                string zeros = new string('0', expValue);
                //Positive Exponents
                VerifyParseToString(digits + "e" + CultureInfo.CurrentCulture.NumberFormat.PositiveSign + exp, ns, ((ns & NumberStyles.AllowExponent) != 0), digits + zeros);
                //Negative Exponents
                bool valid = ((ns & NumberStyles.AllowExponent) != 0);
                for (int j = digits.Length; (valid && (j > 0) && (j > digits.Length - expValue)); j--)
                {
                    if (digits[j - 1] != '0')
                    {
                        valid = false;
                    }
                }
                if (digits.Length - int.Parse(exp) > 0)
                {
                    VerifyParseToString(digits + "e" + CultureInfo.CurrentCulture.NumberFormat.NegativeSign + exp, ns, valid, digits.Substring(0, digits.Length - int.Parse(exp)));
                }
                else
                {
                    VerifyParseToString(digits + "e" + CultureInfo.CurrentCulture.NumberFormat.NegativeSign + exp, ns, valid, "0");
                }
            }

            // Currency Symbol
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(CultureInfo.CurrentCulture.NumberFormat.CurrencySymbol + GetDigitSequence(1, 100, random), ns, ((ns & NumberStyles.AllowCurrencySymbol) != 0));
            }

            // Hex Specifier
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetHexDigitSequence(1, 15, random) + "A", ns, ((ns & NumberStyles.AllowHexSpecifier) != 0));
            }

            // Invalid Chars
            for (int i = 0; i < s_samples; i++)
            {
                VerifyParseToString(GetDigitSequence(1, 100, random) + GetRandomInvalidChar(random) + GetDigitSequence(1, 10, random), ns, false);
            }

            // Negative zeros
            {
                bool allowed = (ns & NumberStyles.AllowLeadingSign) != 0;
                string sign = CultureInfo.CurrentCulture.NumberFormat.NegativeSign;
                VerifyParseToString(sign + "0", ns, allowed, "0");
                VerifyParseToString(sign + "0" + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, ns, allowed && ((ns & NumberStyles.AllowDecimalPoint) != 0), "0");
                VerifyParseToString(sign + "0" + CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator + "000", ns, allowed && ((ns & NumberStyles.AllowDecimalPoint) != 0), "0");
                VerifyParseToString(sign + "0e" + CultureInfo.CurrentCulture.NumberFormat.PositiveSign + GetDigitSequence(1, 3, random), ns, allowed && ((ns & NumberStyles.AllowExponent) != 0), "0");
                VerifyParseToString(sign + "0e" + CultureInfo.CurrentCulture.NumberFormat.NegativeSign + GetDigitSequence(1, 3, random), ns, allowed && ((ns & NumberStyles.AllowExponent) != 0), "0");
            }
        }

        private static void VerifyParseToString(string num1)
        {
            string expected = Fix(num1.Trim());
            Eval(BigInteger.Parse(num1), expected);

            Assert.True(BigInteger.TryParse(num1, out BigInteger test));
            Eval(test, expected);
        }

        private static void VerifyFailParseToString(string num1, Type expectedExceptionType)
        {
            Assert.False(BigInteger.TryParse(num1, out _), string.Format("Expected TryParse to fail on {0}", num1));
            if (num1 == null)
            {
                Assert.Throws<ArgumentNullException>(() => { BigInteger.Parse(num1).ToString("d"); });
            }
            else
            {
                byte[] utf8Num1 = Encoding.UTF8.GetBytes(num1);
                Assert.False(BigInteger.TryParse(utf8Num1, out _), string.Format("Expected TryParse to fail on {0}", num1));
                Assert.Throws<FormatException>(() => { BigInteger.Parse(utf8Num1).ToString("d"); });
            }
        }

        private static void VerifyParseToString(string num1, NumberStyles ns, bool failureNotExpected)
        {
            VerifyParseToString(num1, ns, failureNotExpected, Fix(num1.Trim(), ((ns & NumberStyles.AllowHexSpecifier) != 0), (ns & NumberStyles.AllowBinarySpecifier) != 0, failureNotExpected));
        }

        static void VerifyParseSpanToString(string num1, NumberStyles ns, bool failureNotExpected, string expected)
        {
            byte[] utf8Num1 = Encoding.UTF8.GetBytes(num1);

            if (failureNotExpected)
            {
                Eval(BigInteger.Parse(num1.AsSpan(), ns), expected);
                Eval(BigInteger.Parse(utf8Num1, ns), expected);

                Assert.True(BigInteger.TryParse(num1.AsSpan(), ns, provider: null, out BigInteger test));
                Eval(test, expected);

                Assert.True(BigInteger.TryParse(utf8Num1, ns, provider: null, out test));
                Eval(test, expected);

                if (ns == NumberStyles.Integer)
                {
                    Assert.True(BigInteger.TryParse(num1.AsSpan(), out test));
                    Eval(test, expected);

                    Assert.True(BigInteger.TryParse(utf8Num1, out test));
                    Eval(test, expected);
                }
            }
            else
            {
                Assert.Throws<FormatException>(() => { BigInteger.Parse(num1.AsSpan(), ns); });
                Assert.Throws<FormatException>(() => { BigInteger.Parse(utf8Num1, ns); });

                Assert.False(BigInteger.TryParse(num1.AsSpan(), ns, provider: null, out _));
                Assert.False(BigInteger.TryParse(utf8Num1, ns, provider: null, out _));

                if (ns == NumberStyles.Integer)
                {
                    Assert.False(BigInteger.TryParse(num1.AsSpan(), out _));
                    Assert.False(BigInteger.TryParse(utf8Num1, out _));
                }
            }
        }

        private static void VerifyParseToString(string num1, NumberStyles ns, bool failureNotExpected, string expected)
        {
            if (failureNotExpected)
            {
                Eval(BigInteger.Parse(num1, ns), expected);
                Assert.True(BigInteger.TryParse(num1, ns, null, out BigInteger test));
                Eval(test, expected);
            }
            else
            {
                if (num1 == null)
                {
                    Assert.Throws<ArgumentNullException>(() => { BigInteger.Parse(num1, ns); });
                }
                else
                {
                    Assert.Throws<FormatException>(() => { BigInteger.Parse(num1, ns); });
                }
                Assert.False(BigInteger.TryParse(num1, ns, null, out _), string.Format("Expected TryParse to fail on {0}", num1));
            }

            if (num1 != null)
            {
                VerifyParseSpanToString(num1, ns, failureNotExpected, expected);
            }
        }

        static void VerifySimpleFormatParseSpan(string num1, NumberFormatInfo nfi, BigInteger expected, bool failureExpected)
        {
            byte[] utf8Num1 = Encoding.UTF8.GetBytes(num1);

            if (!failureExpected)
            {
                Assert.Equal(expected, BigInteger.Parse(num1.AsSpan(), provider: nfi));
                Assert.True(BigInteger.TryParse(num1.AsSpan(), NumberStyles.Any, nfi, out BigInteger test));
                Assert.Equal(expected, test);

                Assert.Equal(expected, BigInteger.Parse(utf8Num1, provider: nfi));
                Assert.True(BigInteger.TryParse(utf8Num1, NumberStyles.Any, nfi, out test));
                Assert.Equal(expected, test);
            }
            else
            {
                Assert.Throws<FormatException>(() => { BigInteger.Parse(num1.AsSpan(), provider: nfi); });
                Assert.False(BigInteger.TryParse(num1.AsSpan(), NumberStyles.Any, nfi, out _), string.Format("Expected TryParse to fail on {0}", num1));

                Assert.Throws<FormatException>(() => { BigInteger.Parse(utf8Num1, provider: nfi); });
                Assert.False(BigInteger.TryParse(utf8Num1, NumberStyles.Any, nfi, out _), string.Format("Expected TryParse to fail on {0}", num1));
            }
        }

        private static void VerifySimpleFormatParse(string num1, NumberFormatInfo nfi, BigInteger expected, bool failureExpected = false)
        {
            if (!failureExpected)
            {
                Assert.Equal(expected, BigInteger.Parse(num1, nfi));
                Assert.True(BigInteger.TryParse(num1, NumberStyles.Any, nfi, out BigInteger test));
                Assert.Equal(expected, test);
            }
            else
            {
                Assert.Throws<FormatException>(() => { BigInteger.Parse(num1, nfi); });
                Assert.False(BigInteger.TryParse(num1, NumberStyles.Any, nfi, out _), string.Format("Expected TryParse to fail on {0}", num1));
            }

            if (num1 != null)
            {
                VerifySimpleFormatParseSpan(num1, nfi, expected, failureExpected);
            }
        }

        static void VerifyFormatParseSpan(string num1, NumberStyles ns, NumberFormatInfo nfi, BigInteger expected, bool failureExpected)
        {
            byte[] utf8Num1 = Encoding.UTF8.GetBytes(num1);

            if (!failureExpected)
            {
                Assert.Equal(expected, BigInteger.Parse(num1.AsSpan(), ns, nfi));
                Assert.True(BigInteger.TryParse(num1.AsSpan(), NumberStyles.Any, nfi, out BigInteger test));
                Assert.Equal(expected, test);

                Assert.Equal(expected, BigInteger.Parse(utf8Num1, ns, nfi));
                Assert.True(BigInteger.TryParse(utf8Num1, NumberStyles.Any, nfi, out test));
                Assert.Equal(expected, test);
            }
            else
            {
                Assert.Throws<FormatException>(() => { BigInteger.Parse(num1.AsSpan(), ns, nfi); });
                Assert.False(BigInteger.TryParse(num1.AsSpan(), ns, nfi, out _), string.Format("Expected TryParse to fail on {0}", num1));

                Assert.Throws<FormatException>(() => { BigInteger.Parse(utf8Num1, ns, nfi); });
                Assert.False(BigInteger.TryParse(utf8Num1, ns, nfi, out _), string.Format("Expected TryParse to fail on {0}", num1));
            }
        }

        private static void VerifyFormatParse(string num1, NumberStyles ns, NumberFormatInfo nfi, BigInteger expected, bool failureExpected = false)
        {
            BigInteger test;

            if (!failureExpected)
            {
                Assert.Equal(expected, BigInteger.Parse(num1, ns, nfi));
                Assert.True(BigInteger.TryParse(num1, NumberStyles.Any, nfi, out test));
                Assert.Equal(expected, test);
            }
            else
            {
                Assert.Throws<FormatException>(() => { BigInteger.Parse(num1, ns, nfi); });
                Assert.False(BigInteger.TryParse(num1, ns, nfi, out test), string.Format("Expected TryParse to fail on {0}", num1));
            }

            if (num1 != null)
            {
                VerifyFormatParseSpan(num1, ns, nfi, expected, failureExpected);
            }
        }

        private static string GetDigitSequence(int min, int max, Random random)
        {
            string result = string.Empty;
            string[] digits = new string[] { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9" };
            int size = random.Next(min, max);

            for (int i = 0; i < size; i++)
            {
                result += digits[random.Next(0, digits.Length)];
                if (i == 0)
                {
                    while (result == "0")
                    {
                        result = digits[random.Next(0, digits.Length)];
                    }
                }
            }

            return result;
        }

        private static string GetHexDigitSequence(int min, int max, Random random)
        {
            string result = string.Empty;
            string[] digits = new string[] { "0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "a", "b", "c", "d", "e", "f" };
            int size = random.Next(min, max);
            bool hasHexCharacter = false;

            while (!hasHexCharacter)
            {
                for (int i = 0; i < size; i++)
                {
                    int j = random.Next(0, digits.Length);
                    result += digits[j];
                    if (j > 9)
                    {
                        hasHexCharacter = true;
                    }
                }
            }

            return result;
        }

        private static string GetBinaryDigitSequence(int min, int max, Random random)
        {
            string result = string.Empty;
            int size = random.Next(min, max);

            for (int i = 0; i < size; i++)
            {
                result += random.Next(0, 2);
            }

            return result;
        }

        private static string GetRandomInvalidChar(Random random)
        {
            char[] digits = new char[] { '0', '1', '2', '3', '4', '5', '6', '7', '8', '9', 'a', 'b', 'c', 'd', 'e', 'f', 'A', 'B', 'C', 'D', 'E', 'F' };
            char result = '5';
            while (result == '5')
            {
                result = unchecked((char)random.Next());
                for (int i = 0; i < digits.Length; i++)
                {
                    if (result == (char)digits[i])
                    {
                        result = '5';
                    }
                }

                // Remove the comma: 'AllowThousands' NumberStyle does not enforce the GroupSizes.
                if (result == ',')
                {
                    result = '5';
                }
            }

            string res = new string(result, 1);
            return res;
        }

        private static string Fix(string input)
        {
            return Fix(input, false, false);
        }

        private static string Fix(string input, bool isHex, bool isBinary)
        {
            return Fix(input, isHex, isBinary, true);
        }

        private static string Fix(string input, bool isHex, bool isBinary, bool failureNotExpected)
        {
            string output = input;

            if (failureNotExpected)
            {
                if (isHex)
                {
                    output = ConvertHexToDecimal(output);
                }
                else if (isBinary)
                {
                    output = ConvertBinaryToDecimal(output);
                }
                while (output.StartsWith("0") & (output.Length > 1))
                {
                    output = output.Substring(1);
                }
                List<char> out2 = new List<char>();
                for (int i = 0; i < output.Length; i++)
                {
                    if (char.IsAsciiDigit(output[i]))
                    {
                        out2.Add(output[i]);
                    }
                }
                output = new string(out2.ToArray());
            }

            return output;
        }

        private static string ConvertBinaryToDecimal(string input)
        {
            const int HexBlockSize = 4;

            string compensatedInput = input.Length % HexBlockSize == 0 ? input : new string(input[0], HexBlockSize - input.Length % HexBlockSize) + input;

            var hexBuffer = new List<char>(compensatedInput.Length / HexBlockSize);

            int pos = 0;
            while (pos < compensatedInput.Length)
            {
                int currentHexValue = 0;

                for (int posInHex = HexBlockSize - 1; posInHex >= 0; posInHex--)
                {
                    currentHexValue += int.Parse(compensatedInput[pos].ToString()) * (1 << posInHex);
                    pos++;
                }
                hexBuffer.Add(currentHexValue.ToString("X")[0]);
            }

            return ConvertHexToDecimal(new string(hexBuffer.ToArray()));
        }

        private static string ConvertHexToDecimal(string input)
        {
            char[] inArr = input.ToCharArray();
            bool isNeg = false;

            if (inArr.Length > 0)
            {
                if (int.Parse("0" + inArr[0], NumberStyles.AllowHexSpecifier) > 7)
                {
                    isNeg = true;
                    for (int i = 0; i < inArr.Length; i++)
                    {
                        int digit = int.Parse("0" + inArr[i], NumberStyles.AllowHexSpecifier);
                        digit = 15 - digit;
                        inArr[i] = digit.ToString("x")[0];
                    }
                }
            }

            BigInteger x = 0;
            BigInteger baseNum = 1;
            for (int i = inArr.Length - 1; i >= 0; i--)
            {
                try
                {
                    BigInteger x2 = (int.Parse(new string(new char[] { inArr[i] }), NumberStyles.AllowHexSpecifier) * baseNum);
                    x = x + x2;
                }
                catch (FormatException)
                {
                    // left blank char is not a hex character;
                }
                baseNum = baseNum * 16;
            }
            if (isNeg)
            {
                x = x + 1;
            }

            List<char> number = new List<char>();
            if (x == 0)
            {
                number.Add('0');
            }
            else
            {
                while (x > 0)
                {
                    number.Add((x % 10).ToString().ToCharArray()[0]);
                    x = x / 10;
                }
                number.Reverse();
            }

            string y2 = new string(number.ToArray());
            if (isNeg)
            {
                y2 = CultureInfo.CurrentCulture.NumberFormat.NegativeSign.ToCharArray() + y2;
            }
            return y2;
        }

        private static string GenerateGroups(int[] sizes, string separator, Random random)
        {
            List<int> total_sizes = new List<int>();
            int total;
            int num_digits = random.Next(10, 100);
            string digits = string.Empty;

            if (NoGrouping(sizes))
            {
                return GetDigitSequence(1, 100, random);
            }

            total = 0;
            total_sizes.Add(0);
            for (int j = 0; ((j < (sizes.Length - 1)) && (total < 101)); j++)
            {
                total += sizes[j];
                total_sizes.Add(total);
            }
            if (total < 101)
            {
                if (sizes[sizes.Length - 1] == 0)
                {
                    total_sizes.Add(101);
                }
                else
                {
                    while (total < 101)
                    {
                        total += sizes[sizes.Length - 1];
                        total_sizes.Add(total);
                    }
                }
            }

            bool first = true;
            for (int j = total_sizes.Count - 1; j > 0; j--)
            {
                if ((first) && (total_sizes[j] >= num_digits))
                {
                    continue;
                }
                int group_size = num_digits - total_sizes[j - 1];
                if (first)
                {
                    digits += GetDigitSequence(group_size, group_size, random);
                    first = false;
                }
                else
                {
                    //Generate an extra character since the first character of GetDigitSequence is non-zero.
                    digits += GetDigitSequence(group_size + 1, group_size + 1, random).Substring(1);
                }
                num_digits -= group_size;
                if (num_digits > 0)
                {
                    digits += separator;
                }
            }

            return digits;
        }

        private static NumberFormatInfo MarkUp(NumberFormatInfo nfi)
        {
            nfi.CurrencyDecimalDigits = 0;
            nfi.CurrencyDecimalSeparator = "!";
            nfi.CurrencyGroupSeparator = "#";
            nfi.CurrencyGroupSizes = new int[] { 2 };
            nfi.CurrencyNegativePattern = 4;
            nfi.CurrencyPositivePattern = 2;
            nfi.CurrencySymbol = "@";

            nfi.NumberDecimalDigits = 0;
            nfi.NumberDecimalSeparator = "^";
            nfi.NumberGroupSeparator = "&";
            nfi.NumberGroupSizes = new int[] { 4 };
            nfi.NumberNegativePattern = 4;

            nfi.PercentDecimalDigits = 0;
            nfi.PercentDecimalSeparator = "*";
            nfi.PercentGroupSeparator = "+";
            nfi.PercentGroupSizes = new int[] { 5 };
            nfi.PercentNegativePattern = 2;
            nfi.PercentPositivePattern = 2;
            nfi.PercentSymbol = "?";
            nfi.PerMilleSymbol = "~";

            nfi.NegativeSign = "<";
            nfi.PositiveSign = ">";

            return nfi;
        }

        // We need to account for cultures like fr-FR and uk-UA that use the no-break space (NBSP, 0xA0)
        // character as the group separator. Because NBSP cannot be (easily) entered by the end user we
        // accept regular spaces (SP, 0x20) as group separators for those cultures which means that
        // trailing SP characters will be interpreted as group separators rather than whitespace.
        //
        // See also System.Globalization.FormatProvider+Number.MatchChars(char*, char*)
        private static bool FailureNotExpectedForTrailingWhite(NumberStyles ns, bool spaceOnlyTrail)
        {
            if (spaceOnlyTrail && (ns & NumberStyles.AllowThousands) != 0)
            {
                if ((ns & NumberStyles.AllowCurrencySymbol) != 0)
                {
                    if (CultureInfo.CurrentCulture.NumberFormat.CurrencyGroupSeparator == "\u00A0")
                        return true;
                }
                else
                {
                    if (CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator == "\u00A0")
                        return true;
                }
            }

            return (ns & NumberStyles.AllowTrailingWhite) != 0;
        }

        private static void Eval(BigInteger x, string expected)
        {
            bool IsPos = (x >= 0);
            if (!IsPos)
            {
                x = -x;
            }

            string actual;
            if (x == 0)
            {
                actual = "0";
            }
            else
            {
                List<char> number = new List<char>();
                while (x > 0)
                {
                    number.Add((x % 10).ToString().ToCharArray()[0]);
                    x = x / 10;
                }
                number.Reverse();
                actual = new string(number.ToArray());
            }
            Assert.Equal(expected, actual);
        }

        [Theory]
        [InlineData("\u00A0", " ")]
        [InlineData("\u202F", " ")]
        [InlineData(" ", "\u00A0")]
        [InlineData(" ", "\u202F")]
        [InlineData("\u00A0", "\u202F")]
        [InlineData("\u202F", "\u00A0")]
        public static void ParseWithSpaceReplacingGroupSeparator(string groupSeparator, string inputSeparator)
        {
            CultureInfo culture = new("en-US");
            culture.NumberFormat.NumberGroupSeparator = groupSeparator;
            string value = $"1{inputSeparator}234";
            byte[] utf8Value = Encoding.UTF8.GetBytes(value);

            Assert.Equal((BigInteger)1234, BigInteger.Parse(value, NumberStyles.AllowThousands, culture));
            Assert.Equal((BigInteger)1234, BigInteger.Parse(utf8Value, NumberStyles.AllowThousands, culture));

            Assert.True(NumberBaseHelper<BigInteger>.TryParsePartial(value + "x", NumberStyles.AllowThousands, culture, out BigInteger result, out int charsConsumed));
            Assert.Equal((BigInteger)1234, result);
            Assert.Equal(value.Length, charsConsumed);

            Assert.True(NumberBaseHelper<BigInteger>.TryParsePartial([.. utf8Value, (byte)'x'], NumberStyles.AllowThousands, culture, out result, out int bytesConsumed));
            Assert.Equal((BigInteger)1234, result);
            Assert.Equal(utf8Value.Length, bytesConsumed);

            string trailingSeparatorValue = $"1{inputSeparator}";
            Assert.Equal(BigInteger.One, BigInteger.Parse(Encoding.UTF8.GetBytes(trailingSeparatorValue), NumberStyles.AllowThousands, culture));
        }

        [Fact]
        public static void ParseUtf8WithInvalidGroupSeparator()
        {
            NumberFormatInfo format = new() { NumberGroupSeparator = " " };

            Assert.False(BigInteger.TryParse([(byte)'1', 0xA0, (byte)'2'], NumberStyles.AllowThousands, format, out _));
        }

        [Theory]
        [InlineData("99 +", NumberStyles.AllowTrailingSign, 99)]
        [InlineData("99 -", NumberStyles.AllowTrailingSign, -99)]
        [InlineData("99 $", NumberStyles.AllowCurrencySymbol, 99)]
        public static void ParseWithWhitespacePrefixedTrailingToken(string value, NumberStyles style, int expected)
        {
            NumberFormatInfo format = new()
            {
                CurrencySymbol = " $",
                PositiveSign = " +",
                NegativeSign = " -"
            };

            Assert.True(BigInteger.TryParse(value, style, format, out BigInteger result));
            Assert.Equal(expected, result);

            Assert.True(BigInteger.TryParse(Encoding.UTF8.GetBytes(value), style, format, out result));
            Assert.Equal(expected, result);
        }

        [Theory]
        [InlineData("99 +,", NumberStyles.AllowTrailingSign)]
        [InlineData("99 -+", NumberStyles.AllowTrailingSign)]
        [InlineData("99 +k", NumberStyles.AllowTrailingSign)]
        [InlineData("99 $,", NumberStyles.AllowCurrencySymbol)]
        public static void ParseWithWhitespacePrefixedTrailingToken_Invalid(string value, NumberStyles style)
        {
            NumberFormatInfo format = new()
            {
                CurrencySymbol = " $",
                PositiveSign = " +",
                NegativeSign = " -"
            };

            Assert.False(BigInteger.TryParse(value, style, format, out _));
            Assert.False(BigInteger.TryParse(Encoding.UTF8.GetBytes(value), style, format, out _));
        }
    }

    [Collection(nameof(DisableParallelization))]
    public class parseTestThreshold
    {
        public static IEnumerable<object[]> Cultures => parseTest.Cultures;

        [Theory]
        [MemberData(nameof(Cultures))]
        [OuterLoop]
        public static void RunParseToStringTests(CultureInfo culture)
        {
            BigIntTools.Utils.RunWithFakeThreshold(Number.BigIntegerParseNaiveThreshold, 0, () =>
            BigIntTools.Utils.RunWithFakeThreshold(Number.BigIntegerParseNaiveThresholdInRecursive, 10, () =>
            {
                parseTest.RunParseToStringTests(culture);
            }));
        }

        public static IEnumerable<object[]> Parse_Subspan_Success_TestData() => parseTest.Parse_Subspan_Success_TestData();

        [Theory]
        [MemberData(nameof(Parse_Subspan_Success_TestData))]
        public static void Parse_Subspan_Success(string input, int offset, int length, string expected)
        {
            BigIntTools.Utils.RunWithFakeThreshold(Number.BigIntegerParseNaiveThreshold, 0, () =>
            BigIntTools.Utils.RunWithFakeThreshold(Number.BigIntegerParseNaiveThresholdInRecursive, 10, () =>
            {
                parseTest.Parse_Subspan_Success(input, offset, length, expected);
            }));
        }

        [Fact]
        public static void Parse_EmptySubspan_Fails()
        {
            BigIntTools.Utils.RunWithFakeThreshold(Number.BigIntegerParseNaiveThreshold, 0, () =>
            BigIntTools.Utils.RunWithFakeThreshold(Number.BigIntegerParseNaiveThresholdInRecursive, 10, parseTest.Parse_EmptySubspan_Fails));
        }

        public static IEnumerable<object[]> RegressionIssueRuntime94610_TestData() => parseTest.RegressionIssueRuntime94610_TestData();

        [Theory]
        [MemberData(nameof(RegressionIssueRuntime94610_TestData))]
        public static void RegressionIssueRuntime94610(string text)
        {
            BigIntTools.Utils.RunWithFakeThreshold(Number.BigIntegerParseNaiveThreshold, 0, () =>
            BigIntTools.Utils.RunWithFakeThreshold(Number.BigIntegerParseNaiveThresholdInRecursive, 10, () =>
            {
                parseTest.RegressionIssueRuntime94610(text);
            }));
        }

        public static IEnumerable<object[]> TryParsePartial_TestData()
        {
            // Basic BigInteger parsing with trailing invalid characters
            yield return new object[] { "123abc", NumberStyles.Integer, null, new BigInteger(123), 3 };
            yield return new object[] { "456789xyz", NumberStyles.Integer, null, new BigInteger(456789), 6 };
            yield return new object[] { "0abc", NumberStyles.Integer, null, BigInteger.Zero, 1 };

            // With leading whitespace
            yield return new object[] { "  123abc", NumberStyles.Integer, null, new BigInteger(123), 5 };

            // With signs
            yield return new object[] { "+123abc", NumberStyles.Integer, null, new BigInteger(123), 4 };
            yield return new object[] { "-456xyz", NumberStyles.Integer, null, new BigInteger(-456), 4 };

            // HexNumber with trailing invalid characters
            yield return new object[] { "ABCDEFxyz", NumberStyles.HexNumber, null, BigInteger.Parse("ABCDEF", NumberStyles.HexNumber), 6 };
            yield return new object[] { "FFGHxyz", NumberStyles.HexNumber, null, BigInteger.Parse("FF", NumberStyles.HexNumber), 2 };

            // HexNumber consumes trailing whitespace (AllowTrailingWhite) before stopping on the first invalid non-whitespace character
            yield return new object[] { "FF  G", NumberStyles.HexNumber, null, BigInteger.Parse("FF", NumberStyles.HexNumber), 4 };
            yield return new object[] { "FF  ", NumberStyles.HexNumber, null, BigInteger.Parse("FF", NumberStyles.HexNumber), 4 };
            yield return new object[] { "FF  G  ", NumberStyles.HexNumber, null, BigInteger.Parse("FF", NumberStyles.HexNumber), 4 };

            // BinaryNumber with trailing invalid characters
            yield return new object[] { "101010abc", NumberStyles.BinaryNumber, null, BigInteger.Parse("101010", NumberStyles.BinaryNumber), 6 };
            yield return new object[] { "1112", NumberStyles.BinaryNumber, null, BigInteger.Parse("111", NumberStyles.BinaryNumber), 3 };

            // BinaryNumber consumes trailing whitespace (AllowTrailingWhite) before stopping on the first invalid non-whitespace character
            yield return new object[] { "101  2", NumberStyles.BinaryNumber, null, BigInteger.Parse("101", NumberStyles.BinaryNumber), 5 };

            // Large numbers with trailing characters
            yield return new object[] { "123456789012345678901234567890abc", NumberStyles.Integer, null, BigInteger.Parse("123456789012345678901234567890"), 30 };

            // Valid number without trailing characters
            yield return new object[] { "123456", NumberStyles.Integer, null, new BigInteger(123456), 6 };
        }

        [Theory]
        [MemberData(nameof(TryParsePartial_TestData))]
        public static void TryParsePartial(string value, NumberStyles style, IFormatProvider provider, BigInteger expectedValue, int expectedCharsConsumed)
        {
            BigInteger result;
            int charsConsumed;

            // Test string overload with charsConsumed
            Assert.True(NumberBaseHelper<BigInteger>.TryParsePartial(value, style, provider, out result, out charsConsumed));
            Assert.Equal(expectedValue, result);
            Assert.Equal(expectedCharsConsumed, charsConsumed);

            // Test ReadOnlySpan<char> overload with charsConsumed
            Assert.True(NumberBaseHelper<BigInteger>.TryParsePartial(value.AsSpan(), style, provider, out result, out charsConsumed));
            Assert.Equal(expectedValue, result);
            Assert.Equal(expectedCharsConsumed, charsConsumed);

            // Test UTF-8 overload with bytesConsumed
            byte[] utf8Bytes = Encoding.UTF8.GetBytes(value);
            int bytesConsumed;
            Assert.True(NumberBaseHelper<BigInteger>.TryParsePartial(utf8Bytes.AsSpan(), style, provider, out result, out bytesConsumed));
            Assert.Equal(expectedValue, result);
            // For ASCII characters, bytes consumed should equal chars consumed
            if (value.All(c => c < 128))
            {
                Assert.Equal(expectedCharsConsumed, bytesConsumed);
            }
        }

        public static IEnumerable<object[]> TryParsePartial_Invalid_TestData()
        {
            // Empty string
            yield return new object[] { "", NumberStyles.Integer, null };

            // Only invalid characters (no valid number)
            yield return new object[] { "abc", NumberStyles.Integer, null };
            yield return new object[] { "xyz", NumberStyles.Integer, null };

            // Values that scan successfully but aren't representable as a BigInteger
            yield return new object[] { "1.5", NumberStyles.Float, CultureInfo.InvariantCulture };
            yield return new object[] { "3.14159abc", NumberStyles.Float, CultureInfo.InvariantCulture };
            yield return new object[] { "1E1000000000", NumberStyles.Float, CultureInfo.InvariantCulture };
        }

        [Theory]
        [MemberData(nameof(TryParsePartial_Invalid_TestData))]
        public static void TryParsePartial_Invalid(string value, NumberStyles style, IFormatProvider provider)
        {
            BigInteger result;
            int charsConsumed;

            // Test string overload with charsConsumed
            Assert.False(NumberBaseHelper<BigInteger>.TryParsePartial(value, style, provider, out result, out charsConsumed));
            Assert.Equal(BigInteger.Zero, result);
            Assert.Equal(0, charsConsumed);

            // Test ReadOnlySpan<char> overload with charsConsumed
            Assert.False(NumberBaseHelper<BigInteger>.TryParsePartial(value.AsSpan(), style, provider, out result, out charsConsumed));
            Assert.Equal(BigInteger.Zero, result);
            Assert.Equal(0, charsConsumed);

            // Test UTF-8 overload with bytesConsumed
            byte[] utf8Bytes = Encoding.UTF8.GetBytes(value);
            int bytesConsumed;
            Assert.False(NumberBaseHelper<BigInteger>.TryParsePartial(utf8Bytes.AsSpan(), style, provider, out result, out bytesConsumed));
            Assert.Equal(BigInteger.Zero, result);
            Assert.Equal(0, bytesConsumed);
        }

        [Fact]
        public static void PublicParse_RejectsInternalTrailingInvalidCharactersSentinel()
        {
            // 0x8000_0000 is the internal-only AllowTrailingInvalidCharacters sentinel used to
            // implement TryParsePartial. It must never be honored through a public entry point,
            // otherwise callers could opt into stop-at-first-invalid parsing via a raw cast.
            NumberStyles sentinel = unchecked((NumberStyles)0x8000_0000);

            AssertExtensions.Throws<ArgumentException>("style", () => BigInteger.Parse("1x", sentinel));
            AssertExtensions.Throws<ArgumentException>("style", () => BigInteger.Parse("1x".AsSpan(), sentinel));
            AssertExtensions.Throws<ArgumentException>("style", () => BigInteger.Parse("1x"u8, sentinel));

            AssertExtensions.Throws<ArgumentException>("style", () => BigInteger.TryParse("1x", sentinel, null, out _));
            AssertExtensions.Throws<ArgumentException>("style", () => BigInteger.TryParse("1x".AsSpan(), sentinel, null, out _));
            AssertExtensions.Throws<ArgumentException>("style", () => BigInteger.TryParse("1x"u8, sentinel, null, out _));
        }
    }
}
