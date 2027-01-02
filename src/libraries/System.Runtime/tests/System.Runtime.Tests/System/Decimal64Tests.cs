// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using Xunit;

namespace System.Tests
{
    public class Decimal64Tests
    {
        [Theory]
        [InlineData("-883.2925549776085", "2.45990008214473e-384")]
        public static void ExpSubnormalRoundingTest(string input, string expected)
        {
            Assert.Equal(Decimal64.Parse(expected, CultureInfo.InvariantCulture),
                Decimal64.Exp(Decimal64.Parse(input, CultureInfo.InvariantCulture)));
        }

        [Theory]
        [InlineData(-399, 0)]
        [InlineData(-398, 1)]
        [InlineData(-397, 10)]
        public static void Exp10SubnormalAccuracyTest(int input, int expectedUnits)
        {
            Assert.Equal(Decimal64.Epsilon * expectedUnits, Decimal64.Exp10(input));
        }

        [Theory]
        [InlineData("0.9999999999999999", "1.4142135623730950605868e-8", "-1.00000000000000005e-16", "3.14159265358979323846264e-16")]
        public static void TranscendentalBoundaryAccuracyTest(string input, string acos, string log, string sinPi)
        {
            Decimal64 x = Decimal64.Parse(input, CultureInfo.InvariantCulture);
            Assert.Equal(Decimal64.Parse(acos, CultureInfo.InvariantCulture), Decimal64.Acos(x));
            Assert.Equal(Decimal64.Parse(log, CultureInfo.InvariantCulture), Decimal64.Log(x));
            Assert.Equal(Decimal64.Parse(sinPi, CultureInfo.InvariantCulture), Decimal64.SinPi(x));
            Assert.Equal(Decimal64.SinPi(x), Decimal64.SinCosPi(x).SinPi);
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

            yield return new object[] { "-123", defaultStyle, null, Decimal64.Parse("-123", CultureInfo.InvariantCulture) };
            yield return new object[] { "0", defaultStyle, null, Decimal64.Zero };
            yield return new object[] { "123", defaultStyle, null, Decimal64.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { "  123  ", defaultStyle, null, Decimal64.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { (567.89).ToString(), defaultStyle, null, Decimal64.Parse("56789e-2", CultureInfo.InvariantCulture) };
            yield return new object[] { (-567.89).ToString(), defaultStyle, null, Decimal64.Parse("-56789e-2", CultureInfo.InvariantCulture) };
            yield return new object[] { "0.6666666666666666500000000000000000000000000000000000000000000000000000000000000", defaultStyle, invariantFormat, Decimal64.Parse("0.66666666666666665", CultureInfo.InvariantCulture) };
            yield return new object[] { new string('9', 17), defaultStyle, invariantFormat, Decimal64.Parse(new string('9', 17), CultureInfo.InvariantCulture) };

            yield return new object[] { "0." + new string('0', 398) + "1", defaultStyle, invariantFormat, Decimal64.Zero };
            yield return new object[] { "-0." + new string('0', 398) + "1", defaultStyle, invariantFormat, Decimal64.NegativeZero };
            yield return new object[] { "0." + new string('0', 397) + "1", defaultStyle, invariantFormat, Decimal64.Parse("1e-398", CultureInfo.InvariantCulture) };
            yield return new object[] { "-0." + new string('0', 397) + "1", defaultStyle, invariantFormat, Decimal64.Parse("-1e-398", CultureInfo.InvariantCulture) };

            yield return new object[] { "0." + new string('0', 396) + "12345", defaultStyle, invariantFormat, Decimal64.Parse("1.2345e-397", CultureInfo.InvariantCulture) };
            yield return new object[] { "-0." + new string('0', 396) + "12345", defaultStyle, invariantFormat, Decimal64.Parse("-1.2345e-397", CultureInfo.InvariantCulture) };
            yield return new object[] { "0." + new string('0', 396) + "12662", defaultStyle, invariantFormat, Decimal64.Parse("1.2662e-397", CultureInfo.InvariantCulture) };
            yield return new object[] { "-0." + new string('0', 396) + "12662", defaultStyle, invariantFormat, Decimal64.Parse("-1.2662e-397", CultureInfo.InvariantCulture) };

            yield return new object[] { emptyFormat.NumberDecimalSeparator + "234", defaultStyle, null, Decimal64.Parse("0.234", CultureInfo.InvariantCulture) };
            yield return new object[] { "234" + emptyFormat.NumberDecimalSeparator, defaultStyle, null, Decimal64.Parse("234", CultureInfo.InvariantCulture) };
            yield return new object[] { "7" + new string('0', 384) + emptyFormat.NumberDecimalSeparator, defaultStyle, null, Decimal64.Parse("7e384", CultureInfo.InvariantCulture) };
            yield return new object[] { "07" + new string('0', 384) + emptyFormat.NumberDecimalSeparator, defaultStyle, null, Decimal64.Parse("7e384", CultureInfo.InvariantCulture) };

            yield return new object[] { (123.1).ToString(), NumberStyles.AllowDecimalPoint, null, Decimal64.Parse("123.1", CultureInfo.InvariantCulture) };
            yield return new object[] { 1000.ToString("N0"), NumberStyles.AllowThousands, null, Decimal64.Parse("1000", CultureInfo.InvariantCulture) };

            yield return new object[] { "123", NumberStyles.Any, emptyFormat, Decimal64.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { (123.567).ToString(), NumberStyles.Any, emptyFormat, Decimal64.Parse("123567e-3", CultureInfo.InvariantCulture) };
            yield return new object[] { "123", NumberStyles.Float, emptyFormat, Decimal64.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { "$1000", NumberStyles.Currency, customFormat1, Decimal64.Parse("1000", CultureInfo.InvariantCulture) };
            yield return new object[] { "123.123", NumberStyles.Float, customFormat2, Decimal64.Parse("123123e-3", CultureInfo.InvariantCulture) };
            yield return new object[] { "(123)", NumberStyles.AllowParentheses, customFormat2, Decimal64.Parse("-123", CultureInfo.InvariantCulture) };

            yield return new object[] { "NaN", NumberStyles.Any, invariantFormat, Decimal64.NaN };
            yield return new object[] { "+NaN", NumberStyles.Any, invariantFormat, Decimal64.NaN };
            yield return new object[] { "Infinity", NumberStyles.Any, invariantFormat, Decimal64.PositiveInfinity };
            yield return new object[] { "+Infinity", NumberStyles.Any, invariantFormat, Decimal64.PositiveInfinity };
            yield return new object[] { "1" + new string('0', 385), NumberStyles.Any, invariantFormat, Decimal64.PositiveInfinity };
            yield return new object[] { "-Infinity", NumberStyles.Any, invariantFormat, Decimal64.NegativeInfinity };
            yield return new object[] { "-1" + new string('0', 385), NumberStyles.Any, invariantFormat, Decimal64.NegativeInfinity };
        }


        [Theory]
        [MemberData(nameof(Parse_Valid_TestData))]
        public static void Parse(string value, NumberStyles style, IFormatProvider provider, Decimal64 expected)
        {
            bool isDefaultProvider = provider == null || provider == NumberFormatInfo.CurrentInfo;
            Decimal64 result;
            if ((style & ~NumberStyles.Number) == 0 && style != NumberStyles.None)
            {
                // Use Parse(string) or Parse(string, IFormatProvider)
                if (isDefaultProvider)
                {
                    Assert.True(Decimal64.TryParse(value, out result));
                    Assert.Equal(expected, result);

                    Assert.Equal(expected, Decimal64.Parse(value));
                }

                Assert.Equal(expected, Decimal64.Parse(value, provider));
            }

            // Use Parse(string, NumberStyles, IFormatProvider)
            Assert.True(Decimal64.TryParse(value, style, provider, out result));
            Assert.Equal(expected, result);

            Assert.Equal(expected, Decimal64.Parse(value, style, provider));

            if (isDefaultProvider)
            {
                // Use Parse(string, NumberStyles) or Parse(string, NumberStyles, IFormatProvider)
                Assert.True(Decimal64.TryParse(value, style, NumberFormatInfo.CurrentInfo, out result));
                Assert.Equal(expected, result);

                Assert.Equal(expected, Decimal64.Parse(value, style));
                Assert.Equal(expected, Decimal64.Parse(value, style, NumberFormatInfo.CurrentInfo));
            }
        }

        [Theory]
        [MemberData(nameof(Parse_Preserve_TrailingZero_TestData))]
        public static void Parse_Preserve_TrailingZero(string value, string expected)
        {
            Assert.Equal(expected, Decimal64.Parse(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture));
        }

        public static IEnumerable<object[]> Parse_Preserve_TrailingZero_TestData()
        {
            yield return new object[] { "0.00", "0.00" };
            yield return new object[] { "0." + new string('0', 398), "0E-398" };
            yield return new object[] { "0." + new string('0', 1000), "0E-398" };
            yield return new object[] { "0." + new string('0', 1000) + "1234567", "0E-398" };
            yield return new object[] { "0e-2", "0.00" };
            yield return new object[] { "0e-398", "0E-398" };
            yield return new object[] { "0e-10000", "0E-398" };
            yield return new object[] { "0.123e-10000", "0E-398" };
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
            Decimal64 result;
            if ((style & ~NumberStyles.Number) == 0 && style != NumberStyles.None && (style & NumberStyles.AllowLeadingWhite) == (style & NumberStyles.AllowTrailingWhite))
            {
                // Use Parse(string) or Parse(string, IFormatProvider)
                if (isDefaultProvider)
                {
                    Assert.False(Decimal64.TryParse(value, out result));
                    Assert.Equal(default(Decimal64), result);

                    Assert.Throws(exceptionType, () => Decimal64.Parse(value));
                }

                Assert.Throws(exceptionType, () => Decimal64.Parse(value, provider));
            }

            // Use Parse(string, NumberStyles, IFormatProvider)
            Assert.False(Decimal64.TryParse(value, style, provider, out result));
            Assert.Equal(default(Decimal64), result);

            Assert.Throws(exceptionType, () => Decimal64.Parse(value, style, provider));

            if (isDefaultProvider)
            {
                // Use Parse(string, NumberStyles) or Parse(string, NumberStyles, IFormatProvider)
                Assert.False(Decimal64.TryParse(value, style, NumberFormatInfo.CurrentInfo, out result));
                Assert.Equal(default(Decimal64), result);

                Assert.Throws(exceptionType, () => Decimal64.Parse(value, style));
                Assert.Throws(exceptionType, () => Decimal64.Parse(value, style, NumberFormatInfo.CurrentInfo));
            }
        }

        public static IEnumerable<object[]> Parse_ValidWithOffsetCount_TestData()
        {
            foreach (object[] inputs in Parse_Valid_TestData())
            {
                yield return new object[] { inputs[0], 0, ((string)inputs[0]).Length, inputs[1], inputs[2], inputs[3] };
            }

            yield return new object[] { "-123", 1, 3, NumberStyles.Number, null, Decimal64.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { "-123", 0, 3, NumberStyles.Number, null, Decimal64.Parse("-12", CultureInfo.InvariantCulture) };
            yield return new object[] { 1000.ToString("N0"), 0, 4, NumberStyles.AllowThousands, null, Decimal64.Parse("100", CultureInfo.InvariantCulture) };
            yield return new object[] { 1000.ToString("N0"), 2, 3, NumberStyles.AllowThousands, null, Decimal64.Parse("0", CultureInfo.InvariantCulture) };
            yield return new object[] { "(123)", 1, 3, NumberStyles.AllowParentheses, new NumberFormatInfo() { NumberDecimalSeparator = "." }, Decimal64.Parse("123", CultureInfo.InvariantCulture) };
            yield return new object[] { "1234567890123456789012345.678456", 1, 4, NumberStyles.Number, new NumberFormatInfo() { NumberDecimalSeparator = "." }, Decimal64.Parse("2345", CultureInfo.InvariantCulture) };
        }

        [Theory]
        [MemberData(nameof(Parse_ValidWithOffsetCount_TestData))]
        public static void Parse_Span_Valid(string value, int offset, int count, NumberStyles style, IFormatProvider provider, Decimal64 expected)
        {
            bool isDefaultProvider = provider == null || provider == NumberFormatInfo.CurrentInfo;
            Decimal64 result;
            if ((style & ~NumberStyles.Number) == 0 && style != NumberStyles.None)
            {
                // Use Parse(string) or Parse(string, IFormatProvider)
                if (isDefaultProvider)
                {
                    Assert.True(Decimal64.TryParse(value.AsSpan(offset, count), out result));
                    Assert.Equal(expected, result);

                    Assert.Equal(expected, Decimal64.Parse(value.AsSpan(offset, count)));
                }

                Assert.Equal(expected, Decimal64.Parse(value.AsSpan(offset, count), provider: provider));
            }

            Assert.Equal(expected, Decimal64.Parse(value.AsSpan(offset, count), style, provider));

            Assert.True(Decimal64.TryParse(value.AsSpan(offset, count), style, provider, out result));
            Assert.Equal(expected, result);
        }


        [Theory]
        [MemberData(nameof(Parse_Invalid_TestData))]
        public static void Parse_Span_Invalid(string value, NumberStyles style, IFormatProvider provider, Type exceptionType)
        {
            if (value != null)
            {
                Assert.Throws(exceptionType, () => Decimal64.Parse(value.AsSpan(), style, provider));

                Assert.False(Decimal64.TryParse(value.AsSpan(), style, provider, out Decimal64 result));
                Assert.Equal(default, result);
            }
        }

        [Theory]
        [MemberData(nameof(Rounding_TestData))]
        public static void Rounding(string s1, string s2)
        {
            Assert.Equal(Decimal64.Parse(s1, CultureInfo.InvariantCulture), Decimal64.Parse(s2, CultureInfo.InvariantCulture));
        }

        public static IEnumerable<object[]> Rounding_TestData()
        {
            yield return new object[] { "12345678912345678", "12345678912345680" };
            yield return new object[] { "12345678912345671", "12345678912345670" };
            yield return new object[] { "12345678912345675", "12345678912345680" };
            yield return new object[] { "12345678912345685", "12345678912345680" };
            yield return new object[] { "123456789123456850001", "123456789123456900000" };
            yield return new object[] { "99999999999999991", "99999999999999990" };
            yield return new object[] { "99999999999999995", "100000000000000000" };
            yield return new object[] { "99999999999999996", "100000000000000000" };
            yield return new object[] { "9999999999999999001", "9999999999999999000" };
        }

        [Theory]
        [MemberData(nameof(MaxValue_Rounding_TestData))]
        public static void MaxValue_Rounding(string value, Decimal64 expected)
        {
            Assert.Equal(expected, Decimal64.Parse(value, CultureInfo.InvariantCulture));
        }

        public static IEnumerable<object[]> MaxValue_Rounding_TestData()
        {
            yield return new object[] { new string('9', 16) + '4' + new string('0', 368), Decimal64.MaxValue };
            yield return new object[] { new string('9', 16) + '5' + new string('0', 368), Decimal64.PositiveInfinity };
            yield return new object[] { new string('9', 16) + '5' + new string('0', 367) + '1', Decimal64.PositiveInfinity };

            yield return new object[] { new string('9', 16) + '1' + new string('9', 368), Decimal64.MaxValue };
            yield return new object[] { new string('9', 16) + '4' + new string('9', 368), Decimal64.MaxValue };

            yield return new object[] { new string('9', 16) + '5' + new string('0', 368), Decimal64.PositiveInfinity };
            yield return new object[] { new string('9', 16) + '5' + new string('0', 367) + '1', Decimal64.PositiveInfinity };
            yield return new object[] { "1e397", Decimal64.PositiveInfinity };
            yield return new object[] { "10e395", Decimal64.PositiveInfinity };
            yield return new object[] { "100.3e394", Decimal64.PositiveInfinity };

            yield return new object[] { '-' + new string('9', 16) + '5' + new string('0', 368), Decimal64.NegativeInfinity };
            yield return new object[] { '-' + new string('9', 16) + '5' + new string('0', 367) + '1', Decimal64.NegativeInfinity };
            yield return new object[] { "-1e397", Decimal64.NegativeInfinity };
            yield return new object[] { "-10e395", Decimal64.NegativeInfinity };
            yield return new object[] { "-100.3e394", Decimal64.NegativeInfinity };
        }

        [Theory]
        [MemberData(nameof(CompareTo_Other_ReturnsExpected_TestData))]
        public static void CompareTo_Other_ReturnsExpected(Decimal64 d1, Decimal64 d2, int expected)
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
            yield return new object[] { Decimal64.Parse("0e5", CultureInfo.InvariantCulture), Decimal64.Parse("1e1", CultureInfo.InvariantCulture), -1 };
            yield return new object[] { Decimal64.Parse("0e5", CultureInfo.InvariantCulture), Decimal64.Parse("-1e1", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal64.Parse("0e-5", CultureInfo.InvariantCulture), Decimal64.Parse("1e1", CultureInfo.InvariantCulture), -1 };
            yield return new object[] { Decimal64.Parse("0e-5", CultureInfo.InvariantCulture), Decimal64.Parse("-1e1", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal64.Parse("-1e1", CultureInfo.InvariantCulture), Decimal64.Parse("-10", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal64.Parse("-2", CultureInfo.InvariantCulture), Decimal64.Parse("-3", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal64.Parse("3", CultureInfo.InvariantCulture), Decimal64.Parse("2", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal64.Parse("1e384", CultureInfo.InvariantCulture), Decimal64.Parse("1e384", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal64.Parse("9.999999999999999e369", CultureInfo.InvariantCulture), Decimal64.Parse("9.999999999999999e369", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal64.Parse("999e10", CultureInfo.InvariantCulture), Decimal64.Parse("997e70", CultureInfo.InvariantCulture), -1 };
            yield return new object[] { Decimal64.Parse("997e70", CultureInfo.InvariantCulture), Decimal64.Parse("999e10", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal64.Parse("1", CultureInfo.InvariantCulture), Decimal64.Parse("-1", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal64.Parse("10", CultureInfo.InvariantCulture), Decimal64.Parse("-1", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal64.Parse("10", CultureInfo.InvariantCulture), Decimal64.NaN, 1 };
            yield return new object[] { Decimal64.Parse("10", CultureInfo.InvariantCulture), Decimal64.NegativeInfinity, 1 };
            yield return new object[] { Decimal64.Parse("10", CultureInfo.InvariantCulture), Decimal64.NegativeZero, 1 };
            yield return new object[] { Decimal64.PositiveInfinity, Decimal64.Parse("1e20", CultureInfo.InvariantCulture), 1 };
            yield return new object[] { Decimal64.PositiveInfinity, Decimal64.Parse("1e1500", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal64.PositiveInfinity, Decimal64.NegativeInfinity, 1 };
            yield return new object[] { Decimal64.PositiveInfinity, Decimal64.PositiveInfinity, 0 };
            yield return new object[] { Decimal64.PositiveInfinity, Decimal64.NegativeZero, 1 };
            yield return new object[] { Decimal64.NegativeInfinity, Decimal64.NegativeInfinity, 0 };
            yield return new object[] { Decimal64.NaN, Decimal64.NaN, 0 };
            yield return new object[] { Decimal64.NegativeZero, Decimal64.NegativeInfinity, 1 };
            yield return new object[] { Decimal64.NegativeZero, Decimal64.Parse("0e20", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal64.NegativeZero, Decimal64.NaN, 1 };
            yield return new object[] { Decimal64.Epsilon, Decimal64.Parse("1e-398", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal64.Parse("4e-399", CultureInfo.InvariantCulture), Decimal64.Zero, 0 };
            yield return new object[] { Decimal64.Parse("5e-399", CultureInfo.InvariantCulture), Decimal64.Zero, 0 };
            yield return new object[] { Decimal64.Parse("5.00001e-399", CultureInfo.InvariantCulture), Decimal64.Epsilon, 0 };
            yield return new object[] { Decimal64.Parse("0.5" + new string('0', 200) + "1e-398", CultureInfo.InvariantCulture), Decimal64.Epsilon, 0 };
            yield return new object[] { Decimal64.Parse("0.5" + new string('0', 200) + "1e-399 ", CultureInfo.InvariantCulture), Decimal64.Epsilon, -1 };
            yield return new object[] { Decimal64.Parse("5." + new string('0', 300) + "1e-399", CultureInfo.InvariantCulture), Decimal64.Epsilon, 0 };
            yield return new object[] { Decimal64.Parse("6e-399", CultureInfo.InvariantCulture), Decimal64.Parse("1e-398", CultureInfo.InvariantCulture), 0 };
            yield return new object[] { Decimal64.Parse("1" + new string('0', 21) + "1e-420", CultureInfo.InvariantCulture), Decimal64.Epsilon, 0 };
            yield return new object[] { Decimal64.Parse("-1" + new string('0', 21) + "1e-420", CultureInfo.InvariantCulture), Decimal64.Parse("-1e-398", CultureInfo.InvariantCulture), 0 };
            for (int i = 1; i < 16; i++)
            {
                var d1 = Decimal64.Parse("1e" + i, CultureInfo.InvariantCulture);
                var d2 = Decimal64.Parse("1" + new string('0', i), CultureInfo.InvariantCulture);
                yield return new object[] { d1, d2, 0 };
            }
        }

        [Theory]
        [MemberData(nameof(GetHashCode_TestData))]
        public static void GetHashCodeTest(Decimal64 d1, Decimal64 d2)
        {
            Assert.Equal(d1.GetHashCode(), d2.GetHashCode());
        }

        public static IEnumerable<object[]> GetHashCode_TestData()
        {
            yield return new object[] { Decimal64.Zero, Decimal64.NegativeZero };
            yield return new object[] { Decimal64.Zero, Decimal64.Zero };
            yield return new object[] { Decimal64.NaN, Decimal64.NaN };
            yield return new object[] { Decimal64.Parse("0e20", CultureInfo.InvariantCulture), Decimal64.Parse("0e18", CultureInfo.InvariantCulture) };
            yield return new object[] { Decimal64.Parse("1e7", CultureInfo.InvariantCulture), Decimal64.Parse("1e7", CultureInfo.InvariantCulture) };
            yield return new object[] { Decimal64.Parse("1e7", CultureInfo.InvariantCulture), Decimal64.Parse("1e7", CultureInfo.InvariantCulture) };
            yield return new object[] { Decimal64.PositiveInfinity, Decimal64.PositiveInfinity };
            yield return new object[] { Decimal64.NegativeInfinity, Decimal64.NegativeInfinity };
        }

        [Fact]
        public static void CompareToZero()
        {
            var zero = Decimal64.Parse("0e1", CultureInfo.InvariantCulture);
            Assert.Equal(zero, Decimal64.Parse("0e20", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal64.Parse("1e-399", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal64.Parse("234e-1000", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal64.Parse("-1e-399", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal64.Parse("-234e-1000", CultureInfo.InvariantCulture));
            Assert.Equal(zero, Decimal64.Zero);
            Assert.Equal(zero, Decimal64.NegativeZero);
            Assert.Equal(Decimal64.Zero, Decimal64.NegativeZero);
        }

        public static IEnumerable<object[]> ToString_TestData()
        {
            foreach (NumberFormatInfo defaultFormat in new[] { null, NumberFormatInfo.CurrentInfo })
            {
                yield return new object[] { Decimal64.Parse("-0"), "G", defaultFormat, "-0" };
                yield return new object[] { Decimal64.NegativeZero, "G", defaultFormat, "-0" };

                // A signed zero is a distinct IEEE value, so the sign survives every specifier, as it does for double
                yield return new object[] { Decimal64.NegativeZero, "E2", defaultFormat, "-0.00E+000" };
                yield return new object[] { Decimal64.NegativeZero, "F2", defaultFormat, "-0.00" };
                yield return new object[] { Decimal64.NegativeZero, "N2", defaultFormat, "-0.00" };
                yield return new object[] { Decimal64.NegativeZero, "P0", defaultFormat, "-0 %" };
                yield return new object[] { Decimal64.NegativeZero, "C2", defaultFormat, "(\u00A40.00)" };
                yield return new object[] { Decimal64.NegativeZero, "0.00", defaultFormat, "-0.00" };
                yield return new object[] { Decimal64.Parse("-0e2"), "F2", defaultFormat, "-0.00" };
                yield return new object[] { Decimal64.Parse("-0.001"), "F2", defaultFormat, "-0.00" };
                yield return new object[] { Decimal64.Parse("-0.0000"), "G", defaultFormat, "-0.0000" };
                yield return new object[] { Decimal64.Parse("0"), "G", defaultFormat, "0" };
                yield return new object[] { Decimal64.Zero, "G", defaultFormat, "0" };
                yield return new object[] { Decimal64.Parse("0.0000"), "G", defaultFormat, "0.0000" };
                yield return new object[] { Decimal64.Parse($"{long.MinValue}"), "G", defaultFormat, "-9.223372036854776E+18" };
                yield return new object[] { Decimal64.Parse($"{long.MaxValue}"), "G", defaultFormat, "9.223372036854776E+18" };
                yield return new object[] { Decimal64.Parse("3e384"), "G", defaultFormat, "3." + new string('0', 15) + "E+384" };
                yield return new object[] { Decimal64.Parse("-3e384"), "G", defaultFormat, "-3." + new string('0', 15) + "E+384" };
                yield return new object[] { Decimal64.Parse("-4567e0"), "G", defaultFormat, "-4567" };
                yield return new object[] { Decimal64.Parse("-4567891e-3"), "G", defaultFormat, "-4567.891" };
                yield return new object[] { Decimal64.Parse("0e0"), "G", defaultFormat, "0" };
                yield return new object[] { Decimal64.Parse("4567e0"), "G", defaultFormat, "4567" };
                yield return new object[] { Decimal64.Parse("4567891e-3"), "G", defaultFormat, "4567.891" };

                // A positive quantum exponent has no fixed-point spelling, so scientific notation is required
                yield return new object[] { Decimal64.Parse("1e7"), "G", defaultFormat, "1E+07" };
                yield return new object[] { Decimal64.Parse("10e6"), "G", defaultFormat, "1.0E+07" };
                yield return new object[] { Decimal64.Parse("0e2"), "G", defaultFormat, "0E+02" };
                yield return new object[] { Decimal64.Parse("-0e2"), "G", defaultFormat, "-0E+02" };
                yield return new object[] { Decimal64.Parse("0.0001"), "G", defaultFormat, "0.0001" };
                yield return new object[] { Decimal64.Parse("0.00001"), "G", defaultFormat, "1E-05" };
                yield return new object[] { Decimal64.Parse("0.000100"), "G", defaultFormat, "0.000100" };
                yield return new object[] { Decimal64.MaxValue, "G", defaultFormat, "9.999999999999999E+384" };
                yield return new object[] { Decimal64.MinValue, "G", defaultFormat, "-9.999999999999999E+384" };
                yield return new object[] { Decimal64.Epsilon, "G", defaultFormat, "1E-398" };

                // The general specifier honors a precision specifier, whereas the roundtrip specifier ignores it
                yield return new object[] { Decimal64.Parse("1234"), "G3", defaultFormat, "1.23E+03" };
                yield return new object[] { Decimal64.Parse("999"), "G2", defaultFormat, "1E+03" };
                yield return new object[] { Decimal64.Parse("1.000000000000000"), "G1", defaultFormat, "1" };
                yield return new object[] { Decimal64.MaxValue, "G1", defaultFormat, "1E+385" };
                yield return new object[] { Decimal64.Parse("1234567890123456"), "R5", defaultFormat, "1234567890123456" };
                yield return new object[] { Decimal64.Parse("1234567890123456"), "G5", defaultFormat, "1.2346E+15" };

                // Rounding drops trailing coefficient digits without changing the quantum exponent
                yield return new object[] { Decimal64.Parse("10.00000"), "G2", defaultFormat, "10" };
                yield return new object[] { Decimal64.Parse("10.00000"), "G3", defaultFormat, "10" };
                yield return new object[] { Decimal64.Parse("1000.400"), "G4", defaultFormat, "1000" };
                yield return new object[] { Decimal64.Parse("1000.500"), "G3", defaultFormat, "1E+03" };
                yield return new object[] { Decimal64.Parse("100.0"), "G2", defaultFormat, "1E+02" };
                yield return new object[] { Decimal64.Parse("0.00012345"), "G2", defaultFormat, "0.00012" };

                // Ties round to even, as IEEE 754 §5.12.1 requires of every conversion to a character
                // sequence, including the custom formats where the binary types round away from zero
                yield return new object[] { Decimal64.Parse("0.5"), "F0", defaultFormat, "0" };
                yield return new object[] { Decimal64.Parse("1.5"), "F0", defaultFormat, "2" };
                yield return new object[] { Decimal64.Parse("2.5"), "F0", defaultFormat, "2" };
                yield return new object[] { Decimal64.Parse("3.5"), "F0", defaultFormat, "4" };
                yield return new object[] { Decimal64.Parse("-0.5"), "F0", defaultFormat, "-0" };
                yield return new object[] { Decimal64.Parse("-2.5"), "F0", defaultFormat, "-2" };
                yield return new object[] { Decimal64.Parse("2.500"), "F0", defaultFormat, "2" };
                yield return new object[] { Decimal64.Parse("2.5001"), "F0", defaultFormat, "3" };
                yield return new object[] { Decimal64.Parse("2.4999"), "F0", defaultFormat, "2" };
                yield return new object[] { Decimal64.Parse("0.25"), "F1", defaultFormat, "0.2" };
                yield return new object[] { Decimal64.Parse("0.35"), "F1", defaultFormat, "0.4" };
                yield return new object[] { Decimal64.Parse("1.25"), "E1", defaultFormat, "1.2E+000" };
                yield return new object[] { Decimal64.Parse("12.5"), "N0", defaultFormat, "12" };
                yield return new object[] { Decimal64.Parse("12.5"), "G2", defaultFormat, "12" };
                yield return new object[] { Decimal64.Parse("1000.500"), "G4", defaultFormat, "1000" };
                yield return new object[] { Decimal64.Parse("0.25"), "0.0", defaultFormat, "0.2" };
                yield return new object[] { Decimal64.Parse("0.75"), "0.0", defaultFormat, "0.8" };
                yield return new object[] { Decimal64.Parse("1.25"), "#.#", defaultFormat, "1.2" };
                yield return new object[] { Decimal64.Parse("1.75"), "#.#", defaultFormat, "1.8" };

                yield return new object[] { Decimal64.Parse("2468e0"), "N", defaultFormat, "2,468.00" };

                yield return new object[] { Decimal64.Parse("2467e0"), "[#-##-#]", defaultFormat, "[2-46-7]" };
                yield return new object[] { Decimal64.Parse("4e-399"), "G", defaultFormat, "0E-398" };
                yield return new object[] { Decimal64.Parse("5e-399"), "G", defaultFormat, "0E-398" };
                yield return new object[] { Decimal64.Parse("5.00000000000000000000000001e-399"), "G", defaultFormat, "1E-398" };
                yield return new object[] { Decimal64.Parse("6e-399"), "G", defaultFormat, "1E-398" };
                yield return new object[] { Decimal64.Parse("-4e-399"), "G", defaultFormat, "-0E-398" };
                yield return new object[] { Decimal64.Parse("-5e-399"), "G", defaultFormat, "-0E-398" };
                yield return new object[] { Decimal64.Parse("-5.00000000000000000000000001e-399"), "G", defaultFormat, "-1E-398" };
                yield return new object[] { Decimal64.Parse("-6e-399"), "G", defaultFormat, "-1E-398" };

            }
        }

        [Fact]
        public static void Test_ToString()
        {
            using (new ThreadCultureChange(CultureInfo.InvariantCulture))
            {
                foreach (object[] testdata in ToString_TestData())
                {
                    ToString((Decimal64)testdata[0], (string)testdata[1], (IFormatProvider)testdata[2], (string)testdata[3]);
                }
            }
        }

        private static void ToString(Decimal64 f, string format, IFormatProvider provider, string expected)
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
            yield return new object[] { "0e369" };
            yield return new object[] { "0e-398" };
            yield return new object[] { "-0e-398" };
            yield return new object[] { "1" };
            yield return new object[] { "1.0" };
            yield return new object[] { "1.000000000000000" };
            yield return new object[] { "1e7" };
            yield return new object[] { "10e6" };
            yield return new object[] { "1000000000000000e1" };
            yield return new object[] { "-4567.891" };
            yield return new object[] { "0.0001" };
            yield return new object[] { "0.00001" };
            yield return new object[] { "0.000100" };
            yield return new object[] { "9223372036854775808" };
            yield return new object[] { "9999999999999999e369" };
            yield return new object[] { "-9999999999999999e369" };
            yield return new object[] { "1e-398" };
            yield return new object[] { "1234567890123456e-398" };
        }

        [Theory]
        [MemberData(nameof(ToString_Roundtrip_TestData))]
        public static void ToString_Roundtrips_And_PreservesQuantum(string value)
        {
            Decimal64 expected = Decimal64.Parse(value, CultureInfo.InvariantCulture);

            foreach (string format in new[] { null, "G", "g", "R", "r" })
            {
                string formatted = expected.ToString(format, CultureInfo.InvariantCulture);
                Decimal64 actual = Decimal64.Parse(formatted, CultureInfo.InvariantCulture);
                Assert.Equal(Decimal64.EncodeDecimal(expected), Decimal64.EncodeDecimal(actual));
            }

            // The roundtrip specifier ignores any precision specifier
            Assert.Equal(expected.ToString("R", CultureInfo.InvariantCulture), expected.ToString("R1", CultureInfo.InvariantCulture));
            Assert.Equal(expected.ToString("r", CultureInfo.InvariantCulture), expected.ToString("r5", CultureInfo.InvariantCulture));
        }

        [Theory]
        [MemberData(nameof(PositiveInfinity_NonCanonicalEncodings64_TestData))]
        [MemberData(nameof(NegativeInfinity_NonCanonicalEncodings64_TestData))]
        [MemberData(nameof(NaN_NonCanonicalEncodings64_TestData))]
        public static void NaN_Infinity_NonCanonicalEncodings64_Compare(Decimal64 d, ulong encoding)
        {
            Decimal64 d2;
            // SAFETY: To be audited
            unsafe
            {
                d2 = Unsafe.BitCast<ulong, Decimal64>(encoding);
            }
            Assert.Equal(0, d.CompareTo(d2));
            Assert.Equal(d.GetHashCode(), d2.GetHashCode());
        }

        public static IEnumerable<object[]> PositiveInfinity_NonCanonicalEncodings64_TestData()
        {
            const ulong canonical = 0x7800_0000_0000_0000UL;

            yield return new object[] { Decimal64.PositiveInfinity, canonical };
            yield return new object[] { Decimal64.PositiveInfinity, canonical | 0x0000_0000_0000_0001UL };
            yield return new object[] { Decimal64.PositiveInfinity, canonical | 0x0200_0000_0000_0000UL };
            yield return new object[] { Decimal64.PositiveInfinity, canonical | 0x0000_0000_0000_1234UL };
            yield return new object[] { Decimal64.PositiveInfinity, canonical | 0x0000_0000_000F_FFFFUL };
            yield return new object[] { Decimal64.PositiveInfinity, canonical | 0x03FF_FFFF_FFFF_FFFFUL };
        }

        public static IEnumerable<object[]> NegativeInfinity_NonCanonicalEncodings64_TestData()
        {
            const ulong canonical = 0xF800_0000_0000_0000UL;

            yield return new object[] { Decimal64.NegativeInfinity, canonical };
            yield return new object[] { Decimal64.NegativeInfinity, canonical | 0x0000_0000_0000_0001UL };
            yield return new object[] { Decimal64.NegativeInfinity, canonical | 0x0200_0000_0000_0000UL };
            yield return new object[] { Decimal64.NegativeInfinity, canonical | 0x0000_0000_0000_1234UL };
            yield return new object[] { Decimal64.NegativeInfinity, canonical | 0x0000_0000_000F_FFFFUL };
            yield return new object[] { Decimal64.NegativeInfinity, canonical | 0x03FF_FFFF_FFFF_FFFFUL };
        }

        public static IEnumerable<object[]> NaN_NonCanonicalEncodings64_TestData()
        {
            const ulong canonical = 0xFC00_0000_0000_0000UL;

            yield return new object[] { Decimal64.NaN, canonical };
            yield return new object[] { Decimal64.NaN, canonical | 0x0000_0000_0000_0001UL };
            yield return new object[] { Decimal64.NaN, canonical | 0x0200_0000_0000_0000UL };
            yield return new object[] { Decimal64.NaN, canonical | 0x0000_0000_0000_1234UL };
            yield return new object[] { Decimal64.NaN, canonical | 0x0000_0000_000F_FFFFUL };
            yield return new object[] { Decimal64.NaN, canonical | 0x03FF_FFFF_FFFF_FFFFUL };
        }

        public static IEnumerable<object[]> Zero_NonCanonicalEncodings_TestData()
        {
            // A finite encoding whose significand exceeds MaxSignificand (9_999_999_999_999_999) is non-canonical and represents zero.
            const ulong PositiveZero = 0x31C0_0000_0000_0000;
            const ulong NegativeZero = 0xB1C0_0000_0000_0000;

            yield return new object[] { PositiveZero, 0x6C77_FFFF_FFFF_FFFFUL };
            yield return new object[] { PositiveZero, 0x6C73_86F2_6FC1_0000UL };
            yield return new object[] { NegativeZero, 0xEC77_FFFF_FFFF_FFFFUL };
            yield return new object[] { NegativeZero, 0xEC73_86F2_6FC1_0000UL };
        }

        [Theory]
        [MemberData(nameof(Zero_NonCanonicalEncodings_TestData))]
        public static void Finite_NonCanonicalEncodings_BehaveAsZero(ulong canonicalZero, ulong encoding)
        {
            Decimal64 zero;
            Decimal64 nc;
            Decimal64 one;
            // SAFETY: To be audited
            unsafe
            {
                zero = Unsafe.BitCast<ulong, Decimal64>(canonicalZero);
                nc = Unsafe.BitCast<ulong, Decimal64>(encoding);
                one = Unsafe.BitCast<ulong, Decimal64>(0x31C0_0000_0000_0001UL);
            }
            Decimal64 inf = Decimal64.PositiveInfinity;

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

            static ulong Bits(Decimal64 value)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return Unsafe.BitCast<Decimal64, ulong>(value);
                }
            }
        }

        public static IEnumerable<object[]> UnaryNegation_TestData()
        {
            yield return new object[] { 0x31C0_0000_0000_0000UL, 0xB1C0_0000_0000_0000UL }; // +0 -> -0
            yield return new object[] { 0xB1C0_0000_0000_0000UL, 0x31C0_0000_0000_0000UL }; // -0 -> +0
            yield return new object[] { 0x7800_0000_0000_0000UL, 0xF800_0000_0000_0000UL }; // +Infinity -> -Infinity
            yield return new object[] { 0xF800_0000_0000_0000UL, 0x7800_0000_0000_0000UL }; // -Infinity -> +Infinity
            yield return new object[] { 0xFC00_0000_0000_0000UL, 0x7C00_0000_0000_0000UL }; // NaN -> sign-flipped NaN
            yield return new object[] { 0x7C00_0000_0000_0000UL, 0xFC00_0000_0000_0000UL };
        }

        [Theory]
        [MemberData(nameof(UnaryNegation_TestData))]
        public static void op_UnaryNegation(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = -Unsafe.BitCast<ulong, Decimal64>(value);
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [Theory]
        [InlineData("123")]
        [InlineData("-123")]
        [InlineData("4567.891")]
        [InlineData("-4567.891")]
        [InlineData("9.999999999999999e384")]
        [InlineData("1e-398")]
        public static void op_UnaryNegation_FiniteRoundTrips(string value)
        {
            Decimal64 d = Decimal64.Parse(value, CultureInfo.InvariantCulture);
            Decimal64 negated = -d;

            // SAFETY: To be audited
            unsafe
            {
                ulong dBits = Unsafe.BitCast<Decimal64, ulong>(d);
                ulong negatedBits = Unsafe.BitCast<Decimal64, ulong>(negated);

                Assert.Equal(dBits ^ 0x8000_0000_0000_0000UL, negatedBits); // only the sign bit differs
                Assert.Equal(dBits, Unsafe.BitCast<Decimal64, ulong>(-negated)); // double negation is identity
            }
        }

        [Theory]
        [InlineData(0x31C0_0000_0000_0000UL)] // +0
        [InlineData(0xB1C0_0000_0000_0000UL)] // -0
        [InlineData(0x7800_0000_0000_0000UL)] // +Infinity
        [InlineData(0xF800_0000_0000_0000UL)] // -Infinity
        [InlineData(0xFC00_0000_0000_0000UL)] // NaN
        [InlineData(0x2FE8_6F26_FC0F_FFFFUL)] // arbitrary finite
        public static void op_UnaryPlus(ulong value)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 d = Unsafe.BitCast<ulong, Decimal64>(value);
                Assert.Equal(value, Unsafe.BitCast<Decimal64, ulong>(+d));
            }
        }
        public static IEnumerable<object[]> op_Addition_TestData()
        {
            yield return new object[] { 0xFC000000_00000000UL, 0x31C00000_00000001UL, 0xFC000000_00000000UL }; // NaN + 1 -> NaN
            yield return new object[] { 0x31C00000_00000001UL, 0xFC000000_00000000UL, 0xFC000000_00000000UL }; // 1 + NaN -> NaN
            yield return new object[] { 0x78000000_00000000UL, 0x31C00000_00000001UL, 0x78000000_00000000UL }; // +Inf + 1 -> +Inf
            yield return new object[] { 0x31C00000_00000001UL, 0x78000000_00000000UL, 0x78000000_00000000UL }; // 1 + +Inf -> +Inf
            yield return new object[] { 0x78000000_00000000UL, 0xF8000000_00000000UL, 0x7C000000_00000000UL }; // +Inf + -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000_00000000UL, 0x78000000_00000000UL, 0x7C000000_00000000UL }; // -Inf + +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000_00000000UL, 0x78000000_00000000UL, 0x78000000_00000000UL }; // +Inf + +Inf -> +Inf
            yield return new object[] { 0xF8000000_00000000UL, 0xF8000000_00000000UL, 0xF8000000_00000000UL }; // -Inf + -Inf -> -Inf
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000000UL, 0x31C00000_00000000UL }; // +0 + +0 -> +0
            yield return new object[] { 0xB1C00000_00000000UL, 0xB1C00000_00000000UL, 0xB1C00000_00000000UL }; // -0 + -0 -> -0
            yield return new object[] { 0x31C00000_00000000UL, 0xB1C00000_00000000UL, 0x31C00000_00000000UL }; // +0 + -0 -> +0 (round-half-even)
            yield return new object[] { 0xB1C00000_00000000UL, 0x31C00000_00000000UL, 0x31C00000_00000000UL }; // -0 + +0 -> +0
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000000UL, 0x31C00000_00000001UL }; // 1 + 0 -> 1
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000001UL, 0x31C00000_00000001UL }; // 0 + 1 -> 1
            yield return new object[] { 0x78000000_00000002UL, 0x31C00000_00000001UL, 0x78000000_00000000UL }; // non-canonical +Inf + 1 -> canonical +Inf
            yield return new object[] { 0x31C00000_00000001UL, 0xF8000000_00000005UL, 0xF8000000_00000000UL }; // 1 + non-canonical -Inf -> canonical -Inf
            yield return new object[] { 0x78000000_0000000FUL, 0xF8000000_00000003UL, 0x7C000000_00000000UL }; // non-canonical +Inf + non-canonical -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000002UL, 0x31C00000_00000003UL }; // 1 + 2 -> 3
            yield return new object[] { 0x31A00000_0000000FUL, 0x31A00000_00000019UL, 0x31A00000_00000028UL }; // 1.5 + 2.5 -> 4.0
            yield return new object[] { 0x31A00000_00000001UL, 0x31A00000_00000002UL, 0x31A00000_00000003UL }; // 0.1 + 0.2 -> 0.3
            yield return new object[] { 0x31C00000_00000001UL, 0xB1C00000_00000001UL, 0x31C00000_00000000UL }; // 1 + -1 -> +0
            yield return new object[] { 0xB1C00000_00000001UL, 0x31C00000_00000001UL, 0x31C00000_00000000UL }; // -1 + 1 -> +0
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x31C00000_00000001UL, 0x31E38D7E_A4C68000UL }; // all-nines + 1 (carry/overflow to next magnitude)
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x6C7386F2_6FC0FFFFUL, 0x31E71AFD_498D0000UL }; // big + big (round)
            yield return new object[] { 0x31C00000_00000001UL, 0x2FC00000_00000001UL, 0x2FE38D7E_A4C68000UL }; // 1 + 1e-P (alignment beyond precision)
            yield return new object[] { 0x31C00000_00000001UL, 0x2F200000_00000001UL, 0x2FE38D7E_A4C68000UL }; // 1 + tiny (sticky rounding)
            yield return new object[] { 0x5FE38D7E_A4C68000UL, 0x5FE38D7E_A4C68000UL, 0x5FE71AFD_498D0000UL }; // max-ish + max-ish (overflow to Inf)
            yield return new object[] { 0x31000000_0012D687UL, 0x31000000_0074CBB1UL, 0x31000000_0087A238UL }; // cohort / preferred exponent
            yield return new object[] { 0x31C00000_00000064UL, 0x31600000_00000001UL, 0x31600000_000186A1UL }; // 100 + 0.001 (exponent spread)
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0xEC7386F2_6FC0FFFEUL, 0x31C00000_00000001UL }; // cancellation leaving small
            yield return new object[] { 0xAF200000_000023D2UL, 0xAFA34A58_43C82F35UL, 0xEBE0E772_A5D1D81BUL };
            yield return new object[] { 0x19C00000_0006B3C8UL, 0xB2400000_000014EDUL, 0xB0D30829_C20FD000UL };
            yield return new object[] { 0x31200054_42297730UL, 0x2F000063_A23BC84AUL, 0x30ACDB58_73BFC300UL };
            yield return new object[] { 0x2E60007D_E4F31691UL, 0x328000E1_F407BFE1UL, 0x6C827A4C_6EB74510UL };
            yield return new object[] { 0x95400091_BAB57FB9UL, 0x14600009_ED261C68UL, 0x94D63C8D_4F42A1D5UL };
            yield return new object[] { 0xB1E00000_173C0E97UL, 0x17C00575_228BEDE5UL, 0xB10DD951_783BC580UL };
            yield return new object[] { 0x31C00000_3838FC8EUL, 0x33800000_0008C901UL, 0x3254745E_CA115476UL };
            yield return new object[] { 0x33E00000_00000006UL, 0xB3000000_000738AFUL, 0x33000000_038C4E51UL };
            yield return new object[] { 0xB120007E_4A0EE845UL, 0xB1A2CD7D_00E19992UL, 0xB19C06E2_29247E66UL };
            yield return new object[] { 0xB1800000_003142FFUL, 0x2F4004A5_E17CD24DUL, 0xB06B7839_F143220AUL };
            yield return new object[] { 0x30A1AE18_98FE6B6EUL, 0xB2400000_00034D87UL, 0xB107B037_771252EFUL };
            yield return new object[] { 0x1040016E_281289C6UL, 0x2E417F41_004E3595UL, 0x2E2EF88A_030E17D2UL };
            yield return new object[] { 0x2F2160D1_63A6598CUL, 0xAD988DFF_DCC311D5UL, 0x2F0DC82D_E47F6478UL };
            yield return new object[] { 0xAF800000_000149F7UL, 0x82600001_9308E202UL, 0xAE3E0297_BAE1D800UL };
            yield return new object[] { 0xB3600000_0000230CUL, 0xB8600000_00000003UL, 0xB68AA87B_EE538000UL };
            yield return new object[] { 0xAD80816C_363173A8UL, 0x2FE00718_1926DD3EUL, 0x2F9BB622_3FD03A30UL };
            yield return new object[] { 0xB2800000_00000000UL, 0x2F000000_007AF558UL, 0x2F000000_007AF558UL };
            yield return new object[] { 0xAE836513_54C06345UL, 0x8D000000_0000002AUL, 0xEB99F2C1_4F83E0B2UL };
            yield return new object[] { 0xAE543A07_C082FDB3UL, 0x35200000_00000007UL, 0x3358DE76_816D8000UL };
            yield return new object[] { 0x32600000_0000B48AUL, 0x31400000_00015465UL, 0x31402A08_F77A3865UL };
            yield return new object[] { 0x33400000_000E8F6AUL, 0x33C00000_00000287UL, 0x33400000_007148DAUL };
            yield return new object[] { 0xAFE00000_0025FA34UL, 0x31C00000_000001BBUL, 0x302FBD0F_C05A7EC7UL };
            yield return new object[] { 0x31200015_EE481751UL, 0xB06385FA_ED15C9E7UL, 0x6C211C84_0F44FE09UL };
            yield return new object[] { 0xB3A00000_0001B644UL, 0x31400000_88C9241BUL, 0xB263FC6A_AB408FFEUL };
            yield return new object[] { 0xCE000000_2C155ADEUL, 0x2E400000_00000CC1UL, 0xCD3A4698_81BB8300UL };
            yield return new object[] { 0x2E0059A2_1C73F798UL, 0xAEC00000_0000038FUL, 0x2E0059A1_E62735D8UL };
            yield return new object[] { 0xB4400000_00000000UL, 0xB3C00000_00000002UL, 0xB3C00000_00000002UL };
            yield return new object[] { 0x14200000_1E148863UL, 0xAF600000_00000003UL, 0xAD8AA87B_EE538000UL };
            yield return new object[] { 0xB3000000_093826EBUL, 0x27600000_00000008UL, 0xB2257EC2_9E692780UL };
            yield return new object[] { 0xBDA00000_0054E714UL, 0xAEC00000_00083858UL, 0xBC93C497_9C5DC800UL };
            yield return new object[] { 0xBBE00000_00000008UL, 0xB1000000_00000008UL, 0xBA1C6BF5_26340000UL };
            yield return new object[] { 0xD8600000_72FA8C0BUL, 0x30404C87_C53B7F29UL, 0xD7A6DA6F_8B62D8C0UL };
            yield return new object[] { 0x31E00000_00011A74UL, 0x31EB8DA8_BD290BE9UL, 0x31EB8DA8_BD2A265DUL };
            yield return new object[] { 0xAE8000BE_61899933UL, 0x2E8E68EB_22D62BD8UL, 0x2E8E682C_C14C92A5UL };
            yield return new object[] { 0x30A00002_3C81B477UL, 0xB3400000_0000019EUL, 0xB1AEB54E_DD5EBFA0UL };
            yield return new object[] { 0xAFC00016_E7160E75UL, 0x32600000_00000013UL, 0x30A6C00A_39129993UL };
            yield return new object[] { 0x328000C6_0667F8FFUL, 0x437376D5_46AB54AAUL, 0x437376D5_46AB54AAUL };
            yield return new object[] { 0x316008E3_5687A600UL, 0x32C00000_000000BCUL, 0x316019FC_8DDA0600UL };
            yield return new object[] { 0x32600011_10EB5AFDUL, 0xB1200000_70F0F514UL, 0x31DA0A71_1FB6021CUL };
            yield return new object[] { 0x2F600000_0000018DUL, 0x34000000_000001F2UL, 0x3271B148_9AFB4000UL };
            yield return new object[] { 0x3260573E_35DB7C8EUL, 0x328018AA_7862D5CEUL, 0x32614DE6_E9B7D69AUL };
            yield return new object[] { 0x22C00000_00000005UL, 0xB0A00000_000004FDUL, 0xAF24896C_BB60D000UL };
            yield return new object[] { 0xD4200014_54458F18UL, 0xB2C00000_0000001DUL, 0xD39F0516_A377FF00UL };
            yield return new object[] { 0x30200000_0000004CUL, 0x324199F5_8C48AAF6UL, 0x32300397_7AD6AD9CUL };
            yield return new object[] { 0xEB90A2E6_7C00A0EDUL, 0xB2C00000_000020F5UL, 0xB15DF968_23F85000UL };
            yield return new object[] { 0xB282B0EE_E060C24AUL, 0x30600000_00000008UL, 0xB27AE954_C3C796E4UL };
            yield return new object[] { 0x2E20004A_73ED6947UL, 0x9C6F546E_573DB6B7UL, 0x2DAB5C50_69E06570UL };
            yield return new object[] { 0xB1600000_00000054UL, 0x30800000_00000500UL, 0xB0800000_32115D00UL };
            yield return new object[] { 0xAA4042B6_7AA7818BUL, 0x31800000_00000055UL, 0x2FDE32B4_78974000UL };
            yield return new object[] { 0xB2E00000_00000366UL, 0xB2C00000_00001F1DUL, 0xB2C00000_00004119UL };
            yield return new object[] { 0x33000000_00000002UL, 0x33200000_02DF7470UL, 0x33000000_1CBA8C62UL };
            yield return new object[] { 0xB062FAF8_87469CE0UL, 0x30200000_00000045UL, 0xB05DCDB5_48C220B9UL };
            yield return new object[] { 0xB0200000_000E661FUL, 0xB1000000_00076DFBUL, 0xB020046D_AB3E759FUL };
            yield return new object[] { 0xA9800000_01ECEE93UL, 0x2DC04A74_C2BEB838UL, 0x2D9D159C_127FF5E0UL };
            yield return new object[] { 0x29200001_1579BC2EUL, 0xAFC058BC_B025DCC1UL, 0xEBE2A9B4_CECA3B64UL };
            yield return new object[] { 0xB3C00000_00000012UL, 0xD5600000_0000001EUL, 0xD3AAA87B_EE538000UL };
            yield return new object[] { 0xAF400000_000003E0UL, 0xB2E00000_1892B9E7UL, 0xB20EA590_A3724D80UL };
            yield return new object[] { 0x32400000_1E910857UL, 0xB120000E_041E212AUL, 0x31723815_132D90B0UL };
            yield return new object[] { 0x2FE00000_36F3932DUL, 0x32000000_00003529UL, 0x30A4D5BB_39132B9AUL };
            yield return new object[] { 0x32C00001_B3BF92FFUL, 0x2FC00000_02D2E250UL, 0x3219F8FD_F0BB7DC0UL };
        }

        [Theory]
        [MemberData(nameof(op_Addition_TestData))]
        public static void op_Addition(ulong left, ulong right, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Unsafe.BitCast<ulong, Decimal64>(left) + Unsafe.BitCast<ulong, Decimal64>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        public static IEnumerable<object[]> op_Subtraction_TestData()
        {
            yield return new object[] { 0xFC000000_00000000UL, 0x31C00000_00000001UL, 0xFC000000_00000000UL }; // NaN - 1 -> NaN
            yield return new object[] { 0x31C00000_00000001UL, 0xFC000000_00000000UL, 0xFC000000_00000000UL }; // 1 - NaN -> NaN
            yield return new object[] { 0x78000000_00000000UL, 0x31C00000_00000001UL, 0x78000000_00000000UL }; // +Inf - 1 -> +Inf
            yield return new object[] { 0x31C00000_00000001UL, 0x78000000_00000000UL, 0xF8000000_00000000UL }; // 1 - +Inf -> -Inf
            yield return new object[] { 0x78000000_00000000UL, 0xF8000000_00000000UL, 0x78000000_00000000UL }; // +Inf - -Inf -> +Inf
            yield return new object[] { 0xF8000000_00000000UL, 0x78000000_00000000UL, 0xF8000000_00000000UL }; // -Inf - +Inf -> -Inf
            yield return new object[] { 0x78000000_00000000UL, 0x78000000_00000000UL, 0x7C000000_00000000UL }; // +Inf - +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000_00000000UL, 0xF8000000_00000000UL, 0x7C000000_00000000UL }; // -Inf - -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000000UL, 0x31C00000_00000000UL }; // +0 - +0 -> +0
            yield return new object[] { 0xB1C00000_00000000UL, 0xB1C00000_00000000UL, 0x31C00000_00000000UL }; // -0 - -0 -> +0 (round-half-even)
            yield return new object[] { 0x31C00000_00000000UL, 0xB1C00000_00000000UL, 0x31C00000_00000000UL }; // +0 - -0 -> +0
            yield return new object[] { 0xB1C00000_00000000UL, 0x31C00000_00000000UL, 0xB1C00000_00000000UL }; // -0 - +0 -> -0
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000000UL, 0x31C00000_00000001UL }; // 1 - 0 -> 1
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000001UL, 0xB1C00000_00000001UL }; // 0 - 1 -> -1
            yield return new object[] { 0x78000000_00000002UL, 0x31C00000_00000001UL, 0x78000000_00000000UL }; // non-canonical +Inf - 1 -> canonical +Inf
            yield return new object[] { 0x31C00000_00000001UL, 0xF8000000_00000005UL, 0x78000000_00000000UL }; // 1 - non-canonical -Inf -> canonical +Inf
            yield return new object[] { 0x78000000_0000000FUL, 0xF8000000_00000003UL, 0x78000000_00000000UL }; // non-canonical +Inf - non-canonical -Inf -> canonical +Inf
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000002UL, 0xB1C00000_00000001UL }; // 1 - 2 -> -1
            yield return new object[] { 0x31A00000_0000000FUL, 0x31A00000_00000019UL, 0xB1A00000_0000000AUL }; // 1.5 - 2.5 -> -1.0
            yield return new object[] { 0x31A00000_00000001UL, 0x31A00000_00000002UL, 0xB1A00000_00000001UL }; // 0.1 - 0.2 -> -0.1
            yield return new object[] { 0x31C00000_00000001UL, 0xB1C00000_00000001UL, 0x31C00000_00000002UL }; // 1 - -1 -> 2
            yield return new object[] { 0xB1C00000_00000001UL, 0x31C00000_00000001UL, 0xB1C00000_00000002UL }; // -1 - 1 -> -2
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x31C00000_00000001UL, 0x6C7386F2_6FC0FFFEUL }; // all-nines - 1 -> 9_999_999_999_999_998
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x6C7386F2_6FC0FFFFUL, 0x31C00000_00000000UL }; // big - big -> +0
            yield return new object[] { 0x31C00000_00000001UL, 0x2FC00000_00000001UL, 0x6BF386F2_6FC0FFFFUL }; // 1 - 1e-16 -> 0.9999999999999999 (alignment beyond precision)
            yield return new object[] { 0x31C00000_00000001UL, 0x2F200000_00000001UL, 0x2FE38D7E_A4C68000UL }; // 1 - 1e-21 -> 1.000000000000000 (sticky rounding)
            yield return new object[] { 0x5FE38D7E_A4C68000UL, 0x5FE38D7E_A4C68000UL, 0x5FE00000_00000000UL }; // max-ish - max-ish -> +0 (preferred exponent retained)
            yield return new object[] { 0x31000000_0012D687UL, 0x31000000_0074CBB1UL, 0xB1000000_0061F52AUL }; // cohort / preferred exponent
            yield return new object[] { 0x31C00000_00000064UL, 0x31600000_00000001UL, 0x31600000_0001869FUL }; // 100 - 0.001 -> 99.999 (exponent spread)
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0xEC7386F2_6FC0FFFEUL, 0x31E71AFD_498D0000UL }; // opposite signs subtract as add: 9_999_999_999_999_999 - -9_999_999_999_999_998 -> 2.0e16 (carry/rounding)
            yield return new object[] { 0xAF200000_000023D2UL, 0xAFA34A58_43C82F35UL, 0x6BE0E772_A5D1D809UL };
            yield return new object[] { 0x19C00000_0006B3C8UL, 0xB2400000_000014EDUL, 0x30D30829_C20FD000UL };
            yield return new object[] { 0x31200054_42297730UL, 0x2F000063_A23BC84AUL, 0x30ACDB58_73BFC300UL };
            yield return new object[] { 0x2E60007D_E4F31691UL, 0x328000E1_F407BFE1UL, 0xEC827A4C_6EB74510UL };
            yield return new object[] { 0x95400091_BAB57FB9UL, 0x14600009_ED261C68UL, 0x94D63C8D_5457B34BUL };
            yield return new object[] { 0xB1E00000_173C0E97UL, 0x17C00575_228BEDE5UL, 0xB10DD951_783BC580UL };
            yield return new object[] { 0x31C00000_3838FC8EUL, 0x33800000_0008C901UL, 0xB254745E_CA0E738AUL };
            yield return new object[] { 0x33E00000_00000006UL, 0xB3000000_000738AFUL, 0x33000000_039ABFAFUL };
            yield return new object[] { 0xB120007E_4A0EE845UL, 0xB1A2CD7D_00E19992UL, 0x319C06E1_E87B8102UL };
            yield return new object[] { 0xB1800000_003142FFUL, 0x2F4004A5_E17CD24DUL, 0xB06B7839_F14349F6UL };
            yield return new object[] { 0x30A1AE18_98FE6B6EUL, 0xB2400000_00034D87UL, 0x3107B113_ACA02511UL };
            yield return new object[] { 0x1040016E_281289C6UL, 0x2E417F41_004E3595UL, 0xAE2EF88A_030E17D2UL };
            yield return new object[] { 0x2F2160D1_63A6598CUL, 0xAD988DFF_DCC311D5UL, 0x2F0DC82D_E47F9A78UL };
            yield return new object[] { 0xAF800000_000149F7UL, 0x82600001_9308E202UL, 0xAE3E0297_BAE1D800UL };
            yield return new object[] { 0xB3600000_0000230CUL, 0xB8600000_00000003UL, 0x368AA87B_EE538000UL };
            yield return new object[] { 0xAD80816C_363173A8UL, 0x2FE00718_1926DD3EUL, 0xAF9BB622_3FD03A30UL };
            yield return new object[] { 0xB2800000_00000000UL, 0x2F000000_007AF558UL, 0xAF000000_007AF558UL };
            yield return new object[] { 0xAE836513_54C06345UL, 0x8D000000_0000002AUL, 0xEB99F2C1_4F83E0B2UL };
            yield return new object[] { 0xAE543A07_C082FDB3UL, 0x35200000_00000007UL, 0xB358DE76_816D8000UL };
            yield return new object[] { 0x32600000_0000B48AUL, 0x31400000_00015465UL, 0x31402A08_F7778F9BUL };
            yield return new object[] { 0x33400000_000E8F6AUL, 0x33C00000_00000287UL, 0xB3400000_00542A06UL };
            yield return new object[] { 0xAFE00000_0025FA34UL, 0x31C00000_000001BBUL, 0xB02FBD0F_C05B4139UL };
            yield return new object[] { 0x31200015_EE481751UL, 0xB06385FA_ED15C9E7UL, 0x6C21D0E9_71E2F337UL };
            yield return new object[] { 0xB3A00000_0001B644UL, 0x31400000_88C9241BUL, 0xB263FC6A_AB409002UL };
            yield return new object[] { 0xCE000000_2C155ADEUL, 0x2E400000_00000CC1UL, 0xCD3A4698_81BB8300UL };
            yield return new object[] { 0x2E0059A2_1C73F798UL, 0xAEC00000_0000038FUL, 0x2E0059A2_52C0B958UL };
            yield return new object[] { 0xB4400000_00000000UL, 0xB3C00000_00000002UL, 0x33C00000_00000002UL };
            yield return new object[] { 0x14200000_1E148863UL, 0xAF600000_00000003UL, 0x2D8AA87B_EE538000UL };
            yield return new object[] { 0xB3000000_093826EBUL, 0x27600000_00000008UL, 0xB2257EC2_9E692780UL };
            yield return new object[] { 0xBDA00000_0054E714UL, 0xAEC00000_00083858UL, 0xBC93C497_9C5DC800UL };
            yield return new object[] { 0xBBE00000_00000008UL, 0xB1000000_00000008UL, 0xBA1C6BF5_26340000UL };
            yield return new object[] { 0xD8600000_72FA8C0BUL, 0x30404C87_C53B7F29UL, 0xD7A6DA6F_8B62D8C0UL };
            yield return new object[] { 0x31E00000_00011A74UL, 0x31EB8DA8_BD290BE9UL, 0xB1EB8DA8_BD27F175UL };
            yield return new object[] { 0xAE8000BE_61899933UL, 0x2E8E68EB_22D62BD8UL, 0xAE8E69A9_845FC50BUL };
            yield return new object[] { 0x30A00002_3C81B477UL, 0xB3400000_0000019EUL, 0x31AEB54E_DD5EC060UL };
            yield return new object[] { 0xAFC00016_E7160E75UL, 0x32600000_00000013UL, 0xB0A6C00A_3912E66DUL };
            yield return new object[] { 0x328000C6_0667F8FFUL, 0x437376D5_46AB54AAUL, 0xC37376D5_46AB54AAUL };
            yield return new object[] { 0x316008E3_5687A600UL, 0x32C00000_000000BCUL, 0xB1600835_E0CABA00UL };
            yield return new object[] { 0x32600011_10EB5AFDUL, 0xB1200000_70F0F514UL, 0x31DA0A71_1FB69624UL };
            yield return new object[] { 0x2F600000_0000018DUL, 0x34000000_000001F2UL, 0xB271B148_9AFB4000UL };
            yield return new object[] { 0x3260573E_35DB7C8EUL, 0x328018AA_7862D5CEUL, 0xB2609F6A_7E00DD7EUL };
            yield return new object[] { 0x22C00000_00000005UL, 0xB0A00000_000004FDUL, 0x2F24896C_BB60D000UL };
            yield return new object[] { 0xD4200014_54458F18UL, 0xB2C00000_0000001DUL, 0xD39F0516_A377FF00UL };
            yield return new object[] { 0x30200000_0000004CUL, 0x324199F5_8C48AAF6UL, 0xB2300397_7AD6AD9CUL };
            yield return new object[] { 0xEB90A2E6_7C00A0EDUL, 0xB2C00000_000020F5UL, 0x315DF968_23F85000UL };
            yield return new object[] { 0xB282B0EE_E060C24AUL, 0x30600000_00000008UL, 0xB27AE954_C3C796E4UL };
            yield return new object[] { 0x2E20004A_73ED6947UL, 0x9C6F546E_573DB6B7UL, 0x2DAB5C50_69E06570UL };
            yield return new object[] { 0xB1600000_00000054UL, 0x30800000_00000500UL, 0xB0800000_32116700UL };
            yield return new object[] { 0xAA4042B6_7AA7818BUL, 0x31800000_00000055UL, 0xAFDE32B4_78974000UL };
            yield return new object[] { 0xB2E00000_00000366UL, 0xB2C00000_00001F1DUL, 0xB2C00000_000002DFUL };
            yield return new object[] { 0x33000000_00000002UL, 0x33200000_02DF7470UL, 0xB3000000_1CBA8C5EUL };
            yield return new object[] { 0xB062FAF8_87469CE0UL, 0x30200000_00000045UL, 0xB05DCDB5_48C220C7UL };
            yield return new object[] { 0xB0200000_000E661FUL, 0xB1000000_00076DFBUL, 0x3020046D_AB21A961UL };
            yield return new object[] { 0xA9800000_01ECEE93UL, 0x2DC04A74_C2BEB838UL, 0xAD9D159C_127FF5E0UL };
            yield return new object[] { 0x29200001_1579BC2EUL, 0xAFC058BC_B025DCC1UL, 0x6BE2A9B4_CECA3B64UL };
            yield return new object[] { 0xB3C00000_00000012UL, 0xD5600000_0000001EUL, 0x53AAA87B_EE538000UL };
            yield return new object[] { 0xAF400000_000003E0UL, 0xB2E00000_1892B9E7UL, 0x320EA590_A3724D80UL };
            yield return new object[] { 0x32400000_1E910857UL, 0xB120000E_041E212AUL, 0x31723815_5AF0BA50UL };
            yield return new object[] { 0x2FE00000_36F3932DUL, 0x32000000_00003529UL, 0xB0A4D5BB_39132466UL };
            yield return new object[] { 0x32C00001_B3BF92FFUL, 0x2FC00000_02D2E250UL, 0x3219F8FD_F0BB7DC0UL };
        }

        [Theory]
        [MemberData(nameof(op_Subtraction_TestData))]
        public static void op_Subtraction(ulong left, ulong right, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Unsafe.BitCast<ulong, Decimal64>(left) - Unsafe.BitCast<ulong, Decimal64>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        public static IEnumerable<object[]> op_Equality_TestData()
        {
            yield return new object[] { 0xFC000000_00000000UL, 0xFC000000_00000000UL, false }; // NaN == NaN -> false
            yield return new object[] { 0xFC000000_00000000UL, 0x31C00000_00000001UL, false }; // NaN == 1 -> false
            yield return new object[] { 0x31C00000_00000001UL, 0xFC000000_00000000UL, false }; // 1 == NaN -> false
            yield return new object[] { 0xFC000000_00000000UL, 0x78000000_00000000UL, false }; // NaN == +Inf -> false
            yield return new object[] { 0xFE000000_00000000UL, 0xFE000000_00000000UL, false }; // sNaN == sNaN -> false
            yield return new object[] { 0xFE000000_00000000UL, 0x31C00000_00000001UL, false }; // sNaN == 1 -> false
            yield return new object[] { 0x78000000_00000000UL, 0x78000000_00000000UL, true }; // +Inf == +Inf -> true
            yield return new object[] { 0xF8000000_00000000UL, 0xF8000000_00000000UL, true }; // -Inf == -Inf -> true
            yield return new object[] { 0x78000000_00000000UL, 0xF8000000_00000000UL, false }; // +Inf == -Inf -> false
            yield return new object[] { 0x78000000_00000000UL, 0x31C00000_00000001UL, false }; // +Inf == 1 -> false
            yield return new object[] { 0x78000000_00000002UL, 0x78000000_00000000UL, true }; // non-canonical +Inf == +Inf -> true
            yield return new object[] { 0xF8000000_00000005UL, 0xF8000000_00000000UL, true }; // non-canonical -Inf == -Inf -> true
            yield return new object[] { 0x31C00000_00000000UL, 0xB1C00000_00000000UL, true }; // +0 == -0 -> true
            yield return new object[] { 0xB1C00000_00000000UL, 0x31C00000_00000000UL, true }; // -0 == +0 -> true
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000000UL, true }; // +0 == +0 -> true
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000001UL, true }; // 1 == 1 -> true
            yield return new object[] { 0x31C00000_00000001UL, 0xB1C00000_00000001UL, false }; // 1 == -1 -> false
            yield return new object[] { 0xB1C00000_00000001UL, 0x31C00000_00000001UL, false }; // -1 == 1 -> false
            yield return new object[] { 0x31C00000_00000001UL, 0x31A00000_0000000AUL, true }; // 1 == 1.0 -> true (cohort)
            yield return new object[] { 0x31A00000_0000000AUL, 0x31C00000_00000001UL, true }; // 1.0 == 1 -> true (cohort)
            yield return new object[] { 0x31800000_00000064UL, 0x31A00000_0000000AUL, true }; // 1.00 == 1.0 -> true (cohort)
            yield return new object[] { 0x31C00000_00000064UL, 0x32000000_00000001UL, true }; // 100 == 1e2 -> true (cohort)
            yield return new object[] { 0x31C00000_0000000AUL, 0x31C00000_00000001UL, false }; // 10 == 1 -> false
            yield return new object[] { 0x5FE38D7E_A4C68000UL, 0x5FE38D7E_A4C68000UL, true }; // large == large -> true
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x6C7386F2_6FC0FFFFUL, true }; // all-nines == all-nines -> true
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x6C7386F2_6FC0FFFEUL, false }; // all-nines == near -> false
            yield return new object[] { 0x31A00000_00000001UL, 0x31A00000_00000001UL, true }; // 0.1 == 0.1 -> true
            yield return new object[] { 0xB1A00000_00000001UL, 0x31A00000_00000001UL, false }; // -0.1 == 0.1 -> false
            yield return new object[] { 0x32600000_00000000UL, 0x31C00000_00000000UL, true }; // +0 (exp 5) == +0 -> true (zero cohort)
            yield return new object[] { 0xB1A008C2_84977883UL, 0x2E800000_0088FC67UL, false };
            yield return new object[] { 0x32E00000_001FC878UL, 0x32C00000_013DD4B0UL, true };
            yield return new object[] { 0x2EA0391E_4F49DE8FUL, 0x9F400000_00001DF5UL, false };
            yield return new object[] { 0xAEC00000_001D0824UL, 0xAE800000_0B572E10UL, true };
            yield return new object[] { 0xAF800000_2C48DC3AUL, 0xAF600001_BAD89A44UL, true };
            yield return new object[] { 0xB2A00000_001E3059UL, 0xB2600000_0BCAE2C4UL, true };
            yield return new object[] { 0x33600000_00000006UL, 0x33200000_00000258UL, true };
            yield return new object[] { 0xB0600000_00010528UL, 0xB0400000_000A3390UL, true };
            yield return new object[] { 0x31A00000_000003D9UL, 0x31400000_000F07A8UL, true };
            yield return new object[] { 0xB1000000_000014DFUL, 0xA2A00000_000493D9UL, false };
            yield return new object[] { 0xB1A2045D_952633E9UL, 0xB1942BA7_D37E071AUL, true };
            yield return new object[] { 0x18C00000_0000AEAEUL, 0x31C00000_3838FC8EUL, false };
            yield return new object[] { 0x33800000_0008C901UL, 0x33E00000_00000006UL, false };
            yield return new object[] { 0xB3000000_000738AFUL, 0xB2C00000_02D2245CUL, true };
            yield return new object[] { 0xB1C03D4D_B6F5E4F8UL, 0xB197F25B_780D70E0UL, true };
            yield return new object[] { 0x30800000_000003D6UL, 0x2F400664_5DF1A27CUL, false };
            yield return new object[] { 0x30A1AE18_98FE6B6EUL, 0xB2400000_00034D87UL, false };
            yield return new object[] { 0x1040016E_281289C6UL, 0x30000000_00000005UL, false };
            yield return new object[] { 0x2F2160D1_63A6598CUL, 0x2F0DC82D_E47F7F78UL, true };
            yield return new object[] { 0x30E00000_00000C4AUL, 0xB2200000_000025CFUL, false };
            yield return new object[] { 0xB2203A12_8BBE5CE9UL, 0xB20244B9_756FA11AUL, true };
            yield return new object[] { 0xB0E00013_1E45601FUL, 0xB0C000BF_2EB5C136UL, true };
            yield return new object[] { 0x2FC00001_6D25307DUL, 0x34000000_00000007UL, false };
            yield return new object[] { 0x2E406792_5AAB2BB2UL, 0x30604337_B2B054C2UL, false };
            yield return new object[] { 0x6B7B4EB4_CA653CC8UL, 0x31600000_0000DC60UL, false };
            yield return new object[] { 0xB3400000_00000160UL, 0x2DC77033_1BF19A20UL, false };
            yield return new object[] { 0xCC001DE4_66BAF9CBUL, 0xAF600000_0023E448UL, false };
            yield return new object[] { 0x2FA00000_00000008UL, 0x33C00000_00000287UL, false };
            yield return new object[] { 0xAFE00000_0025FA34UL, 0xAF604373_91C90C36UL, false };
            yield return new object[] { 0xB3C00000_00000127UL, 0xA21F2123_A600AF10UL, false };
            yield return new object[] { 0xAEC369E6_4F6A2F25UL, 0xEBAA22FF_1A25D772UL, true };
            yield return new object[] { 0x2F800000_00004BEFUL, 0x2F400000_001DA95CUL, true };
            yield return new object[] { 0x21400000_000001A3UL, 0x21200000_0000105EUL, true };
            yield return new object[] { 0x2EC00000_000E96B9UL, 0x2E600000_38FCC2A8UL, true };
            yield return new object[] { 0xB22014D6_070C597FUL, 0x3169A927_D9913FE9UL, false };
            yield return new object[] { 0xAF600000_00000003UL, 0xAF000000_00000BB8UL, true };
            yield return new object[] { 0x30400011_8446412EUL, 0xBDA00000_0054E714UL, false };
            yield return new object[] { 0xAEC00000_00083858UL, 0xAEA00000_00523370UL, true };
            yield return new object[] { 0xC5E3830C_56EBAA74UL, 0xF1731E7B_6534A888UL, true };
            yield return new object[] { 0xD8600000_72FA8C0BUL, 0xD8400004_7DC9786EUL, true };
            yield return new object[] { 0xB1D51B94_C03688D2UL, 0xB0000000_0007D313UL, false };
            yield return new object[] { 0xB1C00000_000002AAUL, 0x2FA00000_05391305UL, false };
            yield return new object[] { 0xB0000000_038654B6UL, 0xAFE00000_233F4F1CUL, true };
            yield return new object[] { 0x2EE00001_EA1CAC6FUL, 0x2E80077A_80019198UL, true };
            yield return new object[] { 0x5660DA0F_B478C74AUL, 0x5648849D_0CB7C8E4UL, true };
            yield return new object[] { 0xAFC00000_0000DB6BUL, 0xAF600000_035919F8UL, true };
            yield return new object[] { 0x2F000000_000001EFUL, 0x2EA00000_00078D98UL, true };
            yield return new object[] { 0x2E62F469_D9824BA0UL, 0x4DF4BD37_15B124F2UL, false };
            yield return new object[] { 0xB1000000_00014173UL, 0xB0A00000_04E7A938UL, true };
            yield return new object[] { 0xAE6004BD_94F49D11UL, 0xAE402F67_D18E22AAUL, true };
            yield return new object[] { 0x33600000_00B80D1DUL, 0x3260573E_35DB7C8EUL, false };
            yield return new object[] { 0x328018AA_7862D5CEUL, 0x22C00000_00000005UL, false };
            yield return new object[] { 0xB0A00000_000004FDUL, 0xB0400000_00137C48UL, true };
            yield return new object[] { 0x31C00000_000BC1FDUL, 0x31800000_0497C6D4UL, true };
            yield return new object[] { 0x58C11505_F3B6E6F2UL, 0x324199F5_8C48AAF6UL, false };
            yield return new object[] { 0xEB90A2E6_7C00A0EDUL, 0xB27AFF08_C857C807UL, false };
            yield return new object[] { 0x30600000_00000008UL, 0x30200000_00000320UL, true };
            yield return new object[] { 0xB2E00000_00000057UL, 0xB2800000_000153D8UL, true };
            yield return new object[] { 0xB1600000_05307358UL, 0x1CA00000_3594B625UL, false };
            yield return new object[] { 0xAA4042B6_7AA7818BUL, 0xAA229B20_CA8B0F6EUL, true };
        }

        [Theory]
        [MemberData(nameof(op_Equality_TestData))]
        public static void op_Equality(ulong left, ulong right, bool expected)
        {
            Decimal64 l;
            Decimal64 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<ulong, Decimal64>(left);
                r = Unsafe.BitCast<ulong, Decimal64>(right);
            }
            Assert.Equal(expected, l == r);
            Assert.Equal(!expected, l != r);
        }

        public static IEnumerable<object[]> op_Comparison_TestData()
        {
            yield return new object[] { 0xFC000000_00000000UL, 0x31C00000_00000001UL, false, false, false, false }; // NaN vs 1 -> unordered
            yield return new object[] { 0x31C00000_00000001UL, 0xFC000000_00000000UL, false, false, false, false }; // 1 vs NaN -> unordered
            yield return new object[] { 0xFC000000_00000000UL, 0xFC000000_00000000UL, false, false, false, false }; // NaN vs NaN -> unordered
            yield return new object[] { 0xFE000000_00000000UL, 0x31C00000_00000001UL, false, false, false, false }; // sNaN vs 1 -> unordered
            yield return new object[] { 0xFC000000_00000000UL, 0x78000000_00000000UL, false, false, false, false }; // NaN vs +Inf -> unordered
            yield return new object[] { 0x78000000_00000000UL, 0x31C00000_00000001UL, false, true, false, true }; // +Inf vs 1
            yield return new object[] { 0x31C00000_00000001UL, 0x78000000_00000000UL, true, false, true, false }; // 1 vs +Inf
            yield return new object[] { 0xF8000000_00000000UL, 0x31C00000_00000001UL, true, false, true, false }; // -Inf vs 1
            yield return new object[] { 0x31C00000_00000001UL, 0xF8000000_00000000UL, false, true, false, true }; // 1 vs -Inf
            yield return new object[] { 0xF8000000_00000000UL, 0x78000000_00000000UL, true, false, true, false }; // -Inf vs +Inf
            yield return new object[] { 0x78000000_00000000UL, 0x78000000_00000000UL, false, false, true, true }; // +Inf vs +Inf (equal)
            yield return new object[] { 0xF8000000_00000000UL, 0xF8000000_00000000UL, false, false, true, true }; // -Inf vs -Inf (equal)
            yield return new object[] { 0x78000000_00000002UL, 0x78000000_00000000UL, false, false, true, true }; // non-canonical +Inf vs +Inf (equal)
            yield return new object[] { 0x31C00000_00000000UL, 0xB1C00000_00000000UL, false, false, true, true }; // +0 vs -0 (equal)
            yield return new object[] { 0xB1C00000_00000000UL, 0x31C00000_00000000UL, false, false, true, true }; // -0 vs +0 (equal)
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000001UL, true, false, true, false }; // 0 vs 1
            yield return new object[] { 0xB1C00000_00000001UL, 0x31C00000_00000000UL, true, false, true, false }; // -1 vs 0
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000002UL, true, false, true, false }; // 1 vs 2
            yield return new object[] { 0x31C00000_00000002UL, 0x31C00000_00000001UL, false, true, false, true }; // 2 vs 1
            yield return new object[] { 0xB1C00000_00000001UL, 0x31C00000_00000001UL, true, false, true, false }; // -1 vs 1
            yield return new object[] { 0x31C00000_00000001UL, 0xB1C00000_00000001UL, false, true, false, true }; // 1 vs -1
            yield return new object[] { 0xB1C00000_00000001UL, 0xB1C00000_00000002UL, false, true, false, true }; // -1 vs -2
            yield return new object[] { 0x31C00000_00000001UL, 0x31A00000_0000000AUL, false, false, true, true }; // 1 vs 1.0 (cohort equal)
            yield return new object[] { 0x31A00000_0000000AUL, 0x31C00000_00000001UL, false, false, true, true }; // 1.0 vs 1 (cohort equal)
            yield return new object[] { 0x31C00000_00000064UL, 0x32000000_00000001UL, false, false, true, true }; // 100 vs 1e2 (cohort equal)
            yield return new object[] { 0x31C00000_0000000AUL, 0x31C00000_00000001UL, false, true, false, true }; // 10 vs 1
            yield return new object[] { 0x31A00000_00000001UL, 0x31A00000_00000002UL, true, false, true, false }; // 0.1 vs 0.2
            yield return new object[] { 0x31000000_0098967FUL, 0x31000000_0098967EUL, false, true, false, true }; // close values
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x6C7386F2_6FC0FFFEUL, false, true, false, true }; // all-nines vs near
            yield return new object[] { 0x5FE38D7E_A4C68000UL, 0x5FE05AF3_107A4000UL, false, true, false, true }; // large magnitudes
            yield return new object[] { 0xDFE38D7E_A4C68000UL, 0x5FE38D7E_A4C68000UL, true, false, true, false }; // -large vs +large
            yield return new object[] { 0xB2400000_000014EDUL, 0x31C00000_002A5135UL, true, false, true, false };
            yield return new object[] { 0x2F000063_A23BC84AUL, 0x2E60007D_E4F31691UL, false, true, false, true };
            yield return new object[] { 0x328000E1_F407BFE1UL, 0xB1000000_000014DFUL, false, true, false, true };
            yield return new object[] { 0xA2200001_2C5C9406UL, 0xB1A2045D_952633E9UL, false, true, false, true };
            yield return new object[] { 0x2F600004_B07A97FAUL, 0x31C00000_3838FC8EUL, true, false, true, false };
            yield return new object[] { 0x33800000_0008C901UL, 0x33E00000_00000006UL, false, true, false, true };
            yield return new object[] { 0xB3000000_000738AFUL, 0xEC2B57F6_AEDFA2F6UL, true, false, true, false };
            yield return new object[] { 0xB1A2CD7D_00E19992UL, 0xB1800000_003142FFUL, true, false, true, false };
            yield return new object[] { 0x2F4004A5_E17CD24DUL, 0x30A1AE18_98FE6B6EUL, true, false, true, false };
            yield return new object[] { 0xB2400000_00034D87UL, 0xB0A00000_000000C7UL, true, false, true, false };
            yield return new object[] { 0x30000000_00000005UL, 0x2F2160D1_63A6598CUL, true, false, true, false };
            yield return new object[] { 0xAD988DFF_DCC311D5UL, 0xB0000691_D863649AUL, false, true, false, true };
            yield return new object[] { 0x30627FCF_B909892FUL, 0x3058FE1D_3A5F5BD6UL, false, false, true, true };
            yield return new object[] { 0xB3600000_0000230CUL, 0xB3400000_00015E78UL, false, false, true, true };
            yield return new object[] { 0x2FC00001_6D25307DUL, 0x34000000_00000007UL, true, false, true, false };
            yield return new object[] { 0x2E406792_5AAB2BB2UL, 0x30604337_B2B054C2UL, true, false, true, false };
            yield return new object[] { 0x6B7B4EB4_CA653CC8UL, 0xAF400000_0000008FUL, false, true, false, true };
            yield return new object[] { 0xB3C00000_00000001UL, 0x2DC77033_1BF19A20UL, true, false, true, false };
            yield return new object[] { 0xCC001DE4_66BAF9CBUL, 0xAF600000_0023E448UL, true, false, true, false };
            yield return new object[] { 0x2FA00000_00000008UL, 0x33C00000_00000287UL, true, false, true, false };
            yield return new object[] { 0xAFE00000_0025FA34UL, 0xAF604373_91C90C36UL, false, true, false, true };
            yield return new object[] { 0xB3C00000_00000127UL, 0xA21F2123_A600AF10UL, true, false, true, false };
            yield return new object[] { 0xAEC369E6_4F6A2F25UL, 0xCE000000_2C155ADEUL, false, true, false, true };
            yield return new object[] { 0x2E400000_00000CC1UL, 0x2EE00000_006399AAUL, true, false, true, false };
            yield return new object[] { 0xAE2000E8_7DB2F031UL, 0xB22014D6_070C597FUL, false, true, false, true };
            yield return new object[] { 0x14200000_1E148863UL, 0x13E0000B_C00546ACUL, false, false, true, true };
            yield return new object[] { 0xB3E00000_00000004UL, 0xB3800000_00000FA0UL, false, false, true, true };
            yield return new object[] { 0x30600000_00000192UL, 0x2DB14774_E29D36EFUL, false, true, false, true };
            yield return new object[] { 0xBA404693_038D50F9UL, 0xB040009D_38654929UL, true, false, true, false };
            yield return new object[] { 0xB4000000_00000009UL, 0x30C00000_000001EBUL, true, false, true, false };
            yield return new object[] { 0x32800029_6783D33DUL, 0xB1C00000_000002AAUL, false, true, false, true };
            yield return new object[] { 0x2FA00000_05391305UL, 0x2F400014_66F24B88UL, false, false, true, true };
            yield return new object[] { 0xB3800000_00006C63UL, 0xB3600000_00043BDEUL, false, false, true, true };
            yield return new object[] { 0x2EE00001_EA1CAC6FUL, 0x5660DA0F_B478C74AUL, true, false, true, false };
            yield return new object[] { 0xB7C00000_03E9AF8BUL, 0x328000C6_0667F8FFUL, true, false, true, false };
            yield return new object[] { 0x437376D5_46AB54AAUL, 0x2E62F469_D9824BA0UL, false, true, false, true };
            yield return new object[] { 0x09200001_FEBFFAC0UL, 0xB1200000_70F0F514UL, false, true, false, true };
            yield return new object[] { 0x2F600000_0000018DUL, 0x2F200000_00009B14UL, false, false, true, true };
            yield return new object[] { 0x31C00000_0093B3B1UL, 0x32200000_03650DEAUL, true, false, true, false };
            yield return new object[] { 0x32C00000_0072C76FUL, 0x22C00000_00000005UL, false, true, false, true };
            yield return new object[] { 0xB0A00000_000004FDUL, 0x31C00000_000BC1FDUL, true, false, true, false };
            yield return new object[] { 0xB2000000_03255E52UL, 0xB1A0000C_49F87050UL, false, false, true, true };
            yield return new object[] { 0xB2600000_00012FDAUL, 0x31200000_007A3E03UL, true, false, true, false };
            yield return new object[] { 0xB18041EB_25020508UL, 0x2FE00040_A971BF9CUL, true, false, true, false };
            yield return new object[] { 0x33800000_0000B296UL, 0x30E00000_0000034FUL, false, true, false, true };
            yield return new object[] { 0xB1600000_05307358UL, 0x1CA00000_3594B625UL, true, false, true, false };
            yield return new object[] { 0xAA4042B6_7AA7818BUL, 0xAA229B20_CA8B0F6EUL, false, false, true, true };
            yield return new object[] { 0xB3000000_38B20AF3UL, 0xAE800003_9C24FB35UL, true, false, true, false };
            yield return new object[] { 0xB0A00000_2F4E733BUL, 0x31800000_00013536UL, true, false, true, false };
            yield return new object[] { 0xB062FAF8_87469CE0UL, 0x30200000_00000045UL, true, false, true, false };
            yield return new object[] { 0xB0200000_000E661FUL, 0xAFE3054C_CC540881UL, false, true, false, true };
            yield return new object[] { 0xA9800000_01ECEE93UL, 0x25200000_0412E566UL, true, false, true, false };
            yield return new object[] { 0xAF800002_24F7B6CAUL, 0x2E800000_2F26BC28UL, true, false, true, false };
            yield return new object[] { 0x18000001_F084CCA2UL, 0xADE00A2A_BF8CFA22UL, false, true, false, true };
            yield return new object[] { 0xB2E00000_1892B9E7UL, 0x31726749_CD4380CAUL, true, false, true, false };
            yield return new object[] { 0xB120000E_041E212AUL, 0x34000000_00000336UL, true, false, true, false };
            yield return new object[] { 0x32000000_00003529UL, 0x32A00000_25E00AC4UL, true, false, true, false };
            yield return new object[] { 0x2FC00000_02D2E250UL, 0x30A00000_00000001UL, false, true, false, true };
            yield return new object[] { 0xB0200000_045F9E3BUL, 0xC8A00002_48B351F0UL, false, true, false, true };
            yield return new object[] { 0xAE305989_14E871DFUL, 0xB1400000_00000035UL, false, true, false, true };
        }

