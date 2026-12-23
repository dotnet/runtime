// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;

namespace SuperPmi.Driver;

/// <summary>helix-replay: runs "superpmi replay" for the collections under a partition of the JIT stress configurations.</summary>
internal static class HelixReplay
{
    private static readonly string[][] s_configurationStandard =
    [
        ["JitStressRegs=0"],
        ["JitStressRegs=1"],
        ["JitStressRegs=2"],
        ["JitStressRegs=3"],
        ["JitStressRegs=4"],
        ["JitStressRegs=8"],
        ["JitStressRegs=0x10"],
        ["JitStressRegs=0x80"],
        ["JitStressRegs=0x1000"],
    ];

    private static readonly string[][] s_configurationApx =
    [
        ["RunAltJitCode=0", "EnableAPX=1"],
        ["RunAltJitCode=0", "EnableAPX=1", "EnableApxNDD=1"],
        ["RunAltJitCode=0", "EnableAPX=1", "JitStressRex2Encoding=1"],
        ["RunAltJitCode=0", "EnableAPX=1", "JitStressPromotedEvexEncoding=1"],
        ["RunAltJitCode=0", "EnableAPX=1", "JitStressRegs=4000"],
        ["RunAltJitCode=0", "EnableAPX=1", "EnableApxNDD=1", "JitStressRex2Encoding=1", "JitStressPromotedEvexEncoding=1", "JitStressRegs=4000"],
    ];

    // The wasm cross-target JIT is loaded as an altjit, so RunAltJitCode=0 prevents the host runtime from
    // attempting to execute generated code.
    private static readonly string[][] s_configurationWasm =
    [
        ["RunAltJitCode=0"],
    ];

    private sealed record Settings(string Type, string Arch, string Platform, string JitDirectory, string LogDirectory, int Partition, int PartitionCount);

    public static Command CreateCommand()
    {
        Option<string> type = new("-type") { Description = "Type of replay (standard, apx, wasm)", Required = true };
        Option<string> arch = new("-arch") { Description = "Architecture" };
        Option<string> platform = new("-platform") { Description = "OS platform" };
        Option<string> jitDirectory = new("-jit_directory") { Description = "path to the directory containing clrjit binaries" };
        Option<string> logDirectory = new("-log_directory") { Description = "path to the directory containing superpmi log files" };
        Option<string> partition = new("-partition") { Description = "Partition number specifying which set of flags to use: between 1 and the `-partition_count` value" };
        Option<string> partitionCount = new("-partition_count") { Description = "Count of the total number of partitions we are using: should be <= the total number of flags combinations for the type" };

        Command command = new("helix-replay", "Run \"superpmi replay\" for various collections under various JIT stress configurations (Helix work item).")
        {
            type, arch, platform, jitDirectory, logDirectory, partition, partitionCount,
        };

        command.SetAction(result =>
        {
            string typeValue = result.GetValue(type)!;
            if (typeValue is not ("standard" or "apx" or "wasm"))
            {
                throw new SpmiException($"Invalid type \"{typeValue}\"");
            }

            string? archValue = result.GetValue(arch);
            CoreclrSettings.Create(arch: archValue, defaultBuildType: "Checked");

            string? jitDirectoryValue = result.GetValue(jitDirectory);
            if (!Directory.Exists(jitDirectoryValue))
            {
                throw new SpmiException("jit_directory doesn't exist");
            }

            string? logDirectoryValue = result.GetValue(logDirectory);
            if (!Directory.Exists(logDirectoryValue))
            {
                throw new SpmiException("log_directory doesn't exist");
            }

            string? partitionValue = result.GetValue(partition);
            string? partitionCountValue = result.GetValue(partitionCount);
            if (!int.TryParse(partitionValue, out int partitionNumber))
            {
                throw new SpmiException("Illegal `-partition` value: " + partitionValue);
            }

            if (!int.TryParse(partitionCountValue, out int partitionCountNumber) || partitionCountNumber <= 0)
            {
                throw new SpmiException("Illegal `-partition_count` value: " + partitionCountValue);
            }

            if (partitionNumber < 1 || partitionNumber > partitionCountNumber)
            {
                throw new SpmiException("Illegal `-partition` value: " + partitionValue);
            }

            return Run(new Settings(
                typeValue,
                HelixUtil.Require(archValue, "-arch"),
                HelixUtil.Require(result.GetValue(platform), "-platform"),
                jitDirectoryValue!,
                logDirectoryValue!,
                partitionNumber,
                partitionCountNumber));
        });

        return command;
    }

