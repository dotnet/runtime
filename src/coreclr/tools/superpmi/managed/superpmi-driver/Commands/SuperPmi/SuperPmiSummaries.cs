// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace SuperPmi.Driver;

/// <summary>The markdown summaries of asm diffs, throughput diffs and metric diffs, and the summarize command.</summary>
internal static class SuperPmiSummaries
{
    public static string HtmlColor(string color, string text) => $"<span style=\"color:{color}\">{text}</span>";

    private static string HtmlEscape(string text) => text
        .Replace("&", "&amp;", StringComparison.Ordinal)
        .Replace("<", "&lt;", StringComparison.Ordinal)
        .Replace(">", "&gt;", StringComparison.Ordinal)
        .Replace("\"", "&quot;", StringComparison.Ordinal)
        .Replace("'", "&#x27;", StringComparison.Ordinal);

    public static (int Improvements, int Regressions, int Same, long ByteImprovements, long ByteRegressions) CalculateSizeImprovementsRegressions(List<(long Base, long Diff)> sizes) => (
        sizes.Count(size => size.Diff < size.Base),
        sizes.Count(size => size.Diff > size.Base),
        sizes.Count(size => size.Diff == size.Base),
        sizes.Sum(size => Math.Max(0, size.Base - size.Diff)),
        sizes.Sum(size => Math.Max(0, size.Diff - size.Base)));

    public static List<(long Base, long Diff)> Sizes(IEnumerable<DetailsRow> diffs) =>
        [.. diffs.Select(row => (row.Long("Base ActualCodeBytes"), row.Long("Diff ActualCodeBytes")))];

    public static List<(double Base, double Diff)> PerfScores(IEnumerable<DetailsRow> diffs) =>
        [.. diffs.Select(row => (row.Double("Base PerfScore"), row.Double("Diff PerfScore")))];

    /// <summary>The PerfScore improvement/regression/same counts, and the geomean relative improvement and regression.</summary>
    public static (int Improvements, int Regressions, int Same, double PsImprovements, double PsRegressions) CalculatePerfScoreImprovementsRegressions(List<(double Base, double Diff)> perfScores)
    {
        int improvements = 0, regressions = 0, same = 0;
        double sumLogImprovements = 0, sumLogRegressions = 0;
        foreach ((double baseScore, double diffScore) in perfScores)
        {
            double basePs = Math.Max(baseScore, 1.0);
            double diffPs = Math.Max(diffScore, 1.0);
            double logRelativePerfScore = Math.Log(diffPs / basePs);
            if (Math.Abs(diffPs - basePs) < 0.01)
            {
                same++;
            }
            else if (diffPs < basePs)
            {
                improvements++;
                sumLogImprovements += logRelativePerfScore;
            }
            else if (basePs < diffPs)
            {
                regressions++;
                sumLogRegressions += logRelativePerfScore;
            }
        }

        return (
            improvements,
            regressions,
            same,
            improvements > 0 ? Math.Exp(sumLogImprovements / improvements) - 1 : 0.0,
            regressions > 0 ? Math.Exp(sumLogRegressions / regressions) - 1 : 0.0);
    }

    public static string FormatDelta(long baseValue, long diffValue)
    {
        string text = (diffValue >= baseValue ? "+" : "") + NumberFormat.Int(diffValue - baseValue);
        return diffValue != baseValue ? HtmlColor(diffValue > baseValue ? "red" : "green", text) : text;
    }

    public static double ComputePct(double baseValue, double diffValue) => baseValue > 0 ? (diffValue - baseValue) / baseValue * 100 : 0.0;

    public static string FormatPct(double pct, int decimals = 2)
    {
        string text = (pct > 0 ? "+" : "") + NumberFormat.Fixed(pct, decimals) + "%";
        return pct != 0 ? HtmlColor(pct > 0 ? "red" : "green", text) : text;
    }

    public static string ComputeAndFormatPct(double baseValue, double diffValue) => FormatPct(ComputePct(baseValue, diffValue));

    private static void WriteJitOptions(TextWriter w, List<string> baseOptions, List<string> diffOptions)
    {
        if (baseOptions.Count > 0)
        {
            w.Write($"Base JIT options: {string.Join(";", baseOptions)}\n\n");
        }

        if (diffOptions.Count > 0)
        {
            w.Write($"Diff JIT options: {string.Join(";", diffOptions)}\n\n");
        }
    }

