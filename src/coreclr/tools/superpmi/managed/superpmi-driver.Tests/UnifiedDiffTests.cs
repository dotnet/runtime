// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace SuperPmi.Driver.Tests;

public sealed class UnifiedDiffTests
{
    private static string Diff(IReadOnlyList<string> a, IReadOnlyList<string> b, string from, string to) =>
        string.Join("\n", UnifiedDiff.Generate(a, b, from, to));

    [Fact]
    public void SplitsDistantChangesIntoHunks()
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
    public void MergesNearbyChangesIntoOneHunk()
    {
        string[] a = ["a", "b", "c", "d", "e", "f", "g", "h"];
        string[] b = ["a", "B", "c", "d", "e", "f", "G", "h"];
        Assert.Equal("""
            --- a
            +++ b
            @@ -1,8 +1,8 @@
             a
            -b
            +B
             c
             d
             e
             f
            -g
            +G
             h
            """, Diff(a, b, "a", "b"));
    }

    [Fact]
    public void FormatsEmptyRanges()
    {
        Assert.Equal("--- base/e\n+++ diff/e\n@@ -0,0 +1,2 @@\n+x\n+y", Diff([], ["x", "y"], "base/e", "diff/e"));
        Assert.Equal("--- base/d\n+++ diff/d\n@@ -1 +0,0 @@\n-x", Diff(["x"], [], "base/d", "diff/d"));
        Assert.Equal("--- a\n+++ b\n@@ -1,2 +1,3 @@\n x\n+y\n z", Diff(["x", "z"], ["x", "y", "z"], "a", "b"));
        Assert.Empty(UnifiedDiff.Generate(["same"], ["same"], "a", "b"));
        Assert.Empty(UnifiedDiff.Generate([], [], "a", "b"));
    }

    [Fact]
    public void AppliesBackToTheNewLines()
    {
        List<string> a = [.. Enumerable.Range(0, 300).Select(i => i % 3 != 0 ? $"line {i % 7}" : $"unique {i}")];
        List<string> b = [.. a];
        b[10] = "changed 10";
        b.RemoveRange(150, 2);
        b.InsertRange(150, ["inserted A", "inserted B", "inserted C"]);
        b.RemoveAt(260);
        b.Add("appended");

        Assert.Equal(b, Apply(a, UnifiedDiff.Generate(a, b, "a", "b")));
        Assert.Equal(a, Apply(b, UnifiedDiff.Generate(b, a, "b", "a")));
    }

    private static List<string> Apply(List<string> original, List<string> patch)
    {
        List<string> result = [];
        int position = 0;
        foreach (string line in patch.Skip(2))
        {
            if (line.StartsWith("@@", System.StringComparison.Ordinal))
            {
                string oldRange = line.Split(' ')[1][1..];
                int start = int.Parse(oldRange.Split(',')[0]);
                int target = oldRange.EndsWith(",0", System.StringComparison.Ordinal) ? start : start - 1;
                result.AddRange(original.Skip(position).Take(target - position));
                position = target;
            }
            else if (line[0] == '+')
            {
                result.Add(line[1..]);
            }
            else
            {
                Assert.Equal(original[position], line[1..]);
                if (line[0] == ' ')
                {
                    result.Add(line[1..]);
                }

                position++;
            }
        }

        result.AddRange(original.Skip(position));
        return result;
    }
}
