// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace SuperPmi.Driver;

/// <summary>A row of a superpmi details CSV (or the subset of its columns kept for a summary).</summary>
internal sealed class DetailsRow : Dictionary<string, string>
{
    public DetailsRow()
    {
    }

    public DetailsRow(Dictionary<string, string> row, IEnumerable<string> columns)
    {
        foreach (string column in columns)
        {
            this[column] = row[column];
        }
    }

    public long Long(string column) => long.Parse(this[column], CultureInfo.InvariantCulture);

    public double Double(string column) => double.Parse(this[column], CultureInfo.InvariantCulture);
}

/// <summary>An example diff in an asm diffs summary: "N.dasm - method name", its details row, and the markdown diff text.</summary>
internal sealed record AsmDiffExample(string FuncName, DetailsRow Diff, string DiffText);

/// <summary>The asm diffs summary of one collection.</summary>
internal sealed record AsmDiffsCollection(string MchFile, DiffMetrics Base, DiffMetrics Diff, List<DetailsRow> Diffs, string? JitAnalyzeSummary, List<AsmDiffExample> Examples);

/// <summary>The throughput diff summary of one collection, with the contexts whose instruction counts differ.</summary>
internal sealed record TpDiffCollection(string MchFile, DiffMetrics Base, DiffMetrics Diff, List<DetailsRow> TpPerContext);

/// <summary>The metric diff summary of one collection: the metric names, and the base and diff totals (plus compile counts).</summary>
internal sealed record MetricDiffCollection(string MchFile, List<string> Metrics, MetricSet Base, MetricSet Diff);

internal static class DiffAggregation
{
    private static readonly string[] s_diffsColumns = ["Context", "Method full name", "Context size", "Base ActualCodeBytes", "Diff ActualCodeBytes", "Base PerfScore", "Diff PerfScore"];
    private static readonly string[] s_tpDiffsColumns = ["Context", "MinOpts", "Base instructions", "Diff instructions"];

    private static MetricSet NewDiffMetricSet() => new()
    {
        ["Successful compiles"] = Num.Zero,
        ["Missing compiles"] = Num.Zero,
        ["Failing compiles"] = Num.Zero,
        ["Contexts with diffs"] = Num.Zero,
        ["Diffed code bytes"] = Num.Zero,
        ["Diffed PerfScore"] = Num.Float(0),
        ["Relative PerfScore Geomean"] = Num.Float(0),
        ["Diff executed instructions"] = Num.Zero,
        ["Diffed contexts"] = Num.Zero,
    };

    private static void Increment(MetricSet set, string name, Num amount) => set[name] += amount;

    private static void CountResult(MetricSet set, string result) =>
        Increment(set, result switch { "Success" => "Successful compiles", "Miss" => "Missing compiles", _ => "Failing compiles" }, Num.Int(1));