    /// <summary>A collapsible &lt;details&gt; section.</summary>
    private static void Details(TextWriter w, string summary, Action body)
    {
        w.Write("\n<details>\n");
        w.Write($"<summary>{summary}</summary>\n");
        w.Write("<div style=\"margin-left:1em\">\n\n");
        body();
        w.Write("\n\n</div></details>\n");
    }

    public static void WriteAsmDiffsMarkdownSummary(TextWriter w, List<string> baseJitOptions, List<string> diffJitOptions, List<AsmDiffsCollection> asmDiffs)
    {
        long SumBase(string row, string column) => asmDiffs.Sum(c => c.Base[row][column].AsLong);
        long SumDiff(string row, string column) => asmDiffs.Sum(c => c.Diff[row][column].AsLong);

        long diffedContexts = SumDiff("Overall", "Diffed contexts");
        long diffedMinOptsContexts = SumDiff("MinOpts", "Diffed contexts");
        long diffedOptsContexts = SumDiff("FullOpts", "Diffed contexts");
        long missingBaseContexts = SumBase("Overall", "Missing compiles");
        long missingDiffContexts = SumDiff("Overall", "Missing compiles");
        long totalContexts = missingBaseContexts + SumBase("Overall", "Successful compiles") + SumBase("Overall", "Failing compiles");

        string Missed(long missing) => $"{NumberFormat.Int(missing)} ({NumberFormat.Fixed((double)missing / totalContexts * 100, 2)}%)";

        void WriteTopContextSection()
        {
            const string NumContextsColor = "#1460aa";
            w.Write($"Diffs are based on {HtmlColor(NumContextsColor, NumberFormat.Int(diffedContexts))} contexts ({HtmlColor(NumContextsColor, NumberFormat.Int(diffedMinOptsContexts))} MinOpts, {HtmlColor(NumContextsColor, NumberFormat.Int(diffedOptsContexts))} FullOpts).\n\n");

            if (missingBaseContexts > 0 || missingDiffContexts > 0)
            {
                const string MissedColor = "#d35400";
                if (missingBaseContexts == missingDiffContexts)
                {
                    w.Write($"{HtmlColor(MissedColor, "MISSED")} contexts: {HtmlColor(MissedColor, Missed(missingBaseContexts))}\n\n");
                }
                else
                {
                    string baseColor = missingBaseContexts > 0 ? MissedColor : "green";
                    string diffColor = missingDiffContexts > 0 ? MissedColor : "green";
                    w.Write($"{HtmlColor(MissedColor, "MISSED")} contexts: base: {HtmlColor(baseColor, Missed(missingBaseContexts))}, diff: {HtmlColor(diffColor, Missed(missingDiffContexts))}\n\n");
                }
            }

            WriteJitOptions(w, baseJitOptions, diffJitOptions);
        }

        static bool HasDiffs(MetricSet row) => row["Contexts with diffs"].AsLong > 0;

        bool anyDiffs = asmDiffs.Any(c => HasDiffs(c.Diff["Overall"]));
        if (anyDiffs)
        {
            void WritePivotSection(string row)
            {
                if (!asmDiffs.Any(c => HasDiffs(c.Diff[row])))
                {
                    return;
                }

                long sumBase = asmDiffs.Sum(c => c.Base[row]["Diffed code bytes"].AsLong);
                long sumDiff = asmDiffs.Sum(c => c.Diff[row]["Diffed code bytes"].AsLong);
                Details(w, $"{row} ({FormatDelta(sumBase, sumDiff)} bytes)", () =>
                {
                    w.Write("|Collection|Base size (bytes)|Diff size (bytes)|PerfScore in Diffs\n");
                    w.Write("|---|--:|--:|--:|\n");
                    foreach (AsmDiffsCollection c in asmDiffs)
                    {
                        if (!HasDiffs(c.Diff[row]))
                        {
                            continue;
                        }

                        long baseBytes = c.Base[row]["Diffed code bytes"].AsLong;
                        long diffBytes = c.Diff[row]["Diffed code bytes"].AsLong;
                        w.Write($"|{c.MchFile}|{NumberFormat.Int(baseBytes)}|{FormatDelta(baseBytes, diffBytes)}|{FormatPct(c.Diff[row]["Relative PerfScore Geomean (Diffs)"].Value * 100 - 100)}|\n");
                    }
                });
            }

            WriteTopContextSection();
            WritePivotSection("Overall");
            WritePivotSection("MinOpts");
            WritePivotSection("FullOpts");

            WriteExampleDiffs(w, asmDiffs);
        }
        else
        {
            WriteTopContextSection();
            w.Write("No diffs found.\n");
        }

        Details(w, "Details", () =>
        {
            if (anyDiffs)
            {
                w.Write("#### Size improvements/regressions per collection\n\n");
                w.Write("|Collection|Contexts with diffs|Improvements|Regressions|Same size|Improvements (bytes)|Regressions (bytes)|\n");
                w.Write("|---|--:|--:|--:|--:|--:|--:|\n");

                void WriteSizeRow(string name, List<DetailsRow> diffs)
                {
                    (int improvements, int regressions, int same, long byteImprovements, long byteRegressions) = CalculateSizeImprovementsRegressions(Sizes(diffs));
                    w.Write($"|{name}|{NumberFormat.Int(diffs.Count)}|{HtmlColor("green", NumberFormat.Int(improvements))}|{HtmlColor("red", NumberFormat.Int(regressions))}|{HtmlColor("blue", NumberFormat.Int(same))}|{HtmlColor("green", "-" + NumberFormat.Int(byteImprovements))}|{HtmlColor("red", "+" + NumberFormat.Int(byteRegressions))}|\n");
                }

                foreach (AsmDiffsCollection c in asmDiffs)
                {
                    WriteSizeRow(c.MchFile, c.Diffs);
                }

                if (asmDiffs.Count > 1)
                {
                    WriteSizeRow("", [.. asmDiffs.SelectMany(c => c.Diffs)]);
                }

                w.Write("\n---\n\n");
                w.Write("#### PerfScore improvements/regressions per collection\n\n");
                w.Write("|Collection|Contexts with diffs|Improvements|Regressions|Same PerfScore|Improvements (PerfScore)|Regressions (PerfScore)|PerfScore Overall in FullOpts|\n");
                w.Write("|---|--:|--:|--:|--:|--:|--:|--:|\n");

                foreach (AsmDiffsCollection c in asmDiffs)
                {
                    (int improvements, int regressions, int same, double psImprovements, double psRegressions) = CalculatePerfScoreImprovementsRegressions(PerfScores(c.Diffs));
                    double perfScoreGeomean = c.Diff["FullOpts"]["Relative PerfScore Geomean"].Value - 1;
                    w.Write($"|{c.MchFile}|{NumberFormat.Int(c.Diffs.Count)}|{HtmlColor("green", NumberFormat.Int(improvements))}|{HtmlColor("red", NumberFormat.Int(regressions))}|{HtmlColor("blue", NumberFormat.Int(same))}|{FormatPct(psImprovements * 100)}|{FormatPct(psRegressions * 100)}|{FormatPct(perfScoreGeomean * 100, 4)}|\n");
                }

                w.Write("\n---\n\n");
            }

            w.Write("#### Context information\n\n");
            w.Write("|Collection|Diffed contexts|MinOpts|FullOpts|Missed, base|Missed, diff|\n");
            w.Write("|---|--:|--:|--:|--:|--:|\n");

            List<(string Name, long[] Values)> rows = [.. asmDiffs.Select(c => (c.MchFile, new[]
            {
                c.Diff["Overall"]["Diffed contexts"].AsLong,
                c.Diff["MinOpts"]["Diffed contexts"].AsLong,
                c.Diff["FullOpts"]["Diffed contexts"].AsLong,
                c.Base["Overall"]["Missing compiles"].AsLong,
                c.Diff["Overall"]["Missing compiles"].AsLong,
                c.Base["Overall"]["Successful compiles"].AsLong + c.Base["Overall"]["Failing compiles"].AsLong + c.Base["Overall"]["Missing compiles"].AsLong,
            }))];

            void WriteContextRow(string name, long[] v)
            {
                string Pct(long missed) => v[5] != 0 ? NumberFormat.Fixed((double)missed / v[5] * 100, 2) : "N/A";
                w.Write($"|{name}|{NumberFormat.Int(v[0])}|{NumberFormat.Int(v[1])}|{NumberFormat.Int(v[2])}|{NumberFormat.Int(v[3])} ({Pct(v[3])}%)|{NumberFormat.Int(v[4])} ({Pct(v[4])}%)|\n");
            }

            foreach ((string name, long[] values) in rows)
            {
                WriteContextRow(name, values);
            }

            if (rows.Count > 1)
            {
                WriteContextRow("", [.. Enumerable.Range(0, 6).Select(i => rows.Sum(r => r.Values[i]))]);
            }

            w.Write("\n\n");

            if (asmDiffs.Any(c => c.Diffs.Count > 0))
            {
                w.Write("---\n\n");
                w.Write("#### jit-analyze output\n");
                foreach (AsmDiffsCollection c in asmDiffs)
                {
                    if (c.Diffs.Count == 0 || c.JitAnalyzeSummary is null)
                    {
                        continue;
                    }

                    Details(w, c.MchFile, () => w.Write(c.JitAnalyzeSummary));
                }
            }
        });
    }

