// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SuperPmi.Driver;

/// <summary>Replays MCH files with a base and a diff JIT, comparing the totals of all the metrics in the details CSV.</summary>
internal sealed class SuperPmiMetricDiff(SuperPmiSettings s, List<string> mchFiles, string baseJitPath, string diffJitPath)
{
    private readonly string _superpmiPath = SuperPmiTools.DetermineSuperPmiToolPath(s);

    public bool ReplayWithMetricDiff()
    {
        (List<string> baseOptionFlags, List<string> diffOptionFlags, List<string> targetFlags) = DiffFlags.Create(s);
        List<MetricDiffCollection> metricDiffs = [];

        using (TempDirectory temp = new(null, s.SkipCleanup))
        {
            string tempLocation = temp.Path;
            Log.Debug("");
            Log.Debug($"Temp Location: {tempLocation}");
            Log.Debug("");

            foreach (string mchFile in mchFiles)
            {
                Log.Info($"Running metric diff of {mchFile}");

                string detailsInfoFile = ReplayUtil.GetDetailsFilePath(s, mchFile, tempLocation);
                List<string> flags = ["-applyDiff", "-v", "ewi", "-details", detailsInfoFile, .. targetFlags, .. baseOptionFlags, .. diffOptionFlags];
                ReplayUtil.AddRunFlags(flags, s);

                // superpmi runs from Core_Root so that coredistools can be loaded (relative to the current directory on Unix).
                int returnCode = ProcessRunner.RunAndLog([_superpmiPath, .. flags, baseJitPath, diffJitPath, mchFile], workingDirectory: s.CoreRoot);

                ReplayUtil.PrintSuperPmiErrorResult(returnCode, s);

                List<string>? metrics = null;
                MetricSet? baseMetrics = null;
                MetricSet? diffMetrics = null;
                try
                {
                    if (File.Exists(detailsInfoFile))
                    {
                        (metrics, baseMetrics, diffMetrics) = DiffAggregation.AggregateMetricDiffMetrics(detailsInfoFile);
                    }
                    else
                    {
                        Log.Warning($"Details info file '{detailsInfoFile}' not found; skipping metric diff aggregation");
                    }
                }
                catch (Exception e) when (e is IOException or FormatException or OverflowException or KeyNotFoundException)
                {
                    Log.Warning($"Failed to aggregate metric diff metrics from '{detailsInfoFile}': {e.Message}");
                }

                if (metrics is null || baseMetrics is null || diffMetrics is null)
                {
                    Log.Warning("No metric files present?");
                    continue;
                }

                if (returnCode == 0)
                {
                    Log.Info($"Clean SuperPMI diff ({baseMetrics["Successful compiles"]} contexts processed)");
                }
                else if (returnCode == 3)
                {
                    Log.Warning($"SuperPMI encountered missing data for {baseMetrics["Missing compiles"]} contexts");
                }

                if (!metrics.Any(m => baseMetrics[m].Value != 0 || diffMetrics[m].Value != 0))
                {
                    Log.Warning("One compilation failed to produce any results");
                    continue;
                }

                foreach (string metric in metrics)
                {
                    Num baseValue = baseMetrics[metric];
                    Num diffValue = diffMetrics[metric];
                    if (baseValue.Value == 0 && diffValue.Value == 0)
                    {
                        continue;
                    }

                    Num delta = diffValue - baseValue;
                    string Format(Num value) => baseValue.IsFloat ? NumberFormat.Fixed(value.Value, 2, thousands: true) : NumberFormat.Int(value);
                    Log.Info(baseValue.Value != 0
                        ? $"  {metric}: base={Format(baseValue)}, diff={Format(diffValue)}, delta={Format(delta)} ({NumberFormat.Percent(delta.Value / baseValue.Value, 2)})"
                        : $"  {metric}: base={Format(baseValue)}, diff={Format(diffValue)}, delta={Format(delta)}");
                }

                metricDiffs.Add(new MetricDiffCollection(Path.GetFileName(mchFile), metrics, baseMetrics, diffMetrics));
            }
        }

        Log.Info("Metric diff summary:");

        if (s.SummaryAsJson)
        {
            Directory.CreateDirectory(s.SpmiLocation);
            (List<string> baseJitOptions, List<string> diffJitOptions) = ReplayUtil.GetBaseDiffJitOptions(s);
            string overallJsonSummaryFile = FileUtil.CreateUniqueFileName(s.SpmiLocation, "metricdiff_summary", "json");
            SummaryJson.WriteMetricDiffs(overallJsonSummaryFile, baseJitOptions, diffJitOptions, metricDiffs);
            Log.Info($"  Summary JSON file: {overallJsonSummaryFile}");
        }
        else if (metricDiffs.Count > 0)
        {
            Directory.CreateDirectory(s.SpmiLocation);
            (List<string> baseJitOptions, List<string> diffJitOptions) = ReplayUtil.GetBaseDiffJitOptions(s);
            string overallMdSummaryFile = FileUtil.CreateUniqueFileName(s.SpmiLocation, "metricdiff_summary", "md");
            using (StreamWriter w = SummaryJson.CreateMarkdownWriter(overallMdSummaryFile))
            {
                SuperPmiSummaries.WriteMetricDiffMarkdownSummary(w, baseJitOptions, diffJitOptions, metricDiffs);
            }

            Log.Info($"  Summary Markdown file: {overallMdSummaryFile}");
        }

        return true;
    }
}
