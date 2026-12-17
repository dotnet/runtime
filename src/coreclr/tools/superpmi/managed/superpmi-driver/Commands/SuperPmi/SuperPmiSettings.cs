// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.CommandLine;
using System.IO;
using System.Linq;

namespace SuperPmi.Driver;

/// <summary>
/// The validated and defaulted arguments of a superpmi command. Settings that don't apply to the command keep
/// their defaults (null / false / empty), which is what the code checks for.
/// </summary>
internal sealed class SuperPmiSettings
{
    public required string Mode { get; init; }

    // Core root arguments.
    public required string HostOs { get; init; }
    public string Arch { get; set; } = "";
    public string BuildType { get; set; } = "";
    public string? CoreRoot { get; set; }
    public string ProductLocation { get; set; } = "";
    public required string RuntimeRepoLocation { get; init; }
    public required string ArtifactsLocation { get; init; }
    public required string CoreclrDir { get; init; }
    public string SpmiLocation { get; set; } = "";
    public bool NoProgress { get; set; }

    // Target arguments.
    public string TargetOs { get; set; } = "";
    public string TargetArch { get; set; } = "";
    public string MchArch { get; set; } = "";

    // SuperPMI common arguments.
    public bool BreakOnAssert { get; set; }
    public bool BreakOnError { get; set; }
    public bool SkipCleanup { get; set; }
    public bool Sequential { get; set; }
    public string? Parallelism { get; set; }
    public string? SpmiLogFile { get; set; }
    public string? JitName { get; set; }
    public bool Altjit { get; set; }
    public string? ErrorLimit { get; set; }

    // Replay common arguments.
    public List<string>? MchFiles { get; set; }
    public List<string>? Filter { get; set; }
    public bool ForceDownload { get; set; }
    public string JitEeVersion { get; set; } = "";
    public List<string>? PrivateStore { get; set; }
    public string? Compile { get; set; }
    public bool ProduceRepro { get; set; }
    public string? Details { get; set; }
    public bool NoIrChecks { get; set; }

    // replay
    public string JitPath { get; set; } = "";
    public List<string>? JitOption { get; set; }

    // Base/diff arguments.
    public string? BaseJitPath { get; set; }
    public string DiffJitPath { get; set; } = "";
    public string? GitHash { get; set; }
    public string? BaseGitHash { get; set; }
    public List<string>? BaseJitOption { get; set; }
    public List<string>? DiffJitOption { get; set; }
    public bool SummaryAsJson { get; set; }

    // asmdiffs
    public bool DiffJitDump { get; set; }
    public bool GcInfo { get; set; }
    public bool DebugInfo { get; set; }
    public bool AlignLoops { get; set; }
    public string? Tag { get; set; }
    public List<string>? Metrics { get; set; }
    public bool DiffWithRelease { get; set; }
    public bool GitDiff { get; set; }
    public bool FullIrChecks { get; set; }
    public string? CoredistoolsLocation { get; set; }

    // collect
    public string? CollectionCommand { get; set; }
    public List<string> CollectionArgs { get; set; } = [];
    public bool Pmi { get; set; }
    public bool Crossgen2 { get; set; }
    public string? Crossgen2ReferenceDirectory { get; set; }
    public bool Crossgen2Composite { get; set; }
    public bool NativeAot { get; set; }
    public List<string> Assemblies { get; set; } = [];
    public List<string> IlcRsps { get; set; } = [];
    public List<string> Exclude { get; set; } = [];
    public string? PmiLocation { get; set; }
    public List<string>? PmiPath { get; set; }
    public string? OutputMchPath { get; set; }
    public bool MergeMchFiles { get; set; }
    public bool SkipCollectMcFiles { get; set; }
    public string? TempDir { get; set; }
    public bool SkipCollectionStep { get; set; }
    public bool SkipMergeStep { get; set; }
    public bool SkipTocStep { get; set; }
    public bool Ci { get; set; }
    public bool Clean { get; set; }
    public bool DisableR2r { get; set; }
    public bool TieredCompilation { get; set; }
    public bool TieredPgo { get; set; }
    public bool JitOptRepeatAll { get; set; }
    public string? Crossgen2ToolPath { get; set; }
    public string? NativeAotToolPath { get; set; }
    public string? NativeAotAotsdkPath { get; set; }
    public string? DotnetToolPath { get; set; }

