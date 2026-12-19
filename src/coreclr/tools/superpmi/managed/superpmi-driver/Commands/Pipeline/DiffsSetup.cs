// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;

namespace SuperPmi.Driver;

/// <summary>
/// setup-diffs: prepares the Helix correlation payload for the SuperPMI diffs pipeline, then sets the pipeline variables.
/// <code>
/// &lt;source_directory&gt;/payload              superpmi, mcs and superpmi-driver from the target-specific build
/// &lt;source_directory&gt;/payload/base         the baseline JITs (checked and/or release), from the JIT rolling build
/// &lt;source_directory&gt;/payload/diff         the diff JITs (checked and/or release), from this build
/// &lt;source_directory&gt;/payload/partitions   one JSON file per (target, collection) work item
/// &lt;source_directory&gt;/payload/jit-analyze  asmdiffs only: self-contained jit-analyze (dotnet/jitutils)
/// &lt;source_directory&gt;/payload/git          asmdiffs only: portable git for jit-analyze's `git diff`
/// </code>
/// asmdiffs uses the Checked JITs; tpdiff and metricdiff use the Release JITs.
/// </summary>
internal static class DiffsSetup
{
    private static readonly string[] s_validTypes = ["asmdiffs", "tpdiff", "metricdiff", "all"];

    private const string GitUrl = "https://netcorenativeassets.blob.core.windows.net/resource-packages/external/windows/git/Git-2.32.0-64-bit.zip";

    internal sealed record Settings(
        string Arch,
        string Platform,
        string SourceDirectory,
        string? CheckedDirectory,
        string? ReleaseDirectory,
        bool DoAsmDiffs,
        bool DoTpDiff,
        bool DoMetricDiff)
    {
        public bool UseChecked => DoAsmDiffs;
        public bool UseRelease => DoTpDiff || DoMetricDiff;
        public bool TargetWindows => Platform == "windows";

        public static Settings Create(string arch, string platform, string type, string sourceDirectory, string? checkedDirectory, string? releaseDirectory)
        {
            CoreclrSettings coreclr = CoreclrSettings.Create(arch: arch, defaultBuildType: "Checked");
            if (Array.IndexOf(s_validTypes, type) < 0)
            {
                throw new SpmiException($"Invalid type \"{type}\"");
            }

            PipelineUtil.RequireDirectory(sourceDirectory, "source_directory doesn't exist");

            Settings settings = new(
                coreclr.Arch,
                platform.ToLowerInvariant(),
                sourceDirectory,
                checkedDirectory,
                releaseDirectory,
                DoAsmDiffs: type is "asmdiffs" or "all",
                DoTpDiff: type is "tpdiff" or "all",
                DoMetricDiff: type is "metricdiff" or "all");

            if (settings.UseChecked)
            {
                PipelineUtil.RequireDirectory(checkedDirectory, "checked_directory doesn't exist");
            }

            if (settings.UseRelease)
            {
                PipelineUtil.RequireDirectory(releaseDirectory, "release_directory doesn't exist");
            }

            return settings;
        }
    }

    public static int Run(Settings settings)
    {
        string sourceDirectory = settings.SourceDirectory;
        string correlationPayloadDirectory = Path.Combine(sourceDirectory, "payload");
        string baseJitDirectory = Path.Combine(correlationPayloadDirectory, "base");
        string diffJitDirectory = Path.Combine(correlationPayloadDirectory, "diff");
        string jitAnalyzeBuildDirectory = Path.Combine(correlationPayloadDirectory, "jit-analyze");
        string gitDirectory = Path.Combine(correlationPayloadDirectory, "git");

        if (settings.DoAsmDiffs)
        {
            Console.WriteLine($"Downloading {GitUrl} -> {gitDirectory}");

            // There are too many files to be verbose in the download and copy.
            Download.DownloadFiles([GitUrl], gitDirectory, verbose: false, displayProgress: false);
            string gitExeTool = Path.Combine(gitDirectory, "cmd", "git.exe");
            if (!File.Exists(gitExeTool))
            {
                Console.WriteLine($"Error: `git` not found at {gitExeTool}");
                return 1;
            }
        }

        Console.WriteLine("Fetching history of `main` branch so we can find the baseline JIT");
        ProcessRunner.RunCommand(["git", "fetch", "--depth=500", "origin", "main"], sourceDirectory, exitOnFail: true);

        if (settings.UseChecked)
        {
            int exitCode = DownloadBaselineJit(settings, "checked", Path.Combine(baseJitDirectory, "checked"));
            if (exitCode != 0)
            {
                return exitCode;
            }
        }

        if (settings.UseRelease)
        {
            int exitCode = DownloadBaselineJit(settings, "release", Path.Combine(baseJitDirectory, "release"));
            if (exitCode != 0)
            {
                return exitCode;
            }
        }

        Func<string, bool> matchJitFiles = path => MatchJitFiles(path, settings.TargetWindows);
        if (settings.UseChecked)
        {
            string diffJitCheckedDirectory = Path.Combine(diffJitDirectory, "checked");
            Console.WriteLine($"Copying checked diff binaries {settings.CheckedDirectory} -> {diffJitCheckedDirectory}");
            FileUtil.CopyDirectory(settings.CheckedDirectory!, diffJitCheckedDirectory, verboseCopy: true, match: matchJitFiles);
        }

        if (settings.UseRelease)
        {
            string diffJitReleaseDirectory = Path.Combine(diffJitDirectory, "release");
            Console.WriteLine($"Copying release diff binaries {settings.ReleaseDirectory} -> {diffJitReleaseDirectory}");
            FileUtil.CopyDirectory(settings.ReleaseDirectory!, diffJitReleaseDirectory, verboseCopy: true, match: matchJitFiles);
        }

        // The SuperPMI tools go directly in the root of the correlation payload directory; with both Checked and
        // Release builds, the Checked tools are used.
        string toolsDirectory = settings.UseChecked ? settings.CheckedDirectory! : settings.ReleaseDirectory!;
        Console.WriteLine($"Copying SuperPMI tools {toolsDirectory} -> {correlationPayloadDirectory}");
        FileUtil.CopyDirectory(toolsDirectory, correlationPayloadDirectory, verboseCopy: true, match: path => MatchSuperPmiToolFiles(path, settings.TargetWindows));
        PipelineUtil.VerifyDriverCopied(correlationPayloadDirectory, settings.TargetWindows);

        if (settings.DoAsmDiffs)
        {
            BuildJitAnalyze(settings, jitAnalyzeBuildDirectory);
        }

        string partitionsDirectory = Path.Combine(correlationPayloadDirectory, "partitions");
        int hostBitness = settings.Arch is "x64" or "arm64" ? 64 : 32;
        DiffsPartitions.Build(partitionsDirectory, settings.DoAsmDiffs, settings.TargetWindows, toolsDirectory, hostBitness);

        PipelineUtil.SetHelixPipelineVariables(correlationPayloadDirectory, settings.Arch);
        return 0;
    }