    /// <summary>
    /// Aggregates a diff's details CSV into base and diff metrics (Overall, MinOpts, FullOpts), the rows (subset of
    /// columns) of the contexts with diffs, and the rows of the contexts whose measured instruction counts differ.
    /// </summary>
    public static (DiffMetrics Base, DiffMetrics Diff, List<DetailsRow> Diffs, List<DetailsRow> TpDiffs) AggregateDiffMetrics(string detailsFile)
    {
        MetricSet baseMinOpts = NewDiffMetricSet(), baseFullOpts = NewDiffMetricSet();
        MetricSet diffMinOpts = NewDiffMetricSet(), diffFullOpts = NewDiffMetricSet();
        List<DetailsRow> diffs = [];
        List<DetailsRow> tpDiffs = [];

        foreach (Dictionary<string, string> csvRow in ReplayUtil.ReadDetails(detailsFile))
        {
            bool minOpts = csvRow["MinOpts"] == "True";
            MetricSet baseSet = minOpts ? baseMinOpts : baseFullOpts;
            MetricSet diffSet = minOpts ? diffMinOpts : diffFullOpts;

            string baseResult = csvRow["Base result"];
            string diffResult = csvRow["Diff result"];
            CountResult(baseSet, baseResult);
            CountResult(diffSet, diffResult);

            if (baseResult == "Success" && diffResult == "Success")
            {
                long Long(string column) => long.Parse(csvRow[column], CultureInfo.InvariantCulture);
                double Double(string column) => double.Parse(csvRow[column], CultureInfo.InvariantCulture);

                Increment(baseSet, "Diffed code bytes", Num.Int(Long("Base ActualCodeBytes")));
                Increment(diffSet, "Diffed code bytes", Num.Int(Long("Diff ActualCodeBytes")));

                long baseInstructions = Long("Base instructions");
                long diffInstructions = Long("Diff instructions");
                Increment(baseSet, "Diff executed instructions", Num.Int(baseInstructions));
                Increment(diffSet, "Diff executed instructions", Num.Int(diffInstructions));
                if (baseInstructions > 0 && baseInstructions != diffInstructions)
                {
                    tpDiffs.Add(new DetailsRow(csvRow, s_tpDiffsColumns));
                }

                double basePerfScore = Double("Base PerfScore");
                double diffPerfScore = Double("Diff PerfScore");
                Increment(baseSet, "Diffed PerfScore", Num.Float(basePerfScore));
                Increment(diffSet, "Diffed PerfScore", Num.Float(diffPerfScore));

                double logRelativePerfScore = Math.Log(Math.Max(diffPerfScore, 1.0) / Math.Max(basePerfScore, 1.0));
                Increment(baseSet, "Relative PerfScore Geomean", Num.Float(logRelativePerfScore));
                Increment(diffSet, "Relative PerfScore Geomean", Num.Float(logRelativePerfScore));

                Increment(baseSet, "Diffed contexts", Num.Int(1));
                Increment(diffSet, "Diffed contexts", Num.Int(1));

                if (csvRow["Has diff"] == "True")
                {
                    Increment(baseSet, "Contexts with diffs", Num.Int(1));
                    Increment(diffSet, "Contexts with diffs", Num.Int(1));
                    diffs.Add(new DetailsRow(csvRow, s_diffsColumns));
                }
            }
        }

        static MetricSet Sum(MetricSet a, MetricSet b)
        {
            MetricSet sum = new(a);
            foreach (string key in a.Keys)
            {
                sum[key] = a[key] + b[key];
            }

            return sum;
        }

        MetricSet baseOverall = Sum(baseMinOpts, baseFullOpts);
        MetricSet diffOverall = Sum(diffMinOpts, diffFullOpts);

        foreach (MetricSet set in new[] { baseOverall, baseMinOpts, baseFullOpts, diffOverall, diffMinOpts, diffFullOpts })
        {
            double sumOfLogs = set["Relative PerfScore Geomean"].Value;
            long diffedContexts = set["Diffed contexts"].AsLong;
            long contextsWithDiffs = set["Contexts with diffs"].AsLong;
            set["Relative PerfScore Geomean"] = diffedContexts > 0 ? Num.Float(Math.Exp(sumOfLogs / diffedContexts)) : Num.Int(1);
            set["Relative PerfScore Geomean (Diffs)"] = contextsWithDiffs > 0 ? Num.Float(Math.Exp(sumOfLogs / contextsWithDiffs)) : Num.Int(1);
        }

        return (
            new DiffMetrics { ["Overall"] = baseOverall, ["MinOpts"] = baseMinOpts, ["FullOpts"] = baseFullOpts },
            new DiffMetrics { ["Overall"] = diffOverall, ["MinOpts"] = diffMinOpts, ["FullOpts"] = diffFullOpts },
            diffs,
            tpDiffs);
    }

    /// <summary>The metric names in a details CSV: the "X" of each "Base X" / "Diff X" column pair, except result and instructions.</summary>
    public static List<string> DiscoverMetricsFromCsv(string detailsFile)
    {
        List<string> headers = Csv.ReadHeader(detailsFile);
        return [.. headers
            .Where(header => header.StartsWith("Base ", StringComparison.Ordinal) && headers.Contains("Diff " + header[5..]))
            .Select(header => header[5..])
            .Where(name => name is not ("result" or "instructions"))];
    }

