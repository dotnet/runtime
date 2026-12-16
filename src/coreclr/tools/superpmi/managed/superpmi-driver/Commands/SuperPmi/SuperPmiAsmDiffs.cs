// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SuperPmi.Driver;

/// <summary>Replays MCH files with a base and a diff JIT, finding asm diffs, disassembling a selection of them, and summarizing them.</summary>
internal sealed class SuperPmiAsmDiffs(SuperPmiSettings s, List<string> mchFiles, string baseJitPath, string diffJitPath)
{
    private sealed record CollectionResult(string MchFile, DiffMetrics Base, DiffMetrics Diff, List<DetailsRow> Diffs, string? JitAnalyzeSummaryFile, List<(DetailsRow Diff, string BasePath, string DiffPath)> Examples);

    private readonly string _superpmiPath = SuperPmiTools.DetermineSuperPmiToolPath(s);

    public bool ReplayWithAsmDiffs()
    {
        bool result = true;

        // Forced for both the base and the diff in all the runs.
        List<(string Name, string Value)> replayVars = [("DOTNET_JitEnableNoWayAssert", "1"), ("DOTNET_JitNoForceFallback", "1")];
        if (!s.AlignLoops)
        {
            replayVars.Add(("DOTNET_JitAlignLoops", "0"));
        }

        // Added to the replay variables when creating the disassembly of the interesting contexts.
        List<(string Name, string Value)> asmDotnetVars =
        [
            ("DOTNET_JitDisasm", "*"),
            ("DOTNET_JitUnwindDump", "*"),
            ("DOTNET_JitEHDump", "*"),
            ("DOTNET_JitDisasmDiffable", "1"),
            ("DOTNET_JitDisasmWithGC", "1"),
        ];
        if (s.GcInfo)
        {
            asmDotnetVars.Add(("DOTNET_JitGCDump", "*"));
        }

        if (s.DebugInfo)
        {
            asmDotnetVars.Add(("DOTNET_JitDebugDump", "*"));
            asmDotnetVars.Add(("DOTNET_JitDisasmWithDebugInfo", "1"));
        }

        List<(string Name, string Value)> jitDumpDotnetVars = [.. asmDotnetVars, ("DOTNET_JitDump", "*")];

        // The asm diffs runs and the artifact runs share one list of target and altjit flags.
        List<string> altjitFlags = [];
        if (s.Arch != s.TargetArch)
        {
            altjitFlags.AddRange(["-target", s.TargetArch]);
        }

        if (s.Altjit)
        {
            altjitFlags.AddRange(["-jitoption", "force", "AltJit=*", "-jitoption", "force", "AltJitNgen=*", "-jit2option", "force", "AltJit=*", "-jit2option", "force", "AltJitNgen=*"]);
            altjitFlags.AddRange(["-jitoption", "force", "AltJit=*", "-jitoption", "force", "AltJitNgen=*"]);
        }

        List<string> baseOptionFlags = [];
        List<string> baseOptionFlagsForDiffArtifact = [];
        List<string> diffOptionFlags = [];
        List<string> diffOptionFlagsForDiffArtifact = [];
        foreach ((string key, string value) in replayVars)
        {
            string name = key["DOTNET_".Length..];
            baseOptionFlags.AddRange(["-jitoption", "force", name + "=" + value]);
            baseOptionFlagsForDiffArtifact.AddRange(["-jitoption", "force", name + "=" + value]);
            diffOptionFlags.AddRange(["-jit2option", "force", name + "=" + value]);
            diffOptionFlagsForDiffArtifact.AddRange(["-jitoption", "force", name + "=" + value]);
        }

        foreach (string option in (s.BaseJitOption ?? []).Concat(s.JitOption ?? []))
        {
            baseOptionFlags.AddRange(["-jitoption", option]);
            baseOptionFlagsForDiffArtifact.AddRange(["-jitoption", option]);
        }

        foreach (string option in (s.DiffJitOption ?? []).Concat(s.JitOption ?? []))
        {
            diffOptionFlags.AddRange(["-jit2option", option]);
            diffOptionFlagsForDiffArtifact.AddRange(["-jitoption", option]);
        }

        // The base JIT is already validated, so by default its phase IR checks are off and only the diff JIT (under
        // test) runs them; -full_ir_checks turns them on for the base JIT and -no_ir_checks off everywhere. The
        // artifact runs compare the base and diff JitDumps textually, so they need the same settings for both JITs.
        if (!s.FullIrChecks)
        {
            baseOptionFlags.AddRange(["-jitoption", "force", "JitEnablePhaseChecks=0"]);
        }

        if (s.NoIrChecks)
        {
            diffOptionFlags.AddRange(["-jit2option", "force", "JitEnablePhaseChecks=0"]);
            baseOptionFlagsForDiffArtifact.AddRange(["-jitoption", "force", "JitEnablePhaseChecks=0"]);
            diffOptionFlagsForDiffArtifact.AddRange(["-jitoption", "force", "JitEnablePhaseChecks=0"]);
        }

        List<string> filesWithAsmDiffs = [];
        List<string> filesWithReplayFailures = [];
        List<CollectionResult> asmDiffs = [];

        using (TempDir temp = new(null, s.SkipCleanup))
        {
            string tempLocation = temp.Path;
            Log.Debug("");
            Log.Debug($"Temp Location: {tempLocation}");
            Log.Debug("");

            foreach (string mchFile in mchFiles)
            {
                Log.Info($"Running asm diffs of {mchFile}");

                string failMclFile = Path.Combine(tempLocation, Path.GetFileName(mchFile) + "_fail.mcl");
                string detailsInfoFile = ReplayUtil.GetDetailsFilePath(s, mchFile, tempLocation);

                List<string> flags = ["-a", "-v", "ewi", "-f", failMclFile, "-details", detailsInfoFile];
                if (s.ProduceRepro)
                {
                    flags.AddRange(["-r", Path.Combine(tempLocation, "repro")]);
                }

                flags.AddRange(altjitFlags);
                flags.AddRange(baseOptionFlags);
                flags.AddRange(diffOptionFlags);
                ReplayUtil.AddRunFlags(flags, s);

                if (s.DiffWithRelease)
                {
                    // With a Release JIT, ignore the stored configuration variables (rarely or never are both Release).
                    flags.Add("-ignoreStoredConfig");
                }

                // superpmi runs from Core_Root so that coredistools can be loaded (relative to the current directory on Unix).
                int returnCode;
                using (new ChangeDir(s.CoreRoot!))
                {
                    returnCode = ProcessRunner.RunAndLog([_superpmiPath, .. flags, baseJitPath, diffJitPath, mchFile]);
                }

                ReplayUtil.PrintSuperPmiErrorResult(returnCode, s);

                (DiffMetrics baseMetrics, DiffMetrics diffMetrics, List<DetailsRow> diffs, _) = DiffAggregation.AggregateDiffMetrics(detailsInfoFile);
                ReplayUtil.PrintSuperPmiSuccessResult(returnCode, baseMetrics, diffMetrics);

                string artifactsBaseName = SuperPmiTools.CreateArtifactsBaseName(s, mchFile);

                // Asm diffs (exit code 2, unless diffing with Release) and missing data (exit code 3) aren't replay
                // failures; anything else (e.g. a JIT assert) is.
                if (returnCode != 0 && (returnCode != 2 || s.DiffWithRelease) && returnCode != 3)
                {
                    result = false;
                    filesWithReplayFailures.Add(mchFile);
                    if (FileUtil.IsNonzeroLengthFile(failMclFile))
                    {
                        ReplayUtil.PrintFailMclFileMethodNumbers(failMclFile);
                        string reproBaseCommandLine = $"{_superpmiPath} {string.Join(" ", altjitFlags)} {diffJitPath}";
                        ReplayUtil.SaveReproMcFiles(tempLocation, s, artifactsBaseName, reproBaseCommandLine);
                    }
                }

                if (diffs.Count > 0)
                {
                    filesWithAsmDiffs.Add(mchFile);
                }

                string? jitAnalyzeSummaryFile = null;
                List<(DetailsRow, string, string)> examplesToPutInSummary = [];

                if (diffs.Count > 0 && !s.DiffWithRelease)
                {
                    if (returnCode == 0)
                    {
                        Log.Warning("Warning: SuperPMI returned a zero exit code, but generated a non-zero-sized mcl file");
                    }

                    string asmRootDir = FileUtil.CreateUniqueDirectoryName(s.SpmiLocation, $"asm.{artifactsBaseName}");
                    string baseAsmLocation = Path.Combine(asmRootDir, "base");
                    string diffAsmLocation = Path.Combine(asmRootDir, "diff");
                    Directory.CreateDirectory(baseAsmLocation);
                    Directory.CreateDirectory(diffAsmLocation);

                    string baseDumpLocation = "", diffDumpLocation = "";
                    if (s.DiffJitDump)
                    {
                        string jitdumpRootDir = FileUtil.CreateUniqueDirectoryName(s.SpmiLocation, $"jitdump.{artifactsBaseName}");
                        baseDumpLocation = Path.Combine(jitdumpRootDir, "base");
                        diffDumpLocation = Path.Combine(jitdumpRootDir, "diff");
                        Directory.CreateDirectory(baseDumpLocation);
                        Directory.CreateDirectory(diffDumpLocation);
                    }

                    Log.Info($"Creating dasm files: {baseAsmLocation} {diffAsmLocation}");
                    (List<int> dasmContexts, List<DetailsRow> exampleDiffs) = PickContextsToDisassemble(diffs);
                    int textDifferences = CreateReplayArtifacts(dasmContexts, mchFile, altjitFlags, asmDotnetVars, baseOptionFlagsForDiffArtifact, diffOptionFlagsForDiffArtifact, baseAsmLocation, diffAsmLocation, ".dasm");

                    foreach (DetailsRow diff in exampleDiffs)
                    {
                        int contextNumber = int.Parse(diff["Context"]);
                        examplesToPutInSummary.Add((diff, Path.Combine(baseAsmLocation, contextNumber + ".dasm"), Path.Combine(diffAsmLocation, contextNumber + ".dasm")));
                    }

                    int jitDumpDifferences = 0;
                    if (s.DiffJitDump)
                    {
                        Log.Info($"Creating JitDump files: {baseDumpLocation} {diffDumpLocation}");
                        jitDumpDifferences = CreateReplayArtifacts(dasmContexts, mchFile, altjitFlags, jitDumpDotnetVars, baseOptionFlagsForDiffArtifact, diffOptionFlagsForDiffArtifact, baseDumpLocation, diffDumpLocation, ".txt");
                    }

                    Log.Info("Differences found. To replay SuperPMI use:");
                    Log.Info("");
                    foreach ((string name, string value) in replayVars.Concat(asmDotnetVars))
                    {
                        SuperPmiTools.LogEnvironmentVariable(LogLevel.Info, s, name, value);
                    }

                    Log.Info($"{_superpmiPath} {string.Join(" ", altjitFlags)} -c ### {diffJitPath} {mchFile}");
                    Log.Info("");

                    if (s.DiffJitDump)
                    {
                        Log.Info("To generate JitDump with SuperPMI use:");
                        Log.Info("");
                        foreach ((string name, string value) in jitDumpDotnetVars)
                        {
                            SuperPmiTools.LogEnvironmentVariable(LogLevel.Info, s, name, value);
                        }

                        Log.Info($"{_superpmiPath} {string.Join(" ", altjitFlags)} -c ### {diffJitPath} {mchFile}");
                        Log.Info("");
                    }

                    long baseBytes = baseMetrics["Overall"]["Diffed code bytes"].AsLong;
                    long diffBytes = diffMetrics["Overall"]["Diffed code bytes"].AsLong;
                    Log.Info($"Total bytes of base: {baseBytes}");
                    Log.Info($"Total bytes of diff: {diffBytes}");
                    long deltaBytes = diffBytes - baseBytes;
                    Log.Info($"Total bytes of delta: {deltaBytes} ({PyFormat.Percent((double)deltaBytes / baseBytes, 2)} of base)");
                    Log.Info("");

                    Num basePerfScore = baseMetrics["Overall"]["Diffed PerfScore"];
                    Num diffPerfScore = diffMetrics["Overall"]["Diffed PerfScore"];
                    Log.Info($"Total PerfScore of base: {basePerfScore}");
                    Log.Info($"Total PerfScore of diff: {diffPerfScore}");
                    if (basePerfScore.Value != 0)
                    {
                        Num deltaPerfScore = diffPerfScore - basePerfScore;
                        Log.Info($"Total PerfScore of delta: {deltaPerfScore} ({PyFormat.Percent(deltaPerfScore.Value / basePerfScore.Value, 2)} of base)");
                    }

                    Log.Info("");
                    Log.Info($"Relative PerfScore Geomean: {PyFormat.Percent(diffMetrics["Overall"]["Relative PerfScore Geomean"].Value - 1, 4)}");
                    Log.Info($"Relative PerfScore Geomean (Diffs): {PyFormat.Percent(diffMetrics["Overall"]["Relative PerfScore Geomean (Diffs)"].Value - 1, 4)}");
                    Log.Info("");

                    Log.Info($"Generated asm is located under {baseAsmLocation} {diffAsmLocation}");

                    if (textDifferences > 0)
                    {
                        Log.Info("Textual differences found in generated asm.");

                        bool ranJitAnalyze = false;
                        if (FileUtil.FindOnPath(OperatingSystem.IsWindows() ? "jit-analyze.exe" : "jit-analyze") is string jitAnalyzePath)
                        {
                            jitAnalyzeSummaryFile = Path.Combine(asmRootDir, "summary.md");
                            List<string> command = [jitAnalyzePath, "--md", jitAnalyzeSummaryFile, "-r", "--base", baseAsmLocation, "--diff", diffAsmLocation];
                            if (s.Metrics is not null)
                            {
                                foreach (string metric in s.Metrics)
                                {
                                    command.AddRange(["--metrics", metric]);
                                }

                                if (s.Metrics is ["PerfScore"])
                                {
                                    command.AddRange(["--override-total-base-metric", basePerfScore.ToString(), "--override-total-diff-metric", diffPerfScore.ToString()]);
                                }
                            }
                            else
                            {
                                command.AddRange(["--override-total-base-metric", baseBytes.ToString(), "--override-total-diff-metric", diffBytes.ToString()]);
                            }

                            // Not all the contexts with diffs may have been disassembled (see PickContextsToDisassemble),
                            // and there are never .dasm files for contexts without diffs.
                            command.Add(dasmContexts.Count < diffs.Count ? "--is-subset-of-diffs" : "--is-diffs-only");

                            ProcessRunner.RunAndLog(command, LogLevel.Info);
                            ranJitAnalyze = true;
                        }

                        if (!ranJitAnalyze)
                        {
                            Log.Info("jit-analyze not found on PATH. Generate a diff analysis report by building jit-analyze from https://github.com/dotnet/jitutils and running:");
                            Log.Info($"    jit-analyze -r --base {baseAsmLocation} --diff {diffAsmLocation}");
                        }

                        if (s.GitDiff)
                        {
                            string asmDiffsLocation = Path.Combine(asmRootDir, "asm_diffs.diff");
                            Stopwatch stopwatch = Stopwatch.StartNew();
                            int gitDiffReturnCode = ProcessRunner.RunForStdout(["git", "diff", "--output=" + asmDiffsLocation, "--no-index", "--", baseAsmLocation, diffAsmLocation]).ExitCode;
                            double elapsedMs = Math.Round(stopwatch.Elapsed.TotalMilliseconds, 1);

                            // 0 means no differences and 1 means differences.
                            if (gitDiffReturnCode is not (0 or 1))
                            {
                                throw new SpmiException("Couldn't create git diff");
                            }

                            Log.Info($"Created git diff file at {asmDiffsLocation} in {Py.FloatRepr(elapsedMs)} ms");
                            Log.Info("-------");
                        }
                    }
                    else
                    {
                        Log.Warning("No textual differences. Is this an issue with coredistools?");
                    }

                    // With custom metrics, the summary is up to jit-analyze.
                    if (s.Metrics is null)
                    {
                        LogSizeAndPerfScoreSummary(diffs);
                    }

                    if (s.DiffJitDump)
                    {
                        Log.Info($"Generated JitDump is located under {baseDumpLocation} {diffDumpLocation}");
                        if (jitDumpDifferences > 0)
                        {
                            Log.Info("Textual differences found in generated JitDump.");
                        }
                        else
                        {
                            Log.Warning("No textual differences found in generated JitDump. Is this an issue with coredistools?");
                        }
                    }

                    long missingBase = baseMetrics["Overall"]["Missing compiles"].AsLong;
                    long missingDiff = diffMetrics["Overall"]["Missing compiles"].AsLong;
                    long totalContexts = missingBase + baseMetrics["Overall"]["Successful compiles"].AsLong + baseMetrics["Overall"]["Failing compiles"].AsLong;
                    if (missingBase > 0 || missingDiff > 0)
                    {
                        Log.Warning("Warning: SuperPMI encountered missing data during the diff. The diff summary printed above may be misleading.");
                        Log.Warning($"Missing with base JIT: {missingBase}. Missing with diff JIT: {missingDiff}. Total contexts: {totalContexts}.");
                    }
                }

                asmDiffs.Add(new CollectionResult(Path.GetFileName(mchFile), baseMetrics, diffMetrics, diffs, jitAnalyzeSummaryFile, examplesToPutInSummary));

                if (!s.SkipCleanup && File.Exists(failMclFile))
                {
                    File.Delete(failMclFile);
                }
            }
        }

        Log.Info("Asm diffs summary:");

        if (asmDiffs.Count > 0 && !s.DiffWithRelease)
        {
            Directory.CreateDirectory(s.SpmiLocation);
            List<AsmDiffsCollection> summarizableAsmDiffs = CreateSummarizableAsmDiffs(asmDiffs);
            (List<string> baseJitOptions, List<string> diffJitOptions) = ReplayUtil.GetBaseDiffJitOptions(s);

            if (s.SummaryAsJson)
            {
                string overallJsonSummaryFile = FileUtil.CreateUniqueFileName(s.SpmiLocation, "diff_summary", "json");
                SummaryJson.WriteAsmDiffs(overallJsonSummaryFile, baseJitOptions, diffJitOptions, summarizableAsmDiffs);
                Log.Info($"  Summary JSON file: {overallJsonSummaryFile}");
            }
            else
            {
                string overallMdSummaryFile = FileUtil.CreateUniqueFileName(s.SpmiLocation, "diff_summary", "md");
                using (StreamWriter w = SummaryJson.CreateMarkdownWriter(overallMdSummaryFile))
                {
                    SuperPmiSummaries.WriteAsmDiffsMarkdownSummary(w, baseJitOptions, diffJitOptions, summarizableAsmDiffs);
                }

                Log.Info($"  Summary Markdown file: {overallMdSummaryFile}");
            }
        }

        if (filesWithReplayFailures.Count != 0)
        {
            Log.Info($"  Replay failures in {filesWithReplayFailures.Count} MCH files:");
            foreach (string file in filesWithReplayFailures)
            {
                Log.Info($"    {file}");
            }
        }

        if (filesWithAsmDiffs.Count == 0)
        {
            Log.Info("  No asm diffs");
        }
        else
        {
            Log.Info($"  Asm diffs in {filesWithAsmDiffs.Count} MCH files:");
            foreach (string file in filesWithAsmDiffs)
            {
                Log.Info($"    {file}");
            }
        }

        return result;
    }

