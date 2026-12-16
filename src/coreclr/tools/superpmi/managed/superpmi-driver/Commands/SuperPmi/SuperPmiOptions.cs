// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.CommandLine;

namespace SuperPmi.Driver;

/// <summary>
/// The options of one superpmi command, built from the option groups the commands share
/// (core root, target, superpmi common, replay common, base/diff), looked up by name (without leading dashes).
/// </summary>
internal sealed class SuperPmiOptions(Command command)
{
    private const string JitEeVersionHelp = """
        JIT/EE interface version (the JITEEVersionIdentifier GUID from jiteeversionguid.h in the format
        'a5eec3a4-4176-43a7-8c2b-a05b551d4f49'). Default: if the mcs tool is found, assume it
        was built with the same JIT/EE version as the JIT we are using, and run "mcs -printJITEEVersion"
        to get that version. Otherwise, use "unknown-jit-ee-version".
        """;

    private const string FilterHelp = """
        Specify one or more filters to restrict the set of MCH files to download or use from the local cache.
        A filter is a simple case-insensitive substring search against the MCH file path. If multiple filter
        strings are specified, any maching path is accepted (it is "or", not "and").
        """;

    private const string ReplayMchFilesHelp = """
        MCH files, or directories containing MCH files, to use for replay. For each directory passed,
        all recursively found MCH files in that directory root will be used. Files may either be a path
        on disk or a URI to a MCH file to download. Use these MCH files instead of a collection from
        the Azure Storage MCH file store. UNC paths will be downloaded and cached locally.
        """;

    private const string UploadMchFilesHelp = """
        MCH files, or directories containing MCH files, to upload. For each directory passed,
        all recursively found MCH files in that directory root will be uploaded. MCT files are also uploaded.
        """;

    private const string PrivateStoreHelp = """
        Specify the path to one or more private SuperPMI data stores. Default: use the semicolon separated
        value of the SUPERPMI_PRIVATE_STORE environment variable, if it exists.
        """;

    private const string ForceDownloadHelp = """
        If downloading an MCH file, always download it. Don't use an existing file in the download location.
        Normally, we don't download if the target directory exists. This forces download even if the
        target directory already exists.
        """;

    private const string SkipCleanupHelp = "Skip intermediate file removal.";

    private const string CiHelp = "Special collection mode for handling zero-sized files in Azure DevOps + Helix pipelines collections.";

    private readonly Dictionary<string, Option> _options = [];
    private readonly Command _command = command;

    public Argument<string>? CollectionCommand { get; private set; }

    public Argument<string>? CollectionArgs { get; private set; }

    public string? GetString(ParseResult result, string name) =>
        _options.TryGetValue(name, out Option? option) && option is Option<string> stringOption ? result.GetValue(stringOption) : null;

    public bool GetFlag(ParseResult result, string name) =>
        _options.TryGetValue(name, out Option? option) && option is Option<bool> boolOption && result.GetValue(boolOption);

    /// <summary>The values of a list option, or null if it wasn't given (argparse's None).</summary>
    public List<string>? GetList(ParseResult result, string name) =>
        _options.TryGetValue(name, out Option? option) && option is Option<string[]> listOption && result.GetResult(listOption) is not null
            ? [.. result.GetValue(listOption) ?? []]
            : null;

