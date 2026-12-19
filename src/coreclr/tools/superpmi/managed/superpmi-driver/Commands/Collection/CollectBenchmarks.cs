// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SuperPmi.Driver;

/// <summary>
/// collect-benchmarks: a SuperPMI collection while running the micro benchmarks
/// (https://github.com/dotnet/performance/tree/main/src/benchmarks/micro) or a real-world benchmark
/// (https://github.com/dotnet/performance/tree/main/src/benchmarks/real-world) under BenchmarkDotNet.
/// </summary>
internal static partial class CollectBenchmarks
{
    private sealed record Settings(
        string PerformanceDirectory,
        string SuperPmiDirectory,
        string CoreRoot,
        string OutputMchPath,
        string LogFile,
        string PartitionCount,
        string PartitionIndex,
        string Arch,
        string BenchmarkPath,
        string BenchmarkBinary,
        bool TieredCompilation,
        bool TieredPgo,
        bool JitOptRepeatAll);

    public static Command CreateCommand()
    {
        Option<string> performanceDirectory = new("-performance_directory") { Description = "Path to performance directory" };
        Option<string> superPmiDirectory = new("-superpmi_directory") { Description = "Path to superpmi directory" };
        Option<string> coreRoot = new("-core_root") { Description = "Path to Core_Root directory" };
        Option<string> outputMchPath = new("-output_mch_path") { Description = "Absolute path to the mch file to produce" };
        Option<string> logFile = new("-log_file") { Description = "Name of the log file" };
        Option<string> partitionCount = new("-partition_count") { Description = "Total number of partitions" };
        Option<string> partitionIndex = new("-partition_index") { Description = "Partition index to do the collection for" };
        Option<string> arch = new("-arch") { Description = "Architecture" };
        Option<string> benchmarkPath = new("-benchmark_path") { Description = "Benchmark's csproj path in dotnet/performance repo" };
        Option<string> benchmarkBinary = new("-benchmark_binary") { Description = "Benchmark binary to execute" };
        Option<bool> tieredCompilation = new("--tiered_compilation") { Description = "Sets DOTNET_TieredCompilation=1 when doing collections." };
        Option<bool> tieredPgo = new("--tiered_pgo") { Description = "Sets DOTNET_TieredCompilation=1 and DOTNET_TieredPGO=1 when doing collections." };
        Option<bool> jitOptRepeatAll = new("--jitoptrepeat_all") { Description = "Sets DOTNET_JitOptRepeat=*." };

        Command command = new("collect-benchmarks", "Run a SuperPMI collection over the dotnet/performance micro or real-world benchmarks (Helix work item).")
        {
            performanceDirectory, superPmiDirectory, coreRoot, outputMchPath, logFile, partitionCount, partitionIndex, arch,
            benchmarkPath, benchmarkBinary, tieredCompilation, tieredPgo, jitOptRepeatAll,
        };

        command.SetAction(result =>
        {
            CoreclrSettings coreclr = CoreclrSettings.Create(arch: result.GetValue(arch), coreRoot: result.GetValue(coreRoot), defaultBuildType: "Checked");

            static string Verify(string? value, Func<string, bool> isValid, string failure) =>
                value is not null && isValid(value) ? value : throw new SpmiException(failure);

            Settings settings = new(
                Verify(result.GetValue(performanceDirectory), Directory.Exists, "performance_directory doesn't exist"),
                Verify(result.GetValue(superPmiDirectory), Directory.Exists, "superpmi_directory doesn't exist"),
                Verify(coreclr.CoreRoot, Directory.Exists, "core_root doesn't exist"),
                Verify(result.GetValue(outputMchPath), path => !File.Exists(path), "output_mch_path already exist"),
                Verify(result.GetValue(logFile), _ => true, "Unable to set log_file"),
                Verify(result.GetValue(partitionCount), IsNumeric, "Unable to set partition_count"),
                Verify(result.GetValue(partitionIndex), IsNumeric, "Unable to set partition_index"),
                Verify(result.GetValue(arch), value => value.ToLowerInvariant() is "x86" or "x64" or "arm" or "arm64", "Unable to set arch"),
                Verify(result.GetValue(benchmarkPath), _ => true, "Unable to set benchmark_path"),
                Verify(result.GetValue(benchmarkBinary), _ => true, "Unable to set benchmark_binary"),
                result.GetValue(tieredCompilation),
                result.GetValue(tieredPgo),
                result.GetValue(jitOptRepeatAll));

            if (settings.TieredCompilation && settings.TieredPgo)
            {
                throw new SpmiException("Pass only one tiering option.");
            }

            string allOutputMchName = settings.OutputMchPath + "_all.mch";
            BuildAndRun(settings, allOutputMchName);
            if (!File.Exists(allOutputMchName))
            {
                Console.WriteLine("No mch file generated.");
            }

            StripUnrelatedMc(settings, allOutputMchName, settings.OutputMchPath);
            return 0;
        });

        return command;
    }

