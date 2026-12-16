// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Xunit;
using PyDict = System.Collections.Generic.OrderedDictionary<string, object?>;

namespace SuperPmi.Driver.Tests;

/// <summary>The expected outputs are what CPython's difflib and json produce for the same inputs.</summary>
public sealed class PyCompatTests
{
    private static string Diff(IReadOnlyList<string> a, IReadOnlyList<string> b, string from, string to, string lineTerm = "") =>
        string.Join("\n", UnifiedDiff.Generate(a, b, from, to, lineTerm: lineTerm));

    [Fact]
    public void UnifiedDiffSplitsDistantChangesIntoHunks()
    {
        string[] a = ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];
        string[] b = ["one", "TWO", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen"];
        Assert.Equal("""
            --- base/x
            +++ diff/x
            @@ -1,5 +1,5 @@
             one
            -two
            +TWO
             three
             four
             five
            @@ -10,3 +10,4 @@
             ten
             eleven
             twelve
            +thirteen
            """, Diff(a, b, "base/x", "diff/x"));
    }

    [Fact]
    public void UnifiedDiffFormatsEmptyRanges()
    {
        Assert.Equal("--- base/e\n+++ diff/e\n@@ -0,0 +1,2 @@\n+x\n+y", Diff([], ["x", "y"], "base/e", "diff/e"));
        Assert.Equal("--- base/d\n+++ diff/d\n@@ -1 +0,0 @@\n-x", Diff(["x"], [], "base/d", "diff/d"));
        Assert.Equal("", Diff(["same"], ["same"], "a", "b"));
    }

    [Fact]
    public void UnifiedDiffMatchesSequenceMatcherWithPopularLines()
    {
        List<string> a = [.. Enumerable.Range(0, 300).Select(i => i % 3 != 0 ? $"line {i % 7}" : $"unique {i}")];
        List<string> b = [.. a];
        b[10] = "changed 10";
        b.RemoveRange(150, 2);
        b.InsertRange(150, ["inserted A", "inserted B", "inserted C"]);
        b.RemoveAt(260);
        List<string> lines = [.. UnifiedDiff.Generate([.. a.Select(line => line + "\n")], [.. b.Select(line => line + "\n")], "base/0/f", "diff/0/f")];
        Assert.Equal(31, lines.Count);
        Assert.Equal("0e79ac5383843a4572a700167224830bb5170fa7b03822824bc631a879825aec",
                     Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines)))));
    }

    [Fact]
    public void JsonDumpsMatchesPythonIndentedAsciiOutput()
    {
        PyDict value = new()
        {
            ["a"] = 1,
            ["b"] = new List<object?>(),
            ["c"] = new PyDict(),
            ["d"] = new List<object?> { "x", new PyDict { ["e"] = null, ["f"] = true } },
            ["g"] = "q\"\\\n\t\u00e9\u20ac\U0001F600\x7f<>&'",
            ["h"] = -5L,
        };
        string expected = """
            {
              "a": 1,
              "b": [],
              "c": {},
              "d": [
                "x",
                {
                  "e": null,
                  "f": true
                }
              ],
              "g": "q\"\\\n\t\u00e9\u20ac\ud83d\ude00\u007f<>&'",
              "h": -5
            }
            """;
        Assert.Equal(expected, Py.JsonDumps(value));
        Assert.Equal(expected, Py.JsonDumps(Py.JsonLoads(expected)));
    }

    [Fact]
    public void FormatsLikePython()
    {
        Assert.Equal("0xffffffffffffffff", Py.FormatHex(Py.ParseHex("FFFFFFFFFFFFFFFF")));
        Assert.Equal("-0x10", Py.FormatHex(-16, sign: true));
        Assert.Equal("+0x0", Py.FormatHex(0, sign: true));
        Assert.Equal("+0", Py.FormatSigned(0));
        Assert.Equal("-3", Py.FormatSigned(-3));
        Assert.Equal(["a", "b", "", "c", "d"], Py.SplitLines("a\r\nb\n\rc\u2028d"));
        Assert.Equal("v8.dll", Py.NtBasename(@"C:\Program Files\v8\v8.dll"));
        Assert.Equal(["shared-library", @"C:\a,b\v8.dll", "0x10", "0x20", "0"], Csv.ParseLine("shared-library,\"C:\\a,b\\v8.dll\",0x10,0x20,0"));
        Assert.Equal(["a\"b", "c", ""], Csv.ParseLine("a\"b,\"c\","));
        Assert.Equal("b'12\\x00'", Py.BytesRepr("12\0"u8));
        Assert.Equal(["0.1", "1000000000000000.0", "1e+16", "0.0001", "1e-05", "-2.5"], new[] { 0.1, 1e15, 1e16, 1e-4, 1e-5, -2.5 }.Select(Py.FloatRepr));
        Assert.Equal("", Py.Suffix(".dll"));
        Assert.Equal("Foo.Bar", Py.Stem("Foo.Bar.dll"));
    }
}