    public static void AddCollectOptions(SuperPmiOptions o)
    {
        o.AddCoreRootOptions("Checked", "Build type (Debug, Checked, Release). Default: Checked.");
        o.AddTargetOptions();
        o.AddSuperPmiCommonOptions();

        o.CollectionCommand = new Argument<string>("collection_command")
        {
            Arity = ArgumentArity.ZeroOrOne,
            Description = """
                Command to run SuperPMI collect over. Note that there cannot be any dotnet CLI commands
                invoked inside this command, as they will fail due to the shim JIT being set.
                """,
        };
        o.CollectionArgs = new Argument<string>("collection_args")
        {
            Arity = ArgumentArity.ZeroOrOne,
            Description = "Arguments to pass to the SuperPMI collect command. This is a single string; quote it if necessary if the arguments contain spaces.",
        };
        o._command.Arguments.Add(o.CollectionCommand);
        o._command.Arguments.Add(o.CollectionArgs);

        o.Flag("--pmi", "Run PMI on a set of directories or assemblies.");
        o.Flag("--crossgen2", "Run crossgen2 on a set of directories or assemblies.");
        o.Flag("--nativeaot", "Run nativeaot on a set of directories or 'ilc.rsps' files.");
        o.List("-assemblies", "A list of managed dlls or directories to recursively use while collecting with PMI or crossgen2. Required if --pmi or --crossgen2 is specified.");
        o.String("-crossgen2_reference_directory", "Directory containing the assemblies crossgen2 should resolve references against. Optional; defaults to the Core_Root directory. Used for cross-target crossgen2 collections, where the assemblies being compiled are built for the target and not for the host.");
        o.Flag("--crossgen2_composite", "Run crossgen2 in composite mode: compile all the assemblies in one invocation, with the whole reference set in the version bubble, so cross-assembly generic instantiations are compiled as well. Slower, but collects many more method contexts.");
        o.List("-ilc_rsps", "For --nativeaot only. A list of 'ilc.rsp' files.");
        o.List("-exclude", "A list of files or directories to exclude from the files and directories specified by `-assemblies`.");
        o.String("-pmi_location", "Path to pmi.dll to use during PMI run. Optional; pmi.dll will be downloaded from Azure Storage if necessary.");
        o.List("-pmi_path", "Specify a \"load path\" where assemblies can be found during pmi.dll run. Optional; the argument values are translated to PMIPATH environment variable.", arity: ArgumentArity.ZeroOrMore, helpName: "PMIPATH_DIR");
        o.String("-output_mch_path", "Location to place the final MCH file. Default is a constructed file name in the current directory.");
        o.Flag("--merge_mch_files", "Merge multiple MCH files. Use the -mch_files flag to pass a list of MCH files to merge.");
        o.List("-mch_files", "Pass a sequence of MCH files which will be merged. Required by --merge_mch_files.", helpName: "MCH_FILE");
        o.Flag("--disable_r2r", "Sets DOTNET_ReadyToRun=0 when doing collection to cause ReadyToRun images to not be used, and thus causes JIT compilation and SuperPMI collection of these methods.");
        o.Flag("--tiered_compilation", "Sets DOTNET_TieredCompilation=1 when doing collections.");
        o.Flag("--tiered_pgo", "Sets DOTNET_TieredCompilation=1 and DOTNET_TieredPGO=1 when doing collections.");
        o.Flag("--jitoptrepeat_all", "Sets DOTNET_JitOptRepeat=* when doing collections.");
        o.Flag("--ci", CiHelp);
        o.String("-temp_dir", "Specify an existing temporary directory to use. Useful if continuing an ongoing collection process, or forcing a temporary directory to a particular hard drive. Optional; default is to create a temporary directory in the usual TEMP location.");
        o.Flag("--clean", "Clean the collection by removing contexts that fail to replay without error.");
        o.Flag("--skip_collection_step", "Do not run the collection step.");
        o.Flag("--skip_merge_step", "Do not run the merge step.");
        o.Flag("--skip_toc_step", "Do not run the TOC creation step.");
        o.Flag("--skip_collect_mc_files", "Do not collect .MC files");
    }

    public static void AddReplayOptions(SuperPmiOptions o)
    {
        o.AddCoreRootOptions("Checked", "Build type (Debug, Checked, Release). Default: Checked.");
        o.AddTargetOptions();
        o.AddSuperPmiCommonOptions();
        o.AddReplayCommonOptions();
        o.String("-jit_path", "Path to clrjit. Defaults to Core_Root JIT.");
        o.List("-jitoption", "Pass option through to the jit. Format is key=value, where key is the option name without leading `DOTNET_`. `key#value` is also accepted.", append: true);
    }

    public static void AddAsmDiffsOptions(SuperPmiOptions o)
    {
        o.AddCoreRootOptions("Checked", "Build type (Debug, Checked, Release). Default: Checked.");
        o.AddTargetOptions();
        o.AddSuperPmiCommonOptions();
        o.AddReplayCommonOptions();
        o.AddBaseDiffOptions();
        o.Flag("--diff_jit_dump", "Generate JitDump output for diffs. Default: only generate asm, not JitDump.");
        o.Flag("--gcinfo", "Include GC info in disassembly (sets DOTNET_JitGCDump; requires instructions to be prefixed by offsets).");
        o.Flag("--debuginfo", "Include debug info after disassembly (sets DOTNET_JitDebugDump).");
        o.Flag("--alignloops", "Do diffs with loop alignment enabled (uses DOTNET_JitAlignLoops default; otherwise DOTNET_JitAlignLoops is set to zero (loop alignment disabled)).");
        o.String("-tag", "Specify a word to add to the directory name where the asm diffs will be placed");
        o.List("-metrics", "Metrics option to pass to jit-analyze. Can be specified multiple times, one for each metric.", append: true);
        o.Flag("--diff_with_release", "Specify if this is asmdiff using release binaries.");
        o.Flag("--git_diff", "Produce a '.diff' file from 'base' and 'diff' folders if there were any differences.");
        o.Flag("-full_ir_checks", "Run the phase IR checks in the base JIT as well. By default they are only run in the diff JIT, since the base JIT is already validated.");
    }