    private static void LogSizeAndPerfScoreSummary(List<DetailsRow> diffs)
    {
        (int sizeImprovements, int sizeRegressions, int sizeSame, long byteImprovements, long byteRegressions) =
            SuperPmiSummaries.CalculateSizeImprovementsRegressions(SuperPmiSummaries.Sizes(diffs));

        string numDiffsText = $"{PyFormat.Int(diffs.Count)} contexts with diffs";
        Log.Info($"{numDiffsText} ({PyFormat.Int(sizeImprovements)} size improvements, {PyFormat.Int(sizeRegressions)} size regressions, {PyFormat.Int(sizeSame)} same size)");

        (int psImprovementCount, int psRegressionCount, int psSame, double psImprovements, double psRegressions) =
            SuperPmiSummaries.CalculatePerfScoreImprovementsRegressions(SuperPmiSummaries.PerfScores(diffs));
        Log.Info($"{new string(' ', numDiffsText.Length)} ({PyFormat.Int(psImprovementCount)} PerfScore improvements, {PyFormat.Int(psRegressionCount)} PerfScore regressions, {PyFormat.Int(psSame)} same PerfScore)");

        if (byteImprovements > 0 && byteRegressions > 0)
        {
            Log.Info($"  -{PyFormat.Int(byteImprovements)}/+{PyFormat.Int(byteRegressions)} bytes");
        }
        else if (byteImprovements > 0)
        {
            Log.Info($"  -{PyFormat.Int(byteImprovements)} bytes");
        }
        else if (byteRegressions > 0)
        {
            Log.Info($"  +{PyFormat.Int(byteRegressions)} bytes");
        }

        if (psImprovementCount > 0 && psRegressionCount > 0)
        {
            Log.Info($"  {PyFormat.Fixed(psImprovements * 100, 2)}%/+{PyFormat.Fixed(psRegressions * 100, 2)}% PerfScore");
        }
        else if (psImprovementCount > 0)
        {
            Log.Info($"  {PyFormat.Fixed(psImprovements * 100, 2)}% PerfScore");
        }
        else if (psRegressionCount > 0)
        {
            Log.Info($"  +{PyFormat.Fixed(psRegressions * 100, 2)}% PerfScore");
        }

        Log.Info("");
        Log.Info("");
    }

