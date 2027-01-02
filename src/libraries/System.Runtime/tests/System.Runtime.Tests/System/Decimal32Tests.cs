// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

namespace System.Tests
{
    public class Decimal32Tests
    {
        [Theory]
        [InlineData("-219.1358", "6.76911e-96")]
        [InlineData("-219.6328", "4.11801e-96")]
        public static void ExpSubnormalRoundingTest(string input, string expected)
        {
            Assert.Equal(Decimal32.Parse(expected, CultureInfo.InvariantCulture),
                Decimal32.Exp(Decimal32.Parse(input, CultureInfo.InvariantCulture)));
        }

        [Theory]
        [InlineData(-102, 0)]
        [InlineData(-101, 1)]
        [InlineData(-100, 10)]
        public static void Exp10SubnormalAccuracyTest(int input, int expectedUnits)
        {
            Assert.Equal(Decimal32.Epsilon * (Decimal32)expectedUnits, Decimal32.Exp10((Decimal32)input));
        }

        [Theory]
        [InlineData("0.9999999", "0.000447213599226738", "-1.00000005e-7", "3.14159265358974e-7")]
        public static void TranscendentalBoundaryAccuracyTest(string input, string acos, string log, string sinPi)
        {
            Decimal32 x = Decimal32.Parse(input, CultureInfo.InvariantCulture);
            Assert.Equal(Decimal32.Parse(acos, CultureInfo.InvariantCulture), Decimal32.Acos(x));
            Assert.Equal(Decimal32.Parse(log, CultureInfo.InvariantCulture), Decimal32.Log(x));
            Assert.Equal(Decimal32.Parse(sinPi, CultureInfo.InvariantCulture), Decimal32.SinPi(x));
            Assert.Equal(Decimal32.SinPi(x), Decimal32.SinCosPi(x).SinPi);
        }