    private static bool IsNumeric(string value) => value.Length != 0 && value.All(char.IsDigit);

    /// <summary>Builds the benchmarks and runs them under "superpmi collect".</summary>
    private static void BuildAndRun(Settings settings, string outputMchName)
    {
        bool isWindows = OperatingSystem.IsWindows();
        string arch = settings.Arch;
        string coreRoot = settings.CoreRoot;
        string performanceDirectory = settings.PerformanceDirectory;
        string dotnetExe = Path.Combine(performanceDirectory, "tools", "dotnet", arch, "dotnet");

        string artifactsDirectory = Path.Combine(performanceDirectory, "artifacts");
        string artifactsPackagesDirectory = Path.Combine(artifactsDirectory, "packages");
        string benchmarksDll = Path.Combine(artifactsDirectory, settings.BenchmarkBinary);

        // Workaround https://github.com/dotnet/sdk/issues/23430
        string projectFile = CollectionUtil.RealPath(Path.Combine(performanceDirectory, settings.BenchmarkPath));

        string shimName = isWindows ? "%JitName%" : "$JitName";
        string corerunExe = isWindows ? "CoreRun.exe" : "corerun";
        string scriptName = isWindows ? "run_benchmarks.bat" : "run_benchmarks.sh";

        // Keep the NuGet caches within the performance directory, which is on a separate disk, so that we don't fill
        // up the OS disk (space is limited on Helix machines).
        foreach (string name in new[] { "NUGET_PLUGINS_CACHE_PATH", "NUGET_PACKAGES", "NUGET_HTTP_CACHE_PATH", "NUGET_SCRATCH" })
        {
            Environment.SetEnvironmentVariable(name, Path.Combine(performanceDirectory, name));
        }

        // Install the dotnet SDK using the script within the performance repo.
        ProcessRunner.RunCommand([PythonExecutable(), Path.Combine(performanceDirectory, "scripts", "dotnet.py"),
            "install", "--architecture", arch, "--channels", "main", "--verbose"]);

        // Start with a "dotnet --info" to see what we've got.
        ProcessRunner.RunCommand([dotnetExe, "--info"]);

        const string Tfm = "net12.0";
        Environment.SetEnvironmentVariable("PERFLAB_TARGET_FRAMEWORKS", Tfm);

        // Works around random NuGet failures in "dotnet restore" on Windows (error NU3037: ... The repository primary
        // signature validity period has expired), see https://github.com/NuGet/NuGet.Client/pull/4259.
        Dictionary<string, string?>? restoreEnvironment = isWindows ? new() { ["NUGET_EXPERIMENTAL_CHAIN_BUILD_RETRY_POLICY"] = "9,2000" } : null;

        const int NumTries = 3;
        for (int tryNumber = 1; tryNumber <= NumTries; tryNumber++)
        {
            int exitCode = ProcessRunner.RunCommand(
                [dotnetExe, "restore", projectFile, "--packages", artifactsPackagesDirectory],
                exitOnFail: tryNumber == NumTries, environment: restoreEnvironment).ExitCode;
            if (exitCode == 0)
            {
                break;
            }

            Console.WriteLine($"Try {tryNumber} of {NumTries} failed with error code {exitCode}: trying again");
            Thread.Sleep(TimeSpan.FromSeconds(5));
        }

        ProcessRunner.RunCommand(
            [dotnetExe, "build", projectFile, "--configuration", "Release", "--framework", Tfm, "--no-restore",
             "/p:NuGetPackageRoot=" + artifactsPackagesDirectory, "-o", artifactsDirectory],
            exitOnFail: true);

        if (benchmarksDll.EndsWith("PowerShell.Benchmarks.dll", StringComparison.Ordinal))
        {
            coreRoot = CreatePowerShellCoreRoot(benchmarksDll, coreRoot, arch);
        }

        StringBuilder collectionCommand = new($"{dotnetExe} {benchmarksDll} --corerun {Path.Combine(coreRoot, corerunExe)} ");

        // Benchmark specific filters.
        string benchmarkBinary = settings.BenchmarkBinary.ToLowerInvariant();
        if (benchmarkBinary.StartsWith("microbenchmarks", StringComparison.Ordinal))
        {
            collectionCommand.Append($"--filter \"*\" --partition-count {settings.PartitionCount} --partition-index {settings.PartitionIndex} ");
        }
        else if (benchmarkBinary.StartsWith("demobenchmarks", StringComparison.Ordinal))
        {
            collectionCommand.Append("-f *CollisionBatcherTaskBenchmarks.* *GroupedCollisionTesterBenchmarks.* *GatherScatterBenchmarks.* "
                + " *OneBodyConstraintBenchmarks.* *TwoBodyConstraintBenchmarks.* *ThreeBodyConstraintBenchmarks.* *FourBodyConstraintBenchmarks.* "
                + " *SweepBenchmarks.* *ShapeRayBenchmarks.* *ShapePileBenchmark.* *RagdollTubeBenchmark.* ");
        }
        else
        {
            collectionCommand.Append("--filter \"*\" ");
        }

        // Common BenchmarkDotNet arguments.
        collectionCommand.Append("--iterationCount 1 --warmupCount 0 --invocationCount 1 --unrollFactor 1 --strategy ColdStart --logBuildOutput ");

        // ReadyToRun is disabled so that the R2R methods are always jitted, and collected.
        collectionCommand.Append($"--envVars DOTNET_JitName:{shimName} DOTNET_ReadyToRun:0 ");
        collectionCommand.Append(
            settings.TieredPgo ? "DOTNET_TieredCompilation:1 DOTNET_TieredPGO:1"
            : settings.TieredCompilation ? "DOTNET_TieredCompilation:1 DOTNET_TieredPGO:0"
            : "DOTNET_TieredCompilation:0");
        if (settings.JitOptRepeatAll)
        {
            collectionCommand.Append(" DOTNET_JitOptRepeat:\"*\"");
        }

        using TempDirectory tempLocation = new();
        string scriptPath = Path.Combine(tempLocation.Path, scriptName);

        // JitName is unset so that the dotnet process doesn't fail, and the tiering settings so that the parent
        // BenchmarkDotNet process runs with the defaults.
        List<string> contents = isWindows
            ? ["set JitName=%DOTNET_JitName%", "set DOTNET_JitName=", "set DOTNET_TieredCompilation=", "set DOTNET_TieredPGO="]
            : ["#!/bin/bash", "export JitName=$DOTNET_JitName", "unset DOTNET_JitName", "unset DOTNET_TieredCompilation", "unset DOTNET_TieredPGO"];
        contents.Add($"pushd {performanceDirectory}");
        contents.Add(collectionCommand.ToString());

        string script = string.Join(Environment.NewLine, contents);
        File.WriteAllText(scriptPath, script);

        Console.WriteLine();
        Console.WriteLine($"{scriptPath} contents:");
        Console.WriteLine("******************************************");
        Console.WriteLine(script);
        Console.WriteLine("******************************************");

        MakeExecutable(scriptPath);

        ProcessRunner.RunCommand(
            Driver.Command("collect", "--clean", "-core_root", coreRoot, "-log_file", settings.LogFile,
                "-output_mch_path", outputMchName, "-log_level", "debug", scriptPath),
            tempLocation.Path,
            exitOnFail: true);
    }