    // upload-private
    public string PrivateStoreDirectory { get; set; } = "";

    // list-collections
    public bool All { get; set; }
    public bool Local { get; set; }

    // merge-mch
    public string Pattern { get; set; } = "";

    // summarize
    public string SummaryType { get; set; } = "";
    public List<string> Summaries { get; set; } = [];
    public string? OutputLongSummaryPath { get; set; }

    /// <summary>Validates and defaults the arguments, and sets up logging (console at -log_level, everything to the log file).</summary>
    public static SuperPmiSettings Create(string mode, ParseResult result, SuperPmiOptions options)
    {
        Log.ConsoleLevel = LogLevel.Debug;

        string? Str(string name) => options.GetString(result, name);
        bool Flag(string name) => options.GetFlag(result, name);
        List<string>? List(string name) => options.GetList(result, name);

        CoreclrSettings coreclr = CoreclrSettings.Create(Str("host_os"), Str("arch"), Str("build_type") ?? options.BuildTypeDefault, Str("core_root"), defaultBuildType: "Checked");

        SuperPmiSettings s = new()
        {
            Mode = mode,
            HostOs = coreclr.HostOs,
            Arch = coreclr.Arch,
            BuildType = coreclr.BuildType,
            CoreRoot = coreclr.CoreRoot,
            ProductLocation = Str("product_location") ?? coreclr.ProductLocation,
            RuntimeRepoLocation = coreclr.RuntimeRepoLocation,
            ArtifactsLocation = coreclr.ArtifactsLocation,
            CoreclrDir = coreclr.CoreclrDir,
        };

        string? logLevel = Str("log_level");
        if (logLevel is not null && !new[] { "CRITICAL", "ERROR", "WARNING", "INFO", "DEBUG" }.Contains(logLevel.ToUpperInvariant()))
        {
            throw new SpmiException($"Unable to set log_level {logLevel.ToUpperInvariant()}");
        }

        string? spmiLocation = Str("spmi_location");
        s.SpmiLocation = spmiLocation is not null ? Path.GetFullPath(spmiLocation)
            : Environment.GetEnvironmentVariable("SUPERPMI_CACHE_DIRECTORY") is string cacheDirectory ? Path.GetFullPath(cacheDirectory)
            : Path.GetFullPath(Path.Combine(s.ArtifactsLocation, "spmi"));
        s.NoProgress = Flag("no_progress");

        Log.ConsoleLevel = Log.ParseLevel(logLevel);
        SetUpLogFile(s, Str("log_file"));
        Log.Debug("Command line: " + string.Join(" ", Environment.GetCommandLineArgs()));

        switch (mode)
        {
            case "collect":
                s.SetTargetArgs(options, result);
                s.SetSuperPmiCommonArgs(options, result);
                s.SetCollectArgs(options, result);
                break;

            case "replay":
                s.SetTargetArgs(options, result);
                s.SetSuperPmiCommonArgs(options, result);
                s.SetReplayCommonArgs(options, result);
                s.JitPath = s.SetupJitPath(Str("jit_path"), "jit_path");
                s.JitOption = List("jitoption");
                s.RedetermineArchAndBuildType(s.JitPath, archFirst: true);
                WarnDotnetPrefix("-jitoption", s.JitOption);
                break;

            case "asmdiffs":
                s.SetTargetArgs(options, result);
                s.SetSuperPmiCommonArgs(options, result);
                s.SetReplayCommonArgs(options, result);
                s.SetBaseDiffArgs(options, result);
                s.GcInfo = Flag("gcinfo");
                s.DebugInfo = Flag("debuginfo");
                s.AlignLoops = Flag("alignloops");
                s.DiffJitDump = Flag("diff_jit_dump");
                s.Tag = Str("tag") is string tag ? FileUtil.MakeSafeFilename(tag) : null;
                s.Metrics = List("metrics");
                s.DiffWithRelease = Flag("diff_with_release");
                s.GitDiff = Flag("git_diff");
                s.FullIrChecks = Flag("full_ir_checks");
                if (s.FullIrChecks && s.NoIrChecks)
                {
                    Console.WriteLine("Warning: both -full_ir_checks and -no_ir_checks were specified; ignoring -no_ir_checks.");
                    s.NoIrChecks = false;
                }

                SuperPmiTools.ProcessBaseJitPathArg(s);
                s.RedetermineArchAndBuildType(s.BaseJitPath!, archFirst: false);
                s.CoredistoolsLocation = SuperPmiTools.DetermineCoredisTools(s);
                break;

            case "tpdiff":
                s.SetTargetArgs(options, result);
                s.SetSuperPmiCommonArgs(options, result);
                s.SetReplayCommonArgs(options, result);
                s.SetBaseDiffArgs(options, result);
                if (s.Arch is not ("x86" or "x64"))
                {
                    throw new SpmiException($"Throughput measurements not supported on platform {s.Arch}");
                }

                s.CoredistoolsLocation = SuperPmiTools.DetermineCoredisTools(s);
                SuperPmiTools.ProcessBaseJitPathArg(s);
                SuperPmiTools.DownloadClrjitPintool(s);
                break;

            case "metricdiff":
                s.SetTargetArgs(options, result);
                s.SetSuperPmiCommonArgs(options, result);
                s.SetReplayCommonArgs(options, result);
                s.SetBaseDiffArgs(options, result);
                s.CoredistoolsLocation = SuperPmiTools.DetermineCoredisTools(s);
                SuperPmiTools.ProcessBaseJitPathArg(s);
                break;

            case "upload":
                s.SetTargetArgs(options, result);
                s.SetJitEeVersion(Str("jit_ee_version"));
                s.MchFiles = List("mch_files");
                break;

            case "upload-private":
                s.SetTargetArgs(options, result);
                s.SetJitEeVersion(Str("jit_ee_version"));
                s.MchFiles = List("mch_files");
                s.PrivateStoreDirectory = Str("private_store")!;
                if (!Directory.Exists(s.PrivateStoreDirectory))
                {
                    throw new SpmiException("Error: private store directory '" + s.PrivateStoreDirectory + "' not found.");
                }

                break;

            case "download":
                s.SetTargetArgs(options, result);
                s.SetJitEeVersion(Str("jit_ee_version"));
                s.ForceDownload = Flag("force_download");
                s.Filter = List("filter");
                s.MchFiles = List("mch_files");
                s.PrivateStore = DefaultPrivateStore(List("private_store"));
                break;

            case "list-collections":
                s.SetTargetArgs(options, result);
                s.SetJitEeVersion(Str("jit_ee_version"));
                s.All = Flag("all");
                s.Local = Flag("local");
                break;

            case "merge-mch":
                s.OutputMchPath = ValidateOutputMchPath(Str("output_mch_path")!);
                s.Pattern = Str("pattern")!;
                s.Ci = Flag("ci");
                break;

            case "summarize":
                s.SummaryType = Str("summary_type")!;
                s.Summaries = List("summaries") ?? [];
                s.OutputLongSummaryPath = Str("output_long_summary_path");
                break;
        }

        if (mode is "replay" or "asmdiffs" or "tpdiff" or "metricdiff" or "download" && s.PrivateStore is not null)
        {
            Log.Info("Using private stores:");
            foreach (string path in s.PrivateStore)
            {
                Log.Info($"  {path}");
            }
        }

        return s;
    }