    /// <summary>
    /// Runs superpmi over each context with the base and the diff JIT (in parallel), writing the JitStdOutFile
    /// output (asm or JitDump) to &lt;context&gt;&lt;extension&gt; in the base and diff directories. Returns the number of
    /// contexts whose base and diff outputs differ textually.
    /// </summary>
    private int CreateReplayArtifacts(List<int> contexts, string mchFile, List<string> altjitFlags, List<(string Name, string Value)> dotnetVars, List<string> baseFlags, List<string> diffFlags, string baseLocation, string diffLocation, string extension)
    {
        int differences = 0;

        async Task<string> CreateOneArtifact(string printPrefix, int contextIndex, string jitPath, string location, List<string> flags)
        {
            List<string> command = [_superpmiPath, .. flags, jitPath, mchFile];
            string itemPath = Path.Combine(location, $"{contextIndex}{extension}");
            Dictionary<string, string?> env = dotnetVars.ToDictionary(pair => pair.Name, pair => (string?)pair.Value);
            env["DOTNET_JitStdOutFile"] = itemPath;
            Log.Debug($"{printPrefix}Generating {itemPath}");
            Log.Debug($"{printPrefix}Invoking: {string.Join(" ", command)}");

            // superpmi runs from Core_Root so that coredistools can be loaded (relative to the current directory on Unix).
            CommandResult result = await ProcessRunner.RunCapturedAsync(command, s.CoreRoot, env).ConfigureAwait(false);
            SpmiException CreateException() => new($"Failure while creating JitStdOutFile.\nExit code: {result.ExitCode}\nstdout:\n{result.Stdout}\n\nstderr:\n{result.Stderr}");

            // Contexts with diffs compiled successfully in the diffs run, so neither misses nor failures are expected.
            if (result.ExitCode != 0)
            {
                throw CreateException();
            }

            try
            {
                return await File.ReadAllTextAsync(itemPath).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw CreateException();
            }
        }

        RunParallel(contexts, async (printPrefix, contextIndex) =>
        {
            List<string> flags = ["-c", contextIndex.ToString(), .. altjitFlags];
            string baseText = await CreateOneArtifact(printPrefix, contextIndex, baseJitPath, baseLocation, [.. flags, .. baseFlags]).ConfigureAwait(false);
            string diffText = await CreateOneArtifact(printPrefix, contextIndex, diffJitPath, diffLocation, [.. flags, .. diffFlags]).ConfigureAwait(false);
            if (baseText != diffText)
            {
                Interlocked.Increment(ref differences);
            }
        });

        return differences;
    }