    /// <summary>
    /// PowerShell.Benchmarks runs with --corerun, which can't resolve the PowerShell dependencies. They are copied, together
    /// with Core_Root, into a "core_root" directory next to the benchmarks, whose corerun is used instead. Copying Core_Root
    /// avoids any potential file system issues.
    /// </summary>
    private static string CreatePowerShellCoreRoot(string benchmarksDll, string coreRoot, string arch)
    {
        string benchmarksDllDir = Path.GetDirectoryName(benchmarksDll)!;
        string benchmarksCoreRoot = Path.Combine(benchmarksDllDir, "core_root");
        Directory.CreateDirectory(benchmarksCoreRoot);

        string rid = (OperatingSystem.IsWindows() ? "win-" : OperatingSystem.IsMacOS() ? "osx-" : "linux-") + arch;
        string runtimes = Path.Combine(benchmarksDllDir, "runtimes");
        void Copy(string source) => FileUtil.CopyDirectory(source, benchmarksCoreRoot, verboseCopy: true);

        if (OperatingSystem.IsWindows())
        {
            Copy(Path.Combine(runtimes, "win", "lib", "net7.0"));
            string managementInfrastructureDir = Path.Combine(runtimes, rid, "lib", "netstandard1.6");
            if (Directory.Exists(managementInfrastructureDir))
            {
                Copy(managementInfrastructureDir);
            }
        }
        else
        {
            Copy(Path.Combine(runtimes, "unix", "lib", "net7.0"));
            Copy(Path.Combine(runtimes, "unix", "lib", "netstandard1.6"));
        }

        string nativeDir = Path.Combine(runtimes, rid, "native");
        if (Directory.Exists(nativeDir))
        {
            Copy(nativeDir);
        }

        if (OperatingSystem.IsMacOS())
        {
            Copy(Path.Combine(runtimes, "osx", "native"));
        }

        Copy(coreRoot);

        Console.WriteLine($"Using new 'core_root': {benchmarksCoreRoot}");
        return benchmarksCoreRoot;
    }

