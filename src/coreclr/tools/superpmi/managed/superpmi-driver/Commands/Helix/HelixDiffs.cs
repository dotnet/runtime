// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace SuperPmi.Driver;

/// <summary>
/// helix-diffs: base/diff JIT measurements (asmdiffs, tpdiff, metricdiff) for one collection partition on a Helix
/// machine. See setup-diffs for how the correlation payload is laid out.
/// </summary>
internal sealed class HelixDiffs
{
    private sealed record Settings(
        string Type,
        string PartitionInfo,
        string BaseJitDirectory,
        string DiffJitDirectory,
        string? BaseJitOptions,
        string? DiffJitOptions,
        string WorkDirectory,
        string LogDirectory);

    public static Command CreateCommand()
    {
        Option<string> type = new("-type") { Description = "Type of diff (asmdiffs, tpdiff, metricdiff, all)" };
        Option<string> partitionInfo = new("-partition_info") { Description = "Path to partition info file" };
        Option<string> baseJitDirectory = new("-base_jit_directory") { Description = "path to the directory containing base clrjit binaries" };
        Option<string> diffJitDirectory = new("-diff_jit_directory") { Description = "path to the directory containing diff clrjit binaries" };
        Option<string> baseJitOptions = new("-base_jit_options") { Description = "Semicolon separated list of base jit options (in format A=B without DOTNET_ prefix)" };
        Option<string> diffJitOptions = new("-diff_jit_options") { Description = "Semicolon separated list of diff jit options (in format A=B without DOTNET_ prefix)" };
        Option<string> workDirectory = new("-work_directory") { Description = "path to directory to use for temporary files" };
        Option<string> logDirectory = new("-log_directory") { Description = "path to the directory containing superpmi log files" };

        Command command = new("helix-diffs", "Do base-diff JIT measurements for a collection on a Helix machine (Helix work item).")
        {
            type, partitionInfo, baseJitDirectory, diffJitDirectory, baseJitOptions, diffJitOptions, workDirectory, logDirectory,
        };

        command.SetAction(result =>
        {
            CoreclrSettings.Create(defaultBuildType: "Checked");

            string? typeValue = result.GetValue(type);
            if (typeValue is not ("asmdiffs" or "tpdiff" or "metricdiff" or "all"))
            {
                throw new SpmiException($"Invalid type \"{typeValue ?? "None"}\"");
            }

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

            string? workDirectoryValue = result.GetValue(workDirectory);
            if (!Directory.Exists(workDirectoryValue))
            {
                throw new SpmiException("work_directory doesn't exist");
            }

            Settings settings = new(
                typeValue,
                HelixUtil.Require(result.GetValue(partitionInfo), "-partition_info"),
                baseJitDirectoryValue!,
                diffJitDirectoryValue!,
                result.GetValue(baseJitOptions),
                result.GetValue(diffJitOptions),
                workDirectoryValue!,
                HelixUtil.Require(result.GetValue(logDirectory), "-log_directory"));
            return new HelixDiffs(settings).Run();
        });

        return command;
    }

    private readonly Settings _settings;
    private readonly string _payloadDirectory = HelixUtil.PayloadDirectory;
    private readonly string _spmiLocation;
    private readonly string _logDirectory;
    private readonly string _hostOs = CoreclrSettings.DefaultHostOs();
    private readonly string _target;
    private readonly string _targetOs;
    private readonly string _archName;
    private readonly string _colName;
    private readonly string _hostArchName;
    private readonly List<(string Source, string Target)> _summaryJsonFiles = [];

    // Set when any step fails; the work item then still uploads what it has, and exits with 1.
    private bool _failed;

    private HelixDiffs(Settings settings)
    {
        _settings = settings;
        _spmiLocation = Path.Combine(settings.WorkDirectory, "artifacts", "spmi");
        _logDirectory = settings.LogDirectory;

        using (JsonDocument partitionInfo = JsonDocument.Parse(File.ReadAllText(settings.PartitionInfo)))
        {
            string GetString(string name) =>
                partitionInfo.RootElement.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()!
                    : throw new SpmiException($"Partition info file {settings.PartitionInfo} has no \"{name}\" value.");

            _targetOs = GetString("target_os");
            _archName = GetString("target_arch");
            _colName = GetString("col_name");
        }

        _target = Path.GetFileNameWithoutExtension(settings.PartitionInfo);
        _hostArchName = _archName is "arm" or "x86" ? "x86" : CoreclrSettings.DefaultArch();
    }

