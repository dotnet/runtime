// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;

namespace SuperPmi.Driver;

/// <summary>Unified diffs of line sequences, using Myers' shortest edit script.</summary>
internal static class UnifiedDiff
{
    /// <summary>One line of the edit script: ' ' (in both), '-' (only in a) or '+' (only in b), with the line positions before it.</summary>
    private readonly record struct Edit(char Op, int I, int J);

    /// <summary>The lines of a unified diff (without line terminators), or none if the sequences are equal.</summary>
    public static List<string> Generate(IReadOnlyList<string> a, IReadOnlyList<string> b, string fromFile, string toFile, int context = 3)
    {
        List<Edit> edits = Edits(a, b);
        List<string> lines = [];
        int change = edits.FindIndex(edit => edit.Op != ' ');
        while (change >= 0)
        {
            // Changes separated by at most 2 * context unchanged lines share a hunk.
            int changeEnd = change;
            while (true)
            {
                while (changeEnd < edits.Count && edits[changeEnd].Op != ' ')
                {
                    changeEnd++;
                }

                int next = edits.FindIndex(changeEnd, edit => edit.Op != ' ');
                if (next < 0 || next - changeEnd > 2 * context)
                {
                    break;
                }

                changeEnd = next;
            }

            int start = Math.Max(0, change - context), end = Math.Min(edits.Count, changeEnd + context);
            int aCount = 0, bCount = 0;
            for (int k = start; k < end; k++)
            {
                aCount += edits[k].Op != '+' ? 1 : 0;
                bCount += edits[k].Op != '-' ? 1 : 0;
            }

            if (lines.Count == 0)
            {
                lines.Add($"--- {fromFile}");
                lines.Add($"+++ {toFile}");
            }

            lines.Add($"@@ -{FormatRange(edits[start].I, aCount)} +{FormatRange(edits[start].J, bCount)} @@");

            // Within a run of changes, the removed lines come before the added ones.
            List<string> added = [];
            for (int k = start; k < end; k++)
            {
                Edit edit = edits[k];
                if (edit.Op == '+')
                {
                    added.Add("+" + b[edit.J]);
                    continue;
                }

                if (edit.Op == ' ')
                {
                    lines.AddRange(added);
                    added.Clear();
                }

                lines.Add(edit.Op + a[edit.I]);
            }

            lines.AddRange(added);
            change = end < edits.Count ? edits.FindIndex(end, edit => edit.Op != ' ') : -1;
        }

        return lines;
    }

    private static string FormatRange(int start, int count) => count switch
    {
        0 => $"{start},0",
        1 => $"{start + 1}",
        _ => $"{start + 1},{count}",
    };

    private static List<Edit> Edits(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        int n = a.Count, m = b.Count, max = n + m;

        // v[offset + k] is the furthest x reached on diagonal k (x - y); trace[d] keeps diagonals -d-1..d+1 before step d.
        int offset = max + 1;
        int[] v = new int[2 * max + 3];
        List<int[]> trace = [];
        int steps = -1;
        for (int d = 0; d <= max && steps < 0; d++)
        {
            trace.Add(v.AsSpan(offset - d - 1, 2 * d + 3).ToArray());
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && v[offset + k - 1] < v[offset + k + 1]) ? v[offset + k + 1] : v[offset + k - 1] + 1;
                int y = x - k;
                while (x < n && y < m && a[x] == b[y])
                {
                    x++;
                    y++;
                }

                v[offset + k] = x;
                if (x >= n && y >= m)
                {
                    steps = d;
                    break;
                }
            }
        }

        List<Edit> edits = [];
        int i = n, j = m;
        for (int d = steps; d >= 0; d--)
        {
            int[] previous = trace[d];
            int k = i - j;
            int previousK = k == -d || (k != d && previous[k - 1 + d + 1] < previous[k + 1 + d + 1]) ? k + 1 : k - 1;
            int previousI = d == 0 ? 0 : previous[previousK + d + 1];
            int previousJ = d == 0 ? 0 : previousI - previousK;
            while (i > previousI && j > previousJ)
            {
                i--;
                j--;
                edits.Add(new Edit(' ', i, j));
            }

            if (d > 0)
            {
                edits.Add(i == previousI ? new Edit('+', i, previousJ) : new Edit('-', previousI, j));
            }

            (i, j) = (previousI, previousJ);
        }

        edits.Reverse();
        return edits;
    }
}