    private static void MakeExecutable(string fileName)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Console.WriteLine("Inside make_executable");
        ProcessRunner.RunCommand(["ls", "-l", fileName]);
        File.SetUnixFileMode(fileName,
            UnixFileMode.UserRead | UnixFileMode.UserExecute
            | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        ProcessRunner.RunCommand(["ls", "-l", fileName]);
    }

    /// <summary>Removes the method contexts of the BenchmarkDotNet / Perfolizer boilerplate from the collection.</summary>
    private static void StripUnrelatedMc(Settings settings, string oldMchFilename, string newMchFilename)
    {
        string methodsToStripList = Path.Combine(settings.PerformanceDirectory, "methods_to_strip.mcl");
        string mcsExe = Path.Combine(settings.CoreRoot, "mcs");

        CommandResult dumpMap = ProcessRunner.RunCommand([mcsExe, "-dumpMap", oldMchFilename]);
        if (dumpMap.ExitCode != 0)
        {
            Console.WriteLine($"-dumpMap failed. Copying {oldMchFilename} to {newMchFilename}.");
            CopyMch(oldMchFilename, newMchFilename);
            return;
        }

        Console.WriteLine("Method indices to strip:");
        List<string> filteredContextList = [];
        foreach (string entry in dumpMap.Stdout.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n'))
        {
            Match match = BoilerplateMethodRegex().Match(entry);
            if (match.Success)
            {
                Console.WriteLine(match.Groups[1].Value);
                filteredContextList.Add(match.Groups[1].Value);
            }
        }

        Console.WriteLine($"Total {filteredContextList.Count} methods.");
        File.WriteAllText(methodsToStripList, string.Join('\n', filteredContextList));

        if (ProcessRunner.RunCommand([mcsExe, "-strip", methodsToStripList, oldMchFilename, newMchFilename]).ExitCode != 0)
        {
            Console.WriteLine($"-strip failed. Copying {oldMchFilename} to {newMchFilename}.");
            CopyMch(oldMchFilename, newMchFilename);
            return;
        }

        ProcessRunner.RunCommand([mcsExe, "-toc", newMchFilename]);
    }

    private static void CopyMch(string source, string destination)
    {
        foreach (string extension in new[] { "", ".mct" })
        {
            if (!File.Exists(source + extension))
            {
                throw new SpmiException($"{source + extension} doesn't exist");
            }

            File.Copy(source + extension, destination + extension, overwrite: true);
        }
    }

    /// <summary>The Python that runs the performance repo's scripts: Helix's, else the one on the PATH.</summary>
    private static string PythonExecutable() =>
        Environment.GetEnvironmentVariable("HELIX_PYTHONPATH") is { Length: > 0 } helixPython ? helixPython
        : OperatingSystem.IsWindows() ? "python" : "python3";

    [GeneratedRegex(@"^(\d+),(BenchmarkDotNet|Perfolizer)")]
    private static partial Regex BoilerplateMethodRegex();
}