    /// <summary>The metric names of a details CSV, and the base and diff totals of each metric over the contexts both JITs compiled, plus the compile counts.</summary>
    public static (List<string> Metrics, MetricSet Base, MetricSet Diff) AggregateMetricDiffMetrics(string detailsFile)
    {
        List<string> metrics = DiscoverMetricsFromCsv(detailsFile);
        MetricSet baseTotals = [];
        MetricSet diffTotals = [];
        foreach (string metric in metrics)
        {
            baseTotals[metric] = Num.Zero;
            diffTotals[metric] = Num.Zero;
        }

        MetricSet baseCompileStats = new() { ["Successful compiles"] = Num.Zero, ["Missing compiles"] = Num.Zero, ["Failing compiles"] = Num.Zero };
        MetricSet diffCompileStats = new(baseCompileStats);

        foreach (Dictionary<string, string> row in Csv.ReadRows(detailsFile))
        {
            string baseResult = row["Base result"];
            string diffResult = row["Diff result"];
            CountResult(baseCompileStats, baseResult);
            CountResult(diffCompileStats, diffResult);

            if (baseResult == "Success" && diffResult == "Success")
            {
                foreach (string metric in metrics)
                {
                    baseTotals[metric] += Num.Parse(row["Base " + metric]);
                    diffTotals[metric] += Num.Parse(row["Diff " + metric]);
                }
            }
        }

        foreach ((string name, Num value) in baseCompileStats)
        {
            baseTotals[name] = value;
        }

        foreach ((string name, Num value) in diffCompileStats)
        {
            diffTotals[name] = value;
        }

        return (metrics, baseTotals, diffTotals);
    }
}