    /// <summary>Splits <paramref name="items"/> into <paramref name="count"/> contiguous partitions whose sizes differ by at most one.</summary>
    private static List<T[]> Split<T>(T[] items, int count)
    {
        int k = items.Length / count, m = items.Length % count;
        return [.. Enumerable.Range(0, count).Select(i => items[(i * k + Math.Min(i, m))..((i + 1) * k + Math.Min(i + 1, m))])];
    }

    private static int Run(Settings settings)
    {
        string payloadDirectory = HelixUtil.PayloadDirectory;
        string spmiLocation = Path.Combine(payloadDirectory, "artifacts", "spmi");
        string hostArch = settings.Arch.EndsWith("64", StringComparison.Ordinal) ? "x64" : "x86";

        string targetOs, targetArch, jitPath;
        if (settings.Type == "wasm")
        {
            // -arch / -platform describe the target (browser/wasm); the wasm JIT is a cross-targeting altjit
            // named for the machine we're running on.
            string hostOs = CoreclrSettings.DefaultHostOs();
            hostArch = CoreclrSettings.DefaultArch();
            targetOs = "browser";
            targetArch = "wasm";
            jitPath = Path.Combine(settings.JitDirectory, Assemblies.DetermineJitName(hostOs, targetOs, hostArch, targetArch, useCrossCompileJit: true));
        }
        else
        {
            targetOs = settings.Platform;
            targetArch = settings.Arch;
            jitPath = Path.Combine(settings.JitDirectory, HelixUtil.ClrJitDllName(settings.Platform, settings.Arch, hostArch));
        }

        string[][] typeConfigurations = settings.Type switch
        {
            "standard" => s_configurationStandard,
            "apx" => s_configurationApx,
            _ => s_configurationWasm,
        };
        string[][] partitionConfigurations = Split(typeConfigurations, settings.PartitionCount)[settings.Partition - 1];

        Console.WriteLine("Running superpmi-driver download");
        ProcessRunner.RunCommand(Driver.Command("download",
            "--no_progress",
            "-target_os", targetOs,
            "-target_arch", targetArch,
            "-core_root", payloadDirectory,
            "-spmi_location", spmiLocation,
            "-log_level", "debug"), exitOnFail: true);

        List<string> failedRuns = [];
        foreach (string[] configuration in partitionConfigurations)
        {
            string logFileTag = string.Join("_", configuration).Replace('=', '_');
            string logFile = Path.Combine(settings.LogDirectory, $"superpmi_config_{logFileTag}.log");

            List<string> configArguments = [.. configuration.SelectMany(flag => new[] { "-jitoption", flag })];
            string configDisplay = string.Concat(configuration.Select(flag => " " + flag));

            // Running the JIT as an altjit requires passing --altjit to the replay.
            if (settings.Type is "apx" or "wasm")
            {
                configArguments.Add("--altjit");
                configDisplay += " --altjit";
            }

            Console.WriteLine($"Running superpmi-driver replay for{configDisplay}");
            CommandResult result = ProcessRunner.RunCommand(Driver.Command("replay",
            [
                "-core_root", payloadDirectory,
                "-target_os", targetOs,
                "-target_arch", targetArch,
                "-arch", hostArch,
                "-jit_path", jitPath,
                "-spmi_location", spmiLocation,
                "-log_level", "debug",
                "-log_file", logFile,
                .. configArguments,
            ]));
            if (result.ExitCode != 0)
            {
                failedRuns.Add($"Failure in {logFile}");
            }
        }

        string finalLogName = Path.Combine(settings.LogDirectory, $"superpmi_final_{settings.Platform}_{settings.Arch}_{settings.Partition}.log");
        Console.WriteLine($"Consolidating final {finalLogName}");
        using (StreamWriter finalLog = new(finalLogName, append: true))
        {
            const string Separator = "=======================================================";
            foreach (string logPath in Directory.EnumerateFiles(settings.LogDirectory))
            {
                string logName = Path.GetFileName(logPath);
                if (!logName.StartsWith("superpmi_config_", StringComparison.Ordinal) || !logName.EndsWith(".log", StringComparison.Ordinal))
                {
                    continue;
                }

                Console.WriteLine($"Appending {logName}");
                finalLog.WriteLine(Separator);
                finalLog.WriteLine($"Contents from {logName}");
                finalLog.WriteLine(Separator);
                finalLog.Write(File.ReadAllText(logPath));
            }

            if (failedRuns.Count > 0)
            {
                finalLog.WriteLine();
                finalLog.WriteLine();
                finalLog.WriteLine("========Failed runs summary========");
                finalLog.Write(string.Join(Environment.NewLine, failedRuns));
            }
        }

        return failedRuns.Count == 0 ? 0 : 1;
    }
}