    private static void WriteExampleDiffs(TextWriter w, List<AsmDiffsCollection> asmDiffs)
    {
        Details(w, "Example diffs", () =>
        {
            foreach (AsmDiffsCollection c in asmDiffs)
            {
                if (c.Examples.Count == 0)
                {
                    continue;
                }

                Details(w, c.MchFile, () =>
                {
                    foreach (AsmDiffExample example in c.Examples)
                    {
                        long baseSize = example.Diff.Long("Base ActualCodeBytes");
                        long diffSize = example.Diff.Long("Diff ActualCodeBytes");
                        Details(w, $"{FormatDelta(baseSize, diffSize)} ({ComputeAndFormatPct(baseSize, diffSize)}) : {HtmlEscape(example.FuncName)}", () => w.Write(example.DiffText));
                    }
                });
            }
        });
    }

    public static void WriteTpDiffMarkdownSummary(TextWriter w, (string Version, bool WithNativePgo)? baseBuildString, (string Version, bool WithNativePgo)? diffBuildString, List<string> baseJitOptions, List<string> diffJitOptions, List<TpDiffCollection> tpDiffs)
    {
        string warning = HtmlColor("red", "Warning:");

        void WriteTopContextSection()
        {
            if (baseBuildString is null)
            {
                w.Write($"{warning} Could not decode base JIT build string");
            }

            if (diffBuildString is null)
            {
                w.Write($"{warning} Could not decode diff JIT build string");
            }

            if (baseBuildString is { } baseBuild && diffBuildString is { } diffBuild)
            {
                if (baseBuild.Version != diffBuild.Version)
                {
                    w.Write($"{warning} Different compilers used for base and diff JITs. Results may be misleading.\n");
                    w.Write($"Base JIT's compiler: {baseBuild.Version}\n");
                    w.Write($"Diff JIT's compiler: {diffBuild.Version}\n");
                }

                if (baseBuild.WithNativePgo)
                {
                    w.Write($"{warning} Base JIT was compiled with native PGO. Results may be misleading. Specify -p:NoPgoOptimize=true when building.");
                }

                if (diffBuild.WithNativePgo)
                {
                    w.Write($"{warning} Diff JIT was compiled with native PGO. Results may be misleading. Specify -p:NoPgoOptimize=true when building.");
                }
            }

            WriteJitOptions(w, baseJitOptions, diffJitOptions);
        }

        static long Instructions(DiffMetrics metrics, string row) => metrics[row]["Diff executed instructions"].AsLong;

        static bool IsSignificant(string row, DiffMetrics baseMetrics, DiffMetrics diffMetrics)
        {
            long baseValue = Instructions(baseMetrics, row);
            long diffValue = Instructions(diffMetrics, row);
            return baseValue == 0 ? diffValue != 0 : Math.Round((double)(diffValue - baseValue) / baseValue * 100, 2) != 0;
        }

        // An overview with just the significantly impacted collections, then the details of all of them.
        string[] rows = ["Overall", "MinOpts", "FullOpts"];
        if (rows.Any(row => tpDiffs.Any(c => IsSignificant(row, c.Base, c.Diff))))
        {
            void WritePivotSection(string row)
            {
                if (!tpDiffs.Any(c => IsSignificant(row, c.Base, c.Diff)))
                {
                    return;
                }

                List<double> pcts = [.. tpDiffs.Select(c => ComputePct(Instructions(c.Base, row), Instructions(c.Diff, row)))];
                string minPct = FormatPct(pcts.Min());
                string maxPct = FormatPct(pcts.Max());
                string tpSummary = minPct == maxPct ? $"{row} ({minPct})" : $"{row} ({minPct} to {maxPct})";

                Details(w, tpSummary, () =>
                {
                    w.Write("|Collection|PDIFF|\n");
                    w.Write("|---|--:|\n");
                    foreach (TpDiffCollection c in tpDiffs)
                    {
                        if (IsSignificant(row, c.Base, c.Diff))
                        {
                            w.Write($"|{c.MchFile}|{ComputeAndFormatPct(Instructions(c.Base, row), Instructions(c.Diff, row))}|\n");
                        }
                    }
                });
            }

            WriteTopContextSection();
            WritePivotSection("Overall");
            WritePivotSection("MinOpts");
            WritePivotSection("FullOpts");
            WriteTpDiffContextExamples(w, tpDiffs);
        }
        else
        {
            WriteTopContextSection();
            w.Write("No significant throughput differences found\n");
        }

        Details(w, "Details", () =>
        {
            foreach ((string display, string row) in new[] { ("All", "Overall"), ("MinOpts", "MinOpts"), ("FullOpts", "FullOpts") })
            {
                w.Write($"{display} contexts:\n\n");
                w.Write("|Collection|Base # instructions|Diff # instructions|PDIFF|\n");
                w.Write("|---|--:|--:|--:|\n");
                foreach (TpDiffCollection c in tpDiffs)
                {
                    long baseInstructions = Instructions(c.Base, row);
                    long diffInstructions = Instructions(c.Diff, row);
                    w.Write($"|{c.MchFile}|{NumberFormat.Int(baseInstructions)}|{NumberFormat.Int(diffInstructions)}|{ComputeAndFormatPct(baseInstructions, diffInstructions)}|\n");
                }

                w.Write("\n");
            }
        });
    }