    private int Run()
    {
        bool all = _settings.Type == "all";

        DownloadMch();

        if (all || _settings.Type == "asmdiffs")
        {
            DoAsmDiffs();
        }

        if (all || _settings.Type == "tpdiff")
        {
            Console.WriteLine("Running tpdiff");
            DoDiff("tpdiff", "tpdiff_summary.json", "release");
        }

        if (all || _settings.Type == "metricdiff")
        {
            Console.WriteLine("Running metricdiff");
            DoDiff("metricdiff", "metricdiff_summary.json", "release");
        }

        Summarize();

        if (_failed)
        {
            Console.WriteLine("Failure");
            return 1;
        }

        return 0;
    }

    private void DownloadMch()
    {
        Console.WriteLine("Running superpmi-driver download to get MCH files");

        string logFile = Path.Combine(_logDirectory, $"superpmi_download_{_target}.log");
        ProcessRunner.RunCommand(Driver.Command("download",
            "--no_progress",
            "-core_root", _payloadDirectory,
            "-target_os", _targetOs,
            "-target_arch", _archName,
            "-spmi_location", _spmiLocation,
            "-log_level", "debug",
            "-log_file", logFile,
            "-f", _colName), exitOnFail: true);
    }

    private void DoAsmDiffs()
    {
        Console.WriteLine("Running asmdiffs");

        // superpmi asmdiffs finds jit-analyze on the PATH.
        string jitAnalyzeDir = Path.Combine(_payloadDirectory, "jit-analyze");
        if (!Directory.Exists(jitAnalyzeDir))
        {
            Console.WriteLine($"Error: jit-analyze not found in {jitAnalyzeDir} (continuing)");
        }
        else
        {
            Console.WriteLine($"Adding jit-analyze directory {jitAnalyzeDir} to PATH");
            FileUtil.PrependToPath(jitAnalyzeDir);
        }

        // jit-analyze uses the portable git installation from the PATH.
        string gitDirectory = Path.Combine(_payloadDirectory, "git", "cmd");
        string gitExeTool = Path.Combine(gitDirectory, "git.exe");
        if (!File.Exists(gitExeTool))
        {
            Console.WriteLine($"Error: `git` not found at {gitExeTool} (continuing)");
        }
        else
        {
            Console.WriteLine($"Adding git directory {gitDirectory} to PATH");
            FileUtil.PrependToPath(gitDirectory);
        }

        DoDiff("asmdiffs", "diff_summary.json", "checked", "-full_ir_checks");

        // Prepare .dasm files to upload to AzDO
        CopyDasmFiles(_logDirectory, _target);
    }

    /// <summary>
    /// Runs one superpmi diff command (asmdiffs, tpdiff or metricdiff) with the base/diff JITs from the given
    /// flavor subdirectory, and records its JSON summary for <see cref="Summarize"/>.
    /// </summary>
    private void DoDiff(string diffType, string summaryFileName, string jitFlavor, params string[] extraArguments)
    {
        string jitName = Assemblies.DetermineJitName(_hostOs, _targetOs, _hostArchName, _archName, useCrossCompileJit: true);
        string baseJitPath = Path.Combine(_settings.BaseJitDirectory, jitFlavor, jitName);
        string diffJitPath = Path.Combine(_settings.DiffJitDirectory, jitFlavor, jitName);

        string logFile = Path.Combine(_logDirectory, $"superpmi_{diffType}_{_target}.log");

        // The summary file superpmi writes; remove a stale one so that it doesn't write a numbered version instead.
        string overallJsonSummaryFile = Path.Combine(_spmiLocation, summaryFileName);
        if (File.Exists(overallJsonSummaryFile))
        {
            File.Delete(overallJsonSummaryFile);
        }

        string overallJsonSummaryFileTarget = Path.Combine(_logDirectory, $"superpmi_{diffType}_summary_{_target}.json");
        _summaryJsonFiles.Add((overallJsonSummaryFile, overallJsonSummaryFileTarget));

        CommandResult result = ProcessRunner.RunCommand(Driver.Command(diffType,
        [
            "--no_progress",
            "-core_root", _payloadDirectory,
            "-target_os", _targetOs,
            "-target_arch", _archName,
            "-arch", _hostArchName,
            "-base_jit_path", baseJitPath,
            "-diff_jit_path", diffJitPath,
            "-spmi_location", _spmiLocation,
            "-error_limit", "100",
            "--summary_as_json",
            .. extraArguments,
            "-log_level", "debug",
            "-log_file", logFile,
            .. CreateJitOptionsArgs(),
        ]));

        if (result.ExitCode != 0)
        {
            Console.WriteLine($"Failed during {diffType}. Log file: {logFile}");
            _failed = true;
        }
    }

