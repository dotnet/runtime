// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SuperPmi.Driver;

/// <summary>Replays MCH files with one JIT.</summary>
internal sealed class SuperPmiReplay(SuperPmiSettings s, List<string> mchFiles, string jitPath)
{
    private readonly string _superpmiPath = SuperPmiTools.DetermineSuperPmiToolPath(s);

    public bool Replay()
    {
        bool result = true;
        List<string> filesWithReplayFailures = [];
        ReplayAsserts allAsserts = new();

        using (TempDirectory temp = new())
        {
            string tempLocation = temp.Path;
            Log.Debug("");
            Log.Debug($"Temp Location: {tempLocation}");
            Log.Debug("");

            // The flags to pass to superpmi to reproduce a failure (without e.g. "-p" or "-r").
            List<string> reproFlags = [];
            List<string> commonFlags = ["-v", "ewi"];
            if (s.ProduceRepro)
            {
                commonFlags.AddRange(["-r", Path.Combine(tempLocation, "repro")]);
            }

            if (s.Altjit)
            {
                reproFlags.AddRange(["-jitoption", "force", "AltJit=*", "-jitoption", "force", "AltJitNgen=*"]);
            }

            if (s.Arch != s.TargetArch)
            {
                reproFlags.AddRange(["-target", s.TargetArch]);
            }

            ReplayUtil.AddRunFlags(commonFlags, s);

            foreach (string option in s.JitOption ?? [])
            {
                reproFlags.AddRange(["-jitoption", option]);
            }

            if (s.NoIrChecks)
            {
                // This changes what the JIT does, so it's part of the repro command line too.
                reproFlags.AddRange(["-jitoption", "force", "JitEnablePhaseChecks=0"]);
            }

            commonFlags.AddRange(reproFlags);

            foreach (string mchFile in mchFiles)
            {
                Log.Info($"Running SuperPMI replay of {mchFile}");

                string failMclFile = Path.Combine(tempLocation, Path.GetFileName(mchFile) + "_fail.mcl");
                string detailsInfoFile = ReplayUtil.GetDetailsFilePath(s, mchFile, tempLocation);

                List<string> command = [_superpmiPath, .. commonFlags, "-f", failMclFile, "-details", detailsInfoFile, jitPath, mchFile];
                (int returnCode, List<string> replayOutput) = ProcessRunner.RunAndLogReturnOutput(command, workingDirectory: tempLocation);
                ReplayUtil.PrintSuperPmiErrorResult(returnCode, s);

                DiffMetrics replayMetrics = AggregateReplayMetrics(detailsInfoFile);
                ReplayUtil.PrintSuperPmiSuccessResult(returnCode, replayMetrics, null);

                // Missing data (exit code 3) isn't a replay failure; anything else (e.g. a JIT assert) is.
                if (returnCode != 0 && returnCode != 3)
                {
                    result = false;
                    filesWithReplayFailures.Add(mchFile);
                    ReplayAsserts asserts = ReplayAsserts.Parse(mchFile, replayOutput);
                    asserts.Report(outputMchFile: true);
                    allAsserts.Add(asserts);

                    if (FileUtil.IsNonzeroLengthFile(failMclFile))
                    {
                        ReplayUtil.PrintFailMclFileMethodNumbers(failMclFile);
                        string reproBaseCommandLine = $"{_superpmiPath} {string.Join(" ", reproFlags)} {jitPath}";
                        string artifactsBaseName = SuperPmiTools.CreateArtifactsBaseName(s, mchFile);
                        ReplayUtil.SaveReproMcFiles(tempLocation, s, artifactsBaseName, reproBaseCommandLine);
                    }
                }

                if (!s.SkipCleanup && File.Exists(failMclFile))
                {
                    File.Delete(failMclFile);
                }
            }
        }

        allAsserts.Report(outputMchFile: true);

        Log.Info("Replay summary:");
        if (filesWithReplayFailures.Count == 0)
        {
            Log.Info("  All replays clean");
        }
        else
        {
            Log.Info($"  Replay failures in {filesWithReplayFailures.Count} MCH files:");
            foreach (string file in filesWithReplayFailures)
            {
                Log.Info($"    {file}");
            }
        }

        return result;
    }

    /// <summary>The successful, missing and failing compiles in a replay's details CSV.</summary>
    private static DiffMetrics AggregateReplayMetrics(string detailsFile)
    {
        long successes = 0, misses = 0, failures = 0;
        foreach (Dictionary<string, string> row in ReplayUtil.ReadDetails(detailsFile))
        {
            switch (row["Result"])
            {
                case "Success": successes++; break;
                case "Miss": misses++; break;
                default: failures++; break;
            }
        }

        return new DiffMetrics
        {
            ["Overall"] = new MetricSet
            {
                ["Successful compiles"] = Num.Int(successes),
                ["Missing compiles"] = Num.Int(misses),
                ["Failing compiles"] = Num.Int(failures),
            },
        };
    }
}