    private sealed record TpContext(string Collection, string Context, bool MinOpts, long BaseInstructions, long DiffInstructions, double Pct);

    /// <summary>The top per-context throughput regressions and improvements, FullOpts then MinOpts.</summary>
    private static void WriteTpDiffContextExamples(TextWriter w, List<TpDiffCollection> tpDiffs)
    {
        List<TpContext> flat = [.. tpDiffs.SelectMany(c => c.TpPerContext.Select(row =>
        {
            long baseInstructions = row.Long("Base instructions");
            long diffInstructions = row.Long("Diff instructions");
            return new TpContext(c.MchFile, row["Context"], row["MinOpts"] == "True", baseInstructions, diffInstructions, (double)(diffInstructions - baseInstructions) / baseInstructions * 100);
        }))];

        // Tiny absolute deltas can be big percentages, but they are noise.
        const long MinAbsDelta = 50;
        List<TpContext> significant = [.. flat.Where(r => Math.Abs(r.DiffInstructions - r.BaseInstructions) >= MinAbsDelta)];
        if (significant.Count == 0)
        {
            return;
        }

        void WriteExamples(string title, List<TpContext> rows)
        {
            if (rows.Count == 0)
            {
                return;
            }

            Details(w, title, () =>
            {
                w.Write("|Collection|Context|Base|Diff|PDIFF|\n");
                w.Write("|---|--:|--:|--:|--:|\n");
                foreach (TpContext r in rows)
                {
                    w.Write($"|{r.Collection}|{r.Context}|{NumberFormat.Int(r.BaseInstructions)}|{NumberFormat.Int(r.DiffInstructions)}|{ComputeAndFormatPct(r.BaseInstructions, r.DiffInstructions)}|\n");
                }
            });
        }

        const int TopN = 20;
        void SplitAndEmit(string label, List<TpContext> rows)
        {
            WriteExamples($"Top method regressions ({label}, by PDIFF %)", [.. rows.Where(r => r.Pct > 0).OrderByDescending(r => r.Pct).Take(TopN)]);
            WriteExamples($"Top method improvements ({label}, by PDIFF %)", [.. rows.Where(r => r.Pct < 0).OrderBy(r => r.Pct).Take(TopN)]);
        }

        List<TpContext> fullOpts = [.. significant.Where(r => !r.MinOpts)];
        List<TpContext> minOpts = [.. significant.Where(r => r.MinOpts)];
        if (fullOpts.Count > 0)
        {
            SplitAndEmit("FullOpts", fullOpts);
        }

        if (minOpts.Count > 0)
        {
            SplitAndEmit("MinOpts", minOpts);
        }
    }