    private static void SetUpLogFile(SuperPmiSettings s, string? logFileArg)
    {
        string logFile;
        if (logFileArg is null)
        {
            logFile = FileUtil.CreateUniqueFileName(s.SpmiLocation, "superpmi", "log");
            Directory.CreateDirectory(s.SpmiLocation);
        }
        else
        {
            logFile = logFileArg;
            string? logDirectory = Path.GetDirectoryName(Path.GetFullPath(logFile));
            if (logDirectory is not null && !Directory.Exists(logDirectory))
            {
                Console.WriteLine($"Creating log directory {Path.GetDirectoryName(logFile)} for log file {logFile}");
                Directory.CreateDirectory(logDirectory);
            }
        }

        if (File.Exists(logFile))
        {
            Log.Critical($"Warning: deleting existing log file {logFile}");
            File.Delete(logFile);
        }

        Log.OpenFile(logFile);
        Log.Critical($"================ Logging to {logFile}");
    }

    private static List<string>? DefaultPrivateStore(List<string>? privateStore) =>
        privateStore is null && Environment.GetEnvironmentVariable("SUPERPMI_PRIVATE_STORE") is string store ? [.. store.Split(';')] : privateStore;

    private static string ValidateOutputMchPath(string outputMchPath)
    {
        string fullPath = Path.GetFullPath(outputMchPath);
        if (Directory.Exists(fullPath) || File.Exists(fullPath))
        {
            throw new SpmiException($"Invalid output_mch_path \"{fullPath}\"; is it an existing directory or file?");
        }

        return fullPath;
    }