        public static IEnumerable<object[]> Parse_Valid_TestData()
        {
            NumberStyles defaultStyle = NumberStyles.Number;
            NumberFormatInfo invariantFormat = NumberFormatInfo.InvariantInfo;

            NumberFormatInfo emptyFormat = NumberFormatInfo.CurrentInfo;

            var customFormat1 = new NumberFormatInfo();
            customFormat1.CurrencySymbol = "$";
            customFormat1.CurrencyGroupSeparator = ",";

            var customFormat2 = new NumberFormatInfo();
            customFormat2.NumberDecimalSeparator = ".";

            yield return new object[] { "-123", defaultStyle, null, Decimal32.Parse("-123", CultureInfo.InvariantCulture) };
            yield return new object[] { "0", defaultStyle, null, Decimal32.Zero };
            yield return new object[] { "123", defaultStyle, null, Decimal32.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { "  123  ", defaultStyle, null, Decimal32.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { (567.89).ToString(), defaultStyle, null, Decimal32.Parse("56789e-2", CultureInfo.InvariantCulture) };
            yield return new object[] { (-567.89).ToString(), defaultStyle, null, Decimal32.Parse("-56789e-2", CultureInfo.InvariantCulture) };
            yield return new object[] { "0.6666666500000000000000000000000000000000000000000000000000000000000000", defaultStyle, invariantFormat, Decimal32.Parse("0.66666665", CultureInfo.InvariantCulture) };

            yield return new object[] { "0." + new string('0', 101) + "1", defaultStyle, invariantFormat, Decimal32.Zero };
            yield return new object[] { "-0." + new string('0', 101) + "1", defaultStyle, invariantFormat, Decimal32.NegativeZero };
            yield return new object[] { "0." + new string('0', 100) + "1", defaultStyle, invariantFormat, Decimal32.Parse("1e-101", CultureInfo.InvariantCulture) };
            yield return new object[] { "-0." + new string('0', 100) + "1", defaultStyle, invariantFormat, Decimal32.Parse("-1e-101", CultureInfo.InvariantCulture) };

            yield return new object[] { "0." + new string('0', 99) + "12345", defaultStyle, invariantFormat, Decimal32.Parse("1.2345e-100", CultureInfo.InvariantCulture) };
            yield return new object[] { "-0." + new string('0', 99) + "12345", defaultStyle, invariantFormat, Decimal32.Parse("-1.2345e-100", CultureInfo.InvariantCulture) };
            yield return new object[] { "0." + new string('0', 99) + "12562", defaultStyle, invariantFormat, Decimal32.Parse("1.2562e-100", CultureInfo.InvariantCulture) };
            yield return new object[] { "-0." + new string('0', 99) + "12562", defaultStyle, invariantFormat, Decimal32.Parse("-1.2562e-100", CultureInfo.InvariantCulture) };

            yield return new object[] { emptyFormat.NumberDecimalSeparator + "234", defaultStyle, null, Decimal32.Parse("0.234", CultureInfo.InvariantCulture) };
            yield return new object[] { "234" + emptyFormat.NumberDecimalSeparator, defaultStyle, null, Decimal32.Parse("234", CultureInfo.InvariantCulture) };
            yield return new object[] { "7" + new string('0', 96) + emptyFormat.NumberDecimalSeparator, defaultStyle, null, Decimal32.Parse("7e96", CultureInfo.InvariantCulture) };
            yield return new object[] { "07" + new string('0', 96) + emptyFormat.NumberDecimalSeparator, defaultStyle, null, Decimal32.Parse("7e96", CultureInfo.InvariantCulture) };

            yield return new object[] { (123.1).ToString(), NumberStyles.AllowDecimalPoint, null, Decimal32.Parse("123.1", CultureInfo.InvariantCulture) };
            yield return new object[] { 1000.ToString("N0"), NumberStyles.AllowThousands, null, Decimal32.Parse("1000", CultureInfo.InvariantCulture) };

            yield return new object[] { "123", NumberStyles.Any, emptyFormat, Decimal32.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { (123.567).ToString(), NumberStyles.Any, emptyFormat, Decimal32.Parse("123567e-3", CultureInfo.InvariantCulture) };
            yield return new object[] { "123", NumberStyles.Float, emptyFormat, Decimal32.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { "$1000", NumberStyles.Currency, customFormat1, Decimal32.Parse("1000", CultureInfo.InvariantCulture) };
            yield return new object[] { "123.123", NumberStyles.Float, customFormat2, Decimal32.Parse("123123e-3", CultureInfo.InvariantCulture) };
            yield return new object[] { "(123)", NumberStyles.AllowParentheses, customFormat2, Decimal32.Parse("-123", CultureInfo.InvariantCulture) };

            yield return new object[] { "NaN", NumberStyles.Any, invariantFormat, Decimal32.NaN };
            yield return new object[] { "+NaN", NumberStyles.Any, invariantFormat, Decimal32.NaN };
            yield return new object[] { "Infinity", NumberStyles.Any, invariantFormat, Decimal32.PositiveInfinity };
            yield return new object[] { "+Infinity", NumberStyles.Any, invariantFormat, Decimal32.PositiveInfinity };
            yield return new object[] { "1" + new string('0', 97), NumberStyles.Any, invariantFormat, Decimal32.PositiveInfinity };
            yield return new object[] { "-Infinity", NumberStyles.Any, invariantFormat, Decimal32.NegativeInfinity };
            yield return new object[] { "-1" + new string('0', 97), NumberStyles.Any, invariantFormat, Decimal32.NegativeInfinity };
        }

        [Fact]
        public static void ParseSpecialValueWithHyphen()
        {
            NumberFormatInfo format = new() { NegativeSign = "\u2212" };

            Assert.True(Decimal32.IsNaN(Decimal32.Parse("-NaN", NumberStyles.Float, format)));
            Assert.True(Decimal32.IsNaN(Decimal32.Parse("-NaN"u8, NumberStyles.Float, format)));

            format = CultureInfo.GetCultureInfo("sv-SE").NumberFormat;
            string value = "-" + format.NaNSymbol;

            Assert.True(Decimal32.IsNaN(Decimal32.Parse(value, NumberStyles.Float, format)));
            Assert.True(Decimal32.IsNaN(Decimal32.Parse(Encoding.UTF8.GetBytes(value), NumberStyles.Float, format)));
        }

        [Theory]
        [MemberData(nameof(Parse_Valid_TestData))]
        public static void Parse(string value, NumberStyles style, IFormatProvider provider, Decimal32 expected)
        {
            bool isDefaultProvider = provider == null || provider == NumberFormatInfo.CurrentInfo;
            Decimal32 result;
            if ((style & ~NumberStyles.Number) == 0 && style != NumberStyles.None)
            {
                // Use Parse(string) or Parse(string, IFormatProvider)
                if (isDefaultProvider)
                {
                    Assert.True(Decimal32.TryParse(value, out result));
                    Assert.Equal(expected, result);

                    Assert.Equal(expected, Decimal32.Parse(value));
                }

                Assert.Equal(expected, Decimal32.Parse(value, provider));
            }

            // Use Parse(string, NumberStyles, IFormatProvider)
            Assert.True(Decimal32.TryParse(value, style, provider, out result));
            Assert.Equal(expected, result);

            Assert.Equal(expected, Decimal32.Parse(value, style, provider));

            if (isDefaultProvider)
            {
                // Use Parse(string, NumberStyles) or Parse(string, NumberStyles, IFormatProvider)
                Assert.True(Decimal32.TryParse(value, style, NumberFormatInfo.CurrentInfo, out result));
                Assert.Equal(expected, result);

                Assert.Equal(expected, Decimal32.Parse(value, style));
                Assert.Equal(expected, Decimal32.Parse(value, style, NumberFormatInfo.CurrentInfo));
            }
        }

        [Theory]
        [MemberData(nameof(Parse_Preserve_TrailingZero_TestData))]
        public static void Parse_Preserve_TrailingZero(string value, string expected)
        {
            Assert.Equal(expected, Decimal32.Parse(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
        }

        public static IEnumerable<object[]> Parse_Preserve_TrailingZero_TestData()
        {
            yield return new object[] { "0.00", "0.00" };
            yield return new object[] { "0." + new string('0', 101), "0E-101" };
            yield return new object[] { "0." + new string('0', 1000), "0E-101" };
            yield return new object[] { "0." + new string('0', 1000) + "1234567", "0E-101" };
            yield return new object[] { "0e-2", "0.00" };
            yield return new object[] { "0e-101", "0E-101" };
            yield return new object[] { "0e-1000", "0E-101" };
            yield return new object[] { "0.123e-1000", "0E-101" };
        }

        public static IEnumerable<object[]> Parse_Invalid_TestData()
        {
            NumberStyles defaultStyle = NumberStyles.Number;

            yield return new object[] { null, defaultStyle, null, typeof(ArgumentNullException) };
            yield return new object[] { "", defaultStyle, null, typeof(FormatException) };
            yield return new object[] { " ", defaultStyle, null, typeof(FormatException) };
            yield return new object[] { "Garbage", defaultStyle, null, typeof(FormatException) };
            yield return new object[] { "+Garbage", defaultStyle, null, typeof(FormatException) };
            yield return new object[] { "+", defaultStyle, null, typeof(FormatException) };
            yield return new object[] { "+  ", defaultStyle, null, typeof(FormatException) };

            yield return new object[] { "ab", defaultStyle, null, typeof(FormatException) }; // Hex value
            yield return new object[] { "(123)", defaultStyle, null, typeof(FormatException) }; // Parentheses
            yield return new object[] { 100.ToString("C0"), defaultStyle, null, typeof(FormatException) }; // Currency

            yield return new object[] { (123.456m).ToString(), NumberStyles.Integer, null, typeof(FormatException) }; // Decimal
            yield return new object[] { "  " + (123.456m).ToString(), NumberStyles.None, null, typeof(FormatException) }; // Leading space
            yield return new object[] { (123.456m).ToString() + "   ", NumberStyles.None, null, typeof(FormatException) }; // Trailing space
            yield return new object[] { "1E23", NumberStyles.None, null, typeof(FormatException) }; // Exponent

            yield return new object[] { "ab", NumberStyles.None, null, typeof(FormatException) }; // Hex value
            yield return new object[] { "  123  ", NumberStyles.None, null, typeof(FormatException) }; // Trailing and leading whitespace
        }

        [Theory]
        [MemberData(nameof(Parse_Invalid_TestData))]
        public static void Parse_Invalid(string value, NumberStyles style, IFormatProvider provider, Type exceptionType)
        {
            bool isDefaultProvider = provider == null || provider == NumberFormatInfo.CurrentInfo;
            Decimal32 result;
            if ((style & ~NumberStyles.Number) == 0 && style != NumberStyles.None && (style & NumberStyles.AllowLeadingWhite) == (style & NumberStyles.AllowTrailingWhite))
            {
                // Use Parse(string) or Parse(string, IFormatProvider)
                if (isDefaultProvider)
                {
                    Assert.False(Decimal32.TryParse(value, out result));
                    Assert.Equal(default(Decimal32), result);

                    Assert.Throws(exceptionType, () => Decimal32.Parse(value));
                }

                Assert.Throws(exceptionType, () => Decimal32.Parse(value, provider));
            }

            // Use Parse(string, NumberStyles, IFormatProvider)
            Assert.False(Decimal32.TryParse(value, style, provider, out result));
            Assert.Equal(default(Decimal32), result);

            Assert.Throws(exceptionType, () => Decimal32.Parse(value, style, provider));

            if (isDefaultProvider)
            {
                // Use Parse(string, NumberStyles) or Parse(string, NumberStyles, IFormatProvider)
                Assert.False(Decimal32.TryParse(value, style, NumberFormatInfo.CurrentInfo, out result));
                Assert.Equal(default(Decimal32), result);

                Assert.Throws(exceptionType, () => Decimal32.Parse(value, style));
                Assert.Throws(exceptionType, () => Decimal32.Parse(value, style, NumberFormatInfo.CurrentInfo));
            }
        }

        public static IEnumerable<object[]> Parse_ValidWithOffsetCount_TestData()
        {
            foreach (object[] inputs in Parse_Valid_TestData())
            {
                yield return new object[] { inputs[0], 0, ((string)inputs[0]).Length, inputs[1], inputs[2], inputs[3] };
            }

            yield return new object[] { "-123", 1, 3, NumberStyles.Number, null, Decimal32.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { "-123", 0, 3, NumberStyles.Number, null, Decimal32.Parse("-12", CultureInfo.InvariantCulture) };
            yield return new object[] { 1000.ToString("N0"), 0, 4, NumberStyles.AllowThousands, null, Decimal32.Parse("100", CultureInfo.InvariantCulture) };
            yield return new object[] { 1000.ToString("N0"), 2, 3, NumberStyles.AllowThousands, null, Decimal32.Parse("0", CultureInfo.InvariantCulture) };
            yield return new object[] { "(123)", 1, 3, NumberStyles.AllowParentheses, new NumberFormatInfo() { NumberDecimalSeparator = "." }, Decimal32.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { "1234567890123456789012345.678456", 1, 4, NumberStyles.Number, new NumberFormatInfo() { NumberDecimalSeparator = "." }, Decimal32.Parse("2345", CultureInfo.InvariantCulture) };
        }

        [Theory]
        [MemberData(nameof(Parse_ValidWithOffsetCount_TestData))]
        public static void Parse_Span_Valid(string value, int offset, int count, NumberStyles style, IFormatProvider provider, Decimal32 expected)
        {
            bool isDefaultProvider = provider == null || provider == NumberFormatInfo.CurrentInfo;
            Decimal32 result;
            if ((style & ~NumberStyles.Number) == 0 && style != NumberStyles.None)
            {
                // Use Parse(string) or Parse(string, IFormatProvider)
                if (isDefaultProvider)
                {
                    Assert.True(Decimal32.TryParse(value.AsSpan(offset, count), out result));
                    Assert.Equal(expected, result);

                    Assert.Equal(expected, Decimal32.Parse(value.AsSpan(offset, count)));
                }

                Assert.Equal(expected, Decimal32.Parse(value.AsSpan(offset, count), provider: provider));
            }

            Assert.Equal(expected, Decimal32.Parse(value.AsSpan(offset, count), style, provider));

            Assert.True(Decimal32.TryParse(value.AsSpan(offset, count), style, provider, out result));
            Assert.Equal(expected, result);
        }

        [Theory]
        [MemberData(nameof(Parse_Invalid_TestData))]
        public static void Parse_Span_Invalid(string value, NumberStyles style, IFormatProvider provider, Type exceptionType)
        {
            if (value != null)
            {
                Assert.Throws(exceptionType, () => Decimal32.Parse(value.AsSpan(), style, provider));

                Assert.False(Decimal32.TryParse(value.AsSpan(), style, provider, out Decimal32 result));
                Assert.Equal(default, result);
            }
        }

        [Theory]
        [MemberData(nameof(Rounding_TestData))]
        public static void Rounding(string s1, string s2)
        {
            Assert.Equal(Decimal32.Parse(s1, CultureInfo.InvariantCulture), Decimal32.Parse(s2, CultureInfo.InvariantCulture));
        }

        public static IEnumerable<object[]> Rounding_TestData()
        {
            yield return new object[] { "12345678", "12345680" };
            yield return new object[] { "12345671", "12345670" };
            yield return new object[] { "12345675", "12345680" };
            yield return new object[] { "12345685", "12345680" };
            yield return new object[] { "123456850001", "123456900000" };
            yield return new object[] { "99999991", "99999990" };
            yield return new object[] { "99999995", "100000000" };
            yield return new object[] { "99999996", "100000000" };
            yield return new object[] { "9999999001", "9999999000" };
        }

        [Theory]
        [MemberData(nameof(MaxValue_Rounding_TestData))]
        public static void MaxValue_Rounding(string value, Decimal32 expected)
        {
            Assert.Equal(expected, Decimal32.Parse(value, CultureInfo.InvariantCulture));
        }

        public static IEnumerable<object[]> MaxValue_Rounding_TestData()
        {
            yield return new object[] { new string('9', 7) + '1' + new string('9', 89), Decimal32.MaxValue };
            yield return new object[] { new string('9', 7) + '4' + new string('9', 89), Decimal32.MaxValue };

            yield return new object[] { new string('9', 7) + '5' + new string('0', 89), Decimal32.PositiveInfinity };
            yield return new object[] { new string('9', 7) + '5' + new string('0', 88) + '1', Decimal32.PositiveInfinity };
            yield return new object[] { "1e97", Decimal32.PositiveInfinity };
            yield return new object[] { "10e96", Decimal32.PositiveInfinity };
            yield return new object[] { "100.3e95", Decimal32.PositiveInfinity };
            
            yield return new object[] { '-' + new string('9', 7) + '5' + new string('0', 89), Decimal32.NegativeInfinity };
            yield return new object[] { '-' + new string('9', 7) + '5' + new string('0', 88) + '1', Decimal32.NegativeInfinity };
            yield return new object[] { "-1e97", Decimal32.NegativeInfinity };
            yield return new object[] { "-10e96", Decimal32.NegativeInfinity };
            yield return new object[] { "-100.3e95", Decimal32.NegativeInfinity };
        }

        [Theory]
        [MemberData(nameof(CompareTo_Other_ReturnsExpected_TestData))]
        public static void CompareTo_Other_ReturnsExpected(Decimal32 d1, Decimal32 d2, int expected)
        {
            Assert.Equal(expected, d1.CompareTo(d2));
            if (expected == 0)
            {
                Assert.Equal(d1, d2);
                Assert.Equal(d2, d1);
            }
            else
            {
                Assert.Equal(-expected, d2.CompareTo(d1));
                Assert.NotEqual(d1, d2);
                Assert.NotEqual(d2, d1);
            }
        }

        public static IEnumerable<object[]> CompareTo_Other_ReturnsExpected_TestData()
        {
            yield return new object[] { Decimal32.Parse("0e5", CultureInfo.InvariantCulture), Decimal32.Parse("1e1", CultureInfo.InvariantCulture), -1 };
            yield return new object[] { Decimal32.Parse("0e5", CultureInfo.InvariantCulture), Decimal32.Parse("-1e1", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal32.Parse("0e-5", CultureInfo.InvariantCulture), Decimal32.Parse("1e1", CultureInfo.InvariantCulture), -1 };
            yield return new object[] { Decimal32.Parse("0e-5", CultureInfo.InvariantCulture), Decimal32.Parse("-1e1", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal32.Parse("-1e1", CultureInfo.InvariantCulture), Decimal32.Parse("-10", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal32.Parse("-2", CultureInfo.InvariantCulture), Decimal32.Parse("-3", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal32.Parse("3", CultureInfo.InvariantCulture), Decimal32.Parse("2", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal32.Parse("1e90", CultureInfo.InvariantCulture), Decimal32.Parse("1e90", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal32.Parse("9.99999e95", CultureInfo.InvariantCulture), Decimal32.Parse("9.99999e95", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal32.Parse("999e10", CultureInfo.InvariantCulture), Decimal32.Parse("997e70", CultureInfo.InvariantCulture), -1 };
            yield return new object[] { Decimal32.Parse("997e70", CultureInfo.InvariantCulture), Decimal32.Parse("999e10", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal32.Parse("1", CultureInfo.InvariantCulture), Decimal32.Parse("-1", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal32.Parse("10", CultureInfo.InvariantCulture), Decimal32.Parse("-1", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal32.Parse("10", CultureInfo.InvariantCulture), Decimal32.NaN, 1 };
            yield return new object[] { Decimal32.Parse("10", CultureInfo.InvariantCulture), Decimal32.NegativeInfinity, 1 };
            yield return new object[] { Decimal32.Parse("10", CultureInfo.InvariantCulture), Decimal32.NegativeZero, 1 };
            yield return new object[] { Decimal32.PositiveInfinity, Decimal32.Parse("10", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal32.PositiveInfinity, Decimal32.Parse("10e150", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal32.PositiveInfinity, Decimal32.NegativeInfinity, 1 };
            yield return new object[] { Decimal32.PositiveInfinity, Decimal32.PositiveInfinity, 0 };
            yield return new object[] { Decimal32.PositiveInfinity, Decimal32.NegativeZero, 1 };
            yield return new object[] { Decimal32.NegativeInfinity, Decimal32.NegativeInfinity, 0 };
            yield return new object[] { Decimal32.NaN, Decimal32.NaN, 0 };
            yield return new object[] { Decimal32.NegativeZero, Decimal32.NegativeInfinity, 1 };
            yield return new object[] { Decimal32.NegativeZero, Decimal32.Parse("0e20", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal32.NegativeZero, Decimal32.NaN, 1 };
            yield return new object[] { Decimal32.Epsilon, Decimal32.Parse("1e-101", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal32.Parse("4e-102", CultureInfo.InvariantCulture), Decimal32.Zero, 0 };
            yield return new object[] { Decimal32.Parse("5e-102", CultureInfo.InvariantCulture), Decimal32.Zero, 0 };
            yield return new object[] { Decimal32.Parse("5.00001e-102", CultureInfo.InvariantCulture), Decimal32.Epsilon, 0 };
            yield return new object[] { Decimal32.Parse("0.5" + new string('0', 100) + "1e-101", CultureInfo.InvariantCulture), Decimal32.Epsilon, 0 };
            yield return new object[] { Decimal32.Parse("0.5" + new string('0', 100) + "1e-102", CultureInfo.InvariantCulture), Decimal32.Epsilon, -1 };
            yield return new object[] { Decimal32.Parse("5." + new string('0', 300) + "1e-102", CultureInfo.InvariantCulture), Decimal32.Epsilon, 0 };
            yield return new object[] { Decimal32.Parse("6e-102", CultureInfo.InvariantCulture), Decimal32.Parse("1e-101", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal32.Parse("1000000001e-110", CultureInfo.InvariantCulture), Decimal32.Epsilon, 0 };
            yield return new object[] { Decimal32.Parse("-1000000001e-110", CultureInfo.InvariantCulture), Decimal32.Parse("-1e-101", CultureInfo.InvariantCulture), 0 };
            for (int i = 1; i < 7; i++)
            {
                var d1 = Decimal32.Parse("1e" + i, CultureInfo.InvariantCulture);
                var d2 = Decimal32.Parse("1" + new string('0', i), CultureInfo.InvariantCulture);
                yield return new object[] { d1, d2, 0 };
            }
        }

        [Theory]
        [MemberData(nameof(GetHashCode_TestData))]
        public static void GetHashCodeTest(Decimal32 d1, Decimal32 d2)
        {
            Assert.Equal(d1.GetHashCode(), d2.GetHashCode());
        }

        [Fact]
        public static void CompareToZero()
        {
            var zero = Decimal32.Parse("0e1", CultureInfo.InvariantCulture);
            Assert.Equal(zero, Decimal32.Parse("0e20", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal32.Parse("1e-102", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal32.Parse("234e-1000", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal32.Parse("-1e-102", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal32.Parse("-234e-1000", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal32.Zero);
            Assert.Equal(zero, Decimal32.NegativeZero);
            Assert.Equal(Decimal32.Zero, Decimal32.NegativeZero);
        }

        public static IEnumerable<object[]> GetHashCode_TestData()
        {
            yield return new object[] { Decimal32.Zero, Decimal32.NegativeZero };
            yield return new object[] { Decimal32.Zero, Decimal32.Zero };
            yield return new object[] { Decimal32.NaN, Decimal32.NaN };
            yield return new object[] { Decimal32.Parse("0e20", CultureInfo.InvariantCulture), Decimal32.Parse("0e18", CultureInfo.InvariantCulture) };
            yield return new object[] { Decimal32.Parse("1e7", CultureInfo.InvariantCulture), Decimal32.Parse("1e7", CultureInfo.InvariantCulture) };
            yield return new object[] { Decimal32.Parse("1e7", CultureInfo.InvariantCulture), Decimal32.Parse("10e6", CultureInfo.InvariantCulture) };
            yield return new object[] { Decimal32.PositiveInfinity, Decimal32.PositiveInfinity };
            yield return new object[] { Decimal32.NegativeInfinity, Decimal32.NegativeInfinity };
        }

        public static IEnumerable<object[]> ToString_TestData()
        {
            foreach (NumberFormatInfo defaultFormat in new[] { null, NumberFormatInfo.CurrentInfo })
            {
                yield return new object[] { Decimal32.Parse("-0"), "G", defaultFormat, "-0" };
                yield return new object[] { Decimal32.NegativeZero, "G", defaultFormat, "-0" };

                // A signed zero is a distinct IEEE value, so the sign survives every specifier, as it does for double
                yield return new object[] { Decimal32.NegativeZero, "E2", defaultFormat, "-0.00E+000" };
                yield return new object[] { Decimal32.NegativeZero, "F2", defaultFormat, "-0.00" };
                yield return new object[] { Decimal32.NegativeZero, "N2", defaultFormat, "-0.00" };
                yield return new object[] { Decimal32.NegativeZero, "P0", defaultFormat, "-0 %" };
                yield return new object[] { Decimal32.NegativeZero, "C2", defaultFormat, "(\u00A40.00)" };
                yield return new object[] { Decimal32.NegativeZero, "0.00", defaultFormat, "-0.00" };
                yield return new object[] { Decimal32.Parse("-0e2"), "F2", defaultFormat, "-0.00" };
                yield return new object[] { Decimal32.Parse("-0.001"), "F2", defaultFormat, "-0.00" };
                yield return new object[] { Decimal32.Parse("-0.0000"), "G", defaultFormat, "-0.0000" };
                yield return new object[] { Decimal32.Parse("0"), "G", defaultFormat, "0" };
                yield return new object[] { Decimal32.Zero, "G", defaultFormat, "0" };
                yield return new object[] { Decimal32.Parse("0.0000"), "G", defaultFormat, "0.0000" };
                yield return new object[] { Decimal32.Parse($"{int.MinValue}"), "G", defaultFormat, "-2.147484E+09" };
                yield return new object[] { Decimal32.Parse($"{int.MaxValue}"), "G", defaultFormat, "2.147484E+09" };
                yield return new object[] { Decimal32.Parse("3" + new string('0', 96)), "G", defaultFormat, "3.000000E+96" };
                yield return new object[] { Decimal32.Parse("-3" + new string('0', 96)), "G", defaultFormat, "-3.000000E+96" };
                yield return new object[] { Decimal32.Parse("-4567"), "G", defaultFormat, "-4567" };
                yield return new object[] { Decimal32.Parse("-4567.891"), "G", defaultFormat, "-4567.891" };
                yield return new object[] { Decimal32.Parse("0"), "G", defaultFormat, "0" };
                yield return new object[] { Decimal32.Parse("4567"), "G", defaultFormat, "4567" };
                yield return new object[] { Decimal32.Parse("4567.891"), "G", defaultFormat, "4567.891" };

                // A positive quantum exponent has no fixed-point spelling, so scientific notation is required
                yield return new object[] { Decimal32.Parse("1e7"), "G", defaultFormat, "1E+07" };
                yield return new object[] { Decimal32.Parse("10e6"), "G", defaultFormat, "1.0E+07" };
                yield return new object[] { Decimal32.Parse("1000000e1"), "G", defaultFormat, "1.000000E+07" };
                yield return new object[] { Decimal32.Parse("10000000"), "G", defaultFormat, "1.000000E+07" };
                yield return new object[] { Decimal32.Parse("0e2"), "G", defaultFormat, "0E+02" };
                yield return new object[] { Decimal32.Parse("-0e2"), "G", defaultFormat, "-0E+02" };
                yield return new object[] { Decimal32.Parse("0.0001"), "G", defaultFormat, "0.0001" };
                yield return new object[] { Decimal32.Parse("0.00001"), "G", defaultFormat, "1E-05" };
                yield return new object[] { Decimal32.Parse("0.000100"), "G", defaultFormat, "0.000100" };
                yield return new object[] { Decimal32.MaxValue, "G", defaultFormat, "9.999999E+96" };
                yield return new object[] { Decimal32.MinValue, "G", defaultFormat, "-9.999999E+96" };
                yield return new object[] { Decimal32.Epsilon, "G", defaultFormat, "1E-101" };

                // The general specifier honors a precision specifier, whereas the roundtrip specifier ignores it
                yield return new object[] { Decimal32.Parse("1234"), "G3", defaultFormat, "1.23E+03" };
                yield return new object[] { Decimal32.Parse("999"), "G2", defaultFormat, "1E+03" };
                yield return new object[] { Decimal32.Parse("1.000000"), "G1", defaultFormat, "1" };
                yield return new object[] { Decimal32.Parse("1000000e1"), "G3", defaultFormat, "1E+07" };
                yield return new object[] { Decimal32.MaxValue, "G1", defaultFormat, "1E+97" };
                yield return new object[] { Decimal32.Parse("1234567"), "R5", defaultFormat, "1234567" };
                yield return new object[] { Decimal32.Parse("1234567"), "G5", defaultFormat, "1.2346E+06" };

                // Rounding drops trailing coefficient digits without changing the quantum exponent
                yield return new object[] { Decimal32.Parse("10.00000"), "G2", defaultFormat, "10" };
                yield return new object[] { Decimal32.Parse("10.00000"), "G3", defaultFormat, "10" };
                yield return new object[] { Decimal32.Parse("1000.400"), "G4", defaultFormat, "1000" };
                yield return new object[] { Decimal32.Parse("1000.500"), "G3", defaultFormat, "1E+03" };
                yield return new object[] { Decimal32.Parse("100.0"), "G2", defaultFormat, "1E+02" };
                yield return new object[] { Decimal32.Parse("0.00012345"), "G2", defaultFormat, "0.00012" };

                // Ties round to even, as IEEE 754 §5.12.1 requires of every conversion to a character
                // sequence, including the custom formats where the binary types round away from zero
                yield return new object[] { Decimal32.Parse("0.5"), "F0", defaultFormat, "0" };
                yield return new object[] { Decimal32.Parse("1.5"), "F0", defaultFormat, "2" };
                yield return new object[] { Decimal32.Parse("2.5"), "F0", defaultFormat, "2" };
                yield return new object[] { Decimal32.Parse("3.5"), "F0", defaultFormat, "4" };
                yield return new object[] { Decimal32.Parse("-0.5"), "F0", defaultFormat, "-0" };
                yield return new object[] { Decimal32.Parse("-2.5"), "F0", defaultFormat, "-2" };
                yield return new object[] { Decimal32.Parse("2.500"), "F0", defaultFormat, "2" };
                yield return new object[] { Decimal32.Parse("2.5001"), "F0", defaultFormat, "3" };
                yield return new object[] { Decimal32.Parse("2.4999"), "F0", defaultFormat, "2" };
                yield return new object[] { Decimal32.Parse("0.25"), "F1", defaultFormat, "0.2" };
                yield return new object[] { Decimal32.Parse("0.35"), "F1", defaultFormat, "0.4" };
                yield return new object[] { Decimal32.Parse("1.25"), "E1", defaultFormat, "1.2E+000" };
                yield return new object[] { Decimal32.Parse("12.5"), "N0", defaultFormat, "12" };
                yield return new object[] { Decimal32.Parse("12.5"), "G2", defaultFormat, "12" };
                yield return new object[] { Decimal32.Parse("1000.500"), "G4", defaultFormat, "1000" };
                yield return new object[] { Decimal32.Parse("0.25"), "0.0", defaultFormat, "0.2" };
                yield return new object[] { Decimal32.Parse("0.75"), "0.0", defaultFormat, "0.8" };
                yield return new object[] { Decimal32.Parse("1.25"), "#.#", defaultFormat, "1.2" };
                yield return new object[] { Decimal32.Parse("1.75"), "#.#", defaultFormat, "1.8" };

                yield return new object[] { Decimal32.Parse("2468"), "N", defaultFormat, "2,468.00" };

                yield return new object[] { Decimal32.Parse("2467"), "[#-##-#]", defaultFormat, "[2-46-7]" };
                yield return new object[] { Decimal32.Parse("4e-102"), "G", defaultFormat, "0E-101" };
                yield return new object[] { Decimal32.Parse("5e-102"), "G", defaultFormat, "0E-101" };
                yield return new object[] { Decimal32.Parse("5.000000000000001e-102"), "G", defaultFormat, "1E-101" };
                yield return new object[] { Decimal32.Parse("6e-102"), "G", defaultFormat, "1E-101" };
                yield return new object[] { Decimal32.Parse("-4e-102"), "G", defaultFormat, "-0E-101" };
                yield return new object[] { Decimal32.Parse("-5e-102"), "G", defaultFormat, "-0E-101" };
                yield return new object[] { Decimal32.Parse("-5.000000000000001e-102"), "G", defaultFormat, "-1E-101" };
                yield return new object[] { Decimal32.Parse("-6e-102"), "G", defaultFormat, "-1E-101" };

            }
        }

        [Fact]
        public static void Test_ToString()
        {
            using (new ThreadCultureChange(CultureInfo.InvariantCulture))
            {
                foreach (object[] testdata in ToString_TestData())
                {
                    ToString((Decimal32)testdata[0], (string)testdata[1], (IFormatProvider)testdata[2], (string)testdata[3]);
                }
            }
        }

        private static void ToString(Decimal32 f, string format, IFormatProvider provider, string expected)
        {
            bool isDefaultProvider = provider == null;
            if (string.IsNullOrEmpty(format) || format.ToUpperInvariant() == "G")
            {
                if (isDefaultProvider)
                {
                    Assert.Equal(expected, f.ToString());
                    Assert.Equal(expected, f.ToString((IFormatProvider)null));
                }
                Assert.Equal(expected, f.ToString(provider));
            }
            if (isDefaultProvider)
            {
                Assert.Equal(expected.Replace('e', 'E'), f.ToString(format.ToUpperInvariant())); // If format is upper case, then exponents are printed in upper case
                Assert.Equal(expected.Replace('E', 'e'), f.ToString(format.ToLowerInvariant())); // If format is lower case, then exponents are printed in lower case
                Assert.Equal(expected.Replace('e', 'E'), f.ToString(format.ToUpperInvariant(), null));
                Assert.Equal(expected.Replace('E', 'e'), f.ToString(format.ToLowerInvariant(), null));
            }
            Assert.Equal(expected.Replace('e', 'E'), f.ToString(format.ToUpperInvariant(), provider));
            Assert.Equal(expected.Replace('E', 'e'), f.ToString(format.ToLowerInvariant(), provider));
        }

        public static IEnumerable<object[]> ToString_Roundtrip_TestData()
        {
            yield return new object[] { "0" };
            yield return new object[] { "-0" };
            yield return new object[] { "0.00" };
            yield return new object[] { "0e2" };
            yield return new object[] { "0e90" };
            yield return new object[] { "0e-101" };
            yield return new object[] { "-0e-101" };
            yield return new object[] { "1" };
            yield return new object[] { "1.0" };
            yield return new object[] { "1.000000" };
            yield return new object[] { "1e7" };
            yield return new object[] { "10e6" };
            yield return new object[] { "1000000e1" };
            yield return new object[] { "-4567.891" };
            yield return new object[] { "0.0001" };
            yield return new object[] { "0.00001" };
            yield return new object[] { "0.000100" };
            yield return new object[] { "2147483648" };
            yield return new object[] { "9999999e90" };
            yield return new object[] { "-9999999e90" };
            yield return new object[] { "1e-101" };
            yield return new object[] { "1234567e-101" };
        }

        [Theory]
        [MemberData(nameof(ToString_Roundtrip_TestData))]
        public static void ToString_Roundtrips_And_PreservesQuantum(string value)
        {
            Decimal32 expected = Decimal32.Parse(value, CultureInfo.InvariantCulture);

            foreach (string format in new[] { null, "G", "g", "R", "r" })
            {
                string formatted = expected.ToString(format, CultureInfo.InvariantCulture);
                Decimal32 actual = Decimal32.Parse(formatted, CultureInfo.InvariantCulture);
                Assert.Equal(Decimal32.EncodeDecimal(expected), Decimal32.EncodeDecimal(actual));
            }

            // The roundtrip specifier ignores any precision specifier
            Assert.Equal(expected.ToString("R", CultureInfo.InvariantCulture), expected.ToString("R1", CultureInfo.InvariantCulture));
            Assert.Equal(expected.ToString("r", CultureInfo.InvariantCulture), expected.ToString("r5", CultureInfo.InvariantCulture));
        }

        [Theory]
        [MemberData(nameof(PositiveInfinity_NonCanonicalEncodings_TestData))]
        [MemberData(nameof(NegativeInfinity_NonCanonicalEncodings_TestData))]
        [MemberData(nameof(NaN_NonCanonicalEncodings_TestData))]
        public static void NaN_Infinity_NonCanonicalEncodings_Compare(Decimal32 d, uint encoding)
        {
            Decimal32 d2;
            // SAFETY: To be audited
            unsafe
            {
                d2 = Unsafe.BitCast<uint, Decimal32>(encoding);
            }
            Assert.Equal(0, d.CompareTo(d2));
            Assert.Equal(d.GetHashCode(), d2.GetHashCode());
        }

        public static IEnumerable<object[]> PositiveInfinity_NonCanonicalEncodings_TestData()
        {
            const uint canonical = 0x7800_0000;

            yield return new object[] { Decimal32.PositiveInfinity, canonical };
            yield return new object[] { Decimal32.PositiveInfinity, canonical | 0x0000_0001U };
            yield return new object[] { Decimal32.PositiveInfinity, canonical | 0x0200_0000U };
            yield return new object[] { Decimal32.PositiveInfinity, canonical | 0x0000_1234U };
            yield return new object[] { Decimal32.PositiveInfinity, canonical | 0x000F_FFFFU };
            yield return new object[] { Decimal32.PositiveInfinity, canonical | 0x03FF_FFFFU };
        }

        public static IEnumerable<object[]> NegativeInfinity_NonCanonicalEncodings_TestData()
        {
            const uint canonical = 0xF800_0000;

            yield return new object[] { Decimal32.NegativeInfinity, canonical };
            yield return new object[] { Decimal32.NegativeInfinity, canonical | 0x0000_0001U };
            yield return new object[] { Decimal32.NegativeInfinity, canonical | 0x0200_0000U };
            yield return new object[] { Decimal32.NegativeInfinity, canonical | 0x0000_1234U };
            yield return new object[] { Decimal32.NegativeInfinity, canonical | 0x000F_FFFFU };
            yield return new object[] { Decimal32.NegativeInfinity, canonical | 0x03FF_FFFFU };
        }

        public static IEnumerable<object[]> NaN_NonCanonicalEncodings_TestData()
        {
            const uint canonical = 0xFC00_0000;

            yield return new object[] { Decimal32.NaN, canonical };
            yield return new object[] { Decimal32.NaN, canonical | 0x0000_0001U };
            yield return new object[] { Decimal32.NaN, canonical | 0x0200_0000U };
            yield return new object[] { Decimal32.NaN, canonical | 0x0000_1234U };
            yield return new object[] { Decimal32.NaN, canonical | 0x000F_FFFFU };
            yield return new object[] { Decimal32.NaN, canonical | 0x03FF_FFFFU };
        }

        public static IEnumerable<object[]> Zero_NonCanonicalEncodings_TestData()
        {
            // A finite encoding whose significand exceeds MaxSignificand (9_999_999) is non-canonical and represents zero.
            const uint PositiveZero = 0x3280_0000;
            const uint NegativeZero = 0xB280_0000;

            yield return new object[] { PositiveZero, 0x6CBF_FFFFU }; // significand 0x9F_FFFF
            yield return new object[] { PositiveZero, 0x6CB8_9680U }; // significand 0x98_9680 (== 10_000_000)
            yield return new object[] { NegativeZero, 0xECBF_FFFFU };
            yield return new object[] { NegativeZero, 0xECB8_9680U };
        }

        [Theory]
        [MemberData(nameof(Zero_NonCanonicalEncodings_TestData))]
        public static void Finite_NonCanonicalEncodings_BehaveAsZero(uint canonicalZero, uint encoding)
        {
            Decimal32 zero;
            Decimal32 nc;
            Decimal32 one;
            // SAFETY: To be audited
            unsafe
            {
                zero = Unsafe.BitCast<uint, Decimal32>(canonicalZero);
                nc = Unsafe.BitCast<uint, Decimal32>(encoding);
                one = Unsafe.BitCast<uint, Decimal32>(0x3280_0001U);
            }
            Decimal32 inf = Decimal32.PositiveInfinity;

            // A non-canonical finite encoding compares, hashes, and equals as zero.
            Assert.Equal(0, zero.CompareTo(nc));
            Assert.True(zero == nc);
            Assert.Equal(zero.GetHashCode(), nc.GetHashCode());

            // Arithmetic treats the non-canonical operand identically to canonical zero.
            Assert.Equal(Bits(zero + one), Bits(nc + one));
            Assert.Equal(Bits(zero - one), Bits(nc - one));
            Assert.Equal(Bits(one + zero), Bits(one + nc));
            Assert.Equal(Bits(zero * one), Bits(nc * one));
            Assert.Equal(Bits(one * zero), Bits(one * nc));
            Assert.Equal(Bits(zero / one), Bits(nc / one));

            // Division-by-zero and invalid operations must trigger for non-canonical zero.
            Assert.Equal(Bits(one / zero), Bits(one / nc)); // finite / 0 -> Infinity
            Assert.Equal(Bits(zero / zero), Bits(nc / nc)); // 0 / 0 -> NaN
            Assert.Equal(Bits(inf * zero), Bits(inf * nc)); // Infinity * 0 -> NaN

            static uint Bits(Decimal32 value)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.BitCast<Decimal32, uint>(value);
                }
            }
        }

        public static IEnumerable<object[]> UnaryNegation_TestData()
        {
            yield return new object[] { 0x3280_0000U, 0xB280_0000U }; // +0 -> -0
            yield return new object[] { 0xB280_0000U, 0x3280_0000U }; // -0 -> +0
            yield return new object[] { 0x7800_0000U, 0xF800_0000U }; // +Infinity -> -Infinity
            yield return new object[] { 0xF800_0000U, 0x7800_0000U }; // -Infinity -> +Infinity
            yield return new object[] { 0xFC00_0000U, 0x7C00_0000U }; // NaN -> sign-flipped NaN
            yield return new object[] { 0x7C00_0000U, 0xFC00_0000U };
        }

        [Theory]
        [MemberData(nameof(UnaryNegation_TestData))]
        public static void op_UnaryNegation(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = -Unsafe.BitCast<uint, Decimal32>(value);
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [Theory]
        [InlineData("123")]
        [InlineData("-123")]
        [InlineData("4567.891")]
        [InlineData("-4567.891")]
        [InlineData("9.999999e96")]
        [InlineData("1e-101")]
        public static void op_UnaryNegation_FiniteRoundTrips(string value)
        {
            Decimal32 d = Decimal32.Parse(value, CultureInfo.InvariantCulture);
            Decimal32 negated = -d;

            // SAFETY: To be audited
            unsafe
            {
                uint dBits = Unsafe.BitCast<Decimal32, uint>(d);
                uint negatedBits = Unsafe.BitCast<Decimal32, uint>(negated);

                Assert.Equal(dBits ^ 0x8000_0000U, negatedBits); // only the sign bit differs
                Assert.Equal(dBits, Unsafe.BitCast<Decimal32, uint>(-negated)); // double negation is identity
            }
        }

        [Theory]
        [InlineData(0x3280_0000U)] // +0
        [InlineData(0xB280_0000U)] // -0
        [InlineData(0x7800_0000U)] // +Infinity
        [InlineData(0xF800_0000U)] // -Infinity
        [InlineData(0xFC00_0000U)] // NaN
        [InlineData(0x00F4_9F87U)] // +9.999999e-90 (arbitrary finite)
        public static void op_UnaryPlus(uint value)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 d = Unsafe.BitCast<uint, Decimal32>(value);
                Assert.Equal(value, Unsafe.BitCast<Decimal32, uint>(+d));
            }
        }
        public static IEnumerable<object[]> op_Addition_TestData()
        {
            yield return new object[] { 0xFC000000U, 0x32800001U, 0xFC000000U }; // NaN + 1 -> NaN
            yield return new object[] { 0x32800001U, 0xFC000000U, 0xFC000000U }; // 1 + NaN -> NaN
            yield return new object[] { 0x78000000U, 0x32800001U, 0x78000000U }; // +Inf + 1 -> +Inf
            yield return new object[] { 0x32800001U, 0x78000000U, 0x78000000U }; // 1 + +Inf -> +Inf
            yield return new object[] { 0x78000000U, 0xF8000000U, 0x7C000000U }; // +Inf + -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000U, 0x78000000U, 0x7C000000U }; // -Inf + +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000U, 0x78000000U, 0x78000000U }; // +Inf + +Inf -> +Inf
            yield return new object[] { 0xF8000000U, 0xF8000000U, 0xF8000000U }; // -Inf + -Inf -> -Inf
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U }; // +0 + +0 -> +0
            yield return new object[] { 0xB2800000U, 0xB2800000U, 0xB2800000U }; // -0 + -0 -> -0
            yield return new object[] { 0x32800000U, 0xB2800000U, 0x32800000U }; // +0 + -0 -> +0 (round-half-even)
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U }; // -0 + +0 -> +0
            yield return new object[] { 0x32800001U, 0x32800000U, 0x32800001U }; // 1 + 0 -> 1
            yield return new object[] { 0x32800000U, 0x32800001U, 0x32800001U }; // 0 + 1 -> 1
            yield return new object[] { 0x78000002U, 0x32800001U, 0x78000000U }; // non-canonical +Inf + 1 -> canonical +Inf
            yield return new object[] { 0x32800001U, 0xF8000005U, 0xF8000000U }; // 1 + non-canonical -Inf -> canonical -Inf
            yield return new object[] { 0x7800000FU, 0xF8000003U, 0x7C000000U }; // non-canonical +Inf + non-canonical -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x32800001U, 0x32800002U, 0x32800003U }; // 1 + 2 -> 3
            yield return new object[] { 0x3200000FU, 0x32000019U, 0x32000028U }; // 1.5 + 2.5 -> 4.0
            yield return new object[] { 0x32000001U, 0x32000002U, 0x32000003U }; // 0.1 + 0.2 -> 0.3
            yield return new object[] { 0x32800001U, 0xB2800001U, 0x32800000U }; // 1 + -1 -> +0
            yield return new object[] { 0xB2800001U, 0x32800001U, 0x32800000U }; // -1 + 1 -> +0
            yield return new object[] { 0x6CB8967FU, 0x32800001U, 0x330F4240U }; // all-nines + 1 (carry/overflow to next magnitude)
            yield return new object[] { 0x6CB8967FU, 0x6CB8967FU, 0x331E8480U }; // big + big (round)
            yield return new object[] { 0x32800001U, 0x2F000001U, 0x2F8F4240U }; // 1 + 1e-P (alignment beyond precision)
            yield return new object[] { 0x32800001U, 0x2C800001U, 0x2F8F4240U }; // 1 + tiny (sticky rounding)
            yield return new object[] { 0x5F8F4240U, 0x5F8F4240U, 0x5F9E8480U }; // max-ish + max-ish (overflow to Inf)
            yield return new object[] { 0x2F92D687U, 0x2FF4CBB1U, 0x6BE7A238U }; // cohort / preferred exponent
            yield return new object[] { 0x32800064U, 0x31000001U, 0x310186A1U }; // 100 + 0.001 (exponent spread)
            yield return new object[] { 0x6CB8967FU, 0xECB8967EU, 0x32800001U }; // cancellation leaving small
            yield return new object[] { 0x2F2C8C35U, 0x2A00002DU, 0x2F2C8C35U };
            yield return new object[] { 0xB8002104U, 0xB98043D6U, 0xB89A82E5U };
            yield return new object[] { 0xA8800010U, 0x34802213U, 0x6CC51A38U };
            yield return new object[] { 0x318496C5U, 0xA71C20DCU, 0x312DE3B2U };
            yield return new object[] { 0x2E830F1EU, 0xA9000005U, 0x2E1E972CU };
            yield return new object[] { 0xAD00006CU, 0xB7011BA9U, 0xB66ECE04U };
            yield return new object[] { 0xAC000017U, 0x380B7DD1U, 0x37F2EA2AU };
            yield return new object[] { 0xBC800009U, 0xA600170BU, 0xEE695440U };
            yield return new object[] { 0x1C8C3773U, 0x4C800FA6U, 0x4B3D2070U };
            yield return new object[] { 0xB2000007U, 0xEAD57BF3U, 0xAF6ACFC0U };
            yield return new object[] { 0xBA000010U, 0x2F0ED152U, 0xB7986A00U };
            yield return new object[] { 0x6A41D272U, 0xA8800006U, 0x6A41D271U };
            yield return new object[] { 0xAC0000EBU, 0x28800027U, 0xAA23DBB0U };
            yield return new object[] { 0xAB8B81BBU, 0xB0000044U, 0xADE7C2CBU };
            yield return new object[] { 0x390001B3U, 0xB885B1AEU, 0xB885A0B0U };
            yield return new object[] { 0x3B800006U, 0x27007EF8U, 0x38DB8D80U };
            yield return new object[] { 0x27034AB4U, 0x3280024CU, 0x30D9B8C0U };
            yield return new object[] { 0x3B800094U, 0x3685C05CU, 0x39969540U };
            yield return new object[] { 0xC0001DD4U, 0x330000DDU, 0xBEF48420U };
            yield return new object[] { 0x378000FAU, 0x9A02AE5DU, 0x35A625A0U };
            yield return new object[] { 0x278014E4U, 0x3806111AU, 0x37BCAB04U };
            yield return new object[] { 0xB20ACE79U, 0x3204CA4CU, 0xB206042DU };
            yield return new object[] { 0xB98025B8U, 0xB2000002U, 0xEE1356C0U };
            yield return new object[] { 0xB780002BU, 0x3B80007DU, 0x399312D0U };
            yield return new object[] { 0xDA81A30AU, 0x38002124U, 0xDA105E64U };
            yield return new object[] { 0xB5800001U, 0x36000006U, 0x3580003BU };
            yield return new object[] { 0xB8800004U, 0x35297F01U, 0xB5B8E2B3U };
            yield return new object[] { 0xAF00252CU, 0xBF000006U, 0xBC5B8D80U };
            yield return new object[] { 0x92EA6215U, 0x38800002U, 0x359E8480U };
            yield return new object[] { 0xAE800008U, 0xAE00009FU, 0xAE0000EFU };
            yield return new object[] { 0x2A0025A7U, 0x35001CE0U, 0x33F0CB00U };
            yield return new object[] { 0x45800056U, 0x32000030U, 0x70C339C0U };
            yield return new object[] { 0x360DAA53U, 0xB20D6A8EU, 0x6D68A73EU };
            yield return new object[] { 0xAF800202U, 0xC000857DU, 0xBF3424D4U };
            yield return new object[] { 0xE1000004U, 0x2D00003DU, 0x2ADD1420U };
            yield return new object[] { 0xBF805674U, 0x6E377AE8U, 0xBEA1C550U };
            yield return new object[] { 0x2E0087F8U, 0x2F0E50D7U, 0x6BAF35FFU };
            yield return new object[] { 0x32800061U, 0x4D80016BU, 0x4BB763B0U };
            yield return new object[] { 0xB1FD9564U, 0x33800008U, 0xB1FC5CE4U };
            yield return new object[] { 0xA9000C89U, 0xC0000CD9U, 0xBEB22FA8U };
            yield return new object[] { 0x37001CE3U, 0x58095C61U, 0x57DD9BCAU };
            yield return new object[] { 0x2E8018F2U, 0xB98002B6U, 0xB7E9E560U };
            yield return new object[] { 0x400B2B74U, 0xAE0003ACU, 0x3FEFB288U };
            yield return new object[] { 0x2B000676U, 0xD1000009U, 0xF3895440U };
            yield return new object[] { 0xDD8E1313U, 0x33325AAEU, 0xF74CBEBEU };
            yield return new object[] { 0x3500008BU, 0x38800030U, 0x36493E01U };
            yield return new object[] { 0x338DB8E1U, 0xB9000023U, 0xB6B567DFU };
            yield return new object[] { 0xB700030FU, 0x2A807402U, 0xB57779F0U };
            yield return new object[] { 0xA68542F3U, 0x35000005U, 0x324C4B40U };
            yield return new object[] { 0x261B9CA7U, 0xB7000005U, 0xB44C4B40U };
            yield return new object[] { 0x33000007U, 0xB180033BU, 0x3180181DU };
            yield return new object[] { 0x0D80010EU, 0xBC000016U, 0xB9A191C0U };
            yield return new object[] { 0x310000DCU, 0xAC0583C6U, 0x2F2191C0U };
            yield return new object[] { 0x297CCD10U, 0x2A000006U, 0x297CCF68U };
            yield return new object[] { 0x15000001U, 0xA7010BBCU, 0xA6689570U };
            yield return new object[] { 0xAB8002D0U, 0xAA84EC44U, 0xAA860584U };
            yield return new object[] { 0xB4000180U, 0x38002093U, 0x36FF3E38U };
            yield return new object[] { 0x2A015FAAU, 0x3A000006U, 0x375B8D80U };
            yield return new object[] { 0x388002C5U, 0x2A04F49DU, 0x36EC2F50U };
            yield return new object[] { 0x35003DFEU, 0x35BB999DU, 0x35BB9FD0U };
        }

        [Theory]
        [MemberData(nameof(op_Addition_TestData))]
        public static void op_Addition(uint left, uint right, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Unsafe.BitCast<uint, Decimal32>(left) + Unsafe.BitCast<uint, Decimal32>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        public static IEnumerable<object[]> op_Subtraction_TestData()
        {
            yield return new object[] { 0xFC000000U, 0x32800001U, 0xFC000000U }; // NaN - 1 -> NaN
            yield return new object[] { 0x32800001U, 0xFC000000U, 0xFC000000U }; // 1 - NaN -> NaN
            yield return new object[] { 0x78000000U, 0x32800001U, 0x78000000U }; // +Inf - 1 -> +Inf
            yield return new object[] { 0x32800001U, 0x78000000U, 0xF8000000U }; // 1 - +Inf -> -Inf
            yield return new object[] { 0x78000000U, 0xF8000000U, 0x78000000U }; // +Inf - -Inf -> +Inf
            yield return new object[] { 0xF8000000U, 0x78000000U, 0xF8000000U }; // -Inf - +Inf -> -Inf
            yield return new object[] { 0x78000000U, 0x78000000U, 0x7C000000U }; // +Inf - +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000U, 0xF8000000U, 0x7C000000U }; // -Inf - -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U }; // +0 - +0 -> +0
            yield return new object[] { 0xB2800000U, 0xB2800000U, 0x32800000U }; // -0 - -0 -> +0 (round-half-even)
            yield return new object[] { 0x32800000U, 0xB2800000U, 0x32800000U }; // +0 - -0 -> +0
            yield return new object[] { 0xB2800000U, 0x32800000U, 0xB2800000U }; // -0 - +0 -> -0
            yield return new object[] { 0x32800001U, 0x32800000U, 0x32800001U }; // 1 - 0 -> 1
            yield return new object[] { 0x32800000U, 0x32800001U, 0xB2800001U }; // 0 - 1 -> -1
            yield return new object[] { 0x78000002U, 0x32800001U, 0x78000000U }; // non-canonical +Inf - 1 -> canonical +Inf
            yield return new object[] { 0x32800001U, 0xF8000005U, 0x78000000U }; // 1 - non-canonical -Inf -> canonical +Inf
            yield return new object[] { 0x7800000FU, 0xF8000003U, 0x78000000U }; // non-canonical +Inf - non-canonical -Inf -> canonical +Inf
            yield return new object[] { 0x32800001U, 0x32800002U, 0xB2800001U }; // 1 - 2 -> -1
            yield return new object[] { 0x3200000FU, 0x32000019U, 0xB200000AU }; // 1.5 - 2.5 -> -1.0
            yield return new object[] { 0x32000001U, 0x32000002U, 0xB2000001U }; // 0.1 - 0.2 -> -0.1
            yield return new object[] { 0x32800001U, 0xB2800001U, 0x32800002U }; // 1 - -1 -> 2
            yield return new object[] { 0xB2800001U, 0x32800001U, 0xB2800002U }; // -1 - 1 -> -2
            yield return new object[] { 0x6CB8967FU, 0x32800001U, 0x6CB8967EU }; // all-nines - 1 -> 9_999_998
            yield return new object[] { 0x6CB8967FU, 0x6CB8967FU, 0x32800000U }; // big - big -> +0
            yield return new object[] { 0x32800001U, 0x2F000001U, 0x6BD8967FU }; // 1 - 1e-7 -> 0.9999999 (alignment beyond precision)
            yield return new object[] { 0x32800001U, 0x2C800001U, 0x2F8F4240U }; // 1 - 1e-12 -> 1.000000 (sticky rounding)
            yield return new object[] { 0x5F8F4240U, 0x5F8F4240U, 0x5F800000U }; // max-ish - max-ish -> +0 (preferred exponent retained)
            yield return new object[] { 0x2F92D687U, 0x2FF4CBB1U, 0xAFE1F52AU }; // cohort / preferred exponent
            yield return new object[] { 0x32800064U, 0x31000001U, 0x3101869FU }; // 100 - 0.001 -> 99.999 (exponent spread)
            yield return new object[] { 0x6CB8967FU, 0xECB8967EU, 0x331E8480U }; // opposite signs subtract as add: 9_999_999 - -9_999_998 -> 2.0e7 (carry/rounding)
            yield return new object[] { 0x2F2C8C35U, 0x2A00002DU, 0x2F2C8C35U };
            yield return new object[] { 0xB8002104U, 0xB98043D6U, 0x389A7C4BU };
            yield return new object[] { 0xA8800010U, 0x34802213U, 0xECC51A38U };
            yield return new object[] { 0x318496C5U, 0xA71C20DCU, 0x312DE3B2U };
            yield return new object[] { 0x2E830F1EU, 0xA9000005U, 0x2E1E972CU };
            yield return new object[] { 0xAD00006CU, 0xB7011BA9U, 0x366ECE04U };
            yield return new object[] { 0xAC000017U, 0x380B7DD1U, 0xB7F2EA2AU };
            yield return new object[] { 0xBC800009U, 0xA600170BU, 0xEE695440U };
            yield return new object[] { 0x1C8C3773U, 0x4C800FA6U, 0xCB3D2070U };
            yield return new object[] { 0xB2000007U, 0xEAD57BF3U, 0xAF6ACFC0U };
            yield return new object[] { 0xBA000010U, 0x2F0ED152U, 0xB7986A00U };
            yield return new object[] { 0x6A41D272U, 0xA8800006U, 0x6A41D273U };
            yield return new object[] { 0xAC0000EBU, 0x28800027U, 0xAA23DBB0U };
            yield return new object[] { 0xAB8B81BBU, 0xB0000044U, 0x2DE7C235U };
            yield return new object[] { 0x390001B3U, 0xB885B1AEU, 0x3885C2ACU };
            yield return new object[] { 0x3B800006U, 0x27007EF8U, 0x38DB8D80U };
            yield return new object[] { 0x27034AB4U, 0x3280024CU, 0xB0D9B8C0U };
            yield return new object[] { 0x3B800094U, 0x3685C05CU, 0x39969540U };
            yield return new object[] { 0xC0001DD4U, 0x330000DDU, 0xBEF48420U };
            yield return new object[] { 0x378000FAU, 0x9A02AE5DU, 0x35A625A0U };
            yield return new object[] { 0x278014E4U, 0x3806111AU, 0xB7BCAB04U };
            yield return new object[] { 0xB20ACE79U, 0x3204CA4CU, 0xB20F98C5U };
            yield return new object[] { 0xB98025B8U, 0xB2000002U, 0xEE1356C0U };
            yield return new object[] { 0xB780002BU, 0x3B80007DU, 0xB99312D0U };
            yield return new object[] { 0xDA81A30AU, 0x38002124U, 0xDA105E64U };
            yield return new object[] { 0xB5800001U, 0x36000006U, 0xB580003DU };
            yield return new object[] { 0xB8800004U, 0x35297F01U, 0xB5C12F4DU };
            yield return new object[] { 0xAF00252CU, 0xBF000006U, 0x3C5B8D80U };
            yield return new object[] { 0x92EA6215U, 0x38800002U, 0xB59E8480U };
            yield return new object[] { 0xAE800008U, 0xAE00009FU, 0x2E00004FU };
            yield return new object[] { 0x2A0025A7U, 0x35001CE0U, 0xB3F0CB00U };
            yield return new object[] { 0x45800056U, 0x32000030U, 0x70C339C0U };
            yield return new object[] { 0x360DAA53U, 0xB20D6A8EU, 0x6D68A73EU };
            yield return new object[] { 0xAF800202U, 0xC000857DU, 0x3F3424D4U };
            yield return new object[] { 0xE1000004U, 0x2D00003DU, 0xAADD1420U };
            yield return new object[] { 0xBF805674U, 0x6E377AE8U, 0xBEA1C550U };
            yield return new object[] { 0x2E0087F8U, 0x2F0E50D7U, 0xEBAF1ACDU };
            yield return new object[] { 0x32800061U, 0x4D80016BU, 0xCBB763B0U };
            yield return new object[] { 0xB1FD9564U, 0x33800008U, 0xB1FECDE4U };
            yield return new object[] { 0xA9000C89U, 0xC0000CD9U, 0x3EB22FA8U };
            yield return new object[] { 0x37001CE3U, 0x58095C61U, 0xD7DD9BCAU };
            yield return new object[] { 0x2E8018F2U, 0xB98002B6U, 0x37E9E560U };
            yield return new object[] { 0x400B2B74U, 0xAE0003ACU, 0x3FEFB288U };
            yield return new object[] { 0x2B000676U, 0xD1000009U, 0x73895440U };
            yield return new object[] { 0xDD8E1313U, 0x33325AAEU, 0xF74CBEBEU };
            yield return new object[] { 0x3500008BU, 0x38800030U, 0xB6493DFFU };
            yield return new object[] { 0x338DB8E1U, 0xB9000023U, 0x36B567E1U };
            yield return new object[] { 0xB700030FU, 0x2A807402U, 0xB57779F0U };
            yield return new object[] { 0xA68542F3U, 0x35000005U, 0xB24C4B40U };
            yield return new object[] { 0x261B9CA7U, 0xB7000005U, 0x344C4B40U };
            yield return new object[] { 0x33000007U, 0xB180033BU, 0x31801E93U };
            yield return new object[] { 0x0D80010EU, 0xBC000016U, 0x39A191C0U };
            yield return new object[] { 0x310000DCU, 0xAC0583C6U, 0x2F2191C0U };
            yield return new object[] { 0x297CCD10U, 0x2A000006U, 0x297CCAB8U };
            yield return new object[] { 0x15000001U, 0xA7010BBCU, 0x26689570U };
            yield return new object[] { 0xAB8002D0U, 0xAA84EC44U, 0x2A83D304U };
            yield return new object[] { 0xB4000180U, 0x38002093U, 0xB6FF3E38U };
            yield return new object[] { 0x2A015FAAU, 0x3A000006U, 0xB75B8D80U };
            yield return new object[] { 0x388002C5U, 0x2A04F49DU, 0x36EC2F50U };
            yield return new object[] { 0x35003DFEU, 0x35BB999DU, 0xB5BB936AU };
        }

        [Theory]
        [MemberData(nameof(op_Subtraction_TestData))]
        public static void op_Subtraction(uint left, uint right, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Unsafe.BitCast<uint, Decimal32>(left) - Unsafe.BitCast<uint, Decimal32>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        public static IEnumerable<object[]> op_Equality_TestData()
        {
            yield return new object[] { 0xFC000000U, 0xFC000000U, false }; // NaN == NaN -> false
            yield return new object[] { 0xFC000000U, 0x32800001U, false }; // NaN == 1 -> false
            yield return new object[] { 0x32800001U, 0xFC000000U, false }; // 1 == NaN -> false
            yield return new object[] { 0xFC000000U, 0x78000000U, false }; // NaN == +Inf -> false
            yield return new object[] { 0xFE000000U, 0xFE000000U, false }; // sNaN == sNaN -> false
            yield return new object[] { 0xFE000000U, 0x32800001U, false }; // sNaN == 1 -> false
            yield return new object[] { 0x78000000U, 0x78000000U, true }; // +Inf == +Inf -> true
            yield return new object[] { 0xF8000000U, 0xF8000000U, true }; // -Inf == -Inf -> true
            yield return new object[] { 0x78000000U, 0xF8000000U, false }; // +Inf == -Inf -> false
            yield return new object[] { 0x78000000U, 0x32800001U, false }; // +Inf == 1 -> false
            yield return new object[] { 0x78000002U, 0x78000000U, true }; // non-canonical +Inf == +Inf -> true
            yield return new object[] { 0xF8000005U, 0xF8000000U, true }; // non-canonical -Inf == -Inf -> true
            yield return new object[] { 0x32800000U, 0xB2800000U, true }; // +0 == -0 -> true
            yield return new object[] { 0xB2800000U, 0x32800000U, true }; // -0 == +0 -> true
            yield return new object[] { 0x32800000U, 0x32800000U, true }; // +0 == +0 -> true
            yield return new object[] { 0x32800001U, 0x32800001U, true }; // 1 == 1 -> true
            yield return new object[] { 0x32800001U, 0xB2800001U, false }; // 1 == -1 -> false
            yield return new object[] { 0xB2800001U, 0x32800001U, false }; // -1 == 1 -> false
            yield return new object[] { 0x32800001U, 0x3200000AU, true }; // 1 == 1.0 -> true (cohort)
            yield return new object[] { 0x3200000AU, 0x32800001U, true }; // 1.0 == 1 -> true (cohort)
            yield return new object[] { 0x31800064U, 0x3200000AU, true }; // 1.00 == 1.0 -> true (cohort)
            yield return new object[] { 0x32800064U, 0x33800001U, true }; // 100 == 1e2 -> true (cohort)
            yield return new object[] { 0x3280000AU, 0x32800001U, false }; // 10 == 1 -> false
            yield return new object[] { 0x5F8F4240U, 0x5F8F4240U, true }; // large == large -> true
            yield return new object[] { 0x6CB8967FU, 0x6CB8967FU, true }; // all-nines == all-nines -> true
            yield return new object[] { 0x6CB8967FU, 0x6CB8967EU, false }; // all-nines == near -> false
            yield return new object[] { 0x32000001U, 0x32000001U, true }; // 0.1 == 0.1 -> true
            yield return new object[] { 0xB2000001U, 0x32000001U, false }; // -0.1 == 0.1 -> false
            yield return new object[] { 0x35000000U, 0x32800000U, true }; // +0 (exp 5) == +0 -> true (zero cohort)
            yield return new object[] { 0x2F2C8C35U, 0xBD800001U, false };
            yield return new object[] { 0x2A80BFA3U, 0x2E80F146U, false };
            yield return new object[] { 0xEDA7AB71U, 0x33800054U, false };
            yield return new object[] { 0xA71C20DCU, 0x2C8C18CBU, false };
            yield return new object[] { 0xB48003B6U, 0xB3817318U, true };
            yield return new object[] { 0xB980002FU, 0x4CC66EF1U, false };
            yield return new object[] { 0x3171BC43U, 0x28803E6EU, false };
            yield return new object[] { 0xB9855F56U, 0xB935B95CU, true };
            yield return new object[] { 0xA80003C8U, 0xA7017A20U, true };
            yield return new object[] { 0x08000005U, 0x070001F4U, true };
            yield return new object[] { 0x3A000116U, 0xBA000010U, false };
            yield return new object[] { 0x2F0ED152U, 0x8E003D25U, false };
            yield return new object[] { 0x2E80ADBAU, 0x29800030U, false };
            yield return new object[] { 0xAD80005DU, 0xAC802454U, true };
            yield return new object[] { 0x33415C3BU, 0xB80006F3U, false };
            yield return new object[] { 0x3B800006U, 0x58802513U, false };
            yield return new object[] { 0x27034AB4U, 0x26A0EB08U, true };
            yield return new object[] { 0x30DA8988U, 0xB187B561U, false };
            yield return new object[] { 0xB308524FU, 0xB2D33716U, true };
            yield return new object[] { 0xB0001165U, 0xAF80ADF2U, true };
            yield return new object[] { 0x168020CDU, 0x158CD014U, true };
            yield return new object[] { 0x278014E4U, 0xAD00004EU, false };
            yield return new object[] { 0xB6F4EDE0U, 0xBB000007U, false };
            yield return new object[] { 0xB2000002U, 0xB10000C8U, true };
            yield return new object[] { 0xA987E16CU, 0xA94ECE38U, true };
            yield return new object[] { 0xA9006A4FU, 0xA8842716U, true };
            yield return new object[] { 0x28000036U, 0x27001518U, true };
            yield return new object[] { 0xAE800293U, 0xAD81016CU, true };
            yield return new object[] { 0x36000006U, 0xCA87FEFCU, false };
            yield return new object[] { 0x33011190U, 0xAC001D41U, false };
            yield return new object[] { 0x5C800033U, 0xAA006FD9U, false };
            yield return new object[] { 0xBA800003U, 0xB980012CU, true };
            yield return new object[] { 0x3A80001BU, 0x39006978U, true };
            yield return new object[] { 0x3409DBACU, 0x33E294B8U, true };
            yield return new object[] { 0x6DD212C6U, 0xB2002198U, false };
            yield return new object[] { 0x4652D371U, 0x2F010631U, false };
            yield return new object[] { 0xB48002F6U, 0xB3812818U, true };
            yield return new object[] { 0xB98003C0U, 0xB80EA600U, true };
            yield return new object[] { 0x49800395U, 0x48816634U, true };
            yield return new object[] { 0x34800368U, 0x2E800341U, false };
            yield return new object[] { 0xB80000CEU, 0xB7005078U, true };
            yield return new object[] { 0x39800003U, 0xB300195BU, false };
            yield return new object[] { 0x33800008U, 0x33000050U, true };
            yield return new object[] { 0x41800251U, 0x4080E7A4U, true };
            yield return new object[] { 0x358001C7U, 0xAF000009U, false };
            yield return new object[] { 0xB2000F58U, 0xB70EF86AU, false };
            yield return new object[] { 0x400B2B74U, 0x3FEFB288U, true };
            yield return new object[] { 0x28B41FEFU, 0xD1000009U, false };
            yield return new object[] { 0xDD8E1313U, 0x30001D6CU, false };
            yield return new object[] { 0xB06FD858U, 0xA888673CU, false };
            yield return new object[] { 0xB80004B6U, 0xB700011AU, false };
            yield return new object[] { 0x2A807402U, 0x3180012EU, false };
            yield return new object[] { 0x180002F8U, 0x17801DB0U, true };
            yield return new object[] { 0x94800019U, 0x938009C4U, true };
            yield return new object[] { 0xB000F1D7U, 0xAF5E77FCU, true };
            yield return new object[] { 0xAA800003U, 0xB7000051U, false };
            yield return new object[] { 0x3180001AU, 0xB60002EEU, false };
            yield return new object[] { 0x07D3490CU, 0x2B80D4D0U, false };
            yield return new object[] { 0xAF000001U, 0xAE000064U, true };
            yield return new object[] { 0xAB8002D0U, 0xB0800377U, false };
        }

        [Theory]
        [MemberData(nameof(op_Equality_TestData))]
        public static void op_Equality(uint left, uint right, bool expected)
        {
            Decimal32 l;
            Decimal32 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<uint, Decimal32>(left);
                r = Unsafe.BitCast<uint, Decimal32>(right);
            }
            Assert.Equal(expected, l == r);
            Assert.Equal(!expected, l != r);
        }

        public static IEnumerable<object[]> op_Comparison_TestData()
        {
            yield return new object[] { 0xFC000000U, 0x32800001U, false, false, false, false }; // NaN vs 1 -> unordered
            yield return new object[] { 0x32800001U, 0xFC000000U, false, false, false, false }; // 1 vs NaN -> unordered
            yield return new object[] { 0xFC000000U, 0xFC000000U, false, false, false, false }; // NaN vs NaN -> unordered
            yield return new object[] { 0xFE000000U, 0x32800001U, false, false, false, false }; // sNaN vs 1 -> unordered
            yield return new object[] { 0xFC000000U, 0x78000000U, false, false, false, false }; // NaN vs +Inf -> unordered
            yield return new object[] { 0x78000000U, 0x32800001U, false, true, false, true }; // +Inf vs 1
            yield return new object[] { 0x32800001U, 0x78000000U, true, false, true, false }; // 1 vs +Inf
            yield return new object[] { 0xF8000000U, 0x32800001U, true, false, true, false }; // -Inf vs 1
            yield return new object[] { 0x32800001U, 0xF8000000U, false, true, false, true }; // 1 vs -Inf
            yield return new object[] { 0xF8000000U, 0x78000000U, true, false, true, false }; // -Inf vs +Inf
            yield return new object[] { 0x78000000U, 0x78000000U, false, false, true, true }; // +Inf vs +Inf (equal)
            yield return new object[] { 0xF8000000U, 0xF8000000U, false, false, true, true }; // -Inf vs -Inf (equal)
            yield return new object[] { 0x78000002U, 0x78000000U, false, false, true, true }; // non-canonical +Inf vs +Inf (equal)
            yield return new object[] { 0x32800000U, 0xB2800000U, false, false, true, true }; // +0 vs -0 (equal)
            yield return new object[] { 0xB2800000U, 0x32800000U, false, false, true, true }; // -0 vs +0 (equal)
            yield return new object[] { 0x32800000U, 0x32800001U, true, false, true, false }; // 0 vs 1
            yield return new object[] { 0xB2800001U, 0x32800000U, true, false, true, false }; // -1 vs 0
            yield return new object[] { 0x32800001U, 0x32800002U, true, false, true, false }; // 1 vs 2
            yield return new object[] { 0x32800002U, 0x32800001U, false, true, false, true }; // 2 vs 1
            yield return new object[] { 0xB2800001U, 0x32800001U, true, false, true, false }; // -1 vs 1
            yield return new object[] { 0x32800001U, 0xB2800001U, false, true, false, true }; // 1 vs -1
            yield return new object[] { 0xB2800001U, 0xB2800002U, false, true, false, true }; // -1 vs -2
            yield return new object[] { 0x32800001U, 0x3200000AU, false, false, true, true }; // 1 vs 1.0 (cohort equal)
            yield return new object[] { 0x3200000AU, 0x32800001U, false, false, true, true }; // 1.0 vs 1 (cohort equal)
            yield return new object[] { 0x32800064U, 0x33800001U, false, false, true, true }; // 100 vs 1e2 (cohort equal)
            yield return new object[] { 0x3280000AU, 0x32800001U, false, true, false, true }; // 10 vs 1
            yield return new object[] { 0x32000001U, 0x32000002U, true, false, true, false }; // 0.1 vs 0.2
            yield return new object[] { 0x6BF8967FU, 0x6BF8967EU, false, true, false, true }; // close values
            yield return new object[] { 0x6CB8967FU, 0x6CB8967EU, false, true, false, true }; // all-nines vs near
            yield return new object[] { 0x5F8F4240U, 0x5F8186A0U, false, true, false, true }; // large magnitudes
            yield return new object[] { 0xDF8F4240U, 0x5F8F4240U, true, false, true, false }; // -large vs +large
            yield return new object[] { 0x2F2C8C35U, 0xBD800001U, false, true, false, true };
            yield return new object[] { 0x2A80BFA3U, 0x2E80F146U, true, false, true, false };
            yield return new object[] { 0xEDA7AB71U, 0x33800054U, true, false, true, false };
            yield return new object[] { 0xA71C20DCU, 0x2C8C18CBU, true, false, true, false };
            yield return new object[] { 0xB48003B6U, 0xB3817318U, false, false, true, true };
            yield return new object[] { 0xB980002FU, 0x4CC66EF1U, true, false, true, false };
            yield return new object[] { 0x3171BC43U, 0x28803E6EU, false, true, false, true };
            yield return new object[] { 0xB9855F56U, 0xB935B95CU, false, false, true, true };
            yield return new object[] { 0xA80003C8U, 0xA7017A20U, false, false, true, true };
            yield return new object[] { 0x08000005U, 0x39801340U, true, false, true, false };
            yield return new object[] { 0xCA000C33U, 0x29000379U, true, false, true, false };
            yield return new object[] { 0x33000001U, 0x31800012U, false, true, false, true };
            yield return new object[] { 0x36000003U, 0x340C7831U, true, false, true, false };
            yield return new object[] { 0xAE808F1FU, 0x3782B3D3U, true, false, true, false };
            yield return new object[] { 0xB885B1AEU, 0xB838F0CCU, false, false, true, true };
            yield return new object[] { 0x2A80014CU, 0x29800003U, false, true, false, true };
            yield return new object[] { 0x3280024CU, 0x3A083505U, true, false, true, false };
            yield return new object[] { 0x3685C05CU, 0x31000002U, false, true, false, true };
            yield return new object[] { 0x300090CAU, 0x6543374AU, false, true, false, true };
            yield return new object[] { 0xB4800019U, 0xAD847994U, true, false, true, false };
            yield return new object[] { 0xAD00004EU, 0x33001329U, true, false, true, false };
            yield return new object[] { 0xB98025B8U, 0xB88EBBE0U, false, false, true, true };
            yield return new object[] { 0xAF8E5E1FU, 0xEBCFAD36U, false, false, true, true };
            yield return new object[] { 0xA987E16CU, 0xA94ECE38U, false, false, true, true };
            yield return new object[] { 0xA9006A4FU, 0x30000002U, true, false, true, false };
            yield return new object[] { 0xB2950EABU, 0x27802665U, true, false, true, false };
            yield return new object[] { 0xBA800028U, 0xAA05B8ADU, true, false, true, false };
            yield return new object[] { 0xB8013769U, 0xB779A504U, false, false, true, true };
            yield return new object[] { 0xB680005AU, 0xB6000384U, false, false, true, true };
            yield return new object[] { 0x2B000471U, 0xAE800008U, false, true, false, true };
            yield return new object[] { 0xAE00009FU, 0xDD9AF653U, false, true, false, true };
            yield return new object[] { 0x3A800006U, 0x3A00003CU, false, false, true, true };
            yield return new object[] { 0xB2002198U, 0xB9000008U, false, true, false, true };
            yield return new object[] { 0xA8000116U, 0x2E80D42FU, true, false, true, false };
            yield return new object[] { 0x8C801CF2U, 0x8B711150U, false, false, true, true };
            yield return new object[] { 0x49800395U, 0x48816634U, false, false, true, true };
            yield return new object[] { 0x34800368U, 0x2E800341U, false, true, false, true };
            yield return new object[] { 0xB80000CEU, 0xB7005078U, false, false, true, true };
            yield return new object[] { 0x39800003U, 0xB300195BU, false, true, false, true };
            yield return new object[] { 0x33800008U, 0xB7000028U, false, true, false, true };
            yield return new object[] { 0xBF033649U, 0x35F38F19U, true, false, true, false };
            yield return new object[] { 0x58095C61U, 0xB0BD637DU, false, true, false, true };
            yield return new object[] { 0x6BB0F7CAU, 0x36013C4DU, true, false, true, false };
            yield return new object[] { 0x530001F8U, 0xD1000009U, false, true, false, true };
            yield return new object[] { 0xDD8E1313U, 0x30001D6CU, true, false, true, false };
            yield return new object[] { 0xB06FD858U, 0xA888673CU, true, false, true, false };
            yield return new object[] { 0xB80004B6U, 0xB700011AU, true, false, true, false };
            yield return new object[] { 0x2A807402U, 0x3180012EU, true, false, true, false };
            yield return new object[] { 0x180002F8U, 0x2E000002U, true, false, true, false };
            yield return new object[] { 0xCC801631U, 0xB180033BU, true, false, true, false };
            yield return new object[] { 0x0D80010EU, 0xBB800002U, false, true, false, true };
            yield return new object[] { 0x310000DCU, 0xB60002EEU, false, true, false, true };
            yield return new object[] { 0x07D3490CU, 0x2B0EF5D7U, true, false, true, false };
            yield return new object[] { 0xAF000001U, 0xAE000064U, false, false, true, true };
            yield return new object[] { 0xAB8002D0U, 0xB0800377U, false, true, false, true };
            yield return new object[] { 0xB6802125U, 0xEDA8258FU, false, true, false, true };
            yield return new object[] { 0xAC000001U, 0xAB0DD4BDU, false, true, false, true };
            yield return new object[] { 0x34011190U, 0x2A00159EU, false, true, false, true };
            yield return new object[] { 0xAD01FF37U, 0x37837CF9U, true, false, true, false };
            yield return new object[] { 0xB58001C6U, 0x2D000A26U, true, false, true, false };
        }

        [Theory]
        [MemberData(nameof(op_Comparison_TestData))]
        public static void op_Comparison(uint left, uint right, bool lessThan, bool greaterThan, bool lessThanOrEqual, bool greaterThanOrEqual)
        {
            Decimal32 l;
            Decimal32 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<uint, Decimal32>(left);
                r = Unsafe.BitCast<uint, Decimal32>(right);
            }
            Assert.Equal(lessThan, l < r);
            Assert.Equal(greaterThan, l > r);
            Assert.Equal(lessThanOrEqual, l <= r);
            Assert.Equal(greaterThanOrEqual, l >= r);
        }

        public static IEnumerable<object[]> op_Multiply_TestData()
        {
            yield return new object[] { 0xFC000000U, 0x32800001U, 0xFC000000U }; // NaN * 1 -> NaN
            yield return new object[] { 0x32800001U, 0xFC000000U, 0xFC000000U }; // 1 * NaN -> NaN
            yield return new object[] { 0xFC000000U, 0x78000000U, 0xFC000000U }; // NaN * +Inf -> NaN
            yield return new object[] { 0x78000000U, 0x32800000U, 0x7C000000U }; // +Inf * +0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x32800000U, 0x78000000U, 0x7C000000U }; // +0 * +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000U, 0x32800000U, 0x7C000000U }; // -Inf * +0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000U, 0xB2800000U, 0x7C000000U }; // +Inf * -0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000U, 0x32800001U, 0x78000000U }; // +Inf * 1 -> +Inf
            yield return new object[] { 0x78000000U, 0xB2800001U, 0xF8000000U }; // +Inf * -1 -> -Inf
            yield return new object[] { 0xF8000000U, 0x32800002U, 0xF8000000U }; // -Inf * 2 -> -Inf
            yield return new object[] { 0xF8000000U, 0xB2800002U, 0x78000000U }; // -Inf * -2 -> +Inf
            yield return new object[] { 0x78000000U, 0x78000000U, 0x78000000U }; // +Inf * +Inf -> +Inf
            yield return new object[] { 0x78000000U, 0xF8000000U, 0xF8000000U }; // +Inf * -Inf -> -Inf
            yield return new object[] { 0xF8000000U, 0xF8000000U, 0x78000000U }; // -Inf * -Inf -> +Inf
            yield return new object[] { 0x78000002U, 0x32800001U, 0x78000000U }; // non-canonical +Inf * 1 -> canonical +Inf
            yield return new object[] { 0x32800001U, 0xF8000005U, 0xF8000000U }; // 1 * non-canonical -Inf -> canonical -Inf
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U }; // +0 * +0 -> +0
            yield return new object[] { 0xB2800000U, 0xB2800000U, 0x32800000U }; // -0 * -0 -> +0
            yield return new object[] { 0x32800000U, 0xB2800000U, 0xB2800000U }; // +0 * -0 -> -0
            yield return new object[] { 0x32800001U, 0xB2800000U, 0xB2800000U }; // 1 * -0 -> -0
            yield return new object[] { 0xB2800001U, 0x32800000U, 0xB2800000U }; // -1 * +0 -> -0
            yield return new object[] { 0x35000000U, 0x34000000U, 0x36800000U }; // 0e5 * 0e3 -> 0e8 (preferred exp)
            yield return new object[] { 0x30000000U, 0x3280000CU, 0x30000000U }; // 0e-5 * 12 -> 0e-5 (preferred exp)
            yield return new object[] { 0x32800002U, 0x32800005U, 0x3280000AU }; // 2 * 5 -> 10 (exp 0, trailing zero retained)
            yield return new object[] { 0x32800002U, 0x32000005U, 0x3200000AU }; // 2 * 0.5 -> 1.0
            yield return new object[] { 0x3200000FU, 0x32800002U, 0x3200001EU }; // 1.5 * 2 -> 3.0
            yield return new object[] { 0x32000001U, 0x32000001U, 0x31800001U }; // 0.1 * 0.1 -> 0.01
            yield return new object[] { 0x3200000CU, 0x3200000CU, 0x31800090U }; // 1.2 * 1.2 -> 1.44
            yield return new object[] { 0xB2800003U, 0x32800007U, 0xB2800015U }; // -3 * 7 -> -21
            yield return new object[] { 0x3280000CU, 0x3280000CU, 0x32800090U }; // 12 * 12 -> 144
            yield return new object[] { 0x6CB8967FU, 0x6CB8967FU, 0x6D98967EU }; // all-nines squared (round)
            yield return new object[] { 0x2F945855U, 0x2F9B2071U, 0x2FA42B41U }; // full-precision * full-precision (round)
            yield return new object[] { 0x328F4240U, 0x328F4240U, 0x358F4240U }; // 10^(P-1) * 10^(P-1) (trailing zeros beyond precision)
            yield return new object[] { 0x77E95440U, 0x77E95440U, 0x78000000U }; // huge * huge -> +Inf (overflow)
            yield return new object[] { 0xF7E95440U, 0x77E95440U, 0xF8000000U }; // -huge * huge -> -Inf (overflow)
            yield return new object[] { 0x02800001U, 0x02800001U, 0x00000000U }; // tiny * tiny -> underflow
            yield return new object[] { 0x03000001U, 0x30000001U, 0x00800001U }; // small * small (subnormal-ish)
            yield return new object[] { 0x6618967FU, 0x6638967FU, 0x6078967EU }; // wide product just below min quantum (normal after single rounding)
            yield return new object[] { 0x65B8967FU, 0x65D8967FU, 0x00002710U }; // wide product deep in the subnormal range
            yield return new object[] { 0x60B8967FU, 0x60B8967FU, 0x00000000U }; // wide product underflow to zero/epsilon
            yield return new object[] { 0x5F800000U, 0x5F800005U, 0x5F800000U }; // zero * finite, preferred exponent far above max quantum (clamped)
            yield return new object[] { 0xDF800000U, 0x5F800005U, 0xDF800000U }; // -zero * finite, preferred exponent clamped (sign preserved)
            yield return new object[] { 0x33000000U, 0x5F800005U, 0x5F800000U }; // zero * finite, preferred exponent one above max quantum (clamped)
            yield return new object[] { 0x32800000U, 0x5F800005U, 0x5F800000U }; // zero * finite, preferred exponent exactly at max quantum (no clamp)
            yield return new object[] { 0x2F2C8C35U, 0x2A00002DU, 0x27940BE5U };
            yield return new object[] { 0xB8002104U, 0xB98043D6U, 0x4016657EU };
            yield return new object[] { 0xA8800010U, 0x34802213U, 0xAA822130U };
            yield return new object[] { 0x318496C5U, 0xA71C20DCU, 0xA8D497F0U };
            yield return new object[] { 0x2E830F1EU, 0xA9000005U, 0xA50F4B96U };
            yield return new object[] { 0xAD00006CU, 0xB7011BA9U, 0x31F7AB4CU };
            yield return new object[] { 0xAC000017U, 0x380B7DD1U, 0xB21A6E2EU };
            yield return new object[] { 0xBC800009U, 0xA600170BU, 0x3000CF63U };
            yield return new object[] { 0x1C8C3773U, 0x4C800FA6U, 0x3830F090U };
            yield return new object[] { 0xB2000007U, 0xEAD57BF3U, 0x2B68A390U };
            yield return new object[] { 0xBA000010U, 0x2F0ED152U, 0xB717B550U };
            yield return new object[] { 0x6A41D272U, 0xA8800006U, 0x9FCDE4ABU };
            yield return new object[] { 0xAC0000EBU, 0x28800027U, 0xA20023CDU };
            yield return new object[] { 0xAB8B81BBU, 0xB0000044U, 0x29CE3EF8U };
            yield return new object[] { 0x390001B3U, 0xB885B1AEU, 0xC018C4E8U };
            yield return new object[] { 0x3B800006U, 0x27007EF8U, 0x3002F9D0U };
            yield return new object[] { 0x27034AB4U, 0x3280024CU, 0x28135B18U };
            yield return new object[] { 0x3B800094U, 0x3685C05CU, 0x40551EEBU };
            yield return new object[] { 0xC0001DD4U, 0x330000DDU, 0xC099C004U };
            yield return new object[] { 0x378000FAU, 0x9A02AE5DU, 0x9FC30715U };
            yield return new object[] { 0x278014E4U, 0x3806111AU, 0x2EA071FDU };
            yield return new object[] { 0xB20ACE79U, 0x3204CA4CU, 0xB421ECD8U };
            yield return new object[] { 0xB98025B8U, 0xB2000002U, 0x39004B70U };
            yield return new object[] { 0xB780002BU, 0x3B80007DU, 0xC08014FFU };
            yield return new object[] { 0xDA81A30AU, 0x38002124U, 0xF8000000U };
            yield return new object[] { 0xB5800001U, 0x36000006U, 0xB9000006U };
            yield return new object[] { 0xB8800004U, 0x35297F01U, 0xBB909934U };
            yield return new object[] { 0xAF00252CU, 0xBF000006U, 0x3B80DF08U };
            yield return new object[] { 0x92EA6215U, 0x38800002U, 0x991546D1U };
            yield return new object[] { 0xAE800008U, 0xAE00009FU, 0x2A0004F8U };
            yield return new object[] { 0x2A0025A7U, 0x35001CE0U, 0x2D6CB89DU };
            yield return new object[] { 0x45800056U, 0x32000030U, 0x45001020U };
            yield return new object[] { 0x360DAA53U, 0xB20D6A8EU, 0xB87826E0U };
            yield return new object[] { 0xAF800202U, 0xC000857DU, 0x3D9ACD4CU };
            yield return new object[] { 0xE1000004U, 0x2D00003DU, 0x8007CED9U };
            yield return new object[] { 0xBF805674U, 0x6E377AE8U, 0xC821868CU };
            yield return new object[] { 0x2E0087F8U, 0x2F0E50D7U, 0x2CB1D493U };
            yield return new object[] { 0x32800061U, 0x4D80016BU, 0x4D80898BU };
            yield return new object[] { 0xB1FD9564U, 0x33800008U, 0xB3647783U };
            yield return new object[] { 0xA9000C89U, 0xC0000CD9U, 0x37101AD0U };
            yield return new object[] { 0x37001CE3U, 0x58095C61U, 0x5E453939U };
            yield return new object[] { 0x2E8018F2U, 0xB98002B6U, 0xB5C3A00CU };
            yield return new object[] { 0x400B2B74U, 0xAE0003ACU, 0xBCE8FEDCU };
            yield return new object[] { 0x2B000676U, 0xD1000009U, 0xC9803A26U };
            yield return new object[] { 0xDD8E1313U, 0x33325AAEU, 0xF8000000U };
            yield return new object[] { 0x3500008BU, 0x38800030U, 0x3B001A10U };
            yield return new object[] { 0x338DB8E1U, 0xB9000023U, 0xBAB00714U };
            yield return new object[] { 0xB700030FU, 0x2A807402U, 0xAFA37B69U };
            yield return new object[] { 0xA68542F3U, 0x35000005U, 0xA91A4EBFU };
            yield return new object[] { 0x261B9CA7U, 0xB7000005U, 0xEAAA0F43U };
            yield return new object[] { 0x33000007U, 0xB180033BU, 0xB200169DU };
            yield return new object[] { 0x0D80010EU, 0xBC000016U, 0x97001734U };
            yield return new object[] { 0x310000DCU, 0xAC0583C6U, 0xAB795304U };
            yield return new object[] { 0x297CCD10U, 0x2A000006U, 0x214AE170U };
            yield return new object[] { 0x15000001U, 0xA7010BBCU, 0x89810BBCU };
            yield return new object[] { 0xAB8002D0U, 0xAA84EC44U, 0x24A371EAU };
            yield return new object[] { 0xB4000180U, 0x38002093U, 0xB9B0DC80U };
            yield return new object[] { 0x2A015FAAU, 0x3A000006U, 0x31883DFCU };
            yield return new object[] { 0x388002C5U, 0x2A04F49DU, 0x31232278U };
            yield return new object[] { 0x35003DFEU, 0x35BB999DU, 0x3A5E95D5U };
        }

        [Theory]
        [MemberData(nameof(op_Multiply_TestData))]
        public static void op_Multiply(uint left, uint right, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Unsafe.BitCast<uint, Decimal32>(left) * Unsafe.BitCast<uint, Decimal32>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        public static IEnumerable<object[]> op_Division_TestData()
        {
            yield return new object[] { 0xFC000000U, 0x32800001U, 0xFC000000U }; // NaN / 1 -> NaN
            yield return new object[] { 0x32800001U, 0xFC000000U, 0xFC000000U }; // 1 / NaN -> NaN
            yield return new object[] { 0xFC000000U, 0x78000000U, 0xFC000000U }; // NaN / +Inf -> NaN
            yield return new object[] { 0x78000000U, 0x78000000U, 0x7C000000U }; // +Inf / +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000U, 0xF8000000U, 0x7C000000U }; // +Inf / -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000U, 0x78000000U, 0x7C000000U }; // -Inf / +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000U, 0xF8000000U, 0x7C000000U }; // -Inf / -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000U, 0x32800001U, 0x78000000U }; // +Inf / 1 -> +Inf
            yield return new object[] { 0x78000000U, 0xB2800001U, 0xF8000000U }; // +Inf / -1 -> -Inf
            yield return new object[] { 0xF8000000U, 0x32800002U, 0xF8000000U }; // -Inf / 2 -> -Inf
            yield return new object[] { 0xF8000000U, 0xB2800002U, 0x78000000U }; // -Inf / -2 -> +Inf
            yield return new object[] { 0x78000000U, 0x32800000U, 0x78000000U }; // +Inf / +0 -> +Inf
            yield return new object[] { 0xF8000000U, 0x32800000U, 0xF8000000U }; // -Inf / +0 -> -Inf
            yield return new object[] { 0x78000000U, 0xB2800000U, 0xF8000000U }; // +Inf / -0 -> -Inf
            yield return new object[] { 0x32800001U, 0x78000000U, 0x00000000U }; // 1 / +Inf -> +0 (Etiny)
            yield return new object[] { 0xB2800001U, 0x78000000U, 0x80000000U }; // -1 / +Inf -> -0 (Etiny)
            yield return new object[] { 0x32800005U, 0xF8000000U, 0x80000000U }; // 5 / -Inf -> -0 (Etiny)
            yield return new object[] { 0x37800005U, 0x78000000U, 0x00000000U }; // 5e10 / +Inf -> +0 (Etiny, dividend exp ignored)
            yield return new object[] { 0x32800000U, 0x78000000U, 0x00000000U }; // +0 / +Inf -> +0 (Etiny)
            yield return new object[] { 0xB2800000U, 0x78000000U, 0x80000000U }; // -0 / +Inf -> -0 (Etiny)
            yield return new object[] { 0x32800005U, 0x32800000U, 0x78000000U }; // 5 / +0 -> +Inf
            yield return new object[] { 0xB2800005U, 0x32800000U, 0xF8000000U }; // -5 / +0 -> -Inf
            yield return new object[] { 0x32800005U, 0xB2800000U, 0xF8000000U }; // 5 / -0 -> -Inf
            yield return new object[] { 0xB2800005U, 0xB2800000U, 0x78000000U }; // -5 / -0 -> +Inf
            yield return new object[] { 0x32800000U, 0x32800000U, 0x7C000000U }; // +0 / +0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xB2800000U, 0xB2800000U, 0x7C000000U }; // -0 / -0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x32800000U, 0xB2800000U, 0x7C000000U }; // +0 / -0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x32800000U, 0x32800005U, 0x32800000U }; // +0 / 5 -> +0 (ideal exp)
            yield return new object[] { 0xB2800000U, 0x32800005U, 0xB2800000U }; // -0 / 5 -> -0 (ideal exp, sign xor)
            yield return new object[] { 0x33800000U, 0x32800005U, 0x33800000U }; // 0e2 / 5 -> 0e2 (ideal exp)
            yield return new object[] { 0x32800000U, 0x34000005U, 0x31000000U }; // 0 / 5e3 -> 0e-3 (ideal exp)
            yield return new object[] { 0x35000000U, 0x30000005U, 0x37800000U }; // 0e5 / 5e-5 -> 0e10 (ideal exp)
            yield return new object[] { 0x5F800000U, 0x30000005U, 0x5F800000U }; // zero dividend, ideal exp far above max quantum (clamped)
            yield return new object[] { 0x32800001U, 0x32800002U, 0x32000005U }; // 1 / 2 -> 0.5 (exact)
            yield return new object[] { 0x32800001U, 0x32800008U, 0x3100007DU }; // 1 / 8 -> 0.125 (exact)
            yield return new object[] { 0x32800064U, 0x32800004U, 0x32800019U }; // 100 / 4 -> 25 (exact)
            yield return new object[] { 0x3280000AU, 0x32800002U, 0x32800005U }; // 10 / 2 -> 5 (exact)
            yield return new object[] { 0x32800006U, 0x32800003U, 0x32800002U }; // 6 / 3 -> 2 (exact)
            yield return new object[] { 0x32800005U, 0x32800005U, 0x32800001U }; // 5 / 5 -> 1 (exact)
            yield return new object[] { 0x31800064U, 0x32800004U, 0x31800019U }; // 1.00 / 4 -> 0.25 (exact, ideal exp preserved)
            yield return new object[] { 0x32800007U, 0x32800002U, 0x32000023U }; // 7 / 2 -> 3.5 (exact)
            yield return new object[] { 0xB280000FU, 0x32800004U, 0xB1800177U }; // -15 / 4 -> -3.75 (exact, sign)
            yield return new object[] { 0x32800001U, 0x32800003U, 0x2F32DCD5U }; // 1 / 3 -> repeating (round)
            yield return new object[] { 0x32800002U, 0x32800003U, 0x2F65B9ABU }; // 2 / 3 -> repeating (round)
            yield return new object[] { 0x328F4240U, 0x32800007U, 0x3215CC5BU }; // 1000000 / 7 (round)
            yield return new object[] { 0x3280000AU, 0x32800003U, 0x2FB2DCD5U }; // 10 / 3 -> repeating (round)
            yield return new object[] { 0x6CB8967FU, 0x32800007U, 0x3295CC5BU }; // all-nines / 7 (round)
            yield return new object[] { 0x32800001U, 0x6CB8967FU, 0x2C0F4240U }; // 1 / all-nines (round)
            yield return new object[] { 0x32800002U, 0x32800007U, 0x2F2B98B7U }; // 2 / 7 (round)
            yield return new object[] { 0x2F945855U, 0x2F9B2071U, 0x2F7270E1U }; // full-precision / full-precision (round)
            yield return new object[] { 0x6CB8967FU, 0x2F90F447U, 0x35800009U }; // all-nines / near-one full precision (round)
            yield return new object[] { 0x77E95440U, 0x30000001U, 0x78000000U }; // huge / tiny -> +Inf (overflow)
            yield return new object[] { 0xF7E95440U, 0x30000001U, 0xF8000000U }; // -huge / tiny -> -Inf (overflow)
            yield return new object[] { 0x02800001U, 0x35000001U, 0x00000001U }; // tiny / large -> underflow
            yield return new object[] { 0x32800001U, 0x5F000003U, 0x02B2DCD5U }; // 1 / huge -> tiny subnormal (round)
            yield return new object[] { 0x03000001U, 0x35000001U, 0x00800001U }; // small / large (subnormal-ish)
            yield return new object[] { 0x78000002U, 0x32800001U, 0x78000000U }; // non-canonical +Inf / 1 -> canonical +Inf
            yield return new object[] { 0x32800001U, 0xF8000005U, 0x80000000U }; // 1 / non-canonical -Inf -> canonical -0 (Etiny)
            yield return new object[] { 0x2F2C8C35U, 0x2A00002DU, 0x36E2FEAFU };
            yield return new object[] { 0xB8002104U, 0xB98043D6U, 0x2DCA43A5U };
            yield return new object[] { 0xA8800010U, 0x34802213U, 0xA21BFCF7U };
            yield return new object[] { 0x318496C5U, 0xA71C20DCU, 0xB998E4C6U };
            yield return new object[] { 0x2E830F1EU, 0xA9000005U, 0xB7861E3CU };
            yield return new object[] { 0xAD00006CU, 0xB7011BA9U, 0x2416B197U };
            yield return new object[] { 0xAC000017U, 0x380B7DD1U, 0xA12E99C7U };
            yield return new object[] { 0xBC800009U, 0xA600170BU, 0x449747B2U };
            yield return new object[] { 0x1C8C3773U, 0x4C800FA6U, 0x009E7EEAU };
            yield return new object[] { 0xB2000007U, 0xEAD57BF3U, 0x336D077CU };
            yield return new object[] { 0xBA000010U, 0x2F0ED152U, 0xB8192411U };
            yield return new object[] { 0x6A41D272U, 0xA8800006U, 0xB315A313U };
            yield return new object[] { 0xAC0000EBU, 0x28800027U, 0xB35BF1A9U };
            yield return new object[] { 0xAB8B81BBU, 0xB0000044U, 0x2D10EBF5U };
            yield return new object[] { 0x390001B3U, 0xB885B1AEU, 0xAE91C985U };
            yield return new object[] { 0x3B800006U, 0x27007EF8U, 0x421C2AA7U };
            yield return new object[] { 0x27034AB4U, 0x3280024CU, 0x2537FBB0U };
            yield return new object[] { 0x3B800094U, 0x3685C05CU, 0x32BBE9F9U };
            yield return new object[] { 0xC0001DD4U, 0x330000DDU, 0xBD34B8E4U };
            yield return new object[] { 0x378000FAU, 0x9A02AE5DU, 0xCB95B5D7U };
            yield return new object[] { 0x278014E4U, 0x3806111AU, 0x1E148643U };
            yield return new object[] { 0xB20ACE79U, 0x3204CA4CU, 0xAFA26C55U };
            yield return new object[] { 0xB98025B8U, 0xB2000002U, 0x3A0012DCU };
            yield return new object[] { 0xB780002BU, 0x3B80007DU, 0xAD000158U };
            yield return new object[] { 0xDA81A30AU, 0x38002124U, 0xD2934B2BU };
            yield return new object[] { 0xB5800001U, 0x36000006U, 0xAE996E6BU };
            yield return new object[] { 0xB8800004U, 0x35297F01U, 0xB0167191U };
            yield return new object[] { 0xAF00252CU, 0xBF000006U, 0x22800632U };
            yield return new object[] { 0x92EA6215U, 0x38800002U, 0x8CB5310AU };
            yield return new object[] { 0xAE800008U, 0xAE00009FU, 0x2F4CC617U };
            yield return new object[] { 0x2A0025A7U, 0x35001CE0U, 0x2493E5A9U };
            yield return new object[] { 0x45800056U, 0x32000030U, 0x431B56B3U };
            yield return new object[] { 0x360DAA53U, 0xB20D6A8EU, 0xB38F8AC7U };
            yield return new object[] { 0xAF800202U, 0xC000857DU, 0x1E16F36FU };
            yield return new object[] { 0xE1000004U, 0x2D00003DU, 0x8914FBCEU };
            yield return new object[] { 0xBF805674U, 0x6E377AE8U, 0xB5220489U };
            yield return new object[] { 0x2E0087F8U, 0x2F0E50D7U, 0x2DB89C87U };
            yield return new object[] { 0x32800061U, 0x4D80016BU, 0x1428C630U };
            yield return new object[] { 0xB1FD9564U, 0x33800008U, 0xB08FB2ACU };
            yield return new object[] { 0xA9000C89U, 0xC0000CD9U, 0x6614E05DU };
            yield return new object[] { 0x37001CE3U, 0x58095C61U, 0x0D9264B8U };
            yield return new object[] { 0x2E8018F2U, 0xB98002B6U, 0xE92C6841U };
            yield return new object[] { 0x400B2B74U, 0xAE0003ACU, 0xC2F6D3B7U };
            yield return new object[] { 0x2B000676U, 0xD1000009U, 0x8A9C0AD2U };
            yield return new object[] { 0xDD8E1313U, 0x33325AAEU, 0xD9AAA65CU };
            yield return new object[] { 0x3500008BU, 0x38800030U, 0x2C2C2FD9U };
            yield return new object[] { 0x338DB8E1U, 0xB9000023U, 0xAC83EBAEU };
            yield return new object[] { 0xB700030FU, 0x2A807402U, 0xBB283AFDU };
            yield return new object[] { 0xA68542F3U, 0x35000005U, 0xA38A85E6U };
            yield return new object[] { 0x261B9CA7U, 0xB7000005U, 0xA18585BBU };
            yield return new object[] { 0x33000007U, 0xB180033BU, 0xEBE127C9U };
            yield return new object[] { 0x0D80010EU, 0xBC000016U, 0x8192BA09U };
            yield return new object[] { 0x310000DCU, 0xAC0583C6U, 0xB2DCE222U };
            yield return new object[] { 0x297CCD10U, 0x2A000006U, 0x3194CCD8U };
            yield return new object[] { 0x15000001U, 0xA7010BBCU, 0x9B16433AU };
            yield return new object[] { 0xAB8002D0U, 0xAA84EC44U, 0x2F220D78U };
            yield return new object[] { 0xB4000180U, 0x38002093U, 0xAAC643C5U };
            yield return new object[] { 0x2A015FAAU, 0x3A000006U, 0x2196E511U };
            yield return new object[] { 0x388002C5U, 0x2A04F49DU, 0x3CA14FCDU };
            yield return new object[] { 0x35003DFEU, 0x35BB999DU, 0x2DBDFF39U };
        }

        [Theory]
        [MemberData(nameof(op_Division_TestData))]
        public static void op_Division(uint left, uint right, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Unsafe.BitCast<uint, Decimal32>(left) / Unsafe.BitCast<uint, Decimal32>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        public static IEnumerable<object[]> op_Increment_TestData()
        {
            yield return new object[] { 0xFC000000U, 0xFC000000U }; // NaN
            yield return new object[] { 0x78000000U, 0x78000000U }; // +Inf
            yield return new object[] { 0xF8000000U, 0xF8000000U }; // -Inf
            yield return new object[] { 0x78000002U, 0x78000000U }; // non-canonical +Inf (canonicalizes)
            yield return new object[] { 0x32800000U, 0x32800001U }; // +0 -> 1
            yield return new object[] { 0xB2800000U, 0x32800001U }; // -0 -> 1
            yield return new object[] { 0x35000000U, 0x32800001U }; // 0e5 (preferred exponent min(exp,0))
            yield return new object[] { 0x30000000U, 0x300186A0U }; // 0e-5
            yield return new object[] { 0x32800001U, 0x32800002U }; // 1 -> 2
            yield return new object[] { 0xB2800001U, 0x32800000U }; // -1 -> 0
            yield return new object[] { 0x32800002U, 0x32800003U }; // 2
            yield return new object[] { 0xB2800002U, 0xB2800001U }; // -2
            yield return new object[] { 0x3280000AU, 0x3280000BU }; // 10
            yield return new object[] { 0x32000005U, 0x3200000FU }; // 0.5 -> 1.5
            yield return new object[] { 0xB2000005U, 0x32000005U }; // -0.5
            yield return new object[] { 0x32000019U, 0x32000023U }; // 2.5
            yield return new object[] { 0x32000001U, 0x3200000BU }; // 0.1 -> 1.1
            yield return new object[] { 0x31800177U, 0x318001DBU }; // 3.75
            yield return new object[] { 0xB1800019U, 0x3180004BU }; // -0.25
            yield return new object[] { 0x32800009U, 0x3280000AU }; // 9 -> 10
            yield return new object[] { 0x6CB8967FU, 0x330F4240U }; // all-nines (overflows precision, rounds)
            yield return new object[] { 0x328F4240U, 0x328F4241U }; // 10^(P-1)
            yield return new object[] { 0x328F423FU, 0x328F4240U }; // (P-1)-nines
            yield return new object[] { 0x37000001U, 0x340F4240U }; // 1e(P+2) (1 below quantum, no visible change)
            yield return new object[] { 0x77E95440U, 0x77E95440U }; // near-max (1 negligible)
            yield return new object[] { 0xF7E95440U, 0xF7E95440U }; // near -max (1 negligible)
            yield return new object[] { 0x02800001U, 0x2F8F4240U }; // tiny positive subnormal (++ ~ 1)
            yield return new object[] { 0x82800001U, 0x2F8F4240U }; // tiny negative subnormal (++ ~ 1)
            yield return new object[] { 0x30000001U, 0x300186A1U }; // 1e-5
            yield return new object[] { 0x2F945855U, 0x2FA39A95U }; // 1.333... full precision
            yield return new object[] { 0x6BF8967FU, 0x3010C8E0U }; // 9.999... full precision (carry)
            yield return new object[] { 0x2F2C8C35U, 0x2F93B6ACU };
            yield return new object[] { 0x2A00002DU, 0x2F8F4240U };
            yield return new object[] { 0xB8002104U, 0xEDA0F7A0U };
            yield return new object[] { 0xB98043D6U, 0xB89A7F98U };
            yield return new object[] { 0xA8800010U, 0x2F8F4240U };
            yield return new object[] { 0x34802213U, 0x6CC51A38U };
            yield return new object[] { 0x318496C5U, 0x31849729U };
            yield return new object[] { 0xA71C20DCU, 0x2F8F4240U };
            yield return new object[] { 0x2E830F1EU, 0x2F8F4A15U };
            yield return new object[] { 0xA9000005U, 0x2F8F4240U };
            yield return new object[] { 0xAD00006CU, 0x2F8F4240U };
            yield return new object[] { 0xB7011BA9U, 0xB66ECE04U };
            yield return new object[] { 0xAC000017U, 0x2F8F4240U };
            yield return new object[] { 0x380B7DD1U, 0x37F2EA2AU };
            yield return new object[] { 0xBC800009U, 0xEE695440U };
            yield return new object[] { 0xA600170BU, 0x2F8F4240U };
            yield return new object[] { 0x1C8C3773U, 0x2F8F4240U };
            yield return new object[] { 0x4C800FA6U, 0x4B3D2070U };
            yield return new object[] { 0xB2000007U, 0x32000003U };
            yield return new object[] { 0xEAD57BF3U, 0x2F8F4240U };
            yield return new object[] { 0xBA000010U, 0xB7986A00U };
            yield return new object[] { 0x2F0ED152U, 0x2F90BD95U };
            yield return new object[] { 0x6A41D272U, 0x2F8F4240U };
            yield return new object[] { 0xA8800006U, 0x2F8F4240U };
            yield return new object[] { 0xAC0000EBU, 0x2F8F4240U };
            yield return new object[] { 0x28800027U, 0x2F8F4240U };
            yield return new object[] { 0xAB8B81BBU, 0x2F8F4240U };
            yield return new object[] { 0xB0000044U, 0x3001865CU };
            yield return new object[] { 0x390001B3U, 0x37426030U };
            yield return new object[] { 0xB885B1AEU, 0xB838F0CCU };
            yield return new object[] { 0x3B800006U, 0x38DB8D80U };
            yield return new object[] { 0x27007EF8U, 0x2F8F4240U };
            yield return new object[] { 0x27034AB4U, 0x2F8F4240U };
            yield return new object[] { 0x3280024CU, 0x3280024DU };
            yield return new object[] { 0x3B800094U, 0x39969540U };
            yield return new object[] { 0x3685C05CU, 0x36398398U };
            yield return new object[] { 0xC0001DD4U, 0xBEF48420U };
            yield return new object[] { 0x330000DDU, 0x328008A3U };
            yield return new object[] { 0x378000FAU, 0x35A625A0U };
            yield return new object[] { 0x9A02AE5DU, 0x2F8F4240U };
            yield return new object[] { 0x278014E4U, 0x2F8F4240U };
            yield return new object[] { 0x3806111AU, 0x37BCAB04U };
            yield return new object[] { 0xB20ACE79U, 0xB20ACE6FU };
            yield return new object[] { 0x3204CA4CU, 0x3204CA56U };
            yield return new object[] { 0xB98025B8U, 0xEE1356C0U };
            yield return new object[] { 0xB2000002U, 0x32000008U };
            yield return new object[] { 0xB780002BU, 0xB5419CE0U };
            yield return new object[] { 0x3B80007DU, 0x399312D0U };
            yield return new object[] { 0xDA81A30AU, 0xDA105E64U };
            yield return new object[] { 0x38002124U, 0x6DA174A0U };
            yield return new object[] { 0xB5800001U, 0xB28F423FU };
            yield return new object[] { 0x36000006U, 0x335B8D80U };
            yield return new object[] { 0xB8800004U, 0xB5BD0900U };
            yield return new object[] { 0x35297F01U, 0x35297F01U };
            yield return new object[] { 0xAF00252CU, 0x6BD87154U };
            yield return new object[] { 0xBF000006U, 0xBC5B8D80U };
            yield return new object[] { 0x92EA6215U, 0x2F8F4240U };
            yield return new object[] { 0x38800002U, 0x359E8480U };
            yield return new object[] { 0xAE800008U, 0x6BD8967FU };
            yield return new object[] { 0xAE00009FU, 0x6BD8967EU };
        }

        [Theory]
        [MemberData(nameof(op_Increment_TestData))]
        public static void op_Increment(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Unsafe.BitCast<uint, Decimal32>(value);
                result++;
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        public static IEnumerable<object[]> op_Decrement_TestData()
        {
            yield return new object[] { 0xFC000000U, 0xFC000000U }; // NaN
            yield return new object[] { 0x78000000U, 0x78000000U }; // +Inf
            yield return new object[] { 0xF8000000U, 0xF8000000U }; // -Inf
            yield return new object[] { 0x78000002U, 0x78000000U }; // non-canonical +Inf (canonicalizes)
            yield return new object[] { 0x32800000U, 0xB2800001U }; // +0 -> -1
            yield return new object[] { 0xB2800000U, 0xB2800001U }; // -0 -> -1
            yield return new object[] { 0x35000000U, 0xB2800001U }; // 0e5 (preferred exponent min(exp,0))
            yield return new object[] { 0x30000000U, 0xB00186A0U }; // 0e-5
            yield return new object[] { 0x32800001U, 0x32800000U }; // 1 -> 0
            yield return new object[] { 0xB2800001U, 0xB2800002U }; // -1 -> -2
            yield return new object[] { 0x32800002U, 0x32800001U }; // 2
            yield return new object[] { 0xB2800002U, 0xB2800003U }; // -2
            yield return new object[] { 0x3280000AU, 0x32800009U }; // 10
            yield return new object[] { 0x32000005U, 0xB2000005U }; // 0.5 -> -0.5
            yield return new object[] { 0xB2000005U, 0xB200000FU }; // -0.5
            yield return new object[] { 0x32000019U, 0x3200000FU }; // 2.5
            yield return new object[] { 0x32000001U, 0xB2000009U }; // 0.1 -> -0.9
            yield return new object[] { 0x31800177U, 0x31800113U }; // 3.75
            yield return new object[] { 0xB1800019U, 0xB180007DU }; // -0.25
            yield return new object[] { 0x32800009U, 0x32800008U }; // 9 -> 8
            yield return new object[] { 0x6CB8967FU, 0x6CB8967EU }; // all-nines (decrement in last place)
            yield return new object[] { 0x328F4240U, 0x328F423FU }; // 10^(P-1)
            yield return new object[] { 0x328F423FU, 0x328F423EU }; // (P-1)-nines
            yield return new object[] { 0x37000001U, 0x340F4240U }; // 1e(P+2) (1 below quantum, no visible change)
            yield return new object[] { 0x77E95440U, 0x77E95440U }; // near-max (1 negligible)
            yield return new object[] { 0xF7E95440U, 0xF7E95440U }; // near -max (1 negligible)
            yield return new object[] { 0x02800001U, 0xAF8F4240U }; // tiny positive subnormal (-- ~ -1)
            yield return new object[] { 0x82800001U, 0xAF8F4240U }; // tiny negative subnormal (-- ~ -1)
            yield return new object[] { 0x30000001U, 0xB001869FU }; // 1e-5
            yield return new object[] { 0x2F945855U, 0x2F851615U }; // 1.333... full precision
            yield return new object[] { 0x6BF8967FU, 0x6BE9543FU }; // 9.999... full precision
            yield return new object[] { 0x2F2C8C35U, 0xAF6C0A4BU };
            yield return new object[] { 0x2A00002DU, 0xAF8F4240U };
            yield return new object[] { 0xB8002104U, 0xEDA0F7A0U };
            yield return new object[] { 0xB98043D6U, 0xB89A7F98U };
            yield return new object[] { 0xA8800010U, 0xAF8F4240U };
            yield return new object[] { 0x34802213U, 0x6CC51A38U };
            yield return new object[] { 0x318496C5U, 0x31849661U };
            yield return new object[] { 0xA71C20DCU, 0xAF8F4240U };
            yield return new object[] { 0x2E830F1EU, 0xEBD84830U };
            yield return new object[] { 0xA9000005U, 0xAF8F4240U };
            yield return new object[] { 0xAD00006CU, 0xAF8F4240U };
            yield return new object[] { 0xB7011BA9U, 0xB66ECE04U };
            yield return new object[] { 0xAC000017U, 0xAF8F4240U };
            yield return new object[] { 0x380B7DD1U, 0x37F2EA2AU };
            yield return new object[] { 0xBC800009U, 0xEE695440U };
            yield return new object[] { 0xA600170BU, 0xAF8F4240U };
            yield return new object[] { 0x1C8C3773U, 0xAF8F4240U };
            yield return new object[] { 0x4C800FA6U, 0x4B3D2070U };
            yield return new object[] { 0xB2000007U, 0xB2000011U };
            yield return new object[] { 0xEAD57BF3U, 0xAF8F4240U };
            yield return new object[] { 0xBA000010U, 0xB7986A00U };
            yield return new object[] { 0x2F0ED152U, 0xEBC9C52EU };
            yield return new object[] { 0x6A41D272U, 0xAF8F4240U };
            yield return new object[] { 0xA8800006U, 0xAF8F4240U };
            yield return new object[] { 0xAC0000EBU, 0xAF8F4240U };
            yield return new object[] { 0x28800027U, 0xAF8F4240U };
            yield return new object[] { 0xAB8B81BBU, 0xAF8F4240U };
            yield return new object[] { 0xB0000044U, 0xB00186E4U };
            yield return new object[] { 0x390001B3U, 0x37426030U };
            yield return new object[] { 0xB885B1AEU, 0xB838F0CCU };
            yield return new object[] { 0x3B800006U, 0x38DB8D80U };
            yield return new object[] { 0x27007EF8U, 0xAF8F4240U };
            yield return new object[] { 0x27034AB4U, 0xAF8F4240U };
            yield return new object[] { 0x3280024CU, 0x3280024BU };
            yield return new object[] { 0x3B800094U, 0x39969540U };
            yield return new object[] { 0x3685C05CU, 0x36398398U };
            yield return new object[] { 0xC0001DD4U, 0xBEF48420U };
            yield return new object[] { 0x330000DDU, 0x328008A1U };
            yield return new object[] { 0x378000FAU, 0x35A625A0U };
            yield return new object[] { 0x9A02AE5DU, 0xAF8F4240U };
            yield return new object[] { 0x278014E4U, 0xAF8F4240U };
            yield return new object[] { 0x3806111AU, 0x37BCAB04U };
            yield return new object[] { 0xB20ACE79U, 0xB20ACE83U };
            yield return new object[] { 0x3204CA4CU, 0x3204CA42U };
            yield return new object[] { 0xB98025B8U, 0xEE1356C0U };
            yield return new object[] { 0xB2000002U, 0xB200000CU };
            yield return new object[] { 0xB780002BU, 0xB5419CE0U };
            yield return new object[] { 0x3B80007DU, 0x399312D0U };
            yield return new object[] { 0xDA81A30AU, 0xDA105E64U };
            yield return new object[] { 0x38002124U, 0x6DA174A0U };
            yield return new object[] { 0xB5800001U, 0xB28F4241U };
            yield return new object[] { 0x36000006U, 0x335B8D80U };
            yield return new object[] { 0xB8800004U, 0xB5BD0900U };
            yield return new object[] { 0x35297F01U, 0x35297F01U };
            yield return new object[] { 0xAF00252CU, 0xAF8F45F8U };
            yield return new object[] { 0xBF000006U, 0xBC5B8D80U };
            yield return new object[] { 0x92EA6215U, 0xAF8F4240U };
            yield return new object[] { 0x38800002U, 0x359E8480U };
            yield return new object[] { 0xAE800008U, 0xAF8F4240U };
            yield return new object[] { 0xAE00009FU, 0xAF8F4240U };
        }

        [Theory]
        [MemberData(nameof(op_Decrement_TestData))]
        public static void op_Decrement(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Unsafe.BitCast<uint, Decimal32>(value);
                result--;
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        public static IEnumerable<object[]> TryParsePartial_TestData()
        {
            NumberStyles style = NumberStyles.Float;

            // Trailing invalid characters after a valid number
            yield return new object[] { "123abc", style, CultureInfo.InvariantCulture, Decimal32.Parse("123", CultureInfo.InvariantCulture), 3 };
            yield return new object[] { "12.5xyz", style, CultureInfo.InvariantCulture, Decimal32.Parse("12.5", CultureInfo.InvariantCulture), 4 };
            yield return new object[] { "+7e2!!", style, CultureInfo.InvariantCulture, Decimal32.Parse("7e2", CultureInfo.InvariantCulture), 4 };
            yield return new object[] { "-8.0#", style, CultureInfo.InvariantCulture, Decimal32.Parse("-8.0", CultureInfo.InvariantCulture), 4 };

            // No trailing invalid characters
            yield return new object[] { "123", style, CultureInfo.InvariantCulture, Decimal32.Parse("123", CultureInfo.InvariantCulture), 3 };

            // Special values with trailing invalid characters
            yield return new object[] { "Infinityabc", style, CultureInfo.InvariantCulture, Decimal32.PositiveInfinity, 8 };
            yield return new object[] { "-Infinityxyz", style, CultureInfo.InvariantCulture, Decimal32.NegativeInfinity, 9 };
            yield return new object[] { "NaNabc", style, CultureInfo.InvariantCulture, Decimal32.NaN, 3 };

            // Special values always consume surrounding whitespace (independent of AllowLeadingWhite/AllowTrailingWhite) before stopping on the first non-whitespace invalid character
            yield return new object[] { "Infinity   ", style, CultureInfo.InvariantCulture, Decimal32.PositiveInfinity, 11 };
            yield return new object[] { "Infinity  x", style, CultureInfo.InvariantCulture, Decimal32.PositiveInfinity, 10 };
            yield return new object[] { "+Infinity  x", style, CultureInfo.InvariantCulture, Decimal32.PositiveInfinity, 11 };
            yield return new object[] { "-Infinity  x", style, CultureInfo.InvariantCulture, Decimal32.NegativeInfinity, 11 };
            yield return new object[] { "NaN  x", style, CultureInfo.InvariantCulture, Decimal32.NaN, 5 };

            // AllowTrailingWhite has no effect on special values; the surrounding whitespace is still consumed
            yield return new object[] { "Infinity  x", (NumberStyles.Float & ~NumberStyles.AllowTrailingWhite), CultureInfo.InvariantCulture, Decimal32.PositiveInfinity, 10 };
        }

        [Theory]
        [MemberData(nameof(TryParsePartial_TestData))]
        public static void TryParsePartial(string value, NumberStyles style, IFormatProvider provider, Decimal32 expected, int expectedCharsConsumed)
        {
            Assert.True(Decimal32.TryParsePartial(value, style, provider, out Decimal32 result, out int charsConsumed));
            Assert.Equal(expected, result);
            Assert.Equal(expectedCharsConsumed, charsConsumed);

            Assert.True(Decimal32.TryParsePartial(value.AsSpan(), style, provider, out result, out charsConsumed));
            Assert.Equal(expected, result);
            Assert.Equal(expectedCharsConsumed, charsConsumed);

            byte[] utf8Bytes = System.Text.Encoding.UTF8.GetBytes(value);
            Assert.True(Decimal32.TryParsePartial(utf8Bytes.AsSpan(), style, provider, out result, out int bytesConsumed));
            Assert.Equal(expected, result);
            Assert.Equal(expectedCharsConsumed, bytesConsumed);
        }

        public static IEnumerable<object[]> TryParsePartial_Invalid_TestData()
        {
            NumberStyles style = NumberStyles.Float;

            yield return new object[] { "", style, CultureInfo.InvariantCulture };
            yield return new object[] { "abc", style, CultureInfo.InvariantCulture };
            yield return new object[] { ".abc", style, CultureInfo.InvariantCulture };
        }

        [Theory]
        [MemberData(nameof(TryParsePartial_Invalid_TestData))]
        public static void TryParsePartial_Invalid(string value, NumberStyles style, IFormatProvider provider)
        {
            Assert.False(Decimal32.TryParsePartial(value, style, provider, out Decimal32 result, out int charsConsumed));
            Assert.Equal(0, charsConsumed);

            Assert.False(Decimal32.TryParsePartial(value.AsSpan(), style, provider, out result, out charsConsumed));
            Assert.Equal(0, charsConsumed);

            byte[] utf8Bytes = System.Text.Encoding.UTF8.GetBytes(value);
            Assert.False(Decimal32.TryParsePartial(utf8Bytes.AsSpan(), style, provider, out result, out int bytesConsumed));
            Assert.Equal(0, bytesConsumed);
        }

        [Theory]
        [InlineData(0x32800000U, 0x00000001U)] // +0 -> +MINFP
        [InlineData(0xB2800000U, 0x00000001U)] // -0 -> +MINFP
        [InlineData(0x32800001U, 0x2F8F4241U)] // 1 -> 1.000001
        [InlineData(0xB2800001U, 0xEBD8967FU)] // -1 -> -0.9999999
        [InlineData(0x77F8967FU, 0x78000000U)] // +MAXFP -> +Infinity
        [InlineData(0xF7F8967FU, 0xF7F8967EU)] // -MAXFP steps toward zero
        [InlineData(0x00000001U, 0x00000002U)] // +MINFP
        [InlineData(0x80000001U, 0x80000000U)] // -MINFP -> -0
        [InlineData(0x6BF8967FU, 0x300F4240U)] // coefficient carry
        [InlineData(0x78000000U, 0x78000000U)] // +Infinity
        [InlineData(0xF8000000U, 0xF7F8967FU)] // -Infinity -> -MAXFP
        [InlineData(0xFC000000U, 0xFC000000U)] // NaN
        [InlineData(0x7E001234U, 0x7C001234U)] // signaling NaN canonicalized
        [InlineData(0x7C0FFFFFU, 0x7C000000U)] // out-of-range NaN payload canonicalized
        public static void BitIncrementTest(uint bits, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.BitIncrement(Unsafe.BitCast<uint, Decimal32>(bits))));
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x80000001U)] // +0 -> -MINFP
        [InlineData(0xB2800000U, 0x80000001U)] // -0 -> -MINFP
        [InlineData(0x32800001U, 0x6BD8967FU)] // 1 -> 0.9999999
        [InlineData(0xB2800001U, 0xAF8F4241U)] // -1 -> -1.000001
        [InlineData(0x77F8967FU, 0x77F8967EU)] // +MAXFP steps toward zero
        [InlineData(0xF7F8967FU, 0xF8000000U)] // -MAXFP -> -Infinity
        [InlineData(0x00000001U, 0x00000000U)] // +MINFP -> +0
        [InlineData(0x80000001U, 0x80000002U)] // -MINFP
        [InlineData(0x6BF8967FU, 0x6BF8967EU)] // normal step
        [InlineData(0x78000000U, 0x77F8967FU)] // +Infinity -> +MAXFP
        [InlineData(0xF8000000U, 0xF8000000U)] // -Infinity
        [InlineData(0xFC000000U, 0xFC000000U)] // NaN
        [InlineData(0x7E001234U, 0x7C001234U)] // signaling NaN canonicalized
        [InlineData(0x7C0FFFFFU, 0x7C000000U)] // out-of-range NaN payload canonicalized
        public static void BitDecrementTest(uint bits, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.BitDecrement(Unsafe.BitCast<uint, Decimal32>(bits))));
            }
        }

        [Theory]
        [InlineData(0x32800001U, 0)] // 1
        [InlineData(0x35000001U, 5)] // 1e5
        [InlineData(0x3292D687U, 6)] // 1234567
        [InlineData(0x30000389U, -3)] // 9.05e-3
        [InlineData(0x3280002AU, 1)] // 42
        [InlineData(0x03000001U, -95)] // 1e-95
        [InlineData(0x35800001U, 6)] // 1e6
        [InlineData(0x32800000U, int.MinValue)] // +0
        [InlineData(0xB2800000U, int.MinValue)] // -0
        [InlineData(0xFC000000U, int.MaxValue)] // NaN
        [InlineData(0x78000000U, int.MaxValue)] // +Infinity
        [InlineData(0xF8000000U, int.MaxValue)] // -Infinity
        public static void ILogBTest(uint bits, int expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Decimal32.ILogB(Unsafe.BitCast<uint, Decimal32>(bits)));
            }
        }

        [Theory]
        [InlineData(0x3280007BU, 0, 0x3280007BU)] // 123 scaleB 0
        [InlineData(0x3280007BU, 2, 0x3380007BU)] // 123 scaleB 2
        [InlineData(0x3280007BU, -2, 0x3180007BU)] // 123 scaleB -2
        [InlineData(0x32800001U, 7, 0x36000001U)] // absorb into coefficient
        [InlineData(0x32800009U, 90, 0x5F800009U)] // absorb at max quantum
        [InlineData(0x32800001U, 106, 0x78000000U)] // overflow -> +Infinity
        [InlineData(0xB2800001U, 106, 0xF8000000U)] // overflow -> -Infinity
        [InlineData(0x00000000U, -50, 0x00000000U)] // deep underflow -> +0
        [InlineData(0x0000000FU, -1, 0x00000002U)] // gradual underflow, tie -> even (up)
        [InlineData(0x00000019U, -1, 0x00000002U)] // gradual underflow, tie -> even (stay)
        [InlineData(0x0000000EU, -1, 0x00000001U)] // gradual underflow, rounds down
        [InlineData(0x32800000U, 5, 0x35000000U)] // +0
        [InlineData(0xB2800000U, 5, 0xB5000000U)] // -0
        [InlineData(0xFC000000U, 5, 0xFC000000U)] // NaN
        [InlineData(0x78000000U, 5, 0x78000000U)] // +Infinity
        [InlineData(0xF8000000U, 5, 0xF8000000U)] // -Infinity
        [InlineData(0x7E001234U, 5, 0x7C001234U)] // signaling NaN canonicalized
        [InlineData(0x7C0FFFFFU, 5, 0x7C000000U)] // out-of-range NaN payload canonicalized
        public static void ScaleBTest(uint bits, int n, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.ScaleB(Unsafe.BitCast<uint, Decimal32>(bits), n)));
            }
        }

        [Theory]
        [InlineData(0x32800003U, 0x32800002U, 0xB2800001U)] // 3 rem 2 = -1 (quotient rounds up to even 2)
        [InlineData(0x32800005U, 0x32800002U, 0x32800001U)] // 5 rem 2 = 1 (quotient 2, exact half stays)
        [InlineData(0x32800007U, 0x32800002U, 0xB2800001U)] // 7 rem 2 = -1 (quotient rounds up to even 4)
        [InlineData(0x3280000BU, 0x32800004U, 0xB2800001U)] // 11 rem 4 = -1 (nearest multiple 12)
        [InlineData(0xB280000BU, 0x32800004U, 0x32800001U)] // -11 rem 4 = 1 (sign flips)
        [InlineData(0x3280000AU, 0x32800003U, 0x32800001U)] // 10 rem 3 = 1
        [InlineData(0x32800009U, 0x32800003U, 0x32800000U)] // 9 rem 3 = +0 (exact multiple)
        [InlineData(0xB2800009U, 0x32800003U, 0xB2800000U)] // -9 rem 3 = -0
        [InlineData(0x3280002AU, 0x78000000U, 0x3280002AU)] // finite rem +Infinity = finite
        [InlineData(0xB280002AU, 0xF8000000U, 0xB280002AU)] // -finite rem -Infinity = -finite
        [InlineData(0x32800005U, 0x32800000U, 0x7C000000U)] // x rem 0 = NaN
        [InlineData(0x78000000U, 0x32800005U, 0x7C000000U)] // +Infinity rem finite = NaN
        [InlineData(0xFC000000U, 0x32800005U, 0xFC000000U)] // NaN rem finite = NaN
        [InlineData(0x32800005U, 0xFC000000U, 0xFC000000U)] // finite rem NaN = NaN
        [InlineData(0x7E001234U, 0x32800005U, 0x7C001234U)] // signaling NaN operand quieted
        [InlineData(0x32800005U, 0x7C0FFFFFU, 0x7C000000U)] // out-of-range NaN payload cleared
        [InlineData(0x2A800000U, 0x78000000U, 0x2A800000U)]
        [InlineData(0xF8000000U, 0x28800184U, 0x7C000000U)]
        [InlineData(0x19804DB0U, 0x953FA8A2U, 0x1503D67EU)]
        [InlineData(0x8C015A31U, 0x3F000001U, 0x8C015A31U)]
        [InlineData(0xFC000000U, 0x18014D75U, 0xFC000000U)]
        [InlineData(0x07000185U, 0xF8000000U, 0x07000185U)]
        [InlineData(0xC2801E5DU, 0x9B801D8DU, 0x1B800A91U)]
        [InlineData(0x28910D0DU, 0xFC000000U, 0xFC000000U)]
        [InlineData(0x2F847E9CU, 0x95800000U, 0x7C000000U)]
        [InlineData(0x8D000008U, 0xC7000286U, 0x8D000008U)]
        [InlineData(0xB85EB066U, 0xFC000000U, 0xFC000000U)]
        [InlineData(0xB6800330U, 0x2B800003U, 0xAB800000U)]
        [InlineData(0x5307ABF5U, 0x2287FB3AU, 0xA2825F88U)]
        [InlineData(0x5A800002U, 0x2D800004U, 0x2D800000U)]
        [InlineData(0xFC000000U, 0xC200219DU, 0xFC000000U)]
        [InlineData(0x8200772EU, 0x4F000000U, 0x7C000000U)]
        [InlineData(0x36807027U, 0x90802417U, 0x108000FDU)]
        [InlineData(0xA680AC17U, 0x14000000U, 0x7C000000U)]
        [InlineData(0x3E800000U, 0x9380B36AU, 0x13800000U)]
        [InlineData(0xFC000000U, 0x91811563U, 0xFC000000U)]
        [InlineData(0xFC000000U, 0x5D6828A0U, 0xFC000000U)]
        [InlineData(0xFC000000U, 0xBD800004U, 0xFC000000U)]
        [InlineData(0x0E000000U, 0x9A00A259U, 0x0E000000U)]
        [InlineData(0x2D800000U, 0xF8000000U, 0x2D800000U)]
        [InlineData(0x98000248U, 0x59000000U, 0x7C000000U)]
        [InlineData(0x4A000005U, 0xA5000000U, 0x7C000000U)]
        [InlineData(0xC80114EEU, 0x88000000U, 0x7C000000U)]
        [InlineData(0xBC00BDADU, 0x8E000427U, 0x8E000024U)]
        [InlineData(0x3380395AU, 0x540129BFU, 0x3380395AU)]
        [InlineData(0xFC000000U, 0x81000C50U, 0xFC000000U)]
        [InlineData(0xDB0767EFU, 0x86817D0EU, 0x06808DFEU)]
        [InlineData(0x9E000000U, 0x5B083365U, 0x9E000000U)]
        [InlineData(0x3C000008U, 0x3D9DCC91U, 0x3C000008U)]
        [InlineData(0x140005A9U, 0xB8800000U, 0x7C000000U)]
        [InlineData(0x5D00003DU, 0x2E80001CU, 0xAE80000CU)]
        [InlineData(0x04005659U, 0xC66EF60AU, 0x04005659U)]
        public static void Ieee754RemainderTest(uint left, uint right, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Decimal32.Ieee754Remainder(Unsafe.BitCast<uint, Decimal32>(left), Unsafe.BitCast<uint, Decimal32>(right));
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [Theory]
        [InlineData(0x32800004U, 0x32800002U)] // sqrt(4) = 2
        [InlineData(0x32800009U, 0x32800003U)] // sqrt(9) = 3
        [InlineData(0x32800064U, 0x3280000AU)] // sqrt(100) = 10
        [InlineData(0x33800004U, 0x33000002U)] // sqrt(4E2) = 2E1 (even exponent halves)
        [InlineData(0x30800009U, 0x31800003U)] // sqrt(9E-4) = 3E-2
        [InlineData(0x32800001U, 0x32800001U)] // sqrt(1) = 1
        [InlineData(0x32800002U, 0x2F959446U)] // sqrt(2) = 1.414214 (inexact, rounded)
        [InlineData(0x32800000U, 0x32800000U)] // sqrt(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // sqrt(-0) = -0 (sign preserved)
        [InlineData(0x35000000U, 0x33800000U)] // sqrt(0E5) = 0E2 (preferred exponent floor(5/2))
        [InlineData(0xB2800004U, 0x7C000000U)] // sqrt(-4) = NaN (invalid)
        [InlineData(0x78000000U, 0x78000000U)] // sqrt(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x7C000000U)] // sqrt(-Infinity) = NaN (invalid)
        [InlineData(0xFC000000U, 0xFC000000U)] // sqrt(NaN) = NaN
        [InlineData(0xFC001234U, 0xFC001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void SqrtTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Sqrt(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800001U)] // exp(+0) = 1
        [InlineData(0xB2800000U, 0x32800001U)] // exp(-0) = 1
        [InlineData(0x78000000U, 0x78000000U)] // exp(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x32800000U)] // exp(-Infinity) = +0
        [InlineData(0x7C000000U, 0x7C000000U)] // exp(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC000000U, 0xFC000000U)] // exp(-NaN) = -NaN (sign preserved)
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void ExpTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Exp(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.5)]
        [InlineData(2.5)]
        [InlineData(-3.25)]
        [InlineData(10.0)]
        [InlineData(-7.5)]
        public static void ExpAccuracyTest(double input)
        {
            // Decimal32 evaluates exp in the binary128 engine, so the result matches double.Exp
            // to within the format's seven significant digits.
            double expected = double.Exp(input);
            double actual = (double)Decimal32.Exp((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(expected), $"exp({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800001U)] // exp10(+0) = 1
        [InlineData(0xB2800000U, 0x32800001U)] // exp10(-0) = 1
        [InlineData(0x78000000U, 0x78000000U)] // exp10(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x32800000U)] // exp10(-Infinity) = +0
        [InlineData(0x7C000000U, 0x7C000000U)] // exp10(NaN) = NaN
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void Exp10Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Exp10(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.5)]
        [InlineData(2.5)]
        [InlineData(-3.25)]
        public static void Exp10AccuracyTest(double input)
        {
            double expected = double.Exp10(input);
            double actual = (double)Decimal32.Exp10((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(expected), $"exp10({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800001U)] // exp2(+0) = 1
        [InlineData(0xB2800000U, 0x32800001U)] // exp2(-0) = 1
        [InlineData(0x78000000U, 0x78000000U)] // exp2(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x32800000U)] // exp2(-Infinity) = +0
        [InlineData(0x7C000000U, 0x7C000000U)] // exp2(NaN) = NaN
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void Exp2Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Exp2(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.5)]
        [InlineData(2.5)]
        [InlineData(-3.25)]
        public static void Exp2AccuracyTest(double input)
        {
            double expected = double.Exp2(input);
            double actual = (double)Decimal32.Exp2((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(expected), $"exp2({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // expm1(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // expm1(-0) = -0 (sign preserved)
        [InlineData(0x78000000U, 0x78000000U)] // expm1(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0xB2800001U)] // expm1(-Infinity) = -1
        [InlineData(0x7C000000U, 0x7C000000U)] // expm1(NaN) = NaN
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void ExpM1Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.ExpM1(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.5)]
        [InlineData(2.5)]
        [InlineData(-3.25)]
        public static void ExpM1AccuracyTest(double input)
        {
            double expected = double.ExpM1(input);
            double actual = (double)Decimal32.ExpM1((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(expected), $"expm1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // exp2m1(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // exp2m1(-0) = -0 (sign preserved)
        [InlineData(0x78000000U, 0x78000000U)] // exp2m1(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0xB2800001U)] // exp2m1(-Infinity) = -1
        [InlineData(0x7C000000U, 0x7C000000U)] // exp2m1(NaN) = NaN
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void Exp2M1Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Exp2M1(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.5)]
        [InlineData(2.5)]
        [InlineData(-3.25)]
        public static void Exp2M1AccuracyTest(double input)
        {
            double expected = double.Exp2M1(input);
            double actual = (double)Decimal32.Exp2M1((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(expected), $"exp2m1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // exp10m1(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // exp10m1(-0) = -0 (sign preserved)
        [InlineData(0x78000000U, 0x78000000U)] // exp10m1(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0xB2800001U)] // exp10m1(-Infinity) = -1
        [InlineData(0x7C000000U, 0x7C000000U)] // exp10m1(NaN) = NaN
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void Exp10M1Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Exp10M1(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.5)]
        [InlineData(2.5)]
        [InlineData(-3.25)]
        public static void Exp10M1AccuracyTest(double input)
        {
            double expected = double.Exp10M1(input);
            double actual = (double)Decimal32.Exp10M1((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(expected), $"exp10m1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0xF8000000U)] // log(+0) = -Infinity
        [InlineData(0xB2800000U, 0xF8000000U)] // log(-0) = -Infinity
        [InlineData(0x32800001U, 0x32800000U)] // log(1) = +0
        [InlineData(0x78000000U, 0x78000000U)] // log(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x7C000000U)] // log(-Infinity) = NaN
        [InlineData(0xB2800001U, 0x7C000000U)] // log(-1) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // log(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC000000U, 0xFC000000U)] // log(-NaN) = -NaN (sign preserved)
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void LogTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Log(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(2.0)]
        [InlineData(0.5)]
        [InlineData(2.5)]
        [InlineData(100.0)]
        [InlineData(0.001)]
        public static void LogAccuracyTest(double input)
        {
            // Decimal32 evaluates log in the binary128 engine, so the result matches double.Log
            // to within the format's seven significant digits.
            double expected = double.Log(input);
            double actual = (double)Decimal32.Log((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x7C000000U, 0x32800002U, 0x7C000000U)] // log(NaN, 2) = NaN
        [InlineData(0x32800002U, 0x7C000000U, 0x7C000000U)] // log(2, NaN) = NaN
        [InlineData(0x32800002U, 0x32800001U, 0x7C000000U)] // log(2, 1) = NaN (base 1)
        [InlineData(0x310003E8U, 0x32000005U, 0xB2800000U)] // log(1.000, 0.5) = -0
        public static void LogNewBaseTest(uint value, uint newBase, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Log(Unsafe.BitCast<uint, Decimal32>(value), Unsafe.BitCast<uint, Decimal32>(newBase))));
            }
        }

        [Theory]
        [InlineData("8", "2", "3.000000")]
        [InlineData("100", "10", "2.000000")]
        [InlineData("2.5", "3", "0.8340437671464697300975132933358795420083467265341692611822354509568071")]
        [InlineData("1.000001", "0.9999999", "-9.99999450000357499733708545573573529")]
        public static void LogNewBaseAccuracyTest(string input, string newBase, string oracle)
        {
            Decimal32 actual = Decimal32.Log(Decimal32.Parse(input, CultureInfo.InvariantCulture),
                Decimal32.Parse(newBase, CultureInfo.InvariantCulture));
            Decimal32 expected = Decimal32.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(actual),
                    Unsafe.BitCast<Decimal32, uint>(expected), recordedUlp: 0, limit: 1);
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0xF8000000U)] // log2(+0) = -Infinity
        [InlineData(0xB2800000U, 0xF8000000U)] // log2(-0) = -Infinity
        [InlineData(0x32800001U, 0x32800000U)] // log2(1) = +0
        [InlineData(0x78000000U, 0x78000000U)] // log2(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x7C000000U)] // log2(-Infinity) = NaN
        [InlineData(0xB2800001U, 0x7C000000U)] // log2(-1) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // log2(NaN) = NaN
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void Log2Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Log2(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(2.0)]
        [InlineData(0.5)]
        [InlineData(8.0)]
        [InlineData(0.001)]
        public static void Log2AccuracyTest(double input)
        {
            double expected = double.Log2(input);
            double actual = (double)Decimal32.Log2((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log2({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0xF8000000U)] // log10(+0) = -Infinity
        [InlineData(0xB2800000U, 0xF8000000U)] // log10(-0) = -Infinity
        [InlineData(0x32800001U, 0x32800000U)] // log10(1) = +0
        [InlineData(0x78000000U, 0x78000000U)] // log10(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x7C000000U)] // log10(-Infinity) = NaN
        [InlineData(0xB2800001U, 0x7C000000U)] // log10(-1) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // log10(NaN) = NaN
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void Log10Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Log10(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(10.0)]
        [InlineData(0.5)]
        [InlineData(1000.0)]
        [InlineData(0.001)]
        public static void Log10AccuracyTest(double input)
        {
            double expected = double.Log10(input);
            double actual = (double)Decimal32.Log10((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log10({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // logP1(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // logP1(-0) = -0 (sign preserved)
        [InlineData(0xB2800001U, 0xF8000000U)] // logP1(-1) = -Infinity
        [InlineData(0xB2800002U, 0x7C000000U)] // logP1(-2) = NaN
        [InlineData(0x78000000U, 0x78000000U)] // logP1(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x7C000000U)] // logP1(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // logP1(NaN) = NaN
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared
        public static void LogP1Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.LogP1(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(-0.5)]
        [InlineData(2.5)]
        [InlineData(1e-6)]
        public static void LogP1AccuracyTest(double input)
        {
            double expected = double.LogP1(input);
            double actual = (double)Decimal32.LogP1((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"logP1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // log2P1(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // log2P1(-0) = -0 (sign preserved)
        [InlineData(0xB2800001U, 0xF8000000U)] // log2P1(-1) = -Infinity
        [InlineData(0xB2800002U, 0x7C000000U)] // log2P1(-2) = NaN
        [InlineData(0x78000000U, 0x78000000U)] // log2P1(+Infinity) = +Infinity
        [InlineData(0x7C000000U, 0x7C000000U)] // log2P1(NaN) = NaN
        public static void Log2P1Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Log2P1(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(-0.5)]
        [InlineData(7.0)]
        [InlineData(1e-6)]
        public static void Log2P1AccuracyTest(double input)
        {
            double expected = double.Log2P1(input);
            double actual = (double)Decimal32.Log2P1((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log2P1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // log10P1(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // log10P1(-0) = -0 (sign preserved)
        [InlineData(0xB2800001U, 0xF8000000U)] // log10P1(-1) = -Infinity
        [InlineData(0xB2800002U, 0x7C000000U)] // log10P1(-2) = NaN
        [InlineData(0x78000000U, 0x78000000U)] // log10P1(+Infinity) = +Infinity
        [InlineData(0x7C000000U, 0x7C000000U)] // log10P1(NaN) = NaN
        public static void Log10P1Test(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Log10P1(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(-0.5)]
        [InlineData(9.0)]
        [InlineData(1e-6)]
        public static void Log10P1AccuracyTest(double input)
        {
            double expected = double.Log10P1(input);
            double actual = (double)Decimal32.Log10P1((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log10P1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x7C000000U, 0x7C000000U)] // cbrt(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        [InlineData(0x78000000U, 0x78000000U)] // cbrt(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0xF8000000U)] // cbrt(-Infinity) = -Infinity
        [InlineData(0x32800000U, 0x32800000U)] // cbrt(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // cbrt(-0) = -0
        public static void CbrtTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Cbrt(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(8.0)]
        [InlineData(-8.0)]
        [InlineData(27.0)]
        [InlineData(0.125)]
        [InlineData(2.0)]
        [InlineData(-2.0)]
        [InlineData(1000000.0)]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.5)]
        public static void CbrtAccuracyTest(double input)
        {
            // Decimal32 evaluates cbrt in the binary128 engine, so the result matches double.Cbrt
            // to within the format's seven significant digits.
            double expected = double.Cbrt(input);
            double actual = (double)Decimal32.Cbrt((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"cbrt({input}): expected {expected}, got {actual}");
        }

        // The near-tie inputs are the significands whose exact product sits closest to a rounding
        // boundary, which is where carrying the constant to fewer digits would decide the result
        // differently; the expected values were computed independently at several hundred digits.
        [Theory]
        [InlineData(0x7C000000U, 0x7C000000U)] // NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload
        [InlineData(0x78000000U, 0x78000000U)] // +Infinity
        [InlineData(0xF8000000U, 0xF8000000U)] // -Infinity
        [InlineData(0x32800000U, 0x2A000000U)] // +0
        [InlineData(0xB2800000U, 0xAA000000U)] // -0
        [InlineData(0x32800001U, 0x2E9AA1B1U)] // 1
        [InlineData(0xB2800001U, 0xAE9AA1B1U)] // -1
        [InlineData(0x328000B4U, 0x2FAFEFD9U)] // 180
        [InlineData(0x3280005AU, 0x2F97F7ECU)] // 90
        [InlineData(0x77F8967FU, 0x5F1AA1B1U)] // MaxValue
        [InlineData(0xF7F8967FU, 0xDF1AA1B1U)] // MinValue
        [InlineData(0x00000001U, 0x00000000U)] // Epsilon
        [InlineData(0x80000001U, 0x80000000U)] // -Epsilon
        [InlineData(0x000F4240U, 0x0000442DU)] // MinNormal
        [InlineData(0x32E53CFFU, 0x3211AB5EU)] // near tie 6634751
        [InlineData(0x00E53CFFU, 0x0011AB5EU)] // near tie 6634751 subnormal
        [InlineData(0x32C8BD57U, 0x31FEF45EU)] // near tie 4767063
        [InlineData(0x00C8BD57U, 0x000CB209U)] // near tie 4767063 subnormal
        [InlineData(0x32AA4456U, 0x31C9C50CU)] // near tie 2770006
        [InlineData(0x00AA4456U, 0x00076081U)] // near tie 2770006 subnormal
        [InlineData(0x32CFC6FBU, 0x6C6B3CD3U)] // near tie 5228283
        [InlineData(0x00CFC6FBU, 0x000DEC7CU)] // near tie 5228283 subnormal
        [InlineData(0x6CA4F64DU, 0x321734CEU)] // near tie 8713805
        [InlineData(0x6024F64DU, 0x001734CEU)] // near tie 8713805 subnormal
        [InlineData(0x32F8F270U, 0x32151BF7U)] // near tie 7926384
        [InlineData(0x00F8F270U, 0x00151BF7U)] // near tie 7926384 subnormal
        public static void DegreesToRadiansTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.DegreesToRadians(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        // The near-tie inputs are the significands whose exact product sits closest to a rounding
        // boundary, which is where carrying the constant to fewer digits would decide the result
        // differently; the expected values were computed independently at several hundred digits.
        [Theory]
        [InlineData(0x7C000000U, 0x7C000000U)] // NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload
        [InlineData(0x78000000U, 0x78000000U)] // +Infinity
        [InlineData(0xF8000000U, 0xF8000000U)] // -Infinity
        [InlineData(0x32800000U, 0x2B800000U)] // +0
        [InlineData(0xB2800000U, 0xAB800000U)] // -0
        [InlineData(0x32800001U, 0x30576D2AU)] // 1
        [InlineData(0xB2800001U, 0xB0576D2AU)] // -1
        [InlineData(0x328000B4U, 0x318FBC9CU)] // 180
        [InlineData(0x3280005AU, 0x314EAF0CU)] // 90
        [InlineData(0x77F8967FU, 0x78000000U)] // MaxValue
        [InlineData(0xF7F8967FU, 0xF8000000U)] // MinValue
        [InlineData(0x00000001U, 0x00000039U)] // Epsilon
        [InlineData(0x80000001U, 0x80000039U)] // -Epsilon
        [InlineData(0x000F4240U, 0x00D76D2AU)] // MinNormal
        [InlineData(0x32E53CFFU, 0x33BA0158U)] // near tie 6634751
        [InlineData(0x00E53CFFU, 0x01BA0158U)] // near tie 6634751 subnormal
        [InlineData(0x32C8BD57U, 0x33A9AD3EU)] // near tie 4767063
        [InlineData(0x00C8BD57U, 0x01A9AD3EU)] // near tie 4767063 subnormal
        [InlineData(0x32AA4456U, 0x33983799U)] // near tie 2770006
        [InlineData(0x00AA4456U, 0x01983799U)] // near tie 2770006 subnormal
        [InlineData(0x32CFC6FBU, 0x33ADB581U)] // near tie 5228283
        [InlineData(0x00CFC6FBU, 0x01ADB581U)] // near tie 5228283 subnormal
        [InlineData(0x6CA4F64DU, 0x33CC2E82U)] // near tie 8713805
        [InlineData(0x6024F64DU, 0x01CC2E82U)] // near tie 8713805 subnormal
        [InlineData(0x32F8F270U, 0x33C54C2CU)] // near tie 7926384
        [InlineData(0x00F8F270U, 0x01C54C2CU)] // near tie 7926384 subnormal
        public static void RadiansToDegreesTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.RadiansToDegrees(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0x7C000000U, 0x78000000U, 0x78000000U)] // hypot(NaN, +Infinity) = +Infinity
        [InlineData(0x78000000U, 0x7C000000U, 0x78000000U)] // hypot(+Infinity, NaN) = +Infinity
        [InlineData(0xF8000000U, 0x32800002U, 0x78000000U)] // hypot(-Infinity, 2) = +Infinity
        [InlineData(0x7C000000U, 0x32800002U, 0x7C000000U)] // hypot(NaN, 2) = NaN
        [InlineData(0x32800002U, 0x7C000000U, 0x7C000000U)] // hypot(2, NaN) = NaN
        [InlineData(0x7C001234U, 0x32800002U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0x32800002U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        [InlineData(0x32800000U, 0x32800000U, 0x32800000U)] // hypot(+0, +0) = +0
        [InlineData(0xB2800003U, 0x32800000U, 0x32800003U)] // hypot(-3, +0) = 3
        [InlineData(0x32800000U, 0xB2800004U, 0x32800004U)] // hypot(+0, -4) = 4
        public static void HypotTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Hypot(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        [Theory]
        [InlineData(3.0, 4.0)]
        [InlineData(5.0, 12.0)]
        [InlineData(-8.0, 15.0)]
        [InlineData(1.0, 1.0)]
        [InlineData(0.5, 0.25)]
        [InlineData(1000.0, 0.001)]
        [InlineData(2.5, -6.5)]
        public static void HypotAccuracyTest(double x, double y)
        {
            // Decimal32 evaluates hypot in the binary128 engine, so the result matches double.Hypot
            // to within the format's seven significant digits.
            double expected = double.Hypot(x, y);
            double actual = (double)Decimal32.Hypot((Decimal32)x, (Decimal32)y);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"hypot({x}, {y}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x7C001234U, 5, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 5, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        [InlineData(0x32800008U, 0, 0x7C000000U)] // rootn(x, 0) = NaN
        [InlineData(0x78000000U, 5, 0x78000000U)] // rootn(+Infinity, odd > 0) = +Infinity
        [InlineData(0x78000000U, 4, 0x78000000U)] // rootn(+Infinity, even > 0) = +Infinity
        [InlineData(0x78000000U, -5, 0x32800000U)] // rootn(+Infinity, n < 0) = +0
        [InlineData(0xF8000000U, 5, 0xF8000000U)] // rootn(-Infinity, odd > 0) = -Infinity
        [InlineData(0xF8000000U, 4, 0x7C000000U)] // rootn(-Infinity, even > 0) = NaN
        [InlineData(0xF8000000U, -5, 0xB2800000U)] // rootn(-Infinity, odd < 0) = -0
        [InlineData(0x32800000U, 5, 0x32800000U)] // rootn(+0, odd > 0) = +0
        [InlineData(0xB2800000U, 5, 0xB2800000U)] // rootn(-0, odd > 0) = -0
        [InlineData(0xB2800000U, 4, 0x32800000U)] // rootn(-0, even > 0) = +0
        [InlineData(0x32800000U, -5, 0x78000000U)] // rootn(+0, n < 0) = +Infinity
        [InlineData(0xB2800000U, -5, 0xF8000000U)] // rootn(-0, odd < 0) = -Infinity
        [InlineData(0xB2800004U, 2, 0x7C000000U)] // rootn(-4, even) = NaN
        [InlineData(0x30801B58U, 1, 0x2F6ACFC0U)] // rootn(0.7000, 1) uses the full-precision cohort
        [InlineData(0xB0801B58U, 1, 0xAF6ACFC0U)] // rootn(-0.7000, 1) uses the full-precision cohort
        [InlineData(0x02800001U, 1, 0x000186A0U)] // subnormal padding stops at the minimum quantum
        public static void RootNTest(uint value, int n, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.RootN(Unsafe.BitCast<uint, Decimal32>(value), n)));
            }
        }

        [Theory]
        [InlineData(8.0, 3)]
        [InlineData(-8.0, 3)]
        [InlineData(27.0, 3)]
        [InlineData(16.0, 4)]
        [InlineData(32.0, 5)]
        [InlineData(1000.0, 3)]
        [InlineData(2.0, 2)]
        [InlineData(0.5, 2)]
        [InlineData(2.0, -2)]
        [InlineData(8.0, -3)]
        [InlineData(2.0, int.MinValue)]
        public static void RootNAccuracyTest(double input, int n)
        {
            // Decimal32 evaluates rootn in the binary128 engine, so the result matches double.RootN
            // to within the format's seven significant digits.
            double expected = double.RootN(input, n);
            double actual = (double)Decimal32.RootN((Decimal32)input, n);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"rootn({input}, {n}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x7C000000U, 0x32800000U, 0x32800001U)] // pow(NaN, +0) = 1
        [InlineData(0x32800002U, 0x32800000U, 0x32800001U)] // pow(2, +0) = 1
        [InlineData(0x32800002U, 0xB2800000U, 0x32800001U)] // pow(2, -0) = 1
        [InlineData(0x32800001U, 0x7C000000U, 0x32800001U)] // pow(1, NaN) = 1
        [InlineData(0x32800001U, 0x78000000U, 0x32800001U)] // pow(1, +Infinity) = 1
        [InlineData(0x7C000000U, 0x32800002U, 0x7C000000U)] // pow(NaN, 2) = NaN
        [InlineData(0x32800002U, 0x7C000000U, 0x7C000000U)] // pow(2, NaN) = NaN
        [InlineData(0x7C001234U, 0x32800002U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0x32800002U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        [InlineData(0x32800002U, 0x78000000U, 0x78000000U)] // pow(2, +Infinity) = +Infinity (|x| > 1)
        [InlineData(0x32800002U, 0xF8000000U, 0x32800000U)] // pow(2, -Infinity) = +0
        [InlineData(0xB2800001U, 0x78000000U, 0x32800001U)] // pow(-1, +Infinity) = 1 (|x| == 1)
        [InlineData(0x78000000U, 0x32800002U, 0x78000000U)] // pow(+Infinity, 2) = +Infinity
        [InlineData(0x78000000U, 0xB2800002U, 0x32800000U)] // pow(+Infinity, -2) = +0
        [InlineData(0xF8000000U, 0x32800003U, 0xF8000000U)] // pow(-Infinity, 3) = -Infinity (odd)
        [InlineData(0xF8000000U, 0x32800002U, 0x78000000U)] // pow(-Infinity, 2) = +Infinity (even)
        [InlineData(0xF8000000U, 0xB2800003U, 0xB2800000U)] // pow(-Infinity, -3) = -0 (odd, y < 0)
        [InlineData(0x32800000U, 0x32800002U, 0x32800000U)] // pow(+0, 2) = +0
        [InlineData(0x32800000U, 0xB2800002U, 0x78000000U)] // pow(+0, -2) = +Infinity
        [InlineData(0xB2800000U, 0x32800003U, 0xB2800000U)] // pow(-0, 3) = -0 (odd)
        [InlineData(0xB2800000U, 0x32800002U, 0x32800000U)] // pow(-0, 2) = +0 (even)
        [InlineData(0xB2800000U, 0xB2800003U, 0xF8000000U)] // pow(-0, -3) = -Infinity (odd, y < 0)
        public static void PowTest(uint value, uint exponent, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Pow(Unsafe.BitCast<uint, Decimal32>(value), Unsafe.BitCast<uint, Decimal32>(exponent))));
            }
        }

        [Theory]
        [InlineData(2.0, 10.0)]
        [InlineData(3.0, 4.0)]
        [InlineData(10.0, 3.0)]
        [InlineData(2.5, 2.0)]
        [InlineData(0.5, 3.0)]
        [InlineData(-2.0, 3.0)]  // negative base, odd integer exponent -> negative result
        [InlineData(-2.0, 2.0)]  // negative base, even integer exponent -> positive result
        [InlineData(9.0, 0.5)]   // fractional exponent (square root)
        public static void PowAccuracyTest(double x, double y)
        {
            // Decimal32 evaluates pow in the binary128 engine, so the result matches double.Pow
            // to within the format's seven significant digits.
            double expected = double.Pow(x, y);
            double actual = (double)Decimal32.Pow((Decimal32)x, (Decimal32)y);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"pow({x}, {y}): expected {expected}, got {actual}");
        }

        [Fact]
        public static void PowNegativeBaseNonIntegerReturnsNaN()
        {
            Assert.True(Decimal32.IsNaN(Decimal32.Pow((Decimal32)(-2.0), (Decimal32)0.5)));
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // sin(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // sin(-0) = -0
        [InlineData(0x78000000U, 0x7C000000U)] // sin(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // sin(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // sin(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void SinTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Sin(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(-0.5)]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(2.5)]
        [InlineData(-3.25)]
        [InlineData(-0.1)] // negative, |x| < 0.5: exercises the small-argument quadrant sign
        [InlineData(-0.25)]
        public static void SinAccuracyTest(double input)
        {
            // Decimal32 evaluates sin in the binary128 engine, so the result matches double.Sin
            // to within the format's seven significant digits.
            double expected = double.Sin(input);
            double actual = (double)Decimal32.Sin((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"sin({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData("1E40", -0.56963340095363633, -0.82189889190702392, 0.69306992205809574)]
        [InlineData("1E90", -0.99479016529684782, 0.10194374443128025, -9.7582266655648565)]
        [InlineData("9.999999E96", 0.55325709151476501, 0.83301055856971161, 0.6641657609535149)] // near max Decimal32
        [InlineData("1.234567E3", 0.078830984737409664, -0.99688799563708775, -0.079077072933384687)] // negative exponent, |x| >= 1
        public static void TrigLargeArgumentTest(string value, double expectedSin, double expectedCos, double expectedTan)
        {
            // Large arguments no longer convert to binary128 exactly, so the range reduction runs in the
            // decimal domain. Verify (through binary64) that sin/cos/tan reduce mod 2*pi at any magnitude.
            Decimal32 x = Decimal32.Parse(value, CultureInfo.InvariantCulture);
            AssertClose(expectedSin, (double)Decimal32.Sin(x), value, "sin");
            AssertClose(expectedCos, (double)Decimal32.Cos(x), value, "cos");
            AssertClose(expectedTan, (double)Decimal32.Tan(x), value, "tan");

            static void AssertClose(double expected, double actual, string value, string fn)
                => Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"{fn}({value}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800001U)] // cos(+0) = 1
        [InlineData(0xB2800000U, 0x32800001U)] // cos(-0) = 1
        [InlineData(0x78000000U, 0x7C000000U)] // cos(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // cos(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // cos(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void CosTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Cos(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(-0.5)]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(2.5)]
        [InlineData(-3.25)]
        [InlineData(-0.3)]
        [InlineData(-0.1)]
        public static void CosAccuracyTest(double input)
        {
            // Decimal32 evaluates cos in the binary128 engine.
            double expected = double.Cos(input);
            double actual = (double)Decimal32.Cos((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"cos({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // tan(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // tan(-0) = -0
        [InlineData(0x78000000U, 0x7C000000U)] // tan(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // tan(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // tan(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void TanTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Tan(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(-0.5)]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.25)]
        [InlineData(-0.75)]
        [InlineData(-0.2)]
        [InlineData(-0.1)]
        public static void TanAccuracyTest(double input)
        {
            // Decimal32 evaluates tan in the binary128 engine.
            double expected = double.Tan(input);
            double actual = (double)Decimal32.Tan((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"tan({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U, 0x32800001U)] // sincos(+0) = (+0, 1)
        [InlineData(0xB2800000U, 0xB2800000U, 0x32800001U)] // sincos(-0) = (-0, 1)
        [InlineData(0x78000000U, 0x7C000000U, 0x7C000000U)] // sincos(+Infinity) = (NaN, NaN)
        [InlineData(0x7C000000U, 0x7C000000U, 0x7C000000U)] // sincos(NaN) = (NaN, NaN)
        public static void SinCosTest(uint value, uint expectedSin, uint expectedCos)
        {
            // SAFETY: To be audited
            unsafe
            {
                (Decimal32 sin, Decimal32 cos) = Decimal32.SinCos(Unsafe.BitCast<uint, Decimal32>(value));
                Assert.Equal(expectedSin, Unsafe.BitCast<Decimal32, uint>(sin));
                Assert.Equal(expectedCos, Unsafe.BitCast<Decimal32, uint>(cos));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(-1.0)]
        [InlineData(2.5)]
        [InlineData(-0.1)]
        public static void SinCosAccuracyTest(double input)
        {
            (Decimal32 sin, Decimal32 cos) = Decimal32.SinCos((Decimal32)input);
            Assert.True(double.Abs((double)sin - double.Sin(input)) <= 5e-7 * double.Abs(double.MaxMagnitude(double.Sin(input), 1.0)), $"sincos({input}).Sin");
            Assert.True(double.Abs((double)cos - double.Cos(input)) <= 5e-7 * double.Abs(double.MaxMagnitude(double.Cos(input), 1.0)), $"sincos({input}).Cos");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // atan(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // atan(-0) = -0
        [InlineData(0x7C000000U, 0x7C000000U)] // atan(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void AtanTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Atan(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(-0.5)]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(2.5)]
        [InlineData(-3.25)]
        [InlineData(double.PositiveInfinity)] // atan(+Infinity) = +pi/2
        [InlineData(double.NegativeInfinity)] // atan(-Infinity) = -pi/2
        public static void AtanAccuracyTest(double input)
        {
            // Decimal32 evaluates atan in the binary128 engine.
            double expected = double.Atan(input);
            double actual = (double)Decimal32.Atan((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"atan({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // asin(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // asin(-0) = -0
        [InlineData(0x32800002U, 0x7C000000U)] // asin(2) is outside [-1, 1] -> NaN
        [InlineData(0xB2800002U, 0x7C000000U)] // asin(-2) is outside [-1, 1] -> NaN
        [InlineData(0x78000000U, 0x7C000000U)] // asin(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // asin(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // asin(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void AsinTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Asin(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(-0.5)]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.25)]
        [InlineData(-0.75)]
        public static void AsinAccuracyTest(double input)
        {
            // Decimal32 evaluates asin in the binary128 engine.
            double expected = double.Asin(input);
            double actual = (double)Decimal32.Asin((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"asin({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800002U, 0x7C000000U)] // acos(2) is outside [-1, 1] -> NaN
        [InlineData(0x78000000U, 0x7C000000U)] // acos(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // acos(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // acos(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void AcosTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Acos(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(-0.5)]
        [InlineData(1.0)]
        [InlineData(-1.0)]
        [InlineData(0.25)]
        [InlineData(-0.75)]
        public static void AcosAccuracyTest(double input)
        {
            // Decimal32 evaluates acos in the binary128 engine.
            double expected = double.Acos(input);
            double actual = (double)Decimal32.Acos((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"acos({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800001U, 0x32800000U)] // atan2(+0, +1) = +0
        [InlineData(0xB2800000U, 0x32800001U, 0xB2800000U)] // atan2(-0, +1) = -0
        [InlineData(0x7C000000U, 0x32800001U, 0x7C000000U)] // atan2(NaN, x) = NaN
        [InlineData(0x32800001U, 0x7C000000U, 0x7C000000U)] // atan2(y, NaN) = NaN
        [InlineData(0x7C001234U, 0x32800001U, 0x7C001234U)] // NaN payload preserved
        public static void Atan2Test(uint y, uint x, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Atan2(Unsafe.BitCast<uint, Decimal32>(y), Unsafe.BitCast<uint, Decimal32>(x))));
            }
        }

        [Theory]
        [InlineData(1.0, 1.0)]
        [InlineData(-1.0, 1.0)]
        [InlineData(1.0, -1.0)]
        [InlineData(-1.0, -1.0)]
        [InlineData(0.5, 2.0)]
        [InlineData(1.0, 0.0)]
        [InlineData(-1.0, 0.0)]
        [InlineData(0.0, -1.0)]
        [InlineData(double.PositiveInfinity, 1.0)]
        [InlineData(double.PositiveInfinity, double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity, double.NegativeInfinity)]
        public static void Atan2AccuracyTest(double y, double x)
        {
            // Decimal32 evaluates atan2 in the binary128 engine.
            double expected = double.Atan2(y, x);
            double actual = (double)Decimal32.Atan2((Decimal32)y, (Decimal32)x);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"atan2({y}, {x}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // sinPi(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // sinPi(-0) = -0
        [InlineData(0x78000000U, 0x7C000000U)] // sinPi(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // sinPi(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // sinPi(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void SinPiTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.SinPi(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0, false)] // sinPi(1) = +0 (sign of x)
        [InlineData(-1.0, true)] // sinPi(-1) = -0
        [InlineData(2.0, false)] // sinPi(2) = +0
        public static void SinPiIntegerTest(double input, bool negative)
        {
            // Integer arguments land exactly on a zero of sinPi; the result is a zero with the sign of x.
            // The exact zero is verified independent of the decimal cohort the engine selects.
            double actual = (double)Decimal32.SinPi((Decimal32)input);
            Assert.Equal(0.0, actual);
            Assert.Equal(negative, double.IsNegative(actual));
        }

        [Theory]
        [InlineData("0.25", "0.707106781186547524400844362104849039284835938")]
        [InlineData("-0.75", "-0.707106781186547524400844362104849039284835938")]
        [InlineData("2.25", "0.707106781186547524400844362104849039284835938")]
        [InlineData("0.1", "0.309016994374947424102293417182819058860154590")]
        [InlineData("-2.75", "-0.707106781186547524400844362104849039284835938")]
        [InlineData("1234.567", "0.977929339830721821623106314809873749321959736")]
        [InlineData("0.5", "1.00000000000000000000000000000000000000000000")]
        [InlineData("-0.5", "-1.00000000000000000000000000000000000000000000")]
        public static void SinPiAccuracyTest(string input, string oracle)
        {
            // The engine evaluates in software binary128, so the result is compared to a high-precision oracle --
            // the true value rounded to Decimal32 by the independently tested parser -- in decimal ULPs. The
            // default limit is below 1 ULP, so it pins the correctly-rounded result.
            Decimal32 actual = Decimal32.SinPi(Decimal32.Parse(input, CultureInfo.InvariantCulture));
            Decimal32 expected = Decimal32.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(actual),
                    Unsafe.BitCast<Decimal32, uint>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800001U)] // cosPi(+0) = 1
        [InlineData(0xB2800000U, 0x32800001U)] // cosPi(-0) = 1
        [InlineData(0x78000000U, 0x7C000000U)] // cosPi(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // cosPi(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // cosPi(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void CosPiTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.CosPi(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0, -1.0)] // cosPi(1) = -1
        [InlineData(2.0, 1.0)]  // cosPi(2) = 1
        [InlineData(0.5, 0.0)]  // cosPi(0.5) = 0
        public static void CosPiExactTest(double input, double expected)
        {
            // The exact value is verified independent of the decimal cohort the engine selects.
            Assert.Equal(expected, (double)Decimal32.CosPi((Decimal32)input));
        }

        [Theory]
        [InlineData(0.5)]
        [InlineData(-0.5)]
        [InlineData(1.5)]
        [InlineData(-1.5)]
        public static void CosPiHalfIntegerReturnsPositiveZero(double input)
        {
            // cosPi at a half-integer is +0; comparing through double hides the sign, so check the raw sign bit.
            Decimal32 cosPi = Decimal32.CosPi((Decimal32)input);
            Assert.Equal(0.0, (double)cosPi);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0U, Unsafe.BitCast<Decimal32, uint>(cosPi) >> 31);

                (Decimal32 _, Decimal32 cos) = Decimal32.SinCosPi((Decimal32)input);
                Assert.Equal(0.0, (double)cos);
                Assert.Equal(0U, Unsafe.BitCast<Decimal32, uint>(cos) >> 31);
            }
        }

        [Theory]
        [InlineData("0.25", "0.707106781186547524400844362104849039284835938")]
        [InlineData("-0.75", "-0.707106781186547524400844362104849039284835938")]
        [InlineData("2.25", "0.707106781186547524400844362104849039284835938")]
        [InlineData("0.1", "0.951056516295153572116439333379382143405698634")]
        [InlineData("1234.567", "-0.208935890402411702274907259384464393664923236")]
        [InlineData("0.4999999", "0.000000314159265358974156133484288383422682765979151")]
        public static void CosPiAccuracyTest(string input, string oracle)
        {
            Decimal32 actual = Decimal32.CosPi(Decimal32.Parse(input, CultureInfo.InvariantCulture));
            Decimal32 expected = Decimal32.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(actual),
                    Unsafe.BitCast<Decimal32, uint>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // tanPi(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // tanPi(-0) = -0
        [InlineData(0x78000000U, 0x7C000000U)] // tanPi(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // tanPi(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // tanPi(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void TanPiTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.TanPi(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Fact]
        public static void TanPiPoleTest()
        {
            // Half-integer arguments are poles; tanPi returns a signed infinity matching sinPi's sign.
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x78000000U, Unsafe.BitCast<Decimal32, uint>(Decimal32.TanPi((Decimal32)0.5)));
                Assert.Equal(0xF8000000U, Unsafe.BitCast<Decimal32, uint>(Decimal32.TanPi((Decimal32)1.5)));
            }
        }

        [Theory]
        [InlineData("0.125", "0.414213562373095048801688724209698078569671875")]
        [InlineData("-0.375", "-2.41421356237309504880168872420969807856967188")]
        [InlineData("0.1", "0.324919696232906326155871412215134464954903472")]
        [InlineData("0.499", "318.308838985550445921686695436921420182774937")]
        [InlineData("0", "0.0")]
        [InlineData("1", "-0")] // tanPi(odd integer) = -0 (sin=+0, cos=-1)
        [InlineData("2", "0.0")]
        public static void TanPiAccuracyTest(string input, string oracle)
        {
            Decimal32 actual = Decimal32.TanPi(Decimal32.Parse(input, CultureInfo.InvariantCulture));
            Decimal32 expected = Decimal32.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(actual),
                    Unsafe.BitCast<Decimal32, uint>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U, 0x32800001U)] // sinCosPi(+0) = (+0, 1)
        [InlineData(0xB2800000U, 0xB2800000U, 0x32800001U)] // sinCosPi(-0) = (-0, 1)
        [InlineData(0x78000000U, 0x7C000000U, 0x7C000000U)] // sinCosPi(+Infinity) = (NaN, NaN)
        [InlineData(0x7C000000U, 0x7C000000U, 0x7C000000U)] // sinCosPi(NaN) = (NaN, NaN)
        public static void SinCosPiTest(uint value, uint expectedSin, uint expectedCos)
        {
            // SAFETY: To be audited
            unsafe
            {
                (Decimal32 sin, Decimal32 cos) = Decimal32.SinCosPi(Unsafe.BitCast<uint, Decimal32>(value));
                Assert.Equal(expectedSin, Unsafe.BitCast<Decimal32, uint>(sin));
                Assert.Equal(expectedCos, Unsafe.BitCast<Decimal32, uint>(cos));
            }
        }

        [Theory]
        [InlineData("0.25", "0.707106781186547524400844362104849039284835938", "0.707106781186547524400844362104849039284835938")]
        [InlineData("-0.75", "-0.707106781186547524400844362104849039284835938", "-0.707106781186547524400844362104849039284835938")]
        [InlineData("0.1", "0.309016994374947424102293417182819058860154590", "0.951056516295153572116439333379382143405698634")]
        [InlineData("1234.567", "0.977929339830721821623106314809873749321959736", "-0.208935890402411702274907259384464393664923236")]
        [InlineData("0.5", "1.00000000000000000000000000000000000000000000", "0.0")]
        public static void SinCosPiAccuracyTest(string input, string sinOracle, string cosOracle)
        {
            (Decimal32 sin, Decimal32 cos) = Decimal32.SinCosPi(Decimal32.Parse(input, CultureInfo.InvariantCulture));
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(sin),
                    Unsafe.BitCast<Decimal32, uint>(Decimal32.Parse(sinOracle, CultureInfo.InvariantCulture)),
                    recordedUlp: 0.0);
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(cos),
                    Unsafe.BitCast<Decimal32, uint>(Decimal32.Parse(cosOracle, CultureInfo.InvariantCulture)),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // atanPi(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // atanPi(-0) = -0
        [InlineData(0x7C000000U, 0x7C000000U)] // atanPi(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void AtanPiTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.AtanPi(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(double.PositiveInfinity, 0.5)] // atanPi(+Infinity) = +1/2 exactly
        [InlineData(double.NegativeInfinity, -0.5)] // atanPi(-Infinity) = -1/2 exactly
        public static void AtanPiInfinityTest(double input, double expected)
        {
            Assert.Equal(expected, (double)Decimal32.AtanPi((Decimal32)input));
        }

        [Theory]
        [InlineData("0.5", "0.147583617650433274175401076224740525951134524")]
        [InlineData("-1.25", "-0.285223287477277274422189653693486081234733538")]
        [InlineData("0.1", "0.0317255174305535695149771186013020006193286726")]
        [InlineData("9999999", "0.499999968169008198521858801725742756587314478")]
        [InlineData("0.25", "0.0779791303773693254605128897731301351165246188")]
        [InlineData("0", "0.0")]
        public static void AtanPiAccuracyTest(string input, string oracle)
        {
            Decimal32 actual = Decimal32.AtanPi(Decimal32.Parse(input, CultureInfo.InvariantCulture));
            Decimal32 expected = Decimal32.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(actual),
                    Unsafe.BitCast<Decimal32, uint>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // asinPi(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // asinPi(-0) = -0
        [InlineData(0x32800002U, 0x7C000000U)] // asinPi(2) is outside [-1, 1] -> NaN
        [InlineData(0xB2800002U, 0x7C000000U)] // asinPi(-2) is outside [-1, 1] -> NaN
        [InlineData(0x78000000U, 0x7C000000U)] // asinPi(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // asinPi(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // asinPi(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void AsinPiTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.AsinPi(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData("0.25", "0.0804306232551662437709501933284842555840644312")]
        [InlineData("-0.5", "-0.166666666666666666666666666666666666666666667")]
        [InlineData("0.999", "0.485763562593760344929193647583989467842912869")]
        [InlineData("0.9999999", "0.499857647490130293655918256194735962900618804")]
        [InlineData("0.5", "0.166666666666666666666666666666666666666666667")]
        [InlineData("1", "0.500000000000000000000000000000000000000000000")] // asinPi(1) = 1/2
        [InlineData("-1", "-0.500000000000000000000000000000000000000000000")]
        [InlineData("0", "0.0")]
        public static void AsinPiAccuracyTest(string input, string oracle)
        {
            Decimal32 actual = Decimal32.AsinPi(Decimal32.Parse(input, CultureInfo.InvariantCulture));
            Decimal32 expected = Decimal32.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(actual),
                    Unsafe.BitCast<Decimal32, uint>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x32800002U, 0x7C000000U)] // acosPi(2) is outside [-1, 1] -> NaN
        [InlineData(0x78000000U, 0x7C000000U)] // acosPi(+Infinity) = NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // acosPi(-Infinity) = NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // acosPi(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void AcosPiTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.AcosPi(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData("0.25", "0.419569376744833756229049806671515744415935569")]
        [InlineData("-0.5", "0.666666666666666666666666666666666666666666667")]
        [InlineData("0.999", "0.0142364374062396550708063524160105321570871313")]
        [InlineData("0.9999999", "0.000142352509869706344081743805264037099381195810")]
        [InlineData("0.5", "0.333333333333333333333333333333333333333333333")]
        [InlineData("0", "0.500000000000000000000000000000000000000000000")] // acosPi(0) = 1/2
        [InlineData("1", "0.0")] // acosPi(1) = 0
        [InlineData("-1", "1.00000000000000000000000000000000000000000000")] // acosPi(-1) = 1
        public static void AcosPiAccuracyTest(string input, string oracle)
        {
            Decimal32 actual = Decimal32.AcosPi(Decimal32.Parse(input, CultureInfo.InvariantCulture));
            Decimal32 expected = Decimal32.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(actual),
                    Unsafe.BitCast<Decimal32, uint>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800001U, 0x32800000U)] // atan2Pi(+0, +1) = +0
        [InlineData(0xB2800000U, 0x32800001U, 0xB2800000U)] // atan2Pi(-0, +1) = -0
        [InlineData(0x7C000000U, 0x32800001U, 0x7C000000U)] // atan2Pi(NaN, x) = NaN
        [InlineData(0x32800001U, 0x7C000000U, 0x7C000000U)] // atan2Pi(y, NaN) = NaN
        [InlineData(0x7C001234U, 0x32800001U, 0x7C001234U)] // NaN payload preserved
        public static void Atan2PiTest(uint y, uint x, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Atan2Pi(Unsafe.BitCast<uint, Decimal32>(y), Unsafe.BitCast<uint, Decimal32>(x))));
            }
        }

        [Theory]
        [InlineData(double.PositiveInfinity, 1.0, 0.5)] // atan2Pi(+Infinity, finite) = 1/2
        [InlineData(double.PositiveInfinity, double.PositiveInfinity, 0.25)] // atan2Pi(+Infinity, +Infinity) = 1/4
        [InlineData(double.NegativeInfinity, double.NegativeInfinity, -0.75)] // atan2Pi(-Infinity, -Infinity) = -3/4
        public static void Atan2PiInfinityTest(double y, double x, double expected)
        {
            Assert.Equal(expected, (double)Decimal32.Atan2Pi((Decimal32)y, (Decimal32)x));
        }

        [Theory]
        [InlineData("1", "2", "0.147583617650433274175401076224740525951134524")]
        [InlineData("-1", "2", "-0.147583617650433274175401076224740525951134524")]
        [InlineData("2", "1", "0.352416382349566725824598923775259474048865476")]
        [InlineData("1", "-2", "0.852416382349566725824598923775259474048865476")]
        [InlineData("0.1", "0.7", "0.0451672353008665483508021524494810519022690478")]
        [InlineData("1234", "-5", "0.501289741265151584446027359785209733861286641")]
        [InlineData("-1", "-1", "-0.750000000000000000000000000000000000000000000")] // atan2Pi(-1, -1) = -3/4
        [InlineData("1", "0", "0.500000000000000000000000000000000000000000000")] // atan2Pi(1, 0) = 1/2
        public static void Atan2PiAccuracyTest(string y, string x, string oracle)
        {
            Decimal32 actual = Decimal32.Atan2Pi(Decimal32.Parse(y, CultureInfo.InvariantCulture), Decimal32.Parse(x, CultureInfo.InvariantCulture));
            Decimal32 expected = Decimal32.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal32, uint>(actual),
                    Unsafe.BitCast<Decimal32, uint>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // sinh(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // sinh(-0) = -0
        [InlineData(0x78000000U, 0x78000000U)] // sinh(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0xF8000000U)] // sinh(-Infinity) = -Infinity
        [InlineData(0x7C000000U, 0x7C000000U)] // sinh(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void SinhTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Sinh(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(-1.5)]
        [InlineData(2.0)]
        [InlineData(-0.25)]
        public static void SinhAccuracyTest(double input)
        {
            // Decimal32 evaluates sinh in the binary128 engine.
            double expected = double.Sinh(input);
            double actual = (double)Decimal32.Sinh((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"sinh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800001U)] // cosh(+0) = 1
        [InlineData(0xB2800000U, 0x32800001U)] // cosh(-0) = 1
        [InlineData(0x78000000U, 0x78000000U)] // cosh(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x78000000U)] // cosh(-Infinity) = +Infinity
        [InlineData(0x7C000000U, 0x7C000000U)] // cosh(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void CoshTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Cosh(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(-1.5)]
        [InlineData(2.0)]
        public static void CoshAccuracyTest(double input)
        {
            // Decimal32 evaluates cosh in the binary128 engine.
            double expected = double.Cosh(input);
            double actual = (double)Decimal32.Cosh((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"cosh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // tanh(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // tanh(-0) = -0
        [InlineData(0x78000000U, 0x32800001U)] // tanh(+Infinity) = 1
        [InlineData(0xF8000000U, 0xB2800001U)] // tanh(-Infinity) = -1
        [InlineData(0x7C000000U, 0x7C000000U)] // tanh(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void TanhTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Tanh(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(-1.5)]
        [InlineData(2.0)]
        public static void TanhAccuracyTest(double input)
        {
            // Decimal32 evaluates tanh in the binary128 engine.
            double expected = double.Tanh(input);
            double actual = (double)Decimal32.Tanh((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"tanh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // asinh(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // asinh(-0) = -0
        [InlineData(0x78000000U, 0x78000000U)] // asinh(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0xF8000000U)] // asinh(-Infinity) = -Infinity
        [InlineData(0x7C000000U, 0x7C000000U)] // asinh(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void AsinhTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Asinh(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(-1.5)]
        [InlineData(2.0)]
        [InlineData(-0.25)]
        public static void AsinhAccuracyTest(double input)
        {
            // Decimal32 evaluates asinh in the binary128 engine.
            double expected = double.Asinh(input);
            double actual = (double)Decimal32.Asinh((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"asinh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800001U, 0x32800000U)] // acosh(1) = +0
        [InlineData(0x78000000U, 0x78000000U)] // acosh(+Infinity) = +Infinity
        [InlineData(0xF8000000U, 0x7C000000U)] // acosh(-Infinity) is a domain error -> NaN
        [InlineData(0x32800000U, 0x7C000000U)] // acosh(+0) is a domain error -> NaN
        [InlineData(0xB2800001U, 0x7C000000U)] // acosh(-1) is a domain error -> NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // acosh(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void AcoshTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Acosh(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(1.5)]
        [InlineData(2.0)]
        [InlineData(5.0)]
        [InlineData(10.0)]
        public static void AcoshAccuracyTest(double input)
        {
            // Decimal32 evaluates acosh in the binary128 engine.
            double expected = double.Acosh(input);
            double actual = (double)Decimal32.Acosh((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"acosh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800000U, 0x32800000U)] // atanh(+0) = +0
        [InlineData(0xB2800000U, 0xB2800000U)] // atanh(-0) = -0
        [InlineData(0x32800001U, 0x78000000U)] // atanh(+1) = +Infinity (pole)
        [InlineData(0xB2800001U, 0xF8000000U)] // atanh(-1) = -Infinity (pole)
        [InlineData(0x78000000U, 0x7C000000U)] // atanh(+Infinity) is a domain error -> NaN
        [InlineData(0xF8000000U, 0x7C000000U)] // atanh(-Infinity) is a domain error -> NaN
        [InlineData(0x7C000000U, 0x7C000000U)] // atanh(NaN) = NaN
        [InlineData(0x7C001234U, 0x7C001234U)] // NaN payload preserved
        [InlineData(0xFC100000U, 0xFC000000U)] // out-of-range NaN payload cleared (sign preserved)
        public static void AtanhTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Atanh(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.25)]
        [InlineData(-0.5)]
        [InlineData(0.75)]
        [InlineData(-0.9)]
        public static void AtanhAccuracyTest(double input)
        {
            // Decimal32 evaluates atanh in the binary128 engine.
            double expected = double.Atanh(input);
            double actual = (double)Decimal32.Atanh((Decimal32)input);
            Assert.True(double.Abs(actual - expected) <= 5e-7 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"atanh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x32800001U, 0x31800001U, 0x31800064U)] // quantize(1, 1E-2) = 1.00 (exact scale up)
        [InlineData(0x32000019U, 0x32800001U, 0x32800002U)] // quantize(2.5, 1E0) = 2 (ties to even)
        [InlineData(0x32000023U, 0x32800001U, 0x32800004U)] // quantize(3.5, 1E0) = 4 (ties to even)
        [InlineData(0x310004D2U, 0x31800001U, 0x3180007BU)] // quantize(1.234, 1E-2) = 1.23
        [InlineData(0x3292D687U, 0x32000001U, 0x7C000000U)] // quantize(1234567, 1E-1) needs 8 digits -> NaN
        [InlineData(0xB5000000U, 0x31800001U, 0xB1800000U)] // quantize(-0E5, 1E-2) = -0E-2 (target quantum)
        [InlineData(0x32800004U, 0x33800001U, 0x33800000U)] // quantize(4, 1E2) = 0E2 (rounds to zero)
        [InlineData(0x3280003CU, 0x33800001U, 0x33800001U)] // quantize(60, 1E2) = 1E2 (rounds up)
        [InlineData(0x78000000U, 0x78000000U, 0x78000000U)] // quantize(+Inf, +Inf) = +Inf
        [InlineData(0xF8000000U, 0x78000000U, 0xF8000000U)] // quantize(-Inf, +Inf) = -Inf (sign of x)
        [InlineData(0x78000000U, 0x32800001U, 0x7C000000U)] // quantize(+Inf, finite) = NaN
        [InlineData(0x32800001U, 0x78000000U, 0x7C000000U)] // quantize(finite, +Inf) = NaN
        [InlineData(0x7C001234U, 0x32800001U, 0x7C001234U)] // quantize(qNaN, finite) = qNaN (payload preserved)
        [InlineData(0x32800001U, 0x7C002222U, 0x7C002222U)] // quantize(finite, qNaN) = qNaN (payload preserved)
        public static void QuantizeTest(uint value, uint quantum, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Decimal32.Quantize(Unsafe.BitCast<uint, Decimal32>(value), Unsafe.BitCast<uint, Decimal32>(quantum));
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [Theory]
        [InlineData(0x31803039U, 0x31800001U)] // quantum(123.45) = 1E-2
        [InlineData(0xB2800007U, 0x32800001U)] // quantum(-7) = 1E0 (always positive)
        [InlineData(0x35000000U, 0x35000001U)] // quantum(0E5) = 1E5
        [InlineData(0x78000000U, 0x78000000U)] // quantum(+Inf) = +Inf
        [InlineData(0xF8000000U, 0x78000000U)] // quantum(-Inf) = +Inf (sign cleared)
        [InlineData(0x7C001234U, 0x7C001234U)] // quantum(qNaN) = qNaN (payload preserved)
        [InlineData(0xFC000000U, 0xFC000000U)] // quantum(-NaN) = -NaN (propagated)
        public static void QuantumTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.GetQuantum(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [Theory]
        [InlineData(0x32800001U, 0x328003E7U, true)]  // same exponent
        [InlineData(0x32800001U, 0x32000001U, false)] // different exponent
        [InlineData(0x7C000000U, 0x7C000000U, true)]  // both NaN
        [InlineData(0x7C000000U, 0x32800001U, false)] // NaN vs finite
        [InlineData(0x78000000U, 0xF8000000U, true)]  // both Infinity
        [InlineData(0x78000000U, 0x7C000000U, false)] // Infinity vs NaN
        [InlineData(0x78000000U, 0x32800001U, false)] // Infinity vs finite
        public static void SameQuantumTest(uint x, uint y, bool expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Decimal32.HaveSameQuantum(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y)));
            }
        }

        [Theory]
        [InlineData(0x32800000U)] // +0
        [InlineData(0xB2800000U)] // -0
        [InlineData(0x32800001U)] // +1
        [InlineData(0x78000000U)] // +Infinity
        [InlineData(0xF8000000U)] // -Infinity
        [InlineData(0x7C000000U)] // NaN
        [InlineData(0x31803039U)] // 123.45
        [InlineData(0x7DF004D2U)] // NaN with reserved-bit garbage (binary copy preserves non-canonical bits)
        public static void EncodeDecodeBinaryRoundTrips(uint bits)
        {
            Decimal32 value = Decimal32.DecodeBinary(bits);
            Assert.Equal(bits, Decimal32.EncodeBinary(value));
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(bits, Unsafe.BitCast<Decimal32, uint>(value));
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x22500000U)] // +0
        [InlineData(0x32800001U, 0x22500001U)] // +1
        public static void EncodeDecimalKnownVectors(uint bid, uint dpd)
        {
            Assert.Equal(dpd, Decimal32.EncodeDecimal(Decimal32.DecodeBinary(bid)));
            Assert.Equal(bid, Decimal32.EncodeBinary(Decimal32.DecodeDecimal(dpd)));
        }

        [Theory]
        [InlineData(0x32800000U)] // +0
        [InlineData(0xB2800000U)] // -0
        [InlineData(0x32800001U)] // +1
        [InlineData(0x31803039U)] // 123.45
        [InlineData(0x6CB8967FU)] // 9999999 (leading digit 9)
        [InlineData(0x78000000U)] // +Infinity
        [InlineData(0xF8000000U)] // -Infinity
        [InlineData(0x7C000000U)] // NaN
        [InlineData(0x7C0004D2U)] // NaN with payload
        public static void EncodeDecodeDecimalRoundTrips(uint bits)
        {
            Decimal32 value = Decimal32.DecodeBinary(bits);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(bits, Unsafe.BitCast<Decimal32, uint>(Decimal32.DecodeDecimal(Decimal32.EncodeDecimal(value))));
            }
        }

        [Fact]
        public static void CrossEncodingCanonicalizesNaN()
        {
            // The bits between the signaling bit and the payload are reserved; a cross-encoding conversion drops them.
            const uint ReservedMask = 0x01F0_0000U;
            const uint SignalingBit = 0x0200_0000U;

            // BID -> DPD drops reserved-bit garbage while preserving the sign, marker, signaling bit, and payload.
            uint canonicalDpd = Decimal32.EncodeDecimal(Decimal32.DecodeBinary(0x7C0004D2U));
            uint garbageDpd = Decimal32.EncodeDecimal(Decimal32.DecodeBinary(0x7C0004D2U | ReservedMask));
            Assert.Equal(canonicalDpd, garbageDpd);
            Assert.Equal(0u, garbageDpd & ReservedMask);

            // DPD -> BID canonicalizes the same way.
            Assert.Equal(0x7C0004D2U, Decimal32.EncodeBinary(Decimal32.DecodeDecimal(canonicalDpd | ReservedMask)));

            // The signaling bit is preserved both ways (IEEE 754 exceptions are treated as disabled, so sNaN is not quieted).
            uint signalingDpd = Decimal32.EncodeDecimal(Decimal32.DecodeBinary(0x7C0004D2U | SignalingBit));
            Assert.Equal(SignalingBit, signalingDpd & SignalingBit);
            Assert.Equal(0x7C0004D2U | SignalingBit, Decimal32.EncodeBinary(Decimal32.DecodeDecimal(signalingDpd)));
        }


        [Theory]
        [InlineData(0x32800002U, 0x32800003U, 0x32800004U, 0x3280000AU)] // 2 * 3 + 4 = 10
        [InlineData(0x2F8F4241U, 0x2F8F4241U, 0xAF8F4242U, 0x2C800001U)] // 1.000001 * 1.000001 - 1.000002 = 1E-12 (fused)
        [InlineData(0x35000000U, 0x33800003U, 0x31000007U, 0x31000007U)] // 0E5 * 3E2 + 7E-3
        [InlineData(0x32800003U, 0x32800004U, 0x32800000U, 0x3280000CU)] // 3 * 4 + 0 = 12
        [InlineData(0x32800002U, 0x32800003U, 0xB2800006U, 0x32800000U)] // 2 * 3 + (-6) = +0
        [InlineData(0xB2800002U, 0x32800003U, 0x32800006U, 0x32800000U)] // -2 * 3 + 6 = +0
        [InlineData(0x32800003U, 0x7C001234U, 0x32800004U, 0x7C001234U)] // 3 * qNaN(0x1234) + 4 -> qNaN
        [InlineData(0x7C000011U, 0x32800002U, 0x7C000022U, 0x7C000022U)] // qNaN(x) * 2 + qNaN(z) -> z payload
        [InlineData(0x32800002U, 0x78000000U, 0x32800003U, 0x78000000U)] // 2 * +Inf + 3 = +Inf
        [InlineData(0xB2800002U, 0x78000000U, 0x32800003U, 0xF8000000U)] // -2 * +Inf + 3 = -Inf
        [InlineData(0x32800000U, 0x78000000U, 0x32800005U, 0x7C000000U)] // 0 * +Inf + 5 -> qNaN
        [InlineData(0x32800002U, 0x78000000U, 0xF8000000U, 0x7C000000U)] // 2 * +Inf + (-Inf) -> qNaN
        public static void FusedMultiplyAddTest(uint x, uint y, uint z, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Decimal32.FusedMultiplyAdd(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y), Unsafe.BitCast<uint, Decimal32>(z));
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32BitDecrement), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void BitDecrement_IntelReferenceVectors(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.BitDecrement(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32BitIncrement), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void BitIncrement_IntelReferenceVectors(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.BitIncrement(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32ILogB), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ILogB_IntelReferenceVectors(uint value, int expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Decimal32.ILogB(Unsafe.BitCast<uint, Decimal32>(value)));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32ScaleB), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ScaleB_IntelReferenceVectors(uint value, int n, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.ScaleB(Unsafe.BitCast<uint, Decimal32>(value), n)));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32FusedMultiplyAdd), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void FusedMultiplyAdd_IntelReferenceVectors(uint x, uint y, uint z, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Decimal32.FusedMultiplyAdd(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y), Unsafe.BitCast<uint, Decimal32>(z));
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32TranscendentalUnary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void TranscendentalUnary_IntelReferenceVectors(string operation, uint value, uint expected, double recordedUlp)
        {
            Decimal32 x;
            // SAFETY: To be audited
            unsafe
            {
                x = Unsafe.BitCast<uint, Decimal32>(value);
            }

            Decimal32 result = operation switch
            {
                "sin" => Decimal32.Sin(x),
                "cos" => Decimal32.Cos(x),
                "tan" => Decimal32.Tan(x),
                "asin" => Decimal32.Asin(x),
                "acos" => Decimal32.Acos(x),
                "atan" => Decimal32.Atan(x),
                "sinh" => Decimal32.Sinh(x),
                "cosh" => Decimal32.Cosh(x),
                "tanh" => Decimal32.Tanh(x),
                "asinh" => Decimal32.Asinh(x),
                "acosh" => Decimal32.Acosh(x),
                "atanh" => Decimal32.Atanh(x),
                "exp" => Decimal32.Exp(x),
                "exp2" => Decimal32.Exp2(x),
                "exp10" => Decimal32.Exp10(x),
                "expm1" => Decimal32.ExpM1(x),
                "log" => Decimal32.Log(x),
                "log2" => Decimal32.Log2(x),
                "log10" => Decimal32.Log10(x),
                "log1p" => Decimal32.LogP1(x),
                "cbrt" => Decimal32.Cbrt(x),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(Unsafe.BitCast<Decimal32, uint>(result), expected, recordedUlp);
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32TranscendentalBinary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void TranscendentalBinary_IntelReferenceVectors(string operation, uint left, uint right, uint expected, double recordedUlp)
        {
            Decimal32 x;
            Decimal32 y;
            // SAFETY: To be audited
            unsafe
            {
                x = Unsafe.BitCast<uint, Decimal32>(left);
                y = Unsafe.BitCast<uint, Decimal32>(right);
            }

            Decimal32 result = operation switch
            {
                "atan2" => Decimal32.Atan2(x, y),
                "pow" => Decimal32.Pow(x, y),
                "hypot" => Decimal32.Hypot(x, y),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(Unsafe.BitCast<Decimal32, uint>(result), expected, recordedUlp);
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Arithmetic), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void op_Arithmetic_IntelReferenceVectors(string operation, uint left, uint right, uint expected)
        {
            Decimal32 l;
            Decimal32 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<uint, Decimal32>(left);
                r = Unsafe.BitCast<uint, Decimal32>(right);
            }

            Decimal32 result = operation switch
            {
                "add" => l + r,
                "sub" => l - r,
                "mul" => l * r,
                "div" => l / r,
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Modulus), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void op_Modulus_IntelReferenceVectors(uint left, uint right, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 l = Unsafe.BitCast<uint, Decimal32>(left);
                Decimal32 r = Unsafe.BitCast<uint, Decimal32>(right);

                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(l % r));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Remainder), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Ieee754Remainder_IntelReferenceVectors(uint left, uint right, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 l = Unsafe.BitCast<uint, Decimal32>(left);
                Decimal32 r = Unsafe.BitCast<uint, Decimal32>(right);

                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Ieee754Remainder(l, r)));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Sqrt), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Sqrt_IntelReferenceVectors(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Sqrt(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Quantize), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Quantize_IntelReferenceVectors(uint value, uint quantum, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Decimal32.Quantize(Unsafe.BitCast<uint, Decimal32>(value), Unsafe.BitCast<uint, Decimal32>(quantum));
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Quantum), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Quantum_IntelReferenceVectors(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.GetQuantum(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Comparison), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void op_Comparison_IntelReferenceVectors(string operation, uint left, uint right, bool expected)
        {
            Decimal32 l;
            Decimal32 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<uint, Decimal32>(left);
                r = Unsafe.BitCast<uint, Decimal32>(right);
            }

            bool result = operation switch
            {
                "quiet_equal" => l == r,
                "quiet_not_equal" => l != r,
                "quiet_less" => l < r,
                "quiet_greater" => l > r,
                "quiet_less_equal" => l <= r,
                "quiet_greater_equal" => l >= r,
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            Assert.Equal(expected, result);
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Unary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void UnaryOperation_IntelReferenceVectors(string operation, uint value, uint expected)
        {
            Decimal32 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<uint, Decimal32>(value);
            }

            Decimal32 result = operation switch
            {
                "abs" => Decimal32.Abs(v),
                "negate" => -v,
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32RoundIntegral), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void RoundIntegral_IntelReferenceVectors(string operation, uint value, uint expected)
        {
            Decimal32 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<uint, Decimal32>(value);
            }

            Decimal32 result = operation switch
            {
                "round_integral_exact" => Decimal32.Round(v, 0, MidpointRounding.ToEven),
                "round_integral_nearest_even" => Decimal32.Round(v, 0, MidpointRounding.ToEven),
                "round_integral_nearest_away" => Decimal32.Round(v, 0, MidpointRounding.AwayFromZero),
                "round_integral_negative" => Decimal32.Floor(v),
                "round_integral_positive" => Decimal32.Ceiling(v),
                "round_integral_zero" => Decimal32.Truncate(v),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32BinaryValue), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void BinaryValueOperation_IntelReferenceVectors(string operation, uint left, uint right, uint expected)
        {
            Decimal32 l;
            Decimal32 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<uint, Decimal32>(left);
                r = Unsafe.BitCast<uint, Decimal32>(right);
            }

            Decimal32 result = operation switch
            {
                "copySign" => Decimal32.CopySign(l, r),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Predicate), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Predicate_IntelReferenceVectors(string operation, uint value, bool expected)
        {
            Decimal32 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<uint, Decimal32>(value);
            }

            bool result = operation switch
            {
                "isNaN" => Decimal32.IsNaN(v),
                "isInf" => Decimal32.IsInfinity(v),
                "isFinite" => Decimal32.IsFinite(v),
                "isSigned" => Decimal32.IsNegative(v),
                "isNormal" => Decimal32.IsNormal(v),
                "isSubnormal" => Decimal32.IsSubnormal(v),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            Assert.Equal(expected, result);
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32FromInteger), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertFromInteger_IntelReferenceVectors(string integerType, string operand, uint expected)
        {
            Decimal32 result = integerType switch
            {
                "int32" => (Decimal32)int.Parse(operand, CultureInfo.InvariantCulture),
                "int64" => (Decimal32)long.Parse(operand, CultureInfo.InvariantCulture),
                "uint32" => (Decimal32)DecimalIeee754IntelTestData.ParseUInt32(operand),
                "uint64" => (Decimal32)DecimalIeee754IntelTestData.ParseUInt64(operand),
                _ => throw new InvalidOperationException($"Unexpected integer type '{integerType}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32ToInteger), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertToInteger_IntelReferenceVectors(string integerType, uint value, string expected)
        {
            Decimal32 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<uint, Decimal32>(value);
            }

            switch (integerType)
            {
                case "int8": Assert.Equal(sbyte.Parse(expected, CultureInfo.InvariantCulture), (sbyte)v); break;
                case "int16": Assert.Equal(short.Parse(expected, CultureInfo.InvariantCulture), (short)v); break;
                case "int32": Assert.Equal(int.Parse(expected, CultureInfo.InvariantCulture), (int)v); break;
                case "int64": Assert.Equal(long.Parse(expected, CultureInfo.InvariantCulture), (long)v); break;
                case "uint8": Assert.Equal(DecimalIeee754IntelTestData.ParseUInt8(expected), (byte)v); break;
                case "uint16": Assert.Equal(DecimalIeee754IntelTestData.ParseUInt16(expected), (ushort)v); break;
                case "uint32": Assert.Equal(DecimalIeee754IntelTestData.ParseUInt32(expected), (uint)v); break;
                case "uint64": Assert.Equal(DecimalIeee754IntelTestData.ParseUInt64(expected), (ulong)v); break;
                default: throw new InvalidOperationException($"Unexpected integer type '{integerType}'.");
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32ToBinary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertToBinary_IntelReferenceVectors(string binaryType, uint value, ulong expected)
        {
            Decimal32 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<uint, Decimal32>(value);
            }

            switch (binaryType)
            {
                case "binary32": Assert.Equal((uint)expected, BitConverter.SingleToUInt32Bits((float)v)); break;
                case "binary64": Assert.Equal(expected, BitConverter.DoubleToUInt64Bits((double)v)); break;
                default: throw new InvalidOperationException($"Unexpected binary type '{binaryType}'.");
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32FromBinary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertFromBinary_IntelReferenceVectors(string binaryType, ulong value, uint expected)
        {
            Decimal32 result = binaryType switch
            {
                "binary32" => (Decimal32)BitConverter.UInt32BitsToSingle((uint)value),
                "binary64" => (Decimal32)BitConverter.UInt64BitsToDouble(value),
                _ => throw new InvalidOperationException($"Unexpected binary type '{binaryType}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal32Cross), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertFromDecimal_IntelReferenceVectors(string decimalType, UInt128 value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = decimalType switch
                {
                    "bid64" => (Decimal32)Unsafe.BitCast<ulong, Decimal64>((ulong)value),
                    "bid128" => (Decimal32)Unsafe.BitCast<UInt128, Decimal128>(value),
                    _ => throw new InvalidOperationException($"Unexpected decimal type '{decimalType}'."),
                };

                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [Theory]
        [InlineData("0", 0x32800000U)]
        [InlineData("0.00", 0x31800000U)]
        [InlineData("1", 0x32800001U)]
        [InlineData("1.00", 0x31800064U)]
        [InlineData("-1", 0xB2800001U)]
        [InlineData("-1.00", 0xB1800064U)]
        [InlineData("0.5", 0x32000005U)]
        [InlineData("-0.5", 0xB2000005U)]
        [InlineData("123.456", 0x3101E240U)]
        [InlineData("-123.456", 0xB101E240U)]
        [InlineData("3.14159265358979", 0x2FAFEFD9U)]
        [InlineData("79228162514264337593543950335", 0x3DF8E480U)]
        [InlineData("-79228162514264337593543950335", 0xBDF8E480U)]
        [InlineData("0.0000000000000000000000000001", 0x24800001U)]
        [InlineData("12345678901234567890123456789", 0x3D92D688U)]
        [InlineData("9999999", 0x6CB8967FU)]
        [InlineData("10000000", 0x330F4240U)]
        [InlineData("2.5", 0x32000019U)]
        [InlineData("0.1", 0x32000001U)]
        [InlineData("0.2", 0x32000002U)]
        [InlineData("0.3", 0x32000003U)]
        public static void ConvertFromSystemDecimalTest(string value, uint expected)
        {
            decimal d = decimal.Parse(value, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>((Decimal32)d));
            }
        }

        [Theory]
        [InlineData(0x32800000U, 0x00000000, 0x00000000, 0x00000000, 0, false)]
        [InlineData(0x31800000U, 0x00000000, 0x00000000, 0x00000000, 2, false)]
        [InlineData(0x32800001U, 0x00000001, 0x00000000, 0x00000000, 0, false)]
        [InlineData(0x31800064U, 0x00000064, 0x00000000, 0x00000000, 2, false)]
        [InlineData(0xB2800001U, 0x00000001, 0x00000000, 0x00000000, 0, true)]
        [InlineData(0xB1800064U, 0x00000064, 0x00000000, 0x00000000, 2, true)]
        [InlineData(0x32000005U, 0x00000005, 0x00000000, 0x00000000, 1, false)]
        [InlineData(0xB2000005U, 0x00000005, 0x00000000, 0x00000000, 1, true)]
        [InlineData(0x3101E240U, 0x0001E240, 0x00000000, 0x00000000, 3, false)]
        [InlineData(0xB101E240U, 0x0001E240, 0x00000000, 0x00000000, 3, true)]
        [InlineData(0x2FAFEFD9U, 0x002FEFD9, 0x00000000, 0x00000000, 6, false)]
        [InlineData(0x3DF8E480U, 0x20000000, 0xB392B21A, 0xFFFFFF77, 0, false)]
        [InlineData(0xBDF8E480U, 0x20000000, 0xB392B21A, 0xFFFFFF77, 0, true)]
        [InlineData(0x24800001U, 0x00000001, 0x00000000, 0x00000000, 28, false)]
        [InlineData(0x6CB8967FU, 0x0098967F, 0x00000000, 0x00000000, 0, false)]
        [InlineData(0x330F4240U, 0x00989680, 0x00000000, 0x00000000, 0, false)]
        [InlineData(0x32000019U, 0x00000019, 0x00000000, 0x00000000, 1, false)]
        [InlineData(0x32000001U, 0x00000001, 0x00000000, 0x00000000, 1, false)]
        [InlineData(0x32000002U, 0x00000002, 0x00000000, 0x00000000, 1, false)]
        [InlineData(0x32000003U, 0x00000003, 0x00000000, 0x00000000, 1, false)]
        public static void ConvertToSystemDecimalTest(uint value, uint lo, uint mid, uint hi, byte scale, bool isNegative)
        {
            decimal expected = new decimal((int)lo, (int)mid, (int)hi, isNegative, scale);
            decimal actual;
            // SAFETY: To be audited
            unsafe
            {
                actual = (decimal)Unsafe.BitCast<uint, Decimal32>(value);
            }

            Assert.Equal(expected, actual);
            Assert.Equal(decimal.GetBits(expected), decimal.GetBits(actual));
        }

        [Fact]
        public static void ConvertToSystemDecimalThrowsTest()
        {
            Assert.Throws<OverflowException>(() => (decimal)Decimal32.NaN);
            Assert.Throws<OverflowException>(() => (decimal)Decimal32.PositiveInfinity);
            Assert.Throws<OverflowException>(() => (decimal)Decimal32.NegativeInfinity);
            Assert.Throws<OverflowException>(() => (decimal)Decimal32.MaxValue);
            Assert.Throws<OverflowException>(() => (decimal)Decimal32.MinValue);
        }

        [Fact]
        public static void OneTest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x32800001U, Unsafe.BitCast<Decimal32, uint>(Decimal32.One));
            }
        }

        [Fact]
        public static void NegativeOneTest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0xB2800001U, Unsafe.BitCast<Decimal32, uint>(Decimal32.NegativeOne));
            }
        }

        [Fact]
        public static void ETest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x2FA97A4AU, Unsafe.BitCast<Decimal32, uint>(Decimal32.E)); // +2.718282
            }
        }

        [Fact]
        public static void PiTest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x2FAFEFD9U, Unsafe.BitCast<Decimal32, uint>(Decimal32.Pi)); // +3.141593
            }
        }

        [Fact]
        public static void TauTest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x2FDFDFB1U, Unsafe.BitCast<Decimal32, uint>(Decimal32.Tau)); // +6.283185
            }
        }

        public static IEnumerable<object[]> Abs_TestData()
        {
            yield return new object[] { 0x7C000000U, 0x7C000000U }; // Abs(NaN)
            yield return new object[] { 0xFC000000U, 0x7C000000U }; // Abs(-NaN)
            yield return new object[] { 0x78000000U, 0x78000000U }; // Abs(+Inf)
            yield return new object[] { 0xF8000000U, 0x78000000U }; // Abs(-Inf)
            yield return new object[] { 0x32800000U, 0x32800000U }; // Abs(0)
            yield return new object[] { 0xB2800000U, 0x32800000U }; // Abs(-0)
            yield return new object[] { 0x32800001U, 0x32800001U }; // Abs(1)
            yield return new object[] { 0xB2800001U, 0x32800001U }; // Abs(-1)
            yield return new object[] { 0x32800002U, 0x32800002U }; // Abs(2)
            yield return new object[] { 0xB2800002U, 0x32800002U }; // Abs(-2)
            yield return new object[] { 0x32800003U, 0x32800003U }; // Abs(3)
            yield return new object[] { 0xB2800003U, 0x32800003U }; // Abs(-3)
            yield return new object[] { 0x32800005U, 0x32800005U }; // Abs(5)
            yield return new object[] { 0xB2800005U, 0x32800005U }; // Abs(-5)
            yield return new object[] { 0x3280000AU, 0x3280000AU }; // Abs(10)
            yield return new object[] { 0xB280000AU, 0x3280000AU }; // Abs(-10)
            yield return new object[] { 0x32000005U, 0x32000005U }; // Abs(0.5)
            yield return new object[] { 0xB2000005U, 0x32000005U }; // Abs(-0.5)
            yield return new object[] { 0x32000019U, 0x32000019U }; // Abs(2.5)
            yield return new object[] { 0x3200000FU, 0x3200000FU }; // Abs(1.5)
            yield return new object[] { 0x32800064U, 0x32800064U }; // Abs(100)
            yield return new object[] { 0x328003E8U, 0x328003E8U }; // Abs(1000)
            yield return new object[] { 0x32000001U, 0x32000001U }; // Abs(0.1)
            yield return new object[] { 0x32800009U, 0x32800009U }; // Abs(9)
            yield return new object[] { 0x34000001U, 0x34000001U }; // Abs(1E+3)
            yield return new object[] { 0x3200000AU, 0x3200000AU }; // Abs(1.0)
            yield return new object[] { 0x318000C8U, 0x318000C8U }; // Abs(2.00)
            yield return new object[] { 0x33000002U, 0x33000002U }; // Abs(2E+1)
            yield return new object[] { 0x00000001U, 0x00000001U }; // Abs(epsilon)
            yield return new object[] { 0x80000001U, 0x00000001U }; // Abs(-epsilon)
            yield return new object[] { 0x000F423FU, 0x000F423FU }; // Abs(largest_subnormal)
            yield return new object[] { 0x800F423FU, 0x000F423FU }; // Abs(-largest_subnormal)
            yield return new object[] { 0x03000001U, 0x03000001U }; // Abs(smallest_normal)
            yield return new object[] { 0x83000001U, 0x03000001U }; // Abs(-smallest_normal)
            yield return new object[] { 0x77F8967FU, 0x77F8967FU }; // Abs(maxvalue)
            yield return new object[] { 0xF7F8967FU, 0x77F8967FU }; // Abs(-maxvalue)
        }

        [Theory]
        [MemberData(nameof(Abs_TestData))]
        public static void AbsTest(uint value, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Abs(Unsafe.BitCast<uint, Decimal32>(value))));
            }
        }

        public static IEnumerable<object[]> Classification_TestData()
        {
            yield return new object[] { 0x7C000000U, false, false, true, false, true, false, false, false }; // NaN
            yield return new object[] { 0xFC000000U, false, false, true, true, false, false, false, false }; // -NaN
            yield return new object[] { 0x78000000U, false, true, false, false, true, false, true, true }; // +Inf
            yield return new object[] { 0xF8000000U, false, true, false, true, false, true, false, true }; // -Inf
            yield return new object[] { 0x32800000U, true, false, false, false, true, false, false, true }; // 0
            yield return new object[] { 0xB2800000U, true, false, false, true, false, false, false, true }; // -0
            yield return new object[] { 0x32800001U, true, false, false, false, true, false, false, true }; // 1
            yield return new object[] { 0xB2800001U, true, false, false, true, false, false, false, true }; // -1
            yield return new object[] { 0x32800002U, true, false, false, false, true, false, false, true }; // 2
            yield return new object[] { 0xB2800002U, true, false, false, true, false, false, false, true }; // -2
            yield return new object[] { 0x32800003U, true, false, false, false, true, false, false, true }; // 3
            yield return new object[] { 0xB2800003U, true, false, false, true, false, false, false, true }; // -3
            yield return new object[] { 0x32800005U, true, false, false, false, true, false, false, true }; // 5
            yield return new object[] { 0xB2800005U, true, false, false, true, false, false, false, true }; // -5
            yield return new object[] { 0x3280000AU, true, false, false, false, true, false, false, true }; // 10
            yield return new object[] { 0xB280000AU, true, false, false, true, false, false, false, true }; // -10
            yield return new object[] { 0x32000005U, true, false, false, false, true, false, false, true }; // 0.5
            yield return new object[] { 0xB2000005U, true, false, false, true, false, false, false, true }; // -0.5
            yield return new object[] { 0x32000019U, true, false, false, false, true, false, false, true }; // 2.5
            yield return new object[] { 0x3200000FU, true, false, false, false, true, false, false, true }; // 1.5
            yield return new object[] { 0x32800064U, true, false, false, false, true, false, false, true }; // 100
            yield return new object[] { 0x328003E8U, true, false, false, false, true, false, false, true }; // 1000
            yield return new object[] { 0x32000001U, true, false, false, false, true, false, false, true }; // 0.1
            yield return new object[] { 0x32800009U, true, false, false, false, true, false, false, true }; // 9
            yield return new object[] { 0x34000001U, true, false, false, false, true, false, false, true }; // 1E+3
            yield return new object[] { 0x3200000AU, true, false, false, false, true, false, false, true }; // 1.0
            yield return new object[] { 0x318000C8U, true, false, false, false, true, false, false, true }; // 2.00
            yield return new object[] { 0x33000002U, true, false, false, false, true, false, false, true }; // 2E+1
            yield return new object[] { 0x00000001U, true, false, false, false, true, false, false, true }; // epsilon
            yield return new object[] { 0x80000001U, true, false, false, true, false, false, false, true }; // -epsilon
            yield return new object[] { 0x000F423FU, true, false, false, false, true, false, false, true }; // largest_subnormal
            yield return new object[] { 0x800F423FU, true, false, false, true, false, false, false, true }; // -largest_subnormal
            yield return new object[] { 0x03000001U, true, false, false, false, true, false, false, true }; // smallest_normal
            yield return new object[] { 0x83000001U, true, false, false, true, false, false, false, true }; // -smallest_normal
            yield return new object[] { 0x77F8967FU, true, false, false, false, true, false, false, true }; // maxvalue
            yield return new object[] { 0xF7F8967FU, true, false, false, true, false, false, false, true }; // -maxvalue
        }

        [Theory]
        [MemberData(nameof(Classification_TestData))]
        public static void ClassificationTest(uint value, bool isFinite, bool isInfinity, bool isNaN, bool isNegative, bool isPositive, bool isNegativeInfinity, bool isPositiveInfinity, bool isRealNumber)
        {
            Decimal32 d;
            // SAFETY: To be audited
            unsafe
            {
                d = Unsafe.BitCast<uint, Decimal32>(value);
            }
            Assert.Equal(isFinite, Decimal32.IsFinite(d));
            Assert.Equal(isInfinity, Decimal32.IsInfinity(d));
            Assert.Equal(isNaN, Decimal32.IsNaN(d));
            Assert.Equal(isNegative, Decimal32.IsNegative(d));
            Assert.Equal(isPositive, Decimal32.IsPositive(d));
            Assert.Equal(isNegativeInfinity, Decimal32.IsNegativeInfinity(d));
            Assert.Equal(isPositiveInfinity, Decimal32.IsPositiveInfinity(d));
            Assert.Equal(isRealNumber, Decimal32.IsRealNumber(d));
        }

        public static IEnumerable<object[]> IsNormalIsSubnormal_TestData()
        {
            yield return new object[] { 0x7C000000U, false, false }; // NaN
            yield return new object[] { 0xFC000000U, false, false }; // -NaN
            yield return new object[] { 0x78000000U, false, false }; // +Inf
            yield return new object[] { 0xF8000000U, false, false }; // -Inf
            yield return new object[] { 0x32800000U, false, false }; // 0
            yield return new object[] { 0xB2800000U, false, false }; // -0
            yield return new object[] { 0x32800001U, true, false }; // 1
            yield return new object[] { 0xB2800001U, true, false }; // -1
            yield return new object[] { 0x32800002U, true, false }; // 2
            yield return new object[] { 0xB2800002U, true, false }; // -2
            yield return new object[] { 0x32800003U, true, false }; // 3
            yield return new object[] { 0xB2800003U, true, false }; // -3
            yield return new object[] { 0x32800005U, true, false }; // 5
            yield return new object[] { 0xB2800005U, true, false }; // -5
            yield return new object[] { 0x3280000AU, true, false }; // 10
            yield return new object[] { 0xB280000AU, true, false }; // -10
            yield return new object[] { 0x32000005U, true, false }; // 0.5
            yield return new object[] { 0xB2000005U, true, false }; // -0.5
            yield return new object[] { 0x32000019U, true, false }; // 2.5
            yield return new object[] { 0x3200000FU, true, false }; // 1.5
            yield return new object[] { 0x32800064U, true, false }; // 100
            yield return new object[] { 0x328003E8U, true, false }; // 1000
            yield return new object[] { 0x32000001U, true, false }; // 0.1
            yield return new object[] { 0x32800009U, true, false }; // 9
            yield return new object[] { 0x34000001U, true, false }; // 1E+3
            yield return new object[] { 0x3200000AU, true, false }; // 1.0
            yield return new object[] { 0x318000C8U, true, false }; // 2.00
            yield return new object[] { 0x33000002U, true, false }; // 2E+1
            yield return new object[] { 0x00000001U, false, true }; // epsilon
            yield return new object[] { 0x80000001U, false, true }; // -epsilon
            yield return new object[] { 0x000F423FU, false, true }; // largest_subnormal
            yield return new object[] { 0x800F423FU, false, true }; // -largest_subnormal
            yield return new object[] { 0x03000001U, true, false }; // smallest_normal
            yield return new object[] { 0x83000001U, true, false }; // -smallest_normal
            yield return new object[] { 0x77F8967FU, true, false }; // maxvalue
            yield return new object[] { 0xF7F8967FU, true, false }; // -maxvalue
        }

        [Theory]
        [MemberData(nameof(IsNormalIsSubnormal_TestData))]
        public static void IsNormalIsSubnormalTest(uint value, bool isNormal, bool isSubnormal)
        {
            Decimal32 d;
            // SAFETY: To be audited
            unsafe
            {
                d = Unsafe.BitCast<uint, Decimal32>(value);
            }
            Assert.Equal(isNormal, Decimal32.IsNormal(d));
            Assert.Equal(isSubnormal, Decimal32.IsSubnormal(d));
        }

        public static IEnumerable<object[]> IsInteger_TestData()
        {
            yield return new object[] { 0x7C000000U, false, false, false }; // NaN
            yield return new object[] { 0xFC000000U, false, false, false }; // -NaN
            yield return new object[] { 0x78000000U, false, false, false }; // +Inf
            yield return new object[] { 0xF8000000U, false, false, false }; // -Inf
            yield return new object[] { 0x32800000U, true, true, false }; // 0
            yield return new object[] { 0xB2800000U, true, true, false }; // -0
            yield return new object[] { 0x32800001U, true, false, true }; // 1
            yield return new object[] { 0xB2800001U, true, false, true }; // -1
            yield return new object[] { 0x32800002U, true, true, false }; // 2
            yield return new object[] { 0xB2800002U, true, true, false }; // -2
            yield return new object[] { 0x32800003U, true, false, true }; // 3
            yield return new object[] { 0xB2800003U, true, false, true }; // -3
            yield return new object[] { 0x32800005U, true, false, true }; // 5
            yield return new object[] { 0xB2800005U, true, false, true }; // -5
            yield return new object[] { 0x3280000AU, true, true, false }; // 10
            yield return new object[] { 0xB280000AU, true, true, false }; // -10
            yield return new object[] { 0x32000005U, false, false, false }; // 0.5
            yield return new object[] { 0xB2000005U, false, false, false }; // -0.5
            yield return new object[] { 0x32000019U, false, false, false }; // 2.5
            yield return new object[] { 0x3200000FU, false, false, false }; // 1.5
            yield return new object[] { 0x32800064U, true, true, false }; // 100
            yield return new object[] { 0x328003E8U, true, true, false }; // 1000
            yield return new object[] { 0x32000001U, false, false, false }; // 0.1
            yield return new object[] { 0x32800009U, true, false, true }; // 9
            yield return new object[] { 0x34000001U, true, true, false }; // 1E+3
            yield return new object[] { 0x3200000AU, true, false, true }; // 1.0
            yield return new object[] { 0x318000C8U, true, true, false }; // 2.00
            yield return new object[] { 0x33000002U, true, true, false }; // 2E+1
            yield return new object[] { 0x00000001U, false, false, false }; // epsilon
            yield return new object[] { 0x80000001U, false, false, false }; // -epsilon
            yield return new object[] { 0x000F423FU, false, false, false }; // largest_subnormal
            yield return new object[] { 0x800F423FU, false, false, false }; // -largest_subnormal
            yield return new object[] { 0x03000001U, false, false, false }; // smallest_normal
            yield return new object[] { 0x83000001U, false, false, false }; // -smallest_normal
            yield return new object[] { 0x77F8967FU, true, true, false }; // maxvalue
            yield return new object[] { 0xF7F8967FU, true, true, false }; // -maxvalue
        }

        [Theory]
        [MemberData(nameof(IsInteger_TestData))]
        public static void IsIntegerTest(uint value, bool isInteger, bool isEvenInteger, bool isOddInteger)
        {
            Decimal32 d;
            // SAFETY: To be audited
            unsafe
            {
                d = Unsafe.BitCast<uint, Decimal32>(value);
            }
            Assert.Equal(isInteger, Decimal32.IsInteger(d));
            Assert.Equal(isEvenInteger, Decimal32.IsEvenInteger(d));
            Assert.Equal(isOddInteger, Decimal32.IsOddInteger(d));
        }

        public static IEnumerable<object[]> MaxMagnitude_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800005U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0x32800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x7C000000U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0x7C000000U };
            yield return new object[] { 0xB2800005U, 0x78000000U, 0x78000000U };
            yield return new object[] { 0x7E001234U, 0x32800005U, 0x7C001234U }; // non-canonical NaN operand is canonicalized
            yield return new object[] { 0x32800005U, 0x7C0FFFFFU, 0x7C000000U }; // non-canonical NaN operand is canonicalized
        }

        [Theory]
        [MemberData(nameof(MaxMagnitude_TestData))]
        public static void MaxMagnitudeTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.MaxMagnitude(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> MinMagnitude_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800003U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0xB2800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0xB2800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x7C000000U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0x7C000000U };
            yield return new object[] { 0xB2800005U, 0x78000000U, 0xB2800005U };
            yield return new object[] { 0x7E001234U, 0x32800005U, 0x7C001234U }; // non-canonical NaN operand is canonicalized
            yield return new object[] { 0x32800005U, 0x7C0FFFFFU, 0x7C000000U }; // non-canonical NaN operand is canonicalized
        }

        [Theory]
        [MemberData(nameof(MinMagnitude_TestData))]
        public static void MinMagnitudeTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.MinMagnitude(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> MaxMagnitudeNumber_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800005U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0x32800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x32800003U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0xF8000000U };
            yield return new object[] { 0xB2800005U, 0x78000000U, 0x78000000U };
            yield return new object[] { 0x7E001234U, 0x32800005U, 0x32800005U }; // non-canonical NaN dropped in favor of the number
            yield return new object[] { 0x7E001234U, 0x7C0FFFFFU, 0x7C001234U }; // both NaN -> first operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MaxMagnitudeNumber_TestData))]
        public static void MaxMagnitudeNumberTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.MaxMagnitudeNumber(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> MinMagnitudeNumber_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800003U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0xB2800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0xB2800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x32800003U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0xF8000000U };
            yield return new object[] { 0xB2800005U, 0x78000000U, 0xB2800005U };
            yield return new object[] { 0x7E001234U, 0x32800005U, 0x32800005U }; // non-canonical NaN dropped in favor of the number
            yield return new object[] { 0x7E001234U, 0x7C0FFFFFU, 0x7C001234U }; // both NaN -> first operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MinMagnitudeNumber_TestData))]
        public static void MinMagnitudeNumberTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.MinMagnitudeNumber(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> MultiplyAddEstimate_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800002U, 0x32800011U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0x32800002U, 0xB280000DU };
            yield return new object[] { 0x32000001U, 0x32000001U, 0x32800001U, 0x31800065U };
            yield return new object[] { 0x32800002U, 0x32000019U, 0xB2000005U, 0x3200002DU };
            yield return new object[] { 0x3280000AU, 0x3280000AU, 0x32800001U, 0x32800065U };
            yield return new object[] { 0x7C000000U, 0x32800002U, 0x32800003U, 0x7C000000U };
            yield return new object[] { 0x78000000U, 0x32800000U, 0x32800001U, 0x7C000000U };
            yield return new object[] { 0x32800002U, 0x32800003U, 0xF8000000U, 0xF8000000U };
        }

        [Theory]
        [MemberData(nameof(MultiplyAddEstimate_TestData))]
        public static void MultiplyAddEstimateTest(uint left, uint right, uint addend, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.MultiplyAddEstimate(Unsafe.BitCast<uint, Decimal32>(left), Unsafe.BitCast<uint, Decimal32>(right), Unsafe.BitCast<uint, Decimal32>(addend))));
            }
        }

        public static IEnumerable<object[]> Max_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800005U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800003U };
            yield return new object[] { 0xB2800005U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x3200000AU, 0x31800064U, 0x31800064U };
            yield return new object[] { 0x33000002U, 0x32800014U, 0x32800014U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0x32800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x7C000000U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0xFC000000U, 0xB2800003U, 0xFC000000U };
            yield return new object[] { 0x32800003U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x7C000000U, 0xFC000000U, 0x7C000000U };
            yield return new object[] { 0x78000000U, 0x32800003U, 0x78000000U };
            yield return new object[] { 0x32800003U, 0xF8000000U, 0x32800003U };
            yield return new object[] { 0xF8000000U, 0x78000000U, 0x78000000U };
            yield return new object[] { 0x78000000U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0x7C000000U };
            yield return new object[] { 0x7E001234U, 0x32800005U, 0x7C001234U }; // non-canonical NaN operand is canonicalized
            yield return new object[] { 0x32800005U, 0x7C0FFFFFU, 0x7C000000U }; // non-canonical NaN operand is canonicalized
        }

        [Theory]
        [MemberData(nameof(Max_TestData))]
        public static void MaxTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Max(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> Min_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800003U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0xB2800005U, 0xB2800003U, 0xB2800005U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x3200000AU, 0x31800064U, 0x31800064U };
            yield return new object[] { 0x33000002U, 0x32800014U, 0x32800014U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0xB2800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0xB2800000U };
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x7C000000U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0xFC000000U, 0xB2800003U, 0xFC000000U };
            yield return new object[] { 0x32800003U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x7C000000U, 0xFC000000U, 0x7C000000U };
            yield return new object[] { 0x78000000U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0xF8000000U, 0xF8000000U };
            yield return new object[] { 0xF8000000U, 0x78000000U, 0xF8000000U };
            yield return new object[] { 0x78000000U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0x7C000000U };
            yield return new object[] { 0x7E001234U, 0x32800005U, 0x7C001234U }; // non-canonical NaN operand is canonicalized
            yield return new object[] { 0x32800005U, 0x7C0FFFFFU, 0x7C000000U }; // non-canonical NaN operand is canonicalized
        }

        [Theory]
        [MemberData(nameof(Min_TestData))]
        public static void MinTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Min(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> MaxNative_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800005U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800003U };
            yield return new object[] { 0xB2800005U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x3200000AU, 0x31800064U, 0x31800064U };
            yield return new object[] { 0x33000002U, 0x32800014U, 0x32800014U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0xB2800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0xFC000000U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x7C000000U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x78000000U, 0x32800003U, 0x78000000U };
            yield return new object[] { 0x32800003U, 0xF8000000U, 0x32800003U };
            yield return new object[] { 0xF8000000U, 0x78000000U, 0x78000000U };
            yield return new object[] { 0x78000000U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0xF8000000U };
            yield return new object[] { 0x32800005U, 0x7E001234U, 0x7C001234U }; // NaN operand wins and is canonicalized
            yield return new object[] { 0x7E001234U, 0x7C0FFFFFU, 0x7C000000U }; // both NaN -> second operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MaxNative_TestData))]
        public static void MaxNativeTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.MaxNative(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> MinNative_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800003U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0xB2800005U, 0xB2800003U, 0xB2800005U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x3200000AU, 0x31800064U, 0x31800064U };
            yield return new object[] { 0x33000002U, 0x32800014U, 0x32800014U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0xB2800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0xFC000000U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x7C000000U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x78000000U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0xF8000000U, 0xF8000000U };
            yield return new object[] { 0xF8000000U, 0x78000000U, 0xF8000000U };
            yield return new object[] { 0x78000000U, 0x7C000000U, 0x7C000000U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0xF8000000U };
            yield return new object[] { 0x32800005U, 0x7E001234U, 0x7C001234U }; // NaN operand wins and is canonicalized
            yield return new object[] { 0x7E001234U, 0x7C0FFFFFU, 0x7C000000U }; // both NaN -> second operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MinNative_TestData))]
        public static void MinNativeTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.MinNative(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> MaxNumber_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800005U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0x32800005U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800003U };
            yield return new object[] { 0xB2800005U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x3200000AU, 0x31800064U, 0x31800064U };
            yield return new object[] { 0x33000002U, 0x32800014U, 0x32800014U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0x32800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x32800003U };
            yield return new object[] { 0xFC000000U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xFC000000U, 0x32800003U };
            yield return new object[] { 0x7C000000U, 0xFC000000U, 0x7C000000U };
            yield return new object[] { 0x78000000U, 0x32800003U, 0x78000000U };
            yield return new object[] { 0x32800003U, 0xF8000000U, 0x32800003U };
            yield return new object[] { 0xF8000000U, 0x78000000U, 0x78000000U };
            yield return new object[] { 0x78000000U, 0x7C000000U, 0x78000000U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0xF8000000U };
            yield return new object[] { 0x7E001234U, 0x32800005U, 0x32800005U }; // non-canonical NaN dropped in favor of the number
            yield return new object[] { 0x7E001234U, 0x7C0FFFFFU, 0x7C001234U }; // both NaN -> first operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MaxNumber_TestData))]
        public static void MaxNumberTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.MaxNumber(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> MinNumber_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800003U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800005U };
            yield return new object[] { 0xB2800005U, 0xB2800003U, 0xB2800005U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x3200000AU, 0x31800064U, 0x31800064U };
            yield return new object[] { 0x33000002U, 0x32800014U, 0x32800014U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0xB2800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0xB2800000U };
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x32800003U };
            yield return new object[] { 0xFC000000U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0x32800003U, 0xFC000000U, 0x32800003U };
            yield return new object[] { 0x7C000000U, 0xFC000000U, 0x7C000000U };
            yield return new object[] { 0x78000000U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0xF8000000U, 0xF8000000U };
            yield return new object[] { 0xF8000000U, 0x78000000U, 0xF8000000U };
            yield return new object[] { 0x78000000U, 0x7C000000U, 0x78000000U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0xF8000000U };
            yield return new object[] { 0x7E001234U, 0x32800005U, 0x32800005U }; // non-canonical NaN dropped in favor of the number
            yield return new object[] { 0x7E001234U, 0x7C0FFFFFU, 0x7C001234U }; // both NaN -> first operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MinNumber_TestData))]
        public static void MinNumberTest(uint x, uint y, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.MinNumber(Unsafe.BitCast<uint, Decimal32>(x), Unsafe.BitCast<uint, Decimal32>(y))));
            }
        }

        public static IEnumerable<object[]> CopySign_TestData()
        {
            yield return new object[] { 0x32800003U, 0x32800005U, 0x32800003U };
            yield return new object[] { 0x32800005U, 0x32800003U, 0x32800005U };
            yield return new object[] { 0xB2800003U, 0x32800005U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0xB2800005U, 0xB2800003U };
            yield return new object[] { 0xB2800003U, 0xB2800005U, 0xB2800003U };
            yield return new object[] { 0xB2800005U, 0xB2800003U, 0xB2800005U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0xB2800003U };
            yield return new object[] { 0xB2800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x32800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x3200000AU, 0x31800064U, 0x3200000AU };
            yield return new object[] { 0x33000002U, 0x32800014U, 0x33000002U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0xB2800000U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x32800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x7C000000U, 0x32800003U, 0x7C000000U };
            yield return new object[] { 0x32800003U, 0x7C000000U, 0x32800003U };
            yield return new object[] { 0xFC000000U, 0xB2800003U, 0xFC000000U };
            yield return new object[] { 0x32800003U, 0xFC000000U, 0xB2800003U };
            yield return new object[] { 0x7C000000U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x78000000U, 0x32800003U, 0x78000000U };
            yield return new object[] { 0x32800003U, 0xF8000000U, 0xB2800003U };
            yield return new object[] { 0xF8000000U, 0x78000000U, 0x78000000U };
            yield return new object[] { 0x78000000U, 0x7C000000U, 0x78000000U };
            yield return new object[] { 0x7C000000U, 0xF8000000U, 0xFC000000U };
        }

        [Theory]
        [MemberData(nameof(CopySign_TestData))]
        public static void CopySignTest(uint value, uint sign, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.CopySign(Unsafe.BitCast<uint, Decimal32>(value), Unsafe.BitCast<uint, Decimal32>(sign))));
            }
        }

        public static IEnumerable<object[]> Sign_TestData()
        {
            yield return new object[] { 0x32800000U, 0 };
            yield return new object[] { 0xB2800000U, 0 };
            yield return new object[] { 0x32800001U, 1 };
            yield return new object[] { 0xB2800001U, -1 };
            yield return new object[] { 0x32800005U, 1 };
            yield return new object[] { 0xB2800005U, -1 };
            yield return new object[] { 0x32000005U, 1 };
            yield return new object[] { 0xB2000005U, -1 };
            yield return new object[] { 0x3200000AU, 1 };
            yield return new object[] { 0x33000002U, 1 };
            yield return new object[] { 0x31000001U, 1 };
            yield return new object[] { 0x78000000U, 1 };
            yield return new object[] { 0xF8000000U, -1 };
        }

        [Theory]
        [MemberData(nameof(Sign_TestData))]
        public static void SignTest(uint value, int expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Decimal32.Sign(Unsafe.BitCast<uint, Decimal32>(value)));
            }
        }

        [Fact]
        public static void SignNaNTest()
        {
            Assert.Throws<ArithmeticException>(() => Decimal32.Sign(Decimal32.NaN));
            Assert.Throws<ArithmeticException>(() => Decimal32.Sign(-Decimal32.NaN));
        }

        public static IEnumerable<object[]> Clamp_TestData()
        {
            yield return new object[] { 0x32800005U, 0x32800001U, 0x3280000AU, 0x32800005U };
            yield return new object[] { 0xB2800005U, 0x32800001U, 0x3280000AU, 0x32800001U };
            yield return new object[] { 0x3280000FU, 0x32800001U, 0x3280000AU, 0x3280000AU };
            yield return new object[] { 0x32800001U, 0x32800001U, 0x3280000AU, 0x32800001U };
            yield return new object[] { 0x3280000AU, 0x32800001U, 0x3280000AU, 0x3280000AU };
            yield return new object[] { 0x32000019U, 0x32800002U, 0x32800003U, 0x32000019U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x7C000000U, 0x32800001U, 0x3280000AU, 0x7C000000U };
            yield return new object[] { 0x78000000U, 0x32800001U, 0x3280000AU, 0x3280000AU };
            yield return new object[] { 0xF8000000U, 0x32800001U, 0x3280000AU, 0x32800001U };
        }

        [Theory]
        [MemberData(nameof(Clamp_TestData))]
        public static void ClampTest(uint value, uint min, uint max, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.Clamp(Unsafe.BitCast<uint, Decimal32>(value), Unsafe.BitCast<uint, Decimal32>(min), Unsafe.BitCast<uint, Decimal32>(max))));
            }
        }

        [Fact]
        public static void ClampMinGreaterThanMaxTest()
        {
            Assert.Throws<ArgumentException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Decimal32.Clamp(Decimal32.One, Unsafe.BitCast<uint, Decimal32>(0x3280000AU), Unsafe.BitCast<uint, Decimal32>(0x32800001U));
                }
            });
        }

        public static IEnumerable<object[]> ClampNative_TestData()
        {
            yield return new object[] { 0x32800005U, 0x32800001U, 0x3280000AU, 0x32800005U };
            yield return new object[] { 0xB2800005U, 0x32800001U, 0x3280000AU, 0x32800001U };
            yield return new object[] { 0x3280000FU, 0x32800001U, 0x3280000AU, 0x3280000AU };
            yield return new object[] { 0x32800001U, 0x32800001U, 0x3280000AU, 0x32800001U };
            yield return new object[] { 0x3280000AU, 0x32800001U, 0x3280000AU, 0x3280000AU };
            yield return new object[] { 0x32000019U, 0x32800002U, 0x32800003U, 0x32000019U };
            yield return new object[] { 0xB2800000U, 0x32800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x32800000U, 0xB2800000U, 0x32800000U, 0x32800000U };
            yield return new object[] { 0x32800003U, 0xB2800003U, 0x32800003U, 0x32800003U };
            yield return new object[] { 0x7C000000U, 0x32800001U, 0x3280000AU, 0x32800001U };
            yield return new object[] { 0x78000000U, 0x32800001U, 0x3280000AU, 0x3280000AU };
            yield return new object[] { 0xF8000000U, 0x32800001U, 0x3280000AU, 0x32800001U };
        }

        [Theory]
        [MemberData(nameof(ClampNative_TestData))]
        public static void ClampNativeTest(uint value, uint min, uint max, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(Decimal32.ClampNative(Unsafe.BitCast<uint, Decimal32>(value), Unsafe.BitCast<uint, Decimal32>(min), Unsafe.BitCast<uint, Decimal32>(max))));
            }
        }

        [Fact]
        public static void ClampNativeMinGreaterThanMaxTest()
        {
            Assert.Throws<ArgumentException>(() =>
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Decimal32.ClampNative(Decimal32.One, Unsafe.BitCast<uint, Decimal32>(0x3280000AU), Unsafe.BitCast<uint, Decimal32>(0x32800001U));
                }
            });
        }

        [Fact]
        public static void CreateFromSourceTest()
        {
            // Create* forwards to the widening conversion operators, so bit-for-bit equality with
            // the corresponding operator confirms the dispatch. The conversion math itself is
            // covered exhaustively by the Intel reference vectors above.
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)123), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateChecked<int>(123)));
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)123), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateSaturating<int>(123)));
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)123), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateTruncating<int>(123)));

                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)(byte)255), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateChecked<byte>(255)));
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)(-5L)), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateChecked<long>(-5)));
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)1.5f), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateChecked<float>(1.5f)));
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)1.5), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateChecked<double>(1.5)));
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)1.5m), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateChecked<decimal>(1.5m)));
            }

            // The same type is returned unchanged, preserving the exact cohort member.
            Decimal32 value = (Decimal32)123456;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>(value), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateChecked<Decimal32>(value)));

                // Cross-decimal conversions forward to the widening / narrowing operators.
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)(Decimal64)123), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateChecked<Decimal64>((Decimal64)123)));
                Assert.Equal(Unsafe.BitCast<Decimal32, uint>((Decimal32)(Decimal128)123), Unsafe.BitCast<Decimal32, uint>(Decimal32.CreateChecked<Decimal128>((Decimal128)123)));
            }
        }

        [Fact]
        public static void CreateToIntegerCheckedTest()
        {
            // The reverse direction (int.CreateChecked(Decimal32)) routes through Decimal32's
            // TryConvertToChecked, which throws on overflow, NaN, or infinity.
            Assert.Equal(123, int.CreateChecked((Decimal32)123));

            Assert.Throws<OverflowException>(() => byte.CreateChecked((Decimal32)300));
            Assert.Throws<OverflowException>(() => byte.CreateChecked((Decimal32)(-1)));
            Assert.Throws<OverflowException>(() => byte.CreateChecked(Decimal32.NaN));
            Assert.Throws<OverflowException>(() => byte.CreateChecked(Decimal32.PositiveInfinity));
            Assert.Throws<OverflowException>(() => byte.CreateChecked(Decimal32.NegativeInfinity));

            // A negative value in the open interval (-1, 0) truncates toward zero into range, so a
            // checked conversion to an unsigned target returns zero rather than throwing, matching
            // checked((byte)(-0.5)) and the binary floating-point to integer conversions.
            Assert.Equal((byte)0, byte.CreateChecked((Decimal32)(-0.5m)));
        }

        [Fact]
        public static void CreateToIntegerSaturatingTest()
        {
            // TryConvertToSaturating and TryConvertToTruncating share the saturating integer
            // operators: NaN becomes zero and out-of-range values clamp to the target's bounds.
            Assert.Equal((byte)200, byte.CreateSaturating((Decimal32)200));
            Assert.Equal(byte.MaxValue, byte.CreateSaturating((Decimal32)300));
            Assert.Equal((byte)0, byte.CreateSaturating((Decimal32)(-1)));
            Assert.Equal((byte)0, byte.CreateSaturating(Decimal32.NaN));
            Assert.Equal(byte.MaxValue, byte.CreateSaturating(Decimal32.PositiveInfinity));
            Assert.Equal((byte)0, byte.CreateSaturating(Decimal32.NegativeInfinity));

            // Truncating toward zero drops the fractional part.
            Assert.Equal(123, int.CreateTruncating((Decimal32)123.9m));
            Assert.Equal(byte.MaxValue, byte.CreateTruncating((Decimal32)300));
        }

        [Fact]
        public static void CreateToSystemDecimalTest()
        {
            // Saturating clamps to System.Decimal's range and maps NaN to zero.
            Assert.Equal(1.5m, decimal.CreateSaturating((Decimal32)1.5m));
            Assert.Equal(decimal.MaxValue, decimal.CreateSaturating(Decimal32.MaxValue));
            Assert.Equal(decimal.MinValue, decimal.CreateSaturating(Decimal32.MinValue));
            Assert.Equal(0.0m, decimal.CreateSaturating(Decimal32.NaN));

            // The nearest Decimal32 to decimal.MaxValue/MinValue rounds inward, so it stays in range and
            // round-trips through the (decimal) cast without saturating or overflowing.
            Assert.Equal((decimal)(Decimal32)decimal.MaxValue, decimal.CreateSaturating((Decimal32)decimal.MaxValue));
            Assert.Equal((decimal)(Decimal32)decimal.MinValue, decimal.CreateSaturating((Decimal32)decimal.MinValue));

            // Checked throws when the value cannot be represented, matching the (decimal) operator.
            Assert.Equal(1.5m, decimal.CreateChecked((Decimal32)1.5m));
            Assert.Throws<OverflowException>(() => decimal.CreateChecked(Decimal32.MaxValue));
            Assert.Throws<OverflowException>(() => decimal.CreateChecked(Decimal32.NaN));
        }

        public static IEnumerable<object[]> op_Modulus_TestData()
        {
            yield return new object[] { 0x30800000U, 0x3B802494U, 0x30800000U };
            yield return new object[] { 0x03800001U, 0xD9816ABDU, 0x03800001U };
            yield return new object[] { 0x220005D4U, 0x9C814F1CU, 0x1C80D12CU };
            yield return new object[] { 0xBE8024DDU, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x0719EB11U, 0xF11248EDU, 0x0719EB11U };
            yield return new object[] { 0x588E93BAU, 0x09800000U, 0x7C000000U };
            yield return new object[] { 0x3F8E737BU, 0x59800005U, 0x3F8E737BU };
            yield return new object[] { 0xBD0CC3EAU, 0xD600096BU, 0xBD0CC3EAU };
            yield return new object[] { 0xD5811B28U, 0x6245C247U, 0x895CDC6DU };
            yield return new object[] { 0x4B000008U, 0xF8000000U, 0x4B000008U };
            yield return new object[] { 0xC0800011U, 0xD7000000U, 0x7C000000U };
            yield return new object[] { 0xCD824997U, 0x0E801B4AU, 0x8E800298U };
            yield return new object[] { 0x58800000U, 0x2B001201U, 0x2B000000U };
            yield return new object[] { 0x44009111U, 0x3D800000U, 0x7C000000U };
            yield return new object[] { 0x11000052U, 0x4E936B7DU, 0x11000052U };
            yield return new object[] { 0xF8000000U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0xDF815AC4U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x070008A0U, 0xC3064EB3U, 0x070008A0U };
            yield return new object[] { 0xDD000004U, 0xDC000009U, 0xDC000004U };
            yield return new object[] { 0xDA08333FU, 0xCA800056U, 0xCA800036U };
            yield return new object[] { 0xAA001D5CU, 0x86827828U, 0x86816690U };
            yield return new object[] { 0x9F85DA07U, 0x389FE11CU, 0x9F85DA07U };
            yield return new object[] { 0xD70013AAU, 0xC5844302U, 0xC581626CU };
            yield return new object[] { 0xAA80890CU, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x96800218U, 0x3881296CU, 0x96800218U };
            yield return new object[] { 0x4F000000U, 0x19000001U, 0x19000000U };
            yield return new object[] { 0x9E800008U, 0x800D7106U, 0x8008A836U };
            yield return new object[] { 0xF8000000U, 0xCC000000U, 0x7C000000U };
            yield return new object[] { 0x120DBC9EU, 0xD60049FBU, 0x120DBC9EU };
            yield return new object[] { 0x92000C66U, 0xF8000000U, 0x92000C66U };
            yield return new object[] { 0x41CFB625U, 0xF8000000U, 0x41CFB625U };
            yield return new object[] { 0x912AE74FU, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0xA10018DBU, 0xA380107BU, 0xA10018DBU };
            yield return new object[] { 0x78000000U, 0x8D0137A3U, 0x7C000000U };
            yield return new object[] { 0xFC000000U, 0xE8E1DBD4U, 0xFC000000U };
            yield return new object[] { 0x42000000U, 0xB2800000U, 0x7C000000U };
            yield return new object[] { 0xAE800000U, 0x53800007U, 0xAE800000U };
            yield return new object[] { 0xB1800002U, 0xFC000000U, 0xFC000000U };
            yield return new object[] { 0x98000D0EU, 0xF8000000U, 0x98000D0EU };
            yield return new object[] { 0x84C31037U, 0x97000D9FU, 0x84C31037U };
        }

        [Theory]
        [MemberData(nameof(op_Modulus_TestData))]
        public static void op_Modulus(uint left, uint right, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Unsafe.BitCast<uint, Decimal32>(left) % Unsafe.BitCast<uint, Decimal32>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        public static IEnumerable<object[]> RoundToDigits_TestData()
        {
            yield return new object[] { 0xFC000000U, 0, MidpointRounding.ToEven, 0xFC000000U }; // canonical NaN passes through
            yield return new object[] { 0x7E001234U, 0, MidpointRounding.ToEven, 0x7C001234U }; // signaling NaN -> quiet NaN (payload preserved)
            yield return new object[] { 0x7C0FFFFFU, 3, MidpointRounding.ToZero, 0x7C000000U }; // out-of-range NaN payload cleared
            yield return new object[] { 0xFE000000U, 2, MidpointRounding.ToNegativeInfinity, 0xFC000000U }; // negative signaling NaN -> quiet NaN (sign preserved)
            yield return new object[] { 0x78000000U, 3, MidpointRounding.AwayFromZero, 0x78000000U }; // +Inf passes through
            yield return new object[] { 0xF8000000U, 2, MidpointRounding.ToPositiveInfinity, 0xF8000000U }; // -Inf passes through
            yield return new object[] { 0x32000019U, 0, MidpointRounding.ToEven, 0x32800002U }; // 2.5 -> 2 (ToEven)
            yield return new object[] { 0x32000019U, 0, MidpointRounding.AwayFromZero, 0x32800003U }; // 2.5 -> 3 (AwayFromZero)
            yield return new object[] { 0x32000023U, 0, MidpointRounding.ToEven, 0x32800004U }; // 3.5 -> 4 (ToEven)
            yield return new object[] { 0x32000005U, 0, MidpointRounding.ToEven, 0x32800000U }; // 0.5 -> 0 (ToEven)
            yield return new object[] { 0x32000005U, 0, MidpointRounding.ToPositiveInfinity, 0x32800001U }; // 0.5 -> 1 (ToPositiveInfinity)
            yield return new object[] { 0xB2000005U, 0, MidpointRounding.ToNegativeInfinity, 0xB2800001U }; // -0.5 -> -1 (ToNegativeInfinity)
            yield return new object[] { 0xB1800019U, 0, MidpointRounding.ToPositiveInfinity, 0xB2800000U }; // -0.25 -> -0 (ToPositiveInfinity)
            yield return new object[] { 0xB1800019U, 0, MidpointRounding.ToNegativeInfinity, 0xB2800001U }; // -0.25 -> -1 (ToNegativeInfinity)
            yield return new object[] { 0x31800019U, 0, MidpointRounding.ToZero, 0x32800000U }; // 0.25 -> 0 (ToZero)
            yield return new object[] { 0x32000005U, 5, MidpointRounding.ToEven, 0x32000005U }; // already finer than target, no-op
            yield return new object[] { 0xB2000000U, 0, MidpointRounding.ToNegativeInfinity, 0xB2800000U }; // -0 stays -0 (ToNegativeInfinity)
            yield return new object[] { 0x3101E240U, 2, MidpointRounding.ToEven, 0x3180303AU }; // 123.456 -> 123.46 (ToEven)
            yield return new object[] { 0x2280020DU, 7, MidpointRounding.ToNegativeInfinity, 0x2F000000U };
            yield return new object[] { 0xD9800006U, 8, MidpointRounding.ToNegativeInfinity, 0xD9800006U };
            yield return new object[] { 0xB4001656U, 3, MidpointRounding.ToZero, 0xB4001656U };
            yield return new object[] { 0x9604DAA5U, 4, MidpointRounding.AwayFromZero, 0xB0800000U };
            yield return new object[] { 0x2880005AU, 8, MidpointRounding.ToZero, 0x2E800000U };
            yield return new object[] { 0xA0000037U, 5, MidpointRounding.ToEven, 0xB0000000U };
            yield return new object[] { 0xA8000000U, 3, MidpointRounding.ToPositiveInfinity, 0xB1000000U };
            yield return new object[] { 0x2A8B1C9BU, 6, MidpointRounding.ToNegativeInfinity, 0x2F800000U };
            yield return new object[] { 0x060006D9U, 2, MidpointRounding.ToEven, 0x31800000U };
            yield return new object[] { 0x9A000289U, 2, MidpointRounding.ToNegativeInfinity, 0xB1800001U };
            yield return new object[] { 0x1D80009CU, 2, MidpointRounding.ToZero, 0x31800000U };
            yield return new object[] { 0x5981B2C3U, 8, MidpointRounding.ToPositiveInfinity, 0x5981B2C3U };
            yield return new object[] { 0x188EEC20U, 2, MidpointRounding.ToPositiveInfinity, 0x31800001U };
            yield return new object[] { 0x5B01FC6AU, 0, MidpointRounding.ToNegativeInfinity, 0x5B01FC6AU };
            yield return new object[] { 0x57801F86U, 1, MidpointRounding.ToEven, 0x57801F86U };
            yield return new object[] { 0x28800000U, 1, MidpointRounding.ToNegativeInfinity, 0x32000000U };
            yield return new object[] { 0x5B01246AU, 7, MidpointRounding.AwayFromZero, 0x5B01246AU };
            yield return new object[] { 0x2A000000U, 3, MidpointRounding.ToNegativeInfinity, 0x31000000U };
            yield return new object[] { 0xAC800000U, 3, MidpointRounding.ToNegativeInfinity, 0xB1000000U };
            yield return new object[] { 0x26B74A57U, 0, MidpointRounding.ToZero, 0x32800000U };
            yield return new object[] { 0xFC000000U, 7, MidpointRounding.ToEven, 0xFC000000U };
            yield return new object[] { 0xDC800000U, 3, MidpointRounding.ToZero, 0xDC800000U };
            yield return new object[] { 0xAE000000U, 7, MidpointRounding.ToEven, 0xAF000000U };
            yield return new object[] { 0x39000000U, 8, MidpointRounding.ToNegativeInfinity, 0x39000000U };
            yield return new object[] { 0x82800000U, 5, MidpointRounding.ToEven, 0xB0000000U };
            yield return new object[] { 0x96800042U, 3, MidpointRounding.ToPositiveInfinity, 0xB1000000U };
            yield return new object[] { 0x4B8009DAU, 6, MidpointRounding.ToPositiveInfinity, 0x4B8009DAU };
            yield return new object[] { 0xB3800014U, 2, MidpointRounding.ToEven, 0xB3800014U };
            yield return new object[] { 0xA90015F5U, 4, MidpointRounding.ToNegativeInfinity, 0xB0800001U };
            yield return new object[] { 0x78000000U, 3, MidpointRounding.ToZero, 0x78000000U };
            yield return new object[] { 0xD4801DA3U, 5, MidpointRounding.ToEven, 0xD4801DA3U };
            yield return new object[] { 0x08016897U, 1, MidpointRounding.ToPositiveInfinity, 0x32000001U };
            yield return new object[] { 0xB5000000U, 0, MidpointRounding.ToZero, 0xB5000000U };
            yield return new object[] { 0xFC000000U, 2, MidpointRounding.ToNegativeInfinity, 0xFC000000U };
            yield return new object[] { 0xD02E0F8DU, 6, MidpointRounding.ToZero, 0xD02E0F8DU };
            yield return new object[] { 0x9980236DU, 6, MidpointRounding.AwayFromZero, 0xAF800000U };
            yield return new object[] { 0x3980E252U, 7, MidpointRounding.ToEven, 0x3980E252U };
            yield return new object[] { 0x9B8B73CFU, 6, MidpointRounding.ToEven, 0xAF800000U };
            yield return new object[] { 0x2E00034EU, 0, MidpointRounding.AwayFromZero, 0x32800000U };
            yield return new object[] { 0xAE8C7F3EU, 9, MidpointRounding.ToPositiveInfinity, 0xAE8C7F3EU };
        }

        [Theory]
        [MemberData(nameof(RoundToDigits_TestData))]
        public static void RoundToDigits(uint value, int digits, MidpointRounding mode, uint expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal32 result = Decimal32.Round(Unsafe.BitCast<uint, Decimal32>(value), digits, mode);
                Assert.Equal(expected, Unsafe.BitCast<Decimal32, uint>(result));
            }
        }

        [Fact]
        public static void RoundConvenienceOverloads()
        {
            Decimal32 x;
            // SAFETY: To be audited
            unsafe
            {
                x = Unsafe.BitCast<uint, Decimal32>(0x32000019U); // 2.5
            }

            Assert.Equal(Decimal32.Round(x, 0, MidpointRounding.ToPositiveInfinity), Decimal32.Ceiling(x));
            Assert.Equal(Decimal32.Round(x, 0, MidpointRounding.ToNegativeInfinity), Decimal32.Floor(x));
            Assert.Equal(Decimal32.Round(x, 0, MidpointRounding.ToZero), Decimal32.Truncate(x));
            Assert.Equal(Decimal32.Round(x, 0, MidpointRounding.ToEven), Decimal32.Round(x));
            Assert.Equal(Decimal32.Round(x, 0, MidpointRounding.AwayFromZero), Decimal32.Round(x, MidpointRounding.AwayFromZero));
            Assert.Equal(Decimal32.Round(x, 2, MidpointRounding.ToEven), Decimal32.Round(x, 2));
        }

        [Fact]
        public static void IFloatingPoint_ExponentAndSignificand()
        {
            IFloatingPoint<Decimal32> value;
            // SAFETY: To be audited
            unsafe
            {
                value = Unsafe.BitCast<uint, Decimal32>(0x31803039U); // 123.45
            }

            Assert.Equal(sizeof(int), value.GetExponentByteCount());
            Assert.Equal(sizeof(uint), value.GetSignificandByteCount());

            Span<byte> exponent = stackalloc byte[value.GetExponentByteCount()];
            Assert.True(value.TryWriteExponentLittleEndian(exponent, out int exponentWritten));
            Assert.Equal(sizeof(int), exponentWritten);
            Assert.Equal(-2, BinaryPrimitives.ReadInt32LittleEndian(exponent));

            Span<byte> significand = stackalloc byte[value.GetSignificandByteCount()];
            Assert.True(value.TryWriteSignificandLittleEndian(significand, out int significandWritten));
            Assert.Equal(sizeof(uint), significandWritten);
            Assert.Equal(12345u, BinaryPrimitives.ReadUInt32LittleEndian(significand));

            Assert.Equal(2, value.GetExponentShortestBitLength());
            Assert.Equal(24, value.GetSignificandBitLength());

            Span<byte> exponentBigEndian = stackalloc byte[value.GetExponentByteCount()];
            Assert.True(value.TryWriteExponentBigEndian(exponentBigEndian, out exponentWritten));
            Assert.Equal(sizeof(int), exponentWritten);
            Assert.Equal(-2, BinaryPrimitives.ReadInt32BigEndian(exponentBigEndian));

            Span<byte> significandBigEndian = stackalloc byte[value.GetSignificandByteCount()];
            Assert.True(value.TryWriteSignificandBigEndian(significandBigEndian, out significandWritten));
            Assert.Equal(sizeof(uint), significandWritten);
            Assert.Equal(12345u, BinaryPrimitives.ReadUInt32BigEndian(significandBigEndian));

            // A non-negative exponent exercises the other GetExponentShortestBitLength branch.
            // SAFETY: To be audited
            unsafe
            {
                IFloatingPoint<Decimal32> integer = Unsafe.BitCast<uint, Decimal32>(0x32803039U); // 12345
                Assert.Equal(0, integer.GetExponentShortestBitLength());

                Assert.Equal(123, Decimal32.ConvertToInteger<int>(Unsafe.BitCast<uint, Decimal32>(0x31803039U)));
            }
        }

        [Fact]
        public static void IDecimalFloatingPointIeee754_GenericSurface()
        {
            GenericIeee754Surface.Verify<Decimal32>();
        }

    }
}