/// <summary>The --summary_as_json files: JSON arrays in the layout the summarize command reads back.</summary>
internal static class SummaryJson
{
    private static readonly JsonWriterOptions s_writerOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void WriteAsmDiffs(string path, List<string> baseJitOptions, List<string> diffJitOptions, List<AsmDiffsCollection> asmDiffs) =>
        Write(path, writer =>
        {
            WriteStrings(writer, baseJitOptions);
            WriteStrings(writer, diffJitOptions);
            writer.WriteStartArray();
            foreach (AsmDiffsCollection collection in asmDiffs)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(collection.MchFile);
                WriteDiffMetrics(writer, collection.Base);
                WriteDiffMetrics(writer, collection.Diff);
                WriteRows(writer, collection.Diffs);
                if (collection.JitAnalyzeSummary is null)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    writer.WriteStringValue(collection.JitAnalyzeSummary);
                }

                writer.WriteStartArray();
                foreach (AsmDiffExample example in collection.Examples)
                {
                    writer.WriteStartArray();
                    writer.WriteStringValue(example.FuncName);
                    WriteRow(writer, example.Diff);
                    writer.WriteStringValue(example.DiffText);
                    writer.WriteEndArray();
                }

                writer.WriteEndArray();
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
        });

    public static void WriteTpDiffs(string path, (string, bool)? baseBuildString, (string, bool)? diffBuildString, List<string> baseJitOptions, List<string> diffJitOptions, List<TpDiffCollection> tpDiffs) =>
        Write(path, writer =>
        {
            WriteBuildString(writer, baseBuildString);
            WriteBuildString(writer, diffBuildString);
            WriteStrings(writer, baseJitOptions);
            WriteStrings(writer, diffJitOptions);
            writer.WriteStartArray();
            foreach (TpDiffCollection collection in tpDiffs)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(collection.MchFile);
                WriteDiffMetrics(writer, collection.Base);
                WriteDiffMetrics(writer, collection.Diff);
                WriteRows(writer, collection.TpPerContext);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
        });

    public static void WriteMetricDiffs(string path, List<string> baseJitOptions, List<string> diffJitOptions, List<MetricDiffCollection> metricDiffs) =>
        Write(path, writer =>
        {
            WriteStrings(writer, baseJitOptions);
            WriteStrings(writer, diffJitOptions);
            writer.WriteStartArray();
            foreach (MetricDiffCollection collection in metricDiffs)
            {
                writer.WriteStartArray();
                writer.WriteStringValue(collection.MchFile);
                WriteStrings(writer, collection.Metrics);
                WriteMetricSet(writer, collection.Base);
                WriteMetricSet(writer, collection.Diff);
                writer.WriteEndArray();
            }

            writer.WriteEndArray();
        });

    private static void Write(string path, Action<Utf8JsonWriter> writeItems)
    {
        using FileStream stream = File.Create(path);
        using Utf8JsonWriter writer = new(stream, s_writerOptions);
        writer.WriteStartArray();
        writeItems(writer);
        writer.WriteEndArray();
    }

    private static void WriteStrings(Utf8JsonWriter writer, IEnumerable<string> values)
    {
        writer.WriteStartArray();
        foreach (string value in values)
        {
            writer.WriteStringValue(value);
        }

        writer.WriteEndArray();
    }

    private static void WriteBuildString(Utf8JsonWriter writer, (string Version, bool WithNativePgo)? buildString)
    {
        if (buildString is not { } value)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        writer.WriteStringValue(value.Version);
        writer.WriteBooleanValue(value.WithNativePgo);
        writer.WriteEndArray();
    }

    private static void WriteDiffMetrics(Utf8JsonWriter writer, DiffMetrics metrics)
    {
        writer.WriteStartObject();
        foreach ((string name, MetricSet set) in metrics)
        {
            writer.WritePropertyName(name);
            WriteMetricSet(writer, set);
        }

        writer.WriteEndObject();
    }

    private static void WriteMetricSet(Utf8JsonWriter writer, MetricSet set)
    {
        writer.WriteStartObject();
        foreach ((string name, Num value) in set)
        {
            writer.WritePropertyName(name);
            if (!value.IsFloat)
            {
                writer.WriteNumberValue(value.AsLong);
                continue;
            }

            // ReadMetricSet reads numbers with a '.' or exponent as floats, so 5.0 must not be written as 5.
            string text = value.Value.ToString("R", CultureInfo.InvariantCulture);
            writer.WriteRawValue(text.AsSpan().IndexOfAny('.', 'E') < 0 ? text + ".0" : text);
        }

        writer.WriteEndObject();
    }

    private static void WriteRows(Utf8JsonWriter writer, List<DetailsRow> rows)
    {
        writer.WriteStartArray();
        foreach (DetailsRow row in rows)
        {
            WriteRow(writer, row);
        }

        writer.WriteEndArray();
    }

    private static void WriteRow(Utf8JsonWriter writer, DetailsRow row)
    {
        writer.WriteStartObject();
        foreach ((string name, string value) in row)
        {
            writer.WriteString(name, value);
        }

        writer.WriteEndObject();
    }

    public static JsonDocument Read(string path) =>
        JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { AllowTrailingCommas = true });

    public static List<string> ReadStrings(JsonElement element) => [.. element.EnumerateArray().Select(item => item.GetString() ?? "")];

    public static (string, bool)? ReadBuildString(JsonElement element) =>
        element.ValueKind == JsonValueKind.Array && element.GetArrayLength() >= 2 ? (element[0].GetString() ?? "", element[1].GetBoolean()) : null;

    public static DiffMetrics ReadDiffMetrics(JsonElement element)
    {
        DiffMetrics metrics = [];
        foreach (JsonProperty property in element.EnumerateObject())
        {
            metrics[property.Name] = ReadMetricSet(property.Value);
        }

        return metrics;
    }

    public static MetricSet ReadMetricSet(JsonElement element)
    {
        MetricSet set = [];
        foreach (JsonProperty property in element.EnumerateObject())
        {
            string raw = property.Value.GetRawText();
            set[property.Name] = raw.IndexOfAny(['.', 'e', 'E']) >= 0
                ? Num.Float(property.Value.GetDouble())
                : Num.Int(property.Value.GetInt64());
        }

        return set;
    }

    public static List<DetailsRow> ReadRows(JsonElement element) => [.. element.EnumerateArray().Select(ReadRow)];

    public static DetailsRow ReadRow(JsonElement element)
    {
        DetailsRow row = [];
        foreach (JsonProperty property in element.EnumerateObject())
        {
            row[property.Name] = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : property.Value.GetRawText();
        }

        return row;
    }

    public static AsmDiffsCollection ReadAsmDiffsCollection(JsonElement element) => new(
        element[0].GetString() ?? "",
        ReadDiffMetrics(element[1]),
        ReadDiffMetrics(element[2]),
        ReadRows(element[3]),
        element[4].ValueKind == JsonValueKind.String ? element[4].GetString() : null,
        [.. element[5].EnumerateArray().Select(example => new AsmDiffExample(example[0].GetString() ?? "", ReadRow(example[1]), example[2].GetString() ?? ""))]);

    public static TpDiffCollection ReadTpDiffCollection(JsonElement element) => new(
        element[0].GetString() ?? "",
        ReadDiffMetrics(element[1]),
        ReadDiffMetrics(element[2]),
        element.GetArrayLength() > 3 ? ReadRows(element[3]) : []);

    public static MetricDiffCollection ReadMetricDiffCollection(JsonElement element) => new(
        element[0].GetString() ?? "",
        ReadStrings(element[1]),
        ReadMetricSet(element[2]),
        ReadMetricSet(element[3]));

    /// <summary>Text written by the summaries, with "\n" line endings and UTF-8 encoding.</summary>
    public static StreamWriter CreateMarkdownWriter(string path) => new(path, append: false, new UTF8Encoding(false)) { NewLine = "\n" };
}