    private static void WarnDotnetPrefix(string optionName, List<string>? values)
    {
        foreach (string value in values ?? [])
        {
            if (value.StartsWith("DOTNET_", StringComparison.Ordinal))
            {
                Log.Warning("");
                Log.Warning($"WARNING: `{optionName}` starts with DOTNET_ : " + value);
                Log.Warning("");
            }
        }
    }

    private void SetJitEeVersion(string? jitEeVersion) => JitEeVersion = jitEeVersion ?? SuperPmiTools.DetermineJitEeVersion(this);

    /// <summary>The given JIT path made absolute, or the JIT found in Core_Root / the product directory; it must exist.</summary>
    private string SetupJitPath(string? jitPath, string name)
    {
        string? path = jitPath is not null ? Path.GetFullPath(jitPath) : SuperPmiTools.FindTool(this, SuperPmiTools.GetJitName(this), searchPath: false);
        if (path is null || !File.Exists(path))
        {
            throw new SpmiException($"Error: JIT not found at {name} {path}");
        }

        return path;
    }

    private void SetTargetArgs(SuperPmiOptions options, ParseResult result)
    {
        string targetOs = options.GetString(result, "target_os") ?? HostOs;
        if (!CoreclrSettings.ValidHostOses.Contains(targetOs))
        {
            throw new SpmiException($"Unknown target_os {targetOs}\nSupported OS: {string.Join(", ", CoreclrSettings.ValidHostOses)}");
        }

        string targetArch = options.GetString(result, "target_arch") ?? Arch;
        if (!CoreclrSettings.ValidArches.Contains(targetArch))
        {
            throw new SpmiException($"Unknown target_arch {targetArch}\nSupported architectures: {string.Join(", ", CoreclrSettings.ValidArches)}");
        }

        string mchArch = options.GetString(result, "mch_arch") ?? targetArch;
        if (!CoreclrSettings.ValidArches.Contains(mchArch))
        {
            throw new SpmiException($"Unknown mch_arch {mchArch}\nSupported architectures: {string.Join(", ", CoreclrSettings.ValidArches)}");
        }

        TargetOs = targetOs;
        TargetArch = targetArch;
        MchArch = mchArch;

        // For LoongArch64 and RiscV64, assume altjit cross-compilation: the MCH files are for 'arch', and the target OS is Linux.
        if (TargetArch is "loongarch64" or "riscv64")
        {
            if (TargetOs == HostOs && TargetOs != "linux")
            {
                Log.Warning("Overriding 'target_os' to 'linux'");
                TargetOs = "linux";
            }

            if (MchArch == TargetArch && MchArch != Arch)
            {
                Log.Warning($"Overriding 'mch_arch' to '{Arch}'");
                MchArch = Arch;
            }
        }

        // The wasm JIT is always a cross-target altjit: the MCH files are for 'arch', and replay requires AltJit=*
        // to avoid CORJIT_SKIPPED.
        if (TargetArch == "wasm")
        {
            if (MchArch == TargetArch && MchArch != Arch)
            {
                Log.Warning($"Overriding 'mch_arch' to '{Arch}'");
                MchArch = Arch;
            }

            if (!options.GetFlag(result, "altjit"))
            {
                Log.Warning("Overriding 'altjit' to True for wasm cross-target JIT");
                ForceAltjit = true;
            }
        }
    }