        [Theory]
        [MemberData(nameof(op_Comparison_TestData))]
        public static void op_Comparison(ulong left, ulong right, bool lessThan, bool greaterThan, bool lessThanOrEqual, bool greaterThanOrEqual)
        {
            Decimal64 l;
            Decimal64 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<ulong, Decimal64>(left);
                r = Unsafe.BitCast<ulong, Decimal64>(right);
            }
            Assert.Equal(lessThan, l < r);
            Assert.Equal(greaterThan, l > r);
            Assert.Equal(lessThanOrEqual, l <= r);
            Assert.Equal(greaterThanOrEqual, l >= r);
        }

        public static IEnumerable<object[]> op_Multiply_TestData()
        {
            yield return new object[] { 0xFC000000_00000000UL, 0x31C00000_00000001UL, 0xFC000000_00000000UL }; // NaN * 1 -> NaN
            yield return new object[] { 0x31C00000_00000001UL, 0xFC000000_00000000UL, 0xFC000000_00000000UL }; // 1 * NaN -> NaN
            yield return new object[] { 0xFC000000_00000000UL, 0x78000000_00000000UL, 0xFC000000_00000000UL }; // NaN * +Inf -> NaN
            yield return new object[] { 0x78000000_00000000UL, 0x31C00000_00000000UL, 0x7C000000_00000000UL }; // +Inf * +0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x31C00000_00000000UL, 0x78000000_00000000UL, 0x7C000000_00000000UL }; // +0 * +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000_00000000UL, 0x31C00000_00000000UL, 0x7C000000_00000000UL }; // -Inf * +0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000_00000000UL, 0xB1C00000_00000000UL, 0x7C000000_00000000UL }; // +Inf * -0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000_00000000UL, 0x31C00000_00000001UL, 0x78000000_00000000UL }; // +Inf * 1 -> +Inf
            yield return new object[] { 0x78000000_00000000UL, 0xB1C00000_00000001UL, 0xF8000000_00000000UL }; // +Inf * -1 -> -Inf
            yield return new object[] { 0xF8000000_00000000UL, 0x31C00000_00000002UL, 0xF8000000_00000000UL }; // -Inf * 2 -> -Inf
            yield return new object[] { 0xF8000000_00000000UL, 0xB1C00000_00000002UL, 0x78000000_00000000UL }; // -Inf * -2 -> +Inf
            yield return new object[] { 0x78000000_00000000UL, 0x78000000_00000000UL, 0x78000000_00000000UL }; // +Inf * +Inf -> +Inf
            yield return new object[] { 0x78000000_00000000UL, 0xF8000000_00000000UL, 0xF8000000_00000000UL }; // +Inf * -Inf -> -Inf
            yield return new object[] { 0xF8000000_00000000UL, 0xF8000000_00000000UL, 0x78000000_00000000UL }; // -Inf * -Inf -> +Inf
            yield return new object[] { 0x78000000_00000002UL, 0x31C00000_00000001UL, 0x78000000_00000000UL }; // non-canonical +Inf * 1 -> canonical +Inf
            yield return new object[] { 0x31C00000_00000001UL, 0xF8000000_00000005UL, 0xF8000000_00000000UL }; // 1 * non-canonical -Inf -> canonical -Inf
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000000UL, 0x31C00000_00000000UL }; // +0 * +0 -> +0
            yield return new object[] { 0xB1C00000_00000000UL, 0xB1C00000_00000000UL, 0x31C00000_00000000UL }; // -0 * -0 -> +0
            yield return new object[] { 0x31C00000_00000000UL, 0xB1C00000_00000000UL, 0xB1C00000_00000000UL }; // +0 * -0 -> -0
            yield return new object[] { 0x31C00000_00000001UL, 0xB1C00000_00000000UL, 0xB1C00000_00000000UL }; // 1 * -0 -> -0
            yield return new object[] { 0xB1C00000_00000001UL, 0x31C00000_00000000UL, 0xB1C00000_00000000UL }; // -1 * +0 -> -0
            yield return new object[] { 0x32600000_00000000UL, 0x32200000_00000000UL, 0x32C00000_00000000UL }; // 0e5 * 0e3 -> 0e8 (preferred exp)
            yield return new object[] { 0x31200000_00000000UL, 0x31C00000_0000000CUL, 0x31200000_00000000UL }; // 0e-5 * 12 -> 0e-5 (preferred exp)
            yield return new object[] { 0x31C00000_00000002UL, 0x31C00000_00000005UL, 0x31C00000_0000000AUL }; // 2 * 5 -> 10 (exp 0, trailing zero retained)
            yield return new object[] { 0x31C00000_00000002UL, 0x31A00000_00000005UL, 0x31A00000_0000000AUL }; // 2 * 0.5 -> 1.0
            yield return new object[] { 0x31A00000_0000000FUL, 0x31C00000_00000002UL, 0x31A00000_0000001EUL }; // 1.5 * 2 -> 3.0
            yield return new object[] { 0x31A00000_00000001UL, 0x31A00000_00000001UL, 0x31800000_00000001UL }; // 0.1 * 0.1 -> 0.01
            yield return new object[] { 0x31A00000_0000000CUL, 0x31A00000_0000000CUL, 0x31800000_00000090UL }; // 1.2 * 1.2 -> 1.44
            yield return new object[] { 0xB1C00000_00000003UL, 0x31C00000_00000007UL, 0xB1C00000_00000015UL }; // -3 * 7 -> -21
            yield return new object[] { 0x31C00000_0000000CUL, 0x31C00000_0000000CUL, 0x31C00000_00000090UL }; // 12 * 12 -> 144
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x6C7386F2_6FC0FFFFUL, 0x6CF386F2_6FC0FFFEUL }; // all-nines squared (round)
            yield return new object[] { 0x2FE4BCA8_DBB35555UL, 0x2FE650E1_24EF1C71UL, 0x2FE86BD6_DBE97B41UL }; // full-precision * full-precision (round)
            yield return new object[] { 0x31C38D7E_A4C68000UL, 0x31C38D7E_A4C68000UL, 0x33A38D7E_A4C68000UL }; // 10^(P-1) * 10^(P-1) (trailing zeros beyond precision)
            yield return new object[] { 0x5FFFF973_CAFA8000UL, 0x5FFFF973_CAFA8000UL, 0x78000000_00000000UL }; // huge * huge -> +Inf (overflow)
            yield return new object[] { 0xDFFFF973_CAFA8000UL, 0x5FFFF973_CAFA8000UL, 0xF8000000_00000000UL }; // -huge * huge -> -Inf (overflow)
            yield return new object[] { 0x01C00000_00000001UL, 0x01C00000_00000001UL, 0x00000000_00000000UL }; // tiny * tiny -> underflow
            yield return new object[] { 0x01E00000_00000001UL, 0x31200000_00000001UL, 0x01400000_00000001UL }; // small * small (subnormal-ish)
            yield return new object[] { 0x662B86F2_6FC0FFFFUL, 0x662B86F2_6FC0FFFFUL, 0x606386F2_6FC0FFFEUL }; // wide product just below min quantum (normal after single rounding)
            yield return new object[] { 0x65EB86F2_6FC0FFFFUL, 0x65F386F2_6FC0FFFFUL, 0x00000918_4E72A000UL }; // wide product deep in the subnormal range
            yield return new object[] { 0x607386F2_6FC0FFFFUL, 0x607386F2_6FC0FFFFUL, 0x00000000_00000000UL }; // wide product underflow to zero/epsilon
            yield return new object[] { 0x5FE00000_00000000UL, 0x5FE00000_00000005UL, 0x5FE00000_00000000UL }; // zero * finite, preferred exponent far above max quantum (clamped)
            yield return new object[] { 0xDFE00000_00000000UL, 0x5FE00000_00000005UL, 0xDFE00000_00000000UL }; // -zero * finite, preferred exponent clamped (sign preserved)
            yield return new object[] { 0x31E00000_00000000UL, 0x5FE00000_00000005UL, 0x5FE00000_00000000UL }; // zero * finite, preferred exponent one above max quantum (clamped)
            yield return new object[] { 0x31C00000_00000000UL, 0x5FE00000_00000005UL, 0x5FE00000_00000000UL }; // zero * finite, preferred exponent exactly at max quantum (no clamp)
            yield return new object[] { 0xAF200000_000023D2UL, 0xAFA34A58_43C82F35UL, 0x2D7E2C4D_3A5C54BAUL };
            yield return new object[] { 0x19C00000_0006B3C8UL, 0xB2400000_000014EDUL, 0x9A400000_8C401028UL };
            yield return new object[] { 0x31200054_42297730UL, 0x2F000063_A23BC84AUL, 0x2F658071_C3516735UL };
            yield return new object[] { 0x2E60007D_E4F31691UL, 0x328000E1_F407BFE1UL, 0x3032A47C_68E29A50UL };
            yield return new object[] { 0x95400091_BAB57FB9UL, 0x14600009_ED261C68UL, 0x80000000_00000000UL };
            yield return new object[] { 0xB1E00000_173C0E97UL, 0x17C00575_228BEDE5UL, 0x98A84F6B_C6DCC819UL };
            yield return new object[] { 0x31C00000_3838FC8EUL, 0x33800000_0008C901UL, 0x3381EDEC_DAF47A8EUL };
            yield return new object[] { 0x33E00000_00000006UL, 0xB3000000_000738AFUL, 0xB5200000_002B541AUL };
            yield return new object[] { 0xB120007E_4A0EE845UL, 0xB1A2CD7D_00E19992UL, 0x326F33B7_70DDF2ECUL };
            yield return new object[] { 0xB1800000_003142FFUL, 0x2F4004A5_E17CD24DUL, 0xAF85DC8E_E7E2C5B1UL };
            yield return new object[] { 0x30A1AE18_98FE6B6EUL, 0xB2400000_00034D87UL, 0xB1C3A2F6_E824594EUL };
            yield return new object[] { 0x1040016E_281289C6UL, 0x2E417F41_004E3595UL, 0x0E378B2A_D1798B46UL };
            yield return new object[] { 0x2F2160D1_63A6598CUL, 0xAD988DFF_DCC311D5UL, 0xACC98682_F248B25DUL };
            yield return new object[] { 0xAF800000_000149F7UL, 0x82600001_9308E202UL, 0x0022077B_4806A1EEUL };
            yield return new object[] { 0xB3600000_0000230CUL, 0xB8600000_00000003UL, 0x3A000000_00006924UL };
            yield return new object[] { 0xAD80816C_363173A8UL, 0x2FE00718_1926DD3EUL, 0xAD23F181_FCCBE5B2UL };
            yield return new object[] { 0xB2800000_00000000UL, 0x2F000000_007AF558UL, 0xAFC00000_00000000UL };
            yield return new object[] { 0xAE836513_54C06345UL, 0x8D000000_0000002AUL, 0x09EE421D_FD8E6DBBUL };
            yield return new object[] { 0xAE543A07_C082FDB3UL, 0x35200000_00000007UL, 0xB1CE289F_06C217FDUL };
            yield return new object[] { 0x32600000_0000B48AUL, 0x31400000_00015465UL, 0x31E00000_F00E8272UL };
            yield return new object[] { 0x33400000_000E8F6AUL, 0x33C00000_00000287UL, 0x35400000_24CC74E6UL };
            yield return new object[] { 0xAFE00000_0025FA34UL, 0x31C00000_000001BBUL, 0xAFE00000_41B7F7FCUL };
            yield return new object[] { 0x31200015_EE481751UL, 0xB06385FA_ED15C9E7UL, 0xEC412FEE_DE7C30F6UL };
            yield return new object[] { 0xB3A00000_0001B644UL, 0x31400000_88C9241BUL, 0xB320EA2C_7933C92CUL };
            yield return new object[] { 0xCE000000_2C155ADEUL, 0x2E400000_00000CC1UL, 0xCA800232_3C5BE95EUL };
            yield return new object[] { 0x2E0059A2_1C73F798UL, 0xAEC00000_0000038FUL, 0xAB3FE596_B9AB0231UL };
            yield return new object[] { 0xB4400000_00000000UL, 0xB3C00000_00000002UL, 0x36400000_00000000UL };
            yield return new object[] { 0x14200000_1E148863UL, 0xAF600000_00000003UL, 0x91C00000_5A3D9929UL };
            yield return new object[] { 0xB3000000_093826EBUL, 0x27600000_00000008UL, 0xA8A00000_49C13758UL };
            yield return new object[] { 0xBDA00000_0054E714UL, 0xAEC00000_00083858UL, 0x3AA002B9_E85BCEE0UL };
            yield return new object[] { 0xBBE00000_00000008UL, 0xB1000000_00000008UL, 0x3B200000_00000040UL };
            yield return new object[] { 0xD8600000_72FA8C0BUL, 0x30404C87_C53B7F29UL, 0xD7E5C449_A7AF6E2BUL };
            yield return new object[] { 0x31E00000_00011A74UL, 0x31EB8DA8_BD290BE9UL, 0x32A85A9F_C97EAEF6UL };
            yield return new object[] { 0xAE8000BE_61899933UL, 0x2E8E68EB_22D62BD8UL, 0xACCBC85B_083C3191UL };
            yield return new object[] { 0x30A00002_3C81B477UL, 0xB3400000_0000019EUL, 0xB220039D_D9C1D872UL };
            yield return new object[] { 0xAFC00016_E7160E75UL, 0x32600000_00000013UL, 0xB06001B3_26A312AFUL };
            yield return new object[] { 0x328000C6_0667F8FFUL, 0x437376D5_46AB54AAUL, 0x45B08DF4_524121DDUL };
            yield return new object[] { 0x316008E3_5687A600UL, 0x32C00000_000000BCUL, 0x326686F3_8B9DE800UL };
            yield return new object[] { 0x32600011_10EB5AFDUL, 0xB1200000_70F0F514UL, 0xB264EF2F_0CD8F588UL };
            yield return new object[] { 0x2F600000_0000018DUL, 0x34000000_000001F2UL, 0x31A00000_0003044AUL };
            yield return new object[] { 0x3260573E_35DB7C8EUL, 0x328018AA_7862D5CEUL, 0x34A93E11_AF666CB4UL };
            yield return new object[] { 0x22C00000_00000005UL, 0xB0A00000_000004FDUL, 0xA1A00000_000018F1UL };
            yield return new object[] { 0xD4200014_54458F18UL, 0xB2C00000_0000001DUL, 0x5520024D_8BE135B8UL };
            yield return new object[] { 0x30200000_0000004CUL, 0x324199F5_8C48AAF6UL, 0x30CC2BB0_908EACE7UL };
            yield return new object[] { 0xEB90A2E6_7C00A0EDUL, 0xB2C00000_000020F5UL, 0x2FDB8907_874A27EDUL };
            yield return new object[] { 0xB282B0EE_E060C24AUL, 0x30600000_00000008UL, 0xB1358777_03061250UL };
            yield return new object[] { 0x2E20004A_73ED6947UL, 0x9C6F546E_573DB6B7UL, 0x9A44E6EC_D9584235UL };
            yield return new object[] { 0xB1600000_00000054UL, 0x30800000_00000500UL, 0xB0200000_0001A400UL };
            yield return new object[] { 0xAA4042B6_7AA7818BUL, 0x31800000_00000055UL, 0xAA162696_B99E0327UL };
            yield return new object[] { 0xB2E00000_00000366UL, 0xB2C00000_00001F1DUL, 0x33E00000_0069BC8EUL };
            yield return new object[] { 0x33000000_00000002UL, 0x33200000_02DF7470UL, 0x34600000_05BEE8E0UL };
            yield return new object[] { 0xB062FAF8_87469CE0UL, 0x30200000_00000045UL, 0xAEF4907F_A5673A70UL };
            yield return new object[] { 0xB0200000_000E661FUL, 0xB1000000_00076DFBUL, 0x2F60006A_FA725365UL };
            yield return new object[] { 0xA9800000_01ECEE93UL, 0x2DC04A74_C2BEB838UL, 0xA6496549_D0B127DBUL };
            yield return new object[] { 0x29200001_1579BC2EUL, 0xAFC058BC_B025DCC1UL, 0xA83022F2_73C51F9FUL };
            yield return new object[] { 0xB3C00000_00000012UL, 0xD5600000_0000001EUL, 0x57600000_0000021CUL };
            yield return new object[] { 0xAF400000_000003E0UL, 0xB2E00000_1892B9E7UL, 0x3060005F_38905F20UL };
            yield return new object[] { 0x32400000_1E910857UL, 0xB120000E_041E212AUL, 0xB22AF7B6_BA92F217UL };
            yield return new object[] { 0x2FE00000_36F3932DUL, 0x32000000_00003529UL, 0x30200B69_3A7AE335UL };
            yield return new object[] { 0x32C00001_B3BF92FFUL, 0x2FC00000_02D2E250UL, 0x310C4DF4_84C9C542UL };
        }

        [Theory]
        [MemberData(nameof(op_Multiply_TestData))]
        public static void op_Multiply(ulong left, ulong right, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Unsafe.BitCast<ulong, Decimal64>(left) * Unsafe.BitCast<ulong, Decimal64>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        public static IEnumerable<object[]> op_Division_TestData()
        {
            yield return new object[] { 0xFC000000_00000000UL, 0x31C00000_00000001UL, 0xFC000000_00000000UL }; // NaN / 1 -> NaN
            yield return new object[] { 0x31C00000_00000001UL, 0xFC000000_00000000UL, 0xFC000000_00000000UL }; // 1 / NaN -> NaN
            yield return new object[] { 0xFC000000_00000000UL, 0x78000000_00000000UL, 0xFC000000_00000000UL }; // NaN / +Inf -> NaN
            yield return new object[] { 0x78000000_00000000UL, 0x78000000_00000000UL, 0x7C000000_00000000UL }; // +Inf / +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000_00000000UL, 0xF8000000_00000000UL, 0x7C000000_00000000UL }; // +Inf / -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000_00000000UL, 0x78000000_00000000UL, 0x7C000000_00000000UL }; // -Inf / +Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xF8000000_00000000UL, 0xF8000000_00000000UL, 0x7C000000_00000000UL }; // -Inf / -Inf -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x78000000_00000000UL, 0x31C00000_00000001UL, 0x78000000_00000000UL }; // +Inf / 1 -> +Inf
            yield return new object[] { 0x78000000_00000000UL, 0xB1C00000_00000001UL, 0xF8000000_00000000UL }; // +Inf / -1 -> -Inf
            yield return new object[] { 0xF8000000_00000000UL, 0x31C00000_00000002UL, 0xF8000000_00000000UL }; // -Inf / 2 -> -Inf
            yield return new object[] { 0xF8000000_00000000UL, 0xB1C00000_00000002UL, 0x78000000_00000000UL }; // -Inf / -2 -> +Inf
            yield return new object[] { 0x78000000_00000000UL, 0x31C00000_00000000UL, 0x78000000_00000000UL }; // +Inf / +0 -> +Inf
            yield return new object[] { 0xF8000000_00000000UL, 0x31C00000_00000000UL, 0xF8000000_00000000UL }; // -Inf / +0 -> -Inf
            yield return new object[] { 0x78000000_00000000UL, 0xB1C00000_00000000UL, 0xF8000000_00000000UL }; // +Inf / -0 -> -Inf
            yield return new object[] { 0x31C00000_00000001UL, 0x78000000_00000000UL, 0x00000000_00000000UL }; // 1 / +Inf -> +0 (Etiny)
            yield return new object[] { 0xB1C00000_00000001UL, 0x78000000_00000000UL, 0x80000000_00000000UL }; // -1 / +Inf -> -0 (Etiny)
            yield return new object[] { 0x31C00000_00000005UL, 0xF8000000_00000000UL, 0x80000000_00000000UL }; // 5 / -Inf -> -0 (Etiny)
            yield return new object[] { 0x33000000_00000005UL, 0x78000000_00000000UL, 0x00000000_00000000UL }; // 5e10 / +Inf -> +0 (Etiny, dividend exp ignored)
            yield return new object[] { 0x31C00000_00000000UL, 0x78000000_00000000UL, 0x00000000_00000000UL }; // +0 / +Inf -> +0 (Etiny)
            yield return new object[] { 0xB1C00000_00000000UL, 0x78000000_00000000UL, 0x80000000_00000000UL }; // -0 / +Inf -> -0 (Etiny)
            yield return new object[] { 0x31C00000_00000005UL, 0x31C00000_00000000UL, 0x78000000_00000000UL }; // 5 / +0 -> +Inf
            yield return new object[] { 0xB1C00000_00000005UL, 0x31C00000_00000000UL, 0xF8000000_00000000UL }; // -5 / +0 -> -Inf
            yield return new object[] { 0x31C00000_00000005UL, 0xB1C00000_00000000UL, 0xF8000000_00000000UL }; // 5 / -0 -> -Inf
            yield return new object[] { 0xB1C00000_00000005UL, 0xB1C00000_00000000UL, 0x78000000_00000000UL }; // -5 / -0 -> +Inf
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000000UL, 0x7C000000_00000000UL }; // +0 / +0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0xB1C00000_00000000UL, 0xB1C00000_00000000UL, 0x7C000000_00000000UL }; // -0 / -0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x31C00000_00000000UL, 0xB1C00000_00000000UL, 0x7C000000_00000000UL }; // +0 / -0 -> +QNaN (canonical invalid-operation result)
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000005UL, 0x31C00000_00000000UL }; // +0 / 5 -> +0 (ideal exp)
            yield return new object[] { 0xB1C00000_00000000UL, 0x31C00000_00000005UL, 0xB1C00000_00000000UL }; // -0 / 5 -> -0 (ideal exp, sign xor)
            yield return new object[] { 0x32000000_00000000UL, 0x31C00000_00000005UL, 0x32000000_00000000UL }; // 0e2 / 5 -> 0e2 (ideal exp)
            yield return new object[] { 0x31C00000_00000000UL, 0x32200000_00000005UL, 0x31600000_00000000UL }; // 0 / 5e3 -> 0e-3 (ideal exp)
            yield return new object[] { 0x32600000_00000000UL, 0x31200000_00000005UL, 0x33000000_00000000UL }; // 0e5 / 5e-5 -> 0e10 (ideal exp)
            yield return new object[] { 0x5FE00000_00000000UL, 0x31200000_00000005UL, 0x5FE00000_00000000UL }; // zero dividend, ideal exp far above max quantum (clamped)
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000002UL, 0x31A00000_00000005UL }; // 1 / 2 -> 0.5 (exact)
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000008UL, 0x31600000_0000007DUL }; // 1 / 8 -> 0.125 (exact)
            yield return new object[] { 0x31C00000_00000064UL, 0x31C00000_00000004UL, 0x31C00000_00000019UL }; // 100 / 4 -> 25 (exact)
            yield return new object[] { 0x31C00000_0000000AUL, 0x31C00000_00000002UL, 0x31C00000_00000005UL }; // 10 / 2 -> 5 (exact)
            yield return new object[] { 0x31C00000_00000006UL, 0x31C00000_00000003UL, 0x31C00000_00000002UL }; // 6 / 3 -> 2 (exact)
            yield return new object[] { 0x31C00000_00000005UL, 0x31C00000_00000005UL, 0x31C00000_00000001UL }; // 5 / 5 -> 1 (exact)
            yield return new object[] { 0x31800000_00000064UL, 0x31C00000_00000004UL, 0x31800000_00000019UL }; // 1.00 / 4 -> 0.25 (exact, ideal exp preserved)
            yield return new object[] { 0x31C00000_00000007UL, 0x31C00000_00000002UL, 0x31A00000_00000023UL }; // 7 / 2 -> 3.5 (exact)
            yield return new object[] { 0xB1C00000_0000000FUL, 0x31C00000_00000004UL, 0xB1800000_00000177UL }; // -15 / 4 -> -3.75 (exact, sign)
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000003UL, 0x2FCBD7A6_25405555UL }; // 1 / 3 -> repeating (round)
            yield return new object[] { 0x31C00000_00000002UL, 0x31C00000_00000003UL, 0x2FD7AF4C_4A80AAABUL }; // 2 / 3 -> repeating (round)
            yield return new object[] { 0x31C00000_000F4240UL, 0x31C00000_00000007UL, 0x30851347_34894925UL }; // 1000000 / 7 (round)
            yield return new object[] { 0x31C00000_0000000AUL, 0x31C00000_00000003UL, 0x2FEBD7A6_25405555UL }; // 10 / 3 -> repeating (round)
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x31C00000_00000007UL, 0x31C51347_34894924UL }; // all-nines / 7 (round)
            yield return new object[] { 0x31C00000_00000001UL, 0x6C7386F2_6FC0FFFFUL, 0x2DE38D7E_A4C68000UL }; // 1 / all-nines (round)
            yield return new object[] { 0x31C00000_00000002UL, 0x31C00000_00000007UL, 0x2FCA268E_69129249UL }; // 2 / 7 (round)
            yield return new object[] { 0x2FE4BCA8_DBB35555UL, 0x2FE650E1_24EF1C71UL, 0x2FDAA535_D3D0C001UL }; // full-precision / full-precision (round)
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x2FE3F28C_B71571C7UL, 0x33A00000_00000009UL }; // all-nines / near-one full precision (round)
            yield return new object[] { 0x5FFFF973_CAFA8000UL, 0x31200000_00000001UL, 0x78000000_00000000UL }; // huge / tiny -> +Inf (overflow)
            yield return new object[] { 0xDFFFF973_CAFA8000UL, 0x31200000_00000001UL, 0xF8000000_00000000UL }; // -huge / tiny -> -Inf (overflow)
            yield return new object[] { 0x01C00000_00000001UL, 0x32600000_00000001UL, 0x01200000_00000001UL }; // tiny / large -> underflow
            yield return new object[] { 0x31C00000_00000001UL, 0x5FC00000_00000003UL, 0x01CBD7A6_25405555UL }; // 1 / huge -> tiny subnormal (round)
            yield return new object[] { 0x01E00000_00000001UL, 0x32600000_00000001UL, 0x01400000_00000001UL }; // small / large (subnormal-ish)
            yield return new object[] { 0x78000000_00000002UL, 0x31C00000_00000001UL, 0x78000000_00000000UL }; // non-canonical +Inf / 1 -> canonical +Inf
            yield return new object[] { 0x31C00000_00000001UL, 0xF8000000_00000005UL, 0x80000000_00000000UL }; // 1 / non-canonical -Inf -> canonical -0 (Etiny)
            yield return new object[] { 0xAF200000_000023D2UL, 0xAFA34A58_43C82F35UL, 0x6B7B2CEB_297ED958UL };
            yield return new object[] { 0x19C00000_0006B3C8UL, 0xB2400000_000014EDUL, 0x979D2147_81117476UL };
            yield return new object[] { 0x31200054_42297730UL, 0x2F000063_A23BC84AUL, 0x31FE0B6E_C9E4B663UL };
            yield return new object[] { 0x2E60007D_E4F31691UL, 0x328000E1_F407BFE1UL, 0x2BB3CB6E_24C9CCB5UL };
            yield return new object[] { 0x95400091_BAB57FB9UL, 0x14600009_ED261C68UL, 0xB0E5373B_9B321342UL };
            yield return new object[] { 0xB1E00000_173C0E97UL, 0x17C00575_228BEDE5UL, 0xC9771439_895B2784UL };
            yield return new object[] { 0x31C00000_3838FC8EUL, 0x33800000_0008C901UL, 0x2E85D20C_CE429AB3UL };
            yield return new object[] { 0x33E00000_00000006UL, 0xB3000000_000738AFUL, 0xB024810D_4C0C6020UL };
            yield return new object[] { 0xB120007E_4A0EE845UL, 0xB1A2CD7D_00E19992UL, 0x2EF86D56_8CCEE558UL };
            yield return new object[] { 0xB1800000_003142FFUL, 0x2F4004A5_E17CD24DUL, 0xB156717A_82887347UL };
            yield return new object[] { 0x30A1AE18_98FE6B6EUL, 0xB2400000_00034D87UL, 0xAF67C2FF_FFD9495DUL };
            yield return new object[] { 0x1040016E_281289C6UL, 0x2E417F41_004E3595UL, 0x118D4239_24D52B06UL };
            yield return new object[] { 0x2F2160D1_63A6598CUL, 0xAD988DFF_DCC311D5UL, 0xB153F0C6_047336B7UL };
            yield return new object[] { 0xAF800000_000149F7UL, 0x82600001_9308E202UL, 0x5C64702C_F70E8C82UL };
            yield return new object[] { 0xB3600000_0000230CUL, 0xB8600000_00000003UL, 0x2B4A9FFE_D84EEAABUL };
            yield return new object[] { 0xAD80816C_363173A8UL, 0x2FE00718_1926DD3EUL, 0xADA67B3F_728271F8UL };
            yield return new object[] { 0xB2800000_00000000UL, 0x2F000000_007AF558UL, 0xB5400000_00000000UL };
            yield return new object[] { 0xAE836513_54C06345UL, 0x8D000000_0000002AUL, 0x5308153A_3780EC5BUL };
            yield return new object[] { 0xAE543A07_C082FDB3UL, 0x35200000_00000007UL, 0xAADCE52F_A54D6A6DUL };
            yield return new object[] { 0x32600000_0000B48AUL, 0x31400000_00015465UL, 0x30F2D7CB_58E04973UL };
            yield return new object[] { 0x33400000_000E8F6AUL, 0x33C00000_00000287UL, 0x2FC53D5A_B1B4EF3CUL };
            yield return new object[] { 0xAFE00000_0025FA34UL, 0x31C00000_000001BBUL, 0xAE73F5C4_5E9939EFUL };
            yield return new object[] { 0x31200015_EE481751UL, 0xB06385FA_ED15C9E7UL, 0xEC01BE15_983D5BE2UL };
            yield return new object[] { 0xB3A00000_0001B644UL, 0x31400000_88C9241BUL, 0xB1B15E7C_6BD1FB18UL };
            yield return new object[] { 0xCE000000_2C155ADEUL, 0x2E400000_00000CC1UL, 0xD0480C36_8CE138FBUL };
            yield return new object[] { 0x2E0059A2_1C73F798UL, 0xAEC00000_0000038FUL, 0xB083D7E6_4738794BUL };
            yield return new object[] { 0xB4400000_00000000UL, 0xB3C00000_00000002UL, 0x32400000_00000000UL };
            yield return new object[] { 0x14200000_1E148863UL, 0xAF600000_00000003UL, 0x96800000_0A06D821UL };
            yield return new object[] { 0xB3000000_093826EBUL, 0x27600000_00000008UL, 0xBD000004_806B00BFUL };
            yield return new object[] { 0xBDA00000_0054E714UL, 0xAEC00000_00083858UL, 0x3EE3AB63_2787AAABUL };
            yield return new object[] { 0xBBE00000_00000008UL, 0xB1000000_00000008UL, 0x3CA00000_00000001UL };
            yield return new object[] { 0xD8600000_72FA8C0BUL, 0x30404C87_C53B7F29UL, 0xD76824FD_5DC6387AUL };
            yield return new object[] { 0x31E00000_00011A74UL, 0x31EB8DA8_BD290BE9UL, 0x2E87E644_72962839UL };
            yield return new object[] { 0xAE8000BE_61899933UL, 0x2E8E68EB_22D62BD8UL, 0xAF672984_2954D3E5UL };
            yield return new object[] { 0x30A00002_3C81B477UL, 0xB3400000_0000019EUL, 0xAE283E16_28D505EEUL };
            yield return new object[] { 0xAFC00016_E7160E75UL, 0x32600000_00000013UL, 0xAE72649C_3A014DDBUL };
            yield return new object[] { 0x328000C6_0667F8FFUL, 0x437376D5_46AB54AAUL, 0x1E8583E6_67068B52UL };
            yield return new object[] { 0x316008E3_5687A600UL, 0x32C00000_000000BCUL, 0x2FD277AE_2C929D9EUL };
            yield return new object[] { 0x32600011_10EB5AFDUL, 0xB1200000_70F0F514UL, 0xB14DBE35_89D2645BUL };
            yield return new object[] { 0x2F600000_0000018DUL, 0x34000000_000001F2UL, 0x2B3C5263_B59E7BE3UL };
            yield return new object[] { 0x3260573E_35DB7C8EUL, 0x328018AA_7862D5CEUL, 0x2FCC90DF_5F1B1DBCUL };
            yield return new object[] { 0x22C00000_00000005UL, 0xB0A00000_000004FDUL, 0xA1ADE90F_5674DD52UL };
            yield return new object[] { 0xD4200014_54458F18UL, 0xB2C00000_0000001DUL, 0x526AB24E_6D558412UL };
            yield return new object[] { 0x30200000_0000004CUL, 0x324199F5_8C48AAF6UL, 0x2C25FD76_8E35F895UL };
            yield return new object[] { 0xEB90A2E6_7C00A0EDUL, 0xB2C00000_000020F5UL, 0x2CE3DE44_E337731CUL };
            yield return new object[] { 0xB282B0EE_E060C24AUL, 0x30600000_00000008UL, 0xECE9A3A9_F4B97C9DUL };
            yield return new object[] { 0x2E20004A_73ED6947UL, 0x9C6F546E_573DB6B7UL, 0xC11A5413_6BDEAB49UL };
            yield return new object[] { 0xB1600000_00000054UL, 0x30800000_00000500UL, 0xB1E00000_00010059UL };
            yield return new object[] { 0xAA4042B6_7AA7818BUL, 0x31800000_00000055UL, 0xAA1EA890_D66400D2UL };
            yield return new object[] { 0xB2E00000_00000366UL, 0xB2C00000_00001F1DUL, 0x2FE3E16B_F510BDF3UL };
            yield return new object[] { 0x33000000_00000002UL, 0x33200000_02DF7470UL, 0x2ECEBDEE_F33FAD55UL };
            yield return new object[] { 0xB062FAF8_87469CE0UL, 0x30200000_00000045UL, 0xB1C451C1_3AC6CD18UL };
            yield return new object[] { 0xB0200000_000E661FUL, 0xB1000000_00076DFBUL, 0x2F06E2A3_F0EE7805UL };
            yield return new object[] { 0xA9800000_01ECEE93UL, 0x2DC04A74_C2BEB838UL, 0xAACE04F2_43140E20UL };
            yield return new object[] { 0x29200001_1579BC2EUL, 0xAFC058BC_B025DCC1UL, 0xA8B0F380_7A2A5151UL };
            yield return new object[] { 0xB3C00000_00000012UL, 0xD5600000_0000001EUL, 0x10000000_00000006UL };
            yield return new object[] { 0xAF400000_000003E0UL, 0xB2E00000_1892B9E7UL, 0x2B888C6C_1C593DF8UL };
            yield return new object[] { 0x32400000_1E910857UL, 0xB120000E_041E212AUL, 0xB0BE43D2_A6ACD64EUL };
            yield return new object[] { 0x2FE00000_36F3932DUL, 0x32000000_00003529UL, 0x2E58114F_9968A5F7UL };
            yield return new object[] { 0x32C00001_B3BF92FFUL, 0x2FC00000_02D2E250UL, 0x33257B7B_B885F394UL };
        }

        [Theory]
        [MemberData(nameof(op_Division_TestData))]
        public static void op_Division(ulong left, ulong right, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Unsafe.BitCast<ulong, Decimal64>(left) / Unsafe.BitCast<ulong, Decimal64>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        public static IEnumerable<object[]> op_Increment_TestData()
        {
            yield return new object[] { 0xFC000000_00000000UL, 0xFC000000_00000000UL }; // NaN
            yield return new object[] { 0x78000000_00000000UL, 0x78000000_00000000UL }; // +Inf
            yield return new object[] { 0xF8000000_00000000UL, 0xF8000000_00000000UL }; // -Inf
            yield return new object[] { 0x78000000_00000002UL, 0x78000000_00000000UL }; // non-canonical +Inf (canonicalizes)
            yield return new object[] { 0x31C00000_00000000UL, 0x31C00000_00000001UL }; // +0 -> 1
            yield return new object[] { 0xB1C00000_00000000UL, 0x31C00000_00000001UL }; // -0 -> 1
            yield return new object[] { 0x32600000_00000000UL, 0x31C00000_00000001UL }; // 0e5 (preferred exponent min(exp,0))
            yield return new object[] { 0x31200000_00000000UL, 0x31200000_000186A0UL }; // 0e-5
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000002UL }; // 1 -> 2
            yield return new object[] { 0xB1C00000_00000001UL, 0x31C00000_00000000UL }; // -1 -> 0
            yield return new object[] { 0x31C00000_00000002UL, 0x31C00000_00000003UL }; // 2
            yield return new object[] { 0xB1C00000_00000002UL, 0xB1C00000_00000001UL }; // -2
            yield return new object[] { 0x31C00000_0000000AUL, 0x31C00000_0000000BUL }; // 10
            yield return new object[] { 0x31A00000_00000005UL, 0x31A00000_0000000FUL }; // 0.5 -> 1.5
            yield return new object[] { 0xB1A00000_00000005UL, 0x31A00000_00000005UL }; // -0.5
            yield return new object[] { 0x31A00000_00000019UL, 0x31A00000_00000023UL }; // 2.5
            yield return new object[] { 0x31A00000_00000001UL, 0x31A00000_0000000BUL }; // 0.1 -> 1.1
            yield return new object[] { 0x31800000_00000177UL, 0x31800000_000001DBUL }; // 3.75
            yield return new object[] { 0xB1800000_00000019UL, 0x31800000_0000004BUL }; // -0.25
            yield return new object[] { 0x31C00000_00000009UL, 0x31C00000_0000000AUL }; // 9 -> 10
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x31E38D7E_A4C68000UL }; // all-nines (overflows precision, rounds)
            yield return new object[] { 0x31C38D7E_A4C68000UL, 0x31C38D7E_A4C68001UL }; // 10^(P-1)
            yield return new object[] { 0x31C38D7E_A4C67FFFUL, 0x31C38D7E_A4C68000UL }; // (P-1)-nines
            yield return new object[] { 0x34000000_00000001UL, 0x32238D7E_A4C68000UL }; // 1e(P+2) (1 below quantum, no visible change)
            yield return new object[] { 0x5FFFF973_CAFA8000UL, 0x5FFFF973_CAFA8000UL }; // near-max (1 negligible)
            yield return new object[] { 0xDFFFF973_CAFA8000UL, 0xDFFFF973_CAFA8000UL }; // near -max (1 negligible)
            yield return new object[] { 0x01C00000_00000001UL, 0x2FE38D7E_A4C68000UL }; // tiny positive subnormal (++ ~ 1)
            yield return new object[] { 0x81C00000_00000001UL, 0x2FE38D7E_A4C68000UL }; // tiny negative subnormal (++ ~ 1)
            yield return new object[] { 0x31200000_00000001UL, 0x31200000_000186A1UL }; // 1e-5
            yield return new object[] { 0x2FE4BCA8_DBB35555UL, 0x2FE84A27_8079D555UL }; // 1.333... full precision
            yield return new object[] { 0x6BFB86F2_6FC0FFFFUL, 0x3003E871_B540C000UL }; // 9.999... full precision (carry)
            yield return new object[] { 0xDE000D7B_C1739419UL, 0xDDC54457_9125D9C4UL };
            yield return new object[] { 0x33A00000_00000035UL, 0x31F2D452_694F4000UL };
            yield return new object[] { 0x32A00000_001AACBFUL, 0x31C00FE6_3FF64981UL };
            yield return new object[] { 0x31400000_0000C292UL, 0x31400000_0000E9A2UL };
            yield return new object[] { 0xB0E00000_00002125UL, 0x30E00000_0098755BUL };
            yield return new object[] { 0xB4200000_00000004UL, 0xB24E35FA_931A0000UL };
            yield return new object[] { 0x31C00000_06E71450UL, 0x31C00000_06E71451UL };
            yield return new object[] { 0xB2E00000_05A136AAUL, 0xEC798E4D_53BD6A00UL };
            yield return new object[] { 0x2FA00000_03D3544BUL, 0x2FE38D7E_A4D04B15UL };
            yield return new object[] { 0xB0C00000_0002002AUL, 0x30C00000_05F3E0D6UL };
            yield return new object[] { 0xB2604C77_D2CE2737UL, 0xB23DDECE_5887517CUL };
            yield return new object[] { 0x32600000_01C6C941UL, 0x31C002B5_F2D6CEA1UL };
            yield return new object[] { 0x30E00000_33939110UL, 0x30E00000_342C2790UL };
            yield return new object[] { 0x32C00000_5AC09507UL, 0x320568C5_11FA0FC0UL };
            yield return new object[] { 0xB06D3F1C_656F52FAUL, 0xB06D3F05_1CF86AFAUL };
            yield return new object[] { 0x31E00000_00000043UL, 0x31C00000_0000029FUL };
            yield return new object[] { 0xAE00C898_D85C6FF7UL, 0x6BF386F2_6FC0FFFEUL };
            yield return new object[] { 0xBE8CD924_B6560750UL, 0xBE8CD924_B6560750UL };
            yield return new object[] { 0x3102EDC1_D68C47BEUL, 0x3102EDC1_D69B89FEUL };
            yield return new object[] { 0xB0E00000_00000009UL, 0x30E00000_00989677UL };
            yield return new object[] { 0xB0600586_0DF1C1B6UL, 0xB060056E_C57AD9B6UL };
            yield return new object[] { 0x33000000_00000016UL, 0x31C00033_39059801UL };
            yield return new object[] { 0xB0C0007E_EB0B6EA0UL, 0xB0C0007E_E5158DA0UL };
            yield return new object[] { 0x2F400000_00000897UL, 0x2FE38D7E_A4C68000UL };
            yield return new object[] { 0x32A00000_000003E0UL, 0x31C00002_4F473001UL };
            yield return new object[] { 0xB2A00000_00000004UL, 0xB1C00000_026259FFUL };
            yield return new object[] { 0x3820253B_3AF58D7CUL, 0x37EE8B23_07EB4470UL };
            yield return new object[] { 0x32A00000_0060035AUL, 0x31C0393A_6F686901UL };
            yield return new object[] { 0x2EC00000_1B1D8BA6UL, 0x2FE38D7E_A4C68000UL };
            yield return new object[] { 0xB2800000_22850479UL, 0xB1C20EBA_2F7F503FUL };
            yield return new object[] { 0xB2200000_30F3774BUL, 0xB1C000BF_3709FCF7UL };
            yield return new object[] { 0xAF200000_042E8A44UL, 0x6BF386F2_6FC0FD42UL };
            yield return new object[] { 0x302012E4_B193AA00UL, 0x30201BFD_00064A00UL };
            yield return new object[] { 0xAEE00001_BE122682UL, 0x6BF386F2_6FC0FD14UL };
            yield return new object[] { 0x07600000_00000000UL, 0x2FE38D7E_A4C68000UL };
            yield return new object[] { 0xB2600000_0000D120UL, 0xB1C00001_3F1973FFUL };
            yield return new object[] { 0x2EC00008_5153EF36UL, 0x2FE38D7E_A4C68024UL };
            yield return new object[] { 0x2F200000_00000045UL, 0x2FE38D7E_A4C68000UL };
            yield return new object[] { 0x2FCDCB8B_5E0C05CAUL, 0x2FE4EEA6_2E2E1A2EUL };
            yield return new object[] { 0xBEE000E4_BBA70FA7UL, 0xEF9AE6E2_2DD36B70UL };
            yield return new object[] { 0x5B600000_000003D2UL, 0x7672BEDB_B1E74000UL };
            yield return new object[] { 0x2F600000_00004436UL, 0x2FE38D7E_A4C68002UL };
            yield return new object[] { 0x30600000_00833DA9UL, 0x30600017_48FA25A9UL };
            yield return new object[] { 0x2F200000_1228ADE2UL, 0x2FE38D7E_A4C68131UL };
            yield return new object[] { 0xAF600000_2AD1A374UL, 0x6BF386F2_6FB609D2UL };
            yield return new object[] { 0xB1600000_18006133UL, 0xB1600000_18005D4BUL };
            yield return new object[] { 0x6B5A3F19_333501CCUL, 0x2FE38D7E_A4C68000UL };
            yield return new object[] { 0x32E00000_001FC878UL, 0x31C7666B_545EB001UL };
            yield return new object[] { 0x31800000_B171BD11UL, 0x31800000_B171BD75UL };
            yield return new object[] { 0x2EE00001_723C5118UL, 0x2FE38D7E_A4C6803EUL };
            yield return new object[] { 0x9F400000_00001DF5UL, 0x2FE38D7E_A4C68000UL };
            yield return new object[] { 0xAEC00000_001D0824UL, 0x2FE38D7E_A4C68000UL };
            yield return new object[] { 0xAFA34A58_43C82F35UL, 0x6BF332B6_68F9C814UL };
            yield return new object[] { 0x19C00000_0006B3C8UL, 0x2FE38D7E_A4C68000UL };
            yield return new object[] { 0xB2400000_000014EDUL, 0xB1C00000_033169CFUL };
            yield return new object[] { 0x31200054_42297730UL, 0x31200054_422AFDD0UL };
            yield return new object[] { 0x2F000063_A23BC84AUL, 0x2FE38D7E_A4C72728UL };
            yield return new object[] { 0x2E60007D_E4F31691UL, 0x2FE38D7E_A4C68001UL };
            yield return new object[] { 0x328000E1_F407BFE1UL, 0x6C827A4C_6EB74510UL };
            yield return new object[] { 0x95400091_BAB57FB9UL, 0x2FE38D7E_A4C68000UL };
        }

        [Theory]
        [MemberData(nameof(op_Increment_TestData))]
        public static void op_Increment(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Unsafe.BitCast<ulong, Decimal64>(value);
                result++;
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        public static IEnumerable<object[]> op_Decrement_TestData()
        {
            yield return new object[] { 0xFC000000_00000000UL, 0xFC000000_00000000UL }; // NaN
            yield return new object[] { 0x78000000_00000000UL, 0x78000000_00000000UL }; // +Inf
            yield return new object[] { 0xF8000000_00000000UL, 0xF8000000_00000000UL }; // -Inf
            yield return new object[] { 0x78000000_00000002UL, 0x78000000_00000000UL }; // non-canonical +Inf (canonicalizes)
            yield return new object[] { 0x31C00000_00000000UL, 0xB1C00000_00000001UL }; // +0 -> -1
            yield return new object[] { 0xB1C00000_00000000UL, 0xB1C00000_00000001UL }; // -0 -> -1
            yield return new object[] { 0x32600000_00000000UL, 0xB1C00000_00000001UL }; // 0e5 (preferred exponent min(exp,0))
            yield return new object[] { 0x31200000_00000000UL, 0xB1200000_000186A0UL }; // 0e-5
            yield return new object[] { 0x31C00000_00000001UL, 0x31C00000_00000000UL }; // 1 -> 0
            yield return new object[] { 0xB1C00000_00000001UL, 0xB1C00000_00000002UL }; // -1 -> -2
            yield return new object[] { 0x31C00000_00000002UL, 0x31C00000_00000001UL }; // 2
            yield return new object[] { 0xB1C00000_00000002UL, 0xB1C00000_00000003UL }; // -2
            yield return new object[] { 0x31C00000_0000000AUL, 0x31C00000_00000009UL }; // 10
            yield return new object[] { 0x31A00000_00000005UL, 0xB1A00000_00000005UL }; // 0.5 -> -0.5
            yield return new object[] { 0xB1A00000_00000005UL, 0xB1A00000_0000000FUL }; // -0.5
            yield return new object[] { 0x31A00000_00000019UL, 0x31A00000_0000000FUL }; // 2.5
            yield return new object[] { 0x31A00000_00000001UL, 0xB1A00000_00000009UL }; // 0.1 -> -0.9
            yield return new object[] { 0x31800000_00000177UL, 0x31800000_00000113UL }; // 3.75
            yield return new object[] { 0xB1800000_00000019UL, 0xB1800000_0000007DUL }; // -0.25
            yield return new object[] { 0x31C00000_00000009UL, 0x31C00000_00000008UL }; // 9 -> 8
            yield return new object[] { 0x6C7386F2_6FC0FFFFUL, 0x6C7386F2_6FC0FFFEUL }; // all-nines (decrement in last place)
            yield return new object[] { 0x31C38D7E_A4C68000UL, 0x31C38D7E_A4C67FFFUL }; // 10^(P-1)
            yield return new object[] { 0x31C38D7E_A4C67FFFUL, 0x31C38D7E_A4C67FFEUL }; // (P-1)-nines
            yield return new object[] { 0x34000000_00000001UL, 0x32238D7E_A4C68000UL }; // 1e(P+2) (1 below quantum, no visible change)
            yield return new object[] { 0x5FFFF973_CAFA8000UL, 0x5FFFF973_CAFA8000UL }; // near-max (1 negligible)
            yield return new object[] { 0xDFFFF973_CAFA8000UL, 0xDFFFF973_CAFA8000UL }; // near -max (1 negligible)
            yield return new object[] { 0x01C00000_00000001UL, 0xAFE38D7E_A4C68000UL }; // tiny positive subnormal (-- ~ -1)
            yield return new object[] { 0x81C00000_00000001UL, 0xAFE38D7E_A4C68000UL }; // tiny negative subnormal (-- ~ -1)
            yield return new object[] { 0x31200000_00000001UL, 0xB1200000_0001869FUL }; // 1e-5
            yield return new object[] { 0x2FE4BCA8_DBB35555UL, 0x2FE12F2A_36ECD555UL }; // 1.333... full precision
            yield return new object[] { 0x6BFB86F2_6FC0FFFFUL, 0x2FFFF973_CAFA7FFFUL }; // 9.999... full precision
            yield return new object[] { 0xDE000D7B_C1739419UL, 0xDDC54457_9125D9C4UL };
            yield return new object[] { 0x33A00000_00000035UL, 0x31F2D452_694F4000UL };
            yield return new object[] { 0x32A00000_001AACBFUL, 0x31C00FE6_3FF6497FUL };
            yield return new object[] { 0x31400000_0000C292UL, 0x31400000_00009B82UL };
            yield return new object[] { 0xB0E00000_00002125UL, 0xB0E00000_0098B7A5UL };
            yield return new object[] { 0xB4200000_00000004UL, 0xB24E35FA_931A0000UL };
            yield return new object[] { 0x31C00000_06E71450UL, 0x31C00000_06E7144FUL };
            yield return new object[] { 0xB2E00000_05A136AAUL, 0xEC798E4D_53BD6A00UL };
            yield return new object[] { 0x2FA00000_03D3544BUL, 0xEBF386F2_6F5F112CUL };
            yield return new object[] { 0xB0C00000_0002002AUL, 0xB0C00000_05F7E12AUL };
            yield return new object[] { 0xB2604C77_D2CE2737UL, 0xB23DDECE_5887517CUL };
            yield return new object[] { 0x32600000_01C6C941UL, 0x31C002B5_F2D6CE9FUL };
            yield return new object[] { 0x30E00000_33939110UL, 0x30E00000_32FAFA90UL };
            yield return new object[] { 0x32C00000_5AC09507UL, 0x320568C5_11FA0FC0UL };
            yield return new object[] { 0xB06D3F1C_656F52FAUL, 0xB06D3F33_ADE63AFAUL };
            yield return new object[] { 0x31E00000_00000043UL, 0x31C00000_0000029DUL };
            yield return new object[] { 0xAE00C898_D85C6FF7UL, 0xAFE38D7E_A4C68000UL };
            yield return new object[] { 0xBE8CD924_B6560750UL, 0xBE8CD924_B6560750UL };
            yield return new object[] { 0x3102EDC1_D68C47BEUL, 0x3102EDC1_D67D057EUL };
            yield return new object[] { 0xB0E00000_00000009UL, 0xB0E00000_00989689UL };
            yield return new object[] { 0xB0600586_0DF1C1B6UL, 0xB060059D_5668A9B6UL };
            yield return new object[] { 0x33000000_00000016UL, 0x31C00033_390597FFUL };
            yield return new object[] { 0xB0C0007E_EB0B6EA0UL, 0xB0C0007E_F1014FA0UL };
            yield return new object[] { 0x2F400000_00000897UL, 0xAFE38D7E_A4C68000UL };
            yield return new object[] { 0x32A00000_000003E0UL, 0x31C00002_4F472FFFUL };
            yield return new object[] { 0xB2A00000_00000004UL, 0xB1C00000_02625A01UL };
            yield return new object[] { 0x3820253B_3AF58D7CUL, 0x37EE8B23_07EB4470UL };
            yield return new object[] { 0x32A00000_0060035AUL, 0x31C0393A_6F6868FFUL };
            yield return new object[] { 0x2EC00000_1B1D8BA6UL, 0xEBF386F2_6FC0FFFBUL };
            yield return new object[] { 0xB2800000_22850479UL, 0xB1C20EBA_2F7F5041UL };
            yield return new object[] { 0xB2200000_30F3774BUL, 0xB1C000BF_3709FCF9UL };
            yield return new object[] { 0xAF200000_042E8A44UL, 0xAFE38D7E_A4C68046UL };
            yield return new object[] { 0x302012E4_B193AA00UL, 0x302009CC_63210A00UL };
            yield return new object[] { 0xAEE00001_BE122682UL, 0xAFE38D7E_A4C6804BUL };
            yield return new object[] { 0x07600000_00000000UL, 0xAFE38D7E_A4C68000UL };
            yield return new object[] { 0xB2600000_0000D120UL, 0xB1C00001_3F197401UL };
            yield return new object[] { 0x2EC00008_5153EF36UL, 0xEBF386F2_6FC0FE9BUL };
            yield return new object[] { 0x2F200000_00000045UL, 0xAFE38D7E_A4C68000UL };
            yield return new object[] { 0x2FCDCB8B_5E0C05CAUL, 0xAFD5BB67_11B4FA36UL };
            yield return new object[] { 0xBEE000E4_BBA70FA7UL, 0xEF9AE6E2_2DD36B70UL };
            yield return new object[] { 0x5B600000_000003D2UL, 0x7672BEDB_B1E74000UL };
            yield return new object[] { 0x2F600000_00004436UL, 0xEBF386F2_6FC0FFEFUL };
            yield return new object[] { 0x30600000_00833DA9UL, 0xB0600017_47F3AA57UL };
            yield return new object[] { 0x2F200000_1228ADE2UL, 0xEBF386F2_6FC0F419UL };
            yield return new object[] { 0xAF600000_2AD1A374UL, 0xAFE38D7E_A4C7989EUL };
            yield return new object[] { 0xB1600000_18006133UL, 0xB1600000_1800651BUL };
            yield return new object[] { 0x6B5A3F19_333501CCUL, 0xAFE38D7E_A4C68000UL };
            yield return new object[] { 0x32E00000_001FC878UL, 0x31C7666B_545EAFFFUL };
            yield return new object[] { 0x31800000_B171BD11UL, 0x31800000_B171BCADUL };
            yield return new object[] { 0x2EE00001_723C5118UL, 0xEBF386F2_6FC0FD93UL };
            yield return new object[] { 0x9F400000_00001DF5UL, 0xAFE38D7E_A4C68000UL };
            yield return new object[] { 0xAEC00000_001D0824UL, 0xAFE38D7E_A4C68000UL };
            yield return new object[] { 0xAFA34A58_43C82F35UL, 0xAFE395EB_0BDA6BFEUL };
            yield return new object[] { 0x19C00000_0006B3C8UL, 0xAFE38D7E_A4C68000UL };
            yield return new object[] { 0xB2400000_000014EDUL, 0xB1C00000_033169D1UL };
            yield return new object[] { 0x31200054_42297730UL, 0x31200054_4227F090UL };
            yield return new object[] { 0x2F000063_A23BC84AUL, 0xEBF386F2_6FBA786CUL };
            yield return new object[] { 0x2E60007D_E4F31691UL, 0xEBF386F2_6FC0FFFBUL };
            yield return new object[] { 0x328000E1_F407BFE1UL, 0x6C827A4C_6EB74510UL };
            yield return new object[] { 0x95400091_BAB57FB9UL, 0xAFE38D7E_A4C68000UL };
        }

        [Theory]
        [MemberData(nameof(op_Decrement_TestData))]
        public static void op_Decrement(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Unsafe.BitCast<ulong, Decimal64>(value);
                result--;
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        public static IEnumerable<object[]> TryParsePartial_TestData()
        {
            NumberStyles style = NumberStyles.Float;

            // Trailing invalid characters after a valid number
            yield return new object[] { "123abc", style, CultureInfo.InvariantCulture, Decimal64.Parse("123", CultureInfo.InvariantCulture), 3 };
            yield return new object[] { "12.5xyz", style, CultureInfo.InvariantCulture, Decimal64.Parse("12.5", CultureInfo.InvariantCulture), 4 };
            yield return new object[] { "+7e2!!", style, CultureInfo.InvariantCulture, Decimal64.Parse("7e2", CultureInfo.InvariantCulture), 4 };
            yield return new object[] { "-8.0#", style, CultureInfo.InvariantCulture, Decimal64.Parse("-8.0", CultureInfo.InvariantCulture), 4 };

            // No trailing invalid characters
            yield return new object[] { "123", style, CultureInfo.InvariantCulture, Decimal64.Parse("123", CultureInfo.InvariantCulture), 3 };

            // Special values with trailing invalid characters
            yield return new object[] { "Infinityabc", style, CultureInfo.InvariantCulture, Decimal64.PositiveInfinity, 8 };
            yield return new object[] { "-Infinityxyz", style, CultureInfo.InvariantCulture, Decimal64.NegativeInfinity, 9 };
            yield return new object[] { "NaNabc", style, CultureInfo.InvariantCulture, Decimal64.NaN, 3 };

            // Special values always consume surrounding whitespace (independent of AllowLeadingWhite/AllowTrailingWhite) before stopping on the first non-whitespace invalid character
            yield return new object[] { "Infinity   ", style, CultureInfo.InvariantCulture, Decimal64.PositiveInfinity, 11 };
            yield return new object[] { "Infinity  x", style, CultureInfo.InvariantCulture, Decimal64.PositiveInfinity, 10 };
            yield return new object[] { "+Infinity  x", style, CultureInfo.InvariantCulture, Decimal64.PositiveInfinity, 11 };
            yield return new object[] { "-Infinity  x", style, CultureInfo.InvariantCulture, Decimal64.NegativeInfinity, 11 };
            yield return new object[] { "NaN  x", style, CultureInfo.InvariantCulture, Decimal64.NaN, 5 };

            // AllowTrailingWhite has no effect on special values; the surrounding whitespace is still consumed
            yield return new object[] { "Infinity  x", (NumberStyles.Float & ~NumberStyles.AllowTrailingWhite), CultureInfo.InvariantCulture, Decimal64.PositiveInfinity, 10 };
        }

        [Theory]
        [MemberData(nameof(TryParsePartial_TestData))]
        public static void TryParsePartial(string value, NumberStyles style, IFormatProvider provider, Decimal64 expected, int expectedCharsConsumed)
        {
            Assert.True(Decimal64.TryParsePartial(value, style, provider, out Decimal64 result, out int charsConsumed));
            Assert.Equal(expected, result);
            Assert.Equal(expectedCharsConsumed, charsConsumed);

            Assert.True(Decimal64.TryParsePartial(value.AsSpan(), style, provider, out result, out charsConsumed));
            Assert.Equal(expected, result);
            Assert.Equal(expectedCharsConsumed, charsConsumed);

            byte[] utf8Bytes = System.Text.Encoding.UTF8.GetBytes(value);
            Assert.True(Decimal64.TryParsePartial(utf8Bytes.AsSpan(), style, provider, out result, out int bytesConsumed));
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
            Assert.False(Decimal64.TryParsePartial(value, style, provider, out Decimal64 result, out int charsConsumed));
            Assert.Equal(0, charsConsumed);

            Assert.False(Decimal64.TryParsePartial(value.AsSpan(), style, provider, out result, out charsConsumed));
            Assert.Equal(0, charsConsumed);

            byte[] utf8Bytes = System.Text.Encoding.UTF8.GetBytes(value);
            Assert.False(Decimal64.TryParsePartial(utf8Bytes.AsSpan(), style, provider, out result, out int bytesConsumed));
            Assert.Equal(0, bytesConsumed);
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x0000000000000001UL)] // +0 -> +MINFP
        [InlineData(0xB1C0000000000000UL, 0x0000000000000001UL)] // -0 -> +MINFP
        [InlineData(0x31C0000000000001UL, 0x2FE38D7EA4C68001UL)] // 1 -> 1.000000000000001
        [InlineData(0xB1C0000000000001UL, 0xEBF386F26FC0FFFFUL)] // -1 -> -0.9999999999999999
        [InlineData(0x77FB86F26FC0FFFFUL, 0x7800000000000000UL)] // +MAXFP -> +Infinity
        [InlineData(0xF7FB86F26FC0FFFFUL, 0xF7FB86F26FC0FFFEUL)] // -MAXFP steps toward zero
        [InlineData(0x0000000000000001UL, 0x0000000000000002UL)] // +MINFP
        [InlineData(0x8000000000000001UL, 0x8000000000000000UL)] // -MINFP -> -0
        [InlineData(0x6BFB86F26FC0FFFFUL, 0x30038D7EA4C68000UL)] // coefficient carry
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // +Infinity
        [InlineData(0xF800000000000000UL, 0xF7FB86F26FC0FFFFUL)] // -Infinity -> -MAXFP
        [InlineData(0xFC00000000000000UL, 0xFC00000000000000UL)] // NaN
        [InlineData(0x7E00000000001234UL, 0x7C00000000001234UL)] // signaling NaN canonicalized
        [InlineData(0x7C03FFFFFFFFFFFFUL, 0x7C00000000000000UL)] // out-of-range NaN payload canonicalized
        public static void BitIncrementTest(ulong bits, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.BitIncrement(Unsafe.BitCast<ulong, Decimal64>(bits))));
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x8000000000000001UL)] // +0 -> -MINFP
        [InlineData(0xB1C0000000000000UL, 0x8000000000000001UL)] // -0 -> -MINFP
        [InlineData(0x31C0000000000001UL, 0x6BF386F26FC0FFFFUL)] // 1 -> 0.9999999999999999
        [InlineData(0xB1C0000000000001UL, 0xAFE38D7EA4C68001UL)] // -1 -> -1.000000000000001
        [InlineData(0x77FB86F26FC0FFFFUL, 0x77FB86F26FC0FFFEUL)] // +MAXFP steps toward zero
        [InlineData(0xF7FB86F26FC0FFFFUL, 0xF800000000000000UL)] // -MAXFP -> -Infinity
        [InlineData(0x0000000000000001UL, 0x0000000000000000UL)] // +MINFP -> +0
        [InlineData(0x8000000000000001UL, 0x8000000000000002UL)] // -MINFP
        [InlineData(0x6BFB86F26FC0FFFFUL, 0x6BFB86F26FC0FFFEUL)] // normal step
        [InlineData(0x7800000000000000UL, 0x77FB86F26FC0FFFFUL)] // +Infinity -> +MAXFP
        [InlineData(0xF800000000000000UL, 0xF800000000000000UL)] // -Infinity
        [InlineData(0xFC00000000000000UL, 0xFC00000000000000UL)] // NaN
        [InlineData(0x7E00000000001234UL, 0x7C00000000001234UL)] // signaling NaN canonicalized
        [InlineData(0x7C03FFFFFFFFFFFFUL, 0x7C00000000000000UL)] // out-of-range NaN payload canonicalized
        public static void BitDecrementTest(ulong bits, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.BitDecrement(Unsafe.BitCast<ulong, Decimal64>(bits))));
            }
        }

        [Theory]
        [InlineData(0x31C0000000000001UL, 0)] // 1
        [InlineData(0x3260000000000001UL, 5)] // 1e5
        [InlineData(0x31C000000012D687UL, 6)] // 1234567
        [InlineData(0x3120000000000389UL, -3)] // 9.05e-3
        [InlineData(0x31C000000000002AUL, 1)] // 42
        [InlineData(0x25E0000000000001UL, -95)] // 1e-95
        [InlineData(0x3280000000000001UL, 6)] // 1e6
        [InlineData(0x31C0000000000000UL, int.MinValue)] // +0
        [InlineData(0xB1C0000000000000UL, int.MinValue)] // -0
        [InlineData(0xFC00000000000000UL, int.MaxValue)] // NaN
        [InlineData(0x7800000000000000UL, int.MaxValue)] // +Infinity
        [InlineData(0xF800000000000000UL, int.MaxValue)] // -Infinity
        public static void ILogBTest(ulong bits, int expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Decimal64.ILogB(Unsafe.BitCast<ulong, Decimal64>(bits)));
            }
        }

        [Theory]
        [InlineData(0x31C000000000007BUL, 0, 0x31C000000000007BUL)] // 123 scaleB 0
        [InlineData(0x31C000000000007BUL, 2, 0x320000000000007BUL)] // 123 scaleB 2
        [InlineData(0x31C000000000007BUL, -2, 0x318000000000007BUL)] // 123 scaleB -2
        [InlineData(0x31C0000000000001UL, 16, 0x33C0000000000001UL)] // absorb into coefficient
        [InlineData(0x31C0000000000009UL, 369, 0x5FE0000000000009UL)] // absorb at max quantum
        [InlineData(0x31C0000000000001UL, 394, 0x7800000000000000UL)] // overflow -> +Infinity
        [InlineData(0xB1C0000000000001UL, 394, 0xF800000000000000UL)] // overflow -> -Infinity
        [InlineData(0x01E0000000000001UL, -50, 0x0000000000000000UL)] // deep underflow -> +0
        [InlineData(0x000000000000000FUL, -1, 0x0000000000000002UL)] // gradual underflow, tie -> even (up)
        [InlineData(0x0000000000000019UL, -1, 0x0000000000000002UL)] // gradual underflow, tie -> even (stay)
        [InlineData(0x000000000000000EUL, -1, 0x0000000000000001UL)] // gradual underflow, rounds down
        [InlineData(0x31C0000000000000UL, 5, 0x3260000000000000UL)] // +0
        [InlineData(0xB1C0000000000000UL, 5, 0xB260000000000000UL)] // -0
        [InlineData(0xFC00000000000000UL, 5, 0xFC00000000000000UL)] // NaN
        [InlineData(0x7800000000000000UL, 5, 0x7800000000000000UL)] // +Infinity
        [InlineData(0xF800000000000000UL, 5, 0xF800000000000000UL)] // -Infinity
        [InlineData(0x7E00000000001234UL, 5, 0x7C00000000001234UL)] // signaling NaN canonicalized
        [InlineData(0x7C03FFFFFFFFFFFFUL, 5, 0x7C00000000000000UL)] // out-of-range NaN payload canonicalized
        public static void ScaleBTest(ulong bits, int n, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.ScaleB(Unsafe.BitCast<ulong, Decimal64>(bits), n)));
            }
        }

        [Theory]
        [InlineData(0x31C0000000000003UL, 0x31C0000000000002UL, 0xB1C0000000000001UL)] // 3 rem 2 = -1 (quotient rounds up to even 2)
        [InlineData(0x31C0000000000005UL, 0x31C0000000000002UL, 0x31C0000000000001UL)] // 5 rem 2 = 1 (quotient 2, exact half stays)
        [InlineData(0x31C0000000000007UL, 0x31C0000000000002UL, 0xB1C0000000000001UL)] // 7 rem 2 = -1 (quotient rounds up to even 4)
        [InlineData(0x31C000000000000BUL, 0x31C0000000000004UL, 0xB1C0000000000001UL)] // 11 rem 4 = -1 (nearest multiple 12)
        [InlineData(0xB1C000000000000BUL, 0x31C0000000000004UL, 0x31C0000000000001UL)] // -11 rem 4 = 1 (sign flips)
        [InlineData(0x31C000000000000AUL, 0x31C0000000000003UL, 0x31C0000000000001UL)] // 10 rem 3 = 1
        [InlineData(0x31C0000000000009UL, 0x31C0000000000003UL, 0x31C0000000000000UL)] // 9 rem 3 = +0 (exact multiple)
        [InlineData(0xB1C0000000000009UL, 0x31C0000000000003UL, 0xB1C0000000000000UL)] // -9 rem 3 = -0
        [InlineData(0x31C000000000002AUL, 0x7800000000000000UL, 0x31C000000000002AUL)] // finite rem +Infinity = finite
        [InlineData(0xB1C000000000002AUL, 0xF800000000000000UL, 0xB1C000000000002AUL)] // -finite rem -Infinity = -finite
        [InlineData(0x31C0000000000005UL, 0x31C0000000000000UL, 0x7C00000000000000UL)] // x rem 0 = NaN
        [InlineData(0x7800000000000000UL, 0x31C0000000000005UL, 0x7C00000000000000UL)] // +Infinity rem finite = NaN
        [InlineData(0xFC00000000000000UL, 0x31C0000000000005UL, 0xFC00000000000000UL)] // NaN rem finite = NaN
        [InlineData(0x31C0000000000005UL, 0xFC00000000000000UL, 0xFC00000000000000UL)] // finite rem NaN = NaN
        [InlineData(0x7E00000000001234UL, 0x31C0000000000005UL, 0x7C00000000001234UL)] // signaling NaN operand quieted
        [InlineData(0x31C0000000000005UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000000000UL)] // out-of-range NaN payload cleared
        [InlineData(0x4A8000000009AD67UL, 0x0E800000050B4C29UL, 0x8E800000019BDA7EUL)]
        [InlineData(0xB5E0000000626F94UL, 0x1D40000000000000UL, 0x7C00000000000000UL)]
        [InlineData(0xB4200FE72B9FDBC0UL, 0x17400000000A5185UL, 0x9740000000036ACEUL)]
        [InlineData(0x7800000000000000UL, 0x9C8000000252A74EUL, 0x7C00000000000000UL)]
        [InlineData(0xD3E00001CB6E5D69UL, 0x2180000000000038UL, 0xA180000000000018UL)]
        [InlineData(0x5A1F1A273FA44E96UL, 0x7800000000000000UL, 0x5A1F1A273FA44E96UL)]
        [InlineData(0xFC00000000000000UL, 0x3520000000000000UL, 0xFC00000000000000UL)]
        [InlineData(0x93005977BAC563A4UL, 0xFC00000000000000UL, 0xFC00000000000000UL)]
        [InlineData(0x7800000000000000UL, 0x3A00000000000124UL, 0x7C00000000000000UL)]
        [InlineData(0x1F2000013A188328UL, 0x0760000000000053UL, 0x8760000000000005UL)]
        [InlineData(0x7800000000000000UL, 0xAB820EB1DDB4A407UL, 0x7C00000000000000UL)]
        [InlineData(0x0C20000000017A49UL, 0x34E0000000000000UL, 0x7C00000000000000UL)]
        [InlineData(0x1B60000016CD3873UL, 0x3A40004A2EB474ADUL, 0x1B60000016CD3873UL)]
        [InlineData(0x9FE7AEF8FDA9509FUL, 0xADC0000000000000UL, 0x7C00000000000000UL)]
        [InlineData(0x2B00000000038CEDUL, 0x02C00000E7C762E2UL, 0x82C000002855EE6EUL)]
        [InlineData(0xF800000000000000UL, 0x14E0000000001EEFUL, 0x7C00000000000000UL)]
        [InlineData(0x2200000000000000UL, 0xDC60000000811427UL, 0x2200000000000000UL)]
        [InlineData(0x99E0004DB83C1E4CUL, 0xF800000000000000UL, 0x99E0004DB83C1E4CUL)]
        [InlineData(0x9D210DF530D52797UL, 0x3D804E70291AD54DUL, 0x9D210DF530D52797UL)]
        [InlineData(0xAF6000000000027EUL, 0x8D80000000000000UL, 0x7C00000000000000UL)]
        [InlineData(0xB00000002A3460C2UL, 0x8C4000021DBBFBECUL, 0x8C400000D82162D0UL)]
        [InlineData(0xB04000173B5D4163UL, 0x9F80000000000000UL, 0x7C00000000000000UL)]
        [InlineData(0x8E85EF219683E203UL, 0xD4A00BA4519CCA7AUL, 0x8E85EF219683E203UL)]
        [InlineData(0xCAA0000000000007UL, 0x272FECB8E7CAAA29UL, 0xA721863C708B7A09UL)]
        [InlineData(0x1920000000255B64UL, 0xCE60585A1B021D1DUL, 0x1920000000255B64UL)]
        [InlineData(0x5980000000000000UL, 0x3A80000000017568UL, 0x3A80000000000000UL)]
        [InlineData(0xFC00000000000000UL, 0xC540000000000000UL, 0xFC00000000000000UL)]
        [InlineData(0xFC00000000000000UL, 0xFC00000000000000UL, 0xFC00000000000000UL)]
        [InlineData(0x35204F0E3A71F3FEUL, 0x3D00000000000000UL, 0x7C00000000000000UL)]
        [InlineData(0xCC80000000000000UL, 0x7800000000000000UL, 0xCC80000000000000UL)]
        [InlineData(0xA9E0000000C23EA3UL, 0xD1400001A656CD97UL, 0xA9E0000000C23EA3UL)]
        [InlineData(0x9DA00008B4CFF7C9UL, 0x242000328AE0FDF4UL, 0x9DA00008B4CFF7C9UL)]
        [InlineData(0x488000000000002BUL, 0xC1600000053AAE73UL, 0xC16000000117B014UL)]
        [InlineData(0x2BE0000002AAAC79UL, 0xC6200000A117F30CUL, 0x2BE0000002AAAC79UL)]
        [InlineData(0x02E0000000001A97UL, 0x2800000000000005UL, 0x02E0000000001A97UL)]
        [InlineData(0xA240000000000000UL, 0x2A4000427E8EF016UL, 0xA240000000000000UL)]
        public static void Ieee754RemainderTest(ulong left, ulong right, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Decimal64.Ieee754Remainder(Unsafe.BitCast<ulong, Decimal64>(left), Unsafe.BitCast<ulong, Decimal64>(right));
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [Theory]
        [InlineData(0x31C0000000000004UL, 0x31C0000000000002UL)] // sqrt(4) = 2
        [InlineData(0x31C0000000000009UL, 0x31C0000000000003UL)] // sqrt(9) = 3
        [InlineData(0x31C0000000000064UL, 0x31C000000000000AUL)] // sqrt(100) = 10
        [InlineData(0x3200000000000004UL, 0x31E0000000000002UL)] // sqrt(4E2) = 2E1 (even exponent halves)
        [InlineData(0x3140000000000009UL, 0x3180000000000003UL)] // sqrt(9E-4) = 3E-2
        [InlineData(0x31C0000000000001UL, 0x31C0000000000001UL)] // sqrt(1) = 1
        [InlineData(0x31C0000000000002UL, 0x2FE50638410593E7UL)] // sqrt(2) = 1.414213562373095 (inexact)
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // sqrt(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // sqrt(-0) = -0 (sign preserved)
        [InlineData(0x3260000000000000UL, 0x3200000000000000UL)] // sqrt(0E5) = 0E2 (preferred exponent floor(5/2))
        [InlineData(0xB1C0000000000004UL, 0x7C00000000000000UL)] // sqrt(-4) = NaN (invalid)
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // sqrt(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // sqrt(-Infinity) = NaN (invalid)
        [InlineData(0xFC00000000000000UL, 0xFC00000000000000UL)] // sqrt(NaN) = NaN
        [InlineData(0xFC00000000001234UL, 0xFC00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void SqrtTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Sqrt(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000001UL)] // exp(+0) = 1
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000001UL)] // exp(-0) = 1
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // exp(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x31C0000000000000UL)] // exp(-Infinity) = +0
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // exp(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC00000000000000UL, 0xFC00000000000000UL)] // exp(-NaN) = -NaN (sign preserved)
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void ExpTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Exp(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            // Decimal64 evaluates exp in the software binary128 engine (as Intel does). Comparing through
            // binary64 bounds the check to double precision; the full accuracy is covered elsewhere.
            double expected = double.Exp(input);
            double actual = (double)Decimal64.Exp((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(expected), $"exp({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000001UL)] // exp10(+0) = 1
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000001UL)] // exp10(-0) = 1
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // exp10(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x31C0000000000000UL)] // exp10(-Infinity) = +0
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // exp10(NaN) = NaN
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void Exp10Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Exp10(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.Exp10((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(expected), $"exp10({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000001UL)] // exp2(+0) = 1
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000001UL)] // exp2(-0) = 1
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // exp2(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x31C0000000000000UL)] // exp2(-Infinity) = +0
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // exp2(NaN) = NaN
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void Exp2Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Exp2(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.Exp2((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(expected), $"exp2({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // expm1(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // expm1(-0) = -0 (sign preserved)
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // expm1(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0xB1C0000000000001UL)] // expm1(-Infinity) = -1
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // expm1(NaN) = NaN
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void ExpM1Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.ExpM1(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.ExpM1((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(expected), $"expm1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // exp2m1(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // exp2m1(-0) = -0 (sign preserved)
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // exp2m1(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0xB1C0000000000001UL)] // exp2m1(-Infinity) = -1
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // exp2m1(NaN) = NaN
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void Exp2M1Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Exp2M1(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.Exp2M1((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(expected), $"exp2m1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // exp10m1(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // exp10m1(-0) = -0 (sign preserved)
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // exp10m1(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0xB1C0000000000001UL)] // exp10m1(-Infinity) = -1
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // exp10m1(NaN) = NaN
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void Exp10M1Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Exp10M1(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.Exp10M1((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(expected), $"exp10m1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0xF800000000000000UL)] // log(+0) = -Infinity
        [InlineData(0xB1C0000000000000UL, 0xF800000000000000UL)] // log(-0) = -Infinity
        [InlineData(0x31C0000000000001UL, 0x31C0000000000000UL)] // log(1) = +0
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // log(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // log(-Infinity) = NaN
        [InlineData(0xB1C0000000000001UL, 0x7C00000000000000UL)] // log(-1) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // log(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC00000000000000UL, 0xFC00000000000000UL)] // log(-NaN) = -NaN (sign preserved)
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void LogTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Log(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            // Decimal64 evaluates log in the software binary128 engine (as Intel does). Comparing through
            // binary64 bounds the check to double precision; the full accuracy is covered elsewhere.
            double expected = double.Log(input);
            double actual = (double)Decimal64.Log((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x7C00000000000000UL, 0x31C0000000000002UL, 0x7C00000000000000UL)] // log(NaN, 2) = NaN
        [InlineData(0x31C0000000000002UL, 0x7C00000000000000UL, 0x7C00000000000000UL)] // log(2, NaN) = NaN
        [InlineData(0x31C0000000000002UL, 0x31C0000000000001UL, 0x7C00000000000000UL)] // log(2, 1) = NaN (base 1)
        [InlineData(0x31600000000003E8UL, 0x31A0000000000005UL, 0xB1C0000000000000UL)] // log(1.000, 0.5) = -0
        public static void LogNewBaseTest(ulong value, ulong newBase, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Log(Unsafe.BitCast<ulong, Decimal64>(value), Unsafe.BitCast<ulong, Decimal64>(newBase))));
            }
        }

        [Theory]
        [InlineData("8", "2", "3.000000000000000")]
        [InlineData("100", "10", "2.000000000000000")]
        [InlineData("2.5", "3", "0.8340437671464697300975132933358795420083467265341692611822354509568071")]
        [InlineData("1.000000000000001", "0.9999999999999999", "-9.999999999999994500000000000003575")]
        public static void LogNewBaseAccuracyTest(string input, string newBase, string oracle)
        {
            Decimal64 actual = Decimal64.Log(Decimal64.Parse(input, CultureInfo.InvariantCulture),
                Decimal64.Parse(newBase, CultureInfo.InvariantCulture));
            Decimal64 expected = Decimal64.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(actual),
                    Unsafe.BitCast<Decimal64, ulong>(expected), recordedUlp: 0, limit: 1);
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0xF800000000000000UL)] // log2(+0) = -Infinity
        [InlineData(0xB1C0000000000000UL, 0xF800000000000000UL)] // log2(-0) = -Infinity
        [InlineData(0x31C0000000000001UL, 0x31C0000000000000UL)] // log2(1) = +0
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // log2(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // log2(-Infinity) = NaN
        [InlineData(0xB1C0000000000001UL, 0x7C00000000000000UL)] // log2(-1) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // log2(NaN) = NaN
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void Log2Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Log2(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.Log2((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log2({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0xF800000000000000UL)] // log10(+0) = -Infinity
        [InlineData(0xB1C0000000000000UL, 0xF800000000000000UL)] // log10(-0) = -Infinity
        [InlineData(0x31C0000000000001UL, 0x31C0000000000000UL)] // log10(1) = +0
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // log10(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // log10(-Infinity) = NaN
        [InlineData(0xB1C0000000000001UL, 0x7C00000000000000UL)] // log10(-1) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // log10(NaN) = NaN
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void Log10Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Log10(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.Log10((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log10({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // logP1(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // logP1(-0) = -0 (sign preserved)
        [InlineData(0xB1C0000000000001UL, 0xF800000000000000UL)] // logP1(-1) = -Infinity
        [InlineData(0xB1C0000000000002UL, 0x7C00000000000000UL)] // logP1(-2) = NaN
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // logP1(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // logP1(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // logP1(NaN) = NaN
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        public static void LogP1Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.LogP1(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.LogP1((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"logP1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // log2P1(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // log2P1(-0) = -0 (sign preserved)
        [InlineData(0xB1C0000000000001UL, 0xF800000000000000UL)] // log2P1(-1) = -Infinity
        [InlineData(0xB1C0000000000002UL, 0x7C00000000000000UL)] // log2P1(-2) = NaN
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // log2P1(+Infinity) = +Infinity
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // log2P1(NaN) = NaN
        public static void Log2P1Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Log2P1(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.Log2P1((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log2P1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // log10P1(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // log10P1(-0) = -0 (sign preserved)
        [InlineData(0xB1C0000000000001UL, 0xF800000000000000UL)] // log10P1(-1) = -Infinity
        [InlineData(0xB1C0000000000002UL, 0x7C00000000000000UL)] // log10P1(-2) = NaN
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // log10P1(+Infinity) = +Infinity
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // log10P1(NaN) = NaN
        public static void Log10P1Test(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Log10P1(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            double actual = (double)Decimal64.Log10P1((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"log10P1({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // cbrt(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // cbrt(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0xF800000000000000UL)] // cbrt(-Infinity) = -Infinity
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // cbrt(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // cbrt(-0) = -0
        public static void CbrtTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Cbrt(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            // Decimal64 evaluates cbrt through the binary128 engine (as Intel does); comparing the result
            // cast back to binary64 stays within a few ulps of double.Cbrt.
            double expected = double.Cbrt(input);
            double actual = (double)Decimal64.Cbrt((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"cbrt({input}): expected {expected}, got {actual}");
        }

        // The near-tie inputs are the significands whose exact product sits closest to a rounding
        // boundary, which is where carrying the constant to fewer digits would decide the result
        // differently; the expected values were computed independently at several hundred digits.
        [Theory]
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // +Infinity
        [InlineData(0xF800000000000000UL, 0xF800000000000000UL)] // -Infinity
        [InlineData(0x31C0000000000000UL, 0x2D60000000000000UL)] // +0
        [InlineData(0xB1C0000000000000UL, 0xAD60000000000000UL)] // -0
        [InlineData(0x31C0000000000001UL, 0x2FA6335E2214CADAUL)] // 1
        [InlineData(0xB1C0000000000001UL, 0xAFA6335E2214CADAUL)] // -1
        [InlineData(0x31C00000000000B4UL, 0x2FEB29430A256D21UL)] // 180
        [InlineData(0x31C000000000005AUL, 0x2FE594A18512B691UL)] // 90
        [InlineData(0x77FB86F26FC0FFFFUL, 0x5FC6335E2214CAD9UL)] // MaxValue
        [InlineData(0xF7FB86F26FC0FFFFUL, 0xDFC6335E2214CAD9UL)] // MinValue
        [InlineData(0x0000000000000001UL, 0x0000000000000000UL)] // Epsilon
        [InlineData(0x8000000000000001UL, 0x8000000000000000UL)] // -Epsilon
        [InlineData(0x00038D7EA4C68000UL, 0x00000FDFA94D0207UL)] // MinNormal
        [InlineData(0x31D3C7CB9E6193D6UL, 0x6C6285FD7E8E7308UL)] // near tie 5567701906985942
        [InlineData(0x0033C7CB9E6193D6UL, 0x000373CC8CA7D84EUL)] // near tie 5567701906985942 subnormal
        [InlineData(0x31CBBEE7DBB055BFUL, 0x3194800A5C2EE663UL)] // near tie 3306127776306623
        [InlineData(0x002BBEE7DBB055BFUL, 0x00020CCDD604B0A3UL)] // near tie 3306127776306623 subnormal
        [InlineData(0x6C70C06A9B780723UL, 0x31A5B75B526CB460UL)] // near tie 9218763362141987
        [InlineData(0x6008C06A9B780723UL, 0x0005B75B526CB460UL)] // near tie 9218763362141987 subnormal
        [InlineData(0x31C702F9912FC653UL, 0x318C3CD2786CBFD9UL)] // near tie 1973595742914131
        [InlineData(0x002702F9912FC653UL, 0x000139483F3E132FUL)] // near tie 1973595742914131 subnormal
        [InlineData(0x31C4CD1B075AF51CUL, 0x31886131A50584C7UL)] // near tie 1351415878055196
        [InlineData(0x0024CD1B075AF51CUL, 0x0000D684F6E6F3AEUL)] // near tie 1351415878055196 subnormal
        [InlineData(0x31D508ECB38F52F9UL, 0x31A3ABD8BDBA398EUL)] // near tie 5920787228742393
        [InlineData(0x003508ECB38F52F9UL, 0x0003ABD8BDBA398EUL)] // near tie 5920787228742393 subnormal
        public static void DegreesToRadiansTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.DegreesToRadians(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        // The near-tie inputs are the significands whose exact product sits closest to a rounding
        // boundary, which is where carrying the constant to fewer digits would decide the result
        // differently; the expected values were computed independently at several hundred digits.
        [Theory]
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // +Infinity
        [InlineData(0xF800000000000000UL, 0xF800000000000000UL)] // -Infinity
        [InlineData(0x31C0000000000000UL, 0x2DC0000000000000UL)] // +0
        [InlineData(0xB1C0000000000000UL, 0xADC0000000000000UL)] // -0
        [InlineData(0x31C0000000000001UL, 0x30145B05528029C8UL)] // 1
        [InlineData(0xB1C0000000000001UL, 0xB0145B05528029C8UL)] // -1
        [InlineData(0x31C00000000000B4UL, 0x3063A9FBD687B59AUL)] // 180
        [InlineData(0x31C000000000005AUL, 0x305251EB30A68C01UL)] // 90
        [InlineData(0x77FB86F26FC0FFFFUL, 0x7800000000000000UL)] // MaxValue
        [InlineData(0xF7FB86F26FC0FFFFUL, 0xF800000000000000UL)] // MinValue
        [InlineData(0x0000000000000001UL, 0x0000000000000039UL)] // Epsilon
        [InlineData(0x8000000000000001UL, 0x8000000000000039UL)] // -Epsilon
        [InlineData(0x00038D7EA4C68000UL, 0x00345B05528029C8UL)] // MinNormal
        [InlineData(0x31D3C7CB9E6193D6UL, 0x320B55574E55B3B9UL)] // near tie 5567701906985942
        [InlineData(0x0033C7CB9E6193D6UL, 0x006B55574E55B3B9UL)] // near tie 5567701906985942 subnormal
        [InlineData(0x31CBBEE7DBB055BFUL, 0x3206BAD47EA97B66UL)] // near tie 3306127776306623
        [InlineData(0x002BBEE7DBB055BFUL, 0x0066BAD47EA97B66UL)] // near tie 3306127776306623 subnormal
        [InlineData(0x6C70C06A9B780723UL, 0x3212C3EAB0629378UL)] // near tie 9218763362141987
        [InlineData(0x6008C06A9B780723UL, 0x0072C3EAB0629378UL)] // near tie 9218763362141987 subnormal
        [InlineData(0x31C702F9912FC653UL, 0x32040471E1589F0CUL)] // near tie 1973595742914131
        [InlineData(0x002702F9912FC653UL, 0x00640471E1589F0CUL)] // near tie 1973595742914131 subnormal
        [InlineData(0x31C4CD1B075AF51CUL, 0x31FB824198B94A89UL)] // near tie 1351415878055196
        [InlineData(0x0024CD1B075AF51CUL, 0x005B824198B94A89UL)] // near tie 1351415878055196 subnormal
        [InlineData(0x31D508ECB38F52F9UL, 0x320C0D55A409DD23UL)] // near tie 5920787228742393
        [InlineData(0x003508ECB38F52F9UL, 0x006C0D55A409DD23UL)] // near tie 5920787228742393 subnormal
        public static void RadiansToDegreesTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.RadiansToDegrees(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData(0x7C00000000000000UL, 0x7800000000000000UL, 0x7800000000000000UL)] // hypot(NaN, +Infinity) = +Infinity
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL, 0x7800000000000000UL)] // hypot(+Infinity, NaN) = +Infinity
        [InlineData(0xF800000000000000UL, 0x31C0000000000002UL, 0x7800000000000000UL)] // hypot(-Infinity, 2) = +Infinity
        [InlineData(0x7C00000000000000UL, 0x31C0000000000002UL, 0x7C00000000000000UL)] // hypot(NaN, 2) = NaN
        [InlineData(0x31C0000000000002UL, 0x7C00000000000000UL, 0x7C00000000000000UL)] // hypot(2, NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x31C0000000000002UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0x31C0000000000002UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL)] // hypot(+0, +0) = +0
        [InlineData(0xB1C0000000000003UL, 0x31C0000000000000UL, 0x31C0000000000003UL)] // hypot(-3, +0) = 3
        [InlineData(0x31C0000000000000UL, 0xB1C0000000000004UL, 0x31C0000000000004UL)] // hypot(+0, -4) = 4
        public static void HypotTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Hypot(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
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
            // Decimal64 evaluates hypot through the binary128 engine (as Intel does); comparing the result
            // cast back to binary64 stays within a few ulps of double.Hypot.
            double expected = double.Hypot(x, y);
            double actual = (double)Decimal64.Hypot((Decimal64)x, (Decimal64)y);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"hypot({x}, {y}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x7C00000000001234UL, 5, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 5, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        [InlineData(0x31C0000000000008UL, 0, 0x7C00000000000000UL)] // rootn(x, 0) = NaN
        [InlineData(0x7800000000000000UL, 5, 0x7800000000000000UL)] // rootn(+Infinity, odd > 0) = +Infinity
        [InlineData(0x7800000000000000UL, 4, 0x7800000000000000UL)] // rootn(+Infinity, even > 0) = +Infinity
        [InlineData(0x7800000000000000UL, -5, 0x31C0000000000000UL)] // rootn(+Infinity, n < 0) = +0
        [InlineData(0xF800000000000000UL, 5, 0xF800000000000000UL)] // rootn(-Infinity, odd > 0) = -Infinity
        [InlineData(0xF800000000000000UL, 4, 0x7C00000000000000UL)] // rootn(-Infinity, even > 0) = NaN
        [InlineData(0xF800000000000000UL, -5, 0xB1C0000000000000UL)] // rootn(-Infinity, odd < 0) = -0
        [InlineData(0x31C0000000000000UL, 5, 0x31C0000000000000UL)] // rootn(+0, odd > 0) = +0
        [InlineData(0xB1C0000000000000UL, 5, 0xB1C0000000000000UL)] // rootn(-0, odd > 0) = -0
        [InlineData(0xB1C0000000000000UL, 4, 0x31C0000000000000UL)] // rootn(-0, even > 0) = +0
        [InlineData(0x31C0000000000000UL, -5, 0x7800000000000000UL)] // rootn(+0, n < 0) = +Infinity
        [InlineData(0xB1C0000000000000UL, -5, 0xF800000000000000UL)] // rootn(-0, odd < 0) = -Infinity
        [InlineData(0xB1C0000000000004UL, 2, 0x7C00000000000000UL)] // rootn(-4, even) = NaN
        [InlineData(0x3140000000001B58UL, 1, 0x2FD8DE76816D8000UL)] // rootn(0.7000, 1) uses the full-precision cohort
        [InlineData(0xB140000000001B58UL, 1, 0xAFD8DE76816D8000UL)] // rootn(-0.7000, 1) uses the full-precision cohort
        [InlineData(0x01C0000000000001UL, 1, 0x00005AF3107A4000UL)] // subnormal padding stops at the minimum quantum
        public static void RootNTest(ulong value, int n, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.RootN(Unsafe.BitCast<ulong, Decimal64>(value), n)));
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
            // Decimal64 evaluates rootn through the binary128 engine (as Intel does); comparing the result
            // cast back to binary64 stays within a few ulps of double.RootN.
            double expected = double.RootN(input, n);
            double actual = (double)Decimal64.RootN((Decimal64)input, n);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"rootn({input}, {n}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x7C00000000000000UL, 0x31C0000000000000UL, 0x31C0000000000001UL)] // pow(NaN, +0) = 1
        [InlineData(0x31C0000000000002UL, 0x31C0000000000000UL, 0x31C0000000000001UL)] // pow(2, +0) = 1
        [InlineData(0x31C0000000000002UL, 0xB1C0000000000000UL, 0x31C0000000000001UL)] // pow(2, -0) = 1
        [InlineData(0x31C0000000000001UL, 0x7C00000000000000UL, 0x31C0000000000001UL)] // pow(1, NaN) = 1
        [InlineData(0x31C0000000000001UL, 0x7800000000000000UL, 0x31C0000000000001UL)] // pow(1, +Infinity) = 1
        [InlineData(0x7C00000000000000UL, 0x31C0000000000002UL, 0x7C00000000000000UL)] // pow(NaN, 2) = NaN
        [InlineData(0x31C0000000000002UL, 0x7C00000000000000UL, 0x7C00000000000000UL)] // pow(2, NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x31C0000000000002UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0x31C0000000000002UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared
        [InlineData(0x31C0000000000002UL, 0x7800000000000000UL, 0x7800000000000000UL)] // pow(2, +Infinity) = +Infinity (|x| > 1)
        [InlineData(0x31C0000000000002UL, 0xF800000000000000UL, 0x31C0000000000000UL)] // pow(2, -Infinity) = +0
        [InlineData(0xB1C0000000000001UL, 0x7800000000000000UL, 0x31C0000000000001UL)] // pow(-1, +Infinity) = 1 (|x| == 1)
        [InlineData(0x7800000000000000UL, 0x31C0000000000002UL, 0x7800000000000000UL)] // pow(+Infinity, 2) = +Infinity
        [InlineData(0x7800000000000000UL, 0xB1C0000000000002UL, 0x31C0000000000000UL)] // pow(+Infinity, -2) = +0
        [InlineData(0xF800000000000000UL, 0x31C0000000000003UL, 0xF800000000000000UL)] // pow(-Infinity, 3) = -Infinity (odd)
        [InlineData(0xF800000000000000UL, 0x31C0000000000002UL, 0x7800000000000000UL)] // pow(-Infinity, 2) = +Infinity (even)
        [InlineData(0xF800000000000000UL, 0xB1C0000000000003UL, 0xB1C0000000000000UL)] // pow(-Infinity, -3) = -0 (odd, y < 0)
        [InlineData(0x31C0000000000000UL, 0x31C0000000000002UL, 0x31C0000000000000UL)] // pow(+0, 2) = +0
        [InlineData(0x31C0000000000000UL, 0xB1C0000000000002UL, 0x7800000000000000UL)] // pow(+0, -2) = +Infinity
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000003UL, 0xB1C0000000000000UL)] // pow(-0, 3) = -0 (odd)
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000002UL, 0x31C0000000000000UL)] // pow(-0, 2) = +0 (even)
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000003UL, 0xF800000000000000UL)] // pow(-0, -3) = -Infinity (odd, y < 0)
        public static void PowTest(ulong value, ulong exponent, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Pow(Unsafe.BitCast<ulong, Decimal64>(value), Unsafe.BitCast<ulong, Decimal64>(exponent))));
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
            // Decimal64 evaluates pow through the binary128 engine (as Intel does); comparing the result
            // cast back to binary64 stays within a few ulps of double.Pow.
            double expected = double.Pow(x, y);
            double actual = (double)Decimal64.Pow((Decimal64)x, (Decimal64)y);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"pow({x}, {y}): expected {expected}, got {actual}");
        }

        [Fact]
        public static void PowNegativeBaseNonIntegerReturnsNaN()
        {
            Assert.True(Decimal64.IsNaN(Decimal64.Pow((Decimal64)(-2.0), (Decimal64)0.5)));
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // sin(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // sin(-0) = -0
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // sin(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // sin(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // sin(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void SinTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Sin(Unsafe.BitCast<ulong, Decimal64>(value))));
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
        [InlineData(100.0)]
        [InlineData(-0.1)] // negative, |x| < 0.5: exercises the small-argument quadrant sign
        [InlineData(-0.25)]
        public static void SinAccuracyTest(double input)
        {
            // Decimal64 evaluates sin in the software binary128 engine (as Intel does). Comparing through
            // binary64 bounds the check to double precision.
            double expected = double.Sin(input);
            double actual = (double)Decimal64.Sin((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"sin({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData("1E100", -0.37237612366127669, -0.92808190507465534, 0.40123196199081435)]
        [InlineData("1E300", -0.985750425160377, -0.16821444437424507, 5.8600819259448981)]
        [InlineData("9.999999999999999E384", 0.10945032811433361, 0.99399226640636632, 0.1101118507793177)] // max Decimal64
        [InlineData("1.234567890123456E5", -0.99866344433892212, 0.051684861817756632, -19.322165315257272)] // negative exponent, |x| >= 1
        public static void TrigLargeArgumentTest(string value, double expectedSin, double expectedCos, double expectedTan)
        {
            // Large arguments no longer convert to binary128 exactly, so the range reduction runs in the
            // decimal domain. Verify (through binary64) that sin/cos/tan reduce mod 2*pi at any magnitude.
            Decimal64 x = Decimal64.Parse(value, CultureInfo.InvariantCulture);
            AssertClose(expectedSin, (double)Decimal64.Sin(x), value, "sin");
            AssertClose(expectedCos, (double)Decimal64.Cos(x), value, "cos");
            AssertClose(expectedTan, (double)Decimal64.Tan(x), value, "tan");

            static void AssertClose(double expected, double actual, string value, string fn)
                => Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"{fn}({value}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000001UL)] // cos(+0) = 1
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000001UL)] // cos(-0) = 1
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // cos(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // cos(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // cos(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void CosTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Cos(Unsafe.BitCast<ulong, Decimal64>(value))));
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
        [InlineData(100.0)]
        [InlineData(-0.3)]
        [InlineData(-0.1)]
        public static void CosAccuracyTest(double input)
        {
            // Decimal64 evaluates cos in the software binary128 engine (as Intel does).
            double expected = double.Cos(input);
            double actual = (double)Decimal64.Cos((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"cos({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // tan(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // tan(-0) = -0
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // tan(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // tan(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // tan(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void TanTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Tan(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            // Decimal64 evaluates tan in the software binary128 engine (as Intel does).
            double expected = double.Tan(input);
            double actual = (double)Decimal64.Tan((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"tan({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000001UL)] // sincos(+0) = (+0, 1)
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL, 0x31C0000000000001UL)] // sincos(-0) = (-0, 1)
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL, 0x7C00000000000000UL)] // sincos(+Infinity) = (NaN, NaN)
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL, 0x7C00000000000000UL)] // sincos(NaN) = (NaN, NaN)
        public static void SinCosTest(ulong value, ulong expectedSin, ulong expectedCos)
        {
            // SAFETY: To be audited
            unsafe
            {
                (Decimal64 sin, Decimal64 cos) = Decimal64.SinCos(Unsafe.BitCast<ulong, Decimal64>(value));
                Assert.Equal(expectedSin, Unsafe.BitCast<Decimal64, ulong>(sin));
                Assert.Equal(expectedCos, Unsafe.BitCast<Decimal64, ulong>(cos));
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
            (Decimal64 sin, Decimal64 cos) = Decimal64.SinCos((Decimal64)input);
            Assert.True(double.Abs((double)sin - double.Sin(input)) <= 1e-13 * double.Abs(double.MaxMagnitude(double.Sin(input), 1.0)), $"sincos({input}).Sin");
            Assert.True(double.Abs((double)cos - double.Cos(input)) <= 1e-13 * double.Abs(double.MaxMagnitude(double.Cos(input), 1.0)), $"sincos({input}).Cos");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // atan(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // atan(-0) = -0
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // atan(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void AtanTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Atan(Unsafe.BitCast<ulong, Decimal64>(value))));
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
        [InlineData(100.0)]
        [InlineData(double.PositiveInfinity)] // atan(+Infinity) = +pi/2
        [InlineData(double.NegativeInfinity)] // atan(-Infinity) = -pi/2
        public static void AtanAccuracyTest(double input)
        {
            // Decimal64 evaluates atan in the software binary128 engine (as Intel does).
            double expected = double.Atan(input);
            double actual = (double)Decimal64.Atan((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"atan({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // asin(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // asin(-0) = -0
        [InlineData(0x31C0000000000002UL, 0x7C00000000000000UL)] // asin(2) is outside [-1, 1] -> NaN
        [InlineData(0xB1C0000000000002UL, 0x7C00000000000000UL)] // asin(-2) is outside [-1, 1] -> NaN
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // asin(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // asin(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // asin(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void AsinTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Asin(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            // Decimal64 evaluates asin in the software binary128 engine (as Intel does).
            double expected = double.Asin(input);
            double actual = (double)Decimal64.Asin((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"asin({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000002UL, 0x7C00000000000000UL)] // acos(2) is outside [-1, 1] -> NaN
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // acos(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // acos(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // acos(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void AcosTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Acos(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            // Decimal64 evaluates acos in the software binary128 engine (as Intel does).
            double expected = double.Acos(input);
            double actual = (double)Decimal64.Acos((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"acos({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000001UL, 0x31C0000000000000UL)] // atan2(+0, +1) = +0
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000001UL, 0xB1C0000000000000UL)] // atan2(-0, +1) = -0
        [InlineData(0x7C00000000000000UL, 0x31C0000000000001UL, 0x7C00000000000000UL)] // atan2(NaN, x) = NaN
        [InlineData(0x31C0000000000001UL, 0x7C00000000000000UL, 0x7C00000000000000UL)] // atan2(y, NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x31C0000000000001UL, 0x7C00000000001234UL)] // NaN payload preserved
        public static void Atan2Test(ulong y, ulong x, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Atan2(Unsafe.BitCast<ulong, Decimal64>(y), Unsafe.BitCast<ulong, Decimal64>(x))));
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
            // Decimal64 evaluates atan2 in the software binary128 engine (as Intel does).
            double expected = double.Atan2(y, x);
            double actual = (double)Decimal64.Atan2((Decimal64)y, (Decimal64)x);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"atan2({y}, {x}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // sinPi(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // sinPi(-0) = -0
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // sinPi(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // sinPi(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // sinPi(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void SinPiTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.SinPi(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData("0.25", "0.707106781186547524400844362104849039284835938")]
        [InlineData("-0.75", "-0.707106781186547524400844362104849039284835938")]
        [InlineData("2.25", "0.707106781186547524400844362104849039284835938")]
        [InlineData("0.1", "0.309016994374947424102293417182819058860154590")]
        [InlineData("-2.75", "-0.707106781186547524400844362104849039284835938")]
        [InlineData("1234.567", "0.977929339830721821623106314809873749321959736")]
        [InlineData("0.5", "1.00000000000000000000000000000000000000000000")] // sinPi(1/2) = 1 exactly
        [InlineData("-0.5", "-1.00000000000000000000000000000000000000000000")]
        [InlineData("1", "0.0")] // sinPi(integer) is an exact zero
        [InlineData("2", "0.0")]
        public static void SinPiAccuracyTest(string input, string oracle)
        {
            // The engine evaluates in software binary128 (as Intel does), so the result is compared to a
            // high-precision oracle -- the true value rounded to Decimal64 by the independently tested parser --
            // in decimal ULPs rather than round-tripped through double.
            Decimal64 actual = Decimal64.SinPi(Decimal64.Parse(input, CultureInfo.InvariantCulture));
            Decimal64 expected = Decimal64.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(actual),
                    Unsafe.BitCast<Decimal64, ulong>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000001UL)] // cosPi(+0) = 1
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000001UL)] // cosPi(-0) = 1
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // cosPi(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // cosPi(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // cosPi(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void CosPiTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.CosPi(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData(0.5)]
        [InlineData(-0.5)]
        [InlineData(1.5)]
        [InlineData(-1.5)]
        public static void CosPiHalfIntegerReturnsPositiveZero(double input)
        {
            // cosPi at a half-integer is +0; comparing through double hides the sign, so check the raw sign bit.
            Decimal64 cosPi = Decimal64.CosPi((Decimal64)input);
            Assert.Equal(0.0, (double)cosPi);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0UL, Unsafe.BitCast<Decimal64, ulong>(cosPi) >> 63);

                (Decimal64 _, Decimal64 cos) = Decimal64.SinCosPi((Decimal64)input);
                Assert.Equal(0.0, (double)cos);
                Assert.Equal(0UL, Unsafe.BitCast<Decimal64, ulong>(cos) >> 63);
            }
        }

        [Theory]
        [InlineData("0.25", "0.707106781186547524400844362104849039284835938")]
        [InlineData("-0.75", "-0.707106781186547524400844362104849039284835938")]
        [InlineData("2.25", "0.707106781186547524400844362104849039284835938")]
        [InlineData("0.1", "0.951056516295153572116439333379382143405698634")]
        [InlineData("1234.567", "-0.208935890402411702274907259384464393664923236")]
        [InlineData("0.4999999", "0.000000314159265358974156133484288383422682765979151")]
        [InlineData("1", "-1.00000000000000000000000000000000000000000000")] // cosPi(odd integer) = -1 exactly
        [InlineData("2", "1.00000000000000000000000000000000000000000000")] // cosPi(even integer) = 1 exactly
        [InlineData("0.5", "0.0")] // cosPi(half-integer) is an exact zero
        [InlineData("1.5", "0.0")]
        public static void CosPiAccuracyTest(string input, string oracle)
        {
            Decimal64 actual = Decimal64.CosPi(Decimal64.Parse(input, CultureInfo.InvariantCulture));
            Decimal64 expected = Decimal64.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(actual),
                    Unsafe.BitCast<Decimal64, ulong>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // tanPi(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // tanPi(-0) = -0
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // tanPi(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // tanPi(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // tanPi(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void TanPiTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.TanPi(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Fact]
        public static void TanPiPoleTest()
        {
            // Half-integer arguments are poles; tanPi returns a signed infinity matching sinPi's sign.
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x7800000000000000UL, Unsafe.BitCast<Decimal64, ulong>(Decimal64.TanPi((Decimal64)0.5)));
                Assert.Equal(0xF800000000000000UL, Unsafe.BitCast<Decimal64, ulong>(Decimal64.TanPi((Decimal64)1.5)));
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
            Decimal64 actual = Decimal64.TanPi(Decimal64.Parse(input, CultureInfo.InvariantCulture));
            Decimal64 expected = Decimal64.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(actual),
                    Unsafe.BitCast<Decimal64, ulong>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000001UL)] // sinCosPi(+0) = (+0, 1)
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL, 0x31C0000000000001UL)] // sinCosPi(-0) = (-0, 1)
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL, 0x7C00000000000000UL)] // sinCosPi(+Infinity) = (NaN, NaN)
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL, 0x7C00000000000000UL)] // sinCosPi(NaN) = (NaN, NaN)
        public static void SinCosPiTest(ulong value, ulong expectedSin, ulong expectedCos)
        {
            // SAFETY: To be audited
            unsafe
            {
                (Decimal64 sin, Decimal64 cos) = Decimal64.SinCosPi(Unsafe.BitCast<ulong, Decimal64>(value));
                Assert.Equal(expectedSin, Unsafe.BitCast<Decimal64, ulong>(sin));
                Assert.Equal(expectedCos, Unsafe.BitCast<Decimal64, ulong>(cos));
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
            (Decimal64 sin, Decimal64 cos) = Decimal64.SinCosPi(Decimal64.Parse(input, CultureInfo.InvariantCulture));
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(sin),
                    Unsafe.BitCast<Decimal64, ulong>(Decimal64.Parse(sinOracle, CultureInfo.InvariantCulture)),
                    recordedUlp: 0.0);
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(cos),
                    Unsafe.BitCast<Decimal64, ulong>(Decimal64.Parse(cosOracle, CultureInfo.InvariantCulture)),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // atanPi(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // atanPi(-0) = -0
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // atanPi(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void AtanPiTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.AtanPi(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData(double.PositiveInfinity, 0.5)] // atanPi(+Infinity) = +1/2 exactly
        [InlineData(double.NegativeInfinity, -0.5)] // atanPi(-Infinity) = -1/2 exactly
        public static void AtanPiInfinityTest(double input, double expected)
        {
            Assert.Equal(expected, (double)Decimal64.AtanPi((Decimal64)input));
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
            Decimal64 actual = Decimal64.AtanPi(Decimal64.Parse(input, CultureInfo.InvariantCulture));
            Decimal64 expected = Decimal64.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(actual),
                    Unsafe.BitCast<Decimal64, ulong>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // asinPi(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // asinPi(-0) = -0
        [InlineData(0x31C0000000000002UL, 0x7C00000000000000UL)] // asinPi(2) is outside [-1, 1] -> NaN
        [InlineData(0xB1C0000000000002UL, 0x7C00000000000000UL)] // asinPi(-2) is outside [-1, 1] -> NaN
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // asinPi(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // asinPi(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // asinPi(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void AsinPiTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.AsinPi(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            Decimal64 actual = Decimal64.AsinPi(Decimal64.Parse(input, CultureInfo.InvariantCulture));
            Decimal64 expected = Decimal64.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(actual),
                    Unsafe.BitCast<Decimal64, ulong>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x31C0000000000002UL, 0x7C00000000000000UL)] // acosPi(2) is outside [-1, 1] -> NaN
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // acosPi(+Infinity) = NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // acosPi(-Infinity) = NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // acosPi(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void AcosPiTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.AcosPi(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Fact]
        public static void AcosPiZeroTest()
        {
            // acosPi(+/-0) = 1/2 exactly.
            Assert.Equal(0.5, (double)Decimal64.AcosPi((Decimal64)0.0));
            Assert.Equal(0.5, (double)Decimal64.AcosPi((Decimal64)(-0.0)));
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
            Decimal64 actual = Decimal64.AcosPi(Decimal64.Parse(input, CultureInfo.InvariantCulture));
            Decimal64 expected = Decimal64.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(actual),
                    Unsafe.BitCast<Decimal64, ulong>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000001UL, 0x31C0000000000000UL)] // atan2Pi(+0, +1) = +0
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000001UL, 0xB1C0000000000000UL)] // atan2Pi(-0, +1) = -0
        [InlineData(0x7C00000000000000UL, 0x31C0000000000001UL, 0x7C00000000000000UL)] // atan2Pi(NaN, x) = NaN
        [InlineData(0x31C0000000000001UL, 0x7C00000000000000UL, 0x7C00000000000000UL)] // atan2Pi(y, NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x31C0000000000001UL, 0x7C00000000001234UL)] // NaN payload preserved
        public static void Atan2PiTest(ulong y, ulong x, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Atan2Pi(Unsafe.BitCast<ulong, Decimal64>(y), Unsafe.BitCast<ulong, Decimal64>(x))));
            }
        }

        [Theory]
        [InlineData(double.PositiveInfinity, 1.0, 0.5)] // atan2Pi(+Infinity, finite) = 1/2
        [InlineData(double.PositiveInfinity, double.PositiveInfinity, 0.25)] // atan2Pi(+Infinity, +Infinity) = 1/4
        [InlineData(double.NegativeInfinity, double.NegativeInfinity, -0.75)] // atan2Pi(-Infinity, -Infinity) = -3/4
        public static void Atan2PiInfinityTest(double y, double x, double expected)
        {
            Assert.Equal(expected, (double)Decimal64.Atan2Pi((Decimal64)y, (Decimal64)x));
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
            Decimal64 actual = Decimal64.Atan2Pi(Decimal64.Parse(y, CultureInfo.InvariantCulture), Decimal64.Parse(x, CultureInfo.InvariantCulture));
            Decimal64 expected = Decimal64.Parse(oracle, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(
                    Unsafe.BitCast<Decimal64, ulong>(actual),
                    Unsafe.BitCast<Decimal64, ulong>(expected),
                    recordedUlp: 0.0);
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // sinh(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // sinh(-0) = -0
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // sinh(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0xF800000000000000UL)] // sinh(-Infinity) = -Infinity
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // sinh(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void SinhTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Sinh(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(-1.5)]
        [InlineData(2.0)]
        [InlineData(20.0)]
        public static void SinhAccuracyTest(double input)
        {
            // Decimal64 evaluates sinh in the software binary128 engine (as Intel does).
            double expected = double.Sinh(input);
            double actual = (double)Decimal64.Sinh((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"sinh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000001UL)] // cosh(+0) = 1
        [InlineData(0xB1C0000000000000UL, 0x31C0000000000001UL)] // cosh(-0) = 1
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // cosh(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x7800000000000000UL)] // cosh(-Infinity) = +Infinity
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // cosh(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void CoshTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Cosh(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(-1.5)]
        [InlineData(2.0)]
        [InlineData(20.0)]
        public static void CoshAccuracyTest(double input)
        {
            // Decimal64 evaluates cosh in the software binary128 engine (as Intel does).
            double expected = double.Cosh(input);
            double actual = (double)Decimal64.Cosh((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"cosh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // tanh(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // tanh(-0) = -0
        [InlineData(0x7800000000000000UL, 0x31C0000000000001UL)] // tanh(+Infinity) = 1
        [InlineData(0xF800000000000000UL, 0xB1C0000000000001UL)] // tanh(-Infinity) = -1
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // tanh(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void TanhTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Tanh(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            // Decimal64 evaluates tanh in the software binary128 engine (as Intel does).
            double expected = double.Tanh(input);
            double actual = (double)Decimal64.Tanh((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"tanh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // asinh(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // asinh(-0) = -0
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // asinh(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0xF800000000000000UL)] // asinh(-Infinity) = -Infinity
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // asinh(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void AsinhTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Asinh(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(0.5)]
        [InlineData(1.0)]
        [InlineData(-1.5)]
        [InlineData(2.0)]
        [InlineData(20.0)]
        public static void AsinhAccuracyTest(double input)
        {
            // Decimal64 evaluates asinh in the software binary128 engine (as Intel does).
            double expected = double.Asinh(input);
            double actual = (double)Decimal64.Asinh((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"asinh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000001UL, 0x31C0000000000000UL)] // acosh(1) = +0
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // acosh(+Infinity) = +Infinity
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // acosh(-Infinity) is a domain error -> NaN
        [InlineData(0x31C0000000000000UL, 0x7C00000000000000UL)] // acosh(+0) is a domain error -> NaN
        [InlineData(0xB1C0000000000001UL, 0x7C00000000000000UL)] // acosh(-1) is a domain error -> NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // acosh(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void AcoshTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Acosh(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(1.5)]
        [InlineData(2.0)]
        [InlineData(5.0)]
        [InlineData(100.0)]
        public static void AcoshAccuracyTest(double input)
        {
            // Decimal64 evaluates acosh in the software binary128 engine (as Intel does).
            double expected = double.Acosh(input);
            double actual = (double)Decimal64.Acosh((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"acosh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x31C0000000000000UL)] // atanh(+0) = +0
        [InlineData(0xB1C0000000000000UL, 0xB1C0000000000000UL)] // atanh(-0) = -0
        [InlineData(0x31C0000000000001UL, 0x7800000000000000UL)] // atanh(+1) = +Infinity (pole)
        [InlineData(0xB1C0000000000001UL, 0xF800000000000000UL)] // atanh(-1) = -Infinity (pole)
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL)] // atanh(+Infinity) is a domain error -> NaN
        [InlineData(0xF800000000000000UL, 0x7C00000000000000UL)] // atanh(-Infinity) is a domain error -> NaN
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL)] // atanh(NaN) = NaN
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // NaN payload preserved
        [InlineData(0xFC04000000000000UL, 0xFC00000000000000UL)] // out-of-range NaN payload cleared (sign preserved)
        public static void AtanhTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Atanh(Unsafe.BitCast<ulong, Decimal64>(value))));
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
            // Decimal64 evaluates atanh in the software binary128 engine (as Intel does).
            double expected = double.Atanh(input);
            double actual = (double)Decimal64.Atanh((Decimal64)input);
            Assert.True(double.Abs(actual - expected) <= 1e-13 * double.Abs(double.MaxMagnitude(expected, 1.0)), $"atanh({input}): expected {expected}, got {actual}");
        }

        [Theory]
        [InlineData(0x31C0000000000001UL, 0x3180000000000001UL, 0x3180000000000064UL)] // quantize(1, 1E-2) = 1.00 (exact scale up)
        [InlineData(0x31A0000000000019UL, 0x31C0000000000001UL, 0x31C0000000000002UL)] // quantize(2.5, 1E0) = 2 (ties to even)
        [InlineData(0x31A0000000000023UL, 0x31C0000000000001UL, 0x31C0000000000004UL)] // quantize(3.5, 1E0) = 4 (ties to even)
        [InlineData(0x31600000000004D2UL, 0x3180000000000001UL, 0x318000000000007BUL)] // quantize(1.234, 1E-2) = 1.23
        [InlineData(0x31C000000012D687UL, 0x31A0000000000001UL, 0x31A0000000BC6146UL)] // quantize(1234567, 1E-1) = 1234567.0
        [InlineData(0xB260000000000000UL, 0x3180000000000001UL, 0xB180000000000000UL)] // quantize(-0E5, 1E-2) = -0E-2 (target quantum)
        [InlineData(0x31C0000000000004UL, 0x3200000000000001UL, 0x3200000000000000UL)] // quantize(4, 1E2) = 0E2 (rounds to zero)
        [InlineData(0x31C000000000003CUL, 0x3200000000000001UL, 0x3200000000000001UL)] // quantize(60, 1E2) = 1E2 (rounds up)
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL, 0x7800000000000000UL)] // quantize(+Inf, +Inf) = +Inf
        [InlineData(0xF800000000000000UL, 0x7800000000000000UL, 0xF800000000000000UL)] // quantize(-Inf, +Inf) = -Inf (sign of x)
        [InlineData(0x7800000000000000UL, 0x31C0000000000001UL, 0x7C00000000000000UL)] // quantize(+Inf, finite) = NaN
        [InlineData(0x31C0000000000001UL, 0x7800000000000000UL, 0x7C00000000000000UL)] // quantize(finite, +Inf) = NaN
        [InlineData(0x7C00000000001234UL, 0x31C0000000000001UL, 0x7C00000000001234UL)] // quantize(qNaN, finite) = qNaN (payload preserved)
        [InlineData(0x31C0000000000001UL, 0x7C00000000002222UL, 0x7C00000000002222UL)] // quantize(finite, qNaN) = qNaN (payload preserved)
        public static void QuantizeTest(ulong value, ulong quantum, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Decimal64.Quantize(Unsafe.BitCast<ulong, Decimal64>(value), Unsafe.BitCast<ulong, Decimal64>(quantum));
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [Theory]
        [InlineData(0x3180000000003039UL, 0x3180000000000001UL)] // quantum(123.45) = 1E-2
        [InlineData(0xB1C0000000000007UL, 0x31C0000000000001UL)] // quantum(-7) = 1E0 (always positive)
        [InlineData(0x3260000000000000UL, 0x3260000000000001UL)] // quantum(0E5) = 1E5
        [InlineData(0x7800000000000000UL, 0x7800000000000000UL)] // quantum(+Inf) = +Inf
        [InlineData(0xF800000000000000UL, 0x7800000000000000UL)] // quantum(-Inf) = +Inf (sign cleared)
        [InlineData(0x7C00000000001234UL, 0x7C00000000001234UL)] // quantum(qNaN) = qNaN (payload preserved)
        [InlineData(0xFC00000000000000UL, 0xFC00000000000000UL)] // quantum(-NaN) = -NaN (propagated)
        public static void QuantumTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.GetQuantum(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [Theory]
        [InlineData(0x31C0000000000001UL, 0x31C00000000003E7UL, true)]  // same exponent
        [InlineData(0x31C0000000000001UL, 0x31A0000000000001UL, false)] // different exponent
        [InlineData(0x7C00000000000000UL, 0x7C00000000000000UL, true)]  // both NaN
        [InlineData(0x7C00000000000000UL, 0x31C0000000000001UL, false)] // NaN vs finite
        [InlineData(0x7800000000000000UL, 0xF800000000000000UL, true)]  // both Infinity
        [InlineData(0x7800000000000000UL, 0x7C00000000000000UL, false)] // Infinity vs NaN
        [InlineData(0x7800000000000000UL, 0x31C0000000000001UL, false)] // Infinity vs finite
        public static void SameQuantumTest(ulong x, ulong y, bool expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Decimal64.HaveSameQuantum(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y)));
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL)] // +0
        [InlineData(0xB1C0000000000000UL)] // -0
        [InlineData(0x31C0000000000001UL)] // +1
        [InlineData(0x7800000000000000UL)] // +Infinity
        [InlineData(0xF800000000000000UL)] // -Infinity
        [InlineData(0x7C00000000000000UL)] // NaN
        [InlineData(0x3180000000003039UL)] // 123.45
        [InlineData(0x7DFC0000000004D2UL)] // NaN with reserved-bit garbage (binary copy preserves non-canonical bits)
        public static void EncodeDecodeBinaryRoundTrips(ulong bits)
        {
            Decimal64 value = Decimal64.DecodeBinary(bits);
            Assert.Equal(bits, Decimal64.EncodeBinary(value));
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(bits, Unsafe.BitCast<Decimal64, ulong>(value));
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x2238000000000000UL)] // +0
        [InlineData(0x31C0000000000001UL, 0x2238000000000001UL)] // +1
        public static void EncodeDecimalKnownVectors(ulong bid, ulong dpd)
        {
            Assert.Equal(dpd, Decimal64.EncodeDecimal(Decimal64.DecodeBinary(bid)));
            Assert.Equal(bid, Decimal64.EncodeBinary(Decimal64.DecodeDecimal(dpd)));
        }

        [Theory]
        [InlineData(0x31C0000000000000UL)] // +0
        [InlineData(0xB1C0000000000000UL)] // -0
        [InlineData(0x31C0000000000001UL)] // +1
        [InlineData(0x3180000000003039UL)] // 123.45
        [InlineData(0x6C7386F26FC0FFFFUL)] // 9999999999999999 (leading digit 9)
        [InlineData(0x7800000000000000UL)] // +Infinity
        [InlineData(0xF800000000000000UL)] // -Infinity
        [InlineData(0x7C00000000000000UL)] // NaN
        [InlineData(0x7C000000000004D2UL)] // NaN with payload
        public static void EncodeDecodeDecimalRoundTrips(ulong bits)
        {
            Decimal64 value = Decimal64.DecodeBinary(bits);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(bits, Unsafe.BitCast<Decimal64, ulong>(Decimal64.DecodeDecimal(Decimal64.EncodeDecimal(value))));
            }
        }

        [Fact]
        public static void CrossEncodingCanonicalizesNaN()
        {
            // The bits between the signaling bit and the payload are reserved; a cross-encoding conversion drops them.
            const ulong ReservedMask = 0x01FC_0000_0000_0000UL;
            const ulong SignalingBit = 0x0200_0000_0000_0000UL;

            // BID -> DPD drops reserved-bit garbage while preserving the sign, marker, signaling bit, and payload.
            ulong canonicalDpd = Decimal64.EncodeDecimal(Decimal64.DecodeBinary(0x7C000000000004D2UL));
            ulong garbageDpd = Decimal64.EncodeDecimal(Decimal64.DecodeBinary(0x7C000000000004D2UL | ReservedMask));
            Assert.Equal(canonicalDpd, garbageDpd);
            Assert.Equal(0ul, garbageDpd & ReservedMask);

            // DPD -> BID canonicalizes the same way.
            Assert.Equal(0x7C000000000004D2UL, Decimal64.EncodeBinary(Decimal64.DecodeDecimal(canonicalDpd | ReservedMask)));

            // The signaling bit is preserved both ways (IEEE 754 exceptions are treated as disabled, so sNaN is not quieted).
            ulong signalingDpd = Decimal64.EncodeDecimal(Decimal64.DecodeBinary(0x7C000000000004D2UL | SignalingBit));
            Assert.Equal(SignalingBit, signalingDpd & SignalingBit);
            Assert.Equal(0x7C000000000004D2UL | SignalingBit, Decimal64.EncodeBinary(Decimal64.DecodeDecimal(signalingDpd)));
        }


        [Theory]
        [InlineData(0x31C0000000000002UL, 0x31C0000000000003UL, 0x31C0000000000004UL, 0x31C000000000000AUL)] // 2 * 3 + 4 = 10
        [InlineData(0x31000000000F4241UL, 0x31000000000F4241UL, 0xB1000000000F4242UL, 0x3040000000000001UL)] // 1.000001 * 1.000001 - 1.000002 = 1E-12 (fused)
        [InlineData(0x3260000000000000UL, 0x3200000000000003UL, 0x3160000000000007UL, 0x3160000000000007UL)] // 0E5 * 3E2 + 7E-3
        [InlineData(0x31C0000000000003UL, 0x31C0000000000004UL, 0x31C0000000000000UL, 0x31C000000000000CUL)] // 3 * 4 + 0 = 12
        [InlineData(0x31C0000000000002UL, 0x31C0000000000003UL, 0xB1C0000000000006UL, 0x31C0000000000000UL)] // 2 * 3 + (-6) = +0
        [InlineData(0xB1C0000000000002UL, 0x31C0000000000003UL, 0x31C0000000000006UL, 0x31C0000000000000UL)] // -2 * 3 + 6 = +0
        [InlineData(0x31C0000000000003UL, 0x7C00000000001234UL, 0x31C0000000000004UL, 0x7C00000000001234UL)] // 3 * qNaN(0x1234) + 4 -> qNaN
        [InlineData(0x7C00000000000011UL, 0x31C0000000000002UL, 0x7C00000000000022UL, 0x7C00000000000022UL)] // qNaN(x) * 2 + qNaN(z) -> z payload
        [InlineData(0x31C0000000000002UL, 0x7800000000000000UL, 0x31C0000000000003UL, 0x7800000000000000UL)] // 2 * +Inf + 3 = +Inf
        [InlineData(0xB1C0000000000002UL, 0x7800000000000000UL, 0x31C0000000000003UL, 0xF800000000000000UL)] // -2 * +Inf + 3 = -Inf
        [InlineData(0x31C0000000000000UL, 0x7800000000000000UL, 0x31C0000000000005UL, 0x7C00000000000000UL)] // 0 * +Inf + 5 -> qNaN
        [InlineData(0x31C0000000000002UL, 0x7800000000000000UL, 0xF800000000000000UL, 0x7C00000000000000UL)] // 2 * +Inf + (-Inf) -> qNaN
        public static void FusedMultiplyAddTest(ulong x, ulong y, ulong z, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Decimal64.FusedMultiplyAdd(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y), Unsafe.BitCast<ulong, Decimal64>(z));
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64BitDecrement), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void BitDecrement_IntelReferenceVectors(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.BitDecrement(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64BitIncrement), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void BitIncrement_IntelReferenceVectors(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.BitIncrement(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64ILogB), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ILogB_IntelReferenceVectors(ulong value, int expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Decimal64.ILogB(Unsafe.BitCast<ulong, Decimal64>(value)));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64ScaleB), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ScaleB_IntelReferenceVectors(ulong value, int n, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.ScaleB(Unsafe.BitCast<ulong, Decimal64>(value), n)));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64FusedMultiplyAdd), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void FusedMultiplyAdd_IntelReferenceVectors(ulong x, ulong y, ulong z, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Decimal64.FusedMultiplyAdd(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y), Unsafe.BitCast<ulong, Decimal64>(z));
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64TranscendentalUnary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void TranscendentalUnary_IntelReferenceVectors(string operation, ulong value, ulong expected, double recordedUlp)
        {
            Decimal64 x;
            // SAFETY: To be audited
            unsafe
            {
                x = Unsafe.BitCast<ulong, Decimal64>(value);
            }

            Decimal64 result = operation switch
            {
                "sin" => Decimal64.Sin(x),
                "cos" => Decimal64.Cos(x),
                "tan" => Decimal64.Tan(x),
                "asin" => Decimal64.Asin(x),
                "acos" => Decimal64.Acos(x),
                "atan" => Decimal64.Atan(x),
                "sinh" => Decimal64.Sinh(x),
                "cosh" => Decimal64.Cosh(x),
                "tanh" => Decimal64.Tanh(x),
                "asinh" => Decimal64.Asinh(x),
                "acosh" => Decimal64.Acosh(x),
                "atanh" => Decimal64.Atanh(x),
                "exp" => Decimal64.Exp(x),
                "exp2" => Decimal64.Exp2(x),
                "exp10" => Decimal64.Exp10(x),
                "expm1" => Decimal64.ExpM1(x),
                "log" => Decimal64.Log(x),
                "log2" => Decimal64.Log2(x),
                "log10" => Decimal64.Log10(x),
                "log1p" => Decimal64.LogP1(x),
                "cbrt" => Decimal64.Cbrt(x),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(Unsafe.BitCast<Decimal64, ulong>(result), expected, recordedUlp);
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64TranscendentalBinary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void TranscendentalBinary_IntelReferenceVectors(string operation, ulong left, ulong right, ulong expected, double recordedUlp)
        {
            Decimal64 x;
            Decimal64 y;
            // SAFETY: To be audited
            unsafe
            {
                x = Unsafe.BitCast<ulong, Decimal64>(left);
                y = Unsafe.BitCast<ulong, Decimal64>(right);
            }

            Decimal64 result = operation switch
            {
                "atan2" => Decimal64.Atan2(x, y),
                "pow" => Decimal64.Pow(x, y),
                "hypot" => Decimal64.Hypot(x, y),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                DecimalIeee754IntelTestData.AssertResultWithinUlp(Unsafe.BitCast<Decimal64, ulong>(result), expected, recordedUlp);
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Arithmetic), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void op_Arithmetic_IntelReferenceVectors(string operation, ulong left, ulong right, ulong expected)
        {
            Decimal64 l;
            Decimal64 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<ulong, Decimal64>(left);
                r = Unsafe.BitCast<ulong, Decimal64>(right);
            }

            Decimal64 result = operation switch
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
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Modulus), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void op_Modulus_IntelReferenceVectors(ulong left, ulong right, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 l = Unsafe.BitCast<ulong, Decimal64>(left);
                Decimal64 r = Unsafe.BitCast<ulong, Decimal64>(right);

                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(l % r));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Remainder), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Ieee754Remainder_IntelReferenceVectors(ulong left, ulong right, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 l = Unsafe.BitCast<ulong, Decimal64>(left);
                Decimal64 r = Unsafe.BitCast<ulong, Decimal64>(right);

                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Ieee754Remainder(l, r)));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Sqrt), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Sqrt_IntelReferenceVectors(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Sqrt(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Quantize), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Quantize_IntelReferenceVectors(ulong value, ulong quantum, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Decimal64.Quantize(Unsafe.BitCast<ulong, Decimal64>(value), Unsafe.BitCast<ulong, Decimal64>(quantum));
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Quantum), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Quantum_IntelReferenceVectors(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.GetQuantum(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Comparison), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void op_Comparison_IntelReferenceVectors(string operation, ulong left, ulong right, bool expected)
        {
            Decimal64 l;
            Decimal64 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<ulong, Decimal64>(left);
                r = Unsafe.BitCast<ulong, Decimal64>(right);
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
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Unary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void UnaryOperation_IntelReferenceVectors(string operation, ulong value, ulong expected)
        {
            Decimal64 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<ulong, Decimal64>(value);
            }

            Decimal64 result = operation switch
            {
                "abs" => Decimal64.Abs(v),
                "negate" => -v,
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64RoundIntegral), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void RoundIntegral_IntelReferenceVectors(string operation, ulong value, ulong expected)
        {
            Decimal64 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<ulong, Decimal64>(value);
            }

            Decimal64 result = operation switch
            {
                "round_integral_exact" => Decimal64.Round(v, 0, MidpointRounding.ToEven),
                "round_integral_nearest_even" => Decimal64.Round(v, 0, MidpointRounding.ToEven),
                "round_integral_nearest_away" => Decimal64.Round(v, 0, MidpointRounding.AwayFromZero),
                "round_integral_negative" => Decimal64.Floor(v),
                "round_integral_positive" => Decimal64.Ceiling(v),
                "round_integral_zero" => Decimal64.Truncate(v),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64BinaryValue), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void BinaryValueOperation_IntelReferenceVectors(string operation, ulong left, ulong right, ulong expected)
        {
            Decimal64 l;
            Decimal64 r;
            // SAFETY: To be audited
            unsafe
            {
                l = Unsafe.BitCast<ulong, Decimal64>(left);
                r = Unsafe.BitCast<ulong, Decimal64>(right);
            }

            Decimal64 result = operation switch
            {
                "copySign" => Decimal64.CopySign(l, r),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Predicate), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void Predicate_IntelReferenceVectors(string operation, ulong value, bool expected)
        {
            Decimal64 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<ulong, Decimal64>(value);
            }

            bool result = operation switch
            {
                "isNaN" => Decimal64.IsNaN(v),
                "isInf" => Decimal64.IsInfinity(v),
                "isFinite" => Decimal64.IsFinite(v),
                "isSigned" => Decimal64.IsNegative(v),
                "isNormal" => Decimal64.IsNormal(v),
                "isSubnormal" => Decimal64.IsSubnormal(v),
                _ => throw new InvalidOperationException($"Unexpected operation '{operation}'."),
            };

            Assert.Equal(expected, result);
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64FromInteger), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertFromInteger_IntelReferenceVectors(string integerType, string operand, ulong expected)
        {
            Decimal64 result = integerType switch
            {
                "int32" => (Decimal64)int.Parse(operand, CultureInfo.InvariantCulture),
                "int64" => (Decimal64)long.Parse(operand, CultureInfo.InvariantCulture),
                "uint32" => (Decimal64)DecimalIeee754IntelTestData.ParseUInt32(operand),
                "uint64" => (Decimal64)DecimalIeee754IntelTestData.ParseUInt64(operand),
                _ => throw new InvalidOperationException($"Unexpected integer type '{integerType}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64ToInteger), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertToInteger_IntelReferenceVectors(string integerType, ulong value, string expected)
        {
            Decimal64 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<ulong, Decimal64>(value);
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
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64ToBinary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertToBinary_IntelReferenceVectors(string binaryType, ulong value, ulong expected)
        {
            Decimal64 v;
            // SAFETY: To be audited
            unsafe
            {
                v = Unsafe.BitCast<ulong, Decimal64>(value);
            }

            switch (binaryType)
            {
                case "binary32": Assert.Equal((uint)expected, BitConverter.SingleToUInt32Bits((float)v)); break;
                case "binary64": Assert.Equal(expected, BitConverter.DoubleToUInt64Bits((double)v)); break;
                default: throw new InvalidOperationException($"Unexpected binary type '{binaryType}'.");
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64FromBinary), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertFromBinary_IntelReferenceVectors(string binaryType, ulong value, ulong expected)
        {
            Decimal64 result = binaryType switch
            {
                "binary32" => (Decimal64)BitConverter.UInt32BitsToSingle((uint)value),
                "binary64" => (Decimal64)BitConverter.UInt64BitsToDouble(value),
                _ => throw new InvalidOperationException($"Unexpected binary type '{binaryType}'."),
            };

            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [ConditionalTheory(typeof(DecimalIeee754IntelTestData), nameof(DecimalIeee754IntelTestData.IsAvailable))]
        [MemberData(nameof(DecimalIeee754IntelTestData.Decimal64Cross), MemberType = typeof(DecimalIeee754IntelTestData))]
        public static void ConvertFromDecimal_IntelReferenceVectors(string decimalType, UInt128 value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = decimalType switch
                {
                    "bid32" => (Decimal64)Unsafe.BitCast<uint, Decimal32>((uint)value),
                    "bid128" => (Decimal64)Unsafe.BitCast<UInt128, Decimal128>(value),
                    _ => throw new InvalidOperationException($"Unexpected decimal type '{decimalType}'."),
                };

                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [Theory]
        [InlineData("0", 0x31C0000000000000UL)]
        [InlineData("0.00", 0x3180000000000000UL)]
        [InlineData("1", 0x31C0000000000001UL)]
        [InlineData("1.00", 0x3180000000000064UL)]
        [InlineData("-1", 0xB1C0000000000001UL)]
        [InlineData("-1.00", 0xB180000000000064UL)]
        [InlineData("0.5", 0x31A0000000000005UL)]
        [InlineData("-0.5", 0xB1A0000000000005UL)]
        [InlineData("123.456", 0x316000000001E240UL)]
        [InlineData("-123.456", 0xB16000000001E240UL)]
        [InlineData("3.14159265358979", 0x30011DB9E76A2483UL)]
        [InlineData("79228162514264337593543950335", 0x337C25C268497682UL)]
        [InlineData("-79228162514264337593543950335", 0xB37C25C268497682UL)]
        [InlineData("0.0000000000000000000000000001", 0x2E40000000000001UL)]
        [InlineData("12345678901234567890123456789", 0x336462D53C8ABAC1UL)]
        [InlineData("9999999", 0x31C000000098967FUL)]
        [InlineData("10000000", 0x31C0000000989680UL)]
        [InlineData("2.5", 0x31A0000000000019UL)]
        [InlineData("0.1", 0x31A0000000000001UL)]
        [InlineData("0.2", 0x31A0000000000002UL)]
        [InlineData("0.3", 0x31A0000000000003UL)]
        public static void ConvertFromSystemDecimalTest(string value, ulong expected)
        {
            decimal d = decimal.Parse(value, CultureInfo.InvariantCulture);
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>((Decimal64)d));
            }
        }

        [Theory]
        [InlineData(0x31C0000000000000UL, 0x00000000, 0x00000000, 0x00000000, 0, false)]
        [InlineData(0x3180000000000000UL, 0x00000000, 0x00000000, 0x00000000, 2, false)]
        [InlineData(0x31C0000000000001UL, 0x00000001, 0x00000000, 0x00000000, 0, false)]
        [InlineData(0x3180000000000064UL, 0x00000064, 0x00000000, 0x00000000, 2, false)]
        [InlineData(0xB1C0000000000001UL, 0x00000001, 0x00000000, 0x00000000, 0, true)]
        [InlineData(0xB180000000000064UL, 0x00000064, 0x00000000, 0x00000000, 2, true)]
        [InlineData(0x31A0000000000005UL, 0x00000005, 0x00000000, 0x00000000, 1, false)]
        [InlineData(0xB1A0000000000005UL, 0x00000005, 0x00000000, 0x00000000, 1, true)]
        [InlineData(0x316000000001E240UL, 0x0001E240, 0x00000000, 0x00000000, 3, false)]
        [InlineData(0xB16000000001E240UL, 0x0001E240, 0x00000000, 0x00000000, 3, true)]
        [InlineData(0x30011DB9E76A2483UL, 0xE76A2483, 0x00011DB9, 0x00000000, 14, false)]
        [InlineData(0x2E40000000000001UL, 0x00000001, 0x00000000, 0x00000000, 28, false)]
        [InlineData(0x31C000000098967FUL, 0x0098967F, 0x00000000, 0x00000000, 0, false)]
        [InlineData(0x31C0000000989680UL, 0x00989680, 0x00000000, 0x00000000, 0, false)]
        [InlineData(0x31A0000000000019UL, 0x00000019, 0x00000000, 0x00000000, 1, false)]
        [InlineData(0x31A0000000000001UL, 0x00000001, 0x00000000, 0x00000000, 1, false)]
        [InlineData(0x31A0000000000002UL, 0x00000002, 0x00000000, 0x00000000, 1, false)]
        [InlineData(0x31A0000000000003UL, 0x00000003, 0x00000000, 0x00000000, 1, false)]
        public static void ConvertToSystemDecimalTest(ulong value, uint lo, uint mid, uint hi, byte scale, bool isNegative)
        {
            decimal expected = new decimal((int)lo, (int)mid, (int)hi, isNegative, scale);
            decimal actual;
            // SAFETY: To be audited
            unsafe
            {
                actual = (decimal)Unsafe.BitCast<ulong, Decimal64>(value);
            }

            Assert.Equal(expected, actual);
            Assert.Equal(decimal.GetBits(expected), decimal.GetBits(actual));
        }

        [Fact]
        public static void ConvertToSystemDecimalThrowsTest()
        {
            Assert.Throws<OverflowException>(() => (decimal)Decimal64.NaN);
            Assert.Throws<OverflowException>(() => (decimal)Decimal64.PositiveInfinity);
            Assert.Throws<OverflowException>(() => (decimal)Decimal64.NegativeInfinity);
            Assert.Throws<OverflowException>(() => (decimal)Decimal64.MaxValue);
            Assert.Throws<OverflowException>(() => (decimal)Decimal64.MinValue);
        }

        [Fact]
        public static void OneTest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x31C0000000000001UL, Unsafe.BitCast<Decimal64, ulong>(Decimal64.One));
            }
        }

        [Fact]
        public static void NegativeOneTest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0xB1C0000000000001UL, Unsafe.BitCast<Decimal64, ulong>(Decimal64.NegativeOne));
            }
        }

        [Fact]
        public static void ETest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x2FE9A8434EC8E225UL, Unsafe.BitCast<Decimal64, ulong>(Decimal64.E)); // +2.718281828459045
            }
        }

        [Fact]
        public static void PiTest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x2FEB29430A256D21UL, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Pi)); // +3.141592653589793
            }
        }

        [Fact]
        public static void TauTest()
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(0x2FF65286144ADA42UL, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Tau)); // +6.283185307179586
            }
        }

        public static IEnumerable<object[]> Abs_TestData()
        {
            yield return new object[] { 0x7C00000000000000UL, 0x7C00000000000000UL }; // Abs(NaN)
            yield return new object[] { 0xFC00000000000000UL, 0x7C00000000000000UL }; // Abs(-NaN)
            yield return new object[] { 0x7800000000000000UL, 0x7800000000000000UL }; // Abs(+Inf)
            yield return new object[] { 0xF800000000000000UL, 0x7800000000000000UL }; // Abs(-Inf)
            yield return new object[] { 0x31C0000000000000UL, 0x31C0000000000000UL }; // Abs(0)
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL }; // Abs(-0)
            yield return new object[] { 0x31C0000000000001UL, 0x31C0000000000001UL }; // Abs(1)
            yield return new object[] { 0xB1C0000000000001UL, 0x31C0000000000001UL }; // Abs(-1)
            yield return new object[] { 0x31C0000000000002UL, 0x31C0000000000002UL }; // Abs(2)
            yield return new object[] { 0xB1C0000000000002UL, 0x31C0000000000002UL }; // Abs(-2)
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL }; // Abs(3)
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL }; // Abs(-3)
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000005UL }; // Abs(5)
            yield return new object[] { 0xB1C0000000000005UL, 0x31C0000000000005UL }; // Abs(-5)
            yield return new object[] { 0x31C000000000000AUL, 0x31C000000000000AUL }; // Abs(10)
            yield return new object[] { 0xB1C000000000000AUL, 0x31C000000000000AUL }; // Abs(-10)
            yield return new object[] { 0x31A0000000000005UL, 0x31A0000000000005UL }; // Abs(0.5)
            yield return new object[] { 0xB1A0000000000005UL, 0x31A0000000000005UL }; // Abs(-0.5)
            yield return new object[] { 0x31A0000000000019UL, 0x31A0000000000019UL }; // Abs(2.5)
            yield return new object[] { 0x31A000000000000FUL, 0x31A000000000000FUL }; // Abs(1.5)
            yield return new object[] { 0x31C0000000000064UL, 0x31C0000000000064UL }; // Abs(100)
            yield return new object[] { 0x31C00000000003E8UL, 0x31C00000000003E8UL }; // Abs(1000)
            yield return new object[] { 0x31A0000000000001UL, 0x31A0000000000001UL }; // Abs(0.1)
            yield return new object[] { 0x31C0000000000009UL, 0x31C0000000000009UL }; // Abs(9)
            yield return new object[] { 0x3220000000000001UL, 0x3220000000000001UL }; // Abs(1E+3)
            yield return new object[] { 0x31A000000000000AUL, 0x31A000000000000AUL }; // Abs(1.0)
            yield return new object[] { 0x31800000000000C8UL, 0x31800000000000C8UL }; // Abs(2.00)
            yield return new object[] { 0x31E0000000000002UL, 0x31E0000000000002UL }; // Abs(2E+1)
            yield return new object[] { 0x0000000000000001UL, 0x0000000000000001UL }; // Abs(epsilon)
            yield return new object[] { 0x8000000000000001UL, 0x0000000000000001UL }; // Abs(-epsilon)
            yield return new object[] { 0x00038D7EA4C67FFFUL, 0x00038D7EA4C67FFFUL }; // Abs(largest_subnormal)
            yield return new object[] { 0x80038D7EA4C67FFFUL, 0x00038D7EA4C67FFFUL }; // Abs(-largest_subnormal)
            yield return new object[] { 0x01E0000000000001UL, 0x01E0000000000001UL }; // Abs(smallest_normal)
            yield return new object[] { 0x81E0000000000001UL, 0x01E0000000000001UL }; // Abs(-smallest_normal)
            yield return new object[] { 0x77FB86F26FC0FFFFUL, 0x77FB86F26FC0FFFFUL }; // Abs(maxvalue)
            yield return new object[] { 0xF7FB86F26FC0FFFFUL, 0x77FB86F26FC0FFFFUL }; // Abs(-maxvalue)
        }

        [Theory]
        [MemberData(nameof(Abs_TestData))]
        public static void AbsTest(ulong value, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Abs(Unsafe.BitCast<ulong, Decimal64>(value))));
            }
        }

        public static IEnumerable<object[]> Classification_TestData()
        {
            yield return new object[] { 0x7C00000000000000UL, false, false, true, false, true, false, false, false }; // NaN
            yield return new object[] { 0xFC00000000000000UL, false, false, true, true, false, false, false, false }; // -NaN
            yield return new object[] { 0x7800000000000000UL, false, true, false, false, true, false, true, true }; // +Inf
            yield return new object[] { 0xF800000000000000UL, false, true, false, true, false, true, false, true }; // -Inf
            yield return new object[] { 0x31C0000000000000UL, true, false, false, false, true, false, false, true }; // 0
            yield return new object[] { 0xB1C0000000000000UL, true, false, false, true, false, false, false, true }; // -0
            yield return new object[] { 0x31C0000000000001UL, true, false, false, false, true, false, false, true }; // 1
            yield return new object[] { 0xB1C0000000000001UL, true, false, false, true, false, false, false, true }; // -1
            yield return new object[] { 0x31C0000000000002UL, true, false, false, false, true, false, false, true }; // 2
            yield return new object[] { 0xB1C0000000000002UL, true, false, false, true, false, false, false, true }; // -2
            yield return new object[] { 0x31C0000000000003UL, true, false, false, false, true, false, false, true }; // 3
            yield return new object[] { 0xB1C0000000000003UL, true, false, false, true, false, false, false, true }; // -3
            yield return new object[] { 0x31C0000000000005UL, true, false, false, false, true, false, false, true }; // 5
            yield return new object[] { 0xB1C0000000000005UL, true, false, false, true, false, false, false, true }; // -5
            yield return new object[] { 0x31C000000000000AUL, true, false, false, false, true, false, false, true }; // 10
            yield return new object[] { 0xB1C000000000000AUL, true, false, false, true, false, false, false, true }; // -10
            yield return new object[] { 0x31A0000000000005UL, true, false, false, false, true, false, false, true }; // 0.5
            yield return new object[] { 0xB1A0000000000005UL, true, false, false, true, false, false, false, true }; // -0.5
            yield return new object[] { 0x31A0000000000019UL, true, false, false, false, true, false, false, true }; // 2.5
            yield return new object[] { 0x31A000000000000FUL, true, false, false, false, true, false, false, true }; // 1.5
            yield return new object[] { 0x31C0000000000064UL, true, false, false, false, true, false, false, true }; // 100
            yield return new object[] { 0x31C00000000003E8UL, true, false, false, false, true, false, false, true }; // 1000
            yield return new object[] { 0x31A0000000000001UL, true, false, false, false, true, false, false, true }; // 0.1
            yield return new object[] { 0x31C0000000000009UL, true, false, false, false, true, false, false, true }; // 9
            yield return new object[] { 0x3220000000000001UL, true, false, false, false, true, false, false, true }; // 1E+3
            yield return new object[] { 0x31A000000000000AUL, true, false, false, false, true, false, false, true }; // 1.0
            yield return new object[] { 0x31800000000000C8UL, true, false, false, false, true, false, false, true }; // 2.00
            yield return new object[] { 0x31E0000000000002UL, true, false, false, false, true, false, false, true }; // 2E+1
            yield return new object[] { 0x0000000000000001UL, true, false, false, false, true, false, false, true }; // epsilon
            yield return new object[] { 0x8000000000000001UL, true, false, false, true, false, false, false, true }; // -epsilon
            yield return new object[] { 0x00038D7EA4C67FFFUL, true, false, false, false, true, false, false, true }; // largest_subnormal
            yield return new object[] { 0x80038D7EA4C67FFFUL, true, false, false, true, false, false, false, true }; // -largest_subnormal
            yield return new object[] { 0x01E0000000000001UL, true, false, false, false, true, false, false, true }; // smallest_normal
            yield return new object[] { 0x81E0000000000001UL, true, false, false, true, false, false, false, true }; // -smallest_normal
            yield return new object[] { 0x77FB86F26FC0FFFFUL, true, false, false, false, true, false, false, true }; // maxvalue
            yield return new object[] { 0xF7FB86F26FC0FFFFUL, true, false, false, true, false, false, false, true }; // -maxvalue
        }

        [Theory]
        [MemberData(nameof(Classification_TestData))]
        public static void ClassificationTest(ulong value, bool isFinite, bool isInfinity, bool isNaN, bool isNegative, bool isPositive, bool isNegativeInfinity, bool isPositiveInfinity, bool isRealNumber)
        {
            Decimal64 d;
            // SAFETY: To be audited
            unsafe
            {
                d = Unsafe.BitCast<ulong, Decimal64>(value);
            }
            Assert.Equal(isFinite, Decimal64.IsFinite(d));
            Assert.Equal(isInfinity, Decimal64.IsInfinity(d));
            Assert.Equal(isNaN, Decimal64.IsNaN(d));
            Assert.Equal(isNegative, Decimal64.IsNegative(d));
            Assert.Equal(isPositive, Decimal64.IsPositive(d));
            Assert.Equal(isNegativeInfinity, Decimal64.IsNegativeInfinity(d));
            Assert.Equal(isPositiveInfinity, Decimal64.IsPositiveInfinity(d));
            Assert.Equal(isRealNumber, Decimal64.IsRealNumber(d));
        }

        public static IEnumerable<object[]> IsNormalIsSubnormal_TestData()
        {
            yield return new object[] { 0x7C00000000000000UL, false, false }; // NaN
            yield return new object[] { 0xFC00000000000000UL, false, false }; // -NaN
            yield return new object[] { 0x7800000000000000UL, false, false }; // +Inf
            yield return new object[] { 0xF800000000000000UL, false, false }; // -Inf
            yield return new object[] { 0x31C0000000000000UL, false, false }; // 0
            yield return new object[] { 0xB1C0000000000000UL, false, false }; // -0
            yield return new object[] { 0x31C0000000000001UL, true, false }; // 1
            yield return new object[] { 0xB1C0000000000001UL, true, false }; // -1
            yield return new object[] { 0x31C0000000000002UL, true, false }; // 2
            yield return new object[] { 0xB1C0000000000002UL, true, false }; // -2
            yield return new object[] { 0x31C0000000000003UL, true, false }; // 3
            yield return new object[] { 0xB1C0000000000003UL, true, false }; // -3
            yield return new object[] { 0x31C0000000000005UL, true, false }; // 5
            yield return new object[] { 0xB1C0000000000005UL, true, false }; // -5
            yield return new object[] { 0x31C000000000000AUL, true, false }; // 10
            yield return new object[] { 0xB1C000000000000AUL, true, false }; // -10
            yield return new object[] { 0x31A0000000000005UL, true, false }; // 0.5
            yield return new object[] { 0xB1A0000000000005UL, true, false }; // -0.5
            yield return new object[] { 0x31A0000000000019UL, true, false }; // 2.5
            yield return new object[] { 0x31A000000000000FUL, true, false }; // 1.5
            yield return new object[] { 0x31C0000000000064UL, true, false }; // 100
            yield return new object[] { 0x31C00000000003E8UL, true, false }; // 1000
            yield return new object[] { 0x31A0000000000001UL, true, false }; // 0.1
            yield return new object[] { 0x31C0000000000009UL, true, false }; // 9
            yield return new object[] { 0x3220000000000001UL, true, false }; // 1E+3
            yield return new object[] { 0x31A000000000000AUL, true, false }; // 1.0
            yield return new object[] { 0x31800000000000C8UL, true, false }; // 2.00
            yield return new object[] { 0x31E0000000000002UL, true, false }; // 2E+1
            yield return new object[] { 0x0000000000000001UL, false, true }; // epsilon
            yield return new object[] { 0x8000000000000001UL, false, true }; // -epsilon
            yield return new object[] { 0x00038D7EA4C67FFFUL, false, true }; // largest_subnormal
            yield return new object[] { 0x80038D7EA4C67FFFUL, false, true }; // -largest_subnormal
            yield return new object[] { 0x01E0000000000001UL, true, false }; // smallest_normal
            yield return new object[] { 0x81E0000000000001UL, true, false }; // -smallest_normal
            yield return new object[] { 0x77FB86F26FC0FFFFUL, true, false }; // maxvalue
            yield return new object[] { 0xF7FB86F26FC0FFFFUL, true, false }; // -maxvalue
        }

        [Theory]
        [MemberData(nameof(IsNormalIsSubnormal_TestData))]
        public static void IsNormalIsSubnormalTest(ulong value, bool isNormal, bool isSubnormal)
        {
            Decimal64 d;
            // SAFETY: To be audited
            unsafe
            {
                d = Unsafe.BitCast<ulong, Decimal64>(value);
            }
            Assert.Equal(isNormal, Decimal64.IsNormal(d));
            Assert.Equal(isSubnormal, Decimal64.IsSubnormal(d));
        }

        public static IEnumerable<object[]> IsInteger_TestData()
        {
            yield return new object[] { 0x7C00000000000000UL, false, false, false }; // NaN
            yield return new object[] { 0xFC00000000000000UL, false, false, false }; // -NaN
            yield return new object[] { 0x7800000000000000UL, false, false, false }; // +Inf
            yield return new object[] { 0xF800000000000000UL, false, false, false }; // -Inf
            yield return new object[] { 0x31C0000000000000UL, true, true, false }; // 0
            yield return new object[] { 0xB1C0000000000000UL, true, true, false }; // -0
            yield return new object[] { 0x31C0000000000001UL, true, false, true }; // 1
            yield return new object[] { 0xB1C0000000000001UL, true, false, true }; // -1
            yield return new object[] { 0x31C0000000000002UL, true, true, false }; // 2
            yield return new object[] { 0xB1C0000000000002UL, true, true, false }; // -2
            yield return new object[] { 0x31C0000000000003UL, true, false, true }; // 3
            yield return new object[] { 0xB1C0000000000003UL, true, false, true }; // -3
            yield return new object[] { 0x31C0000000000005UL, true, false, true }; // 5
            yield return new object[] { 0xB1C0000000000005UL, true, false, true }; // -5
            yield return new object[] { 0x31C000000000000AUL, true, true, false }; // 10
            yield return new object[] { 0xB1C000000000000AUL, true, true, false }; // -10
            yield return new object[] { 0x31A0000000000005UL, false, false, false }; // 0.5
            yield return new object[] { 0xB1A0000000000005UL, false, false, false }; // -0.5
            yield return new object[] { 0x31A0000000000019UL, false, false, false }; // 2.5
            yield return new object[] { 0x31A000000000000FUL, false, false, false }; // 1.5
            yield return new object[] { 0x31C0000000000064UL, true, true, false }; // 100
            yield return new object[] { 0x31C00000000003E8UL, true, true, false }; // 1000
            yield return new object[] { 0x31A0000000000001UL, false, false, false }; // 0.1
            yield return new object[] { 0x31C0000000000009UL, true, false, true }; // 9
            yield return new object[] { 0x3220000000000001UL, true, true, false }; // 1E+3
            yield return new object[] { 0x31A000000000000AUL, true, false, true }; // 1.0
            yield return new object[] { 0x31800000000000C8UL, true, true, false }; // 2.00
            yield return new object[] { 0x31E0000000000002UL, true, true, false }; // 2E+1
            yield return new object[] { 0x0000000000000001UL, false, false, false }; // epsilon
            yield return new object[] { 0x8000000000000001UL, false, false, false }; // -epsilon
            yield return new object[] { 0x00038D7EA4C67FFFUL, false, false, false }; // largest_subnormal
            yield return new object[] { 0x80038D7EA4C67FFFUL, false, false, false }; // -largest_subnormal
            yield return new object[] { 0x01E0000000000001UL, false, false, false }; // smallest_normal
            yield return new object[] { 0x81E0000000000001UL, false, false, false }; // -smallest_normal
            yield return new object[] { 0x77FB86F26FC0FFFFUL, true, true, false }; // maxvalue
            yield return new object[] { 0xF7FB86F26FC0FFFFUL, true, true, false }; // -maxvalue
        }

        [Theory]
        [MemberData(nameof(IsInteger_TestData))]
        public static void IsIntegerTest(ulong value, bool isInteger, bool isEvenInteger, bool isOddInteger)
        {
            Decimal64 d;
            // SAFETY: To be audited
            unsafe
            {
                d = Unsafe.BitCast<ulong, Decimal64>(value);
            }
            Assert.Equal(isInteger, Decimal64.IsInteger(d));
            Assert.Equal(isEvenInteger, Decimal64.IsEvenInteger(d));
            Assert.Equal(isOddInteger, Decimal64.IsOddInteger(d));
        }

        public static IEnumerable<object[]> MaxMagnitude_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x7C00000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0xB1C0000000000005UL, 0x7800000000000000UL, 0x7800000000000000UL };
            yield return new object[] { 0x7E00000000001234UL, 0x31C0000000000005UL, 0x7C00000000001234UL }; // non-canonical NaN operand is canonicalized
            yield return new object[] { 0x31C0000000000005UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000000000UL }; // non-canonical NaN operand is canonicalized
        }

        [Theory]
        [MemberData(nameof(MaxMagnitude_TestData))]
        public static void MaxMagnitudeTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.MaxMagnitude(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> MinMagnitude_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x7C00000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0xB1C0000000000005UL, 0x7800000000000000UL, 0xB1C0000000000005UL };
            yield return new object[] { 0x7E00000000001234UL, 0x31C0000000000005UL, 0x7C00000000001234UL }; // non-canonical NaN operand is canonicalized
            yield return new object[] { 0x31C0000000000005UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000000000UL }; // non-canonical NaN operand is canonicalized
        }

        [Theory]
        [MemberData(nameof(MinMagnitude_TestData))]
        public static void MinMagnitudeTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.MinMagnitude(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> MaxMagnitudeNumber_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0xB1C0000000000005UL, 0x7800000000000000UL, 0x7800000000000000UL };
            yield return new object[] { 0x7E00000000001234UL, 0x31C0000000000005UL, 0x31C0000000000005UL }; // non-canonical NaN dropped in favor of the number
            yield return new object[] { 0x7E00000000001234UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000001234UL }; // both NaN -> first operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MaxMagnitudeNumber_TestData))]
        public static void MaxMagnitudeNumberTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.MaxMagnitudeNumber(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> MinMagnitudeNumber_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0xB1C0000000000005UL, 0x7800000000000000UL, 0xB1C0000000000005UL };
            yield return new object[] { 0x7E00000000001234UL, 0x31C0000000000005UL, 0x31C0000000000005UL }; // non-canonical NaN dropped in favor of the number
            yield return new object[] { 0x7E00000000001234UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000001234UL }; // both NaN -> first operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MinMagnitudeNumber_TestData))]
        public static void MinMagnitudeNumberTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.MinMagnitudeNumber(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> MultiplyAddEstimate_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000002UL, 0x31C0000000000011UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000002UL, 0xB1C000000000000DUL };
            yield return new object[] { 0x31A0000000000001UL, 0x31A0000000000001UL, 0x31C0000000000001UL, 0x3180000000000065UL };
            yield return new object[] { 0x31C0000000000002UL, 0x31A0000000000019UL, 0xB1A0000000000005UL, 0x31A000000000002DUL };
            yield return new object[] { 0x31C000000000000AUL, 0x31C000000000000AUL, 0x31C0000000000001UL, 0x31C0000000000065UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000002UL, 0x31C0000000000003UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000000UL, 0x31C0000000000001UL, 0x7C00000000000000UL };
            yield return new object[] { 0x31C0000000000002UL, 0x31C0000000000003UL, 0xF800000000000000UL, 0xF800000000000000UL };
        }

        [Theory]
        [MemberData(nameof(MultiplyAddEstimate_TestData))]
        public static void MultiplyAddEstimateTest(ulong left, ulong right, ulong addend, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.MultiplyAddEstimate(Unsafe.BitCast<ulong, Decimal64>(left), Unsafe.BitCast<ulong, Decimal64>(right), Unsafe.BitCast<ulong, Decimal64>(addend))));
            }
        }

        public static IEnumerable<object[]> Max_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000005UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31A000000000000AUL, 0x3180000000000064UL, 0x3180000000000064UL };
            yield return new object[] { 0x31E0000000000002UL, 0x31C0000000000014UL, 0x31C0000000000014UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x7C00000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0xFC00000000000000UL, 0xB1C0000000000003UL, 0xFC00000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0xFC00000000000000UL, 0xFC00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xFC00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000003UL, 0x7800000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0xF800000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0xF800000000000000UL, 0x7800000000000000UL, 0x7800000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7E00000000001234UL, 0x31C0000000000005UL, 0x7C00000000001234UL }; // non-canonical NaN operand is canonicalized
            yield return new object[] { 0x31C0000000000005UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000000000UL }; // non-canonical NaN operand is canonicalized
        }

        [Theory]
        [MemberData(nameof(Max_TestData))]
        public static void MaxTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Max(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> Min_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0xB1C0000000000005UL, 0xB1C0000000000003UL, 0xB1C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31A000000000000AUL, 0x3180000000000064UL, 0x3180000000000064UL };
            yield return new object[] { 0x31E0000000000002UL, 0x31C0000000000014UL, 0x31C0000000000014UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x7C00000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0xFC00000000000000UL, 0xB1C0000000000003UL, 0xFC00000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0xFC00000000000000UL, 0xFC00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xFC00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xF800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0xF800000000000000UL, 0x7800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7E00000000001234UL, 0x31C0000000000005UL, 0x7C00000000001234UL }; // non-canonical NaN operand is canonicalized
            yield return new object[] { 0x31C0000000000005UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000000000UL }; // non-canonical NaN operand is canonicalized
        }

        [Theory]
        [MemberData(nameof(Min_TestData))]
        public static void MinTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Min(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> MaxNative_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000005UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31A000000000000AUL, 0x3180000000000064UL, 0x3180000000000064UL };
            yield return new object[] { 0x31E0000000000002UL, 0x31C0000000000014UL, 0x31C0000000000014UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0xFC00000000000000UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xFC00000000000000UL, 0xFC00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xFC00000000000000UL, 0xFC00000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000003UL, 0x7800000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0xF800000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0xF800000000000000UL, 0x7800000000000000UL, 0x7800000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0x31C0000000000005UL, 0x7E00000000001234UL, 0x7C00000000001234UL }; // NaN operand wins and is canonicalized
            yield return new object[] { 0x7E00000000001234UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000000000UL }; // both NaN -> second operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MaxNative_TestData))]
        public static void MaxNativeTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.MaxNative(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> MinNative_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0xB1C0000000000005UL, 0xB1C0000000000003UL, 0xB1C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31A000000000000AUL, 0x3180000000000064UL, 0x3180000000000064UL };
            yield return new object[] { 0x31E0000000000002UL, 0x31C0000000000014UL, 0x31C0000000000014UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0xFC00000000000000UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xFC00000000000000UL, 0xFC00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xFC00000000000000UL, 0xFC00000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xF800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0xF800000000000000UL, 0x7800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x7C00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0x31C0000000000005UL, 0x7E00000000001234UL, 0x7C00000000001234UL }; // NaN operand wins and is canonicalized
            yield return new object[] { 0x7E00000000001234UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000000000UL }; // both NaN -> second operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MinNative_TestData))]
        public static void MinNativeTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.MinNative(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> MaxNumber_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000005UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31A000000000000AUL, 0x3180000000000064UL, 0x3180000000000064UL };
            yield return new object[] { 0x31E0000000000002UL, 0x31C0000000000014UL, 0x31C0000000000014UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0xFC00000000000000UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xFC00000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0x7C00000000000000UL, 0xFC00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000003UL, 0x7800000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0xF800000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0xF800000000000000UL, 0x7800000000000000UL, 0x7800000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x7C00000000000000UL, 0x7800000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0x7E00000000001234UL, 0x31C0000000000005UL, 0x31C0000000000005UL }; // non-canonical NaN dropped in favor of the number
            yield return new object[] { 0x7E00000000001234UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000001234UL }; // both NaN -> first operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MaxNumber_TestData))]
        public static void MaxNumberTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.MaxNumber(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> MinNumber_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000005UL };
            yield return new object[] { 0xB1C0000000000005UL, 0xB1C0000000000003UL, 0xB1C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31A000000000000AUL, 0x3180000000000064UL, 0x3180000000000064UL };
            yield return new object[] { 0x31E0000000000002UL, 0x31C0000000000014UL, 0x31C0000000000014UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0xFC00000000000000UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xFC00000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0x7C00000000000000UL, 0xFC00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xF800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0xF800000000000000UL, 0x7800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x7C00000000000000UL, 0x7800000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0xF800000000000000UL };
            yield return new object[] { 0x7E00000000001234UL, 0x31C0000000000005UL, 0x31C0000000000005UL }; // non-canonical NaN dropped in favor of the number
            yield return new object[] { 0x7E00000000001234UL, 0x7C03FFFFFFFFFFFFUL, 0x7C00000000001234UL }; // both NaN -> first operand canonicalized
        }

        [Theory]
        [MemberData(nameof(MinNumber_TestData))]
        public static void MinNumberTest(ulong x, ulong y, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.MinNumber(Unsafe.BitCast<ulong, Decimal64>(x), Unsafe.BitCast<ulong, Decimal64>(y))));
            }
        }

        public static IEnumerable<object[]> CopySign_TestData()
        {
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000003UL, 0x31C0000000000005UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000005UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0xB1C0000000000005UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000005UL, 0xB1C0000000000003UL, 0xB1C0000000000005UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xB1C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x31A000000000000AUL, 0x3180000000000064UL, 0x31A000000000000AUL };
            yield return new object[] { 0x31E0000000000002UL, 0x31C0000000000014UL, 0x31E0000000000002UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0xB1C0000000000000UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000003UL, 0x7C00000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0x7C00000000000000UL, 0x31C0000000000003UL };
            yield return new object[] { 0xFC00000000000000UL, 0xB1C0000000000003UL, 0xFC00000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0xFC00000000000000UL, 0xB1C0000000000003UL };
            yield return new object[] { 0x7C00000000000000UL, 0xFC00000000000000UL, 0xFC00000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000003UL, 0x7800000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0xF800000000000000UL, 0xB1C0000000000003UL };
            yield return new object[] { 0xF800000000000000UL, 0x7800000000000000UL, 0x7800000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x7C00000000000000UL, 0x7800000000000000UL };
            yield return new object[] { 0x7C00000000000000UL, 0xF800000000000000UL, 0xFC00000000000000UL };
        }

        [Theory]
        [MemberData(nameof(CopySign_TestData))]
        public static void CopySignTest(ulong value, ulong sign, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.CopySign(Unsafe.BitCast<ulong, Decimal64>(value), Unsafe.BitCast<ulong, Decimal64>(sign))));
            }
        }

        public static IEnumerable<object[]> Sign_TestData()
        {
            yield return new object[] { 0x31C0000000000000UL, 0 };
            yield return new object[] { 0xB1C0000000000000UL, 0 };
            yield return new object[] { 0x31C0000000000001UL, 1 };
            yield return new object[] { 0xB1C0000000000001UL, -1 };
            yield return new object[] { 0x31C0000000000005UL, 1 };
            yield return new object[] { 0xB1C0000000000005UL, -1 };
            yield return new object[] { 0x31A0000000000005UL, 1 };
            yield return new object[] { 0xB1A0000000000005UL, -1 };
            yield return new object[] { 0x31A000000000000AUL, 1 };
            yield return new object[] { 0x31E0000000000002UL, 1 };
            yield return new object[] { 0x3160000000000001UL, 1 };
            yield return new object[] { 0x7800000000000000UL, 1 };
            yield return new object[] { 0xF800000000000000UL, -1 };
        }

        [Theory]
        [MemberData(nameof(Sign_TestData))]
        public static void SignTest(ulong value, int expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Decimal64.Sign(Unsafe.BitCast<ulong, Decimal64>(value)));
            }
        }

        [Fact]
        public static void SignNaNTest()
        {
            Assert.Throws<ArithmeticException>(() => Decimal64.Sign(Decimal64.NaN));
            Assert.Throws<ArithmeticException>(() => Decimal64.Sign(-Decimal64.NaN));
        }

        public static IEnumerable<object[]> Clamp_TestData()
        {
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C0000000000005UL };
            yield return new object[] { 0xB1C0000000000005UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C0000000000001UL };
            yield return new object[] { 0x31C000000000000FUL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C000000000000AUL };
            yield return new object[] { 0x31C0000000000001UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C0000000000001UL };
            yield return new object[] { 0x31C000000000000AUL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C000000000000AUL };
            yield return new object[] { 0x31A0000000000019UL, 0x31C0000000000002UL, 0x31C0000000000003UL, 0x31A0000000000019UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x7C00000000000000UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C000000000000AUL };
            yield return new object[] { 0xF800000000000000UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C0000000000001UL };
        }

        [Theory]
        [MemberData(nameof(Clamp_TestData))]
        public static void ClampTest(ulong value, ulong min, ulong max, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.Clamp(Unsafe.BitCast<ulong, Decimal64>(value), Unsafe.BitCast<ulong, Decimal64>(min), Unsafe.BitCast<ulong, Decimal64>(max))));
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
                    return Decimal64.Clamp(Decimal64.One, Unsafe.BitCast<ulong, Decimal64>(0x31C000000000000AUL), Unsafe.BitCast<ulong, Decimal64>(0x31C0000000000001UL));
                }
            });
        }

        public static IEnumerable<object[]> ClampNative_TestData()
        {
            yield return new object[] { 0x31C0000000000005UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C0000000000005UL };
            yield return new object[] { 0xB1C0000000000005UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C0000000000001UL };
            yield return new object[] { 0x31C000000000000FUL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C000000000000AUL };
            yield return new object[] { 0x31C0000000000001UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C0000000000001UL };
            yield return new object[] { 0x31C000000000000AUL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C000000000000AUL };
            yield return new object[] { 0x31A0000000000019UL, 0x31C0000000000002UL, 0x31C0000000000003UL, 0x31A0000000000019UL };
            yield return new object[] { 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x31C0000000000000UL, 0xB1C0000000000000UL, 0x31C0000000000000UL, 0x31C0000000000000UL };
            yield return new object[] { 0x31C0000000000003UL, 0xB1C0000000000003UL, 0x31C0000000000003UL, 0x31C0000000000003UL };
            yield return new object[] { 0x7C00000000000000UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C0000000000001UL };
            yield return new object[] { 0x7800000000000000UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C000000000000AUL };
            yield return new object[] { 0xF800000000000000UL, 0x31C0000000000001UL, 0x31C000000000000AUL, 0x31C0000000000001UL };
        }

        [Theory]
        [MemberData(nameof(ClampNative_TestData))]
        public static void ClampNativeTest(ulong value, ulong min, ulong max, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(Decimal64.ClampNative(Unsafe.BitCast<ulong, Decimal64>(value), Unsafe.BitCast<ulong, Decimal64>(min), Unsafe.BitCast<ulong, Decimal64>(max))));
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
                    return Decimal64.ClampNative(Decimal64.One, Unsafe.BitCast<ulong, Decimal64>(0x31C000000000000AUL), Unsafe.BitCast<ulong, Decimal64>(0x31C0000000000001UL));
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
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)123), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateChecked<int>(123)));
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)123), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateSaturating<int>(123)));
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)123), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateTruncating<int>(123)));

                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)(byte)255), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateChecked<byte>(255)));
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)(-5L)), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateChecked<long>(-5)));
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)1.5f), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateChecked<float>(1.5f)));
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)1.5), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateChecked<double>(1.5)));
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)1.5m), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateChecked<decimal>(1.5m)));
            }

            // The same type is returned unchanged, preserving the exact cohort member.
            Decimal64 value = (Decimal64)123456;
            // SAFETY: To be audited
            unsafe
            {
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>(value), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateChecked<Decimal64>(value)));

                // Cross-decimal conversions forward to the widening / narrowing operators.
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)(Decimal32)123), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateChecked<Decimal32>((Decimal32)123)));
                Assert.Equal(Unsafe.BitCast<Decimal64, ulong>((Decimal64)(Decimal128)123), Unsafe.BitCast<Decimal64, ulong>(Decimal64.CreateChecked<Decimal128>((Decimal128)123)));
            }
        }

        [Fact]
        public static void CreateToIntegerCheckedTest()
        {
            // The reverse direction (int.CreateChecked(Decimal64)) routes through Decimal64's
            // TryConvertToChecked, which throws on overflow, NaN, or infinity.
            Assert.Equal(123, int.CreateChecked((Decimal64)123));

            Assert.Throws<OverflowException>(() => byte.CreateChecked((Decimal64)300));
            Assert.Throws<OverflowException>(() => byte.CreateChecked((Decimal64)(-1)));
            Assert.Throws<OverflowException>(() => byte.CreateChecked(Decimal64.NaN));
            Assert.Throws<OverflowException>(() => byte.CreateChecked(Decimal64.PositiveInfinity));
            Assert.Throws<OverflowException>(() => byte.CreateChecked(Decimal64.NegativeInfinity));

            // A negative value in the open interval (-1, 0) truncates toward zero into range, so a
            // checked conversion to an unsigned target returns zero rather than throwing, matching
            // checked((byte)(-0.5)) and the binary floating-point to integer conversions.
            Assert.Equal((byte)0, byte.CreateChecked((Decimal64)(-0.5m)));
        }

        [Fact]
        public static void CreateToIntegerSaturatingTest()
        {
            // TryConvertToSaturating and TryConvertToTruncating share the saturating integer
            // operators: NaN becomes zero and out-of-range values clamp to the target's bounds.
            Assert.Equal((byte)200, byte.CreateSaturating((Decimal64)200));
            Assert.Equal(byte.MaxValue, byte.CreateSaturating((Decimal64)300));
            Assert.Equal((byte)0, byte.CreateSaturating((Decimal64)(-1)));
            Assert.Equal((byte)0, byte.CreateSaturating(Decimal64.NaN));
            Assert.Equal(byte.MaxValue, byte.CreateSaturating(Decimal64.PositiveInfinity));
            Assert.Equal((byte)0, byte.CreateSaturating(Decimal64.NegativeInfinity));

            // Truncating toward zero drops the fractional part.
            Assert.Equal(123, int.CreateTruncating((Decimal64)123.9m));
            Assert.Equal(byte.MaxValue, byte.CreateTruncating((Decimal64)300));
        }

        [Fact]
        public static void CreateToSystemDecimalTest()
        {
            // Saturating clamps to System.Decimal's range and maps NaN to zero.
            Assert.Equal(1.5m, decimal.CreateSaturating((Decimal64)1.5m));
            Assert.Equal(decimal.MaxValue, decimal.CreateSaturating(Decimal64.MaxValue));
            Assert.Equal(decimal.MinValue, decimal.CreateSaturating(Decimal64.MinValue));
            Assert.Equal(0.0m, decimal.CreateSaturating(Decimal64.NaN));

            // The nearest Decimal64 to decimal.MaxValue/MinValue rounds just outside System.Decimal's
            // range, so saturating and truncating must clamp rather than overflow the (decimal) cast.
            Assert.Equal(decimal.MaxValue, decimal.CreateSaturating((Decimal64)decimal.MaxValue));
            Assert.Equal(decimal.MinValue, decimal.CreateSaturating((Decimal64)decimal.MinValue));
            Assert.Equal(decimal.MaxValue, decimal.CreateTruncating((Decimal64)decimal.MaxValue));
            Assert.Equal(decimal.MinValue, decimal.CreateTruncating((Decimal64)decimal.MinValue));

            // Checked throws when the value cannot be represented, matching the (decimal) operator.
            Assert.Equal(1.5m, decimal.CreateChecked((Decimal64)1.5m));
            Assert.Throws<OverflowException>(() => decimal.CreateChecked(Decimal64.MaxValue));
            Assert.Throws<OverflowException>(() => decimal.CreateChecked(Decimal64.NaN));
        }

        public static IEnumerable<object[]> op_Modulus_TestData()
        {
            yield return new object[] { 0x41A00000002DEBDBUL, 0x17C0000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0xCA2000000000004FUL, 0x7800000000000000UL, 0xCA2000000000004FUL };
            yield return new object[] { 0xB6600000004150C1UL, 0xBCC0000000002448UL, 0xB6600000004150C1UL };
            yield return new object[] { 0x7800000000000000UL, 0xB1E00000000019C3UL, 0x7C00000000000000UL };
            yield return new object[] { 0x4960000000000000UL, 0x0DC0000000000024UL, 0x0DC0000000000000UL };
            yield return new object[] { 0x10EE600FD19029CBUL, 0xA6A000000094E674UL, 0x10EE600FD19029CBUL };
            yield return new object[] { 0x85CF1FFC772F327BUL, 0xBBA00000268EDEFFUL, 0x85CF1FFC772F327BUL };
            yield return new object[] { 0x48A0000000060DE1UL, 0xB5E01EFC5808BE55UL, 0x35E00BCDA6CEDA71UL };
            yield return new object[] { 0x2D80000000000012UL, 0xD6600000007B80C8UL, 0x2D80000000000012UL };
            yield return new object[] { 0xAFE0000000000000UL, 0x36E0000000000019UL, 0xAFE0000000000000UL };
            yield return new object[] { 0x33227424D5C43DDEUL, 0xCDE0029AD1B2EAB5UL, 0x33227424D5C43DDEUL };
            yield return new object[] { 0x81A0000000000000UL, 0xDFFE6402B104AB83UL, 0x81A0000000000000UL };
            yield return new object[] { 0xF800000000000000UL, 0xFC00000000000000UL, 0xFC00000000000000UL };
            yield return new object[] { 0x8A20000000001260UL, 0x18641BBD81D53E7DUL, 0x8A20000000001260UL };
            yield return new object[] { 0x8D000000000D7F91UL, 0xB960000141EB09DAUL, 0x8D000000000D7F91UL };
            yield return new object[] { 0xE6C19C4850147174UL, 0xB3000000000026E1UL, 0xE6C19C4850147174UL };
            yield return new object[] { 0xC2C000000000003AUL, 0x5FE003C84E63DFC8UL, 0xC2C000000000003AUL };
            yield return new object[] { 0x38C02B1AFA429C27UL, 0x5F800000000038C0UL, 0x38C02B1AFA429C27UL };
            yield return new object[] { 0xBA4000E2D684A0C5UL, 0xCFDEA1F334F310E9UL, 0xBA4000E2D684A0C5UL };
            yield return new object[] { 0x2900000000000000UL, 0x222000040FAA1C34UL, 0x2220000000000000UL };
            yield return new object[] { 0x1D400000006FF219UL, 0x52C00739A4B8C5B2UL, 0x1D400000006FF219UL };
            yield return new object[] { 0xA620000000046867UL, 0xD100000000000004UL, 0xA620000000046867UL };
            yield return new object[] { 0xD5A005E5E3DDA2EDUL, 0xFC00000000000000UL, 0xFC00000000000000UL };
            yield return new object[] { 0xA3400014152667BAUL, 0xCCE0000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x4140000000000000UL, 0x42C000000000001CUL, 0x4140000000000000UL };
            yield return new object[] { 0x07C0047B67EC371CUL, 0x2520000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x8EE2BC0886D8B658UL, 0x9E00000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x15A0000000000007UL, 0x80E0000000002291UL, 0x00E0000000000E1AUL };
            yield return new object[] { 0xC7E0000000000E7CUL, 0x54800000030D836EUL, 0xC7E0000000000E7CUL };
            yield return new object[] { 0x4BE031B4C864F3BEUL, 0xC920000000000007UL, 0x4920000000000000UL };
            yield return new object[] { 0x2BA0009305476749UL, 0x1800000000000294UL, 0x180000000000003CUL };
            yield return new object[] { 0xCB00207A9585137BUL, 0x95C0000000000000UL, 0x7C00000000000000UL };
            yield return new object[] { 0x9920000000000B0EUL, 0x1C40000003C50B28UL, 0x9920000000000B0EUL };
            yield return new object[] { 0x91A0000000000002UL, 0x524000000000003EUL, 0x91A0000000000002UL };
            yield return new object[] { 0x0100000000275140UL, 0xB2A008E9FA40DF3FUL, 0x0100000000275140UL };
            yield return new object[] { 0xBBE00002515A612BUL, 0xAFC0000000000351UL, 0xAFC000000000022CUL };
            yield return new object[] { 0x16E0000000000000UL, 0xAA800004CECAD583UL, 0x16E0000000000000UL };
            yield return new object[] { 0xD5400522C65A0499UL, 0x2CC0000000000017UL, 0xACC000000000000DUL };
            yield return new object[] { 0x0680000000000000UL, 0xEDE9769371960A39UL, 0x0680000000000000UL };
            yield return new object[] { 0x4580000000000000UL, 0x45600000000006C2UL, 0x4560000000000000UL };
        }

        [Theory]
        [MemberData(nameof(op_Modulus_TestData))]
        public static void op_Modulus(ulong left, ulong right, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Unsafe.BitCast<ulong, Decimal64>(left) % Unsafe.BitCast<ulong, Decimal64>(right);
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        public static IEnumerable<object[]> RoundToDigits_TestData()
        {
            yield return new object[] { 0xFC00000000000000UL, 0, MidpointRounding.ToEven, 0xFC00000000000000UL }; // canonical NaN passes through
            yield return new object[] { 0x7E00000000001234UL, 0, MidpointRounding.ToEven, 0x7C00000000001234UL }; // signaling NaN -> quiet NaN (payload preserved)
            yield return new object[] { 0x7C03FFFFFFFFFFFFUL, 3, MidpointRounding.ToZero, 0x7C00000000000000UL }; // out-of-range NaN payload cleared
            yield return new object[] { 0xFE00000000000000UL, 2, MidpointRounding.ToNegativeInfinity, 0xFC00000000000000UL }; // negative signaling NaN -> quiet NaN (sign preserved)
            yield return new object[] { 0x7800000000000000UL, 3, MidpointRounding.AwayFromZero, 0x7800000000000000UL }; // +Inf passes through
            yield return new object[] { 0xF800000000000000UL, 2, MidpointRounding.ToPositiveInfinity, 0xF800000000000000UL }; // -Inf passes through
            yield return new object[] { 0x31A0000000000019UL, 0, MidpointRounding.ToEven, 0x31C0000000000002UL }; // 2.5 -> 2 (ToEven)
            yield return new object[] { 0x31A0000000000019UL, 0, MidpointRounding.AwayFromZero, 0x31C0000000000003UL }; // 2.5 -> 3 (AwayFromZero)
            yield return new object[] { 0x31A0000000000023UL, 0, MidpointRounding.ToEven, 0x31C0000000000004UL }; // 3.5 -> 4 (ToEven)
            yield return new object[] { 0x31A0000000000005UL, 0, MidpointRounding.ToEven, 0x31C0000000000000UL }; // 0.5 -> 0 (ToEven)
            yield return new object[] { 0x31A0000000000005UL, 0, MidpointRounding.ToPositiveInfinity, 0x31C0000000000001UL }; // 0.5 -> 1 (ToPositiveInfinity)
            yield return new object[] { 0xB1A0000000000005UL, 0, MidpointRounding.ToNegativeInfinity, 0xB1C0000000000001UL }; // -0.5 -> -1 (ToNegativeInfinity)
            yield return new object[] { 0xB180000000000019UL, 0, MidpointRounding.ToPositiveInfinity, 0xB1C0000000000000UL }; // -0.25 -> -0 (ToPositiveInfinity)
            yield return new object[] { 0xB180000000000019UL, 0, MidpointRounding.ToNegativeInfinity, 0xB1C0000000000001UL }; // -0.25 -> -1 (ToNegativeInfinity)
            yield return new object[] { 0x3180000000000019UL, 0, MidpointRounding.ToZero, 0x31C0000000000000UL }; // 0.25 -> 0 (ToZero)
            yield return new object[] { 0x31A0000000000005UL, 5, MidpointRounding.ToEven, 0x31A0000000000005UL }; // already finer than target, no-op
            yield return new object[] { 0xB1A0000000000000UL, 0, MidpointRounding.ToNegativeInfinity, 0xB1C0000000000000UL }; // -0 stays -0 (ToNegativeInfinity)
            yield return new object[] { 0x316000000001E240UL, 2, MidpointRounding.ToEven, 0x318000000000303AUL }; // 123.456 -> 123.46 (ToEven)
            yield return new object[] { 0x5164296458D07D2CUL, 4, MidpointRounding.ToZero, 0x5164296458D07D2CUL };
            yield return new object[] { 0x3840000000000000UL, 5, MidpointRounding.ToPositiveInfinity, 0x3840000000000000UL };
            yield return new object[] { 0xFC00000000000000UL, 12, MidpointRounding.ToNegativeInfinity, 0xFC00000000000000UL };
            yield return new object[] { 0xC820008FE40A9785UL, 11, MidpointRounding.ToZero, 0xC820008FE40A9785UL };
            yield return new object[] { 0x9640000000000000UL, 0, MidpointRounding.ToZero, 0xB1C0000000000000UL };
            yield return new object[] { 0xF800000000000000UL, 2, MidpointRounding.AwayFromZero, 0xF800000000000000UL };
            yield return new object[] { 0xD2200012C6ADE789UL, 15, MidpointRounding.AwayFromZero, 0xD2200012C6ADE789UL };
            yield return new object[] { 0xD4C0000000097DE0UL, 16, MidpointRounding.ToPositiveInfinity, 0xD4C0000000097DE0UL };
            yield return new object[] { 0x37C002682D7CA496UL, 9, MidpointRounding.ToZero, 0x37C002682D7CA496UL };
            yield return new object[] { 0xF800000000000000UL, 12, MidpointRounding.AwayFromZero, 0xF800000000000000UL };
            yield return new object[] { 0x3B0000002F8737D0UL, 5, MidpointRounding.ToZero, 0x3B0000002F8737D0UL };
            yield return new object[] { 0x7800000000000000UL, 12, MidpointRounding.ToZero, 0x7800000000000000UL };
            yield return new object[] { 0xA1A00000000BA750UL, 15, MidpointRounding.ToZero, 0xAFE0000000000000UL };
            yield return new object[] { 0xA380118354CB3560UL, 6, MidpointRounding.ToPositiveInfinity, 0xB100000000000000UL };
            yield return new object[] { 0x51C000118D08CAA9UL, 7, MidpointRounding.ToZero, 0x51C000118D08CAA9UL };
            yield return new object[] { 0x0EE00000000923B9UL, 15, MidpointRounding.ToPositiveInfinity, 0x2FE0000000000001UL };
            yield return new object[] { 0x99C0000000000105UL, 18, MidpointRounding.ToPositiveInfinity, 0xAF80000000000000UL };
            yield return new object[] { 0x13A0000000A6B74AUL, 16, MidpointRounding.ToEven, 0x2FC0000000000000UL };
            yield return new object[] { 0x4D200010544A7EF9UL, 6, MidpointRounding.ToZero, 0x4D200010544A7EF9UL };
            yield return new object[] { 0xAFE129C247897D17UL, 15, MidpointRounding.ToZero, 0xAFE129C247897D17UL };
            yield return new object[] { 0x39E0000018DBDAC4UL, 18, MidpointRounding.ToZero, 0x39E0000018DBDAC4UL };
            yield return new object[] { 0x1CE0466A2E2FA67DUL, 1, MidpointRounding.ToEven, 0x31A0000000000000UL };
            yield return new object[] { 0xD6A000000005F3B6UL, 9, MidpointRounding.AwayFromZero, 0xD6A000000005F3B6UL };
            yield return new object[] { 0x5980000001992B99UL, 9, MidpointRounding.ToNegativeInfinity, 0x5980000001992B99UL };
            yield return new object[] { 0x98801012060B07C9UL, 7, MidpointRounding.ToNegativeInfinity, 0xB0E0000000000001UL };
            yield return new object[] { 0xDFE00000330EA053UL, 1, MidpointRounding.ToPositiveInfinity, 0xDFE00000330EA053UL };
            yield return new object[] { 0x5800000000000000UL, 15, MidpointRounding.ToNegativeInfinity, 0x5800000000000000UL };
            yield return new object[] { 0xA1C0000000000000UL, 9, MidpointRounding.ToNegativeInfinity, 0xB0A0000000000000UL };
            yield return new object[] { 0x31A000F013649DACUL, 10, MidpointRounding.ToZero, 0x31A000F013649DACUL };
            yield return new object[] { 0x59000039FBCD6B26UL, 11, MidpointRounding.ToPositiveInfinity, 0x59000039FBCD6B26UL };
            yield return new object[] { 0xDF200000000000BFUL, 5, MidpointRounding.ToZero, 0xDF200000000000BFUL };
            yield return new object[] { 0xB8600323BC8172A8UL, 11, MidpointRounding.ToZero, 0xB8600323BC8172A8UL };
            yield return new object[] { 0x0E633EA0E618A8C5UL, 1, MidpointRounding.ToZero, 0x31A0000000000000UL };
            yield return new object[] { 0xDF00007875FC51AAUL, 5, MidpointRounding.AwayFromZero, 0xDF00007875FC51AAUL };
            yield return new object[] { 0xBF200000033876D7UL, 5, MidpointRounding.ToPositiveInfinity, 0xBF200000033876D7UL };
            yield return new object[] { 0x8A6000000000282FUL, 13, MidpointRounding.ToZero, 0xB020000000000000UL };
            yield return new object[] { 0x0FA022B13F5EAC78UL, 0, MidpointRounding.ToPositiveInfinity, 0x31C0000000000001UL };
            yield return new object[] { 0xC840000000000000UL, 18, MidpointRounding.ToPositiveInfinity, 0xC840000000000000UL };
            yield return new object[] { 0x00C00006906B8E09UL, 0, MidpointRounding.ToNegativeInfinity, 0x31C0000000000000UL };
            yield return new object[] { 0x3500000000574DB9UL, 5, MidpointRounding.ToEven, 0x3500000000574DB9UL };
        }

        [Theory]
        [MemberData(nameof(RoundToDigits_TestData))]
        public static void RoundToDigits(ulong value, int digits, MidpointRounding mode, ulong expected)
        {
            // SAFETY: To be audited
            unsafe
            {
                Decimal64 result = Decimal64.Round(Unsafe.BitCast<ulong, Decimal64>(value), digits, mode);
                Assert.Equal(expected, Unsafe.BitCast<Decimal64, ulong>(result));
            }
        }

        [Fact]
        public static void RoundConvenienceOverloads()
        {
            Decimal64 x;
            // SAFETY: To be audited
            unsafe
            {
                x = Unsafe.BitCast<ulong, Decimal64>(0x31A0000000000019UL); // 2.5
            }

            Assert.Equal(Decimal64.Round(x, 0, MidpointRounding.ToPositiveInfinity), Decimal64.Ceiling(x));
            Assert.Equal(Decimal64.Round(x, 0, MidpointRounding.ToNegativeInfinity), Decimal64.Floor(x));
            Assert.Equal(Decimal64.Round(x, 0, MidpointRounding.ToZero), Decimal64.Truncate(x));
            Assert.Equal(Decimal64.Round(x, 0, MidpointRounding.ToEven), Decimal64.Round(x));
            Assert.Equal(Decimal64.Round(x, 0, MidpointRounding.AwayFromZero), Decimal64.Round(x, MidpointRounding.AwayFromZero));
            Assert.Equal(Decimal64.Round(x, 2, MidpointRounding.ToEven), Decimal64.Round(x, 2));
        }

        [Fact]
        public static void IFloatingPoint_ExponentAndSignificand()
        {
            IFloatingPoint<Decimal64> value;
            // SAFETY: To be audited
            unsafe
            {
                value = Unsafe.BitCast<ulong, Decimal64>(0x3180000000003039UL); // 123.45
            }

            Assert.Equal(sizeof(int), value.GetExponentByteCount());
            Assert.Equal(sizeof(ulong), value.GetSignificandByteCount());

            Span<byte> exponent = stackalloc byte[value.GetExponentByteCount()];
            Assert.True(value.TryWriteExponentLittleEndian(exponent, out int exponentWritten));
            Assert.Equal(sizeof(int), exponentWritten);
            Assert.Equal(-2, BinaryPrimitives.ReadInt32LittleEndian(exponent));

            Span<byte> significand = stackalloc byte[value.GetSignificandByteCount()];
            Assert.True(value.TryWriteSignificandLittleEndian(significand, out int significandWritten));
            Assert.Equal(sizeof(ulong), significandWritten);
            Assert.Equal(12345ul, BinaryPrimitives.ReadUInt64LittleEndian(significand));

            Assert.Equal(2, value.GetExponentShortestBitLength());
            Assert.Equal(54, value.GetSignificandBitLength());

            Span<byte> exponentBigEndian = stackalloc byte[value.GetExponentByteCount()];
            Assert.True(value.TryWriteExponentBigEndian(exponentBigEndian, out exponentWritten));
            Assert.Equal(sizeof(int), exponentWritten);
            Assert.Equal(-2, BinaryPrimitives.ReadInt32BigEndian(exponentBigEndian));

            Span<byte> significandBigEndian = stackalloc byte[value.GetSignificandByteCount()];
            Assert.True(value.TryWriteSignificandBigEndian(significandBigEndian, out significandWritten));
            Assert.Equal(sizeof(ulong), significandWritten);
            Assert.Equal(12345ul, BinaryPrimitives.ReadUInt64BigEndian(significandBigEndian));

            // A non-negative exponent exercises the other GetExponentShortestBitLength branch.
            // SAFETY: To be audited
            unsafe
            {
                IFloatingPoint<Decimal64> integer = Unsafe.BitCast<ulong, Decimal64>(0x31C0000000003039UL); // 12345
                Assert.Equal(0, integer.GetExponentShortestBitLength());

                Assert.Equal(123, Decimal64.ConvertToInteger<int>(Unsafe.BitCast<ulong, Decimal64>(0x3180000000003039UL)));
            }
        }

        [Fact]
        public static void IDecimalFloatingPointIeee754_GenericSurface()
        {
            GenericIeee754Surface.Verify<Decimal64>();
        }

    }
}
