// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SuperPmi.Driver;

/// <summary>Replays MCH files with a base and a diff JIT under PIN, measuring the instructions each JIT executes.</summary>
internal sealed class SuperPmiThroughputDiff(SuperPmiSettings s, List<string> mchFiles, string baseJitPath, string diffJitPath)
{
    private readonly string _superpmiPath = SuperPmiTools.DetermineSuperPmiToolPath(s);
    private readonly string _pinPath = SuperPmiTools.GetPinExePath(s);
    private readonly string _inscountPintoolPath = SuperPmiTools.GetInscountPintoolPath(s);

    public bool ReplayWithThroughputDiff()
    {
        (List<string> baseOptionFlags, List<string> diffOptionFlags, List<string> targetFlags) = DiffFlags.Create(s);

        (string Version, bool WithNativePgo)? baseBuildString = SuperPmiTools.DecodeClrjitBuildString(baseJitPath);
        (string Version, bool WithNativePgo)? diffBuildString = SuperPmiTools.DecodeClrjitBuildString(diffJitPath);
        if (baseBuildString is null)
        {
            Log.Warning("Warning: Could not decode base JIT build string");
        }

        if (diffBuildString is null)
        {
            Log.Warning("Warning: Could not decode diff JIT build string");
        }

        if (baseBuildString is { } baseBuild && diffBuildString is { } diffBuild)
        {
            if (baseBuild.Version != diffBuild.Version)
            {
                Log.Warning("Warning: Different compilers used for base and diff JITs. Results may be misleading.");
                Log.Warning($"  Base JIT's compiler: {baseBuild.Version}");
                Log.Warning($"  Diff JIT's compiler: {diffBuild.Version}");
            }

            if (baseBuild.WithNativePgo)
            {
                Log.Warning("Warning: Base JIT was compiled with native PGO. Results may be misleading. Specify -p:NoPgoOptimize=true when building.");
            }

            if (diffBuild.WithNativePgo)
            {
                Log.Warning("Warning: Diff JIT was compiled with native PGO. Results may be misleading. Specify -p:NoPgoOptimize=true when building.");
            }
        }

        List<TpDiffCollection> tpDiffs = [];

        using (TempDir temp = new(null, s.SkipCleanup))
        {
            string tempLocation = temp.Path;
            Log.Debug("");
            Log.Debug($"Temp Location: {tempLocation}");
            Log.Debug("");

            foreach (string mchFile in mchFiles)
            {
                Log.Info($"Running throughput diff of {mchFile}");

                string detailsInfoFile = ReplayUtil.GetDetailsFilePath(s, mchFile, tempLocation);

                // -follow_execv attaches to child processes.
                List<string> pinOptions = ["-follow_execv", "-t", _inscountPintoolPath, "-quiet"];
                List<string> flags = ["-applyDiff", "-v", "ewi", "-details", detailsInfoFile, .. targetFlags, .. baseOptionFlags, .. diffOptionFlags];
                ReplayUtil.AddRunFlags(flags, s);

                // superpmi runs from Core_Root so that coredistools can be loaded (relative to the current directory on Unix).
                int returnCode;
                using (new ChangeDir(s.CoreRoot!))
                {
                    returnCode = ProcessRunner.RunAndLog([_pinPath, .. pinOptions, "--", _superpmiPath, .. flags, baseJitPath, diffJitPath, mchFile]);
                }

                ReplayUtil.PrintSuperPmiErrorResult(returnCode, s);

                (DiffMetrics baseMetrics, DiffMetrics diffMetrics, _, List<DetailsRow> tpPerContext) = DiffAggregation.AggregateDiffMetrics(detailsInfoFile);
                ReplayUtil.PrintSuperPmiSuccessResult(returnCode, baseMetrics, diffMetrics);

                long baseInstructions = baseMetrics["Overall"]["Diff executed instructions"].AsLong;
                long diffInstructions = diffMetrics["Overall"]["Diff executed instructions"].AsLong;
                Log.Info($"Total instructions executed by base: {baseInstructions}");
                Log.Info($"Total instructions executed by diff: {diffInstructions}");
                if (baseInstructions != 0 && diffInstructions != 0)
                {
                    long deltaInstructions = diffInstructions - baseInstructions;
                    Log.Info($"Total instructions executed delta: {deltaInstructions} ({PyFormat.Percent((double)deltaInstructions / baseInstructions, 2)} of base)");
                    tpDiffs.Add(new TpDiffCollection(Path.GetFileName(mchFile), baseMetrics, diffMetrics, tpPerContext));
                }
                else
                {
                    Log.Warning("One compilation failed to produce any results");
                }
            }
        }

        Log.Info("Throughput diff summary:");

        if (tpDiffs.Count > 0)
        {
            Directory.CreateDirectory(s.SpmiLocation);
            (List<string> baseJitOptions, List<string> diffJitOptions) = ReplayUtil.GetBaseDiffJitOptions(s);

            if (s.SummaryAsJson)
            {
                string overallJsonSummaryFile = FileUtil.CreateUniqueFileName(s.SpmiLocation, "tpdiff_summary", "json");
                SummaryJson.WriteTpDiffs(overallJsonSummaryFile, baseBuildString, diffBuildString, baseJitOptions, diffJitOptions, tpDiffs);
                Log.Info($"  Summary JSON file: {overallJsonSummaryFile}");
            }
            else
            {
                string overallMdSummaryFile = FileUtil.CreateUniqueFileName(s.SpmiLocation, "tpdiff_summary", "md");
                using (StreamWriter w = SummaryJson.CreateMarkdownWriter(overallMdSummaryFile))
                {
                    SuperPmiSummaries.WriteTpDiffMarkdownSummary(w, baseBuildString, diffBuildString, baseJitOptions, diffJitOptions, tpDiffs);
                }

                Log.Info($"  Summary Markdown file: {overallMdSummaryFile}");
            }
        }

        return true;
    }
}

/// <summary>The superpmi flags of the throughput and metric diffs, which configure both JITs the same way.</summary>
internal static class DiffFlags
{
    public static (List<string> Base, List<string> Diff, List<string> Target) Create(SuperPmiSettings s)
    {
        List<string> targetFlags = s.Arch != s.TargetArch ? ["-target", s.TargetArch] : [];

        List<string> baseOptionFlags = [];
        foreach (string option in (s.BaseJitOption ?? []).Concat(s.JitOption ?? []))
        {
            baseOptionFlags.AddRange(["-jitoption", option]);
        }

        List<string> diffOptionFlags = [];
        foreach (string option in (s.DiffJitOption ?? []).Concat(s.JitOption ?? []))
        {
            diffOptionFlags.AddRange(["-jit2option", option]);
        }

        if (s.NoIrChecks)
        {
            baseOptionFlags.AddRange(["-jitoption", "force", "JitEnablePhaseChecks=0"]);
            diffOptionFlags.AddRange(["-jit2option", "force", "JitEnablePhaseChecks=0"]);
        }

        return (baseOptionFlags, diffOptionFlags, targetFlags);
    }
}
