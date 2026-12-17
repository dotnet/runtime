// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

namespace SuperPmi.Driver.Tests;

public sealed class ParsingTests
{
    [Fact]
    public void ParsesQuotedCsvFields()
    {
        Assert.Equal(["shared-library", @"C:\a,b\v8.dll", "0x10", "0x20", "0"], Csv.ParseLine("shared-library,\"C:\\a,b\\v8.dll\",0x10,0x20,0"));
        Assert.Equal(["a\"b", "c", ""], Csv.ParseLine("a\"b,\"c\","));
    }

    [Fact]
    public void SplitsLinesWithAnyTerminator()
    {
        Assert.Equal(["a", "b", "", "c"], TextLines.Split("a\r\nb\n\nc\n"));
        Assert.Empty(TextLines.Split(""));
    }

    [Fact]
    public void ParsesV8Hex()
    {
        Assert.Equal(0xffffffffffffffffUL, WasmNative.ParseHex("FFFFFFFFFFFFFFFF"));
        Assert.Equal(0x7ff6UL, WasmNative.ParseHex("0x7ff6"));
        Assert.Equal("+0", WasmNative.FormatDelta(0));
        Assert.Equal("-3", WasmNative.FormatDelta(-3));
    }
}