    public static void WriteMetricDiffMarkdownSummary(TextWriter w, List<string> baseJitOptions, List<string> diffJitOptions, List<MetricDiffCollection> metricDiffs)
    {
        WriteJitOptions(w, baseJitOptions, diffJitOptions);

        List<string> allMetrics = [.. metricDiffs.SelectMany(c => c.Metrics).Distinct()];

        bool anySignificant = false;
        HashSet<string> metricsWithDiffs = [];
        foreach (string metric in allMetrics)
        {
            List<(string MchFile, Num Base, Num Diff)> significantDiffs = [.. metricDiffs
                .Where(c => c.Base.ContainsKey(metric) && Math.Abs(ComputePct(c.Base[metric].Value, c.Diff[metric].Value)) >= 0.001)
                .Select(c => (c.MchFile, c.Base[metric], c.Diff[metric]))];
            if (significantDiffs.Count == 0)
            {
                continue;
            }

            anySignificant = true;
            metricsWithDiffs.Add(metric);
            List<double> pcts = [.. significantDiffs.Where(d => d.Base.Value != 0).Select(d => ComputePct(d.Base.Value, d.Diff.Value))];
            string header;
            if (significantDiffs.All(d => d.Base.Value == 0))
            {
                header = significantDiffs.All(d => d.Diff.Value > 0) ? $"{metric} (+\u221e)"
                    : significantDiffs.All(d => d.Diff.Value < 0) ? $"{metric} (-\u221e)"
                    : $"{metric} (\u00b1\u221e)";
            }
            else if (pcts.Count > 0)
            {
                string minPct = FormatPct(pcts.Min());
                string maxPct = FormatPct(pcts.Max());
                header = minPct == maxPct ? $"{metric} ({minPct})" : $"{metric} ({minPct} to {maxPct})";
            }
            else
            {
                header = metric;
            }

            Details(w, header, () =>
            {
                w.Write("|Collection|Base|Diff|PDIFF|\n");
                w.Write("|---|--:|--:|--:|\n");
                foreach ((string mchFile, Num baseValue, Num diffValue) in significantDiffs)
                {
                    w.Write($"|{mchFile}|{NumberFormat.Metric(baseValue)}|{NumberFormat.Metric(diffValue)}|{ComputeAndFormatPct(baseValue.Value, diffValue.Value)}|\n");
                }
            });
        }

        if (!anySignificant)
        {
            w.Write("No significant metric differences found\n");
        }

        List<(string Metric, List<(string MchFile, Num Base, Num Diff)> Rows)> noDiffRowsByMetric = [];
        foreach (string metric in allMetrics.Where(metric => !metricsWithDiffs.Contains(metric)))
        {
            List<(string, Num, Num)> rows = [.. metricDiffs
                .Select(c => (c.MchFile, c.Base.GetValueOrDefault(metric, Num.Zero), c.Diff.GetValueOrDefault(metric, Num.Zero)))
                .Where(r => r.Item2.Value != 0 || r.Item3.Value != 0)];
            if (rows.Count > 0)
            {
                noDiffRowsByMetric.Add((metric, rows));
            }
        }

        if (noDiffRowsByMetric.Count > 0)
        {
            w.Write("\n");
            Details(w, "Metrics with no diffs", () =>
            {
                foreach ((string metric, List<(string MchFile, Num Base, Num Diff)> rows) in noDiffRowsByMetric)
                {
                    Details(w, metric, () =>
                    {
                        w.Write("|Collection|Base|Diff|PDIFF|\n");
                        w.Write("|---|--:|--:|--:|\n");
                        foreach ((string mchFile, Num baseValue, Num diffValue) in rows)
                        {
                            w.Write($"|{mchFile}|{NumberFormat.Metric(baseValue)}|{NumberFormat.Metric(diffValue)}|{ComputeAndFormatPct(baseValue.Value, diffValue.Value)}|\n");
                        }
                    });
                }
            });
        }
    }