    /// <summary>Runs the items in parallel (one per processor), surfacing the first expected failure as is.</summary>
    private static void RunParallel<T>(List<T> items, Func<string, T, Task> action)
    {
        try
        {
            ProcessRunner.RunToCompletion(items, Environment.ProcessorCount, action, verbose: true);
        }
        catch (AggregateException e) when (e.Flatten().InnerExceptions.FirstOrDefault() is SpmiException inner)
        {
            throw inner;
        }
    }

    /// <summary>
    /// The contexts to disassemble, and the examples for the summary. With non-default jit-analyze metrics, all the
    /// contexts with diffs; otherwise an interesting subset: the smallest, the top improvements and regressions
    /// (absolute and relative), the smallest without size diffs, and up to 3 example improvements and regressions
    /// (preferring small diffs, one per method).
    /// </summary>
    private (List<int> Contexts, List<DetailsRow> Examples) PickContextsToDisassemble(List<DetailsRow> diffs)
    {
        List<DetailsRow> contexts;
        List<DetailsRow> examples;
        if (s.Metrics is not null && s.Metrics is not ["PerfScore"])
        {
            contexts = diffs;
            examples = [];
        }
        else
        {
            static void DisplaySubset(string message, List<DetailsRow> subset)
            {
                Log.Debug(string.Format(message, subset.Count));
                foreach (DetailsRow diff in subset)
                {
                    Log.Debug(diff["Context"]);
                }

                Log.Debug("");
            }

            List<DetailsRow> smallestContexts = [.. diffs.OrderBy(r => r.Long("Context size")).Take(20)];
            DisplaySubset("Smallest {0} contexts with binary differences:", smallestContexts);

            (string baseMetricName, string diffMetricName) = s.Metrics is null
                ? ("Base ActualCodeBytes", "Diff ActualCodeBytes")
                : ("Base PerfScore", "Diff PerfScore");

            List<DetailsRow> byDiff = [.. diffs.OrderBy(r => r.Double(diffMetricName) - r.Double(baseMetricName))];
            List<DetailsRow> topImprovements = [.. byDiff.Take(20)];
            List<DetailsRow> topRegressions = [.. byDiff.TakeLast(20)];
            DisplaySubset("Top {0} improvements:", topImprovements);
            DisplaySubset("Top {0} regressions:", topRegressions);

            double DiffPct(DetailsRow r)
            {
                double baseValue = r.Double(baseMetricName);
                return baseValue == 0 ? 0 : (r.Double(diffMetricName) - baseValue) / baseValue;
            }

            List<DetailsRow> byDiffSizePct = [.. diffs.OrderBy(DiffPct)];
            List<DetailsRow> topImprovementsPct = [.. byDiffSizePct.Take(20)];
            List<DetailsRow> topRegressionsPct = [.. byDiffSizePct.TakeLast(20)];
            DisplaySubset("Top {0} improvements, percentage-wise:", topImprovementsPct);
            DisplaySubset("Top {0} regressions, percentage-wise:", topRegressionsPct);

            // Without size diffs (possibly GC info diffs).
            List<DetailsRow> smallestZeroSizeContexts = [.. diffs
                .Where(r => r.Long("Diff ActualCodeBytes") == r.Long("Base ActualCodeBytes"))
                .OrderBy(r => r.Long("Context size"))
                .Take(20)];
            DisplaySubset("Smallest {0} zero sized diffs:", smallestZeroSizeContexts);

            // Small diffs first, then (the sort is stable) by relative improvement or regression.
            static int IsSmallDiff(DetailsRow row) => Math.Abs(row.Long("Diff ActualCodeBytes") - row.Long("Base ActualCodeBytes")) < 50 ? 0 : 1;
            List<DetailsRow> bySmallThenImprovement = [.. byDiffSizePct.OrderBy(IsSmallDiff)];
            List<DetailsRow> bySmallThenRegression = [.. Enumerable.Reverse(byDiffSizePct).OrderBy(IsSmallDiff)];

            static List<DetailsRow> PickExamples(List<DetailsRow> rows, HashSet<string> pickedContexts)
            {
                HashSet<string> seenMethods = [];
                List<DetailsRow> picked = [];
                foreach (DetailsRow row in rows)
                {
                    if (pickedContexts.Contains(row["Context"]) || !seenMethods.Add(row["Method full name"]))
                    {
                        continue;
                    }

                    picked.Add(row);
                    if (picked.Count >= 3)
                    {
                        break;
                    }
                }

                return picked;
            }

            List<DetailsRow> exampleImprovements = PickExamples(bySmallThenImprovement, []);
            List<DetailsRow> exampleRegressions = PickExamples(bySmallThenRegression, [.. exampleImprovements.Select(row => row["Context"])]);

            contexts = [.. smallestContexts, .. topImprovements, .. topRegressions, .. topImprovementsPct, .. topRegressionsPct, .. smallestZeroSizeContexts, .. exampleImprovements, .. exampleRegressions];
            examples = [.. exampleImprovements, .. exampleRegressions];
        }

        return ([.. contexts.Select(r => int.Parse(r["Context"])).Distinct().Order()], examples);
    }