    /// <summary>Set when a wasm target forces --altjit on (applied when the superpmi common arguments are read).</summary>
    private bool ForceAltjit { get; set; }

    private void SetSuperPmiCommonArgs(SuperPmiOptions options, ParseResult result)
    {
        BreakOnAssert = options.GetFlag(result, "break_on_assert");
        BreakOnError = options.GetFlag(result, "break_on_error");
        SkipCleanup = options.GetFlag(result, "skip_cleanup");
        Sequential = options.GetFlag(result, "sequential");
        Parallelism = options.GetString(result, "parallelism");
        string? errorLimit = options.GetString(result, "error_limit");
        ErrorLimit = errorLimit is not null && errorLimit.Length != 0 && errorLimit.All(char.IsDigit) ? errorLimit : null;
        SpmiLogFile = FullPathOrSame(options.GetString(result, "spmi_log_file"));
        JitName = options.GetString(result, "jit_name");
        Altjit = options.GetFlag(result, "altjit") || ForceAltjit;

        if (SpmiLogFile is not null && !Sequential)
        {
            throw new SpmiException("-spmi_log_file requires --sequential");
        }
    }

    /// <summary>The full path (from the current directory), or null or empty as is.</summary>
    private static string? FullPathOrSame(string? path) => string.IsNullOrEmpty(path) ? path : Path.GetFullPath(path);

    private void SetReplayCommonArgs(SuperPmiOptions options, ParseResult result)
    {
        SetJitEeVersion(options.GetString(result, "jit_ee_version"));
        NoIrChecks = options.GetFlag(result, "no_ir_checks");
        ForceDownload = options.GetFlag(result, "force_download");
        Filter = options.GetList(result, "filter");
        MchFiles = options.GetList(result, "mch_files");
        Compile = options.GetString(result, "compile");
        ProduceRepro = options.GetFlag(result, "produce_repro");
        PrivateStore = DefaultPrivateStore(options.GetList(result, "private_store"));
        Details = FullPathOrSame(options.GetString(result, "details"));
    }

    private void SetBaseDiffArgs(SuperPmiOptions options, ParseResult result)
    {
        BaseJitPath = options.GetString(result, "base_jit_path");
        DiffJitPath = SetupJitPath(options.GetString(result, "diff_jit_path"), "diff_jit_path");
        GitHash = options.GetString(result, "git_hash");
        BaseGitHash = options.GetString(result, "base_git_hash");
        JitOption = options.GetList(result, "jitoption");
        BaseJitOption = options.GetList(result, "base_jit_option");
        DiffJitOption = options.GetList(result, "diff_jit_option");
        SummaryAsJson = options.GetFlag(result, "summary_as_json");

        WarnDotnetPrefix("-jitoption", JitOption);
        WarnDotnetPrefix("-base_jit_option", BaseJitOption);
        WarnDotnetPrefix("-diff_jit_option", DiffJitOption);
    }

