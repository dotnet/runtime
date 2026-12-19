// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;

namespace SuperPmi.Driver;

/// <summary>
/// helix-asmdiffs-checked-release: "superpmi asmdiffs" between Checked and Release JITs on a Helix machine.
/// See setup-asmdiffs-checked-release for how the correlation payload is laid out.
/// </summary>
internal static class HelixAsmDiffsCheckedRelease
{
    private sealed record Settings(string Arch, string Platform, string BaseJitDirectory, string DiffJitDirectory, string LogDirectory);

    public static Command CreateCommand()
    {
        Option<string> arch = new("-arch") { Description = "Architecture" };
        Option<string> platform = new("-platform") { Description = "OS platform" };
        Option<bool> diffWithRelease = new("--diff_with_release") { Description = "asmdiffs between JIT Checked binaries and Release binaries" };
        Option<string> baseJitDirectory = new("-base_jit_directory") { Description = "path to the directory containing base clrjit binaries" };
        Option<string> diffJitDirectory = new("-diff_jit_directory") { Description = "path to the directory containing diff clrjit binaries" };
        Option<string> logDirectory = new("-log_directory") { Description = "path to the directory containing superpmi log files" };

        Command command = new("helix-asmdiffs-checked-release", "Run \"superpmi asmdiffs\" between Checked and Release JITs on a Helix machine (Helix work item).")
        {
            arch, platform, diffWithRelease, baseJitDirectory, diffJitDirectory, logDirectory,
        };

        command.SetAction(result =>
        {
            string? archValue = result.GetValue(arch);
            CoreclrSettings.Create(arch: archValue, defaultBuildType: "Checked");

            string? baseJitDirectoryValue = result.GetValue(baseJitDirectory);
            if (!Directory.Exists(baseJitDirectoryValue))
            {
                throw new SpmiException("base_jit_directory doesn't exist");
            }

            string? diffJitDirectoryValue = result.GetValue(diffJitDirectory);
            if (!Directory.Exists(diffJitDirectoryValue))
            {
                throw new SpmiException("diff_jit_directory doesn't exist");
            }

            return Run(new Settings(
                HelixUtil.Require(archValue, "-arch"),
                HelixUtil.Require(result.GetValue(platform), "-platform"),
                baseJitDirectoryValue!,
                diffJitDirectoryValue!,
                HelixUtil.Require(result.GetValue(logDirectory), "-log_directory")));
        });

        return command;
    }

    private static int Run(Settings settings)
    {
        string payloadDirectory = HelixUtil.PayloadDirectory;

        // It doesn't really matter where the downloaded SPMI artifacts go.
        string spmiLocation = Path.Combine(payloadDirectory, "artifacts", "spmi");

        string platformName = settings.Platform;
        string archName = settings.Arch;

        string hostArchName, baseJitPath, diffJitPath;
        if (archName == "wasm")
        {
            // -arch / -platform describe the target (browser/wasm); the wasm cross-targeting JIT is named for the
            // machine we're running on, and must be loaded as an altjit.
            string hostOsName = CoreclrSettings.DefaultHostOs();
            hostArchName = CoreclrSettings.DefaultArch();
            string jitFileName = Assemblies.DetermineJitName(hostOsName, "browser", hostArchName, "wasm", useCrossCompileJit: true);
            baseJitPath = Path.Combine(settings.BaseJitDirectory, jitFileName);
            diffJitPath = Path.Combine(settings.DiffJitDirectory, jitFileName);
        }
        else
        {
            hostArchName = archName.EndsWith("64", StringComparison.Ordinal) ? "x64" : "x86";
            string jitFileName = HelixUtil.ClrJitDllName(platformName, archName, hostArchName);
            baseJitPath = Path.Combine(settings.BaseJitDirectory, jitFileName);
            diffJitPath = Path.Combine(settings.DiffJitDirectory, jitFileName);
        }

        Console.WriteLine("Running superpmi-driver download to get MCH files");

        string logFile = Path.Combine(settings.LogDirectory, $"superpmi_download_{platformName}_{archName}.log");
        ProcessRunner.RunCommand(Driver.Command("download",
            "--no_progress",
            "-core_root", payloadDirectory,
            "-target_os", platformName,
            "-target_arch", archName,
            "-spmi_location", spmiLocation,
            "-log_level", "debug",
            "-log_file", logFile), exitOnFail: true);

        Console.WriteLine("Running superpmi-driver asmdiffs between checked and release binaries");
        logFile = Path.Combine(settings.LogDirectory, $"superpmi_{platformName}_{archName}.log");

        List<string> asmDiffsCommand = Driver.Command("asmdiffs",
            "--diff_with_release",
            "--no_progress",
            "-core_root", payloadDirectory,
            "-target_os", platformName,
            "-target_arch", archName,
            "-arch", hostArchName,
            "-base_jit_path", baseJitPath,
            "-diff_jit_path", diffJitPath,
            "-spmi_location", spmiLocation,
            "-error_limit", "100",
            "-log_level", "debug",
            "-log_file", logFile);

        // The wasm JIT is a cross-target altjit; superpmi must be told to load it as one.
        if (archName == "wasm")
        {
            asmDiffsCommand.Add("--altjit");
        }

        // TODO: asmdiffs returns a failure code if there are MISSING data even if there are no asm diffs. We should
        // probably only fail if there are actual failures (not MISSING or asm diffs).
        CommandResult result = ProcessRunner.RunCommand(asmDiffsCommand);
        if (result.ExitCode != 0)
        {
            Console.WriteLine($"Failure in {logFile}");
            return 1;
        }

        return 0;
    }
}