    /// <summary>The summaries of the collections, with the jit-analyze output and the example diffs (from "git diff") filled in.</summary>
    private static List<AsmDiffsCollection> CreateSummarizableAsmDiffs(List<CollectionResult> asmDiffs)
    {
        string? gitPath = FileUtil.FindOnPath(OperatingSystem.IsWindows() ? "git.exe" : "git");
        List<AsmDiffsCollection> summarizable = [];
        foreach (CollectionResult c in asmDiffs)
        {
            string? jitAnalyzeResult = c.JitAnalyzeSummaryFile is null ? null : File.ReadAllText(c.JitAnalyzeSummaryFile);

            List<AsmDiffExample> exampleDiffs = [];
            foreach ((DetailsRow diff, string baseDasmPath, string diffDasmPath) in c.Examples)
            {
                string funcName = int.Parse(diff["Context"]) + ".dasm";
                if (!File.Exists(baseDasmPath) || !File.Exists(diffDasmPath))
                {
                    throw new SpmiException($"Missing disassembly {baseDasmPath} or {diffDasmPath}");
                }

                const string ListingPrefix = "; Assembly listing for method ";
                string firstLine = (File.ReadLines(baseDasmPath).FirstOrDefault() ?? "").TrimEnd();
                if (firstLine.StartsWith(ListingPrefix, StringComparison.Ordinal))
                {
                    funcName += " - " + firstLine[ListingPrefix.Length..];
                }

                string diffText;
                if (gitPath is null)
                {
                    diffText = "Could not find a git executable in PATH";
                }
                else
                {
                    List<string> gitDiffCommand = [gitPath, "diff", "--diff-algorithm=histogram", "--no-index", "--", baseDasmPath, diffDasmPath];
                    CommandResult result = ProcessRunner.RunCapturedAsync(gitDiffCommand).GetAwaiter().GetResult();

                    // Without the patch header.
                    List<string> diffLines = [.. Py.SplitLines(result.Stdout).Skip(4)];

                    // git diff --no-index exits with 0 for no differences, 1 for differences, and anything else on failure.
                    if (result.ExitCode is not (0 or 1))
                    {
                        diffText = $"git diff failed with exit code {result.ExitCode}:\n```\n{result.Stderr.Trim()}\n```";
                        Log.Warning($"Warning: '{string.Join(" ", gitDiffCommand)}' failed with exit code {result.ExitCode}: {result.Stderr.Trim()}");
                    }
                    else if (result.ExitCode == 0 || diffLines.Count <= 0)
                    {
                        diffText = "No diffs found?";
                    }
                    else
                    {
                        if (diffLines.Count > 250)
                        {
                            diffLines = [.. diffLines.Take(250), "..."];
                        }

                        diffText = "```diff\n" + string.Join("\n", diffLines) + "\n```";
                    }
                }

                exampleDiffs.Add(new AsmDiffExample(funcName, diff, diffText));
            }

            summarizable.Add(new AsmDiffsCollection(c.MchFile, c.Base, c.Diff, c.Diffs, jitAnalyzeResult, exampleDiffs));
        }

        return summarizable;
    }
}
