// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;

namespace SuperPmi.Driver;

/// <summary>
/// <c>difflib.unified_diff</c>, including <c>SequenceMatcher</c>'s matching (with its "autojunk" heuristic), so that
/// patches have the same hunks as Python's.
/// </summary>
internal static class UnifiedDiff
{
    private readonly record struct Opcode(char Tag, int I1, int I2, int J1, int J2);

    /// <summary>The diff lines; each line (and the headers) ends with <paramref name="lineTerm"/> where difflib adds it.</summary>
    public static IEnumerable<string> Generate(IReadOnlyList<string> a, IReadOnlyList<string> b, string fromFile, string toFile, int n = 3, string lineTerm = "\n")
    {
        bool started = false;
        foreach (List<Opcode> group in GroupedOpcodes(a, b, n))
        {
            if (!started)
            {
                started = true;
                yield return $"--- {fromFile}{lineTerm}";
                yield return $"+++ {toFile}{lineTerm}";
            }

            yield return $"@@ -{FormatRange(group[0].I1, group[^1].I2)} +{FormatRange(group[0].J1, group[^1].J2)} @@{lineTerm}";
            foreach (Opcode code in group)
            {
                if (code.Tag == 'e')
                {
                    for (int i = code.I1; i < code.I2; i++)
                    {
                        yield return " " + a[i];
                    }

                    continue;
                }

                if (code.Tag is 'r' or 'd')
                {
                    for (int i = code.I1; i < code.I2; i++)
                    {
                        yield return "-" + a[i];
                    }
                }

                if (code.Tag is 'r' or 'i')
                {
                    for (int j = code.J1; j < code.J2; j++)
                    {
                        yield return "+" + b[j];
                    }
                }
            }
        }
    }

    private static string FormatRange(int start, int stop)
    {
        int beginning = start + 1;
        int length = stop - start;
        if (length == 1)
        {
            return beginning.ToString();
        }

        if (length == 0)
        {
            beginning--;
        }

        return $"{beginning},{length}";
    }

    private static IEnumerable<List<Opcode>> GroupedOpcodes(IReadOnlyList<string> a, IReadOnlyList<string> b, int n)
    {
        List<Opcode> codes = Opcodes(a, b);
        if (codes.Count == 0)
        {
            codes.Add(new Opcode('e', 0, 1, 0, 1));
        }

        if (codes[0].Tag == 'e')
        {
            Opcode c = codes[0];
            codes[0] = c with { I1 = Math.Max(c.I1, c.I2 - n), J1 = Math.Max(c.J1, c.J2 - n) };
        }

        if (codes[^1].Tag == 'e')
        {
            Opcode c = codes[^1];
            codes[^1] = c with { I2 = Math.Min(c.I2, c.I1 + n), J2 = Math.Min(c.J2, c.J1 + n) };
        }

        List<Opcode> group = [];
        foreach (Opcode code in codes)
        {
            (int i1, int j1) = (code.I1, code.J1);
            if (code.Tag == 'e' && code.I2 - i1 > 2 * n)
            {
                group.Add(code with { I2 = Math.Min(code.I2, i1 + n), J2 = Math.Min(code.J2, j1 + n) });
                yield return group;
                group = [];
                (i1, j1) = (Math.Max(i1, code.I2 - n), Math.Max(j1, code.J2 - n));
            }

            group.Add(code with { I1 = i1, J1 = j1 });
        }

        if (group.Count != 0 && !(group.Count == 1 && group[0].Tag == 'e'))
        {
            yield return group;
        }
    }

    private static List<Opcode> Opcodes(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        List<Opcode> answer = [];
        int i = 0, j = 0;
        foreach ((int ai, int bj, int size) in MatchingBlocks(a, b))
        {
            char tag = i < ai && j < bj ? 'r' : i < ai ? 'd' : j < bj ? 'i' : '\0';
            if (tag != '\0')
            {
                answer.Add(new Opcode(tag, i, ai, j, bj));
            }

            (i, j) = (ai + size, bj + size);
            if (size != 0)
            {
                answer.Add(new Opcode('e', ai, i, bj, j));
            }
        }

        return answer;
    }