    private List<string> CreateJitOptionsArgs()
    {
        List<string> options = [];
        if (_settings.BaseJitOptions is not null)
        {
            foreach (string option in _settings.BaseJitOptions.Split(';'))
            {
                options.AddRange(["-base_jit_option", option]);
            }
        }

        if (_settings.DiffJitOptions is not null)
        {
            foreach (string option in _settings.DiffJitOptions.Split(';'))
            {
                options.AddRange(["-diff_jit_option", option]);
            }
        }

        // The wasm JIT is a cross-target altjit; superpmi must be told to load it as one.
        if (_archName == "wasm")
        {
            options.Add("--altjit");
        }

        return options;
    }

    /// <summary>Zips the .dasm files under the spmi location into &lt;upload_directory&gt;/Asmdiffs_&lt;tag&gt;.zip.</summary>
    private void CopyDasmFiles(string uploadDirectory, string tagName)
    {
        Console.WriteLine("Copy .dasm files");

        Directory.CreateDirectory(uploadDirectory);

        bool dasmFilePresent = false;
        using TempDir prepDirectory = new();
        IEnumerable<string> spmiFiles = Directory.Exists(_spmiLocation) ? Directory.EnumerateFiles(_spmiLocation, "*", SearchOption.AllDirectories) : [];
        foreach (string dasmSrcFile in spmiFiles)
        {
            if (!dasmSrcFile.EndsWith(".dasm", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            string dasmDstFile = Path.Combine(prepDirectory.Path, Path.GetRelativePath(_spmiLocation, dasmSrcFile));
            Directory.CreateDirectory(Path.GetDirectoryName(dasmDstFile)!);
            try
            {
                File.Copy(dasmSrcFile, dasmDstFile, overwrite: true);
                dasmFilePresent = true;
            }
            catch (UnauthorizedAccessException e)
            {
                Console.WriteLine($"Ignoring PermissionError: {e.Message}");
            }
        }

        // With no diffs, upload a zip file with a single file in it; otherwise AzDO considers the job failed.
        // See https://github.com/dotnet/arcade/issues/8200
        if (!dasmFilePresent)
        {
            File.WriteAllText(Path.Combine(prepDirectory.Path, "nodiff.txt"), "No diffs found!");
        }

        // The archive is built outside the directory being archived.
        using TempDir archiveDirectory = new(changeDirectory: false);
        string zipPath = Path.Combine(archiveDirectory.Path, "Asmdiffs_" + tagName);
        Console.WriteLine("Creating archive: " + zipPath);
        zipPath += ".zip";
        ZipFile.CreateFromDirectory(prepDirectory.Path, zipPath);

        string dstZipPath = Path.Combine(uploadDirectory, "Asmdiffs_" + tagName + ".zip");
        Console.WriteLine($"Copying {zipPath} to {dstZipPath}");
        try
        {
            File.Copy(zipPath, dstZipPath, overwrite: true);
        }
        catch (UnauthorizedAccessException e)
        {
            Console.WriteLine($"Ignoring PermissionError: {e.Message}");
        }
    }

    /// <summary>
    /// Copies the summary JSON files to the upload directory. Helix reports an error when a work item doesn't produce
    /// a file it's told to upload, so a missing summary (no diffs) gets a placeholder.
    /// </summary>
    private void Summarize()
    {
        foreach ((string source, string target) in _summaryJsonFiles)
        {
            if (File.Exists(source))
            {
                try
                {
                    Console.WriteLine($"Copying summary file {source} -> {target}");
                    File.Copy(source, target, overwrite: true);
                }
                catch (UnauthorizedAccessException e)
                {
                    Console.WriteLine($"Ignoring PermissionError: {e.Message}");
                }
            }
            else
            {
                File.AppendAllText(target, "\"<empty>\"");
            }
        }
    }
}