/// <summary>The asserts found in replay output: "&lt;assert text&gt; (&lt;file&gt;:&lt;line&gt;)" to the instances, in the order found.</summary>
internal sealed partial class ReplayAsserts
{
    private readonly record struct Instance(int IlSize, string MchFile, string MethodContext);

    [GeneratedRegex(@"ISSUE: <ASSERT> #([0-9]+) (.*) \(([0-9]*)\) - Assertion failed '(.*)' in '.*' during '.*' \(IL size ([0-9]*); hash .*\)")]
    private static partial Regex AssertPattern();

    private readonly List<string> _keys = [];
    private readonly Dictionary<string, List<Instance>> _instances = [];

    /// <summary>Finds lines like "ISSUE: &lt;ASSERT&gt; #242532 C:\...\fgdiagnostic.cpp (2810) - Assertion failed '...' in '...' during '...' (IL size 35; hash 0x367fd548; FullOpts)".</summary>
    public static ReplayAsserts Parse(string mchFile, List<string> replayOutput)
    {
        ReplayAsserts asserts = new();
        foreach (string line in replayOutput)
        {
            Match match = AssertPattern().Match(line);
            if (match.Success)
            {
                string key = $"{match.Groups[4].Value} ({match.Groups[2].Value}:{match.Groups[3].Value})";
                asserts.Add(key, new Instance(int.Parse(match.Groups[5].Value), mchFile, match.Groups[1].Value));
            }
        }

        return asserts;
    }

    public void Add(ReplayAsserts other)
    {
        foreach (string key in other._keys)
        {
            foreach (Instance instance in other._instances[key])
            {
                Add(key, instance);
            }
        }
    }

    private void Add(string key, Instance instance)
    {
        if (!_instances.TryGetValue(key, out List<Instance>? instances))
        {
            _keys.Add(key);
            _instances[key] = instances = [];
        }

        instances.Add(instance);
    }

    /// <summary>Logs each assert with (up to 25 of) its method contexts, smallest IL size first.</summary>
    public void Report(bool outputMchFile)
    {
        if (_keys.Count == 0)
        {
            return;
        }

        Log.Info("============================== Assertions:");
        int assertionNumber = 0;
        foreach (string key in _keys)
        {
            assertionNumber++;
            List<Instance> instances = _instances[key];
            Log.Info($"=== Assertion #{assertionNumber}/{_keys.Count} (count: {instances.Count}): {key}");
            const int InstanceMax = 25;
            int instanceNumber = 0;
            foreach (Instance instance in instances.OrderBy(instance => instance.IlSize))
            {
                Log.Info(outputMchFile
                    ? $"  {instance.MchFile} # {instance.MethodContext} : IL size {instance.IlSize}"
                    : $"  # {instance.MethodContext} : IL size {instance.IlSize}");
                instanceNumber++;
                if (instanceNumber >= InstanceMax)
                {
                    Log.Info($"  ... omitting {instances.Count - instanceNumber} instances");
                    break;
                }
            }
        }
    }
}

/// <summary>Helpers shared by replay, asm diffs, throughput diffs and metric diffs.</summary>
internal static class ReplayUtil
{
    /// <summary>The parallelism, break-on, -compile, log file and failure limit flags.</summary>
    public static void AddRunFlags(List<string> flags, SuperPmiSettings s)
    {
        if (!s.Sequential && string.IsNullOrEmpty(s.Compile))
        {
            flags.Add("-p");
            if (!string.IsNullOrEmpty(s.Parallelism))
            {
                flags.Add(s.Parallelism);
            }
        }

        if (s.BreakOnAssert)
        {
            flags.Add("-boa");
        }

        if (s.BreakOnError)
        {
            flags.Add("-boe");
        }

        if (!string.IsNullOrEmpty(s.Compile))
        {
            flags.AddRange(["-c", s.Compile]);
        }

        if (s.SpmiLogFile is not null)
        {
            flags.AddRange(["-w", s.SpmiLogFile]);
        }

        if (s.ErrorLimit is not null)
        {
            flags.AddRange(["-failureLimit", s.ErrorLimit]);
        }
    }

    /// <summary>The -details file or directory, or a details file in the temp directory.</summary>
    public static string GetDetailsFilePath(SuperPmiSettings s, string mchFile, string tempLocation)
    {
        if (!string.IsNullOrEmpty(s.Details))
        {
            return Directory.Exists(s.Details) ? Path.Combine(s.Details, Path.GetFileName(mchFile) + ".csv") : s.Details;
        }

        return Path.Combine(tempLocation, Path.GetFileName(mchFile) + "_details.csv");
    }