    /// <summary>Summarizes several --summary_as_json files (asmdiffs, tpdiff or metricdiff) into one markdown file, sorted by collection.</summary>
    public static void SummarizeJsonSummaries(SuperPmiSettings s)
    {
        Log.Info($"Summarizing {s.SummaryType} files:");
        foreach (string file in s.Summaries)
        {
            Log.Info($"  {file}");
        }

        Dictionary<string, string> summaryTypeToPrefix = new()
        {
            ["asmdiffs"] = "diff",
            ["metricdiff"] = "metricdiff",
            ["tpdiff"] = "tpdiff",
        };

        if (!summaryTypeToPrefix.TryGetValue(s.SummaryType, out string? fileNamePrefix))
        {
            Log.Error($"Invalid summary_type '{s.SummaryType}'. Valid values are: {string.Join(", ", summaryTypeToPrefix.Keys.Order(StringComparer.Ordinal))}");
            throw new SpmiException($"Invalid summary_type: {s.SummaryType}");
        }

        string overallMdSummaryFile;
        if (!string.IsNullOrEmpty(s.OutputLongSummaryPath))
        {
            overallMdSummaryFile = s.OutputLongSummaryPath;
        }
        else
        {
            overallMdSummaryFile = FileUtil.CreateUniqueFileName(s.SpmiLocation, fileNamePrefix + "_summary", "md");
            if (File.Exists(overallMdSummaryFile))
            {
                File.Delete(overallMdSummaryFile);
            }
        }

        List<string> baseJitOptions = [];
        List<string> diffJitOptions = [];
        if (s.SummaryType == "asmdiffs")
        {
            List<AsmDiffsCollection> asmDiffs = [];
            foreach (string jsonFile in s.Summaries)
            {
                using JsonDocument document = SummaryJson.Read(jsonFile);
                JsonElement root = document.RootElement;
                baseJitOptions = SummaryJson.ReadStrings(root[0]);
                diffJitOptions = SummaryJson.ReadStrings(root[1]);
                asmDiffs.AddRange(root[2].EnumerateArray().Select(SummaryJson.ReadAsmDiffsCollection));
            }

            asmDiffs = [.. asmDiffs.OrderBy(c => c.MchFile, StringComparer.Ordinal)];
            using (StreamWriter w = SummaryJson.CreateMarkdownWriter(overallMdSummaryFile))
            {
                WriteAsmDiffsMarkdownSummary(w, baseJitOptions, diffJitOptions, asmDiffs);
            }
        }
        else if (s.SummaryType == "metricdiff")
        {
            List<MetricDiffCollection> metricDiffs = [];
            foreach (string jsonFile in s.Summaries)
            {
                using JsonDocument document = SummaryJson.Read(jsonFile);
                JsonElement root = document.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    continue;
                }

                baseJitOptions = SummaryJson.ReadStrings(root[0]);
                diffJitOptions = SummaryJson.ReadStrings(root[1]);
                metricDiffs.AddRange(root[2].EnumerateArray().Select(SummaryJson.ReadMetricDiffCollection));
            }

            metricDiffs = [.. metricDiffs.OrderBy(c => c.MchFile, StringComparer.Ordinal)];
            using (StreamWriter w = SummaryJson.CreateMarkdownWriter(overallMdSummaryFile))
            {
                WriteMetricDiffMarkdownSummary(w, baseJitOptions, diffJitOptions, metricDiffs);
            }
        }
        else
        {
            (string, bool)? baseBuildString = null;
            (string, bool)? diffBuildString = null;
            List<TpDiffCollection> tpDiffs = [];
            foreach (string jsonFile in s.Summaries)
            {
                using JsonDocument document = SummaryJson.Read(jsonFile);
                JsonElement root = document.RootElement;
                baseBuildString = SummaryJson.ReadBuildString(root[0]);
                diffBuildString = SummaryJson.ReadBuildString(root[1]);
                baseJitOptions = SummaryJson.ReadStrings(root[2]);
                diffJitOptions = SummaryJson.ReadStrings(root[3]);
                tpDiffs.AddRange(root[4].EnumerateArray().Select(SummaryJson.ReadTpDiffCollection));
            }

            tpDiffs = [.. tpDiffs.OrderBy(c => c.MchFile, StringComparer.Ordinal)];
            using (StreamWriter w = SummaryJson.CreateMarkdownWriter(overallMdSummaryFile))
            {
                WriteTpDiffMarkdownSummary(w, baseBuildString, diffBuildString, baseJitOptions, diffJitOptions, tpDiffs);
            }
        }

        Log.Info($"  Summary Markdown file: {overallMdSummaryFile}");
    }
}