    /// <summary>Downloads the baseline JIT from the JIT rolling build with JitRollingBuild.cs (run by the repo's dotnet script).</summary>
    private static int DownloadBaselineJit(Settings settings, string buildType, string targetDirectory)
    {
        Directory.CreateDirectory(targetDirectory);

        Console.WriteLine($"Running JitRollingBuild.cs download to get baseline {buildType} JIT");
        string jitRollingBuildScript = Path.Combine(settings.SourceDirectory, "src", "coreclr", "scripts", "JitRollingBuild.cs");
        CommandResult result = ProcessRunner.RunCommand(
            [
                DotnetScriptPath(settings.SourceDirectory),
                jitRollingBuildScript,
                "--",
                "download",
                "-arch", settings.Arch,
                "-host_os", settings.Platform,
                "-build_type", buildType,
                "-target_dir", targetDirectory,
            ],
            settings.SourceDirectory);

        if (result.ExitCode != 0)
        {
            Console.WriteLine($"{jitRollingBuildScript} failed with {result.ExitCode}");
        }

        return result.ExitCode;
    }

    /// <summary>Clones dotnet/jitutils and publishes a self-contained jit-analyze for the host into <paramref name="jitAnalyzeBuildDirectory"/>.</summary>
    private static void BuildJitAnalyze(Settings settings, string jitAnalyzeBuildDirectory)
    {
        using (TempDirectory jitutils = new())
        {
            string jitutilsDirectory = jitutils.Path;
            ProcessRunner.RunCommand(["git", "clone", "--quiet", "--depth", "1", "https://github.com/dotnet/jitutils", jitutilsDirectory], jitutilsDirectory);

            // Running the script once makes sure the repo's ".dotnet" directory exists.
            ProcessRunner.RunCommand([DotnetScriptPath(settings.SourceDirectory), "--info"], jitutilsDirectory);

            string ridPlatform = settings.Platform == "windows" ? "win" : settings.Platform;
            string rid = $"{ridPlatform}-{settings.Arch}";

            string dotnetDirectory = Path.Combine(settings.SourceDirectory, ".dotnet");
            FileUtil.PrependToPath(dotnetDirectory);

            ProcessRunner.RunCommand(
                [
                    "dotnet",
                    "publish",
                    "-c", "Release",
                    "--runtime", rid,
                    "--self-contained",
                    "--output", jitAnalyzeBuildDirectory,
                    Path.Combine(jitutilsDirectory, "src", "jit-analyze", "jit-analyze.csproj"),
                ],
                jitutilsDirectory);
        }

        string jitAnalyzeTool = Path.Combine(jitAnalyzeBuildDirectory, OperatingSystem.IsWindows() ? "jit-analyze.exe" : "jit-analyze");
        if (!File.Exists(jitAnalyzeTool))
        {
            Console.WriteLine($"Error: {jitAnalyzeTool} not found");
        }
    }

    private static string DotnetScriptPath(string sourceDirectory) =>
        Path.Combine(sourceDirectory, OperatingSystem.IsWindows() ? "dotnet.cmd" : "dotnet.sh");

    /// <summary>
    /// The fully specified JITs (e.g. clrjit_win_x86_x86.dll), not the "default" clrjit.dll. Off Windows, the
    /// Windows cross-targeting and arm32 cross-bitness JITs aren't copied (everything runs on 64-bit there).
    /// </summary>
    private static bool MatchJitFiles(string fullPath, bool targetWindows)
    {
        string fileName = Path.GetFileName(fullPath);
        return targetWindows
            ? fileName.StartsWith("clrjit_", StringComparison.Ordinal) && fileName.EndsWith(".dll", StringComparison.Ordinal)
            : fileName.StartsWith("libclrjit_", StringComparison.Ordinal) && (fileName.EndsWith(".so", StringComparison.Ordinal) || fileName.EndsWith(".dylib", StringComparison.Ordinal));
    }

    private static bool MatchSuperPmiToolFiles(string fullPath, bool targetWindows)
    {
        string fileName = Path.GetFileName(fullPath);
        bool isTool = targetWindows ? fileName is "superpmi.exe" or "mcs.exe" : fileName is "superpmi" or "mcs";
        return isTool || PipelineUtil.IsDriverFile(fileName, targetWindows);
    }
}