    public static IEnumerable<Dictionary<string, string>> ReadDetails(string detailsFile)
    {
        if (!File.Exists(detailsFile))
        {
            throw new SpmiException($"SuperPMI details file not found: {detailsFile}");
        }

        return Csv.ReadRows(detailsFile);
    }

    /// <summary>Logs what a failing superpmi exit code means (unsigned values are the same codes seen as unsigned).</summary>
    public static void PrintSuperPmiErrorResult(int returnCode, SuperPmiSettings s)
    {
        switch (returnCode)
        {
            case 0: // success
            case 2: // diffs
            case 3: // missing data
                break;
            case -1:
                Log.Error("General fatal error, please check the log for more details.");
                break;
            case -2:
                Log.Error("JIT failed to initialize, please check the log for more details.");
                break;
            case 1:
                Log.Warning("Compilation failures");
                break;
            case 139 when s.HostOs != "windows":
                Log.Error("Fatal error, SuperPMI has returned SIGSEGV (segmentation fault), please check the log for more details.");
                break;
            default:
                Log.Error($"Unknown error code {returnCode}, please check the log for more details.");
                break;
        }
    }

    /// <summary>Logs what a successful superpmi exit code means.</summary>
    public static void PrintSuperPmiSuccessResult(int returnCode, DiffMetrics baseMetrics, DiffMetrics? diffMetrics)
    {
        MetricSet baseOverall = baseMetrics["Overall"];
        if (returnCode == 0)
        {
            Log.Info($"Clean SuperPMI {(diffMetrics is null ? "replay" : "diff")} ({baseOverall["Successful compiles"]} contexts processed)");
        }
        else if (returnCode == 2)
        {
            Log.Warning("Asm diffs found");
        }
        else if (returnCode == 3)
        {
            Num missingBase = baseOverall["Missing compiles"];
            Num totalContexts = missingBase + baseOverall["Successful compiles"] + baseOverall["Failing compiles"];
            Num? missingDiff = diffMetrics?["Overall"]["Missing compiles"];
            if (missingDiff is null || missingDiff == missingBase)
            {
                Log.Warning($"SuperPMI encountered missing data for {missingBase} out of {totalContexts} contexts");
            }
            else
            {
                Log.Warning($"SuperPMI encountered missing data. Missing with base JIT: {missingBase}. Missing with diff JIT: {missingDiff}. Total contexts: {totalContexts}.");
            }
        }
    }

    public static void PrintFailMclFileMethodNumbers(string failMclFile)
    {
        Log.Debug("Method numbers with compilation failures:");
        foreach (string line in File.ReadLines(failMclFile))
        {
            Log.Debug(line.Trim());
        }
    }

    /// <summary>Moves the repro .mc files that superpmi -r created out of the temp directory into spmi/repro.&lt;name&gt;.</summary>
    public static void SaveReproMcFiles(string tempLocation, SuperPmiSettings s, string artifactsBaseName, string reproBaseCommandLine)
    {
        List<string> mcFiles = [.. Directory.EnumerateFiles(tempLocation).Where(item => item.EndsWith(".mc", StringComparison.Ordinal))];
        if (mcFiles.Count == 0)
        {
            return;
        }

        string reproLocation = FileUtil.CreateUniqueDirectoryName(s.SpmiLocation, $"repro.{artifactsBaseName}");
        List<string> reproFiles = [];
        foreach (string item in mcFiles)
        {
            string target = Path.Combine(reproLocation, Path.GetFileName(item));
            reproFiles.Add(target);
            Log.Debug($"Moving {item} -> {reproLocation}");
            File.Move(item, target);
        }

        Log.Info("");
        Log.Info($"Repro {reproFiles.Count} .mc file(s) created for failures:");
        foreach (string item in reproFiles)
        {
            Log.Info(item);
        }

        Log.Info("");
        Log.Info("To run a specific failure (replace JIT path and .mc filename as needed):");
        Log.Info("");
        Log.Info($"{reproBaseCommandLine} {reproLocation}{Path.DirectorySeparatorChar}xxxxx.mc");
        Log.Info("");
    }

    /// <summary>The base and diff JIT options for the summaries: -jitoption plus -base_jit_option / -diff_jit_option.</summary>
    public static (List<string> Base, List<string> Diff) GetBaseDiffJitOptions(SuperPmiSettings s) =>
        ([.. s.JitOption ?? [], .. s.BaseJitOption ?? []], [.. s.JitOption ?? [], .. s.DiffJitOption ?? []]);
}