    public static void AddThroughputDiffOptions(SuperPmiOptions o)
    {
        o.AddTargetOptions();
        o.AddSuperPmiCommonOptions();
        o.AddReplayCommonOptions();
        o.AddBaseDiffOptions();
        o.AddCoreRootOptions("Release", "Build type (Debug, Checked, Release). Default: Release.");
    }

    public static void AddMetricDiffOptions(SuperPmiOptions o) => AddThroughputDiffOptions(o);

    public static void AddUploadOptions(SuperPmiOptions o)
    {
        o.AddCoreRootOptions("Checked", "Build type (Debug, Checked, Release). Default: Checked.");
        o.AddTargetOptions();
        o.List("-mch_files", UploadMchFilesHelp, required: true, helpName: "MCH_FILE");
        o.String("-jit_ee_version", JitEeVersionHelp);
        o.Flag("--skip_cleanup", SkipCleanupHelp);
    }

    public static void AddUploadPrivateOptions(SuperPmiOptions o)
    {
        o.AddCoreRootOptions("Checked", "Build type (Debug, Checked, Release). Default: Checked.");
        o.AddTargetOptions();
        o.List("-mch_files", UploadMchFilesHelp, required: true, helpName: "MCH_FILE");
        o.String("-private_store", "Target directory root of the private store in which to place the files.", required: true);
        o.String("-jit_ee_version", JitEeVersionHelp);
        o.Flag("--skip_cleanup", SkipCleanupHelp);
    }

    public static void AddDownloadOptions(SuperPmiOptions o)
    {
        o.AddCoreRootOptions("Checked", "Build type (Debug, Checked, Release). Default: Checked.");
        o.AddTargetOptions();
        o.List("-filter", FilterHelp, alias: "-f");
        o.String("-jit_ee_version", JitEeVersionHelp);
        o.Flag("--skip_cleanup", SkipCleanupHelp);
        o.Flag("--force_download", ForceDownloadHelp);
        o.List("-mch_files", ReplayMchFilesHelp, helpName: "MCH_FILE");
        o.List("-private_store", PrivateStoreHelp, append: true);
    }

    public static void AddListCollectionsOptions(SuperPmiOptions o)
    {
        o.AddCoreRootOptions("Checked", "Build type (Debug, Checked, Release). Default: Checked.");
        o.AddTargetOptions();
        o.String("-jit_ee_version", JitEeVersionHelp);
        o.Flag("--all", "Show all MCH files, not just those for the specified (or default) JIT-EE version, OS, and architecture");
        o.Flag("--local", "Show the local MCH download cache");
    }

    public static void AddMergeMchOptions(SuperPmiOptions o)
    {
        o.AddCoreRootOptions("Checked", "Build type (Debug, Checked, Release). Default: Checked.");
        o.String("-output_mch_path", "Location to place the final MCH file.", required: true);
        o.String("-pattern", """
            A pattern to describing files to merge, passed through directly to `mcs -merge`.
            Acceptable patterns include `*.mch`, `file*.mch`, and `c:\my\directory\*.mch`.
            Only the final component can contain a `*` wildcard; the directory path cannot.
            """, required: true);
        o.Flag("--ci", CiHelp);
    }

    public static void AddSummarizeOptions(SuperPmiOptions o)
    {
        o.AddCoreRootOptions("Checked", "Build type (Debug, Checked, Release). Default: Checked.");
        o.String("-summary_type", "Type of summaries: asmdiffs, tpdiff, or metricdiff", required: true);
        o.List("-summaries", "List of .json files to summarize", required: true);
        o.String("-output_long_summary_path", "Path to output long summary to");
    }

    /// <summary>The build type default of the command (Checked, or Release for tpdiff and metricdiff).</summary>
    public string BuildTypeDefault { get; private set; } = "Checked";

    private void AddCoreRootOptions(string buildTypeDefault, string buildTypeHelp)
    {
        BuildTypeDefault = buildTypeDefault;
        String("-arch", "Architecture (x64, x86, arm, arm64, loongarch64, riscv64, wasm). Default: current architecture.");
        String("-build_type", buildTypeHelp);
        String("-host_os", "OS (windows, osx, linux). Default: current OS.");
        String("-core_root", "Core_Root location. Optional; it will be deduced if possible from runtime repo root.");
        String("-log_level", """
            Console log level (output verbosity level).
            One of: critical, error, warning, info, debug.
            Output from this level and higher is output to the console.
            All output is always written to the log file.
            Default: warning.
            """);
        String("-log_file", "Output log file path. If not specified, a default location is chosen.");
        String("-spmi_location", """
            Directory in which to put SuperPMI files, such as downloaded MCH files, asm diffs, and repro .MC files.
            Optional. Default is 'spmi' within the repo 'artifacts' directory.
            If 'SUPERPMI_CACHE_DIRECTORY' environment variable is set to a path, it will use that directory.
            """);
        Flag("--no_progress", "If specified, then download progress will not be shown.");
    }

