// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Globalization;
using Xunit;

namespace Microsoft.DotNet.ILDisassembler.Tests;

public class FormattingTests
{
    // Expected values are what glibc printf("%.*g") produces: the "g" format is the same for finite values.
    [Theory]
    [InlineData(1.5, 8, "1.5")]
    [InlineData(0.1, 17, "0.10000000000000001")]
    [InlineData(100.0, 8, "100")]
    [InlineData(1e20, 8, "1e+20")]
    [InlineData(1.25e-5, 8, "1.25e-05")]
    [InlineData(0.0001, 8, "0.0001")]
    [InlineData(123456789.0, 8, "1.2345679e+08")]
    [InlineData(-2.5, 17, "-2.5")]
    [InlineData(1e100, 17, "1e+100")]
    public void GFormatMatchesPrintf(double value, int precision, string expected)
    {
        Assert.Equal(expected, value.ToString("g" + precision.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(0.5, 17, "0.5")]
    [InlineData(1.5, 8, "1.5")]
    [InlineData(100.0, 8, "100.0")]
    [InlineData(-0.0, 8, "-0.0")]
    [InlineData(1e20, 8, "1.0E+20")]
    [InlineData(1.25e-7, 8, "1.25E-07")]
    [InlineData(double.PositiveInfinity, 8, "inf")]
    [InlineData(double.NegativeInfinity, 8, "-inf")]
    public void ToStringWithDecimalSeparatorKeepsTheDecimalSeparator(double value, int precision, string expected)
    {
        Assert.Equal(expected, Dasm.ToStringWithDecimalSeparator(value, precision));
    }

    [Fact]
    public void ToStringWithDecimalSeparatorPrintsTheSignOfNaN()
    {
        // double.NaN has the sign bit set.
        Assert.Equal("-nan", Dasm.ToStringWithDecimalSeparator(double.NaN, 8));
        Assert.Equal("nan", Dasm.ToStringWithDecimalSeparator(BitConverter.Int64BitsToDouble(0x7FF8000000000000), 8));
    }

    [Theory]
    [InlineData("Foo", "Foo")]
    [InlineData("System.Object", "System.Object")]
    [InlineData("add", "'add'")]
    [InlineData(".ctor", ".ctor")]
    [InlineData(".cctor", ".cctor")]
    [InlineData(".hidden", "'.hidden'")]
    [InlineData("trailing.", "'trailing.'")]
    [InlineData("a..b", "'a..b'")]
    [InlineData("List`1", "List`1")]
    [InlineData("<Module>", "'<Module>'")]
    [InlineData("1abc", "'1abc'")]
    [InlineData("a#b", "'a#b'")]
    [InlineData("#ab", "#ab")]
    [InlineData("q?", "q?")]
    [InlineData("it's", "'it\\'s'")]
    [InlineData("tab\there", "'tab\\there'")]
    [InlineData("café", "'café'")]
    public void ProperNameQuotesKeywordsAndSpecialNames(string name, string expected)
    {
        Assert.Equal(expected, CreateDasm(new Options()).ProperName(name));
    }

    [Fact]
    public void QuoteAllNamesQuotesEverythingButConstructors()
    {
        Dasm dasm = CreateDasm(new Options { QuoteAllNames = true });
        Assert.Equal("'Foo'", dasm.ProperName("Foo"));
        Assert.Equal(".ctor", dasm.ProperName(".ctor"));
    }

    private static Dasm CreateDasm(Options options)
    {
        byte[] image = RoundTripTests.Assemble("""
            .assembly test { }
            .module test.dll
            """);
        return new Dasm(new System.Reflection.PortableExecutable.PEReader(new System.IO.MemoryStream(image)), options, "test.dll",
            System.IO.TextWriter.Null, System.IO.TextWriter.Null);
    }
}