    /// <summary>
    /// When the JIT is in the product directory (artifacts/bin/coreclr/&lt;os&gt;.&lt;arch&gt;.&lt;build_type&gt;), takes the
    /// architecture and build type from its path, if they don't appear in it already.
    /// </summary>
    private void RedetermineArchAndBuildType(string jitPath, bool archFirst)
    {
        if (!jitPath.Contains(ProductLocation, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        string jitDirectory = Path.GetDirectoryName(jitPath) ?? "";
        string productParent = Path.GetDirectoryName(ProductLocation) ?? "";
        int index = productParent.Length == 0 ? -1 : jitDirectory.IndexOf(productParent, StringComparison.Ordinal);
        string[] components = index < 0 ? [] : jitDirectory[(index + productParent.Length)..].Split(Path.DirectorySeparatorChar);
        string[] determined = components.Length > 1 ? components[1].Split('.') : [];
        if (determined.Length < 3 || !components[1].Contains(HostOs, StringComparison.Ordinal))
        {
            throw new SpmiException($"Unable to determine the architecture and build type from the JIT path {jitPath}");
        }

        string determinedArch = determined[1];
        string determinedBuildType = determined[2];
        void SetBuildType()
        {
            if (!CoreclrSettings.ValidBuildTypes.Contains(CoreclrSettings.Capitalize(determinedBuildType)))
            {
                throw new SpmiException("Invalid build_type");
            }

            BuildType = determinedBuildType;
        }

        if (archFirst)
        {
            if (!jitPath.Contains(BuildType, StringComparison.Ordinal))
            {
                Arch = determinedArch.ToLowerInvariant();
                SetBuildType();
            }

            return;
        }

        if (!jitPath.Contains(BuildType, StringComparison.Ordinal))
        {
            SetBuildType();
        }

        if (!jitPath.Contains(Arch, StringComparison.Ordinal))
        {
            Arch = determinedArch.ToLowerInvariant();
        }
    }

    private void SetCollectArgs(SuperPmiOptions options, ParseResult result)
    {
        string? Str(string name) => options.GetString(result, name);
        bool Flag(string name) => options.GetFlag(result, name);
        List<string>? List(string name) => options.GetList(result, name);

        // The replay of the final MCH uses these.
        JitOption = List("jitoption");
        Compile = Str("compile");
        ProduceRepro = Flag("produce_repro");
        Details = FullPathOrSame(Str("details"));
        NoIrChecks = Flag("no_ir_checks");

        CollectionCommand = options.CollectionCommand is null ? null : result.GetValue(options.CollectionCommand);
        string? collectionArgs = options.CollectionArgs is null ? null : result.GetValue(options.CollectionArgs);
        CollectionArgs = collectionArgs is null ? [] : [.. collectionArgs.Split(' ')];
        Pmi = Flag("pmi");
        Crossgen2 = Flag("crossgen2");
        string? referenceDirectory = Str("crossgen2_reference_directory");
        if (referenceDirectory is not null && !Directory.Exists(referenceDirectory))
        {
            throw new SpmiException("crossgen2_reference_directory doesn't exist");
        }

        Crossgen2ReferenceDirectory = referenceDirectory is null ? null : Path.GetFullPath(referenceDirectory);
        Crossgen2Composite = Flag("crossgen2_composite");
        NativeAot = Flag("nativeaot");
        List<string> assembliesArg = List("assemblies") ?? [];
        List<string> ilcRspsArg = List("ilc_rsps") ?? [];
        Assemblies = [.. assembliesArg.Where(item => Directory.Exists(item) || File.Exists(item))];
        IlcRsps = [.. ilcRspsArg.Where(item => Directory.Exists(item) || File.Exists(item))];
        Exclude = List("exclude") ?? [];
        PmiLocation = Str("pmi_location");
        string? outputMchPath = Str("output_mch_path");
        OutputMchPath = outputMchPath is null ? null : ValidateOutputMchPath(outputMchPath);
        MergeMchFiles = Flag("merge_mch_files");
        MchFiles = List("mch_files");
        SkipCollectMcFiles = Flag("skip_collect_mc_files");
        TempDir = Str("temp_dir");
        SkipCollectionStep = Flag("skip_collection_step");
        SkipMergeStep = Flag("skip_merge_step");
        SkipTocStep = Flag("skip_toc_step");
        Ci = Flag("ci");
        Clean = Flag("clean");
        DisableR2r = Flag("disable_r2r");
        TieredCompilation = Flag("tiered_compilation");
        TieredPgo = Flag("tiered_pgo");
        JitOptRepeatAll = Flag("jitoptrepeat_all");
        PmiPath = List("pmi_path");

        if (CollectionCommand is null && !Pmi && !Crossgen2 && !NativeAot && !SkipCollectionStep)
        {
            throw new SpmiException("Either a collection command or `--pmi` or `--crossgen2` or `--nativeaot` or `--skip_collection_step` must be specified");
        }

        if (CollectionCommand is not null && assembliesArg.Count > 0)
        {
            throw new SpmiException("Don't specify `-assemblies` if a collection command is given");
        }

        if (CollectionCommand is not null && ilcRspsArg.Count > 0)
        {
            throw new SpmiException("Don't specify `-ilc_rsps` if a collection command is given");
        }

        if (CollectionCommand is not null && Exclude.Count > 0)
        {
            throw new SpmiException("Don't specify `-exclude` if a collection command is given");
        }

        if ((Pmi || Crossgen2) && assembliesArg.Count == 0)
        {
            throw new SpmiException("Specify `-assemblies` if `--pmi` or `--crossgen2` is given");
        }

        if (Crossgen2Composite && !Crossgen2)
        {
            throw new SpmiException("`--crossgen2_composite` requires `--crossgen2`");
        }

        if (NativeAot && ilcRspsArg.Count == 0)
        {
            throw new SpmiException("Specify `-ilc_rsps` if `--nativeaot` is given");
        }

        if (!Pmi)
        {
            if (PmiPath is not null)
            {
                Log.Warning("Warning: -pmi_path is set but --pmi is not.");
            }

            if (PmiLocation is not null)
            {
                Log.Warning("Warning: -pmi_location is set but --pmi is not.");
            }
        }

        if (MergeMchFiles)
        {
            if (MchFiles is not { Count: > 0 })
            {
                throw new SpmiException("`--merge_mch_files` requires `-mch_files`");
            }

            SkipCollectionStep = true;
        }

        if (Crossgen2)
        {
            string crossgen2ToolPath = Path.GetFullPath(Path.Combine(CoreRoot!, "crossgen2", OperatingSystem.IsWindows() ? "crossgen2.exe" : "crossgen2"));
            if (!File.Exists(crossgen2ToolPath))
            {
                throw new SpmiException("`--crossgen2` is specified, but couldn't find " + crossgen2ToolPath + ". (Is it built?)");
            }

            Crossgen2ToolPath = crossgen2ToolPath;
            Log.Debug($"Using crossgen2 tool {Crossgen2ToolPath}");
        }

        if (NativeAot)
        {
            string nativeAotToolPath = Path.GetFullPath(Path.Combine(CoreRoot!, "ilc-published", OperatingSystem.IsWindows() ? "ilc.exe" : "ilc"));
            string nativeAotAotsdkPath = Path.GetFullPath(Path.Combine(CoreRoot!, "aotsdk"));
            if (!File.Exists(nativeAotToolPath))
            {
                throw new SpmiException("`--nativeaot` is specified, but couldn't find " + nativeAotToolPath + ". (Is it built?)");
            }

            if (!Directory.Exists(nativeAotAotsdkPath))
            {
                throw new SpmiException("`--nativeaot` is specified, but couldn't find directory " + nativeAotAotsdkPath + ". (Is it built?)");
            }

            // dotnet isn't used to run ilc, but the tool path is established regardless.
            string? dotnetToolPath = Path.GetFullPath(Path.Combine(RuntimeRepoLocation, OperatingSystem.IsWindows() ? "dotnet.cmd" : "dotnet.sh"));
            if (!File.Exists(dotnetToolPath))
            {
                dotnetToolPath = SuperPmiTools.FindTool(this, SuperPmiTools.DetermineDotnetToolName(this), searchCoreRoot: false, searchProductLocation: false, searchPath: true, throwOnNotFound: false);
            }

            NativeAotToolPath = nativeAotToolPath;
            NativeAotAotsdkPath = nativeAotAotsdkPath;
            DotnetToolPath = dotnetToolPath;
            Log.Debug($"Using nativeaot tool {NativeAotToolPath}");
            if (DotnetToolPath is not null)
            {
                Log.Debug($"Using dotnet tool {DotnetToolPath}");
            }
        }

        if (TempDir is not null)
        {
            TempDir = Path.GetFullPath(TempDir);
            Log.Debug($"Using temp_dir {TempDir}");
        }

        if (CollectionCommand is not null)
        {
            if (File.Exists(CollectionCommand))
            {
                CollectionCommand = Path.GetFullPath(CollectionCommand);
            }
            else
            {
                // Searching Core_Root lets you specify just "corerun" as the collection command.
                string? collectionToolPath = SuperPmiTools.FindTool(this, CollectionCommand, searchCoreRoot: true, searchProductLocation: false, searchPath: true, throwOnNotFound: false);
                if (collectionToolPath is null)
                {
                    throw new SpmiException($"Couldn't find collection command \"{CollectionCommand}\"");
                }

                CollectionCommand = collectionToolPath;
                Log.Info($"Using collection command from PATH: \"{CollectionCommand}\"");
            }
        }
    }
}