    private void AddTargetOptions()
    {
        String("-target_arch", "Target architecture, for use with cross-compilation JIT (x64, x86, arm, arm64, loongarch64, riscv64, wasm). Passed as asm diffs target to SuperPMI. Default: current architecture.");
        String("-target_os", "Target OS, for use with cross-compilation JIT (windows, osx, linux). Default: current OS.");
        String("-mch_arch", "Architecture of MCH files to download, used for cross-compilation altjit (x64, x86, arm, arm64, loongarch64, riscv64, wasm). Default: target architecture.");
    }

    private void AddSuperPmiCommonOptions()
    {
        Flag("--break_on_assert", "Enable break on assert during SuperPMI replay.");
        Flag("--break_on_error", "Enable break on error during SuperPMI replay.");
        Flag("--skip_cleanup", SkipCleanupHelp);
        Flag("--sequential", "Run SuperPMI in sequential mode. Default is to run in parallel for faster runs.");
        String("--parallelism", "Specify amount of parallelism");
        String("-spmi_log_file", "Write SuperPMI tool output to a log file. Requires --sequential.");
        String("-jit_name", "Specify the filename of the jit to use, e.g., 'clrjit_universal_arm64_x64.dll'. Default is clrjit.dll/libclrjit.so");
        Flag("--altjit", "Set the altjit variables on replay.");
        String("-error_limit", """
            Specify the failure `limit` after which replay and asmdiffs will exit if it sees
            more than `limit` failures.
            """);
    }

    private void AddReplayCommonOptions()
    {
        List("-mch_files", ReplayMchFilesHelp, helpName: "MCH_FILE");
        List("-filter", FilterHelp, alias: "-f");
        String("-product_location", "Built Product directory location. Optional; it will be deduced if possible from runtime repo root.");
        Flag("--force_download", ForceDownloadHelp);
        String("-jit_ee_version", JitEeVersionHelp);
        List("-private_store", PrivateStoreHelp, append: true);
        String("-compile", "Compile only specified method contexts, e.g., `-compile 20,25`. This is passed directly to the superpmi.exe `-compile` argument. See `superpmi.exe -?` for full documentation about allowed formats.", alias: "-c");
        Flag("--produce_repro", "If passed, produce the *.mc repro files.");
        String("-details", "Specify full path to details file or folder");
        Flag("-no_ir_checks", "Disable the phase IR checks in every JIT that is invoked.");
    }

    private void AddBaseDiffOptions()
    {
        const string OptionFormat = "Format is key=value, where key is the option name without leading `DOTNET_`. `key#value` is also accepted.";
        String("-base_jit_path", "Path to baseline clrjit. Defaults to baseline JIT from rolling build, by computing baseline git hash.");
        String("-diff_jit_path", "Path to diff clrjit. Defaults to Core_Root JIT.");
        String("-git_hash", "Use this git hash as the current hash for use to find a baseline JIT. Defaults to current git hash of source tree.");
        String("-base_git_hash", "Use this git hash as the baseline JIT hash. Default: search for the baseline hash.");
        List("-jitoption", "Option to pass to both baseline and diff JIT. " + OptionFormat, append: true);
        List("-base_jit_option", "Option to pass to the baseline JIT. " + OptionFormat, append: true);
        List("-diff_jit_option", "Option to pass to the diff JIT. " + OptionFormat, append: true);
        Flag("--summary_as_json", "Produce a .json file with summary information that can be summarized to markdown later");
    }

    private void String(string name, string description, bool required = false, string? alias = null)
    {
        Option<string> option = alias is null ? new(name) : new(name, alias);
        option.Description = description;
        option.Required = required;
        Register(option);
    }

    private void Flag(string name, string description) => Register(new Option<bool>(name) { Description = description });

    /// <summary>
    /// A list option: nargs='+' (or '*' with <paramref name="arity"/>) takes several values after one occurrence,
    /// while <paramref name="append"/> (action="append") takes one value per occurrence.
    /// </summary>
    private void List(string name, string description, bool required = false, string? alias = null, bool append = false, ArgumentArity? arity = null, string? helpName = null)
    {
        Option<string[]> option = alias is null ? new(name) : new(name, alias);
        option.Description = description;
        option.Required = required;
        option.AllowMultipleArgumentsPerToken = !append;
        option.Arity = arity ?? ArgumentArity.OneOrMore;
        option.HelpName = helpName;
        Register(option);
    }

    private void Register(Option option)
    {
        _options.Add(option.Name.TrimStart('-'), option);
        _command.Options.Add(option);
    }
}