    private static List<(int I, int J, int Size)> MatchingBlocks(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        // b2j without the "popular" elements: with 200+ lines, those occurring more than 1% + 1 times.
        Dictionary<string, List<int>> b2j = new(StringComparer.Ordinal);
        for (int j = 0; j < b.Count; j++)
        {
            if (!b2j.TryGetValue(b[j], out List<int>? indices))
            {
                b2j[b[j]] = indices = [];
            }

            indices.Add(j);
        }

        if (b.Count >= 200)
        {
            int ntest = b.Count / 100 + 1;
            foreach (string popular in b2j.Where(pair => pair.Value.Count > ntest).Select(pair => pair.Key).ToList())
            {
                b2j.Remove(popular);
            }
        }

        List<(int I, int J, int Size)> blocks = [];
        Stack<(int ALo, int AHi, int BLo, int BHi)> queue = new([(0, a.Count, 0, b.Count)]);
        while (queue.Count != 0)
        {
            (int alo, int ahi, int blo, int bhi) = queue.Pop();
            (int i, int j, int k) = LongestMatch(a, b, b2j, alo, ahi, blo, bhi);
            if (k != 0)
            {
                blocks.Add((i, j, k));
                if (alo < i && blo < j)
                {
                    queue.Push((alo, i, blo, j));
                }

                if (i + k < ahi && j + k < bhi)
                {
                    queue.Push((i + k, ahi, j + k, bhi));
                }
            }
        }

        blocks.Sort();

        List<(int I, int J, int Size)> nonAdjacent = [];
        (int i1, int j1, int k1) = (0, 0, 0);
        foreach ((int i2, int j2, int k2) in blocks)
        {
            if (i1 + k1 == i2 && j1 + k1 == j2)
            {
                k1 += k2;
            }
            else
            {
                if (k1 != 0)
                {
                    nonAdjacent.Add((i1, j1, k1));
                }

                (i1, j1, k1) = (i2, j2, k2);
            }
        }

        if (k1 != 0)
        {
            nonAdjacent.Add((i1, j1, k1));
        }

        nonAdjacent.Add((a.Count, b.Count, 0));
        return nonAdjacent;
    }

    private static (int I, int J, int Size) LongestMatch(IReadOnlyList<string> a, IReadOnlyList<string> b, Dictionary<string, List<int>> b2j, int alo, int ahi, int blo, int bhi)
    {
        (int besti, int bestj, int bestsize) = (alo, blo, 0);
        Dictionary<int, int> j2len = [];
        for (int i = alo; i < ahi; i++)
        {
            Dictionary<int, int> newj2len = [];
            if (b2j.TryGetValue(a[i], out List<int>? indices))
            {
                foreach (int j in indices)
                {
                    if (j < blo)
                    {
                        continue;
                    }

                    if (j >= bhi)
                    {
                        break;
                    }

                    int k = newj2len[j] = j2len.GetValueOrDefault(j - 1) + 1;
                    if (k > bestsize)
                    {
                        (besti, bestj, bestsize) = (i - k + 1, j - k + 1, k);
                    }
                }
            }

            j2len = newj2len;
        }

        // No element is junk, so the match extends over equal (including popular) elements on both sides.
        while (besti > alo && bestj > blo && a[besti - 1] == b[bestj - 1])
        {
            (besti, bestj, bestsize) = (besti - 1, bestj - 1, bestsize + 1);
        }

        while (besti + bestsize < ahi && bestj + bestsize < bhi && a[besti + bestsize] == b[bestj + bestsize])
        {
            bestsize++;
        }

        return (besti, bestj, bestsize);
    }
}
